using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// Graphic parametric EQ: drag a band (frequency / gain), mouse wheel = width (Q), double-click adds, right-click menu.
    class EqEditor : Control
    {
        public List<EqBand> Bands;
        public int Rate=48000;
        public double[] Spectrum;       // average spectrum of the file (dB, log bands 20 Hz - 20 kHz)
        public event EventHandler Changed;
        int sel = -1; bool drag;
        public EqEditor(List<EqBand> bands) { Bands = bands; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Card; Height = Theme.S(320); }
        RectangleF A { get { return new RectangleF(Theme.S(40), Theme.S(10), Width - Theme.S(50), Height - Theme.S(34)); } }
        float X(double f) { var a = A; return (float)(a.X + a.Width * Math.Log10(f / 20) / 3); }
        double Fx(float x) { var a = A; return 20 * Math.Pow(1000, Math.Max(0, Math.Min(1, (x - a.X) / a.Width))); }
        float Y(double db) { var a = A; return (float)(a.Y + a.Height * (18 - db) / 36); }
        double Dby(float y) { var a = A; return Math.Max(-18, Math.Min(18, 18 - (y - a.Y) / a.Height * 36)); }
        int Hit(Point p) { for (int i = 0; i < Bands.Count; i++) { var b = Bands[i]; float yy = b.Type >= 3 ? Y(0) : Y(b.G); if (Math.Abs(X(b.F) - p.X) < Theme.S(9) && Math.Abs(yy - p.Y) < Theme.S(9)) return i; } return -1; }
        void Fire() { Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus();
            sel = Hit(e.Location);
            if (e.Button == MouseButtons.Right && sel >= 0)
            {
                var m = new ContextMenuStrip { BackColor = Theme.Card, ForeColor = Theme.Text, ShowImageMargin = false };
                int k = sel;
                for (int t = 0; t < EqBand.Names.Length; t++) { int tt = t; var it = new ToolStripMenuItem(EqBand.Names[t]) { Checked = Bands[k].Type == t }; it.Click += (s, ev) => { Bands[k].Type = tt; Fire(); }; m.Items.Add(it); }
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add("Delete this band", null, (s, ev) => { Bands.RemoveAt(k); sel = -1; Fire(); });
                TransientMenu.DisposeAfterClose(this,m); m.Show(this, e.Location); return;
            }
            drag = sel >= 0 && e.Button == MouseButtons.Left;
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!drag || sel < 0 || sel >= Bands.Count) return;
            Bands[sel].F = Math.Round(Fx(e.X)); if (Bands[sel].Type < 3) Bands[sel].G = Math.Round(Dby(e.Y) * 2) / 2;
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (drag) Fire(); drag = false; }
        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            var p = PointToClient(MousePosition);
            if (Hit(p) >= 0 || Bands.Count >= 12) return;
            Bands.Add(new EqBand { Type = 0, F = Math.Round(Fx(p.X)), G = Math.Round(Dby(p.Y) * 2) / 2, Q = 1 }); sel = Bands.Count - 1; Fire();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (sel < 0 || sel >= Bands.Count) return;
            Bands[sel].Q = Math.Max(0.1, Math.Min(12, Bands[sel].Q * (e.Delta > 0 ? 1.15 : 1 / 1.15))); Fire();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
            var a = A;
            using (var f = new Font("Segoe UI", 7.5f))
            using (var grid = new Pen(Color.FromArgb(40, 255, 255, 255)))
            {
                foreach (var fr in new[] { 20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000 }) { float x = X(fr); g.DrawLine(grid, x, a.Y, x, a.Bottom); TextRenderer.DrawText(g, fr >= 1000 ? fr / 1000 + "k" : fr.ToString(), f, new Point((int)x - 10, (int)a.Bottom + 4), Theme.Muted); }
                foreach (var db in new[] { -18, -12, -6, 0, 6, 12, 18 }) { float y = Y(db); g.DrawLine(grid, a.X, y, a.Right, y); TextRenderer.DrawText(g, (db > 0 ? "+" : "") + db, f, new Point(2, (int)y - 7), Theme.Muted); }
            }
            if (Spectrum != null && Spectrum.Length > 1)
            {
                double mx = Spectrum.Max();
                var pts = new List<PointF> { new PointF(a.X, a.Bottom) };
                for (int i = 0; i < Spectrum.Length; i++) { double v = (Spectrum[i] - mx) / 60.0; pts.Add(new PointF(a.X + a.Width * i / (Spectrum.Length - 1f), (float)(a.Bottom - a.Height * Math.Max(0, 1 + v)))); }
                pts.Add(new PointF(a.Right, a.Bottom));
                using (var b = new SolidBrush(Color.FromArgb(45, Theme.Cyan))) g.FillPolygon(b, pts.ToArray());
            }
            var curve = new List<PointF>();
            for (int i = 0; i <= 300; i++) { double fr = 20 * Math.Pow(1000, i / 300.0); double db = Bands.Sum(b => b.Response(fr,Rate)); curve.Add(new PointF(X(fr), Y(Math.Max(-18, Math.Min(18, db))))); }
            using (var pen = new Pen(Theme.Cyan, 2.2f)) g.DrawLines(pen, curve.ToArray());
            for (int i = 0; i < Bands.Count; i++)
            {
                var b = Bands[i]; float x = X(b.F), y = b.Type >= 3 ? Y(0) : Y(b.G);
                using (var br = new SolidBrush(i == sel ? Color.White : Theme.Cyan)) g.FillEllipse(br, x - 6, y - 6, 12, 12);
                using (var f = new Font("Segoe UI", 7.5f)) TextRenderer.DrawText(g, (i + 1).ToString(), f, new Point((int)x - 3, (int)y - 20), Theme.Text);
            }
            using (var f = new Font("Segoe UI", 8f))
                TextRenderer.DrawText(g, sel >= 0 && sel < Bands.Count ? "Band " + (sel + 1) + ": " + EqBand.Names[Bands[sel].Type] + "  " + Bands[sel].F.ToString("0") + " Hz  " + Bands[sel].G.ToString("+0.0;-0.0;0") + " dB  Q " + Bands[sel].Q.ToString("0.00") : "Double-click to add a band · drag · wheel = width · right-click = type / delete",
                    f, new Point((int)a.X + 6, (int)a.Y + 4), Theme.Muted);
        }
    }

    /// Spectrogram picture (FFmpeg showspectrumpic, log frequency 20 Hz - 20 kHz): wheel zooms in time, drag pans,
    /// the cursor shows the time and the frequency under it.
    class SpectrumView : Control
    {
        public Bitmap Image; public double Duration;
        double zoom = 1, offset; Point? last; Point mouse;
        public SpectrumView() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Color.Black; }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); double c = offset + e.X / (double)Width / zoom; zoom = Math.Max(1, Math.Min(64, zoom * (e.Delta > 0 ? 1.4 : 1 / 1.4))); offset = Math.Max(0, Math.Min(1 - 1 / zoom, c - e.X / (double)Width / zoom)); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); last = e.Location; }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); last = null; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); mouse = e.Location;
            if (last != null) { offset = Math.Max(0, Math.Min(1 - 1 / zoom, offset - (e.X - last.Value.X) / (double)Width / zoom)); last = e.Location; }
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Color.Black);
            if (Image == null) { TextRenderer.DrawText(g, "Spectrogram", Font, ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            var srcR = new RectangleF((float)(offset * Image.Width), 0, (float)(Image.Width / zoom), Image.Height);
            g.DrawImage(Image, ClientRectangle, srcR, GraphicsUnit.Pixel);
            using (var f = new Font("Segoe UI", 8f))
            using (var pen = new Pen(Color.FromArgb(120, 255, 255, 255)))
            {
                foreach (var fr in new[] { 50, 100, 500, 1000, 5000, 10000 }) { float y = (float)(Height * (1 - Math.Log10(fr / 20.0) / 3)); g.DrawLine(pen, 0, y, Theme.S(8), y); TextRenderer.DrawText(g, fr >= 1000 ? fr / 1000 + " kHz" : fr + " Hz", f, new Point(Theme.S(10), (int)y - 7), Color.White); }
                if (ClientRectangle.Contains(mouse))
                {
                    double t = (offset + mouse.X / (double)Width / zoom) * Duration, fr = 20 * Math.Pow(1000, 1 - mouse.Y / (double)Height);
                    g.DrawLine(pen, mouse.X, 0, mouse.X, Height);
                    TextRenderer.DrawText(g, TimeSpan.FromSeconds(t).ToString(@"mm\:ss\.ff") + "  ·  " + (fr >= 1000 ? (fr / 1000).ToString("0.00") + " kHz" : fr.ToString("0") + " Hz") + "  ·  zoom ×" + zoom.ToString("0.0"), f, new Point(Math.Min(Width - 230, mouse.X + 8), 6), Color.White);
                }
            }
        }
    }

    /// Phase / stereo analysis: goniometer (Lissajous, M/S), correlation over time, balance.
    class PhaseView : Control
    {
        public float[] Pcm; public int Rate = 48000;
        public PhaseView() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Color.FromArgb(8, 9, 11); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
            if (Pcm == null || Pcm.Length < 4) { TextRenderer.DrawText(g, "Phase analysis", Font, ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
            int sq = Math.Min(Height - Theme.S(20), Width / 2 - Theme.S(20));
            var gr = new Rectangle(Theme.S(10), Theme.S(10), sq, sq);
            using (var pen = new Pen(Color.FromArgb(50, 255, 255, 255)))
            {
                g.DrawEllipse(pen, gr); g.DrawLine(pen, gr.X + sq / 2, gr.Y, gr.X + sq / 2, gr.Bottom); g.DrawLine(pen, gr.X, gr.Y + sq / 2, gr.Right, gr.Y + sq / 2);
                g.DrawLine(pen, gr.X, gr.Y, gr.Right, gr.Bottom); g.DrawLine(pen, gr.Right, gr.Y, gr.X, gr.Bottom);
            }
            int n = Pcm.Length / 2, step = Math.Max(1, n / 30000);
            double peak = 1e-6; for (int i = 0; i < n; i += step) peak = Math.Max(peak, Math.Max(Math.Abs(Pcm[i * 2]), Math.Abs(Pcm[i * 2 + 1])));
            using (var b = new SolidBrush(Color.FromArgb(60, 120, 230, 160)))
                for (int i = 0; i < n; i += step)
                {
                    double l = Pcm[i * 2] / peak, r = Pcm[i * 2 + 1] / peak, m = (l + r) / 2, s = (l - r) / 2;
                    g.FillRectangle(b, (float)(gr.X + sq / 2 - s * sq / 2), (float)(gr.Y + sq / 2 - m * sq / 2), 1.5f, 1.5f);
                }
            // correlation per 100 ms
            var cor = new List<double>(); int win = Rate / 10; double sumL = 0, sumR = 0;
            for (int s0 = 0; s0 + win <= n; s0 += win)
            {
                double lr = 0, ll = 0, rr = 0;
                for (int i = s0; i < s0 + win; i++) { double l = Pcm[i * 2], r = Pcm[i * 2 + 1]; lr += l * r; ll += l * l; rr += r * r; sumL += l * l; sumR += r * r; }
                cor.Add(ll * rr > 1e-12 ? lr / Math.Sqrt(ll * rr) : 1);
            }
            var cg = new Rectangle(gr.Right + Theme.S(24), Theme.S(30), Width - gr.Right - Theme.S(40), Height - Theme.S(80));
            using (var pen = new Pen(Color.FromArgb(50, 255, 255, 255))) { g.DrawRectangle(pen, cg); g.DrawLine(pen, cg.X, cg.Y + cg.Height / 2, cg.Right, cg.Y + cg.Height / 2); }
            if (cor.Count > 1)
            {
                var pts = cor.Select((c, i) => new PointF(cg.X + cg.Width * i / (cor.Count - 1f), (float)(cg.Y + cg.Height * (1 - (c + 1) / 2)))).ToArray();
                using (var pen = new Pen(Theme.Cyan, 1.4f)) g.DrawLines(pen, pts);
            }
            double avg = cor.Count > 0 ? cor.Average() : 1, min = cor.Count > 0 ? cor.Min() : 1;
            double bal = 10 * Math.Log10((sumL + 1e-12) / (sumR + 1e-12));
            using (var f = new Font("Segoe UI", 9f))
            {
                TextRenderer.DrawText(g, "Correlation over time (+1 mono, 0 wide, −1 out of phase)", f, new Point(cg.X, Theme.S(8)), Theme.Muted);
                Color c = min < -0.3 ? Theme.Error : min < 0 ? Theme.Accent1 : Theme.Success;
                TextRenderer.DrawText(g, "Average " + avg.ToString("+0.00;-0.00") + "   ·   minimum " + min.ToString("+0.00;-0.00") + "   ·   balance L/R " + bal.ToString("+0.0;-0.0;0.0") + " dB" +
                    (min < -0.3 ? "   ·   ⚠ phase problems: the sound may vanish in mono" : ""), f, new Point(cg.X, cg.Bottom + Theme.S(10)), c);
            }
        }
    }

    /// 4.1 Audio Lab window: parametric EQ, interactive spectrogram, phase analysis and conventional processing.
    public class AudioLabForm : Form
    {
        public List<EqBand> Bands;
        readonly Job job;
        readonly EqEditor eq;
        readonly SpectrumView spec = new SpectrumView { Dock = DockStyle.Fill };
        readonly PhaseView phase = new PhaseView { Dock = DockStyle.Fill };
        readonly AudioLabSettings treatment;
        readonly FlatBtn applyButton;
        bool specLoading, phaseLoading, exporting;
        volatile bool cancelExport;
        public AudioLabSettings Result { get { var a = treatment.Clone(); a.Eq = Bands.Select(b => b.Clone()).ToList(); return a; } }
        readonly Label status;

        public AudioLabForm(Job job, List<EqBand> bands):this(job,new AudioLabSettings{Enabled=true,EqOn=true,Eq=bands}){}
        public AudioLabForm(Job job, AudioLabSettings settings)
        {
            this.job=job;
            treatment=settings.Clone();treatment.Enabled=true;
            Bands=treatment.Eq.Select(b=>b.Clone()).ToList();
            Text = "FFmpeg Forge Lite — Audio Lab";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9f);
            StartPosition = FormStartPosition.CenterParent; var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(Theme.S(1240), area.Width - 40), Math.Min(Theme.S(780), area.Height - 80));
            MinimumSize = new Size(Theme.S(760), Theme.S(460));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            var tabsBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(48), BackColor = Theme.Panel, Padding = new Padding(Theme.S(10), Theme.S(8), 0, 0) };
            var host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(Theme.S(12)) };
            var pages = new List<Panel>(); var btns = new List<FlatBtn>();
            foreach (var t in new[] { "Parametric EQ", "Spectrogram", "Phase", "Restoration" })
            {
                var p = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Visible = false }; pages.Add(p); host.Controls.Add(p);
                var b = new FlatBtn(t) { Width = Theme.S(150), Height = Theme.S(32), Margin = new Padding(0, 0, Theme.S(6), 0) }; int k = btns.Count;
                b.Click += (s, e) => { for (int i = 0; i < pages.Count; i++) { pages[i].Visible = i == k; btns[i].Toggled = i == k; } if (k == 1 && spec.Image == null) LoadSpectrogram(); if (k == 2 && phase.Pcm == null) LoadPhase(); };
                btns.Add(b); tabsBar.Controls.Add(b);
            }
            // EQ
            eq = new EqEditor(Bands) { Dock = DockStyle.Top, Rate=AudioLabProduction.SupportedRate(job.AudioRate)?job.AudioRate:48000 };
            var eqBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(46), BackColor = Theme.Bg };
            Action<string, Action> preset = (n, a) => { var b = new FlatBtn(n) { Width = Theme.S(150), Height = Theme.S(32), Margin = new Padding(0, Theme.S(6), Theme.S(6), 0) }; b.Click += (s, e) => { a(); eq.Invalidate(); }; eqBar.Controls.Add(b); };
            preset("Flat (reset)", () => Bands.Clear());
            preset("Dialogue clarity", () => { Bands.Clear(); Bands.Add(new EqBand { Type = 3, F = 80, Q = 0.7 }); Bands.Add(new EqBand { Type = 0, F = 250, G = -2.5, Q = 1 }); Bands.Add(new EqBand { Type = 0, F = 3000, G = 3, Q = 1.2 }); Bands.Add(new EqBand { Type = 2, F = 9000, G = 1.5, Q = 0.7 }); });
            preset("Warm", () => { Bands.Clear(); Bands.Add(new EqBand { Type = 1, F = 120, G = 3, Q = 0.7 }); Bands.Add(new EqBand { Type = 2, F = 8000, G = -2, Q = 0.7 }); });
            preset("Bright", () => { Bands.Clear(); Bands.Add(new EqBand { Type = 0, F = 300, G = -1.5, Q = 1 }); Bands.Add(new EqBand { Type = 2, F = 7000, G = 3.5, Q = 0.7 }); });
            preset("Vinyl / radio", () => { Bands.Clear(); Bands.Add(new EqBand { Type = 3, F = 30, Q = 0.7 }); Bands.Add(new EqBand { Type = 0, F = 2500, G = 1.5, Q = 0.9 }); Bands.Add(new EqBand { Type = 4, F = 15000, Q = 0.7 }); });
            pages[0].Controls.Add(new Label { Dock = DockStyle.Top, Height = Theme.S(48), ForeColor = Theme.Muted, Text = "Up to 12 bands (peak, shelves, high / low-pass) applied at the end of the audio chain (FFmpeg equalizer filters). The shaded curve is the average spectrum of the file." });
            pages[0].Controls.Add(eqBar); pages[0].Controls.Add(eq);
            eq.BringToFront(); eqBar.SendToBack();
            // Spectrogram
            pages[1].Controls.Add(spec);
            pages[1].Controls.Add(new Label { Dock = DockStyle.Top, Height = Theme.S(28), ForeColor = Theme.Muted, Text = "Log frequency 20 Hz - 20 kHz · mouse wheel zooms in time, drag to pan · first 10 minutes of the file." });
            // Phase
            pages[2].Controls.Add(phase);
            pages[2].Controls.Add(new Label { Dock = DockStyle.Top, Height = Theme.S(28), ForeColor = Theme.Muted, Text = "Goniometer (vertical = mid / mono, horizontal = side / width) and left-right correlation over the first 60 seconds." });
            // Reuse Lite dark controls; all switches are ordinary FFmpeg filters.
            var treatments = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            Action<string, bool, Action<bool>> check = (name, initial, apply) =>
            {
                var c = new CheckBox { Text = name, Checked=initial, AutoSize = true, ForeColor = Theme.Text, BackColor = Theme.Bg, Margin = new Padding(Theme.S(8)) };
                c.CheckedChanged += (sender, e) => apply(c.Checked);
                treatments.Controls.Add(c);
            };
            Action<string, string[], int, Action<int>> choose = (name, names, initial, apply) =>
            {
                treatments.Controls.Add(new Label { Text = name, AutoSize = true, ForeColor = Theme.Muted });
                var c = new DarkCombo { DropDownStyle = ComboBoxStyle.DropDownList, Width = Theme.S(260), BackColor = Theme.Card, ForeColor = Theme.Text };
                c.Items.AddRange(names); c.SelectedIndex = initial;
                c.SelectedIndexChanged += (sender, e) => apply(c.SelectedIndex);
                treatments.Controls.Add(c);
            };
            check("Spectral denoise (afftdn)",treatment.Denoise==1, v => treatment.Denoise = v ? 1 : 0);
            check("Declip",treatment.Declip, v => treatment.Declip = v);
            check("Declick / crackle",treatment.Declick, v => treatment.Declick = v);
            check("Vinyl restoration",treatment.Vinyl, v => treatment.Vinyl = v);
            check("Enable parametric EQ",treatment.EqOn,v=>treatment.EqOn=v);
            choose("Restoration strength", new[] { "Light", "Balanced", "Strong" }, treatment.Strength, v => treatment.Strength = v);
            choose("Multiband compressor", new[] { "Off", "Gentle", "Broadcast", "Loud" }, treatment.Mbc, v => treatment.Mbc = v);
            var wpe=new FlatBtn("WPE → WAV…"){Width=Theme.S(260),Height=Theme.S(36),Margin=new Padding(Theme.S(8))};
            treatments.Controls.Add(wpe);
            treatments.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(Theme.S(580),0),ForeColor=Theme.Muted,Text="Optional CPU WPE dereverberation: one native 48 kHz mono/stereo track, 1–30 s. Choose a local Python with numpy, scipy, soundfile and nara_wpe. WPE runs before the selected treatments; WAV export only."});
            pages[3].Controls.Add(treatments);
            var foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(56), BackColor = Theme.Side, Padding = new Padding(Theme.S(12), Theme.S(10), Theme.S(12), Theme.S(10)) };
            status = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft, Text = Path.GetFileName(job.Path) };
            var bOk = new FlatBtn("Export WAV") { Dock = DockStyle.Right, Width = Theme.S(150), Primary = true };
            var bCancel = new FlatBtn("Close") { Dock = DockStyle.Right, Width = Theme.S(110) };
            var gap = new Panel { Dock = DockStyle.Right, Width = Theme.S(8), BackColor = Theme.Side };
            applyButton=new FlatBtn("Apply to conversion"){Dock=DockStyle.Right,Width=Theme.S(178),Primary=true};
            applyButton.Click+=(s,e)=>{
                if(exporting)return;
                if(MessageBox.Show(this,"Apply these treatments to the conversion queue? Production supports 44.1/48/88.2/96 kHz mono/stereo audio. MKV with FLAC/PCM can process every original audio track independently (all tracks must qualify); other routes require one audio track. Multiband compression requires at least 48 kHz source audio.","Audio Lab",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
                DialogResult=DialogResult.OK;Close();
            };
            bOk.Primary=false;
            foot.Controls.Add(status); foot.Controls.Add(bCancel); foot.Controls.Add(gap); foot.Controls.Add(bOk);foot.Controls.Add(applyButton);
            bOk.Click += (s, e) => Export(bOk, bCancel);
            wpe.Click+=(s,e)=>Export(bOk,bCancel,true);
            bCancel.Click += (s, e) => { if (exporting) cancelExport = true; else Close(); };
            Controls.Add(host); Controls.Add(tabsBar); Controls.Add(foot);
            pages[0].Visible = true; btns[0].Toggled = true;
            Shown += (sender, e) =>
            {
                if (!File.Exists(job.Path)) return;
                new Thread(() =>
                {
                    try { var pcm = AudioLab.Pcm(job.Path, 0, 60, 48000, 1); var sp = AudioLab.Spectrum(pcm, 48000, 120); Post(() => { eq.Spectrum = sp; eq.Invalidate(); }); }
                    catch (Exception ex) { Post(() => status.Text = "Spectrum: " + ex.Message); }
                }) { IsBackground = true }.Start();
            };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this); }

        void Post(Action a)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)(() => { if (!IsDisposed) a(); })); } catch (InvalidOperationException) { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (exporting) { cancelExport = true; e.Cancel = true; return; }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (spec.Image != null) { spec.Image.Dispose(); spec.Image = null; }
            base.OnFormClosed(e);
        }

        void Export(FlatBtn ok, FlatBtn close,bool useWpe=false)
        {
            if (exporting || !File.Exists(job.Path)) return;
            var settings = Result;
            string python=null;
            if(useWpe){
                string reason=WpeAudio.Check(job,settings);if(reason!=null){status.Text=reason;return;}
                using(var d=new OpenFileDialog{Title="Choose trusted Python with NARA-WPE installed",Filter="Python interpreter (python.exe)|python.exe",CheckFileExists=true}){
                    if(d.ShowDialog(this)!=DialogResult.OK)return;python=d.FileName;
                }
            }
            string output;
            using (var d = new SaveFileDialog { Filter = "WAV audio (*.wav)|*.wav", DefaultExt = "wav",
                FileName = Path.GetFileNameWithoutExtension(job.Path) + " (Audio Lab).wav", OverwritePrompt = false })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                output = Path.GetFullPath(d.FileName);
            }
            if (File.Exists(output) || Directory.Exists(output)) { status.Text = "Choose a new output file; existing files are not overwritten."; return; }
            exporting = true; cancelExport = false; ok.Enabled = false; applyButton.Enabled=false; close.Text = "Cancel";
            status.Text = "Exporting first audio track as 32-bit float WAV…";
            new Thread(() =>
            {
                string error = null; bool success = false;
                string temp = Path.Combine(Path.GetDirectoryName(output), "." + Guid.NewGuid().ToString("N") + ".wav");
                try
                {
                    int code;
                    if(useWpe){WpeAudio.Export(job,python,temp,settings,()=>cancelExport,p=>Post(()=>status.Text="WPE / exporting… "+(p*100).ToString("0")+"%"));code=0;}
                    else code = Fx.Run(AudioLab.ExportArgs(job.Path, temp, settings), job.Duration,
                        p => Post(() => status.Text = "Exporting… " + (p * 100).ToString("0") + "%"), null, () => cancelExport, out error);
                    if (code == 0 && !cancelExport && File.Exists(temp)) { File.Move(temp, output); success = true; }
                }
                catch (Exception ex) { error = ex.Message; }
                finally { try { File.Delete(temp); } catch { } }
                Post(() => { exporting = false; ok.Enabled = true; applyButton.Enabled=true; close.Text = "Close"; status.Text = success ? "Written: " + output : (cancelExport ? "Cancelled." : "Export failed: " + error); });
            }) { IsBackground = true }.Start();
        }

        void LoadSpectrogram()
        {
            if (specLoading || !File.Exists(job.Path)) return;
            specLoading = true; status.Text = "Drawing spectrogram…";
            new Thread(() =>
            {
                string png = Fx.Temp("audiolab", ".png");
                double dur = Math.Min(600, job.Duration > 0 ? job.Duration : 600);
                Bitmap img = null;
                try
                {
                    Fx.Capture("-n -loglevel error -t " + Fx.F(dur) + " -i " + Fx.Q(job.Path)
                        + " -filter_complex \"[0:a:0]showspectrumpic=s=4096x720:legend=0:mode=combined:color=intensity:scale=log:fscale=log:start=20:stop=20000:gain=2[sp]\" -map \"[sp]\" -frames:v 1 " + Fx.Q(png), 300000);
                    using (var stream = new MemoryStream(File.ReadAllBytes(png))) using (var b = new Bitmap(stream)) img = new Bitmap(b);
                    Invoke((Action)(() => { if (spec.Image != null) spec.Image.Dispose(); spec.Image = img; img = null; spec.Duration = dur; spec.Invalidate(); status.Text = "Spectrogram ready."; specLoading = false; }));
                }
                catch (Exception ex) { Post(() => { status.Text = "Spectrogram: " + ex.Message; specLoading = false; }); }
                finally { if (img != null) img.Dispose(); try { File.Delete(png); } catch { } }
            }) { IsBackground = true }.Start();
        }

        void LoadPhase()
        {
            if (phaseLoading || !File.Exists(job.Path)) return;
            if (job.AudioChannels != 2) { status.Text = "Phase display requires a stereo source (first track)."; return; }
            phaseLoading = true;
            new Thread(() =>
            {
                try { var pcm = AudioLab.Pcm(job.Path, 0, 60, 48000, 2); Post(() => { phase.Pcm = pcm; phase.Invalidate(); phaseLoading = false; }); }
                catch (Exception ex) { Post(() => { status.Text = "Phase: " + ex.Message; phaseLoading = false; }); }
            }) { IsBackground = true }.Start();
        }
    }
}
