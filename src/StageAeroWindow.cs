using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MyFirstMod
{
    /// <summary>
    /// 试验窗口（手动刷新）：
    ///  1) 从 MJ 取全部分级，按 KSP 级号倒序（= 点火顺序）挑出"第一个 Δv &gt; 100 m/s"的分级
    ///  2) 用 FAR 算当前高度、300 m/s、迎角 0 时的气动力，拆成阻力 / 升力
    /// 只有点「更新数据」或窗口刚打开时才计算，不再定时刷新。
    /// </summary>
    public class StageAeroWindow : DisplayModule
    {
        private const float  TEST_SPEED  = 300f;   // m/s
        private const double MIN_DELTA_V = 100.0;  // m/s

        private const float RETRY_WINDOW = 3f;     // MJ 仿真还没出结果时，最多重试这么久
        private const float RETRY_PERIOD = 0.2f;

        private readonly List<StageRow> _rows = new List<StageRow>();

        private StageRow        _stage;
        private bool            _hasStage;
        private string          _stageMessage = "点「更新数据」读取";
        private AeroProbeResult _aero;
        private bool            _hasAero;
        private string          _aeroMessage = "点「更新数据」计算";

        private bool  _needsRefresh = true;   // 窗口第一次画的时候算一次
        private bool  _retrying;
        private float _retryUntil;
        private float _lastRetry;

        public StageAeroWindow()
        {
            WindowRect = new Rect(300f, 330f, 320f, 30f);
        }

        public override string GetName() => "分级 / 气动试验";

        protected override void WindowGUI(int windowID)
        {
            if (_needsRefresh)
            {
                _needsRefresh = false;
                RefreshAll();
            }

            PumpRetry();

            GUILayout.BeginVertical();

            // ---------- 分级 ----------
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("第一级（按点火顺序，Δv > 100 m/s 的第一个）");
            GUILayout.Label(_stageMessage, _hasStage ? GuiUtils.GreenLabel : GuiUtils.YellowLabel);

            if (_hasStage)
            {
                Row("KSP 级号",   _stage.KSPStage.ToString());
                Row("初始质量",   Fmt(_stage.StartMass, "t"));
                Row("结束质量",   Fmt(_stage.EndMass,   "t"));
                Row("燃烧时间",   Fmt(_stage.BurnTime,  "s"));
                Row("比冲",       Fmt(_stage.Isp,       "s"));
                Row("真空推力",   Fmt(_stage.VacThrust, "kN"));
                Row("海平面推力", double.IsNaN(_stage.SlThrust) ? "--" : Fmt(_stage.SlThrust, "kN"));
                Row("速度增量",   Fmt(_stage.DeltaV,    "m/s"), GuiUtils.GreenLabel);
            }

            if (_rows.Count > 0)
                GUILayout.Label("全部 Δv: " + string.Join(" / ", _rows.Select(r => r.DeltaV.ToString("F0"))));
            GUILayout.EndVertical();

            // ---------- 气动 ----------
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label($"FAR 探针（{TEST_SPEED:F0} m/s，迎角 0）");
            GUILayout.Label(_aeroMessage, _hasAero ? GuiUtils.GreenLabel : GuiUtils.YellowLabel);

            if (_hasAero)
            {
                Row("阻力",   Fmt(_aero.Drag, "kN"), GuiUtils.OrangeLabel);
                Row("升力",   Fmt(_aero.Lift, "kN"), GuiUtils.GreenLabel);
                Row("合力",   Fmt(_aero.ForceMag, "kN"));
                Row("高度",   Fmt(_aero.Altitude / 1000.0, "km"));
                Row("Mach",   _aero.Mach.ToString("F2"));
                Row("动压",   Fmt(_aero.DynPressure, "kPa"));
            }
            GUILayout.EndVertical();

            if (GUILayout.Button("更新数据（MJ + FAR）"))
            {
                RefreshAll();
                Debug.Log($"[MyFirstMod] 更新 | {_stageMessage} | dV={(_hasStage ? _stage.DeltaV.ToString("F0") : "-")} | " +
                          $"drag={(_hasAero ? _aero.Drag.ToString("F2") : "-")} kN " +
                          $"lift={(_hasAero ? _aero.Lift.ToString("F2") : "-")} kN");
            }

            GUILayout.EndVertical();
        }

        private static string Fmt(double value, string unit) => $"{value:F2} {unit}";

        private static void Row(string key, string value, GUIStyle valueStyle = null)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(key, GUILayout.Width(95));
            GUILayout.Label(value, valueStyle ?? GUI.skin.label);
            GUILayout.EndHorizontal();
        }

        private void RefreshAll()
        {
            RefreshStage();
            RefreshAero();

            // MJ 的燃油流仿真是异步的，第一批数据可能要几帧才出来 → 短暂重试，不是定时刷新
            _retrying   = !_hasStage;
            _retryUntil = Time.realtimeSinceStartup + RETRY_WINDOW;
            _lastRetry  = Time.realtimeSinceStartup;
        }

        private void PumpRetry()
        {
            if (!_retrying) return;

            float now = Time.realtimeSinceStartup;

            if (now > _retryUntil)
            {
                _retrying = false;
                return;
            }

            if (now - _lastRetry < RETRY_PERIOD) return;

            _lastRetry = now;
            RefreshStage();

            if (_hasStage) _retrying = false;
        }

        private void RefreshStage()
        {
            _rows.Clear();
            _hasStage = false;

            if (!MjStageSource.Installed)
            {
                _stageMessage = "未检测到 MechJeb2";
                _retrying     = false;
                return;
            }

            Vessel vessel = FlightGlobals.ActiveVessel;
            if (!MjStageSource.TryRead(vessel, out List<StageRow> rows, out string message))
            {
                _stageMessage = message;
                return;
            }

            _rows.AddRange(rows);

            int index = MjStageSource.FindFirstStageIndex(_rows, MIN_DELTA_V);
            if (index < 0)
            {
                _stageMessage = $"没有 Δv > {MIN_DELTA_V:F0} m/s 的分级";
                return;
            }

            _stage    = _rows[index];
            _hasStage = true;
            _stageMessage = $"点火顺序第 {index + 1}/{_rows.Count} 个分级（KSP 级号 {_stage.KSPStage}）";
        }

        private void RefreshAero()
        {
            _hasAero = false;

            if (!FarAeroProbe.Installed)
            {
                _aeroMessage = "未检测到 FerramAerospaceResearch";
                return;
            }

            if (!FarAeroProbe.TryCompute(FlightGlobals.ActiveVessel, TEST_SPEED, out AeroProbeResult result, out string message))
            {
                _aeroMessage = message;
                return;
            }

            _aero        = result;
            _hasAero     = true;
            _aeroMessage = "OK";
        }
    }
}
