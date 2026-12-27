using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.1 Forge AutoPilot: measures a video (noise, blur, compression artefacts, camera shake, colour, interlacing,
    /// flicker, black & white) and proposes the restoration pipeline, the resolution and the encoding.
    public class AutoPilotReport
    {
        public string File, Specs, Error;
        public int Noise, Blur, Compression, Instability, Color, Flicker;
        public bool Interlaced, Mono;
        public string SourceGuess = "custom", Notes = "", Raw = "";
        public int TargetW, TargetH;
        public double Fps;
        public string Thumb;
        public List<AutoPilotStep> Steps = new List<AutoPilotStep>();
        public RestoreSettings Restore = new RestoreSettings { Enabled = true };
        public bool UseSeed, UseScale, UseQtgmc, UseRife, UseQc = true;
    }

    public class AutoPilotStep
    {
        public string Key, Title, Detail;
        public bool On = true, Optional;
        public AutoPilotStep(string k, string t, string d, bool optional = false) { Key = k; Title = t; Detail = d; Optional = optional; On = !optional; }
    }

    public static class AutoPilot
    {
        static double Num(string s) { double v; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0; }
        static string Q(string x) { return "\"" + x + "\""; }
        static int Clamp(double v) { return (int)Math.Round(Math.Max(0, Math.Min(100, v))); }
        static string Esc(string p) { return p.Replace("\\", "/").Replace(":", "\\:").Replace("'", ""); }

        /// Gray frames (W×H, 8-bit) of `seconds` from `at`.
        static List<byte[]> Gray(string path, double at, double seconds, int w, int h)
        {
            var frames = new List<byte[]>();
            var psi = new System.Diagnostics.ProcessStartInfo(Runner.FFmpeg, "-hide_banner -nostdin -loglevel error -ss " + at.ToString("0.###", CultureInfo.InvariantCulture) + " -t " +
                      seconds.ToString("0.###", CultureInfo.InvariantCulture) + " -i " + Q(path) + " -map 0:v:0 -an -sn -vf \"scale=" + w + ":" + h + ":flags=area,format=gray\" -f rawvideo -")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                p.ErrorDataReceived += (s, e) => { };
                p.BeginErrorReadLine();
                var st = p.StandardOutput.BaseStream;
                int n = w * h;
                while (frames.Count < 400)
                {
                    var b = new byte[n]; int got = 0;
                    while (got < n) { int r = st.Read(b, got, n - got); if (r <= 0) break; got += r; }
                    if (got < n) break;
                    frames.Add(b);
                }
                try { if (!p.HasExited) p.Kill(); } catch { }
                p.WaitForExit(5000);
            }
            return frames;
        }

        /// Immerkær noise estimate on the flattest 85 % of the picture (edges excluded), in 8-bit levels.
        internal static double NoiseSigma(byte[] f, int w, int h)
        {
            var vals = new List<double>(); var grads = new List<int>();
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int i = y * w + x;
                    int lap = f[i - w - 1] - 2 * f[i - w] + f[i - w + 1] - 2 * f[i - 1] + 4 * f[i] - 2 * f[i + 1] + f[i + w - 1] - 2 * f[i + w] + f[i + w + 1];
                    int gx = f[i + 1] - f[i - 1], gy = f[i + w] - f[i - w];
                    vals.Add(Math.Abs(lap)); grads.Add(Math.Abs(gx) + Math.Abs(gy));
                }
            if (vals.Count == 0) return 0;
            var sorted = grads.ToArray(); Array.Sort(sorted);
            int lim = sorted[(int)(sorted.Length * 0.85)];
            double sum = 0; int cnt = 0;
            for (int k = 0; k < vals.Count; k++) if (grads[k] <= lim) { sum += vals[k]; cnt++; }
            return cnt == 0 ? 0 : Math.Sqrt(Math.PI / 2) * sum / (6.0 * cnt);
        }

        /// Global shift between two frames (SAD search ±r px on a 160-px wide copy).
        static PointF Shift(byte[] a, byte[] b, int w, int h, int r)
        {
            long best = long.MaxValue; int bx = 0, by = 0;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    long sad = 0;
                    for (int y = r; y < h - r; y += 2)
                    {
                        int ia = y * w, ib = (y + dy) * w + dx;
                        for (int x = r; x < w - r; x += 2) sad += Math.Abs(a[ia + x] - b[ib + x]);
                    }
                    if (sad < best) { best = sad; bx = dx; by = dy; }
                }
            return new PointF(bx, by);
        }

        static byte[] Down(byte[] f, int w, int h, int w2, int h2)
        {
            var o = new byte[w2 * h2];
            for (int y = 0; y < h2; y++) for (int x = 0; x < w2; x++) o[y * w2 + x] = f[(y * h / h2) * w + x * w / w2];
            return o;
        }

        public static AutoPilotReport Analyze(Job job, Action<string> status, Func<bool> cancel)
        {
            var r = new AutoPilotReport { File = job.Path };
            try
            {
                if (!job.Probed) Runner.Probe(job);
                if (!job.HasVideo || job.Width <= 0) { r.Error = "This file has no video picture."; return r; }
                r.Fps = job.FpsNum > 0 && job.FpsDen > 0 ? (double)job.FpsNum / job.FpsDen : 0;
                r.Specs = job.Width + " × " + job.Height + (r.Fps > 0 ? " · " + r.Fps.ToString("0.###", CultureInfo.InvariantCulture) + " FPS" : "") + " · " + (job.VideoCodec ?? "?").ToUpperInvariant();
                double dur = job.Duration > 0 ? job.Duration : 10;
                double t0 = dur > 30 ? dur * 0.15 : 0, len = Math.Min(20, Math.Max(1, dur - t0));
                string ss = "-ss " + t0.ToString("0.###", CultureInfo.InvariantCulture) + " -t " + len.ToString("0.###", CultureInfo.InvariantCulture) + " ";
                // thumbnail
                try { r.Thumb = Path.Combine(Path.GetTempPath(), "FFmpegForge-autopilot-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".jpg");
                      Runner.RunCapture(Runner.FFmpeg, "-hide_banner -nostdin -y -loglevel error -ss " + (t0 + len / 2).ToString("0.###", CultureInfo.InvariantCulture) + " -i " + Q(job.Path) + " -map 0:v:0 -frames:v 1 -vf \"scale=320:-2\" -q:v 3 " + Q(r.Thumb), 30000); } catch { }

                // 1. interlacing
                status("Interlacing (idet)…");
                string o = Runner.RunCapture(Runner.FFmpeg, "-hide_banner -nostdin " + ss + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -vf idet -frames:v 600 -f null -", 120000);
                var m = Regex.Match(o, @"Multi frame detection:\s*TFF:\s*(\d+)\s*BFF:\s*(\d+)\s*Progressive:\s*(\d+)");
                if (m.Success) { double tff = Num(m.Groups[1].Value), bff = Num(m.Groups[2].Value), pr = Num(m.Groups[3].Value); r.Interlaced = tff + bff > 0.4 * (tff + bff + pr) && tff + bff > 10; }
                string fo = job.FieldOrder ?? "";
                if (fo == "tt" || fo == "bb" || fo == "tb" || fo == "bt") r.Interlaced = true;
                if (cancel()) return null;

                // 2. blur, blocks, colour (FFmpeg blurdetect / blockdetect / signalstats on 5 frames per second)
                status("Sharpness, compression and colour…");
                string mf = Path.Combine(Path.GetTempPath(), "FFmpegForge-ap-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt");
                Runner.RunCapture(Runner.FFmpeg, "-hide_banner -nostdin -loglevel error " + ss + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -vf \"" + (r.Interlaced ? "bwdif," : "") +
                                  "fps=5,scale=640:-2,format=yuv420p,signalstats,blurdetect,blockdetect,metadata=print:file='" + Esc(mf) + "'\" -f null -", 300000);
                string mt = System.IO.File.Exists(mf) ? System.IO.File.ReadAllText(mf) : "";
                try { System.IO.File.Delete(mf); } catch { }
                Func<string, double> avg = k => { var v = Regex.Matches(mt, Regex.Escape(k) + @"=([-0-9.]+)").Cast<Match>().Select(x => Num(x.Groups[1].Value)).ToList(); return v.Count == 0 ? double.NaN : v.Average(); };
                double blur = avg("lavfi.blur"), block = avg("lavfi.block"), sat = avg("lavfi.signalstats.SATAVG"), satMax = avg("lavfi.signalstats.SATMAX"),
                       u = avg("lavfi.signalstats.UAVG"), v2 = avg("lavfi.signalstats.VAVG"), ymin = avg("lavfi.signalstats.YLOW"), ymax = avg("lavfi.signalstats.YHIGH");
                if (!double.IsNaN(blur)) r.Blur = Clamp((blur - 6.2) * 25);
                if (!double.IsNaN(block)) r.Compression = Clamp((block - 1.15) * 65);
                if (!double.IsNaN(satMax)) r.Mono = satMax < 8;
                if (!double.IsNaN(u) && !double.IsNaN(v2))
                {
                    double cast = Math.Sqrt((u - 128) * (u - 128) + (v2 - 128) * (v2 - 128));
                    double range = !double.IsNaN(ymax) && !double.IsNaN(ymin) ? ymax - ymin : 200;
                    r.Color = r.Mono ? Clamp(Math.Max(0, 120 - range) * 0.8) : Clamp(Math.Max(0, cast - 4) * 4 + Math.Max(0, 22 - sat) * 2 + Math.Max(0, 120 - range) * 0.5);
                }
                if (cancel()) return null;

                // 3. noise, flicker, shake (gray frames analysed here)
                status("Noise, flicker and camera shake…");
                int gw = 480, gh = Math.Max(2, (int)Math.Round(480.0 * job.Height / job.Width / 2) * 2);
                var sig = new List<double>(); var fl = new List<double>(); var jit = new List<double>();
                foreach (var pos in new[] { 0.2, 0.5, 0.8 })
                {
                    double at = Math.Max(0, Math.Min(dur - 2.2, dur * pos));
                    var fr = Gray(job.Path, at, Math.Min(2.0, dur), gw, gh);
                    if (fr.Count < 3) continue;
                    for (int i = 0; i < fr.Count; i += Math.Max(1, fr.Count / 6)) sig.Add(NoiseSigma(fr[i], gw, gh));
                    var means = fr.Select(f => f.Average(b => (double)b)).ToList();
                    for (int i = 1; i + 1 < means.Count; i++) fl.Add(Math.Abs(means[i] - (means[i - 1] + means[i + 1]) / 2));
                    int dw = 160, dh = Math.Max(2, gh * 160 / gw);
                    var small = fr.Select(f => Down(f, gw, gh, dw, dh)).ToList();
                    var path = new List<PointF> { new PointF(0, 0) };
                    for (int i = 1; i < small.Count; i++) { var s = Shift(small[i - 1], small[i], dw, dh, 6); var last = path[path.Count - 1]; path.Add(new PointF(last.X + s.X, last.Y + s.Y)); }
                    var dev = new List<double>();
                    for (int i = 0; i < path.Count; i++)
                    {
                        int a = Math.Max(0, i - 7), b = Math.Min(path.Count - 1, i + 7);
                        double mx = 0, my = 0; for (int k = a; k <= b; k++) { mx += path[k].X; my += path[k].Y; }
                        mx /= b - a + 1; my /= b - a + 1;
                        dev.Add(Math.Sqrt((path[i].X - mx) * (path[i].X - mx) + (path[i].Y - my) * (path[i].Y - my)));
                    }
                    jit.Add(dev.Average());
                    if (cancel()) return null;
                }
                r.Raw = string.Format(CultureInfo.InvariantCulture, "blur={0:0.00} block={1:0.000} sat={2:0.0} satmax={3:0.0} u={4:0.0} v={5:0.0} range={6:0.0} sigma={7:0.00} flick={8:0.000} jit={9:0.000}",
                    blur, block, sat, satMax, u, v2, ymax - ymin, sig.Count > 0 ? sig.OrderBy(x => x).ElementAt(sig.Count / 2) : -1, fl.Count > 0 ? fl.Average() : -1, jit.Count > 0 ? jit.Average() : -1);
                if (sig.Count > 0) { sig.Sort(); r.Noise = Clamp((sig[sig.Count / 2] - 0.7) * 30); }
                if (fl.Count > 0) r.Flicker = Clamp((fl.Average() - 0.3) * 12);
                if (jit.Count > 0) r.Instability = Clamp(jit.Average() * 25);

                Recommend(job, r);
            }
            catch (Exception ex) { r.Error = ex.Message; }
            return r;
        }

        static void Recommend(Job job, AutoPilotReport r)
        {
            var re = r.Restore;
            int sd = Math.Max(r.Noise, Math.Max(r.Compression, r.Blur));
            re.Strength = sd >= 70 ? 2 : sd >= 40 ? 1 : 0;
            // source type
            bool sdRes = job.Height <= 600;
            if (r.Mono && (r.Instability > 30 || r.Flicker > 25)) r.SourceGuess = "film";
            else if (sdRes && r.Interlaced && r.Noise >= 35) r.SourceGuess = "vhs";
            else if (sdRes && (job.VideoCodec ?? "").Contains("mpeg2")) r.SourceGuess = "dvd";
            else if (r.Compression >= 55) r.SourceGuess = "compressed";
            else if (!sdRes && r.Instability >= 35) r.SourceGuess = "phone";
            Restoration.ApplyPreset(re, r.SourceGuess == "custom" ? "custom" : r.SourceGuess);
            re.Source = "auto";
            // measured needs on top of the source type
            if (r.Compression >= 40) { re.Deblock = true; re.Deband = true; }
            if (r.Noise >= 35) re.Denoise = true;
            if (r.Flicker >= 30) re.Deflicker = true;
            if (r.Instability >= 40) re.Stabilize = true;
            if (r.Color >= 35 && !r.Mono) re.Color = true;
            if (r.Mono && AiExtras.Colorize) re.Colorize = false;     // offered as an optional step below
            re.AutoDeint = true;

            r.UseQtgmc = r.Interlaced;
            if (r.Interlaced) r.Steps.Add(new AutoPilotStep("deint", "QTGMC — Deinterlacing", Qtgmc.Ready ? "QTGMC is installed (best quality)." : "QTGMC not installed: FFmpeg bwdif is used (install QTGMC in AI Models)."));
            var clean = new List<string>();
            if (re.Deblock) clean.Add("compression artefacts"); if (re.Denoise) clean.Add("noise"); if (re.Repair) clean.Add("damaged frames"); if (re.Dust) clean.Add("dust / scratches");
            if (re.Vhs) clean.Add("VHS defects"); if (re.Deflicker) clean.Add("flicker"); if (re.Stabilize) clean.Add("camera shake"); if (re.Deband) clean.Add("banding");
            if (clean.Count > 0) r.Steps.Add(new AutoPilotStep("clean", "Correction of " + (re.Deblock ? "compression artefacts" : clean[0]), "Restoration Studio: " + string.Join(", ", clean.ToArray()) + "."));
            // target resolution
            if (job.Height <= 600) { r.TargetW = 1920; r.TargetH = 1080; }
            else if (job.Height <= 1100) { r.TargetW = 3840; r.TargetH = 2160; }
            else { r.TargetW = job.Width; r.TargetH = job.Height; }
            if (r.TargetH > job.Height)
            {
                if (SeedEngine.Ready && r.TargetH <= 2160) { r.UseSeed = true; r.Steps.Add(new AutoPilotStep("seed", "SeedVR2 — Restoration and upscale", "AI restoration to " + r.TargetW + " × " + r.TargetH + " (NVIDIA CUDA).")); }
                else { r.UseScale = true; r.Steps.Add(new AutoPilotStep("scale", "FSR — GPU upscale", "AMD FSR 1 to " + r.TargetW + " × " + r.TargetH + (SeedEngine.Ready ? "" : " (install SeedVR2 in AI Models for AI restoration)") + ".")); }
            }
            if (re.Color) r.Steps.Add(new AutoPilotStep("color", "Colour correction", "Automatic white balance and levels."));
            if (r.Mono) r.Steps.Add(new AutoPilotStep("colorize", "Colorization (AI)", AiExtras.Colorize ? "Black & white source: colours added by the ECCV16 network." : "Black & white source: install Colorization in AI Models to colourise it.", true));
            if (r.Fps > 0 && r.Fps <= 30) r.Steps.Add(new AutoPilotStep("rife", "RIFE — Optional interpolation", RifeEngine.Ready ? "×2 frame rate (" + (r.Fps * (r.Interlaced ? 4 : 2)).ToString("0.##", CultureInfo.InvariantCulture) + " fps)." : "Install RIFE in AI Models to double the frame rate.", true));
            r.Steps.Add(new AutoPilotStep("encode", "HEVC 10-bit — Encoding", "H.265 10-bit (libx265), very high quality, MKV."));
            r.Steps.Add(new AutoPilotStep("qc", "Final quality check", "VMAF / PSNR / SSIM against the source after the export."));
            r.Notes = (r.Interlaced ? "Interlaced source" : "Progressive source") + (r.Mono ? ", black & white" : "") +
                      (r.Noise >= 60 ? ", heavy noise" : r.Noise >= 35 ? ", noticeable noise" : "") + (r.Compression >= 60 ? ", strong compression" : "") +
                      (r.Instability >= 50 ? ", shaky" : "") + (r.Flicker >= 40 ? ", flicker" : "");
        }
    }

    /// Score bar (0-100): green, amber, red.
    class ScoreBar : Control
    {
        public string Label; public int Value;
        public ScoreBar(string label, int v) { Label = label; Value = v; Height = Theme.S(46); SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
            using (var f = new Font("Segoe UI", 10f))
            {
                TextRenderer.DrawText(g, Label, f, new Rectangle(0, 0, Width, Theme.S(22)), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, Value + "/100", f, new Rectangle(0, 0, Width, Theme.S(22)), Theme.Text, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
            var r = new RectangleF(0, Theme.S(28), Width - 1, Theme.S(9));
            using (var p = Theme.Round(r, r.Height / 2)) using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
            Color c = Value >= 70 ? Color.FromArgb(226, 118, 96) : Value >= 40 ? Color.FromArgb(214, 166, 74) : Color.FromArgb(94, 168, 140);
            var fr = new RectangleF(0, r.Y, Math.Max(r.Height, r.Width * Value / 100f), r.Height);
            using (var p = Theme.Round(fr, r.Height / 2)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }
    }

    /// The AutoPilot window: source card, diagnosis, recommended pipeline (each step can be unticked), target result.
    public class AutoPilotForm : Form
    {
        public AutoPilotReport Report;
        public bool ConvertNow;
        readonly Job job;
        readonly Panel body;
        readonly Label status;
        readonly FlatBtn bApply, bConvert;
        readonly List<CheckBox> stepChecks = new List<CheckBox>();
        volatile bool cancel;

        public AutoPilotForm(Job job)
        {
            this.job = job;
            Text = AppInfo.Name + " — Forge AutoPilot";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(620), Theme.S(820));
            MinimumSize = new Size(Theme.S(520), Theme.S(520));
            AppIcon.Apply(this);
            var foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(64), BackColor = Theme.Side, Padding = new Padding(Theme.S(18), Theme.S(12), Theme.S(18), Theme.S(12)) };
            bConvert = new FlatBtn("Apply and convert") { Dock = DockStyle.Right, Width = Theme.S(190), Primary = true, Enabled = false };
            bApply = new FlatBtn("Apply to the settings") { Dock = DockStyle.Right, Width = Theme.S(190), Enabled = false };
            var bClose = new FlatBtn("Close") { Dock = DockStyle.Left, Width = Theme.S(110) };
            var gap = new Panel { Dock = DockStyle.Right, Width = Theme.S(10), BackColor = Theme.Side };
            foot.Controls.Add(bApply); foot.Controls.Add(gap); foot.Controls.Add(bConvert); foot.Controls.Add(bClose);
            bConvert.BringToFront();
            bClose.Click += (s, e) => Close();
            bApply.Click += (s, e) => { Collect(); DialogResult = DialogResult.OK; Close(); };
            bConvert.Click += (s, e) => { Collect(); ConvertNow = true; DialogResult = DialogResult.OK; Close(); };
            body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Bg, Padding = new Padding(Theme.S(18)) };
            status = new Label { Dock = DockStyle.Top, Height = Theme.S(30), ForeColor = Theme.Muted, Text = "Analysing " + Path.GetFileName(job.Path) + "…", TextAlign = ContentAlignment.MiddleLeft };
            Controls.Add(body); Controls.Add(foot);
            body.Controls.Add(status);
            FormClosed += (s, e) => cancel = true;
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            new Thread(() =>
            {
                var r = AutoPilot.Analyze(job, t => { try { BeginInvoke((Action)(() => status.Text = t)); } catch { } }, () => cancel);
                try { BeginInvoke((Action)(() => Show(r))); } catch { }
            }) { IsBackground = true }.Start();
        }

        Panel Card(string title)
        {
            var c = new CardTable { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, BackColor = Theme.Panel, Padding = new Padding(Theme.S(18), Theme.S(14), Theme.S(18), Theme.S(16)), Margin = new Padding(0, 0, 0, Theme.S(14)) };
            c.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            if (title != null) c.Controls.Add(new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI Semibold", 13f), ForeColor = Theme.Text, Margin = new Padding(0, 0, 0, Theme.S(10)) });
            var host = new Panel { Dock = DockStyle.Top, Height = Theme.S(14), BackColor = Theme.Bg };
            return c;
        }

        void Show(AutoPilotReport r)
        {
            if (IsDisposed || r == null) return;
            Report = r;
            body.SuspendLayout();
            body.Controls.Clear();
            var stack = new List<Control>();
            if (r.Error != null) { status.Text = "AutoPilot: " + r.Error; body.Controls.Add(status); body.ResumeLayout(); return; }
            // header + source card
            var head = Card(null);
            head.Controls.Add(new Label { Text = "Forge AutoPilot", AutoSize = true, Font = new Font("Segoe UI Semibold", 17f), ForeColor = Theme.Text });
            head.Controls.Add(new Label { Text = "Automatic analysis of the video and the best treatments for it", AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, Theme.S(2), 0, Theme.S(12)) });
            var src = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top, BackColor = Theme.Panel };
            var pic = new PictureBox { Width = Theme.S(170), Height = Theme.S(110), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Card, Margin = new Padding(0, 0, Theme.S(14), 0) };
            try { if (r.Thumb != null && File.Exists(r.Thumb)) using (var fs = new FileStream(r.Thumb, FileMode.Open, FileAccess.Read)) pic.Image = Image.FromStream(new MemoryStream(ReadAll(fs))); } catch { }
            var info = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, BackColor = Theme.Panel, WrapContents = false };
            info.Controls.Add(new Label { Text = Path.GetFileName(r.File), AutoSize = true, MaximumSize = new Size(Theme.S(360), 0), Font = new Font("Segoe UI Semibold", 12f), ForeColor = Theme.Text });
            info.Controls.Add(new Label { Text = r.Specs, AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, Theme.S(6), 0, 0) });
            info.Controls.Add(new Label { Text = r.Notes, AutoSize = true, MaximumSize = new Size(Theme.S(360), 0), ForeColor = Theme.Muted, Margin = new Padding(0, Theme.S(4), 0, 0) });
            info.Controls.Add(new Label { Text = "Source type: " + Restoration.SourceNames[Array.IndexOf(Restoration.SourceKeys, r.SourceGuess == "custom" ? "custom" : r.SourceGuess)].Replace("Custom", "general"), AutoSize = true, ForeColor = Theme.Cyan, Margin = new Padding(0, Theme.S(4), 0, 0) });
            src.Controls.Add(pic, 0, 0); src.Controls.Add(info, 1, 0);
            head.Controls.Add(src);
            stack.Add(head);
            // diagnosis
            var diag = Card("Source diagnosis");
            foreach (var kv in new[] { new KeyValuePair<string, int>("Digital noise", r.Noise), new KeyValuePair<string, int>("Blur", r.Blur), new KeyValuePair<string, int>("Compression artefacts", r.Compression),
                                       new KeyValuePair<string, int>("Instability", r.Instability), new KeyValuePair<string, int>("Colour defects", r.Color) })
                diag.Controls.Add(new ScoreBar(kv.Key, kv.Value) { Dock = DockStyle.Top, Width = Theme.S(540), Margin = new Padding(0, 0, 0, Theme.S(6)) });
            stack.Add(diag);
            // pipeline
            var pipe = Card("Recommended pipeline");
            int n = 1;
            foreach (var st in r.Steps)
            {
                var cb = new ForgeCheck { Text = n++ + "   " + st.Title, Checked = st.On, AutoSize = true, Font = new Font("Segoe UI", 11.5f), ForeColor = Theme.Text, Tag = st, Margin = new Padding(0, Theme.S(4), 0, 0) };
                if (st.Key == "encode" || st.Key == "qc" || st.Key == "deint") cb.Enabled = st.Key != "deint" || true;
                if ((st.Key == "rife" && !RifeEngine.Ready) || (st.Key == "colorize" && !AiExtras.Colorize)) { cb.Checked = false; cb.Enabled = false; }
                stepChecks.Add(cb);
                pipe.Controls.Add(cb);
                pipe.Controls.Add(new Label { Text = st.Detail, AutoSize = true, MaximumSize = new Size(Theme.S(520), 0), ForeColor = Theme.Muted, Margin = new Padding(Theme.S(30), 0, 0, Theme.S(2)) });
            }
            stack.Add(pipe);
            // target
            var tgt = Card(null);
            tgt.Controls.Add(new Label { Text = "Target result", AutoSize = true, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 10.5f) });
            tgt.Controls.Add(new Label { Text = r.TargetW + " × " + r.TargetH, AutoSize = true, Font = new Font("Segoe UI Semibold", 26f), ForeColor = Theme.Text, Margin = new Padding(0, Theme.S(4), 0, Theme.S(4)) });
            tgt.Controls.Add(new Label { Text = new[] { "Light restoration", "Balanced restoration", "Strong restoration" }[r.Restore.Strength] + " · detail preserved" + (r.Restore.Grain == 1 ? " · grain kept" : ""), AutoSize = true, ForeColor = Theme.Text, Font = new Font("Segoe UI", 11f) });
            stack.Add(tgt);
            for (int i = stack.Count - 1; i >= 0; i--) body.Controls.Add(stack[i]);
            body.ResumeLayout(true);
            bApply.Enabled = bConvert.Enabled = true;
        }

        static byte[] ReadAll(Stream s) { using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); } }

        void Collect()
        {
            if (Report == null) return;
            foreach (var cb in stepChecks) ((AutoPilotStep)cb.Tag).On = cb.Checked;
            Func<string, bool> on = k => Report.Steps.Any(s => s.Key == k && s.On);
            var re = Report.Restore;
            if (!on("clean")) { re.Deblock = re.Denoise = re.Repair = re.Dust = re.Vhs = re.Deflicker = re.Stabilize = re.Deband = re.Moire = false; }
            re.Color = on("color") && re.Color;
            re.Colorize = on("colorize");
            re.Interp = on("rife");
            re.AutoDeint = on("deint") || !Report.Interlaced;
            Report.UseSeed = Report.UseSeed && on("seed");
            Report.UseScale = Report.UseScale && on("scale");
            Report.UseQc = on("qc");
        }
    }
}
