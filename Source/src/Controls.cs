using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace FFmpegForge
{
    public static class Theme
    {
        // Colours of the 5.0 interface: graphite and orange. The names of the older versions are kept (Cyan = the accent).
        public static readonly Color Bg = Color.FromArgb(14, 15, 17);             // window
        public static readonly Color Panel = Color.FromArgb(20, 21, 25);          // panels
        public static readonly Color Card = Color.FromArgb(27, 28, 32);           // inputs / wells
        public static readonly Color CardHover = Color.FromArgb(42, 44, 49);
        public static readonly Color Border = Color.FromArgb(46, 48, 53);
        public static readonly Color Text = Color.FromArgb(232, 234, 237);
        public static readonly Color Muted = Color.FromArgb(156, 160, 167);
        public static readonly Color Cyan = Color.FromArgb(245, 163, 48);         // accent
        public static readonly Color CyanDeep = Color.FromArgb(240, 152, 40);
        public static readonly Color Indigo = Color.FromArgb(248, 172, 62);
        public static readonly Color AccentMuted = Color.FromArgb(59, 50, 39);    // tint behind what is on
        public static readonly Color Gold = Cyan;
        public static readonly Color GoldDeep = CyanDeep;
        public static readonly Color Blue = Indigo;
        public static readonly Color BlueDeep = Color.FromArgb(196, 116, 22);
        public static readonly Color Accent1 = Color.FromArgb(240, 206, 88);      // warnings, "not installed" hints
        public static readonly Color Accent2 = Indigo;
        public static readonly Color Ink = Color.FromArgb(16, 14, 11);            // text on the accent
        public static readonly Color Success = Color.FromArgb(72, 190, 104);
        public static readonly Color Error = Color.FromArgb(240, 92, 92);
        public static readonly Color Selection = Color.FromArgb(67, 57, 44);
        public static readonly Color Side = Color.FromArgb(18, 20, 22);           // title bar, bottom bars

        public static float Scale = 1f;
        public static int S(int px) { return (int)Math.Round(px * Scale); }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            if (d > r.Height) d = r.Height;
            if (d > r.Width) d = r.Width;
            if (d < 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static RectangleF Safe(RectangleF r) { if (r.Width < 1) r.Width = 1; if (r.Height < 1) r.Height = 1; return r; }

        /// Primary actions: cyan → indigo.
        public static LinearGradientBrush AccentBrush(RectangleF r)
        {
            return new LinearGradientBrush(Safe(r), CyanDeep, Indigo, LinearGradientMode.Horizontal);
        }

        /// Highlights: gold.
        public static LinearGradientBrush GoldBrush(RectangleF r)
        {
            return new LinearGradientBrush(Safe(r), Indigo, CyanDeep, LinearGradientMode.ForwardDiagonal);
        }

        /// Progress: blue to gold.
        public static LinearGradientBrush ProgressBrush(RectangleF r)
        {
            var b = new LinearGradientBrush(Safe(r), CyanDeep, Indigo, LinearGradientMode.Horizontal);
            var cb = new ColorBlend(3);
            cb.Colors = new[] { BlueDeep, CyanDeep, Indigo };
            cb.Positions = new[] { 0f, 0.55f, 1f };
            b.InterpolationColors = cb;
            return b;
        }
    }

    /// Rounded card (settings section): rounded corners by region, gold title drawn by the section's label.
    public class CardTable : TableLayoutPanel
    {
        public CardTable()
        {
            DoubleBuffered = true;
            BackColor = Theme.Panel;
        }
        public bool Border = true;
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Border && Width > 2 && Height > 2)
                using (var p = Theme.Round(new RectangleF(0, 0, Width, Height), Theme.S(5))) Region = new Region(p);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!Border || Width < 4 || Height < 4) return;
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Theme.S(8)))
            using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
        }
    }

    /// Rounded flat button with a gradient "Primary" variant and a "Toggled" state.
    public class FlatBtn : Control
    {
        bool hover, down;
        public bool Primary;
        public bool Gold;
        public bool Glass;           // translucent button over artwork (header)
        public bool Glow;            // CONVERT: blue → gold gradient with a light rim
        public string Icon;          // vector icon drawn before the text (Icons.Draw name)
        public Color? IconColor;
        bool toggled;
        public bool Toggled { get { return toggled; } set { toggled = value; Invalidate(); } }

        public FlatBtn(string text)
        {
            Text = text;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI Semibold", 9.5f);
            ForeColor = Theme.Text;
            BackColor = Color.Transparent;
            Height = Theme.S(34);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color fc;
            using (var path = Theme.Round(r, Theme.S(4)))
            {
                if (Glow && Enabled)
                {
                    using (var b = new LinearGradientBrush(r, Theme.CyanDeep, Theme.Indigo, LinearGradientMode.Horizontal))
                    {
                        var cb = new ColorBlend(3);
                        cb.Colors = new[] { Theme.CyanDeep, Theme.Cyan, Theme.Indigo };
                        cb.Positions = new[] { 0f, 0.5f, 1f };
                        b.InterpolationColors = cb;
                        g.FillPath(b, path);
                    }
                    if (hover) using (var w = new SolidBrush(Color.FromArgb(down ? 36 : 22, 255, 255, 255))) g.FillPath(w, path);
                    using (var pen = new Pen(Color.FromArgb(90, 255, 255, 255), 1f)) g.DrawPath(pen, path);
                    fc = Theme.Ink;
                }
                else if (Glass && Enabled)
                {
                    using (var b = new SolidBrush(hover ? Theme.CardHover : Theme.Card)) g.FillPath(b, path);
                    using (var pen = new Pen(hover ? Color.FromArgb(160, Theme.Cyan) : Theme.Border, 1f)) g.DrawPath(pen, path);
                    fc = ForeColor;
                }
                else if (!Enabled)
                {
                    using (var b = new SolidBrush(Color.FromArgb(26, 27, 31))) g.FillPath(b, path);
                    fc = Color.FromArgb(92, 96, 106);
                }
                else if (Gold)
                {
                    using (var b = Theme.GoldBrush(r)) g.FillPath(b, path);
                    if (hover) using (var w = new SolidBrush(Color.FromArgb(down ? 40 : 28, 255, 255, 255))) g.FillPath(w, path);
                    fc = Theme.Ink;
                }
                else if (Primary)
                {
                    using (var b = Theme.AccentBrush(r)) g.FillPath(b, path);
                    // soft top light
                    if (hover) using (var w = new SolidBrush(Color.FromArgb(down ? 36 : 22, 255, 255, 255))) g.FillPath(w, path);
                    fc = Theme.Ink;
                }
                else if (toggled)
                {
                    using (var b = new SolidBrush(Theme.AccentMuted)) g.FillPath(b, path);
                    using (var pen = new Pen(Theme.Cyan, Theme.S(1) * 1.2f)) g.DrawPath(pen, path);
                    fc = Theme.Text;
                }
                else
                {
                    using (var b = new SolidBrush(down ? Theme.Border : hover ? Theme.CardHover : Theme.Card)) g.FillPath(b, path);
                    using (var pen = new Pen(hover ? Color.FromArgb(78, 81, 90) : Theme.Border)) g.DrawPath(pen, path);
                    fc = ForeColor;
                }
            }
            if (string.IsNullOrEmpty(Icon))
            {
                TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), fc,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                return;
            }
            float isz = Math.Min(Height * 0.5f, Theme.S(20));
            if (Font.Size > 10.5f) isz = Math.Min(Height * 0.48f, Theme.S(24));
            int gap = Theme.S(10);
            var ts = string.IsNullOrEmpty(Text) ? Size.Empty : TextRenderer.MeasureText(g, Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            float total = isz + (ts.Width > 0 ? gap + ts.Width : 0);
            float x0 = Math.Max(Theme.S(10), (Width - total) / 2f);
            Color ic = !Enabled ? fc : (IconColor ?? fc);
            Icons.Draw(g, Icon, new RectangleF(x0, (Height - isz) / 2f, isz, isz), ic);
            if (ts.Width > 0)
                TextRenderer.DrawText(g, Text, Font, new Rectangle((int)(x0 + isz + gap), 0, (int)Math.Max(10, Width - (x0 + isz + gap) - Theme.S(6)), Height), fc,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    /// Gradient progress bar (blue to gold).
    public class GradientBar : Control
    {
        double value;
        public double Value { get { return value; } set { this.value = Math.Max(0, Math.Min(1, value)); Invalidate(); } }
        public string Caption = "";

        public GradientBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = Theme.S(8);
            BackColor = Theme.Side;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            using (var p = Theme.Round(r, Height / 2f))
            using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
            if (value > 0)
            {
                var f = new RectangleF(0, 0, Math.Max(Height, (float)((Width - 1) * value)), Height - 1);
                using (var p = Theme.Round(f, Height / 2f))
                using (var b = Theme.ProgressBrush(new RectangleF(0, 0, Width, Height))) g.FillPath(b, p);
            }
        }
    }

    /// FFmpeg Forge logo: gold rounded tile with a navy lightning bolt.
    public static class Header
    {
        public static void DrawLogo(Graphics g, RectangleF r)
        {
            // 5.0 logo: orange ring, open at the top right, and a lightning bolt
            float w = r.Width; var c = Theme.Cyan; using (var pen = new Pen(c, w * 0.085f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(pen, r.X + w * 0.07f, r.Y + w * 0.07f, w * 0.86f, w * 0.86f, -28, 318);
            Func<float, float, PointF> P = (x, y) => new PointF(r.X + x * w, r.Y + y * w); using (var b = new SolidBrush(c)) g.FillPolygon(b, new[] { P(0.64f, 0.2f), P(0.27f, 0.56f), P(0.46f, 0.56f), P(0.35f, 0.82f), P(0.74f, 0.44f), P(0.54f, 0.44f) });
        }
    }

    /// Vector icons (20 × 20 grid), drawn so they stay sharp at any DPI.
    public static class Icons
    {
        public static void Draw(Graphics g, string name, RectangleF r, Color c)
        {
            if (string.IsNullOrEmpty(name)) return;
            var oldSm = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            float u = r.Width / 20f;
            Func<float, float, PointF> P = (x, y) => new PointF(r.X + x * u, r.Y + y * u);
            Func<float, float, float, float, RectangleF> R = (x, y, w, h) => new RectangleF(r.X + x * u, r.Y + y * u, w * u, h * u);
            using (var pen = new Pen(c, 1.7f * u) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var thin = new Pen(c, 1.2f * u) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var br = new SolidBrush(c))
            {
                switch (name)
                {
                    case "file":
                        g.DrawLines(pen, new[] { P(12, 2), P(5, 2), P(5, 18), P(16, 18), P(16, 6), P(12, 2), P(12, 6), P(16, 6) });
                        break;
                    case "files":
                        using (var p = Theme.Round(R(4, 2, 11, 15), 2 * u)) g.DrawPath(pen, p);
                        g.DrawLine(pen, P(7, 7), P(12, 7)); g.DrawLine(pen, P(7, 10.5f), P(12, 10.5f)); g.DrawLine(pen, P(7, 14), P(10, 14));
                        g.DrawLine(pen, P(17, 5), P(17, 18)); g.DrawLine(pen, P(17, 18), P(8, 18));
                        break;
                    case "plus":
                        g.DrawLine(pen, P(10, 3.5f), P(10, 16.5f)); g.DrawLine(pen, P(3.5f, 10), P(16.5f, 10));
                        break;
                    case "trash":
                        g.DrawLine(pen, P(3, 5), P(17, 5)); g.DrawLines(pen, new[] { P(8, 5), P(8, 2.8f), P(12, 2.8f), P(12, 5) });
                        g.DrawLines(pen, new[] { P(4.8f, 5), P(5.8f, 17.5f), P(14.2f, 17.5f), P(15.2f, 5) });
                        g.DrawLine(thin, P(8.3f, 8.5f), P(8.6f, 14.5f)); g.DrawLine(thin, P(11.7f, 8.5f), P(11.4f, 14.5f));
                        break;
                    case "broom":
                        g.DrawLine(pen, P(16.5f, 2.5f), P(10.5f, 9.5f));
                        g.FillPolygon(br, new[] { P(9, 8), P(12.5f, 11), P(9.5f, 17.5f), P(2.5f, 13.5f), P(4, 11.5f) });
                        using (var bb = new Pen(Color.FromArgb(160, 0, 0, 0), 0.9f * u)) { g.DrawLine(bb, P(5, 14.6f), P(8, 11)); g.DrawLine(bb, P(7.3f, 15.8f), P(10, 12)); }
                        break;
                    case "terminal":
                        using (var p = Theme.Round(R(2, 3.5f, 16, 13), 2.2f * u)) g.DrawPath(pen, p);
                        g.DrawLines(pen, new[] { P(5.5f, 8), P(8.3f, 10.3f), P(5.5f, 12.6f) }); g.DrawLine(pen, P(10, 13), P(14, 13));
                        break;
                    case "funnel":
                        g.DrawPolygon(pen, new[] { P(2.5f, 3.5f), P(17.5f, 3.5f), P(11.5f, 10.5f), P(11.5f, 16.5f), P(8.5f, 15), P(8.5f, 10.5f) });
                        break;
                    case "disc":
                        g.DrawEllipse(pen, R(2, 2, 16, 16));
                        g.DrawEllipse(thin, R(7.6f, 7.6f, 4.8f, 4.8f));
                        g.DrawArc(thin, R(4.6f, 4.6f, 10.8f, 10.8f), 200, 70);
                        break;
                    case "folder":
                        g.DrawLines(pen, new[] { P(2, 6), P(2, 16.5f), P(18, 16.5f), P(18, 7), P(10, 7), P(8, 4.5f), P(2, 4.5f), P(2, 6) });
                        break;
                    case "x":
                        g.DrawLine(pen, P(4.5f, 4.5f), P(15.5f, 15.5f)); g.DrawLine(pen, P(15.5f, 4.5f), P(4.5f, 15.5f));
                        break;
                    case "refresh":
                        g.DrawArc(pen, R(3, 3, 14, 14), 200, 230); g.DrawArc(pen, R(3, 3, 14, 14), 20, 120);
                        g.FillPolygon(br, new[] { P(15.6f, 1.6f), P(18.4f, 7.8f), P(12.3f, 6.9f) });
                        g.FillPolygon(br, new[] { P(4.4f, 18.4f), P(1.6f, 12.2f), P(7.7f, 13.1f) });
                        break;
                    case "search":
                        g.DrawEllipse(pen, R(3, 3, 10.5f, 10.5f)); g.DrawLine(pen, P(11.8f, 11.8f), P(17, 17));
                        break;
                    case "check":
                        g.FillEllipse(br, R(1, 1, 18, 18));
                        using (var w = new Pen(Color.FromArgb(14, 20, 30), 2.1f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                            g.DrawLines(w, new[] { P(5.8f, 10.3f), P(8.8f, 13.2f), P(14.4f, 7.2f) });
                        break;
                    case "info":
                        g.FillEllipse(br, R(1, 1, 18, 18));
                        using (var w = new SolidBrush(Color.FromArgb(14, 20, 30))) { g.FillEllipse(w, R(8.7f, 4.6f, 2.6f, 2.6f)); g.FillRectangle(w, R(8.8f, 8.6f, 2.4f, 7)); }
                        break;
                    case "error":
                        g.FillEllipse(br, R(1, 1, 18, 18));
                        using (var w = new Pen(Color.FromArgb(14, 20, 30), 2.1f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        { g.DrawLine(w, P(6.8f, 6.8f), P(13.2f, 13.2f)); g.DrawLine(w, P(13.2f, 6.8f), P(6.8f, 13.2f)); }
                        break;
                    case "warn":
                        using (var p = new GraphicsPath()) { p.AddPolygon(new[] { P(10, 1.8f), P(19, 17.8f), P(1, 17.8f) }); g.FillPath(br, p); }
                        using (var w = new SolidBrush(Color.FromArgb(14, 20, 30))) { g.FillRectangle(w, R(8.9f, 6.8f, 2.2f, 6)); g.FillEllipse(w, R(8.8f, 14.1f, 2.4f, 2.4f)); }
                        break;
                    case "film":
                        using (var p = Theme.Round(R(2, 2.5f, 16, 15), 2 * u)) g.DrawPath(pen, p);
                        g.DrawLine(thin, P(5.5f, 2.5f), P(5.5f, 17.5f)); g.DrawLine(thin, P(14.5f, 2.5f), P(14.5f, 17.5f)); g.DrawLine(thin, P(5.5f, 10), P(14.5f, 10));
                        foreach (var y in new[] { 5.3f, 8.5f, 11.7f, 14.9f }) { g.FillRectangle(br, R(2.9f, y - 0.6f, 1.6f, 1.2f)); g.FillRectangle(br, R(15.5f, y - 0.6f, 1.6f, 1.2f)); }
                        break;
                    case "video":
                        using (var p = Theme.Round(R(2, 4, 16, 12), 2.5f * u)) g.DrawPath(pen, p);
                        g.FillPolygon(br, new[] { P(8.3f, 7.2f), P(13.3f, 10), P(8.3f, 12.8f) });
                        break;
                    case "note":
                        g.DrawLine(pen, P(7.5f, 15), P(7.5f, 3.5f)); g.DrawLine(pen, P(7.5f, 3.5f), P(16.5f, 2.5f)); g.DrawLine(pen, P(16.5f, 2.5f), P(16.5f, 13.5f));
                        g.FillEllipse(br, R(2.8f, 12.6f, 5.4f, 4.6f)); g.FillEllipse(br, R(11.8f, 11.2f, 5.4f, 4.6f));
                        break;
                    case "image":
                        using (var p = Theme.Round(R(2, 3, 16, 14), 2 * u)) g.DrawPath(pen, p);
                        g.FillEllipse(br, R(5, 5.8f, 3.2f, 3.2f));
                        g.DrawLines(thin, new[] { P(3, 15.5f), P(8.5f, 10.5f), P(11.5f, 13), P(14, 10.8f), P(17.2f, 14) });
                        break;
                    case "stack":
                        foreach (var y in new[] { 4f, 9f, 14f })
                        {
                            var e = R(3, y - 2.6f, 14, 5.2f);
                            if (y < 5) g.FillEllipse(br, e); else g.DrawArc(pen, e, 0, 180);
                        }
                        g.DrawLine(pen, P(3, 4), P(3, 14)); g.DrawLine(pen, P(17, 4), P(17, 14));
                        break;
                    case "frame":
                        using (var p = Theme.Round(R(2.5f, 2.5f, 15, 15), 2.2f * u)) g.DrawPath(pen, p);
                        g.DrawLines(thin, new[] { P(6.5f, 9.5f), P(6.5f, 6.5f), P(9.5f, 6.5f) });
                        g.DrawLines(thin, new[] { P(13.5f, 10.5f), P(13.5f, 13.5f), P(10.5f, 13.5f) });
                        g.DrawLine(thin, P(7, 13), P(13, 7));
                        break;
                    case "upscale":
                        using (var p = Theme.Round(R(2.5f, 2.5f, 15, 15), 2.2f * u)) g.DrawPath(thin, p);
                        g.DrawLine(pen, P(6.5f, 13.5f), P(13.5f, 6.5f)); g.DrawLines(pen, new[] { P(9, 6.5f), P(13.5f, 6.5f), P(13.5f, 11) });
                        break;
                    case "ai":
                    case "sparkle":
                        {
                            Func<float, float, float, PointF[]> star = (cx, cy, sz) => new[] {
                                P(cx, cy - sz), P(cx + sz * 0.26f, cy - sz * 0.26f), P(cx + sz, cy), P(cx + sz * 0.26f, cy + sz * 0.26f),
                                P(cx, cy + sz), P(cx - sz * 0.26f, cy + sz * 0.26f), P(cx - sz, cy), P(cx - sz * 0.26f, cy - sz * 0.26f) };
                            g.FillPolygon(br, star(8.5f, 11, 7.2f));
                            g.FillPolygon(br, star(16, 4.5f, 3.2f));
                            g.FillPolygon(br, star(16.2f, 15.8f, 2));
                        }
                        break;
                    case "denoise":
                        {
                            Func<float, float, float, PointF[]> star = (cx, cy, sz) => new[] {
                                P(cx, cy - sz), P(cx + sz * 0.26f, cy - sz * 0.26f), P(cx + sz, cy), P(cx + sz * 0.26f, cy + sz * 0.26f),
                                P(cx, cy + sz), P(cx - sz * 0.26f, cy + sz * 0.26f), P(cx - sz, cy), P(cx - sz * 0.26f, cy - sz * 0.26f) };
                            g.FillPolygon(br, star(9, 10.5f, 6.5f));
                            foreach (var d in new[] { new[] { 16f, 4f }, new[] { 17f, 9f }, new[] { 15.5f, 15f }, new[] { 3f, 4f } }) g.FillEllipse(br, R(d[0] - 0.9f, d[1] - 0.9f, 1.8f, 1.8f));
                        }
                        break;
                    case "cube":
                        g.DrawPolygon(pen, new[] { P(10, 2), P(17.5f, 6), P(17.5f, 14), P(10, 18), P(2.5f, 14), P(2.5f, 6) });
                        g.DrawLine(pen, P(2.5f, 6), P(10, 10)); g.DrawLine(pen, P(17.5f, 6), P(10, 10)); g.DrawLine(pen, P(10, 10), P(10, 18));
                        break;
                    case "format":
                        g.DrawPolygon(pen, new[] { P(10, 2), P(18, 6), P(18, 14), P(10, 18), P(2, 14), P(2, 6) });
                        g.DrawLine(pen, P(2, 6), P(10, 10)); g.DrawLine(pen, P(18, 6), P(10, 10)); g.DrawLine(pen, P(10, 10), P(10, 18));
                        break;
                    case "speaker":
                        g.FillPolygon(br, new[] { P(2.5f, 7.5f), P(6, 7.5f), P(10.5f, 3.5f), P(10.5f, 16.5f), P(6, 12.5f), P(2.5f, 12.5f) });
                        g.DrawArc(pen, R(9.5f, 6.5f, 5, 7), -55, 110); g.DrawArc(pen, R(8.5f, 3.5f, 9.5f, 13), -55, 110);
                        break;
                    case "audio":
                    case "chart":
                        g.DrawLine(pen, P(3, 3), P(3, 17)); g.DrawLine(pen, P(3, 17), P(17, 17));
                        g.DrawLines(pen, new[] { P(5.5f, 13), P(9, 9), P(12, 11.5f), P(16.5f, 5.5f) });
                        break;
                    case "wave":
                        foreach (var x in new[] { new[] { 2f, 8f, 12f }, new[] { 5.5f, 5f, 15f }, new[] { 9f, 2.5f, 17.5f }, new[] { 12.5f, 6f, 14f }, new[] { 16f, 8.5f, 11.5f } })
                            g.DrawLine(pen, P(x[0] + 1, x[1]), P(x[0] + 1, x[2]));
                        break;
                    case "sliders":
                    case "filters":
                        g.DrawLine(pen, P(3, 5), P(17, 5)); g.DrawLine(pen, P(3, 10), P(17, 10)); g.DrawLine(pen, P(3, 15), P(17, 15));
                        foreach (var k in new[] { new[] { 7f, 5f }, new[] { 13f, 10f }, new[] { 9f, 15f } })
                        { var cr = R(k[0] - 2, k[1] - 2, 4, 4); using (var bb = new SolidBrush(Theme.Panel)) g.FillEllipse(bb, cr); g.DrawEllipse(pen, cr); }
                        break;
                    case "scissors":
                        g.DrawEllipse(pen, R(2.5f, 12, 5, 5)); g.DrawEllipse(pen, R(12.5f, 12, 5, 5));
                        g.DrawLine(pen, P(6.6f, 12.6f), P(15, 2.5f)); g.DrawLine(pen, P(13.4f, 12.6f), P(5, 2.5f));
                        break;
                    case "chip":
                        using (var p = Theme.Round(R(4.5f, 4.5f, 11, 11), 1.6f * u)) g.DrawPath(pen, p);
                        g.FillRectangle(br, R(8, 8, 4, 4));
                        foreach (var k in new[] { 7.5f, 10f, 12.5f }) { g.DrawLine(thin, P(k, 1.8f), P(k, 4.5f)); g.DrawLine(thin, P(k, 15.5f), P(k, 18.2f)); g.DrawLine(thin, P(1.8f, k), P(4.5f, k)); g.DrawLine(thin, P(15.5f, k), P(18.2f, k)); }
                        break;
                    case "clock":
                        g.DrawEllipse(pen, R(2.5f, 2.5f, 15, 15)); g.DrawLines(pen, new[] { P(10, 5.8f), P(10, 10), P(13, 12) });
                        break;
                    case "output":
                        g.DrawLines(pen, new[] { P(2, 6), P(2, 16.5f), P(18, 16.5f), P(18, 7), P(10, 7), P(8, 4.5f), P(2, 4.5f), P(2, 6) });
                        g.DrawLine(pen, P(10, 9.5f), P(10, 14)); g.DrawLine(pen, P(7.8f, 11.8f), P(10, 14)); g.DrawLine(pen, P(12.2f, 11.8f), P(10, 14));
                        break;
                    case "code":
                        g.DrawLines(pen, new[] { P(6.5f, 5), P(2, 10), P(6.5f, 15) });
                        g.DrawLines(pen, new[] { P(13.5f, 5), P(18, 10), P(13.5f, 15) });
                        g.DrawLine(pen, P(11.5f, 3.5f), P(8.5f, 16.5f));
                        break;
                    case "log":
                        g.DrawPolygon(pen, new[] { P(10, 2), P(18, 10), P(10, 18), P(2, 10) });
                        g.DrawLine(thin, P(7, 9), P(13, 9)); g.DrawLine(thin, P(7, 12), P(11, 12));
                        break;
                    case "erase":
                        g.DrawPolygon(pen, new[] { P(8, 16), P(2.8f, 10.8f), P(10.8f, 2.8f), P(17.2f, 9.2f), P(10.4f, 16) });
                        g.DrawLine(thin, P(6, 7.6f), P(12.4f, 14)); g.DrawLine(pen, P(10.4f, 16), P(17.5f, 16));
                        break;
                    case "bolt":
                        g.FillPolygon(br, new[] { P(11.5f, 1.8f), P(4.2f, 11.2f), P(9.4f, 11.2f), P(8.2f, 18.2f), P(15.8f, 8.6f), P(10.6f, 8.6f) });
                        break;
                    case "pause":
                        g.FillRectangle(br, R(5.2f, 4, 3.4f, 12)); g.FillRectangle(br, R(11.4f, 4, 3.4f, 12));
                        break;
                    case "play":
                        g.FillPolygon(br, new[] { P(6, 3.5f), P(16, 10), P(6, 16.5f) });
                        break;
                    case "gear":
                        for (int k = 0; k < 8; k++)
                        {
                            double a = k * Math.PI / 4;
                            g.DrawLine(pen, P(10 + (float)Math.Cos(a) * 5.6f, 10 + (float)Math.Sin(a) * 5.6f), P(10 + (float)Math.Cos(a) * 8f, 10 + (float)Math.Sin(a) * 8f));
                        }
                        g.DrawEllipse(pen, R(4.4f, 4.4f, 11.2f, 11.2f)); g.DrawEllipse(thin, R(7.6f, 7.6f, 4.8f, 4.8f));
                        break;
                    case "clapper":
                        using (var p = Theme.Round(R(2.5f, 8, 15, 9.5f), 1.5f * u)) g.DrawPath(pen, p);
                        g.DrawLines(pen, new[] { P(2.5f, 8), P(2.2f, 4.6f), P(16.6f, 2.4f), P(17.3f, 5.6f) });
                        g.DrawLine(thin, P(6.5f, 4), P(8.2f, 7.4f)); g.DrawLine(thin, P(11, 3.3f), P(12.7f, 6.7f));
                        break;
                    case "dot":
                        g.FillEllipse(br, R(5, 5, 10, 10));
                        break;
                    default:
                        if (ForgeIcons.Draw(g, name, r, c)) break;
                        g.DrawEllipse(pen, R(4, 4, 12, 12));
                        break;
                }
            }
            g.SmoothingMode = oldSm;
        }
    }

    public class DarkList : ListView
    {
        /// Width for the columns, without the vertical scroll bar when there is one.
        public int Room { get { int w = ClientSize.Width; if (w < 50 || Width - w > Theme.S(10) || Items.Count == 0) return w; try { var r = GetItemRect(0); if (r.Height > 0 && Items.Count * r.Height + Theme.S(26) > ClientSize.Height) w -= SystemInformation.VerticalScrollBarWidth; } catch { } return w; } }
        public DarkList()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            DoubleBuffered = true; DarkNative.Header(this);
            OwnerDraw = true;
            View = View.Details;
            FullRowSelect = true;
            BorderStyle = BorderStyle.None;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            HeaderStyle = ColumnHeaderStyle.Nonclickable;
            SmallImageList = new ImageList { ImageSize = new Size(1, Theme.S(30)) };   // taller rows (2.1.6 design)
        }
    }

    /// Drag & drop zone shown when the list is empty (4.1: clapperboard with a "+" badge, Video / Audio / Image / More tiles).
    public class DropHint : Control
    {
        public bool Highlight;
        /// Tile clicked: 0 video, 1 audio, 2 image, 3 more (screen rectangle of the tile).
        public event Action<int, Rectangle> TileClicked;
        readonly RectangleF[] tiles = new RectangleF[4];
        int hover = -1;
        public DropHint()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Panel;
            Cursor = Cursors.Hand;
        }

        static readonly string[] Tiles = { "Video", "Audio", "Image", "More" };
        static readonly string[] TileIcons = { "film", "note", "image", "dot" };
        int Hit(Point p) { for (int i = 0; i < 4; i++) if (tiles[i].Contains(p)) return i; return -1; }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = Hit(e.Location); if (h != hover) { hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover >= 0) { hover = -1; Invalidate(); } }

        protected override void OnClick(EventArgs e)
        {
            var p = PointToClient(MousePosition);
            int h = Hit(p);
            if (h >= 0 && TileClicked != null) { TileClicked(h, Rectangle.Round(tiles[h])); return; }
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor); float s = Theme.Scale; using (var p = Theme.Round(new RectangleF(12 * s, 12 * s, Width - 24 * s, Height - 24 * s), 5 * s)) { if (Highlight) using (var b = new SolidBrush(Theme.AccentMuted)) g.FillPath(b, p); using (var pen = new Pen(Highlight ? Theme.Cyan : Color.FromArgb(74, 77, 84), 1.3f * s) { DashStyle = DashStyle.Dash }) g.DrawPath(pen, p); }
            float ic = 44 * s, block = ic + 150 * s, y = Math.Max(22 * s, (Height - block) / 2); Icons.Draw(g, "clapper", new RectangleF((Width - ic) / 2, y, ic, ic), Theme.Cyan); y += ic + 12 * s; using (var f1 = new Font("Segoe UI Semibold", 13.5f)) using (var f2 = new Font("Segoe UI", 9f)) using (var f3 = new Font("Segoe UI Semibold", 9f))
            {
                TextRenderer.DrawText(g, "Drop your media here", f1, new Rectangle(0, (int)y, Width, Theme.S(28)), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix); TextRenderer.DrawText(g, "or click to browse: videos, music, pictures, folders", f2, new Rectangle(Theme.S(16), (int)(y + 28 * s), Width - Theme.S(32), Theme.S(20)), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis); y += 60 * s;
                float gap = 8 * s, tw = Math.Min(86 * s, (Width - 48 * s - gap * 3) / 4), x = (Width - tw * 4 - gap * 3) / 2; for (int i = 0; i < 4; i++) { var r = new RectangleF(x + i * (tw + gap), y, tw, 40 * s); tiles[i] = r; using (var p = Theme.Round(r, 4 * s)) { using (var b = new SolidBrush(i == hover ? Theme.CardHover : Theme.Card)) g.FillPath(b, p); using (var pen = new Pen(i == hover ? Theme.Cyan : Theme.Border)) g.DrawPath(pen, p); } float q = 15 * s; if (tw > 70 * s) Icons.Draw(g, i == 3 ? "dots" : TileIcons[i], new RectangleF(r.X + 10 * s, r.Y + (r.Height - q) / 2, q, q), Theme.Cyan); TextRenderer.DrawText(g, Tiles[i], f3, new Rectangle((int)(r.X + (tw > 70 * s ? 28 * s : 0)), (int)r.Y, (int)(tw - (tw > 70 * s ? 30 * s : 0)), (int)r.Height), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix); }
            }
        }
    }
}
