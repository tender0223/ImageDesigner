using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ImageDesigner
{
    public class MainForm : Form
    {
        private readonly CanvasControl _canvas = new CanvasControl();
        private readonly Panel _scrollPanel = new Panel();
        private readonly SplitContainer _splitOuter = new SplitContainer();
        private readonly SplitContainer _splitInner = new SplitContainer();
        private readonly UndoManager _undo = new UndoManager();
        private readonly MagnifierControl _mag = new MagnifierControl();
        private readonly CanvasWheelFilter _wheelFilter;

        private readonly float[] _zoomLevels = { 0.0625f, 0.125f, 0.25f, 0.3333f, 0.5f, 0.75f, 1f, 1.5f, 2f, 3f, 4f, 6f, 8f, 12f, 16f, 24f, 32f };
        private int _zoomIndex = 6;

        private string _filePath;
        private bool _dirty;

        /// <summary>UI 冒烟测试专用：置为 true 后自动裁剪失败/丢弃确认不再弹窗（避免阻塞脚本化测试）。</summary>
        internal static bool SilentDialogsForTest = false;

        // 多点找色
        private MultiPointColorDialog _multiDlg;
        private Point _lastHoverPoint;
        private Color _lastHoverColor;
        private bool _hasLastHover;

        // 工具栏 / 菜单
        private ToolStrip _toolbar;
        private readonly Dictionary<EditorTool, ToolStripButton> _toolButtons = new Dictionary<EditorTool, ToolStripButton>();
        private readonly Dictionary<EditorTool, ToolStripMenuItem> _toolMenus = new Dictionary<EditorTool, ToolStripMenuItem>();
        private ToolStripButton _btnUndo, _btnRedo;
        private ToolStripMenuItem _miUndo, _miRedo;

        // 左侧参数
        private NumericUpDown _numWandTol, _numBucketTol, _numPencilSize;
        private CheckBox _chkWandContig, _chkCopyHex, _chkPencilClip, _chkHideOnCapture;
        private Button _btnColor, _btnSelColor;
        private NumericUpDown _numSelAlpha;
        private ComboBox _cmbSelEdge;
        private TextBox _txtHex;
        private Label _lblToolHint;

        // 选区工具栏显示
        private ToolStripLabel _tbSelLabel;

        // 最近打开
        private readonly List<string> _recent = new List<string>();
        private ToolStripMenuItem _miRecent;

        // 适应窗口跟随
        private bool _fitOnResize;

        // 右侧信息
        private Label _lblMagPos, _lblMagColor, _lblMagHsv, _lblImgSize, _lblSelInfo, _lblCropResult;
        private Button _btnCopyXYWH, _btnCopyXYXY, _btnCopyColor;
        private NumericUpDown _numCropTol, _numCropPad;

        // 状态栏
        private ToolStripStatusLabel _lblPosS, _lblColorS, _lblSelS, _lblSizeS, _lblZoomS, _lblMsg;
        private Panel _swatchPanel;

        public MainForm()
        {
            Text = "图片设计器 ImageDesigner";
            // 标题栏与任务栏图标：直接取 exe 内嵌的应用图标（assets\icon.ico 经 /win32icon 编译进 exe）
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            ClientSize = new Size(1280, 820);
            MinimumSize = new Size(1024, 640);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            AllowDrop = true;

            _wheelFilter = new CanvasWheelFilter(_canvas);

            BuildCenter();
            BuildToolbar();
            BuildMenu();
            BuildStatusBar();
            HookEvents();

            SetTool(EditorTool.Wand);
            UpdateUndoButtons();
            UpdateTitle();
            UpdateSelInfo();
            Application.AddMessageFilter(_wheelFilter);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try { _splitOuter.FixedPanel = FixedPanel.Panel1; _splitOuter.SplitterDistance = 228; } catch { }
            try { _splitInner.FixedPanel = FixedPanel.Panel2; _splitInner.SplitterDistance = Math.Max(320, _splitInner.Width - 276); } catch { }
            if (Program.StartupFile != null && File.Exists(Program.StartupFile))
            {
                OpenImage(Program.StartupFile);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (_dirty && _canvas.Image != null && e.CloseReason == CloseReason.UserClosing && !SilentDialogsForTest)
            {
                DialogResult r = MessageBox.Show(this, "当前图像有未保存的修改，确定退出并丢弃修改？",
                    "退出", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes) { e.Cancel = true; return; }
            }
            Shortcuts.Save();
            AppSettings.Save();
        }

        // ================= 供自测/多点找色访问的内部接缝 =================

        internal CanvasControl Canvas { get { return _canvas; } }
        internal Bitmap CurrentImage { get { return _canvas.Image; } }
        internal MagnifierControl Magnifier { get { return _mag; } }
        internal MultiPointColorDialog MultiPointDialog { get { return _multiDlg; } }
        internal bool DirtyFlag { get { return _dirty; } }
        internal int UndoDepth { get { return _undo.UndoDepth; } }
        internal string MagPosText { get { return _lblMagPos.Text; } }
        internal string CropResultText { get { return _lblCropResult.Text; } }
        internal string ZoomText { get { return _lblZoomS.Text; } }
        internal string StatusText { get { return _lblMsg.Text; } }
        internal int DrawColorArgb { get { return _canvas.DrawColor.ToArgb(); } }

        internal void SetStatus(string s) { _lblMsg.Text = s; }

        internal void SetCropTolerance(int v)
        {
            _numCropTol.Value = Math.Max(_numCropTol.Minimum, Math.Min(_numCropTol.Maximum, v));
        }

        internal Point CanvasClientInForm(Point canvasPt)
        {
            return PointToClient(_canvas.PointToScreen(canvasPt));
        }

        internal Rectangle PanelClientRectInForm()
        {
            Point p = PointToClient(_scrollPanel.PointToScreen(Point.Empty));
            return new Rectangle(p, _scrollPanel.ClientSize);
        }

        internal Rectangle MagClientRectInForm()
        {
            Point p = PointToClient(_mag.PointToScreen(Point.Empty));
            return new Rectangle(p, _mag.Size);
        }

        // ================= 界面构建 =================

        private void BuildCenter()
        {
            _splitOuter.Dock = DockStyle.Fill;
            _splitInner.Dock = DockStyle.Fill;
            _splitOuter.Panel2.Controls.Add(_splitInner);

            _scrollPanel.AutoScroll = true;
            _scrollPanel.BackColor = Color.FromArgb(40, 40, 44);
            _scrollPanel.Dock = DockStyle.Fill;
            _scrollPanel.AllowDrop = true;
            _scrollPanel.Controls.Add(_canvas);
            _canvas.Location = new Point(0, 0);
            _canvas.AllowDrop = true;
            _splitInner.Panel1.Controls.Add(_scrollPanel);

            _splitInner.Panel2.Controls.Add(BuildRightPanel());
            _splitOuter.Panel1.Controls.Add(BuildLeftTlp());

            Controls.Add(_splitOuter);
        }

        private Control BuildLeftTlp()
        {
            TableLayoutPanel tlp = new TableLayoutPanel();
            tlp.Dock = DockStyle.Fill;
            tlp.ColumnCount = 1;
            tlp.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            tlp.Padding = new Padding(4);
            tlp.AutoScroll = true;

            // 工具参数（记忆上次设置）
            _numWandTol = Num(0, 255, Clamp(AppSettings.GetInt("wandTol", 12), 0, 255), 70);
            _chkWandContig = new CheckBox();
            _chkWandContig.Text = "全图匹配相似色(不限相邻)";
            _chkWandContig.AutoSize = true;
            _chkWandContig.Checked = AppSettings.GetBool("wandGlobal", false);
            _canvas.WandTolerance = (int)_numWandTol.Value;
            _canvas.WandContiguous = !_chkWandContig.Checked;
            _numWandTol.ValueChanged += delegate
            {
                _canvas.WandTolerance = (int)_numWandTol.Value;
                AppSettings.SetInt("wandTol", (int)_numWandTol.Value);
            };
            _chkWandContig.CheckedChanged += delegate
            {
                _canvas.WandContiguous = !_chkWandContig.Checked;
                AppSettings.SetBool("wandGlobal", _chkWandContig.Checked);
                if (_canvas.Tool == EditorTool.Wand) SetTool(EditorTool.Wand); // 刷新提示与状态
            };
            _numBucketTol = Num(0, 255, Clamp(AppSettings.GetInt("bucketTol", 12), 0, 255), 70);
            _numBucketTol.ValueChanged += delegate
            {
                _canvas.BucketTolerance = (int)_numBucketTol.Value;
                AppSettings.SetInt("bucketTol", (int)_numBucketTol.Value);
            };
            _numPencilSize = Num(1, 64, Clamp(AppSettings.GetInt("pencilSize", 2), 1, 64), 70);
            _numPencilSize.ValueChanged += delegate
            {
                _canvas.PencilSize = (int)_numPencilSize.Value;
                AppSettings.SetInt("pencilSize", (int)_numPencilSize.Value);
            };
            _chkHideOnCapture = new CheckBox();
            _chkHideOnCapture.Text = "截图时隐藏主窗口";
            _chkHideOnCapture.AutoSize = true;
            _chkHideOnCapture.Checked = AppSettings.GetBool("captureHideMain", true);
            _chkHideOnCapture.CheckedChanged += delegate
            {
                AppSettings.SetBool("captureHideMain", _chkHideOnCapture.Checked);
            };

            AddRowAbsolute(tlp, Group("工具参数",
                Row(L("魔棒容差"), _numWandTol),
                _chkWandContig,
                Row(L("油漆桶容差"), _numBucketTol),
                Row(L("铅笔粗细"), _numPencilSize),
                _chkHideOnCapture), 204);

            _btnColor = new Button();
            _btnColor.Text = "当前色";
            _btnColor.Size = new Size(72, 26);
            _btnColor.BackColor = _canvas.DrawColor;
            _btnColor.Click += delegate
            {
                using (ColorDialog cd = new ColorDialog())
                {
                    cd.FullOpen = true;
                    cd.Color = _canvas.DrawColor;
                    if (cd.ShowDialog(this) == DialogResult.OK) SetDrawColor(cd.Color);
                }
            };
            _txtHex = new TextBox();
            _txtHex.Width = 96;
            _txtHex.Text = ImageOps.Hex(_canvas.DrawColor);
            _txtHex.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; e.SuppressKeyPress = true; ApplyHexText(); }
            };
            _txtHex.LostFocus += delegate { ApplyHexText(); };
            _chkCopyHex = new CheckBox();
            _chkCopyHex.Text = "取色后自动复制HEX";
            _chkCopyHex.AutoSize = true;
            _chkCopyHex.Checked = AppSettings.GetBool("copyHexOnPick", false);
            _chkCopyHex.CheckedChanged += delegate { AppSettings.SetBool("copyHexOnPick", _chkCopyHex.Checked); };

            AddRowAbsolute(tlp, Group("颜色",
                Row(_btnColor, L("HEX"), _txtHex),
                _chkCopyHex,
                Row(L("画布右键可随时取色"))), 128);

            // 选区样式（魔棒/全选区域的自定义展示）
            _btnSelColor = new Button();
            _btnSelColor.Text = "叠加颜色";
            _btnSelColor.AutoSize = true;
            _btnSelColor.BackColor = _canvas.MaskOverlayColor;
            _btnSelColor.Click += delegate
            {
                using (ColorDialog cd = new ColorDialog())
                {
                    cd.FullOpen = true;
                    cd.Color = _canvas.MaskOverlayColor;
                    if (cd.ShowDialog(this) == DialogResult.OK)
                    {
                        _canvas.MaskOverlayColor = cd.Color;
                        _btnSelColor.BackColor = cd.Color;
                        AppSettings.SetInt("selColor", cd.Color.ToArgb());
                    }
                }
            };
            _numSelAlpha = Num(0, 90, Clamp(AppSettings.GetInt("selAlpha", 35), 0, 90), 56);
            _canvas.MaskOverlayAlpha = (int)_numSelAlpha.Value;
            _numSelAlpha.ValueChanged += delegate
            {
                _canvas.MaskOverlayAlpha = (int)_numSelAlpha.Value;
                AppSettings.SetInt("selAlpha", (int)_numSelAlpha.Value);
            };
            _cmbSelEdge = new ComboBox();
            _cmbSelEdge.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbSelEdge.Items.AddRange(new object[] { "覆盖式蚂蚁线(标记边缘格)", "轮廓线(不覆盖像素)", "关闭边界" });
            // 兼容旧设置：selAnts=false 时迁移为“关闭边界”
            int edgeIdx = AppSettings.GetInt("selEdge", AppSettings.GetBool("selAnts", true) ? 0 : 2);
            _cmbSelEdge.SelectedIndex = Clamp(edgeIdx, 0, 2);
            _canvas.MaskEdge = (MaskEdgeMode)_cmbSelEdge.SelectedIndex;
            _cmbSelEdge.SelectedIndexChanged += delegate
            {
                _canvas.MaskEdge = (MaskEdgeMode)_cmbSelEdge.SelectedIndex;
                AppSettings.SetInt("selEdge", _cmbSelEdge.SelectedIndex);
            };
            int selColorV = AppSettings.GetInt("selColor", Color.FromArgb(255, 0, 220, 220).ToArgb());
            _canvas.MaskOverlayColor = Color.FromArgb(255, (selColorV >> 16) & 0xFF, (selColorV >> 8) & 0xFF, selColorV & 0xFF);
            _btnSelColor.BackColor = _canvas.MaskOverlayColor;

            _chkPencilClip = new CheckBox();
            _chkPencilClip.Text = "铅笔限制在选区内绘制";
            _chkPencilClip.AutoSize = true;
            _chkPencilClip.Checked = AppSettings.GetBool("pencilClipSel", true);
            _canvas.PencilClipToSelection = _chkPencilClip.Checked;
            _chkPencilClip.CheckedChanged += delegate
            {
                _canvas.PencilClipToSelection = _chkPencilClip.Checked;
                AppSettings.SetBool("pencilClipSel", _chkPencilClip.Checked);
            };

            AddRowAbsolute(tlp, Group("选区样式",
                Row(_btnSelColor, L("叠加%"), _numSelAlpha),
                _cmbSelEdge,
                _chkPencilClip,
                Row(L("轮廓线只勾勒外形，不覆盖像素"))), 172);

            _lblToolHint = new Label();
            _lblToolHint.AutoSize = false;
            _lblToolHint.Size = new Size(196, 88);
            _lblToolHint.ForeColor = SystemColors.ControlText;

            AddRowAbsolute(tlp, Group("工具提示", _lblToolHint), 122);
            return tlp;
        }

        private static int Clamp(int v, int min, int max) { return Math.Max(min, Math.Min(max, v)); }

        private Control BuildRightPanel()
        {
            TableLayoutPanel tlp = new TableLayoutPanel();
            tlp.Dock = DockStyle.Fill;
            tlp.ColumnCount = 1;
            tlp.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            tlp.Padding = new Padding(4);
            tlp.AutoScroll = true;

            _lblMagPos = L("(-- , --)");
            _lblMagColor = L("#--");
            _lblMagHsv = L("--");
            AddRowAbsolute(tlp, Group("放大镜 (找图辅助)",
                Row(_mag),
                Row(L("坐标"), _lblMagPos),
                Row(L("颜色"), _lblMagColor),
                Row(L("HSV/灰度"), _lblMagHsv)), 262);

            _lblImgSize = L("--");
            _lblSelInfo = L("无");
            _btnCopyXYWH = Btn("复制 x,y,w,h", delegate { CopySelectionCoords(false); });
            _btnCopyXYXY = Btn("复制 x,y,x2,y2", delegate { CopySelectionCoords(true); });
            _btnCopyColor = Btn("复制颜色HEX", delegate
            {
                if (ClipboardHelper.SetText(ImageOps.Hex(_canvas.DrawColor)))
                    _lblMsg.Text = "已复制颜色 " + ImageOps.Hex(_canvas.DrawColor);
            });
            AddRowAbsolute(tlp, Group("选区 / 图像信息",
                Row(L("图像"), _lblImgSize),
                Row(L("选区"), _lblSelInfo),
                Row(_btnCopyXYWH),
                Row(_btnCopyXYXY),
                Row(_btnCopyColor)), 232);

            _numCropTol = Num(0, 255, Clamp(AppSettings.GetInt("cropTol", 0), 0, 255), 64);
            _numCropTol.ValueChanged += delegate { AppSettings.SetInt("cropTol", (int)_numCropTol.Value); };
            _numCropPad = Num(0, 256, Clamp(AppSettings.GetInt("cropPad", 0), 0, 256), 64);
            _numCropPad.ValueChanged += delegate { AppSettings.SetInt("cropPad", (int)_numCropPad.Value); };
            _lblCropResult = new Label();
            _lblCropResult.AutoSize = false;
            _lblCropResult.Size = new Size(240, 64);
            _lblCropResult.ForeColor = Color.FromArgb(120, 90, 30);
            AddRowAbsolute(tlp, Group("自动裁剪 (F8)",
                Row(L("容差"), _numCropTol, L("边距"), _numCropPad),
                Row(Btn("执行自动裁剪", delegate { DoAutoCrop(); })),
                _lblCropResult), 206);

            Label tips = new Label();
            tips.AutoSize = false;
            tips.Size = new Size(240, 130);
            tips.Text = "滚轮：以鼠标为中心缩放\r\n中键拖动：平移画布\r\n右键：快速取色\r\nDel：删除选区内容(变透明)\r\nEsc：取消选区\r\n拖入图片 / Ctrl+V：快速导入\r\n工具栏『多点找色』：批量取色分析";
            AddRowAbsolute(tlp, Group("操作提示", tips), 186);
            return tlp;
        }

        private void BuildToolbar()
        {
            _toolbar = new ToolStrip();
            _toolbar.GripStyle = ToolStripGripStyle.Hidden;
            _toolbar.Padding = new Padding(4, 2, 4, 2);

            _toolbar.Items.Add(TB("打开", "打开图片 (Ctrl+O)", delegate { ShowOpenDialog(); }));
            _toolbar.Items.Add(TB("保存", "保存到本地 (Ctrl+S)", delegate { SaveImage(); }));
            _toolbar.Items.Add(new ToolStripSeparator());
            _btnUndo = TB("撤销", "撤销 (Ctrl+Z)", delegate { DoUndo(); });
            _btnRedo = TB("重做", "重做 (Ctrl+Y)", delegate { DoRedo(); });
            _toolbar.Items.Add(_btnUndo);
            _toolbar.Items.Add(_btnRedo);
            _toolbar.Items.Add(new ToolStripSeparator());

            _toolbar.Items.Add(ToolTB("魔棒", "魔棒选区 (1)", EditorTool.Wand));
            _toolbar.Items.Add(ToolTB("矩形", "矩形区域选择 (2)", EditorTool.RectSelect));
            _toolbar.Items.Add(ToolTB("取色", "取色器 (3)", EditorTool.Picker));
            _toolbar.Items.Add(ToolTB("铅笔", "铅笔绘制 (4)", EditorTool.Pencil));
            _toolbar.Items.Add(ToolTB("油漆桶", "油漆桶填充 (5)", EditorTool.Bucket));
            _toolbar.Items.Add(new ToolStripSeparator());

            _toolbar.Items.Add(TB("多点找色", "多点位取色/找色，输出 RGB/HSV/灰度与平均色", delegate { ShowMultiPointDialog(); }));
            _toolbar.Items.Add(TB("取色", "一键：全图颜色查询(排除背景色)→主色/偏移色/相似度→乐玩+大漠代码→自动复制", delegate { QuickColorQuery(); }));
            _toolbar.Items.Add(new ToolStripSeparator());
            _tbSelLabel = new ToolStripLabel("选区: 无");
            _toolbar.Items.Add(_tbSelLabel);
            _toolbar.Items.Add(TB("反选", "选区反选（矩形/魔棒选区取反）", delegate { _canvas.InvertSelection(); }));
            _toolbar.Items.Add(TB("取消选区", "取消当前选区（Esc 亦可）", delegate { _canvas.ClearSelection(); }));
            _toolbar.Items.Add(TB("截图", "屏幕截图：拖拽框选区域载入画布（左侧可配置是否隐藏主窗口）", delegate { StartScreenCapture(); }));
            _toolbar.Items.Add(TB("自动裁剪", "四角同色时去除多余背景 (F8)", delegate { DoAutoCrop(); }));
            _toolbar.Items.Add(TB("批量处理", "批量自动裁剪/缩放/转格式", delegate { new BatchProcessDialog().ShowDialog(this); }));
            _toolbar.Items.Add(TB("批量重命名", "按前缀+序号批量重命名", delegate { new BatchRenameDialog().ShowDialog(this); }));
            _toolbar.Items.Add(new ToolStripSeparator());
            _toolbar.Items.Add(TB("放大", "放大 (加号)", delegate { ZoomStep(1, CenterAnchor()); }));
            _toolbar.Items.Add(TB("缩小", "缩小 (减号)", delegate { ZoomStep(-1, CenterAnchor()); }));
            _toolbar.Items.Add(TB("适应", "适应窗口 (Ctrl+0)", delegate { FitToWindow(); }));
            _toolbar.Items.Add(TB("100%", "实际大小 (Ctrl+1)", delegate { ApplyZoom100(); }));
            _toolbar.Items.Add(new ToolStripSeparator());
            _toolbar.Items.Add(TB("帮助", "使用说明与快捷键", delegate { HelpForm.ShowHelp(this); }));

            Controls.Add(_toolbar);
        }

        private ToolStripButton ToolTB(string text, string tip, EditorTool tool)
        {
            ToolStripButton b = TB(text, tip, delegate { SetTool(tool); });
            b.CheckOnClick = true;
            _toolButtons[tool] = b;
            return b;
        }

        private void BuildMenu()
        {
            MenuStrip menu = new MenuStrip();

            ToolStripMenuItem mFile = new ToolStripMenuItem("文件(&F)");
            mFile.DropDownItems.Add(MI("新建画布...", "Ctrl+N", delegate { ShowNewImageDialog(); }));
            mFile.DropDownItems.Add(MI("打开...", "Ctrl+O", delegate { ShowOpenDialog(); }));
            _miRecent = new ToolStripMenuItem("最近打开");
            BuildRecentMenu();
            mFile.DropDownItems.Add(_miRecent);
            mFile.DropDownItems.Add(MI("保存", "Ctrl+S", delegate { SaveImage(); }));
            mFile.DropDownItems.Add(MI("另存为...", "Ctrl+Shift+S", delegate { SaveImageAs(); }));
            mFile.DropDownItems.Add(new ToolStripSeparator());
            mFile.DropDownItems.Add(MI("关闭图像", "", delegate { CloseImage(); }));
            mFile.DropDownItems.Add(new ToolStripSeparator());
            mFile.DropDownItems.Add(MI("退出", "Alt+F4", delegate { Close(); }));

            ToolStripMenuItem mEdit = new ToolStripMenuItem("编辑(&E)");
            _miUndo = MI("撤销", "Ctrl+Z", delegate { DoUndo(); });
            _miRedo = MI("重做", "Ctrl+Y", delegate { DoRedo(); });
            mEdit.DropDownItems.Add(_miUndo);
            mEdit.DropDownItems.Add(_miRedo);
            mEdit.DropDownItems.Add(new ToolStripSeparator());
            mEdit.DropDownItems.Add(MI("全选", "Ctrl+A", delegate { _canvas.SelectAll(); }));
            mEdit.DropDownItems.Add(MI("复制选区为图片", "Ctrl+C", delegate { CopySelection(); }));
            mEdit.DropDownItems.Add(MI("删除选区内容(变透明)", "Del", delegate { _canvas.DeleteSelectionContent(); }));
            mEdit.DropDownItems.Add(MI("裁剪到选区", "", delegate { CropToSelection(); }));
            mEdit.DropDownItems.Add(MI("反选", "", delegate { _canvas.InvertSelection(); }));
            mEdit.DropDownItems.Add(new ToolStripSeparator());
            mEdit.DropDownItems.Add(MI("自动裁剪", "F8", delegate { DoAutoCrop(); }));

            ToolStripMenuItem mView = new ToolStripMenuItem("视图(&V)");
            mView.DropDownItems.Add(MI("放大", "+", delegate { ZoomStep(1, CenterAnchor()); }));
            mView.DropDownItems.Add(MI("缩小", "-", delegate { ZoomStep(-1, CenterAnchor()); }));
            mView.DropDownItems.Add(MI("实际大小 100%", "Ctrl+1", delegate { ApplyZoom100(); }));
            mView.DropDownItems.Add(MI("适应窗口", "Ctrl+0", delegate { FitToWindow(); }));

            ToolStripMenuItem mTool = new ToolStripMenuItem("工具(&T)");
            mTool.DropDownItems.Add(ToolMI("魔棒", "1", EditorTool.Wand));
            mTool.DropDownItems.Add(ToolMI("矩形选择", "2", EditorTool.RectSelect));
            mTool.DropDownItems.Add(ToolMI("取色器", "3", EditorTool.Picker));
            mTool.DropDownItems.Add(ToolMI("铅笔", "4", EditorTool.Pencil));
            mTool.DropDownItems.Add(ToolMI("油漆桶", "5", EditorTool.Bucket));
            mTool.DropDownItems.Add(new ToolStripSeparator());
            mTool.DropDownItems.Add(MI("多点找色...", "", delegate { ShowMultiPointDialog(); }));
            mTool.DropDownItems.Add(MI("屏幕截图", "", delegate { StartScreenCapture(); }));
            mTool.DropDownItems.Add(MI("快捷键设置...", "", delegate
            {
                using (HotkeySettingsDialog dlg = new HotkeySettingsDialog()) dlg.ShowDialog(this);
            }));

            ToolStripMenuItem mBatch = new ToolStripMenuItem("批量(&B)");
            mBatch.DropDownItems.Add(MI("批量处理...", "", delegate { new BatchProcessDialog().ShowDialog(this); }));
            mBatch.DropDownItems.Add(MI("批量重命名...", "", delegate { new BatchRenameDialog().ShowDialog(this); }));

            ToolStripMenuItem mHelp = new ToolStripMenuItem("帮助(&H)");
            mHelp.DropDownItems.Add(MI("使用说明...", "F1", delegate { HelpForm.ShowHelp(this); }));

            menu.Items.Add(mFile);
            menu.Items.Add(mEdit);
            menu.Items.Add(mView);
            menu.Items.Add(mTool);
            menu.Items.Add(mBatch);
            menu.Items.Add(mHelp);
            Controls.Add(menu);
        }

        private ToolStripMenuItem ToolMI(string text, string key, EditorTool tool)
        {
            ToolStripMenuItem m = MI(text, key, delegate { SetTool(tool); });
            m.CheckOnClick = true;
            _toolMenus[tool] = m;
            return m;
        }

        private void BuildStatusBar()
        {
            StatusStrip ss = new StatusStrip();
            _lblPosS = new ToolStripStatusLabel("坐标: --");
            _swatchPanel = new Panel();
            _swatchPanel.Size = new Size(16, 16);
            _swatchPanel.BorderStyle = BorderStyle.FixedSingle;
            _swatchPanel.BackColor = Color.Gray;
            _swatchPanel.Click += delegate
            {
                if (ClipboardHelper.SetText(ImageOps.Hex(_canvas.DrawColor)))
                    _lblMsg.Text = "已复制颜色 " + ImageOps.Hex(_canvas.DrawColor);
            };
            ToolStripControlHost swatchHost = new ToolStripControlHost(_swatchPanel);
            _lblColorS = new ToolStripStatusLabel("颜色: --");
            _lblSelS = new ToolStripStatusLabel("选区: 无");
            _lblSizeS = new ToolStripStatusLabel("图像: --");
            _lblZoomS = new ToolStripStatusLabel("缩放: 100%");
            _lblMsg = new ToolStripStatusLabel("就绪");
            _lblMsg.Spring = true;
            _lblMsg.TextAlign = ContentAlignment.MiddleRight;
            ss.Items.Add(_lblPosS);
            ss.Items.Add(swatchHost);
            ss.Items.Add(_lblColorS);
            ss.Items.Add(_lblSelS);
            ss.Items.Add(_lblSizeS);
            ss.Items.Add(_lblZoomS);
            ss.Items.Add(_lblMsg);
            Controls.Add(ss);
        }

        private void HookEvents()
        {
            _canvas.BeforeImageEdit += delegate { _undo.Push((Bitmap)_canvas.Image.Clone()); UpdateUndoButtons(); };
            _canvas.ImageModified += delegate { _dirty = true; UpdateTitle(); };
            _canvas.ImageChanged += delegate { AfterImageChangedUI(); };
            _canvas.SelectionChanged += delegate { UpdateSelInfo(); };
            _canvas.HoverChanged += OnHoverChanged;
            _canvas.ColorPicked += OnColorPicked;
            _canvas.ZoomChanged += delegate { UpdateZoomLabel(); };
            _canvas.StatusMessage += delegate(string s) { _lblMsg.Text = s; };
            _canvas.ZoomRequested += delegate(int sign, Point pt) { ZoomStep(sign, pt); };
            _scrollPanel.ClientSizeChanged += delegate { if (_fitOnResize) FitToWindow(); };

            DragEventHandler de = delegate(object s, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            DragEventHandler dd = delegate(object s, DragEventArgs e) { OnFilesDropped(e); };
            _canvas.DragEnter += de;
            _scrollPanel.DragEnter += de;
            DragEnter += de;
            _canvas.DragDrop += dd;
            _scrollPanel.DragDrop += dd;
            DragDrop += dd;
        }

        private void OnFilesDropped(DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            OpenImage(files[0]);
            if (files.Length > 1) _lblMsg.Text = "已打开第 1 个文件；多文件请使用“批量处理”";
        }

        // ================= 最近打开 =================

        private void LoadRecentList()
        {
            _recent.Clear();
            for (int i = 0; i < 8; i++)
            {
                string p = AppSettings.Get("recent" + i, "");
                if (p.Length > 0 && File.Exists(p) && !_recent.Contains(p)) _recent.Add(p);
            }
            SaveRecentList(); // 启动时即清理已删除文件，保证列表永远有效
        }

        private void SaveRecentList()
        {
            for (int i = 0; i < 8; i++)
                AppSettings.Set("recent" + i, i < _recent.Count ? _recent[i] : "");
        }

        private void BuildRecentMenu()
        {
            LoadRecentList();
            if (_miRecent == null) return;
            _miRecent.DropDownItems.Clear();
            if (_recent.Count == 0)
            {
                ToolStripMenuItem empty = new ToolStripMenuItem("（无）");
                empty.Enabled = false;
                _miRecent.DropDownItems.Add(empty);
                return;
            }
            foreach (string path in _recent)
            {
                string p = path; // 闭包捕获
                _miRecent.DropDownItems.Add(MI(Path.GetFileName(path), "", delegate { OpenRecent(p); }));
            }
        }

        private void OpenRecent(string path)
        {
            if (!File.Exists(path))
            {
                _recent.RemoveAll(delegate(string s) { return string.Equals(s, path, StringComparison.OrdinalIgnoreCase); });
                SaveRecentList();
                BuildRecentMenu();
                MessageBox.Show(this, "文件已不存在，已从最近列表移除：\r\n" + path, "最近打开",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            OpenImage(path);
        }

        private void PushRecent(string path)
        {
            _recent.RemoveAll(delegate(string s) { return string.Equals(s, path, StringComparison.OrdinalIgnoreCase); });
            _recent.Insert(0, path);
            if (_recent.Count > 8) _recent.RemoveRange(8, _recent.Count - 8);
            SaveRecentList();
            BuildRecentMenu();
        }

        // ================= 屏幕截图 =================

        /// <summary>截取整个虚拟屏幕（截图时刻的冻结画面）。</summary>
        internal Bitmap CaptureFullScreen()
        {
            Rectangle vs = SystemInformation.VirtualScreen;
            Bitmap b = new Bitmap(vs.Width, vs.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
                g.CopyFromScreen(vs.X, vs.Y, 0, 0, new Size(vs.Width, vs.Height), CopyPixelOperation.SourceCopy);
            return b;
        }

        /// <summary>供自测使用的区域截取。</summary>
        internal Bitmap CaptureRegionForTest(Rectangle region)
        {
            using (Bitmap full = CaptureFullScreen())
            {
                Rectangle r = ImageOps.ClampRect(region, full.Width, full.Height);
                return full.Clone(r, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            }
        }

        /// <summary>
        /// 屏幕截图流程：按配置隐藏主窗口 → 冻结画面覆盖层拖拽框选 → 载入画布。
        /// </summary>
        internal void StartScreenCapture()
        {
            bool hide = _chkHideOnCapture.Checked;
            if (hide) { Hide(); Thread.Sleep(400); }
            try
            {
                Point vsOrigin = SystemInformation.VirtualScreen.Location;
                using (Bitmap full = CaptureFullScreen())
                using (ScreenCaptureForm sc = new ScreenCaptureForm(full, vsOrigin))
                {
                    if (sc.ShowDialog(this) != DialogResult.OK) return;
                    Rectangle vsBounds = new Rectangle(vsOrigin, SystemInformation.VirtualScreen.Size);
                    Rectangle sel = sc.SelectedRectScreen;
                    sel.Intersect(vsBounds);
                    if (sel.Width < 1 || sel.Height < 1) return;
                    Rectangle inBmp = new Rectangle(sel.X - vsOrigin.X, sel.Y - vsOrigin.Y, sel.Width, sel.Height);
                    using (Bitmap cap = full.Clone(inBmp, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    {
                        Bitmap picked = new Bitmap(cap);
                        if (_canvas.Image != null) _undo.Push((Bitmap)_canvas.Image.Clone());
                        UpdateUndoButtons();
                        ReplaceImage(picked);
                        _filePath = null;
                        _dirty = true;
                        FitToWindow();
                        UpdateTitle();
                        _lblMsg.Text = "截图完成: " + picked.Width + "x" + picked.Height + " 已载入画布";
                        Toast.Show(this, "截图完成",
                            "已截取 " + picked.Width + " × " + picked.Height + " 并载入画布", 2500);
                    }
                }
            }
            finally
            {
                if (hide) { Show(); Activate(); }
            }
        }

        // ================= 多点找色 =================

        internal void ShowMultiPointDialog()
        {
            if (_multiDlg != null && !_multiDlg.IsDisposed)
            {
                _multiDlg.Activate();
                return;
            }
            _multiDlg = new MultiPointColorDialog(this);
            _multiDlg.FormClosed += delegate { _multiDlg = null; };
            _multiDlg.Show(this);
            SetTool(EditorTool.Picker); // 便于直接点击画布加点
            _lblMsg.Text = "多点找色：用取色器(3)或右键点击画布即可添加点位";
        }

        private string _lastQuickCode = "";
        internal string LastQuickCode { get { return _lastQuickCode; } }

        /// <summary>
        /// 工具栏快速入口（不弹窗）：全图颜色查询——排除背景色后输出整图全部非背景色像素
        /// 颜色（含重复），只给三个参数：主色 / 偏移色 / 相似度，并附带乐玩与大漠调用，
        /// 查找范围自动按图片实际大小 (0,0)-(W-1,H-1)，自动复制，Toast 提示结果。
        /// </summary>
        internal void QuickColorQuery()
        {
            if (_canvas.Image == null) { _lblMsg.Text = "请先打开图像再取色"; return; }
            int tol = AppSettings.GetInt("mpTol", 16);
            string sepOff = AppSettings.Get("mpSepOff", ",");
            if (sepOff.Length == 0) sepOff = ",";
            string sepInner = AppSettings.Get("mpSepInner", "|");
            if (sepInner.Length == 0) sepInner = "|";
            int count; Color bg; bool corner, trunc;
            string code = ColorQuery.BuildQueryCode(_canvas.Image, tol, 2000,
                out count, out bg, out corner, out trunc, sepOff, sepInner);
            _lastQuickCode = code;
            if (count < 2)
            {
                _lblMsg.Text = "全图颜色查询：非背景色像素不足 2 个，无法生成多点找色代码";
                Toast.Show(this, "全图颜色查询", _lblMsg.Text, 2500);
                return;
            }
            bool withComments = AppSettings.GetInt("mpCopyFmt", 1) == 1;
            string text = withComments ? code : ColorQuery.StripComments(code);
            bool ok = ClipboardHelper.SetText(text);
            _lblMsg.Text = "全图颜色查询：非背景色像素 " + count + " 个（含重复）" +
                (trunc ? "，超出上限已截断" : "") +
                (ok ? "，已" + (withComments ? "有注释版" : "无注释版") + "复制" : "，复制失败（剪贴板被占用）");
            Toast.Show(this, "复制成功 — 全图颜色查询" + (withComments ? "（有注释版）" : "（无注释版）"),
                "非背景色像素: " + count + " 个（含重复）\r\n相似度 1\r\n" + code,
                3200);
            if (_multiDlg != null && !_multiDlg.IsDisposed) _multiDlg.SetCodeText(code);
        }

        // ================= 布局辅助 =================

        private static Label L(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Margin = new Padding(1, 6, 6, 0);
            return l;
        }

        private static NumericUpDown Num(int min, int max, int val, int width)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min;
            n.Maximum = max;
            n.Value = val;
            n.Width = width;
            n.Margin = new Padding(1, 3, 6, 0);
            return n;
        }

        private static Button Btn(string text, EventHandler onClick)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.Margin = new Padding(1, 3, 6, 0);
            b.Click += onClick;
            return b;
        }

        private static FlowLayoutPanel Row(params Control[] cs)
        {
            FlowLayoutPanel fl = new FlowLayoutPanel();
            fl.FlowDirection = FlowDirection.LeftToRight;
            fl.WrapContents = false;
            fl.AutoSize = true;
            fl.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            fl.Margin = new Padding(1);
            foreach (Control c in cs) fl.Controls.Add(c);
            return fl;
        }

        private static GroupBox Group(string title, params Control[] rows)
        {
            GroupBox gb = new GroupBox();
            gb.Text = title;
            gb.Dock = DockStyle.Fill;
            gb.Margin = new Padding(2);
            gb.Padding = new Padding(8, 2, 8, 4);
            FlowLayoutPanel fl = new FlowLayoutPanel();
            fl.FlowDirection = FlowDirection.TopDown;
            fl.WrapContents = false;
            fl.Dock = DockStyle.Fill;
            foreach (Control c in rows) fl.Controls.Add(c);
            gb.Controls.Add(fl);
            return gb;
        }

        private Control AddRowAbsolute(TableLayoutPanel tlp, Control c, int height)
        {
            tlp.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            tlp.Controls.Add(c);
            return c;
        }

        private static ToolStripButton TB(string text, string tip, EventHandler onClick)
        {
            ToolStripButton b = new ToolStripButton(text);
            b.DisplayStyle = ToolStripItemDisplayStyle.Text;
            b.ToolTipText = tip;
            b.Click += onClick;
            return b;
        }

        private static ToolStripMenuItem MI(string text, string shortcutDisplay, EventHandler onClick)
        {
            ToolStripMenuItem m = new ToolStripMenuItem(text);
            if (!string.IsNullOrEmpty(shortcutDisplay)) m.ShortcutKeyDisplayString = shortcutDisplay;
            m.Click += onClick;
            return m;
        }

        // ================= 事件处理 =================

        private void OnHoverChanged(int x, int y, Color c, bool on)
        {
            _hasLastHover = on;
            if (on) { _lastHoverPoint = new Point(x, y); _lastHoverColor = c; }

            if (!on)
            {
                _lblPosS.Text = "坐标: --";
                _lblColorS.Text = "颜色: --";
                _lblMagPos.Text = "(-- , --)";
                _lblMagColor.Text = "#--";
                _lblMagHsv.Text = "--";
                _mag.SetFocus(0, 0, false, Color.Empty);
            }
            else
            {
                string hex = ImageOps.Hex(c);
                _lblPosS.Text = string.Format("坐标: {0}, {1}", x, y);
                _lblColorS.Text = "颜色: " + hex;
                _lblMagPos.Text = string.Format("({0} , {1})", x, y);
                _lblMagColor.Text = hex;
                _lblMagHsv.Text = string.Format("{0}  灰{1}", ColorMath.HsvString(c), ColorMath.GrayValue(c.R, c.G, c.B));
                _mag.SetFocus(x, y, true, c);
            }

            if (_multiDlg != null && !_multiDlg.IsDisposed)
                _multiDlg.SetHover(x, y, c, on);
        }

        private void OnColorPicked(Point pt, Color c)
        {
            SetDrawColor(c);
            string hex = ImageOps.Hex(c);
            bool copied = _chkCopyHex.Checked && ClipboardHelper.SetText(hex);
            _lblMsg.Text = string.Format("已取色 ({0},{1}) {2}{3}", pt.X, pt.Y, hex, copied ? "，已复制" : "");
            if (_multiDlg != null && !_multiDlg.IsDisposed && _multiDlg.Visible)
                _multiDlg.AddPoint(pt.X, pt.Y);
        }

        private void AfterImageChangedUI()
        {
            _mag.Source = _canvas.Image;
            if (_canvas.Image == null)
            {
                _lblImgSize.Text = "--";
                _lblSizeS.Text = "图像: --";
            }
            else
            {
                _lblImgSize.Text = _canvas.Image.Width + " × " + _canvas.Image.Height;
                _lblSizeS.Text = string.Format("图像: {0}×{1}", _canvas.Image.Width, _canvas.Image.Height);
            }
            UpdateSelInfo();
            UpdateZoomLabel();
            if (_multiDlg != null && !_multiDlg.IsDisposed)
                _multiDlg.RefreshAll();
        }

        private void UpdateSelInfo()
        {
            Rectangle? r = _canvas.GetSelectionRectangle();
            if (r.HasValue)
            {
                _lblSelInfo.Text = string.Format("X:{0} Y:{1} W:{2} H:{3}", r.Value.X, r.Value.Y, r.Value.Width, r.Value.Height);
                _lblSelS.Text = string.Format("选区: {0},{1} {2}x{3}", r.Value.X, r.Value.Y, r.Value.Width, r.Value.Height);
            }
            else
            {
                _lblSelInfo.Text = "无";
                _lblSelS.Text = "选区: 无";
            }
            _btnCopyXYWH.Enabled = _btnCopyXYXY.Enabled = r.HasValue;
            _btnCopyColor.Enabled = true;
            if (_tbSelLabel != null)
                _tbSelLabel.Text = r.HasValue
                    ? string.Format("选区: {0},{1} {2}x{3}", r.Value.X, r.Value.Y, r.Value.Width, r.Value.Height)
                    : "选区: 无";
        }

        private void UpdateTitle()
        {
            if (_canvas.Image == null)
                Text = "图片设计器 ImageDesigner (未打开图像)";
            else
                Text = string.Format("{0}{1} - 图片设计器 ImageDesigner",
                    _filePath == null ? "未命名" : Path.GetFileName(_filePath), _dirty ? "*" : "");
        }

        private void UpdateUndoButtons()
        {
            _btnUndo.Enabled = _miUndo.Enabled = _undo.CanUndo;
            _btnRedo.Enabled = _miRedo.Enabled = _undo.CanRedo;
            _btnUndo.ToolTipText = "撤销 (Ctrl+Z)" + (_undo.CanUndo ? "，剩余 " + _undo.UndoDepth + " 级" : "");
            _btnRedo.ToolTipText = "重做 (Ctrl+Y)" + (_undo.CanRedo ? "，剩余 " + _undo.RedoDepth + " 级" : "");
        }

        private void UpdateZoomLabel()
        {
            _lblZoomS.Text = "缩放: " + (int)Math.Round(_canvas.Zoom * 100) + "%";
        }

        // ================= 工具与颜色 =================

        internal void SetTool(EditorTool t)
        {
            _canvas.Tool = t;
            foreach (KeyValuePair<EditorTool, ToolStripButton> kv in _toolButtons) kv.Value.Checked = kv.Key == t;
            foreach (KeyValuePair<EditorTool, ToolStripMenuItem> kv in _toolMenus) kv.Value.Checked = kv.Key == t;
            switch (t)
            {
                case EditorTool.Wand:
                    bool globalMode = _chkWandContig != null && _chkWandContig.Checked;
                    _lblToolHint.Text = globalMode
                        ? "魔棒（全图模式）：点击一次即选中整幅图中所有与点击处相似的颜色，不要求相邻；容差控制相似程度。"
                        : "魔棒（相邻模式）：点击选取颜色相近的连通区域；容差越大范围越大。勾选左侧『全图匹配相似色(不限相邻)』可一次选中全图所有相似颜色。";
                    _lblMsg.Text = globalMode ? "工具: 魔棒（全图相似色）" : "工具: 魔棒（相邻区域）";
                    break;
                case EditorTool.RectSelect:
                    _lblToolHint.Text = "矩形选择：拖拽框选；Del 删除选区内容（变透明），编辑菜单可裁剪到选区。";
                    _lblMsg.Text = "工具: 矩形选择";
                    break;
                case EditorTool.Picker:
                    _lblToolHint.Text = "取色器：点击图像取色；画布上右键在任何工具下都可快速取色；多点找色窗口打开时点击即添加点位。";
                    _lblMsg.Text = "工具: 取色器";
                    break;
                case EditorTool.Pencil:
                    _lblToolHint.Text = "铅笔：按住左键绘制，粗细与颜色见左侧面板；一笔为一级撤销。";
                    _lblMsg.Text = "工具: 铅笔";
                    break;
                case EditorTool.Bucket:
                    _lblToolHint.Text = "油漆桶：点击填充颜色相近的连通区域，容差越大填充范围越大。";
                    _lblMsg.Text = "工具: 油漆桶";
                    break;
            }
        }

        internal void SetDrawColor(Color c)
        {
            _canvas.DrawColor = c;
            _btnColor.BackColor = c;
            _txtHex.Text = ImageOps.Hex(c);
        }

        internal void ApplyHexText()
        {
            Color c;
            if (TryParseHex(_txtHex.Text, out c)) SetDrawColor(c);
            else _lblMsg.Text = "HEX 格式: #RRGGBB 或 #AARRGGBB";
        }

        private static bool TryParseHex(string text, out Color c)
        {
            c = Color.Black;
            if (text == null) return false;
            string s = text.Trim().TrimStart('#');
            int v;
            if (s.Length == 6 && int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out v))
            {
                c = Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255);
                return true;
            }
            if (s.Length == 8 && int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out v))
            {
                c = Color.FromArgb((v >> 24) & 255, (v >> 16) & 255, (v >> 8) & 255, v & 255);
                return true;
            }
            return false;
        }

        // ================= 缩放 =================

        internal Point CenterAnchor()
        {
            return _scrollPanel.PointToScreen(new Point(_scrollPanel.ClientSize.Width / 2, _scrollPanel.ClientSize.Height / 2));
        }

        private PointF ScreenToImageF(Point screen)
        {
            Point cp = _canvas.PointToClient(screen);
            return new PointF((cp.X - CanvasControl.Pad) / _canvas.Zoom, (cp.Y - CanvasControl.Pad) / _canvas.Zoom);
        }

        internal void ZoomStep(int sign, Point anchor)
        {
            ApplyZoomIndex(NextZoomIndex(sign), anchor);
        }

        /// <summary>从当前（可能为无级）缩放推算下一档。</summary>
        private int NextZoomIndex(int sign)
        {
            float z = _canvas.Zoom;
            if (sign > 0)
            {
                for (int i = 0; i < _zoomLevels.Length; i++)
                {
                    if (_zoomLevels[i] > z + 0.001f) return i;
                }
                return _zoomLevels.Length - 1;
            }
            for (int i = _zoomLevels.Length - 1; i >= 0; i--)
            {
                if (_zoomLevels[i] < z - 0.001f) return i;
            }
            return 0;
        }

        private int NearestZoomIndex(float z)
        {
            int best = 0;
            float bestDiff = float.MaxValue;
            for (int i = 0; i < _zoomLevels.Length; i++)
            {
                float d = Math.Abs(_zoomLevels[i] - z);
                if (d < bestDiff) { bestDiff = d; best = i; }
            }
            return best;
        }

        internal void ApplyZoomIndex(int idx, Point anchor)
        {
            _fitOnResize = false; // 手动缩放解除“适应窗口”跟随
            if (idx == _zoomIndex && Math.Abs(_canvas.Zoom - _zoomLevels[idx]) < 0.001f && _canvas.Image == null) { _zoomIndex = idx; return; }
            float z = _zoomLevels[idx];
            _zoomIndex = idx;
            if (_canvas.Image != null)
            {
                PointF imgPt = ScreenToImageF(anchor);
                _canvas.Zoom = z;
                Point mousePanel = _scrollPanel.PointToClient(anchor);
                int sx = (int)Math.Round(imgPt.X * z) + CanvasControl.Pad - mousePanel.X;
                int sy = (int)Math.Round(imgPt.Y * z) + CanvasControl.Pad - mousePanel.Y;
                _scrollPanel.AutoScrollPosition = new Point(Math.Max(0, sx), Math.Max(0, sy));
            }
            else
            {
                _canvas.Zoom = z;
            }
            UpdateZoomLabel();
        }

        internal void FitToWindow()
        {
            if (_canvas.Image == null) return;
            int vw = _scrollPanel.ClientSize.Width - CanvasControl.Pad * 2 - 4;
            int vh = _scrollPanel.ClientSize.Height - CanvasControl.Pad * 2 - 4;
            float f = Math.Min(vw / (float)_canvas.Image.Width, vh / (float)_canvas.Image.Height);
            f = Math.Max(CanvasControl.MinZoom, Math.Min(CanvasControl.MaxZoom, f));
            _fitOnResize = true;
            _zoomIndex = NearestZoomIndex(f);
            _canvas.Zoom = f; // 无级精确适应：不再受档位限制，最大化利用可视区
            _scrollPanel.AutoScrollPosition = new Point(0, 0);
            UpdateZoomLabel();
            _lblMsg.Text = "已适应窗口 " + (int)Math.Round(f * 100) + "%（随窗口自动跟随）";
        }

        internal void ApplyZoom100()
        {
            int idx = 0;
            for (int i = 0; i < _zoomLevels.Length; i++)
            {
                if (Math.Abs(_zoomLevels[i] - 1f) < 0.001f) { idx = i; break; }
            }
            ApplyZoomIndex(idx, CenterAnchor());
        }

        // ================= 文件操作 =================

        private void ShowOpenDialog()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "打开图片";
                dlg.Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|所有文件|*.*";
                string lastDir = AppSettings.Get("lastDir", "");
                if (lastDir.Length > 0 && Directory.Exists(lastDir)) dlg.InitialDirectory = lastDir;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                OpenImage(dlg.FileName);
            }
        }

        public void OpenImage(string path)
        {
            if (!File.Exists(path))
            {
                MessageBox.Show(this, "文件不存在: " + path, "打开失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (_dirty && _canvas.Image != null && !ConfirmDiscard()) return;
            Bitmap bmp;
            try
            {
                bmp = ImageOps.LoadStandard(path);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法打开图像:\r\n" + ex.Message + "\r\n（文件可能损坏或格式不支持）", "打开失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            _undo.Clear();
            UpdateUndoButtons();
            ReplaceImage(bmp);
            _filePath = path;
            _dirty = false;
            try { AppSettings.Set("lastDir", Path.GetDirectoryName(path)); } catch { }
            PushRecent(path);
            FitToWindow();
            UpdateTitle();
            _lblMsg.Text = "已打开 " + Path.GetFileName(path);
            _lblCropResult.Text = "";
        }

        private void ReplaceImage(Bitmap bmp)
        {
            Bitmap old = _canvas.Image;
            _canvas.Image = bmp;
            if (old != null && !ReferenceEquals(old, bmp)) old.Dispose();
        }

        private void SaveImage()
        {
            if (_canvas.Image == null) { _lblMsg.Text = "尚未打开图像"; return; }
            if (_filePath == null) { SaveImageAs(); return; }
            SaveTo(_filePath);
        }

        private void SaveImageAs()
        {
            if (_canvas.Image == null) { _lblMsg.Text = "尚未打开图像"; return; }
            string dir = _filePath != null ? Path.GetDirectoryName(_filePath) : AppSettings.Get("saveDir", "");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                dir = AppSettings.Get("lastDir", "");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                dir = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            string initial = _filePath != null
                ? _filePath
                : Path.Combine(dir, "未命名.png");
            using (SaveImageDialog dlg = new SaveImageDialog(initial, AppSettings.GetInt("jpegQuality", 95)))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                _filePath = dlg.SavedPath;
                AppSettings.Set("saveDir", Path.GetDirectoryName(dlg.SavedPath));
                SaveTo(_filePath, dlg.Quality);
            }
        }

        internal void SaveTo(string path)
        {
            SaveTo(path, AppSettings.GetInt("jpegQuality", 95));
        }

        internal void SaveTo(string path, int jpegQuality)
        {
            try
            {
                bool flattened;
                ImageOps.SaveBitmap(_canvas.Image, path, jpegQuality, out flattened);
                _dirty = false;
                UpdateTitle();
                string fmtName = Path.GetExtension(path).ToUpperInvariant();
                _lblMsg.Text = "已保存: " + path + (flattened ? "（JPG 不支持透明，已合成白底）" : "");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "保存失败:\r\n" + ex.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void CloseImage()
        {
            if (_canvas.Image == null) return;
            if (_dirty && !ConfirmDiscard()) return;
            _undo.Clear();
            UpdateUndoButtons();
            Bitmap old = _canvas.Image;
            _canvas.Image = null;
            if (old != null) old.Dispose();
            _filePath = null;
            _dirty = false;
            UpdateTitle();
            _lblMsg.Text = "已关闭图像";
        }

        private bool ConfirmDiscard()
        {
            if (SilentDialogsForTest) return true;
            DialogResult r = MessageBox.Show(this, "当前图像有未保存的修改，丢弃并继续？",
                "未保存的修改", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            return r == DialogResult.Yes;
        }

        private void ShowNewImageDialog()
        {
            using (NewImageDialog dlg = new NewImageDialog())
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                if (_canvas.Image != null) _undo.Push((Bitmap)_canvas.Image.Clone());
                UpdateUndoButtons();
                ReplaceImage(new Bitmap(dlg.NewWidth, dlg.NewHeight, System.Drawing.Imaging.PixelFormat.Format32bppArgb));
                _filePath = null;
                _dirty = true;
                FitToWindow();
                UpdateTitle();
                _lblMsg.Text = "已新建画布 " + dlg.NewWidth + "×" + dlg.NewHeight;
            }
        }

        private void PasteImage()
        {
            Bitmap img = ClipboardHelper.GetImage();
            if (img == null) { _lblMsg.Text = "剪贴板中没有图像"; return; }
            if (_canvas.Image != null) _undo.Push((Bitmap)_canvas.Image.Clone());
            UpdateUndoButtons();
            ReplaceImage(img);
            _dirty = true;
            UpdateTitle();
            _lblMsg.Text = "已粘贴剪贴板图像";
        }

        // ================= 编辑操作 =================

        internal void DoUndo()
        {
            if (!_undo.CanUndo || _canvas.Image == null) return;
            Bitmap cur = _canvas.Image;
            Bitmap prev = _undo.Undo(cur); // cur 所有权移交重做栈
            _canvas.Image = prev;          // 画布不销毁旧图
            _dirty = true;
            UpdateUndoButtons();
            UpdateTitle();
            _lblMsg.Text = "已撤销";
        }

        internal void DoRedo()
        {
            if (!_undo.CanRedo || _canvas.Image == null) return;
            Bitmap cur = _canvas.Image;
            Bitmap next = _undo.Redo(cur);
            _canvas.Image = next;
            _dirty = true;
            UpdateUndoButtons();
            UpdateTitle();
            _lblMsg.Text = "已重做";
        }

        internal void DoAutoCrop()
        {
            if (_canvas.Image == null) { _lblMsg.Text = "尚未打开图像"; return; }
            Bitmap cur = _canvas.Image;
            Bitmap cropped;
            string msg;
            bool ok = ImageOps.TryAutoCrop(cur, (int)_numCropTol.Value, (int)_numCropPad.Value, out cropped, out msg);
            _lblCropResult.Text = msg;
            if (!ok)
            {
                if (!SilentDialogsForTest)
                    MessageBox.Show(this, msg, "自动裁剪", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _undo.Push((Bitmap)cur.Clone());
            UpdateUndoButtons();
            ReplaceImage(cropped);
            _dirty = true;
            FitToWindow();
            UpdateTitle();
            _lblMsg.Text = msg;
        }

        private void CropToSelection()
        {
            if (_canvas.Image == null) return;
            Rectangle? r = _canvas.GetSelectionRectangle();
            if (!r.HasValue)
            {
                MessageBox.Show(this, "请先用矩形选择或魔棒建立选区，再执行裁剪到选区。",
                    "裁剪到选区", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Bitmap cur = _canvas.Image;
            _undo.Push((Bitmap)cur.Clone());
            UpdateUndoButtons();
            ReplaceImage(ImageOps.CropBitmap(cur, r.Value));
            _dirty = true;
            FitToWindow();
            UpdateTitle();
            _lblMsg.Text = "已裁剪到选区 " + r.Value.Width + "×" + r.Value.Height;
        }

        internal void CopySelection()
        {
            if (_canvas.Image == null) return;
            Rectangle? r = _canvas.GetSelectionRectangle();
            Rectangle rect = r.HasValue ? r.Value : new Rectangle(0, 0, _canvas.Image.Width, _canvas.Image.Height);
            using (Bitmap tmp = ImageOps.CropBitmap(_canvas.Image, rect))
            {
                if (ClipboardHelper.SetImage(tmp))
                    _lblMsg.Text = r.HasValue
                        ? string.Format("已复制选区 {0},{1} {2}x{3} 到剪贴板", rect.X, rect.Y, rect.Width, rect.Height)
                        : "已复制整幅图像到剪贴板";
                else
                    _lblMsg.Text = "复制到剪贴板失败（可能被其他程序占用）";
            }
        }

        private void CopySelectionCoords(bool corners)
        {
            Rectangle? r = _canvas.GetSelectionRectangle();
            if (!r.HasValue) return;
            string text;
            if (corners)
                text = string.Format("{0},{1},{2},{3}", r.Value.X, r.Value.Y, r.Value.X + r.Value.Width - 1, r.Value.Y + r.Value.Height - 1);
            else
                text = string.Format("{0},{1},{2},{3}", r.Value.X, r.Value.Y, r.Value.Width, r.Value.Height);
            if (ClipboardHelper.SetText(text))
                _lblMsg.Text = "已复制 " + text + (corners ? "（左上,右下）" : "（x,y,w,h，找图区域）");
        }

        // ================= 键盘 =================

        private bool IsTextFocus()
        {
            Control c = ActiveControl;
            return c is TextBoxBase || c is NumericUpDown || c is ComboBox;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            Keys kc = e.KeyCode;
            bool textFocus = IsTextFocus();

            if (e.Control)
            {
                switch (kc)
                {
                    case Keys.N: e.Handled = true; ShowNewImageDialog(); return;
                    case Keys.O: e.Handled = true; ShowOpenDialog(); return;
                    case Keys.S: e.Handled = true; if (e.Shift) SaveImageAs(); else SaveImage(); return;
                    case Keys.Z: e.Handled = true; DoUndo(); return;
                    case Keys.Y: e.Handled = true; DoRedo(); return;
                    case Keys.A: if (!textFocus) { e.Handled = true; _canvas.SelectAll(); } return;
                    case Keys.C: if (!textFocus && _canvas.Image != null) { e.Handled = true; CopySelection(); } return;
                    case Keys.D0: e.Handled = true; FitToWindow(); return;
                    case Keys.D1: e.Handled = true; ApplyZoom100(); return;
                }
                return;
            }

            // 文本框中仅保留 Esc（取消选区）/F8（自动裁剪），其余按键留给输入
            if (textFocus)
            {
                if (kc == Keys.Escape)
                {
                    e.Handled = true;
                    _canvas.ClearSelection();
                    _lblMsg.Text = "已取消选区";
                }
                else if (kc == Keys.F8) { e.Handled = true; DoAutoCrop(); }
                return;
            }

            // 可自定义的功能快捷键（受“启用快捷键”开关控制）
            if (Shortcuts.Enabled)
            {
                HotkeyAction act;
                if (Shortcuts.TryFind(e.KeyData, out act))
                {
                    e.Handled = true;
                    ExecuteHotkey(act);
                    return;
                }
            }

            switch (kc)
            {
                case Keys.Delete: e.Handled = true; _canvas.DeleteSelectionContent(); break;
                case Keys.Escape:
                    e.Handled = true;
                    _canvas.ClearSelection();
                    _lblMsg.Text = "已取消选区";
                    break;
            }
        }

        internal void ExecuteHotkey(HotkeyAction a)
        {
            switch (a)
            {
                case HotkeyAction.Wand: SetTool(EditorTool.Wand); break;
                case HotkeyAction.RectSelect: SetTool(EditorTool.RectSelect); break;
                case HotkeyAction.Picker: SetTool(EditorTool.Picker); break;
                case HotkeyAction.Pencil: SetTool(EditorTool.Pencil); break;
                case HotkeyAction.Bucket: SetTool(EditorTool.Bucket); break;
                case HotkeyAction.WandGlobal: _chkWandContig.Checked = !_chkWandContig.Checked; break;
                case HotkeyAction.AutoCrop: DoAutoCrop(); break;
                case HotkeyAction.MultiPoint: ShowMultiPointDialog(); break;
                case HotkeyAction.FitWindow: FitToWindow(); break;
                case HotkeyAction.ZoomIn: ZoomStep(1, CenterAnchor()); break;
                case HotkeyAction.ZoomOut: ZoomStep(-1, CenterAnchor()); break;
                case HotkeyAction.CopySelCoords: CopySelectionCoords(false); break;
                case HotkeyAction.SelectAll: _canvas.SelectAll(); break;
                case HotkeyAction.InvertSelection: _canvas.InvertSelection(); break;
                case HotkeyAction.ScreenCapture: StartScreenCapture(); break;
            }
        }
    }

    /// <summary>把鼠标滚轮统一路由给画布（无需先点击画布获得焦点）。</summary>
    internal class CanvasWheelFilter : IMessageFilter
    {
        private readonly CanvasControl _canvas;

        public CanvasWheelFilter(CanvasControl canvas) { _canvas = canvas; }

        public bool PreFilterMessage(ref Message m)
        {
            const int WM_MOUSEWHEEL = 0x020A;
            if (m.Msg == WM_MOUSEWHEEL && _canvas.Image != null)
            {
                Form f = _canvas.FindForm();
                if (f == null || Form.ActiveForm != f) return false;
                short delta = (short)(((long)m.WParam >> 16) & 0xFFFF);
                Point pt = new Point(
                    (short)((long)m.LParam & 0xFFFF),
                    (short)(((long)m.LParam >> 16) & 0xFFFF));
                if (_canvas.RectangleToScreen(new Rectangle(0, 0, _canvas.Width, _canvas.Height)).Contains(pt))
                {
                    _canvas.RaiseZoomRequest(Math.Sign(delta), pt);
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>剪贴板操作带重试（被其他程序占用时常见）。</summary>
    internal static class ClipboardHelper
    {
        public static bool SetText(string s)
        {
            for (int i = 0; i < 3; i++)
            {
                try { Clipboard.SetText(s); return true; }
                catch (ExternalException) { Thread.Sleep(60); }
                catch { return false; }
            }
            return false;
        }

        public static bool SetImage(Image img)
        {
            for (int i = 0; i < 3; i++)
            {
                try { Clipboard.SetImage(img); return true; }
                catch (ExternalException) { Thread.Sleep(60); }
                catch { return false; }
            }
            return false;
        }

        public static Bitmap GetImage()
        {
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    if (!Clipboard.ContainsImage()) return null;
                    using (Image img = Clipboard.GetImage())
                    {
                        return img == null ? null : new Bitmap(img);
                    }
                }
                catch (ExternalException) { Thread.Sleep(60); }
                catch { return null; }
            }
            return null;
        }
    }
}
