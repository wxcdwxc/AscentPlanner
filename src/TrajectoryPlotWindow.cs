using System;
using System.Collections.Generic;
using UnityEngine;

namespace MyFirstMod
{
    /// <summary>
    /// 弹道曲线窗口：把 <see cref="TrajectoryWindow"/> 算出来的结果画成图。
    ///
    /// 绘制方式：先在自己的一块 RGBA32 像素缓冲上光栅化（<see cref="PlotBuffer"/> +
    /// <see cref="PlotCanvas"/>，纯 C#、可离线单测），再一次性 <c>GUI.DrawTexture</c> 贴出来。
    /// 坐标刻度文字用 GUI.Label 叠在图上（比往像素里点阵化文字清楚），所以文字大小跟随游戏 UI 缩放。
    /// </summary>
    public class TrajectoryPlotWindow : DisplayModule
    {
        private enum SeriesKind
        {
            HeightDownrange = 0,
            ThetaTime       = 1,
            QTime           = 2,
            AlphaTime       = 3
        }

        // ---- 样式可选值 ----
        private static readonly string[] SeriesNames = { "高度-距离", "倾角-时间", "动压-时间", "攻角-时间" };
        private static readonly string[] ColorNames  = { "白", "黄", "青", "粉" };
        private static readonly string[] WidthNames  = { "细", "中", "粗" };

        private static readonly PlotColor[] LineColors =
        {
            new PlotColor(0xF2, 0xF4, 0xF8),   // 白
            new PlotColor(0xFF, 0xD6, 0x4A),   // 黄
            new PlotColor(0x5B, 0xD9, 0xE8),   // 青
            new PlotColor(0xF0, 0x7A, 0xC8)    // 粉
        };

        private static readonly double[] LineWidths = { 1.3, 2.0, 3.0 };

        private static readonly PlotColor BackgroundColor = new PlotColor(0x16, 0x18, 0x1C);
        private static readonly PlotColor GridColor       = new PlotColor(0x2C, 0x31, 0x39);
        private static readonly PlotColor BorderColor     = new PlotColor(0x5E, 0x66, 0x72);
        private static readonly PlotColor TextColor       = new PlotColor(0xC8, 0xCE, 0xD8);
        private static readonly PlotColor StartColor      = new PlotColor(0x6E, 0xE7, 0x8A);
        private static readonly PlotColor SwitchColor     = new PlotColor(0xFF, 0xA7, 0x3D);
        private static readonly PlotColor BurnoutColor    = new PlotColor(0xFF, 0x6B, 0x6B);
        private static readonly PlotColor MaxQColor       = new PlotColor(0x9B, 0x8C, 0xFF);
        private static readonly PlotColor RealColor       = new PlotColor(0xFF, 0x8A, 0x5C);   // 真实飞行轨迹

        // 绘图区尺寸（窗口也跟着放宽）
        private const float PlotAreaWidth  = 600f;
        private const float PlotAreaHeight = 360f;

        // ---- 界面状态 ----
        private SeriesKind _series      = SeriesKind.HeightDownrange;
        private int        _colorIndex;
        private int        _widthIndex   = 1;
        private bool       _dashed;
        private bool       _showGrid     = true;
        private bool       _showMarkers  = true;
        private bool       _showLegend   = true;

        // ---- 绘制缓存 ----
        private Texture2D  _texture;
        private Color32[]  _upload;
        private PlotBuffer _buffer;
        private PlotCanvas _canvas;
        private bool       _dirty        = true;
        private string     _renderedKey  = "";
        private TrajectoryRun _renderedRun;

        // ---- 文字样式（第一次画的时候按当前皮肤建） ----
        private GUIStyle _styleRight, _styleCenter, _styleLeft, _styleSmall;

        public TrajectoryPlotWindow()
        {
            WindowRect = new Rect(320f, 200f, 640f, 30f);
        }

        public override string GetName() => "弹道曲线";

        /// <summary>从主窗口点按钮打开</summary>
        public void Show()
        {
            Enabled = true;
            _dirty  = true;
        }

