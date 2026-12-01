using System;
using System.Collections.Generic;
using UnityEngine;

namespace MyFirstMod
{
    /// <summary>
    /// 平面上升段弹道的状态量（全部 SI 单位，角度用弧度）
    ///   H     高度        m
    ///   X     水平距离    m
    ///   V     速度        m/s
    ///   Theta 速度倾角    rad（相对当地水平，向上为正）
    ///   Mass  质量        kg
    /// </summary>
    public struct AscentState
    {
        public const int Count = 5;

        public double H;
        public double X;
        public double V;
        public double Theta;
        public double Mass;

        public AscentState(double h, double x, double v, double theta, double mass)
        {
            H = h;
            X = x;
            V = v;
            Theta = theta;
            Mass = mass;
        }

        /// <summary>题目给定的初始条件：t=0, h=100, x=0, v=1, theta=pi/2</summary>
        public static AscentState Initial(double massKg) =>
            new AscentState(100.0, 0.0, 1.0, Math.PI / 2.0, massKg);

        public double[] ToArray() => new[] { H, X, V, Theta, Mass };

        public static AscentState FromArray(double[] y)
        {
            if (y == null || y.Length < Count)
                throw new ArgumentException($"状态数组至少需要 {Count} 个元素", nameof(y));

            return new AscentState(y[0], y[1], y[2], y[3], y[4]);
        }
    }

    /// <summary>
    /// 一步积分的中间量快照（调试用）。
    ///
    /// 由 <see cref="AscentDynamics.Derivatives"/> 在 RK4 的第一个子步（k1，也就是步首）填入，
    /// 所以里面的 alpha / 推力 / 阻力 / 升力 / 密度 都是"这一步开始时刻"的值。
    /// 一步只记一次：后面的 k2/k3/k4 虽然也会调用 RHS，但 Captured 已经是 true，直接跳过。
    ///
    /// Detail 为 null 时整段捕获逻辑被跳过，所以关掉调试不影响积分速度。
    /// </summary>
    public sealed class AscentStepDetail
    {
        public bool   Captured;      // 本步是否已经记过
        public bool   Burning;       // 发动机是否在工作
        public double Time;          // s，步首时刻
        public double MassKg;        // 实际参与计算的质量（已夹到下限之上）
        public double AlphaRad;      // 攻角（弧度）
        public double ThrustN;       // 本步的推力（已按当地气压插值）
        public double DragN;
        public double LiftN;
        public double ThrustAccel;   // T / m
        public double DragAccel;     // D / m
        public double LiftAccel;     // L / m
        public double MassFlowKgS;   // 秒耗量（燃烧中为正值）
        public double G;             // 本步用的重力加速度
        public double Density;       // kg/m³
        public double PressureKpa;   // kPa
        public double DynamicPressure; // 0.5 * rho * V²  Pa
        public double VDot;          // dV/dt（含重力分量）m/s²
        public double ThetaDotRad;   // dθ/dt  rad/s

        public double AlphaDeg  => AlphaRad   * 180.0 / Math.PI;
        public double ThetaDotDeg => ThetaDotRad * 180.0 / Math.PI;

        public void Reset() { Captured = false; }
    }

    /// <summary>
    /// 弹道计算需要的全部"常数"，在开始积分前一次性准备好。
    ///
    /// 关键点：发动机数据来自 MJ 的分级信息，而 RHS 每次积分会被调用几千次，
    /// 所以这里用静态工厂 <see cref="TryCapture"/> 只读一次 MJ，之后 RHS 只访问本对象的字段，
    /// 不再触碰 MechJebCore / StageStats。
    /// </summary>
    public sealed class AscentInputs
    {
        // ---- 发动机 / 质量（SI）----
        public double ThrustN;        // 真空推力 N
        public double ThrustSlN = double.NaN;   // 海平面推力 N（MJ 没给就是 NaN，全程用真空推力）
        public double IspS;           // 比冲 s
        public double MassFlowKgS;    // 秒耗量 kg/s
        public double BurnTimeS;      // 本分级燃烧时间 s
        public double Mass0Kg;        // 点火质量 kg
        public double Mass1Kg;        // 关机质量 kg
        public int    KSPStage;       // 来自 MJ 的级号，仅用于显示

