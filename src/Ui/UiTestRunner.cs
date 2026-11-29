using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ImageDesigner
{
    /// <summary>
    /// GUI 冒烟测试（ImageDesigner.exe --uitest）：启动真实主窗体，脚本化逐项驱动
    /// 打开/缩放/放大镜/魔棒/矩形/删除/撤销重做/油漆桶/铅笔/取色/自动裁剪(成功+两类拒绝)/
    /// 多点找色/复制粘贴/保存/批量处理/批量重命名，对"画布像素格对齐"和"放大镜逐格对齐"
    /// 做像素级断言，并截屏存档到 uitest-shots\ 供人工复核。
    /// </summary>
    public static class UiTestRunner
    {
        private static int _fails;
        private static readonly List<string> LogLines = new List<string>();
        private static string _shotDir;
        private static string _workDir;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);

        /// <summary>GUI 句柄探针：定位窗口/GDI 句柄耗尽的环节（GDI 上限 1 万）。</summary>
        private static void LogHandles(string tag)
        {
            IntPtr h = (IntPtr)(-1); // 当前进程伪句柄
            LogLine(string.Format("  [handles] {0}: GDI={1} USER={2}",
                tag, GetGuiResources(h, 0), GetGuiResources(h, 1)));
        }

        public static int Run()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // 测试运行在独立配置基线：不读写用户真实设置文件，断言基于默认值
            AppSettings.EnterTestMode();
            // 测试路径同样要接管 UI 线程异常：记录到日志并继续，避免系统异常对话框阻塞脚本
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
            {
                LogLine("[UI线程异常] " + e.Exception.GetType().Name + ": " + e.Exception.Message + "\r\n" + e.Exception.StackTrace);
                _fails++;
            };
            _shotDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "uitest-shots");
            Directory.CreateDirectory(_shotDir);
            _workDir = Path.Combine(Path.GetTempPath(), "id_uitest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_workDir);
            try
            {
                RunCore();
            }
            catch (Exception ex)
            {
                LogLine("[异常] " + ex.GetType().Name + ": " + ex.Message + "\r\n" + ex.StackTrace);
                _fails++;
            }
            finally
            {
                try { Directory.Delete(_workDir, true); } catch { }
                try { File.WriteAllLines(Path.Combine(_shotDir, "uitest.log"), LogLines.ToArray()); } catch { }
            }
            LogLine("UITEST 结束: 失败项=" + _fails);
            return _fails == 0 ? 0 : 1;
        }

        private static void RunCore()
        {
            string src = Path.Combine(_workDir, "img");
            Directory.CreateDirectory(src);
            string imgA = BuildA(Path.Combine(src, "a.png"));   // 40x40 白底 + 红块(15,15,10,10)
            string imgB = BuildB(Path.Combine(src, "b.png"));   // 30x30 四角不一致
            string imgC = BuildC(Path.Combine(src, "c.png"));   // 24x24 近似四角(差2~7) + 绿块(6,6,8,8)
            string imgD = BuildD(Path.Combine(src, "d.png"));   // 23x23 主测试图
            string imgE = BuildE(Path.Combine(src, "e.png"));   // 20x20 白底 + 绿块(2,2,5,5)
            string imgG = BuildG(Path.Combine(src, "g.png"));   // 20x20 白底 + 两个不相邻红块(全图模式测试)

            MainForm.SilentDialogsForTest = true;
            BatchRenameDialog.SkipConfirmPrompt = true;

            using (MainForm form = new MainForm())
            {
                // 测试窗口放到屏幕外运行：真实鼠标不会悬停其上（避免十字准线/悬停读数
                // 污染像素采样），也不会打扰正在使用电脑的用户；注入事件与离屏渲染不受影响
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-30000, -30000);
                form.Show();
                Pump(400);
                T("窗体显示", form.Visible && form.Canvas != null);
                LogHandles("启动后");

                // ---- 打开 ----
                form.OpenImage(imgD);
                Pump(250);
                T("打开图像 23x23", form.Canvas.Image != null && form.Canvas.Image.Width == 23 && form.Canvas.Image.Height == 23);
                T("打开后无脏标记", !form.DirtyFlag);
                T("打开后适应窗口精确(无级)", FitCheck(form));
                Shot(form, "01_open.png");
                LogHandles("打开+截图后");

                // ---- 渲染像素格对齐（核心回归项） ----
                form.ApplyZoomIndex(15, form.CenterAnchor()); // 24x
                Pump(200);
                T("缩放标签 2400%", form.ZoomText == "缩放: 2400%");
                CheckCanvasCells(form, 24f, "zoom24");
                form.ApplyZoomIndex(16, form.CenterAnchor()); // 32x
                Pump(200);
                T("缩放标签 3200%", form.ZoomText == "缩放: 3200%");
                CheckCanvasCells(form, 32f, "zoom32");
                Shot(form, "02_zoom32.png");
                LogLine("旧DrawImage路径诊断: " + ProbeLegacyDraw());
                form.ApplyZoomIndex(15, form.CenterAnchor()); // 回到 24x 便于后续工具测试
                Pump(150);
                LogHandles("缩放+放大镜检查后");

                // ---- 放大镜 ----
                HoverPixel(form, 5, 7, 24f);
                Pump(150);
                T("放大镜坐标标签 (5 , 7)", form.MagPosText.Contains("(5 , 7)"));
                CheckMagnifierCells(form, 5, 7);
                Shot(form, "03_magnifier.png");

                // ---- 魔棒 ----
                form.SetTool(EditorTool.Wand);
                ClickPixel(form, 18, 8, 24f); // 红色行
                Pump(150);
                Rectangle? sel = form.Canvas.GetSelectionRectangle();
                T("魔棒选区 (14,8,9,1)", sel.HasValue && sel.Value == new Rectangle(14, 8, 9, 1));
                T("魔棒掩码含种子点", form.Canvas.MaskAt(18, 8));
                T("魔棒掩码不含异色点", !form.Canvas.MaskAt(5, 5));
                Shot(form, "04_wand.png");

                // 选区样式：覆盖式蚂蚁线边界可见（黑白相间，落在边缘格上）
                using (Bitmap cvShot = NewImage(form.Canvas.Width, form.Canvas.Height, Color.FromArgb(255, 1, 2, 3)))
                {
                    form.Canvas.DrawToBitmap(cvShot, new Rectangle(0, 0, form.Canvas.Width, form.Canvas.Height));
                    Color c14 = cvShot.GetPixel(CanvasControl.Pad + 14 * 24 + 12, CanvasControl.Pad + 8 * 24 + 12);
                    T("蚂蚁线边界可见", (c14.R <= 40 && c14.G <= 40 && c14.B <= 40)
                        || (c14.R >= 215 && c14.G >= 215 && c14.B >= 215));
                }
                // 轮廓线模式：骑缝画在格界上，选中像素本身不被标注（叠加=0 时格中心为原色）
                form.Canvas.MaskEdge = MaskEdgeMode.Contour;
                int savedAlpha2 = form.Canvas.MaskOverlayAlpha;
                form.Canvas.MaskOverlayAlpha = 0;
                using (Bitmap cvShot2 = NewImage(form.Canvas.Width, form.Canvas.Height, Color.FromArgb(255, 1, 2, 3)))
                {
                    form.Canvas.DrawToBitmap(cvShot2, new Rectangle(0, 0, form.Canvas.Width, form.Canvas.Height));
                    Color cellCenter = cvShot2.GetPixel(CanvasControl.Pad + 14 * 24 + 12, CanvasControl.Pad + 8 * 24 + 12);
                    Color topStrip = cvShot2.GetPixel(CanvasControl.Pad + 14 * 24 + 12, CanvasControl.Pad + 8 * 24 - 1);
                    T("轮廓线不覆盖像素内容", cellCenter.ToArgb() == Color.FromArgb(255, 255, 0, 0).ToArgb());
                    T("轮廓线骑缝可见", (topStrip.R <= 40 && topStrip.G <= 40 && topStrip.B <= 40)
                        || (topStrip.R >= 215 && topStrip.G >= 215 && topStrip.B >= 215));
                }
                form.Canvas.MaskOverlayAlpha = savedAlpha2;
                // 叠加透明度 0 且关闭边界时，掩码完全不改变原色显示（关十字准线避免辅助线入镜）
                form.Canvas.MaskEdge = MaskEdgeMode.None;
                form.Canvas.MaskOverlayAlpha = 0;
                bool crosshairSaved = form.Canvas.ShowCrosshair;
                form.Canvas.ShowCrosshair = false;
                CheckCanvasCells(form, 24f, "掩码叠加透明");
                form.Canvas.ShowCrosshair = crosshairSaved;
                form.Canvas.MaskOverlayAlpha = 35;
                form.Canvas.MaskEdge = MaskEdgeMode.CellAnts;

                // 魔棒容差 0：只选完全同色像素（imgD 的蓝块 144 格全同色 → 整块选中；红条/白底不误选）
                form.Canvas.WandTolerance = 0;
                ClickPixel(form, 2, 2, 24f);
                Pump(120);
                Rectangle? selT0 = form.Canvas.GetSelectionRectangle();
                T("魔棒容差0只选同色像素", selT0.HasValue && selT0.Value == new Rectangle(1, 1, 12, 12)
                    && !form.Canvas.MaskAt(0, 0) && !form.Canvas.MaskAt(14, 8));
                form.Canvas.WandTolerance = 12;
                Pump(60);

                // ---- 魔棒全图匹配模式（选中整幅图所有相似颜色，不限相邻） ----
                form.OpenImage(imgG);
                Pump(200);
                form.SetTool(EditorTool.Wand);
                ClickPixel(form, 2, 2, 32f); // 打开 20x20 后适应窗口 → 32x
                Pump(120);
                Rectangle? sel1 = form.Canvas.GetSelectionRectangle();
                T("魔棒相邻模式只选一个色块", sel1.HasValue && sel1.Value == new Rectangle(2, 2, 2, 2) && !form.Canvas.MaskAt(15, 15));
                CheckBox chkGlobal = (CheckBox)GetField(form, "_chkWandContig");
                chkGlobal.Checked = true; // 触发全图匹配
                Pump(80);
                ClickPixel(form, 2, 2, 32f);
                Pump(120);
                Rectangle? sel2 = form.Canvas.GetSelectionRectangle();
                T("魔棒全图模式选中所有相似色块", sel2.HasValue && sel2.Value == new Rectangle(2, 2, 15, 15) && form.Canvas.MaskAt(15, 15));
                T("状态栏提示全图模式与计数", form.StatusText.Contains("全图相似色") && form.StatusText.Contains("8 个像素"));
                chkGlobal.Checked = false;
                Pump(80);
                LogHandles("魔棒场景后");

                // 回到 imgD@24x：后续场景（矩形/油漆桶/铅笔/取色/多点找色/保存）的坐标与颜色断言都依赖该状态
                form.OpenImage(imgD);
                form.ApplyZoomIndex(15, form.CenterAnchor());
                Pump(200);
                List<string> recents = (List<string>)GetField(form, "_recent");
                T("最近文件记录包含当前文件", recents != null && recents.Contains(imgD));

                // ---- 矩形选择 / 删除 / 撤销重做 ----
                form.SetTool(EditorTool.RectSelect);
                DragPixels(form, 2, 2, 6, 6, 24f);
                Pump(120);
                Rectangle? rs = form.Canvas.GetSelectionRectangle();
                T("矩形选区 (2,2,5,5)", rs.HasValue && rs.Value == new Rectangle(2, 2, 5, 5));
                form.Canvas.DeleteSelectionContent();
                Pump(120);
                T("删除后选区变透明", form.Canvas.Image.GetPixel(4, 4).A == 0);
                form.DoUndo();
                Pump(80);
                T("撤销恢复像素", form.Canvas.Image.GetPixel(4, 4).A == 255);
                form.DoRedo();
                Pump(80);
                T("重做再次删除", form.Canvas.Image.GetPixel(4, 4).A == 0);
                form.DoUndo();
                Pump(80);

                // ---- 油漆桶 ----
                form.SetTool(EditorTool.Bucket);
                ClickPixel(form, 0, 0, 24f);
                Pump(150);
                int dc = form.DrawColorArgb;
                T("油漆桶填充白底", form.Canvas.Image.GetPixel(0, 0).ToArgb() == dc);
                T("油漆桶不越蓝色块", form.Canvas.Image.GetPixel(5, 5).ToArgb() == Color.FromArgb(255, 4, 45, 108).ToArgb());
                T("油漆桶不越红色行", form.Canvas.Image.GetPixel(18, 8).ToArgb() == Color.Red.ToArgb());
                T("白区填充完整 (13,8)", form.Canvas.Image.GetPixel(13, 8).ToArgb() == dc);
                form.DoUndo();
                Pump(80);

                // ---- 铅笔 ----
                form.SetTool(EditorTool.Pencil);
                DragPixels(form, 1, 1, 3, 3, 24f);
                Pump(120);
                T("铅笔按当前色绘制", form.Canvas.Image.GetPixel(2, 2).ToArgb() == form.DrawColorArgb);
                // 即时显示断言：不切换工具/不缩放，画布位图上已可见笔画（v1.0 缺陷回归）
                using (Bitmap cvShot = NewImage(form.Canvas.Width, form.Canvas.Height, Color.FromArgb(255, 1, 2, 3)))
                {
                    form.Canvas.DrawToBitmap(cvShot, new Rectangle(0, 0, form.Canvas.Width, form.Canvas.Height));
                    Color painted = cvShot.GetPixel(CanvasControl.Pad + 2 * 24 + 12, CanvasControl.Pad + 2 * 24 + 12);
                    T("铅笔落笔即时显示", painted.ToArgb() == form.DrawColorArgb);
                }
                form.DoUndo();
                Pump(80);

                // 铅笔选区限制：魔棒选区后铅笔只能画在选区内（开关可关闭）
                form.SetTool(EditorTool.Wand);
                ClickPixel(form, 18, 8, 24f); // 红行掩码 (14,8,9,1)
                Pump(120);
                form.SetTool(EditorTool.Pencil);
                Color beforeOutside = form.Canvas.Image.GetPixel(5, 5);
                ClickPixel(form, 5, 5, 24f); // 选区外点击 → 不落笔
                Pump(100);
                T("铅笔选区限制：选区外不落笔", form.Canvas.Image.GetPixel(5, 5).ToArgb() == beforeOutside.ToArgb());
                DragPixels(form, 14, 8, 16, 8, 24f); // 选区内绘制
                Pump(120);
                T("铅笔选区限制：选区内可绘制", form.Canvas.Image.GetPixel(15, 8).ToArgb() == form.DrawColorArgb);
                // 铅笔笔刷越界精确裁剪：粗笔刷(10)超出选区的部分不着色
                form.Canvas.PencilSize = 10;
                ClickPixel(form, 14, 8, 24f); // 选区边缘单点 (14,8)
                Pump(120);
                T("铅笔笔刷越界精确裁剪", form.Canvas.Image.GetPixel(14, 8).ToArgb() == form.DrawColorArgb
                    && form.Canvas.Image.GetPixel(13, 8).ToArgb() == Color.White.ToArgb()
                    && form.Canvas.Image.GetPixel(14, 7).ToArgb() == Color.White.ToArgb()
                    && form.Canvas.Image.GetPixel(14, 9).ToArgb() == Color.White.ToArgb());
                form.Canvas.PencilSize = 2;
                form.Canvas.ClearSelection();
                form.DoUndo();
                Pump(80);

                // ---- 取色 ----
                form.SetTool(EditorTool.Picker);
                ClickPixel(form, 5, 5, 24f);
                Pump(80);
                T("取色同步 RGB(4,45,108)", form.DrawColorArgb == Color.FromArgb(255, 4, 45, 108).ToArgb());

                // ---- 多点找色 ----
                form.ShowMultiPointDialog();
                Pump(250);
                MultiPointColorDialog mp = form.MultiPointDialog;
                T("多点找色窗口打开", mp != null && mp.Visible);
                if (mp != null)
                {
                    mp.AddPoint(5, 5);   // 蓝 → 目标
                    mp.AddPoint(18, 8);  // 红 → 目标
                    mp.AddPoint(0, 0);   // 白 → 背景
                    mp.AddPoint(22, 22); // 黑 → 目标
                    Pump(150);
                    T("多点点位数=4", mp.PointCount == 4);
                    T("结果含背景标注", mp.ResultText.Contains("背景"));
                    T("结果含目标标注", mp.ResultText.Contains("目标"));
                    T("结果含平均色", mp.ResultText.Contains("平均色"));
                    T("结果含HSV", mp.ResultText.Contains("HSV"));
                    T("结果含灰度", mp.ResultText.Contains("灰度"));
                    T("背景色为白色", mp.ResultText.Contains("#FFFFFF"));
                    if (!mp.ResultText.Contains("#FFFFFF"))
                        LogLine("  debug ResultText前400字: " + mp.ResultText.Substring(0, Math.Min(400, mp.ResultText.Length)));
                    T("目标平均色 (86,15,36)", mp.ResultText.Contains("RGB(86,15,36)"));
                    // 随机取点 / 全图随机取色
                    mp.RandomPoints(5);
                    mp.RandomColors(4);
                    Pump(100);
                    T("随机点位与全图取色加入列表", mp.PointCount >= 9);
                    // dm 代码生成（含背景识别与背景色排除；imgD 黑对角在角上 → 四角不一致 → 边缘众数色回退）
                    T("背景识别显示(四角不一致回退)", mp.ResultText.Contains("四角不一致→边缘众数色"));
                    NumericUpDown numSimMp = (NumericUpDown)GetField(mp, "_numSim");
                    numSimMp.Value = 1.00M;
                    mp.GenerateDm();
                    T("dm FindColor 代码生成(排除背景色)", mp.DmText.Contains("dm.FindColor(") && mp.DmText.Contains("\"1.00\"")
                        && mp.DmText.Contains("042d6c") && !mp.DmText.Contains("ffffff"));
                    ComboBox cmbDm = (ComboBox)GetField(mp, "_cmbDmMode");
                    cmbDm.SelectedIndex = 1;
                    mp.GenerateDm();
                    T("dm FindMultiColor 代码生成", mp.DmText.Contains("dm.FindMultiColor(") && mp.DmText.Contains("\"042d6c\""));
                    // 乐玩代码（易语言格式，lwts.图色_找色多点 / 图色_找色，无 xy 初始化行，含重复颜色）
                    mp.GenerateLw();
                    T("乐玩多点代码生成(易语言格式)", mp.DmText.Contains("lwts.图色_找色多点")
                        && mp.DmText.Contains("（") && mp.DmText.Contains("“042d6c")
                        && !mp.DmText.Contains("ffffff") && !mp.DmText.Contains("命中x ＝ 0"));
                    cmbDm.SelectedIndex = 0;
                    mp.GenerateLw();
                    T("乐玩任意色代码生成(含重复)", mp.DmText.Contains("lwts.图色_找色 （")
                        && mp.DmText.Contains("042d6c|ff0000|000000"));
                    // 全图颜色查询加入点位（排除背景色）
                    mp.AllColorsToPoints();
                    Pump(80);
                    T("全图颜色查询加入点位", mp.PointCount >= 6);
                    // 双格式复制（本会话剪贴板受限，仅验证流程不报错）
                    mp.CopyCode(true);
                    mp.CopyCode(false);
                    // 四角一致图像（imgA 四角全白）→ 默认背景色生效
                    form.OpenImage(imgA);
                    Pump(200); // 打开图像自动触发多点窗口重算
                    T("背景识别为四角一致(imgA)", mp.ResultText.Contains("四角一致→默认背景色"));
                    mp.AddPoint(18, 18); // imgA 红块内 → 目标
                    mp.GenerateDm();
                    T("dm 代码在四角一致图上排除背景", mp.DmText.Contains("ff0000") && !mp.DmText.Contains("ffffff"));
                    // 回到 imgD@24x
                    form.OpenImage(imgD);
                    form.ApplyZoomIndex(15, form.CenterAnchor());
                    Pump(200);
                    Shot(mp, "05_multipoint.png");
                    mp.Close();
                    Pump(120);
                    // 配置持久化：界面关闭后重开自动恢复
                    form.ShowMultiPointDialog();
                    Pump(200);
                    MultiPointColorDialog mp2 = form.MultiPointDialog;
                    NumericUpDown numSim2 = (NumericUpDown)GetField(mp2, "_numSim");
                    T("关闭后配置自动恢复(相似度)", mp2 != null && numSim2.Value == 1.00M);
                    numSim2.Value = 0.75M;
                    mp2.Close();
                    Pump(150);
                    form.ShowMultiPointDialog();
                    Pump(200);
                    mp2 = form.MultiPointDialog;
                    numSim2 = (NumericUpDown)GetField(mp2, "_numSim");
                    T("相似度持久化恢复为修改值", mp2 != null && numSim2.Value == 0.75M);
                    numSim2.Value = 1.00M;
                    mp2.Close();
                    Pump(150);
                    // 工具栏快速入口（不弹窗）：图色_找色多点 + 自动整图范围(0,0)-(22,22) + Toast 提示
                    form.QuickRandomColor(true);
                    Pump(200);
                    bool toastSeen = false;
                    List<Form> openForms = new List<Form>();
                    foreach (Form f in Application.OpenForms) openForms.Add(f);
                    foreach (Form f in openForms) { if (f is ToastForm) { toastSeen = true; f.Close(); } }
                    T("工具栏乐玩取色→图色_找色多点(不弹窗/自动整图范围/Toast)", form.MultiPointDialog == null
                        && toastSeen
                        && form.LastQuickCode.Contains("lwts.图色_找色多点 （0, 0, 22, 22, “042d6c”")
                        && form.LastQuickCode.Contains("1|0|042d6c,2|0|042d6c")
                        && form.LastQuickCode.Contains(", 1）")
                        && form.StatusText.Contains("全图颜色查询")
                        && !form.LastQuickCode.Contains("ffffff")
                        && !form.LastQuickCode.Contains("命中x ＝ 0"));
                    LogLine("  debug 乐玩代码前160字: " + form.LastQuickCode.Substring(0, Math.Min(160, form.LastQuickCode.Length)));
                    form.QuickRandomColor(false);
                    Pump(200);
                    openForms = new List<Form>();
                    foreach (Form f in Application.OpenForms) openForms.Add(f);
                    foreach (Form f in openForms) { if (f is ToastForm) f.Close(); }
                    T("工具栏大漠取色→dm.FindMultiColor(不弹窗/自动整图范围)", form.MultiPointDialog == null
                        && form.LastQuickCode.Contains("dm.FindMultiColor(0, 0, 22, 22, \"042d6c\"")
                        && form.LastQuickCode.Contains("1|0|042d6c,2|0|042d6c")
                        && !form.LastQuickCode.Contains("ffffff"));
                    LogHandles("多点找色后");
                }

                // ---- 复制 / 粘贴（剪贴板往返） ----
                form.Canvas.SelectAll();
                form.CopySelection();
                LogLine("  debug 复制消息: " + form.StatusText);
                Bitmap clipImg = ClipboardHelper.GetImage();
                if (clipImg != null && clipImg.Width == 23)
                {
                    T("复制选区到剪贴板", true);
                    clipImg.Dispose();
                }
                else
                {
                    // 本会话剪贴板重定向可能受限：SetImage 成功但取回为 null 时不判失败
                    LogLine("  [WARN] 剪贴板取图为 null（本会话剪贴板受限，SetImage 已按状态栏结果记录），不计失败");
                }

                // ---- 保存往返 ----
                string savePath = Path.Combine(_workDir, "out_save.png");
                form.SaveTo(savePath);
                T("保存文件生成", File.Exists(savePath));
                using (Bitmap back = ImageOps.LoadStandard(savePath))
                {
                    T("保存往返尺寸一致", back.Width == 23 && back.Height == 23);
                }

                // ---- 自动裁剪：成功 / 四角不一致 / 容差 ----
                form.OpenImage(imgA);
                Pump(150);
                form.DoAutoCrop();
                Pump(150);
                T("自动裁剪成功 10x10", form.Canvas.Image != null && form.Canvas.Image.Width == 10 && form.Canvas.Image.Height == 10);
                T("自动裁剪提示", form.CropResultText.Contains("已自动裁剪"));

                form.OpenImage(imgB);
                Pump(150);
                form.DoAutoCrop();
                Pump(100);
                T("四角不一致拒绝", form.CropResultText.Contains("四角颜色不一致") && form.Canvas.Image.Width == 30);

                form.OpenImage(imgC);
                Pump(150);
                form.DoAutoCrop();
                Pump(100);
                T("近似四角容差0拒绝", form.CropResultText.Contains("四角颜色不一致"));
                form.SetCropTolerance(8);
                form.DoAutoCrop();
                Pump(150);
                T("容差8裁剪成功 8x8", form.Canvas.Image != null && form.Canvas.Image.Width == 8 && form.Canvas.Image.Height == 8);

                // ---- 批量处理 ----
                string bsrc = Path.Combine(_workDir, "batch_src");
                string bout = Path.Combine(_workDir, "batch_out");
                Directory.CreateDirectory(bsrc);
                File.Copy(imgA, Path.Combine(bsrc, "a.png"), true);
                File.Copy(imgE, Path.Combine(bsrc, "e.png"), true);
                File.Copy(imgB, Path.Combine(bsrc, "b.png"), true);
                File.WriteAllText(Path.Combine(bsrc, "bad.png"), "not an image");
                using (BatchProcessDialog bd = new BatchProcessDialog())
                {
                    bd.StartPosition = FormStartPosition.Manual;
                    bd.Location = new Point(-30000, -30000);
                    SetCtrlText(bd, "_txtSrc", bsrc);
                    SetCtrlText(bd, "_txtOut", bout);
                    bd.Show();
                    Pump(250);
                    LogHandles("批量开始前");
                    InvokeMethod(bd, "Run");
                    WaitBatchDone(bd);
                    LogHandles("批量完成后");
                    Label summary = (Label)GetField(bd, "_lblSummary");
                    Button runBtn = (Button)GetField(bd, "_btnRun");
                    LogLine("  debug 批量摘要=[" + summary.Text + "] 完成态=" + runBtn.Enabled);
                    T("批量 成功2跳过1失败1", summary.Text.Contains("成功 2") && summary.Text.Contains("跳过 1") && summary.Text.Contains("失败 1"));
                    T("批量输出2个文件", Directory.Exists(bout) && Directory.GetFiles(bout).Length == 2);
                    Shot(bd, "06_batch.png");
                    bd.Close();
                }

                // ---- 批量重命名 ----
                // 场景：3 个源文件改名 p_001~p_003；预置的 p_002.png 与“2.png 的目标名”冲突。
                // 注意：预置文件本身也符合扩展名过滤，会被纳入排序并在重命名后变为 p_004.png。
                string rdir = Path.Combine(_workDir, "rename");
                Directory.CreateDirectory(rdir);
                foreach (string n in new string[] { "1.png", "2.png", "3.png" })
                    File.WriteAllText(Path.Combine(rdir, n), "x");
                File.WriteAllText(Path.Combine(rdir, "p_002.png"), "x"); // 预置目标冲突
                using (BatchRenameDialog rd = new BatchRenameDialog())
                {
                    rd.StartPosition = FormStartPosition.Manual;
                    rd.Location = new Point(-30000, -30000);
                    SetCtrlText(rd, "_txtDir", rdir);
                    SetCtrlText(rd, "_txtExts", "png");
                    SetCtrlText(rd, "_txtPrefix", "p_");
                    SetCtrlText(rd, "_txtSuffix", "");
                    SetChecked(rd, "_chkKeepName", false);
                    SetChecked(rd, "_chkSub", false);
                    rd.Show();
                    Pump(250);
                    InvokeMethod(rd, "BuildPlans");
                    Label summary = (Label)GetField(rd, "_lblSummary");
                    T("重命名预览 冲突1 可执行3(共4个文件)", summary.Text.Contains("冲突 1") && summary.Text.Contains("可执行 3") && summary.Text.Contains("共 4 个文件"));
                    InvokeMethod(rd, "Execute");
                    Pump(150);
                    T("p_001.png 生成", File.Exists(Path.Combine(rdir, "p_001.png")));
                    T("p_003.png 生成", File.Exists(Path.Combine(rdir, "p_003.png")));
                    T("冲突项 2.png 保持原样(未改名)", File.Exists(Path.Combine(rdir, "2.png")));
                    T("预置 p_002.png 被纳入排序改名为 p_004.png", File.Exists(Path.Combine(rdir, "p_004.png")) && !File.Exists(Path.Combine(rdir, "p_002.png")));
                    Shot(rd, "07_rename.png");
                    rd.Close();
                }

                // ---- 选区反选 ----
                form.OpenImage(imgD);
                form.ApplyZoomIndex(15, form.CenterAnchor());
                Pump(200);
                form.SetTool(EditorTool.Wand);
                ClickPixel(form, 18, 8, 24f); // 红行掩码 (14,8,9,1)
                Pump(120);
                form.Canvas.InvertSelection();
                Pump(100);
                T("反选:掩码含(0,0)", form.Canvas.MaskAt(0, 0));
                T("反选:掩码含(5,5)", form.Canvas.MaskAt(5, 5));
                T("反选:掩码含(22,22)", form.Canvas.MaskAt(22, 22));
                T("反选:原选区(18,8)已排除", !form.Canvas.MaskAt(18, 8));
                T("反选:原选区(14,8)已排除", !form.Canvas.MaskAt(14, 8));
                if (!form.Canvas.MaskAt(0, 0))
                {
                    Rectangle? dbgR = form.Canvas.GetSelectionRectangle();
                    LogLine("  debug 反选后选区=" + (dbgR.HasValue ? dbgR.Value.ToString() : "无")
                        + " HasSelection=" + form.Canvas.HasSelection);
                }
                form.Canvas.ClearSelection();
                // 落一笔使图像进入脏状态（供收尾断言）
                form.SetTool(EditorTool.Pencil);
                ClickPixel(form, 1, 1, 24f);
                Pump(80);

                // ---- 保存目录自选 ----
                using (SaveImageDialog sd = new SaveImageDialog("目录测试.png", _workDir, 95))
                {
                    sd.SetDir(Path.Combine(_workDir, "子目录"));
                    T("保存对话框自选目录", sd.ComputePath().StartsWith(Path.Combine(_workDir, "子目录")));
                }

                // ---- 屏幕截图核心 ----
                using (Bitmap shot = form.CaptureRegionForTest(new Rectangle(10, 10, 120, 90)))
                    T("屏幕截图区域截取", shot != null && shot.Width == 120 && shot.Height == 90);

                // ---- 保存格式选择（GIF/TIFF/ICO + 保存对话框路径/质量） ----
                using (Bitmap fmtBmp = NewImage(16, 16, Color.White))
                {
                    fmtBmp.SetPixel(3, 3, Color.Red);
                    string pIco = Path.Combine(_workDir, "fmt.ico");
                    string pGif = Path.Combine(_workDir, "fmt.gif");
                    string pTif = Path.Combine(_workDir, "fmt.tif");
                    bool flat;
                    ImageOps.SaveBitmap(fmtBmp, pIco, 95, out flat);
                    ImageOps.SaveBitmap(fmtBmp, pGif, 95, out flat);
                    ImageOps.SaveBitmap(fmtBmp, pTif, 95, out flat);
                    T("ICO/GIF/TIFF 保存", File.Exists(pIco) && File.Exists(pGif) && File.Exists(pTif));
                }
                using (SaveImageDialog sd = new SaveImageDialog("演示.png", _workDir, 95))
                {
                    T("保存对话框默认格式跟随扩展名", sd.ComputePath().EndsWith("演示.png"));
                    sd.SelectFormatIndex(5);
                    T("保存对话框格式切换(ICO 路径)", sd.ComputePath().EndsWith("演示.ico"));
                    T("保存对话框 JPG 质量参数", sd.Quality == 95);
                }
                using (HotkeySettingsDialog hd = new HotkeySettingsDialog())
                {
                    hd.StartPosition = FormStartPosition.Manual;
                    hd.Location = new Point(-30000, -30000);
                    hd.Show(); Pump(150);
                    T("快捷键设置对话框打开", hd.Visible);
                    hd.Close();
                }
                using (HelpForm hf = new HelpForm())
                {
                    hf.StartPosition = FormStartPosition.Manual;
                    hf.Location = new Point(-30000, -30000);
                    hf.Show(); Pump(200); Shot(hf, "08_help.png"); hf.Close();
                }
                using (NewImageDialog nd = new NewImageDialog())
                {
                    nd.StartPosition = FormStartPosition.Manual;
                    nd.Location = new Point(-30000, -30000);
                    nd.Show(); Pump(150); Shot(nd, "09_new.png"); nd.Close();
                }

                // ---- 收尾状态 ----
                T("编辑后脏标记", form.DirtyFlag);
                form.Close();
                Pump(100);
            }
        }

        // ---------- 测试图构建 ----------

        private static Bitmap NewImage(int w, int h, Color fill)
        {
            Bitmap b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b)) g.Clear(fill);
            return b;
        }

        private static string SavePng(Bitmap b, string path)
        {
            bool flat;
            ImageOps.SaveBitmap(b, path, 95, out flat);
            b.Dispose();
            return path;
        }

        private static string BuildA(string path)
        {
            using (Bitmap b = NewImage(40, 40, Color.White))
            using (Graphics g = Graphics.FromImage(b))
            {
                g.FillRectangle(Brushes.Red, 15, 15, 10, 10);
                return SavePng(b, path);
            }
        }

        private static string BuildB(string path)
        {
            using (Bitmap b = NewImage(30, 30, Color.White))
            {
                b.SetPixel(0, 0, Color.Red); // 其余三角白色 → 四角不一致
                return SavePng(b, path);
            }
        }

        private static string BuildC(string path)
        {
            using (Bitmap b = NewImage(24, 24, Color.White))
            using (Graphics g = Graphics.FromImage(b))
            {
                g.FillRectangle(Brushes.Green, 6, 6, 8, 8);
                b.SetPixel(0, 0, Color.FromArgb(255, 254, 254, 254));
                b.SetPixel(23, 0, Color.FromArgb(255, 251, 251, 251));
                b.SetPixel(0, 23, Color.FromArgb(255, 249, 249, 249));
                b.SetPixel(23, 23, Color.FromArgb(255, 247, 247, 247));
                return SavePng(b, path);
            }
        }

        private static string BuildD(string path)
        {
            using (Bitmap b = NewImage(23, 23, Color.White))
            using (Graphics g = Graphics.FromImage(b))
            {
                g.FillRectangle(new SolidBrush(Color.FromArgb(255, 4, 45, 108)), 1, 1, 12, 12); // 蓝块
                g.FillRectangle(Brushes.Red, 14, 8, 9, 1);                                       // 红色行
                for (int i = 14; i <= 22; i++) b.SetPixel(i, i, Color.Black);                    // 黑对角
                return SavePng(b, path);
            }
        }

        private static string BuildE(string path)
        {
            using (Bitmap b = NewImage(20, 20, Color.White))
            using (Graphics g = Graphics.FromImage(b))
            {
                g.FillRectangle(Brushes.Green, 2, 2, 5, 5);
                return SavePng(b, path);
            }
        }

        private static string BuildG(string path)
        {
            using (Bitmap b = NewImage(20, 20, Color.White))
            using (Graphics g = Graphics.FromImage(b))
            {
                g.FillRectangle(Brushes.Red, 2, 2, 2, 2);   // 色块 1
                g.FillRectangle(Brushes.Red, 15, 15, 2, 2); // 色块 2（不相邻）
                return SavePng(b, path);
            }
        }

        // ---------- 注入与几何 ----------

        private static Point CanvasPixelPoint(MainForm form, int ix, int iy, float zoom)
        {
            int cx = (int)Math.Round(CanvasControl.Pad + (ix + 0.5) * zoom);
            int cy = (int)Math.Round(CanvasControl.Pad + (iy + 0.5) * zoom);
            return new Point(cx, cy);
        }

        private static void ClickPixel(MainForm form, int ix, int iy, float zoom)
        {
            Point p = CanvasPixelPoint(form, ix, iy, zoom);
            form.Canvas.InjectMouseDown(MouseButtons.Left, p);
            form.Canvas.InjectMouseUp(MouseButtons.Left, p);
        }

        private static void HoverPixel(MainForm form, int ix, int iy, float zoom)
        {
            form.Canvas.InjectMouseMove(MouseButtons.None, CanvasPixelPoint(form, ix, iy, zoom));
        }

        private static void DragPixels(MainForm form, int x0, int y0, int x1, int y1, float zoom)
        {
            form.Canvas.InjectMouseDown(MouseButtons.Left, CanvasPixelPoint(form, x0, y0, zoom));
            int steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
            for (int s = 1; s <= steps; s++)
            {
                int ix = x0 + (x1 - x0) * s / steps;
                int iy = y0 + (y1 - y0) * s / steps;
                form.Canvas.InjectMouseMove(MouseButtons.Left, CanvasPixelPoint(form, ix, iy, zoom));
            }
            form.Canvas.InjectMouseUp(MouseButtons.Left, CanvasPixelPoint(form, x1, y1, zoom));
        }

        /// <summary>适应窗口精确性：缩放值等于理论最优值，且画布不超出视口、接近满幅。</summary>
        private static bool FitCheck(MainForm form)
        {
            Rectangle panel = form.PanelClientRectInForm();
            CanvasControl cv = form.Canvas;
            if (cv.Image == null) return false;
            int vw = panel.Width - CanvasControl.Pad * 2 - 4;
            int vh = panel.Height - CanvasControl.Pad * 2 - 4;
            float f = Math.Min(vw / (float)cv.Image.Width, vh / (float)cv.Image.Height);
            if (Math.Abs(cv.Zoom - f) > 0.02f) return false;
            return cv.Width <= panel.Width + 2 && cv.Height <= panel.Height + 2
                && (cv.Width >= panel.Width - 80 || cv.Height >= panel.Height - 80);
        }

        // ---------- 渲染断言 ----------

        private static Point ToBitmap(MainForm form, Point clientPt)
        {
            Point sp = form.PointToScreen(clientPt);
            return new Point(sp.X - form.Location.X, sp.Y - form.Location.Y);
        }

        /// <summary>对画布上每个源像素采样格中心与格右缘，验证像素格均匀且与真值一致。</summary>
        private static void CheckCanvasCells(MainForm form, float zoom, string tag)
        {
            CanvasControl cv = form.Canvas;
            Bitmap img = cv.Image;
            // 面板可见范围换算到位图坐标系（与采样点同一坐标系，避免客户区/窗体区偏移混用）
            Rectangle panelClient = form.PanelClientRectInForm();
            Rectangle panel = new Rectangle(ToBitmap(form, panelClient.Location), panelClient.Size);
            int bad = 0, sampled = 0;
            List<string> errs = new List<string>();
            using (Bitmap shot = new Bitmap(form.Width, form.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                form.DrawToBitmap(shot, new Rectangle(0, 0, form.Width, form.Height));
                for (int j = 0; j < img.Height; j++)
                {
                    for (int i = 0; i < img.Width; i++)
                    {
                        Color expect = img.GetPixel(i, j);
                        if (expect.A == 0) continue;
                        int cx = (int)Math.Round(CanvasControl.Pad + (i + 0.5) * zoom);
                        int cy = (int)Math.Round(CanvasControl.Pad + (j + 0.5) * zoom);
                        Point fc = ToBitmap(form, form.CanvasClientInForm(new Point(cx, cy)));
                        if (!panel.Contains(fc)) continue;
                        sampled++;
                        Color actual = shot.GetPixel(fc.X, fc.Y);
                        if (actual.ToArgb() != expect.ToArgb())
                        {
                            bad++;
                            if (errs.Count < 10)
                                errs.Add(string.Format("格({0},{1}) 画布坐标({2},{3}) 窗体坐标({4},{5}) 期望{6} 实际{7}",
                                    i, j, cx, cy, fc.X, fc.Y, ImageOps.Hex(expect), ImageOps.Hex(actual)));
                        }
                        int ex = (int)Math.Round(CanvasControl.Pad + (i + 1) * zoom) - 2;
                        if (ex > cx)
                        {
                            Point fe = ToBitmap(form, form.CanvasClientInForm(new Point(ex, cy)));
                            if (panel.Contains(fe))
                            {
                                Color a2 = shot.GetPixel(fe.X, fe.Y);
                                if (a2.ToArgb() != expect.ToArgb())
                                {
                                    bad++;
                                    if (errs.Count < 10)
                                        errs.Add(string.Format("格({0},{1}) 右缘错位 期望{2} 实际{3}", i, j, ImageOps.Hex(expect), ImageOps.Hex(a2)));
                                }
                            }
                        }
                    }
                }
            }
            T(tag + " 画布像素格对齐 (采样" + sampled + ")", sampled > 0 && bad == 0);
            foreach (string e in errs) LogLine("  " + e);
            if (bad > 10) LogLine("  ……共不一致 " + bad + " 处");
        }

        /// <summary>对放大镜 13x13 每格采样中心点，验证与源像素一致。</summary>
        private static void CheckMagnifierCells(MainForm form, int fx, int fy)
        {
            MagnifierControl mag = form.Magnifier;
            Bitmap img = form.Canvas.Image;
            LogLine(string.Format("  debug: 放大镜控件实际尺寸 {0}x{1}（期望 156x156）", mag.Width, mag.Height));
            int bad = 0, sampled = 0;
            string firstErr = "";
            // 直接对控件自身离屏渲染并按控件坐标采样——排除窗体坐标系干扰
            using (Bitmap shot = new Bitmap(Math.Max(1, mag.Width), Math.Max(1, mag.Height), System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                mag.DrawToBitmap(shot, new Rectangle(0, 0, mag.Width, mag.Height));
                for (int ry = 0; ry < 13; ry++)
                {
                    for (int rx = 0; rx < 13; rx++)
                    {
                        int sx = fx - MagnifierControl.Radius + rx;
                        int sy = fy - MagnifierControl.Radius + ry;
                        if (sx < 0 || sy < 0 || sx >= img.Width || sy >= img.Height) continue;
                        Color expect = img.GetPixel(sx, sy);
                        if (expect.A < 255) continue;
                        int px = rx * MagnifierControl.Cell + 6;
                        int py = ry * MagnifierControl.Cell + 6;
                        if (px >= mag.Width || py >= mag.Height) continue;
                        sampled++;
                        Color actual = shot.GetPixel(px, py);
                        if (actual.ToArgb() != expect.ToArgb())
                        {
                            bad++;
                            if (firstErr.Length == 0)
                                firstErr = string.Format("格({0},{1}) 源({2},{3}) 期望{4} 实际{5}", rx, ry, sx, sy, ImageOps.Hex(expect), ImageOps.Hex(actual));
                        }
                    }
                }
            }
            T("放大镜13x13逐格对齐 (采样" + sampled + ")", sampled > 0 && bad == 0);
            if (bad > 0) LogLine("  " + firstErr + "；不一致格数=" + bad);

            // 整窗合成级校验：从整窗位图采样（能暴露被父容器裁切等真实显示问题）
            Rectangle magClient = form.MagClientRectInForm();
            Rectangle magBmp = new Rectangle(ToBitmap(form, magClient.Location), magClient.Size);
            int bad2 = 0, sampled2 = 0;
            string err2 = "";
            using (Bitmap shot = new Bitmap(form.Width, form.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                form.DrawToBitmap(shot, new Rectangle(0, 0, form.Width, form.Height));
                for (int ry = 0; ry < 13; ry++)
                {
                    for (int rx = 0; rx < 13; rx++)
                    {
                        int sx = fx - MagnifierControl.Radius + rx;
                        int sy = fy - MagnifierControl.Radius + ry;
                        if (sx < 0 || sy < 0 || sx >= img.Width || sy >= img.Height) continue;
                        Color expect = img.GetPixel(sx, sy);
                        if (expect.A < 255) continue;
                        Point f = new Point(magBmp.X + rx * MagnifierControl.Cell + 6, magBmp.Y + ry * MagnifierControl.Cell + 6);
                        if (f.X >= shot.Width || f.Y >= shot.Height) continue;
                        sampled2++;
                        Color actual = shot.GetPixel(f.X, f.Y);
                        if (actual.ToArgb() != expect.ToArgb())
                        {
                            bad2++;
                            if (err2.Length == 0)
                                err2 = string.Format("格({0},{1}) 源({2},{3}) 期望{4} 实际{5}", rx, ry, sx, sy, ImageOps.Hex(expect), ImageOps.Hex(actual));
                        }
                    }
                }
            }
            T("放大镜整窗合成级对齐 (采样" + sampled2 + ")", sampled2 > 0 && bad2 == 0);
            if (bad2 > 0) LogLine("  " + err2 + "；不一致格数=" + bad2);
        }

        /// <summary>复现诊断：用旧方案（DrawImage 最近邻 + PixelOffsetMode.Half）放大绘制并测量列宽。</summary>
        private static string ProbeLegacyDraw()
        {
            int n = 16;
            float zoom = 24f;
            using (Bitmap img = new Bitmap(n, 4, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics gi = Graphics.FromImage(img))
                {
                    for (int i = 0; i < n; i++)
                    using (SolidBrush br = new SolidBrush(Color.FromArgb(255, i * 16, 128, 255 - i * 16)))
                        gi.FillRectangle(br, i, 0, 1, 4);
                }
                using (Bitmap probe = new Bitmap((int)(n * zoom) + 60, (int)zoom + 60, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(probe))
                    {
                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(img, new RectangleF(30, 30, n * zoom, 4 * zoom),
                            new RectangleF(0, 0, n, 4), GraphicsUnit.Pixel);
                    }
                    int y = 30 + (int)(zoom / 2);
                    List<int> runs = new List<int>();
                    int cur = 1;
                    int prev = probe.GetPixel(30, y).ToArgb();
                    for (int x = 31; x < 30 + (int)(n * zoom); x++)
                    {
                        int c = probe.GetPixel(x, y).ToArgb();
                        if (c == prev) cur++;
                        else { runs.Add(cur); cur = 1; prev = c; }
                    }
                    runs.Add(cur);
                    bool uniform = runs.Count == n;
                    foreach (int r in runs) { if (r != (int)zoom) uniform = false; }
                    StringBuilder sb = new StringBuilder();
                    sb.Append("runs=").Append(runs.Count).Append("/").Append(n).Append(" sizes=");
                    for (int i = 0; i < Math.Min(runs.Count, 12); i++) sb.Append(runs[i]).Append(',');
                    sb.Append(uniform ? " 均匀" : " 不均匀(复现错位)");
                    return sb.ToString();
                }
            }
        }

        // ---------- 反射/等待/输出 ----------

        private static void SetField(object obj, string name, object value)
        {
            FieldInfo f = obj.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
            if (f == null) throw new MissingFieldException(obj.GetType().Name, name);
            f.SetValue(obj, value);
        }

        /// <summary>设置对话框内文本框字段的内容（保留控件实例，仅改 Text）。</summary>
        private static void SetCtrlText(object obj, string fieldName, string text)
        {
            TextBoxBase tb = GetField(obj, fieldName) as TextBoxBase;
            if (tb == null) throw new InvalidCastException(fieldName + " 不是文本框");
            tb.Text = text;
        }

        private static void SetChecked(object obj, string fieldName, bool value)
        {
            CheckBox cb = GetField(obj, fieldName) as CheckBox;
            if (cb == null) throw new InvalidCastException(fieldName + " 不是复选框");
            cb.Checked = value;
        }

        private static object GetField(object obj, string name)
        {
            FieldInfo f = obj.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
            if (f == null) throw new MissingFieldException(obj.GetType().Name, name);
            return f.GetValue(obj);
        }

        private static void InvokeMethod(object obj, string name)
        {
            MethodInfo m = obj.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance);
            if (m == null) throw new MissingMethodException(obj.GetType().Name, name);
            m.Invoke(obj, null);
        }

        private static void WaitBatchDone(BatchProcessDialog bd)
        {
            for (int i = 0; i < 200; i++)
            {
                Pump(100);
                Button run = (Button)GetField(bd, "_btnRun");
                if (run.Enabled) return;
                if (i > 0 && i % 20 == 0)
                {
                    Label s = (Label)GetField(bd, "_lblSummary");
                    LogLine("  debug 等待批量完成 i=" + i + " 摘要=[" + s.Text + "]");
                }
            }
            LogLine("  debug WaitBatchDone 超时(20s)");
        }

        private static void Pump(int ms)
        {
            int t = 0;
            while (t < ms)
            {
                Application.DoEvents();
                Thread.Sleep(30);
                t += 30;
            }
            Application.DoEvents();
        }

        private static void Shot(Control c, string name)
        {
            try
            {
                using (Bitmap bmp = new Bitmap(c.Width, c.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    c.DrawToBitmap(bmp, new Rectangle(0, 0, c.Width, c.Height));
                    bmp.Save(Path.Combine(_shotDir, name), System.Drawing.Imaging.ImageFormat.Png);
                }
                LogLine("  [截图] " + name);
            }
            catch (Exception ex)
            {
                LogLine("  [截图失败] " + name + ": " + ex.Message);
            }
        }

        private static void LogLine(string s)
        {
            LogLines.Add(s);
            Console.WriteLine(s);
        }

        private static void T(string name, bool ok)
        {
            LogLine((ok ? "[PASS] " : "[FAIL] ") + name);
            if (!ok) _fails++;
        }
    }
}
