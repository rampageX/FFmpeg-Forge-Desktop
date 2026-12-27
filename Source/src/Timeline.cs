using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.1 — Interactive timeline before the export: frame-accurate navigation (FFmpeg decodes the exact frame), source
    /// timecode, In / Out points (the export is limited to them for this file), and "Test the settings on this frame":
    /// the current settings (filters, deinterlacing, Scale / FSR, RTX Video…) applied to this frame, shown side by side or
    /// with the curtain.
    public class TimelineForm : Form
    {
        readonly Job job;
        readonly Func<Job, double, string> renderTest;      // returns the path of the processed frame, throws with the reason
        readonly SideBySideView view;
        readonly TimelineBar bar;
        readonly Label lblTime, lblInfo, status;
        readonly FlatBtn bTest, bCurtain;
        double fps = 25, dur, pos, inP = -1, outP = -1;
        double tcStart = -1; bool tcDrop; string tcText;
        string tmpDir;
        int reqId;
        volatile bool testing;

        static string Q(string x) { return "\"" + x.Replace("\"", "\\\"") + "\""; }

        public TimelineForm(Job j, Func<Job, double, string> test)
        {
            job = j; renderTest = test;
            Text = AppInfo.Name + " — Timeline  ·  " + Path.GetFileName(j.Path);
            Font = new Font("Segoe UI", 9f);
            BackColor = Theme.Bg; ForeColor = Theme.Text;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(Theme.S(1180), Theme.S(760));
            MinimumSize = new Size(Theme.S(760), Theme.S(520));
            KeyPreview = true;
            AppIcon.Apply(this);
            tmpDir = Path.Combine(Path.GetTempPath(), "FFmpegForge-timeline-" + Process.GetCurrentProcess().Id);
            Directory.CreateDirectory(tmpDir);

            view = new SideBySideView { Dock = DockStyle.Fill };
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(196), BackColor = Theme.Side, Padding = new Padding(Theme.S(14), Theme.S(8), Theme.S(14), Theme.S(8)) };
            bar = new TimelineBar { Dock = DockStyle.Top, Height = Theme.S(46) };
            bar.Seek += t => SeekTo(t);
            var row1 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(44), WrapContents = false, Padding = new Padding(0, Theme.S(6), 0, 0) };
            lblTime = new Label { AutoSize = false, Width = Theme.S(330), Height = Theme.S(32), Font = new Font("Consolas", 12f, FontStyle.Bold), ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft };
            row1.Controls.Add(lblTime);
            Func<string, int, EventHandler, string, FlatBtn> B = (t, w, h, tip) =>
            {
                var b = new FlatBtn(t) { Width = Theme.S(w), Height = Theme.S(32), Margin = new Padding(0, 0, Theme.S(6), 0) };
                b.Click += h; row1.Controls.Add(b);
                return b;
            };
            B("−1 s", 60, (s, e) => SeekTo(pos - 1), "");
            B("◀ frame", 80, (s, e) => SeekTo(pos - 1 / fps), "");
            B("frame ▶", 80, (s, e) => SeekTo(pos + 1 / fps), "");
            B("+1 s", 60, (s, e) => SeekTo(pos + 1), "");
            B("Set In  [I]", 96, (s, e) => SetIn(), "");
            B("Set Out  [O]", 104, (s, e) => SetOut(), "");
            B("Clear", 70, (s, e) => { inP = outP = -1; UpdateUi(); }, "");
            var row2 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(44), WrapContents = false, Padding = new Padding(0, Theme.S(6), 0, 0) };
            bTest = new FlatBtn("Test the settings on this frame") { Primary = true, Width = Theme.S(250), Height = Theme.S(32), Margin = new Padding(0, 0, Theme.S(6), 0) };
            bTest.Click += (s, e) => Test();
            bCurtain = new FlatBtn("Curtain") { Width = Theme.S(90), Height = Theme.S(32), Margin = new Padding(0, 0, Theme.S(18), 0) };
            bCurtain.Click += (s, e) => { view.Curtain = !view.Curtain; bCurtain.Toggled = view.Curtain; view.Invalidate(); };
            var bOk = new FlatBtn("Use In / Out for this file") { Width = Theme.S(210), Height = Theme.S(32), Margin = new Padding(0, 0, Theme.S(6), 0) };
            bOk.Click += (s, e) => { job.InPoint = inP; job.OutPoint = outP; DialogResult = DialogResult.OK; Close(); };
            var bClose = new FlatBtn("Close") { Width = Theme.S(90), Height = Theme.S(32) };
            bClose.Click += (s, e) => Close();
            row2.Controls.Add(bTest); row2.Controls.Add(bCurtain); row2.Controls.Add(bOk); row2.Controls.Add(bClose);
            lblInfo = new Label { Dock = DockStyle.Top, Height = Theme.S(22), ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f) };
            status = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f),
                                 Text = "← → one frame · Shift+← → one second · Home / End · I = In · O = Out · click or drag the timeline. AI engines (SeedVR2, OptiX, AI denoiser…) appear in the live preview during the export, not in the frame test." };
            bottom.Controls.Add(status); bottom.Controls.Add(lblInfo); bottom.Controls.Add(row2); bottom.Controls.Add(row1); bottom.Controls.Add(bar);
            Controls.Add(view); Controls.Add(bottom);

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Left) { SeekTo(pos - (e.Shift ? 1 : 1 / fps)); e.Handled = true; }
                else if (e.KeyCode == Keys.Right) { SeekTo(pos + (e.Shift ? 1 : 1 / fps)); e.Handled = true; }
                else if (e.KeyCode == Keys.Home) SeekTo(0);
                else if (e.KeyCode == Keys.End) SeekTo(dur - 1 / fps);
                else if (e.KeyCode == Keys.I) SetIn();
                else if (e.KeyCode == Keys.O) SetOut();
            };
            FormClosed += (s, e) => { view.SetImages(null, null); try { Directory.Delete(tmpDir, true); } catch { } };
            Shown += (s, e) => Init();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        void Init()
        {
            if (!job.Probed) Runner.Probe(job);
            dur = job.Duration > 0 ? job.Duration : 0;
            fps = job.FpsNum > 0 && job.FpsDen > 0 ? (double)job.FpsNum / job.FpsDen : 25;
            inP = job.InPoint; outP = job.OutPoint;
            ReadTimecode();
            bar.Duration = dur;
            lblInfo.Text = job.Info + "  ·  " + fps.ToString("0.###", CultureInfo.InvariantCulture) + " fps  ·  " + Hms(dur) +
                           (tcText != null ? "  ·  source timecode " + tcText : "  ·  no source timecode");
            SeekTo(inP >= 0 ? inP : 0);
        }

        void ReadTimecode()
        {
            try
            {
                var psi = new ProcessStartInfo(Runner.FFprobe, "-v error -show_entries format_tags=timecode:stream_tags=timecode -of default=nw=1:nk=1 " + Q(job.Path))
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    var tc = p.StandardOutput.ReadToEnd().Split('\n').Select(x => x.Trim()).FirstOrDefault(x => Regex.IsMatch(x, @"^\d{2}:\d{2}:\d{2}[:;.]\d{2}$"));
                    p.WaitForExit(10000);
                    if (tc == null) return;
                    tcText = tc; job.Timecode = tc; tcDrop = tc.Contains(";");
                    var f = tc.Split(':', ';', '.');
                    int nom = (int)Math.Round(fps);
                    tcStart = int.Parse(f[0]) * 3600 + int.Parse(f[1]) * 60 + int.Parse(f[2]) + int.Parse(f[3]) / (double)Math.Max(1, nom);
                }
            }
            catch { }
        }

        static string Hms(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return string.Format("{0:00}:{1:00}:{2:00}.{3:000}", (int)t.TotalHours, t.Minutes, t.Seconds, t.Milliseconds); }

        /// SMPTE timecode of a position (non-drop counting from the source start timecode).
        string Tc(double t)
        {
            if (tcStart < 0) return null;
            int nom = Math.Max(1, (int)Math.Round(fps));
            long frames = (long)Math.Round((tcStart + t) * nom);
            long ff = frames % nom, ss = frames / nom;
            return string.Format("{0:00}:{1:00}:{2:00}{3}{4:00}", ss / 3600, ss / 60 % 60, ss % 60, tcDrop ? ";" : ":", ff);
        }

        int FrameNo(double t) { return (int)Math.Round(t * fps); }

        void UpdateUi()
        {
            string tc = Tc(pos);
            lblTime.Text = Hms(pos) + "   #" + FrameNo(pos) + (tc != null ? "   TC " + tc : "");
            bar.Position = pos; bar.In = inP; bar.Out = outP; bar.Invalidate();
            Text = AppInfo.Name + " — Timeline  ·  " + Path.GetFileName(job.Path) +
                   (inP >= 0 || outP > 0 ? "   ·   In " + (inP >= 0 ? Hms(inP) : "start") + "  →  Out " + (outP > 0 ? Hms(outP) : "end") : "");
        }

        void SetIn() { inP = pos; if (outP > 0 && outP <= inP) outP = -1; UpdateUi(); }
        void SetOut() { outP = pos + 1 / fps; if (inP >= 0 && inP >= outP) inP = -1; UpdateUi(); }

        /// Decodes the exact frame at t (FFmpeg seeks to the key frame before it and decodes up to it).
        void SeekTo(double t)
        {
            double maxT = dur > 0 ? Math.Max(0, dur - 1 / fps) : t;
            pos = Math.Max(0, Math.Min(maxT, Math.Round(t * fps) / fps));
            UpdateUi();
            int id = ++reqId;
            double at = pos;
            new Thread(() =>
            {
                Thread.Sleep(60);
                if (id != reqId) return;
                string outp = Path.Combine(tmpDir, "frame_" + id + ".jpg");
                try
                {
                    string args = "-hide_banner -nostdin -y -loglevel error -ss " + Formats.Inv6(at) + " -i " + Q(job.Path) + " -map 0:v:0 -frames:v 1 -vf \"scale='min(1600,iw)':-2:flags=bicubic\" -q:v 2 " + Q(outp);
                    var psi = new ProcessStartInfo(Runner.FFmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    using (var p = Process.Start(psi)) { p.StandardError.ReadToEndAsync(); p.StandardOutput.ReadToEndAsync(); p.WaitForExit(30000); }
                    if (id != reqId || !File.Exists(outp)) return;
                    Image img;
                    using (var fs = new FileStream(outp, FileMode.Open, FileAccess.Read)) using (var im = Image.FromStream(fs)) img = new Bitmap(im);
                    try { File.Delete(outp); } catch { }
                    BeginInvoke((Action)(() => { if (id == reqId && !IsDisposed) view.SetImages(img, null); else img.Dispose(); }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        }

        void Test()
        {
            if (testing || renderTest == null) return;
            testing = true; bTest.Enabled = false;
            status.ForeColor = Theme.Muted; status.Text = "Applying the current settings to frame #" + FrameNo(pos) + "…";
            double at = pos;
            new Thread(() =>
            {
                string path = null, err = null;
                try { path = renderTest(job, at); } catch (Exception ex) { err = ex.Message; }
                Image img = null;
                if (path != null && File.Exists(path))
                    try { using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read)) using (var im = Image.FromStream(fs)) img = new Bitmap(im); File.Delete(path); } catch (Exception ex) { err = ex.Message; }
                BeginInvoke((Action)(() =>
                {
                    testing = false; bTest.Enabled = true;
                    if (img != null && Math.Abs(at - pos) < 1e-6) { view.SetImages(view.Before, img); status.ForeColor = Theme.Success; status.Text = "Left: original frame · Right: with the current settings (" + img.Width + " × " + img.Height + "). Use \"Curtain\" to compare at the same place."; }
                    else { status.ForeColor = Theme.Error; status.Text = "Test failed: " + (err ?? "no picture produced"); if (img != null) img.Dispose(); }
                }));
            }) { IsBackground = true }.Start();
        }
    }

    /// The timeline: track, In / Out region, playhead; click or drag to move.
    public class TimelineBar : Control
    {
        public double Duration, Position, In = -1, Out = -1;
        public event Action<double> Seek;
        bool drag;

        public TimelineBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Side;
            Cursor = Cursors.Hand;
        }

        RectangleF Track { get { return new RectangleF(Theme.S(6), Theme.S(14), Width - Theme.S(12), Theme.S(16)); } }
        float X(double t) { var r = Track; return Duration > 0 ? r.X + (float)(r.Width * Math.Max(0, Math.Min(1, t / Duration))) : r.X; }

        protected override void OnMouseDown(MouseEventArgs e) { drag = true; SeekAt(e.X); }
        protected override void OnMouseMove(MouseEventArgs e) { if (drag) SeekAt(e.X); }
        protected override void OnMouseUp(MouseEventArgs e) { drag = false; }
        void SeekAt(int x)
        {
            var r = Track;
            if (Duration <= 0 || r.Width <= 0) return;
            double t = Math.Max(0, Math.Min(1, (x - r.X) / r.Width)) * Duration;
            if (Seek != null) Seek(t);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Side);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = Track;
            using (var p = Theme.Round(r, Theme.S(4))) using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
            if (In >= 0 || Out > 0)
            {
                float a = X(In >= 0 ? In : 0), b2 = X(Out > 0 ? Out : Duration);
                using (var b = new SolidBrush(Color.FromArgb(110, Theme.Cyan))) g.FillRectangle(b, a, r.Y, Math.Max(2, b2 - a), r.Height);
                using (var pen = new Pen(Theme.Cyan, 2)) { if (In >= 0) g.DrawLine(pen, a, r.Y - Theme.S(4), a, r.Bottom + Theme.S(4)); if (Out > 0) g.DrawLine(pen, b2, r.Y - Theme.S(4), b2, r.Bottom + Theme.S(4)); }
            }
            // ticks every 10 % with the time
            using (var f = new Font("Segoe UI", 7.5f))
                for (int i = 0; i <= 10; i++)
                {
                    float x = r.X + r.Width * i / 10f;
                    using (var pen = new Pen(Color.FromArgb(60, 255, 255, 255))) g.DrawLine(pen, x, r.Bottom + 2, x, r.Bottom + 6);
                    if (Duration > 0 && i % 2 == 0)
                    {
                        var t = TimeSpan.FromSeconds(Duration * i / 10);
                        string s = t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
                        var sz = TextRenderer.MeasureText(s, f);
                        TextRenderer.DrawText(g, s, f, new Point((int)Math.Max(0, Math.Min(Width - sz.Width, x - sz.Width / 2)), (int)r.Bottom + Theme.S(6)), Theme.Muted);
                    }
                }
            float px = X(Position);
            using (var pen = new Pen(Color.White, 2)) g.DrawLine(pen, px, r.Y - Theme.S(8), px, r.Bottom + Theme.S(2));
            using (var b = new SolidBrush(Color.White)) g.FillPolygon(b, new[] { new PointF(px - 5, r.Y - Theme.S(12)), new PointF(px + 5, r.Y - Theme.S(12)), new PointF(px, r.Y - Theme.S(5)) });
        }
    }
}
