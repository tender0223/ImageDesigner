using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ImageDesigner
{
    /// <summary>
    /// 放大镜面板：实时显示鼠标所在像素周围 13x13 区域（每像素 12 倍），红框标记中心像素。
    /// 数据经 LockBits 一次性读取后逐格 FillRectangle 绘制（不用 DrawImage 缩放），
    /// 与画布共用同一"逐格精确渲染"方案，保证格子均匀、与画布/掩码同一像素栅格。
    /// </summary>
    public class MagnifierControl : Control
    {
        public const int Radius = 6;  // 半径 → 13x13 像素
        public const int Cell = 12;   // 每像素绘制 12x12

        private Bitmap _source;
        private Point _focus;
        private bool _valid;
        private Color _center;
        private readonly Dictionary<int, SolidBrush> _brushes = new Dictionary<int, SolidBrush>();

        public Bitmap Source
        {
            get { return _source; }
            set { _source = value; Invalidate(); }
        }

        public MagnifierControl()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Size = new Size((Radius * 2 + 1) * Cell, (Radius * 2 + 1) * Cell);
            BackColor = Color.FromArgb(34, 34, 38);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (SolidBrush b in _brushes.Values) b.Dispose();
                _brushes.Clear();
            }
            base.Dispose(disposing);
        }

        public void SetFocus(int x, int y, bool valid, Color center)
        {
            _focus = new Point(x, y);
            _valid = valid && _source != null;
            _center = center;
            Invalidate();
        }

        private SolidBrush GetBrush(Color c)
        {
            int key = c.ToArgb();
            SolidBrush b;
            if (_brushes.TryGetValue(key, out b)) return b;
            if (_brushes.Count >= 4096)
            {
                foreach (SolidBrush old in _brushes.Values) old.Dispose();
                _brushes.Clear();
            }
            b = new SolidBrush(c);
            _brushes[key] = b;
            return b;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.Clear(BackColor);

            if (!_valid || _source == null)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(160, 150, 150, 158)))
                    g.DrawString("移动到画布上查看", Font, b, 10, Height / 2f - 8f);
                return;
            }

            g.PixelOffsetMode = PixelOffsetMode.None;
            int total = Radius * 2 + 1;
            int ox = _focus.X - Radius, oy = _focus.Y - Radius;
            Rectangle rr = ImageOps.ClampRect(new Rectangle(ox, oy, total, total), _source.Width, _source.Height);
            byte[] buf = (rr.Width > 0 && rr.Height > 0) ? ImageOps.ReadRegion(_source, rr) : new byte[0];

            for (int ry = 0; ry < total; ry++)
            {
                for (int rx = 0; rx < total; rx++)
                {
                    int sx = ox + rx, sy = oy + ry;
                    Color c;
                    if (sx < 0 || sy < 0 || sx >= _source.Width || sy >= _source.Height)
                    {
                        c = Color.FromArgb(255, 20, 20, 24); // 图外
                    }
                    else
                    {
                        int bi = ((sy - rr.Y) * rr.Width + (sx - rr.X)) * 4;
                        int a = buf[bi + 3];
                        if (a == 255)
                        {
                            c = Color.FromArgb(255, buf[bi + 2], buf[bi + 1], buf[bi]);
                        }
                        else if (a == 0)
                        {
                            c = Color.FromArgb(255, 58, 58, 64); // 全透明 → 深色格
                        }
                        else
                        {
                            // 半透明像素按 alpha 与深色底合成，所见即画布上的实际观感
                            c = Color.FromArgb(255,
                                (buf[bi + 2] * a + 58 * (255 - a)) / 255,
                                (buf[bi + 1] * a + 58 * (255 - a)) / 255,
                                (buf[bi] * a + 64 * (255 - a)) / 255);
                        }
                    }
                    g.FillRectangle(GetBrush(c), rx * Cell, ry * Cell, Cell, Cell);
                }
            }

            using (Pen gp = new Pen(Color.FromArgb(55, 0, 0, 0)))
            {
                for (int i = 0; i <= total; i++)
                {
                    g.DrawLine(gp, i * Cell, 0, i * Cell, Height);
                    g.DrawLine(gp, 0, i * Cell, Width, i * Cell);
                }
            }
            using (Pen cp = new Pen(Color.Red, 2f))
                g.DrawRectangle(cp, Radius * Cell, Radius * Cell, Cell - 1, Cell - 1);

            if (_center.A < 255)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(220, 255, 255, 255)))
                    g.DrawString("半透明 A=" + _center.A, Font, b, 4, 2);
            }
        }
    }
}
