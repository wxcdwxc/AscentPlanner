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
