using System;
using System.Collections.Generic;

namespace MyFirstMod
{
    public struct AscentSample
    {
        public double      T;
        public AscentState State;
    }

    /// <summary>
    /// 弹道积分器：自带定步长 RK4。
    ///
    /// 注意：这里**不依赖任何第三方数学库**。KSP 1.12 的运行时里没有
    /// System.Numerics / System.Runtime.Serialization 这两个程序集，
    /// 引用 MathNet.Numerics 会导致整个插件加载失败，所以 RK4 自己实现（也就 20 行）。
    /// </summary>
    public static class AscentSolver
    {
        /// <summary>从 t=0 积分到 tEnd，steps 为步数（步长 = tEnd/steps）</summary>
        public static List<AscentSample> Solve(AscentInputs inputs, double tEnd, int steps)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            if (!inputs.Captured) throw new InvalidOperationException("AscentInputs 还没从 MJ 捕获数据");
            if (tEnd <= 0) throw new ArgumentOutOfRangeException(nameof(tEnd));
            if (steps < 1) steps = 1;

            double dt = tEnd / steps;
            double t  = 0.0;
            double[] y = AscentState.Initial(inputs.Mass0Kg).ToArray();

            var samples = new List<AscentSample>(steps + 1)
            {
                new AscentSample { T = 0.0, State = AscentState.FromArray(y) }
            };

            for (int i = 1; i <= steps; i++)
            {
                y = Rk4Step(t, y, dt, inputs);
                t = i * dt;
                samples.Add(new AscentSample { T = t, State = AscentState.FromArray(y) });
            }

            return samples;
        }

        /// <summary>积分到"关机 + extraTime 秒"，便于观察关机后的惯性段</summary>
        public static List<AscentSample> SolveUntilBurnout(AscentInputs inputs, int stepsPerSecond = 20, double extraTime = 30.0)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));

            double tEnd = Math.Max(inputs.BurnTimeS, 1.0) + Math.Max(extraTime, 0.0);
            int    steps = Math.Max(1, (int)Math.Round(tEnd * stepsPerSecond));
            return Solve(inputs, tEnd, steps);
        }

        /// <summary>
        /// 多级积分（助推器 + 芯级）：
        /// 每级用自己的推力/秒耗量积分到该级燃烧结束，级间分离时把质量切成下一级的点火质量。
        /// </summary>
        public static List<AscentSample> SolvePlan(AscentPlan plan, int stepsPerSecond = 20)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (!plan.Captured || plan.Stages.Count == 0)
                throw new InvalidOperationException("AscentPlan 还没有从 MJ 捕获数据");

            var samples = new List<AscentSample>();
            double t    = 0.0;
            double[] y  = AscentState.Initial(plan.Stages[0].Mass0Kg).ToArray();

            samples.Add(new AscentSample { T = 0.0, State = AscentState.FromArray(y) });

            for (int i = 0; i < plan.Stages.Count; i++)
            {
                AscentInputs stage = plan.Stages[i];

                // 记下这一级的点火时刻：RHS 用 t − StageStartTimeS 判断是否还在燃烧
                stage.StageStartTimeS = t;

                int    steps = Math.Max(1, (int)Math.Round(Math.Max(stage.BurnTimeS, 0.0) * stepsPerSecond));
                double dt    = stage.BurnTimeS / steps;

                for (int k = 0; k < steps; k++)
                {
                    y = Rk4Step(t, y, dt, stage);
                    t += dt;
                    samples.Add(new AscentSample { T = t, State = AscentState.FromArray(y) });
                }

                if (i + 1 < plan.Stages.Count)
                    y[4] = plan.Stages[i + 1].Mass0Kg;   // 级间分离：丢掉助推器，质量跳到芯级点火质量
            }

            return samples;
        }

        /// <summary>
        /// 单步 RK4，供协程分帧积分用（每帧走一小批步，界面不卡死）。
        /// 攻角在每个子步按当时的 t 重新取，所以程序角变化再快也不会失真。
        /// </summary>
        public static double[] Rk4Step(double t, double[] y, double dt, AscentInputs p)
        {
            double[] k1 = AscentDynamics.Derivatives(t, y, p.AlphaRad(t), p);

            double[] y2 = AddScaled(y, k1, dt * 0.5);
            double[] k2 = AscentDynamics.Derivatives(t + dt * 0.5, y2, p.AlphaRad(t + dt * 0.5), p);

            double[] y3 = AddScaled(y, k2, dt * 0.5);
            double[] k3 = AscentDynamics.Derivatives(t + dt * 0.5, y3, p.AlphaRad(t + dt * 0.5), p);

            double[] y4 = AddScaled(y, k3, dt);
            double[] k4 = AscentDynamics.Derivatives(t + dt, y4, p.AlphaRad(t + dt), p);

            var yn = new double[y.Length];
            for (int i = 0; i < y.Length; i++)
                yn[i] = y[i] + dt / 6.0 * (k1[i] + 2.0 * k2[i] + 2.0 * k3[i] + k4[i]);

            return yn;
        }

        private static double[] AddScaled(double[] y, double[] dy, double h)
        {
            var result = new double[y.Length];
            for (int i = 0; i < y.Length; i++)
                result[i] = y[i] + dy[i] * h;
            return result;
        }
    }
}
