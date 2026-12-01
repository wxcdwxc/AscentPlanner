using System;
using System.Collections.Generic;

namespace MyFirstMod
{
    /// <summary>
    /// 一次弹道计算用的"级"序列（按点火顺序）：
    ///  - 不勾"包含第二级"：只有 1 级
    ///  - 勾上：助推器/芯级各一级 → 第一段积分到助推器关机，分离后芯级接着烧
    ///
    /// 每一级就是一个 <see cref="AscentInputs"/>，它们共享同一个大气源和同一个攻角程序。
    /// </summary>
    public sealed class AscentPlan
    {
        /// <summary>第二级（助推器已分离）的气动力缩放系数</summary>
        public const double SecondStageAeroScale = 0.6;

        public readonly List<AscentInputs> Stages = new List<AscentInputs>();

        public bool   IncludeSecondStage;
        public bool   Captured;
        public string Source = "";

        public double TotalBurnTime
        {
            get
            {
                double sum = 0.0;
                for (int i = 0; i < Stages.Count; i++) sum += Stages[i].BurnTimeS;
                return sum;
            }
        }

        /// <summary>
        /// 从 MJ 读一次分级表，按 Δv &gt; 100 挑出前 1 或前 2 个分级。
        /// 只在这里调用 MJ；之后积分过程只读 Stages 里的普通字段。
        /// </summary>
        /// <param name="retry">true 表示"MJ 还在算"，调用方可以过几帧再试</param>
        public static bool TryCapture(Vessel vessel, IAeroProvider aero, Func<double, double> alphaRad,
            bool includeSecondStage, out AscentPlan plan, out string message, out bool retry)
        {
            plan    = null;
            message = string.Empty;
            retry   = false;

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

            if (!MjStageSource.TryRead(vessel, out List<StageRow> rows, out string readMessage, out bool notReady))
            {
                message = readMessage;
                retry   = notReady;
                return false;
            }

            // 只保留"有实际动力"的分级
            var usable = new List<StageRow>();
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].DeltaV > 100.0)
                    usable.Add(rows[i]);

            int need = includeSecondStage ? 2 : 1;
            if (usable.Count < need)
            {
                message = includeSecondStage
                    ? $"只有 {usable.Count} 个 Δv > 100 m/s 的分级，取不到两级"
                    : $"只有 {usable.Count} 个 Δv > 100 m/s 的分级";
                return false;
            }

            var atmosphere = AscentInputs.CreateAtmosphere(vessel.mainBody);
            double rho0 = atmosphere.Density(0.0);
            double p0   = atmosphere.Pressure(0.0);

            double bodyRadius = vessel.mainBody != null && vessel.mainBody.Radius > 0
                ? vessel.mainBody.Radius
                : 6370000.0;      // 拿不到就退回 diqiu 半径，至少不会算崩

            plan = new AscentPlan { IncludeSecondStage = includeSecondStage };

            for (int i = 0; i < need; i++)
            {
                AscentInputs stage = AscentInputs.FromStage(usable[i], aero, alphaRad);
                stage.Atmosphere          = atmosphere;
                stage.SeaLevelDensityKgM3 = rho0;
                stage.SeaLevelPressureKpa = p0;
                stage.BodyRadiusM         = bodyRadius;   // θ 方程里的离心项 V²/(h+R) 用

                // MJ 的海平面推力是按原版 atmosphereCurve 算的，RO/RF 发动机上不可信
                // （真空点对得上、1 atm 点差很多）。这里改成问发动机自己。
                ApplySeaLevelThrust(vessel, stage);

                // 助推器分离后气动外形变小，但 FAR 只能按起飞构型算，
                // 所以第二级把气动力整体打个折（粗略代替丢掉的助推器）
                if (i > 0) stage.AeroScale = SecondStageAeroScale;

                plan.Stages.Add(stage);
            }

            plan.Captured = true;
            plan.Source   = need == 1
                ? $"分级 KSP#{usable[0].KSPStage}（Δv {usable[0].DeltaV:F0} m/s）"
                : $"分级 KSP#{usable[0].KSPStage} → KSP#{usable[1].KSPStage}" +
                  $"（Δv {usable[0].DeltaV:F0} / {usable[1].DeltaV:F0} m/s）";

