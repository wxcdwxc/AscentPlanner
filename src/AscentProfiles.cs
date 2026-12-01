using System;

namespace MyFirstMod
{
    /// <summary>攻角程序（弧度）</summary>
    public static class AscentProfiles
    {
        /// <summary>
        /// 转向程序：
        ///     alpha(t) = 0                                    , t &lt; t0
        ///     alpha(t) = 4 * alphaMax * e^(-k*u) * (e^(-k*u) - 1), t &gt;= t0,  u = t - t0
        ///
        /// 形状：t0 时刻从 0 平滑开始，先压头（负攻角）再回 0。
        /// 令 x = e^(-k*u)，则 alpha = 4*alphaMax*x*(x-1)，在 x = 0.5 处取极小值：
        ///     alpha_min = 4*alphaMax*0.5*(-0.5) = -alphaMax
        /// 也就是 |alpha| 的最大值正好等于 alphaMax，出现在 u = ln2/k 处。
        /// </summary>
        public static Func<double, double> Turn(double alphaMaxRad, double k, double turnStartS)
        {
            return t =>
            {
                if (t < turnStartS) return 0.0;

                double u = t - turnStartS;
                double e = Math.Exp(-k * u);
                return 4.0 * alphaMaxRad * e * (e - 1.0);
            };
        }

        /// <summary>
        /// 第二阶段转向：
        ///     f2(t) = alphaMax2 * (cos(2*pi/T * (t - tStart)) - 1) / 2      , tStart &lt;= t &lt;= tEnd
        ///     f2(t) = 0                                                     , 其它
        /// 其中 T = tEnd - tStart。形状是先压头到 -alphaMax2（t 居中时），再回到 0，
        /// 即一次完整的余弦压头-回中。tStart / tEnd 允许超出总飞行时间，超出的部分自然取不到。
        /// </summary>
        public static Func<double, double> SecondTurn(double alphaMax2Rad, double tStart, double tEnd)
        {
            return t =>
            {
                double T = tEnd - tStart;

                if (T <= 0 || t < tStart || t > tEnd) return 0.0;

                return alphaMax2Rad * (Math.Cos(2.0 * Math.PI / T * (t - tStart)) - 1.0) / 2.0;
            };
        }

        /// <summary>两段转向叠加：先 <see cref="Turn"/>，再在 [tStart, tEnd] 上加 <see cref="SecondTurn"/></summary>
        public static Func<double, double> TwoStage(double alphaMaxRad, double k, double turnStartS,
                                                    double alphaMax2Rad, double tStart, double tEnd)
        {
            Func<double, double> first  = Turn(alphaMaxRad, k, turnStartS);
            Func<double, double> second = SecondTurn(alphaMax2Rad, tStart, tEnd);

            return t => first(t) + second(t);
        }

        /// <summary>恒定攻角</summary>
        public static Func<double, double> Constant(double alphaRad) => _ => alphaRad;

        /// <summary>不转向</summary>
        public static Func<double, double> Zero => _ => 0.0;
    }
}
