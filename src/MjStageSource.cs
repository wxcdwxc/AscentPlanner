using System.Collections.Generic;
using System.Linq;
using MechJebLib.FuelFlowSimulation;
using MuMech;
using UnityEngine;

namespace MyFirstMod
{
    /// <summary>从 MJ 抄过来的一行分级数据（单位：t / s / kN / m/s）</summary>
    public struct StageRow
    {
        public int    KSPStage;
        public double DeltaV;     // 速度增量 m/s（真空）
        public double StartMass;  // 初始质量 t
        public double EndMass;    // 结束质量 t
        public double BurnTime;   // 燃烧时间 s
        public double Isp;        // 比冲 s
        public double VacThrust;  // 真空推力 kN
        public double SlThrust;   // 海平面推力 kN（MJ AtmoStats.Thrust，原版模型算的，RO 上不准）

        // ---- MJ「Δv 统计」窗口里显示的那些量 ----
        public double SlTWR;      // 海平面推重比（窗口里那一列）
        public double VacTWR;     // 真空推重比
        public double SlStartMass;// 对应的 atmo 段的初始质量 t（用来核对是不是同一段）
        public double GeeASL;     // 算 TWR 用的重力倍数
    }

    /// <summary>
    /// MJ 桥：拿 MechJebCore → StageStats → VacStats / AtmoStats。
    /// 注意 MechJebCore 是 PartModule，飞行中通过 vessel.GetMasterMechJeb() 取。
    /// </summary>
    public static class MjStageSource
    {
        public static bool Installed =>
            AssemblyLoader.loadedAssemblies.Any(a => a.name == "MechJeb2");

        /// <summary>
        /// 读全部分级。为了让 "海平面推力" 有意义，这里把 MJ 的模拟条件固定成
        /// LiveSLT=false / AltSLT=0（海平面）；飞行中 MJ 的 Mach 会用 Vessel.mach，无法改。
        /// </summary>
        public static bool TryRead(Vessel vessel, out List<StageRow> rows, out string message)
        {
            return TryRead(vessel, out rows, out message, out _);
        }

        /// <summary>
        /// 同 <see cref="TryRead(Vessel,out List{StageRow},out string)"/>，额外告诉调用方
        /// "只是还没算完（可以等几帧重试）" 还是 "彻底失败"。
        /// </summary>
        public static bool TryRead(Vessel vessel, out List<StageRow> rows, out string message, out bool notReady)
        {
            rows     = new List<StageRow>();
            message  = string.Empty;
            notReady = false;

            if (vessel == null)
            {
                message = "没有飞行器";
                return false;
            }

            MechJebCore core = vessel.GetMasterMechJeb();
            if (core == null)
            {
                message = "本船没有装 MJ 部件（MechJebCore 不存在）";
                return false;
            }

            MechJebModuleStageStats stats = core.StageStats;
            if (stats == null)
            {
                message = "MJ StageStats 模块不可用";
                return false;
            }

            // 固定成海平面静态条件
            stats.LiveSLT = false;
            stats.AltSLT  = 0;
            stats.Mach    = 0;

            // RequestUpdate = GetResults() + TryStartSimulation()，MJ 内部 100ms 节流
            stats.RequestUpdate();

            if (stats.VacStats.Count == 0)
            {
                message  = "MJ 还在算（等几帧）";
                notReady = true;
                return false;
            }

            // MJ 窗口里「海平面推重比」= Thrust / (9.80665 * GeeASL * StartMass)，见 FuelStats.StartTWR
            double geeASL = 1.0;
            try
            {
                if (vessel.mainBody != null && vessel.mainBody.GeeASL > 0)
                    geeASL = vessel.mainBody.GeeASL;
            }
            catch
            {
                // 拿不到就用地球标准重力
            }

            foreach (FuelStats vac in stats.VacStats)
            {
                // 按 KSPStage 配对还不够：MJ 同一级可能拆成好几"段"（推力变化时会切段），
                // 所以再按初始质量挑最接近的那一段，避免拿到相邻/部分段的推力。
                FuelStats sl    = default;
                bool      found = false;
                double    best  = double.MaxValue;

                for (int i = 0; i < stats.AtmoStats.Count; i++)
                {
                    if (stats.AtmoStats[i].KSPStage != vac.KSPStage) continue;

                    double diff = System.Math.Abs(stats.AtmoStats[i].StartMass - vac.StartMass);
                    if (diff >= best) continue;

                    best  = diff;
                    sl    = stats.AtmoStats[i];
                    found = true;
                }

                rows.Add(new StageRow
                {
                    KSPStage  = vac.KSPStage,
                    DeltaV    = vac.DeltaV,
                    StartMass = vac.StartMass,
                    EndMass   = vac.EndMass,
                    BurnTime  = vac.DeltaTime,
                    Isp       = vac.Isp,
                    VacThrust = vac.Thrust,
                    SlThrust  = found ? sl.Thrust : double.NaN, // 海平面行缺失时给 NaN，UI 显示 "--"
                    SlTWR     = found ? sl.StartTWR(geeASL) : double.NaN,
                    VacTWR    = vac.StartTWR(geeASL),
                    SlStartMass = found ? sl.StartMass : double.NaN,
                    GeeASL      = geeASL
                });
            }

            // KSP 的级号是倒序的：最底下、最先点火的那级级号最大。
            // 统一按级号从大到小排序，保证 index 0 一定是"第一个点火"的分级。
            rows.Sort((a, b) => b.KSPStage.CompareTo(a.KSPStage));

            message = $"共 {rows.Count} 个分级";
            return rows.Count > 0;
        }

        /// <summary>
        /// 第一级 = 按点火顺序第一个 Δv &gt; 100 m/s 的分级。
        /// 由于 rows 已按 KSP 级号降序（= 点火顺序）排好，这里就是从上往下扫。
        /// </summary>
        public static int FindFirstStageIndex(List<StageRow> rows, double minDeltaV = 100.0)
        {
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].DeltaV > minDeltaV)
                    return i;
            return -1;
        }
    }
}
