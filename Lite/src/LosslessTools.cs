using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.0 — Lossless cut / merge / crop: the video and audio streams are copied as they are (no re-encoding, no quality
    /// loss, a few seconds even for long files).
    ///   Cut:   -ss / -to on the input + stream copy. The cut starts on the key frame at or before the chosen start
    ///          (stream copy can only start a video on a key frame); the exact key frame times are shown.
    ///   Merge: FFmpeg concat demuxer + stream copy; the files must have the same codecs, size and frame rate.
    ///   Crop:  H.264 / H.265 only: the cropping is written into the bitstream headers (h264_metadata / hevc_metadata
    ///          bitstream filters); players crop on display, the pictures are not touched.
    public class LosslessForm : Form
    {
        readonly TextBox tbIn, tbStart, tbEnd, tbL, tbT, tbR, tbB;
        readonly ListBox lbMerge;
        readonly Label lblInfo, lblKeys, status;
        readonly GradientBar bar;
        readonly FlatBtn bCut, bMerge, bCrop;
        Job job;
        volatile bool busy;

        static string Q(string x) { return "\"" + x.Replace("\"", "\\\"") + "\""; }

        public LosslessForm(IEnumerable<string> files)
        {
            Text = "FFmpeg Forge Lite" + " — Lossless cut / merge / crop";
            Font = new Font("Segoe UI", 9f);
            BackColor = Theme.Bg; ForeColor = Theme.Text;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            ClientSize = new Size(Theme.S(720), Theme.S(640));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            int x = Theme.S(18), y = Theme.S(14), w = Theme.S(684);
            Func<string, Label> H = t => { var l = new Label { Text = t, Location = new Point(x, y), AutoSize = true, Font = new Font("Segoe UI Semibold", 10.5f), ForeColor = Theme.Gold }; Controls.Add(l); y += Theme.S(28); return l; };
            Func<string, int, int, int, Label> L = (t, lx, ly, lw) => { var l = new Label { Text = t, Location = new Point(lx, ly + Theme.S(4)), Size = new Size(lw, Theme.S(22)), ForeColor = Theme.Muted }; Controls.Add(l); return l; };
            Func<int, int, int, string, TextBox> T = (tx, ty, tw, v) => { var t = new TextBox { Location = new Point(tx, ty), Width = tw, Text = v, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle }; Controls.Add(t); return t; };

            H("CUT AND CROP  (one file)");
            L("File", x, y, Theme.S(90));
            tbIn = T(x + Theme.S(96), y, w - Theme.S(150), "");
            var bIn = new FlatBtn("…") { Location = new Point(x + w - Theme.S(46), y - Theme.S(2)), Size = new Size(Theme.S(46), Theme.S(28)) };
            bIn.Click += (s, e) => { using (var d = new OpenFileDialog()) if (d.ShowDialog(this) == DialogResult.OK) { tbIn.Text = d.FileName; LoadInput(); } };
            Controls.Add(bIn); y += Theme.S(34);
            lblInfo = new Label { Location = new Point(x + Theme.S(96), y), Size = new Size(w - Theme.S(96), Theme.S(20)), ForeColor = Theme.Muted }; Controls.Add(lblInfo); y += Theme.S(28);
            L("Start", x, y, Theme.S(90)); tbStart = T(x + Theme.S(96), y, Theme.S(120), "00:00:00.000");
            L("End", x + Theme.S(240), y, Theme.S(40)); tbEnd = T(x + Theme.S(286), y, Theme.S(120), "");
            var hint = new Label { Text = "hh:mm:ss.mmm or seconds · empty end = until the end", Location = new Point(x + Theme.S(420), y + Theme.S(4)), AutoSize = true, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8f) };
            Controls.Add(hint); y += Theme.S(32);
            lblKeys = new Label { Location = new Point(x + Theme.S(96), y), Size = new Size(w - Theme.S(96), Theme.S(36)), ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f) }; Controls.Add(lblKeys); y += Theme.S(40);
            tbStart.Leave += (s, e) => ShowKeys(); tbEnd.Leave += (s, e) => ShowKeys();
            bCut = new FlatBtn("Cut without re-encoding") { Primary = true, Location = new Point(x + Theme.S(96), y), Size = new Size(Theme.S(230), Theme.S(34)) };
            bCut.Click += (s, e) => Cut();
            Controls.Add(bCut); y += Theme.S(48);
            L("Crop (px)", x, y, Theme.S(90));
            L("left", x + Theme.S(96), y, Theme.S(30)); tbL = T(x + Theme.S(128), y, Theme.S(56), "0");
            L("top", x + Theme.S(196), y, Theme.S(30)); tbT = T(x + Theme.S(228), y, Theme.S(56), "0");
            L("right", x + Theme.S(296), y, Theme.S(36)); tbR = T(x + Theme.S(334), y, Theme.S(56), "0");
            L("bottom", x + Theme.S(402), y, Theme.S(46)); tbB = T(x + Theme.S(450), y, Theme.S(56), "0");
            y += Theme.S(34);
            bCrop = new FlatBtn("Crop without re-encoding (H.264 / H.265)") { Location = new Point(x + Theme.S(96), y), Size = new Size(Theme.S(320), Theme.S(34)) };
            bCrop.Click += (s, e) => Crop();
            Controls.Add(bCrop); y += Theme.S(54);

            H("MERGE  (files with the same codecs, size and frame rate, in this order)");
            lbMerge = new ListBox { Location = new Point(x, y), Size = new Size(w - Theme.S(120), Theme.S(120)), BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, HorizontalScrollbar = true };
            Controls.Add(lbMerge);
            int bx = x + w - Theme.S(110);
            var bAdd = new FlatBtn("Add…") { Location = new Point(bx, y), Size = new Size(Theme.S(110), Theme.S(28)) };
            var bUp = new FlatBtn("▲") { Location = new Point(bx, y + Theme.S(32)), Size = new Size(Theme.S(53), Theme.S(28)) };
            var bDn = new FlatBtn("▼") { Location = new Point(bx + Theme.S(57), y + Theme.S(32)), Size = new Size(Theme.S(53), Theme.S(28)) };
            var bRem = new FlatBtn("Remove") { Location = new Point(bx, y + Theme.S(64)), Size = new Size(Theme.S(110), Theme.S(28)) };
            bAdd.Click += (s, e) => { using (var d = new OpenFileDialog { Multiselect = true }) if (d.ShowDialog(this) == DialogResult.OK) foreach (var f in d.FileNames) lbMerge.Items.Add(f); };
            bUp.Click += (s, e) => MoveMerge(-1); bDn.Click += (s, e) => MoveMerge(1);
            bRem.Click += (s, e) => { if (lbMerge.SelectedIndex >= 0) lbMerge.Items.RemoveAt(lbMerge.SelectedIndex); };
            Controls.Add(bAdd); Controls.Add(bUp); Controls.Add(bDn); Controls.Add(bRem);
            y += Theme.S(128);
            bMerge = new FlatBtn("Merge without re-encoding") { Primary = true, Location = new Point(x, y), Size = new Size(Theme.S(230), Theme.S(34)) };
            bMerge.Click += (s, e) => Merge();
            Controls.Add(bMerge); y += Theme.S(48);

            bar = new GradientBar { Location = new Point(x, y), Size = new Size(w, Theme.S(6)) }; Controls.Add(bar); y += Theme.S(12);
            status = new Label { Location = new Point(x, y), Size = new Size(w, Theme.S(40)), ForeColor = Theme.Muted, Text = "The streams are copied as they are: no re-encoding, no quality loss." };
            Controls.Add(status); y += Theme.S(44);
            ClientSize = new Size(ClientSize.Width, y);

            var list = files.ToList();
            if (list.Count > 0) { tbIn.Text = list[0]; LoadInput(); }
            foreach (var f in list) lbMerge.Items.Add(f);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this); }

        protected override void OnFormClosing(FormClosingEventArgs e) { if (busy) { e.Cancel = true; return; } base.OnFormClosing(e); }

        void MoveMerge(int d)
        {
            int i = lbMerge.SelectedIndex, j = i + d;
            if (i < 0 || j < 0 || j >= lbMerge.Items.Count) return;
            var o = lbMerge.Items[i]; lbMerge.Items.RemoveAt(i); lbMerge.Items.Insert(j, o); lbMerge.SelectedIndex = j;
        }

        void LoadInput()
        {
            job = null;
            if (!File.Exists(tbIn.Text)) { lblInfo.Text = ""; return; }
            job = new Job { Path = tbIn.Text };
            Runner.Probe(job);
            lblInfo.Text = job.Info + (job.Duration > 0 ? "  ·  " + TimeSpan.FromSeconds(job.Duration).ToString(@"hh\:mm\:ss\.fff") : "");
            ShowKeys();
        }

        static bool ParseTime(string t, out double sec)
        {
            sec = 0; t = (t ?? "").Trim().Replace(',', '.');
            if (t.Length == 0) return false;
            double v;
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) { sec = v; return v >= 0; }
            var p = t.Split(':');
            double acc = 0;
            foreach (var x in p) { if (!double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return false; acc = acc * 60 + v; }
            sec = acc; return true;
        }

        /// Key frames around the start (stream copy starts on the key frame at or before it).
        void ShowKeys()
        {
            double st;
            if (job == null || !job.HasVideo || !ParseTime(tbStart.Text, out st)) { lblKeys.Text = ""; return; }
            try
            {
                string args = "-v error -select_streams v:0 -skip_frame nokey -show_entries frame=pts_time -of csv=p=0 -read_intervals " +
                              Formats.Inv(Math.Max(0, st - 30)) + "%" + Formats.Inv(st + 30) + " " + Q(job.Path);
                var psi = new ProcessStartInfo(Runner.FFprobe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                var keys = new List<double>();
                using (var p = Process.Start(psi))
                {
                    foreach (var l in p.StandardOutput.ReadToEnd().Split('\n'))
                    { double k; if (double.TryParse(l.Trim().TrimEnd(','), NumberStyles.Float, CultureInfo.InvariantCulture, out k)) keys.Add(k); }
                    p.WaitForExit(15000);
                }
                var before = keys.Where(k => k <= st + 0.0005).DefaultIfEmpty(-1).Max();
                var after = keys.Where(k => k > st + 0.0005).DefaultIfEmpty(-1).Min();
                lblKeys.Text = before >= 0
                    ? "The cut will start on the key frame at " + TimeSpan.FromSeconds(before).ToString(@"hh\:mm\:ss\.fff") + (Math.Abs(before - st) > 0.001 ? " (" + (st - before).ToString("0.000", CultureInfo.InvariantCulture) + " s before your start)" : " (exactly)") +
                      (after >= 0 ? ".  Next key frame: " + TimeSpan.FromSeconds(after).ToString(@"hh\:mm\:ss\.fff") + "." : ".")
                    : "";
            }
            catch { lblKeys.Text = ""; }
        }

        string OutName(string src, string tag, string ext = null)
        {
            string dir = Path.GetDirectoryName(src), name = Path.GetFileNameWithoutExtension(src) + " (" + tag + ")", e = ext ?? Path.GetExtension(src);
            string p = Path.Combine(dir, name + e);
            for (int k = 2; File.Exists(p); k++) p = Path.Combine(dir, name + " " + k + e);
            return p;
        }

        void Run(string args, double expected, string output, string what, string cleanup = null)
        {
            if (busy) return;
            busy = true; bCut.Enabled = bMerge.Enabled = bCrop.Enabled = false; bar.Value = 0;
            status.ForeColor = Theme.Muted; status.Text = what + "…";
            new Thread(() =>
            {
                string err;
                int code = -1; err = null;
                try { code = Runner.Run(Runner.FFmpeg, args, expected, p => BeginInvoke((Action)(() => bar.Value = p)), l => { }, () => false, out err); }
                catch (Exception ex) { err = ex.Message; }
                finally { if (cleanup != null) try { File.Delete(cleanup); } catch { } }
                BeginInvoke((Action)(() =>
                {
                    busy = false; bCut.Enabled = bMerge.Enabled = bCrop.Enabled = true;
                    bool ok = code == 0 && File.Exists(output) && new FileInfo(output).Length > 0;
                    bar.Value = ok ? 1 : 0;
                    status.ForeColor = ok ? Theme.Success : Theme.Error;
                    status.Text = ok ? "Done: " + output : what + " failed: " + (err ?? "").Trim().Split('\n').LastOrDefault();

                }));
            }) { IsBackground = true }.Start();
        }

        void Cut()
        {
            if (job == null || job.Path != tbIn.Text) { LoadInput(); if (job == null) { status.Text = "Choose a file."; return; } }
            if (busy) return;
            double st, en = 0;
            if (!ParseTime(tbStart.Text, out st))
            {
                if (tbStart.Text.Trim().Length > 0) { status.ForeColor = Theme.Error; status.Text = "Invalid start time: use hh:mm:ss.mmm or seconds (e.g. 00:01:30.500 or 90.5)."; return; }
                st = 0;
            }
            bool hasEnd = ParseTime(tbEnd.Text, out en);
            if (!hasEnd && tbEnd.Text.Trim().Length > 0) { status.ForeColor = Theme.Error; status.Text = "Invalid end time: use hh:mm:ss.mmm or seconds."; return; }
            if (hasEnd && en <= st) { status.ForeColor = Theme.Error; status.Text = "The end must be after the start."; return; }
            string outp = OutName(job.Path, "cut");
            string args = "-hide_banner -nostdin -n -loglevel warning -progress pipe:1 -nostats " + (st > 0 ? "-ss " + Formats.Inv6(st) + " " : "") + (hasEnd ? "-to " + Formats.Inv6(en) + " " : "") +
                          "-i " + Q(job.Path) + " -map 0 -c copy -avoid_negative_ts make_zero -map_metadata 0 -map_chapters 0 " + Q(outp);
            Run(args, (hasEnd ? en : job.Duration) - st, outp, "Cut");
        }

        void Crop()
        {
            if (job == null || job.Path != tbIn.Text) { LoadInput(); if (job == null) { status.Text = "Choose a file."; return; } }
            if (busy) return;
            string vc = (job.VideoCodec ?? "").ToLowerInvariant();
            string bsf = vc == "h264" ? "h264_metadata" : vc == "hevc" ? "hevc_metadata" : null;
            if (bsf == null) { status.ForeColor = Theme.Error; status.Text = "Lossless crop works on H.264 and H.265 videos only (this one is " + (job.VideoCodec ?? "unknown") + "). Use a normal conversion with a crop filter instead."; return; }
            int l, t, r, b;
            int.TryParse(tbL.Text, out l); int.TryParse(tbT.Text, out t); int.TryParse(tbR.Text, out r); int.TryParse(tbB.Text, out b);
            if (l < 0 || t < 0 || r < 0 || b < 0 || l + r >= job.Width || t + b >= job.Height || l + r + t + b == 0) { status.ForeColor = Theme.Error; status.Text = "Enter the pixels to remove on each side (the picture is " + job.Width + " × " + job.Height + ")."; return; }
            string outp = OutName(job.Path, "cropped");
            string args = "-hide_banner -nostdin -n -loglevel warning -progress pipe:1 -nostats -i " + Q(job.Path) + " -map 0 -c copy -bsf:v " + bsf +
                          "=crop_left=" + l + ":crop_right=" + r + ":crop_top=" + t + ":crop_bottom=" + b + " -map_metadata 0 " + Q(outp);
            Run(args, job.Duration, outp, "Crop");
        }

        void Merge()
        {
            var files = lbMerge.Items.Cast<string>().ToList();
            if (busy) return;
            if (files.Count < 2) { status.ForeColor = Theme.Error; status.Text = "Add at least two files to merge."; return; }
            // same codecs, size and frame rate, or the merged file would not play correctly
            var jobs = files.Select(f => { var j = new Job { Path = f }; Runner.Probe(j); return j; }).ToList();
            var a = jobs[0];
            foreach (var j in jobs.Skip(1))
                if (j.VideoCodec != a.VideoCodec || j.Width != a.Width || j.Height != a.Height || j.AudioCodec != a.AudioCodec ||
                    (a.FpsNum > 0 && j.FpsNum > 0 && j.FpsNum * a.FpsDen != a.FpsNum * j.FpsDen))
                {
                    status.ForeColor = Theme.Error;
                    status.Text = Path.GetFileName(j.Path) + " differs from " + Path.GetFileName(a.Path) + " (" + j.Info + " vs " + a.Info + "). Lossless merge needs identical codecs, size and frame rate.";
                    return;
                }
            string list = Path.Combine(Path.GetTempPath(), "FFmpegForge-concat-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt");
            File.WriteAllText(list, string.Join("\n", files.Select(f => "file '" + f.Replace("\\", "/").Replace("'", "'\\''") + "'").ToArray()) + "\n", new UTF8Encoding(false));
            string outp = OutName(files[0], "merged");
            string args = "-hide_banner -nostdin -n -loglevel warning -progress pipe:1 -nostats -f concat -safe 0 -i " + Q(list) + " -map 0 -c copy " + Q(outp);
            Run(args, jobs.Sum(j => j.Duration), outp, "Merge", list);
        }
    }
}
