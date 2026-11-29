using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace IconGen
{
    /// <summary>
    /// 生成 ImageDesigner 应用图标 assets\icon.ico。
    /// 设计：圆角渐变底 + 2x2 像素色块（作图/像素主题）+ 放大镜十字（找图/取色主题）。
    /// 每个尺寸独立绘制保证小尺寸清晰；≥64px 用 PNG 压缩项，≤64px 用 32bpp DIB 项
    /// （对 Windows 7 的旧图标管线最大兼容）。
    /// 用法：IconGen.exe <输出路径.ico>
    /// </summary>
    internal static class Program
    {
        private static void Main(string[] args)
        {
            string outPath = args != null && args.Length > 0 ? args[0] : "icon.ico";
            int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
            List<int> dims = new List<int>();
            List<byte[]> blobs = new List<byte[]>();
            foreach (int s in sizes)
            {
                using (Bitmap frame = DrawFrame(s))
                {
                    dims.Add(s);
                    blobs.Add(s >= 128 ? Png(frame) : Dib(frame));
                }
            }
            WriteIco(outPath, dims, blobs);
            Console.WriteLine("OK " + outPath + " (" + dims.Count + " 帧)");
        }

        // ---------- 绘制 ----------

        private static Bitmap DrawFrame(int s)
        {
            Bitmap b = new Bitmap(s, s, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float u = s / 256f;

                // 圆角渐变底
                RectangleF bg = new RectangleF(12 * u, 12 * u, 232 * u, 232 * u);
                using (GraphicsPath p = RoundRect(bg, 52 * u))
                {
                    using (LinearGradientBrush lgb = new LinearGradientBrush(
                        new RectangleF(0, 0, s, s),
                        Color.FromArgb(255, 76, 139, 224),
                        Color.FromArgb(255, 26, 56, 118), 55f))
                    {
                        g.FillPath(lgb, p);
                    }
                    using (Pen pen = new Pen(Color.FromArgb(220, 255, 255, 255), Math.Max(1f, 9 * u)))
                    {
                        g.DrawPath(pen, p);
                    }
                }

                // 2x2 像素色块
                Color[] cols =
                {
                    Color.FromArgb(255, 232, 76, 61),
                    Color.FromArgb(255, 242, 193, 78),
                    Color.FromArgb(255, 58, 166, 87),
                    Color.FromArgb(255, 235, 240, 248)
                };
                float sq = 50 * u, gap = 64 * u, x0 = 58 * u, y0 = 58 * u;
                for (int i = 0; i < 4; i++)
                {
                    RectangleF r = new RectangleF(x0 + (i % 2) * gap, y0 + (i / 2) * gap, sq, sq);
                    using (GraphicsPath sp = RoundRect(r, s >= 48 ? 10 * u : 0))
                    using (SolidBrush br = new SolidBrush(cols[i]))
                    {
                        g.FillPath(br, sp);
                    }
                }

                // 放大镜（手柄 → 玻璃 → 描环 → 十字）
                float cx = 168 * u, cy = 168 * u, rad = 56 * u;
                using (GraphicsPath hp = new GraphicsPath())
                {
                    hp.AddLine(cx + rad * 0.6f, cy + rad * 0.6f, cx + rad + 6 * u, cy + rad + 6 * u);
                    using (Pen hpen = new Pen(Color.FromArgb(240, 255, 255, 255), Math.Max(1f, 22 * u)))
                    {
                        hpen.StartCap = LineCap.Round;
                        hpen.EndCap = LineCap.Round;
                        g.DrawPath(hpen, hp);
                    }
                }
                RectangleF glass = new RectangleF(cx - rad, cy - rad, rad * 2, rad * 2);
                using (SolidBrush gl = new SolidBrush(Color.FromArgb(70, 255, 255, 255)))
                {
                    g.FillEllipse(gl, glass);
                }
                using (Pen ring = new Pen(Color.FromArgb(240, 255, 255, 255), Math.Max(1f, 16 * u)))
                {
                    g.DrawEllipse(ring, glass);
                }
                using (Pen cross = new Pen(Color.FromArgb(160, 255, 255, 255), Math.Max(1f, 6 * u)))
                {
                    g.DrawLine(cross, cx - rad * 0.55f, cy, cx + rad * 0.55f, cy);
                    g.DrawLine(cross, cx, cy - rad * 0.55f, cx, cy + rad * 0.55f);
                }
            }
            return b;
        }

        private static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = rad * 2;
            if (d <= 0 || r.Width <= d || r.Height <= d)
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---------- 编码 ----------

        private static byte[] Png(Bitmap b)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                b.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                return ms.ToArray();
            }
        }

        /// <summary>编码为 ICO 内部的 32bpp DIB（BITMAPINFOHEADER + 自底向上 BGRA + AND 掩码）。</summary>
        private static byte[] Dib(Bitmap b)
        {
            int w = b.Width, h = b.Height;
            byte[] xor = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                int srcY = h - 1 - y; // 自底向上
                for (int x = 0; x < w; x++)
                {
                    Color c = b.GetPixel(x, srcY);
                    int i = (y * w + x) * 4;
                    xor[i] = c.B; xor[i + 1] = c.G; xor[i + 2] = c.R; xor[i + 3] = c.A;
                }
            }
            int rowBytes = ((w + 31) / 32) * 4; // AND 掩码每行 4 字节对齐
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
                bw.Write(40);              // biSize
                bw.Write(w);               // biWidth
                bw.Write(h * 2);           // biHeight（XOR+AND）
                bw.Write((short)1);        // biPlanes
                bw.Write((short)32);       // biBitCount
                bw.Write(0);               // biCompression = BI_RGB
                bw.Write(xor.Length + and.Length);
                bw.Write(0); bw.Write(0); bw.Write(0);
                bw.Write(xor);
                bw.Write(and);
                return ms.ToArray();
            }
        }

        private static void WriteIco(string path, List<int> dims, List<byte[]> blobs)
        {
            using (FileStream fs = File.Create(path))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write((short)0);            // reserved
                bw.Write((short)1);            // type = icon
                bw.Write((short)dims.Count);
                int offset = 6 + 16 * dims.Count;
                for (int i = 0; i < dims.Count; i++)
                {
                    int s = dims[i];
                    bw.Write((byte)(s >= 256 ? 0 : s)); // 宽（256 写 0）
                    bw.Write((byte)(s >= 256 ? 0 : s)); // 高
                    bw.Write((byte)0);                  // 色数（32bpp 写 0）
                    bw.Write((byte)0);                  // 保留
                    bw.Write((short)1);                 // 平面数
                    bw.Write((short)32);                // 位深
                    bw.Write(blobs[i].Length);
                    bw.Write(offset);
                    offset += blobs[i].Length;
                }
                for (int i = 0; i < dims.Count; i++) bw.Write(blobs[i]);
            }
        }
    }
}
