using System.Globalization;
using UnityEngine;

namespace MyFirstMod
{
    /// <summary>
    /// 主窗口：演示 MJ 那套「状态区 + 参数区 + 按钮区」的排版和 10Hz 字符串刷新。
    /// </summary>
    public class MainWindow : DisplayModule
    {
        private const float REFRESH_INTERVAL = 0.1f; // 10 Hz，跟 MJ 一样，别每帧拼字符串

        private readonly EditableDouble _targetAltitude = new EditableDouble(100);
        private readonly EditableDouble _countdown      = new EditableDouble(11);

        private bool _autoWarp = true;
        private bool _showDebug;

        private string _altitude, _speed, _vertSpeed, _inclination, _mass, _situation, _twr;

        private float _lastRefresh;

        /// <summary>由 Addon 注入，用来从主窗口打开试验窗口</summary>
        public StageAeroWindow StageAero;

        public MainWindow()
        {
            WindowRect = new Rect(280f, 130f, 275f, 30f);
        }

        public override string GetName() => "MyFirstMod · 主窗口";

        protected override void WindowGUI(int windowID)
        {
            UpdateStrings();

            GUILayout.BeginVertical();

            // ---- 状态区 ----
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(_altitude,    GuiUtils.GreenLabel);
            GUILayout.Label(_speed);
            GUILayout.Label(_vertSpeed);
            GUILayout.Label(_twr);
            GUILayout.Label(_inclination);
            GUILayout.Label(_mass);
            GUILayout.Label(_situation,   GuiUtils.YellowLabel);
            GUILayout.EndVertical();

            // ---- 参数区 ----
            GUILayout.BeginVertical(GUI.skin.box);
            GuiUtils.SimpleTextBox("目标高度:", _targetAltitude, "km");
            GuiUtils.ToggledTextBox(ref _autoWarp, "自动倒计时:", _countdown, "s", 40);

            if (_autoWarp && GUILayout.Button("开始倒计时"))
                Debug.Log($"[MyFirstMod] 倒计时 {_countdown.Val:F0}s，目标高度 {_targetAltitude.Val:F0}km");

            _showDebug = GUILayout.Toggle(_showDebug, "显示调试信息");
            GUILayout.EndVertical();

            // ---- 按钮区 ----
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("重置默认值"))
            {
                _targetAltitude.Val = 100;
                _countdown.Val      = 11;
            }

            if (GUILayout.Button("打印到日志"))
                Debug.Log($"[MyFirstMod] alt={_targetAltitude.Val}, cd={_countdown.Val}, warp={_autoWarp}");
            GUILayout.EndHorizontal();

            if (StageAero != null && GUILayout.Button("打开 分级 / 气动 窗口 (F8)"))
                StageAero.Enabled = true;

            if (_showDebug && FlightGlobals.ActiveVessel != null)
            {
                Vessel v = FlightGlobals.ActiveVessel;
                GUILayout.Label($"vessel: {v.vesselName}  stage: {v.currentStage}");
                GUILayout.Label($"crew: {v.GetCrewCount()}  mass: {v.GetTotalMass():F3} t");
            }

            GUILayout.EndVertical();
        }

        private void UpdateStrings()
        {
            if (Time.realtimeSinceStartup - _lastRefresh < REFRESH_INTERVAL) return;
            _lastRefresh = Time.realtimeSinceStartup;

            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null)
            {
                _altitude = "altitude: --";
                _speed = "speed: --";
                _vertSpeed = "v/speed: --";
                _twr = "TWR: --";
                _inclination = "inc: --";
                _mass = "mass: --";
                _situation = "无飞行器";
                return;
            }

            _altitude    = $"altitude: {v.altitude / 1000.0:F3} km";
            _speed       = $"speed: {v.srfSpeed:F1} m/s";
            _vertSpeed   = $"v/speed: {v.verticalSpeed:F1} m/s";
            _inclination = $"inc: {v.orbit?.inclination:F2}°";
            _mass        = $"mass: {v.GetTotalMass():F2} t";
            _situation   = v.situation.ToString();

            double weight = v.GetTotalMass() * 9.80665;
            _twr = weight > 0 ? $"TWR: {TotalThrust(v) / weight:F2}" : "TWR: --";
        }

        /// <summary>当前点火引擎的合力（Vessel 没有现成的 thrust 字段，自己扫一遍 PartModule）</summary>
        private static double TotalThrust(Vessel v)
        {
            double thrust = 0;
            foreach (Part p in v.parts)
            foreach (PartModule m in p.Modules)
                if (m is ModuleEngines e && e.EngineIgnited && !e.flameout)
                    thrust += e.finalThrust;
            return thrust;
        }

        public void Save(ConfigNode node)
        {
            node.AddValue("mainX", WindowRect.x);
            node.AddValue("mainY", WindowRect.y);
            node.AddValue("targetAltitude", _targetAltitude.Val);
        }

        public void Load(ConfigNode node)
        {
            if (node.HasValue("mainX")) WindowRect.x = float.Parse(node.GetValue("mainX"), CultureInfo.InvariantCulture);
            if (node.HasValue("mainY")) WindowRect.y = float.Parse(node.GetValue("mainY"), CultureInfo.InvariantCulture);
            if (node.HasValue("targetAltitude"))
                _targetAltitude.Val = double.Parse(node.GetValue("targetAltitude"), CultureInfo.InvariantCulture);
        }
    }
}
