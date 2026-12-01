using System;
using MuMech;
using UnityEngine;

namespace MyFirstMod
{
    /// <summary>
    /// 按弹道算出来的**俯仰角剖面**控制姿态——只借 MJ 的姿态控制器，不写 PID。
    ///
    /// 剖面来源：计算弹道时每 0.1 s 存一个 pitch = 速度倾角 θ + 设定攻角 α（见 <see cref="TrajectoryRun.PitchDeg"/>）。
    ///
    /// 飞行分三段：
    ///   1. t &lt; 第一段转向开始：pitch 固定 90°（竖直），heading 固定 90°（向东）；
    ///   2. 到第二段转向开始之前：pitch 跟剖面插值，heading 仍固定 90°；
    ///   3. 第二段转向开始之后：pitch 仍跟剖面，heading 改为跟随**速度向量的方位角**。
    ///
    /// 目标方向向量（和 MJ 自动发射同一约定，heading 90 = 正东）：
    ///     hdgVec = sin(heading)·east + cos(heading)·north
    ///     dir    = sin(pitch)·up    + cos(pitch)·hdgVec
    /// pitch = 90 时自然退化成竖直向上，三段共用一条式子。
    /// </summary>
    public sealed class AscentFollower
    {
        private MechJebCore   _core;
        private Vessel        _vessel;
        private object        _controller;
        private TrajectoryRun _run;

        // ---- 用 MJ StageStats 反推模型时间（和 MJ 的 dV 窗口同一套刷新节奏）----
        private const double RefreshSeconds = 0.1;   // MJ 的自定义信息窗口默认也是 10 Hz

        private double  _refreshStamp;
        private double  _sampleStamp;
        private double  _remainingSample;
        private bool    _haveSample;
        private double  _remainingNow;

        public bool   Active { get; private set; }
        public string Status = "未跟随";

        /// <summary>上一帧的指向误差（度），给 UI 看</summary>
        public double LastErrorDeg { get; private set; } = double.NaN;

        public bool Start(Vessel vessel, TrajectoryRun run, object controller, out string error)
        {
            error = string.Empty;

            if (Active) Stop();

            if (vessel == null) { error = "没有飞行器"; return false; }

            if (run == null || run.PitchDeg.Count < 2)
            {
                error = "还没有俯仰角剖面，先算一次弹道";
                return false;
            }

            MechJebCore core = vessel.GetMasterMechJeb();
            if (core == null)
            {
                error = "这艘船没有 MechJeb 部件，借不到姿态控制器";
                return false;
            }

            _vessel     = vessel;
            _core       = core;
            _controller = controller;
            _run        = run;
            Active      = true;
            Status      = "跟随中";

            return true;
        }

        public void Stop()
        {
            if (_core != null && _controller != null)
            {
                try { _core.Attitude.Users.Remove(_controller); }
                catch { /* MJ 没在跑就忽略 */ }
            }

            _core       = null;
            _vessel     = null;
            _controller = null;
            _run        = null;
            Active      = false;
            Status      = "未跟随";
        }

        /// <summary>每个物理帧调用一次</summary>
        public void FixedUpdate()
        {
            if (!Active) return;

            if (_vessel == null || !_vessel.loaded || _vessel.packed)
            {
                Stop();
                return;
            }

            double   t     = AscentTime();                   // 由 MJ 的剩余燃烧时间反推的模型时间
            Vector3d up    = _vessel.upAxis;
            Vector3d east  = _vessel.east;
            Vector3d north = _vessel.north;

            // ---- 到预定飞行时间就收工，把姿态通道交还 ----
            if (_run.BurnoutTime > 0 && t >= _run.BurnoutTime)
            {
                double end = _run.BurnoutTime;
                Stop();
                Status = string.Format("已到预定飞行时间 {0:F1}s，停止跟随（姿态通道已释放）", end);
                return;
            }

            // ---- pitch：转向开始前固定 90°，之后跟剖面 ----
            double pitchDeg;
            string pitchText;

            if (t < _run.TurnStartS)
            {
                pitchDeg  = 90.0;
                pitchText = "垂直";
            }
            else
            {
                pitchDeg  = SamplePitchDeg(t);
                pitchText = string.Format("pitch {0:F1}°", pitchDeg);
            }

            // ---- heading：第二段转向开始前固定向东，之后跟速度方位 ----
            double headingDeg;
            string headingText;

            if (t < _run.SecondTurnStartS)
            {
                headingDeg  = 90.0;
                headingText = "heading 90°";
            }
            else
            {
                headingDeg  = VelocityAzimuthDeg(_vessel, east, north);
                headingText = string.Format("heading {0:F0}°(速度)", headingDeg);
            }

            double hdgRad   = headingDeg * Math.PI / 180.0;
            double pitchRad = Math.PI / 180.0 * Math.Max(-90.0, Math.Min(90.0, pitchDeg));

            Vector3d hdgVec = Math.Sin(hdgRad) * east + Math.Cos(hdgRad) * north;
            Vector3d dir    = Math.Sin(pitchRad) * up + Math.Cos(pitchRad) * hdgVec;

            // 和 MJ 自动发射一样的接法：给方向向量 + 三个轴都控
            _core.Attitude.attitudeTo(dir, AttitudeReference.INERTIAL_COT, _controller);
            _core.Attitude.SetActuationControl(true, true, true);
            _core.Attitude.SetAxisControl(true, true, true);

            LastErrorDeg = Vector3d.Angle(_vessel.GetTransform().up, dir);

            Status = string.Format("t {0:F1}s（剩余 {1:F1}s）  {2}  {3}  指向误差 {4:F2}°",
                                   t, _remainingNow, pitchText, headingText, LastErrorDeg);
        }

