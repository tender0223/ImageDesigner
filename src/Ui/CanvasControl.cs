using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ImageDesigner
{
    public enum EditorTool { Wand, RectSelect, Picker, Pencil, Bucket }

    /// <summary>选区边界样式。</summary>
    public enum MaskEdgeMode
    {
        /// <summary>覆盖式蚂蚁线：边缘格黑白交替填充（会覆盖边缘像素的显示）。</summary>
        CellAnts,
        /// <summary>骑缝轮廓线：黑白蚂蚁线画在选中区域的格界上，不覆盖任何像素内容，适合观察边缘。</summary>
        Contour,
        /// <summary>不显示边界。</summary>
        None
    }

    /// <summary>
    /// 中央画布：图像绘制（缩放/棋盘格透明底/像素网格）、五种工具交互、
    /// 矩形选区（蚂蚁线）与魔棒掩码（逐格半透明叠加+边缘线）渲染。
    /// 图像坐标映射：image = floor((canvas 坐标 - Pad) / zoom)。
    ///
    /// 渲染管线说明：放大（zoom ≥ 1）时不用 GDI+ DrawImage 拉伸（老版 GDI+ 最近邻
    /// 缩放存在列复制/半像素错位缺陷，会导致图像、网格、选区、放大镜互相错位），
    /// 而是把可见区域源像素逐格 FillRectangle 精确展开，所有图层统一 PixelOffsetMode.None，
    /// 保证任一缩放档位下所有元素落在同一像素栅格上。
    /// </summary>
    public class CanvasControl : Control
    {
        public const int Pad = 24;
        public const float MinZoom = 1f / 32f;
        public const float MaxZoom = 32f;

        private Bitmap _image;
        private float _zoom = 1f;
        private EditorTool _tool = EditorTool.Wand;

        private bool _drawing;
        private Point _last;
        private bool _rectDragging;
        private Point _rectStart;
        private bool _panning;
        private Point _panMouse;
        private Point _panScroll;
        private bool _hover;
        private Point _hoverImg;
        private int _ants;
        private readonly Timer _antsTimer;

        private bool[] _maskBits;
        private Rectangle _maskBounds = Rectangle.Empty;
        private Rectangle? _rectSel;

        // 选区样式（用户可自定义）
        private Color _maskOverlayColor = Color.FromArgb(255, 0, 220, 220);
        private int _maskOverlayAlpha = 35;   // 0-90，0 表示不叠加
        private MaskEdgeMode _maskEdge = MaskEdgeMode.CellAnts;
        private SolidBrush _overlayBrush;
        private int _overlayKey;
        private readonly SolidBrush _antsDarkBrush = new SolidBrush(Color.Black);
        private readonly SolidBrush _antsLightBrush = new SolidBrush(Color.White);

        private static TextureBrush _checker;
        private static Bitmap _checkerSource;
        private readonly Dictionary<int, SolidBrush> _cellBrushes = new Dictionary<int, SolidBrush>();

        public int PencilSize = 2;
        private Color _drawColor = Color.FromArgb(255, 224, 64, 32);
        public Color DrawColor
        {
            get { return _drawColor; }
            set { _drawColor = value; }
        }
        public int WandTolerance = 12;
        public bool WandContiguous = true;
        public int BucketTolerance = 12;
        public bool ShowCrosshair = true;

        /// <summary>铅笔限制：有选区时只允许在选区内绘制（可关闭）。</summary>
        public bool PencilClipToSelection = true;

        /// <summary>掩码叠加色（魔棒/全选区域的半透明覆盖色）。</summary>
        public Color MaskOverlayColor
        {
            get { return _maskOverlayColor; }
            set { _maskOverlayColor = value; _overlayBrush = null; Invalidate(); }
        }

        /// <summary>掩码叠加不透明度 0-90，0 表示不叠加。</summary>
        public int MaskOverlayAlpha
        {
            get { return _maskOverlayAlpha; }
            set { _maskOverlayAlpha = Math.Max(0, Math.Min(90, value)); _overlayBrush = null; Invalidate(); }
        }

        /// <summary>掩码边界样式：覆盖式蚂蚁线 / 骑缝轮廓线（不覆盖像素）/ 关闭。</summary>
        public MaskEdgeMode MaskEdge
        {
            get { return _maskEdge; }
            set { _maskEdge = value; Invalidate(); }
        }

        public event Action BeforeImageEdit;              // 即将修改像素：主窗体先压撤销快照
        public event Action ImageModified;                // 像素已修改
        public event Action ImageChanged;                 // 整幅图像被替换（打开/撤销/裁剪等）
        public event Action SelectionChanged;
        public event Action ZoomChanged;
        public event Action<int, int, Color, bool> HoverChanged; // x, y, 颜色, 是否在图像内
        public event Action<Point, Color> ColorPicked;    // 取色（含图像坐标）
        public event Action<int, Point> ZoomRequested;    // 滚轮方向, 鼠标屏幕坐标
        public event Action<string> StatusMessage;

        public CanvasControl()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(51, 51, 55);
            Cursor = Cursors.Cross;
            _antsTimer = new Timer();
            _antsTimer.Interval = 120;
            _antsTimer.Tick += delegate
            {
                _ants = (_ants + 1) % 16;
                if (_rectSel.HasValue || _maskBits != null) Invalidate(); // 矩形/掩码蚂蚁线动画
            };
            SyncSize();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _antsTimer.Dispose();
                foreach (SolidBrush b in _cellBrushes.Values) b.Dispose();
                _cellBrushes.Clear();
                if (_overlayBrush != null) _overlayBrush.Dispose();
                _antsDarkBrush.Dispose();
                _antsLightBrush.Dispose();
            }
            base.Dispose(disposing);
        }

        // ---------- 属性 ----------

        /// <summary>替换图像（不销毁旧图，所有权由调用方管理）。</summary>
        public Bitmap Image
        {
            get { return _image; }
            set
            {
                if (ReferenceEquals(_image, value)) return;
                _image = value;
                ClearSelection(false);
                SyncSize();
                Invalidate();
                Action h = ImageChanged;
                if (h != null) h();
            }
        }

        public float Zoom
        {
            get { return _zoom; }
            set
            {
                _zoom = Math.Max(MinZoom, Math.Min(MaxZoom, value));
                SyncSize();
                Invalidate();
                Action h = ZoomChanged;
                if (h != null) h();
            }
        }

        public EditorTool Tool
        {
            get { return _tool; }
            set { _tool = value; Invalidate(); }
        }

        public bool HasSelection { get { return _rectSel.HasValue || _maskBits != null; } }

        // ---------- 尺寸与坐标 ----------

        private void SyncSize()
        {
            int w, h;
            if (_image == null) { w = 460; h = 280; }
            else
            {
                w = (int)Math.Round(_image.Width * _zoom) + Pad * 2;
                h = (int)Math.Round(_image.Height * _zoom) + Pad * 2;
            }
            if (Size != new Size(w, h)) Size = new Size(w, h);
        }

        public RectangleF ImageRectOnControl()
        {
            if (_image == null) return RectangleF.Empty;
            return new RectangleF(Pad, Pad, _image.Width * _zoom, _image.Height * _zoom);
        }

        private Point CanvasToImage(Point p)
        {
            return new Point((int)Math.Floor((p.X - Pad) / _zoom), (int)Math.Floor((p.Y - Pad) / _zoom));
        }

        private bool InImage(Point img)
        {
            return _image != null && img.X >= 0 && img.Y >= 0 && img.X < _image.Width && img.Y < _image.Height;
        }

        // ---------- 选区 ----------

        public void SetMask(SelectionMask mask)
        {
            _maskBits = (mask != null && mask.Bounds.Width > 0) ? mask.Bits : null;
            _maskBounds = mask != null ? mask.Bounds : Rectangle.Empty;
            if (_rectSel.HasValue) { _rectSel = null; }
            if (_maskBits != null || _rectSel.HasValue) _antsTimer.Start(); else _antsTimer.Stop();
            Invalidate();
            Action h = SelectionChanged;
            if (h != null) h();
        }

        public void ClearSelection() { ClearSelection(true); }

        private void ClearSelection(bool raise)
        {
            _maskBits = null;
            _maskBounds = Rectangle.Empty;
            _rectSel = null;
            _antsTimer.Stop();
            Invalidate();
            if (raise)
            {
                Action h = SelectionChanged;
                if (h != null) h();
            }
        }

        private void ClearMaskOnly()
        {
            _maskBits = null;
            _maskBounds = Rectangle.Empty;
        }

        public void SelectAll()
        {
            if (_image == null) return;
            ClearMaskOnly();
            _rectSel = new Rectangle(0, 0, _image.Width, _image.Height);
            _antsTimer.Start();
            Invalidate();
            Action h = SelectionChanged;
            if (h != null) h();
        }

        /// <summary>当前可用于裁剪/删除的选区矩形（矩形选区优先，否则魔棒包围盒）。</summary>
        public Rectangle? GetSelectionRectangle()
        {
            if (_rectSel.HasValue && _rectSel.Value.Width > 0 && _rectSel.Value.Height > 0)
                return _rectSel.Value;
            if (_maskBits != null && _maskBounds.Width > 0) return _maskBounds;
            return null;
        }

        internal bool MaskAt(int x, int y)
        {
            return _maskBits != null && _image != null
                && x >= 0 && y >= 0 && x < _image.Width && y < _image.Height
                && _maskBits[y * _image.Width + x];
        }

        /// <summary>
        /// 反选：矩形/魔棒选区取反（统一转为掩码选区）；无选区时等于全选。
        /// </summary>
        public void InvertSelection()
        {
            if (_image == null) return;
            int w = _image.Width, h = _image.Height;
            bool[] inverted = new bool[w * h];
            if (_rectSel.HasValue)
            {
                Rectangle r = ImageOps.ClampRect(_rectSel.Value, w, h);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        inverted[y * w + x] = !r.Contains(x, y);
            }
            else if (_maskBits != null)
            {
                for (int i = 0; i < w * h; i++) inverted[i] = !_maskBits[i];
            }
            else
            {
                for (int i = 0; i < w * h; i++) inverted[i] = true;
            }

            int minX = w, minY = h, maxX = -1, maxY = -1;
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (inverted[row + x])
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }

            if (maxX < 0)
            {
                ClearSelection();
                Action<string> sm0 = StatusMessage;
                if (sm0 != null) sm0("反选后没有剩余像素，已取消选区");
                return;
            }

            ClearMaskOnly();
            _rectSel = null;
            _antsTimer.Stop();
            _maskBits = inverted;
            _maskBounds = new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
            _antsTimer.Start();
            Invalidate();
            Action<string> sm = StatusMessage;
            if (sm != null) sm("已反选：选中 " + _maskBounds.Width + "x" + _maskBounds.Height + " 区域");
            Action h2 = SelectionChanged;
            if (h2 != null) h2();
        }

        public void DeleteSelectionContent()
        {
            if (_image == null) return;
            if (_rectSel.HasValue)
            {
                Rectangle r = ImageOps.ClampRect(_rectSel.Value, _image.Width, _image.Height);
                if (r.Width <= 0 || r.Height <= 0) return;
                Action be = BeforeImageEdit;
                if (be != null) be();
                ImageOps.ClearRect(_image, r);
                Invalidate();
                Action im = ImageModified;
                if (im != null) im();
            }
            else if (_maskBits != null)
            {
                Action be = BeforeImageEdit;
                if (be != null) be();
                ImageOps.ClearMaskContent(_image, _maskBits);
                Invalidate();
                Action im = ImageModified;
                if (im != null) im();
            }
            else
            {
                Action<string> sm = StatusMessage;
                if (sm != null) sm("当前没有选区");
            }
        }

        public void RaiseZoomRequest(int sign, Point screenPt)
        {
            Action<int, Point> h = ZoomRequested;
            if (h != null) h(sign, screenPt);
        }

        // ---------- 绘制 ----------

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;

            if (_image == null)
            {
                string hint = "将图片拖入窗口，或 Ctrl+O 打开文件、Ctrl+V 粘贴剪贴板图像";
                using (Font f = new Font("微软雅黑", 10f))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(170, 185, 185, 195)))
                {
                    SizeF ts = g.MeasureString(hint, f);
                    g.DrawString(hint, f, b, (Width - ts.Width) / 2f, (Height - ts.Height) / 2f);
                }
                return;
            }

            RectangleF dr = ImageRectOnControl();
            // 所有图层统一 None 偏移：图像格、像素网格、掩码、蚂蚁线共用同一栅格
            g.PixelOffsetMode = PixelOffsetMode.None;
            if (_checker == null) CreateChecker();
            g.FillRectangle(_checker, dr);

            if (_zoom < 1f)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(_image, dr, new RectangleF(0f, 0f, _image.Width, _image.Height), GraphicsUnit.Pixel);
                if (_maskBits != null && _maskBounds.Width > 0)
                {
                    using (Pen bp = new Pen(Color.FromArgb(210, 255, 70, 70)))
                    {
                        bp.DashStyle = DashStyle.Dash;
                        g.DrawRectangle(bp, Pad + _maskBounds.X * _zoom, Pad + _maskBounds.Y * _zoom,
                            _maskBounds.Width * _zoom, _maskBounds.Height * _zoom);
                    }
                }
            }
            else
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                PaintCells(g, e.ClipRectangle);
            }

            using (Pen borderPen = new Pen(Color.FromArgb(110, 0, 0, 0)))
                g.DrawRectangle(borderPen, dr.X, dr.Y, dr.Width, dr.Height);

            if (_zoom >= 8f) DrawPixelGrid(g, dr);

            if (_rectSel.HasValue)
            {
                Rectangle r = _rectSel.Value;
                using (Pen ap = new Pen(Color.Red, 1f))
                {
                    ap.DashStyle = DashStyle.Dash;
                    ap.DashOffset = _ants;
                    g.DrawRectangle(ap, Pad + r.X * _zoom, Pad + r.Y * _zoom, r.Width * _zoom, r.Height * _zoom);
                }
            }

            if (_hover && ShowCrosshair && !_drawing
                && (_tool == EditorTool.Picker || _tool == EditorTool.Wand || _tool == EditorTool.Bucket))
            {
                float cx = Pad + (_hoverImg.X + 0.5f) * _zoom;
                float cy = Pad + (_hoverImg.Y + 0.5f) * _zoom;
                using (Pen cp = new Pen(Color.FromArgb(130, 255, 255, 255)))
                {
                    g.DrawLine(cp, cx, dr.Top, cx, dr.Bottom);
                    g.DrawLine(cp, dr.Left, cy, dr.Right, cy);
                }
                if (_zoom >= 6f)
                {
                    using (Pen cp2 = new Pen(Color.FromArgb(220, 255, 255, 255)))
                        g.DrawRectangle(cp2, Pad + _hoverImg.X * _zoom, Pad + _hoverImg.Y * _zoom, _zoom, _zoom);
                }
            }
        }

        /// <summary>
        /// 逐像素绘制放大图：只处理可见裁剪区内的源像素，每格用整数边界矩形填充，
        /// 魔棒掩码（边缘亮红/内部淡红）在同一循环内叠加，保证与图像格完全对齐。
        /// </summary>
        private void PaintCells(Graphics g, Rectangle clip)
        {
            int iw = _image.Width, ih = _image.Height;
            float z = _zoom;
            int x0 = (int)Math.Floor((clip.Left - Pad) / z);
            int x1 = (int)Math.Ceiling((clip.Right - Pad) / z) - 1;
            int y0 = (int)Math.Floor((clip.Top - Pad) / z);
            int y1 = (int)Math.Ceiling((clip.Bottom - Pad) / z) - 1;
            if (x0 < 0) x0 = 0;
            if (y0 < 0) y0 = 0;
            if (x1 > iw - 1) x1 = iw - 1;
            if (y1 > ih - 1) y1 = ih - 1;
            if (x1 < x0 || y1 < y0) return;

            byte[] reg = ImageOps.ReadRegion(_image, new Rectangle(x0, y0, x1 - x0 + 1, y1 - y0 + 1));
            int rw = x1 - x0 + 1;
            int rh = y1 - y0 + 1;
            float ox = Pad + x0 * z, oy = Pad + y0 * z;
            bool hasMask = _maskBits != null && _maskBounds.Width > 0;

            for (int ry = 0; ry < rh; ry++)
            {
                int py = y0 + ry;
                int cy0 = (int)Math.Floor(oy + ry * z);
                int cy1 = (int)Math.Floor(oy + (ry + 1) * z);
                int chh = cy1 - cy0;
                if (chh <= 0) continue;
                int rowBase = py * iw;
                for (int rx = 0; rx < rw; rx++)
                {
                    int px = x0 + rx;
                    int cx0 = (int)Math.Floor(ox + rx * z);
                    int cx1 = (int)Math.Floor(ox + (rx + 1) * z);
                    int cww = cx1 - cx0;
                    if (cww <= 0) continue;
                    int bi = (ry * rw + rx) * 4;
                    int a = reg[bi + 3];
                    if (a > 0)
                    {
                        int argb = (a << 24) | (reg[bi + 2] << 16) | (reg[bi + 1] << 8) | reg[bi];
                        g.FillRectangle(GetBrush(argb), cx0, cy0, cww, chh);
                    }
                    if (hasMask && px >= _maskBounds.X && px < _maskBounds.Right
                        && py >= _maskBounds.Y && py < _maskBounds.Bottom
                        && _maskBits[rowBase + px])
                    {
                        bool edge = px == 0 || py == 0 || px == iw - 1 || py == ih - 1
                            || !_maskBits[rowBase + px - 1] || !_maskBits[rowBase + px + 1]
                            || !_maskBits[(py - 1) * iw + px] || !_maskBits[(py + 1) * iw + px];
                        // 内部：可自定义颜色/透明度的叠加层，让选中范围一目了然
                        if (_maskOverlayAlpha > 0)
                        {
                            g.FillRectangle(GetOverlayBrush(), cx0, cy0, cww, chh);
                        }
                        // 边界样式：覆盖式蚂蚁线 / 骑缝轮廓线（不覆盖像素）/ 关闭
                        if (edge)
                        {
                            switch (_maskEdge)
                            {
                                case MaskEdgeMode.CellAnts:
                                    {
                                        int ph = (px + py + _ants) & 3;
                                        g.FillRectangle(ph < 2 ? _antsDarkBrush : _antsLightBrush, cx0, cy0, cww, chh);
                                    }
                                    break;
                                case MaskEdgeMode.Contour:
                                    {
                                        // 轮廓线画在选中区域与相邻区域的格界上（2 设备像素骑缝），
                                        // 只勾勒整体外形，不覆盖选中像素本身
                                        bool openL = px == 0 || !_maskBits[rowBase + px - 1];
                                        bool openR = px == iw - 1 || !_maskBits[rowBase + px + 1];
                                        bool openT = py == 0 || !_maskBits[(py - 1) * iw + px];
                                        bool openB = py == ih - 1 || !_maskBits[(py + 1) * iw + px];
                                        SolidBrush hz = ((px + _ants) & 3) < 2 ? _antsDarkBrush : _antsLightBrush;
                                        SolidBrush vt = ((py + _ants) & 3) < 2 ? _antsDarkBrush : _antsLightBrush;
                                        if (openT) g.FillRectangle(hz, cx0, cy0 - 1, cww, 2);
                                        if (openB) g.FillRectangle(hz, cx0, cy0 + chh - 1, cww, 2);
                                        if (openL) g.FillRectangle(vt, cx0 - 1, cy0, 2, chh);
                                        if (openR) g.FillRectangle(vt, cx0 + cww - 1, cy0, 2, chh);
                                    }
                                    break;
                            }
                        }
                    }
                }
            }
        }

        private SolidBrush GetBrush(int argb)
        {
            SolidBrush b;
            if (_cellBrushes.TryGetValue(argb, out b)) return b;
            if (_cellBrushes.Count >= 8192)
            {
                foreach (SolidBrush old in _cellBrushes.Values) old.Dispose();
                _cellBrushes.Clear();
            }
            b = new SolidBrush(Color.FromArgb(argb));
            _cellBrushes[argb] = b;
            return b;
        }

        /// <summary>选区叠加笔刷：随颜色/透明度设置变化重建。</summary>
        private SolidBrush GetOverlayBrush()
        {
            int key = (_maskOverlayColor.ToArgb() & 0xFFFFFF) | (_maskOverlayAlpha << 24);
            if (_overlayBrush == null || _overlayKey != key)
            {
                if (_overlayBrush != null) _overlayBrush.Dispose();
                _overlayBrush = new SolidBrush(Color.FromArgb(_maskOverlayAlpha, _maskOverlayColor));
                _overlayKey = key;
            }
            return _overlayBrush;
        }

        /// <summary>带指定不透明度的叠加笔刷（关闭蚂蚁线时的纯色边界）。</summary>
        private SolidBrush GetOverlayBrush(int alpha)
        {
            int key = (_maskOverlayColor.ToArgb() & 0xFFFFFF) | (alpha << 24) | unchecked((int)0x80000000);
            if (_overlayBrush == null || _overlayKey != key)
            {
                if (_overlayBrush != null) _overlayBrush.Dispose();
                _overlayBrush = new SolidBrush(Color.FromArgb(alpha, _maskOverlayColor));
                _overlayKey = key;
            }
            return _overlayBrush;
        }

        private void DrawPixelGrid(Graphics g, RectangleF dr)
        {
            Rectangle visible = Rectangle.Round(g.ClipBounds);
            int x0 = Math.Max(0, (int)Math.Floor((visible.Left - Pad) / _zoom));
            int x1 = Math.Min(_image.Width, (int)Math.Ceiling((visible.Right - Pad) / _zoom));
            int y0 = Math.Max(0, (int)Math.Floor((visible.Top - Pad) / _zoom));
            int y1 = Math.Min(_image.Height, (int)Math.Ceiling((visible.Bottom - Pad) / _zoom));
            using (Pen gp = new Pen(Color.FromArgb(45, 0, 0, 0)))
            {
                for (int x = x0; x <= x1; x++)
                {
                    float px = Pad + x * _zoom;
                    g.DrawLine(gp, px, dr.Top, px, dr.Bottom);
                }
                for (int y = y0; y <= y1; y++)
                {
                    float py = Pad + y * _zoom;
                    g.DrawLine(gp, dr.Left, py, dr.Right, py);
                }
            }
        }

        private static void CreateChecker()
        {
            _checkerSource = new Bitmap(16, 16, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (Graphics g = Graphics.FromImage(_checkerSource))
            {
                g.Clear(Color.FromArgb(255, 255, 255));
                using (SolidBrush br = new SolidBrush(Color.FromArgb(255, 203, 203, 203)))
                {
                    g.FillRectangle(br, 0, 0, 8, 8);
                    g.FillRectangle(br, 8, 8, 8, 8);
                }
            }
            _checker = new TextureBrush(_checkerSource);
        }

        /// <summary>供自测使用：把当前图像与掩码按真实渲染路径绘制到任意 Graphics。</summary>
        internal void RenderCellsForTest(Graphics g, Rectangle clip)
        {
            if (_image == null) return;
            if (_checker == null) CreateChecker();
            g.PixelOffsetMode = PixelOffsetMode.None;
            g.FillRectangle(_checker, ImageRectOnControl());
            PaintCells(g, clip);
        }

        // ---------- 鼠标交互 ----------

        internal void InjectMouseDown(MouseButtons button, Point p) { OnMouseDown(new MouseEventArgs(button, 0, p.X, p.Y, 0)); }
        internal void InjectMouseMove(MouseButtons button, Point p) { OnMouseMove(new MouseEventArgs(button, 0, p.X, p.Y, 0)); }
        internal void InjectMouseUp(MouseButtons button, Point p) { OnMouseUp(new MouseEventArgs(button, 0, p.X, p.Y, 0)); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button == MouseButtons.Middle)
            {
                _panning = true;
                _panMouse = Control.MousePosition;
                Panel sp = Parent as Panel;
                if (sp != null)
                {
                    Point sp2 = sp.AutoScrollPosition; // getter 返回负值
                    _panScroll = new Point(-sp2.X, -sp2.Y);
                }
                Cursor = Cursors.SizeAll;
                return;
            }

            if (_image == null) return;
            Point img = CanvasToImage(e.Location);

            if (e.Button == MouseButtons.Right)
            {
                // 右键随时取色（找图场景高频操作）
                if (InImage(img))
                {
                    Action<Point, Color> h = ColorPicked;
                    if (h != null) h(img, _image.GetPixel(img.X, img.Y));
                }
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if (!InImage(img)) return;

            switch (_tool)
            {
                case EditorTool.Picker:
                    {
                        Action<Point, Color> h = ColorPicked;
                        if (h != null) h(img, _image.GetPixel(img.X, img.Y));
                    }
                    break;
                case EditorTool.Pencil:
                    {
                        // 铅笔限制：有选区时点击选区外 → 提示并不落笔
                        if (PencilClipToSelection && HasSelection && !PencilAllowed(img.X, img.Y))
                        {
                            Action<string> smOut = StatusMessage;
                            if (smOut != null) smOut("铅笔已限制在选区内：请在选区内绘制，或按 Esc 取消选区");
                            break;
                        }
                        Action be = BeforeImageEdit;
                        if (be != null) be();
                        _drawing = true;
                        _last = img;
                        StrokeSegment(img, img);
                        InvalidateStroke(img, img); // 落笔立即显示
                    }
                    break;
                case EditorTool.Bucket:
                    {
                        // 先判空转：种子色与填充色完全一致时填充无可见变化，不压撤销快照
                        Color seed = _image.GetPixel(img.X, img.Y);
                        if (seed.A == DrawColor.A && seed.R == DrawColor.R
                            && seed.G == DrawColor.G && seed.B == DrawColor.B)
                        {
                            Action<string> sm0 = StatusMessage;
                            if (sm0 != null) sm0("填充色与点击处颜色相同，未修改");
                            break;
                        }
                        Action be = BeforeImageEdit;   // 必须先压快照再修改，保证油漆桶可撤销
                        if (be != null) be();
                        ImageOps.FloodFill(_image, img.X, img.Y, DrawColor, BucketTolerance);
                        Invalidate();
                        Action im = ImageModified;
                        if (im != null) im();
                    }
                    break;
                case EditorTool.Wand:
                    {
                        SelectionMask m = ImageOps.FloodSelect(_image, img.X, img.Y, WandTolerance, WandContiguous);
                        if (m.Bounds.Width <= 0)
                        {
                            Action<string> sm = StatusMessage;
                            if (sm != null) sm("魔棒未选中任何像素（可尝试调大容差）");
                        }
                        else
                        {
                            SetMask(m);
                            int cnt = 0;
                            for (int i = 0; i < m.Bits.Length; i++)
                            {
                                if (m.Bits[i]) cnt++;
                            }
                            Action<string> sm2 = StatusMessage;
                            if (sm2 != null)
                                sm2(string.Format("魔棒已选中 {0} 个像素（范围 {1}x{2}，{3}）",
                                    cnt, m.Bounds.Width, m.Bounds.Height,
                                    WandContiguous ? "相邻区域" : "全图相似色，不限相邻"));
                        }
                    }
                    break;
                case EditorTool.RectSelect:
                    {
                        _rectDragging = true;
                        _rectStart = img;
                        _rectSel = null;
                        ClearMaskOnly();
                    }
                    break;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_panning)
            {
                Panel sp = Parent as Panel;
                if (sp != null)
                {
                    Point mp = Control.MousePosition;
                    int nx = _panScroll.X - (mp.X - _panMouse.X);
                    int ny = _panScroll.Y - (mp.Y - _panMouse.Y);
                    sp.AutoScrollPosition = new Point(Math.Max(0, nx), Math.Max(0, ny));
                }
                return;
            }
            if (_image == null)
            {
                if (_hover) { _hover = false; RaiseHover(false); }
                return;
            }
            Point img = CanvasToImage(e.Location);
            bool on = InImage(img);
            _hover = on;
            _hoverImg = img;
            RaiseHover(on);

            if (_drawing && on)
            {
                StrokeSegment(_last, img);
                InvalidateStroke(_last, img); // 笔画即时显示（修复：之前漏掉重绘，要切工具才刷新）
                _last = img;
            }
            if (_rectDragging)
            {
                int rx = Math.Min(_rectStart.X, img.X);
                int ry = Math.Min(_rectStart.Y, img.Y);
                int rw = Math.Abs(img.X - _rectStart.X) + 1;
                int rh = Math.Abs(img.Y - _rectStart.Y) + 1;
                _rectSel = ImageOps.ClampRect(new Rectangle(rx, ry, rw, rh), _image.Width, _image.Height);
                _antsTimer.Start();
                Invalidate();
                Action h = SelectionChanged;
                if (h != null) h();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Middle)
            {
                _panning = false;
                Cursor = Cursors.Cross;
                return;
            }
            if (e.Button == MouseButtons.Left)
            {
                if (_drawing)
                {
                    _drawing = false;
                    Invalidate(); // 收笔时全量重绘一次，确保边界状态干净
                    Action im = ImageModified;
                    if (im != null) im();
                }
                if (_rectDragging)
                {
                    _rectDragging = false;
                    if (_rectSel.HasValue && _rectSel.Value.Width < 2 && _rectSel.Value.Height < 2)
                        _rectSel = null;
                    if (_rectSel.HasValue) _antsTimer.Start(); else _antsTimer.Stop();
                    Invalidate();
                    Action h = SelectionChanged;
                    if (h != null) h();
                }
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_panning && _hover) { _hover = false; RaiseHover(false); Invalidate(); }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_image == null) return;
            RaiseZoomRequest(Math.Sign(e.Delta), PointToScreen(e.Location));
        }

        private void RaiseHover(bool on)
        {
            Action<int, int, Color, bool> h = HoverChanged;
            if (h == null) return;
            if (on && _image != null)
                h(_hoverImg.X, _hoverImg.Y, _image.GetPixel(_hoverImg.X, _hoverImg.Y), true);
            else
                h(-1, -1, Color.Empty, false);
        }

        /// <summary>
        /// 像素是否允许铅笔落笔：开启“铅笔限制在选区内”且存在选区时，仅选区内可绘制。
        /// </summary>
        private bool PencilAllowed(int x, int y)
        {
            if (!PencilClipToSelection) return true;
            if (_rectSel.HasValue) return _rectSel.Value.Contains(x, y);
            if (_maskBits != null)
                return x >= 0 && y >= 0 && x < _image.Width && y < _image.Height
                    && _maskBits[y * _image.Width + x];
            return true;
        }

        /// <summary>
        /// 按选区精确裁剪的方形笔刷：逐像素判断，超出选区的部分不着色（用户要求）。
        /// 关闭限制时整块绘制；按行做游程合并减少 GDI 调用。
        /// </summary>
        private void PaintClippedSquare(Graphics g, SolidBrush br, int cx, int cy, int size)
        {
            if (!PencilClipToSelection)
            {
                int half = size / 2;
                g.FillRectangle(br, cx - half, cy - half, size, size);
                return;
            }
            int sx = cx - size / 2, sy = cy - size / 2;
            for (int row = 0; row < size; row++)
            {
                int py = sy + row;
                int runStart = -1;
                for (int col = 0; col <= size; col++)
                {
                    bool ok = col < size && PencilAllowed(sx + col, py);
                    if (ok && runStart < 0) runStart = col;
                    else if (!ok && runStart >= 0)
                    {
                        g.FillRectangle(br, sx + runStart, py, col - runStart, 1);
                        runStart = -1;
                    }
                }
            }
        }

        /// <summary>铅笔段落的局部失效区：只重绘笔画经过的画布区域，保证大图上的绘制流畅。</summary>
        private void InvalidateStroke(Point a, Point b)
        {
            int size = Math.Max(1, PencilSize);
            int minX = Math.Min(a.X, b.X) - size;
            int minY = Math.Min(a.Y, b.Y) - size;
            int maxX = Math.Max(a.X, b.X) + size + 1;
            int maxY = Math.Max(a.Y, b.Y) + size + 1;
            Rectangle r = ImageOps.ClampRect(
                new Rectangle(Pad + (int)Math.Floor(minX * _zoom), Pad + (int)Math.Floor(minY * _zoom),
                    (int)Math.Ceiling((maxX - minX) * _zoom) + 2, (int)Math.Ceiling((maxY - minY) * _zoom) + 2),
                Width, Height);
            if (r.Width > 0 && r.Height > 0) Invalidate(r);
        }

        /// <summary>铅笔：Bresenham 直线 + 方形笔刷，逐像素落点并按选区精确裁剪。</summary>
        private void StrokeSegment(Point a, Point b)
        {
            int size = Math.Max(1, PencilSize);
            using (Graphics g = Graphics.FromImage(_image))
            using (SolidBrush br = new SolidBrush(DrawColor))
            {
                int x0 = a.X, y0 = a.Y, x1 = b.X, y1 = b.Y;
                int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
                int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
                int err = dx + dy;
                while (true)
                {
                    PaintClippedSquare(g, br, x0, y0, size);
                    if (x0 == x1 && y0 == y1) break;
                    int e2 = 2 * err;
                    if (e2 >= dy) { err += dy; x0 += sx; }
                    if (e2 <= dx) { err += dx; y0 += sy; }
                }
            }
        }
    }
}
