using System;
using System.Collections.Generic;
using System.Drawing;

namespace ImageDesigner
{
    /// <summary>颜色计算：RGB/HSV/灰度换算、背景色自动识别、平均色、分类距离。</summary>
    public static class ColorMath
    {
        /// <summary>RGB→HSV。输出约定：H 为 0-359（度），S/V 为 0-255（脚本工具常用 0-255 量程）。</summary>
        public static void RgbToHsv(int r, int g, int b, out int h, out int s, out int v)
        {
            int max = Math.Max(r, Math.Max(g, b));
            int min = Math.Min(r, Math.Min(g, b));
            int delta = max - min;
            v = max;
            s = max == 0 ? 0 : (int)Math.Round(delta * 255.0 / max);
            if (delta == 0) { h = 0; return; }
            double hue;
            if (max == r) hue = 60.0 * (((g - b) / (double)delta) % 6.0);
            else if (max == g) hue = 60.0 * ((b - r) / (double)delta + 2.0);
            else hue = 60.0 * ((r - g) / (double)delta + 4.0);
            if (hue < 0) hue += 360.0;
            h = (int)Math.Round(hue);
            if (h >= 360) h = 0;
        }

        /// <summary>灰度（ITU-R BT.601 亮度加权），0-255。</summary>
        public static int GrayValue(int r, int g, int b)
        {
            double y = 0.299 * r + 0.587 * g + 0.114 * b;
            int v = (int)Math.Round(y);
            return Math.Max(0, Math.Min(255, v));
        }

        public static string HsvString(Color c)
        {
            int h, s, v;
            RgbToHsv(c.R, c.G, c.B, out h, out s, out v);
            return string.Format("H{0} S{1} V{2}", h, s, v);
        }

        /// <summary>ARGB 四通道最大差值（切比雪夫距离），与魔棒容差语义一致。</summary>
        public static int Chebyshev(Color a, Color b)
        {
            return Math.Max(
                Math.Max(Math.Abs(a.R - b.R), Math.Abs(a.G - b.G)),
                Math.Max(Math.Abs(a.B - b.B), Math.Abs(a.A - b.A)));
        }

        /// <summary>
        /// 自动识别背景色：统计四条边像素按 RGB 高 5 位量化后的众数桶，再在桶内求平均色。
        /// 对脚本素材常见的纯色/近纯色背景非常稳定；照片类图像会得到边缘主色。
        /// </summary>
        public static Color DetectBackgroundColor(Bitmap bmp)
        {
            if (bmp == null) return Color.Empty;
            int w = bmp.Width, h = bmp.Height;
            Dictionary<int, int> count = new Dictionary<int, int>();

            Action<int, int> add = delegate(int x, int y)
            {
                Color c = bmp.GetPixel(x, y);
                int key = ((c.R >> 3) << 10) | ((c.G >> 3) << 5) | (c.B >> 3);
                int n;
                count.TryGetValue(key, out n);
                count[key] = n + 1;
            };

            for (int x = 0; x < w; x++) { add(x, 0); add(x, h - 1); }
            for (int y = 1; y < h - 1; y++) { add(0, y); add(w - 1, y); }

            int bestKey = -1, bestN = -1;
            foreach (KeyValuePair<int, int> kv in count)
            {
                if (kv.Value > bestN) { bestN = kv.Value; bestKey = kv.Key; }
            }
            if (bestKey < 0) return Color.FromArgb(255, 255, 255, 255);

            int kr = (bestKey >> 10) << 3;
            int kg = ((bestKey >> 5) & 31) << 3;
            int kb = (bestKey & 31) << 3;

            long sr = 0, sg = 0, sb = 0, sn = 0;
            for (int x = 0; x < w; x++)
            {
                Accum(bmp.GetPixel(x, 0), kr, kg, kb, ref sr, ref sg, ref sb, ref sn);
                Accum(bmp.GetPixel(x, h - 1), kr, kg, kb, ref sr, ref sg, ref sb, ref sn);
            }
            for (int y = 1; y < h - 1; y++)
            {
                Accum(bmp.GetPixel(0, y), kr, kg, kb, ref sr, ref sg, ref sb, ref sn);
                Accum(bmp.GetPixel(w - 1, y), kr, kg, kb, ref sr, ref sg, ref sb, ref sn);
            }
            if (sn == 0) return Color.FromArgb(255, kr, kg, kb);
            return Color.FromArgb(255, (int)(sr / sn), (int)(sg / sn), (int)(sb / sn));
        }

        private static void Accum(Color c, int kr, int kg, int kb, ref long sr, ref long sg, ref long sb, ref long sn)
        {
            if (Math.Abs(c.R - kr) <= 7 && Math.Abs(c.G - kg) <= 7 && Math.Abs(c.B - kb) <= 7)
            {
                sr += c.R; sg += c.G; sb += c.B; sn++;
            }
        }

        /// <summary>
        /// 四角背景识别：四个角在容差内一致时返回 true，并把该颜色作为默认背景色。
        /// </summary>
        public static bool TryDetectCornerBackground(Bitmap bmp, int tol, out Color bg)
        {
            bg = Color.Empty;
            if (bmp == null) return false;
            int w = bmp.Width, h = bmp.Height;
            Color c1 = bmp.GetPixel(0, 0);
            Color c2 = bmp.GetPixel(w - 1, 0);
            Color c3 = bmp.GetPixel(0, h - 1);
            Color c4 = bmp.GetPixel(w - 1, h - 1);
            bool ok = Chebyshev(c1, c2) <= tol && Chebyshev(c1, c3) <= tol && Chebyshev(c1, c4) <= tol;
            if (ok) bg = c1;
            return ok;
        }

        /// <summary>平均色（各通道算术平均，四舍五入）。空列表返回 Color.Empty。</summary>
        public static Color AverageColors(List<Color> colors)
        {
            if (colors == null || colors.Count == 0) return Color.Empty;
            long sr = 0, sg = 0, sb = 0, sa = 0;
            foreach (Color c in colors) { sr += c.R; sg += c.G; sb += c.B; sa += c.A; }
            int n = colors.Count;
            return Color.FromArgb(
                (int)Math.Round((double)sa / n),
                (int)Math.Round((double)sr / n),
                (int)Math.Round((double)sg / n),
                (int)Math.Round((double)sb / n));
        }
    }
}
