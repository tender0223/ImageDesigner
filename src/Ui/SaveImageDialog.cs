using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ImageDesigner
{
    /// <summary>
    /// 保存图片对话框：完整保存路径可直接编辑（目录+文件名随意改），
    /// 「浏览...」调用系统保存对话框快速选择；格式下拉切换自动纠正扩展名；JPEG 质量可调。
    /// </summary>
    public class SaveImageDialog : Form
    {
        public enum ImageFmt { Png = 0, Jpeg = 1, Bmp = 2, Gif = 3, Tiff = 4, Ico = 5 }

        private static readonly string[] Exts = { ".png", ".jpg", ".bmp", ".gif", ".tif", ".ico" };

        private readonly TextBox _txtPath;
        private readonly ComboBox _cmbFmt;
        private readonly NumericUpDown _numQuality;
        private readonly Button _btnOk;

        /// <summary>用户点击保存后（未取消）的最终保存路径。</summary>
        public string SavedPath { get; private set; }

        /// <summary>JPEG 质量（1-100），其他格式忽略。</summary>
        public int Quality { get { return (int)_numQuality.Value; } }

        public SaveImageDialog(string initialPath, int jpegQuality)
        {
            Text = "保存图片";
            ClientSize = new Size(600, 168);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("微软雅黑", 9f);

            Label l1 = new Label();
            l1.Text = "保存路径:"; l1.AutoSize = true; l1.Location = new Point(14, 18);
            _txtPath = new TextBox();
            _txtPath.Location = new Point(90, 14); _txtPath.Width = 386;
            _txtPath.Text = initialPath == null ? "" : initialPath;
            Button btnBrowse = new Button();
            btnBrowse.Text = "浏览...";
            btnBrowse.Size = new Size(70, 25);
            btnBrowse.Location = new Point(482, 12);
            btnBrowse.Click += delegate { OnBrowse(); };

            Label l2 = new Label();
            l2.Text = "格式:"; l2.AutoSize = true; l2.Location = new Point(14, 56);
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
            _cmbFmt.Location = new Point(90, 52); _cmbFmt.Width = 240;
            _cmbFmt.SelectedIndexChanged += delegate { OnFormatChanged(); };

            Label l3 = new Label();
            l3.Text = "JPG质量:"; l3.AutoSize = true; l3.Location = new Point(14, 92);
            _numQuality = new NumericUpDown();
            _numQuality.Minimum = 1; _numQuality.Maximum = 100;
            _numQuality.Value = Math.Max(1, Math.Min(100, jpegQuality));
            _numQuality.Location = new Point(90, 88); _numQuality.Width = 60;

            _btnOk = new Button();
            _btnOk.Text = "保存";
            _btnOk.Size = new Size(90, 30);
            _btnOk.Location = new Point(14, 126);
            _btnOk.Click += OnSave;
            Button btnCancel = new Button();
            btnCancel.Text = "取消";
            btnCancel.Size = new Size(90, 30);
            btnCancel.Location = new Point(112, 126);
            btnCancel.DialogResult = DialogResult.Cancel;

            Controls.Add(l1); Controls.Add(_txtPath); Controls.Add(btnBrowse);
            Controls.Add(l2); Controls.Add(_cmbFmt);
            Controls.Add(l3); Controls.Add(_numQuality);
            Controls.Add(_btnOk); Controls.Add(btnCancel);
            CancelButton = btnCancel;
            AcceptButton = _btnOk;

            // 默认格式跟随传入路径的扩展名
            string ext = string.IsNullOrEmpty(initialPath) ? "" : Path.GetExtension(initialPath).ToLowerInvariant();
            if (ext == ".jpeg") ext = ".jpg";
            _cmbFmt.SelectedIndex = 0;
            for (int i = 0; i < Exts.Length; i++)
            {
                if (Exts[i] == ext) { _cmbFmt.SelectedIndex = i; break; }
            }
            UpdateQualityEnabled();
        }

        private ImageFmt SelectedFmt()
        {
            return _cmbFmt.SelectedIndex >= 0 ? (ImageFmt)_cmbFmt.SelectedIndex : ImageFmt.Png;
        }

        private void UpdateQualityEnabled()
        {
            _numQuality.Enabled = SelectedFmt() == ImageFmt.Jpeg;
        }

        /// <summary>格式切换时自动纠正路径扩展名。</summary>
        private void OnFormatChanged()
        {
            string cur = _txtPath.Text.Trim();
            if (cur.Length == 0) return;
            string ext = Exts[(int)SelectedFmt()];
            string dir = Path.GetDirectoryName(cur);
            string name = Path.GetFileNameWithoutExtension(cur);
            _txtPath.Text = Path.Combine(string.IsNullOrEmpty(dir) ? "." : dir, name + ext);
        }

        /// <summary>系统保存对话框：自由浏览目录并选择/输入文件名。</summary>
        private void OnBrowse()
        {
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = "选择保存位置";
                dlg.Filter = "PNG 图片|*.png|JPEG 图片|*.jpg;*.jpeg|BMP 图片|*.bmp|GIF 图片|*.gif|TIFF 图片|*.tif;*.tiff|ICO 图标|*.ico|所有支持格式|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico";
                dlg.FilterIndex = (int)SelectedFmt() + 1;
                string curDir = Path.GetDirectoryName(_txtPath.Text);
                if (!string.IsNullOrEmpty(curDir) && Directory.Exists(curDir)) dlg.InitialDirectory = curDir;
                dlg.FileName = Path.GetFileName(_txtPath.Text);
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _txtPath.Text = dlg.FileName;
                    string e = Path.GetExtension(dlg.FileName).ToLowerInvariant();
                    if (e == ".jpeg") e = ".jpg";
                    for (int i = 0; i < Exts.Length; i++)
                    {
                        if (Exts[i] == e) { _cmbFmt.SelectedIndex = i; break; }
                    }
                }
            }
        }

        /// <summary>最终保存路径（按当前格式自动纠正扩展名）。</summary>
        internal string ComputePath()
        {
            string cur = _txtPath.Text.Trim();
            if (cur.Length == 0) return Path.Combine(AppSettings.Get("saveDir", ""), "未命名" + Exts[(int)SelectedFmt()]);
            string ext = Exts[(int)SelectedFmt()];
            string dir = Path.GetDirectoryName(cur);
            string name = ImageOps.SanitizeFileName(Path.GetFileNameWithoutExtension(cur));
            if (name.Length == 0) name = "未命名";
            return Path.Combine(string.IsNullOrEmpty(dir) ? "." : dir, name + ext);
        }

        /// <summary>测试/编程入口：设置完整保存路径。</summary>
        internal void SetPath(string path) { _txtPath.Text = path; }

        /// <summary>测试/编程入口：切换格式。</summary>
        internal void SelectFormatIndex(int i)
        {
            _cmbFmt.SelectedIndex = Math.Max(0, Math.Min(_cmbFmt.Items.Count - 1, i));
        }

        private void OnSave(object s, EventArgs e)
        {
            if (_txtPath.Text.Trim().Length == 0)
            {
                MessageBox.Show(this, "请输入保存路径。", "保存图片", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SavedPath = ComputePath();
            string dir = Path.GetDirectoryName(SavedPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                try { Directory.CreateDirectory(dir); }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "无法创建目录: " + ex.Message, "保存图片", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }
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