        protected override void WindowGUI(int windowID)
        {
            GUILayout.BeginVertical();

            // ---- 曲线选择 / 关闭 ----
            GUILayout.BeginHorizontal();
            GUILayout.Label("曲线", GUILayout.Width(32f));
            int series = GUILayout.Toolbar((int)_series, SeriesNames, GUILayout.ExpandWidth(true));
            if (series != (int)_series) { _series = (SeriesKind)series; _dirty = true; }

            if (GUILayout.Button("×", GUILayout.Width(26f)))
                Enabled = false;
            GUILayout.EndHorizontal();

            // ---- 颜色 / 粗细 ----
            GUILayout.BeginHorizontal();
            GUILayout.Label("颜色", GUILayout.Width(32f));
            int color = GUILayout.Toolbar(_colorIndex, ColorNames, GUILayout.Width(160f));
            if (color != _colorIndex) { _colorIndex = color; _dirty = true; }

            GUILayout.Label("粗细", GUILayout.Width(32f));
            int width = GUILayout.Toolbar(_widthIndex, WidthNames, GUILayout.Width(120f));
            if (width != _widthIndex) { _widthIndex = width; _dirty = true; }
            GUILayout.EndHorizontal();

            // ---- 开关 ----
            GUILayout.BeginHorizontal();
            Toggle(ref _dashed, "虚线");
            Toggle(ref _showGrid, "网格");
            Toggle(ref _showMarkers, "标记");
            Toggle(ref _showLegend, "图例");
            GUILayout.EndHorizontal();

            // ---- 绘图区 ----
            Rect rect = GUILayoutUtility.GetRect(PlotAreaWidth, PlotAreaHeight, GUILayout.ExpandWidth(true));

            TrajectoryRun run = MyFirstModAddon.Instance != null && MyFirstModAddon.Instance.Trajectory != null
                ? MyFirstModAddon.Instance.Trajectory.LastRun
                : null;

            FlightRecorder recorder = MyFirstModAddon.Instance != null ? MyFirstModAddon.Instance.Recorder : null;
            int realCount = recorder != null ? recorder.Samples.Count : 0;

            if (Event.current.type == EventType.Repaint)
            {
                if (run == null || !run.HasSamples)
                {
                    GUI.Label(rect, "还没有结果：先在上一个窗口点「计算弹道」", _styleCenter ?? GUI.skin.label);
                }
                else
                {
                    EnsureTexture((int)rect.width, (int)rect.height);

                    string key = string.Format("{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}x{8}|{9}",
                        (int)_series, _colorIndex, _widthIndex, _dashed, _showGrid, _showMarkers, _showLegend,
                        (int)rect.width, (int)rect.height, realCount);

                    if (_dirty || !ReferenceEquals(run, _renderedRun) || key != _renderedKey)
                    {
                        Render(run, recorder);
                        _renderedRun = run;
                        _renderedKey = key;
                        _dirty       = false;
                    }

                    GUI.DrawTexture(rect, _texture, ScaleMode.StretchToFill);
                    DrawLabels(rect, run, recorder);
                }
            }

            // ---- 摘要 ----
            if (run != null && run.HasSamples)
            {
                int maxQ = run.MaxQIndex;

                string qText = maxQ >= 0
                    ? string.Format("Max-Q {0:F1} kPa @ {1:F0} s", run.Samples[maxQ].Q / 1000.0, run.Samples[maxQ].T)
                    : "Max-Q 无数据";

                string realText = recorder != null && realCount > 0
                    ? string.Format("   真实 {0} 点（{1}）", realCount, recorder.Status)
                    : "";

                GUILayout.Label(string.Format(
                    "最高 {0:F1} km   最大速度 {1:F0} m/s   射程 {2:F1} km   {3}   共 {4} 个采样点{5}",
                    run.MaxAltitude / 1000.0, run.MaxSpeed, run.MaxDownrange / 1000.0, qText, run.Samples.Count, realText));
            }

            GUILayout.EndVertical();
        }

        private void Toggle(ref bool value, string label)
        {
            bool now     = GUILayout.Toggle(value, label, GUILayout.ExpandWidth(false));
            bool changed = now != value;

            value = now;
            if (changed) _dirty = true;
        }

        // ------------------------------------------------------------------ 渲染

        private void EnsureTexture(int width, int height)
        {
            width  = Math.Max(160, width);
            height = Math.Max(120, height);

            if (_texture != null && _texture.width == width && _texture.height == height) return;

            if (_texture != null) UnityEngine.Object.Destroy(_texture);

            _texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode   = TextureWrapMode.Clamp
            };

            _upload = new Color32[width * height];
            _buffer = new PlotBuffer(width, height);
            _canvas = new PlotCanvas(_buffer);
            _dirty  = true;
        }

