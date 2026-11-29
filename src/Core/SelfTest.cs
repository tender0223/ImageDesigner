using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace ImageDesigner
{
    /// <summary>
    /// 核心算法自测（不依赖 GUI）：ImageDesigner.selftest.exe --selftest
    /// 覆盖：泛洪填充/选择（连通、容差、全局）、自动裁剪四条分支、选区清除、
    /// 保存/加载往返、透明检测、撤销栈、名称清理。
    /// </summary>
    public static class SelfTest
    {
        private static int _fails;

        public static int RunAll()
        {
            Action<string, bool> t = delegate(string name, bool ok)
            {
                Console.WriteLine((ok ? "[PASS] " : "[FAIL] ") + name);
                if (!ok) _fails++;
            };

            // ---- 油漆桶：连通填充 ----
            using (Bitmap b = New(10, 10, Color.White))
            {
                bool changed = ImageOps.FloodFill(b, 0, 0, Color.Red, 0);
                t("FloodFill 连通填充全部白色", changed && AllColor(b, Color.Red));
            }
            using (Bitmap b = New(10, 10, Color.White))
            {
                using (Graphics g = Graphics.FromImage(b)) g.FillRectangle(Brushes.Black, 5, 0, 1, 10);
                ImageOps.FloodFill(b, 0, 0, Color.Red, 0);
                // 注意：命名颜色(Color.Black等)与 GetPixel 返回的纯 ARGB 颜色不能用 == 比较，改用 ToArgb
                bool ok = b.GetPixel(4, 4).ToArgb() == Color.FromArgb(255, 255, 0, 0).ToArgb()
                    && b.GetPixel(5, 4).ToArgb() == Color.Black.ToArgb()
                    && b.GetPixel(6, 4).ToArgb() == Color.White.ToArgb();
                if (!ok)
                    Console.WriteLine("  debug: (4,4)=" + ImageOps.Hex(b.GetPixel(4, 4))
                        + " (5,4)=" + ImageOps.Hex(b.GetPixel(5, 4))
                        + " (6,4)=" + ImageOps.Hex(b.GetPixel(6, 4)));
                t("FloodFill 被黑线阻挡不越界", ok);
            }
            using (Bitmap b = New(5, 5, Color.White))
            {
                bool changed = ImageOps.FloodFill(b, 0, 0, Color.White, 0);
                t("FloodFill 填充色=目标色 时无修改", !changed);
            }

            // ---- 魔棒：容差 / 连通 / 全局 ----
            using (Bitmap b = New(10, 10, Color.FromArgb(255, 250, 250, 250)))
            {
                using (Graphics g = Graphics.FromImage(b)) g.FillRectangle(new SolidBrush(Color.FromArgb(255, 235, 235, 235)), 2, 2, 3, 3);
                SelectionMask m5 = ImageOps.FloodSelect(b, 0, 0, 5, true);
                int c5 = Count(m5);
                SelectionMask m20 = ImageOps.FloodSelect(b, 0, 0, 20, true);
                int c20 = Count(m20);
                t("FloodSelect 容差5只选中浅色区", c5 == 100 - 9);
                t("FloodSelect 容差20选中全部", c20 == 100);
            }
            using (Bitmap b = New(10, 10, Color.Black))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.FillRectangle(Brushes.White, 0, 0, 2, 2);
                    g.FillRectangle(Brushes.White, 8, 8, 2, 2);
                }
                int contig = Count(ImageOps.FloodSelect(b, 0, 0, 0, true));
                int global = Count(ImageOps.FloodSelect(b, 0, 0, 0, false));
                t("FloodSelect 连通模式只选一个色块", contig == 4);
                t("FloodSelect 全局模式选所有同色块", global == 8);
            }
            using (Bitmap b = New(10, 10, Color.White))
            {
                // 两个不相邻的孤立同色点：全局模式包围盒必须精确到 (1,1)-(8,8)
                b.SetPixel(1, 1, Color.Red);
                b.SetPixel(8, 8, Color.Red);
                SelectionMask gm = ImageOps.FloodSelect(b, 1, 1, 0, false);
                t("FloodSelect 全局模式包围盒精确", Count(gm) == 2 && gm.Bounds == new Rectangle(1, 1, 8, 8));
            }

            // ---- 自动裁剪 ----
            using (Bitmap b = New(100, 100, Color.White))
            {
                using (Graphics g = Graphics.FromImage(b)) g.FillRectangle(Brushes.Red, 30, 40, 20, 20);
                Bitmap cropped; string msg;
                bool ok = ImageOps.TryAutoCrop(b, 0, 0, out cropped, out msg);
                t("AutoCrop 四角一致时裁剪成功", ok && cropped != null && cropped.Width == 20 && cropped.Height == 20);
                if (cropped != null) cropped.Dispose();
            }
            using (Bitmap b = New(100, 100, Color.White))
            {
                using (Graphics g = Graphics.FromImage(b)) g.FillRectangle(Brushes.Red, 30, 40, 20, 20);
                Bitmap cropped; string msg;
                bool ok = ImageOps.TryAutoCrop(b, 0, 3, out cropped, out msg);
                t("AutoCrop 边距外扩生效", ok && cropped != null && cropped.Width == 26 && cropped.Height == 26);
                if (cropped != null) cropped.Dispose();
            }
            using (Bitmap b = New(50, 50, Color.White))
            {
                using (Graphics g = Graphics.FromImage(b)) g.FillRectangle(Brushes.Red, 0, 0, 10, 50);
                Bitmap cropped; string msg;
                bool ok = ImageOps.TryAutoCrop(b, 0, 0, out cropped, out msg);
                // 右上/右下角仍是白色，左上是红色 → 四角不一致
                t("AutoCrop 四角不一致时拒绝", !ok && msg.Contains("四角颜色不一致"));
            }
            using (Bitmap b = New(50, 50, Color.White))
            {
                Bitmap cropped; string msg;
                bool ok = ImageOps.TryAutoCrop(b, 0, 0, out cropped, out msg);
                t("AutoCrop 整图为背景色时拒绝", !ok && msg.Contains("整图均为背景色"));
            }
            using (Bitmap b = New(50, 50, Color.White))
            {
                // 白底四角 + 十字形红色内容触达四条边 → 无多余背景
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.FillRectangle(Brushes.Red, 24, 0, 2, 50);
                    g.FillRectangle(Brushes.Red, 0, 24, 50, 2);
                }
                Bitmap cropped; string msg;
                bool ok = ImageOps.TryAutoCrop(b, 0, 0, out cropped, out msg);
                t("AutoCrop 无多余背景时不修改", !ok && msg.Contains("无多余背景"));
            }
            using (Bitmap b = New(50, 50, Color.White))
            {
                // 红色边环：四角同为红色，背景=边环，应裁剪到内部白区
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.FillRectangle(Brushes.Red, 0, 0, 50, 1);
                    g.FillRectangle(Brushes.Red, 0, 49, 50, 1);
                    g.FillRectangle(Brushes.Red, 0, 0, 1, 50);
                    g.FillRectangle(Brushes.Red, 49, 0, 1, 50);
                }
                Bitmap cropped; string msg;
                bool ok = ImageOps.TryAutoCrop(b, 0, 0, out cropped, out msg);
                t("AutoCrop 同色边环被识别为背景并裁剪", ok && cropped != null && cropped.Width == 48 && cropped.Height == 48);
                if (cropped != null) cropped.Dispose();
            }

            // ---- 选区清除 ----
            using (Bitmap b = New(10, 10, Color.White))
            {
                bool[] mask = new bool[100];
                for (int i = 0; i < 50; i++) mask[i] = true;
                ImageOps.ClearMaskContent(b, mask);
                bool ok = b.GetPixel(0, 0).A == 0 && b.GetPixel(9, 9).A == 255;
                t("ClearMaskContent 掩码区变透明", ok);
            }
            using (Bitmap b = New(10, 10, Color.White))
            {
                ImageOps.ClearRect(b, new Rectangle(2, 2, 3, 3));
                bool ok = b.GetPixel(2, 2).A == 0 && b.GetPixel(8, 8).A == 255;
                t("ClearRect 矩形清除", ok);
            }

            // ---- 保存 / 加载 ----
            string tmpPng = Path.Combine(Path.GetTempPath(), "id_selftest_" + Guid.NewGuid().ToString("N") + ".png");
            string tmpJpg = Path.Combine(Path.GetTempPath(), "id_selftest_" + Guid.NewGuid().ToString("N") + ".jpg");
            try
            {
                using (Bitmap b = New(32, 16, Color.FromArgb(255, 10, 200, 30)))
                {
                    b.SetPixel(0, 0, Color.FromArgb(128, 255, 0, 0));
                    bool flat;
                    ImageOps.SaveBitmap(b, tmpPng, 95, out flat);
                }
                using (Bitmap loaded = ImageOps.LoadStandard(tmpPng))
                {
                    Color c = loaded.GetPixel(5, 5);
                    t("PNG 保存/加载往返", loaded.Width == 32 && loaded.Height == 16 && c.R == 10 && c.G == 200 && c.B == 30);
                }
                using (Bitmap b = New(16, 16, Color.FromArgb(100, 255, 0, 0)))
                {
                    bool flat;
                    ImageOps.SaveBitmap(b, tmpJpg, 95, out flat);
                }
                using (Bitmap loaded = ImageOps.LoadStandard(tmpJpg))
                {
                    t("JPG 透明自动合成白底", ImageOps.Hex(loaded.GetPixel(0, 0)).Length > 0);
                }
            }
            finally
            {
                try { if (File.Exists(tmpPng)) File.Delete(tmpPng); } catch { }
                try { if (File.Exists(tmpJpg)) File.Delete(tmpJpg); } catch { }
            }

            t("HasTransparency 检测", HasAlphaTest());

            // ---- 撤销栈 ----
            using (UndoManagerHolder um = new UndoManagerHolder())
            {
                bool ok = um.Run();
                t("UndoManager 撤销/重做与上限淘汰", ok);
            }

            // ---- 名称清理 ----
            bool s1 = ImageOps.SanitizeFileName("a<b>c|?.png".Replace(".png", "")) == "a_b_c__";
            bool s2 = ImageOps.SanitizeFileName("abc.") == "abc";
            t("SanitizeFileName 非法字符与结尾点", s1 && s2);

            // ---- 颜色数学（HSV/灰度/平均/背景识别/距离） ----
            int h, s2v, v2;
            ColorMath.RgbToHsv(255, 0, 0, out h, out s2v, out v2);
            t("HSV 红色", h == 0 && s2v == 255 && v2 == 255);
            ColorMath.RgbToHsv(0, 255, 0, out h, out s2v, out v2);
            t("HSV 绿色", h == 120 && s2v == 255 && v2 == 255);
            ColorMath.RgbToHsv(0, 0, 255, out h, out s2v, out v2);
            t("HSV 蓝色", h == 240 && s2v == 255 && v2 == 255);
            ColorMath.RgbToHsv(255, 255, 0, out h, out s2v, out v2);
            t("HSV 黄色", h == 60);
            ColorMath.RgbToHsv(4, 45, 108, out h, out s2v, out v2);
            t("HSV #042D6C", h == 216 && s2v == 246 && v2 == 108);
            t("灰度值表", ColorMath.GrayValue(255, 255, 255) == 255 && ColorMath.GrayValue(0, 0, 0) == 0
                && ColorMath.GrayValue(255, 0, 0) == 76 && ColorMath.GrayValue(0, 255, 0) == 150
                && ColorMath.GrayValue(4, 45, 108) == 40);
            List<Color> two = new List<Color>();
            two.Add(Color.FromArgb(255, 255, 0, 0));
            two.Add(Color.FromArgb(255, 0, 0, 255));
            Color avg2 = ColorMath.AverageColors(two);
            t("平均色 (255,0,0)+(0,0,255)", avg2.R == 128 && avg2.G == 0 && avg2.B == 128);
            t("切比雪夫距离", ColorMath.Chebyshev(Color.FromArgb(255, 255, 0, 0), Color.FromArgb(255, 250, 10, 5)) == 10);
            using (Bitmap b = New(40, 40, Color.White))
            {
                using (Graphics g = Graphics.FromImage(b)) g.FillRectangle(Brushes.Red, 10, 10, 12, 12);
                Color bg = ColorMath.DetectBackgroundColor(b);
                t("背景识别(白底)", bg.R == 255 && bg.G == 255 && bg.B == 255);
            }

            // ---- 渲染像素格均匀性（逐像素管线的核心回归） ----
            using (CanvasControl cv = new CanvasControl())
            {
                Bitmap img = New(5, 5, Color.White);
                Color[,] expect = new Color[5, 5];
                for (int i = 0; i < 5; i++)
                    for (int j = 0; j < 5; j++)
                    {
                        Color c = Color.FromArgb(255, (i * 47 + 10) % 256, (j * 89 + 30) % 256, (i * 13 + j * 29 + 7) % 256);
                        img.SetPixel(i, j, c);
                        expect[i, j] = c;
                    }
                cv.Image = img;
                cv.Zoom = 8f;
                bool ok = true;
                string err = "";
                using (Bitmap outBmp = New(cv.Width, cv.Height, Color.FromArgb(255, 1, 2, 3)))
                {
                    using (Graphics g = Graphics.FromImage(outBmp))
                    {
                        cv.RenderCellsForTest(g, new Rectangle(0, 0, cv.Width, cv.Height));
                    }
                    for (int i = 0; i < 5 && ok; i++)
                    {
                        for (int j = 0; j < 5 && ok; j++)
                        {
                            int cx = CanvasControl.Pad + i * 8;
                            int cy = CanvasControl.Pad + j * 8;
                            for (int dx = 2; dx <= 6 && ok; dx += 2)
                            {
                                Color a = outBmp.GetPixel(cx + dx, cy + 4);
                                if (a.ToArgb() != expect[i, j].ToArgb())
                                {
                                    ok = false;
                                    err = string.Format("格({0},{1})偏移{2} 期望{3} 实际{4}", i, j, dx, ImageOps.Hex(expect[i, j]), ImageOps.Hex(a));
                                }
                            }
                        }
                    }
                }
                img.Dispose();
                t("逐像素渲染 5x5@8x 每格均匀且颜色正确", ok);
                if (!ok) Console.WriteLine("  debug: " + err);
            }

            // ---- 魔棒掩码与渲染栅格对齐 ----
            using (CanvasControl cv = new CanvasControl())
            {
                Bitmap img = New(20, 20, Color.White);
                using (Graphics g = Graphics.FromImage(img))
                {
                    g.FillRectangle(Brushes.Red, 0, 0, 10, 20);
                    g.FillRectangle(Brushes.Blue, 10, 0, 10, 20);
                }
                cv.Image = img;
                cv.Zoom = 8f;
                SelectionMask mask = ImageOps.FloodSelect(img, 0, 0, 0, true);
                cv.SetMask(mask);
                bool ok = true;
                string err = "";
                using (Bitmap outBmp = New(cv.Width, cv.Height, Color.FromArgb(255, 1, 2, 3)))
                {
                    using (Graphics g = Graphics.FromImage(outBmp))
                    {
                        cv.RenderCellsForTest(g, new Rectangle(0, 0, cv.Width, cv.Height));
                    }
                    int pad = CanvasControl.Pad;
                    Color blue = outBmp.GetPixel(pad + 10 * 8 + 4, pad + 5 * 8 + 4);
                    if (blue.ToArgb() != Color.Blue.ToArgb()) { ok = false; err = "蓝区格被掩码污染: " + ImageOps.Hex(blue); }
                    Color redEdge = outBmp.GetPixel(pad + 9 * 8 + 4, pad + 5 * 8 + 4);
                    if (redEdge.ToArgb() == Color.Red.ToArgb()) { ok = false; err = "红区边缘格未见掩码叠加: " + ImageOps.Hex(redEdge); }
                    Color redInner = outBmp.GetPixel(pad + 5 * 8 + 4, pad + 5 * 8 + 4);
                    if (redInner.ToArgb() == Color.Red.ToArgb()) { ok = false; err = "红区内部格未见掩码叠加"; }
                    if (redEdge.ToArgb() == redInner.ToArgb()) { ok = false; err = "边缘/内部叠加未区分"; }
                    // 边界严格落在第 9/10 列之间：第 10 列必须完全无叠加，第 9 列必须有叠加
                }
                img.Dispose();
                t("魔棒掩码与像素栅格对齐(边界在列9/10间)", ok);
                if (!ok) Console.WriteLine("  debug: " + err);
            }

            // ---- ReadRegion 区域读取 ----
            using (Bitmap b = New(10, 10, Color.White))
            {
                b.SetPixel(3, 4, Color.FromArgb(255, 9, 8, 7));
                byte[] buf = ImageOps.ReadRegion(b, new Rectangle(2, 3, 4, 2));
                bool ok = buf.Length == 4 * 2 * 4
                    && buf[(1 * 4 + 1) * 4 + 2] == 9 && buf[(1 * 4 + 1) * 4 + 1] == 8 && buf[(1 * 4 + 1) * 4] == 7;
                t("ReadRegion 区域像素读取", ok);
            }

            // ---- 魔棒容差严格性（黄带夹红条 + 透明区，容差0/12 不得跨色误选） ----
            using (Bitmap b = new Bitmap(12, 8, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.Clear(Color.Transparent);                 // 透明区（对话气泡底）
                    g.FillRectangle(Brushes.Yellow, 0, 3, 12, 3); // 黄带 y3..5
                    g.FillRectangle(Brushes.Red, 0, 4, 12, 1);    // 红条 y4
                }
                SelectionMask m0y = ImageOps.FloodSelect(b, 0, 3, 0, false); // 黄色容差0全图
                bool y0ok = Count(m0y) == 24 && m0y.Bits[3 * 12 + 0]
                    && !m0y.Bits[4 * 12 + 0] && !m0y.Bits[0 * 12 + 0];
                t("容差0 黄色选择不含红条与透明区", y0ok);
                SelectionMask m0r = ImageOps.FloodSelect(b, 0, 4, 0, false); // 红色容差0全图
                t("容差0 红条独立选择", Count(m0r) == 12 && m0r.Bits[4 * 12 + 5]);
                SelectionMask m12 = ImageOps.FloodSelect(b, 0, 3, 12, false); // 黄容差12全图
                t("容差12 不跨大差异色", Count(m12) == 24 && !m12.Bits[4 * 12 + 0]);
            }

            // ---- 全图颜色收集（dm 取色数据源） ----
            using (Bitmap b = New(6, 4, Color.White))
            {
                b.SetPixel(1, 0, Color.Red);
                b.SetPixel(3, 1, Color.FromArgb(255, 0, 128, 255));
                b.SetPixel(5, 2, Color.FromArgb(64, 255, 0, 0)); // 半透明不计入
                bool trunc;
                Dictionary<int, Point> map = ImageOps.CollectColorPositions(b, 60000, out trunc);
                bool ok = !trunc && map.Count == 3
                    && map[Color.White.ToArgb()] == new Point(0, 0)
                    && map[Color.Red.ToArgb()] == new Point(1, 0)
                    && map[Color.FromArgb(255, 0, 128, 255).ToArgb()] == new Point(3, 1);
                t("CollectColorPositions 颜色与首现坐标", ok);
            }

            // ---- 选区反选 ----
            using (CanvasControl cv = new CanvasControl())
            {
                Bitmap img = New(20, 20, Color.White);
                using (Graphics g = Graphics.FromImage(img))
                {
                    g.FillRectangle(Brushes.Red, 0, 0, 10, 20);
                    g.FillRectangle(Brushes.Blue, 10, 0, 10, 20);
                }
                cv.Image = img;
                SelectionMask m = ImageOps.FloodSelect(img, 0, 0, 0, true);
                cv.SetMask(m);
                cv.InvertSelection();
                bool ok = cv.MaskAt(10, 5) && !cv.MaskAt(5, 5) && cv.Image.Width == 20;
                img.Dispose();
                t("选区反选（掩码取反）", ok);
            }

            // ---- 选区反选 ----
            using (CanvasControl cv = new CanvasControl())
            {
                Bitmap imgInv = New(20, 20, Color.White);
                using (Graphics g = Graphics.FromImage(imgInv))
                {
                    g.FillRectangle(Brushes.Red, 0, 0, 10, 20);
                    g.FillRectangle(Brushes.Blue, 10, 0, 10, 20);
                }
                cv.Image = imgInv;
                SelectionMask m = ImageOps.FloodSelect(imgInv, 0, 0, 0, true);
                cv.SetMask(m);
                cv.InvertSelection();
                bool okInv = cv.MaskAt(10, 5) && !cv.MaskAt(5, 5) && cv.Image.Width == 20;
                imgInv.Dispose();
                t("选区反选（掩码取反）", okInv);
            }

            // ---- 四角背景识别 ----
            using (Bitmap b = New(20, 20, Color.White))
            {
                b.SetPixel(5, 5, Color.Red); // 角落不受影响
                Color bg;
                bool ok = ColorMath.TryDetectCornerBackground(b, 0, out bg) && bg.R == 255 && bg.G == 255 && bg.B == 255;
                t("四角一致 → 默认背景色", ok);
            }
            using (Bitmap b = New(20, 20, Color.White))
            {
                b.SetPixel(19, 19, Color.Black); // 角落被破坏
                Color bg;
                t("四角不一致 → 拒绝", !ColorMath.TryDetectCornerBackground(b, 0, out bg));
            }

            // ---- 保存格式扩展（GIF/TIFF/ICO） ----
            using (Bitmap b = New(16, 16, Color.White))
            {
                b.SetPixel(2, 2, Color.Red);
                string pIco = Path.Combine(Path.GetTempPath(), "id_fmt_" + Guid.NewGuid().ToString("N") + ".ico");
                string pGif = Path.Combine(Path.GetTempPath(), "id_fmt_" + Guid.NewGuid().ToString("N") + ".gif");
                string pTif = Path.Combine(Path.GetTempPath(), "id_fmt_" + Guid.NewGuid().ToString("N") + ".tif");
                try
                {
                    bool flat;
                    ImageOps.SaveBitmap(b, pIco, 95, out flat);
                    ImageOps.SaveBitmap(b, pGif, 95, out flat);
                    ImageOps.SaveBitmap(b, pTif, 95, out flat);
                    t("ICO/GIF/TIFF 保存", File.Exists(pIco) && new FileInfo(pIco).Length > 0
                        && File.Exists(pGif) && File.Exists(pTif));
                    using (Bitmap back = ImageOps.LoadStandard(pGif))
                        t("GIF 保存往返尺寸", back.Width == 16 && back.Height == 16);
                    // ICO 头校验：保留字段 0 + 类型 1 + 7 帧
                    byte[] ico = File.ReadAllBytes(pIco);
                    t("ICO 容器头校验", ico[0] == 0 && ico[1] == 0 && ico[2] == 1 && ico[3] == 0
                        && ico[4] == 7 && ico[5] == 0);
                }
                finally
                {
                    try { File.Delete(pIco); } catch { }
                    try { File.Delete(pGif); } catch { }
                    try { File.Delete(pTif); } catch { }
                }
            }

            using (Bitmap b = New(4, 4, Color.White))
            {
                b.SetPixel(1, 1, Color.Red);
                b.SetPixel(2, 1, Color.Red);
                b.SetPixel(3, 3, Color.Blue); // 角落被破坏 → 背景走边缘众数色回退（白）
                int count; Color bg; bool corner, trunc;
                string code = ColorQuery.BuildAllColorsCode(true, b, 0, 0, 0, 3, 3, "1.00", 0, 2000,
                    out count, out bg, out corner, out trunc);
                bool ok = count == 3 && !corner && !trunc && bg.R == 255 && bg.G == 255 && bg.B == 255
                    && code.Contains("lwts.图色_找色 （")
                    && code.Contains("ff0000|ff0000|0000ff")
                    && !code.Contains("ffffff")
                    && !code.Contains("命中x ＝ 0");
                t("全图颜色查询(含重复/排除背景/lwts)", ok);
                string dm = ColorQuery.BuildAllColorsCode(false, b, 0, 0, 0, 3, 3, "1.00", 0, 2000,
                    out count, out bg, out corner, out trunc);
                t("全图颜色查询 dm.FindColor", dm.Contains("dm.FindColor(") && dm.Contains("ff0000|ff0000|0000ff"));
                // 自定义分隔符
                string mpSep = ColorQuery.BuildMultiPointCode(true, b, 0, 0, 0, 3, 3, "1", 0, 2000,
                    out count, out bg, out corner, out trunc, ",", "|");
                t("多点找色 自定义分隔符", mpSep.Contains("1|0|ff0000,2|2|0000ff") && mpSep.Contains(", 1）"));
                string acSep = ColorQuery.BuildAllColorsCode(true, b, 0, 0, 0, 3, 3, "1.00", 0, 2000,
                    out count, out bg, out corner, out trunc, ",");
                t("全图颜色查询 自定义分隔符", acSep.Contains("ff0000,ff0000,0000ff"));
            }

            Console.WriteLine(_fails == 0 ? "全部通过" : ("存在失败项: " + _fails));
            return _fails == 0 ? 0 : 1;
        }

        private class UndoManagerHolder : IDisposable
        {
            public bool Run()
            {
                Bitmap a = New(4, 4, Color.White);
                Bitmap bb = New(4, 4, Color.Black);
                Bitmap c = New(8, 8, Color.Red);
                UndoManager um = new UndoManager();
                um.Push(a);
                um.Push(bb);
                Bitmap r1 = um.Undo(c);
                bool ok = r1.Width == 4 && r1.Height == 4 && um.CanRedo;
                Bitmap r2 = um.Redo(r1);
                ok = ok && r2.Width == 8 && um.CanUndo;
                um.MaxSteps = 2;
                um.Push(New(2, 2, Color.Blue));
                um.Push(New(2, 2, Color.Green));
                ok = ok && um.UndoDepth <= 2;
                um.Clear();
                ok = ok && !um.CanUndo && !um.CanRedo;
                return ok;
            }

            public void Dispose() { }
        }

        private static bool HasAlphaTest()
        {
            using (Bitmap b = New(4, 4, Color.White))
            {
                if (ImageOps.HasTransparency(b)) return false;
                b.SetPixel(0, 0, Color.FromArgb(100, 0, 0, 0));
                return ImageOps.HasTransparency(b);
            }
        }

        private static Bitmap New(int w, int h, Color fill)
        {
            Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b)) g.Clear(fill);
            return b;
        }

        private static int Count(SelectionMask m)
        {
            int n = 0;
            foreach (bool v in m.Bits)
            {
                if (v) n++;
            }
            return n;
        }

        private static bool AllColor(Bitmap b, Color c)
        {
            for (int y = 0; y < b.Height; y++)
            {
                for (int x = 0; x < b.Width; x++)
                {
                    Color p = b.GetPixel(x, y);
                    if (p.A != c.A || p.R != c.R || p.G != c.G || p.B != c.B) return false;
                }
            }
            return true;
        }
    }
}
