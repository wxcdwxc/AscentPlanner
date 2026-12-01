using System.Globalization;
using UnityEngine;

namespace MyFirstMod
{
    /// <summary>
    /// 第二个窗口：演示「主窗口 + 设置子窗口」的开关方式和参数持久化。
    /// MJ 里就是 "Ascent Settings" / "PVG Settings" 那两个勾选框干的事。
    /// </summary>
    public class SettingsWindow : DisplayModule
    {
        private readonly EditableDouble _refreshRate = new EditableDouble(10);
        private readonly EditableDouble _scale       = new EditableDouble(1.0);

        public bool ShowAdvanced;

        public SettingsWindow()
        {
            WindowRect = new Rect(575f, 130f, 260f, 30f);
        }

        public override string GetName() => "MyFirstMod · 设置";

        protected override void WindowGUI(int windowID)
        {
            GUILayout.BeginVertical();

            GUILayout.BeginVertical(GUI.skin.box);
            GuiUtils.SimpleTextBox("刷新频率:", _refreshRate, "Hz", 40);
            GuiUtils.SimpleTextBox("界面缩放:", _scale, "x", 40);

            if (_refreshRate.Val < 1) _refreshRate.Val = 1;
            if (_refreshRate.Val > 60) _refreshRate.Val = 60;

            ShowAdvanced = GUILayout.Toggle(ShowAdvanced, "显示高级选项");
            GUILayout.EndVertical();

            if (ShowAdvanced)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.Label("这里放那些不想让新手看见的参数");
                GUILayout.Label($"场景: {HighLogic.LoadedScene}");
                GUILayout.Label($"插件版本: {typeof(SettingsWindow).Assembly.GetName().Version}");
                GUILayout.EndVertical();
            }

            if (GUILayout.Button("关闭"))
                Enabled = false;

            GUILayout.EndVertical();
        }

        public void Save(ConfigNode node)
        {
            node.AddValue("setX",        WindowRect.x);
            node.AddValue("setY",        WindowRect.y);
            node.AddValue("refreshRate", _refreshRate.Val);
            node.AddValue("scale",       _scale.Val);
            node.AddValue("advanced",    ShowAdvanced);
        }

        public void Load(ConfigNode node)
        {
            if (node.HasValue("setX")) WindowRect.x = float.Parse(node.GetValue("setX"), CultureInfo.InvariantCulture);
            if (node.HasValue("setY")) WindowRect.y = float.Parse(node.GetValue("setY"), CultureInfo.InvariantCulture);
            if (node.HasValue("refreshRate"))
                _refreshRate.Val = double.Parse(node.GetValue("refreshRate"), CultureInfo.InvariantCulture);
            if (node.HasValue("scale"))
                _scale.Val = double.Parse(node.GetValue("scale"), CultureInfo.InvariantCulture);
            if (node.HasValue("advanced"))
                ShowAdvanced = bool.Parse(node.GetValue("advanced"));
        }
    }
}
