using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.2: records an audio input (microphone, line in, USB interface, "Stereo Mix"...) to a WAV file with FFmpeg:
    /// DirectShow capture on Windows (every input the system lists), PulseAudio on Linux, AVFoundation on macOS.
    /// 16 / 24-bit or 32-bit float PCM, RF64 above 4 GB, live level meter.
    public class RecorderForm : Form
    {
        readonly ComboBox cDev, cRate, cCh, cDepth;
        readonly TextBox tDir;
        readonly FlatBtn bRec, bRefresh, bBrowse, bOpen;
        readonly Label lTime, lStatus;
        readonly LevelMeter meter;
        Process proc;
        DateTime started;
        string current;
        readonly System.Windows.Forms.Timer timer;
        List<string> devices = new List<string>();

        public RecorderForm()
        {
            Text = "Record an audio input - " + AppInfo.Name;
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            ClientSize = new Size(Theme.S(620), Theme.S(470)); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AppIcon.Apply(this);
            var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Padding = new Padding(Theme.S(18), Theme.S(16), Theme.S(18), Theme.S(8)) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(130))); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(110)));
            Func<string, Label> L = s => new Label { Text = s, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted, Height = Theme.S(34) };
            Func<string[], int, ComboBox> C = (items, sel) => { var c = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat }; c.Items.AddRange(items); if (items.Length > 0) c.SelectedIndex = sel; return c; };
            cDev = C(new string[0], 0); cDev.DropDownWidth = Theme.S(420);
            bRefresh = new FlatBtn("Refresh") { Icon = "refresh", Dock = DockStyle.Fill, Height = Theme.S(32) };
            cRate = C(new[] { "Device default", "44,100 Hz", "48,000 Hz", "88,200 Hz", "96,000 Hz", "192,000 Hz" }, 2);
            cCh = C(new[] { "Stereo", "Mono" }, 0);
            cDepth = C(new[] { "16-bit PCM", "24-bit PCM", "32-bit float" }, 1);
            tDir = new TextBox { Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "FFmpeg Forge recordings") };
            bBrowse = new FlatBtn("Browse…") { Dock = DockStyle.Fill, Height = Theme.S(32) };
            t.Controls.Add(L("Input"), 0, 0); t.Controls.Add(cDev, 1, 0); t.Controls.Add(bRefresh, 2, 0);
            t.Controls.Add(L("Sample rate"), 0, 1); t.Controls.Add(cRate, 1, 1);
            t.Controls.Add(L("Channels"), 0, 2); t.Controls.Add(cCh, 1, 2);
            t.Controls.Add(L("WAV format"), 0, 3); t.Controls.Add(cDepth, 1, 3);
            t.Controls.Add(L("Folder"), 0, 4); t.Controls.Add(tDir, 1, 4); t.Controls.Add(bBrowse, 2, 4);
            var mid = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(18), Theme.S(6), Theme.S(18), Theme.S(6)) };
            lTime = new Label { Dock = DockStyle.Top, Height = Theme.S(46), Text = "00:00:00", Font = new Font("Segoe UI Semibold", 22f), ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft };
            meter = new LevelMeter { Dock = DockStyle.Top, Height = Theme.S(22) };
            lStatus = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, Padding = new Padding(0, Theme.S(8), 0, 0), Text = "Choose the input, then click Record. The file is written as you record (nothing is lost if the computer stops)." };
            mid.Controls.Add(lStatus); mid.Controls.Add(meter); mid.Controls.Add(lTime);
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(60), FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Side, Padding = new Padding(Theme.S(12), Theme.S(12), Theme.S(12), 0) };
            bRec = new FlatBtn("Record") { Primary = true, Width = Theme.S(150), Height = Theme.S(36), Margin = new Padding(Theme.S(8), 0, 0, 0) };
            bOpen = new FlatBtn("Show the file") { Icon = "folder", Width = Theme.S(150), Height = Theme.S(36), Enabled = false };
            bottom.Controls.Add(bRec); bottom.Controls.Add(bOpen);
            Controls.Add(mid); Controls.Add(bottom); Controls.Add(t);
            bRefresh.Click += (s, e) => LoadDevices();
            bBrowse.Click += (s, e) => { using (var d = new FolderBrowserDialog { SelectedPath = tDir.Text }) if (d.ShowDialog(this) == DialogResult.OK) tDir.Text = d.SelectedPath; };
            bRec.Click += (s, e) => { if (proc == null) Start(); else Stop(); };
            bOpen.Click += (s, e) => { if (current != null && File.Exists(current)) try { Process.Start("explorer.exe", "/select,\"" + current + "\""); } catch { } };
            timer = new System.Windows.Forms.Timer { Interval = 200 };
            timer.Tick += (s, e) => { if (proc != null) lTime.Text = (DateTime.Now - started).ToString(@"hh\:mm\:ss"); };
            Shown += (s, e) => LoadDevices();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        /// Audio inputs as FFmpeg sees them.
        public static List<string> ListInputs(out string error)
        {
            error = null;
            var l = new List<string>();
            if (!AppPaths.IsWindows) { l.Add("default"); return l; }
            if (string.IsNullOrEmpty(Runner.FFmpeg) || !File.Exists(Runner.FFmpeg)) { error = "FFmpeg was not found."; return l; }
            try
            {
                var psi = new ProcessStartInfo(Runner.FFmpeg, "-hide_banner -list_devices true -f dshow -i dummy")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, StandardErrorEncoding = Encoding.UTF8 };
                using (var p = Process.Start(psi))
                {
                    string err = p.StandardError.ReadToEnd(); p.WaitForExit(15000);
                    bool audioSection = false;
                    foreach (var raw in err.Split('\n'))
                    {
                        string line = raw.TrimEnd('\r');
                        if (line.Contains("DirectShow audio devices")) { audioSection = true; continue; }
                        if (line.Contains("DirectShow video devices")) { audioSection = false; continue; }
                        if (line.Contains("Alternative name")) continue;
                        var m = Regex.Match(line, "\"([^\"]+)\"\\s*\\((audio|video|audio, video|none)\\)");
                        if (m.Success) { if (m.Groups[2].Value.Contains("audio")) l.Add(m.Groups[1].Value); continue; }
                        var m2 = Regex.Match(line, "\\]\\s+\"([^\"]+)\"\\s*$");
                        if (m2.Success && audioSection) l.Add(m2.Groups[1].Value);
                    }
                }
            }
            catch (Exception ex) { error = ex.Message; }
            return l.Distinct().ToList();
        }

        void LoadDevices()
        {
            lStatus.Text = "Looking for the audio inputs…";
            bRefresh.Enabled = false;
            new Thread(() =>
            {
                string err; var l = ListInputs(out err);
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        bRefresh.Enabled = true;
                        devices = l;
                        cDev.Items.Clear(); foreach (var d in l) cDev.Items.Add(d);
                        if (l.Count > 0) cDev.SelectedIndex = 0;
                        lStatus.Text = err != null ? "Could not list the inputs: " + err
                                     : l.Count == 0 ? "No audio input was found. Plug in a microphone or enable an input in the Windows sound settings (Recording tab), then click Refresh."
                                     : l.Count + " input" + (l.Count > 1 ? "s" : "") + " found. To record what the computer plays, enable \"Stereo Mix\" in the Windows sound settings if your sound card has it.";
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        }

        void Start()
        {
            if (cDev.SelectedIndex < 0) { lStatus.Text = "Choose an input first."; return; }
            try { Directory.CreateDirectory(tDir.Text); } catch (Exception ex) { lStatus.Text = "The folder cannot be created: " + ex.Message; return; }
            string dev = devices[cDev.SelectedIndex];
            current = Path.Combine(tDir.Text, "Recording " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + ".wav");
            int[] rates = { 0, 44100, 48000, 88200, 96000, 192000 };
            int rate = rates[cRate.SelectedIndex], ch = cCh.SelectedIndex == 0 ? 2 : 1;
            string codec = new[] { "pcm_s16le", "pcm_s24le", "pcm_f32le" }[cDepth.SelectedIndex];
            string input = AppPaths.IsWindows
                ? "-f dshow -audio_buffer_size 40" + (rate > 0 ? " -sample_rate " + rate : "") + " -channels " + ch + " -i \"audio=" + dev.Replace("\"", "") + "\""
                : AppPaths.IsMac ? "-f avfoundation -i \":0\"" : "-f pulse -i default";
            string args = "-hide_banner -loglevel info -stats_period 0.2 " + input + " -af \"ebur128=peak=sample:framelog=verbose\" -c:a " + codec +
                          (AppPaths.IsWindows ? "" : " -ac " + ch + (rate > 0 ? " -ar " + rate : "")) + " -rf64 auto -y \"" + current + "\"";
            try
            {
                var psi = new ProcessStartInfo(Runner.FFmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardErrorEncoding = Encoding.UTF8 };
                proc = Process.Start(psi);
            }
            catch (Exception ex) { proc = null; lStatus.Text = "FFmpeg could not start: " + ex.Message; return; }
            started = DateTime.Now; timer.Start();
            bRec.Text = "Stop"; bRec.Invalidate(); bOpen.Enabled = false;
            foreach (Control c in new Control[] { cDev, cRate, cCh, cDepth, tDir, bBrowse, bRefresh }) c.Enabled = false;
            lStatus.Text = "Recording to " + current;
            var p = proc;
            var tail = new StringBuilder();
            new Thread(() =>
            {
                var rxM = new Regex(@"M:\s*(-?[\d.]+|-inf)", RegexOptions.Compiled);
                var rxP = new Regex(@"(?:SPK|FTPK|TPK):\s*(-?[\d.]+|-inf)\s+(-?[\d.]+|-inf)?", RegexOptions.Compiled);
                string line;
                try
                {
                    while ((line = p.StandardError.ReadLine()) != null)
                    {
                        var mp = rxP.Match(line); var mm = rxM.Match(line);
                        if (mp.Success || mm.Success)
                        {
                            double pk = Db(mp.Success ? mp.Groups[1].Value : null), pk2 = mp.Success && mp.Groups[2].Success ? Db(mp.Groups[2].Value) : pk, lm = Db(mm.Success ? mm.Groups[1].Value : null);
                            try { BeginInvoke((Action)(() => meter.Set(Math.Max(pk, pk2), lm))); } catch { }
                        }
                        else if (!line.StartsWith("size=") && line.Trim().Length > 0) { tail.AppendLine(line); if (tail.Length > 4000) tail.Remove(0, tail.Length - 4000); }
                    }
                }
                catch { }
                p.WaitForExit();
                int code = p.ExitCode;
                try { BeginInvoke((Action)(() => Finished(code, tail.ToString()))); } catch { }
            }) { IsBackground = true }.Start();
        }

        static double Db(string s)
        {
            double d;
            if (s == null || s == "-inf" || !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return -120;
            return d;
        }

        void Stop()
        {
            if (proc == null) return;
            try { proc.StandardInput.Write("q"); proc.StandardInput.Flush(); } catch { }
            lStatus.Text = "Finishing the file…";
            bRec.Enabled = false;
            var p = proc;
            new Thread(() => { if (!p.WaitForExit(8000)) try { p.Kill(); } catch { } }) { IsBackground = true }.Start();
        }

        void Finished(int code, string log)
        {
            timer.Stop();
            proc = null;
            bRec.Text = "Record"; bRec.Enabled = true; bRec.Invalidate();
            foreach (Control c in new Control[] { cDev, cRate, cCh, cDepth, tDir, bBrowse, bRefresh }) c.Enabled = true;
            meter.Set(-120, -120);
            bool ok = current != null && File.Exists(current) && new FileInfo(current).Length > 1024;
            bOpen.Enabled = ok;
            if (ok) lStatus.Text = "Saved: " + current + "  (" + (new FileInfo(current).Length / 1048576.0).ToString("0.0") + " MB)";
            else
            {
                string last = log.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).LastOrDefault() ?? ("code " + code);
                lStatus.Text = "The recording failed: " + last + (cRate.SelectedIndex > 0 ? "  (try \"Device default\" as sample rate)" : "");
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (proc != null)
            {
                if (MessageBox.Show(this, "A recording is running. Stop it and close?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { e.Cancel = true; return; }
                try { proc.StandardInput.Write("q"); proc.StandardInput.Flush(); if (!proc.WaitForExit(8000)) proc.Kill(); } catch { }
            }
            timer.Stop();
            base.OnFormClosing(e);
        }
    }

    /// Peak (bar) and momentary loudness (mark) meter, -60..0 dBFS.
    public class LevelMeter : Control
    {
        double peak = -120, loud = -120, hold = -120; DateTime holdAt;
        public LevelMeter() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Card; }
        public void Set(double peakDb, double loudness)
        {
            peak = peakDb; loud = loudness;
            if (peak >= hold || (DateTime.Now - holdAt).TotalSeconds > 1.5) { hold = peak; holdAt = DateTime.Now; }
            Invalidate();
        }
        float X(double db) { return (float)(Math.Max(0, Math.Min(1, (db + 60) / 60.0)) * Width); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor);
            float x = X(peak);
            using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, Math.Max(1, Width), Height), Theme.Success, Theme.Error, 0f))
            {
                var blend = new System.Drawing.Drawing2D.Blend { Positions = new[] { 0f, 0.75f, 0.9f, 1f }, Factors = new[] { 0f, 0.15f, 0.6f, 1f } };
                b.Blend = blend;
                g.FillRectangle(b, 0, 0, x, Height);
            }
            using (var p = new Pen(Theme.Text, 2)) { float h = X(hold); if (hold > -59) g.DrawLine(p, h, 0, h, Height); }
            using (var p = new Pen(Theme.Cyan, 2)) { float l = X(loud); if (loud > -59) g.DrawLine(p, l, Height / 2f, l, Height); }
            using (var f = new Font("Segoe UI", 7f))
                foreach (var db in new[] { -48, -36, -24, -12, -6, 0 })
                    TextRenderer.DrawText(g, db.ToString(), f, new Point((int)X(db) - (db == 0 ? 14 : 8), 2), Theme.Muted);
        }
    }
}
