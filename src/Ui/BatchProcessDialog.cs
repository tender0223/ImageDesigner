using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.ComponentModel;
using System.Threading;
using System.Windows.Forms;

namespace ImageDesigner
{
    /// <summary>
    /// 批量处理：对目录中的图片执行 自动裁剪(条件不满足则跳过) → 缩放 → 格式转换，
    /// 输出到独立目录，单文件失败不中断整批，日志实时显示。
    /// </summary>
    public class BatchProcessDialog : Form
    {
        private TextBox _txtSrc, _txtOut;
        private CheckBox _chkSub, _chkCrop, _chkScale, _chkKeepRatio, _chkOverwrite;
        private NumericUpDown _numCropTol, _numCropPad, _numW, _numH, _numQuality;
        private ComboBox _cmbFormat;
        private Button _btnRun, _btnCancelRun, _btnOpenOut;
        private ProgressBar _bar;
        private ListBox _log;
        private Label _lblSummary;

        private BackgroundWorker _worker;
        private int _okCount, _skipCount, _failCount;
        private string _lastOutDir;

        public BatchProcessDialog()
        {
            Text = "批量处理";
            ClientSize = new Size(640, 532);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            Font = new Font("微软雅黑", 9f);

            Label lb1 = new Label();
            lb1.Text = "源目录:";
            lb1.Location = new Point(14, 16);
            lb1.AutoSize = true;
            _txtSrc = new TextBox();
            _txtSrc.Location = new Point(80, 12);
            _txtSrc.Width = 370;
            Button bSrc;
            _btnBrowse(_txtSrc, out bSrc);
            bSrc.Location = new Point(458, 11);

            _chkSub = new CheckBox();
            _chkSub.Text = "包含子目录";
            _chkSub.AutoSize = true;
            _chkSub.Location = new Point(80, 40);

            Label lb2 = new Label();
            lb2.Text = "输出目录:";
            lb2.Location = new Point(14, 68);
            lb2.AutoSize = true;
            _txtOut = new TextBox();
            _txtOut.Location = new Point(80, 64);
            _txtOut.Width = 370;
            Button bOut;
            _btnBrowse(_txtOut, out bOut);
            bOut.Location = new Point(458, 63);

            _chkCrop = new CheckBox();
            _chkCrop.Text = "自动裁剪（仅当四角颜色一致才裁剪，否则跳过并记录）";
            _chkCrop.AutoSize = true;
            _chkCrop.Location = new Point(14, 94);
            _chkCrop.Checked = true;

            Label lbTol = new Label();
            lbTol.Text = "裁剪容差:";
            lbTol.Location = new Point(34, 123);
            lbTol.AutoSize = true;
            _numCropTol = new NumericUpDown();
            _numCropTol.Minimum = 0; _numCropTol.Maximum = 255; _numCropTol.Value = 0;
            _numCropTol.Location = new Point(104, 120); _numCropTol.Width = 60;
            Label lbPad = new Label();
            lbPad.Text = "边距:";
            lbPad.Location = new Point(174, 123);
            lbPad.AutoSize = true;
            _numCropPad = new NumericUpDown();
            _numCropPad.Minimum = 0; _numCropPad.Maximum = 256; _numCropPad.Value = 0;
            _numCropPad.Location = new Point(216, 120); _numCropPad.Width = 60;

            Label lbFmt = new Label();
            lbFmt.Text = "输出格式:";
            lbFmt.Location = new Point(14, 151);
            lbFmt.AutoSize = true;
            _cmbFormat = new ComboBox();
            _cmbFormat.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbFormat.Items.AddRange(new object[] { "保持原格式", "PNG", "JPG", "BMP", "GIF", "TIFF", "ICO" });
            _cmbFormat.SelectedIndex = 0;
            _cmbFormat.Location = new Point(100, 148);
            _cmbFormat.Width = 130;

            _chkScale = new CheckBox();
            _chkScale.Text = "缩放尺寸:";
            _chkScale.AutoSize = true;
            _chkScale.Location = new Point(14, 178);
            Label lbW = new Label(); lbW.Text = "宽"; lbW.AutoSize = true; lbW.Location = new Point(112, 181);
            _numW = new NumericUpDown(); _numW.Minimum = 1; _numW.Maximum = 20000; _numW.Value = 512;
            _numW.Location = new Point(138, 178); _numW.Width = 66; _numW.Enabled = false;
            Label lbH = new Label(); lbH.Text = "高"; lbH.AutoSize = true; lbH.Location = new Point(212, 181);
            _numH = new NumericUpDown(); _numH.Minimum = 1; _numH.Maximum = 20000; _numH.Value = 512;
            _numH.Location = new Point(238, 178); _numH.Width = 66; _numH.Enabled = false;
            _chkKeepRatio = new CheckBox();
            _chkKeepRatio.Text = "保持比例(等比缩到宽高内)";
            _chkKeepRatio.AutoSize = true;
            _chkKeepRatio.Location = new Point(318, 178);
            _chkKeepRatio.Checked = true;
            _chkScale.CheckedChanged += delegate { _numW.Enabled = _numH.Enabled = _chkScale.Checked; };

            Label lbQ = new Label();
            lbQ.Text = "JPG质量:";
            lbQ.Location = new Point(14, 209);
            lbQ.AutoSize = true;
            _numQuality = new NumericUpDown();
            _numQuality.Minimum = 1; _numQuality.Maximum = 100; _numQuality.Value = 95;
            _numQuality.Location = new Point(100, 206); _numQuality.Width = 60;
            _chkOverwrite = new CheckBox();
            _chkOverwrite.Text = "覆盖已存在的输出文件";
            _chkOverwrite.AutoSize = true;
            _chkOverwrite.Location = new Point(200, 206);

            _btnRun = new Button();
            _btnRun.Text = "开始处理";
            _btnRun.Size = new Size(92, 30);
            _btnRun.Location = new Point(14, 238);
            _btnRun.Click += delegate { Run(); };
            _btnCancelRun = new Button();
            _btnCancelRun.Text = "取消";
            _btnCancelRun.Size = new Size(92, 30);
            _btnCancelRun.Location = new Point(112, 238);
            _btnCancelRun.Enabled = false;
            _btnCancelRun.Click += delegate { if (_worker != null) _worker.CancelAsync(); };
            _btnOpenOut = new Button();
            _btnOpenOut.Text = "打开输出目录";
            _btnOpenOut.Size = new Size(120, 30);
            _btnOpenOut.Location = new Point(210, 238);
            _btnOpenOut.Enabled = false;
            _btnOpenOut.Click += delegate
            {
                if (!string.IsNullOrEmpty(_lastOutDir) && Directory.Exists(_lastOutDir))
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + _lastOutDir + "\"");
            };