        private void Render(TrajectoryRun run, FlightRecorder recorder)
        {
            _buffer.Clear(BackgroundColor);
            _canvas.MarginLeft   = 52;
            _canvas.MarginRight  = 12;
            _canvas.MarginTop    = 16;
            _canvas.MarginBottom = 24;

            var points = new List<PlotPointD>(run.Samples.Count);

            double yMin = double.MaxValue, yMax = double.MinValue;
            double xMin = double.MaxValue, xMax = double.MinValue;

            for (int i = 0; i < run.Samples.Count; i++)
            {
                PlotPointD p = Project(run.Samples[i]);
                points.Add(p);

                if (p.X < xMin) xMin = p.X;
                if (p.X > xMax) xMax = p.X;
                if (p.Y < yMin) yMin = p.Y;
                if (p.Y > yMax) yMax = p.Y;
            }

            // 真实飞行轨迹（如果有）：一起参与坐标范围，否则会画到框外
            var realPoints = new List<PlotPointD>();

            if (recorder != null)
            {
                for (int i = 0; i < recorder.Samples.Count; i++)
                {
                    PlotPointD p = ProjectReal(recorder.Samples[i]);
                    if (double.IsNaN(p.X) || double.IsNaN(p.Y)) continue;

                    realPoints.Add(p);

                    if (p.X < xMin) xMin = p.X;
                    if (p.X > xMax) xMax = p.X;
                    if (p.Y < yMin) yMin = p.Y;
                    if (p.Y > yMax) yMax = p.Y;
                }
            }

            _canvas.SetRange(xMin, xMax, yMin, yMax, 0.03);

            if (_showGrid)
                _canvas.DrawGrid(GridColor, BorderColor);
            else
                _canvas.DrawGrid(BackgroundColor, BorderColor);   // 只留外框（刻度照算）

            _canvas.Polyline(points, LineColors[_colorIndex], LineWidths[_widthIndex], _dashed);

            // 真实轨迹叠在上面
            if (realPoints.Count >= 2)
                _canvas.Polyline(realPoints, RealColor, Math.Max(1.4, LineWidths[_widthIndex] - 0.4), false);

            if (_showMarkers)
            {
                // 起点
                _canvas.Marker(points[0].X, points[0].Y, MarkerShape.Square, StartColor, 3.0);

                // 级间分离
                if (!double.IsNaN(run.StageSwitchTime))
                {
                    PlotPointD sw = Project(new PlotSample
                    {
                        T = run.StageSwitchTime, State = run.StageSwitch, Q = double.NaN, AlphaDeg = double.NaN
                    });

                    if (!double.IsNaN(sw.X) && !double.IsNaN(sw.Y))
                        _canvas.Marker(sw.X, sw.Y, MarkerShape.Cross, SwitchColor, 4.5, 2.0);
                }

                // 最大动压（Max-Q）：画在 高度-距离 曲线上
                if (_series == SeriesKind.HeightDownrange)
                {
                    int maxQ = run.MaxQIndex;
                    if (maxQ >= 0 && maxQ < points.Count)
                        _canvas.Marker(points[maxQ].X, points[maxQ].Y, MarkerShape.Triangle, MaxQColor, 4.0);
                }

                // 关机
                PlotPointD bo = Project(new PlotSample
                {
                    T = run.BurnoutTime, State = run.Burnout, Q = double.NaN, AlphaDeg = double.NaN
                });

                if (!double.IsNaN(bo.X) && !double.IsNaN(bo.Y))
                    _canvas.Marker(bo.X, bo.Y, MarkerShape.Disc, BurnoutColor, 3.5);
            }

            Upload();
        }

        /// <summary>把一次采样映射成"当前曲线"的 (x, y) 数据坐标</summary>
        private PlotPointD Project(PlotSample sample)
        {
            switch (_series)
            {
                case SeriesKind.HeightDownrange: return new PlotPointD(sample.State.X / 1000.0, sample.State.H / 1000.0);
                case SeriesKind.ThetaTime:       return new PlotPointD(sample.T, sample.State.Theta * 180.0 / Math.PI);
                case SeriesKind.QTime:           return new PlotPointD(sample.T, sample.Q / 1000.0);   // kPa
                default:                         return new PlotPointD(sample.T, sample.AlphaDeg);
            }
        }

        /// <summary>真实飞行采样映射（量纲和参考曲线一致：高度 km、动压 kPa、角度 °）</summary>
        private PlotPointD ProjectReal(FlightRecorder.Sample sample)
        {
            switch (_series)
            {
                case SeriesKind.HeightDownrange: return new PlotPointD(sample.X / 1000.0, sample.H / 1000.0);
                case SeriesKind.ThetaTime:       return new PlotPointD(sample.T, sample.ThetaDeg);
                case SeriesKind.QTime:           return new PlotPointD(sample.T, sample.Q / 1000.0);
                default:                         return new PlotPointD(sample.T, sample.AlphaDeg);
            }
        }

