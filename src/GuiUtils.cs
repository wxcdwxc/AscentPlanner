using UnityEngine;

namespace MyFirstMod
{
    /// <summary>
    /// IMGUI 小工具集：彩色 Label、SimpleTextBox。
    /// 注意：GUIStyle 必须在 OnGUI 里创建（GUI.skin 只在 OnGUI 有效），所以这里做懒加载缓存。
    /// </summary>
    public static class GuiUtils
    {
        private static GUIStyle _yellow, _orange, _green;

        public static GUIStyle YellowLabel => _yellow ??= MakeLabel(Color.yellow);
        public static GUIStyle OrangeLabel => _orange ??= MakeLabel(new Color(1f, 0.6f, 0f));
        public static GUIStyle GreenLabel    => _green ??= MakeLabel(Color.green);

        private static GUIStyle MakeLabel(Color color) =>
            new GUIStyle(GUI.skin.label) { normal = { textColor = color } };

        /// <summary>左标签 + 输入框 + 右单位，和 MJ 的 "目标近拱点 [ 100 ] km" 一样</summary>
        public static void SimpleTextBox(string leftLabel, EditableDouble value, string rightLabel = "",
            int width = 60, GUIStyle labelStyle = null)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(leftLabel, labelStyle ?? GUI.skin.label, GUILayout.ExpandWidth(true));
            value.Text = GUILayout.TextField(value.Text, GUILayout.Width(width));
            if (!string.IsNullOrEmpty(rightLabel))
                GUILayout.Label(rightLabel, GUILayout.Width(26));
            GUILayout.EndHorizontal();
        }

    }
}
