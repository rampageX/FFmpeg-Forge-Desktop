using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// Small horizontal slider (dark theme).
    public class MiniSlider : Control
    {
        public double Min = -1, Max = 1, Default;
        double v;
        public double Value { get { return v; } set { v = Math.Max(Min, Math.Min(Max, value)); Invalidate(); } }
        public string Label; public Func<double, string> Format = x => x.ToString("+0.00;-0.00;0.00");
        public event EventHandler Changed;
        bool drag;
        public MiniSlider(string label, double min, double max, double def) { Label = label; Min = min; Max = max; Default = def; v = def; Height = Theme.S(34); SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; Cursor = Cursors.Hand; }
        Rectangle Track { get { return new Rectangle(Theme.S(4), Height - Theme.S(12), Width - Theme.S(8), Theme.S(4)); } }
        void Set(int x) { var t = Track; Value = Min + (Max - Min) * Math.Max(0, Math.Min(1, (x - t.X) / (double)t.Width)); if (Changed != null) Changed(this, EventArgs.Empty); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { drag = true; Set(e.X); } }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (drag) Set(e.X); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = false; }
        protected override void OnDoubleClick(EventArgs e) { base.OnDoubleClick(e); Value = Default; if (Changed != null) Changed(this, EventArgs.Empty); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
            using (var f = new Font("Segoe UI", 8.5f))
            {
                TextRenderer.DrawText(g, Label, f, new Rectangle(Theme.S(2), 0, Width, Theme.S(18)), Theme.Muted, TextFormatFlags.Left);
                TextRenderer.DrawText(g, Format(v), f, new Rectangle(0, 0, Width - Theme.S(2), Theme.S(18)), Theme.Text, TextFormatFlags.Right);
            }
            var t = Track;
            using (var p = Theme.Round(t, t.Height / 2f)) using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
            float d0 = (float)((Default - Min) / (Max - Min)), d1 = (float)((v - Min) / (Max - Min));
            float x0 = t.X + t.Width * Math.Min(d0, d1), x1 = t.X + t.Width * Math.Max(d0, d1);
            using (var b = new SolidBrush(Theme.Cyan)) g.FillRectangle(b, x0, t.Y, Math.Max(1, x1 - x0), t.Height);
            float kx = t.X + t.Width * d1;
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, kx - Theme.S(6), t.Y + t.Height / 2f - Theme.S(6), Theme.S(12), Theme.S(12));
        }
    }

    /// Colour wheel (Lift / Gamma / Gain / Offset): the puck sets the colour balance, the slider the master level.
    class ColorWheel : Control
    {
        public readonly string Title; public readonly double Range;
        public double[] Value;      // R, G, B, master (shared with the grade)
        public event EventHandler Changed;
        readonly MiniSlider master;
        bool drag; Bitmap disc;
        public ColorWheel(string title, double range, double[] value)
        {
            Title = title; Range = range; Value = value;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Panel; Width = Theme.S(150); Height = Theme.S(210);
            master = new MiniSlider("Master", -1, 1, 0) { Dock = DockStyle.Bottom, Value = value[3] };
            master.Changed += (s, e) => { Value[3] = master.Value; Fire(); };
            Controls.Add(master);
        }
        public void Reload() { master.Value = Value[3]; Invalidate(); }
        void Fire() { Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); }
        RectangleF Disc { get { float s = Math.Min(Width - Theme.S(16), Height - Theme.S(82)); return new RectangleF((Width - s) / 2f, Theme.S(22), s, s); } }
        PointF Puck
        {
            get
            {
                double u = Value[2] / 1.772 / Range, v = Value[0] / 1.402 / Range;
                var d = Disc; return new PointF((float)(d.X + d.Width / 2 + u * d.Width / 2), (float)(d.Y + d.Height / 2 - v * d.Height / 2));
            }
        }
        void SetFrom(Point p)
        {
            var d = Disc;
            double u = (p.X - (d.X + d.Width / 2)) / (d.Width / 2), v = -(p.Y - (d.Y + d.Height / 2)) / (d.Height / 2);
            double r = Math.Sqrt(u * u + v * v); if (r > 1) { u /= r; v /= r; }
            Value[0] = 1.402 * v * Range; Value[1] = (-0.344 * u - 0.714 * v) * Range; Value[2] = 1.772 * u * Range;
            Fire();
        }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left && Disc.Contains(e.Location)) { drag = true; SetFrom(e.Location); } }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (drag) SetFrom(e.Location); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = false; }
        protected override void OnDoubleClick(EventArgs e) { base.OnDoubleClick(e); Value[0] = Value[1] = Value[2] = 0; Value[3] = 0; master.Value = 0; Fire(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
            using (var f = new Font("Segoe UI Semibold", 9.5f)) TextRenderer.DrawText(g, Title, f, new Rectangle(0, 0, Width, Theme.S(20)), Theme.Text, TextFormatFlags.HorizontalCenter);
            var d = Disc;
            int sz = (int)d.Width;
            if (disc == null || disc.Width != sz)
            {
                if (disc != null) disc.Dispose();
                disc = new Bitmap(Math.Max(1, sz), Math.Max(1, sz), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                for (int y = 0; y < sz; y++)
                    for (int x = 0; x < sz; x++)
                    {
                        double u = (x - sz / 2.0) / (sz / 2.0), v = -(y - sz / 2.0) / (sz / 2.0), r = Math.Sqrt(u * u + v * v);
                        if (r > 1) continue;
                        var c = Hsv(AngleToHue(Math.Atan2(v, u) * 180 / Math.PI), 0.65 * r, 0.32 + 0.3 * r);
                        disc.SetPixel(x, y, r > 0.97 ? Color.FromArgb((int)(255 * (1 - r) / 0.03), c) : c);
                    }
            }
            g.DrawImage(disc, d.X, d.Y);
            using (var pen = new Pen(Theme.Border)) g.DrawEllipse(pen, d);
            using (var pen = new Pen(Color.FromArgb(80, 255, 255, 255))) { g.DrawLine(pen, d.X + d.Width / 2, d.Y + 4, d.X + d.Width / 2, d.Bottom - 4); g.DrawLine(pen, d.X + 4, d.Y + d.Height / 2, d.Right - 4, d.Y + d.Height / 2); }
            var p = Puck;
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, p.X - Theme.S(5), p.Y - Theme.S(5), Theme.S(10), Theme.S(10));
            using (var pen = new Pen(Color.Black, 1.5f)) g.DrawEllipse(pen, p.X - Theme.S(5), p.Y - Theme.S(5), Theme.S(10), Theme.S(10));
            using (var f = new Font("Segoe UI", 7.5f))
                TextRenderer.DrawText(g, string.Format("R {0:+0.00;-0.00}  G {1:+0.00;-0.00}  B {2:+0.00;-0.00}", Value[0], Value[1], Value[2]), f, new Rectangle(0, (int)d.Bottom + Theme.S(2), Width, Theme.S(14)), Theme.Muted, TextFormatFlags.HorizontalCenter);
        }
        /// Hue placed where the wheel pushes the colour (u = B axis, v = R axis of the mapping above).
        static double AngleToHue(double ang)
        {
            double u = Math.Cos(ang * Math.PI / 180), v = Math.Sin(ang * Math.PI / 180);
            double r = 1.402 * v, gg = -0.344 * u - 0.714 * v, b = 1.772 * u;
            double mx = Math.Max(r, Math.Max(gg, b)), mn = Math.Min(r, Math.Min(gg, b));
            double h;
            if (mx == mn) h = 0; else if (mx == r) h = 60 * (((gg - b) / (mx - mn)) % 6); else if (mx == gg) h = 60 * ((b - r) / (mx - mn) + 2); else h = 60 * ((r - gg) / (mx - mn) + 4);
            return (h + 360) % 360;
        }
        static Color Hsv(double h, double s, double v)
        {
            double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c, r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; } else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
            return Color.FromArgb((int)((r + m) * 255), (int)((g + m) * 255), (int)((b + m) * 255));
        }
    }

    /// RGB curves editor (master, R, G, B): click to add a point, drag it, right-click to delete it.
    class CurveEditor : Control
    {
        public readonly List<PointF>[] Pts = { new List<PointF>(), new List<PointF>(), new List<PointF>(), new List<PointF>() };
        public int Channel;
        public event EventHandler Changed;
        int dragIdx = -1;
        static readonly Color[] Cols = { Color.FromArgb(230, 230, 230), Color.FromArgb(240, 90, 90), Color.FromArgb(90, 220, 110), Color.FromArgb(90, 140, 250) };
        public CurveEditor() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Card; Height = Theme.S(300); }
        RectangleF Area { get { return new RectangleF(Theme.S(8), Theme.S(8), Width - Theme.S(16), Height - Theme.S(16)); } }
        PointF ToScreen(PointF p) { var a = Area; return new PointF(a.X + p.X * a.Width, a.Bottom - p.Y * a.Height); }
        PointF ToValue(Point s) { var a = Area; return new PointF(Math.Max(0, Math.Min(1, (s.X - a.X) / a.Width)), Math.Max(0, Math.Min(1, (a.Bottom - s.Y) / a.Height))); }
        List<PointF> Cur { get { var l = Pts[Channel]; if (l.Count == 0) { l.Add(new PointF(0, 0)); l.Add(new PointF(1, 1)); } return l; } }
        public static string ToFfmpeg(List<PointF> l)
        {
            if (l.Count == 0 || (l.Count == 2 && l[0] == new PointF(0, 0) && l[1] == new PointF(1, 1))) return "";
            return string.Join(" ", l.OrderBy(p => p.X).Select(p => p.X.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "/" + p.Y.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).ToArray());
        }
        public static List<PointF> FromFfmpeg(string s)
        {
            var l = new List<PointF>();
            foreach (var t in (s ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var xy = t.Split('/'); float x, y;
                if (xy.Length == 2 && float.TryParse(xy[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x) && float.TryParse(xy[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y)) l.Add(new PointF(x, y));
            }
            return l;
        }
        int Hit(Point s) { var l = Cur; for (int i = 0; i < l.Count; i++) { var p = ToScreen(l[i]); if (Math.Abs(p.X - s.X) < Theme.S(8) && Math.Abs(p.Y - s.Y) < Theme.S(8)) return i; } return -1; }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int h = Hit(e.Location);
            if (e.Button == MouseButtons.Right) { if (h > 0 && h < Cur.Count - 1 || (h >= 0 && Cur.Count > 2)) { Cur.RemoveAt(h); Fire(); } return; }
            if (h < 0) { Cur.Add(ToValue(e.Location)); Cur.Sort((a, b) => a.X.CompareTo(b.X)); h = Hit(e.Location); Fire(); }
            dragIdx = h;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragIdx < 0 || dragIdx >= Cur.Count) return;
            var v = ToValue(e.Location);
            float lo = dragIdx > 0 ? Cur[dragIdx - 1].X + 0.01f : 0, hi = dragIdx < Cur.Count - 1 ? Cur[dragIdx + 1].X - 0.01f : 1;
            Cur[dragIdx] = new PointF(Math.Max(lo, Math.Min(hi, v.X)), v.Y);
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (dragIdx >= 0) Fire(); dragIdx = -1; }
        void Fire() { Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); }
        public void ResetChannel() { Pts[Channel].Clear(); Fire(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
            var a = Area;
            using (var pen = new Pen(Color.FromArgb(50, 255, 255, 255)))
                for (int i = 1; i < 4; i++) { g.DrawLine(pen, a.X + a.Width * i / 4, a.Y, a.X + a.Width * i / 4, a.Bottom); g.DrawLine(pen, a.X, a.Y + a.Height * i / 4, a.Right, a.Y + a.Height * i / 4); }
            using (var pen = new Pen(Color.FromArgb(60, 255, 255, 255))) g.DrawLine(pen, a.X, a.Bottom, a.Right, a.Y);
            for (int c = 0; c < 4; c++)
            {
                var l = Pts[c].Count >= 2 ? Pts[c].OrderBy(p => p.X).ToList() : null;
                if (l == null && c != Channel) continue;
                if (l == null) l = Cur;
                var pts = new List<PointF>();
                for (int i = 0; i <= 100; i++) { float x = i / 100f; pts.Add(ToScreen(new PointF(x, (float)Spline(l, x)))); }
                using (var pen = new Pen(Color.FromArgb(c == Channel ? 255 : 90, Cols[c]), c == Channel ? 2f : 1.2f)) g.DrawLines(pen, pts.ToArray());
            }
            foreach (var p in Cur) { var s = ToScreen(p); using (var b = new SolidBrush(Cols[Channel])) g.FillEllipse(b, s.X - 4, s.Y - 4, 8, 8); }
        }
        /// Natural cubic spline through the points (the same kind of curve as FFmpeg's curves filter).
        public static double Spline(List<PointF> l, double x)
        {
            int n = l.Count;
            if (n == 0) return x; if (n == 1) return l[0].Y;
            if (x <= l[0].X) return l[0].Y; if (x >= l[n - 1].X) return l[n - 1].Y;
            var h = new double[n - 1]; for (int i = 0; i < n - 1; i++) h[i] = Math.Max(1e-6, l[i + 1].X - l[i].X);
            var al = new double[n]; for (int i = 1; i < n - 1; i++) al[i] = 3 / h[i] * (l[i + 1].Y - l[i].Y) - 3 / h[i - 1] * (l[i].Y - l[i - 1].Y);
            var lw = new double[n]; var mu = new double[n]; var z = new double[n]; lw[0] = 1;
            for (int i = 1; i < n - 1; i++) { lw[i] = 2 * (l[i + 1].X - l[i - 1].X) - h[i - 1] * mu[i - 1]; mu[i] = h[i] / lw[i]; z[i] = (al[i] - h[i - 1] * z[i - 1]) / lw[i]; }
            var cc = new double[n]; var b = new double[n]; var d = new double[n];
            for (int j = n - 2; j >= 0; j--) { cc[j] = z[j] - mu[j] * cc[j + 1]; b[j] = (l[j + 1].Y - l[j].Y) / h[j] - h[j] * (cc[j + 1] + 2 * cc[j]) / 3; d[j] = (cc[j + 1] - cc[j]) / (3 * h[j]); }
            int k = 0; while (k < n - 2 && x > l[k + 1].X) k++;
            double dx = x - l[k].X;
            return Math.Max(0, Math.Min(1, l[k].Y + b[k] * dx + cc[k] * dx * dx + d[k] * dx * dx * dx));
        }
    }

    /// Preview (single, A/B split with a draggable line, or 2×2 grid of grades) with false colour / gamut overlays.
    class GradePreview : Control
    {
        public Bitmap[] Images = new Bitmap[4]; public string[] Labels = new string[4];
        public int Mode;          // 0 single, 1 split (Images[1] left / Images[0] right), 2 grid
        public float Split = 0.5f;
        bool drag;
        public GradePreview() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Color.Black; }
        Rectangle Fit(Bitmap b, Rectangle area)
        {
            if (b == null) return area;
            double s = Math.Min(area.Width / (double)b.Width, area.Height / (double)b.Height);
            int w = (int)(b.Width * s), h = (int)(b.Height * s);
            return new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (Mode == 1) { drag = true; Split = Math.Max(0, Math.Min(1, e.X / (float)Width)); Invalidate(); } }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (drag) { Split = Math.Max(0, Math.Min(1, e.X / (float)Width)); Invalidate(); } Cursor = Mode == 1 ? Cursors.VSplit : Cursors.Default; }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = false; }
        void Label(Graphics g, string t, int x, int y)
        {
            if (string.IsNullOrEmpty(t)) return;
            using (var f = new Font("Segoe UI Semibold", 9f))
            {
                var sz = TextRenderer.MeasureText(t, f);
                using (var b = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillRectangle(b, x, y, sz.Width + 8, sz.Height + 4);
                TextRenderer.DrawText(g, t, f, new Point(x + 4, y + 2), Color.White);
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Color.Black); g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            var all = ClientRectangle;
            if (Mode == 2)
            {
                for (int i = 0; i < 4; i++)
                {
                    var cell = new Rectangle(all.X + (i % 2) * all.Width / 2, all.Y + (i / 2) * all.Height / 2, all.Width / 2 - 2, all.Height / 2 - 2);
                    if (Images[i] == null) { TextRenderer.DrawText(g, Labels[i] == null ? "—" : Labels[i] + " (empty)", Font, cell, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); continue; }
                    var r = Fit(Images[i], cell); g.DrawImage(Images[i], r); Label(g, Labels[i], r.X + 6, r.Y + 6);
                }
                return;
            }
            var main = Images[0];
            if (main == null) { TextRenderer.DrawText(g, "Rendering…", Font, all, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
            var rr = Fit(main, all);
            if (Mode == 1 && Images[1] != null)
            {
                int sx = rr.X + (int)(rr.Width * Split);
                g.SetClip(new Rectangle(rr.X, rr.Y, sx - rr.X, rr.Height)); g.DrawImage(Images[1], rr);
                g.SetClip(new Rectangle(sx, rr.Y, rr.Right - sx, rr.Height)); g.DrawImage(main, rr);
                g.ResetClip();
                using (var pen = new Pen(Color.White, 2)) g.DrawLine(pen, sx, rr.Y, sx, rr.Bottom);
                Label(g, Labels[1], rr.X + 6, rr.Y + 6); Label(g, Labels[0], rr.Right - 120, rr.Y + 6);
            }
            else { g.DrawImage(main, rr); Label(g, Labels[0], rr.X + 6, rr.Y + 6); }
        }
    }

    /// Scopes of the graded frame: luma waveform (% or nits), RGB parade, vectorscope, histogram.
    class GradeScope : Control
    {
        public ushort[] Data; public int W, H; public string Transfer = "sdr"; public int Kind;   // 0 waveform %, 1 waveform nits, 2 parade, 3 vectorscope, 4 histogram
        public GradeScope() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Color.FromArgb(8, 9, 11); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor);
            int w = Width, h = Height;
            using (var f = new Font("Segoe UI", 7.5f))
            using (var grid = new Pen(Color.FromArgb(45, 255, 255, 255)))
            {
                if (Data == null) { TextRenderer.DrawText(g, "Scopes", f, ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
                var img = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                var acc = new int[w * h];
                int step = Math.Max(1, (W * H) / 120000);
                Action<int, int, int> plot = (x, y, c) => { if (x >= 0 && x < w && y >= 0 && y < h) acc[y * w + x] += 1; };
                var colAcc = Kind == 2 ? new int[w * h * 3] : null;
                for (int i = 0; i < W * H; i += step)
                {
                    double r = Data[i * 3] / 65535.0, gg = Data[i * 3 + 1] / 65535.0, b = Data[i * 3 + 2] / 65535.0;
                    int px = i % W;
                    if (Kind == 0 || Kind == 1)
                    {
                        double y = 0.2126 * r + 0.7152 * gg + 0.0722 * b;
                        double t = Kind == 0 ? y : Math.Log10(Math.Max(0.1, ColorGrade.Nits(Math.Max(r, Math.Max(gg, b)), Transfer)) / 0.1) / 5.0;   // 0.1 … 10000 nits, log
                        plot(px * w / W, (int)((1 - t) * (h - 1)), 0);
                    }
                    else if (Kind == 2)
                    {
                        int x0 = px * (w / 3) / W;
                        double[] v = { r, gg, b };
                        for (int c = 0; c < 3; c++) { int x = x0 + c * (w / 3), y = (int)((1 - v[c]) * (h - 1)); if (x < w && y >= 0 && y < h) colAcc[(y * w + x) * 3 + c]++; }
                    }
                    else if (Kind == 3)
                    {
                        double cb = -0.1146 * r - 0.3854 * gg + 0.5 * b, cr = 0.5 * r - 0.4542 * gg - 0.0458 * b;
                        int s = Math.Min(w, h);
                        plot((int)(w / 2 + cb * s * 0.95), (int)(h / 2 - cr * s * 0.95), 0);
                    }
                }
                if (Kind == 4)
                {
                    var hist = new int[3, 256];
                    for (int i = 0; i < W * H; i += step) for (int c = 0; c < 3; c++) hist[c, Data[i * 3 + c] >> 8]++;
                    int mx = 1; for (int c = 0; c < 3; c++) for (int k = 1; k < 255; k++) mx = Math.Max(mx, hist[c, k]);
                    Color[] cols = { Color.FromArgb(120, 255, 70, 70), Color.FromArgb(120, 70, 255, 90), Color.FromArgb(120, 80, 140, 255) };
                    for (int c = 0; c < 3; c++)
                        using (var pen = new Pen(cols[c]))
                            for (int k = 0; k < 256; k++) { int x = k * w / 256, hh = (int)(Math.Min(1.0, hist[c, k] / (double)mx) * (h - 2)); g.DrawLine(pen, x, h - 1, x, h - 1 - hh); }
                    return;
                }
                var bd = img.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                var px32 = new int[w * h];
                int peak = Math.Max(4, step * 6);
                for (int i = 0; i < w * h; i++)
                {
                    if (Kind == 2)
                    {
                        int R = Math.Min(255, colAcc[i * 3] * 255 / peak), G = Math.Min(255, colAcc[i * 3 + 1] * 255 / peak), B = Math.Min(255, colAcc[i * 3 + 2] * 255 / peak);
                        if (R + G + B > 0) px32[i] = (255 << 24) | (R << 16) | (G << 8) | B;
                    }
                    else if (acc[i] > 0) { int v = Math.Min(255, 40 + acc[i] * 215 / peak); px32[i] = (255 << 24) | ((v * 6 / 10) << 16) | (v << 8) | (v * 7 / 10); }
                }
                Marshal.Copy(px32, 0, bd.Scan0, px32.Length);
                img.UnlockBits(bd);
                g.DrawImage(img, 0, 0);
                img.Dispose();
                if (Kind == 0 || Kind == 2) foreach (var lv in new[] { 0, 25, 50, 75, 100 }) { int y = (int)((1 - lv / 100.0) * (h - 1)); g.DrawLine(grid, 0, y, w, y); TextRenderer.DrawText(g, lv + "%", f, new Point(2, Math.Max(0, y - 12)), Theme.Muted); }
                if (Kind == 1) foreach (var n in new[] { 0.1, 1, 10, 100, 203, 1000, 4000, 10000 }) { int y = (int)((1 - Math.Log10(n / 0.1) / 5.0) * (h - 1)); g.DrawLine(grid, 0, y, w, y); TextRenderer.DrawText(g, n + " nits", f, new Point(2, Math.Max(0, y - 12)), n == 203 ? Theme.Cyan : Theme.Muted); }
                if (Kind == 3) { int s = Math.Min(w, h); g.DrawEllipse(grid, w / 2 - s * 0.45f, h / 2 - s * 0.45f, s * 0.9f, s * 0.9f); g.DrawLine(grid, w / 2, 0, w / 2, h); g.DrawLine(grid, 0, h / 2, w, h / 2); }
            }
        }
    }

    /// 4.1 Color Studio: up to four grades (A-D) compared on the same frame before the export.
    public class ColorStudioForm : Form
    {
        public GradeSettings[] Versions;
        public int Current;
        public bool ApplyToConversion;
        readonly Job job;
        readonly GradePreview preview = new GradePreview { Dock = DockStyle.Fill };
        readonly GradeScope scope = new GradeScope { Dock = DockStyle.Fill };
        readonly Label status;
        readonly TrackBar time;
        readonly FlatBtn[] vbtn = new FlatBtn[4];
        readonly ComboBox cbCompare, cbOverlay, cbScope;
        readonly List<Action> reloaders = new List<Action>();
        readonly System.Windows.Forms.Timer debounce;
        volatile bool dirty = true, busy;
        int pw = 960, ph = 540;
        readonly Panel tabsHost;
        readonly List<Panel> tabs = new List<Panel>();
        readonly List<FlatBtn> tabBtns = new List<FlatBtn>();

        GradeSettings G { get { return Versions[Current]; } }

        public ColorStudioForm(Job job, GradeSettings[] versions, int current)
        {
            this.job = job;
            Versions = versions.Select(v => v.Clone()).ToArray();
            Current = Math.Max(0, Math.Min(3, current));
            foreach (var v in Versions) v.Enabled = true;
            Text = "FFmpeg Forge Lite" + " — Color Studio";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(1480), Theme.S(940)); MinimumSize = new Size(Theme.S(1100), Theme.S(700));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            if (job.Width > 0 && job.Height > 0) { ph = Math.Max(2, (int)Math.Round(pw * (double)job.Height / job.Width / 2) * 2); if (ph > 720) { ph = 720; pw = Math.Max(2, (int)Math.Round(720.0 * job.Width / job.Height / 2) * 2); } }

            // ---- right: tools
            var right = new Panel { Dock = DockStyle.Right, Width = Theme.S(500), BackColor = Theme.Panel, Padding = new Padding(Theme.S(12)) };
            var tabBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(72), BackColor = Theme.Panel, WrapContents = true };
            tabsHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel, AutoScroll = true };
            right.Controls.Add(tabsHost); right.Controls.Add(tabBar);
            foreach (var t in new[] { "Wheels", "Curves", "HSL", "LUT Studio", "Colour mgmt / ACES", "Match & HDR" })
            {
                var b = new FlatBtn(t) { Width = Theme.S(t.Length > 10 ? 150 : 100), Height = Theme.S(30), Margin = new Padding(0, 0, Theme.S(6), Theme.S(6)) };
                int idx = tabBtns.Count; b.Click += (s, e) => ShowTab(idx);
                tabBtns.Add(b); tabBar.Controls.Add(b);
                var p = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel, AutoScroll = true, Visible = false };
                tabs.Add(p); tabsHost.Controls.Add(p);
            }
            BuildWheels(tabs[0]); BuildCurves(tabs[1]); BuildHsl(tabs[2]); BuildLut(tabs[3]); BuildCm(tabs[4]); BuildMatch(tabs[5]);

            // ---- bottom: time, versions, compare, overlay
            var bar = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(96), BackColor = Theme.Side, Padding = new Padding(Theme.S(12), Theme.S(6), Theme.S(12), Theme.S(6)) };
            time = new TrackBar { Dock = DockStyle.Top, Minimum = 0, Maximum = 1000, Value = 300, TickStyle = TickStyle.None, Height = Theme.S(28), BackColor = Theme.Side };
            time.ValueChanged += (s, e) => Dirty();
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Side, WrapContents = false };
            row.Controls.Add(new Label { Text = "Grade", AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, Theme.S(10), Theme.S(6), 0) });
            for (int i = 0; i < 4; i++)
            {
                int k = i;
                vbtn[i] = new FlatBtn(((char)('A' + i)).ToString()) { Width = Theme.S(40), Height = Theme.S(32), Margin = new Padding(0, Theme.S(2), Theme.S(4), 0) };
                vbtn[i].Click += (s, e) => { Current = k; ReloadAll(); Dirty(); };
                row.Controls.Add(vbtn[i]);
            }
            var bCopy = new FlatBtn("Copy to…") { Width = Theme.S(90), Height = Theme.S(32), Margin = new Padding(Theme.S(4), Theme.S(2), Theme.S(16), 0) };
            bCopy.Click += (s, e) =>
            {
                var m = new ContextMenuStrip { BackColor = Theme.Card, ForeColor = Theme.Text, ShowImageMargin = false };
                for (int i = 0; i < 4; i++) { int k = i; if (k != Current) m.Items.Add("Copy grade " + (char)('A' + Current) + " to " + (char)('A' + k), null, (s2, e2) => { Versions[k] = G.Clone(); Versions[k].Name = ((char)('A' + k)).ToString(); Dirty(); }); }
                m.Items.Add("Reset grade " + (char)('A' + Current), null, (s2, e2) => { Versions[Current] = new GradeSettings { Enabled = true, Name = ((char)('A' + Current)).ToString() }; ReloadAll(); Dirty(); });
                m.Show(bCopy, new Point(0, -m.PreferredSize.Height));
            };
            row.Controls.Add(bCopy);
            cbCompare = Dd(row, "Compare", "Single", "Original | grade", "Grade A | current", "All grades (2×2)");
            cbOverlay = Dd(row, "Overlay", "None", "False colour (exposure)", "Gamut warning");
            cbScope = Dd(row, "Scope", "Waveform (%)", "Waveform (nits)", "RGB parade", "Vectorscope", "Histogram");
            cbCompare.SelectedIndexChanged += (s, e) => Dirty(); cbOverlay.SelectedIndexChanged += (s, e) => Dirty();
            cbScope.SelectedIndexChanged += (s, e) => { scope.Kind = cbScope.SelectedIndex; scope.Invalidate(); };
            bar.Controls.Add(row); bar.Controls.Add(time);

            // ---- footer
            var foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(56), BackColor = Theme.Side, Padding = new Padding(Theme.S(12), Theme.S(10), Theme.S(12), Theme.S(10)) };
            status = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft };
            var bOk = new FlatBtn("Apply to conversion") { Dock = DockStyle.Right, Width = Theme.S(170), Primary = true };
            var bCancel = new FlatBtn("Cancel") { Dock = DockStyle.Right, Width = Theme.S(110) };
            var bLut = new FlatBtn("Export as LUT…") { Dock = DockStyle.Right, Width = Theme.S(150) };
            var gap1 = new Panel { Dock = DockStyle.Right, Width = Theme.S(8), BackColor = Theme.Side }; var gap2 = new Panel { Dock = DockStyle.Right, Width = Theme.S(8), BackColor = Theme.Side };
            foot.Controls.Add(status); foot.Controls.Add(bLut); foot.Controls.Add(gap2); foot.Controls.Add(bCancel); foot.Controls.Add(gap1); foot.Controls.Add(bOk);
            bOk.Click += (s, e) => {
                var answer=MessageBox.Show(this,"Apply grade "+G.Name+" to the conversion queue?\nProduction: tagged Rec.709 SDR 8-bit (wheels, curves, HSL and LUT), or progressive 10-bit HEVC/AV1/FFV1 (wheels, curves and LUT only). Rec.709 to/from Rec.2020 SDR (BT.709 transfer): standalone tagged progressive 8/10-bit conversion at native size/rate. PQ/HLG to Rec.709: Hable tone mapping, native 10-bit MKV; uniform static PQ metadata supported, dynamic HDR refused. HDR source/output validation required. Built-in ACES (Hill approximation): tagged progressive Rec.709 at native size/rate, wheels/curves only. Official ACES 1.3 Studio config uses the same restricted grade route and optional OCIO 2.4.2. Pinned local OCIO Rec.709 input/output or supported Rec.709 SDR display/view: wheels/curves only. Other OCIO/HDR transforms remain preview-only.\nYes = enable; No = keep for preview only.","Color Studio",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Information);
                if(answer==DialogResult.Cancel)return;
                if(answer==DialogResult.Yes&&G.OcioOn&&ColorTools.ExternalConfig(G.OcioConfig)){MessageBox.Show(this,"Local OCIO configs are preview/LUT-export only. Export a LUT and select the correct output signal before conversion.","Color Studio",MessageBoxButtons.OK,MessageBoxIcon.Information);return;}
                ApplyToConversion=answer==DialogResult.Yes;DialogResult=DialogResult.OK;Close();
            };
            bCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            bLut.Click += (s, e) => ExportLut();

            // ---- centre: preview + scope
            var centre = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black };
            var scopeHost = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(230), BackColor = Theme.Bg, Padding = new Padding(0, Theme.S(4), 0, 0) };
            scopeHost.Controls.Add(scope);
            centre.Controls.Add(preview); centre.Controls.Add(scopeHost);
            Controls.Add(centre); Controls.Add(right); Controls.Add(bar); Controls.Add(foot);
            ShowTab(0); ReloadAll();
            debounce = new System.Windows.Forms.Timer { Interval = 250 };
            debounce.Tick += (s, e) => { if (dirty && !busy) Render(); };
            debounce.Start();
            FormClosed += (s, e) => { debounce.Stop(); debounce.Dispose(); foreach (var img in preview.Images.Distinct()) if (img != null) img.Dispose(); };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this); }

        ComboBox Dd(Control host, string label, params string[] items)
        {
            host.Controls.Add(new Label { Text = label, AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(Theme.S(8), Theme.S(10), Theme.S(4), 0) });
            var c = new DarkCombo { DropDownStyle = ComboBoxStyle.DropDownList, Width = Theme.S(170), BackColor = Theme.Card, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, Theme.S(6), 0, 0) };
            c.Items.AddRange(items); c.SelectedIndex = 0; host.Controls.Add(c); return c;
        }

        void ShowTab(int i) { for (int k = 0; k < tabs.Count; k++) { tabs[k].Visible = k == i; tabBtns[k].Toggled = k == i; } }
        void Dirty() { dirty = true; for (int i = 0; i < 4; i++) vbtn[i].Toggled = i == Current; }
        void ReloadAll() { foreach (var r in reloaders) r(); Dirty(); }

        Label Head(Control p, string t)
        {
            var l = new Label { Text = t, Dock = DockStyle.Top, Height = Theme.S(28), ForeColor = Theme.Text, Font = new Font("Segoe UI Semibold", 10.5f), TextAlign = ContentAlignment.BottomLeft };
            p.Controls.Add(l); l.BringToFront(); return l;
        }
        Label Note(Control p, string t)
        {
            int h = TextRenderer.MeasureText(t, Font, new Size(Theme.S(450), 0), TextFormatFlags.WordBreak).Height + Theme.S(12);
            var l = new Label { Text = t, Dock = DockStyle.Top, AutoSize = false, Height = h, ForeColor = Theme.Muted, Padding = new Padding(0, Theme.S(4), 0, Theme.S(6)) };
            p.Controls.Add(l); l.BringToFront(); return l;
        }
        T Add<T>(Control p, T c) where T : Control { c.Dock = DockStyle.Top; p.Controls.Add(c); c.BringToFront(); return c; }

        void BuildWheels(Panel p)
        {
            Head(p, "Color Wheels — Lift, Gamma, Gain, Offset");
            Note(p, "Drag a wheel's centre to push the shadows / mid-tones / highlights / whole picture towards a colour; the slider sets the level. Double-click resets.");
            var grid = Add(p, new TableLayoutPanel { ColumnCount = 2, RowCount = 2, Height = Theme.S(440), BackColor = Theme.Panel });
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            string[] names = { "Lift", "Gamma", "Gain", "Offset" }; double[] ranges = { 0.35, 0.35, 0.35, 0.25 };
            for (int i = 0; i < 4; i++)
            {
                int k = i;
                var w = new ColorWheel(names[i], ranges[i], G.Wheels[i]) { Dock = DockStyle.Fill, Margin = new Padding(Theme.S(4)) };
                w.Changed += (s, e) => Dirty();
                reloaders.Add(() => { w.Value = G.Wheels[k]; w.Reload(); });
                grid.Controls.Add(w, i % 2, i / 2);
            }
            var sat = Add(p, new MiniSlider("Saturation", 0, 2, 1) { Format = x => (x * 100).ToString("0") + " %" });
            var con = Add(p, new MiniSlider("Contrast", 0.5, 1.5, 1) { Format = x => (x * 100).ToString("0") + " %" });
            var tmp = Add(p, new MiniSlider("Temperature (cool ↔ warm)", -1, 1, 0));
            sat.Changed += (s, e) => { G.Saturation = sat.Value; Dirty(); }; con.Changed += (s, e) => { G.Contrast = con.Value; Dirty(); }; tmp.Changed += (s, e) => { G.Temperature = tmp.Value; Dirty(); };
            reloaders.Add(() => { sat.Value = G.Saturation; con.Value = G.Contrast; tmp.Value = G.Temperature; });
        }

        void BuildCurves(Panel p)
        {
            Head(p, "RGB Curves");
            Note(p, "Click to add a point, drag it, right-click to remove it. Master acts on the three channels.");
            var ed = new CurveEditor();
            var chs = Add(p, new FlowLayoutPanel { Height = Theme.S(40), BackColor = Theme.Panel });
            var btns = new List<FlatBtn>();
            string[] cn = { "Master", "Red", "Green", "Blue" };
            for (int i = 0; i < 4; i++)
            {
                int k = i; var b = new FlatBtn(cn[i]) { Width = Theme.S(82), Height = Theme.S(30), Margin = new Padding(0, 0, Theme.S(6), 0), Toggled = i == 0 };
                b.Click += (s, e) => { ed.Channel = k; foreach (var x in btns) x.Toggled = x == b; ed.Invalidate(); };
                btns.Add(b); chs.Controls.Add(b);
            }
            Add(p, ed);
            var reset = Add(p, new FlatBtn("Reset this curve") { Height = Theme.S(32) });
            reset.Click += (s, e) => ed.ResetChannel();
            ed.Changed += (s, e) => { G.CurveM = CurveEditor.ToFfmpeg(ed.Pts[0]); G.CurveR = CurveEditor.ToFfmpeg(ed.Pts[1]); G.CurveG = CurveEditor.ToFfmpeg(ed.Pts[2]); G.CurveB = CurveEditor.ToFfmpeg(ed.Pts[3]); Dirty(); };
            reloaders.Add(() => { ed.Pts[0].Clear(); ed.Pts[0].AddRange(CurveEditor.FromFfmpeg(G.CurveM)); ed.Pts[1].Clear(); ed.Pts[1].AddRange(CurveEditor.FromFfmpeg(G.CurveR)); ed.Pts[2].Clear(); ed.Pts[2].AddRange(CurveEditor.FromFfmpeg(G.CurveG)); ed.Pts[3].Clear(); ed.Pts[3].AddRange(CurveEditor.FromFfmpeg(G.CurveB)); ed.Invalidate(); });
        }

        void BuildHsl(Panel p)
        {
            Head(p, "HSL Curves — selective colour");
            Note(p, "Change the hue, saturation and lightness of one range of colours only (FFmpeg huesaturation).");
            for (int i = 0; i < 6; i++)
            {
                int k = i;
                Add(p, new Label { Text = ColorGrade.BandNames[i], Height = Theme.S(22), ForeColor = Theme.Cyan, TextAlign = ContentAlignment.BottomLeft });
                var row = Add(p, new TableLayoutPanel { ColumnCount = 3, Height = Theme.S(38), BackColor = Theme.Panel });
                for (int c = 0; c < 3; c++) row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
                var hs = new MiniSlider("Hue", -60, 60, 0) { Dock = DockStyle.Fill, Format = x => x.ToString("+0;-0;0") + "°" };
                var ss = new MiniSlider("Saturation", -1, 1, 0) { Dock = DockStyle.Fill };
                var ls = new MiniSlider("Lightness", -1, 1, 0) { Dock = DockStyle.Fill };
                row.Controls.Add(hs, 0, 0); row.Controls.Add(ss, 1, 0); row.Controls.Add(ls, 2, 0);
                hs.Changed += (s, e) => { G.Hsl[k][0] = hs.Value; Dirty(); }; ss.Changed += (s, e) => { G.Hsl[k][1] = ss.Value; Dirty(); }; ls.Changed += (s, e) => { G.Hsl[k][2] = ls.Value; Dirty(); };
                reloaders.Add(() => { hs.Value = G.Hsl[k][0]; ss.Value = G.Hsl[k][1]; ls.Value = G.Hsl[k][2]; });
            }
        }

        void BuildLut(Panel p)
        {
            Head(p, "LUT Studio");
            Note(p, "Import a 3D LUT (.cube, .3dl, .dat, .m3d, .csp) applied after the wheels / curves, preview it on the frame and compare it in grades A-D. \"Export as LUT…\" bakes the whole current grade into a 64³ .cube for other software.");
            var lbl = Add(p, new Label { Height = Theme.S(30), ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true });
            var row = Add(p, new FlowLayoutPanel { Height = Theme.S(44), BackColor = Theme.Panel });
            var bImp = new FlatBtn("Import LUT…") { Width = Theme.S(130), Height = Theme.S(32), Primary = true };
            var bRem = new FlatBtn("Remove") { Width = Theme.S(100), Height = Theme.S(32) };
            var bExp = new FlatBtn("Export grade as LUT…") { Width = Theme.S(190), Height = Theme.S(32) };
            row.Controls.Add(bImp); row.Controls.Add(bRem); row.Controls.Add(bExp);
            bImp.Click += (s, e) => { using (var d = new OpenFileDialog { Filter = "3D LUT (*.cube;*.3dl;*.dat;*.m3d;*.csp)|*.cube;*.3dl;*.dat;*.m3d;*.csp|All files|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) { G.Lut = d.FileName; ReloadAll(); } };
            bRem.Click += (s, e) => { G.Lut = null; ReloadAll(); };
            bExp.Click += (s, e) => ExportLut();
            reloaders.Add(() => lbl.Text = string.IsNullOrEmpty(G.Lut) ? "No LUT" : "LUT: " + Path.GetFileName(G.Lut));
        }

        ComboBox Combo(Control p, string label, string[] items)
        {
            Add(p, new Label { Text = label, Height = Theme.S(22), ForeColor = Theme.Muted, TextAlign = ContentAlignment.BottomLeft });
            var c = Add(p, new DarkCombo { DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Theme.Card, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat });
            c.Items.AddRange(items); return c;
        }

        void BuildCm(Panel p)
        {
            Head(p, "Colour management");
            Note(p, "Convert between colour spaces around the grade (FFmpeg zscale). HDR to SDR is tone mapped.");
            var cin = Combo(p, "Input (the file)", ColorGrade.SpaceNames);
            var cout = Combo(p, "Output (the export)", ColorGrade.SpaceNames);
            cin.SelectedIndexChanged += (s, e) => { G.CmIn = ColorGrade.SpaceKeys[Math.Max(0, cin.SelectedIndex)]; Dirty(); };
            cout.SelectedIndexChanged += (s, e) => { G.CmOut = ColorGrade.SpaceKeys[Math.Max(0, cout.SelectedIndex)]; Dirty(); };
            Head(p, "ACES — cinema workflow");
            Note(p, "Grade in ACEScct, then the ACES 1.x look (RRT) and the Rec.709 output transform (ODT). Built-in: display-referred Rec.709 gamma 2.4 to ACEScct, RRT/ODT approximated by Stephen Hill's fit (not official ACES). OpenColorIO: official ACES studio config transforms, optional Tools environment.");
            var aces = Combo(p, "ACES", new[] { "Off", "ACES — built in (Rec.709 in / out)", "ACES — OpenColorIO studio config (Rec.709 in / out)" });
            aces.SelectedIndexChanged += (s, e) => { G.Aces = aces.SelectedIndex; Dirty(); };
            Head(p, "OpenColorIO");
            Note(p, "Pinned ACES 1.3 Studio config: 65³ LUT preview; production supports Rec.1886 Rec.709 input and output or its ACES 1.0 SDR Video / Un-tone-mapped views. Install local OCIO 2.4.2. Self-contained local .ocio files support preview and LUT export; external resource transforms and automatic production signal tagging are not enabled.");
            var chk = Add(p, new CheckBox { Text = "Use an OpenColorIO transform", ForeColor = Theme.Text, Height = Theme.S(26) });
            var cfgRow = Add(p, new FlowLayoutPanel { Height = Theme.S(42), BackColor = Theme.Panel });
            var bStudio = new FlatBtn("ACES studio config") { Width = Theme.S(160), Height = Theme.S(32) };
            var bFile = new FlatBtn("Config file…") { Width = Theme.S(120), Height = Theme.S(32) };
            var cfgLbl = new Label { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(Theme.S(6), Theme.S(9), 0, 0) };
            cfgRow.Controls.Add(bStudio); cfgRow.Controls.Add(bFile); cfgRow.Controls.Add(cfgLbl);
            var oin = Combo(p, "Input colour space", new string[0]);
            var oout = Combo(p, "Output colour space or display / view", new string[0]);
            Action load = () =>
            {
                oin.Items.Clear(); oout.Items.Clear();
                if (string.IsNullOrEmpty(G.OcioConfig)) { cfgLbl.Text = "no config"; return; }
                cfgLbl.Text = G.OcioConfig.StartsWith("ocio://") ? G.OcioConfig : Path.GetFileName(G.OcioConfig);
                string err; var l = ColorTools.List(G.OcioConfig, out err);
                if (l == null) { status.Text = err; return; }
                foreach (var x in l) { if (x.StartsWith("cs:")) { oin.Items.Add(x.Substring(3)); oout.Items.Add(x.Substring(3)); } else if (x.StartsWith("dv:")) oout.Items.Add("Display: " + x.Substring(3).Replace("|", " / ")); }
                if (G.OcioIn != null) oin.SelectedItem = G.OcioIn;
                string sel = G.OcioOut ?? (G.OcioDisplay != null ? "Display: " + G.OcioDisplay + " / " + G.OcioView : null);
                if (sel != null) oout.SelectedItem = sel;
            };
            bStudio.Click += (s, e) => { G.OcioConfig = ColorTools.StudioConfig; load(); };
            bFile.Click += (s,e)=>{
                using(var d=new OpenFileDialog{Filter="OpenColorIO configuration (*.ocio)|*.ocio"})if(d.ShowDialog(this)==DialogResult.OK){
                    string err;var entries=ColorTools.List(d.FileName,out err);if(entries==null){status.Text=err;return;}
                    G.OcioConfig=d.FileName;G.OcioIn=G.OcioOut=G.OcioDisplay=G.OcioView=null;load();Dirty();
                }
            };

            chk.CheckedChanged += (s, e) => { G.OcioOn = chk.Checked; if (chk.Checked && !ColorTools.OcioReady) status.Text = "OpenColorIO is not installed in the optional Tools environment."; Dirty(); };
            oin.SelectedIndexChanged += (s, e) => { G.OcioIn = oin.SelectedItem as string; Dirty(); };
            oout.SelectedIndexChanged += (s, e) =>
            {
                string v = oout.SelectedItem as string; if (v == null) return;
                if (v.StartsWith("Display: ")) { var dv = v.Substring(9).Split(new[] { " / " }, StringSplitOptions.None); G.OcioOut = null; G.OcioDisplay = dv[0]; G.OcioView = dv.Length > 1 ? dv[1] : null; }
                else { G.OcioOut = v; G.OcioDisplay = G.OcioView = null; }
                Dirty();
            };
            reloaders.Add(() =>
            {
                cin.SelectedIndex = Math.Max(0, Array.IndexOf(ColorGrade.SpaceKeys, G.CmIn)); cout.SelectedIndex = Math.Max(0, Array.IndexOf(ColorGrade.SpaceKeys, G.CmOut));
                aces.SelectedIndex = Math.Max(0, Math.Min(2, G.Aces)); chk.Checked = G.OcioOn;
                if (ColorTools.OcioReady) load(); else cfgLbl.Text = "OpenColorIO not installed";
            });
        }

        void BuildMatch(Panel p)
        {
            Head(p, "Auto Color Match");
            Note(p, "Harmonise the colours of this video with a reference (another video or a picture): mean and contrast of every Lab channel are matched (Reinhard transfer), as a LUT placed before the grade.");
            var row = Add(p, new FlowLayoutPanel { Height = Theme.S(44), BackColor = Theme.Panel });
            var bRef = new FlatBtn("Match to a reference…") { Width = Theme.S(190), Height = Theme.S(32), Primary = true };
            var bClear = new FlatBtn("Remove the match") { Width = Theme.S(150), Height = Theme.S(32) };
            row.Controls.Add(bRef); row.Controls.Add(bClear);
            var lbl = Add(p, new Label { Height = Theme.S(26), ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft });
            bRef.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Filter = Formats.OpenDialogFilter() })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    status.Text = "Measuring the colours…"; Application.DoEvents();
                    var rj = new Job { Path = d.FileName }; Runner.Probe(rj);
                    string err;
                    var rs = ColorGrade.Measure(d.FileName, rj.Kind == MediaKind.Video ? rj.Duration : 0, 6, out err);
                    var ss = ColorGrade.Measure(job.Path, job.Duration, 6, out err);
                    if (rs == null || ss == null) { status.Text = "Auto Color Match: " + err; return; }
                    G.MatchLut = ColorGrade.MatchLut(ss, rs, Path.GetFileNameWithoutExtension(job.Path));
                    status.Text = "Colours matched to " + Path.GetFileName(d.FileName) + "."; ReloadAll();
                }
            };
            bClear.Click += (s, e) => { G.MatchLut = null; ReloadAll(); };
            reloaders.Add(() => lbl.Text = string.IsNullOrEmpty(G.MatchLut) ? "No colour match" : "Colour match active");
            Head(p, "HDR — MaxCLL / MaxFALL");
            Note(p, "Measures the brightest pixel (MaxCLL) and the brightest frame average (MaxFALL) in nits on 60 frames of an HDR10 / HLG video. Sampled estimates, not a full-source measurement. Write into software HEVC MKV for unchanged PQ sources; HLG is measurement only.");
            var bMeas = Add(p, new FlatBtn("Measure this video") { Height = Theme.S(32) });
            var hdrLbl = Add(p, new Label { Height = Theme.S(26), ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft });
            var chkWrite = Add(p, new CheckBox { Enabled = job.ColorTransfer=="smpte2084", Text = "Write MaxCLL / MaxFALL into H.265 encodes", ForeColor = Theme.Text, Height = Theme.S(26) });
            bMeas.Click += (s, e) =>
            {
                var measuredGrade = G; hdrLbl.Text = "Measuring…";
                new Thread(() =>
                {
                    int cll, fall; string err;
                    bool ok = ColorGrade.MeasureHdr(job, 60, () => IsDisposed, pr => { try { BeginInvoke((Action)(() => hdrLbl.Text = "Measuring… " + (int)(pr * 100) + " %")); } catch { } }, out cll, out fall, out err);
                    try { BeginInvoke((Action)(() => { if (ok) { if(job.ColorTransfer=="smpte2084"){measuredGrade.HdrMaxCll=cll;measuredGrade.HdrMaxFall=fall;if(G==measuredGrade)chkWrite.Checked=true;} if(G==measuredGrade)hdrLbl.Text = "MaxCLL " + cll + " nits · MaxFALL " + fall + " nits"; } else hdrLbl.Text = err; })); } catch { }
                }) { IsBackground = true }.Start();
            };
            chkWrite.CheckedChanged += (s, e) => { if (!chkWrite.Checked) { G.HdrMaxCll = 0; G.HdrMaxFall = 0; } };
            reloaders.Add(() => { chkWrite.Checked = G.HdrMaxCll > 0; hdrLbl.Text = G.HdrMaxCll > 0 ? "MaxCLL " + G.HdrMaxCll + " nits · MaxFALL " + G.HdrMaxFall + " nits" : ""; });
            Head(p, "HDR10+ / Dolby Vision");
            Note(p, "Dynamic metadata tools will be integrated separately.");
        }

        void ExportLut()
        {
            using (var d = new SaveFileDialog { Filter = "Cube LUT (*.cube)|*.cube", FileName = Path.GetFileNameWithoutExtension(job.Path) + " - grade " + (char)('A' + Current) + ".cube" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string err; var r = ColorGrade.CreateLut(G, job, d.FileName, out err);
                status.Text = r != null ? "LUT written: " + d.FileName : "LUT: " + err;
            }
        }

        // ------------------------------------------------------------------ rendering
        Bitmap ToBitmap(ushort[] f, string transfer, int overlay)
        {
            var bmp = new Bitmap(pw, ph, PixelFormat.Format32bppRgb);
            var bd = bmp.LockBits(new Rectangle(0, 0, pw, ph), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            var px = new int[pw * ph];
            bool hdr = transfer == "pq" || transfer == "hlg";
            for (int i = 0; i < pw * ph; i++)
            {
                double r = f[i * 3] / 65535.0, g = f[i * 3 + 1] / 65535.0, b = f[i * 3 + 2] / 65535.0;
                int R, G, B;
                if (overlay == 1)
                {
                    double y = (0.2126 * r + 0.7152 * g + 0.0722 * b) * 100;      // IRE-like (% of the signal)
                    Color c = y < 2.5 ? Color.FromArgb(128, 0, 160) : y < 12 ? Color.FromArgb(20, 70, 230) : y < 38 ? Gray(y) : y < 46 ? Color.FromArgb(40, 190, 70) : y < 52 ? Gray(y) : y < 60 ? Color.FromArgb(240, 140, 170) : y < 93 ? Gray(y) : y < 99 ? Color.FromArgb(240, 220, 40) : Color.FromArgb(230, 30, 30);
                    px[i] = c.ToArgb(); continue;
                }
                if (hdr)
                {
                    double n = ColorGrade.Nits(1, transfer);
                    Func<double, double> tm = v => { double l = ColorGrade.Nits(v, transfer) / 100.0; l = l / (1 + l / 4); return Math.Pow(Math.Min(1, l), 1 / 2.2); };
                    r = tm(r); g = tm(g); b = tm(b);
                }
                R = (int)(Math.Min(1, r) * 255); G = (int)(Math.Min(1, g) * 255); B = (int)(Math.Min(1, b) * 255);
                if (overlay == 2)
                {
                    bool bad;
                    if (hdr || job.ColorTransfer != null && (job.ColorTransfer.Contains("2020") || job.ColorTransfer.Contains("2084") || job.ColorTransfer.Contains("b67")))
                    {
                        // Rec.2020 → Rec.709 in linear light: outside [0, 1] = not reproducible on HD displays
                        double lr = Math.Pow(f[i * 3] / 65535.0, 2.4), lg = Math.Pow(f[i * 3 + 1] / 65535.0, 2.4), lb = Math.Pow(f[i * 3 + 2] / 65535.0, 2.4);
                        double r7 = 1.6605 * lr - 0.5876 * lg - 0.0728 * lb, g7 = -0.1246 * lr + 1.1329 * lg - 0.0083 * lb, b7 = -0.0182 * lr - 0.1006 * lg + 1.1187 * lb;
                        bad = r7 < -0.01 || g7 < -0.01 || b7 < -0.01 || r7 > 1.01 || g7 > 1.01 || b7 > 1.01;
                    }
                    else bad = f[i * 3] >= 65000 || f[i * 3 + 1] >= 65000 || f[i * 3 + 2] >= 65000 || (f[i * 3] <= 300 && f[i * 3 + 1] <= 300 && f[i * 3 + 2] <= 300 && false);
                    if (bad) { px[i] = Color.FromArgb(255, 0, 255).ToArgb(); continue; }
                }
                px[i] = (255 << 24) | (R << 16) | (G << 8) | B;
            }
            Marshal.Copy(px, 0, bd.Scan0, px.Length);
            bmp.UnlockBits(bd);
            return bmp;
        }

        static Color Gray(double y) { int v = (int)Math.Max(0, Math.Min(255, y * 2.55 * 0.7)); return Color.FromArgb(v, v, v); }

        void Render()
        {
            dirty = false; busy = true;
            double at = job.Duration > 0 ? job.Duration * time.Value / 1000.0 : 0;
            int mode = cbCompare.SelectedIndex, overlay = cbOverlay.SelectedIndex, cur = Current;
            var vers = Versions.Select(v => v.Clone()).ToArray();
            status.Text = "Rendering grade " + (char)('A' + cur) + "…";
            new Thread(() =>
            {
                var imgs = new Bitmap[4]; var labels = new string[4]; ushort[] data = null; string tr = "sdr", err = null;
                Func<GradeSettings, string, ushort[]> frame = (gs, label) =>
                {
                    string e2 = null; string chain = gs == null ? null : ColorGrade.Chain(gs, job, null, out e2);
                    if (gs != null && chain == null && e2 != null) { err = e2; return null; }
                    if(gs!=null&&gs.Enabled&&ColorProduction.ConversionOnly(gs)&&ColorProduction.SdrSpace(job)!=null&&new[]{"709","2020sdr"}.Contains(gs.CmOut)&&(gs.CmIn=="auto"||gs.CmIn==ColorProduction.SdrSpace(job)))
                        chain=ColorProduction.ManagedChain(job,new ConvSettings{Grade=gs});
                    if(gs!=null&&gs.Enabled&&ColorProduction.ConversionOnly(gs)&&HdrStudioProduction.Tagged(job)&&gs.CmOut=="709"&&(gs.CmIn=="auto"||gs.CmIn==ColorGrade.SourceSpace(job)))
                        chain=ColorProduction.HdrManagedChain(job);
                    chain=ColorGrade.DisplaySdrChain(job,gs,chain);
                    string e3; var f = ColorGrade.Frame(job.Path, at, chain, pw, ph, out e3);
                    if (f == null) err = e3;
                    return f;
                };
                try
                {
                    tr = ColorGrade.TransferOf(job, vers[cur]);
                    data = frame(vers[cur], null);
                    if (data != null) { imgs[0] = ToBitmap(data, tr, overlay); labels[0] = "Grade " + (char)('A' + cur); }
                    if (mode == 1) { var o = frame(null, null); if (o != null) { imgs[1] = ToBitmap(o, ColorGrade.TransferOf(job, null), overlay); labels[1] = "Original"; } }
                    if (mode == 2 && cur != 0) { var o = frame(vers[0], null); if (o != null) { imgs[1] = ToBitmap(o, ColorGrade.TransferOf(job, vers[0]), overlay); labels[1] = "Grade A"; } }
                    if (mode == 3)
                        for (int i = 0; i < 4; i++)
                        {
                            labels[i] = "Grade " + (char)('A' + i) + (i == cur ? " (current)" : "");
                            if (i == cur) { imgs[i] = imgs[0]; continue; }
                            if (vers[i].IsNeutral && i != 0) continue;
                            var o = frame(vers[i], null); if (o != null) imgs[i] = ToBitmap(o, ColorGrade.TransferOf(job, vers[i]), overlay);
                        }
                }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        foreach (var b in preview.Images) if (b != null && !imgs.Contains(b)) b.Dispose();
                        preview.Images = imgs; preview.Labels = labels; preview.Mode = mode == 0 ? 0 : mode == 3 ? 2 : 1;
                        if (mode == 2 && cur == 0) preview.Mode = 0;
                        preview.Invalidate();
                        scope.Data = data; scope.W = pw; scope.H = ph; scope.Transfer = tr; scope.Invalidate();
                        status.Text = err != null ? "⚠ " + err.Split('\n').Last(l => l.Trim().Length > 0 || true) : "Grade " + (char)('A' + cur) + "  ·  " + TimeSpan.FromSeconds(at).ToString(@"hh\:mm\:ss") + (tr != "sdr" ? "  ·  HDR " + tr.ToUpperInvariant() + " (preview tone mapped)" : "");
                        busy = false;
                    }));
                }
                catch { foreach (var img in imgs.Distinct()) if (img != null) img.Dispose(); busy = false; }
            }) { IsBackground = true }.Start();
        }
    }
}
