using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.1 — Subtitles: burned into the picture during a conversion (libass "subtitles" filter: SRT, ASS / SSA, WebVTT,
    /// mov_text tracks or an external file), and the Subtitle tools window (convert SRT / ASS / WebVTT, extract a track
    /// from a video, DVB teletext pages included, add a subtitle file to a video without re-encoding).
    public static class Subtitles
    {
        /// Path written for FFmpeg's filter parser: C:\a\b.srt → C\:/a/b.srt, quotes escaped.
        public static string FilterPath(string p)
        {
            return p.Replace("\\", "/").Replace(":", "\\:").Replace("'", "\\'");
        }

        public static string BurnFilter(ConvSettings s, Job job)
        {
            if (s.BurnSubs < 0) return null;
            if (s.BurnSubs == 999)
            {
                if (string.IsNullOrEmpty(s.BurnSubsFile) || !File.Exists(s.BurnSubsFile)) return null;
                return "subtitles=filename='" + FilterPath(s.BurnSubsFile) + "'";
            }
            if (job == null || (job.Probed && job.SubtitleStreams <= s.BurnSubs)) return null;
            return "subtitles=filename='" + FilterPath(job.Path) + "'" + (s.BurnSubs > 0 ? ":si=" + s.BurnSubs : "");
        }

        public class Track { public int Index; public string Codec, Lang, Title; public override string ToString() { return "#" + (Index + 1) + "  " + Codec + (string.IsNullOrEmpty(Lang) ? "" : "  ·  " + Lang) + (string.IsNullOrEmpty(Title) ? "" : "  ·  " + Title); } }

        /// Subtitle streams of a file (ffprobe).
        public static List<Track> Tracks(string path)
        {
            var l = new List<Track>();
            try
            {
                var psi = new ProcessStartInfo(Runner.FFprobe, "-v error -select_streams s -show_entries stream=codec_name:stream_tags=language,title -of csv=p=0 \"" + path + "\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
                using (var p = Process.Start(psi))
                {
                    int i = 0;
                    foreach (var line in p.StandardOutput.ReadToEnd().Split('\n'))
                    {
                        var t = line.Trim();
                        if (t.Length == 0) continue;
                        var f = t.Split(',');
                        l.Add(new Track { Index = i++, Codec = f[0], Lang = f.Length > 1 ? f[1] : "", Title = f.Length > 2 ? string.Join(",", f.Skip(2).ToArray()) : "" });
                    }
                    p.WaitForExit(15000);
                }
            }
            catch { }
            return l;
        }

        public static bool IsBitmap(string codec) { return codec == "hdmv_pgs_subtitle" || codec == "dvd_subtitle" || codec == "dvb_subtitle" || codec == "xsub"; }
    }

    public class SubtitleToolsForm : Form
    {
        readonly TextBox tbConvIn, tbExVideo, tbAddVideo, tbAddSub, tbLang, tbPage;
        readonly ComboBox cbConvFmt, cbExTrack, cbExFmt;
        readonly Label status;
        static readonly string[] Fmts = { "srt", "ass", "vtt" };
        static readonly string[] FmtNames = { "SRT (SubRip)", "ASS (Advanced SubStation)", "WebVTT" };

        static string Q(string x) { return "\"" + x.Replace("\"", "\\\"") + "\""; }

        public SubtitleToolsForm(string video)
        {
            Text = AppInfo.Name + " — Subtitle tools";
            Font = new Font("Segoe UI", 9f);
            BackColor = Theme.Bg; ForeColor = Theme.Text;
            StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            AppIcon.Apply(this);
            int x = Theme.S(18), y = Theme.S(14), w = Theme.S(640), lx = x + Theme.S(110), tw = w - Theme.S(170);
            Func<string, Label> H = t => { var l = new Label { Text = t, Location = new Point(x, y), AutoSize = true, Font = new Font("Segoe UI Semibold", 10.5f), ForeColor = Theme.Gold }; Controls.Add(l); y += Theme.S(28); return l; };
            Action<string> L = t => Controls.Add(new Label { Text = t, Location = new Point(x, y + Theme.S(4)), Size = new Size(Theme.S(106), Theme.S(22)), ForeColor = Theme.Muted });
            Func<TextBox> T = () => { var t = new TextBox { Location = new Point(lx, y), Width = tw, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle }; Controls.Add(t); return t; };
            Func<TextBox, string, FlatBtn> Browse = (t, filter) =>
            {
                var b = new FlatBtn("…") { Location = new Point(lx + tw + Theme.S(8), y - Theme.S(2)), Size = new Size(Theme.S(42), Theme.S(28)) };
                b.Click += (s, e) => { using (var d = new OpenFileDialog { Filter = filter }) if (d.ShowDialog(this) == DialogResult.OK) t.Text = d.FileName; };
                Controls.Add(b); return b;
            };
            Func<string[], ComboBox> C = items => { var c = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(lx, y), Width = Theme.S(300) }; c.Items.AddRange(items); if (items.Length > 0) c.SelectedIndex = 0; Controls.Add(c); return c; };
            const string subFilter = "Subtitles (*.srt;*.ass;*.ssa;*.vtt;*.sub;*.lrc)|*.srt;*.ass;*.ssa;*.vtt;*.sub;*.lrc|All files|*.*";

            H("CONVERT A SUBTITLE FILE");
            L("File"); tbConvIn = T(); Browse(tbConvIn, subFilter); y += Theme.S(34);
            L("To"); cbConvFmt = C(FmtNames);
            var bConv = new FlatBtn("Convert") { Primary = true, Location = new Point(lx + Theme.S(312), y - Theme.S(2)), Size = new Size(Theme.S(120), Theme.S(30)) };
            bConv.Click += (s, e) => Convert();
            Controls.Add(bConv); y += Theme.S(50);

            H("EXTRACT A SUBTITLE TRACK FROM A VIDEO  (text tracks, DVB teletext)");
            L("Video"); tbExVideo = T(); var bv = Browse(tbExVideo, "Videos|*.*"); y += Theme.S(34);
            tbExVideo.Leave += (s, e) => LoadTracks();
            bv.Click += (s, e) => LoadTracks();
            L("Track"); cbExTrack = C(new string[0]); cbExTrack.Width = tw; y += Theme.S(34);
            L("To"); cbExFmt = C(FmtNames);
            Controls.Add(new Label { Text = "Teletext page", Location = new Point(lx + Theme.S(312), y + Theme.S(4)), AutoSize = true, ForeColor = Theme.Muted });
            tbPage = new TextBox { Location = new Point(lx + Theme.S(400), y), Width = Theme.S(60), Text = "888", BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            Controls.Add(tbPage); y += Theme.S(34);
            var bEx = new FlatBtn("Extract") { Primary = true, Location = new Point(lx, y), Size = new Size(Theme.S(120), Theme.S(30)) };
            bEx.Click += (s, e) => Extract();
            Controls.Add(bEx); y += Theme.S(50);

            H("ADD A SUBTITLE FILE TO A VIDEO  (no re-encoding)");
            L("Video"); tbAddVideo = T(); Browse(tbAddVideo, "Videos|*.*"); y += Theme.S(34);
            L("Subtitles"); tbAddSub = T(); Browse(tbAddSub, subFilter); y += Theme.S(34);
            L("Language"); tbLang = new TextBox { Location = new Point(lx, y), Width = Theme.S(80), Text = "fre", BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            Controls.Add(tbLang);
            Controls.Add(new Label { Text = "ISO 639-2 code (fre, eng, ger, spa…)", Location = new Point(lx + Theme.S(90), y + Theme.S(4)), AutoSize = true, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8f) });
            y += Theme.S(34);
            var bAdd = new FlatBtn("Add to the video") { Primary = true, Location = new Point(lx, y), Size = new Size(Theme.S(160), Theme.S(30)) };
            bAdd.Click += (s, e) => AddToVideo();
            Controls.Add(bAdd); y += Theme.S(46);
            status = new Label { Location = new Point(x, y), Size = new Size(w - Theme.S(20), Theme.S(40)), ForeColor = Theme.Muted, Text = "Burning subtitles into the picture during a conversion: VIDEO SETTINGS > Burn subtitles." };
            Controls.Add(status); y += Theme.S(44);
            ClientSize = new Size(w + Theme.S(20), y);
            if (!string.IsNullOrEmpty(video)) { tbExVideo.Text = video; tbAddVideo.Text = video; LoadTracks(); }
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        void LoadTracks()
        {
            cbExTrack.Items.Clear();
            if (!File.Exists(tbExVideo.Text)) return;
            foreach (var t in Subtitles.Tracks(tbExVideo.Text)) cbExTrack.Items.Add(t);
            if (cbExTrack.Items.Count > 0) cbExTrack.SelectedIndex = 0;
            else status.Text = "This video has no subtitle track.";
        }

        static string Free(string p)
        {
            string dir = Path.GetDirectoryName(p), n = Path.GetFileNameWithoutExtension(p), e = Path.GetExtension(p);
            for (int k = 2; File.Exists(p); k++) p = Path.Combine(dir, n + " (" + k + ")" + e);
            return p;
        }

        void Run(string args, string output)
        {
            status.ForeColor = Theme.Muted; status.Text = "Working…";
            new Thread(() =>
            {
                string err;
                int code = Runner.Run(Runner.FFmpeg, args, 0, p => { }, l => { }, () => false, out err);
                BeginInvoke((Action)(() =>
                {
                    bool ok = code == 0 && File.Exists(output) && new FileInfo(output).Length > 0;
                    status.ForeColor = ok ? Theme.Success : Theme.Error;
                    status.Text = ok ? "Done: " + output : "Failed: " + (err ?? "").Trim().Split('\n').LastOrDefault();
                    if (!ok) try { if (File.Exists(output) && new FileInfo(output).Length == 0) File.Delete(output); } catch { }
                }));
            }) { IsBackground = true }.Start();
        }

        void Convert()
        {
            if (!File.Exists(tbConvIn.Text)) { status.ForeColor = Theme.Error; status.Text = "Choose a subtitle file."; return; }
            string ext = Fmts[cbConvFmt.SelectedIndex];
            string outp = Free(Path.Combine(Path.GetDirectoryName(tbConvIn.Text), Path.GetFileNameWithoutExtension(tbConvIn.Text) + "." + ext));
            Run("-hide_banner -nostdin -y -loglevel error -i " + Q(tbConvIn.Text) + " -c:s " + (ext == "srt" ? "srt" : ext == "ass" ? "ass" : "webvtt") + " " + Q(outp), outp);
        }

        void Extract()
        {
            var t = cbExTrack.SelectedItem as Subtitles.Track;
            if (t == null) { status.ForeColor = Theme.Error; status.Text = "Choose a video with a subtitle track."; return; }
            if (Subtitles.IsBitmap(t.Codec)) { status.ForeColor = Theme.Error; status.Text = "Track #" + (t.Index + 1) + " is a picture-based subtitle (" + t.Codec + "): it cannot be turned into text without OCR. It can still be burned into the picture (VIDEO SETTINGS)."; return; }
            string ext = Fmts[cbExFmt.SelectedIndex];
            string outp = Free(Path.Combine(Path.GetDirectoryName(tbExVideo.Text), Path.GetFileNameWithoutExtension(tbExVideo.Text) + (string.IsNullOrEmpty(t.Lang) ? "" : "." + t.Lang) + "." + ext));
            string pre = "";
            if (t.Codec == "dvb_teletext")
            {
                int page; if (!int.TryParse(tbPage.Text, out page)) page = 888;
                pre = "-txt_format text -txt_page " + page + " ";
            }
            Run("-hide_banner -nostdin -y -loglevel error " + pre + "-i " + Q(tbExVideo.Text) + " -map 0:s:" + t.Index + " -c:s " + (ext == "srt" ? "srt" : ext == "ass" ? "ass" : "webvtt") + " " + Q(outp), outp);
        }

        void AddToVideo()
        {
            if (!File.Exists(tbAddVideo.Text) || !File.Exists(tbAddSub.Text)) { status.ForeColor = Theme.Error; status.Text = "Choose the video and the subtitle file."; return; }
            string ext = Path.GetExtension(tbAddVideo.Text).ToLowerInvariant();
            bool mp4 = ext == ".mp4" || ext == ".m4v" || ext == ".mov";
            if (!mp4 && ext != ".mkv" && ext != ".webm") { status.ForeColor = Theme.Error; status.Text = "Subtitle tracks can be added to MP4, MOV, MKV and WEBM videos."; return; }
            string lang = new string((tbLang.Text ?? "").Trim().ToLowerInvariant().Where(char.IsLetter).Take(3).ToArray());
            string outp = Free(Path.Combine(Path.GetDirectoryName(tbAddVideo.Text), Path.GetFileNameWithoutExtension(tbAddVideo.Text) + " (subtitled)" + ext));
            string sc = mp4 ? "mov_text" : ext == ".webm" ? "webvtt" : "copy";
            int n = Subtitles.Tracks(tbAddVideo.Text).Count;
            Run("-hide_banner -nostdin -y -loglevel error -i " + Q(tbAddVideo.Text) + " -i " + Q(tbAddSub.Text) + " -map 0 -map 1:0 -c copy -c:s " + sc +
                (lang.Length == 3 ? " -metadata:s:s:" + n + " language=" + lang : "") + " " + Q(outp), outp);
        }
    }
}
