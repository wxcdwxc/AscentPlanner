using UnityEngine;

namespace MyFirstMod
{
    /// <summary>
    /// MJ 风格窗口基类，等价于 MechJeb2/DisplayModule.cs 的最小版本。
    ///
    /// 约定：
    ///  - 每个窗口一个固定 WindowID（GUILayout.Window 用它做拖拽 / 焦点识别）
    ///  - 子类只实现 GetName() 和 WindowGUI()，显隐、位置、拖拽、贴边都由基类包了
    ///  - 内容一律用 GUILayout 排，别混用 GUI.Button + GUILayout.Button，否则布局会乱
    ///  - Unity 的 IMGUI 不会自动拖窗口，必须自己调 GUI.DragWindow()，这里只在标题栏区域拖
    /// </summary>
    public abstract class DisplayModule
    {
        private static int _nextWindowId = 1000;

        public readonly int WindowID = _nextWindowId++;

        public bool Enabled;

        /// <summary>窗口矩形（屏幕坐标，左上原点）。拖拽结果会被 GUILayout.Window 回写到这里</summary>
        public Rect WindowRect = new Rect(260f, 120f, 275f, 30f);

        /// <summary>自动高度：窗口高度交给 layout，避免内容变化时留白</summary>
        public bool AutoHeight = true;

        private GUI.WindowFunction _windowFunction;

        public abstract string GetName();

        protected abstract void WindowGUI(int windowID);

        /// <summary>每帧由 OnGUI 调用</summary>
        public void Draw()
        {
            if (!Enabled) return;

            if (_windowFunction == null) _windowFunction = DrawWindow;
            WindowRect = GUILayout.Window(WindowID, WindowRect, _windowFunction, GetName());
        }

        private void DrawWindow(int windowID)
        {
            WindowGUI(windowID);
            GUI.DragWindow(new Rect(0f, 0f, 10000f, 20f)); // 只有标题栏能拖
            ClampToScreen();
        }

        private void ClampToScreen()
        {
            WindowRect.x = Mathf.Clamp(WindowRect.x, 0f, Mathf.Max(0f, Screen.width  - WindowRect.width));
            WindowRect.y = Mathf.Clamp(WindowRect.y, 0f, Mathf.Max(0f, Screen.height - 40f));
        }
    }
}
