using System;
using System.Collections.Generic;

namespace MyFirstMod
{
    /// <summary>
    /// 数据坐标 ↔ 像素坐标的映射 + 网格/曲线/标记的绘制。
    /// 和 <see cref="PlotBuffer"/> 一样不依赖 Unity，只负责"画"，文字留给窗口用 GUI.Label 叠上去。
    /// </summary>
    public sealed class PlotCanvas
    {
        public readonly PlotBuffer Buffer;

        public int MarginLeft   = 52;
        public int MarginRight  = 14;
        public int MarginTop    = 10;
        public int MarginBottom = 26;

        public double XMin, XMax = 1.0;
        public double YMin, YMax = 1.0;

        private double[] _xTicks = Array.Empty<double>();
        private double[] _yTicks = Array.Empty<double>();

        public PlotCanvas(PlotBuffer buffer) { Buffer = buffer; }

        public int PlotLeft   => MarginLeft;
        public int PlotTop    => MarginTop;
        public int PlotRight  => Buffer.Width - MarginRight;
        public int PlotBottom => Buffer.Height - MarginBottom;
        public int PlotWidth  => Math.Max(1, PlotRight - PlotLeft);
        public int PlotHeight => Math.Max(1, PlotBottom - PlotTop);

        public IReadOnlyList<double> XTicks => _xTicks;
        public IReadOnlyList<double> YTicks => _yTicks;

        /// <summary>设定数据范围（自动加一点留白，避免曲线贴着边框）</summary>
        public void SetRange(double xmin, double xmax, double ymin, double ymax, double padFraction = 0.02)
        {
            if (double.IsNaN(xmin) || double.IsNaN(xmax) || xmin > xmax) { xmin = 0; xmax = 1; }
            if (double.IsNaN(ymin) || double.IsNaN(ymax) || ymin > ymax) { ymin = 0; ymax = 1; }

            if (Math.Abs(xmax - xmin) < 1e-12) { xmin -= 0.5; xmax += 0.5; }
            if (Math.Abs(ymax - ymin) < 1e-12) { ymin -= 0.5; ymax += 0.5; }

            double xpad = (xmax - xmin) * padFraction;
            double ypad = (ymax - ymin) * padFraction;

            XMin = xmin - xpad;
            XMax = xmax + xpad;
            YMin = ymin - ypad;
            YMax = ymax + ypad;
        }

        /// <summary>数据点 → 像素点（y 向下，和 PlotBuffer 一致）</summary>
        public PlotPointD ToPixel(double x, double y)
        {
            double fx = (x - XMin) / (XMax - XMin);
            double fy = (y - YMin) / (YMax - YMin);

            return new PlotPointD(PlotLeft + fx * PlotWidth,
                                  PlotBottom - fy * PlotHeight);
        }

        /// <summary>算刻度值：1 / 2 / 5 × 10ⁿ</summary>
        public void BuildTicks(int xTicks = 5, int yTicks = 5)
        {
            _xTicks = MakeTicks(XMin, XMax, xTicks);
            _yTicks = MakeTicks(YMin, YMax, yTicks);
        }

        private static double[] MakeTicks(double min, double max, int wanted)
        {
            double step = NiceStep((max - min) / Math.Max(1, wanted));
            if (!(step > 0)) return Array.Empty<double>();

            double start = Math.Ceiling(min / step) * step;
            var    list  = new List<double>();

            for (double v = start; v <= max + step * 1e-6; v += step)
                list.Add(Math.Abs(v) < step * 1e-9 ? 0.0 : v);

            return list.ToArray();
        }

        private static double NiceStep(double raw)
        {
            if (!(raw > 0) || double.IsInfinity(raw) || double.IsNaN(raw)) return 0;

            double mag  = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            double norm = raw / mag;
            double nice = norm <= 1.0 ? 1.0 : norm <= 2.0 ? 2.0 : norm <= 5.0 ? 5.0 : 10.0;

            return nice * mag;
        }

        /// <summary>网格 + 外框</summary>
        public void DrawGrid(PlotColor gridColor, PlotColor borderColor)
        {
            BuildTicks();

            for (int i = 0; i < _xTicks.Length; i++)
            {
                int px = (int)Math.Round(ToPixel(_xTicks[i], YMin).X);
                if (px >= PlotLeft && px <= PlotRight)
                    Buffer.VLine(px, PlotTop, PlotBottom, gridColor);
            }

            for (int i = 0; i < _yTicks.Length; i++)
            {
                int py = (int)Math.Round(ToPixel(XMin, _yTicks[i]).Y);
                if (py >= PlotTop && py <= PlotBottom)
                    Buffer.HLine(py, PlotLeft, PlotRight, gridColor);
            }

            Buffer.HLine(PlotTop, PlotLeft, PlotRight, borderColor);
            Buffer.HLine(PlotBottom, PlotLeft, PlotRight, borderColor);
            Buffer.VLine(PlotLeft, PlotTop, PlotBottom, borderColor);
            Buffer.VLine(PlotRight, PlotTop, PlotBottom, borderColor);
        }

        /// <summary>折线：超出绘图区的段直接跳过，避免画到边框外</summary>
        public void Polyline(IReadOnlyList<PlotPointD> points, PlotColor color, double width = 1.6, bool dashed = false)
        {
            if (points == null || points.Count == 0) return;

            PlotPointD prev = ToPixel(points[0].X, points[0].Y);

            for (int i = 1; i < points.Count; i++)
            {
                PlotPointD cur = ToPixel(points[i].X, points[i].Y);

                bool outside = (prev.X < PlotLeft && cur.X < PlotLeft) || (prev.X > PlotRight && cur.X > PlotRight) ||
                               (prev.Y < PlotTop  && cur.Y < PlotTop)  || (prev.Y > PlotBottom && cur.Y > PlotBottom);

                if (!outside)
                    Buffer.Line(prev.X, prev.Y, cur.X, cur.Y, color, width, dashed);

                prev = cur;
            }
        }

        /// <summary>在数据坐标处画标记；返回画到的像素位置（越界返回 false，调用方据此决定要不要标文字）</summary>
        public bool Marker(double x, double y, MarkerShape shape, PlotColor color, double size = 3.5, double lineWidth = 1.8)
        {
            PlotPointD p = ToPixel(x, y);

            if (p.X < PlotLeft - 2 || p.X > PlotRight + 2 || p.Y < PlotTop - 2 || p.Y > PlotBottom + 2)
                return false;

            switch (shape)
            {
                case MarkerShape.Disc:
                    Buffer.Disc(p.X, p.Y, size, color);
                    break;
                case MarkerShape.Square:
                    Buffer.Square(p.X, p.Y, size, color);
                    break;
                case MarkerShape.Cross:
                    Buffer.Cross(p.X, p.Y, size + 1.0, color, lineWidth);
                    break;
                case MarkerShape.Triangle:
                    Buffer.Triangle(p.X, p.Y, size + 1.0, color);
                    break;
            }

            return true;
        }

        /// <summary>把数据点转成像素（供窗口做命中测试/贴文字用）</summary>
        public PlotPointD Pixel(double x, double y) => ToPixel(x, y);
    }

    public enum MarkerShape
    {
        Disc,
        Square,
        Cross,
        Triangle
    }
}