        /// <summary>
        /// 这一级在**全局时间轴**上的点火时刻（s）。
        ///
        /// 积分是一条 t 从头走到尾的时间轴（两级时第二级的 t 从第一级关机处接着走），
        /// 所以判断"发动机还在不在烧"必须用 t − StageStartTimeS 去比 BurnTimeS，
        /// 直接拿 t 比 BurnTimeS 会让第二级一上来就判定为已经熄火（推力恒为 0）。
        /// 单级时它是 0，行为和以前一样。
        /// </summary>
        public double StageStartTimeS;

        /// <summary>
        /// 天体半径 R（m），用于 θ 方程里的离心项 V²/(h+R)。
        /// 和 MJ 的分级信息一样，在 <see cref="TryCapture"/> / <see cref="AscentPlan.TryCapture"/>
        /// 初始化时从 vessel.mainBody.Radius 传进来，RHS 里不再访问 KSP。
        /// </summary>
        public double BodyRadiusM = 6370000.0;

        /// <summary>
        /// MJ 原始报出来的海平面推力（N）。它按原版 ModuleEngines 的 atmosphereCurve 算，
        /// 对 RO/RF 的发动机不可信，只留作调试对照。
        /// </summary>
        public double ThrustSlMjN = double.NaN;

        /// <summary>海平面推力的来源（推重比 / 发动机解算器 / 曲线 / MJ），写进调试文件</summary>
        public string SlSource = "";

        /// <summary>MJ「Δv 统计」窗口里的海平面推重比（这一项 MJ 算得对，直接拿它反推推力）</summary>
        public double SlTWR = double.NaN;

        /// <summary>MJ 的真空推重比</summary>
        public double VacTWR = double.NaN;

        /// <summary>算 TWR 用的 GeeASL（RSS 地球 ≈ 1）</summary>
        public double GeeASL = 1.0;

        /// <summary>交叉核对：推重比反推的推力 与 发动机解算器给的推力 是否对得上</summary>
        public string SlCrossCheck = "";

        // ---- 环境 ----
        public double G = 9.8;        // 重力加速度，按题目要求先用常量

        // ---- 模型 ----
        /// <summary>攻角随时间的规律（弧度）。默认全程 0。</summary>
        public Func<double, double> AlphaRad = _ => 0.0;

        public IAeroProvider Aero = new NullAeroProvider();

        /// <summary>
        /// 气动力的整体缩放系数。默认 1.0；
        /// 第二级（助推器已分离）用 0.6 粗略代替"少了两台助推器"的阻力/升力下降。
        /// </summary>
        public double AeroScale = 1.0;

        /// <summary>大气来源（默认 KSP 真实大气，和 FAR 内部用的完全一致）</summary>
        public IAtmosphere Atmosphere;

        /// <summary>海平面密度，气压不可用时用密度比兜底</summary>
        public double SeaLevelDensityKgM3;

        /// <summary>海平面压力 kPa，推力插值的主口径</summary>
        public double SeaLevelPressureKpa;

        /// <summary>
        /// 调试用捕获槽：非 null 时，RHS 会把每一步（k1）的中间量写进这个对象，供 CSV 输出。
        /// 积分器本身从不读它，所以设不设都不影响算出来的弹道。
        /// </summary>
        public AscentStepDetail Detail;

        // ---- 状态 ----
        public bool Captured;
        public string Source = "";

        /// <summary>这一级已经烧掉的比例（0~1），t 是全局时间</summary>
        public double BurnFraction(double t) =>
            BurnTimeS > 0 ? Math.Min(Math.Max((t - StageStartTimeS) / BurnTimeS, 0.0), 1.0) : 0.0;

