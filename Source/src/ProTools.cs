using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// Base for the small toolbox windows: themed, with a log.
    public class ToolWindow : Form
    {
        protected readonly TextBox LogBox;
        public ToolWindow(string title, int w, int h)
        {
            Text = AppInfo.Name + " — " + title;
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(w), Theme.S(h));
            AppIcon.Apply(this);
            LogBox = new TextBox { Dock = DockStyle.Bottom, Height = Theme.S(150), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            Controls.Add(LogBox);
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        public void Log(string s)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke((Action)(() => Log(s))); } catch { } return; }
            if (LogBox.TextLength > 60000) LogBox.Text = LogBox.Text.Substring(30000);
            LogBox.AppendText(s + Environment.NewLine);
        }
        protected FlowLayoutPanel Bar(DockStyle dock)
        {
            var b = new FlowLayoutPanel { Dock = dock, Height = Theme.S(46), BackColor = Theme.Side, Padding = new Padding(Theme.S(8), Theme.S(7), Theme.S(8), 0), WrapContents = false };
            Controls.Add(b); return b;
        }
        protected FlatBtn Btn(Control parent, string t, Action a, bool primary = false)
        {
            var b = new FlatBtn(t) { Height = Theme.S(32), Width = TextRenderer.MeasureText(t, Font).Width + Theme.S(28), Margin = new Padding(0, 0, Theme.S(4), 0), Primary = primary };
            b.Click += (s, e) => a(); parent.Controls.Add(b); return b;
        }
        protected ComboBox Combo(Control parent, int w, params string[] items)
        {
            var c = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Width = Theme.S(w), Margin = new Padding(0, Theme.S(4), Theme.S(6), 0) };
            c.Items.AddRange(items); if (items.Length > 0) c.SelectedIndex = 0; parent.Controls.Add(c); return c;
        }
        protected ListView Table(params string[] cols)
        {
            var l = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, HideSelection = false };
            foreach (var c in cols) l.Columns.Add(c, Theme.S(140));
            return l;
        }
    }

    // ====================================================================== 38 · four AI models compared
    class CompareGrid : Control
    {
        public Bitmap[] Img = new Bitmap[4]; public string[] Cap = new string[4];
        double zoom = 1, cx = 0.5, cy = 0.5; Point? last;
        public CompareGrid() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Color.Black; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Color.Black);
            g.InterpolationMode = zoom > 2 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            int cw = Width / 2, ch = Height / 2;
            for (int i = 0; i < 4; i++)
            {
                var cell = new Rectangle((i % 2) * cw, (i / 2) * ch, cw - 2, ch - 2);
                g.SetClip(cell);
                var b = Img[i];
                if (b != null)
                {
                    float s = (float)(Math.Min(cell.Width / (double)b.Width, cell.Height / (double)b.Height) * zoom);
                    float w = b.Width * s, h = b.Height * s;
                    float x = (float)(cell.X + cell.Width / 2.0 - cx * w), y = (float)(cell.Y + cell.Height / 2.0 - cy * h);
                    g.DrawImage(b, x, y, w, h);
                }
                g.ResetClip();
                if (Cap[i] != null)
                {
                    var sz = TextRenderer.MeasureText(Cap[i], Font);
                    using (var bb = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillRectangle(bb, cell.X + 6, cell.Y + 6, sz.Width + 10, sz.Height + 6);
                    TextRenderer.DrawText(g, Cap[i], Font, new Point(cell.X + 11, cell.Y + 9), Color.White);
                }
            }
            TextRenderer.DrawText(g, "wheel = zoom · drag = pan · double-click = reset   ×" + zoom.ToString("0.0"), Font, new Point(8, Height - 20), Theme.Muted);
        }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); zoom = Math.Max(1, Math.Min(16, zoom * (e.Delta > 0 ? 1.25 : 0.8))); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); last = e.Location; }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); last = null; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (last == null) return;
            var b = Img.FirstOrDefault(x => x != null); if (b == null) return;
            int cw = Width / 2, ch = Height / 2;
            double s = Math.Min(cw / (double)b.Width, ch / (double)b.Height) * zoom;
            cx -= (e.X - last.Value.X) / (b.Width * s); cy -= (e.Y - last.Value.Y) / (b.Height * s);
            cx = Math.Max(0, Math.Min(1, cx)); cy = Math.Max(0, Math.Min(1, cy));
            last = e.Location; Invalidate();
        }
        protected override void OnDoubleClick(EventArgs e) { base.OnDoubleClick(e); zoom = 1; cx = cy = 0.5; Invalidate(); }
    }

    public class ModelCompareForm : ToolWindow
    {
        readonly CompareGrid grid;
        readonly ComboBox[] slots = new ComboBox[4];
        readonly ComboBox factor;
        readonly TextBox file;
        readonly NumericUpDown at;
        readonly List<KeyValuePair<string, string>> engines = new List<KeyValuePair<string, string>>();
        volatile bool busy;

        public ModelCompareForm(string f) : base("Compare four AI models", 1400, 900)
        {
            engines.Add(new KeyValuePair<string, string>("Original (nearest, no processing)", "ff:neighbor"));
            foreach (var x in new[] { "lanczos", "spline", "bicubic" }) engines.Add(new KeyValuePair<string, string>("FFmpeg " + x, "ff:" + x));
            foreach (var t in Scaling.Types) engines.Add(new KeyValuePair<string, string>("Scale · " + t.ToString(), "sc:" + t.Key));
            foreach (var m in AiDenoise.Models) engines.Add(new KeyValuePair<string, string>("AI Denoiser · " + m.Label, "dn:" + m.Key));
            try { foreach (var m in CustomAi.Models()) engines.Add(new KeyValuePair<string, string>("AI library · " + m, "ai:" + m)); } catch { }
            var top = Bar(DockStyle.Top);
            top.Controls.Add(new Label { Text = "File", Width = Theme.S(36), Height = Theme.S(30), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted });
            file = new TextBox { Width = Theme.S(420), Text = f ?? "", BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, Theme.S(5), Theme.S(4), 0) };
            top.Controls.Add(file);
            Btn(top, "…", () => { using (var d = new OpenFileDialog()) if (d.ShowDialog(this) == DialogResult.OK) file.Text = d.FileName; });
            top.Controls.Add(new Label { Text = "at (s)", Width = Theme.S(46), Height = Theme.S(30), TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Muted });
            at = new ForgeNum { Width = Theme.S(80), DecimalPlaces = 1, Maximum = 100000, Value = 10, BackColor = Theme.Card, ForeColor = Theme.Text, Margin = new Padding(Theme.S(4), Theme.S(5), Theme.S(8), 0) };
            top.Controls.Add(at);
            factor = Combo(top, 70, "×1", "×2", "×4"); factor.SelectedIndex = 1;
            Btn(top, "Compare", Run, true);
            var sl = new TableLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(40), ColumnCount = 4, BackColor = Theme.Panel, Padding = new Padding(Theme.S(6)) };
            int[] def = { 0, 1, engines.FindIndex(e => e.Value == "sc:fsr"), engines.FindIndex(e => e.Value.StartsWith("ai:")) };
            for (int i = 0; i < 4; i++)
            {
                sl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
                slots[i] = new ForgeCombo { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text };
                slots[i].Items.AddRange(engines.Select(e => (object)e.Key).ToArray());
                slots[i].SelectedIndex = Math.Max(0, def[i] < 0 ? Math.Min(i + 4, engines.Count - 1) : def[i]);
                sl.Controls.Add(slots[i], i, 0);
            }
            grid = new CompareGrid { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9f) };
            Controls.Add(grid); Controls.Add(sl); Controls.SetChildIndex(sl, 1);
            grid.BringToFront();
            Log("Choose four engines, a file and a time, then Compare. AI models need the AI runtime (AI Models).");
        }

        void Run()
        {
            if (busy) return;
            string f = file.Text.Trim(); if (!File.Exists(f)) { Log("Choose a file."); return; }
            busy = true;
            double t = (double)at.Value, k = new[] { 1, 2, 4 }[factor.SelectedIndex];
            var sel = slots.Select(s => engines[s.SelectedIndex]).ToList();
            new Thread(() =>
            {
                try
                {
                    string src = Fx.Temp("compare", ".png");
                    Fx.Capture("-y -loglevel error -ss " + Fx.F(t) + " -i " + Fx.Q(f) + " -map 0:v:0 -frames:v 1 " + Fx.Q(src), 60000);
                    if (!File.Exists(src)) { Log("Could not read a frame at " + t + " s."); return; }
                    var job = new Job { Path = src, Kind = MediaKind.Image }; Runner.Probe(job); job.Kind = MediaKind.Image;
                    Log("Frame " + job.Width + "×" + job.Height + " at " + Fx.Time(t));
                    for (int i = 0; i < 4; i++)
                    {
                        var sw = Stopwatch.StartNew(); string err;
                        string o = Process(sel[i].Value, job, k, i, out err);
                        double ms = sw.Elapsed.TotalMilliseconds;
                        Bitmap b = null;
                        if (o != null && File.Exists(o)) try { using (var s2 = new MemoryStream(File.ReadAllBytes(o))) b = new Bitmap(s2); } catch { }
                        int ii = i; string cap = sel[i].Key + (b != null ? "  ·  " + b.Width + "×" + b.Height + "  ·  " + (ms / 1000).ToString("0.00") + " s" : "  ·  failed");
                        if (b == null) Log(sel[i].Key + ": " + err);
                        BeginInvoke((Action)(() => { var old = grid.Img[ii]; grid.Img[ii] = b; grid.Cap[ii] = cap; if (old != null) old.Dispose(); grid.Invalidate(); }));
                    }
                    Log("Done.");
                }
                catch (Exception ex) { Log("Error: " + ex.Message); }
                finally { busy = false; }
            }) { IsBackground = true }.Start();
        }

        static OutFormat Png { get { return Formats.All.FirstOrDefault(x => x.Label == "PNG — Lossless + transparence"); } }

        string Process(string key, Job job, double k, int slot, out string err)
        {
            err = null;
            string o = Fx.Temp("compare", ".png");
            string kind = key.Substring(0, 2), arg = key.Substring(3);
            if (kind == "ff")
            {
                Fx.Capture("-y -loglevel error -i " + Fx.Q(job.Path) + " -vf scale=iw*" + Fx.F(k) + ":ih*" + Fx.F(k) + ":flags=" + arg + " " + Fx.Q(o), 60000);
                return o;
            }
            var s = new ConvSettings { Format = Png };
            if (kind == "sc")
            {
                s.ScaleEnabled = true; s.ScaleType = arg; s.ScaleFactor = k;
                bool vk; string vf = Scaling.Filter(s, job, true, out vk, out err);
                if (vf == null) return null;
                string r = Fx.Capture("-y -loglevel error " + (vk ? Scaling.VulkanArgs : "") + "-i " + Fx.Q(job.Path) + " -vf \"" + vf + "\" -frames:v 1 " + Fx.Q(o), 120000);
                if (!File.Exists(o)) { err = r.Trim(); return null; }
                return o;
            }
            AiDenoise.Stage st;
            if (kind == "dn")
            {
                s.DnEnabled = true; s.DnModel = arg;
                if (!AiDenoise.ReadyFor(s)) { err = AiDenoise.StatusFor(arg); return null; }
                st = AiDenoise.Build(job, s, true, out err);
            }
            else st = CustomAi.BuildModel(job, s, true, arg, true, false, 0, k, "compare" + slot, out err);
            if (st == null) return null;
            try { Directory.CreateDirectory(st.TempDir); } catch { }
            string last;
            int code = Rtx.RunDriver(st.Plan, p => { }, l => { }, () => false, out last);
            if (code != 0 || !File.Exists(st.Intermediate)) { err = last; return null; }
            return st.Intermediate;
        }
    }

    // ====================================================================== 39 · benchmark
    public class BenchmarkForm : ToolWindow
    {
        readonly ListView table;
        readonly ComboBox size;
        volatile bool busy, cancel;
        static string HistoryFile { get { return Path.Combine(AppPaths.DataDir, "benchmark.txt"); } }

        public BenchmarkForm() : base("CPU / GPU benchmark", 980, 720)
        {
            var top = Bar(DockStyle.Top);
            size = Combo(top, 170, "1080p (10 s, 600 frames)", "4K UHD (5 s, 300 frames)");
            Btn(top, "Run the benchmark", Run, true);
            Btn(top, "Stop", () => cancel = true);
            Btn(top, "History", () => { if (File.Exists(HistoryFile)) Process.Start("notepad.exe", Fx.Q(HistoryFile)); });
            table = Table("Test", "Engine", "Speed (fps)", "× real time", "Note");
            table.Columns[0].Width = Theme.S(170); table.Columns[1].Width = Theme.S(250); table.Columns[4].Width = Theme.S(260);
            Controls.Add(table); table.BringToFront();
            Log("CPU: " + Environment.ProcessorCount + " threads — " + Cpu());
            Log("Each test encodes a generated clip and writes nothing to disk (FFmpeg null output).");
        }

        static string Cpu()
        {
            try { return (Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "") ?? "").ToString().Trim(); } catch { return ""; }
        }

        void Run()
        {
            if (busy) return;
            busy = true; cancel = false; table.Items.Clear();
            bool uhd = size.SelectedIndex == 1;
            string s = uhd ? "3840x2160" : "1920x1080"; int frames = uhd ? 300 : 600;
            string src = "-f lavfi -i testsrc2=s=" + s + ":r=60:d=" + (uhd ? 5 : 10);
            var tests = new List<string[]>
            {
                new[] { "Encode", "x264 (CPU) preset medium", "-c:v libx264 -preset medium -crf 23" },
                new[] { "Encode", "x264 (CPU) preset veryfast", "-c:v libx264 -preset veryfast -crf 23" },
                new[] { "Encode", "x265 (CPU) preset medium", "-c:v libx265 -preset medium -crf 26 -x265-params log-level=error" },
                new[] { "Encode", "SVT-AV1 (CPU) preset 8", "-c:v libsvtav1 -preset 8 -crf 35" },
                new[] { "Encode", "NVIDIA NVENC H.264", "-c:v h264_nvenc -preset p4" },
                new[] { "Encode", "NVIDIA NVENC HEVC", "-c:v hevc_nvenc -preset p4" },
                new[] { "Encode", "NVIDIA NVENC AV1", "-c:v av1_nvenc -preset p4" },
                new[] { "Encode", "Intel Quick Sync H.264", "-c:v h264_qsv" },
                new[] { "Encode", "Intel Quick Sync HEVC", "-c:v hevc_qsv" },
                new[] { "Encode", "Intel Quick Sync AV1", "-c:v av1_qsv" },
                new[] { "Encode", "AMD AMF H.264", "-c:v h264_amf" },
                new[] { "Encode", "AMD AMF HEVC", "-c:v hevc_amf" },
                new[] { "Encode", "AMD AMF AV1", "-c:v av1_amf" },
                new[] { "Scale", "zscale Lanczos ×2 (CPU)", "-vf zscale=w=iw*2:h=ih*2:filter=lanczos -f null" },
                new[] { "Scale", "swscale Lanczos ×2 (CPU)", "-vf scale=iw*2:ih*2:flags=lanczos -f null" },
            };
            new Thread(() =>
            {
                var hist = new StringBuilder(DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "  " + s + "  " + Cpu() + "\r\n");
                string dec = Fx.Temp("bench", ".mkv");
                Fx.Capture("-y -loglevel error " + src + " -c:v libx264 -preset ultrafast -crf 18 " + Fx.Q(dec), 300000);
                foreach (var t in tests)
                {
                    if (cancel) break;
                    string args = t[2].EndsWith("-f null") ? src + " " + t[2] + " -" : src + " " + t[2] + " -f null -";
                    Measure(t[0], t[1], args, frames, hist);
                }
                if (!cancel && File.Exists(dec))
                {
                    Measure("Decode", "H.264 (CPU)", "-i " + Fx.Q(dec) + " -f null -", frames, hist);
                    Measure("Decode", "H.264 (NVIDIA CUDA)", "-hwaccel cuda -i " + Fx.Q(dec) + " -f null -", frames, hist);
                    Measure("Decode", "H.264 (D3D11VA)", "-hwaccel d3d11va -i " + Fx.Q(dec) + " -f null -", frames, hist);
                }
                try { File.Delete(dec); } catch { }
                try { File.AppendAllText(HistoryFile, hist + "\r\n"); } catch { }
                Log(cancel ? "Stopped." : "Done — results added to " + HistoryFile);
                busy = false;
            }) { IsBackground = true }.Start();
        }

        void Measure(string kind, string name, string args, int frames, StringBuilder hist)
        {
            var sw = Stopwatch.StartNew();
            string o = Fx.Capture("-y -loglevel error -benchmark " + args, 600000);
            double secs = sw.Elapsed.TotalSeconds;
            bool ok = !o.ToLowerInvariant().Contains("error") && !o.Contains("Unknown encoder") && !o.Contains("not found") && secs > 0.05;
            var m = System.Text.RegularExpressions.Regex.Match(o, @"rtime=([\d.]+)s");
            if (m.Success) { double r = Fx.D(m.Groups[1].Value); if (r > 0) secs = r; }
            double fps = frames / secs;
            string first = o.Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0 && !x.StartsWith("bench")) ?? "";
            var it = new ListViewItem(new[] { kind, name, ok ? fps.ToString("0.0") : "—", ok ? (fps / 60).ToString("0.00") + "×" : "", ok ? "" : (first.Length > 80 ? first.Substring(0, 80) : first) });
            if (!ok) it.ForeColor = Theme.Muted;
            try { BeginInvoke((Action)(() => table.Items.Add(it))); } catch { }
            hist.Append("  " + kind.PadRight(8) + name.PadRight(34) + (ok ? fps.ToString("0.0").PadLeft(8) + " fps" : "  unavailable") + "\r\n");
        }
    }

    // ====================================================================== 40 · resumable (segmented) encoding
    public static class Resumable
    {
        public const double SegSec = 60;
        public static string Root { get { return Path.Combine(Path.GetTempPath(), "FFmpegForge", "resume"); } }

        /// The encode can be segmented: one plain FFmpeg command, one input, a single video file, no seeking / two-pass.
        public static bool Eligible(string args, string outPath, double duration)
        {
            if (duration < SegSec * 2 || string.IsNullOrEmpty(args) || string.IsNullOrEmpty(outPath)) return false;
            string ext = Path.GetExtension(outPath).ToLowerInvariant();
            if (ext != ".mkv" && ext != ".mp4" && ext != ".mov" && ext != ".m4v" && ext != ".webm") return false;
            int inputs = System.Text.RegularExpressions.Regex.Matches(args, @"(^|\s)-i\s").Count;
            if (inputs != 1) return false;
            foreach (var bad in new[] { " -ss ", " -t ", " -to ", "-pass ", "-f image2", "-f segment", "-filter_complex", " -map 0:s", "-attach", "-f lavfi" }) if (args.Contains(bad)) return false;
            return args.TrimEnd().EndsWith("\"" + outPath + "\"");
        }

        static string Key(string args)
        {
            using (var sha = SHA1.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(args))).Replace("-", "").Substring(0, 16);
        }

        /// Runs (or continues) a segmented encode, then joins the segments losslessly into outPath.
        public static int Run(string args, string outPath, double duration, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            string dir = Path.Combine(Root, Key(args));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "job.txt"), outPath + "\n" + DateTime.Now.ToString("s"));
            // one segment list per run (list_<start ms>.csv): times in a list are relative to that run's start
            var done = new List<KeyValuePair<string, double>>();     // segment file, absolute end time
            foreach (var lf in Directory.GetFiles(dir, "list_*.csv"))
            {
                double off = Fx.D(Path.GetFileNameWithoutExtension(lf).Substring(5)) / 1000.0;
                foreach (var l in File.ReadAllLines(lf))
                {
                    var p = l.Split(','); if (p.Length < 3) continue;
                    string f = Path.Combine(dir, p[0]);
                    if (File.Exists(f) && new FileInfo(f).Length > 0 && !done.Any(d => d.Key == p[0])) done.Add(new KeyValuePair<string, double>(p[0], off + Fx.D(p[2])));
                }
            }
            done = done.OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
            double from = done.Count > 0 ? done[done.Count - 1].Value : 0;
            if (done.Count > 0)
            {
                // exact restart point: video frames already encoded / frame rate (the list's end time includes the audio tail)
                long frames = 0; double fps = 0;
                foreach (var d in done)
                {
                    string o = Fx.Probe("-select_streams v:0 -count_packets -show_entries stream=nb_read_packets,r_frame_rate -of default=nw=1 \"" + Path.Combine(dir, d.Key) + "\"");
                    foreach (var l in o.Split('\n'))
                    {
                        if (l.StartsWith("nb_read_packets=")) { long n; if (long.TryParse(l.Substring(16).Trim(), out n)) frames += n; }
                        if (l.StartsWith("r_frame_rate=") && fps == 0) { var r = l.Substring(13).Trim().Split('/'); if (r.Length == 2 && Fx.D(r[1]) > 0) fps = Fx.D(r[0]) / Fx.D(r[1]); }
                    }
                }
                if (fps > 0 && frames > 0) from = frames / fps;
            }
            foreach (var f in Directory.GetFiles(dir, "seg*.mkv")) if (!done.Any(d => d.Key == Path.GetFileName(f))) try { File.Delete(f); } catch { }
            if (done.Count > 0) log("Resumable encoding: " + done.Count + " segment(s) already encoded, continuing at " + Fx.Time(from));
            string list = Path.Combine(dir, "list_" + ((long)Math.Round(from * 1000)).ToString("000000000") + ".csv");
            err = null;
            if (from < duration - 0.5)
            {
                // insert the seek before the input and replace the output by the segment muxer
                int ii = System.Text.RegularExpressions.Regex.Match(args, @"(^|\s)-i\s").Index;
                string head = args.Substring(0, ii), tail = args.Substring(ii);
                string outQ = "\"" + outPath + "\"";
                tail = tail.Substring(0, tail.LastIndexOf(outQ, StringComparison.Ordinal));
                string seg = " -force_key_frames \"expr:gte(t,n_forced*" + Fx.F(SegSec) + ")\" -f segment -segment_time " + Fx.F(SegSec) + " -segment_format matroska -segment_start_number " + done.Count +
                             " -segment_list \"" + list + "\" -segment_list_type csv -segment_list_flags +live -reset_timestamps 1 \"" + Path.Combine(dir, "seg%05d.mkv") + "\"";
                string a2 = head + (from > 0 ? " -ss " + Fx.F(from) : "") + tail + seg;
                double rest = duration - from, baseP = from / duration;
                int code = Runner.Run(Runner.FFmpeg, a2, rest, p => prog(baseP + (1 - baseP) * p * 0.97), log, cancel, out err);
                if (code != 0) { log("Resumable encoding: stopped — the finished segments are kept; convert again with the same settings to continue."); return code; }
            }
            // join
            var segs = Directory.GetFiles(dir, "list_*.csv").SelectMany(lf => File.ReadAllLines(lf)).Select(l => l.Split(',')[0]).Where(x => x.Length > 0 && File.Exists(Path.Combine(dir, x))).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            string concat = Path.Combine(dir, "concat.txt");
            File.WriteAllText(concat, string.Join("\n", segs.Select(s => "file '" + Path.Combine(dir, s).Replace("\\", "/").Replace("'", "'\\''") + "'").ToArray()));
            log("Resumable encoding: joining " + segs.Count + " segments…");
            int c2 = Runner.Run(Runner.FFmpeg, "-hide_banner -nostdin -y -loglevel error -f concat -safe 0 -i \"" + concat + "\" -map 0 -c copy " + (outPath.EndsWith(".mp4") || outPath.EndsWith(".mov") || outPath.EndsWith(".m4v") ? "-movflags +faststart " : "") + "\"" + outPath + "\"", 0, p => { }, log, () => false, out err);
            if (c2 == 0) { try { Directory.Delete(dir, true); } catch { } prog(1); }
            return c2;
        }

        public static List<string[]> States()
        {
            var r = new List<string[]>();
            if (!Directory.Exists(Root)) return r;
            foreach (var d in Directory.GetDirectories(Root))
            {
                string job = Path.Combine(d, "job.txt");
                var lines = File.Exists(job) ? File.ReadAllLines(job) : new[] { "?", "" };
                long size = Directory.GetFiles(d).Sum(f => new FileInfo(f).Length);
                int n = Directory.GetFiles(d, "seg*.mkv").Length;
                r.Add(new[] { lines[0], lines.Length > 1 ? lines[1] : "", n.ToString(), (size / 1048576.0).ToString("0.0") + " MB", d });
            }
            return r;
        }
    }

    public class ResumeForm : ToolWindow
    {
        readonly ListView table;
        public ResumeForm() : base("Resume interrupted encodes", 900, 520)
        {
            var top = Bar(DockStyle.Top);
            Btn(top, "Refresh", Fill);
            Btn(top, "Delete the selected state", () => { foreach (ListViewItem it in table.SelectedItems) try { Directory.Delete((string)it.Tag, true); } catch { } Fill(); });
            Btn(top, "Delete all", () => { try { if (Directory.Exists(Resumable.Root)) Directory.Delete(Resumable.Root, true); } catch { } Fill(); });
            table = Table("Output", "Started", "Segments", "Size");
            table.Columns[0].Width = Theme.S(480);
            Controls.Add(table); table.BringToFront();
            Log("Tick 'Resumable encoding' in SMART PROCESSING (main window). An interrupted encode continues when you convert the same file with the same settings again.");
            Fill();
        }
        void Fill() { table.Items.Clear(); foreach (var s in Resumable.States()) table.Items.Add(new ListViewItem(s.Take(4).ToArray()) { Tag = s[4] }); }
    }

    // ====================================================================== 42 · cache
    public static class CacheManager
    {
        public static List<KeyValuePair<string, string>> Folders()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "FFmpegForge");
            var l = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("Temporary files (previews, toolbox, LUTs, AI intermediates)", tmp),
                new KeyValuePair<string, string>("Resumable encoding segments", Resumable.Root),
                new KeyValuePair<string, string>("Pipeline Studio cache (intermediates)", Path.Combine(tmp, "pipeline-cache")),
                new KeyValuePair<string, string>("Mask pictures", Path.Combine(AppPaths.DataDir, "masks")),
                new KeyValuePair<string, string>("Hugging Face model cache (Depth Anything, CLAP)", Path.Combine(AiDenoise.Root, "hf")),
                new KeyValuePair<string, string>("PyTorch model cache (torchvision)", Path.Combine(AiDenoise.Root, "torch-hub")),
                new KeyValuePair<string, string>("Python package cache (uv)", Path.Combine(AiDenoise.Root, "cache")),
                new KeyValuePair<string, string>("Tools package cache (uv)", Path.Combine(ColorTools.Root, "cache")),
            };
            return l;
        }

        public static long Size(string d)
        {
            try { return Directory.Exists(d) ? new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => { try { return f.Length; } catch { return 0L; } }) : 0; }
            catch { return 0; }
        }

        /// Deletes files older than maxAgeDays, then the oldest ones until the folder fits maxMb. Files in use are skipped.
        public static long Clean(string d, double maxAgeDays, double maxMb, bool everything)
        {
            if (!Directory.Exists(d)) return 0;
            long freed = 0;
            var files = new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories).OrderBy(f => f.LastWriteTimeUtc).ToList();
            long total = files.Sum(f => f.Length);
            foreach (var f in files)
            {
                bool old = everything || (maxAgeDays > 0 && (DateTime.UtcNow - f.LastWriteTimeUtc).TotalDays > maxAgeDays);
                bool over = maxMb > 0 && total > maxMb * 1048576;
                if (!old && !over) continue;
                try { long len = f.Length; f.Delete(); freed += len; total -= len; } catch { }
            }
            foreach (var sub in new DirectoryInfo(d).EnumerateDirectories("*", SearchOption.AllDirectories).OrderByDescending(x => x.FullName.Length))
                try { if (!sub.EnumerateFileSystemInfos().Any()) sub.Delete(); } catch { }
            return freed;
        }

        /// Automatic clean at start-up (settings: cache_days, cache_mb), temporary folder only.
        public static void AutoClean(Dictionary<string, string> settings)
        {
            string v; double days = 7, mb = 20000;
            if (settings.TryGetValue("cache_days", out v)) days = Fx.D(v);
            if (settings.TryGetValue("cache_mb", out v)) mb = Fx.D(v);
            if (settings.TryGetValue("cache_auto", out v) && v == "0") return;
            new Thread(() =>
            {
                try
                {
                    string tmp = Path.Combine(Path.GetTempPath(), "FFmpegForge");
                    foreach (var sub in new[] { "toolbox", "vision", "compare", "multitrack", "bench", "luts", "audiolab", "hdrtools" })
                        Clean(Path.Combine(tmp, sub), Math.Max(1, days), 0, false);
                    Clean(tmp, 0, double.IsNaN(mb) ? 20000 : mb, false);
                    Clean(Resumable.Root, Math.Max(days, 14), 0, false);
                }
                catch { }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
        }
    }

    public class CacheForm : ToolWindow
    {
        readonly ListView table;
        readonly NumericUpDown days, mb;
        readonly CheckBox auto;
        public CacheForm() : base("Smart cache management", 1000, 600)
        {
            var top = Bar(DockStyle.Top);
            Btn(top, "Refresh", Fill);
            Btn(top, "Clean the selected (keep recent)", () => Clean(false));
            Btn(top, "Empty the selected", () => { if (MessageBox.Show(this, "Delete everything in the selected folders? This cannot be undone (models will download again when needed).", AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes) Clean(true); });
            Btn(top, "Open", () => { foreach (ListViewItem it in table.SelectedItems) if (Directory.Exists((string)it.Tag)) Process.Start("explorer.exe", Fx.Q((string)it.Tag)); });
            var opt = Bar(DockStyle.Top);
            auto = new ForgeCheck { Text = "Clean automatically at start-up", Width = Theme.S(240), Height = Theme.S(30), ForeColor = Theme.Text, Checked = Get("cache_auto", "1") == "1" };
            opt.Controls.Add(auto);
            opt.Controls.Add(new Label { Text = "older than (days)", Width = Theme.S(110), Height = Theme.S(30), TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Muted });
            days = new ForgeNum { Width = Theme.S(60), Minimum = 1, Maximum = 365, Value = (decimal)Math.Max(1, Fx.D(Get("cache_days", "7"))), Margin = new Padding(Theme.S(4), Theme.S(5), Theme.S(8), 0) };
            opt.Controls.Add(days);
            opt.Controls.Add(new Label { Text = "temporary folder limit (MB)", Width = Theme.S(170), Height = Theme.S(30), TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Muted });
            mb = new ForgeNum { Width = Theme.S(90), Minimum = 500, Maximum = 2000000, Increment = 1000, Value = (decimal)Math.Max(500, Fx.D(Get("cache_mb", "20000"))), Margin = new Padding(Theme.S(4), Theme.S(5), Theme.S(8), 0) };
            opt.Controls.Add(mb);
            Btn(opt, "Save", () => { Set("cache_auto", auto.Checked ? "1" : "0"); Set("cache_days", days.Value.ToString()); Set("cache_mb", mb.Value.ToString()); Log("Saved."); });
            table = Table("Folder", "Size", "Files", "Path");
            table.Columns[0].Width = Theme.S(360); table.Columns[3].Width = Theme.S(380);
            Controls.Add(table); table.BringToFront();
            Fill();
        }
        static string Get(string k, string def) { return MainForm.Setting(k, def); }
        static void Set(string k, string v) { MainForm.SetSetting(k, v); }

        void Fill()
        {
            table.Items.Clear();
            foreach (var f in CacheManager.Folders())
            {
                long sz = CacheManager.Size(f.Value);
                int n = 0; try { if (Directory.Exists(f.Value)) n = Directory.EnumerateFiles(f.Value, "*", SearchOption.AllDirectories).Count(); } catch { }
                table.Items.Add(new ListViewItem(new[] { f.Key, (sz / 1048576.0).ToString("0.0") + " MB", n.ToString(), f.Value }) { Tag = f.Value });
            }
        }

        void Clean(bool all)
        {
            long freed = 0;
            foreach (ListViewItem it in table.SelectedItems) freed += CacheManager.Clean((string)it.Tag, all ? 0 : (double)days.Value, all ? 0 : (double)mb.Value, all);
            Log("Freed " + (freed / 1048576.0).ToString("0.0") + " MB.");
            Fill();
        }
    }

    // ====================================================================== 41 · projects / autosave
    public class ProjectForm : ToolWindow
    {
        public ProjectForm(IToolHost host) : base("Projects and automatic saving", 760, 420)
        {
            var mf = host as MainForm;
            var top = Bar(DockStyle.Top);
            Btn(top, "Save the project…", () => { if (mf == null) return; using (var d = new SaveFileDialog { Filter = "FFmpeg Forge project|*.forgeproj", FileName = "Project.forgeproj" }) if (d.ShowDialog(this) == DialogResult.OK) { File.WriteAllText(d.FileName, mf.ProjectJson(), new UTF8Encoding(false)); Log("Saved: " + d.FileName); } }, true);
            Btn(top, "Open a project…", () => { if (mf == null) return; using (var d = new OpenFileDialog { Filter = "FFmpeg Forge project|*.forgeproj" }) if (d.ShowDialog(this) == DialogResult.OK) { string e = mf.LoadProject(File.ReadAllText(d.FileName)); Log(e ?? "Opened: " + d.FileName); } });
            Btn(top, "Restore the last autosave", () => { if (mf == null) return; string f = MainForm.AutosaveFile; if (!File.Exists(f)) { Log("No autosave yet."); return; } string e = mf.LoadProject(File.ReadAllText(f)); Log(e ?? "Restored the autosave of " + File.GetLastWriteTime(f)); });
            var opt = Bar(DockStyle.Top);
            var on = new ForgeCheck { Text = "Save automatically (queue + settings)", Width = Theme.S(280), Height = Theme.S(30), ForeColor = Theme.Text, Checked = MainForm.Setting("autosave", "1") == "1" };
            opt.Controls.Add(on);
            opt.Controls.Add(new Label { Text = "every (s)", Width = Theme.S(70), Height = Theme.S(30), TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Muted });
            var every = new ForgeNum { Width = Theme.S(70), Minimum = 10, Maximum = 3600, Value = (decimal)Math.Max(10, Fx.D(MainForm.Setting("autosave_s", "60"))), Margin = new Padding(Theme.S(4), Theme.S(5), Theme.S(8), 0) };
            opt.Controls.Add(every);
            Btn(opt, "Apply", () => { MainForm.SetSetting("autosave", on.Checked ? "1" : "0"); MainForm.SetSetting("autosave_s", every.Value.ToString()); if (mf != null) mf.RestartAutosave(); Log("Saved."); });
            var info = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, Padding = new Padding(Theme.S(14)), Text = "Autosave file: " + MainForm.AutosaveFile + "\n\nThe queue (files, In / Out points) and every setting of the main window are written every few seconds when something changed. If FFmpeg Forge closes unexpectedly, it offers to restore them at the next start.\n\nProjects (.forgeproj) are plain JSON: you can keep one per job and reopen it later." };
            Controls.Add(info); info.BringToFront();
        }
    }

    // ====================================================================== 47 · plugins
    public class PluginDef
    {
        public string Dir, Name, Type = "filter", Desc = "", Chain, Exe, Args, OutExt = ".mp4", Category = "Plugins", Author = "", Version = "";
        public bool Enabled = true;
        public List<TParam> Params = new List<TParam>();
        public Dictionary<string, string> Settings = new Dictionary<string, string>();
    }

    public static class Plugins
    {
        public static string Root { get { return Path.Combine(AppPaths.Portable ? AppPaths.AppDir : AppPaths.DataDir, "Plugins"); } }

        public static List<PluginDef> Load()
        {
            var r = new List<PluginDef>();
            try
            {
                Directory.CreateDirectory(Root);
                foreach (var d in Directory.GetDirectories(Root))
                {
                    string ini = Path.Combine(d, "plugin.ini");
                    if (!File.Exists(ini)) continue;
                    var p = new PluginDef { Dir = d, Name = Path.GetFileName(d) };
                    foreach (var raw in File.ReadAllLines(ini, Encoding.UTF8))
                    {
                        string l = raw.Trim(); if (l.Length == 0 || l.StartsWith(";") || l.StartsWith("#")) continue;
                        int i = l.IndexOf('='); if (i < 0) continue;
                        string k = l.Substring(0, i).Trim().ToLowerInvariant(), v = l.Substring(i + 1).Trim();
                        switch (k)
                        {
                            case "name": p.Name = v; break;
                            case "type": p.Type = v.ToLowerInvariant(); break;
                            case "description": p.Desc = v; break;
                            case "category": p.Category = v; break;
                            case "author": p.Author = v; break;
                            case "version": p.Version = v; break;
                            case "chain": p.Chain = v; break;
                            case "exe": p.Exe = v; break;
                            case "args": p.Args = v; break;
                            case "output_ext": p.OutExt = v.StartsWith(".") ? v : "." + v; break;
                            case "param":
                                // key|Label|number|min|max|default   key|Label|choice|default index|a,b,c   key|Label|text|default   key|Label|bool|0/1
                                var a = v.Split('|');
                                if (a.Length < 3) break;
                                if (a[2] == "number" && a.Length >= 6) p.Params.Add(TParam.Num(a[0], a[1], Fx.D(a[3]), Fx.D(a[4]), Fx.D(a[5]), Math.Max(0.01, (Fx.D(a[4]) - Fx.D(a[3])) / 100), 2));
                                else if (a[2] == "choice" && a.Length >= 5) p.Params.Add(TParam.Pick(a[0], a[1], (int)Fx.D(a[3]), a[4].Split(',')));
                                else if (a[2] == "bool") p.Params.Add(TParam.Bool(a[0], a[1], a.Length > 3 && a[3] == "1"));
                                else p.Params.Add(TParam.Text(a[0], a[1], a.Length > 3 ? a[3] : ""));
                                break;
                            default: p.Settings[k] = v; break;
                        }
                    }
                    p.Enabled = !File.Exists(Path.Combine(d, "disabled"));
                    r.Add(p);
                }
            }
            catch { }
            return r;
        }

        static string Fill(string tpl, TCtx c, PluginDef p, string input, string output)
        {
            var sb = new StringBuilder(tpl);
            foreach (var prm in p.Params)
            {
                string v = prm.Kind == "choice" ? prm.Choices[Math.Max(0, c.I(prm.Key))] : prm.Kind == "bool" ? (c.B(prm.Key) ? "1" : "0") : prm.Kind == "num" ? Fx.F(c.N(prm.Key)) : c.S(prm.Key);
                sb.Replace("{" + prm.Key + "}", v);
            }
            sb.Replace("{input}", input == null ? "" : Fx.Q(input)).Replace("{output}", output == null ? "" : Fx.Q(output)).Replace("{plugin}", Fx.Q(p.Dir)).Replace("{ffmpeg}", Fx.Q(Runner.FFmpeg));
            return sb.ToString();
        }

        /// The plugin's program: inside its own folder, or FFmpeg / ffprobe. Nothing else is started.
        static string ExePath(PluginDef p)
        {
            if (string.IsNullOrEmpty(p.Exe) || p.Exe == "ffmpeg") return Runner.FFmpeg;
            if (p.Exe == "ffprobe") return Runner.FFprobe;
            string full = Path.GetFullPath(Path.Combine(p.Dir, p.Exe));
            if (!full.StartsWith(Path.GetFullPath(p.Dir), StringComparison.OrdinalIgnoreCase)) return null;
            return File.Exists(full) ? full : null;
        }

        static bool Trusted(PluginDef p, string exe)
        {
            if (exe == Runner.FFmpeg || exe == Runner.FFprobe) return true;
            string hash;
            using (var sha = SHA256.Create()) using (var s = File.OpenRead(exe)) hash = BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "");
            string key = "plugin_trust_" + Path.GetFileName(p.Dir).ToLowerInvariant();
            if (MainForm.Setting(key, "") == hash) return true;
            bool ok = false;
            var f = Application.OpenForms.Cast<Form>().LastOrDefault();
            Action ask = () => ok = MessageBox.Show(f, "The plugin \"" + p.Name + "\" wants to run its own program:\n\n" + exe + "\nSHA-256 " + hash + "\n\nOnly allow programs you trust. Allow it (asked again if the file changes)?", AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
            if (f != null && f.InvokeRequired) f.Invoke(ask); else ask();
            if (ok) MainForm.SetSetting(key, hash);
            return ok;
        }

        public static IEnumerable<TTool> Tools()
        {
            foreach (var p in Load().Where(x => x.Enabled && x.Type != "preset"))
            {
                var pd = p;
                var t = new TTool { Cat = "Plugins · " + p.Category, Name = p.Name, Desc = p.Desc + (p.Author.Length > 0 ? "  (by " + p.Author + (p.Version.Length > 0 ? ", " + p.Version : "") + ")" : ""), Input = pd.Type == "tool" && pd.Args != null && !pd.Args.Contains("{input}") ? "none" : "media" };
                t.P.AddRange(p.Params);
                if (pd.Type == "filter") t.P.Add(TParam.Bool("tofilters", "Add to the conversion filters (no export)"));
                t.Run = (c, f) =>
                {
                    string err;
                    if (pd.Type == "filter")
                    {
                        string chain = Fill(pd.Chain ?? "null", c, pd, null, null);
                        if (c.B("tofilters") && c.Host != null) { c.Host.AddVideoFilter(chain); c.Log("  added: " + chain); return null; }
                        string o = Fx.OutPath(f, pd.Name, pd.OutExt);
                        int code = c.Ff("-i " + Fx.Q(f) + " -map 0:v:0? -map 0:a? -vf \"" + chain + "\" -c:v libx264 -crf 17 -preset medium -pix_fmt yuv420p -c:a copy " + Fx.Q(o), Fx.Info(f).Duration, out err);
                        if (code != 0) { c.Log("  failed: " + err); return null; }
                        return o;
                    }
                    string exe = ExePath(pd);
                    if (exe == null) { c.Log("  the plugin's program was not found inside its folder."); return null; }
                    if (!Trusted(pd, exe)) { c.Log("  not allowed."); return null; }
                    string outp = f != null ? Fx.OutPath(f, pd.Name, pd.OutExt) : null;
                    string args = Fill(pd.Args ?? "", c, pd, f, outp);
                    c.Log("  " + Path.GetFileName(exe) + " " + args);
                    int code2 = Runner.Run(exe, args, f != null ? Fx.Info(f).Duration : 0, c.Progress, l => c.Log("  " + l), c.Cancel, out err);
                    if (code2 != 0) { c.Log("  failed (" + code2 + "): " + err); return null; }
                    return outp != null && File.Exists(outp) ? outp : null;
                };
                if (t.Input == "none") { t.RunAll = c => t.Run(c, null); }
                yield return t;
            }
        }

        public const string ExampleIni =
            "; FFmpeg Forge plugin - plain text, read by the Forge Toolbox (Tools > Forge Toolbox > Plugins).\n" +
            "; type = filter  : an FFmpeg filter chain with {parameters}; the toolbox exports or adds it to the conversion filters\n" +
            "; type = tool    : a command line; exe = ffmpeg, ffprobe or a program inside this folder; {input} {output} {plugin} {ffmpeg}\n" +
            "; type = preset  : main-window settings (key = value lines after [settings]) for the preset centre\n" +
            "name = Vintage film look\n" +
            "type = filter\n" +
            "category = Looks\n" +
            "author = FFmpeg Forge\n" +
            "version = 1.0\n" +
            "description = Warm faded colours, soft vignette and fine grain.\n" +
            "param = warmth|Warmth|number|0|0.4|0.15\n" +
            "param = grain|Grain|number|0|30|10\n" +
            "param = vignette|Vignette angle|choice|1|PI/8,PI/5,PI/3.5\n" +
            "chain = colorbalance=rs={warmth}:bs=-{warmth},curves=preset=vintage,noise=alls={grain}:allf=t,vignette=angle={vignette}\n";

        public static void WriteExample()
        {
            string d = Path.Combine(Root, "vintage-look");
            Directory.CreateDirectory(d);
            if (!File.Exists(Path.Combine(d, "plugin.ini"))) File.WriteAllText(Path.Combine(d, "plugin.ini"), ExampleIni, new UTF8Encoding(false));
        }
    }

    public class PluginsForm : ToolWindow
    {
        readonly ListView table;
        public PluginsForm() : base("Third-party plugins", 980, 600)
        {
            var top = Bar(DockStyle.Top);
            Btn(top, "Refresh", Fill);
            Btn(top, "Enable / disable", () => { foreach (ListViewItem it in table.SelectedItems) { var p = (PluginDef)it.Tag; string f = Path.Combine(p.Dir, "disabled"); if (File.Exists(f)) File.Delete(f); else File.WriteAllText(f, ""); } Fill(); });
            Btn(top, "Install from a .zip…", Install);
            Btn(top, "Create the example plugin", () => { Plugins.WriteExample(); Fill(); Log("Example written in " + Plugins.Root + " — open plugin.ini to see the format."); });
            Btn(top, "Open the plugins folder", () => { Directory.CreateDirectory(Plugins.Root); Process.Start("explorer.exe", Fx.Q(Plugins.Root)); });
            table = Table("Plugin", "Type", "Category", "Author", "State", "Description");
            table.Columns[5].Width = Theme.S(320);
            Controls.Add(table); table.BringToFront();
            Log("Plugins folder: " + Plugins.Root + "\nA plugin is a folder with a plain-text plugin.ini. Filter plugins only describe FFmpeg filters; tool plugins can start a program from their own folder after you allow it (checked by SHA-256). Restart the toolbox to see new plugins.");
            Fill();
        }
        void Fill()
        {
            table.Items.Clear();
            foreach (var p in Plugins.Load()) table.Items.Add(new ListViewItem(new[] { p.Name, p.Type, p.Category, p.Author, p.Enabled ? "enabled" : "disabled", p.Desc }) { Tag = p, ForeColor = p.Enabled ? Theme.Text : Theme.Muted });
        }
        void Install()
        {
            using (var d = new OpenFileDialog { Filter = "Plugin archive|*.zip" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string name = Path.GetFileNameWithoutExtension(d.FileName);
                string dst = Path.Combine(Plugins.Root, name);
                Directory.CreateDirectory(dst);
                string o, e;
                int code = Integrations.Exec("tar", "-xf " + Fx.Q(d.FileName) + " -C " + Fx.Q(dst), out o, out e);
                // archives with one top folder: move it up
                var subs = Directory.GetDirectories(dst);
                if (!File.Exists(Path.Combine(dst, "plugin.ini")) && subs.Length == 1 && File.Exists(Path.Combine(subs[0], "plugin.ini")))
                {
                    foreach (var f in Directory.GetFileSystemEntries(subs[0])) { string t = Path.Combine(dst, Path.GetFileName(f)); if (Directory.Exists(f)) Directory.Move(f, t); else File.Move(f, t); }
                    Directory.Delete(subs[0]);
                }
                Log(code == 0 && File.Exists(Path.Combine(dst, "plugin.ini")) ? "Installed: " + dst : "Not a plugin archive (no plugin.ini): " + e);
                Fill();
            }
        }
    }

    // ====================================================================== 48 · preset centre
    public class ForgePreset { public string Name, Group, Desc, Source; public Dictionary<string, string> Settings = new Dictionary<string, string>(); }

    public static class Presets
    {
        public static string Root { get { return Path.Combine(AppPaths.DataDir, "presets"); } }

        /// Settings keys a preset may change (output format, codecs, quality, filters…), never paths or window state.
        static readonly string[] Blocked = { "outdir", "samedir", "window", "ffmpeg", "category", "graph", "extra", "autosave", "cache_", "api_", "server_", "plugin_trust_", "ui_design", "last_" };
        public static bool Allowed(string key) { key = key.ToLowerInvariant(); return !Blocked.Any(b => key == b || (b.EndsWith("_") && key.StartsWith(b))) && key.Length < 40 && key.All(ch => char.IsLetterOrDigit(ch) || ch == '_'); }

        public static ForgePreset Parse(string text, string source)
        {
            var p = new ForgePreset { Source = source };
            bool inSettings = false;
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                string l = raw.Trim(); if (l.Length == 0 || l.StartsWith(";") || l.StartsWith("#")) continue;
                if (l == "[settings]") { inSettings = true; continue; }
                int i = l.IndexOf('='); if (i < 0) continue;
                string k = l.Substring(0, i).Trim(), v = l.Substring(i + 1).Trim();
                if (inSettings) { if (Allowed(k)) p.Settings[k] = v; }
                else if (k == "name") p.Name = v; else if (k == "group") p.Group = v; else if (k == "description") p.Desc = v;
            }
            return string.IsNullOrEmpty(p.Name) || p.Settings.Count == 0 ? null : p;
        }

        public static string Write(ForgePreset p)
        {
            var sb = new StringBuilder("; FFmpeg Forge preset\nname = " + p.Name + "\ngroup = " + (p.Group ?? "My presets") + "\ndescription = " + (p.Desc ?? "") + "\n[settings]\n");
            foreach (var kv in p.Settings.OrderBy(k => k.Key)) sb.Append(kv.Key + " = " + kv.Value + "\n");
            return sb.ToString();
        }

        public static List<ForgePreset> Local()
        {
            var r = new List<ForgePreset>();
            try { Directory.CreateDirectory(Root); foreach (var f in Directory.GetFiles(Root, "*.forgepreset")) { var p = Parse(File.ReadAllText(f), f); if (p != null) r.Add(p); } } catch { }
            foreach (var p in Plugins.Load().Where(x => x.Type == "preset"))
            {
                string ini = File.ReadAllText(Path.Combine(p.Dir, "plugin.ini"));
                var pr = Parse("name = " + p.Name + "\ngroup = Plugins\ndescription = " + p.Desc + "\n" + ini.Substring(Math.Max(0, ini.IndexOf("[settings]"))), p.Dir);
                if (pr != null) r.Add(pr);
            }
            return r;
        }

        /// Downloads a catalogue (HTTPS): a text file listing preset URLs (one per line) or one preset.
        public static List<ForgePreset> Online(string url, Action<string> log)
        {
            var r = new List<ForgePreset>();
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { log("Only https:// catalogues are accepted."); return r; }
            using (var wc = new System.Net.WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;   // TLS 1.2
                string text = wc.DownloadString(url);
                var single = Parse(text, url);
                if (single != null) { r.Add(single); return r; }
                foreach (var l in text.Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.StartsWith("https://")).Take(200))
                {
                    try { var p = Parse(wc.DownloadString(l), l); if (p != null) r.Add(p); } catch (Exception ex) { log("  " + l + ": " + ex.Message); }
                }
            }
            return r;
        }

        static ForgePreset P(string name, string group, string desc, params string[] kv)
        {
            var p = new ForgePreset { Name = name, Group = group, Desc = desc, Source = "built-in" };
            for (int i = 0; i + 1 < kv.Length; i += 2) p.Settings[kv[i]] = kv[i + 1];
            return p;
        }

        /// Built-in collection (keys of the main window's settings.ini).
        public static List<ForgePreset> BuiltIn()
        {
            return new List<ForgePreset>
            {
                P("Upload master (H.265 10-bit MP4)", "Online video", "MP4 H.265 10-bit, high quality, AAC 320 kb/s.", "format", "MP4 — H.264 + AAC (universal)", "vcodec", "h265bd10", "quality", "1", "preset", "3", "akbps", "320"),
                P("Web universal (H.264 + AAC, fast start)", "Online video", "Plays everywhere, good quality.", "format", "MP4 — H.264 + AAC (universal)", "vcodec", "auto", "quality", "2", "preset", "2", "akbps", "192"),
                P("Archive master (H.265 10-bit, quality 0)", "Archive", "Visually lossless H.265 10-bit in MKV.", "format", "MKV — Matroska", "vcodec", "h265bd10", "quality", "0", "preset", "4"),
                P("Small file (VP9 / Opus WebM)", "Archive", "Small files at good quality.", "format", "WEBM — VP9 + Opus (web)", "quality", "3", "preset", "3"),
                P("Broadcast loudness EBU R128 (-23 LUFS)", "Audio", "Measured loudness normalisation to EBU R128.", "normalize", "1", "loud_target", "1"),
                P("Podcast voice (-16 LUFS, mono-friendly)", "Audio", "Streaming loudness, 128 kb/s.", "normalize", "1", "loud_target", "0", "akbps", "128"),
                P("Editing intermediate (ProRes 422 HQ)", "Editing", "ProRes 422 HQ MOV for editing software.", "format", "MOV — Apple ProRes 422 HQ", "vcodec", "prores"),
            };
        }

        /// Applies a preset to the main window: its keys are merged into the settings, then the window reloads them.
        public static void Apply(MainForm mf, ForgePreset p) { if (mf != null) mf.ApplyPreset(p.Settings); }
    }

    public class PresetCenterForm : ToolWindow
    {
        readonly ListView table;
        readonly TextBox url;
        readonly MainForm mf;
        public PresetCenterForm(MainForm mf) : base("Preset download centre", 1080, 680)
        {
            this.mf = mf;
            var top = Bar(DockStyle.Top);
            Btn(top, "Apply to the main window", Apply, true);
            Btn(top, "Install (keep in My presets)", Keep);
            Btn(top, "Save the current settings as a preset…", SaveCurrent);
            Btn(top, "Import file…", () => { using (var d = new OpenFileDialog { Filter = "FFmpeg Forge preset|*.forgepreset;*.txt" }) if (d.ShowDialog(this) == DialogResult.OK) { var p = Presets.Parse(File.ReadAllText(d.FileName), d.FileName); if (p == null) Log("Not a preset."); else { Add(p, "file"); Log("Imported: " + p.Name); } } });
            Btn(top, "Export…", Export);
            Btn(top, "Delete", Delete);
            var ub = Bar(DockStyle.Top);
            ub.Controls.Add(new Label { Text = "Online catalogue (https)", Width = Theme.S(160), Height = Theme.S(30), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted });
            url = new TextBox { Width = Theme.S(620), BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, Theme.S(5), Theme.S(6), 0), Text = MainForm.Setting("preset_catalogue", "") };
            ub.Controls.Add(url);
            Btn(ub, "Browse", Browse);
            table = Table("Preset", "Group", "Source", "Settings", "Description");
            table.Columns[0].Width = Theme.S(300); table.Columns[4].Width = Theme.S(360);
            Controls.Add(table); table.BringToFront();
            foreach (var p in Presets.BuiltIn()) Add(p, "built-in");
            foreach (var p in Presets.Local()) Add(p, "my presets");
            Log("A preset is a plain-text list of main-window settings (no program, no path). Online catalogues: a text file with one preset URL per line, or a single preset — hosted on GitHub or any HTTPS server.");
        }

        void Add(ForgePreset p, string src) { table.Items.Add(new ListViewItem(new[] { p.Name, p.Group ?? "", src, p.Settings.Count.ToString(), p.Desc ?? "" }) { Tag = p }); }
        ForgePreset Sel { get { return table.SelectedItems.Count > 0 ? (ForgePreset)table.SelectedItems[0].Tag : null; } }

        void Apply() { var p = Sel; if (p == null || mf == null) return; Presets.Apply(mf, p); Log("Applied: " + p.Name + " (" + p.Settings.Count + " settings)."); }
        void Keep()
        {
            var p = Sel; if (p == null) return;
            Directory.CreateDirectory(Presets.Root);
            string f = Path.Combine(Presets.Root, string.Concat(p.Name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)) + ".forgepreset");
            File.WriteAllText(f, Presets.Write(p), new UTF8Encoding(false)); Log("Installed: " + f);
        }
        void SaveCurrent()
        {
            if (mf == null) return;
            string name = InputBox.Show("Preset name:", "My preset"); if (string.IsNullOrEmpty(name)) return;
            var p = new ForgePreset { Name = name, Group = "My presets", Desc = "Saved " + DateTime.Now.ToString("yyyy-MM-dd") };
            foreach (var kv in mf.CurrentSettings()) if (Presets.Allowed(kv.Key)) p.Settings[kv.Key] = kv.Value;
            Directory.CreateDirectory(Presets.Root);
            string f = Path.Combine(Presets.Root, string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)) + ".forgepreset");
            File.WriteAllText(f, Presets.Write(p), new UTF8Encoding(false)); Add(p, "my presets"); Log("Saved: " + f);
        }
        void Export() { var p = Sel; if (p == null) return; using (var d = new SaveFileDialog { Filter = "FFmpeg Forge preset|*.forgepreset", FileName = p.Name + ".forgepreset" }) if (d.ShowDialog(this) == DialogResult.OK) File.WriteAllText(d.FileName, Presets.Write(p), new UTF8Encoding(false)); }
        void Delete() { var p = Sel; if (p == null) return; if (p.Source != null && File.Exists(p.Source) && p.Source.StartsWith(Presets.Root)) File.Delete(p.Source); table.Items.Remove(table.SelectedItems[0]); }
        void Browse()
        {
            string u = url.Text.Trim(); if (u.Length == 0) { Log("Type the address of a preset catalogue."); return; }
            MainForm.SetSetting("preset_catalogue", u);
            new Thread(() =>
            {
                try { var l = Presets.Online(u, Log); BeginInvoke((Action)(() => { foreach (var p in l) Add(p, "online"); Log(l.Count + " presets from the catalogue (Apply or Install them)."); })); }
                catch (Exception ex) { Log("Catalogue: " + ex.Message); }
            }) { IsBackground = true }.Start();
        }
    }
}