            _bar = new ProgressBar();
            _bar.Location = new Point(14, 280);
            _bar.Size = new Size(610, 18);

            _lblSummary = new Label();
            _lblSummary.Location = new Point(14, 304);
            _lblSummary.AutoSize = true;
            _lblSummary.Text = "就绪";

            _log = new ListBox();
            _log.Location = new Point(14, 326);
            _log.Size = new Size(610, 196);
            _log.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _log.IntegralHeight = false;

            Controls.Add(lb1); Controls.Add(_txtSrc); Controls.Add(bSrc);
            Controls.Add(_chkSub);
            Controls.Add(lb2); Controls.Add(_txtOut); Controls.Add(bOut);
            Controls.Add(_chkCrop);
            Controls.Add(lbTol); Controls.Add(_numCropTol); Controls.Add(lbPad); Controls.Add(_numCropPad);
            Controls.Add(lbFmt); Controls.Add(_cmbFormat);
            Controls.Add(_chkScale); Controls.Add(lbW); Controls.Add(_numW);
            Controls.Add(lbH); Controls.Add(_numH); Controls.Add(_chkKeepRatio);
            Controls.Add(lbQ); Controls.Add(_numQuality); Controls.Add(_chkOverwrite);
            Controls.Add(_btnRun); Controls.Add(_btnCancelRun); Controls.Add(_btnOpenOut);
            Controls.Add(_bar);
            Controls.Add(_lblSummary);
            Controls.Add(_log);

            LoadSettings();

            _worker = new BackgroundWorker();
            _worker.WorkerReportsProgress = true;
            _worker.WorkerSupportsCancellation = true;
            _worker.DoWork += OnDoWork;
            _worker.ProgressChanged += OnProgress;
            _worker.RunWorkerCompleted += OnCompleted;
        }

        private static void _btnBrowse(TextBox target, out Button button)
        {
            Button b = new Button();
            b.Text = "浏览...";
            b.Size = new Size(54, 25);
            b.Click += delegate
            {
                using (FolderBrowserDialog fb = new FolderBrowserDialog())
                {
                    string cur = target.Text.Trim();
                    if (cur.Length > 0 && Directory.Exists(cur)) fb.SelectedPath = cur;
                    if (fb.ShowDialog() == DialogResult.OK) target.Text = fb.SelectedPath;
                }
            };
            button = b;
        }