        /// <summary>缓冲是"第 0 行在上"，Unity 纹理要"第 0 行在下"，这里翻一次</summary>
        private void Upload()
        {
            int w = _buffer.Width, h = _buffer.Height;

            for (int y = 0; y < h; y++)
            {
                int src = (h - 1 - y) * w * 4;
                int dst = y * w;

                for (int x = 0; x < w; x++)
                {
                    int s = src + x * 4;
                    _upload[dst + x] = new Color32(_buffer.Pixels[s], _buffer.Pixels[s + 1],
                                                  _buffer.Pixels[s + 2], _buffer.Pixels[s + 3]);
                }
            }

            _texture.SetPixels32(_upload);
            _texture.Apply(false);
        }

        // ------------------------------------------------------------------ 文字

        private void DrawLabels(Rect rect, TrajectoryRun run, FlightRecorder recorder)
        {
            EnsureStyles();

            // y 轴刻度
            foreach (double v in _canvas.YTicks)
            {
                double py = _canvas.Pixel(_canvas.XMin, v).Y;
                GUI.Label(new Rect(rect.x, rect.y + (float)py - 7f, _canvas.MarginLeft - 6f, 14f),
                          FormatY(v), _styleRight);
            }

            // x 轴刻度
            foreach (double v in _canvas.XTicks)
            {
                double px = _canvas.Pixel(v, _canvas.YMin).X;
                GUI.Label(new Rect(rect.x + (float)px - 36f, rect.y + _canvas.PlotBottom + 2f, 72f, 14f),
                          FormatX(v), _styleCenter);
            }

            // 轴名
            GUI.Label(new Rect(rect.x + 6f, rect.y + 1f, 220f, 14f), YAxisName(), _styleLeft);
            GUI.Label(new Rect(rect.x + rect.width - 150f, rect.y + rect.height - 15f, 146f, 14f),
                      XAxisName(), _styleRight);

            // 图例
            if (_showLegend)
            {
                float lx = rect.x + rect.width - 132f;
                float ly = rect.y + 18f;

                GUI.Label(new Rect(lx, ly, 128f, 14f), "● " + SeriesNames[(int)_series], StyleFor(LineColors[_colorIndex]));
                ly += 14f;

                if (recorder != null && recorder.Samples.Count >= 2)
                {
                    GUI.Label(new Rect(lx, ly, 128f, 14f), "● 真实", StyleFor(RealColor));
                    ly += 14f;
                }

                GUI.Label(new Rect(lx, ly, 128f, 14f), "■ 起点", StyleFor(StartColor));
                ly += 14f;

                if (!double.IsNaN(run.StageSwitchTime))
                {
                    GUI.Label(new Rect(lx, ly, 128f, 14f), "✕ 分离", StyleFor(SwitchColor));
                    ly += 14f;
                }

                if (_series == SeriesKind.HeightDownrange && run.MaxQIndex >= 0)
                {
                    GUI.Label(new Rect(lx, ly, 128f, 14f), "▲ Max-Q", StyleFor(MaxQColor));
                    ly += 14f;
                }

                GUI.Label(new Rect(lx, ly, 128f, 14f), "● 关机", StyleFor(BurnoutColor));
            }
        }

        private void EnsureStyles()
        {
            if (_styleRight != null) return;

            _styleRight  = new GUIStyle(GUI.skin.label) { fontSize = 10, alignment = TextAnchor.MiddleRight };
            _styleCenter = new GUIStyle(GUI.skin.label) { fontSize = 10, alignment = TextAnchor.UpperCenter };
            _styleLeft   = new GUIStyle(GUI.skin.label) { fontSize = 10, alignment = TextAnchor.UpperLeft };
            _styleSmall  = new GUIStyle(GUI.skin.label) { fontSize = 10, alignment = TextAnchor.UpperLeft };

            _styleRight.normal.textColor  = ToColor(TextColor);
            _styleCenter.normal.textColor = ToColor(TextColor);
            _styleLeft.normal.textColor   = ToColor(TextColor);
            _styleSmall.normal.textColor  = ToColor(TextColor);
        }

        private GUIStyle StyleFor(PlotColor c)
        {
            var style = new GUIStyle(_styleSmall ?? GUI.skin.label) { fontSize = 10, alignment = TextAnchor.UpperLeft };
            style.normal.textColor = ToColor(c);

            return style;
        }

        private static Color ToColor(PlotColor c) => new Color32(c.R, c.G, c.B, c.A);

        private string YAxisName()
        {
            switch (_series)
            {
                case SeriesKind.HeightDownrange: return "高度 km";
                case SeriesKind.ThetaTime:       return "速度倾角 °";
                case SeriesKind.QTime:           return "动压 kPa";
                default:                         return "攻角 °";
            }
        }

        private string XAxisName() => _series == SeriesKind.HeightDownrange ? "水平距离 km" : "时间 s";

        private string FormatY(double v) => v.ToString("F0");

        private string FormatX(double v) => v.ToString("F0");
    }
}
