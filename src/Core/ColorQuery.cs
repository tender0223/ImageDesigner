using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;

namespace ImageDesigner
{
    /// <summary>
    /// 全图颜色查询代码生成（不依赖 UI）：
    /// 扫描查找范围内全部不透明像素（含重复颜色），排除背景色及其容差内近似色，
    /// 生成乐玩（lwts.图色_找色，易语言格式）或大漠（dm.FindColor，VBS 格式）找色代码。
    /// </summary>
    public static class ColorQuery
    {
        /// <summary>dm/乐玩 通用颜色串：rrggbb（无 #，小写）。</summary>
        public static string DmColor(Color c)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:x2}{1:x2}{2:x2}", c.R, c.G, c.B);
        }

        /// <summary>剥离以 ' 开头的注释行（无注释版复制用）。</summary>
        public static string StripComments(string code)
        {
            StringBuilder sb = new StringBuilder();
            foreach (string ln in code.Replace("\r\n", "\n").Split('\n'))
            {
                if (ln.TrimStart().StartsWith("'")) continue;
                sb.AppendLine(ln);
            }
            return sb.ToString().TrimEnd('\r', '\n');
        }

        /// <summary>
        /// 生成多点找色代码（图色_找色多点 / dm.FindMultiColor）：
        /// 扫描查找范围内全部不透明像素（含重复颜色），排除背景色及其容差内近似色；
        /// 第一个非背景色像素为主色，其余像素输出相对偏移。
        /// </summary>
        public static string BuildMultiPointCode(bool useLw, Bitmap img, int tol,
            int x1, int y1, int x2, int y2, string sim, int dir, int maxColors,
            out int entryCount, out Color bg, out bool bgIsCorner, out bool truncated,
            string sepOffset = "|", string sepInner = ",")
        {
            truncated = false;
            bgIsCorner = ColorMath.TryDetectCornerBackground(img, tol, out bg);
            if (!bgIsCorner) bg = ColorMath.DetectBackgroundColor(img);

            Rectangle r = ImageOps.ClampRect(new Rectangle(x1, y1, x2 - x1 + 1, y2 - y1 + 1), img.Width, img.Height);
            byte[] buf = ImageOps.ToArgbBuffer(img);
            int w = img.Width;
            Point anchor = Point.Empty;
            Color mainColor = Color.Empty;
            StringBuilder offs = new StringBuilder();
            int entries = 0;
            for (int y = r.Y; y < r.Bottom; y++)
            {
                for (int x = r.X; x < r.Right; x++)
                {
                    int bi = (y * w + x) * 4;
                    if (buf[bi + 3] != 255) continue;
                    Color c = Color.FromArgb(255, buf[bi + 2], buf[bi + 1], buf[bi]);
                    if (bg != Color.Empty && ColorMath.Chebyshev(c, bg) <= tol) continue;
                    if (entries == 0)
                    {
                        anchor = new Point(x, y);
                        mainColor = c;
                    }
                    else
                    {
                        if (entries > 1) offs.Append(sepOffset);
                        offs.Append((x - anchor.X).ToString(CultureInfo.InvariantCulture));
                        offs.Append(sepInner);
                        offs.Append((y - anchor.Y).ToString(CultureInfo.InvariantCulture));
                        offs.Append(sepInner);
                        offs.Append(DmColor(c));
                    }
                    entries++;
                    if (entries >= maxColors) { truncated = true; break; }
                }
                if (truncated || entries >= maxColors) break;
            }
            entryCount = entries;

            StringBuilder sb = new StringBuilder();
            string engine = useLw ? "乐玩" : "大漠";
            sb.AppendLine("' " + engine + " 多点找色代码 — 由 ImageDesigner 全图颜色查询生成");
            sb.AppendLine("' 已排除背景色及其容差内近似色（识别: " +
                (bgIsCorner ? "四角一致→默认背景色" : "四角不一致→边缘众数色") +
                "）；非背景色像素 " + entries + " 个（含重复颜色，第一个为主色，其余为相对偏移）" +
                (truncated ? "，超出上限已截断" : ""));
            sb.AppendLine("' 范围: (" + x1 + "," + y1 + ")-(" + x2 + "," + y2 + ")  相似度: " + sim + "  方向: " + dir);

            if (entries == 0)
            {
                sb.AppendLine("' 未找到非背景色像素，无法生成多点找色代码");
                return sb.ToString();
            }

            if (useLw)
            {
                sb.AppendLine("lwts.图色_找色多点 （" + x1 + ", " + y1 + ", " + x2 + ", " + y2 + ", “" +
                    DmColor(mainColor) + "”, “" + offs.ToString() + "”, " + sim + "）");
            }
            else
            {
                sb.AppendLine("Dim intX, intY");
                sb.AppendLine("dm_ret = dm.FindMultiColor(" + x1 + ", " + y1 + ", " + x2 + ", " + y2 + ", \"" +
                    DmColor(mainColor) + "\", \"" + offs.ToString() + "\", \"" + sim + "\", " + dir + ", intX, intY)");
                sb.AppendLine("If intX >= 0 And intY >= 0 Then");
                sb.AppendLine("    ' 主色命中位置: intX, intY（其余点按偏移同时匹配）");
                sb.AppendLine("End If");
            }
            return sb.ToString();
        }

        /// <summary>
        /// 生成全图颜色查询找色代码。
        /// </summary>
        /// <param name="useLw">true=乐玩 lwts.图色_找色（易语言格式）；false=大漠 dm.FindColor（VBS 格式）</param>
        /// <param name="tol">背景判定容差（与分类容差一致）</param>
        /// <param name="maxColors">代码收录颜色上限（超出截断）</param>
        /// <param name="colorCount">实际输出的颜色个数（含重复）</param>
        /// <param name="bg">识别出的背景色</param>
        /// <param name="bgIsCorner">背景色是否来自四角一致分析</param>
        /// <param name="truncated">是否因超出上限截断</param>
        public static string BuildAllColorsCode(bool useLw, Bitmap img, int tol,
            int x1, int y1, int x2, int y2, string sim, int dir, int maxColors,
            out int colorCount, out Color bg, out bool bgIsCorner, out bool truncated,
            string sepColor = "|")
        {
            truncated = false;
            bgIsCorner = ColorMath.TryDetectCornerBackground(img, tol, out bg);
            if (!bgIsCorner) bg = ColorMath.DetectBackgroundColor(img);

            // 查找范围与图像求交，按扫描顺序逐像素取色（含重复），排除背景色
            Rectangle r = ImageOps.ClampRect(new Rectangle(x1, y1, x2 - x1 + 1, y2 - y1 + 1), img.Width, img.Height);
            byte[] buf = ImageOps.ToArgbBuffer(img);
            int w = img.Width;
            List<string> colors = new List<string>();
            for (int y = r.Y; y < r.Bottom; y++)
            {
                for (int x = r.X; x < r.Right; x++)
                {
                    int bi = (y * w + x) * 4;
                    if (buf[bi + 3] != 255) continue; // 仅不透明像素
                    Color c = Color.FromArgb(255, buf[bi + 2], buf[bi + 1], buf[bi]);
                    if (bg != Color.Empty && ColorMath.Chebyshev(c, bg) <= tol) continue;
                    colors.Add(DmColor(c));
                    if (colors.Count >= maxColors) { truncated = true; break; }
                }
                if (truncated) break;
            }
            colorCount = colors.Count;

            StringBuilder sb = new StringBuilder();
            string engine = useLw ? "乐玩" : "大漠";
            sb.AppendLine("' " + engine + " 全图颜色查询找色代码 — 由 ImageDesigner 生成");
            sb.AppendLine("' 已排除背景色及其容差内近似色（识别: " +
                (bgIsCorner ? "四角一致→默认背景色" : "四角不一致→边缘众数色") +
                "）；非背景色像素 " + colorCount + " 个（含重复颜色）" + (truncated ? "，超出上限已截断" : ""));
            sb.AppendLine("' 范围: (" + x1 + "," + y1 + ")-(" + x2 + "," + y2 + ")  相似度: " + sim + "  方向: " + dir);

            if (useLw)
            {
                sb.AppendLine("lwts.图色_找色 （" + x1 + ", " + y1 + ", " + x2 + ", " + y2 + ", “" +
                    string.Join(sepColor, colors.ToArray()) + "”, " + sim + ", " + dir + ", 命中x, 命中y）");
                sb.AppendLine("' 命中时 命中x/命中y 为首个命中坐标；未命中时为 -1");
            }
            else
            {
                sb.AppendLine("Dim intX, intY");
                sb.AppendLine("dm_ret = dm.FindColor(" + x1 + ", " + y1 + ", " + x2 + ", " + y2 + ", \"" +
                    string.Join(sepColor, colors.ToArray()) + "\", \"" + sim + "\", " + dir + ", intX, intY)");
                sb.AppendLine("If intX >= 0 And intY >= 0 Then");
                sb.AppendLine("    ' 命中位置: intX, intY");
                sb.AppendLine("End If");
            }
            return sb.ToString();
        }

        /// <summary>
        /// 全图颜色查询（合并引擎版）：输出 主色 / 偏移色 / 相似度 三个参数，
        /// 并附带 乐玩（lwts.图色_找色多点）与大漠（dm.FindMultiColor）调用；
        /// 偏移色含重复颜色（按扫描顺序，排除背景色及其容差内近似色）。
        /// </summary>
        public static string BuildQueryCode(Bitmap img, int tol, int maxColors,
            out int colorCount, out Color bg, out bool bgIsCorner, out bool truncated,
            string sepOffset = ",", string sepInner = "|")
        {
            truncated = false;
            bgIsCorner = ColorMath.TryDetectCornerBackground(img, tol, out bg);
            if (!bgIsCorner) bg = ColorMath.DetectBackgroundColor(img);

            byte[] buf = ImageOps.ToArgbBuffer(img);
            int w = img.Width, h = img.Height;
            Point anchor = Point.Empty;
            Color mainColor = Color.Empty;
            StringBuilder offs = new StringBuilder();
            int entries = 0;
            bool stop = false;
            for (int y = 0; y < h && !stop; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int bi = (y * w + x) * 4;
                    if (buf[bi + 3] != 255) continue;
                    Color c = Color.FromArgb(255, buf[bi + 2], buf[bi + 1], buf[bi]);
                    if (bg != Color.Empty && ColorMath.Chebyshev(c, bg) <= tol) continue;
                    if (entries == 0)
                    {
                        anchor = new Point(x, y);
                        mainColor = c;
                    }
                    else
                    {
                        if (entries > 1) offs.Append(sepOffset);
                        offs.Append((x - anchor.X).ToString(CultureInfo.InvariantCulture));
                        offs.Append(sepInner);
                        offs.Append((y - anchor.Y).ToString(CultureInfo.InvariantCulture));
                        offs.Append(sepInner);
                        offs.Append(DmColor(c));
                    }
                    entries++;
                    if (entries >= maxColors) { truncated = true; stop = true; break; }
                }
            }
            colorCount = entries;

            string main = entries > 0 ? DmColor(mainColor) : "";
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("' 全图颜色查询 — 由 ImageDesigner 生成（三个参数：主色 / 偏移色 / 相似度）");
            sb.AppendLine("' 图像: " + w + "x" + h + "  非背景色像素: " + entries + " 个（含重复，第一点为主色，其余为相对偏移）" +
                (truncated ? "  [超出上限已截断]" : ""));
            sb.AppendLine("主色 ＝ \"" + main + "\"");
            sb.AppendLine("偏移色 ＝ \"" + offs.ToString() + "\"");
            sb.AppendLine("相似度 ＝ 1");
            sb.AppendLine("");
            sb.AppendLine("' 乐玩（图色_找色多点）");
            sb.AppendLine("lwts.图色_找色多点 （0, 0, " + (w - 1) + ", " + (h - 1) + ", 主色, 偏移色, 相似度）");
            sb.AppendLine("");
            sb.AppendLine("' 大漠（FindMultiColor）");
            sb.AppendLine("dm_ret = dm.FindMultiColor(0, 0, " + (w - 1) + ", " + (h - 1) + ", 主色, 偏移色, 相似度, 0, intX, intY)");
            sb.AppendLine("If intX >= 0 And intY >= 0 Then");
            sb.AppendLine("    ' 主色命中位置: intX, intY");
            sb.AppendLine("End If");
            return sb.ToString();
        }
    }
}
