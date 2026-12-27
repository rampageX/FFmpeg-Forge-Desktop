using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 5.0 — Forge AI Benchmark: the installed models on the user's own video. A sharp part of the video is reduced, each model enlarges it again and
    /// the result is compared with the true picture: speed, fidelity, sharpness, flicker, invented detail, video memory, energy.
    public static class AiBenchmark
    {
        public class Row { public AiRun.M M; public double Fps, Fidelity, Sharp, Flicker = 1, Invented, Vram = -1, Wh = -1, Seconds, Total; public string Error, Png; public bool Best, Running; }
        static string FileName { get { return Path.Combine(AppPaths.DataDir, "ai-benchmark.json"); } }
        static Dictionary<string, double> speeds;
        static Dictionary<string, double> Speeds { get { if (speeds == null) { speeds = new Dictionary<string, double>(); try { var d = MiniJson.Parse(File.ReadAllText(FileName)) as Dictionary<string, object>; if (d != null) foreach (var kv in d) speeds[kv.Key] = Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture); } catch { } } return speeds; } }
        /// Frames of 1920 x 1080 written per second: measured on this computer, else the typical value.
        public static double SpeedOf(AiRun.M m) { double v; return Speeds.TryGetValue(m.Key, out v) && v > 0 ? v : GpuEngine.Best == null ? m.Fps1080 / (m.Family == "ff" ? 8 : 60) : m.Fps1080; }
        public static bool Measured(string key) { return Speeds.ContainsKey(key); }
        public static void SetSpeed(string key, double fps) { Speeds[key] = fps; try { Directory.CreateDirectory(AppPaths.DataDir); File.WriteAllText(FileName, MiniJson.Write(Speeds.ToDictionary(k => k.Key, k => (object)k.Value), true)); } catch { } }
        /// Speed of the clean-up nodes on this processor (frames per second at this size), measured once.
        public static double LabFps(int w, int h)
        {
            double v; if (!Speeds.TryGetValue("framelab", out v)) { var l = new List<LabFrame>(); var r = new Random(5); for (int i = 0; i < 5; i++) { var f = new LabFrame(640, 360) { N = i }; for (int k = 0; k < f.Y.Length; k++) f.Y[k] = (ushort)(300 + (k % 640 + i * 2) / 3 + r.Next(40)); l.Add(f); } var n = new TextureNode(0.4, 0.5); n.Process(l.ToArray()); var sw = Stopwatch.StartNew(); foreach (var f in l) f.Mv = new System.Collections.Concurrent.ConcurrentDictionary<int, FrameLab.Motion>(); n.Process(l.ToArray()); v = 0.23 / Math.Max(0.002, sw.Elapsed.TotalSeconds) * 1.6; SetSpeed("framelab", v); }      // Mpx per second
            return Math.Max(0.05, v / (w * (double)h / 1e6));
        }

        /// The clip: about 1.6 s of the sharpest, liveliest part. Returns the true picture (hr) and the reduced one (lr).
        public static bool Prepare(Job j, int factor, string dir, Action<string> log, Func<bool> cancel, out string hr, out string lr, out Job lj, out string err)
        {
            hr = Path.Combine(dir, "true.mkv"); lr = Path.Combine(dir, "small.mkv"); lj = null; double best = -1, at = j.Duration / 2; for (int i = 0; i < 6 && !cancel(); i++) { double t = j.Duration * (i + 0.5) / 6; var r = RegionAi.Analyse(j.Path, t, j.Width, j.Height, null); if (r == null) continue; double v = r.Texture + r.Faces.Count * 0.15 + r.Text.Count * 0.05; if (v > best) { best = v; at = t; } }
            int m = factor * 2, w = Math.Min(j.Width, 1920), h = (int)Math.Round((double)w * j.Height / j.Width); w -= w % m; h -= h % m; double len = Math.Min(1.6, j.Duration); at = Math.Max(0, Math.Min(j.Duration - len, at - len / 2)); log("Clip: " + len.ToString("0.0") + " s from " + Fx.Time(at, false) + ", " + w / factor + "×" + h / factor + " → " + w + "×" + h);
            int c = Fx.Run("-ss " + Fx.F(at) + " -t " + Fx.F(len) + " -i " + Fx.Q(j.Path) + " -map 0:v:0 -an -vf \"scale=" + w + ":" + h + ":flags=lanczos,setsar=1\" " + AiRun.Lossless + " " + Fx.Q(hr), len, null, null, cancel, out err); if (c != 0) return false; c = Fx.Run("-i " + Fx.Q(hr) + " -vf \"scale=iw/" + factor + ":ih/" + factor + ":flags=area\" " + AiRun.Lossless + " " + Fx.Q(lr), len, null, null, cancel, out err); if (c != 0) return false; lj = Fx.Info(lr); if (j.FpsNum > 0) { lj.FpsNum = j.FpsNum; lj.FpsDen = j.FpsDen; } return true;
        }

        public static void Test(Row r, Job lj, string hr, string dir, Action<double> prog, Action<string> log, Func<bool> cancel)
        {
            var hj = Fx.Info(hr); string o = Path.Combine(dir, r.M.Key + ".mkv"); double base0 = GpuEngine.Gpus(true).Where(g => g.Nvidia).Sum(g => g.TotalGb - g.FreeGb), peak = 0, energy = 0; bool nv = GpuEngine.Gpus().Any(g => g.Nvidia), stop = false;
            var w = new Thread(() => { var t0 = DateTime.Now; while (!stop) { var l = GpuEngine.Gpus(true).Where(g => g.Nvidia).ToList(); var t1 = DateTime.Now; double dt = (t1 - t0).TotalSeconds; t0 = t1; if (l.Count > 0) { peak = Math.Max(peak, l.Sum(g => g.TotalGb - g.FreeGb)); energy += l.Sum(g => Math.Max(0, g.Power)) * dt / 3600; } Thread.Sleep(250); } }) { IsBackground = true }; if (nv) w.Start();
            string e; var sw = Stopwatch.StartNew(); double first = -1, lastT = 0, lastP = 0; int c = AiRun.Video(lj, r.M.Key, hj.Width, hj.Height, AiRun.Lossless, o, false, p => { if (first < 0 && p > 0.01) { first = sw.Elapsed.TotalSeconds; lastP = p; } lastT = sw.Elapsed.TotalSeconds; prog(p); }, log, cancel, out e); r.Seconds = sw.Elapsed.TotalSeconds; stop = true; if (nv) w.Join(1500); if (c != 0) { r.Error = (e ?? "failed").Split('\n').Last(x => x.Trim().Length > 0).Trim(); return; }
            // speed without the loading time of the model
            int frames = SmartEncode.CountFrames(o); double net = first > 0 && lastT - first > 0.4 && r.M.Family != "ff" ? (lastT - first) / Math.Max(0.2, 1 - lastP) : r.Seconds; r.Fps = frames / Math.Max(0.05, net); SetSpeed(r.M.Key, r.Fps * hj.Width * hj.Height / 2073600.0); if (nv) { r.Vram = Math.Max(0, peak - base0); r.Wh = energy / Math.Max(1, frames) * 1000; }      // Wh for 1000 frames
            int W = Math.Min(960, hj.Width) & ~1, H = (int)Math.Round((double)W * hj.Height / hj.Width / 2) * 2, n = Math.Min(8, frames); var a = FrameLab.Grab(o, 0.2, n, null, W, H); var b = FrameLab.Grab(hr, 0.2, n, null, W, H); if (a.Count > 0 && b.Count > 0) { var q = AiMeasure.Compare(a, b); r.Fidelity = q.Fidelity; r.Sharp = q.Sharpness; r.Flicker = q.Flicker; r.Invented = q.Invented; }
            r.Png = Path.Combine(dir, r.M.Key + ".png"); Fx.Capture("-y -loglevel error -ss 0.4 -i " + Fx.Q(o) + " -frames:v 1 " + Fx.Q(r.Png)); try { File.Delete(o); } catch { }
        }

        /// The best compromise for this computer: quality first, then speed; a model that does not fit in the memory cannot win.
        public static Row Recommend(List<Row> l, double minutesOfVideo, string wish)
        {
            var ok = l.Where(r => r.Error == null && r.Fps > 0).ToList(); if (ok.Count == 0) return null; double sf = wish == "speed" ? 34 : wish == "quality" ? 5 : 15;
            foreach (var r in ok) r.Total = r.Fidelity * 0.9 - Math.Max(0, r.Invented - 2) * 1.1 - Math.Max(0, r.Flicker - 1.15) * 22 - Math.Abs(Math.Min(0, r.Sharp - 92)) * 0.22 - Math.Max(0, r.Sharp - 135) * 0.15 + sf * Math.Log10(Math.Max(0.05, r.Fps) + 0.2); foreach (var r in l) r.Best = false; var b = ok.OrderByDescending(r => r.Total).First(); b.Best = true; return b;
        }
    }

    /// Forge AI Benchmark window.
    public class AiBenchmarkForm : Studio5
    {
        class Bars : Control
        {
            public List<AiBenchmark.Row> L = new List<AiBenchmark.Row>(); public int Metric, Sel = -1; public event Action Picked; public static readonly string[] Names = { "Speed", "Fidelity", "Sharpness", "Temporal stability", "AI artefacts", "Video memory", "Energy" };
            public Bars() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; Dock = DockStyle.Fill; }
            int RowH { get { return Math.Max(Theme.S(34), Math.Min(Theme.S(54), Height / Math.Max(1, L.Count))); } }
            protected override void OnMouseClick(MouseEventArgs e) { int i = e.Y / RowH; if (i < L.Count) { Sel = i; Invalidate(); if (Picked != null) Picked(); } }
            public static double Val(AiBenchmark.Row r, int m) { switch (m) { case 0: return r.Fps; case 1: return r.Fidelity; case 2: return r.Sharp; case 3: return r.Flicker > 0 ? Math.Min(100, 100 / r.Flicker) : 0; case 4: return r.Invented; case 5: return Math.Max(0, r.Vram); default: return Math.Max(0, r.Wh); } }
            public static string Txt(AiBenchmark.Row r, int m) { double v = Val(r, m); switch (m) { case 0: return v.ToString(v < 10 ? "0.0" : "0") + " FPS"; case 1: return v.ToString("0.0") + " %"; case 2: return v.ToString("0") + " %"; case 3: return v.ToString("0") + " %"; case 4: return v.ToString("0.0") + " %"; case 5: return r.Vram < 0 ? "—" : v.ToString("0.0") + " GB"; default: return r.Wh < 0 ? "—" : v.ToString("0.0") + " Wh / 1000 frames"; } }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias; var l = L; double mx = Math.Max(Metric == 1 || Metric == 3 ? 100 : 0.001, l.Where(r => r.Error == null).Select(r => Val(r, Metric)).DefaultIfEmpty(1).Max());
                using (var f = new Font("Segoe UI Semibold", 10f)) using (var f2 = new Font("Segoe UI", 8.75f))
                    for (int i = 0; i < l.Count; i++)
                    {
                        var r = l[i]; int y = i * RowH, w = Width - Theme.S(12); if (i == Sel) using (var p = Theme.Round(new RectangleF(0, y + 1, Width - 1, RowH - 2), 6)) using (var b = new SolidBrush(Theme.CardHover)) g.FillPath(b, p); bool ok = r.Error == null && r.Fps > 0; int x = Theme.S(6);
                        TextRenderer.DrawText(g, r.M.Name, f, new Point(x, y + Theme.S(5)), ok || r.Running ? Theme.Text : Theme.Muted, TextFormatFlags.NoPadding); if (r.Best) { int tw = TextRenderer.MeasureText(g, r.M.Name, f, Size.Empty, TextFormatFlags.NoPadding).Width; var br = new RectangleF(x + tw + Theme.S(10), y + Theme.S(5), Theme.S(104), Theme.S(18)); using (var p = Theme.Round(br, Theme.S(9))) using (var b = new SolidBrush(Theme.Success)) g.FillPath(b, p); TextRenderer.DrawText(g, "Recommended", f2, Rectangle.Round(br), Color.FromArgb(8, 30, 22), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding); }
                        string t = r.Running ? "running…" : ok ? Txt(r, Metric) : r.Error ?? "waiting"; TextRenderer.DrawText(g, t.Length > 70 ? t.Substring(0, 70) + "…" : t, ok ? f : f2, new Rectangle(x, y + Theme.S(5), w - x, Theme.S(20)), ok ? Theme.Text : Theme.Muted, TextFormatFlags.Right | TextFormatFlags.NoPadding);
                        var tr = new RectangleF(x, y + RowH - Theme.S(14), w - x, Theme.S(7)); using (var p = Theme.Round(tr, tr.Height / 2)) using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p); if (ok) { float bw = (float)Math.Max(tr.Height, tr.Width * Val(r, Metric) / mx); var rr = new RectangleF(tr.X, tr.Y, bw, tr.Height); using (var p = Theme.Round(rr, tr.Height / 2)) using (var b = new SolidBrush(r.Best ? Theme.Success : Metric >= 4 ? Theme.Accent1 : Theme.Cyan)) g.FillPath(b, p); }
                    }
            }
        }
        readonly TextBox file; readonly ComboBox factor, wish; readonly Bars bars; readonly Tiles5 tiles; readonly FrameView view; readonly Label advice; readonly List<FlatBtn> tabs = new List<FlatBtn>(); Bitmap truth; float split = 0.5f; string dir; List<AiBenchmark.Row> rows;
        public AiBenchmarkForm(string f) : base("Forge AI Benchmark", "The installed models, on your video and your graphics card", "chart", 1320, 820)
        {
            Act("Compare", "play", Go, true); wish = MkCombo(null, 170, 1, "Speed first", "Balanced", "Quality first"); wish.Margin = new Padding(Theme.S(6), Theme.S(5), 0, 0); Actions.Controls.Add(wish); factor = MkCombo(null, 70, 0, "×2", "×4"); factor.Margin = wish.Margin; Actions.Controls.Add(factor); wish.SelectedIndexChanged += (s, e) => { if (rows != null) Advice(); };
            var fb = new Panel { Dock = DockStyle.Top, Height = Theme.S(44), BackColor = Theme.Bg }; file = new TextBox { Dock = DockStyle.Fill, Text = f ?? "", BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle }; var bb = new FlatBtn("Choose a video…") { Dock = DockStyle.Right, Width = Theme.S(176), Icon = "folder" }; bb.Click += (s, e) => { var x = Pick(VideoFilter); if (x != null) file.Text = x; }; fb.Controls.Add(file); fb.Controls.Add(new Panel { Dock = DockStyle.Right, Width = Theme.S(8), BackColor = Theme.Bg }); fb.Controls.Add(bb);
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Theme.Bg }; t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            var c1 = new Card5 { Title = "Comparison of the AI engines", Icon = "chart", Dock = DockStyle.Fill, Margin = new Padding(0, 0, Theme.S(6), 0) }; var tb = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(70), BackColor = Theme.Panel }; bars = new Bars(); for (int i = 0; i < Bars.Names.Length; i++) { int k = i; var b = MkBtn(tb, Bars.Names[i], null, () => { bars.Metric = k; for (int q = 0; q < tabs.Count; q++) tabs[q].Toggled = q == k; bars.Invalidate(); }); b.Height = Theme.S(28); b.Toggled = i == 0; tabs.Add(b); } c1.Controls.Add(bars); c1.Controls.Add(tb); bars.BringToFront();
            var rp = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Margin = new Padding(Theme.S(6), 0, 0, 0), BackColor = Theme.Bg }; rp.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); rp.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(214)));
            var c2 = new Card5 { Title = "Result (right) against the true picture (left)", Icon = "image", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, Theme.S(6)) }; view = new FrameView { Dock = DockStyle.Fill, Hint = "Click a model after the test to see its picture." }; c2.Controls.Add(view); view.Overlay += (s, e) => { if (truth == null) return; var r = view.Fit; float x = r.X + r.Width * split; e.Graphics.SetClip(new RectangleF(r.X, r.Y, x - r.X, r.Height)); e.Graphics.DrawImage(truth, r); e.Graphics.ResetClip(); using (var p = new Pen(Color.White, 2)) e.Graphics.DrawLine(p, x, r.Y, x, r.Bottom); }; MouseEventHandler mv = (s, e) => { if (e.Button != MouseButtons.Left) return; var r = view.Fit; if (r.Width > 0) { split = Math.Max(0, Math.Min(1, (e.X - r.X) / r.Width)); view.Invalidate(); } }; view.MouseDown += mv; view.MouseMove += mv;
            var c3 = new Card5 { Title = "Recommendation", Icon = "sparkle", Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(6), 0, 0) }; tiles = new Tiles5 { Dock = DockStyle.Bottom, Items = new List<string[]> { new[] { "Speed", "—" }, new[] { "Fidelity", "—" }, new[] { "Stability", "—" }, new[] { "Artefacts", "—" } } }; advice = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Text, Text = "Press Compare: a short part of your video is reduced, every installed model enlarges it again, and the results are measured against the real picture." }; c3.Controls.Add(advice); c3.Controls.Add(tiles); rp.Controls.Add(c2, 0, 0); rp.Controls.Add(c3, 0, 1); t.Controls.Add(c1, 0, 0); t.Controls.Add(rp, 1, 0); Body.Controls.Add(t); Body.Controls.Add(fb);
            bars.L = AiRun.All.Select(m => new AiBenchmark.Row { M = m, Error = AiRun.Missing(m) == null ? null : "not installed" }).OrderBy(r => r.Error != null).ToList(); bars.Picked += () => Show_(bars.L[bars.Sel]);
        }
        void Show_(AiBenchmark.Row r) { if (r.Png == null || !File.Exists(r.Png)) return; try { view.Image = new Bitmap(new MemoryStream(File.ReadAllBytes(r.Png))); if (truth == null) truth = new Bitmap(new MemoryStream(File.ReadAllBytes(Path.Combine(dir, "true.png")))); } catch { } Tile(r); }
        void Tile(AiBenchmark.Row r) { tiles.Items = new List<string[]> { new[] { "Speed", Bars.Txt(r, 0), r.M.Name }, new[] { "Fidelity", Bars.Txt(r, 1), "to the true picture" }, new[] { "Stability", Bars.Txt(r, 3), "frame to frame" }, new[] { "AI artefacts", Bars.Txt(r, 4), "of the picture" }, new[] { "VRAM", Bars.Txt(r, 5), r.Wh >= 0 ? r.Wh.ToString("0.0") + " Wh / 1000 fr." : "" } }; tiles.Invalidate(); }
        void Advice() { var b = AiBenchmark.Recommend(rows, 0, new[] { "speed", "balanced", "quality" }[wish.SelectedIndex]); bars.Invalidate(); if (b == null) { advice.Text = "No model could run."; return; } var g = GpuEngine.Best; advice.Text = "For this video" + (g != null ? " on your " + g.Name : " on this processor") + ": " + b.M.Name + (b.M.Note.Length > 0 ? " (" + b.M.Note + ")" : "") + ".\r\nOne hour of 1080p at 25 fps would take about " + AutoPilot3.Time(90000 / Math.Max(0.01, AiBenchmark.SpeedOf(b.M))) + ". AutoPilot 3.0 now uses the speeds measured here for its estimates."; Tile(b); if (bars.Sel < 0) { bars.Sel = bars.L.IndexOf(b); Show_(b); } }
        public void Go()
        {
            string f = file.Text.Trim(); if (!File.Exists(f)) { Say("Choose a video."); return; } int k = factor.SelectedIndex == 1 ? 4 : 2; rows = AiRun.Ready.Select(m => new AiBenchmark.Row { M = m }).ToList(); bars.L = rows.Concat(AiRun.All.Where(m => AiRun.Missing(m) != null).Select(m => new AiBenchmark.Row { M = m, Error = "not installed" })).ToList(); bars.Sel = -1; truth = null; view.Image = null; bars.Invalidate();
            Work(() =>
            {
                dir = Fx.TempDir(Path.Combine("aibench", Guid.NewGuid().ToString("N").Substring(0, 8))); string hr, lr, e; Job lj; Say("Preparing the clip…"); if (!AiBenchmark.Prepare(Fx.Info(f), k, dir, Say, () => Stop, out hr, out lr, out lj, out e)) { Say("The clip could not be made: " + e); return; } Fx.Capture("-y -loglevel error -ss 0.4 -i " + Fx.Q(hr) + " -frames:v 1 " + Fx.Q(Path.Combine(dir, "true.png")));
                int i = 0; foreach (var r in rows) { if (Stop) break; Say("Testing " + r.M.Name + "… (" + (i + 1) + " / " + rows.Count + ")"); r.Running = true; UI(() => bars.Invalidate()); int ii = i; AiBenchmark.Test(r, lj, hr, dir, p => Prog((ii + p) / rows.Count), l => { }, () => Stop); r.Running = false; i++; UI(() => { bars.Invalidate(); }); } Prog(1); Say(Stop ? "Stopped." : "Finished: " + rows.Count(r => r.Error == null) + " engines compared.");
            }, Advice);
        }
    }
}
