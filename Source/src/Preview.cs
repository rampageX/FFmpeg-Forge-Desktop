using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// Live before / after preview during a video export (beta).
    /// The export command gets two extra low-rate outputs (1 picture per second of video, atomic JPEG writes):
    ///   before.jpg  = the source frame        after.jpg = the same frame through the job's video filters
    /// so the preview costs one decode and a few filtered frames, not a second encode.
    public static class PreviewFrames
    {
        public static string Dir;
        public static string Before { get { return Path.Combine(Dir, "before.jpg"); } }
        public static string After { get { return Path.Combine(Dir, "after.jpg"); } }

        static bool? supported;
        /// The preview needs FFmpeg's image2 "atomic_writing" option (FFmpeg 4.4+).
        public static bool Supported
        {
            get
            {
                if (supported != null) return supported.Value;
                supported = false;
                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo(Runner.FFmpeg, "-hide_banner -h muxer=image2") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    using (var p = System.Diagnostics.Process.Start(psi))
                    {
                        string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                        p.WaitForExit(10000);
                        supported = o.Contains("atomic_writing");
                    }
                }
                catch { }
                return supported.Value;
            }
        }

        public static void Reset()
        {
            if (Dir == null) Dir = Path.Combine(Path.GetTempPath(), "FFmpegForge-preview-" + System.Diagnostics.Process.GetCurrentProcess().Id);
            try { Directory.CreateDirectory(Dir); } catch { }
            foreach (var f in new[] { Before, After }) try { if (File.Exists(f)) File.Delete(f); } catch { }
        }

        public static void Cleanup()
        {
            try { if (Dir != null && Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch { }
        }

        static string Q(string x) { return "\"" + x.Replace("\"", "\\\"") + "\""; }

        const string Fit = "scale='min(1280,iw)':-2:flags=bicubic";

        static string Output(string map, string chain, string path, double seconds)
        {
            string vf = "fps=1" + (string.IsNullOrEmpty(chain) ? "" : "," + chain) + "," + Fit;
            return " -map " + map + " -vf " + Q(vf) + " -an -sn -dn" + (seconds > 0 ? " -t " + Formats.Inv(seconds + 1) : "") +
                   " -c:v mjpeg -q:v 3 -strict unofficial -threads 1 -y -f tee " +
                   // tee + onfail=ignore + a null slave: if the preview picture cannot be written (TEMP folder cleaned by
                   // Windows / an antivirus, file locked…), the preview just stops; the export itself goes on.
                   Q("[f=image2:update=1:atomic_writing=1:onfail=ignore]" + path.Replace('\\', '/') + "|[f=null]-");
        }

        static readonly Regex VfRx = new Regex("-vf \"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled);

        static string Rotation(ConvSettings s)
        {
            var r = new List<string>();
            CommandBuilder.AddRotate(r, s.Rotate);
            return string.Join(",", r.ToArray());
        }

        /// Adds the preview outputs to an ordinary FFmpeg Forge command (input 0 = the source).
        public static string ForCommand(string args, ConvSettings s, double seconds)
        {
            if (args == null || args.Contains("[vout]")) return args;
            string vf = null;
            var ms = VfRx.Matches(args);
            if (ms.Count > 0) vf = ms[ms.Count - 1].Groups[1].Value.Replace("\\\"", "\"");
            return args + Output("0:v:0", Rotation(s), Before, seconds) + Output("0:v:0", vf, After, seconds);
        }

        /// Adds the "before" output to a decoder command (input 0 = the source).
        public static string ForDecoder(string decArgs, ConvSettings s, double seconds)
        {
            return decArgs == null ? null : decArgs + Output("0:v:0", Rotation(s), Before, seconds);
        }

        /// Adds the preview outputs to an encoder command whose input 0 is the processed picture and
        /// input 1 the source (RTX driver engine, SeedVR2 and VisionNext final encodes).
        public static string ForEncoder(string encArgs, ConvSettings s, bool sourceIsInput1, bool afterNeedsRotation, double seconds)
        {
            if (encArgs == null) return null;
            string a = encArgs;
            if (sourceIsInput1) a += Output("1:v:0", Rotation(s), Before, seconds);
            a += Output("0:v:0", afterNeedsRotation ? Rotation(s) : null, After, seconds);
            return a;
        }
    }

    /// 3.0.1.5 — Preview window: the original picture on the left, the output on the right, side by side.
    /// Opens as soon as an export starts. Videos: refreshed about once per second of video; pictures: the source,
    /// then the converted file when it is written.
    public class PreviewWindow : Form
    {
        readonly SideBySideView view;
        readonly ScopesView scopes;
        readonly FlatBtn bCurtain, bScopes;
        readonly Label title, state, info;
        readonly ProgressBar2 bar;
        readonly Timer timer;
        DateTime tBefore, tAfter;
        string folderIn, folderOut, staticBefore;
        DateTime tFolder;
        string status = "";
        /// Job being converted: progress, duration and start time (set by the main window).
        public Job Job;

        public PreviewWindow()
        {
            Text = AppInfo.Name + " — Preview";
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 9f);
            StartPosition = FormStartPosition.Manual;
            Size = new Size(Theme.S(1180), Theme.S(600));
            MinimumSize = new Size(Theme.S(640), Theme.S(360));
            ShowInTaskbar = false;
            AppIcon.Apply(this);

            var head = new Panel { Dock = DockStyle.Top, Height = Theme.S(46), BackColor = Theme.Side, Padding = new Padding(Theme.S(14), Theme.S(8), Theme.S(14), Theme.S(4)) };
            state = new Label { Dock = DockStyle.Right, Width = Theme.S(260), TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 9f) };
            title = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Text, Font = new Font("Segoe UI Semibold", 10.5f), AutoEllipsis = true, UseMnemonic = false };
            head.Controls.Add(title);
            head.Controls.Add(state);
            bar = new ProgressBar2 { Dock = DockStyle.Top, Height = Theme.S(4) };
            view = new SideBySideView { Dock = DockStyle.Fill };
            info = new Label { Dock = DockStyle.Fill, BackColor = Theme.Side, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft,
                               Padding = new Padding(Theme.S(14), 0, 0, 0), Font = new Font("Segoe UI", 8.5f), Text = "Waiting for the first frame…" };
            // 4.0: curtain comparator and scopes (waveform, vectorscope, histogram of the output)
            var foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(36), BackColor = Theme.Side, Padding = new Padding(0, Theme.S(4), Theme.S(8), Theme.S(4)) };
            bScopes = new FlatBtn("Scopes") { Dock = DockStyle.Right, Width = Theme.S(96) };
            bCurtain = new FlatBtn("Curtain") { Dock = DockStyle.Right, Width = Theme.S(96) };
            var gap = new Panel { Dock = DockStyle.Right, Width = Theme.S(6), BackColor = Theme.Side };
            foot.Controls.Add(info); foot.Controls.Add(bCurtain); foot.Controls.Add(gap); foot.Controls.Add(bScopes);
            scopes = new ScopesView { Dock = DockStyle.Bottom, Height = Theme.S(210), Visible = false };
            bCurtain.Click += (s, e) => { view.Curtain = !view.Curtain; bCurtain.Toggled = view.Curtain; view.Invalidate(); UpdateInfo(); };
            bScopes.Click += (s, e) => { scopes.Visible = !scopes.Visible; bScopes.Toggled = scopes.Visible; if (scopes.Visible) { scopes.Analyse(view.After ?? view.Before); if (Height < Theme.S(760)) Height = Theme.S(820); } };
            Controls.Add(view);
            Controls.Add(scopes);
            Controls.Add(foot);
            Controls.Add(bar);
            Controls.Add(head);

            timer = new Timer { Interval = 400 };
            timer.Tick += (s, e) => { Poll(); UpdateHeader(); };
            timer.Start();
            FormClosed += (s, e) => { timer.Stop(); view.SetImages(null, null); };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        public void SetStatus(string s)
        {
            status = s ?? "";
            UpdateInfo(); UpdateHeader();
        }

        /// New job: forget the old pictures. staticBefore = the source picture (shown on the left at once).
        public void NewJob(string jobTitle, string staticBeforeImage, string inFolder, string outFolder)
        {
            tBefore = tAfter = tFolder = DateTime.MinValue;
            folderIn = inFolder; folderOut = outFolder; staticBefore = staticBeforeImage;
            view.SetImages(null, null);
            title.Text = jobTitle ?? "";
            Image sb = staticBefore != null ? LoadImg(staticBefore) : null;
            if (sb != null) view.SetImages(sb, null);
            UpdateInfo(); UpdateHeader();
        }

        public void SetFolders(string inFolder, string outFolder) { folderIn = inFolder; folderOut = outFolder; }

        void UpdateInfo()
        {
            info.Text = (view.Curtain ? "Curtain: drag the line to compare the original (left) and the output (right) at the same place" : "Left: original   ·   Right: output") +
                        (status.Length > 0 ? "   ·   " + status : "");
        }

        void UpdateHeader()
        {
            var j = Job;
            string right = "";
            if (j != null)
            {
                double p = Math.Max(0, Math.Min(1, j.Progress));
                bar.Value = p;
                double dur = j.Duration > 0 ? j.Duration : 0;
                double el = j.Started > DateTime.MinValue ? (DateTime.Now - j.Started).TotalSeconds : 0;
                bool busy = status.StartsWith("convert", StringComparison.OrdinalIgnoreCase);
                right = (int)Math.Round(p * 100) + " %" + (dur > 0 ? "   " + Tc(dur * p) + " / " + Tc(dur) : "") +
                        (busy && p > 0.02 && el > 1 ? "   ·   about " + Short(el * (1 - p) / p) + " left" : "");
            }
            if (status.StartsWith("done", StringComparison.OrdinalIgnoreCase)) { right = "Done"; state.ForeColor = Theme.Success; bar.Value = 1; }
            else if (status.StartsWith("fail", StringComparison.OrdinalIgnoreCase) || status.StartsWith("cancel", StringComparison.OrdinalIgnoreCase)) { right = status.StartsWith("fail", StringComparison.OrdinalIgnoreCase) ? "Failed" : "Cancelled"; state.ForeColor = Theme.Error; }
            else state.ForeColor = Theme.Muted;
            state.Text = right;
        }

        static string Tc(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return string.Format("{0:00}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds); }
        static string Short(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return t.TotalHours >= 1 ? string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds) : string.Format("{0}:{1:00}", t.Minutes, t.Seconds); }

        static Image LoadImg(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists || fi.Length < 100) return null;
                byte[] b;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { b = new byte[fs.Length]; int n = 0; while (n < b.Length) { int r = fs.Read(b, n, b.Length - n); if (r <= 0) break; n += r; } }
                using (var ms = new MemoryStream(b))
                using (var img = Image.FromStream(ms))
                    return new Bitmap(img);
            }
            catch { return null; }
        }

        void Poll()
        {
            if (PreviewFrames.Dir == null) return;
            try
            {
                bool changed = false;
                Image nb = null, na = null;
                var fb = new FileInfo(PreviewFrames.Before); var fa = new FileInfo(PreviewFrames.After);
                if (fa.Exists && fa.LastWriteTimeUtc != tAfter) { na = LoadImg(fa.FullName); if (na != null) { tAfter = fa.LastWriteTimeUtc; changed = true; } }
                if (fb.Exists && fb.LastWriteTimeUtc != tBefore) { nb = LoadImg(fb.FullName); if (nb != null) { tBefore = fb.LastWriteTimeUtc; changed = true; } }
                // AI upscalers working on picture folders (VisionNext): newest upscaled frame + its source frame
                if (na == null && tAfter == DateTime.MinValue && folderOut != null && Directory.Exists(folderOut))
                {
                    var last = new DirectoryInfo(folderOut).GetFiles("*.png", SearchOption.AllDirectories).OrderBy(f => f.Name).LastOrDefault();
                    if (last != null && last.LastWriteTimeUtc != tFolder && DateTime.UtcNow - last.LastWriteTimeUtc > TimeSpan.FromMilliseconds(300))
                    {
                        var m = Regex.Match(last.Name, @"^\d+");
                        string src = m.Success && folderIn != null ? Path.Combine(folderIn, m.Value + ".png") : null;
                        var a = LoadImg(last.FullName);
                        var b = src != null && File.Exists(src) ? LoadImg(src) : null;
                        if (a != null) { tFolder = last.LastWriteTimeUtc; na = a; nb = b; changed = true; }
                    }
                }
                if (changed) { view.SetImages(nb ?? view.Before, na ?? view.After); UpdateInfo(); if (scopes.Visible) scopes.Analyse(view.After ?? view.Before); }
            }
            catch { }
        }

        public void ShowNear(Form owner)
        {
            if (!Visible)
            {
                var wa = Screen.FromControl(owner).WorkingArea;
                int x = Math.Max(wa.Left, Math.Min(owner.Left + Theme.S(40), wa.Right - Width));
                int y = Math.Max(wa.Top, Math.Min(owner.Top + Theme.S(80), wa.Bottom - Height));
                Location = new Point(x, y);
                Show(owner);
            }
            else Activate();
        }
    }

    /// Two panes side by side: original (left) and output (right), each picture fitted with its aspect ratio kept.
    public class SideBySideView : Control
    {
        Image before, after;
        public Image Before { get { return before; } }
        public Image After { get { return after; } }
        public Size OutputSize { get { return after != null ? after.Size : Size.Empty; } }
        /// 4.0: one picture with a vertical line: the original on the left of the line, the output on the right.
        public bool Curtain;
        public float Split = 0.5f;
        bool dragging;
        RectangleF curtainRect;

        public SideBySideView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
        }

        protected override void OnMouseDown(MouseEventArgs e) { if (Curtain) { dragging = true; MoveSplit(e.X); } }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Curtain) Cursor = Math.Abs(e.X - (curtainRect.X + curtainRect.Width * Split)) < Theme.S(12) || dragging ? Cursors.VSplit : Cursors.Default;
            if (dragging) MoveSplit(e.X);
        }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; }
        void MoveSplit(int x)
        {
            if (curtainRect.Width <= 0) return;
            Split = Math.Max(0, Math.Min(1, (x - curtainRect.X) / curtainRect.Width));
            Invalidate();
        }

        void PaintCurtain(Graphics g, Font f)
        {
            int pad = Theme.S(10);
            var box = new RectangleF(pad, pad, ClientSize.Width - pad * 2, ClientSize.Height - pad * 2);
            using (var b = new SolidBrush(Color.Black)) g.FillRectangle(b, box);
            var main = after ?? before;
            if (main == null)
            {
                TextRenderer.DrawText(g, "The output appears as soon as the first frames are encoded…", f, Rectangle.Round(box), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                curtainRect = RectangleF.Empty; return;
            }
            // both pictures in the same rectangle (the output's shape) so they match pixel for pixel
            float sc = Math.Min(box.Width / main.Width, box.Height / main.Height);
            float w = main.Width * sc, h = main.Height * sc;
            var r = new RectangleF(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
            curtainRect = r;
            float sx = r.X + r.Width * Split;
            if (after != null) g.DrawImage(after, r);
            if (before != null)
            {
                var st = g.Save();
                g.SetClip(new RectangleF(r.X, r.Y, sx - r.X, r.Height));
                g.DrawImage(before, r);
                g.Restore(st);
            }
            using (var pen = new Pen(Color.FromArgb(230, 255, 255, 255), Theme.S(2))) g.DrawLine(pen, sx, r.Y, sx, r.Bottom);
            float hr = Theme.S(11);
            var handle = new RectangleF(sx - hr, r.Y + r.Height / 2 - hr, hr * 2, hr * 2);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Color.FromArgb(230, 20, 22, 26))) g.FillEllipse(b, handle);
            using (var pen = new Pen(Color.White, 1.5f)) g.DrawEllipse(pen, handle);
            TextRenderer.DrawText(g, "‹ ›", f, Rectangle.Round(handle), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            Badge(g, f, "ORIGINAL", new PointF(r.X + Theme.S(10), r.Y + Theme.S(10)));
            var sz = TextRenderer.MeasureText("OUTPUT", f);
            Badge(g, f, "OUTPUT", new PointF(r.Right - sz.Width - Theme.S(26), r.Y + Theme.S(10)));
        }

        static void Badge(Graphics g, Font f, string label, PointF at)
        {
            var sz = TextRenderer.MeasureText(label, f);
            var lr = new Rectangle((int)at.X, (int)at.Y, sz.Width + Theme.S(16), sz.Height + Theme.S(6));
            using (var b = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillRectangle(b, lr);
            TextRenderer.DrawText(g, label, f, lr, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        public void SetImages(Image b, Image a)
        {
            if (before != null && !ReferenceEquals(before, b) && !ReferenceEquals(before, a)) before.Dispose();
            if (after != null && !ReferenceEquals(after, a) && !ReferenceEquals(after, b)) after.Dispose();
            before = b; after = a;
            Invalidate();
        }

        static void Pane(Graphics g, RectangleF r, Image img, string label, string empty, Font f)
        {
            using (var b = new SolidBrush(Color.Black)) g.FillRectangle(b, r);
            if (img != null)
            {
                float sc = Math.Min(r.Width / img.Width, r.Height / img.Height);
                float w = img.Width * sc, h = img.Height * sc;
                g.DrawImage(img, r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
            }
            else TextRenderer.DrawText(g, empty, f, Rectangle.Round(r), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            // label in the top-left corner of the pane
            var sz = TextRenderer.MeasureText(label, f);
            var lr = new Rectangle((int)r.X + Theme.S(10), (int)r.Y + Theme.S(10), sz.Width + Theme.S(16), sz.Height + Theme.S(6));
            using (var b = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillRectangle(b, lr);
            TextRenderer.DrawText(g, label, f, lr, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Theme.Bg);
            if (Curtain) { using (var cf = new Font("Segoe UI Semibold", 9f)) PaintCurtain(g, cf); return; }
            int pad = Theme.S(10), gap = Theme.S(8);
            float w = (ClientSize.Width - pad * 2 - gap) / 2f, h = ClientSize.Height - pad * 2;
            if (w < 10 || h < 10) return;
            using (var f = new Font("Segoe UI Semibold", 9f))
            {
                Pane(g, new RectangleF(pad, pad, w, h), before, "ORIGINAL", "Original picture…", f);
                Pane(g, new RectangleF(pad + w + gap, pad, w, h), after, "OUTPUT", "The output appears as soon as the first frames are encoded…", f);
            }
        }
    }

    /// 3.0.1.5: small JPEG copies for the preview of picture exports (any format FFmpeg reads: HEIC, AVIF, 16-bit PNG…).
    public static class PreviewSnapshot
    {
        public static void Make(string src, string dst)
        {
            try
            {
                string tmp = dst + ".part.jpg";
                string args = "-hide_banner -nostdin -y -loglevel error -i \"" + src.Replace("\"", "\\\"") + "\" -map 0:v:0 -frames:v 1 -vf \"scale='min(1600,iw)':-2:flags=bicubic,format=yuvj444p\" -q:v 2 \"" + tmp + "\"";
                var psi = new System.Diagnostics.ProcessStartInfo(Runner.FFmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    p.StandardOutput.ReadToEndAsync(); p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } return; }
                    if (p.ExitCode != 0 || !File.Exists(tmp)) return;
                }
                if (File.Exists(dst)) File.Delete(dst);
                File.Move(tmp, dst);
            }
            catch { }
        }
    }
}
