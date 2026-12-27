using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// Project tree of the Media panel.
    public class ProjectTree : Control
    {
        public class Node { public string Key, Text, Icon; public int Level; public bool Open, Kids; } public Func<List<Node>> Build; public string Sel = "sources"; List<Node> rows = new List<Node>(); public event Action<string> Picked, Toggled; int hover = -1;
        public ProjectTree() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; Dock = DockStyle.Top; Font = new Font("Segoe UI", 9.75f); }
        public void Reload() { rows = Build(); int h = rows.Count * Theme.S(24) + Theme.S(14); if (Height != h) Height = h; Invalidate(); }
        protected override void OnMouseMove(MouseEventArgs e) { int i = (e.Y - Theme.S(4)) / Theme.S(24); if (i != hover) { hover = i; Invalidate(); } } protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { int i = (e.Y - Theme.S(4)) / Theme.S(24); if (i < 0 || i >= rows.Count) return; var n = rows[i]; if (n.Kids && e.X < Theme.S(12 + n.Level * 12 + 18)) { if (Toggled != null) Toggled(n.Key); } else { Sel = n.Key; Invalidate(); if (Picked != null) Picked(n.Key); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias; int rh = Theme.S(24); for (int i = 0; i < rows.Count; i++) { var n = rows[i]; int y = Theme.S(4) + i * rh, x = Theme.S(10 + n.Level * 12); if (n.Key == Sel) using (var b = new SolidBrush(Theme.Selection)) g.FillRectangle(b, Theme.S(4), y, Width - Theme.S(8), rh); else if (i == hover) using (var b = new SolidBrush(Theme.CardHover)) g.FillRectangle(b, Theme.S(4), y, Width - Theme.S(8), rh); float s = Theme.Scale, cy = y + rh / 2f; if (n.Kids) using (var b = new SolidBrush(Theme.Muted)) g.FillPolygon(b, n.Open ? new[] { new PointF(x, cy - 2.5f * s), new PointF(x + 8 * s, cy - 2.5f * s), new PointF(x + 4 * s, cy + 3 * s) } : new[] { new PointF(x + 1.5f * s, cy - 4 * s), new PointF(x + 6.5f * s, cy), new PointF(x + 1.5f * s, cy + 4 * s) }); Icons.Draw(g, n.Icon, new RectangleF(x + Theme.S(16), cy - Theme.S(8), Theme.S(16), Theme.S(16)), n.Key == Sel ? Theme.Cyan : Color.FromArgb(190, 194, 200)); TextRenderer.DrawText(g, n.Text, Font, new Rectangle(x + Theme.S(40), y, Width - x - Theme.S(44), rh), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis); }
            using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        }
    }

    /// Line with a handle (position in the video, volume).
    public class ForgeSeek : Control
    {
        double v; public double Value { get { return v; } set { value = Math.Max(0, Math.Min(1, value)); if (Math.Abs(v - value) < 1e-9) return; v = value; Invalidate(); } } public bool Round; public double In = -1, Out = -1; public event Action<double> Seek; bool drag;
        public ForgeSeek() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; Cursor = Cursors.Hand; } int M { get { return Theme.S(7); } }
        void Go(int x) { Value = (x - M) / (double)Math.Max(1, Width - 2 * M); if (Seek != null) Seek(v); } protected override void OnMouseDown(MouseEventArgs e) { drag = true; Go(e.X); } protected override void OnMouseMove(MouseEventArgs e) { if (drag) Go(e.X); } protected override void OnMouseUp(MouseEventArgs e) { drag = false; } public bool Dragging { get { return drag; } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias; float s = Theme.Scale, w = Width - 2 * M, cy = Height / 2f; using (var b = new SolidBrush(Color.FromArgb(82, 85, 91))) g.FillRectangle(b, M, cy - 1.7f * s, w, 3.4f * s); if (In >= 0 || Out >= 0) using (var b = new SolidBrush(Color.FromArgb(150, 118, 70))) g.FillRectangle(b, M + (float)(Math.Max(0, In) * w), cy - 1.7f * s, (float)(((Out >= 0 ? Out : 1) - Math.Max(0, In)) * w), 3.4f * s); float x = M + (float)(v * w); if (!Enabled) return; using (var b = new SolidBrush(Round ? Color.FromArgb(225, 227, 231) : Theme.Cyan)) { if (Round) { g.FillRectangle(b, M, cy - 1.7f * s, x - M, 3.4f * s); g.FillEllipse(b, x - 5 * s, cy - 6 * s, 10 * s, 12 * s); } else { g.FillRectangle(b, M, cy - 1 * s, x - M, 2 * s); using (var p = Theme.Round(new RectangleF(x - 4 * s, cy - 8.5f * s, 8 * s, 17 * s), 3 * s)) g.FillPath(b, p); } }
        }
    }

    /// Timeline of the selected file: ruler, picture track, sound track, playhead, In / Out points.
    public class JobTimeline : Control
    {
        public Job Job; public double Pos, Fps = 25, View0, Zoom = 1; public Image Thumb; public float[] Wave; public string Tool = "cursor"; public bool LockV, LockA, HideV, MuteA; public event Action<double> Seek; public event Action Changed, Switched; string drag; double d0; readonly Dictionary<string, RectangleF> z = new Dictionary<string, RectangleF>();
        public JobTimeline() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; }
        public static string Tc(double t, double fps) { if (fps <= 0) fps = 25; int r = Math.Max(1, (int)Math.Round(fps)); long f = (long)Math.Floor(t * fps + 1e-4), s = f / r; return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}:{3:00}", s / 3600, s / 60 % 60, s % 60, f % r); }
        float X0 { get { return Theme.S(234); } } float W { get { return Math.Max(10, Width - X0 - Theme.S(30)); } } double Dur { get { return Job == null ? 12 : Math.Max(0.04, Job.Duration); } } double Span { get { return Dur / Zoom; } } float X(double t) { return X0 + (float)((t - View0) / Span * W); } double T(float x) { return Math.Max(0, Math.Min(Dur, View0 + (x - X0) / W * Span)); }
        public void SetZoom(double k) { Zoom = Math.Max(1, Math.Min(200, k)); View0 = Math.Max(0, Math.Min(Dur - Span, Pos - Span / 2)); Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { if ((ModifierKeys & Keys.Control) != 0 || Zoom == 1) SetZoom(Zoom * (e.Delta > 0 ? 1.3 : 1 / 1.3)); else { View0 = Math.Max(0, Math.Min(Dur - Span, View0 - Math.Sign(e.Delta) * Span / 8)); Invalidate(); } }
        bool Editable { get { return Job != null && Job.Duration > 0 && !(LockV && LockA); } }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus(); foreach (var k in z) if (k.Value.Contains(e.Location)) { if (k.Key == "lv") LockV = !LockV; else if (k.Key == "la") LockA = !LockA; else if (k.Key == "hv") HideV = !HideV; else MuteA = !MuteA; Invalidate(); if (Switched != null) Switched(); return; } if (Job == null || e.X < X0 - Theme.S(6)) return; double t = T(e.X); float xi = X(Job.InPoint >= 0 ? Job.InPoint : 0), xo = X(Job.OutPoint > 0 ? Job.OutPoint : Dur); bool tr = e.Y > Theme.S(24);
            if (tr && Editable && Math.Abs(e.X - xi) < Theme.S(6)) drag = "in"; else if (tr && Editable && Math.Abs(e.X - xo) < Theme.S(6)) drag = "out"; else if (tr && Editable && Tool == "range") { drag = "range"; d0 = t; Job.InPoint = t; Job.OutPoint = Math.Min(Dur, t + 0.04); } else if (tr && Editable && Tool == "razor") { double a = Job.InPoint >= 0 ? Job.InPoint : 0, b = Job.OutPoint > 0 ? Job.OutPoint : Dur; if (t - a < b - t) Job.InPoint = t; else Job.OutPoint = t; Fire(); return; } else { drag = "pos"; Go(t); } OnMouseMove(e);
        }
        void Go(double t) { Pos = t; Invalidate(); if (Seek != null) Seek(t); } void Fire() { if (Job.InPoint <= 0.001) Job.InPoint = -1; if (Job.OutPoint >= Dur - 0.001) Job.OutPoint = -1; Invalidate(); if (Changed != null) Changed(); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Job != null && drag == null) { float xi = X(Job.InPoint >= 0 ? Job.InPoint : 0), xo = X(Job.OutPoint > 0 ? Job.OutPoint : Dur); Cursor = z.Values.Any(r => r.Contains(e.Location)) ? Cursors.Hand : e.Y > Theme.S(24) && Editable && (Math.Abs(e.X - xi) < Theme.S(6) || Math.Abs(e.X - xo) < Theme.S(6)) ? Cursors.SizeWE : e.X >= X0 && Tool != "cursor" ? Cursors.Cross : Cursors.Default; } if (drag == null || Job == null) return; double t = T(e.X), a = Job.InPoint >= 0 ? Job.InPoint : 0, b = Job.OutPoint > 0 ? Job.OutPoint : Dur;
            if (drag == "pos") Go(t); else { if (drag == "in") Job.InPoint = Math.Min(t, b - 0.04); else if (drag == "out") Job.OutPoint = Math.Max(t, a + 0.04); else { Job.InPoint = Math.Min(d0, t); Job.OutPoint = Math.Max(Math.Max(d0, t), Job.InPoint + 0.04); } Invalidate(); }
        }
        protected override void OnMouseUp(MouseEventArgs e) { string d = drag; drag = null; if (Job != null && d != null && d != "pos") Fire(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias; float s = Theme.Scale; int top = Theme.S(26), gap = Theme.S(5), th = Math.Max(Theme.S(24), Math.Min(Theme.S(64), (Height - top - gap - Theme.S(8)) / 2)); z.Clear(); var nop = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            using (var f = new Font("Segoe UI", 8.5f)) using (var fb = new Font("Segoe UI Semibold", 9.5f)) using (var tick = new Pen(Color.FromArgb(92, 95, 101)))
            {
                double[] st = { 0.04, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1200, 1800, 3600, 7200 }; double step = st.FirstOrDefault(q => q / Span * W > 104 * s); if (step == 0) step = Span; float lastR = -1000; for (double t = Math.Floor(View0 / step) * step; t <= View0 + Span + 1e-6; t += step) { float x = X(t); if (x < X0 - 1) continue; g.DrawLine(tick, x, top - 8 * s, x, top); string c = Tc(t, Fps); int tw = TextRenderer.MeasureText(g, c, f, Size.Empty, nop).Width; int lx = (int)Math.Min(Width - tw - 4 * s, x + (t == 0 ? 10 * s : -tw / 2f)); if (lx > lastR + 6 * s || t == 0) { TextRenderer.DrawText(g, c, f, new Point(lx, 0), Color.FromArgb(200, 203, 208), nop); lastR = lx + tw; } for (int k = 1; k < 5; k++) { float xx = X(t + step * k / 5); if (xx < X0 + W) g.DrawLine(tick, xx, top - 4 * s, xx, top); } }
                for (int i = 0; i < 2; i++)
                {
                    int y = top + i * (th + gap); bool v = i == 0; using (var b = new SolidBrush(v ? Color.FromArgb(104, 140, 214) : Color.FromArgb(70, 180, 100))) g.FillRectangle(b, 28 * s, y, 6 * s, th); using (var b = new SolidBrush(Color.FromArgb(40, 43, 47))) g.FillRectangle(b, 35 * s, y, 66 * s, th); TextRenderer.DrawText(g, v ? "V1" : "A1", fb, new Rectangle((int)(35 * s), y, (int)(66 * s), th), Theme.Text, nop | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    var r1 = new RectangleF(114 * s, y + th / 2f - 8 * s, 16 * s, 16 * s); var r2 = new RectangleF(141 * s, y + th / 2f - 8 * s, 16 * s, 16 * s); z[v ? "lv" : "la"] = r1; z[v ? "hv" : "ma"] = r2; bool lk = v ? LockV : LockA, off = v ? HideV : MuteA; Icons.Draw(g, lk ? "lock" : "unlock", r1, lk ? Theme.Cyan : Theme.Muted); Icons.Draw(g, v ? off ? "eyeoff" : "eye" : off ? "mute" : "volume", r2, off ? Theme.Cyan : Theme.Text); using (var p = new Pen(Color.FromArgb(34, 36, 40))) g.DrawLine(p, X0 - 8 * s, y + th + gap / 2f, Width, y + th + gap / 2f);
                    if (Job == null || !(v ? Job.HasVideo : Job.HasAudio)) continue; var clip = g.Clip; g.SetClip(new RectangleF(X0, y, Width - X0, th)); float xa = X(0), xb = X(Dur); var r = new RectangleF(xa, y, xb - xa, th); Color c0 = v ? Color.FromArgb(86, 111, 158) : Color.FromArgb(44, 98, 66), c1 = v ? Color.FromArgb(128, 158, 210) : Color.FromArgb(82, 160, 108); using (var p = Theme.Round(r, 3 * s)) { using (var b = new SolidBrush(off ? Color.FromArgb(52, 55, 60) : c0)) g.FillPath(b, p); }
                    float nx = r.X + 8 * s; if (v && Thumb != null) { float tw = th * Thumb.Width / (float)Thumb.Height; g.DrawImage(Thumb, r.X + 2 * s, y + 2 * s, tw, th - 4 * s); nx = r.X + tw + 10 * s; }
                    if (!v && Wave != null && Wave.Length > 1) using (var p = new Pen(Color.FromArgb(150, 230, 172))) { float mid = y + th / 2f; for (float x = Math.Max(X0, r.X); x < Math.Min(Width, r.Right); x += 1) { int a = (int)(T(x) * 50), b = Math.Max(a + 1, (int)(T(x + 1) * 50)); float m = 0; for (int q = a; q < b && q < Wave.Length; q++) m = Math.Max(m, Wave[q]); float h = Math.Max(0.5f, m * th * 0.44f); g.DrawLine(p, x, mid - h, x, mid + h); } }
                    string n = System.IO.Path.GetFileName(Job.Path); if (v || Wave == null) TextRenderer.DrawText(g, n, f, new Point((int)nx, y + Theme.S(6)), Color.White, nop); else { int tw = TextRenderer.MeasureText(g, n, f, Size.Empty, nop).Width; using (var b = new SolidBrush(Color.FromArgb(170, c0))) g.FillRectangle(b, nx - 3 * s, y + 3 * s, tw + 6 * s, 16 * s); TextRenderer.DrawText(g, n, f, new Point((int)nx, y + Theme.S(4)), Color.White, nop); } using (var p = Theme.Round(r, 3 * s)) using (var pen = new Pen(c1)) g.DrawPath(pen, p);
                    float xi = X(Job.InPoint >= 0 ? Job.InPoint : 0), xo = X(Job.OutPoint > 0 ? Job.OutPoint : Dur); using (var b = new SolidBrush(Color.FromArgb(170, 14, 15, 18))) { if (Job.InPoint > 0) g.FillRectangle(b, xa, y, xi - xa, th); if (Job.OutPoint > 0) g.FillRectangle(b, xo, y, xb - xo, th); } if (Job.InPoint > 0 || Job.OutPoint > 0) using (var pen = new Pen(Theme.Cyan, 2 * s)) { g.DrawLine(pen, xi, y, xi, y + th); g.DrawLine(pen, xo, y, xo, y + th); } g.Clip = clip;
                }
                if (Job != null) { float x = X(Pos); if (x >= X0 - 2 && x <= Width) { using (var pen = new Pen(Theme.Cyan, 1.8f * s)) g.DrawLine(pen, x, top - 8 * s, x, Height - 2); using (var b = new SolidBrush(Theme.Cyan)) g.FillPolygon(b, new[] { new PointF(x - 6.5f * s, 0), new PointF(x + 6.5f * s, 0), new PointF(x + 6.5f * s, 9 * s), new PointF(x, 16 * s), new PointF(x - 6.5f * s, 9 * s) }); } }
                else TextRenderer.DrawText(g, "Select a file to see its timeline.", f, new Rectangle((int)X0, top, (int)W, Height - top), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    /// Page PROCESS: every tool of the program, by family.
    public class ToolGrid : Panel
    {
        public class Item { public string Text, Desc, Icon; public Action<Control, Point> Go; }
        class Tile : Control
        {
            readonly Item it; bool hover; public Tile(Item i, ToolTip tips) { it = i; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; Cursor = Cursors.Hand; Size = new Size(Theme.S(258), Theme.S(66)); Margin = new Padding(0, 0, Theme.S(10), Theme.S(10)); tips.SetToolTip(this, i.Desc); }
            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); } protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); } protected override void OnMouseClick(MouseEventArgs e) { if (e.Button == MouseButtons.Left) it.Go(this, new Point(0, Height)); }
            protected override void OnPaint(PaintEventArgs e) { var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias; using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Theme.S(5))) { using (var b = new SolidBrush(hover ? Theme.CardHover : Theme.Card)) g.FillPath(b, p); using (var pen = new Pen(hover ? Theme.Cyan : Theme.Border)) g.DrawPath(pen, p); } Icons.Draw(g, it.Icon, new RectangleF(Theme.S(14), Height / 2f - Theme.S(12), Theme.S(24), Theme.S(24)), Theme.Cyan); using (var f = new Font("Segoe UI Semibold", 9.75f)) using (var f2 = new Font("Segoe UI", 8.25f)) { TextRenderer.DrawText(g, it.Text, f, new Rectangle(Theme.S(52), Theme.S(9), Width - Theme.S(58), Theme.S(20)), Theme.Text, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis); TextRenderer.DrawText(g, it.Desc, f2, new Rectangle(Theme.S(52), Theme.S(29), Width - Theme.S(58), Theme.S(32)), Theme.Muted, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis); } }
        }
        readonly TableLayoutPanel stack = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1 };
        public ToolGrid() { AutoScroll = true; BackColor = Theme.Panel; Dock = DockStyle.Fill; Padding = new Padding(Theme.S(16), Theme.S(6), Theme.S(6), Theme.S(6)); stack.BackColor = Theme.Panel; stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); Controls.Add(stack); DarkNative.Apply(this); }
        public void Group(string title, ToolTip tips, params Item[] items) { stack.Controls.Add(new Label { Text = title, AutoSize = true, ForeColor = Theme.Text, Font = new Font("Segoe UI Semibold", 11f), Margin = new Padding(0, Theme.S(10), 0, Theme.S(8)) }); var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, BackColor = Theme.Panel, Margin = new Padding(0) }; foreach (var i in items) f.Controls.Add(new Tile(i, tips)); stack.Controls.Add(f); Fit(); }
        int fitted;
        /// The tiles share the whole width.
        void Fit()
        {
            int gap = Theme.S(10), w = ClientSize.Width - Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 2; if (w < Theme.S(200)) return; int n = Math.Max(1, w / (Theme.S(236) + gap)), tw = w / n - gap; if (tw == fitted && tw == 0) return; fitted = tw; SuspendLayout();
            foreach (Control f in stack.Controls) if (f is FlowLayoutPanel) foreach (Control c in f.Controls) if (c.Width != tw) c.Width = tw; ResumeLayout(true);
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (stack != null) Fit(); }
    }

    /// Automatic control of a file (page QC): one pass of FFmpeg, the measures in plain words.
    public static class QcCheck
    {
        public class Row { public int State; public string Name, Result; }      // 0 good, 1 look at it, 2 wrong
        public static readonly string[] Names = { "Decoding", "Picture and sound length", "Black passages", "Frozen picture", "Interlacing", "Silence", "Loudness", "True peak" };
        static double D(string s) { double v; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0; }
        static string T(double t) { return Fx.Time(t, false); }
        public static List<Row> Run(Job j, Action<double> prog, Func<bool> cancel)
        {
            var o = new List<string>(); double dur = Math.Max(0.1, j.Duration); string a = "-hide_banner -nostdin -loglevel level+info -i " + Fx.Q(j.Path) + (j.HasVideo ? " -map 0:v:0 -vf \"scale='min(960,iw)':-2:interl=-1,idet,blackdetect=d=0.4:pix_th=0.10,freezedetect=n=-60dB:d=2\"" : "") + (j.HasAudio ? " -map 0:a:0 -af \"silencedetect=n=-60dB:d=2,ebur128=peak=true:framelog=quiet\"" : "") + " -f null -"; string last; int code = Runner.Run(Runner.FFmpeg, a, dur, prog, l => { lock (o) o.Add(l); }, cancel, out last); if (cancel()) return null;
            string all; lock (o) all = string.Join("\n", o.ToArray()); var r = new List<Row>(); int err = Regex.Matches(all, @"\[(error|fatal)\]").Count; r.Add(new Row { State = code != 0 || err > 0 ? 2 : 0, Name = Names[0], Result = code != 0 ? "FFmpeg could not read the whole file" : err > 0 ? err + " decoding error(s)" : "The whole file decodes without error" });
            double vd = StreamLen(j, "v"), ad = StreamLen(j, "a"); if (j.HasVideo && j.HasAudio && vd > 0 && ad > 0) r.Add(new Row { State = Math.Abs(vd - ad) > 0.5 ? 1 : 0, Name = Names[1], Result = Math.Abs(vd - ad) > 0.5 ? "They differ by " + Math.Abs(vd - ad).ToString("0.0", CultureInfo.InvariantCulture) + " s" : "Same length" });
            if (j.HasVideo)
            {
                Func<string, string, List<double[]>> seg = (p, q) => Regex.Matches(all, p + @"\s*([\d.]+)").Cast<Match>().Zip(Regex.Matches(all, q + @"\s*([\d.]+)").Cast<Match>(), (x, y) => new[] { D(x.Groups[1].Value), D(y.Groups[1].Value) }).ToList(); var bl = seg("black_start:", "black_duration:"); r.Add(new Row { State = bl.Count > 0 ? 1 : 0, Name = Names[2], Result = bl.Count == 0 ? "None" : bl.Count + ": " + string.Join(", ", bl.Take(4).Select(x => T(x[0]) + " (" + x[1].ToString("0.0", CultureInfo.InvariantCulture) + " s)").ToArray()) });
                var fz = Regex.Matches(all, @"freeze_start:\s*([\d.]+)").Cast<Match>().Select(m => D(m.Groups[1].Value)).ToList(); r.Add(new Row { State = fz.Count > 0 ? 1 : 0, Name = Names[3], Result = fz.Count == 0 ? "None" : fz.Count + ": " + string.Join(", ", fz.Take(5).Select(T).ToArray()) });
                var id = Regex.Matches(all, @"Multi frame detection:\s*TFF:\s*(\d+)\s*BFF:\s*(\d+)\s*Progressive:\s*(\d+)").Cast<Match>().LastOrDefault(); if (id != null) { double t = D(id.Groups[1].Value), b = D(id.Groups[2].Value), p = D(id.Groups[3].Value); bool il = t + b > p * 0.5 && t + b > 10; r.Add(new Row { State = il ? 1 : 0, Name = Names[4], Result = il ? "Interlaced, " + (t >= b ? "top" : "bottom") + " field first: turn on Deinterlacing" : "Progressive" }); }
            }
            if (j.HasAudio)
            {
                var si = Regex.Matches(all, @"silence_start:\s*(-?[\d.]+)").Cast<Match>().Select(m => Math.Max(0, D(m.Groups[1].Value))).ToList(); r.Add(new Row { State = si.Count > 0 ? 1 : 0, Name = Names[5], Result = si.Count == 0 ? "None" : si.Count + ": " + string.Join(", ", si.Take(5).Select(T).ToArray()) });
                var lu = Regex.Matches(all, @"I:\s*(-?[\d.]+) LUFS").Cast<Match>().LastOrDefault(); if (lu != null) { double v = D(lu.Groups[1].Value); r.Add(new Row { State = v < -30 || v > -11 ? 1 : 0, Name = Names[6], Result = v <= -69 ? "Silent sound track" : v.ToString("0.0", CultureInfo.InvariantCulture) + " LUFS" + (v > -11 ? ", very loud" : v < -30 ? ", very quiet" : "") }); }
                var pk = Regex.Matches(all, @"Peak:\s*(-?[\d.]+) dBFS").Cast<Match>().LastOrDefault(); if (pk != null) { double v = D(pk.Groups[1].Value); r.Add(new Row { State = v > 0 ? 2 : v > -1 ? 1 : 0, Name = Names[7], Result = v.ToString("0.0", CultureInfo.InvariantCulture) + " dBTP" + (v > 0 ? ", the sound clips" : v > -1 ? ", close to clipping" : "") }); }
            }
            return r;
        }
        static double StreamLen(Job j, string t) { try { string s = Fx.Probe("-v error -select_streams " + t + ":0 -show_entries stream=duration -of csv=p=0 " + Fx.Q(j.Path)); return D(s.Trim().Split('\n')[0].Trim().Trim(',')); } catch { return 0; } }
    }
}
