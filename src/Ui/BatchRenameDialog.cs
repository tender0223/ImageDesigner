using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ImageDesigner
{
    /// <summary>
    /// 批量重命名：前缀 + 序号(可保留原文件名) + 后缀，先预览再执行；
    /// 冲突（目标已存在/计划内重名/非法名称）标红并跳过，执行阶段逐条汇报失败。
    /// </summary>
    public class BatchRenameDialog : Form
    {
        private TextBox _txtDir, _txtExts, _txtPrefix, _txtSuffix;
        private CheckBox _chkSub, _chkKeepName, _chkLowerExt;
        private ComboBox _cmbSort;
        private NumericUpDown _numStart, _numDigits;
        private Button _btnDir, _btnPreview, _btnRun, _btnClose;
        private ListView _list;
        private Label _lblSummary;

        private List<RenamePlan> _plans;

        /// <summary>UI 冒烟测试专用：跳过“存在冲突项”的确认弹窗。</summary>
        internal static bool SkipConfirmPrompt = false;

        private class RenamePlan
        {
            public string Old, New, Status;
            public bool Ready, Unchanged, Conflict;
        }

        public BatchRenameDialog()
        {
            Text = "批量重命名";
            ClientSize = new Size(700, 560);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            Font = new Font("微软雅黑", 9f);

            Label lb1 = new Label();
            lb1.Text = "目录:";
            lb1.Location = new Point(14, 16);
            lb1.AutoSize = true;
            _txtDir = new TextBox();
            _txtDir.Location = new Point(60, 12);
            _txtDir.Width = 440;
            _btnDir = new Button();
            _btnDir.Text = "浏览...";
            _btnDir.Size = new Size(54, 25);
            _btnDir.Location = new Point(508, 11);
            _btnDir.Click += delegate
            {
                using (FolderBrowserDialog fb = new FolderBrowserDialog())
                {
                    string cur = _txtDir.Text.Trim();
                    if (cur.Length > 0 && Directory.Exists(cur)) fb.SelectedPath = cur;
                    if (fb.ShowDialog() == DialogResult.OK) _txtDir.Text = fb.SelectedPath;
                }
            };

            _chkSub = new CheckBox();
            _chkSub.Text = "包含子目录";
            _chkSub.AutoSize = true;
            _chkSub.Location = new Point(60, 40);
            Label lb2 = new Label();
            lb2.Text = "扩展名:";
            lb2.Location = new Point(200, 43);
            lb2.AutoSize = true;
            _txtExts = new TextBox();
            _txtExts.Location = new Point(262, 40);
            _txtExts.Width = 180;
            _txtExts.Text = "png;jpg;jpeg;bmp;gif";

            Label lb3 = new Label();
            lb3.Text = "排序:";
            lb3.Location = new Point(14, 69);
            lb3.AutoSize = true;
            _cmbSort = new ComboBox();
            _cmbSort.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbSort.Items.AddRange(new object[] { "名称升序", "名称降序", "修改时间(旧→新)", "修改时间(新→旧)" });
            _cmbSort.SelectedIndex = 0;
            _cmbSort.Location = new Point(60, 66);
            _cmbSort.Width = 150;

            Label lb4 = new Label();
            lb4.Text = "前缀:";
            lb4.Location = new Point(14, 99);
            lb4.AutoSize = true;
            _txtPrefix = new TextBox();
            _txtPrefix.Location = new Point(60, 96);
            _txtPrefix.Width = 100;
            _chkKeepName = new CheckBox();
            _chkKeepName.Text = "保留原文件名";
            _chkKeepName.AutoSize = true;
            _chkKeepName.Location = new Point(170, 97);
            Label lb5 = new Label();
            lb5.Text = "起始:";
            lb5.Location = new Point(292, 99);
            lb5.AutoSize = true;
            _numStart = new NumericUpDown();
            _numStart.Minimum = 0; _numStart.Maximum = 9999999; _numStart.Value = 1;
            _numStart.Location = new Point(334, 96); _numStart.Width = 62;
            Label lb6 = new Label();
            lb6.Text = "位数:";
            lb6.Location = new Point(404, 99);
            lb6.AutoSize = true;
            _numDigits = new NumericUpDown();
            _numDigits.Minimum = 1; _numDigits.Maximum = 8; _numDigits.Value = 3;
            _numDigits.Location = new Point(446, 96); _numDigits.Width = 50;
            Label lb7 = new Label();
            lb7.Text = "后缀:";
            lb7.Location = new Point(506, 99);
            lb7.AutoSize = true;
            _txtSuffix = new TextBox();
            _txtSuffix.Location = new Point(550, 96);
            _txtSuffix.Width = 100;

            _chkLowerExt = new CheckBox();
            _chkLowerExt.Text = "扩展名转小写";
            _chkLowerExt.AutoSize = true;
            _chkLowerExt.Location = new Point(14, 124);
            _btnPreview = new Button();
            _btnPreview.Text = "刷新预览";
            _btnPreview.Size = new Size(100, 28);
            _btnPreview.Location = new Point(200, 120);
            _btnPreview.Click += delegate { BuildPlans(); };

            _list = new ListView();
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.CheckBoxes = false;
            _list.Columns.Add("原文件名", 300);
            _list.Columns.Add("新文件名", 300);
            _list.Columns.Add("状态", 88);
            _list.Location = new Point(14, 156);
            _list.Size = new Size(672, 356);
            _list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            _lblSummary = new Label();
            _lblSummary.Location = new Point(14, 522);
            _lblSummary.AutoSize = true;
            _lblSummary.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            _lblSummary.Text = "请选择目录并刷新预览";

            _btnRun = new Button();
            _btnRun.Text = "执行重命名";
            _btnRun.Size = new Size(110, 30);
            _btnRun.Location = new Point(456, 518);
            _btnRun.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnRun.Enabled = false;
            _btnRun.Click += delegate { Execute(); };
            _btnClose = new Button();
            _btnClose.Text = "关闭";
            _btnClose.Size = new Size(90, 30);
            _btnClose.Location = new Point(574, 518);
            _btnClose.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnClose.Click += delegate { Close(); };

            Controls.Add(lb1); Controls.Add(_txtDir); Controls.Add(_btnDir);
            Controls.Add(_chkSub); Controls.Add(lb2); Controls.Add(_txtExts);
            Controls.Add(lb3); Controls.Add(_cmbSort);
            Controls.Add(lb4); Controls.Add(_txtPrefix); Controls.Add(_chkKeepName);
            Controls.Add(lb5); Controls.Add(_numStart); Controls.Add(lb6); Controls.Add(_numDigits);
            Controls.Add(lb7); Controls.Add(_txtSuffix);
            Controls.Add(_chkLowerExt); Controls.Add(_btnPreview);
            Controls.Add(_list);
            Controls.Add(_lblSummary); Controls.Add(_btnRun); Controls.Add(_btnClose);

            _txtDir.Text = AppSettings.Get("renameDir", AppSettings.Get("batchSrc", ""));
            _chkSub.Checked = AppSettings.GetBool("renameSub", false);
            _txtPrefix.Text = AppSettings.Get("renamePrefix", "");
            _txtSuffix.Text = AppSettings.Get("renameSuffix", "");
            _chkKeepName.Checked = AppSettings.GetBool("renameKeepName", false);
            _chkLowerExt.Checked = AppSettings.GetBool("renameLowerExt", false);
            _cmbSort.SelectedIndex = Math.Max(0, Math.Min(3, AppSettings.GetInt("renameSort", 0)));

            if (_txtDir.Text.Trim().Length > 0 && Directory.Exists(_txtDir.Text.Trim())) BuildPlans();
        }

        private void SaveSettings()
        {
            AppSettings.Set("renameDir", _txtDir.Text);
            AppSettings.SetBool("renameSub", _chkSub.Checked);
            AppSettings.Set("renamePrefix", _txtPrefix.Text);
            AppSettings.Set("renameSuffix", _txtSuffix.Text);
            AppSettings.SetBool("renameKeepName", _chkKeepName.Checked);
            AppSettings.SetBool("renameLowerExt", _chkLowerExt.Checked);
            AppSettings.SetInt("renameSort", _cmbSort.SelectedIndex);
        }

        private void BuildPlans()
        {
            string dir = _txtDir.Text.Trim();
            if (dir.Length == 0 || !Directory.Exists(dir))
            {
                MessageBox.Show(this, "目录无效，请重新选择。", "批量重命名", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            SaveSettings();

            List<string> files = ImageOps.EnumerateImageFiles(dir, _txtExts.Text, _chkSub.Checked);
            if (files.Count == 0)
            {
                _plans = new List<RenamePlan>();
                _list.Items.Clear();
                _btnRun.Enabled = false;
                _lblSummary.Text = "未找到匹配的图片文件";
                return;
            }

            Comparison<string> cmp;
            switch (_cmbSort.SelectedIndex)
            {
                case 1: cmp = delegate(string a, string b) { return string.Compare(b, a, StringComparison.CurrentCultureIgnoreCase); }; break;
                case 2: cmp = delegate(string a, string b) { return File.GetLastWriteTime(a).CompareTo(File.GetLastWriteTime(b)); }; break;
                case 3: cmp = delegate(string a, string b) { return File.GetLastWriteTime(b).CompareTo(File.GetLastWriteTime(a)); }; break;
                default: cmp = delegate(string a, string b) { return string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase); }; break;
            }
            files.Sort(cmp);

            _plans = new List<RenamePlan>();
            Dictionary<string, int> used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int seq = (int)_numStart.Value;
            int digits = (int)_numDigits.Value;
            string prefix = _txtPrefix.Text;
            string suffix = _txtSuffix.Text;

            foreach (string f in files)
            {
                RenamePlan p = new RenamePlan();
                p.Old = f;
                string oldExt = Path.GetExtension(f);
                string newExt = _chkLowerExt.Checked ? oldExt.ToLowerInvariant() : oldExt;
                string baseOld = Path.GetFileNameWithoutExtension(f);
                string raw = prefix + (_chkKeepName.Checked ? baseOld : seq.ToString("D" + digits)) + suffix;
                string clean = ImageOps.SanitizeFileName(raw);
                string newFull = Path.Combine(Path.GetDirectoryName(f), clean + newExt);
                p.New = newFull;

                bool sameName = string.Equals(baseOld, clean, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(oldExt, newExt, StringComparison.OrdinalIgnoreCase);
                if (clean.Length == 0)
                {
                    p.Status = "名称为空"; p.Conflict = true;
                }
                else if (sameName)
                {
                    p.Status = "保持不变"; p.Unchanged = true;
                }
                else if (File.Exists(newFull) && !string.Equals(Path.GetFullPath(newFull), Path.GetFullPath(f), StringComparison.OrdinalIgnoreCase))
                {
                    p.Status = "目标已存在"; p.Conflict = true;
                }
                else if (used.ContainsKey(newFull))
                {
                    p.Status = "计划内重名"; p.Conflict = true;
                }
                else
                {
                    used[newFull] = 1;
                    p.Status = "就绪"; p.Ready = true;
                }
                _plans.Add(p);
                if (!_chkKeepName.Checked) seq++;
            }

            FillList();
        }

        private void FillList()
        {
            _list.Items.Clear();
            int ready = 0, unchanged = 0, conflict = 0;
            foreach (RenamePlan p in _plans)
            {
                ListViewItem it = new ListViewItem(Path.GetFileName(p.Old));
                it.SubItems.Add(Path.GetFileName(p.New));
                it.SubItems.Add(p.Status);
                if (p.Conflict) it.ForeColor = Color.Firebrick;
                else if (p.Unchanged) it.ForeColor = Color.Gray;
                _list.Items.Add(it);
                if (p.Ready) ready++;
                else if (p.Unchanged) unchanged++;
                else conflict++;
            }
            _btnRun.Enabled = ready > 0;
            _lblSummary.Text = string.Format("共 {0} 个文件：可执行 {1}，保持不变 {2}，冲突 {3}",
                _plans.Count, ready, unchanged, conflict);
        }

        private void Execute()
        {
            if (_plans == null) return;
            int conflict = 0;
            foreach (RenamePlan p in _plans)
            {
                if (p.Conflict) conflict++;
            }
            if (conflict > 0 && !SkipConfirmPrompt)
            {
                DialogResult r = MessageBox.Show(this,
                    string.Format("存在 {0} 个冲突项将被跳过，仅执行无冲突项。继续？", conflict),
                    "批量重命名", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes) return;
            }

            int ok = 0, fail = 0;
            string failMsg = "";
            foreach (RenamePlan p in _plans)
            {
                if (!p.Ready) continue;
                try
                {
                    File.Move(p.Old, p.New);
                    p.Status = "完成";
                    p.Ready = false;
                    ok++;
                }
                catch (Exception ex)
                {
                    p.Status = "失败";
                    p.Conflict = true;
                    fail++;
                    failMsg += Path.GetFileName(p.Old) + ": " + ex.Message + "\r\n";
                }
            }
            FillList();
            _lblSummary.Text = string.Format("重命名完成：成功 {0}，失败 {1}", ok, fail);
            if (fail > 0)
            {
                MessageBox.Show(this, "以下文件重命名失败（文件可能被占用）:\r\n" + failMsg,
                    "批量重命名", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