            message = plan.Source + $"，大气来源：{atmosphere.Status}";
            return true;
        }

        /// <summary>
        /// 定这一级的"海平面推力"，并记账（来源 / 自检 / 交叉核对）。
        ///
        /// 取值还是原来的口径：**MJ 的 AtmoStats.Thrust**。之前那个 1156.9 kN 的错误值
        /// 不是 MJ 算错，而是我们把 atmo 段配错了（MJ 会把同一个 KSP 级拆成好几段，
        /// 旧代码"KSPStage 相同就取第一条"会拿到其中一段）。修配对后它和窗口里的
        /// 海平面推重比完全自洽：
        ///
        ///   FuelStats.StartTWR(geeASL) = Thrust / (9.80665 * geeASL * StartMass)
        ///   ⇒ T_sl = TWR_asl · 9.80665 · geeASL · m0        （只是同一个数的除法倒过来）
        ///
        /// 所以这里保留反推只是为了**自检**：两者差 &gt; 2% 就在日志/CSV 里标出来，
        /// MJ 没给推力时才拿它顶上。最后再问一遍发动机自己的解算器做第二重核对（只报警）。
        /// </summary>
        public static void ApplySeaLevelThrust(Vessel vessel, AscentInputs stage)
        {
            if (stage == null || !(stage.ThrustN > 0)) return;

            const double G0 = 9.80665;

            bool fromMj = !double.IsNaN(stage.ThrustSlMjN) && stage.ThrustSlMjN > 0;

            // ---- ① 取值：MJ AtmoStats.Thrust ----
            if (fromMj)
            {
                stage.ThrustSlN = Math.Min(stage.ThrustSlMjN, stage.ThrustN);   // 海平面不会超过真空
                stage.SlSource  = "MJ AtmoStats.Thrust";
            }

            // ---- ② 用推重比反推自检（同一个数的除法倒过来，必须一致） ----
            if (stage.SlTWR > 0 && !double.IsNaN(stage.SlTWR))
            {
                double twrThrustN = stage.SlTWR * G0 * stage.GeeASL * stage.Mass0Kg;

                if (!fromMj && twrThrustN > 0)
                {
                    stage.ThrustSlN = Math.Min(twrThrustN, stage.ThrustN);
                    stage.SlSource  = $"MJ 没给推力，用海平面推重比 {stage.SlTWR:F3}（geeASL {stage.GeeASL:F3}）反推";
                }
                else if (fromMj)
                {
                    double rel = Math.Abs(twrThrustN - stage.ThrustSlN) / Math.Max(twrThrustN, 1.0);
                    stage.SlSource += rel > 0.02
                        ? $"；推重比 {stage.SlTWR:F3} 反推 {twrThrustN / 1000.0:F1} kN 对不上（差 {rel * 100.0:F0}%）"
                        : $"；推重比 {stage.SlTWR:F3} 反推 {twrThrustN / 1000.0:F1} kN 一致";
                }
            }

            // ---- ③ 第二重核对：问发动机自己（不覆盖上面的结果） ----
            double p0 = stage.SeaLevelPressureKpa > 0 ? stage.SeaLevelPressureKpa : 101.325;

            bool probed = EngineThrustProbe.TryProbe(vessel, stage.KSPStage, p0, out StageThrustInfo info);

            if (probed && info.SlRatio > 0)
            {
                double probeN = stage.ThrustN * info.SlRatio;
                double used   = stage.ThrustSlN;
                double diff   = Math.Abs(probeN - used) / Math.Max(Math.Abs(probeN), 1.0);

                stage.SlCrossCheck = diff > 0.15
                    ? $"不一致：发动机解算器 {probeN / 1000.0:F1} kN vs 采用 {used / 1000.0:F1} kN（{info.Note}）"
                    : $"一致：发动机解算器 {probeN / 1000.0:F1} kN（{info.Note}）";
            }
            else
            {
                stage.SlCrossCheck = "发动机探测不可用：" + (info != null ? info.Note : "无结果");
            }
        }
    }
}
