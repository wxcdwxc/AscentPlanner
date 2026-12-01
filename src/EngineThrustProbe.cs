using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace MyFirstMod
{
    /// <summary>一台发动机在某级里的推力信息（kN）</summary>
    public struct EngineThrust
    {
        public string Module;    // 模块类型名，便于排查
        public double VacKN;
        public double SlKN;
        public bool   FromSolver; // 用的是发动机自己的解算器（RO/RF），不是 cfg 里的 atmosphereCurve
    }

    /// <summary>一整级的推力探测结果（kN）</summary>
    public sealed class StageThrustInfo
    {
        public int    Engines;    // 找到几台发动机
        public int    SolverUsed; // 其中几台用的是解算器
        public double VacKN;
        public double SlKN;
        public string Note = "";

        /// <summary>海平面/真空推力比，没探测到就是 NaN</summary>
        public double SlRatio => VacKN > 0 ? SlKN / VacKN : double.NaN;
    }

    /// <summary>
    /// 从**飞行器上的发动机模块**算海平面推力，不再依赖 MJ 的 AtmoStats。
    ///
    /// 为什么不能直接用 MJ：MJ 的 atmo 统计完全按原版 KSP 的 ModuleEngines 模型算 —
    ///   Isp = atmosphereCurve.Evaluate(气压[atm])，T = ṁ · Isp · g0
    /// （MechJebLib/FuelFlowSimulation/PartModules/SimModuleEngines.cs 第 234~320 行）。
    /// 但 RO 的发动机是 ModuleEnginesRF（SolverEngines），推力由喷管解算器按
    ///   T = ṁ·v_e + (p_e − p_a)·A_e
    /// 现算，cfg 里的 atmosphereCurve 只是留个大概数给 UI/其它插件看。
    /// 于是 MJ 报出来的海平面推力其实是"曲线的 1 atm 点"，和游戏里真正的起飞推力不是一回事。
    ///
    /// 这里的做法：
    ///   1. 找该级正在工作的发动机（part.inverseStage &gt;= 级号）；
    ///   2. 对每台发动机优先问它自己：ModuleEnginesSolver.GetThrust(气压) → 真空点 + 海平面点，
    ///      取比值（比绝对单位怎么变都不怕），也兼容 engineSolver 字段上的同名方法；
    ///   3. 没有解算器（原版发动机/其它插件）就退回 atmosphereCurve 的 Isp 比；
    ///   4. 汇总成这一级的 海平面/真空 比值，调用方再乘到 MJ 给的真空中推力上。
    ///
    /// 任何一步失败都返回 false，调用方继续用 MJ 的原始值，不会把弹道算崩。
    /// </summary>
    public static class EngineThrustProbe
    {
        // ---------------------------------------------------------------- 反射缓存

        private sealed class ThrustCall
        {
            public MethodInfo ModuleMethod;   // 直接挂在发动机模块上
            public FieldInfo  SolverField;    // 或者挂在 engineSolver 字段上
            public MethodInfo SolverMethod;
            public bool       Resolved;
        }

        private static readonly Dictionary<Type, ThrustCall> CallCache = new Dictionary<Type, ThrustCall>();

        private const BindingFlags Fields  = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Methods = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static ThrustCall Resolve(Type moduleType)
        {
            if (CallCache.TryGetValue(moduleType, out ThrustCall cached)) return cached;

            var call = new ThrustCall { Resolved = true };

            try
            {
                call.ModuleMethod = FindGetThrust(moduleType);

                if (call.ModuleMethod == null)
                {
                    FieldInfo field = moduleType.GetField("engineSolver", Fields);
                    if (field != null)
                    {
                        call.SolverField  = field;
                        call.SolverMethod = FindGetThrust(field.FieldType);
                    }
                }
            }
            catch
            {
                call = new ThrustCall { Resolved = true };
            }

            CallCache[moduleType] = call;
            return call;
        }

        /// <summary>找 public 的 GetThrust(float|double)，SolverEngines 就是这么暴露的</summary>
        private static MethodInfo FindGetThrust(Type type)
        {
            try
            {
                foreach (MethodInfo m in type.GetMethods(Methods))
                {
                    if (m.Name != "GetThrust") continue;

                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length != 1) continue;

                    Type pt = ps[0].ParameterType;
                    if (pt == typeof(float) || pt == typeof(double))
                        return m;
                }
            }
            catch
            {
                // 忽略，按"没有解算器"处理
            }

            return null;
        }

        private static bool TryCall(ModuleEngines engine, ThrustCall call, double arg, out double value)
        {
            value = double.NaN;
            if (call == null) return false;

            try
            {
                MethodInfo method = call.ModuleMethod;
                object     target = engine;

                if (method == null)
                {
                    if (call.SolverField == null || call.SolverMethod == null) return false;

                    target = call.SolverField.GetValue(engine);
                    if (target == null) return false;
                    method = call.SolverMethod;
                }

                Type   pt = method.GetParameters()[0].ParameterType;
                object a  = pt == typeof(float) ? (object)(float)arg : arg;
                object r  = method.Invoke(target, new[] { a });

                if (r is float f)  value = f;
                else if (r is double d) value = d;
                else return false;

                return !double.IsNaN(value) && !double.IsInfinity(value);
            }
            catch
            {
                return false;
            }
        }

        // ---------------------------------------------------------------- 单台发动机

        /// <summary>一台发动机的真空推力与海平面推力（kN）。返回 false 表示这台没法算。</summary>
        public static bool TryEngine(ModuleEngines engine, double p0Kpa, out EngineThrust result)
        {
            result = default;

            if (engine == null) return false;

            // 推力限制器（右键菜单里的 Thrust Limiter，0~100）
            double pct = engine.thrustPercentage > 0f ? engine.thrustPercentage / 100.0 : 1.0;

            double vacKn = engine.maxThrust * pct;
            if (!(vacKn > 0)) return false;

            result.Module = engine.GetType().Name;
            result.VacKN  = vacKn;

            // ① 发动机自己的解算器（RO / SolverEngines）：取两个气压点的比值
            ThrustCall call = Resolve(engine.GetType());

            // 真空参考点：优先用解算器在 p=0 的值；它返回 0（比如没点火/没节流）就用 maxThrust 顶上
            bool   haveT0 = TryCall(engine, call, 0.0, out double t0) && t0 > 0;
            double vacRef = haveT0 ? t0 : vacKn;

            {
                double pAtm = p0Kpa / 101.325;   // 有的实现吃 kPa，有的吃 atm

                if (TryCall(engine, call, p0Kpa, out double tKpa) && SaneRatio(tKpa / vacRef))
                {
                    result.SlKN       = vacKn * (tKpa / vacRef);
                    result.FromSolver = true;
                    return true;
                }

                if (TryCall(engine, call, pAtm, out double tAtm) && SaneRatio(tAtm / vacRef))
                {
                    result.SlKN       = vacKn * (tAtm / vacRef);
                    result.FromSolver = true;
                    return true;
                }
            }

            // ② 原版模型：推力 ∝ Isp，曲线横轴是气压（atm）
            try
            {
                double ispVac = engine.atmosphereCurve.Evaluate(0f);
                double ispSl  = engine.atmosphereCurve.Evaluate(1f);

                if (ispVac > 0 && ispSl > 0 && SaneRatio(ispSl / ispVac))
                {
                    result.SlKN       = vacKn * (ispSl / ispVac);
                    result.FromSolver = false;
                    return true;
                }
            }
            catch
            {
                // 曲线读不出来，放弃
            }

            return false;
        }

        /// <summary>海平面/真空比值必须落在这个区间，否则说明气压单位传错了（比如把 1 atm 当 101 atm）</summary>
        private static bool SaneRatio(double ratio) =>
            !double.IsNaN(ratio) && !double.IsInfinity(ratio) && ratio > 0.02 && ratio <= 1.05;

        // ---------------------------------------------------------------- 一整级

        /// <summary>
        /// 汇总某个 KSP 分级的推力。只统计 part.inverseStage &gt;= kspStage 的发动机，
        /// 也就是"到这个级为止已经点火的那些"（级号越小点火越晚，跟 KSP 的 staging 一致）。
        /// </summary>
        public static bool TryProbe(Vessel vessel, int kspStage, double p0Kpa, out StageThrustInfo info)
        {
            info = new StageThrustInfo();

            if (vessel == null || vessel.parts == null) return false;
            if (!(p0Kpa > 0)) p0Kpa = 101.325;

            int solver = 0, curve = 0, failed = 0;

            try
            {
                for (int i = 0; i < vessel.parts.Count; i++)
                {
                    Part part = vessel.parts[i];
                    if (part == null || part.Modules == null) continue;
                    if (part.inverseStage < kspStage) continue;

                    for (int j = 0; j < part.Modules.Count; j++)
                    {
                        if (!(part.Modules[j] is ModuleEngines engine)) continue;

                        if (TryEngine(engine, p0Kpa, out EngineThrust e))
                        {
                            info.Engines++;
                            info.VacKN += e.VacKN;
                            info.SlKN  += e.SlKN;
                            if (e.FromSolver) solver++;
                            else curve++;
                        }
                        else
                        {
                            failed++;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                info.Note = "探测异常：" + ex.Message;
                return false;
            }

            if (info.Engines == 0 || !(info.VacKN > 0))
            {
                info.Note = failed > 0 ? $"这级找不到可用发动机（{failed} 台算不出）" : "这级找不到发动机";
                return false;
            }

            info.SolverUsed = solver;
            info.Note = solver > 0
                ? $"{info.Engines} 台发动机，其中 {solver} 台用喷管解算器" + (curve > 0 ? $"，{curve} 台用 atmosphereCurve" : "")
                : $"{info.Engines} 台发动机，全部用 atmosphereCurve 的 Isp 比";

            return true;
        }
    }
}
