using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ImageDesigner
{
    /// <summary>
    /// 保存图片对话框：文件名 + 可视化格式选择（PNG/JPEG/BMP/GIF/TIFF/ICO）+ JPG 质量调节，
    /// 实时显示最终保存路径；切换格式自动纠正扩展名。
    /// </summary>
    public class SaveImageDialog : Form
    {
        public enum ImageFmt { Png = 0, Jpeg = 1, Bmp = 2, Gif = 3, Tiff = 4, Ico = 5 }

        private static readonly string[] Exts = { ".png", ".jpg", ".bmp", ".gif", ".tif", ".ico" };

        private string _dir;
        private readonly TextBox _txtName;
        private readonly Label _lblDir;
        private readonly ComboBox _cmbFmt;
        private readonly NumericUpDown _numQuality;
        private readonly Label _lblPath;
        private readonly Button _btnOk;

        /// <summary>用户点击保存后（未取消）的最终保存路径。</summary>
        public string SavedPath { get; private set; }

        /// <summary>JPEG 质量（1-100），其他格式忽略。</summary>
        public int Quality { get { return (int)_numQuality.Value; } }

        public SaveImageDialog(string baseName, string dir, int jpegQuality)
        {
            _dir = dir;
            Text = "保存图片";
            ClientSize = new Size(560, 210);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("微软雅黑", 9f);

            Label l1 = new Label();
            l1.Text = "保存到:"; l1.AutoSize = true; l1.Location = new Point(14, 18);
            _lblDir = new Label();
            _lblDir.Text = _dir; _lblDir.AutoSize = false;
            _lblDir.Location = new Point(80, 18); _lblDir.Size = new Size(388, 20);
            _lblDir.AutoEllipsis = true;
            _lblDir.ForeColor = Color.Gray;
            Button btnBrowse = new Button();
            btnBrowse.Text = "浏览...";
            btnBrowse.Size = new Size(60, 24);
            btnBrowse.Location = new Point(486, 14);
            btnBrowse.Click += delegate
            {
                using (FolderBrowserDialog fb = new FolderBrowserDialog())
                {
                    fb.Description = "选择保存目录";
                    if (Directory.Exists(_dir)) fb.SelectedPath = _dir;
                    if (fb.ShowDialog(this) == DialogResult.OK)
                    {
                        _dir = fb.SelectedPath;
                        _lblDir.Text = _dir;
                        AppSettings.Set("saveDir", _dir);
                        UpdatePath();
                    }
                }
            };

            Label l2 = new Label();
            l2.Text = "文件名:"; l2.AutoSize = true; l2.Location = new Point(14, 52);
            _txtName = new TextBox();
            _txtName.Location = new Point(80, 48); _txtName.Width = 240;
            _txtName.Text = baseName == null ? "" : Path.GetFileNameWithoutExtension(baseName);
            _txtName.TextChanged += delegate { UpdatePath(); };

            Label l3 = new Label();
            l3.Text = "格式:"; l3.AutoSize = true; l3.Location = new Point(14, 86);
            _cmbFmt = new ComboBox();
            _cmbFmt.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbFmt.Items.AddRange(new object[]
            {
                "PNG（无损，支持透明）",
                "JPEG（照片/体积小，不支持透明）",
                "BMP（无损位图）",
                "GIF（256 色）",
                "TIFF（无损，支持透明）",
                "ICO（图标，自动生成 16~256 多尺寸）"
            });
            _cmbFmt.Location = new Point(80, 82); _cmbFmt.Width = 240;
            _cmbFmt.SelectedIndexChanged += delegate { UpdateQualityEnabled(); UpdatePath(); };

            Label l4 = new Label();
            l4.Text = "JPG质量:"; l4.AutoSize = true; l4.Location = new Point(14, 122);
            _numQuality = new NumericUpDown();
            _numQuality.Minimum = 1; _numQuality.Maximum = 100;
            _numQuality.Value = Math.Max(1, Math.Min(100, jpegQuality));
            _numQuality.Location = new Point(80, 118); _numQuality.Width = 60;

            _lblPath = new Label();
            _lblPath.AutoSize = true; _lblPath.Location = new Point(14, 152);
            _lblPath.ForeColor = Color.Gray;

            _btnOk = new Button();
            _btnOk.Text = "保存";
            _btnOk.Size = new Size(90, 30);
            _btnOk.Location = new Point(354, 168);
            _btnOk.Click += OnSave;
            Button btnCancel = new Button();
            btnCancel.Text = "取消";
            btnCancel.Size = new Size(90, 30);
            btnCancel.Location = new Point(452, 168);
            btnCancel.DialogResult = DialogResult.Cancel;

            Controls.Add(l1); Controls.Add(_lblDir); Controls.Add(btnBrowse);
            Controls.Add(l2); Controls.Add(_txtName);
            Controls.Add(l3); Controls.Add(_cmbFmt);
            Controls.Add(l4); Controls.Add(_numQuality);
            Controls.Add(_lblPath);
            Controls.Add(_btnOk); Controls.Add(btnCancel);
            CancelButton = btnCancel;
            AcceptButton = _btnOk;

            // 默认格式跟随传入文件名的扩展名
            string ext = string.IsNullOrEmpty(baseName) ? "" : Path.GetExtension(baseName).ToLowerInvariant();
            if (ext == ".jpeg") ext = ".jpg";
            _cmbFmt.SelectedIndex = 0;
            for (int i = 0; i < Exts.Length; i++)
            {
                if (Exts[i] == ext) { _cmbFmt.SelectedIndex = i; break; }
            }
            UpdateQualityEnabled();
            UpdatePath();
        }

        private ImageFmt SelectedFmt()
        {
            return _cmbFmt.SelectedIndex >= 0 ? (ImageFmt)_cmbFmt.SelectedIndex : ImageFmt.Png;
        }

        private void UpdateQualityEnabled()
        {
            _numQuality.Enabled = SelectedFmt() == ImageFmt.Jpeg;
        }

        private void UpdatePath()
        {
            try { _lblPath.Text = ComputePath(); } catch { }
        }

        /// <summary>按当前文件名+格式计算最终保存路径（扩展名自动纠正）。</summary>
        internal string ComputePath()
        {
            string ext = Exts[(int)SelectedFmt()];
            string baseName = ImageOps.SanitizeFileName(_txtName.Text.Trim());
            if (baseName.Length == 0) baseName = "未命名";
            return Path.Combine(_dir, baseName + ext);
        }

        /// <summary>测试/编程入口：切换保存目录。</summary>
        internal void SetDir(string d)
        {
            _dir = d;
            _lblDir.Text = d;
            UpdatePath();
        }

        /// <summary>测试/编程入口：切换格式。</summary>
        internal void SelectFormatIndex(int i)
        {
            _cmbFmt.SelectedIndex = Math.Max(0, Math.Min(_cmbFmt.Items.Count - 1, i));
        }

        private void OnSave(object s, EventArgs e)
        {
            if (_txtName.Text.Trim().Length == 0)
            {
                MessageBox.Show(this, "请输入文件名。", "保存图片", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SavedPath = ComputePath();
            if (File.Exists(SavedPath))
            {
                DialogResult r = MessageBox.Show(this, "文件已存在，确定覆盖？\r\n" + SavedPath,
                    "保存图片", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes) return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