        /// <summary>这一级此刻是否还在工作（t 是全局时间）</summary>
        public bool IsBurning(double t)
        {
            double local = t - StageStartTimeS;
            return local >= 0.0 && local < BurnTimeS;
        }

        /// <summary>
        /// 推力随环境压力插值（真实发动机就是这么工作的）：
        ///     T(h) = T_vac - (T_vac - T_sl) * p(h) / p0
        /// 比例夹在 [0,1]；拿不到气压（分段模型 / 无大气）时退回密度比；都没有就用真空推力。
        /// MJ 没给海平面推力时直接用真空推力。
        /// </summary>
        public double ThrustAt(double altitude)
        {
            if (double.IsNaN(ThrustSlN) || ThrustSlN <= 0) return ThrustN;

            double ratio = double.NaN;

            // ① 优先用气压
            if (Atmosphere != null && Atmosphere.HasPressure && SeaLevelPressureKpa > 0)
            {
                double pressure = Atmosphere.Pressure(altitude);
                if (!double.IsNaN(pressure)) ratio = pressure / SeaLevelPressureKpa;
            }

            // ② 没有气压就退回密度比
            if (double.IsNaN(ratio) && Atmosphere != null && SeaLevelDensityKgM3 > 0)
                ratio = Atmosphere.Density(altitude) / SeaLevelDensityKgM3;

            if (double.IsNaN(ratio)) ratio = 0.0;

            ratio = Math.Min(Math.Max(ratio, 0.0), 1.0);
            return ThrustN - (ThrustN - ThrustSlN) * ratio;
        }

        /// <summary>有大气就用 KSP 真实大气（和 FAR 一致），否则退到分段模型</summary>
        public static IAtmosphere CreateAtmosphere(CelestialBody body)
        {
            if (body != null && body.atmosphere) return new KspAtmosphere(body);
            return new TableAtmosphere(AtmosphereModel.LoadDefault());
        }

        /// <summary>
        /// 从 MJ 读一次分级信息，构造输入。只在这里调用 MJ。
        /// </summary>
        public static bool TryCapture(Vessel vessel, IAeroProvider aero, Func<double, double> alphaRad,
            out AscentInputs inputs, out string message)
        {
            inputs  = null;
            message = string.Empty;

            if (vessel == null)
            {
                message = "没有飞行器";
                return false;
            }

            if (!MjStageSource.Installed)
            {
                message = "未检测到 MechJeb2";
                return false;
            }

            if (!MjStageSource.TryRead(vessel, out List<StageRow> rows, out string readMessage))
            {
                message = readMessage;
                return false;
            }

            int index = MjStageSource.FindFirstStageIndex(rows);
            if (index < 0)
            {
                message = "没有 Δv > 100 m/s 的分级";
                return false;
            }

            inputs = FromStage(rows[index], aero, alphaRad);
            inputs.Atmosphere          = CreateAtmosphere(vessel.mainBody);
            inputs.SeaLevelDensityKgM3 = inputs.Atmosphere.Density(0.0);
            inputs.SeaLevelPressureKpa = inputs.Atmosphere.Pressure(0.0);   // NaN 时自动退回密度比

            if (vessel.mainBody != null && vessel.mainBody.Radius > 0)
                inputs.BodyRadiusM = vessel.mainBody.Radius;

            AscentPlan.ApplySeaLevelThrust(vessel, inputs);

            message = $"使用分级 KSP#{rows[index].KSPStage}（Δv {rows[index].DeltaV:F0} m/s），" +
                      $"大气来源：{inputs.Atmosphere.Status}";
            return true;
        }

