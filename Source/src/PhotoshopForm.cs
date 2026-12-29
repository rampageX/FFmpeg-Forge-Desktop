using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// One of the two pictures of the preview. Both show the same rectangle at the same place.
    class PsPane : Control
    {
        public Bitmap Pic; public string Msg = "", Title; public double Scale_ = 1; public Point Shift; public event Action<Point, bool> Drag; Point from; bool on; public bool Movable; public string Busy = "";
        /// Retouch by hand: 0 no brush, 1 remove, 2 protect. The right button then moves the picture.
        public int Brush; public float BrushR = 10; public event Action<Point, int> Stroke; public Action<Graphics, Rectangle> Over; Point at = new Point(-999, 0); bool draws;
        public PsPane(string t) { Title = t; Dock = DockStyle.Fill; BackColor = Theme.Bg; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
        public Rectangle Area { get { int t = Theme.S(26); return new Rectangle(0, t, Math.Max(16, Width - 1), Math.Max(16, Height - t - 1)); } }
        public void Set(Bitmap b) { var o = Pic; Pic = b; if (o != null && o != b) o.Dispose(); Shift = Point.Empty; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (Brush > 0 && e.Button == MouseButtons.Left && Stroke != null) { draws = true; Stroke(e.Location, 0); return; } if (e.Button == (Brush > 0 ? MouseButtons.Right : MouseButtons.Left) && Movable) { on = true; from = e.Location; Cursor = Cursors.SizeAll; } }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (Brush > 0) { at = e.Location; Invalidate(); if (draws && Stroke != null) Stroke(e.Location, 1); } if (on && Drag != null) Drag(new Point(e.X - from.X, e.Y - from.Y), false); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (draws) { draws = false; if (Stroke != null) Stroke(e.Location, 2); return; } if (on && Drag != null) Drag(new Point(e.X - from.X, e.Y - from.Y), true); on = false; Cursor = Cursors.Default; }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); at = new Point(-999, 0); if (Brush > 0) Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Bg); var a = Area;
            using (var f = new Font("Segoe UI Semibold", 9.5f)) { var z = TextRenderer.MeasureText(Title, f); TextRenderer.DrawText(g, Title, f, new Point(0, Theme.S(3)), Theme.Text, TextFormatFlags.NoPadding); if (Busy != "") TextRenderer.DrawText(g, Busy, f, new Point(z.Width + Theme.S(6), Theme.S(3)), Theme.Cyan, TextFormatFlags.NoPadding); }
            using (var b = new SolidBrush(Color.FromArgb(8, 9, 10))) g.FillRectangle(b, a);
            if (Pic != null)
            {
                float w = (float)(Pic.Width * Scale_), h = (float)(Pic.Height * Scale_); g.SetClip(a); g.InterpolationMode = Math.Abs(Scale_ - 1) < 0.001 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.Half; using (var ia = new ImageAttributes()) { ia.SetWrapMode(WrapMode.TileFlipXY); g.DrawImage(Pic, new Rectangle((int)Math.Round(a.X + (a.Width - w) / 2) + Shift.X, (int)Math.Round(a.Y + (a.Height - h) / 2) + Shift.Y, (int)Math.Round(w), (int)Math.Round(h)), 0, 0, Pic.Width, Pic.Height, GraphicsUnit.Pixel, ia); }
                g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Default; if (Over != null) Over(g, a); if (Brush > 0 && at.X > -999) using (var k = new Pen(Color.Black, 3)) using (var q = new Pen(Brush == 1 ? Color.FromArgb(255, 90, 80) : Color.FromArgb(70, 220, 120), 1.4f)) { var c = new RectangleF(at.X - BrushR, at.Y - BrushR, BrushR * 2, BrushR * 2); g.DrawEllipse(k, c); g.DrawEllipse(q, c); } g.SmoothingMode = SmoothingMode.Default; g.ResetClip();
            }
            else if (Msg != "") using (var f = new Font("Segoe UI", 9.5f)) TextRenderer.DrawText(g, Msg, f, Rectangle.Inflate(a, -Theme.S(24), 0), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, a);
        }
    }

    /// Tabs of the window: the four studios.
    class PsTabs : Control
    {
        public static readonly string[] Keys = { "restore", "colorize", "cinema", "color", "ai" }, Names = { "Restoration Studio 3.0", "Colorization ECCV16", "HDR & Cinema Studio", "Color Studio", "AI Models" }; public int Index; public event Action Changed; readonly int[] xs = new int[6]; int hot = -1;
        public PsTabs() { Dock = DockStyle.Top; Height = Theme.S(46); BackColor = Theme.Side; Font = new Font("Segoe UI Semibold", 10f); SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
        int At(int x) { for (int i = 0; i < 5; i++) if (x >= xs[i] && x < xs[i + 1]) return i; return -1; }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); int i = At(e.X); if (i >= 0 && i != Index && Enabled) { Index = i; Invalidate(); if (Changed != null) Changed(); } }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int i = At(e.X); if (i != hot) { hot = i; Cursor = i >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); int x = Theme.S(6); for (int i = 0; i < 5; i++) { int w = TextRenderer.MeasureText(Names[i], Font, Size.Empty, TextFormatFlags.NoPrefix).Width + Theme.S(22); xs[i] = x; TextRenderer.DrawText(g, Names[i], Font, new Rectangle(x, 0, w, Height - 2), i == Index || i == hot ? Color.White : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix); if (i == Index) using (var b = new SolidBrush(Theme.Cyan)) g.FillRectangle(b, x + Theme.S(4), Height - Theme.S(3), w - Theme.S(8), Theme.S(3)); x += w; } xs[5] = x;
            using (var p = new Pen(Theme.Border)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
        }
    }

    /// The AI models of the Explorer menu, for pictures.
    class PsModels : ListBox
    {
        public class M { public string Key, Name, Desc, Missing, Group; public bool Install, Only1080; }
        public PsModels() { DrawMode = DrawMode.OwnerDrawFixed; ItemHeight = Theme.S(46); BorderStyle = BorderStyle.None; BackColor = Theme.Panel; ForeColor = Theme.Text; IntegralHeight = false; }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return; var m = (M)Items[e.Index]; bool sel = (e.State & DrawItemState.Selected) != 0; var r = e.Bounds; using (var b = new SolidBrush(Theme.Panel)) e.Graphics.FillRectangle(b, r); r = new Rectangle(r.X, r.Y + 1, r.Width - Theme.S(4), r.Height - Theme.S(4)); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; using (var p = Theme.Round(r, Theme.S(5))) { using (var b = new SolidBrush(sel ? Theme.AccentMuted : Theme.Card)) e.Graphics.FillPath(b, p); using (var q = new Pen(sel ? Theme.CyanDeep : Theme.Border)) e.Graphics.DrawPath(q, p); }
            string st = m.Missing == null ? "Ready" : m.Install ? "To install" : "Not installed"; using (var f = new Font("Segoe UI Semibold", 9.25f)) using (var s = new Font("Segoe UI", 8f)) { int sw = TextRenderer.MeasureText(st, s).Width; TextRenderer.DrawText(e.Graphics, m.Name, f, new Rectangle(r.X + Theme.S(8), r.Y + Theme.S(3), r.Width - sw - Theme.S(18), Theme.S(18)), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix); TextRenderer.DrawText(e.Graphics, st, s, new Rectangle(r.Right - sw - Theme.S(6), r.Y + Theme.S(4), sw + Theme.S(2), Theme.S(16)), m.Missing == null ? Theme.Success : Theme.Muted, TextFormatFlags.Right | TextFormatFlags.NoPadding); TextRenderer.DrawText(e.Graphics, m.Desc, s, new Rectangle(r.X + Theme.S(8), r.Y + Theme.S(21), r.Width - Theme.S(14), Theme.S(16)), Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix); }
        }
    }

    /// The window opened by Filter > FFmpeg Forge: settings on the right, live preview side by side (original left, result right).
    public class PsFilterForm : Form
    {
        public int Code = 1; readonly PsJob j; readonly PsTabs tabs = new PsTabs(); readonly PsPane pa = new PsPane("Original"), pb = new PsPane("Result"); readonly Panel side, tools; readonly Label status, detail, note; readonly ProgressBar2 bar; readonly FlatBtn bApply, bCancel, bReset, bPrev; readonly List<FlatBtn> zooms = new List<FlatBtn>();
        readonly Dictionary<string, Dictionary<string, object>> set = new Dictionary<string, Dictionary<string, object>>(); readonly Dictionary<string, double> zoomOf = new Dictionary<string, double> { { "restore", 1 }, { "colorize", 0 }, { "cinema", 0 }, { "color", 0 }, { "ai", 1 } }; double cx, cy;
        readonly object gate = new object(); PsImage shot; Rectangle region, shotPart; double shotZoom = 1; bool srcDirty = true, dirty, closing, applying, live = true, force; volatile bool stop, working; double light; Thread worker; readonly AutoResetEvent wake = new AutoResetEvent(false); readonly System.Windows.Forms.Timer tick, aiWait; bool aiRunning; string temp; List<PsModels.M> models; bool building; readonly PsHost host;
        string Studio { get { return PsTabs.Keys[tabs.Index]; } } Dictionary<string, object> S { get { return set[Studio]; } }

        public PsFilterForm(PsJob job)
        {
            j = job; temp = Path.Combine(j.Dir, "work"); Directory.CreateDirectory(temp); host = new PsHost(); PsStudio.Host = host; cx = j.W / 2.0; cy = j.H / 2.0; foreach (var k in PsTabs.Keys) { set[k] = PsJob.Saved(k) ?? Fresh(k); if (k == "restore" && !set[k].ContainsKey("clean")) set[k] = Fresh(k); } tabs.Index = Math.Max(0, Array.IndexOf(PsTabs.Keys, j.Studio));
            Text = "FFmpeg Forge   " + j.W + " × " + j.H + ", " + j.Depth + " bits"; BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9f); AppIcon.Apply(this); ShowInTaskbar = false; MinimizeBox = false; KeyPreview = true; var wa = Screen.FromPoint(Cursor.Position).WorkingArea; ClientSize = new Size(Math.Min(Theme.S(1420), wa.Width - 80), Math.Min(Theme.S(840), wa.Height - 90)); MinimumSize = new Size(Theme.S(900), Theme.S(560)); StartPosition = FormStartPosition.CenterScreen;
            side = new Panel { Dock = DockStyle.Right, Width = Theme.S(436), BackColor = Theme.Panel }; var foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(124), BackColor = Theme.Panel }; tools = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel, AutoScroll = true, Padding = new Padding(Theme.S(16), Theme.S(8), Theme.S(12), Theme.S(8)) }; DarkNative.Apply(tools); side.Controls.Add(tools); side.Controls.Add(foot);
            int fw = side.Width - Theme.S(32); status = new Label { Location = new Point(Theme.S(16), Theme.S(8)), Size = new Size(fw, Theme.S(18)), ForeColor = Theme.Text, AutoEllipsis = true, UseMnemonic = false }; detail = new Label { Location = new Point(Theme.S(16), Theme.S(27)), Size = new Size(fw, Theme.S(17)), ForeColor = Theme.Muted, AutoEllipsis = true, UseMnemonic = false }; bar = new ProgressBar2 { Location = new Point(Theme.S(16), Theme.S(52)), Size = new Size(fw, Theme.S(5)) };
            bApply = new FlatBtn("Apply") { Primary = true, Size = new Size(Theme.S(104), Theme.S(36)), Location = new Point(side.Width - Theme.S(120), Theme.S(72)) }; bCancel = new FlatBtn("Cancel") { Size = new Size(Theme.S(82), Theme.S(36)), Location = new Point(side.Width - Theme.S(210), Theme.S(72)) }; bReset = new FlatBtn("Reset") { Size = new Size(Theme.S(72), Theme.S(36)), Location = new Point(Theme.S(16), Theme.S(72)) }; bPrev = new FlatBtn("Preview") { Size = new Size(Theme.S(84), Theme.S(36)), Location = new Point(Theme.S(94), Theme.S(72)) };
            bApply.Click += (s, e) => Apply(); bCancel.Click += (s, e) => Cancel(); bReset.Click += (s, e) => { if (applying) return; set[Studio] = Fresh(Studio); if (Studio == "restore") { strokes.Clear(); strokeK.Clear(); brush = 0; } Build(); Brush_(); Changed(); }; bPrev.Click += (s, e) => { if (applying) return; if (aiRunning) { stop = true; Say("Stopping…"); return; } force = true; Kick(); }; foreach (Control c in new Control[] { status, detail, bar, bApply, bCancel, bReset, bPrev }) foot.Controls.Add(c);
            var left = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(Theme.S(14), Theme.S(8), Theme.S(14), 0) }; var two = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.Bg }; two.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); two.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); two.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); pa.Margin = new Padding(0, 0, Theme.S(5), 0); pb.Margin = new Padding(Theme.S(5), 0, 0, 0); two.Controls.Add(pa, 0, 0); two.Controls.Add(pb, 1, 0);
            var zb = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(48), BackColor = Theme.Bg }; string[] zn = { "Fit", "100 %", "200 %", "400 %" }; double[] zv = { 0, 1, 2, 4 }; for (int i = 0; i < 4; i++) { double v = zv[i]; var b = new FlatBtn(zn[i]) { Size = new Size(Theme.S(62), Theme.S(30)), Location = new Point(i * Theme.S(66), Theme.S(9)) }; b.Click += (s, e) => { zoomOf[Studio] = v; Zooms(); Source(); }; zooms.Add(b); zb.Controls.Add(b); } note = new Label { Location = new Point(4 * Theme.S(66) + Theme.S(10), Theme.S(9)), Size = new Size(Theme.S(600), Theme.S(30)), ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false }; zb.Controls.Add(note);
            left.Controls.Add(two); left.Controls.Add(zb); Controls.Add(left); Controls.Add(side); Controls.Add(tabs); tabs.Changed += () => { stop = true; Build(); Zooms(); Brush_(); pb.Set(null); pb.Msg = ""; Say(""); Source(); }; Action<Point, bool> drag = (d, end) => { if (region.Width == 0) return; pa.Shift = pb.Shift = d; pa.Invalidate(); pb.Invalidate(); if (!end || (d.X == 0 && d.Y == 0)) return; cx = region.X + region.Width / 2.0 - d.X / Zoom; cy = region.Y + region.Height / 2.0 - d.Y / Zoom; Source(); }; pa.Drag += drag; pb.Drag += drag; pa.Stroke += (p, n) => Paint_(pa, p, n); pb.Stroke += (p, n) => Paint_(pb, p, n); pa.Over = Strokes; two.Resize += (s, e) => { if (IsHandleCreated && !closing) Source(); };
            tick = new System.Windows.Forms.Timer { Interval = 250 }; tick.Tick += (s, e) => { if (!aiRunning && !applying) return; string h = RunStatus.Active ? RunStatus.Head : null; if (h != null) { status.Text = h; detail.Text = RunStatus.Detail ?? ""; bar.Value = Math.Max(0, RunStatus.Percent); } }; tick.Start(); aiWait = new System.Windows.Forms.Timer { Interval = 600 }; aiWait.Tick += (s, e) => { aiWait.Stop(); Kick(); };
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Cancel(); } }; Build(); Zooms(); Shown += (s, e) => { Activate(); worker = new Thread(Work) { IsBackground = true }; worker.Start(); Source(); };
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (applying && !closing) { stop = true; Say("Stopping…"); e.Cancel = true; return; } closing = true; stop = true; wake.Set(); base.OnFormClosing(e); PsNet.Close(); if (worker != null) worker.Join(4000); try { Directory.Delete(temp, true); } catch { } }
        void Cancel() { if (applying) { stop = true; Say("Stopping…"); } else Close(); }
        void UI(Action a) { try { if (!IsDisposed && !closing) BeginInvoke(a); } catch { } }
        void Say(string t, string d = "") { status.Text = t; detail.Text = d; if (t == "") bar.Value = 0; }

        // ------------------------------------------------------------------ settings
        static Dictionary<string, object> Fresh(string k)
        {
            switch (k)
            {
                case "restore": return new Dictionary<string, object> { { "clean", 0.6 }, { "grainoff", 0.8 }, { "fade", 0.0 }, { "show", 0.0 }, { "on", new Dictionary<string, object>() }, { "noise", 0.0 }, { "facemodel", "" } };
                case "colorize": return new Dictionary<string, object> { { "csat", 1.0 }, { "cwarm", 0.0 }, { "ctint", 0.0 }, { "cmix", 1.0 } };
                case "cinema": return new Dictionary<string, object> { { "cmode", "sdr" }, { "film", "none" }, { "amount", 0.7 }, { "exp", 0.0 }, { "sat", 1.0 }, { "grain", 0.0 }, { "halation", 0.0 }, { "adaptive", 1.0 } };
                case "color": { var d = new Dictionary<string, object> { { "sat", 1.0 }, { "con", 1.0 }, { "tmp", 0.0 }, { "cm", "" }, { "cr", "" }, { "cg", "" }, { "cb", "" }, { "lut", "" }, { "aces", 0.0 }, { "ref", "" }, { "refk", 0.8 } }; for (int i = 0; i < 4; i++) d["w" + i] = new double[4]; for (int i = 0; i < 6; i++) d["h" + i] = new double[3]; return d; }
            }
            return new Dictionary<string, object> { { "model", "winky" }, { "size", "orig" } };
        }
        double N(string k) { return MiniJson.Num(S, k, 0); } string T(string k) { return MiniJson.Str(S, k) ?? ""; }
        double[] A(string k, int n) { object o; var d = new double[n]; if (S.TryGetValue(k, out o)) { if (o is double[]) return (double[])o; var l = o as System.Collections.IEnumerable; int i = 0; if (l != null && !(o is string)) foreach (var x in l) if (i < n) d[i++] = System.Convert.ToDouble(x, CultureInfo.InvariantCulture); } S[k] = d; return d; }
        void Changed() { if (building || applying) return; if (Studio == "ai") { stop = true; aiWait.Stop(); aiWait.Start(); Buttons(); } else Kick(); }
        void Kick() { dirty = true; wake.Set(); }
        void Source() { srcDirty = true; if (Studio == "ai") stop = true; wake.Set(); }

        // ------------------------------------------------------------------ the tools of a studio
        void Add(Control c, int gap = 0) { c.Dock = DockStyle.Top; if (gap > 0) { var g = new Panel { Dock = DockStyle.Top, Height = Theme.S(gap), BackColor = Theme.Panel }; tools.Controls.Add(g); g.BringToFront(); } tools.Controls.Add(c); c.BringToFront(); }
        void Head(string t) { Add(new Label { Text = t, Height = Theme.S(28), Font = new Font("Segoe UI Semibold", 10f), ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false }, tools.Controls.Count > 0 ? 8 : 0); }
        void Text_(string t, int lines = 2) { Add(new Label { Text = t, Height = Theme.S(17 * lines + 4), ForeColor = Theme.Muted, UseMnemonic = false }); }
        static string Pc(double v) { return (v * 100).ToString("0") + " %"; }
        MiniSlider Slide(string t, string k, double a, double b, double d, Func<double, string> f = null) { var s = new MiniSlider(t, a, b, d) { Value = MiniJson.Num(S, k, d) }; if (f != null) s.Format = f; s.Changed += (x, e) => { S[k] = s.Value; Changed(); }; Add(s, 3); return s; }
        ComboBox Pick(string k, string[] keys, string[] names, Action then = null) { var c = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Theme.Card, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat }; c.Items.AddRange(names); object v; string now = S.TryGetValue(k, out v) ? System.Convert.ToString(v, CultureInfo.InvariantCulture) : ""; c.SelectedIndex = Math.Max(0, Array.IndexOf(keys, now)); c.SelectedIndexChanged += (s, e) => { if (building) return; double n; S[k] = k == "grain" && double.TryParse(keys[c.SelectedIndex], out n) ? (object)n : keys[c.SelectedIndex]; if (then != null) BeginInvoke(then); Changed(); }; Add(c, 2); Add(new Panel { Height = Theme.S(6), BackColor = Theme.Panel }); return c; }
        void Check(string t, string k) { var c = new ForgeCheck { Text = t, Checked = N(k) > 0, Height = Theme.S(28) }; c.CheckedChanged += (s, e) => { S[k] = c.Checked ? 1.0 : 0.0; Changed(); }; Add(c, 2); }
        FlowLayoutPanel Row(int h) { var f = new FlowLayoutPanel { Height = Theme.S(h), BackColor = Theme.Panel, WrapContents = true }; Add(f, 2); return f; }
        FlatBtn Btn(FlowLayoutPanel f, string t, int w, Action a) { var b = new FlatBtn(t) { Width = Theme.S(w), Height = Theme.S(28), Margin = new Padding(0, 0, Theme.S(6), Theme.S(6)), Font = new Font("Segoe UI", 8.75f) }; b.Click += (s, e) => { if (!applying) a(); }; f.Controls.Add(b); return b; }

        void Build()
        {
            building = true; tools.SuspendLayout(); var old = tools.Controls.Cast<Control>().ToArray(); tools.Controls.Clear(); foreach (var c in old) c.Dispose(); tools.AutoScrollPosition = Point.Empty;
            try { switch (Studio) { case "restore": BuildRestore(); break; case "colorize": BuildColorize(); break; case "cinema": BuildCinema(); break; case "color": BuildColor(); break; default: BuildAi(); break; } } finally { tools.ResumeLayout(); building = false; } Buttons();
        }
        void Zooms() { double z = zoomOf[Studio]; double[] v = { 0, 1, 2, 4 }; for (int i = 0; i < 4; i++) { zooms[i].Toggled = v[i] == z; zooms[i].Enabled = !(i == 0 && Studio == "ai"); } }
        void Buttons() { var m = Studio == "ai" ? Model() : null; bPrev.Visible = Studio == "ai"; bPrev.Text = aiRunning ? "Stop" : m != null && m.Missing != null && m.Install ? "Install" : "Preview"; bReset.Enabled = !applying; bApply.Enabled = !applying && !(m != null && m.Missing != null && !m.Install); bApply.Text = applying ? "Working…" : "Apply"; bCancel.Text = applying ? "Stop" : "Cancel"; tabs.Enabled = !applying; tools.Enabled = !applying; }

        void BuildRestore()
        {
            object o; var on = S.TryGetValue("on", out o) ? o as Dictionary<string, object> : null; if (on == null) S["on"] = on = new Dictionary<string, object>(); Head("Old photo"); string miss = PsNet.Missing(PsOld.Nets); if (miss != null) Text_(miss, 3);
            Slide("Dust, hairs, scratches and folds", "clean", 0, 1, 0.6, Pc); Slide("Grain and noise removed", "grainoff", 0, 1, 0.8, Pc); Slide("Faded colors brought back", "fade", 0, 1, 0, Pc); Check("Show in red what will be removed", "show");
            Head("Retouch by hand"); var hb = new List<FlatBtn>(); var hr = Row(34); string[] hn = { "Off", "Remove", "Protect" }; for (int i = 0; i < 3; i++) { int n = i; hb.Add(Btn(hr, hn[i], i == 0 ? 50 : 76, () => { brush = n; for (int q = 0; q < 3; q++) hb[q].Toggled = q == n; Brush_(); })); hb[i].Toggled = i == brush; } Btn(hr, "Undo", 60, () => { if (strokes.Count == 0) return; strokes.RemoveAt(strokes.Count - 1); strokeK.RemoveAt(strokeK.Count - 1); Marks(); }); Btn(hr, "Clear", 60, () => { if (strokes.Count == 0) return; strokes.Clear(); strokeK.Clear(); Marks(); });
            var bs = new MiniSlider("Size of the brush", 2, Math.Max(60, Math.Max(j.W, j.H) / 25), 14) { Value = brushSize, Format = v => v.ToString("0") + " px" }; bs.Changed += (x, e) => { brushSize = bs.Value; Brush_(); }; Add(bs, 3); Text_("Paint over a mark that is left to remove it, or over a detail to protect it. The right button moves the picture.", 2); Head("Start from"); var f = Row(70);
            Action<string, int, double, double, double, object[]> preset = (t, w, cl, go, fd, kv) => Btn(f, t, w, () => { on.Clear(); for (int i = 0; i < kv.Length; i += 2) on[(string)kv[i]] = kv[i + 1]; S["noise"] = 0.0; S["clean"] = cl; S["grainoff"] = go; S["fade"] = fd; S["show"] = 0.0; Build(); Changed(); });
            preset("Old photo", 84, 0.6, 0.8, 0.5, new object[0]); preset("Damaged, folded", 120, 0.85, 0.85, 0.6, new object[0]); preset("Film scan", 84, 0.6, 0.45, 0, new object[0]); preset("Compressed JPEG", 126, 0, 0.6, 0, new object[] { "dvd", 0.6, "chroma", 0.5 }); preset("Video still, VHS", 122, 0, 0.6, 0, new object[] { "vhs", 0.6 }); preset("Over-sharpened", 116, 0, 0, 0, new object[] { "halo", 0.7 });
            Head("Engines"); foreach (var k in PsStudio.Still.Where(x => x != "film"))
            {
                var e = Restoration3.Engines.First(x => x.Key == k); var r = new Restoration3Form.Row(new Restoration3.Engine { Key = k, Name = e.Name.Replace("Forge ", ""), Icon = e.Icon, Def = e.Def, Desc = k == "film" ? "Dust, small spots, scratches" : k == "grain" ? "Gives the grain back at the end" : k == "dvd" ? "Blocks of compressed pictures" : k == "vhs" ? "Pictures taken from a tape" : k == "face" ? "Keeps the faces natural" : k == "chroma" ? "Colour detail and noise" : k == "texture" ? "Fine detail, no smoothing" : "Outlines of sharpening" });
                object v; r.On = on.TryGetValue(k, out v) && System.Convert.ToDouble(v, CultureInfo.InvariantCulture) > 0; if (r.On) r.V = System.Convert.ToDouble(v, CultureInfo.InvariantCulture); string kk = k; r.Changed += () => { if (r.On) on[kk] = r.V; else on.Remove(kk); Changed(); }; Add(r);
            }
            Head("Faces, when Face Preserve is on"); string g = Restoration3.FaceMissing("gfpgan"), c = Restoration3.FaceMissing("codeformer"); Pick("facemodel", new[] { "", "gfpgan", "codeformer" }, new[] { "Protect them from the other engines", "Rebuild with GFPGAN" + (g == null ? "" : " (not installed)"), "Rebuild with CodeFormer" + (c == null ? "" : " (not installed)") });
            Text_("Anti-Flicker and Motion Repair compare the frames of a film: they are in FFmpeg Forge itself.");
        }
        void BuildColorize()
        {
            Head("Black and white to color"); string miss = PsNet.Missing("eccv16"); if (miss != null) Text_(miss, 3); Slide("Color strength", "csat", 0, 2, 1, Pc); Slide("Cooler, warmer", "cwarm", -1, 1, 0); Slide("Greener, pinker", "ctint", -1, 1, 0); Slide("Blend with the original", "cmix", 0, 1, 1, Pc);
            Text_("The network looks at the whole picture and guesses likely colors: skin, sky, plants, wood. It cannot know the real color of a dress or a car.", 3); Text_("Best order for an old photo: Restoration Studio 3.0 first, then this filter.", 2); Text_("ECCV16: \"Colorful Image Colorization\", R. Zhang, P. Isola, A. A. Efros, 2016.", 2);
        }
        void BuildCinema()
        {
            Head("The picture is"); Pick("cmode", new[] { "sdr", "pq", "hlg" }, new[] { "Normal (SDR)", "HDR10 (PQ): convert to SDR", "HDR (HLG): convert to SDR" }, Build); if (T("cmode") != "sdr") Check("Adapt to the light of the picture", "adaptive"); Head("Light"); Slide("Exposure (stops)", "exp", -2, 2, 0); Slide("Saturation", "sat", 0, 2, 1, Pc);
            Head("Film look"); Pick("film", Cinema.Films.Select(x => x[0]).ToArray(), Cinema.Films.Select(x => x[1]).ToArray()); Slide("Strength of the look", "amount", 0, 1, 0.7, Pc); Head("Film grain"); Pick("grain", new[] { "0", "1", "2", "3" }, new[] { "None", "Fine (35 mm)", "Medium (16 mm)", "Strong (8 mm)" }); Check("Halation (red glow around lights)", "halation");
        }
        int band, curve;
        void BuildColor()
        {
            Head("Color wheels"); var grid = new TableLayoutPanel { ColumnCount = 2, RowCount = 2, Height = Theme.S(416), BackColor = Theme.Panel }; for (int i = 0; i < 2; i++) { grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50)); } string[] wn = { "Lift", "Gamma", "Gain", "Offset" }; double[] rg = { 0.35, 0.35, 0.35, 0.25 };
            for (int i = 0; i < 4; i++) { var w = new ColorWheel(wn[i], rg[i], A("w" + i, 4)) { Dock = DockStyle.Fill, Margin = new Padding(Theme.S(3)) }; w.Changed += (s, e) => Changed(); grid.Controls.Add(w, i % 2, i / 2); } Add(grid); Slide("Saturation", "sat", 0, 2, 1, Pc); Slide("Contrast", "con", 0.5, 1.5, 1, Pc); Slide("Temperature (cool ↔ warm)", "tmp", -1, 1, 0);
            Head("Curves"); var f = Row(34); string[] ck = { "cm", "cr", "cg", "cb" }, cn = { "Master", "Red", "Green", "Blue" }; var ed = new CurveEditor { Height = Theme.S(230), Channel = curve }; for (int i = 0; i < 4; i++) ed.Pts[i].AddRange(CurveEditor.FromFfmpeg(T(ck[i]))); var bs = new List<FlatBtn>(); for (int i = 0; i < 4; i++) { int n = i; bs.Add(Btn(f, cn[i], 66, () => { curve = ed.Channel = n; for (int q = 0; q < 4; q++) bs[q].Toggled = q == n; ed.Invalidate(); })); bs[i].Toggled = i == curve; } Btn(f, "Reset", 60, () => ed.ResetChannel()); Add(ed); ed.Changed += (s, e) => { for (int i = 0; i < 4; i++) S[ck[i]] = CurveEditor.ToFfmpeg(ed.Pts[i]); Changed(); }; Text_("Click to add a point, drag it, right-click to remove it.", 1);
            Head("Hue, saturation, lightness by color"); var f2 = Row(68); var hs = new List<FlatBtn>(); MiniSlider h0 = null, h1 = null, h2 = null; for (int i = 0; i < 6; i++) { int n = i; hs.Add(Btn(f2, ColorGrade.BandNames[i], 78, () => { band = n; for (int q = 0; q < 6; q++) hs[q].Toggled = q == n; var v = A("h" + n, 3); h0.Value = v[0]; h1.Value = v[1]; h2.Value = v[2]; })); hs[i].Toggled = i == band; }
            Func<string, double, double, int, MiniSlider> hsl = (t, a, b, n) => { var s = new MiniSlider(t, a, b, 0) { Value = A("h" + band, 3)[n] }; if (n == 0) s.Format = x => x.ToString("+0;-0;0") + "°"; s.Changed += (x, e) => { A("h" + band, 3)[n] = s.Value; Changed(); }; Add(s, 3); return s; }; h0 = hsl("Hue", -60, 60, 0); h1 = hsl("Saturation", -1, 1, 1); h2 = hsl("Lightness", -1, 1, 2);
            Head("LUT and ACES"); FileRow("lut", "Choose a LUT…", "LUT (*.cube;*.3dl)|*.cube;*.3dl"); Check("ACES film rendering", "aces"); Head("Match the colors of a picture"); FileRow("ref", "Choose a reference…", "Pictures|*.jpg;*.jpeg;*.png;*.tif;*.tiff;*.webp;*.bmp"); if (T("ref") != "") Slide("Strength", "refk", 0, 1, 0.8, Pc);
        }
        void FileRow(string k, string t, string filter) { var f = Row(34); string v = T(k); if (v != "" && !File.Exists(v)) { S[k] = v = ""; } Btn(f, v == "" ? t : Path.GetFileName(v), v == "" ? 160 : 240, () => { using (var d = new OpenFileDialog { Filter = filter }) if (d.ShowDialog(this) == DialogResult.OK) { S[k] = d.FileName; int y = -tools.AutoScrollPosition.Y; Build(); tools.AutoScrollPosition = new Point(0, y); Changed(); } }); if (v != "") Btn(f, "Remove", 80, () => { S[k] = ""; int y = -tools.AutoScrollPosition.Y; Build(); tools.AutoScrollPosition = new Point(0, y); Changed(); }); }

        static readonly string[] SizeK = { "orig", "x2", "x3", "x4", "1080", "1440", "4k", "8k", "16k" }, SizeN = { "Same size", "× 2", "× 3", "× 4", "1080p", "1440p", "4K", "8K", "16K" };
        PsModels.M Model() { return models == null ? null : models.FirstOrDefault(m => m.Key == T("model")); }
        void Load_() { models = PsStudio.Models().Cast<Dictionary<string, object>>().Select(d => { var p = MiniJson.Str(d, "label").Split(new[] { " — " }, StringSplitOptions.None); return new PsModels.M { Key = MiniJson.Str(d, "key"), Name = MiniJson.Str(d, "name"), Desc = p.Length > 1 ? string.Join(", ", p.Skip(1).ToArray()) : "", Missing = MiniJson.Str(d, "missing"), Group = MiniJson.Str(d, "group"), Install = (bool)d["install"], Only1080 = (bool)d["only1080"] }; }).ToList(); models = models.OrderBy(m => m.Group == "AI models" ? 0 : 1).ThenBy(m => m.Missing == null ? 0 : 1).ToList(); }
        void BuildAi()
        {
            if (models == null) Load_(); var m = Model(); if (m == null) { S["model"] = models[0].Key; m = models[0]; } if (m.Only1080) S["size"] = "1080"; int tw, th; PsStudio.Target(T("size"), j.W, j.H, out tw, out th);
            Head("Size of the result"); Pick("size", m.Only1080 ? new[] { "1080" } : SizeK, m.Only1080 ? new[] { "1080p" } : SizeN, Build); Text_(j.W + " × " + j.H + " becomes " + tw + " × " + th + (tw == j.W && th == j.H ? ", in the layer" : ". The result opens in Photoshop as a new picture that is not saved: save it yourself if you want to keep it."), tw == j.W && th == j.H ? 1 : 3);
            var lv = new ForgeCheck { Text = "Live preview", Checked = live, Height = Theme.S(28) }; lv.CheckedChanged += (s, e) => { live = lv.Checked; Changed(); }; Add(lv, 2); Head("Model"); var l = new PsModels { Height = Math.Max(Theme.S(230), side.Height - Theme.S(124 + 232)) }; DarkNative.Apply(l); l.Items.AddRange(models.ToArray()); l.SelectedIndex = models.IndexOf(m); l.SelectedIndexChanged += (s, e) => { if (building || l.SelectedIndex < 0) return; var n = models[l.SelectedIndex]; bool re = n.Only1080 != m.Only1080; S["model"] = n.Key; m = n; Say(n.Missing ?? "", n.Missing != null && n.Install ? "Press Install: FFmpeg Forge asks first." : ""); if (re) BeginInvoke((Action)Build); Changed(); Buttons(); }; Add(l);
        }

        // ------------------------------------------------------------------ retouch by hand, on the original or on the result
        int brush; double brushSize = 14; readonly List<List<PointF>> strokes = new List<List<PointF>>(); readonly List<float[]> strokeK = new List<float[]>(); bool painting;
        /// Pixels of the screen for one pixel of the picture.
        double Per { get { return pa.Pic == null || region.Width == 0 ? 1 : pa.Scale_ * pa.Pic.Width / region.Width; } }
        void Brush_() { bool r = Studio == "restore"; foreach (var p in new[] { pa, pb }) { p.Brush = r ? brush : 0; p.BrushR = (float)Math.Max(1.5, brushSize * Per / 2); p.Invalidate(); } }
        void Paint_(PsPane p, Point at, int n)
        {
            if (applying || region.Width == 0 || Studio != "restore") return; var a = p.Area; double k = Per; var q = new PointF((float)(region.X + region.Width / 2.0 + (at.X - (a.X + a.Width / 2.0)) / k), (float)(region.Y + region.Height / 2.0 + (at.Y - (a.Y + a.Height / 2.0)) / k));
            if (n == 0) { painting = true; strokes.Add(new List<PointF> { q }); strokeK.Add(new[] { brush, (float)(brushSize / 2) }); } else if (painting) { var l = strokes[strokes.Count - 1]; var o = l[l.Count - 1]; if (Math.Abs(o.X - q.X) + Math.Abs(o.Y - q.Y) > Math.Max(1, brushSize / 8)) l.Add(q); }
            pa.Invalidate(); if (n == 2 && painting) { painting = false; Marks(); }
        }
        void Marks() { var b = new System.Text.StringBuilder(); for (int i = 0; i < strokes.Count; i++) { b.Append(i > 0 ? ";" : "").Append((int)strokeK[i][0]).Append(' ').Append(strokeK[i][1].ToString("0.#", CultureInfo.InvariantCulture)); foreach (var q in strokes[i]) b.Append(' ').Append(q.X.ToString("0.#", CultureInfo.InvariantCulture)).Append(' ').Append(q.Y.ToString("0.#", CultureInfo.InvariantCulture)); } set["restore"]["marks"] = b.ToString(); pa.Invalidate(); Changed(); }
        void Strokes(Graphics g, Rectangle a)
        {
            if (Studio != "restore" || strokes.Count == 0 || region.Width == 0) return; double k = Per; for (int i = 0; i < strokes.Count; i++) { var pt = strokes[i].Select(q => new PointF((float)(a.X + a.Width / 2.0 + (q.X - region.X - region.Width / 2.0) * k) + pa.Shift.X, (float)(a.Y + a.Height / 2.0 + (q.Y - region.Y - region.Height / 2.0) * k) + pa.Shift.Y)).ToArray(); float w = (float)Math.Max(2, strokeK[i][1] * 2 * k); var c = strokeK[i][0] == 1 ? Color.FromArgb(120, 255, 70, 60) : Color.FromArgb(110, 60, 220, 110); if (pt.Length == 1) using (var b = new SolidBrush(c)) g.FillEllipse(b, pt[0].X - w / 2, pt[0].Y - w / 2, w, w); else using (var p = new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawLines(p, pt); }
        }

        // ------------------------------------------------------------------ preview: one worker, the latest settings win
        double Zoom { get { double z = zoomOf[Studio]; return z > 0 ? z : 1; } }
        void Work()
        {
            while (!closing)
            {
                wake.WaitOne(); while (!closing && !applying && (srcDirty || dirty))
                {
                    try { One(); } catch (OperationCanceledException) { } catch (Exception e) { string m = e.Message; UI(() => { pb.Busy = ""; if (Studio == "ai") { pb.Set(null); pb.Msg = "The preview stopped."; } pb.Invalidate(); Say(m.Split('\n')[0]); }); }
                }
            }
        }
        T1 Ask<T1>(Func<T1> f) { T1 v = default(T1); Exception ex = null; using (var ev = new ManualResetEvent(false)) { bool done = false; BeginInvoke((Action)(() => { if (closing) return; try { v = f(); } catch (Exception e) { ex = e; } done = true; ev.Set(); })); while (!ev.WaitOne(100)) if (closing) throw new OperationCanceledException(); if (!done) throw new OperationCanceledException(); } if (ex != null) throw ex; return v; }
        void One()
        {
            if (srcDirty)
            {
                srcDirty = false; double z = 0, fx = 0, fy = 0; Size area = Size.Empty; bool ai = false; Ask(() => { z = zoomOf[Studio]; fx = cx; fy = cy; area = pa.Area.Size; ai = Studio == "ai"; return 0; }); Rectangle rg; int w, h; double scale, draw;
                if (z == 0) { double k = Math.Min(1, Math.Min((double)area.Width / j.W, (double)area.Height / j.H)); w = Math.Max(1, (int)Math.Round(j.W * k)); h = Math.Max(1, (int)Math.Round(j.H * k)); rg = new Rectangle(0, 0, j.W, j.H); scale = k; draw = 1; }
                else { int cap = ai ? 640 : 2400; w = Math.Min(Math.Min(j.W, cap), (int)Math.Ceiling(area.Width / z)); h = Math.Min(Math.Min(j.H, cap), (int)Math.Ceiling(area.Height / z)); int x = (int)Math.Round(Math.Max(0, Math.Min(j.W - w, fx - w / 2.0)) / 8) * 8, y = (int)Math.Round(Math.Max(0, Math.Min(j.H - h, fy - h / 2.0)) / 8) * 8; rg = new Rectangle(Math.Min(x, j.W - w), Math.Min(y, j.H - h), w, h); scale = 1; draw = z; }
                var im = j.Src.Part(rg.X, rg.Y, rg.Width, rg.Height, w, h); var bm = im.ToBitmap(); shot = im; shotZoom = scale; shotPart = rg; UI(() => { region = rg; pa.Scale_ = pb.Scale_ = draw; pa.Movable = pb.Movable = z > 0 && (rg.Width < j.W || rg.Height < j.H); pa.Set(bm); Brush_(); if (pb.Pic != null) pb.Shift = Point.Empty; note.Text = z == 0 && scale < 0.75 && Studio == "restore" ? "Use 100 % to judge fine detail." : pa.Movable ? "Drag the picture to move." : ""; }); dirty = true;
            }
            dirty = false; var src = shot; double zm = shotZoom; string st = null, js = null; bool skip = false, f = false; Ask(() => { st = Studio; f = force; force = false; js = MiniJson.Write(S); if (st == "ai") { var m = Model(); skip = !f && (!live || m == null || m.Missing != null); if (skip) { pb.Set(null); pb.Busy = ""; pb.Msg = m != null && m.Missing != null ? m.Missing : "Press Preview to see this model."; pb.Invalidate(); } else { stop = false; aiRunning = true; pb.Busy = "Computing…"; pb.Invalidate(); Buttons(); } } return 0; }); if (skip) return;
            var s = (Dictionary<string, object>)MiniJson.Parse(js); var r = new PsStudio.Req { Studio = st, S = s, Zoom = zm, FullW = j.W, Dir = temp, Whole = j.Src, Part = shotPart }; Directory.CreateDirectory(temp); var sw = System.Diagnostics.Stopwatch.StartNew(); if (st == "cinema" && zm >= 1 && light > 0) s["light"] = light;
            if (st == "ai") { PsSetup.Fill(s, j); if (!f) s["install"] = 0; r.Cancel = () => stop || closing; r.Say = (t, p) => { var q = t.Split('\n'); UI(() => { if (aiRunning && !RunStatus.Active) { Say(q[0], q.Length > 1 ? q[1] : ""); bar.Value = p > 0 ? p : 0; } }); }; }
            else { r.Cancel = () => closing || applying || srcDirty || tabs.Index != Array.IndexOf(PsTabs.Keys, st); r.Close = () => closing; if (st == "restore" || st == "colorize") r.Say = (t, p) => UI(() => { if (working && Studio == st) { status.Text = t; detail.Text = PsNet.Device; bar.Value = Math.Max(0, p); } }); } working = true;
            try
            {
                Timer_(350, () => working && st != "ai", () => { pb.Busy = "Updating…"; pb.Invalidate(); }); var o = PsStudio.Run(src, r); var bm = o.ToBitmap(); if (r.Light > 0 && zm < 1) light = r.Light; double ds = (double)src.W / o.W; string nt = st == "ai" ? "This part of the picture: " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s" : r.Note ?? "";
                UI(() => { working = false; if (Studio != st) { bm.Dispose(); return; } pb.Scale_ = pa.Scale_ * ds; pb.Busy = ""; pb.Set(bm); Say(nt); bar.Value = 0; if (f && st == "ai") { models = null; Build(); } });
            }
            finally { working = false; UI(() => { if (st == "ai") { aiRunning = false; bar.Value = 0; pb.Busy = ""; pb.Invalidate(); if (Studio == "ai" && stop) Say(""); Buttons(); } }); }
        }
        void Timer_(int ms, Func<bool> still, Action a) { ThreadPool.QueueUserWorkItem(x => { Thread.Sleep(ms); if (still()) UI(() => { if (still()) a(); }); }); }

        // ------------------------------------------------------------------ the whole picture
        void Apply()
        {
            if (applying || !bApply.Enabled) return; applying = true; stop = true; aiWait.Stop(); Buttons(); Say("Waiting for the preview to stop…"); string st = Studio, js = MiniJson.Write(S); string mn = st == "ai" && Model() != null ? Model().Name : "";
            new Thread(() =>
            {
                while ((working || aiRunning) && !closing) Thread.Sleep(30); stop = false; string err = null, file = null; bool ok = false;
                try
                {
                    var s = (Dictionary<string, object>)MiniJson.Parse(js); var keep = (Dictionary<string, object>)MiniJson.Parse(js); keep.Remove("marks"); PsJob.Save(st, keep); if (st == "ai") PsSetup.Fill(s, j); Directory.CreateDirectory(temp); var r = new PsStudio.Req { Studio = st, S = s, FullW = j.W, Dir = temp, Whole = j.Src, Part = new Rectangle(0, 0, j.W, j.H), Cancel = () => stop, Close = () => stop, Say = (t, p) => { var q = t.Split('\n'); UI(() => { if (!RunStatus.Active) { Say(q[0], q.Length > 1 ? q[1] : ""); bar.Value = p > 0 ? p : 0; } }); } };
                    UI(() => Say("Computing the whole picture…")); var o = PsStudio.Run(j.Src, r); if (stop) throw new OperationCanceledException(); UI(() => { Say("Writing the result…"); bar.Value = 1; }); if (o.W == j.W && o.H == j.H) { j.Write(o); ok = true; } else file = j.Export(o, "FFmpeg Forge, " + string.Join("", mn.Split(Path.GetInvalidFileNameChars())) + " " + o.W + "x" + o.H);
                }
                catch (OperationCanceledException) { err = "Stopped. Your picture was not changed."; } catch (Exception e) { PsSetup.Log(e); err = e is OutOfMemoryException ? "Not enough memory for a picture of this size." : e.Message.Split('\n')[0]; }
                UI(() => { applying = false; if (err != null) { stop = false; Buttons(); Say(err); bar.Value = 0; return; } Code = ok ? 0 : 1; if (file != null) PsSetup.Open(j, file); Close(); });
            }) { IsBackground = true }.Start();
        }
    }
}
