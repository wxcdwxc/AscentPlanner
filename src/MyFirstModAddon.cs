using System;
using System.IO;
using KSP.UI.Screens;
using UnityEngine;

namespace MyFirstMod
{
    /// <summary>
    /// 插件入口（Flight 场景）：
    ///  - 工具栏按钮 / F7 开关弹道窗口
    ///  - 窗口位置存到 GameData/AscentPlanner/Plugins/PluginData/settings.cfg
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class MyFirstModAddon : MonoBehaviour
    {
        public static MyFirstModAddon Instance { get; private set; }

        private const string ICON_PATH = "AscentPlanner/Icons/icon";

        private ApplicationLauncherButton _button;
        private TrajectoryWindow          _window;
        private TrajectoryPlotWindow      _plotWindow;
        private bool _showUI = true;

        public TrajectoryWindow     Trajectory => _window;
        public TrajectoryPlotWindow Plot       => _plotWindow;

        /// <summary>按 α(t) 剖面跟随（借 MJ 姿态控制器），每物理帧由 FixedUpdate 驱动</summary>
        public readonly AscentFollower Follower = new AscentFollower();

        /// <summary>真实飞行录像（给绘图窗口叠曲线 + 可选写文件）</summary>
        public readonly FlightRecorder Recorder = new FlightRecorder();

        private static string ConfigPath =>
            Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "AscentPlanner", "Plugins", "PluginData", "settings.cfg");

        private void Awake()
        {
            Instance   = this;
            _window    = new TrajectoryWindow();
            _plotWindow = new TrajectoryPlotWindow();
            Load();
        }

        private void Start()
        {
            GameEvents.onGUIApplicationLauncherReady.Add(OnLauncherReady);
            GameEvents.onGUIApplicationLauncherDestroyed.Add(OnLauncherDestroyed);
            GameEvents.onShowUI.Add(OnShowUI);
            GameEvents.onHideUI.Add(OnHideUI);

            if (ApplicationLauncher.Ready) OnLauncherReady();
        }

        private void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(OnLauncherReady);
            GameEvents.onGUIApplicationLauncherDestroyed.Remove(OnLauncherDestroyed);
            GameEvents.onShowUI.Remove(OnShowUI);
            GameEvents.onHideUI.Remove(OnHideUI);

            RemoveButton();
            Follower.Stop();
            Recorder.Disarm();
            Save();

            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F7))
                _window.Enabled = !_window.Enabled;

            if (Input.GetKeyDown(KeyCode.F8))
                _plotWindow.Enabled = !_plotWindow.Enabled;
        }

        private void FixedUpdate()
        {
            Follower.FixedUpdate();
            Recorder.FixedUpdate();
        }

        private void OnGUI()
        {
            if (!_showUI) return;

            _window.Draw();
            _plotWindow.Draw();
        }

        private void OnShowUI() => _showUI = true;

        private void OnHideUI() => _showUI = false;

        // ---- 工具栏 ----

        private void OnLauncherReady()
        {
            if (_button != null || !ApplicationLauncher.Ready) return;

            Texture2D icon = GameDatabase.Instance.GetTexture(ICON_PATH, false);
            if (icon == null)
            {
                Debug.LogWarning($"[MyFirstMod] 找不到图标 {ICON_PATH}，只用 F7 开关窗口");
                return;
            }

            _button = ApplicationLauncher.Instance.AddModApplication(
                () => _window.Enabled = true,
                () => _window.Enabled = false,
                null, null, null, null,
                ApplicationLauncher.AppScenes.FLIGHT | ApplicationLauncher.AppScenes.MAPVIEW,
                icon);
        }

        private void OnLauncherDestroyed()
        {
            _button = null;
        }

        private void RemoveButton()
        {
            if (_button == null) return;
            ApplicationLauncher.Instance.RemoveModApplication(_button);
            _button = null;
        }

        // ---- 设置持久化 ----

        private void Save()
        {
            try
            {
                var node = new ConfigNode("MYFIRSTMOD");
                node.AddValue("windowX", _window.WindowRect.x);
                node.AddValue("windowY", _window.WindowRect.y);
                node.AddValue("plotX",   _plotWindow.WindowRect.x);
                node.AddValue("plotY",   _plotWindow.WindowRect.y);
                node.AddValue("plotOn",  _plotWindow.Enabled);
                _window.SaveTo(node);

                Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath) ?? ".");
                node.Save(ConfigPath);
            }
            catch (Exception e)
            {
                Debug.LogError($"[MyFirstMod] 保存设置失败: {e}");
            }
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(ConfigPath)) return;

                ConfigNode node = ConfigNode.Load(ConfigPath);
                if (node == null) return;

                string x = node.GetValue("windowX");
                string y = node.GetValue("windowY");

                if (x != null && y != null)
                {
                    Rect rect = _window.WindowRect;
                    rect.x = float.Parse(x, System.Globalization.CultureInfo.InvariantCulture);
                    rect.y = float.Parse(y, System.Globalization.CultureInfo.InvariantCulture);
                    _window.WindowRect = rect;
                }

                string px = node.GetValue("plotX");
                string py = node.GetValue("plotY");

                if (px != null && py != null)
                {
                    Rect rect = _plotWindow.WindowRect;
                    rect.x = float.Parse(px, System.Globalization.CultureInfo.InvariantCulture);
                    rect.y = float.Parse(py, System.Globalization.CultureInfo.InvariantCulture);
                    _plotWindow.WindowRect = rect;
                }

                _window.LoadFrom(node);

                if (node.GetValue("plotOn") == "True")
                    _plotWindow.Enabled = true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[MyFirstMod] 读取设置失败，用默认值: {e}");
            }
        }
    }
}
