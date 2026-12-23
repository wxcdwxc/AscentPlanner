using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace MyFirstMod
{
    /// <summary>
    /// 真实飞行录像：起飞后每 0.1 s 记一个点（高度 / downrange / 速度 / 速度倾角 / 攻角 / 动压），
    /// 一直到"飞行时间 &gt; 上升段总时间"为止。
    ///
    /// 数据给 <see cref="TrajectoryPlotWindow"/> 叠在参考弹道上对比；勾了"输出调试文件"时
    /// 同时写一份 CSV 到 GameData/AscentPlanner/Plugins/PluginData/TrajectoryDebug/flight_*.csv，方便事后对比。
    ///
    /// 判断点火/离地用 KSP 的 situation + LiftedOff()，时间用 missionTime（自起飞）。
    /// </summary>
    public sealed class FlightRecorder
    {
        public struct Sample
        {
            public double T;        // 自起飞 s
            public double H;        // 高度（ASL）m
            public double X;        // downrange m（按水平速度累加）
            public double V;        // 速度（相对地面）m/s
            public double ThetaDeg; // 速度倾角 °
            public double AlphaDeg; // 攻角 °（抬头为正）
            public double Q;        // 动压 Pa
        }

        private const double SAMPLE_INTERVAL = 0.1;

        public readonly List<Sample> Samples = new List<Sample>();

        /// <summary>采样点数量，绘图窗口用它判断"要不要重画"</summary>
        public int Version => Samples.Count;

        public bool Armed    { get; private set; }
        public bool Started  { get; private set; }
        public bool Finished { get; private set; }

        public string Status = "未录像";

        private Vessel  _vessel;
        private double  _ascentTime;
        private double  _accumulator;
        private double  _downrange;
        private double  _startTime;      // 真正离地那一刻的 missionTime（发射台上等待的时间不算）

        // ---- 文件输出 ----
        private bool          _writeFile;
        private StreamWriter  _writer;
        private string        _filePath = "";
        private readonly StringBuilder _line = new StringBuilder(128);

        // ---------------------------------------------------------------- 控制

        /// <summary>每次算完弹道后调用：武装录像器，等起飞</summary>
        public void Arm(Vessel vessel, double ascentTimeS, bool writeFile)
        {
            Disarm();

            _vessel       = vessel;
            _ascentTime   = ascentTimeS > 0 ? ascentTimeS : double.MaxValue;
            _accumulator  = 0.0;
            _downrange    = 0.0;
            _writeFile    = writeFile;
            Armed         = true;
            Started       = false;
            Finished      = false;
            Samples.Clear();

            Status = "等待起飞";

            if (_writeFile) OpenFile();
        }

        public void Disarm()
        {
            Armed    = false;
            Started  = false;
            Status   = "未录像";
            _vessel  = null;

            CloseFile();
        }

        /// <summary>离地判断（不依赖 MJ 的扩展方法）：不是预发射/着地状态，且有向上的速度</summary>
        private static bool HasLiftedOff(Vessel vessel)
        {
            if (vessel.Landed || vessel.Splashed) return false;
            if (vessel.situation == Vessel.Situations.PRELAUNCH) return false;

            return vessel.verticalSpeed > 0.5 ||
                   vessel.situation == Vessel.Situations.FLYING ||
                   vessel.situation == Vessel.Situations.SUB_ORBITAL ||
                   vessel.situation == Vessel.Situations.ORBITING;
        }

        /// <summary>每个物理帧调用一次</summary>
        public void FixedUpdate()
        {
            if (!Armed || Finished) return;

            Vessel vessel = _vessel;

            if (vessel == null || !vessel.loaded || FlightGlobals.ActiveVessel != vessel)
            {
                Disarm();
                return;
            }

            // 打包/暂停/时间加速：只是这一帧不采，别把武装状态丢掉
            if (vessel.packed) return;

            if (!Started)
            {
                if (!HasLiftedOff(vessel)) return;

                Started    = true;
                _startTime = vessel.missionTime;      // 零点 = 离地时刻，发射台上的等待不计入
                TakeSample(vessel, 0.0);
                Status = "录像中";
                return;
            }

            double dt = (double)TimeWarp.fixedDeltaTime;
            _accumulator += dt;

            if (_accumulator < SAMPLE_INTERVAL) return;

            _accumulator = 0.0;
            double t = vessel.missionTime - _startTime;

            TakeSample(vessel, t);

            if (t >= _ascentTime)
            {
                Finished = true;
                Status   = $"录像结束（{Samples.Count} 点，t={t:F1}s）";
                CloseFile();
            }
        }

        // ---------------------------------------------------------------- 采样

        private void TakeSample(Vessel vessel, double t)
        {
            if (Samples.Count > 0)
            {
                Sample last = Samples[Samples.Count - 1];
                double dt = t - last.T;
                if (dt > 0)
                    _downrange += vessel.horizontalSrfSpeed * dt;
            }

            double vertical   = vessel.verticalSpeed;
            double horizontal = vessel.horizontalSrfSpeed;
            double theta      = Math.Atan2(vertical, horizontal) * 180.0 / Math.PI;

            var sample = new Sample
            {
                T        = t,
                H        = vessel.altitude,
                X        = _downrange,
                V        = vessel.srfSpeed,
                ThetaDeg = theta,
                AlphaDeg = AngleOfAttack(vessel) * 180.0 / Math.PI,
                Q        = vessel.dynamicPressurekPa * 1000.0
            };

            Samples.Add(sample);
            WriteLine(sample);
        }

        /// <summary>
        /// 机体轴相对速度的夹角（抬头为正）：把我们积分的 α 定义在飞行数据上复现
        ///     α = atan2(垂直分量, 沿速度分量)，符号按"机头是否偏向当地上方"
        /// </summary>
        private static double AngleOfAttack(Vessel vessel)
        {
            Vector3d v = vessel.srf_velocity;

            if (v.magnitude < 1e-3) return 0.0;

            Vector3d vHat = v.normalized;
            Vector3d nose = vessel.GetTransform().up;

            double along = Vector3d.Dot(nose, vHat);
            Vector3d perp = nose - along * vHat;

            double sign = Vector3d.Dot(perp, vessel.upAxis) >= 0 ? 1.0 : -1.0;

            return Math.Atan2(perp.magnitude, along) * sign;
        }

        // ---------------------------------------------------------------- 文件

        private void OpenFile()
        {
            try
            {
                string dir = Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "AscentPlanner",
                                          "Plugins", "PluginData", TrajectoryDebugLog.FolderName);
                Directory.CreateDirectory(dir);

                _filePath = Path.Combine(dir,
                    "flight_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".csv");

                _writer = new StreamWriter(_filePath, false, new UTF8Encoding(true)) { AutoFlush = false };

                _writer.WriteLine("# MyFirstMod 真实飞行轨迹");
                _writer.WriteLine("# 生成时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                _writer.WriteLine("# 采样: 每 0.1 s 一个点，起飞开始，飞行时间 > 上升段总时间后停止");
                _writer.WriteLine("# 单位: 时间 s、长度 m、速度 m/s、角度 °、动压 Pa");
                _writer.WriteLine("met_s,h_m,x_m,v_ms,theta_deg,alpha_deg,q_Pa");
            }
            catch (Exception e)
            {
                _writer   = null;
                _writeFile = false;
                Status    = "录像文件打不开：" + e.Message;
            }
        }

        private void WriteLine(Sample s)
        {
            if (_writer == null) return;

            try
            {
                _line.Length = 0;
                _line.Append(s.T.ToString("F3", CultureInfo.InvariantCulture)).Append(',');
                _line.Append(s.H.ToString("F2", CultureInfo.InvariantCulture)).Append(',');
                _line.Append(s.X.ToString("F2", CultureInfo.InvariantCulture)).Append(',');
                _line.Append(s.V.ToString("F3", CultureInfo.InvariantCulture)).Append(',');
                _line.Append(s.ThetaDeg.ToString("F3", CultureInfo.InvariantCulture)).Append(',');
                _line.Append(s.AlphaDeg.ToString("F4", CultureInfo.InvariantCulture)).Append(',');
                _line.Append(s.Q.ToString("F2", CultureInfo.InvariantCulture));

                _writer.WriteLine(_line.ToString());

                if (Samples.Count % 20 == 0) _writer.Flush();
            }
            catch
            {
                // 写盘失败不影响飞行，静默关掉
                CloseFile();
            }
        }

        private void CloseFile()
        {
            if (_writer == null) return;

            try
            {
                _writer.Flush();
                _writer.Dispose();
            }
            catch
            {
                // 忽略
            }

            _writer = null;

            if (!string.IsNullOrEmpty(_filePath))
                UnityEngine.Debug.Log("[MyFirstMod] 真实轨迹: " + _filePath);

            _filePath = "";
        }
    }
}
