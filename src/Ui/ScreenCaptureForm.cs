using System;
using System.Drawing;
using System.Windows.Forms;

namespace ImageDesigner
{
    /// <summary>
    /// 屏幕截图选择覆盖层：全屏显示截图时刻的冻结画面（暗化遮罩），
    /// 用户拖拽框选区域，Esc 取消；确认后返回屏幕坐标系中的选择矩形。
    /// </summary>
    internal class ScreenCaptureForm : Form
    {
        private readonly Bitmap _screen;
        private Point _start;
        private Point _cur;
        private bool _dragging;
        private bool _hasRect;

        /// <summary>选中的矩形（屏幕坐标）。</summary>
        public Rectangle SelectedRectScreen;

        public ScreenCaptureForm(Bitmap screen, Point screenOrigin)
        {
            _screen = screen;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(screenOrigin, screen.Size);
            TopMost = true;
            ShowInTaskbar = false;
            Cursor = Cursors.Cross;
            KeyPreview = true;
            DoubleBuffered = true;
            Font = new Font("微软雅黑", 9.5f);
        }

        private Rectangle CurrentSel()
        {
            int x = Math.Min(_start.X, _cur.X);
            int y = Math.Min(_start.Y, _cur.Y);
            int w = Math.Abs(_cur.X - _start.X);
            int h = Math.Abs(_cur.Y - _start.Y);
            return new Rectangle(x, y, w, h);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true;
                _hasRect = false;
                _start = e.Location;
                _cur = e.Location;
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                _cur = e.Location;
                _hasRect = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && _dragging)
            {
                _dragging = false;
                _cur = e.Location;
                _hasRect = true;
                Rectangle sel = CurrentSel();
                if (sel.Width >= 1 && sel.Height >= 1)
                {
                    SelectedRectScreen = new Rectangle(PointToScreen(sel.Location), sel.Size);
                    DialogResult = DialogResult.OK;
                    Close();
                }
                Invalidate();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.DrawImage(_screen, 0, 0, _screen.Width, _screen.Height);

            Rectangle sel = (_dragging || _hasRect) ? CurrentSel() : Rectangle.Empty;
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
            {
                if (sel.Width > 0 && sel.Height > 0)
                {
                    g.FillRectangle(dim, 0, 0, Width, sel.Y);
                    g.FillRectangle(dim, 0, sel.Bottom, Width, Height - sel.Bottom);
                    g.FillRectangle(dim, 0, sel.Y, sel.X, sel.Height);
                    g.FillRectangle(dim, sel.Right, sel.Y, Width - sel.Right, sel.Height);
                }
                else
                {
                    g.FillRectangle(dim, ClientRectangle);
                }
            }

            if (sel.Width > 0 && sel.Height > 0)
            {
                using (Pen p = new Pen(Color.FromArgb(255, 255, 210, 60)))
                    g.DrawRectangle(p, sel.X, sel.Y, sel.Width, sel.Height);
                using (SolidBrush tb = new SolidBrush(Color.FromArgb(255, 255, 210, 60)))
                    g.DrawString(sel.Width + " × " + sel.Height, Font, tb, sel.X + 2, Math.Max(2, sel.Y - 22));
            }

            using (SolidBrush hint = new SolidBrush(Color.FromArgb(190, 255, 255, 255)))
                g.DrawString("拖拽选择截图区域，Esc 取消", Font, hint, 12, 12);
        }
    }
}
