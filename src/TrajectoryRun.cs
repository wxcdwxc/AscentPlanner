using System;
using System.Collections.Generic;

namespace MyFirstMod
{
    /// <summary>绘图用采样点：状态 + 该时刻的动压与攻角</summary>
    public struct PlotSample
    {
        public double      T;        // 全局时间 s
        public AscentState State;
        public double      Q;        // 动压 Pa（取不到时 NaN）
        public double      AlphaDeg; // 攻角 °（取不到时 NaN）
    }

    /// <summary>
    /// 一次弹道计算的"结果包"：给绘图窗口用的采样点 + 几个关键时刻。
    ///
    /// 采样是每 <see cref="TrajectoryWindow.SAMPLE_EVERY"/> 步记一个（默认 1 s 一个点），
    /// 一段 3 分钟的上升段也就两三百个点，画图足够、也不占内存。
    /// </summary>
    public sealed class TrajectoryRun
    {
        /// <summary>按时间升序的采样（T 为全局时间 s）</summary>
        public readonly List<PlotSample> Samples = new List<PlotSample>();

        public int    StageCount = 1;
        public string Source     = "";

        /// <summary>第一段转向的开始时间（s，自起飞）；跟随时之前一律竖直向上（pitch 90）</summary>
        public double TurnStartS;

        /// <summary>
        /// 上升段最后一个分级的 KSP 级号。飞行中从 MJ 的 VacStats 累加剩余燃烧时间时，
        /// 只算 KSPStage ≥ 这个值的段，避免把上面级也算进来。
        /// </summary>
        public int LastKspStage;

        /// <summary>第二段转向的开始时间（s，自起飞）；之后 heading 改为跟随速度方位</summary>
        public double SecondTurnStartS;

        /// <summary>
        /// 俯仰角剖面（度），下标 i 对应 t = i × <see cref="StepSeconds"/>。
        /// 值 = 该时刻弹道的速度倾角 θ + 设定的攻角 α，也就是机头应该指着的高度角。
        /// </summary>
        public readonly List<double> PitchDeg = new List<double>();

        /// <summary>俯仰角剖面的时间步长（s）</summary>
        public double StepSeconds = 0.1;

        /// <summary>第一级关机 / 级间分离（两级时才有意义）</summary>
        public double StageSwitchTime = double.NaN;
        public AscentState StageSwitch;

        /// <summary>最终关机时刻</summary>
        public double BurnoutTime;
        public AscentState Burnout;

        public bool HasSamples => Samples.Count >= 2;

        public double MaxAltitude
        {
            get
            {
                double max = 0;
                for (int i = 0; i < Samples.Count; i++)
                    if (Samples[i].State.H > max) max = Samples[i].State.H;
                return max;
            }
        }

        public double MaxSpeed
        {
            get
            {
                double max = 0;
                for (int i = 0; i < Samples.Count; i++)
                    if (Samples[i].State.V > max) max = Samples[i].State.V;
                return max;
            }
        }

        public double MaxDownrange
        {
            get
            {
                double max = 0;
                for (int i = 0; i < Samples.Count; i++)
                    if (Samples[i].State.X > max) max = Samples[i].State.X;
                return max;
            }
        }

        /// <summary>最大动压（Max-Q）所在的采样下标；没有动压数据时返回 -1</summary>
        public int MaxQIndex
        {
            get
            {
                int    index = -1;
                double best  = 0;

                for (int i = 0; i < Samples.Count; i++)
                {
                    double q = Samples[i].Q;
                    if (double.IsNaN(q)) continue;

                    if (index < 0 || q > best)
                    {
                        best  = q;
                        index = i;
                    }
                }

                return index;
            }
        }
    }
}
