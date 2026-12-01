using System;

namespace MyFirstMod
{
    /// <summary>画布用的颜色（0~255，不依赖 UnityEngine，方便离线单测）</summary>
    public struct PlotColor
    {
        public byte R, G, B, A;

        public PlotColor(byte r, byte g, byte b, byte a = 255)
        {
            R = r; G = g; B = b; A = a;
        }

        public static PlotColor FromHex(string hex)
        {
            string h = hex.TrimStart('#');
            if (h.Length < 6) return new PlotColor(255, 255, 255);

            byte r = Convert.ToByte(h.Substring(0, 2), 16);
            byte g = Convert.ToByte(h.Substring(2, 2), 16);
            byte b = Convert.ToByte(h.Substring(4, 2), 16);

            return new PlotColor(r, g, b, 255);
        }

        /// <summary>同色但换透明度（0~1）</summary>
        public PlotColor WithAlpha(double alpha)
        {
            int a = (int)Math.Round(Math.Min(Math.Max(alpha, 0.0), 1.0) * 255.0);
            return new PlotColor(R, G, B, (byte)a);
        }
    }

    public struct PlotPointD
    {
        public double X, Y;

        public PlotPointD(double x, double y) { X = x; Y = y; }
    }

    /// <summary>
    /// RGBA32 像素缓冲：纯 C# 光栅化，不含任何 Unity 调用。
    ///
    /// 为什么自己画而不是每段调 GUI.DrawTexture：
    ///   一次 DrawTexture 就能出一整张图，2000 个航点也不怕；
    ///   颜色/线宽/虚线/标记完全自己说了算；而且能脱离 KSP 单测（见 harness 里导出的 PNG）。
    ///
    /// 坐标约定：x 向右，y **向下**（第 0 行在最上面），和屏幕习惯一致。
    /// 上传纹理时再翻成 Unity 用的"第 0 行在底部"。
    /// </summary>
    public sealed class PlotBuffer
    {
        public readonly int    Width;
        public readonly int    Height;
        public readonly byte[] Pixels;   // RGBA 顺序

        public PlotBuffer(int width, int height)
        {
            Width  = Math.Max(1, width);
            Height = Math.Max(1, height);
            Pixels = new byte[Width * Height * 4];
        }

        public void Clear(PlotColor c)
        {
            for (int i = 0; i < Pixels.Length; i += 4)
            {
                Pixels[i]     = c.R;
                Pixels[i + 1] = c.G;
                Pixels[i + 2] = c.B;
                Pixels[i + 3] = c.A;
            }
        }

        /// <summary>alpha 混合一个像素（越界自动丢弃）</summary>
        public void Blend(int x, int y, PlotColor c)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height || c.A == 0) return;

            int i = (y * Width + x) * 4;
            double a = c.A / 255.0;
            double inv = 1.0 - a;

            Pixels[i]     = (byte)(c.R * a + Pixels[i]     * inv);
            Pixels[i + 1] = (byte)(c.G * a + Pixels[i + 1] * inv);
            Pixels[i + 2] = (byte)(c.B * a + Pixels[i + 2] * inv);
            Pixels[i + 3] = 255;
        }

        public void FillRect(int x, int y, int w, int h, PlotColor c)
        {
            int x0 = Math.Max(0, x), y0 = Math.Max(0, y);
            int x1 = Math.Min(Width, x + w), y1 = Math.Min(Height, y + h);

            for (int py = y0; py < y1; py++)
            for (int px = x0; px < x1; px++)
                Blend(px, py, c);
        }

        public void HLine(int y, int x0, int x1, PlotColor c)
        {
            if (y < 0 || y >= Height) return;
            for (int x = Math.Max(0, x0); x <= Math.Min(Width - 1, x1); x++) Blend(x, y, c);
        }

        public void VLine(int x, int y0, int y1, PlotColor c)
        {
            if (x < 0 || x >= Width) return;
            for (int y = Math.Max(0, y0); y <= Math.Min(Height - 1, y1); y++) Blend(x, y, c);
        }

        /// <summary>
        /// 画一条线：按 0.45 px 步长盖圆点，圆点半径 = 线宽/2，
        /// 这样粗细一致、端点圆滑，比"逐像素 Bresenham + 垂直偏移"干净。
        /// </summary>
        public void Line(double x0, double y0, double x1, double y1, PlotColor c,
                         double width = 1.0, bool dashed = false, double dashOn = 6.0, double dashOff = 4.0)
        {
            double dx = x1 - x0, dy = y1 - y0;
            double len = Math.Sqrt(dx * dx + dy * dy);

            if (len < 1e-9)
            {
                Disc(x0, y0, Math.Max(width / 2.0, 0.5), c);
                return;
            }

            double radius = Math.Max(width / 2.0, 0.5);
            int    steps  = Math.Max(1, (int)Math.Ceiling(len / 0.45));
            double period = dashOn + dashOff;

            for (int i = 0; i <= steps; i++)
            {
                double s = len * i / steps;

                if (dashed && period > 0 && s % period > dashOn) continue;

                double t = s / len;
                Disc(x0 + dx * t, y0 + dy * t, radius, c);
            }
        }

        public void Disc(double cx, double cy, double radius, PlotColor c)
        {
            double r    = Math.Max(radius, 0.5);
            int    xmin = (int)Math.Floor(cx - r);
            int    xmax = (int)Math.Ceiling(cx + r);
            int    ymin = (int)Math.Floor(cy - r);
            int    ymax = (int)Math.Ceiling(cy + r);
            double r2   = r * r;

            for (int y = ymin; y <= ymax; y++)
            for (int x = xmin; x <= xmax; x++)
            {
                double ddx = x + 0.5 - cx, ddy = y + 0.5 - cy;
                if (ddx * ddx + ddy * ddy <= r2) Blend(x, y, c);
            }
        }

        public void Square(double cx, double cy, double half, PlotColor c)
        {
            int h = Math.Max(1, (int)Math.Round(half));
            FillRect((int)Math.Round(cx) - h, (int)Math.Round(cy) - h, h * 2, h * 2, c);
        }

        public void Cross(double cx, double cy, double arm, PlotColor c, double width = 1.0)
        {
            Line(cx - arm, cy - arm, cx + arm, cy + arm, c, width);
            Line(cx - arm, cy + arm, cx + arm, cy - arm, c, width);
        }

        /// <summary>向上三角（标记用）</summary>
        public void Triangle(double cx, double cy, double half, PlotColor c)
        {
            int h = (int)Math.Round(half);
            for (int dy = -h; dy <= h; dy++)
            {
                int span = (int)Math.Round((h - dy) * 0.9);
                HLine((int)Math.Round(cy) + dy, (int)Math.Round(cx) - span, (int)Math.Round(cx) + span, c);
            }
        }
    }
}
