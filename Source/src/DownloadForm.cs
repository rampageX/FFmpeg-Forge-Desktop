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
    /// 4.2: download a video from a link (YouTube and the other sites yt-dlp supports), then keep it as it is or
    /// convert it to any resolution and codec. The source is always taken at its best quality.
    public class DownloadForm : Form
    {
        readonly TextBox tUrl, tDir, tLog;
        readonly FlatBtn bPaste, bAnalyse, bBrowse, bGo, bCancel, bShow;
        readonly ComboBox cSource, cRes, cFit, cScaler, cCodec, cQuality, cCont, cAudio;
        readonly NumericUpDown nW, nH;
        readonly CheckBox chkRatio, chkHdr, chkAdd;
        readonly Label lInfo, lStatus, lWarn;
        readonly ProgressBar bar;
        readonly Action install;
        readonly Action<string> addToList;
        OnlineVideo video;
        List<OnlineFormat> sourceList = new List<OnlineFormat>();
        DlRunner runner;
        string lastFile;
        bool sync;

        static readonly string[] ResNames = { "Original (same as the source)", "Custom…", "640 x 360", "854 x 480 (480p)", "1280 x 720 (720p)", "1920 x 1080 (1080p)", "2560 x 1440 (1440p)", "3840 x 2160 (4K UHD)", "4096 x 2160 (DCI 4K)", "5120 x 2880 (5K)", "7680 x 4320 (8K UHD)", "15360 x 8640 (16K)", "1080 x 1920 (vertical 1080p)", "2160 x 3840 (vertical 4K)" };
        static readonly int[,] ResSizes = { { 0, 0 }, { 0, 0 }, { 640, 360 }, { 854, 480 }, { 1280, 720 }, { 1920, 1080 }, { 2560, 1440 }, { 3840, 2160 }, { 4096, 2160 }, { 5120, 2880 }, { 7680, 4320 }, { 15360, 8640 }, { 1080, 1920 }, { 2160, 3840 } };

        public DownloadForm(string url, Action install, Action<string> addToList)
        {
            this.install = install; this.addToList = addToList;
            Text = "Download a video (YouTube and other sites) - " + AppInfo.Name;
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            ClientSize = new Size(Theme.S(820), Theme.S(800)); MinimumSize = new Size(Theme.S(700), Theme.S(640));
            StartPosition = FormStartPosition.CenterParent;
            AppIcon.Apply(this);

            var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, Padding = new Padding(Theme.S(18), Theme.S(14), Theme.S(18), Theme.S(4)) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(130)));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(110)));
            Func<string, Label> L = s => new Label { Text = s, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted, Height = Theme.S(32), AutoEllipsis = true };
            Func<string[], int, ComboBox> C = (items, sel) => { var c = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat }; c.Items.AddRange(items); if (items.Length > 0) c.SelectedIndex = sel; return c; };
            Func<NumericUpDown> N = () => new ForgeNum { Minimum = 16, Maximum = 1048576, Value = 1920, Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, ThousandsSeparator = false };
            Func<string, CheckBox> K = s => new ForgeCheck { Text = s, Dock = DockStyle.Fill, ForeColor = Theme.Text, Height = Theme.S(30), AutoSize = false };
            int r = 0;

            var note = new Label { Dock = DockStyle.Fill, Height = Theme.S(40), ForeColor = Theme.Muted, Text = "Download only videos you own or have the right to download (Creative Commons, your own uploads, permission of the author). The terms of YouTube and of other sites may forbid downloading." };
            t.Controls.Add(note, 0, r); t.SetColumnSpan(note, 4); r++;

            tUrl = new TextBox { Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Text = url ?? "" };
            bPaste = new FlatBtn("Paste") { Dock = DockStyle.Fill, Height = Theme.S(30) };
            bAnalyse = new FlatBtn("Analyse") { Primary = true, Dock = DockStyle.Fill, Height = Theme.S(30) };
            t.Controls.Add(L("Link"), 0, r); t.Controls.Add(tUrl, 1, r); t.SetColumnSpan(tUrl, 2); t.Controls.Add(bAnalyse, 3, r); r++;
            lInfo = new Label { Dock = DockStyle.Fill, Height = Theme.S(44), ForeColor = Theme.Text, Text = "Paste a link (Ctrl+V), then click Analyse.", AutoEllipsis = true };
            t.Controls.Add(bPaste, 3, r); t.Controls.Add(lInfo, 1, r); t.SetColumnSpan(lInfo, 2); r++;

            cSource = C(new[] { "Best quality available (highest resolution, frame rate and HDR)" }, 0); cSource.DropDownWidth = Theme.S(560);
            t.Controls.Add(L("Source quality"), 0, r); t.Controls.Add(cSource, 1, r); t.SetColumnSpan(cSource, 3); r++;

            cRes = C(ResNames, 0);
            nW = N(); nH = N(); nH.Value = 1080;
            t.Controls.Add(L("Resolution"), 0, r); t.Controls.Add(cRes, 1, r); t.SetColumnSpan(cRes, 3); r++;
            var wh = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Height = Theme.S(32), Margin = new Padding(0) };
            wh.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(56))); wh.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            wh.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(56))); wh.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            wh.Controls.Add(L("Width"), 0, 0); wh.Controls.Add(nW, 1, 0); wh.Controls.Add(L("Height"), 2, 0); wh.Controls.Add(nH, 3, 0);
            chkRatio = K("Keep ratio"); chkRatio.Checked = true;
            t.Controls.Add(L("Custom size"), 0, r); t.Controls.Add(wh, 1, r); t.SetColumnSpan(wh, 2); t.Controls.Add(chkRatio, 3, r); r++;

            cFit = C(new[] { "Exact size, black bars if the shape differs (no distortion)", "Exact size, fill and crop the edges (no distortion)", "Exact size, stretch the picture" }, 0);
            cScaler = C(new[] { "Lanczos (sharpest)", "Spline", "Bicubic", "Nearest (pixel art)" }, 0);
            t.Controls.Add(L("Shape / scaler"), 0, r); t.Controls.Add(cFit, 1, r); t.Controls.Add(cScaler, 2, r); t.SetColumnSpan(cScaler, 2); r++;

            cCodec = C(DlCodec.All.Select(c => c.Label + (c.Available ? "" : "   (not in this FFmpeg)")).ToArray(), 0); cCodec.DropDownWidth = Theme.S(560);
            t.Controls.Add(L("Video codec"), 0, r); t.Controls.Add(cCodec, 1, r); t.SetColumnSpan(cCodec, 3); r++;
            cQuality = C(new[] { "Lossless (mathematically identical, very large files)", "Visually lossless", "High", "Standard (smaller files)", "Forge HQ \u2014 CRF 0, upscaling + sharpening (recommended)", "Forge 4KHQ \u2014 fine 4K sharpness, CRF 0", "Forge XQ Super \u2014 Forge HQ + FSR 1 + 4KHQ, CRF 0 (best quality)" }, 4);
            t.Controls.Add(L("Quality"), 0, r); t.Controls.Add(cQuality, 1, r); t.SetColumnSpan(cQuality, 3); r++;
            chkHdr = K("Keep HDR (10-bit codecs) - else convert HDR to SDR"); chkHdr.Checked = true;
            t.Controls.Add(L("HDR"), 0, r); t.Controls.Add(chkHdr, 1, r); t.SetColumnSpan(chkHdr, 3); r++;
            cCont = C(new[] { "Automatic", "MKV", "MP4", "MOV", "WebM" }, 0);
            cAudio = C(new[] { "Audio: original (exact copy)", "Audio: AAC 320 kb/s", "Audio: Opus 256 kb/s", "Audio: FLAC (lossless)", "Audio: PCM 24-bit (lossless)", "No audio" }, 0);
            t.Controls.Add(L("Container / audio"), 0, r); t.Controls.Add(cCont, 1, r); t.Controls.Add(cAudio, 2, r); t.SetColumnSpan(cAudio, 2); r++;
            tDir = new TextBox { Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "FFmpeg Forge downloads") };
            bBrowse = new FlatBtn("Browse…") { Dock = DockStyle.Fill, Height = Theme.S(30) };
            t.Controls.Add(L("Folder"), 0, r); t.Controls.Add(tDir, 1, r); t.SetColumnSpan(tDir, 2); t.Controls.Add(bBrowse, 3, r); r++;
            chkAdd = K("Add the file to the conversion list when done (AI upscale, restoration…)"); chkAdd.Visible = addToList != null;
            t.Controls.Add(chkAdd, 1, r); t.SetColumnSpan(chkAdd, 3); r++;
            lWarn = new Label { Dock = DockStyle.Fill, Height = Theme.S(46), ForeColor = Theme.Accent1, AutoEllipsis = true };
            t.Controls.Add(lWarn, 0, r); t.SetColumnSpan(lWarn, 4); r++;

            var mid = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(18), 0, Theme.S(18), Theme.S(8)) };
            bar = new DarkProgressBar { Dock = DockStyle.Top, Height = Theme.S(14), Maximum = 1000 };
            lStatus = new Label { Dock = DockStyle.Top, Height = Theme.S(26), ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft };
            tLog = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Card, ForeColor = Theme.Muted, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 8.5f) };
            mid.Controls.Add(tLog); mid.Controls.Add(lStatus); mid.Controls.Add(bar);

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(60), FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Side, Padding = new Padding(Theme.S(12), Theme.S(12), Theme.S(12), 0) };
            bGo = new FlatBtn("Download") { Primary = true, Width = Theme.S(150), Height = Theme.S(36), Margin = new Padding(Theme.S(8), 0, 0, 0) };
            bCancel = new FlatBtn("Cancel") { Width = Theme.S(110), Height = Theme.S(36), Enabled = false, Margin = new Padding(Theme.S(8), 0, 0, 0) };
            bShow = new FlatBtn("Show the file") { Icon = "folder", Width = Theme.S(150), Height = Theme.S(36), Enabled = false };
            bottom.Controls.Add(bGo); bottom.Controls.Add(bCancel); bottom.Controls.Add(bShow);
            Controls.Add(mid); Controls.Add(bottom); Controls.Add(t);

            bPaste.Click += (s, e) => { try { if (Clipboard.ContainsText()) { tUrl.Text = Clipboard.GetText().Trim(); Analyse(); } } catch { } };
            bAnalyse.Click += (s, e) => Analyse();
            tUrl.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Analyse(); } };
            bBrowse.Click += (s, e) => { using (var d = new FolderBrowserDialog { SelectedPath = tDir.Text }) if (d.ShowDialog(this) == DialogResult.OK) tDir.Text = d.SelectedPath; };
            bGo.Click += (s, e) => Go();
            bCancel.Click += (s, e) => { if (installing) { setupCancel = true; lStatus.Text = "Cancelling…"; } if (runner != null) { runner.Cancel(); lStatus.Text = "Cancelling…"; } };
            bShow.Click += (s, e) => { if (lastFile != null && File.Exists(lastFile)) try { Process.Start("explorer.exe", "/select,\"" + lastFile + "\""); } catch { } };
            cRes.SelectedIndexChanged += (s, e) =>
            {
                if (sync) return;
                int i = cRes.SelectedIndex;
                if (i >= 2) { sync = true; nW.Value = ResSizes[i, 0]; nH.Value = ResSizes[i, 1]; sync = false; }
                if (i >= 1 && cCodec.SelectedIndex == 0) cCodec.SelectedIndex = FirstAvailable("h265_10", "h264", "ffv1");
                UpdateUi();
            };
            nW.ValueChanged += (s, e) => SizeEdited(true);
            nH.ValueChanged += (s, e) => SizeEdited(false);
            foreach (var c in new Control[] { cFit, cScaler, cCodec, cQuality, cCont, cAudio, chkHdr, cSource })
            {
                if (c is ComboBox) ((ComboBox)c).SelectedIndexChanged += (s, e) => UpdateUi();
                else ((CheckBox)c).CheckedChanged += (s, e) => UpdateUi();
            }
            Shown += (s, e) =>
            {
                UpdateUi();
                if (!YtDlp.Ready) Missing();
                else if (YtDlp.LooksLikeUrl(tUrl.Text)) Analyse();
                else try { if (Clipboard.ContainsText() && YtDlp.LooksLikeUrl(Clipboard.GetText().Trim())) tUrl.Text = Clipboard.GetText().Trim(); } catch { }
            };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        protected override void OnFormClosing(FormClosingEventArgs e) { setupCancel = true; if (runner != null) runner.Cancel(); base.OnFormClosing(e); }

        int FirstAvailable(params string[] keys)
        {
            foreach (var k in keys) { int i = Array.FindIndex(DlCodec.All, c => c.Key == k); if (i >= 0 && DlCodec.All[i].Available) return i; }
            return 0;
        }

        bool installing;

        /// 4.2.1: yt-dlp and Deno are installed here, inside the window (progress and errors shown below), not by a console script.
        void Missing()
        {
            if (installing) return;
            lInfo.Text = "yt-dlp is not installed yet (it downloads the videos).";
            if (MessageBox.Show(this, "Install yt-dlp and Deno now?\n\nyt-dlp downloads the videos; Deno is the JavaScript runtime yt-dlp needs for YouTube. Both come from their official GitHub releases (about 130 MB) and are checked with their SHA-256.\n\nFolder: " + YtDlp.Dir,
                AppInfo.Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
            installing = true; setupCancel = false;
            bGo.Enabled = false; bAnalyse.Enabled = false; bCancel.Enabled = true; bar.Value = 0;
            lStatus.Text = "Installing yt-dlp and Deno…";
            new Thread(() =>
            {
                string err = YtDlpSetup.Install(Log,
                    (stage, p) => { try { BeginInvoke((Action)(() => { bar.Value = Math.Max(0, Math.Min(1000, (int)(p * 1000))); lStatus.Text = stage + (p > 0 ? "  " + (p * 100).ToString("0", CultureInfo.InvariantCulture) + " %" : ""); })); } catch { } },
                    () => setupCancel || IsDisposed);
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        installing = false; bCancel.Enabled = false; bAnalyse.Enabled = true;
                        if (err == null && YtDlp.Ready)
                        {
                            bar.Value = 1000; lStatus.Text = "yt-dlp and Deno are installed.";
                            lInfo.Text = "Ready. Click Analyse.";
                            if (install != null) install();          // lets the main window refresh its AI Models list
                            if (YtDlp.LooksLikeUrl(tUrl.Text)) Analyse();
                        }
                        else { lStatus.Text = "Installation failed: " + err; Log("ERROR installation: " + err); lInfo.Text = "yt-dlp is not installed: " + err; }
                        UpdateUi();
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        }
        volatile bool setupCancel;

        void SizeEdited(bool width)
        {
            if (sync) return;
            sync = true;
            if (cRes.SelectedIndex != 1) cRes.SelectedIndex = 1;
            var b = video != null ? SelectedSource() : null;
            if (chkRatio.Checked && b != null && b.Width > 0 && b.Height > 0)
            {
                double ar = (double)b.Width / b.Height;
                if (width) nH.Value = Math.Max(16, Math.Min(nH.Maximum, (decimal)Math.Round((double)nW.Value / ar)));
                else nW.Value = Math.Max(16, Math.Min(nW.Maximum, (decimal)Math.Round((double)nH.Value * ar)));
            }
            sync = false;
            UpdateUi();
        }

        OnlineFormat SelectedSource()
        {
            if (video == null) return null;
            int i = cSource.SelectedIndex - 1;
            return i >= 0 && i < sourceList.Count ? sourceList[i] : video.BestVideo;
        }

        DlJob BuildJob()
        {
            var src = SelectedSource();
            var j = new DlJob
            {
                Url = tUrl.Text.Trim(), OutDir = tDir.Text.Trim(),
                Title = video != null ? video.Title : null, Id = video != null ? video.Id : null, Duration = video != null ? video.Duration : 0,
                Original = cRes.SelectedIndex == 0, Width = (int)nW.Value, Height = (int)nH.Value,
                Fit = cFit.SelectedIndex, Scaler = cScaler.SelectedIndex, Codec = DlCodec.All[Math.Max(0, cCodec.SelectedIndex)],
                Quality = cQuality.SelectedIndex, Container = new[] { "auto", "mkv", "mp4", "mov", "webm" }[cCont.SelectedIndex],
                Audio = cAudio.SelectedIndex, KeepHdr = chkHdr.Checked
            };
            if (cSource.SelectedIndex > 0 && src != null) j.Format = src.Id + "+bestaudio/" + src.Id + "/best";
            return j;
        }

        void UpdateUi()
        {
            bool custom = cRes.SelectedIndex != 0;
            nW.Enabled = nH.Enabled = chkRatio.Enabled = cFit.Enabled = cScaler.Enabled = custom;
            var codec = DlCodec.All[Math.Max(0, cCodec.SelectedIndex)];
            cQuality.Enabled = chkHdr.Enabled = codec.Key != "copy" && codec.Key != "ffv1" && !codec.Key.StartsWith("prores") && codec.Key != "dnxhr";
            var j = BuildJob();
            string err = j.Check();
            var src = SelectedSource();
            string info = null;
            if (err == null)
            {
                if (codec.Key == "copy") info = "Exact copy of the video and audio streams sent by the site: no re-encoding, no loss at all.";
                else if (j.Quality >= 4 && cQuality.Enabled)
                    info = j.Quality == 6
                        ? "Forge XQ Super = Forge HQ + FSR 1 + Forge 4KHQ: fine sharpening before the resize, enlargements with FSR 1 on the graphics card (EASU + RCAS), also on NVIDIA (CUDA, then the processor, when Vulkan does not work), best quality of the codec (CRF 0). Choose 3840 x 2160 for a true UHD file. Very large files." +
                          (codec.Key == "h264" ? " H.264 at CRF 0 is lossless (High 4:4:4 Predictive): some TVs, phones and browsers cannot play it; H.265 or AV1 are safer." : "")
                        : (j.Quality == 5 ? "Forge 4KHQ: fine sharpening before and after the resize, no denoise (choose 3840 x 2160 for a true UHD file). " : "") + "Forge HQ: best quality of the codec (CRF 0)" + (custom ? ", enlargements on the graphics card (NVIDIA: CUDA; AMD / Intel: FSR 1) + sharpening" : ", contrast adaptive sharpening") + ". Very large files." +
                           (codec.Key == "h264" ? " H.264 at CRF 0 is lossless (High 4:4:4 Predictive): some TVs, phones and browsers cannot play it; H.265 or AV1 are safer." : "");
                else if (j.Quality == 0 || codec.Key == "ffv1") info = "Lossless encoding: the picture is kept bit for bit" + (custom ? " after the resize." : ".") + " Files are very large.";
                else if (codec.Key.StartsWith("prores") || codec.Key == "dnxhr") info = "Editing codec (intra-frame, very high bit rate): no visible loss, large files.";
                else info = "Re-encoding at a visually lossless quality; for a bit-exact result choose \"Lossless\" or FFV1.";
                if (custom && src != null && src.Height > 0 && (j.Width > src.Width || j.Height > src.Height))
                    info += " Upscaling cannot add detail that is not in the source (use the AI upscalers of the conversion list for that).";
                if (custom)
                {
                    info += " Output: exactly " + j.Width + " x " + j.Height + " (checked after the encoding).";
                    if (j.OddExact) info += " Odd size: stored in 4:4:4 (some players and TVs do not read 4:4:4).";
                    if (src != null && src.Width > 0 && Math.Abs((double)j.Width / j.Height - (double)src.Width / src.Height) > 0.01)
                        info += j.Fit == 0 ? " The source shape differs: black bars fill the rest." : j.Fit == 1 ? " The source shape differs: the edges are cropped." : " The source shape differs: the picture is stretched.";
                }
                if (custom && (long)j.Width * j.Height > 8192L * 8192) info += " Very large size: the encoding will be slow and needs a lot of memory.";
            }
            lWarn.ForeColor = err != null ? Theme.Error : Theme.Muted;
            lWarn.Text = err ?? info;
            bGo.Enabled = err == null && runner == null && !installing;
        }

        void Log(string s) { if (IsDisposed) return; if (InvokeRequired) { try { BeginInvoke((Action)(() => Log(s))); } catch { } return; } tLog.AppendText(s + Environment.NewLine); }

        void Analyse()
        {
            if (installing) return;
            if (!YtDlp.Ready) { Missing(); return; }
            string url = tUrl.Text.Trim();
            if (!YtDlp.LooksLikeUrl(url)) { lInfo.Text = "This is not a web link (it must start with https://)."; return; }
            if (runner != null) return;
            lInfo.Text = "Reading the video information…"; bAnalyse.Enabled = false;
            var rn = new DlRunner { Log = Log, Progress = (a, b) => { } };
            new Thread(() =>
            {
                string error; var v = rn.Analyse(url, out error);
                try { BeginInvoke((Action)(() => Analysed(v, error))); } catch { }
            }) { IsBackground = true }.Start();
        }

        static string Dur(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss"); }

        void Analysed(OnlineVideo v, string error)
        {
            bAnalyse.Enabled = true;
            if (v == null) { lInfo.Text = "Could not read the video: " + error; Log(error.StartsWith("ERROR") ? error : "ERROR " + error); return; }
            if (v.Live) { lInfo.Text = "This is a live stream: it cannot be downloaded here (play it in Forge Player)."; return; }
            video = v;
            var best = v.BestVideo;
            lInfo.Text = v.Title + (v.Uploader != null ? "  -  " + v.Uploader : "") + "\n" + (v.Duration > 0 ? Dur(v.Duration) + "  -  " : "") +
                         (best != null ? "best: " + best.Width + " x " + best.Height + " " + best.Fps.ToString("0.##", CultureInfo.InvariantCulture) + " fps " + best.CodecFamily + (best.Hdr ? " " + best.Range : "") : v.Formats.Any(f => f.HasAudio) ? "audio only" : "single file (its details are read after the download)");
            sourceList = v.Formats.Where(f => f.HasVideo && f.Height > 0)
                .GroupBy(f => f.Height + "|" + Math.Round(f.Fps) + "|" + f.CodecFamily + "|" + f.Range)
                .Select(g => g.OrderByDescending(f => f.Tbr).First())
                .OrderByDescending(f => f.Height).ThenByDescending(f => f.Fps).ThenByDescending(f => f.Hdr).ToList();
            cSource.Items.Clear();
            cSource.Items.Add("Best quality available (highest resolution, frame rate and HDR)");
            foreach (var f in sourceList)
                cSource.Items.Add(f.Width + " x " + f.Height + "  " + f.Fps.ToString("0.##", CultureInfo.InvariantCulture) + " fps  " + f.CodecFamily + (f.Hdr ? "  " + f.Range : "") +
                                  (f.Tbr > 0 ? "  " + Math.Round(f.Tbr) + " kb/s" : "") + (f.Size > 0 ? "  ~" + (f.Size / 1048576) + " MB" : "") + "  [" + f.Id + "]");
            cSource.SelectedIndex = 0;
            Log("Analysed: " + v.Title + " (" + v.Formats.Count + " formats, " + (v.Extractor ?? "site") + ")");
            if (chkRatio.Checked && cRes.SelectedIndex == 1) SizeEdited(true);
            UpdateUi();
        }

        void Go()
        {
            if (installing) return;
            if (!YtDlp.Ready) { Missing(); return; }
            var j = BuildJob();
            if (!YtDlp.LooksLikeUrl(j.Url)) { lWarn.Text = "Paste a link first."; return; }
            string err = j.Check(); if (err != null) { lWarn.Text = err; return; }
            runner = new DlRunner
            {
                Log = Log,
                Progress = (stage, p) => { try { BeginInvoke((Action)(() => { bar.Value = Math.Max(0, Math.Min(1000, (int)(p * 1000))); lStatus.Text = stage + "  " + (p * 100).ToString("0.0", CultureInfo.InvariantCulture) + " %"; })); } catch { } }
            };
            bGo.Enabled = false; bCancel.Enabled = true; bShow.Enabled = false; bAnalyse.Enabled = false; bar.Value = 0;
            lStatus.Text = "Starting…";
            bool add = chkAdd.Checked;
            var rn = runner;
            new Thread(() =>
            {
                string error; string file = rn.Run(j, out error);
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        runner = null; bCancel.Enabled = false; bAnalyse.Enabled = true;
                        if (file != null)
                        {
                            lastFile = file; bShow.Enabled = true; bar.Value = 1000;
                            long len = 0; try { len = new FileInfo(file).Length; } catch { }
                            lStatus.Text = "Done: " + Path.GetFileName(file) + "  (" + (len / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB)";
                            Log("Saved: " + file);
                            if (add && addToList != null) addToList(file);
                        }
                        else { lStatus.Text = error; Log(error.StartsWith("ERROR") ? error : "ERROR " + error); }
                        UpdateUi();
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        }
    }
}