        /// <summary>把一行 MJ 分级数据换成 SI 单位；纯数据转换，不调用任何 KSP/MJ 接口</summary>
        public static AscentInputs FromStage(StageRow stage, IAeroProvider aero, Func<double, double> alphaRad)
        {
            var p = new AscentInputs
            {
                KSPStage  = stage.KSPStage,
                Mass0Kg   = stage.StartMass * 1000.0,   // t  → kg
                Mass1Kg   = stage.EndMass   * 1000.0,
                ThrustN   = stage.VacThrust * 1000.0,   // kN → N
                ThrustSlN = double.IsNaN(stage.SlThrust) ? double.NaN : stage.SlThrust * 1000.0,
                SlSource  = double.IsNaN(stage.SlThrust) ? "MJ 没给（用真空推力）" : "MJ AtmoStats（atmosphereCurve）",
                SlTWR     = stage.SlTWR,
                VacTWR    = stage.VacTWR,
                GeeASL    = stage.GeeASL > 0 ? stage.GeeASL : 1.0,
                IspS      = stage.Isp,
                BurnTimeS = stage.BurnTime,
                Aero      = aero ?? new NullAeroProvider(),
                AlphaRad  = alphaRad ?? (_ => 0.0),
                Captured  = true,
                Source    = $"MJ KSP#{stage.KSPStage}"
            };

            p.MassFlowKgS = ComputeMassFlow(p.Mass0Kg, p.Mass1Kg, p.BurnTimeS, p.ThrustN, p.IspS);
            p.ThrustSlMjN = p.ThrustSlN;   // 留一份 MJ 的原始值做对照
            return p;
        }

        /// <summary>
        /// 秒耗量优先用 (m0 - m1) / t_burn —— 这样关机时刻质量正好落在 MJ 给的 EndMass 上；
        /// 燃烧时间缺失时退回 T / (Isp * g0)。
        /// </summary>
        public static double ComputeMassFlow(double mass0Kg, double mass1Kg, double burnTimeS, double thrustN, double ispS)
        {
            const double G0 = 9.80665;

            if (burnTimeS > 0 && mass0Kg > mass1Kg)
                return (mass0Kg - mass1Kg) / burnTimeS;

            if (ispS > 0 && thrustN > 0)
                return thrustN / (ispS * G0);

            return 0.0;
        }
    }

    /// <summary>
    /// 弹道微分方程本体。
    ///
    ///   dh/dt     = V * sin(theta)
    ///   dx/dt     = V * cos(theta)
    ///   dV/dt     = (T/m) * cos(alpha) - D - g * sin(theta)
    ///   dtheta/dt = (L + (T/m) * sin(alpha) + (V²/r - g) * cos(theta)) / V   （V → 0 时取 0，避免除零）
    ///   dm/dt     = -mdot
    ///
    /// 其中 r = h + R（R 是天体半径，初始化时传进来），V²/r 就是随地球曲率产生的离心加速度：
    /// 高度越高、速度越大，重力被抵消得越多，弹道自然被"抬"起来。
    ///
    /// alpha 是攻角（体轴相对速度矢量，抬头为正）：推力沿体轴，所以分解成沿速度的 T·cosα
    /// 和垂直速度的 T·sinα 两项；升力 L 的符号与 alpha 同号（FAR 那边已按此约定处理）。
    /// T 随环境压力在海平面推力和真空推力之间线性插值，见 AscentInputs.ThrustAt。
    ///
    /// RHS 内部不访问 KSP 的 Vessel / MJ，只读 AscentInputs 和状态数组，因此可以被积分器高频调用。
    /// </summary>
    public static class AscentDynamics
    {
        /// <summary>dV/dt 和 dtheta/dt 里 V 的下限，防止除以零</summary>
        public const double MinSpeed = 1e-6;

        /// <summary>质量下限，防止推力加速度爆炸</summary>
        public const double MinMass = 1.0;

        /// <summary>矢径下限（m），防止 h 被积到负数时 r≤0</summary>
        public const double MinRadius = 1.0;