        private void LoadSettings()
        {
            _txtSrc.Text = AppSettings.Get("batchSrc", "");
            _txtOut.Text = AppSettings.Get("batchOut", "");
            _chkSub.Checked = AppSettings.GetBool("batchSub", false);
            _chkCrop.Checked = AppSettings.GetBool("batchCrop", true);
            _numCropTol.Value = Clamp(_numCropTol, AppSettings.GetInt("batchCropTol", 0));
            _numCropPad.Value = Clamp(_numCropPad, AppSettings.GetInt("batchCropPad", 0));
            _cmbFormat.SelectedIndex = Clamp(_cmbFormat, AppSettings.GetInt("batchFormat", 0));
            _chkScale.Checked = AppSettings.GetBool("batchScale", false);
            _numW.Value = Clamp(_numW, AppSettings.GetInt("batchW", 512));
            _numH.Value = Clamp(_numH, AppSettings.GetInt("batchH", 512));
            _chkKeepRatio.Checked = AppSettings.GetBool("batchKeepRatio", true);
            _numQuality.Value = Clamp(_numQuality, AppSettings.GetInt("batchQuality", 95));
            _chkOverwrite.Checked = AppSettings.GetBool("batchOverwrite", false);
        }

        private static int Clamp(NumericUpDown n, int v) { return Math.Max((int)n.Minimum, Math.Min((int)n.Maximum, v)); }
        private static int Clamp(ComboBox c, int v) { return Math.Max(0, Math.Min(c.Items.Count - 1, v)); }

        private void SaveSettings()
        {
            AppSettings.Set("batchSrc", _txtSrc.Text);
            AppSettings.Set("batchOut", _txtOut.Text);
            AppSettings.SetBool("batchSub", _chkSub.Checked);
            AppSettings.SetBool("batchCrop", _chkCrop.Checked);
            AppSettings.SetInt("batchCropTol", (int)_numCropTol.Value);
            AppSettings.SetInt("batchCropPad", (int)_numCropPad.Value);
            AppSettings.SetInt("batchFormat", _cmbFormat.SelectedIndex);
            AppSettings.SetBool("batchScale", _chkScale.Checked);
            AppSettings.SetInt("batchW", (int)_numW.Value);
            AppSettings.SetInt("batchH", (int)_numH.Value);
            AppSettings.SetBool("batchKeepRatio", _chkKeepRatio.Checked);
            AppSettings.SetInt("batchQuality", (int)_numQuality.Value);
            AppSettings.SetBool("batchOverwrite", _chkOverwrite.Checked);
        }

        private class BatchOptions
        {
            public string Out;
            public bool Crop, Scale, KeepRatio, Overwrite;
            public int CropTol, CropPad, FormatIdx, W, H, Quality;
            public System.Collections.Generic.List<string> Files;
        }

