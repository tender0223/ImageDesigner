using System;
using System.Drawing;
using System.Windows.Forms;

namespace ImageDesigner
{
    /// <summary>
    /// 轻量提示气泡：屏幕右下角弹出（不抢焦点），显示复制成功与内容预览，自动关闭；
    /// 点击任意位置可立即关闭。
    /// </summary>
    internal class ToastForm : Form
    {
        private readonly Timer _closeTimer;

        public ToastForm(string title, string body, int autoCloseMs)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(28, 28, 32);
            Size = new Size(480, 176);
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - 16, wa.Bottom - Height - 16);
            DoubleBuffered = true;

            Label lblTitle = new Label();
            lblTitle.Text = title;
            lblTitle.ForeColor = Color.FromArgb(130, 220, 130);
            lblTitle.Font = new Font("微软雅黑", 9.5f, FontStyle.Bold);
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(14, 10);

            TextBox txtBody = new TextBox();
            txtBody.Multiline = true;
            txtBody.ReadOnly = true;
            txtBody.ScrollBars = ScrollBars.Vertical;
            txtBody.BackColor = Color.FromArgb(40, 40, 46);
            txtBody.ForeColor = Color.FromArgb(220, 220, 225);
            txtBody.Font = new Font("Consolas", 8.5f);
            txtBody.Location = new Point(14, 36);
            txtBody.Size = new Size(452, 126);

            Controls.Add(lblTitle);
            Controls.Add(txtBody);
            Click += delegate { Close(); };
            txtBody.Click += delegate { Close(); };

            _closeTimer = new Timer();
            _closeTimer.Interval = Math.Max(1500, autoCloseMs);
            _closeTimer.Tick += delegate { Close(); };
            _closeTimer.Start();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE：不抢焦点
                return cp;
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            _closeTimer.Dispose();
        }
    }

    /// <summary>Toast 弹出辅助。</summary>
    internal static class Toast
    {
        /// <summary>右下角弹出提示；body 超长自动截断预览。</summary>
        public static void Show(IWin32Window owner, string title, string body, int autoCloseMs)
        {
            if (body != null && body.Length > 500)
                body = body.Substring(0, 500) + "\r\n…（内容过长，仅预览前 500 字符）";
            ToastForm f = new ToastForm(title, body, autoCloseMs);
            f.Show(owner);
        }
    }
}
