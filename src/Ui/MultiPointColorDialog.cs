using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace ImageDesigner
{
    /// <summary>
    /// 多点找色 / 取色分析（非模态，便于来回点击画布加点）：
    /// · 收集多个指定点位，逐点给出 坐标 + RGB + HEX + HSV + 灰度；
    /// · 自动识别图像背景色（边缘众数色），按容差把每个点位标注为 目标 / 背景（越界单独标注）；
    /// · 计算平均色（可仅统计目标点），输出 RGB / HSV / 灰度；
    /// · 结果文本按点位清晰排版，一键复制供脚本使用；
    /// · 整图随机取 N 个点位；从整图出现过的颜色中随机取 M 色；
    /// · 生成 dm（大漠插件）代码：FindColor（多色）与 FindMultiColor（主色+偏移）两种模式，
    ///   坐标范围、颜色串、相似度、方向均按 dm 参数格式输出，可直接复制使用。
    /// HSV 约定：H 0-359（度），S/V 0-255；灰度为 BT.601 亮度。
    /// </summary>
    public class MultiPointColorDialog : Form
    {
        private readonly MainForm _owner;
        private readonly List<Point> _points = new List<Point>();
        private readonly Random _rnd = new Random();
        private Size _lastImgSize = Size.Empty;

        private ListView _list;
        private TextBox _txtResult;
        private TextBox _txtDm;
        private NumericUpDown _numX, _numY, _numTol;
        private NumericUpDown _numRandPts, _numRandColors;
        private NumericUpDown _numSim, _numDir, _numX1, _numY1, _numX2, _numY2;
        private ComboBox _cmbDmMode;
        private CheckBox _chkTargetOnly;
        private Panel _bgSwatch;
        private Label _lblBg, _lblSummary;
        private Button _btnAddHover, _btnAdd, _btnRemove, _btnClear, _btnRefresh, _btnCopyAll, _btnCopyOne, _btnClose;
        private Button _btnRandPts, _btnRandColors, _btnDmGen, _btnLwGen, _btnCopyWith, _btnCopyPure;
        private TextBox _txtSepOff, _txtSepInner, _txtSepColor;
        private bool _lastCopyWithComments = true;
        private bool _rangeInitialized;
        private Color _bg = Color.Empty;
        private bool _bgCornerOk;

        private Point _lastHover;
        private Color _lastHoverColor;
        private bool _hasHover;

        private static int Clamp(int v, int min, int max) { return Math.Max(min, Math.Min(max, v)); }

        private static decimal ClampNum(NumericUpDown n, int v)
        {
            return Math.Max(n.Minimum, Math.Min(n.Maximum, (decimal)v));
        }

        public string ResultText { get { return _resultText; } }
        public int PointCount { get { return _points.Count; } }
        public string DmText { get { return _txtDm.Text; } }
        private string _resultText = "";

        public MultiPointColorDialog(MainForm owner)
        {
            _owner = owner;
            Text = "多点找色 / 取色分析";
            ClientSize = new Size(760, 730);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("微软雅黑", 9f);

            _btnAddHover = new Button();
            _btnAddHover.Text = "添加悬停点";
            _btnAddHover.Size = new Size(96, 26);
            _btnAddHover.Location = new Point(14, 12);
            _btnAddHover.Click += delegate
            {
                if (!_hasHover) { SetMsg("请先把鼠标移动到画布上（悬停后坐标与颜色才会记录）"); return; }
                AddPoint(_lastHover.X, _lastHover.Y);
            };

            Label lx = new Label();
            lx.Text = "X"; lx.AutoSize = true; lx.Location = new Point(122, 18);
            _numX = new NumericUpDown();
            _numX.Minimum = -999999; _numX.Maximum = 999999; _numX.Value = 0;
            _numX.Location = new Point(138, 14); _numX.Width = 66;
            Label ly = new Label();
            ly.Text = "Y"; ly.AutoSize = true; ly.Location = new Point(210, 18);
            _numY = new NumericUpDown();
            _numY.Minimum = -999999; _numY.Maximum = 999999; _numY.Value = 0;
            _numY.Location = new Point(226, 14); _numY.Width = 66;
            _btnAdd = new Button();
            _btnAdd.Text = "添加点位";
            _btnAdd.Size = new Size(84, 26);
            _btnAdd.Location = new Point(300, 12);
            _btnAdd.Click += delegate { AddPoint((int)_numX.Value, (int)_numY.Value); };

            _btnRemove = new Button();
            _btnRemove.Text = "删除选中";
            _btnRemove.Size = new Size(84, 26);
            _btnRemove.Location = new Point(394, 12);
            _btnRemove.Click += delegate { RemoveSelected(); };
            _btnClear = new Button();
            _btnClear.Text = "清空";
            _btnClear.Size = new Size(60, 26);
            _btnClear.Location = new Point(486, 12);
            _btnClear.Click += delegate { _points.Clear(); RefreshAll(); };

            Label lt = new Label();
            lt.Text = "分类容差:"; lt.AutoSize = true; lt.Location = new Point(560, 18);
            _numTol = new NumericUpDown();
            _numTol.Minimum = 0; _numTol.Maximum = 255;
            _numTol.Value = Math.Max(0, Math.Min(255, AppSettings.GetInt("mpTol", 16)));
            _numTol.Location = new Point(632, 14); _numTol.Width = 50;
            _numTol.ValueChanged += delegate { AppSettings.SetInt("mpTol", (int)_numTol.Value); RefreshAll(); };

            _chkTargetOnly = new CheckBox();
            _chkTargetOnly.Text = "平均色仅统计『目标』点位（排除背景点，避免拉偏）";
            _chkTargetOnly.AutoSize = true;
            _chkTargetOnly.Location = new Point(14, 46);
            _chkTargetOnly.Checked = AppSettings.GetBool("mpTargetOnly", true);
            _chkTargetOnly.CheckedChanged += delegate
            {
                AppSettings.SetBool("mpTargetOnly", _chkTargetOnly.Checked);
                RefreshAll();
            };

            _btnRefresh = new Button();
            _btnRefresh.Text = "刷新";
            _btnRefresh.Size = new Size(60, 26);
            _btnRefresh.Location = new Point(560, 42);
            _btnRefresh.Click += delegate { RefreshAll(); };

            Label lbg = new Label();
            lbg.Text = "背景色(自动识别):"; lbg.AutoSize = true; lbg.Location = new Point(14, 80);
            _bgSwatch = new Panel();
            _bgSwatch.Location = new Point(126, 76);
            _bgSwatch.Size = new Size(46, 20);
            _bgSwatch.BorderStyle = BorderStyle.FixedSingle;
            _lblBg = new Label();
            _lblBg.AutoSize = true;
            _lblBg.Location = new Point(180, 80);

            _list = new ListView();
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.HideSelection = false;
            _list.Columns.Add("#", 40);
            _list.Columns.Add("坐标", 92);
            _list.Columns.Add("RGB", 140);
            _list.Columns.Add("HEX", 96);
            _list.Columns.Add("HSV", 160);
            _list.Columns.Add("灰度", 56);
            _list.Columns.Add("分类", 56);
            _list.Location = new Point(14, 104);
            _list.Size = new Size(732, 170);
            _list.DoubleClick += delegate { CopyOne(); };

            // ---- 随机取点 / 随机取色 ----
            Label lr1 = new Label();
            lr1.Text = "随机点数:"; lr1.AutoSize = true; lr1.Location = new Point(14, 282);
            _numRandPts = new NumericUpDown();
            _numRandPts.Minimum = 1; _numRandPts.Maximum = 100;
            _numRandPts.Value = Clamp(AppSettings.GetInt("mpRandPts", 5), 1, 100);
            _numRandPts.Location = new Point(84, 278); _numRandPts.Width = 56;
            _btnRandPts = new Button();
            _btnRandPts.Text = "整图随机取点";
            _btnRandPts.Size = new Size(104, 26);
            _btnRandPts.Location = new Point(148, 276);
            _btnRandPts.Click += delegate { RandomPoints((int)_numRandPts.Value); };

            Label lr2 = new Label();
            lr2.Text = "颜色数:"; lr2.AutoSize = true; lr2.Location = new Point(280, 282);
            _numRandColors = new NumericUpDown();
            _numRandColors.Minimum = 1; _numRandColors.Maximum = 50;
            _numRandColors.Value = Clamp(AppSettings.GetInt("mpRandColors", 5), 1, 50);
            _numRandColors.Location = new Point(342, 278); _numRandColors.Width = 56;
            _btnRandColors = new Button();
            _btnRandColors.Text = "全图颜色随机取色";
            _btnRandColors.Size = new Size(140, 26);
            _btnRandColors.Location = new Point(404, 276);
            _btnRandColors.Click += delegate { RandomColors((int)_numRandColors.Value); };
            Button btnAllColors = new Button();
            btnAllColors.Text = "全图颜色查询";
            btnAllColors.Size = new Size(150, 26);
            btnAllColors.Location = new Point(554, 276);
            btnAllColors.Click += delegate { AllColorsToPoints(); };

            // ---- dm 代码生成 ----
            Label ld1 = new Label();
            ld1.Text = "dm 模式:"; ld1.AutoSize = true; ld1.Location = new Point(14, 318);
            _cmbDmMode = new ComboBox();
            _cmbDmMode.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbDmMode.Items.AddRange(new object[] { "FindColor(任意一色命中)", "FindMultiColor(多点同时匹配)" });
            _cmbDmMode.SelectedIndex = Clamp(AppSettings.GetInt("mpDmMode", 0), 0, 1);
            _cmbDmMode.Location = new Point(84, 314); _cmbDmMode.Width = 190;
            Label ld2 = new Label();
            ld2.Text = "相似度:"; ld2.AutoSize = true; ld2.Location = new Point(284, 318);
            _numSim = new NumericUpDown();
            _numSim.Minimum = 0.50M; _numSim.Maximum = 1.00M; _numSim.Increment = 0.01M;
            _numSim.DecimalPlaces = 2;
            decimal simSaved;
            _numSim.Value = decimal.TryParse(AppSettings.Get("mpSim", "1.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out simSaved)
                ? Math.Max(0.50M, Math.Min(1.00M, simSaved)) : 1.00M;
            _numSim.Location = new Point(342, 314); _numSim.Width = 56;
            Label ld3 = new Label();
            ld3.Text = "方向:"; ld3.AutoSize = true; ld3.Location = new Point(408, 318);
            _numDir = new NumericUpDown();
            _numDir.Minimum = 0; _numDir.Maximum = 3;
            _numDir.Value = Clamp(AppSettings.GetInt("mpDir", 0), 0, 3);
            _numDir.Location = new Point(450, 314); _numDir.Width = 44;
            _btnDmGen = new Button();
            _btnDmGen.Text = "生成 dm 代码";
            _btnDmGen.Size = new Size(110, 26);
            _btnDmGen.Location = new Point(510, 312);
            _btnDmGen.Click += delegate { GenerateDm(); };
            _btnLwGen = new Button();
            _btnLwGen.Text = "生成乐玩代码";
            _btnLwGen.Size = new Size(116, 26);
            _btnLwGen.Location = new Point(630, 312);
            _btnLwGen.Click += delegate { GenerateLw(); };

            // 分隔符自定义（dm/乐玩通用，持久化）
            Label lsep = new Label();
            lsep.Text = "分隔符:"; lsep.AutoSize = true; lsep.Location = new Point(14, 382);
            Label lsep2 = new Label();
            lsep2.Text = "点间"; lsep2.AutoSize = true; lsep2.Location = new Point(80, 382);
            _txtSepOff = new TextBox();
            _txtSepOff.Location = new Point(112, 378); _txtSepOff.Width = 34; _txtSepOff.MaxLength = 3;
            _txtSepOff.Text = AppSettings.Get("mpSepOff", "|");
            Label lsep3 = new Label();
            lsep3.Text = "项内"; lsep3.AutoSize = true; lsep3.Location = new Point(156, 382);
            _txtSepInner = new TextBox();
            _txtSepInner.Location = new Point(188, 378); _txtSepInner.Width = 34; _txtSepInner.MaxLength = 3;
            _txtSepInner.Text = AppSettings.Get("mpSepInner", ",");
            Label lsep4 = new Label();
            lsep4.Text = "多色"; lsep4.AutoSize = true; lsep4.Location = new Point(232, 382);
            _txtSepColor = new TextBox();
            _txtSepColor.Location = new Point(264, 378); _txtSepColor.Width = 34; _txtSepColor.MaxLength = 3;
            _txtSepColor.Text = AppSettings.Get("mpSepColor", "|");
            Label lsep5 = new Label();
            lsep5.Text = "dm/乐玩通用，留空恢复默认"; lsep5.AutoSize = true;
            lsep5.Location = new Point(308, 382); lsep5.ForeColor = Color.Gray;
            Controls.Add(lsep); Controls.Add(lsep2); Controls.Add(_txtSepOff);
            Controls.Add(lsep3); Controls.Add(_txtSepInner);
            Controls.Add(lsep4); Controls.Add(_txtSepColor); Controls.Add(lsep5);

            Label ld4 = new Label();
            ld4.Text = "范围 x1:"; ld4.AutoSize = true; ld4.Location = new Point(14, 350);
            _numX1 = new NumericUpDown(); _numX1.Minimum = 0; _numX1.Maximum = 99999;
            _numX1.Location = new Point(74, 346); _numX1.Width = 58;
            Label ld5 = new Label(); ld5.Text = "y1:"; ld5.AutoSize = true; ld5.Location = new Point(138, 350);
            _numY1 = new NumericUpDown(); _numY1.Minimum = 0; _numY1.Maximum = 99999;
            _numY1.Location = new Point(164, 346); _numY1.Width = 58;
            Label ld6 = new Label(); ld6.Text = "x2:"; ld6.AutoSize = true; ld6.Location = new Point(228, 350);
            _numX2 = new NumericUpDown(); _numX2.Minimum = 0; _numX2.Maximum = 99999;
            _numX2.Location = new Point(254, 346); _numX2.Width = 58;
            Label ld7 = new Label(); ld7.Text = "y2:"; ld7.AutoSize = true; ld7.Location = new Point(318, 350);
            _numY2 = new NumericUpDown(); _numY2.Minimum = 0; _numY2.Maximum = 99999;
            _numY2.Location = new Point(344, 346); _numY2.Width = 58;
            // 恢复上次范围配置（首次使用时由首图自动填充整图范围）
            int savedX2 = AppSettings.GetInt("mpX2", -1);
            if (savedX2 >= 0)
            {
                _numX1.Value = ClampNum(_numX1, AppSettings.GetInt("mpX1", 0));
                _numY1.Value = ClampNum(_numY1, AppSettings.GetInt("mpY1", 0));
                _numX2.Value = ClampNum(_numX2, savedX2);
                _numY2.Value = ClampNum(_numY2, AppSettings.GetInt("mpY2", 0));
                _rangeInitialized = true;
            }
            Label ld8 = new Label();
            ld8.Text = "查找范围(闭区间)"; ld8.AutoSize = true;
            ld8.Location = new Point(412, 350); ld8.ForeColor = Color.Gray;
            _btnCopyWith = new Button();
            _btnCopyWith.Text = "复制-有注释版";
            _btnCopyWith.Size = new Size(100, 26);
            _btnCopyWith.Location = new Point(544, 344);
            _btnCopyWith.Click += delegate { CopyCode(true); };
            _btnCopyPure = new Button();
            _btnCopyPure.Text = "复制-无注释版";
            _btnCopyPure.Size = new Size(104, 26);
            _btnCopyPure.Location = new Point(650, 344);
            _btnCopyPure.Click += delegate { CopyCode(false); };
            _lastCopyWithComments = AppSettings.GetInt("mpCopyFmt", 1) == 1;

            _txtDm = new TextBox();
            _txtDm.Multiline = true;
            _txtDm.ReadOnly = true;
            _txtDm.ScrollBars = ScrollBars.Vertical;
            _txtDm.BackColor = Color.FromArgb(250, 250, 244);
            _txtDm.Font = new Font("Consolas", 9f);
            _txtDm.Location = new Point(14, 410);
            _txtDm.Size = new Size(732, 110);

            _txtResult = new TextBox();
            _txtResult.Multiline = true;
            _txtResult.ReadOnly = true;
            _txtResult.ScrollBars = ScrollBars.Vertical;
            _txtResult.BackColor = Color.White;
            _txtResult.Font = new Font("Consolas", 9f);
            _txtResult.Location = new Point(14, 528);
            _txtResult.Size = new Size(732, 158);

            _lblSummary = new Label();
            _lblSummary.AutoSize = true;
            _lblSummary.Location = new Point(14, 694);
            _lblSummary.Text = "尚未添加点位";

            _btnCopyOne = new Button();
            _btnCopyOne.Text = "复制选中点位";
            _btnCopyOne.Size = new Size(110, 28);
            _btnCopyOne.Location = new Point(424, 690);
            _btnCopyOne.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnCopyOne.Click += delegate { CopyOne(); };
            _btnCopyAll = new Button();
            _btnCopyAll.Text = "复制结果文本";
            _btnCopyAll.Size = new Size(110, 28);
            _btnCopyAll.Location = new Point(542, 690);
            _btnCopyAll.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnCopyAll.Click += delegate
            {
                if (_owner != null) _owner.SetStatus(ClipboardHelper.SetText(_resultText) ? "多点找色结果已复制" : "复制失败（剪贴板被占用）");
            };
            _btnClose = new Button();
            _btnClose.Text = "关闭";
            _btnClose.Size = new Size(70, 28);
            _btnClose.Location = new Point(660, 690);
            _btnClose.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnClose.Click += delegate { Close(); };

            Controls.Add(_btnAddHover); Controls.Add(lx); Controls.Add(_numX);
            Controls.Add(ly); Controls.Add(_numY); Controls.Add(_btnAdd);
            Controls.Add(_btnRemove); Controls.Add(_btnClear);
            Controls.Add(lt); Controls.Add(_numTol);
            Controls.Add(_chkTargetOnly); Controls.Add(_btnRefresh);
            Controls.Add(lbg); Controls.Add(_bgSwatch); Controls.Add(_lblBg);
            Controls.Add(_list);
            Controls.Add(lr1); Controls.Add(_numRandPts); Controls.Add(_btnRandPts);
            Controls.Add(lr2); Controls.Add(_numRandColors); Controls.Add(_btnRandColors); Controls.Add(btnAllColors);
            Controls.Add(ld1); Controls.Add(_cmbDmMode);
            Controls.Add(ld2); Controls.Add(_numSim);
            Controls.Add(ld3); Controls.Add(_numDir); Controls.Add(_btnDmGen);
            Controls.Add(ld4); Controls.Add(_numX1); Controls.Add(ld5); Controls.Add(_numY1);
            Controls.Add(ld6); Controls.Add(_numX2); Controls.Add(ld7); Controls.Add(_numY2);
            Controls.Add(ld8); Controls.Add(_btnLwGen); Controls.Add(_btnCopyWith); Controls.Add(_btnCopyPure);
            Controls.Add(_txtDm);
            Controls.Add(_txtResult);
            Controls.Add(_lblSummary);
            Controls.Add(_btnCopyOne); Controls.Add(_btnCopyAll); Controls.Add(_btnClose);
            CancelButton = _btnClose;
        }

        private string SepOff() { string s = _txtSepOff.Text; return string.IsNullOrEmpty(s) ? "|" : s; }
        private string SepInner() { string s = _txtSepInner.Text; return string.IsNullOrEmpty(s) ? "," : s; }
        private string SepColor() { string s = _txtSepColor.Text; return string.IsNullOrEmpty(s) ? "|" : s; }

        /// <summary>界面关闭时自动持久化全部可配置项，下次打开自动恢复。</summary>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            AppSettings.Set("mpSim", _numSim.Value.ToString(CultureInfo.InvariantCulture));
            AppSettings.SetInt("mpDir", (int)_numDir.Value);
            AppSettings.SetInt("mpX1", (int)_numX1.Value);
            AppSettings.SetInt("mpY1", (int)_numY1.Value);
            AppSettings.SetInt("mpX2", (int)_numX2.Value);
            AppSettings.SetInt("mpY2", (int)_numY2.Value);
            AppSettings.SetInt("mpDmMode", _cmbDmMode.SelectedIndex);
            AppSettings.SetInt("mpCopyFmt", _lastCopyWithComments ? 1 : 0);
            AppSettings.SetInt("mpRandPts", (int)_numRandPts.Value);
            AppSettings.SetInt("mpRandColors", (int)_numRandColors.Value);
            AppSettings.Set("mpSepOff", SepOff());
            AppSettings.Set("mpSepInner", SepInner());
            AppSettings.Set("mpSepColor", SepColor());
        }

        private void SetMsg(string s)
        {
            _lblSummary.Text = s;
            if (_owner != null) _owner.SetStatus(s);
        }

        /// <summary>主窗体在鼠标悬停画布时调用，记录“悬停点”供一键添加。</summary>
        public void SetHover(int x, int y, Color c, bool on)
        {
            _hasHover = on;
            if (on) { _lastHover = new Point(x, y); _lastHoverColor = c; }
        }

        /// <summary>添加点位（去重），并刷新全部结果。</summary>
        public void AddPoint(int x, int y)
        {
            foreach (Point p in _points)
            {
                if (p.X == x && p.Y == y) { SetMsg(string.Format("点位 ({0},{1}) 已存在", x, y)); return; }
            }
            _points.Add(new Point(x, y));
            RefreshAll();
        }

        /// <summary>整图随机抽取 n 个点位（自动去重），返回实际新增数。</summary>
        internal int RandomPoints(int n)
        {
            Bitmap img = CurrentImage();
            if (img == null) { SetMsg("请先在主窗口打开图像"); return 0; }
            int added = 0, tries = 0;
            while (added < n && tries < n * 50 && _points.Count < img.Width * img.Height)
            {
                tries++;
                Point p = new Point(_rnd.Next(img.Width), _rnd.Next(img.Height));
                if (_points.Contains(p)) continue;
                _points.Add(p);
                added++;
            }
            RefreshAll();
            SetMsg(string.Format("已随机添加 {0} 个点位", added));
            return added;
        }

        /// <summary>从整图出现过的颜色中随机取 n 色（点位用该颜色首现坐标），返回实际新增数。</summary>
        internal int RandomColors(int n)
        {
            return RandomColors(n, false);
        }

        /// <summary>随机取色。excludeBg=true 时排除背景色（四角一致默认背景/边缘众数色）。</summary>
        internal int RandomColors(int n, bool excludeBg)
        {
            Bitmap img = CurrentImage();
            if (img == null) { SetMsg("请先在主窗口打开图像"); return 0; }
            bool truncated;
            Dictionary<int, Point> map = ImageOps.CollectColorPositions(img, 60000, out truncated);
            if (map.Count == 0) { SetMsg("图中没有不透明像素，无法取色"); return 0; }
            int tol = (int)_numTol.Value;
            Color bg = Color.Empty;
            if (excludeBg)
            {
                bool cornerOk;
                Color cornerBg;
                bg = ColorMath.TryDetectCornerBackground(img, tol, out cornerBg)
                    ? cornerBg : ColorMath.DetectBackgroundColor(img);
            }
            List<int> keys = new List<int>(map.Keys);
            // 部分洗牌取前 n 个
            for (int i = 0; i < n && i < keys.Count; i++)
            {
                int j = _rnd.Next(i, keys.Count);
                int tmp = keys[i]; keys[i] = keys[j]; keys[j] = tmp;
            }
            int added = 0;
            for (int i = 0; i < n && i < keys.Count; i++)
            {
                Point p = map[keys[i]];
                if (_points.Contains(p)) continue;
                if (excludeBg && bg != Color.Empty
                    && ColorMath.Chebyshev(Color.FromArgb(keys[i]), bg) <= tol) continue;
                _points.Add(p);
                added++;
            }
            RefreshAll();
            SetMsg(string.Format("全图共 {0} 种颜色，已随机添加 {1} 个颜色点位{2}{3}",
                map.Count, added, truncated ? "（颜色过多，已按前 6 万种采样）" : "",
                excludeBg ? "，已排除背景色" : ""));
            return added;
        }

        private Bitmap CurrentImage()
        {
            return _owner != null ? _owner.CurrentImage : null;
        }

        private void RemoveSelected()
        {
            if (_list.SelectedIndices.Count == 0) { SetMsg("请先在列表中选中要删除的点位"); return; }
            List<int> idxs = new List<int>();
            foreach (int i in _list.SelectedIndices) idxs.Add(i);
            idxs.Sort(delegate(int a, int b) { return b.CompareTo(a); });
            foreach (int i in idxs)
            {
                if (i >= 0 && i < _points.Count) _points.RemoveAt(i);
            }
            RefreshAll();
        }

        private void CopyOne()
        {
            if (_list.SelectedIndices.Count == 0) { SetMsg("请先选中一个点位"); return; }
            string[] lines = _resultText.Replace("\r\n", "\n").Split('\n');
            List<string> picked = new List<string>();
            foreach (int i in _list.SelectedIndices)
            {
                int lineNo = FindPointLine(i);
                if (lineNo >= 0 && lineNo < lines.Length) picked.Add(lines[lineNo]);
            }
            if (picked.Count == 0) return;
            if (_owner != null) _owner.SetStatus(ClipboardHelper.SetText(string.Join("\r\n", picked.ToArray())) ? "已复制选中点位" : "复制失败");
        }

        /// <summary>在结果文本中定位第 index 个点位的行号。</summary>
        private int FindPointLine(int index)
        {
            string[] lines = _resultText.Replace("\r\n", "\n").Split('\n');
            string prefix = (index + 1) + ". (";
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith(prefix)) return i;
            }
            return -1;
        }

        /// <summary>dm 颜色串：RRGGBB（无 #）。</summary>
        private static string DmColor(Color c)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        /// <summary>收集图内的“目标”点位：排除越界点与背景色点位（用于找色代码生成）。</summary>
        private void CollectTargetPoints(Bitmap img, int tol, List<Point> pts, List<Color> cols, out int excludedBg)
        {
            excludedBg = 0;
            foreach (Point p in _points)
            {
                if (p.X < 0 || p.Y < 0 || p.X >= img.Width || p.Y >= img.Height) continue;
                Color c = img.GetPixel(p.X, p.Y);
                if (_bg != Color.Empty && ColorMath.Chebyshev(c, _bg) <= tol)
                {
                    excludedBg++; // 背景色点位不进入找色代码
                    continue;
                }
                pts.Add(p);
                cols.Add(c);
            }
        }

        /// <summary>生成 dm（大漠插件）代码：颜色/坐标/相似度/方向/范围均按 dm 参数格式。</summary>
        internal void GenerateDm()
        {
            Bitmap img = CurrentImage();
            if (img == null) { SetMsg("请先在主窗口打开图像"); return; }
            if (_points.Count == 0) { SetMsg("请先添加点位"); return; }

            int tol = (int)_numTol.Value;
            string sim = _numSim.Value.ToString("0.00", CultureInfo.InvariantCulture);
            int dir = (int)_numDir.Value;
            int x1 = (int)_numX1.Value, y1 = (int)_numY1.Value;
            int x2 = (int)_numX2.Value, y2 = (int)_numY2.Value;

            // 收集图内“目标”点位（背景色点位排除）
            List<Point> inPts = new List<Point>();
            List<Color> inCols = new List<Color>();
            int excludedBg = 0;
            CollectTargetPoints(img, tol, inPts, inCols, out excludedBg);
            if (inPts.Count == 0)
            {
                SetMsg(excludedBg > 0
                    ? "所有点位都是背景色（已全部排除），无法生成 dm 代码"
                    : "所有点位都越界，无法生成 dm 代码");
                return;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine(string.Format("【多点找色->dm 代码】 图像 {0}x{1}  相似度 {2}  方向 {3}  范围 ({4},{5})-({6},{7})",
                img.Width, img.Height, sim, dir, x1, y1, x2, y2));
            sb.AppendLine(string.Format("目标点位 {0} 个，已排除背景色点位 {1} 个（背景色见界面识别结果）；颜色串按点位顺序（含重复颜色）",
                inPts.Count, excludedBg));
            sb.AppendLine("Dim intX, intY");

            if (_cmbDmMode.SelectedIndex == 1)
            {
                // FindMultiColor：第一个点为主色，其余点输出相对偏移（要求多点同时匹配）
                if (inPts.Count < 2)
                {
                    SetMsg("FindMultiColor 需要至少 2 个目标点位（第一个为主色，其余为相对偏移）；可改用 FindColor 模式");
                    return;
                }
                Point anchor = inPts[0];
                string main = DmColor(inCols[0]);
                StringBuilder offs = new StringBuilder();
                for (int i = 1; i < inPts.Count; i++)
                {
                    if (i > 1) offs.Append(SepOff());
                    offs.Append((inPts[i].X - anchor.X).ToString(CultureInfo.InvariantCulture));
                    offs.Append(SepInner());
                    offs.Append((inPts[i].Y - anchor.Y).ToString(CultureInfo.InvariantCulture));
                    offs.Append(SepInner());
                    offs.Append(DmColor(inCols[i]));
                }
                sb.AppendLine(string.Format("dm_ret = dm.FindMultiColor({0}, {1}, {2}, {3}, \"{4}\", \"{5}\", \"{6}\", {7}, intX, intY)",
                    x1, y1, x2, y2, main, offs.ToString(), sim, dir));
                sb.AppendLine("If intX >= 0 And intY >= 0 Then");
                sb.AppendLine("    ' 主色命中位置: intX, intY（其余点按偏移同时匹配）");
                sb.AppendLine("End If");
            }
            else
            {
                // FindColor：范围内命中任意一个列出颜色即返回（保留重复颜色，按点位顺序）
                List<string> colors = new List<string>();
                foreach (Color c in inCols) colors.Add(DmColor(c));
                sb.AppendLine(string.Format("dm_ret = dm.FindColor({0}, {1}, {2}, {3}, \"{4}\", \"{5}\", {6}, intX, intY)",
                    x1, y1, x2, y2, string.Join(SepColor(), colors.ToArray()), sim, dir));
                sb.AppendLine("If intX >= 0 And intY >= 0 Then");
                sb.AppendLine("    ' 命中颜色位置: intX, intY（按方向取第一个命中的颜色）");
                sb.AppendLine("End If");
            }
            sb.AppendLine("' 提示: 相似度 1.00=完全一致，越低越宽松；dir 为查找方向(0-3)");

            _txtDm.Text = sb.ToString();
            SetMsg("dm 代码已生成，可直接复制到按键精灵/大漠插件脚本");
        }

        /// <summary>
        /// 生成乐玩插件代码（易语言格式，函数名按乐玩图色分类）：
        /// 多点模式 = 乐玩.图色_模拟找色（主色+相对偏移，多点同时匹配）；
        /// 任意色模式 = 乐玩.图色_找色。内容与当前界面配置/取色结果一致，
        /// 且已排除背景色点位。
        /// </summary>
        internal void GenerateLw()
        {
            Bitmap img = CurrentImage();
            if (img == null) { SetMsg("请先在主窗口打开图像"); return; }
            if (_points.Count == 0) { SetMsg("请先添加点位"); return; }

            int tol = (int)_numTol.Value;
            string sim = _numSim.Value.ToString("0.00", CultureInfo.InvariantCulture);
            int dir = (int)_numDir.Value;
            int x1 = (int)_numX1.Value, y1 = (int)_numY1.Value;
            int x2 = (int)_numX2.Value, y2 = (int)_numY2.Value;

            List<Point> inPts = new List<Point>();
            List<Color> inCols = new List<Color>();
            int excludedBg = 0;
            CollectTargetPoints(img, tol, inPts, inCols, out excludedBg);
            if (inPts.Count == 0)
            {
                SetMsg(excludedBg > 0
                    ? "所有点位都是背景色（已全部排除），无法生成乐玩代码"
                    : "所有点位都越界，无法生成乐玩代码");
                return;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("' 乐玩多点找色代码（易语言/乐玩插件 图色分类）— 由 ImageDesigner 生成");
            sb.AppendLine("' 图像: " + img.Width + "x" + img.Height + "  范围: (" + x1 + "," + y1 + ")-(" + x2 + "," + y2 +
                ")  相似度: " + sim + "  方向: " + dir);
            sb.AppendLine("' 目标点位: " + inPts.Count + " 个（已排除背景色点位 " + excludedBg + " 个）");

            if (_cmbDmMode.SelectedIndex == 1)
            {
                // 多点同时匹配：第一点为主色，其余点为相对偏移
                if (inPts.Count < 2)
                {
                    SetMsg("多点模式需要至少 2 个目标点位；可切换『FindColor』模式");
                    return;
                }
                Point anchor = inPts[0];
                StringBuilder offs = new StringBuilder();
                for (int i = 1; i < inPts.Count; i++)
                {
                    if (i > 1) offs.Append(SepOff());
                    offs.Append((inPts[i].X - anchor.X).ToString(CultureInfo.InvariantCulture));
                    offs.Append(SepInner());
                    offs.Append((inPts[i].Y - anchor.Y).ToString(CultureInfo.InvariantCulture));
                    offs.Append(SepInner());
                    offs.Append(DmColor(inCols[i]));
                }
                sb.AppendLine("lwts.图色_找色多点 （" + x1 + ", " + y1 + ", " + x2 + ", " + y2 + ", “" +
                    DmColor(inCols[0]) + "”, “" + offs.ToString() + "”, " + sim + ", " + dir + ", 命中x, 命中y）");
                sb.AppendLine("' 命中时 命中x/命中y 为主色坐标；未命中时为 -1");
            }
            else
            {
                List<string> colors = new List<string>();
                foreach (Color c in inCols) colors.Add(DmColor(c));
                sb.AppendLine("lwts.图色_找色 （" + x1 + ", " + y1 + ", " + x2 + ", " + y2 + ", “" +
                    string.Join(SepColor(), colors.ToArray()) + "”, " + sim + ", " + dir + ", 命中x, 命中y）");
                sb.AppendLine("' 命中时 命中x/命中y 为首个命中坐标；未命中时为 -1");
            }

            _txtDm.Text = sb.ToString();
            SetMsg("乐玩代码已生成（易语言格式），可用下方按钮按注释版/无注释版复制");
        }

        /// <summary>复制生成的代码：withComments=false 时剥离注释行（无注释版）；成功后弹 Toast 提示。</summary>
        internal void CopyCode(bool withComments)
        {
            if (_txtDm.Text.Length == 0) { SetMsg("请先点击『生成 dm 代码』或『生成乐玩代码』"); return; }
            string text = _txtDm.Text;
            if (!withComments)
            {
                StringBuilder sb = new StringBuilder();
                foreach (string ln in text.Replace("\r\n", "\n").Split('\n'))
                {
                    if (ln.TrimStart().StartsWith("'")) continue;
                    sb.AppendLine(ln);
                }
                text = sb.ToString().TrimEnd('\r', '\n');
            }
            _lastCopyWithComments = withComments;
            AppSettings.SetInt("mpCopyFmt", withComments ? 1 : 0);
            bool ok = ClipboardHelper.SetText(text);
            SetMsg(ok
                ? (withComments ? "已复制代码（有注释版）" : "已复制代码（无注释版）")
                : "复制失败（剪贴板被占用）");
            if (ok) Toast.Show(this, "复制成功（" + (withComments ? "有注释版" : "无注释版") + "）",
                text, 3200);
            if (_owner != null) _owner.SetStatus(_lblSummary.Text);
        }

        /// <summary>
        /// 工具栏快速入口（全图颜色查询）：排除背景色后，把查找范围内全部非背景色像素颜色
        /// （含重复）查出来，相似度=1，生成任意色找色代码（useLw=true → 乐玩 lwts.图色_找色；
        /// false → 大漠 dm.FindColor），并按当前复制选项自动复制。不占用点位列表。
        /// </summary>
        internal void QuickAllColors(bool useLw)
        {
            Bitmap img = CurrentImage();
            if (img == null) { SetMsg("请先在主窗口打开图像"); return; }
            int count; Color bg; bool corner, trunc;
            string code = ColorQuery.BuildAllColorsCode(useLw, img, (int)_numTol.Value,
                (int)_numX1.Value, (int)_numY1.Value, (int)_numX2.Value, (int)_numY2.Value,
                _numSim.Value.ToString("0.00", CultureInfo.InvariantCulture), (int)_numDir.Value, 2000,
                out count, out bg, out corner, out trunc, SepColor());
            _txtDm.Text = code;
            CopyCode(_lastCopyWithComments);
            SetMsg((useLw ? "乐玩" : "大漠") + "全图颜色查询完成：非背景色像素 " + count + " 个（含重复）已生成代码并复制");
        }

        /// <summary>供主窗体快速入口同步显示生成的代码。</summary>
        internal void SetCodeText(string s) { _txtDm.Text = s; }

        /// <summary>全图颜色查询（排除背景色）：把整图所有非背景色加入点位列表（上限 200 个，取首现坐标）。</summary>
        internal void AllColorsToPoints()
        {
            Bitmap img = CurrentImage();
            if (img == null) { SetMsg("请先打开图像"); return; }
            int tol = (int)_numTol.Value;
            bool cornerOk;
            Color cornerBg;
            Color bg = ColorMath.TryDetectCornerBackground(img, tol, out cornerBg)
                ? cornerBg : ColorMath.DetectBackgroundColor(img);
            bool truncated;
            Dictionary<int, Point> map = ImageOps.CollectColorPositions(img, 60000, out truncated);
            int added = 0, skippedBg = 0;
            foreach (KeyValuePair<int, Point> kv in map)
            {
                Color c = Color.FromArgb(kv.Key);
                if (ColorMath.Chebyshev(c, bg) <= tol) { skippedBg++; continue; }
                if (_points.Contains(kv.Value)) continue;
                if (_points.Count >= 200) break;
                _points.Add(kv.Value);
                added++;
            }
            RefreshAll();
            SetMsg(string.Format("全图共 {0} 种颜色，非背景色 {1} 种：已加入 {2} 个点位{3}{4}",
                map.Count, map.Count - skippedBg, added,
                added >= 200 ? "（已达点位上限，代码生成不受影响）" : "",
                truncated ? "；全图颜色超采样上限" : ""));
        }

        /// <summary>重算：背景色识别 → 逐点取色/分类 → 平均色 → 生成展示与复制文本。</summary>
        public void RefreshAll()
        {
            Bitmap img = CurrentImage();
            _list.BeginUpdate();
            _list.Items.Clear();

            if (img == null)
            {
                _bgSwatch.BackColor = Color.Gray;
                _lblBg.Text = "--（请先在主窗口打开图像）";
                _resultText = "未打开图像";
                _txtResult.Text = _resultText;
                _lblSummary.Text = "未打开图像";
                _list.EndUpdate();
                return;
            }

            // 查找范围：仅首次装载图像时自动填充整图；之后尊重用户编辑与持久化配置
            if (!_rangeInitialized && img.Size != _lastImgSize)
            {
                _numX1.Value = 0;
                _numY1.Value = 0;
                _numX2.Value = Math.Min(_numX2.Maximum, img.Width - 1);
                _numY2.Value = Math.Min(_numY2.Maximum, img.Height - 1);
                _lastImgSize = img.Size;
                if (img.Width > 0 || img.Height > 0) _rangeInitialized = true;
            }

            // 背景色识别：优先四角一致性分析（一致 → 该颜色默认作为背景色并在找色中排除），
            // 不一致时退回边缘众数色
            int tol = (int)_numTol.Value;
            Color cornerBg;
            bool hasCorner = ColorMath.TryDetectCornerBackground(img, tol, out cornerBg);
            Color bg = hasCorner ? cornerBg : ColorMath.DetectBackgroundColor(img);
            _bg = bg;
            _bgCornerOk = hasCorner;
            _bgSwatch.BackColor = bg;
            string bgLine = string.Format("{0}  RGB({1},{2},{3})  {4}  灰度{5}  [识别: {6}]",
                ImageOps.Hex(bg), bg.R, bg.G, bg.B, ColorMath.HsvString(bg),
                ColorMath.GrayValue(bg.R, bg.G, bg.B),
                hasCorner ? "四角一致→默认背景色" : "四角不一致→边缘众数色");
            _lblBg.Text = bgLine;

            List<Color> all = new List<Color>();
            List<Color> targets = new List<Color>();
            int bgCount = 0, invalid = 0, targetCount = 0, lineIdx = 1;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine(string.Format("【多点找色结果】 图像 {0}x{1}  分类容差 {2}  点位 {3} 个",
                img.Width, img.Height, tol, _points.Count));
            sb.AppendLine("背景色(自动识别): " + bgLine);
            sb.AppendLine("HSV 约定: H 0-359, S/V 0-255；灰度=BT.601 亮度");

            foreach (Point p in _points)
            {
                bool inImg = p.X >= 0 && p.Y >= 0 && p.X < img.Width && p.Y < img.Height;
                string line;
                if (!inImg)
                {
                    invalid++;
                    line = string.Format("{0}. ({1},{2})  越界（超出图像范围）", lineIdx, p.X, p.Y);
                    ListViewItem it = new ListViewItem(lineIdx.ToString());
                    it.SubItems.Add(string.Format("({0},{1})", p.X, p.Y));
                    it.SubItems.Add("--");
                    it.SubItems.Add("--");
                    it.SubItems.Add("--");
                    it.SubItems.Add("--");
                    it.SubItems.Add("越界");
                    it.ForeColor = Color.Firebrick;
                    _list.Items.Add(it);
                }
                else
                {
                    Color c = img.GetPixel(p.X, p.Y);
                    bool isBg = ColorMath.Chebyshev(c, bg) <= tol;
                    string cls = isBg ? "背景" : "目标";
                    if (isBg) bgCount++; else { targetCount++; targets.Add(c); }
                    all.Add(c);
                    line = string.Format("{0}. ({1},{2})  RGB({3},{4},{5})  {6}  {7}  灰度{8}  [{9}]",
                        lineIdx, p.X, p.Y, c.R, c.G, c.B, ImageOps.Hex(c),
                        ColorMath.HsvString(c), ColorMath.GrayValue(c.R, c.G, c.B), cls);

                    ListViewItem it = new ListViewItem(lineIdx.ToString());
                    it.SubItems.Add(string.Format("({0},{1})", p.X, p.Y));
                    it.SubItems.Add(string.Format("({0},{1},{2})", c.R, c.G, c.B));
                    it.SubItems.Add(ImageOps.Hex(c));
                    it.SubItems.Add(ColorMath.HsvString(c));
                    it.SubItems.Add(ColorMath.GrayValue(c.R, c.G, c.B).ToString());
                    it.SubItems.Add(cls);
                    if (isBg) it.ForeColor = Color.Gray;
                    _list.Items.Add(it);
                }
                sb.AppendLine(line);
                lineIdx++;
            }

            List<Color> src = _chkTargetOnly.Checked ? targets : all;
            string avgLine;
            if (src.Count == 0)
            {
                avgLine = "平均色: --（无参与计算的点位）";
            }
            else
            {
                Color avg = ColorMath.AverageColors(src);
                avgLine = string.Format("RGB({0},{1},{2})  {3}  {4}  灰度{5}",
                    avg.R, avg.G, avg.B, ImageOps.Hex(avg),
                    ColorMath.HsvString(avg), ColorMath.GrayValue(avg.R, avg.G, avg.B));
            }
            sb.AppendLine("── 平均色（" + (_chkTargetOnly.Checked ? "仅目标点" : "全部点位") + "，共 " + src.Count + " 个）──");
            sb.AppendLine(avgLine);

            _resultText = sb.ToString();
            _txtResult.Text = _resultText;
            _lblSummary.Text = string.Format("共 {0} 点：目标 {1}，背景 {2}，越界 {3}｜双击列表行可复制该点",
                _points.Count, targetCount, bgCount, invalid);
            _list.EndUpdate();
        }
    }
}