        private void Run()
        {
            string src = _txtSrc.Text.Trim();
            if (src.Length == 0 || !Directory.Exists(src))
            {
                MessageBox.Show(this, "源目录无效，请重新选择。", "批量处理", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _lastOutDir = _txtOut.Text.Trim();
            if (_lastOutDir.Length == 0) _lastOutDir = Path.Combine(src, "processed");

            System.Collections.Generic.List<string> files;
            try
            {
                files = ImageOps.EnumerateImageFiles(src, "png;jpg;jpeg;bmp;gif;tif;tiff", _chkSub.Checked);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "枚举文件失败: " + ex.Message, "批量处理", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (files.Count == 0)
            {
                MessageBox.Show(this, "目录中未找到图片文件（支持 png/jpg/bmp/gif/tif）。", "批量处理", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SaveSettings();

            BatchOptions o = new BatchOptions();
            o.Out = _lastOutDir;
            o.Crop = _chkCrop.Checked;
            o.CropTol = (int)_numCropTol.Value;
            o.CropPad = (int)_numCropPad.Value;
            o.FormatIdx = _cmbFormat.SelectedIndex;
            o.Scale = _chkScale.Checked;
            o.W = (int)_numW.Value;
            o.H = (int)_numH.Value;
            o.KeepRatio = _chkKeepRatio.Checked;
            o.Quality = (int)_numQuality.Value;
            o.Overwrite = _chkOverwrite.Checked;
            o.Files = files;

            _okCount = _skipCount = _failCount = 0;
            _log.Items.Clear();
            _lblSummary.Text = "处理中...";
            _btnRun.Enabled = false;
            _btnCancelRun.Enabled = true;
            _btnOpenOut.Enabled = false;
            _bar.Value = 0;
            _worker.RunWorkerAsync(o);
        }

        private void OnDoWork(object sender, DoWorkEventArgs e)
        {
            BatchOptions o = (BatchOptions)e.Argument;
            try { Directory.CreateDirectory(o.Out); }
            catch (Exception ex)
            {
                _worker.ReportProgress(0, "[失败] 无法创建输出目录: " + ex.Message);
                e.Result = null;
                return;
            }
            int total = o.Files.Count;
            int i = 0;
            foreach (string f in o.Files)
            {
                if (_worker.CancellationPending) { e.Cancel = true; break; }
                i++;
                string line;
                try { line = ProcessOne(o, f); }
                catch (Exception ex) { _failCount++; line = "[失败] " + Path.GetFileName(f) + " - " + ex.Message; }
                _worker.ReportProgress((int)((long)i * 100 / total), line);
            }
        }

        private string ProcessOne(BatchOptions o, string file)
        {
            Bitmap bmp = ImageOps.LoadStandard(file);
            try
            {
                if (o.Crop)
                {
                    Bitmap cropped;
                    string msg;
                    if (ImageOps.TryAutoCrop(bmp, o.CropTol, o.CropPad, out cropped, out msg))
                    {
                        bmp.Dispose();
                        bmp = cropped;
                    }
                    else
                    {
                        _skipCount++;
                        return "[跳过] " + Path.GetFileName(file) + " - " + msg;
                    }
                }

                if (o.Scale)
                {
                    int nw, nh;
                    if (o.KeepRatio)
                    {
                        double r = Math.Min(o.W / (double)bmp.Width, o.H / (double)bmp.Height);
                        nw = Math.Max(1, (int)Math.Round(bmp.Width * r));
                        nh = Math.Max(1, (int)Math.Round(bmp.Height * r));
                    }
                    else
                    {
                        nw = o.W; nh = o.H;
                    }
                    if (nw != bmp.Width || nh != bmp.Height)
                    {
                        Bitmap scaled = new Bitmap(nw, nh, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                        using (Graphics g = Graphics.FromImage(scaled))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.DrawImage(bmp, new Rectangle(0, 0, nw, nh),
                                new Rectangle(0, 0, bmp.Width, bmp.Height), GraphicsUnit.Pixel);
                        }
                        bmp.Dispose();
                        bmp = scaled;
                    }
                }

                string ext = Path.GetExtension(file).ToLowerInvariant();
                switch (o.FormatIdx)
                {
                    case 1: ext = ".png"; break;
                    case 2: ext = ".jpg"; break;
                    case 3: ext = ".bmp"; break;
                    case 4: ext = ".gif"; break;
                    case 5: ext = ".tif"; break;
                    case 6: ext = ".ico"; break;
                }
                string baseName = Path.GetFileNameWithoutExtension(file);
                string target = Path.Combine(o.Out, baseName + ext);
                bool sameAsSource = string.Equals(Path.GetFullPath(target), Path.GetFullPath(file),
                    StringComparison.OrdinalIgnoreCase);
                if (File.Exists(target) && !o.Overwrite && !sameAsSource)
                {
                    int n = 1;
                    while (File.Exists(target))
                    {
                        target = Path.Combine(o.Out, baseName + " (" + n + ")" + ext);
                        n++;
                    }
                }

                bool flattened;
                ImageOps.SaveBitmap(bmp, target, o.Quality, out flattened);
                _okCount++;
                return "[完成] " + Path.GetFileName(file) + " → " + Path.GetFileName(target) + (flattened ? " (白底)" : "");
            }
            finally
            {
                bmp.Dispose();
            }
        }

        private void OnProgress(object sender, ProgressChangedEventArgs e)
        {
            try
            {
                _bar.Value = Math.Min(100, Math.Max(0, e.ProgressPercentage));
                string line = e.UserState as string;
                if (line != null)
                {
                    _log.Items.Add(line);
                    if (_log.Items.Count > 800) _log.Items.RemoveAt(0);
                    _log.TopIndex = _log.Items.Count - 1;
                }
            }
            catch (Win32Exception) { /* 锁屏/会话配额收缩等极端环境下的窗口操作失败，忽略以保证批次继续 */ }
        }

        private void OnCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            try
            {
                _btnRun.Enabled = true;
                _btnCancelRun.Enabled = false;
                _btnOpenOut.Enabled = !string.IsNullOrEmpty(_lastOutDir) && Directory.Exists(_lastOutDir);
                if (e.Cancelled) _lblSummary.Text = string.Format("已取消：成功 {0}，跳过 {1}，失败 {2}", _okCount, _skipCount, _failCount);
                else _lblSummary.Text = string.Format("完成：成功 {0}，跳过 {1}，失败 {2}", _okCount, _skipCount, _failCount);
            }
            catch (Win32Exception ex)
            {
                // 锁屏等会话环境下窗口句柄创建可能暂时失败：状态写入日志列表，不终止进程
                try { _log.Items.Add("[提示] 完成状态显示失败: " + ex.Message); } catch { }
            }
        }
    }
}
