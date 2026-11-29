using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ImageDesigner
{
    /// <summary>魔棒选区掩码：Bits 长度为 W*H，Bounds 为掩码包围盒。</summary>
    public class SelectionMask
    {
        public bool[] Bits;
        public Rectangle Bounds;
    }

    /// <summary>核心图像算法：泛洪选择/填充、自动裁剪、选区清除、安全保存等。</summary>
    public static class ImageOps
    {
        public static readonly string[] DefaultImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };

        // ---------- 像素缓冲 ----------
        // 32bppArgb 在内存中的字节序为 B,G,R,A（小端），下文 Match/填充均按此顺序访问。

        public static byte[] ToArgbBuffer(Bitmap bmp)
        {
            int w = bmp.Width, h = bmp.Height;
            byte[] buf = new byte[w * h * 4];
            BitmapData d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = d.Stride;
                if (stride == w * 4)
                {
                    Marshal.Copy(d.Scan0, buf, 0, buf.Length);
                }
                else
                {
                    for (int y = 0; y < h; y++)
                        Marshal.Copy(IntPtr.Add(d.Scan0, y * stride), buf, y * w * 4, w * 4);
                }
            }
            finally { bmp.UnlockBits(d); }
            return buf;
        }

        public static void FromArgbBuffer(Bitmap bmp, byte[] buf)
        {
            int w = bmp.Width, h = bmp.Height;
            BitmapData d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = d.Stride;
                if (stride == w * 4)
                {
                    Marshal.Copy(buf, 0, d.Scan0, buf.Length);
                }
                else
                {
                    for (int y = 0; y < h; y++)
                        Marshal.Copy(buf, y * w * 4, IntPtr.Add(d.Scan0, y * stride), w * 4);
                }
            }
            finally { bmp.UnlockBits(d); }
        }

        /// <summary>读取任意区域像素（越界自动截断）。返回按区域行优先的 BGRA 缓冲。</summary>
        public static byte[] ReadRegion(Bitmap bmp, Rectangle region)
        {
            Rectangle r = ClampRect(region, bmp.Width, bmp.Height);
            byte[] buf = new byte[Math.Max(0, r.Width) * Math.Max(0, r.Height) * 4];
            if (r.Width <= 0 || r.Height <= 0) return buf;
            BitmapData d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = d.Stride;
                for (int y = 0; y < r.Height; y++)
                    Marshal.Copy(IntPtr.Add(d.Scan0, (r.Y + y) * stride + r.X * 4), buf, y * r.Width * 4, r.Width * 4);
            }
            finally { bmp.UnlockBits(d); }
            return buf;
        }

        /// <summary>容差匹配：ARGB 四个通道逐一比较，最大允许差值为 tol（0 表示完全一致）。</summary>
        private static bool Match(byte[] buf, int byteIdx, int r0, int g0, int b0, int a0, int tol)
        {
            return Math.Abs(buf[byteIdx + 2] - r0) <= tol
                && Math.Abs(buf[byteIdx + 1] - g0) <= tol
                && Math.Abs(buf[byteIdx] - b0) <= tol
                && Math.Abs(buf[byteIdx + 3] - a0) <= tol;
        }

        // ---------- 魔棒 ----------

        /// <summary>
        /// 魔棒选择。contiguous=true 时为连通区域（扫描线种子填充）；
        /// contiguous=false 时为全图所有与种子颜色相近的像素（不连通）。
        /// </summary>
        public static SelectionMask FloodSelect(Bitmap bmp, int sx, int sy, int tol, bool contiguous)
        {
            int w = bmp.Width, h = bmp.Height;
            SelectionMask mask = new SelectionMask();
            mask.Bits = new bool[w * h];
            mask.Bounds = Rectangle.Empty;
            if (sx < 0 || sy < 0 || sx >= w || sy >= h) return mask;

            byte[] buf = ToArgbBuffer(bmp);
            int seedIdx = (sy * w + sx) * 4;
            int r0 = buf[seedIdx + 2], g0 = buf[seedIdx + 1], b0 = buf[seedIdx], a0 = buf[seedIdx + 3];

            if (!contiguous)
            {
                // 全图模式：单趟比较所有像素与种子色的相似度（不要求连通）
                // 包围盒按每个命中像素精确更新（此前按行更新的写法会把 maxY 错误扩大到最后一行）
                int minX = w, minY = h, maxX = -1, maxY = -1;
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        if (Match(buf, (row + x) * 4, r0, g0, b0, a0, tol))
                        {
                            mask.Bits[row + x] = true;
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                }
                if (maxX >= 0)
                    mask.Bounds = new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
                return mask;
            }

            // 连通模式：扫描线泛洪
            bool[] visited = new bool[w * h];
            Stack<int> stack = new Stack<int>();
            stack.Push(sy * w + sx);
            int mnx = w, mny = h, mxx = -1, mxy = -1;
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                if (visited[p]) continue;
                int x = p % w, y = p / w;
                int xl = x;
                while (xl > 0 && !visited[y * w + xl - 1] && Match(buf, (y * w + xl - 1) * 4, r0, g0, b0, a0, tol)) xl--;
                int xr = x;
                while (xr < w - 1 && !visited[y * w + xr + 1] && Match(buf, (y * w + xr + 1) * 4, r0, g0, b0, a0, tol)) xr++;
                for (int i = xl; i <= xr; i++)
                {
                    int q = y * w + i;
                    visited[q] = true;
                    mask.Bits[q] = true;
                    if (i < mnx) mnx = i;
                    if (i > mxx) mxx = i;
                    if (y < mny) mny = y;
                    if (y > mxy) mxy = y;
                }
                for (int i = xl; i <= xr; i++)
                {
                    if (y > 0)
                    {
                        int q = (y - 1) * w + i;
                        if (!visited[q] && Match(buf, q * 4, r0, g0, b0, a0, tol)) stack.Push(q);
                    }
                    if (y < h - 1)
                    {
                        int q = (y + 1) * w + i;
                        if (!visited[q] && Match(buf, q * 4, r0, g0, b0, a0, tol)) stack.Push(q);
                    }
                }
            }
            if (mxx >= 0)
                mask.Bounds = new Rectangle(mnx, mny, mxx - mnx + 1, mxy - mny + 1);
            return mask;
        }

        // ---------- 油漆桶 ----------

        /// <summary>油漆桶填充（连通区域，扫描线泛洪）。返回是否产生修改。</summary>
        public static bool FloodFill(Bitmap bmp, int sx, int sy, Color fill, int tol)
        {
            int w = bmp.Width, h = bmp.Height;
            if (sx < 0 || sy < 0 || sx >= w || sy >= h) return false;

            byte[] buf = ToArgbBuffer(bmp);
            int seedIdx = (sy * w + sx) * 4;
            int r0 = buf[seedIdx + 2], g0 = buf[seedIdx + 1], b0 = buf[seedIdx], a0 = buf[seedIdx + 3];
            byte fb = fill.B, fg = fill.G, fr = fill.R, fa = fill.A;
            if (r0 == fr && g0 == fg && b0 == fb && a0 == fa && tol == 0) return false;

            bool[] visited = new bool[w * h];
            Stack<int> stack = new Stack<int>();
            stack.Push(sy * w + sx);
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                if (visited[p]) continue;
                int x = p % w, y = p / w;
                int xl = x;
                while (xl > 0 && !visited[y * w + xl - 1] && Match(buf, (y * w + xl - 1) * 4, r0, g0, b0, a0, tol)) xl--;
                int xr = x;
                while (xr < w - 1 && !visited[y * w + xr + 1] && Match(buf, (y * w + xr + 1) * 4, r0, g0, b0, a0, tol)) xr++;
                for (int i = xl; i <= xr; i++)
                {
                    int q = y * w + i;
                    visited[q] = true;
                    int bi = q * 4;
                    buf[bi] = fb; buf[bi + 1] = fg; buf[bi + 2] = fr; buf[bi + 3] = fa;
                }
                for (int i = xl; i <= xr; i++)
                {
                    if (y > 0)
                    {
                        int q = (y - 1) * w + i;
                        if (!visited[q] && Match(buf, q * 4, r0, g0, b0, a0, tol)) stack.Push(q);
                    }
                    if (y < h - 1)
                    {
                        int q = (y + 1) * w + i;
                        if (!visited[q] && Match(buf, q * 4, r0, g0, b0, a0, tol)) stack.Push(q);
                    }
                }
            }
            FromArgbBuffer(bmp, buf);
            return true;
        }

        // ---------- 选区清除 ----------

        /// <summary>把掩码区域清为全透明（PNG 抠图常用）。</summary>
        public static void ClearMaskContent(Bitmap bmp, bool[] mask)
        {
            int w = bmp.Width, h = bmp.Height;
            byte[] buf = ToArgbBuffer(bmp);
            for (int q = 0; q < w * h; q++)
            {
                if (mask[q])
                {
                    int bi = q * 4;
                    buf[bi] = 0; buf[bi + 1] = 0; buf[bi + 2] = 0; buf[bi + 3] = 0;
                }
            }
            FromArgbBuffer(bmp, buf);
        }

        public static void ClearRect(Bitmap bmp, Rectangle r)
        {
            r = ClampRect(r, bmp.Width, bmp.Height);
            if (r.Width <= 0 || r.Height <= 0) return;
            byte[] buf = ToArgbBuffer(bmp);
            int w = bmp.Width;
            for (int y = r.Top; y < r.Bottom; y++)
                Array.Clear(buf, y * w * 4 + r.Left * 4, r.Width * 4);
            FromArgbBuffer(bmp, buf);
        }

        public static Rectangle ClampRect(Rectangle r, int w, int h)
        {
            r.Intersect(new Rectangle(0, 0, w, h));
            return r;
        }

        // ---------- 裁剪 ----------

        public static Bitmap CropBitmap(Bitmap src, Rectangle r)
        {
            r = ClampRect(r, src.Width, src.Height);
            Bitmap dst = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(dst))
            {
                g.DrawImage(src, new Rectangle(0, 0, r.Width, r.Height), r, GraphicsUnit.Pixel);
            }
            return dst;
        }

        // ---------- 自动裁剪 ----------
        // 规则：仅当四个角颜色一致时生效；从四条边泛洪出与角色相同的“背景连通区”，
        // 对剩余内容求包围盒并按边距外扩后裁剪。任一条件不满足则不裁剪，通过 message 提示原因。

        public static bool TryAutoCrop(Bitmap src, int tol, int padding, out Bitmap cropped, out string message)
        {
            cropped = null;
            int w = src.Width, h = src.Height;
            Color c1 = src.GetPixel(0, 0);
            Color c2 = src.GetPixel(w - 1, 0);
            Color c3 = src.GetPixel(0, h - 1);
            Color c4 = src.GetPixel(w - 1, h - 1);

            if (!SameColor(c1, c2, tol) || !SameColor(c1, c3, tol) || !SameColor(c1, c4, tol))
            {
                message = string.Format("四角颜色不一致，未裁剪。左上{0} 右上{1} 左下{2} 右下{3}（若为 JPEG 压缩噪声可调大容差）",
                    Hex(c1), Hex(c2), Hex(c3), Hex(c4));
                return false;
            }

            int r0 = c1.R, g0 = c1.G, b0 = c1.B, a0 = c1.A;
            byte[] buf = ToArgbBuffer(src);
            bool[] bg = new bool[w * h];
            Stack<int> stack = new Stack<int>();

            Action<int, int> pushIfBg = delegate(int x, int y)
            {
                int q = y * w + x;
                if (!bg[q] && Match(buf, q * 4, r0, g0, b0, a0, tol))
                {
                    bg[q] = true;
                    stack.Push(q);
                }
            };

            for (int x = 0; x < w; x++) { pushIfBg(x, 0); pushIfBg(x, h - 1); }
            for (int y = 0; y < h; y++) { pushIfBg(0, y); pushIfBg(w - 1, y); }

            while (stack.Count > 0)
            {
                int p = stack.Pop();
                int x = p % w, y = p / w;
                if (x > 0) pushIfBg(x - 1, y);
                if (x < w - 1) pushIfBg(x + 1, y);
                if (y > 0) pushIfBg(x, y - 1);
                if (y < h - 1) pushIfBg(x, y + 1);
            }

            int mnx = w, mny = h, mxx = -1, mxy = -1;
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (!bg[row + x])
                    {
                        if (x < mnx) mnx = x;
                        if (x > mxx) mxx = x;
                        if (y < mny) mny = y;
                        if (y > mxy) mxy = y;
                    }
                }
            }

            if (mxx < 0)
            {
                message = "整图均为背景色（四角同色），没有可保留的内容，未裁剪";
                return false;
            }
            if (mnx == 0 && mny == 0 && mxx == w - 1 && mxy == h - 1)
            {
                message = "四角颜色一致，但内容已铺满整图，无多余背景，未裁剪";
                return false;
            }

            int cx = Math.Max(0, mnx - padding);
            int cy = Math.Max(0, mny - padding);
            int cw = Math.Min(w, mxx + 1 + padding) - cx;
            int ch = Math.Min(h, mxy + 1 + padding) - cy;
            cropped = CropBitmap(src, new Rectangle(cx, cy, cw, ch));
            message = string.Format("已自动裁剪: 位置({0},{1}) 尺寸 {2}x{3} ← 原图 {4}x{5}", cx, cy, cw, ch, w, h);
            return true;
        }

        private static bool SameColor(Color a, Color b, int tol)
        {
            return Math.Abs(a.A - b.A) <= tol && Math.Abs(a.R - b.R) <= tol
                && Math.Abs(a.G - b.G) <= tol && Math.Abs(a.B - b.B) <= tol;
        }

        public static string Hex(Color c)
        {
            if (c.IsEmpty) return "--";
            return c.A == 255
                ? string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B)
                : string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", c.A, c.R, c.G, c.B);
        }

        // ---------- 打开 / 保存 ----------

        /// <summary>统一转成 32bppArgb，同时立即释放对源文件的占用（避免脚本侧覆盖文件时被锁）。</summary>
        public static Bitmap LoadStandard(string path)
        {
            using (Image src = Image.FromFile(path))
            {
                return new Bitmap(src);
            }
        }

        public static ImageFormat FormatFromExtension(string path)
        {
            string e = Path.GetExtension(path).ToLowerInvariant();
            if (e == ".jpg" || e == ".jpeg") return ImageFormat.Jpeg;
            if (e == ".bmp") return ImageFormat.Bmp;
            if (e == ".gif") return ImageFormat.Gif;
            if (e == ".tif" || e == ".tiff") return ImageFormat.Tiff;
            if (e == ".ico") return ImageFormat.Icon;
            return ImageFormat.Png;
        }

        private static ImageCodecInfo CodecFor(ImageFormat fmt)
        {
            foreach (ImageCodecInfo codec in ImageCodecInfo.GetImageEncoders())
            {
                if (codec.FormatID == fmt.Guid) return codec;
            }
            return null;
        }

        public static bool HasTransparency(Bitmap bmp)
        {
            byte[] buf = ToArgbBuffer(bmp);
            for (int i = 3; i < buf.Length; i += 4)
            {
                if (buf[i] < 255) return true;
            }
            return false;
        }

        public static Bitmap FlattenOnWhite(Bitmap src)
        {
            Bitmap dst = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppRgb);
            using (Graphics g = Graphics.FromImage(dst))
            {
                g.Clear(Color.White);
                g.DrawImage(src, 0, 0, src.Width, src.Height);
            }
            return dst;
        }

        /// <summary>
        /// 安全保存：先写同目录临时文件再替换目标，避免写一半损坏原文件；
        /// JPG 不支持透明时自动合成白底。
        /// </summary>
        public static bool SaveBitmap(Bitmap bmp, string path, int jpegQuality, out bool flattened)
        {
            flattened = false;
            FileInfo fi = new FileInfo(path);
            if (fi.Exists && fi.IsReadOnly)
                throw new IOException("目标文件为只读，无法保存: " + path);

            ImageFormat fmt = FormatFromExtension(path);
            Bitmap toSave = bmp;
            bool flatten = fmt == ImageFormat.Jpeg && HasTransparency(bmp);
            if (flatten)
            {
                toSave = FlattenOnWhite(bmp);
                flattened = true;
            }

            string tmp = path + ".~tmp";
            try
            {
                if (fmt == ImageFormat.Icon)
                {
                    // ICO 无 GDI+ 编码器：自建多帧图标容器（16~256 共 7 帧）
                    File.WriteAllBytes(tmp, BuildIcoBytes(bmp));
                }
                else if (fmt == ImageFormat.Jpeg)
                {
                    ImageCodecInfo codec = CodecFor(fmt);
                    using (EncoderParameters ep = new EncoderParameters(1))
                    using (EncoderParameter p = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)jpegQuality))
                    {
                        ep.Param[0] = p;
                        toSave.Save(tmp, codec, ep);
                    }
                }
                else
                {
                    toSave.Save(tmp, fmt);
                }

                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tmp, path, null);
                    }
                    catch (IOException)
                    {
                        File.Delete(path);
                        File.Move(tmp, path);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        File.Delete(path);
                        File.Move(tmp, path);
                    }
                }
                else
                {
                    File.Move(tmp, path);
                }
                return true;
            }
            finally
            {
                if (flatten) toSave.Dispose();
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        // ---------- ICO 多帧图标保存 ----------

        private static readonly int[] IcoFrameSizes = { 16, 24, 32, 48, 64, 128, 256 };

        /// <summary>把任意位图编码为多帧 ICO 容器（≤64px 用 32bpp DIB，≥128px 用 PNG 项）。</summary>
        public static byte[] BuildIcoBytes(Bitmap src)
        {
            List<int> dims = new List<int>();
            List<byte[]> blobs = new List<byte[]>();
            foreach (int s in IcoFrameSizes)
            {
                using (Bitmap frame = ScaleBitmap(src, s))
                {
                    dims.Add(s);
                    blobs.Add(s >= 128 ? PngBytes(frame) : DibBytes(frame));
                }
            }
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((short)0); // reserved
                bw.Write((short)1); // type = icon
                bw.Write((short)dims.Count);
                int offset = 6 + 16 * dims.Count;
                for (int i = 0; i < dims.Count; i++)
                {
                    int s = dims[i];
                    bw.Write((byte)(s >= 256 ? 0 : s));
                    bw.Write((byte)(s >= 256 ? 0 : s));
                    bw.Write((byte)0);
                    bw.Write((byte)0);
                    bw.Write((short)1);
                    bw.Write((short)32);
                    bw.Write(blobs[i].Length);
                    bw.Write(offset);
                    offset += blobs[i].Length;
                }
                for (int i = 0; i < dims.Count; i++) bw.Write(blobs[i]);
                return ms.ToArray();
            }
        }

        private static Bitmap ScaleBitmap(Bitmap src, int size)
        {
            Bitmap b = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(src, 0, 0, size, size);
            }
            return b;
        }

        private static byte[] PngBytes(Bitmap b)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                b.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        /// <summary>编码为 ICO 内部的 32bpp DIB（BITMAPINFOHEADER + 自底向上 BGRA + AND 掩码）。</summary>
        private static byte[] DibBytes(Bitmap b)
        {
            int w = b.Width, h = b.Height;
            byte[] xor = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                int srcY = h - 1 - y;
                for (int x = 0; x < w; x++)
                {
                    Color c = b.GetPixel(x, srcY);
                    int i = (y * w + x) * 4;
                    xor[i] = c.B; xor[i + 1] = c.G; xor[i + 2] = c.R; xor[i + 3] = c.A;
                }
            }
            int rowBytes = ((w + 31) / 32) * 4;
            byte[] and = new byte[rowBytes * h];
            for (int y = 0; y < h; y++)
            {
                int srcY = h - 1 - y;
                for (int x = 0; x < w; x++)
                {
                    if (b.GetPixel(x, srcY).A == 0)
                        and[y * rowBytes + x / 8] |= (byte)(0x80 >> (x % 8));
                }
            }
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write(40);
                bw.Write(w);
                bw.Write(h * 2);
                bw.Write((short)1);
                bw.Write((short)32);
                bw.Write(0);
                bw.Write(xor.Length + and.Length);
                bw.Write(0); bw.Write(0); bw.Write(0);
                bw.Write(xor);
                bw.Write(and);
                return ms.ToArray();
            }
        }

        // ---------- 文件枚举 / 名称清理 ----------

        public static HashSet<string> ParseExtensions(string extFilter)
        {
            HashSet<string> exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(extFilter))
            {
                foreach (string part in extFilter.Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string e = part.Trim().ToLowerInvariant();
                    if (e.Length == 0) continue;
                    if (!e.StartsWith(".")) e = "." + e;
                    exts.Add(e);
                }
            }
            if (exts.Count == 0)
            {
                foreach (string e in DefaultImageExtensions) exts.Add(e);
            }
            return exts;
        }

        /// <summary>枚举目录下图片文件；子目录无权限时跳过而不中断（批量场景的关键容错）。</summary>
        public static List<string> EnumerateImageFiles(string dir, string extFilter, bool includeSub)
        {
            List<string> result = new List<string>();
            HashSet<string> exts = ParseExtensions(extFilter);
            Walk(dir, exts, result, includeSub);
            result.Sort(StringComparer.CurrentCultureIgnoreCase);
            return result;
        }

        private static void Walk(string dir, HashSet<string> exts, List<string> result, bool sub)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    if (exts.Contains(Path.GetExtension(f))) result.Add(f);
                }
            }
            catch { }
            if (sub)
            {
                try
                {
                    foreach (string d in Directory.GetDirectories(dir)) Walk(d, exts, result, sub);
                }
                catch { }
            }
        }

        /// <summary>
        /// 收集整图出现过的颜色及其首现坐标（仅不透明像素，供 dm 找色脚本取色）。
        /// 唯一色数达到 limit 时停止并置 truncated（防止照片类图像撑爆内存）。
        /// </summary>
        public static Dictionary<int, Point> CollectColorPositions(Bitmap bmp, int limit, out bool truncated)
        {
            truncated = false;
            Dictionary<int, Point> map = new Dictionary<int, Point>();
            if (bmp == null) return map;
            int w = bmp.Width, h = bmp.Height;
            byte[] buf = ToArgbBuffer(bmp);
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    int bi = (row + x) * 4;
                    int a = buf[bi + 3];
                    if (a != 255) continue; // dm 屏幕找色只关心不透明像素
                    int argb = unchecked((int)(0xFF000000u | ((uint)buf[bi + 2] << 16) | ((uint)buf[bi + 1] << 8) | buf[bi]));
                    if (!map.ContainsKey(argb))
                    {
                        map[argb] = new Point(x, y);
                        if (map.Count >= limit)
                        {
                            truncated = true;
                            return map;
                        }
                    }
                }
            }
            return map;
        }

        /// <summary>把文件名基础部分中的非法字符替换为下划线，并去掉结尾的空格/点。</summary>
        public static string SanitizeFileName(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(name.Length);
            foreach (char c in name)
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            return sb.ToString().TrimEnd(' ', '.');
        }
    }
}