        /// <summary>
        /// 计算导数。dy 由调用方提供（长度 ≥ 5），避免每次调用都分配数组。
        /// </summary>
        /// <param name="t">时间 s</param>
        /// <param name="y">状态：h, x, v, theta, m</param>
        /// <param name="alphaRad">攻角 rad（额外输入，抬头为正）</param>
        /// <param name="p">一次性准备好的常数</param>
        /// <param name="dy">输出导数</param>
        public static void Derivatives(double t, double[] y, double alphaRad, AscentInputs p, double[] dy)
        {
            if (y == null || y.Length < AscentState.Count)
                throw new ArgumentException($"状态数组至少需要 {AscentState.Count} 个元素", nameof(y));
            if (p == null) throw new ArgumentNullException(nameof(p));
            if (dy == null || dy.Length < AscentState.Count)
                throw new ArgumentException($"导数数组至少需要 {AscentState.Count} 个元素", nameof(dy));

            double h     = y[0];
            double v     = y[2];
            double theta = y[3];
            double m     = y[4];

            if (m < MinMass) m = MinMass;

            // 注意：t 是全局时间，第二级是从第一级关机处接着走的，所以要用级内时间判断点火
            bool   burning = p.IsBurning(t);
            double thrustN = burning ? p.ThrustAt(h) : 0.0;   // 按当地气压插值
            double mdot    = burning ? p.MassFlowKgS : 0.0;

            p.Aero.Evaluate(h, v, alphaRad, out double dragN, out double liftN);

            double dragAccel   = dragN * p.AeroScale / m;
            double liftAccel   = liftN * p.AeroScale / m;
            double thrustAccel = thrustN / m;
            double g           = p.G;

            double cosAlpha = Math.Cos(alphaRad);
            double sinAlpha = Math.Sin(alphaRad);

            // 离心项：V²/r - g，r = h + R（天体半径在初始化时传进来）
            double r = h + p.BodyRadiusM;
            if (r < MinRadius) r = MinRadius;

            double centrifugalAccel = v * v / r;

            dy[0] = v * Math.Sin(theta);
            dy[1] = v * Math.Cos(theta);
            dy[2] = thrustAccel * cosAlpha - dragAccel - g * Math.Sin(theta);
            dy[3] = Math.Abs(v) > MinSpeed
                ? (liftAccel + thrustAccel * sinAlpha + (centrifugalAccel - g) * Math.Cos(theta)) / v
                : 0.0;
            dy[4] = -mdot;

            // ---- 调试捕获：只记 RK4 的第一个子步（步首），一步一行 ----
            AscentStepDetail detail = p.Detail;
            if (detail != null && !detail.Captured)
            {
                detail.Captured     = true;
                detail.Burning      = burning;
                detail.Time         = t;
                detail.MassKg       = m;
                detail.AlphaRad     = alphaRad;
                detail.ThrustN      = thrustN;
                detail.DragN        = dragN;
                detail.LiftN        = liftN;
                detail.ThrustAccel  = thrustAccel;
                detail.DragAccel    = dragAccel;
                detail.LiftAccel    = liftAccel;
                detail.MassFlowKgS  = mdot;
                detail.G            = g;
                detail.VDot         = dy[2];
                detail.ThetaDotRad  = dy[3];

                detail.Density         = double.NaN;
                detail.PressureKpa     = double.NaN;
                detail.DynamicPressure = double.NaN;

                if (p.Atmosphere != null)
                {
                    double rho = p.Atmosphere.Density(h);
                    detail.Density     = rho;
                    detail.PressureKpa = p.Atmosphere.Pressure(h);
                    if (!double.IsNaN(rho) && !double.IsNaN(v))
                        detail.DynamicPressure = 0.5 * rho * v * v;
                }
            }
        }

        /// <summary>分配数组的便捷版本（给 MathNet 的 Func 用，别在热循环里调）</summary>
        public static double[] Derivatives(double t, double[] y, double alphaRad, AscentInputs p)
        {
            var dy = new double[AscentState.Count];
            Derivatives(t, y, alphaRad, p, dy);
            return dy;
        }

        /// <summary>用输入里的攻角规律调用 RHS</summary>
        public static double[] Derivatives(double t, double[] y, AscentInputs p) =>
            Derivatives(t, y, p.AlphaRad(t), p);
    }
}