        /// <summary>
        /// 模型时间 t = BurnoutTime − 剩余燃烧时间。
        ///
        /// 剩余燃烧时间来自 MJ 的 StageStats（和它 dV 窗口用的是同一份数据、同一个刷新节奏）：
        ///   · 每 0.1 s 调一次 <c>RequestUpdate()</c>（MJ 的自定义信息窗口默认也是 10 Hz，
        ///     而 MJ 内部还有 100 ms 节流，所以不会真的每次都跑仿真）；
        ///   · 两次刷新之间用 missionTime 做线性外推 —— 同一级里剩余时间是 1 s/s 递减，
        ///     外推是精确的，所以每帧都能拿到平滑的 t，只花一次减法。
        /// 这样点火滞后 / launchTime 不准都不会传导到 t 上：燃料烧了多少就是多少。
        /// </summary>
        private double AscentTime()
        {
            double now = _vessel.missionTime;

            if (!_haveSample || now - _refreshStamp >= RefreshSeconds)
            {
                if (TryReadRemaining(out double remaining))
                {
                    _remainingSample = remaining;
                    _sampleStamp     = now;
                    _haveSample      = true;
                }

                _refreshStamp = now;
            }

            // 还没拿到 MJ 的数据就先按 MET 顶着
            if (!_haveSample)
            {
                _remainingNow = _run.BurnoutTime - now;

                return Clamp(now, 0.0, _run.BurnoutTime);
            }

            _remainingNow = _remainingSample - (now - _sampleStamp);

            return Clamp(_run.BurnoutTime - _remainingNow, 0.0, _run.BurnoutTime);
        }

        /// <summary>累加 MJ 里属于这次上升段的剩余燃烧时间（当前级 + 后续级）</summary>
        private bool TryReadRemaining(out double remaining)
        {
            remaining = 0.0;

            var stats = _core.StageStats;
            if (stats == null) return false;

            stats.RequestUpdate();          // = GetResults() + TryStartSimulation()，内部 100 ms 节流

            var vac = stats.VacStats;
            if (vac == null || vac.Count == 0) return false;

            bool any = false;

            for (int i = 0; i < vac.Count; i++)
            {
                // 只算上升段内的分级，别把上面级也算进来
                if (_run.LastKspStage > 0 && vac[i].KSPStage < _run.LastKspStage) continue;

                remaining += vac[i].DeltaTime;
                any        = true;
            }

            return any;
        }

        private static double Clamp(double value, double lo, double hi) =>
            value < lo ? lo : value > hi ? hi : value;

        /// <summary>从离散剖面里按时间线性插值取 pitch（度）</summary>
        private double SamplePitchDeg(double t)
        {
            var list = _run.PitchDeg;

            if (list.Count == 0) return 90.0;

            double step = _run.StepSeconds > 0 ? _run.StepSeconds : 0.1;
            double x    = t / step;

            if (x <= 0) return list[0];
            if (x >= list.Count - 1) return list[list.Count - 1];

            int    i = (int)x;
            double f = x - i;

            return list[i] * (1.0 - f) + list[i + 1] * f;
        }

        /// <summary>速度向量在水平面的方位角（度，90 = 正东）；接近竖直时退回 90°</summary>
        private static double VelocityAzimuthDeg(Vessel vessel, Vector3d east, Vector3d north)
        {
            Vector3d v = vessel.srf_velocity;

            double e = Vector3d.Dot(v, east);
            double n = Vector3d.Dot(v, north);

            if (Math.Abs(e) < 1e-6 && Math.Abs(n) < 1e-6) return 90.0;

            double deg = Math.Atan2(e, n) * 180.0 / Math.PI;

            return deg < 0 ? deg + 360.0 : deg;
        }
    }
}
