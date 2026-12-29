using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 5.1: what an AI engine is doing before its first image: the download of a model (file, %, GB, speed, time left), then its loading.
    /// The readers of the engines give every line to Feed; the windows read Head / Detail / Percent twice a second. One engine runs at a time.
    public static class RunStatus
    {
        enum St { None, Work, Download, Load }
        static readonly object key = new object();
        static St state = St.None; static string file, note, work; static long done, total; static double speed; static DateTime since, last; static int depth;

        // tqdm bars of a download, as written by Hugging Face, SeedVR2, WanGP and torch.hub: "name:  48%|####  | 57.6M/119M [00:02<00:02, 25.1MB/s]"
        static readonly Regex Bar = new Regex(@"^(.*?):?\s*\d+%\s*\|.*?\|\s*([\d.]+)([kKMGT]?)i?B?/([\d.]+)([kKMGT]?)i?B?\s*\[[^\]]*?,\s*([\d.]+|\?)([kKMGT]?)i?B/s", RegexOptions.Compiled);
        static readonly Regex NoTotal = new Regex(@"^(.*?):?\s*([\d.]+)([kKMGT]?)i?B\s*\[[^\]]*?,\s*([\d.]+|\?)([kKMGT]?)i?B/s", RegexOptions.Compiled);

        static double Num(string n, string u)
        {
            double v; if (!double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return 0;
            switch (u.ToUpperInvariant()) { case "K": return v * 1e3; case "M": return v * 1e6; case "G": return v * 1e9; case "T": return v * 1e12; } return v;
        }

        /// An engine starts. what: shown with the seconds until it says more ("Loading the model", "Working").
        public static void Begin(string what) { lock (key) { depth++; state = St.Work; work = what; note = null; since = last = DateTime.UtcNow; done = total = 0; } }
        public static void End() { lock (key) { if (depth > 0) depth--; if (depth == 0) { state = St.None; note = null; } } }
        /// Real progress has started: the windows show their own percentage again.
        public static void Working(string detail = null) { lock (key) { if (state != St.None) state = St.None; note = depth > 0 ? detail : null; } }
        public static void Loading() { lock (key) { if (state == St.Load) return; state = St.Load; since = DateTime.UtcNow; } }
        public static void Download(string name, double got, double all, double perSecond)
        {
            lock (key)
            {
                var now = DateTime.UtcNow; if (state != St.Download || name != file) since = now; if (state != St.Download || name != file || (long)got != done) last = now;
                state = St.Download; file = name; done = (long)got; total = (long)all; speed = perSecond; note = null;
            }
        }

        /// A line written by an engine. true: it was about a download or the loading of the model (nothing for the log).
        public static bool Feed(string line)
        {
            if (string.IsNullOrEmpty(line)) return false;
            if (line.StartsWith("FORGE_DOWNLOAD "))      // our helpers: bytes, total (0 = unknown), bytes per second, name
            {
                var p = line.Split(new[] { ' ' }, 5); if (p.Length < 5) return true;
                Download(p[4].Trim(), Num(p[1], ""), Num(p[2], ""), Num(p[3], "")); return true;
            }
            if (line.StartsWith("FORGE_LOADING")) { Loading(); return true; }
            if (line.IndexOf("B/s", StringComparison.Ordinal) < 0 || line.IndexOf('[') < 0) return false;
            var m = Bar.Match(line);
            if (m.Success) { Download(Clean(m.Groups[1].Value), Num(m.Groups[2].Value, m.Groups[3].Value), Num(m.Groups[4].Value, m.Groups[5].Value), Num(m.Groups[6].Value, m.Groups[7].Value)); return true; }
            m = NoTotal.Match(line);
            if (m.Success) { Download(Clean(m.Groups[1].Value), Num(m.Groups[2].Value, m.Groups[3].Value), 0, Num(m.Groups[4].Value, m.Groups[5].Value)); return true; }
            return false;
        }
        static string Clean(string s) { s = s.Trim(); if (s.StartsWith("Downloading ")) s = s.Substring(12); int k = s.LastIndexOfAny(new[] { '/', '\\' }); if (k >= 0) s = s.Substring(k + 1); return s.Trim(' ', '"', ':'); }

        /// The file has all its bytes and nothing followed: it is being checked, then loaded.
        static void Settle()
        {
            if (state == St.Download && total > 0 && done >= total * 0.9995 && (DateTime.UtcNow - last).TotalSeconds > 1.5) { state = St.Load; since = DateTime.UtcNow; }
            if (state != St.None && depth == 0 && (DateTime.UtcNow - last).TotalSeconds > 6 && state != St.Download) state = St.None;
            if (state == St.Download && depth == 0 && (DateTime.UtcNow - last).TotalSeconds > 600) state = St.None;
        }

        public static bool Active { get { lock (key) { Settle(); return state != St.None; } } }
        public static bool Downloading { get { lock (key) { Settle(); return state == St.Download; } } }
        /// Part of the file received (0..1), -1 when there is nothing to measure.
        public static double Percent { get { lock (key) { Settle(); return state == St.Download && total > 0 ? Math.Min(1, (double)done / total) : -1; } } }
        /// What is being computed ("part 2 of 58, encoding 3 of 12"), null when unknown.
        public static string Note { get { lock (key) return state == St.None ? note : null; } }

        /// "Downloading model 48 %", "Loading the model… 0:12". null when no engine is preparing itself.
        public static string Head
        {
            get
            {
                lock (key)
                {
                    Settle(); string t = Clock((DateTime.UtcNow - since).TotalSeconds);
                    if (state == St.Download) return total > 0 ? "Downloading model " + (int)Math.Floor(100.0 * Math.Min(done, total) / total) + " %" : "Downloading model…";
                    return state == St.Load ? "Loading the model…  " + t : state == St.Work ? work + "…  " + t : null;
                }
            }
        }

        /// "6.2 of 13.0 GB  ·  8.6 MB/s  ·  13 min left  ·  gemma4-12b….safetensors". null unless a model is being downloaded.
        public static string Detail
        {
            get
            {
                lock (key)
                {
                    Settle(); if (state != St.Download) return null; double quiet = (DateTime.UtcNow - last).TotalSeconds; string s = total > 0 ? Pair(done, total) : Size(done) + " received";
                    if (quiet > 20) s += "  ·  no data for " + Clock(quiet) + (quiet > 120 ? ", check your connection" : ", waiting");
                    else if (speed > 0) { s += "  ·  " + Size((long)speed) + "/s"; if (total > done) s += "  ·  " + Left((total - done) / speed); }
                    return s + (string.IsNullOrEmpty(file) ? "" : "  ·  " + file);
                }
            }
        }
        /// One line for a status bar or the Render Manager.
        public static string Line { get { string h = Head, d = Detail; return h == null ? null : d == null ? h : h + "  ·  " + d; } }
        /// "gemma4-12b….safetensors (13.0 GB)" while it is being downloaded, else null.
        public static string File { get { lock (key) return state != St.Download || string.IsNullOrEmpty(file) ? null : file + (total > 0 ? " (" + Size(total) + ")" : ""); } }
        public const string Hint = "The model is downloaded once. Next time, the conversion starts without it.";

        static string F(double v) { return v.ToString(v < 10 ? "0.00" : v < 100 ? "0.0" : "0", CultureInfo.InvariantCulture); }
        static string Size(long b) { return b >= 1000000000 ? F(b / 1e9) + " GB" : b >= 1000000 ? F(b / 1e6) + " MB" : (b / 1000) + " KB"; }
        static string Pair(long a, long b) { double k = b >= 1000000000 ? 1e9 : 1e6; return F(a / k) + " of " + F(b / k) + (k > 1e8 ? " GB" : " MB"); }
        static string Clock(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return t.TotalHours >= 1 ? string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds) : string.Format("{0}:{1:00}", t.Minutes, t.Seconds); }
        static string Left(double s) { return s < 60 ? "less than 1 min left" : s < 3600 ? "about " + (int)Math.Ceiling(s / 60) + " min left" : "about " + (int)(s / 3600) + " h " + ((int)(s / 60) % 60).ToString("00") + " left"; }

        /// Progress bar of a preparation: the part received, or a light that moves while there is nothing to measure.
        public static void Paint(Graphics g, RectangleF r, Color back, Color front)
        {
            using (var p = Theme.Round(r, r.Height / 2)) using (var b = new SolidBrush(back)) g.FillPath(b, p);
            double v = Percent; RectangleF f;
            if (v >= 0) { if (v <= 0) return; f = new RectangleF(r.X, r.Y, Math.Max(r.Height, (float)(r.Width * v)), r.Height); }
            else { float w = r.Width * 0.22f, x = (float)((Environment.TickCount & 0x7fffffff) % 2400 / 2400.0) * (r.Width + w) - w; f = RectangleF.Intersect(r, new RectangleF(r.X + x, r.Y, w, r.Height)); if (f.Width < 1) return; }
            using (var p = Theme.Round(f, Math.Min(f.Width, f.Height) / 2)) using (var b = new SolidBrush(front)) g.FillPath(b, p);
        }
    }

    /// Small window at the bottom right: the same information when a studio or a tool (not the render queue) needs a model.
    public class ModelToast : Form
    {
        static ModelToast one;
        ModelToast()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; BackColor = Theme.Panel; ClientSize = new Size(Theme.S(520), Theme.S(92)); SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            var a = Screen.FromPoint(Cursor.Position).WorkingArea; Location = new Point(a.Right - Width - Theme.S(16), a.Bottom - Height - Theme.S(16));
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); using (var p = new Pen(Theme.BlueDeep)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1); g.SmoothingMode = SmoothingMode.AntiAlias; int x = Theme.S(16), w = Width - 2 * x; const TextFormatFlags o = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            using (var f1 = new Font("Segoe UI Semibold", 10f)) TextRenderer.DrawText(g, RunStatus.Head ?? "", f1, new Rectangle(x, Theme.S(10), w, Theme.S(22)), Theme.Text, o);
            using (var f2 = new Font("Segoe UI", 9f)) { TextRenderer.DrawText(g, RunStatus.Detail ?? "", f2, new Rectangle(x, Theme.S(32), w, Theme.S(18)), Theme.Muted, o); if (RunStatus.Downloading) TextRenderer.DrawText(g, RunStatus.Hint, f2, new Rectangle(x, Theme.S(66), w, Theme.S(18)), Theme.Muted, o); }
            RunStatus.Paint(g, new RectangleF(x, Theme.S(55), w, Theme.S(5)), Theme.Card, Theme.Cyan);
        }
        /// Called twice a second by the main window. show: a model is being downloaded and no other display says it.
        public static void Tick(bool show)
        {
            if (show) { if (one == null || one.IsDisposed) { one = new ModelToast(); one.Show(); } one.Invalidate(); }
            else if (one != null) { var t = one; one = null; if (!t.IsDisposed) t.Close(); }
        }
    }
}
