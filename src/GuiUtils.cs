using UnityEngine;

namespace MyFirstMod
{
    /// <summary>
    /// IMGUI 小工具集，对应 MechJeb2/GuiUtils.cs 里最常用的那几个：
    /// 彩色 Label、SimpleTextBox、ToggledTextBox、ButtonTextBox。
    /// 注意：GUIStyle 必须在 OnGUI 里创建（GUI.skin 只在 OnGUI 有效），所以这里做懒加载缓存。
    /// </summary>
    public static class GuiUtils
    {
        private static GUIStyle _yellow, _orange, _red, _green;

        public static GUIStyle YellowLabel => _yellow ??= MakeLabel(Color.yellow);
        public static GUIStyle OrangeLabel => _orange ??= MakeLabel(new Color(1f, 0.6f, 0f));
        public static GUIStyle   RedLabel    => _red ??= MakeLabel(Color.red);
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

        /// <summary>[x] 标签 [ 数值 ] 单位 —— 复选框控制该参数是否生效</summary>
        public static void ToggledTextBox(ref bool toggle, string leftLabel, EditableDouble value,
            string rightLabel = "", int width = 60)
        {
            GUILayout.BeginHorizontal();
            toggle = GUILayout.Toggle(toggle, "", GUILayout.Width(20));
            GUILayout.Label(leftLabel, GUI.skin.label, GUILayout.ExpandWidth(true));
            value.Text = GUILayout.TextField(value.Text, GUILayout.Width(width));
            if (!string.IsNullOrEmpty(rightLabel))
                GUILayout.Label(rightLabel, GUILayout.Width(26));
            GUILayout.EndHorizontal();
        }

        /// <summary>按钮 + 输入框，MJ 用它做 "发射至 LAN [ 0 ] °"</summary>
        public static bool ButtonTextBox(string buttonLabel, EditableDouble value, string rightLabel = "",
            int width = 60)
        {
            bool pressed = false;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(buttonLabel)) pressed = true;
            value.Text = GUILayout.TextField(value.Text, GUILayout.Width(width));
            if (!string.IsNullOrEmpty(rightLabel))
                GUILayout.Label(rightLabel, GUILayout.Width(26));
            GUILayout.EndHorizontal();
            return pressed;
        }

        /// <summary>一整行只有右对齐的按钮</summary>
        public static bool ButtonRight(string label, float width = 120)
        {
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            bool pressed = GUILayout.Button(label, GUILayout.Width(width));
            GUILayout.EndHorizontal();
            return pressed;
        }
    }
}
