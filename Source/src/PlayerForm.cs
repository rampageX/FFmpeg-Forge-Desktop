using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.2: player settings (DataDir\player.ini).
    public class PlayerSettings
    {
        public int Quality = 1;          // 0 fast, 1 balanced (default), 2 high quality (profile=high-quality)
        public int Hwdec = 0;            // 0 auto (graphics card, safe), 1 auto-copy, 2 d3d11va / vaapi / videotoolbox, 3 nvdec, 4 off (processor)
        public int Renderer = 0;         // 0 gpu-next (libplacebo), 1 gpu
        public int OutDepth = 0;         // 0 auto, 1 8-bit, 2 10-bit, 3 16-bit float (Direct3D 11 swap chain)
        public int Hdr = 0;              // 0 tone-map to the display, 1 HDR passthrough (HDR display, Windows HDR on)
        public int Background = 0;       // transparency: 0 checkerboard, 1 black, 2 none (opaque)
        public string Adapter = "";      // Direct3D 11 adapter (name), "" = Windows' choice
        public string AudioDevice = "auto";
        public bool Exclusive;           // WASAPI exclusive: bit-perfect, the system mixer is bypassed
        public bool Passthrough;         // AC-3 / E-AC-3 / DTS / TrueHD bitstream to a receiver
        public double Volume = 100;
        public string Fx = "";           // AudioFx.Serialize()
        public bool Panel = true;
        public int PanelTab = 0;

        static string FilePath { get { return Path.Combine(AppPaths.DataDir, "player.ini"); } }

        public static PlayerSettings Load()
        {
            var s = new PlayerSettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int eq = line.IndexOf('='); if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    int i; double d;
                    bool isInt = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out i);
                    switch (k)
                    {
                        case "quality": if (isInt) s.Quality = Math.Max(0, Math.Min(2, i)); break;
                        case "hwdec": if (isInt) s.Hwdec = Math.Max(0, Math.Min(4, i)); break;
                        case "renderer": if (isInt) s.Renderer = Math.Max(0, Math.Min(1, i)); break;
                        case "outdepth": if (isInt) s.OutDepth = Math.Max(0, Math.Min(3, i)); break;
                        case "hdr": if (isInt) s.Hdr = Math.Max(0, Math.Min(1, i)); break;
                        case "background": if (isInt) s.Background = Math.Max(0, Math.Min(2, i)); break;
                        case "adapter": s.Adapter = v; break;
                        case "audiodevice": s.AudioDevice = v.Length > 0 ? v : "auto"; break;
                        case "exclusive": s.Exclusive = v == "1"; break;
                        case "passthrough": s.Passthrough = v == "1"; break;
                        case "volume": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) s.Volume = Math.Max(0, Math.Min(150, d)); break;
                        case "panel": s.Panel = v != "0"; break;
                        case "paneltab": if (isInt) s.PanelTab = Math.Max(0, Math.Min(3, i)); break;
                        case "fx": s.Fx = v; break;
                    }
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                var sb = new StringBuilder();
                sb.AppendLine("quality=" + Quality); sb.AppendLine("hwdec=" + Hwdec); sb.AppendLine("renderer=" + Renderer);
                sb.AppendLine("outdepth=" + OutDepth); sb.AppendLine("hdr=" + Hdr); sb.AppendLine("background=" + Background);
                sb.AppendLine("adapter=" + Adapter); sb.AppendLine("audiodevice=" + AudioDevice);
                sb.AppendLine("exclusive=" + (Exclusive ? 1 : 0)); sb.AppendLine("passthrough=" + (Passthrough ? 1 : 0));
                sb.AppendLine("volume=" + Volume.ToString("0.#", CultureInfo.InvariantCulture));
                sb.AppendLine("panel=" + (Panel ? 1 : 0)); sb.AppendLine("paneltab=" + PanelTab);
                sb.AppendLine("fx=" + Fx);
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        public static readonly string[] QualityLabels = { "Fast (low power, laptops)", "Balanced (recommended)", "High quality (best scaling, more GPU)" };
        public static readonly string[] HwdecLabels = { "Graphics card, automatic (recommended)", "Graphics card, copy back (most compatible)", "Direct3D 11 / VA-API / VideoToolbox", "NVIDIA NVDEC", "Off: processor only (software decoding)" };
        public static readonly string[] RendererLabels = { "gpu-next (libplacebo shaders, recommended)", "gpu (classic shaders)" };
        public static readonly string[] DepthLabels = { "Automatic (the display's depth)", "8 bits per channel (RGBA8)", "10 bits per channel (RGB10_A2)", "16-bit float (RGBA16F)" };
        public static readonly string[] HdrLabels = { "Tone-map HDR to this display", "HDR passthrough (HDR display, Windows HDR on)" };
        public static readonly string[] BackgroundLabels = { "Checkerboard (shows the alpha channel)", "Black", "None (alpha ignored)" };

        public string HwdecValue
        {
            get
            {
                switch (Hwdec)
                {
                    case 1: return "auto-copy-safe";
                    case 2: return AppPaths.IsWindows ? "d3d11va" : AppPaths.IsMac ? "videotoolbox" : "vaapi";
                    case 3: return "nvdec";
                    case 4: return "no";
                    default: return "auto-safe";
                }
            }
        }
    }

    /// 4.2: Forge Player - plays video and audio at their original quality with mpv's GPU renderer (shaders on Direct3D 11,
    /// hardware decoding, every pixel format: YUV / YUVA / RGB / RGBA, 8 to 32 bits, alpha shown over a checkerboard) and
    /// WASAPI audio (shared, or exclusive = bit-perfect). Queue, track choice, speed, screenshots, information panel.
    public class PlayerForm : Form
    {
        readonly PlayerSettings cfg = PlayerSettings.Load();
        Mpv mpv;
        readonly Panel video, side, bar;
        readonly SeekBar seek;
        readonly Label lblTime, lblTitle;
        readonly FlatBtn bPlay, bStop, bPrev, bNext, bOpen, bMute, bTracks, bSpeed, bShot, bFull, bPanel;
        readonly VolumeBar vol;
        readonly DarkList queueList;
        readonly TextBox infoBox;
        readonly Panel queuePage, infoPage, settingsPage;
        readonly FlatBtn tabQueue, tabInfo, tabSettings;
        readonly Timer timer;
        readonly List<MediaItem> queue = new List<MediaItem>();
        readonly AudioFx fx;
        Panel audioPage;
        FlatBtn tabAudio;
        EqControl eq;
        Timer fxTimer;
        string appliedChain = "";
        int current = -1;
        bool fullscreen;
        FormWindowState oldState; FormBorderStyle oldBorder; Rectangle oldBounds;
        string lastError;
        DateTime lastInfo = DateTime.MinValue;

        public PlayerForm(IEnumerable<string> files = null)
        {
            fx = AudioFx.Parse(cfg.Fx);
            Text = "Forge Player - " + AppInfo.Name;
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            ClientSize = new Size(Theme.S(1280), Theme.S(760));
            MinimumSize = new Size(Theme.S(720), Theme.S(420));
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true; AllowDrop = true;
            AppIcon.Apply(this);

            // ---------------- video area
            video = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black };
            video.Paint += (s, e) =>
            {
                if (mpv != null && current >= 0) return;
                string msg = !Mpv.Available ? "The player engine (libmpv) is not available:\n" + Mpv.LoadError
                           : lastError ?? "Drop video or audio files here, or click Open.\nOriginal quality, decoded and drawn by the graphics card.";
                TextRenderer.DrawText(e.Graphics, msg, Font, video.ClientRectangle, Mpv.Available && lastError == null ? Theme.Muted : Theme.Accent1,
                                      TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            };
            video.DoubleClick += (s, e) => ToggleFullscreen();
            video.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left && mpv != null && current >= 0) TogglePause(); };

            // ---------------- bottom bar
            bar = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(84), BackColor = Theme.Side, Padding = new Padding(Theme.S(12), Theme.S(6), Theme.S(12), Theme.S(8)) };
            seek = new SeekBar { Dock = DockStyle.Top, Height = Theme.S(22) };
            seek.Seek += f => { if (mpv != null) mpv.Command("seek", (f * 100).ToString("0.###", CultureInfo.InvariantCulture), "absolute-percent+exact"); };
            var row = new Panel { Dock = DockStyle.Fill };
            Func<string, string, int, FlatBtn> B = (icon, text, w) => new FlatBtn(text) { Icon = icon, Width = Theme.S(w), Height = Theme.S(36), Margin = new Padding(0, 0, Theme.S(6), 0) };
            bOpen = B("folder", "Open", 92); bPrev = B(null, "⏮", 40); bPlay = B("play", "", 48); bPlay.Primary = true; bStop = B(null, "■", 40); bNext = B(null, "⏭", 40);
            bMute = B("speaker", "", 40); bTracks = B("stack", "Tracks", 96); bSpeed = B("clock", "1.00×", 82); bShot = B("image", "", 40); bFull = B(null, "⛶", 40); bPanel = B("sliders", "", 40);
            vol = new VolumeBar { Width = Theme.S(132), Height = Theme.S(36), Value = cfg.Volume };
            lblTime = new Label { AutoSize = false, Width = Theme.S(170), Height = Theme.S(36), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted, Text = "0:00 / 0:00", Font = new Font("Segoe UI", 9.5f) };
            lblTitle = new Label { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Muted, AutoEllipsis = true };
            var left = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, Padding = new Padding(0, Theme.S(4), 0, 0) };
            left.Controls.AddRange(new Control[] { bOpen, bPrev, bPlay, bStop, bNext, lblTime });
            var right = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, Theme.S(4), 0, 0) };
            right.Controls.AddRange(new Control[] { bTracks, bSpeed, bMute, vol, bShot, bFull, bPanel });
            row.Controls.Add(lblTitle); row.Controls.Add(right); row.Controls.Add(left);
            bar.Controls.Add(row); bar.Controls.Add(seek);
            var tips = new ToolTip();
            tips.SetToolTip(bPrev, "Previous file (Page Up)"); tips.SetToolTip(bPlay, "Play / pause (Space)"); tips.SetToolTip(bStop, "Stop");
            tips.SetToolTip(bNext, "Next file (Page Down)"); tips.SetToolTip(bMute, "Mute (M)"); tips.SetToolTip(bShot, "Screenshot at the original resolution (S): PNG next to the file");
            tips.SetToolTip(bFull, "Full screen (F, double-click, Esc to leave)"); tips.SetToolTip(bPanel, "Queue / audio effects / information / settings panel (P)");
            tips.SetToolTip(bSpeed, "Playback speed (pitch kept): [ and ] keys"); tips.SetToolTip(bTracks, "Audio track and subtitles");

            // ---------------- side panel: queue, audio effects, information, settings
            side = new Panel { Dock = DockStyle.Right, Width = Theme.S(390), BackColor = Theme.Panel, Visible = cfg.Panel, Padding = new Padding(Theme.S(12)) };
            var tabs = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(44), WrapContents = false };
            tabQueue = new FlatBtn("Queue") { Width = Theme.S(84), Height = Theme.S(34), Margin = new Padding(0, 0, Theme.S(5), 0) };
            tabAudio = new FlatBtn("Audio") { Width = Theme.S(84), Height = Theme.S(34), Margin = new Padding(0, 0, Theme.S(5), 0) };
            tabInfo = new FlatBtn("Info") { Width = Theme.S(84), Height = Theme.S(34), Margin = new Padding(0, 0, Theme.S(5), 0) };
            tabSettings = new FlatBtn("Settings") { Width = Theme.S(88), Height = Theme.S(34) };
            tabs.Controls.AddRange(new Control[] { tabQueue, tabAudio, tabInfo, tabSettings });
            queuePage = new Panel { Dock = DockStyle.Fill };
            queueList = new DarkList { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.None, MultiSelect = true };
            queueList.Columns.Add("File", Theme.S(340));
            queueList.DrawColumnHeader += (s, e) => { };
            queueList.DrawItem += (s, e) => { };
            queueList.DrawSubItem += (s, e) =>
            {
                bool sel = e.Item.Selected;
                using (var b = new SolidBrush(sel ? Theme.Selection : queueList.BackColor)) e.Graphics.FillRectangle(b, e.Bounds);
                var r = new Rectangle(e.Bounds.X + Theme.S(6), e.Bounds.Y, e.Bounds.Width - Theme.S(10), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.Item.Text, queueList.Font, r, e.Item.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
            queueList.Resize += (s, e) => { if (queueList.Columns.Count > 0) queueList.Columns[0].Width = Math.Max(50, queueList.ClientSize.Width - 4); };
            queueList.DoubleClick += (s, e) => { if (queueList.SelectedIndices.Count > 0) PlayIndex(queueList.SelectedIndices[0]); };
            queueList.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) { RemoveSelected(); e.Handled = true; } };
            var qButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(46), WrapContents = false, Padding = new Padding(0, Theme.S(8), 0, 0) };
            var bAdd = new FlatBtn("Add \u25B4") { Icon = "plus", Width = Theme.S(96), Height = Theme.S(34), Margin = new Padding(0, 0, Theme.S(6), 0) };
            addBtn = bAdd;
            var bRem = new FlatBtn("Remove") { Width = Theme.S(96), Height = Theme.S(34), Margin = new Padding(0, 0, Theme.S(6), 0) };
            var bClear = new FlatBtn("Clear") { Width = Theme.S(90), Height = Theme.S(34) };
            bAdd.Click += (s, e) => AddMenu(); bRem.Click += (s, e) => RemoveSelected(); bClear.Click += (s, e) => { StopPlayback(); queue.Clear(); current = -1; RefreshQueue(); };
            qButtons.Controls.AddRange(new Control[] { bAdd, bRem, bClear });
            queuePage.Controls.Add(queueList); queuePage.Controls.Add(qButtons);
            infoPage = new Panel { Dock = DockStyle.Fill, Visible = false };
            infoBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f), WordWrap = true };
            infoPage.Controls.Add(infoBox);
            settingsPage = BuildSettings();
            settingsPage.Visible = false;
            audioPage = BuildAudio();
            audioPage.Visible = false;
            side.Controls.Add(queuePage); side.Controls.Add(audioPage); side.Controls.Add(infoPage); side.Controls.Add(settingsPage); side.Controls.Add(tabs);
            tabQueue.Click += (s, e) => ShowTab(0); tabAudio.Click += (s, e) => ShowTab(1); tabInfo.Click += (s, e) => ShowTab(2); tabSettings.Click += (s, e) => ShowTab(3);
            fxTimer = new Timer { Interval = 140 };
            fxTimer.Tick += (s, e) => { fxTimer.Stop(); ApplyFx(); };

            Controls.Add(video); Controls.Add(side); Controls.Add(bar);
            video.BringToFront();

            bOpen.Click += (s, e) => OpenFiles(true);
            bPlay.Click += (s, e) => TogglePause();
            bStop.Click += (s, e) => StopPlayback();
            bPrev.Click += (s, e) => PlayIndex(current - 1);
            bNext.Click += (s, e) => PlayIndex(current + 1);
            bMute.Click += (s, e) => { if (mpv != null) mpv.Command("cycle", "mute"); };
            bShot.Click += (s, e) => Screenshot();
            bFull.Click += (s, e) => ToggleFullscreen();
            bPanel.Click += (s, e) => { side.Visible = !side.Visible; cfg.Panel = side.Visible; };
            bSpeed.Click += (s, e) => SpeedMenu();
            bTracks.Click += (s, e) => TracksMenu();
            vol.Changed += v => { cfg.Volume = v; if (mpv != null) mpv.Set("volume", v); };

            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) => { var f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null) AddFiles(f, true); };

            timer = new Timer { Interval = 200 };
            timer.Tick += (s, e) => Tick();
            ShowTab(cfg.PanelTab);
            Shown += (s, e) =>
            {
                StartEngine(0);
                if (files != null) AddFiles(files, true);
                timer.Start();
            };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        // ---------------------------------------------------------------- engine
        void StartEngine(double resumeAt, string resumeFile = null)
        {
            if (!Mpv.Available) { video.Invalidate(); return; }
            try
            {
                mpv = new Mpv();
                mpv.SetOption("wid", video.Handle.ToInt64().ToString(CultureInfo.InvariantCulture));
                mpv.SetOption("vo", Environment.GetEnvironmentVariable("FORGE_PLAYER_VO") ?? (cfg.Renderer == 0 ? "gpu-next" : "gpu"));   // variable: tests only
                if (AppPaths.IsWindows)
                {
                    mpv.SetOption("gpu-api", "d3d11");
                    if (!string.IsNullOrEmpty(cfg.Adapter)) mpv.SetOption("d3d11-adapter", cfg.Adapter);
                    mpv.SetOption("d3d11-output-format", new[] { "auto", "rgba8", "rgb10_a2", "rgba16f" }[cfg.OutDepth]);
                    mpv.SetOption("ao", "wasapi");
                }
                mpv.SetOption("hwdec", cfg.HwdecValue);
                if (cfg.Quality == 2) mpv.SetOption("profile", "high-quality");
                else if (cfg.Quality == 0) mpv.SetOption("profile", "fast");
                mpv.SetOption("dither-depth", "auto");
                if (cfg.Hdr == 1) mpv.SetOption("target-colorspace-hint", "yes");
                mpv.SetOption("background", new[] { "tiles", "color", "none" }[cfg.Background]);
                mpv.SetOption("background-color", "#000000");
                mpv.SetOption("keep-open", "yes");
                mpv.SetOption("idle", "yes");
                mpv.SetOption("osc", "no");
                mpv.SetOption("input-default-bindings", "no");
                mpv.SetOption("input-vo-keyboard", "no");
                mpv.SetOption("input-cursor", "no");
                mpv.SetOption("cursor-autohide", "no");
                mpv.SetOption("osd-level", "1");
                mpv.SetOption("osd-font-size", "34");
                mpv.SetOption("hr-seek", "yes");
                mpv.SetOption("audio-device", string.IsNullOrEmpty(cfg.AudioDevice) ? "auto" : cfg.AudioDevice);
                mpv.SetOption("audio-exclusive", cfg.Exclusive ? "yes" : "no");
                if (cfg.Passthrough) mpv.SetOption("audio-spdif", "ac3,eac3,dts,dts-hd,truehd");
                mpv.SetOption("volume-max", "150");
                mpv.SetOption("volume", cfg.Volume.ToString("0.#", CultureInfo.InvariantCulture));
                mpv.SetOption("screenshot-format", "png");
                mpv.SetOption("screenshot-high-bit-depth", "yes");
                mpv.SetOption("screenshot-tag-colorspace", "yes");
                mpv.SetOption("load-scripts", "no");
                if (YtDlp.Ready)
                {
                    // 4.2: links of YouTube and other sites play through yt-dlp (installed from Tools > Download a video)
                    mpv.SetOption("ytdl", "yes");
                    mpv.SetOption("script-opts", "ytdl_hook-ytdl_path=[" + YtDlp.Exe + "]");
                    mpv.SetOption("ytdl-format", "bv*+ba/b");
                    mpv.SetOption("ytdl-raw-options", "ignore-config=,no-playlist=" + (YtDlp.Deno != null ? ",js-runtimes=[deno:" + YtDlp.Deno + "]" : ""));
                }
                else mpv.SetOption("ytdl", "no");
                mpv.SetOption("config", "no");
                mpv.SetOption("terminal", "no");
                mpv.SetOption("input-terminal", "no");
                mpv.Initialize();
                appliedChain = "";
                ApplyFx();
                mpv.EndFile += (reason, err) => BeginInvokeSafe(() => OnEndFile(reason, err));
                mpv.FileLoaded += p => BeginInvokeSafe(() => { lastError = null; UpdateTitle(); });
                if (resumeFile != null) LoadFile(resumeFile, resumeAt);
            }
            catch (Exception ex)
            {
                if (mpv != null) { mpv.Dispose(); mpv = null; }
                lastError = "The player could not start: " + ex.Message;
                video.Invalidate();
            }
        }

        void BeginInvokeSafe(Action a) { try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); } catch { } }

        /// settings that need a new renderer: the player restarts at the same place
        void RestartEngine()
        {
            string file = current >= 0 && current < queue.Count ? queue[current].Url : null;
            double pos = mpv != null ? mpv.GetDouble("time-pos", 0) : 0;
            bool paused = mpv != null && mpv.GetFlag("pause");
            if (mpv != null) { mpv.Dispose(); mpv = null; }
            StartEngine(double.IsNaN(pos) ? 0 : pos, file);
            if (paused && mpv != null) mpv.Set("pause", true);
            cfg.Save();
        }

        void LoadFile(string path, double start = 0)
        {
            if (mpv == null) return;
            lastError = null;
            if (start > 0) mpv.Command("loadfile", path, "replace", "-1", "start=" + start.ToString("0.###", CultureInfo.InvariantCulture));
            else mpv.Command("loadfile", path, "replace");
            mpv.Set("pause", false);
            video.Invalidate();
        }

        void OnEndFile(int reason, string err)
        {
            if (reason == 4) { lastError = "This file could not be played: " + (err ?? "error") + "\n" + (current >= 0 && current < queue.Count ? queue[current].Url : ""); video.Invalidate(); }
            // keep-open holds the last frame at the end; going to the next file is done in Tick (eof-reached)
        }

        // ---------------------------------------------------------------- queue
        public void AddFiles(IEnumerable<string> files, bool play)
        {
            var items = new List<MediaItem>();
            var lists = new List<string>();
            foreach (var f in files)
            {
                if (string.IsNullOrEmpty(f)) continue;
                if (Directory.Exists(f))
                {
                    try
                    {
                        foreach (var x in Directory.GetFiles(f).OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                            if (Formats.KindFromExt(x) == MediaKind.Video || Formats.KindFromExt(x) == MediaKind.Audio) items.Add(new MediaItem(x));
                    }
                    catch { }
                }
                else if (Playlists.IsPlaylistPath(f)) lists.Add(f);
                else if (File.Exists(f) || Playlists.IsUrl(f)) items.Add(new MediaItem(f));
            }
            AddItems(items, play);
            foreach (var l in lists) AddPlaylist(l, play && items.Count == 0);
        }

        public void AddItems(List<MediaItem> items, bool play)
        {
            if (items == null || items.Count == 0) return;
            int first = queue.Count;
            queue.AddRange(items);
            RefreshQueue();
            if (play) PlayIndex(first);
        }

        /// a playlist file or URL is read in the background; an HLS stream (.m3u8 with #EXT-X tags) is played as it is
        void AddPlaylist(string pathOrUrl, bool play)
        {
            lblTitle.Text = "Reading " + (Playlists.IsUrl(pathOrUrl) ? pathOrUrl : Path.GetFileName(pathOrUrl)) + "…";
            new System.Threading.Thread(() =>
            {
                List<MediaItem> items = null; string err = null;
                try { items = Playlists.Load(pathOrUrl); if (items == null) items = new List<MediaItem> { new MediaItem(pathOrUrl) }; }
                catch (Exception ex) { err = ex.Message; }
                BeginInvokeSafe(() =>
                {
                    if (err != null) { lastError = "The playlist could not be read: " + err; video.Invalidate(); UpdateTitle(); return; }
                    AddItems(items, play);
                    UpdateTitle();
                });
            }) { IsBackground = true }.Start();
        }

        void AddMenu()
        {
            var m = new ContextMenuStrip { BackColor = Theme.Card, ForeColor = Theme.Text, ShowImageMargin = false };
            m.Items.Add("Files…", null, (s, e) => OpenFiles(false));
            m.Items.Add("Folder…", null, (s, e) => { using (var d = new FolderBrowserDialog()) if (d.ShowDialog(this) == DialogResult.OK) AddFiles(new[] { d.SelectedPath }, false); });
            m.Items.Add("Playlist (M3U, M3U8, PLS, ASX, XSPF)…", null, (s, e) =>
            {
                using (var d = new OpenFileDialog { Multiselect = true, Filter = "Playlists|*.m3u;*.m3u8;*.pls;*.asx;*.wax;*.wvx;*.xspf|All files|*.*" })
                    if (d.ShowDialog(this) == DialogResult.OK) AddFiles(d.FileNames, false);
            });
            m.Items.Add("Stream or playlist URL…", null, (s, e) => OpenUrl());
            m.Items.Add("Online TV and radio (IPTV, web radio)…", null, (s, e) => OpenBrowser(0));
            m.Items.Add("YouTube or other video site link…", null, (s, e) => OpenSiteLink());
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Save the queue as M3U…", null, (s, e) =>
            {
                if (queue.Count == 0) return;
                using (var d = new SaveFileDialog { Filter = "M3U playlist (UTF-8)|*.m3u8|M3U playlist|*.m3u", FileName = "Forge Player.m3u8" })
                    if (d.ShowDialog(this) == DialogResult.OK) try { Playlists.SaveM3u(d.FileName, queue); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "Forge Player"); }
            });
            m.Show(addBtn, new Point(0, -m.PreferredSize.Height));
        }
        FlatBtn addBtn;

        void OpenUrl()
        {
            string url = InputBox("Stream or playlist URL", "Address of a stream (HTTP(S), HLS .m3u8, DASH .mpd, RTSP, RTMP, UDP / RTP, SRT) or of a playlist (M3U, PLS, ASX, XSPF):", "https://");
            if (string.IsNullOrEmpty(url) || url == "https://") return;
            if (!Playlists.IsUrl(url)) { MessageBox.Show(this, "Type a full address, for example https://example.com/live.m3u8", "Forge Player"); return; }
            if (Playlists.IsPlaylistPath(url)) AddPlaylist(url, true);      // .m3u8: a list of channels or an HLS stream, found out by reading it
            else AddItems(new List<MediaItem> { new MediaItem(url) }, true);
        }

        void OpenSiteLink()
        {
            if (!YtDlp.Ready) { MessageBox.Show(this, "Playing links of YouTube and other sites needs yt-dlp. Install it from Tools > Download a video (or the AI Model Manager), then open Forge Player again.", "Forge Player"); return; }
            string url = InputBox("Video site link", "Link of the video (YouTube and the other sites yt-dlp supports):", "https://");
            if (string.IsNullOrEmpty(url) || !Playlists.IsUrl(url)) return;
            AddItems(new List<MediaItem> { new MediaItem(url) }, true);
        }

        void OpenBrowser(int mode)
        {
            var f = new StreamBrowserForm((items, play) => AddItems(items, play), mode);
            f.Show(this);
        }

        string InputBox(string title, string prompt, string value)
        {
            using (var f = new Form { Text = title, BackColor = Theme.Bg, ForeColor = Theme.Text, Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(Theme.S(620), Theme.S(150)) })
            {
                var l = new Label { Text = prompt, Left = Theme.S(14), Top = Theme.S(12), Width = Theme.S(592), Height = Theme.S(40), ForeColor = Theme.Muted };
                var t = new TextBox { Text = value, Left = Theme.S(14), Top = Theme.S(56), Width = Theme.S(592), BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
                var ok = new FlatBtn("Play") { Primary = true, Left = Theme.S(486), Top = Theme.S(98), Width = Theme.S(120), Height = Theme.S(34) };
                var cancel = new FlatBtn("Cancel") { Left = Theme.S(356), Top = Theme.S(98), Width = Theme.S(120), Height = Theme.S(34) };
                ok.Click += (s, e) => { f.DialogResult = DialogResult.OK; f.Close(); };
                cancel.Click += (s, e) => { f.DialogResult = DialogResult.Cancel; f.Close(); };
                t.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { f.DialogResult = DialogResult.OK; f.Close(); } };
                f.Controls.AddRange(new Control[] { l, t, ok, cancel });
                f.Shown += (s, e) => { t.Focus(); t.SelectAll(); };
                return f.ShowDialog(this) == DialogResult.OK ? t.Text.Trim() : null;
            }
        }

        void OpenFiles(bool play)
        {
            using (var d = new OpenFileDialog { Multiselect = true, Title = "Open video or audio", Filter = Formats.OpenDialogFilter() })
                if (d.ShowDialog(this) == DialogResult.OK) AddFiles(d.FileNames, play);
        }

        void RemoveSelected()
        {
            var idx = queueList.SelectedIndices.Cast<int>().OrderByDescending(i => i).ToList();
            foreach (var i in idx)
            {
                if (i == current) { StopPlayback(); current = -1; }
                else if (i < current) current--;
                queue.RemoveAt(i);
            }
            RefreshQueue();
        }

        void RefreshQueue()
        {
            queueList.BeginUpdate();
            queueList.Items.Clear();
            for (int i = 0; i < queue.Count; i++)
            {
                var q = queue[i];
                var it = new ListViewItem((i == current ? "\u25B6  " : "     ") + q.Display + (q.IsStream ? "   \u00b7 live" : "")) { ToolTipText = (q.Group != null ? q.Group + "\n" : "") + q.Url, ForeColor = i == current ? Theme.Cyan : Theme.Text };
                queueList.Items.Add(it);
            }
            queueList.EndUpdate();
            queueList.ShowItemToolTips = true;
        }

        void PlayIndex(int i)
        {
            if (i < 0 || i >= queue.Count || mpv == null) return;
            current = i;
            LoadFile(queue[i].Url);
            RefreshQueue();
            UpdateTitle();
        }

        void StopPlayback()
        {
            if (mpv != null) mpv.Command("stop");
            current = -1;
            RefreshQueue();
            UpdateTitle();
            video.Invalidate();
        }

        void UpdateTitle()
        {
            string name = current >= 0 && current < queue.Count ? queue[current].Display : "";
            string t = mpv != null ? mpv.Get("media-title") : null;
            if (!string.IsNullOrEmpty(t) && t != name) name = t;
            lblTitle.Text = name;
            Text = (name.Length > 0 ? name + " - " : "") + "Forge Player";
        }

        // ---------------------------------------------------------------- transport
        void TogglePause()
        {
            if (mpv == null) return;
            if (current < 0 && queue.Count > 0) { PlayIndex(0); return; }
            if (mpv.GetFlag("eof-reached")) { mpv.Command("seek", "0", "absolute"); mpv.Set("pause", false); return; }
            mpv.Command("cycle", "pause");
        }

        void Screenshot()
        {
            if (mpv == null || current < 0) return;
            string src = queue[current].Url;
            if (Playlists.IsUrl(src)) src = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), queue[current].Display + ".stream");
            string dir = File.Exists(src) ? Path.GetDirectoryName(src) : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            double t = mpv.GetDouble("time-pos", 0);
            string name = Path.GetFileNameWithoutExtension(src);
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            string file = Path.Combine(dir, name + " " + TimeSpan.FromSeconds(Math.Max(0, t)).ToString(@"hh\-mm\-ss\.fff") + ".png");
            // "video": the decoded picture at its own resolution, without subtitles or scaling
            if (mpv.Command("screenshot-to-file", file, "video") >= 0) mpv.Command("show-text", "Screenshot: " + Path.GetFileName(file), "2500");
        }

        void SpeedMenu()
        {
            var m = new ContextMenuStrip { BackColor = Theme.Card, ForeColor = Theme.Text, ShowImageMargin = false };
            double cur = mpv != null ? mpv.GetDouble("speed", 1) : 1;
            foreach (var v in new[] { 0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0, 3.0, 4.0 })
            {
                var it = new ToolStripMenuItem(v.ToString("0.00", CultureInfo.InvariantCulture) + "×" + (v == 1 ? "  (normal)" : "")) { Checked = Math.Abs(v - cur) < 0.001, ForeColor = Theme.Text };
                double x = v; it.Click += (s, e) => { if (mpv != null) mpv.Set("speed", x); };
                m.Items.Add(it);
            }
            m.Show(bSpeed, new Point(0, -m.PreferredSize.Height));
        }

        void TracksMenu()
        {
            if (mpv == null) return;
            var m = new ContextMenuStrip { BackColor = Theme.Card, ForeColor = Theme.Text, ShowImageMargin = false };
            int n = (int)mpv.GetDouble("track-list/count", 0);
            string aid = mpv.Get("aid"), sid = mpv.Get("sid");
            m.Items.Add(new ToolStripMenuItem("Audio") { Enabled = false });
            for (int i = 0; i < n; i++)
            {
                string type = mpv.Get("track-list/" + i + "/type");
                if (type != "audio") continue;
                string id = mpv.Get("track-list/" + i + "/id");
                string label = TrackLabel(i);
                var it = new ToolStripMenuItem("   " + label) { Checked = id == aid, ForeColor = Theme.Text };
                string x = id; it.Click += (s, e) => mpv.Set("aid", x);
                m.Items.Add(it);
            }
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(new ToolStripMenuItem("Subtitles") { Enabled = false });
            var off = new ToolStripMenuItem("   Off") { Checked = sid == "no" || string.IsNullOrEmpty(sid), ForeColor = Theme.Text };
            off.Click += (s, e) => mpv.Set("sid", "no");
            m.Items.Add(off);
            for (int i = 0; i < n; i++)
            {
                if (mpv.Get("track-list/" + i + "/type") != "sub") continue;
                string id = mpv.Get("track-list/" + i + "/id");
                var it = new ToolStripMenuItem("   " + TrackLabel(i)) { Checked = id == sid, ForeColor = Theme.Text };
                string x = id; it.Click += (s, e) => mpv.Set("sid", x);
                m.Items.Add(it);
            }
            var load = new ToolStripMenuItem("   Load a subtitle file…") { ForeColor = Theme.Text };
            load.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "Subtitles|*.srt;*.ass;*.ssa;*.vtt;*.sup;*.sub;*.idx|All files|*.*" })
                    if (d.ShowDialog(this) == DialogResult.OK) mpv.Command("sub-add", d.FileName, "select");
            };
            m.Items.Add(load);
            m.Show(bTracks, new Point(0, -m.PreferredSize.Height));
        }

        string TrackLabel(int i)
        {
            string p = "track-list/" + i + "/";
            var parts = new List<string>();
            string id = mpv.Get(p + "id"), lang = mpv.Get(p + "lang"), title = mpv.Get(p + "title"), codec = mpv.Get(p + "codec");
            parts.Add("#" + id);
            if (!string.IsNullOrEmpty(lang)) parts.Add(lang);
            if (!string.IsNullOrEmpty(title)) parts.Add(title);
            if (!string.IsNullOrEmpty(codec)) parts.Add(codec);
            string ch = mpv.Get(p + "demux-channel-count"), sr = mpv.Get(p + "demux-samplerate");
            if (!string.IsNullOrEmpty(ch)) parts.Add(ch + " ch");
            if (!string.IsNullOrEmpty(sr)) parts.Add(sr + " Hz");
            if (mpv.Get(p + "external") == "yes") parts.Add("external");
            return string.Join("  ·  ", parts.ToArray());
        }

        void ToggleFullscreen()
        {
            if (!fullscreen)
            {
                oldState = WindowState; oldBorder = FormBorderStyle; oldBounds = Bounds;
                FormBorderStyle = FormBorderStyle.None; WindowState = FormWindowState.Normal;
                Bounds = Screen.FromControl(this).Bounds;
                side.Visible = false; bar.Visible = false;
                fullscreen = true;
            }
            else
            {
                FormBorderStyle = oldBorder; Bounds = oldBounds; WindowState = oldState;
                side.Visible = cfg.Panel; bar.Visible = true;
                fullscreen = false;
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (ActiveControl is TextBox && !(ActiveControl as TextBox).ReadOnly) return base.ProcessCmdKey(ref msg, key);
            if (ActiveControl is ComboBox) return base.ProcessCmdKey(ref msg, key);
            switch (key)
            {
                case Keys.Space: TogglePause(); return true;
                case Keys.Right: if (mpv != null) mpv.Command("seek", "5", "relative"); return true;
                case Keys.Left: if (mpv != null) mpv.Command("seek", "-5", "relative"); return true;
                case Keys.Up: vol.Value = Math.Min(150, vol.Value + 5); return true;
                case Keys.Down: vol.Value = Math.Max(0, vol.Value - 5); return true;
                case Keys.Control | Keys.Right: if (mpv != null) mpv.Command("seek", "60", "relative"); return true;
                case Keys.Control | Keys.Left: if (mpv != null) mpv.Command("seek", "-60", "relative"); return true;
                case Keys.OemPeriod: if (mpv != null) mpv.Command("frame-step"); return true;
                case Keys.Oemcomma: if (mpv != null) mpv.Command("frame-back-step"); return true;
                case Keys.F: case Keys.Enter: ToggleFullscreen(); return true;
                case Keys.Escape: if (fullscreen) ToggleFullscreen(); return true;
                case Keys.M: if (mpv != null) mpv.Command("cycle", "mute"); return true;
                case Keys.S: Screenshot(); return true;
                case Keys.P: side.Visible = !side.Visible; cfg.Panel = side.Visible; return true;
                case Keys.PageUp: PlayIndex(current - 1); return true;
                case Keys.PageDown: PlayIndex(current + 1); return true;
                case Keys.OemOpenBrackets: if (mpv != null) mpv.Command("multiply", "speed", "0.9091"); return true;
                case Keys.OemCloseBrackets: if (mpv != null) mpv.Command("multiply", "speed", "1.1"); return true;
                case Keys.Back: if (mpv != null) mpv.Set("speed", 1.0); return true;
                case Keys.I: if (mpv != null) mpv.Command("script-binding", "stats/display-stats-toggle"); return true;
                case Keys.O: OpenFiles(true); return true;
            }
            return base.ProcessCmdKey(ref msg, key);
        }

        // ---------------------------------------------------------------- periodic update
        void Tick()
        {
            if (mpv == null) return;
            double pos = mpv.GetDouble("time-pos", 0), dur = mpv.GetDouble("duration", 0);
            if (double.IsNaN(pos)) pos = 0; if (double.IsNaN(dur)) dur = 0;
            bool paused = mpv.GetFlag("pause"), idle = mpv.GetFlag("idle-active");
            if (!seek.Dragging) seek.Value = dur > 0 ? pos / dur : 0;
            seek.Cache = dur > 0 ? Math.Min(1, (pos + mpv.GetDouble("demuxer-cache-duration", 0)) / dur) : 0;
            lblTime.Text = Fmt(pos) + " / " + Fmt(dur);
            bPlay.Icon = !idle && !paused ? "pause" : "play"; bPlay.Invalidate();
            bool mute = mpv.GetFlag("mute");
            bMute.Text = mute ? "×" : ""; bMute.Invalidate();
            double sp = mpv.GetDouble("speed", 1);
            string spText = sp.ToString("0.00", CultureInfo.InvariantCulture) + "×";
            if (bSpeed.Text != spText) { bSpeed.Text = spText; bSpeed.Invalidate(); }
            // end of a file: the next one of the queue
            if (current >= 0 && !idle && current + 1 < queue.Count && mpv.GetFlag("eof-reached")) PlayIndex(current + 1);
            if (infoPage.Visible && side.Visible && (DateTime.Now - lastInfo).TotalMilliseconds > 900) { lastInfo = DateTime.Now; RefreshInfo(); }
        }

        static string Fmt(double s)
        {
            if (s <= 0 || double.IsNaN(s) || double.IsInfinity(s)) return "0:00";
            var t = TimeSpan.FromSeconds(s);
            return t.TotalHours >= 1 ? ((int)t.TotalHours) + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") : t.Minutes + ":" + t.Seconds.ToString("00");
        }

        void RefreshInfo()
        {
            var sb = new StringBuilder();
            Func<string, string> G = n => mpv.Get(n);
            Action<string, string> L = (k, v) => { if (!string.IsNullOrEmpty(v)) sb.AppendLine(k.PadRight(16) + v); };
            sb.AppendLine("PLAYER");
            L("Engine", "libmpv " + (G("mpv-version") ?? "").Replace("mpv ", "") + "  (" + Mpv.ProcessArch + ")");
            L("Renderer", (G("current-vo") ?? "") + "  " + (G("current-gpu-context") ?? ""));
            L("Profile", PlayerSettings.QualityLabels[cfg.Quality]);
            if (current < 0) { infoBox.Text = sb.ToString(); return; }
            sb.AppendLine();
            sb.AppendLine("FILE");
            L("Name", G("filename"));
            L("Container", G("file-format"));
            L("Size", FmtBytes(G("file-size")));
            L("Duration", Fmt(mpv.GetDouble("duration", 0)));
            sb.AppendLine();
            sb.AppendLine("VIDEO");
            L("Codec", G("video-format") + (string.IsNullOrEmpty(G("video-codec")) ? "" : "  (" + G("video-codec") + ")"));
            string hw = G("hwdec-current");
            L("Decoding", string.IsNullOrEmpty(hw) || hw == "no" ? "processor (software)" : "graphics card (" + hw + ")");
            L("Size", G("video-params/w") != null ? G("video-params/w") + " × " + G("video-params/h") + (G("video-params/aspect") != null ? "  (DAR " + Num(G("video-params/aspect")) + ")" : "") : null);
            L("Pixel format", PixelFormat(G("video-params/hw-pixelformat"), G("video-params/pixelformat")));
            L("Depth", Depth(G("video-params/pixelformat")));
            L("Alpha", G("video-params/alpha"));
            L("Colour matrix", G("video-params/colormatrix"));
            L("Range", G("video-params/colorlevels"));
            L("Primaries", G("video-params/primaries"));
            L("Transfer", G("video-params/gamma"));
            string peak = G("video-params/sig-peak");
            if (peak != null && peak != "1.000000") L("HDR peak", Num(peak) + " × 203 nits");
            L("Frame rate", Num(G("container-fps")) + " fps  (display " + Num(G("display-fps")) + " Hz)");
            L("Bitrate", Kbps(G("video-bitrate")));
            L("Dropped", (G("frame-drop-count") ?? "0") + " by output, " + (G("decoder-frame-drop-count") ?? "0") + " by decoder");
            L("Output", PixelFormat(null, G("video-out-params/pixelformat")) + "  " + (G("video-out-params/w") ?? "") + (G("video-out-params/w") != null ? " × " + G("video-out-params/h") : ""));
            sb.AppendLine();
            sb.AppendLine("AUDIO");
            L("Codec", G("audio-codec-name") + (string.IsNullOrEmpty(G("audio-codec")) ? "" : "  (" + G("audio-codec") + ")"));
            if (G("audio-params/samplerate") != null) L("Source", Num(G("audio-params/samplerate")) + " Hz  ·  " + G("audio-params/hr-channels") + "  ·  " + G("audio-params/format"));
            if (G("audio-out-params/samplerate") != null) L("Output", Num(G("audio-out-params/samplerate")) + " Hz  ·  " + G("audio-out-params/hr-channels") + "  ·  " + G("audio-out-params/format"));
            L("Device", (G("current-ao") ?? "") + "  " + DeviceName(G("audio-device")) + (cfg.Exclusive ? "  (exclusive, bit-perfect)" : "  (shared)"));
            L("Bitrate", Kbps(G("audio-bitrate")));
            L("A/V sync", G("avsync") != null ? Num(G("avsync")) + " s" : null);
            int sel = infoBox.SelectionStart;
            string text = sb.ToString();
            if (infoBox.Text != text) { infoBox.Text = text; infoBox.SelectionStart = Math.Min(sel, text.Length); }
        }

        static string Num(string s)
        {
            double d;
            if (s == null || !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return s;
            return d.ToString(Math.Abs(d - Math.Round(d)) < 0.0005 ? "0" : "0.###", CultureInfo.InvariantCulture);
        }
        static string Kbps(string s) { double d; return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? (d / 1000).ToString("0", CultureInfo.InvariantCulture) + " kb/s" : null; }
        static string FmtBytes(string s) { double d; return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? (d >= 1 << 30 ? (d / (1 << 30)).ToString("0.00") + " GB" : (d / (1 << 20)).ToString("0.0") + " MB") : null; }

        static string PixelFormat(string hw, string sw)
        {
            if (string.IsNullOrEmpty(sw)) return hw;
            string family = sw.StartsWith("yuva") ? "YUVA" : sw.StartsWith("yuv") || sw.StartsWith("nv") || sw.StartsWith("p0") || sw.StartsWith("p2") || sw.StartsWith("p4") || sw.StartsWith("y2") ? "YUV"
                          : sw.Contains("a") && (sw.StartsWith("rgba") || sw.StartsWith("bgra") || sw.StartsWith("argb") || sw.StartsWith("abgr") || sw.StartsWith("gbrap")) ? "RGBA"
                          : sw.StartsWith("rgb") || sw.StartsWith("bgr") || sw.StartsWith("gbr") || sw.StartsWith("x2") ? "RGB"
                          : sw.StartsWith("gray") || sw.StartsWith("ya") ? "Gray" : sw.StartsWith("xyz") ? "XYZ" : "";
            return sw + (family.Length > 0 ? "  (" + family + ")" : "") + (string.IsNullOrEmpty(hw) ? "" : "  on " + hw);
        }

        static string Depth(string pf)
        {
            if (string.IsNullOrEmpty(pf)) return null;
            int bits = 8;
            if (pf.Contains("f32") || pf.Contains("32f")) bits = 32;
            else if (pf.Contains("f16") || pf.Contains("16") || pf == "p016") bits = 16;
            else if (pf.Contains("14")) bits = 14;
            else if (pf.Contains("12") || pf == "p012") bits = 12;
            else if (pf.Contains("10") || pf == "p010" || pf.StartsWith("x2")) bits = 10;
            else if (pf.Contains("9")) bits = 9;
            bool alpha = pf.StartsWith("yuva") || pf.StartsWith("rgba") || pf.StartsWith("bgra") || pf.StartsWith("argb") || pf.StartsWith("abgr") || pf.StartsWith("gbrap") || pf.StartsWith("ya");
            int comps = pf.StartsWith("gray") ? 1 : alpha ? 4 : 3;
            if (pf.StartsWith("ya")) comps = 2;
            return bits + " bits per component" + (bits >= 16 && (pf.Contains("f16") || pf.Contains("f32")) ? " (float)" : "") + ", " + (bits * comps) + " bits per pixel" + (alpha ? " with transparency" : "");
        }

        string DeviceName(string name)
        {
            if (string.IsNullOrEmpty(name) || name == "auto") return "default output";
            foreach (var d in mpv.AudioDevices()) if (d.Key == name) return d.Value;
            return name;
        }

        // ---------------------------------------------------------------- audio effects page
        Label fxNote, exportStatus;
        Panel BuildAudio()
        {
            var p = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(0, Theme.S(2), Theme.S(8), Theme.S(8)) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Func<string, Label> H = s => new Label { Text = s, AutoSize = false, Dock = DockStyle.Fill, Height = Theme.S(28), TextAlign = ContentAlignment.BottomLeft, ForeColor = Theme.Cyan, Font = new Font("Segoe UI Semibold", 9.5f) };
            Func<string, bool, CheckBox> K = (s, v) => new ForgeCheck { Text = s, Checked = v, ForeColor = Theme.Text, Dock = DockStyle.Fill, Height = Theme.S(28) };
            Func<string[], int, ComboBox> C = (items, sel) =>
            {
                var c = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat, MaxDropDownItems = 20 };
                c.Items.AddRange(items); c.SelectedIndex = Math.Max(-1, Math.Min(items.Length - 1, sel)); return c;
            };
            Func<string, double, double, double, double, string, string, FxSlider> S = (cap, min, max, step, def, unit, fmt) =>
                new FxSlider { Caption = cap, Min = min, Max = max, Step = step, Default = def, Unit = unit, Format = fmt, Dock = DockStyle.Fill, Height = Theme.S(42), Margin = new Padding(0, Theme.S(2), 0, Theme.S(2)) };

            // equalizer
            t.Controls.Add(H("EQUALIZER"));
            var kEq = K("On", fx.EqOn); t.Controls.Add(kEq);
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, Height = Theme.S(32), ColumnCount = 2, Margin = new Padding(0) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38)); row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
            var cBands = C(AudioFx.BandChoices.Select(b => b + " bands").ToArray(), Array.IndexOf(AudioFx.BandChoices, fx.Bands));
            var cPreset = C(new[] { "Preset…" }.Concat(AudioFx.PresetNames).ToArray(), 0);
            row.Controls.Add(cBands, 0, 0); row.Controls.Add(cPreset, 1, 0);
            t.Controls.Add(row);
            eq = new EqControl { Fx = fx, Dock = DockStyle.Fill, Height = Theme.S(190), Margin = new Padding(0, Theme.S(6), 0, Theme.S(4)) };
            t.Controls.Add(eq);
            var sPre = S("Preamp", -12, 12, 0.5, 0, "dB", "0.0"); sPre.Value = fx.Preamp; t.Controls.Add(sPre);

            // compressor
            t.Controls.Add(H("COMPRESSOR"));
            var kComp = K("On", fx.CompOn); t.Controls.Add(kComp);
            var cComp = C(new[] { "Preset…" }.Concat(AudioFx.CompPresetNames).ToArray(), 0); t.Controls.Add(cComp);
            var sThr = S("Threshold", -60, 0, 0.5, -18, "dB", "0.0");
            var sRatio = S("Ratio", 1, 20, 0.1, 3, ": 1", "0.0");
            var sAtt = S("Attack", 0.1, 200, 0.1, 20, "ms", "0.#");
            var sRel = S("Release", 10, 2000, 5, 250, "ms", "0");
            var sMk = S("Make-up gain", 0, 24, 0.5, 2, "dB", "0.0");
            var sKnee = S("Knee", 1, 8, 0.1, 2.8, "", "0.0");
            var compSliders = new[] { sThr, sRatio, sAtt, sRel, sMk, sKnee };
            Action loadComp = () => { sThr.Value = fx.Threshold; sRatio.Value = fx.Ratio; sAtt.Value = fx.Attack; sRel.Value = fx.Release; sMk.Value = fx.Makeup; sKnee.Value = fx.Knee; };
            loadComp();
            foreach (var x in compSliders) t.Controls.Add(x);

            // pitch
            t.Controls.Add(H("PITCH"));
            var sPitch = S("Pitch (speed unchanged)", -12, 12, 0.1, 0, "semitones", "0.0"); sPitch.Value = fx.Pitch; t.Controls.Add(sPitch);

            // actions
            var bReset = new FlatBtn("Reset all effects") { Width = Theme.S(170), Height = Theme.S(34), Margin = new Padding(0, Theme.S(10), 0, 0) };
            var bExport = new FlatBtn("Export to WAV with these effects…") { Icon = "wave", Dock = DockStyle.Fill, Height = Theme.S(34), Margin = new Padding(0, Theme.S(6), 0, 0) };
            var bRec = new FlatBtn("Record an audio input (WAV)…") { Icon = "speaker", Dock = DockStyle.Fill, Height = Theme.S(34), Margin = new Padding(0, Theme.S(6), 0, 0) };
            t.Controls.Add(bReset); t.Controls.Add(bExport); t.Controls.Add(bRec);
            exportStatus = new Label { Dock = DockStyle.Fill, Height = Theme.S(36), ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f) };
            t.Controls.Add(exportStatus);
            fxNote = new Label { Dock = DockStyle.Fill, Height = Theme.S(52), ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f) };
            t.Controls.Add(fxNote);

            Action changed = () => { cfg.Fx = fx.Serialize(); UpdateFxNote(); };
            kEq.CheckedChanged += (s, e) => { fx.EqOn = kEq.Checked; eq.Invalidate(); changed(); ScheduleFx(); };
            cBands.SelectedIndexChanged += (s, e) => { fx.SetBands(AudioFx.BandChoices[cBands.SelectedIndex]); eq.Invalidate(); changed(); ScheduleFx(); };
            cPreset.SelectedIndexChanged += (s, e) =>
            {
                if (cPreset.SelectedIndex <= 0) return;
                fx.ApplyPreset(cPreset.SelectedIndex - 1); fx.EqOn = true; kEq.Checked = true; sPre.Value = fx.Preamp; eq.Invalidate(); changed(); ScheduleFx();
                BeginInvoke((Action)(() => cPreset.SelectedIndex = 0));
            };
            eq.BandChanged += i => { LiveBand(i); changed(); };
            eq.Committed += () => { changed(); };
            sPre.Changed += v => { fx.Preamp = v; changed(); ScheduleFx(); };
            kComp.CheckedChanged += (s, e) => { fx.CompOn = kComp.Checked; foreach (var x in compSliders) x.Enabled = kComp.Checked; changed(); ScheduleFx(); };
            foreach (var x in compSliders) x.Enabled = fx.CompOn;
            cComp.SelectedIndexChanged += (s, e) =>
            {
                if (cComp.SelectedIndex <= 0) return;
                fx.ApplyCompPreset(cComp.SelectedIndex - 1); loadComp(); fx.CompOn = true; kComp.Checked = true; changed(); ScheduleFx();
                BeginInvoke((Action)(() => cComp.SelectedIndex = 0));
            };
            sThr.Changed += v => { fx.Threshold = v; changed(); ScheduleFx(); };
            sRatio.Changed += v => { fx.Ratio = v; changed(); ScheduleFx(); };
            sAtt.Changed += v => { fx.Attack = v; changed(); ScheduleFx(); };
            sRel.Changed += v => { fx.Release = v; changed(); ScheduleFx(); };
            sMk.Changed += v => { fx.Makeup = v; changed(); ScheduleFx(); };
            sKnee.Changed += v => { fx.Knee = v; changed(); ScheduleFx(); };
            sPitch.Changed += v => { fx.Pitch = v; changed(); LivePitch(); };
            bReset.Click += (s, e) =>
            {
                var d = new AudioFx(); d.SetBands(fx.Bands);
                fx.EqOn = false; fx.Gains = d.Gains; fx.Preamp = 0; fx.CompOn = false; fx.Pitch = 0; fx.ApplyCompPreset(0);
                kEq.Checked = false; kComp.Checked = false; sPre.Value = 0; sPitch.Value = 0; loadComp(); eq.Invalidate(); changed(); ScheduleFx();
            };
            bExport.Click += (s, e) => ExportWav();
            bRec.Click += (s, e) => new RecorderForm().Show(this);
            p.Controls.Add(t);
            UpdateFxNote();
            return p;
        }

        void UpdateFxNote()
        {
            if (fxNote == null) return;
            fxNote.Text = fx.Active
                ? (cfg.Exclusive ? "Effects on: the sound is processed, so playback is no longer bit-perfect (turn every effect off for bit-perfect output). " : "Effects on. ") +
                  "Speed (the clock button) keeps the pitch; Pitch changes it without changing the speed."
                : "No effect: the decoded audio goes to the output unchanged" + (cfg.Exclusive ? " (bit-perfect, exclusive mode)." : ".");
        }

        void ScheduleFx() { if (fxTimer != null) { fxTimer.Stop(); fxTimer.Start(); } }

        /// the whole filter chain (only when its structure or a non-live value changed)
        void ApplyFx()
        {
            if (mpv == null) return;
            string chain = fx.MpvChain();
            if (chain == appliedChain) return;
            if (!mpv.Set("af", chain))
            {
                // the pitch filter (rubberband) may be missing in some builds: the rest is kept
                var nf = AudioFx.Parse(fx.Serialize()); nf.Pitch = 0;
                chain = nf.MpvChain();
                mpv.Set("af", chain);
                if (exportStatus != null && Math.Abs(fx.Pitch) > 0.001) exportStatus.Text = "Pitch is not available with this player engine.";
            }
            appliedChain = chain;
        }

        /// one band, without rebuilding the chain (no click in the sound)
        void LiveBand(int i)
        {
            if (mpv == null || !fx.EqOn || !appliedChain.Contains("@feq:")) { ScheduleFx(); return; }
            string g = fx.Gains[i].ToString("0.###", CultureInfo.InvariantCulture);
            if (mpv.Command("af-command", "feq", "g", g, "equalizer@b" + i) >= 0) appliedChain = fx.MpvChain();
            else ScheduleFx();
        }

        void LivePitch()
        {
            if (mpv == null) return;
            bool has = appliedChain.Contains("@fpitch:");
            if (has && Math.Abs(fx.Pitch) > 0.001 && mpv.Command("af-command", "fpitch", "set-pitch", fx.PitchScale.ToString("0.######", CultureInfo.InvariantCulture)) >= 0) appliedChain = fx.MpvChain();
            else ScheduleFx();
        }

        /// the current file's audio through the same effects (FFmpeg filters), as a 24-bit WAV next to the file
        void ExportWav()
        {
            if (current < 0 || current >= queue.Count) { exportStatus.Text = "Play a file first: its audio is exported."; return; }
            string src = queue[current].Url;
            if (!File.Exists(src)) { exportStatus.Text = "Only files on this computer can be exported (not online streams)."; return; }
            if (string.IsNullOrEmpty(Runner.FFmpeg) || !File.Exists(Runner.FFmpeg)) { exportStatus.Text = "FFmpeg was not found."; return; }
            string outp;
            using (var d = new SaveFileDialog { Filter = "WAV 24-bit|*.wav", InitialDirectory = Path.GetDirectoryName(src), FileName = Path.GetFileNameWithoutExtension(src) + " (effects).wav" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                outp = d.FileName;
            }
            if (string.Equals(Path.GetFullPath(outp), Path.GetFullPath(src), StringComparison.OrdinalIgnoreCase)) { exportStatus.Text = "Choose another name than the source file."; return; }
            string chain = fx.FfmpegChain();
            double ffIndex = mpv.GetDouble("current-tracks/audio/ff-index", -1);
            double dur = mpv.GetDouble("duration", 0);
            string map = ffIndex >= 0 ? "-map 0:" + (int)ffIndex : "-map 0:a:0";
            string args = "-hide_banner -nostdin -y -i \"" + src + "\" " + map + " -vn" + (chain.Length > 0 ? " -af \"" + chain + "\"" : "") + " -c:a pcm_s24le -rf64 auto -progress pipe:1 -nostats \"" + outp + "\"";
            exportStatus.Text = "Exporting…";
            new System.Threading.Thread(() =>
            {
                string err = "";
                int code = -1;
                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo(Runner.FFmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    using (var p = System.Diagnostics.Process.Start(psi))
                    {
                        p.ErrorDataReceived += (s, e) => { if (e.Data != null) err = e.Data; };
                        p.BeginErrorReadLine();
                        string line;
                        while ((line = p.StandardOutput.ReadLine()) != null)
                        {
                            if (!line.StartsWith("out_time_us=") || dur <= 0) continue;
                            double us; if (double.TryParse(line.Substring(12), NumberStyles.Float, CultureInfo.InvariantCulture, out us))
                            { int pct = (int)Math.Min(100, us / 1e6 / dur * 100); BeginInvokeSafe(() => exportStatus.Text = "Exporting… " + pct + " %"); }
                        }
                        p.WaitForExit(); code = p.ExitCode;
                    }
                }
                catch (Exception ex) { err = ex.Message; }
                BeginInvokeSafe(() => exportStatus.Text = code == 0 ? "Saved: " + outp : "The export failed: " + err);
            }) { IsBackground = true }.Start();
        }

        // ---------------------------------------------------------------- settings page
        Panel BuildSettings()
        {
            var p = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(0, Theme.S(4), Theme.S(8), Theme.S(8)) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Func<string, Label> H = s => new Label { Text = s, AutoSize = false, Dock = DockStyle.Fill, Height = Theme.S(30), TextAlign = ContentAlignment.BottomLeft, ForeColor = Theme.Cyan, Font = new Font("Segoe UI Semibold", 9.5f) };
            Func<string, Label> L = s => new Label { Text = s, AutoSize = false, Dock = DockStyle.Fill, Height = Theme.S(22), TextAlign = ContentAlignment.BottomLeft, ForeColor = Theme.Muted };
            Func<string[], int, ComboBox> C = (items, sel) =>
            {
                var c = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat, DropDownWidth = Theme.S(420) };
                c.Items.AddRange(items); c.SelectedIndex = Math.Max(0, Math.Min(items.Length - 1, sel)); return c;
            };
            Func<string, bool, CheckBox> K = (s, v) => new ForgeCheck { Text = s, Checked = v, ForeColor = Theme.Text, Dock = DockStyle.Fill, Height = Theme.S(42), AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };

            t.Controls.Add(H("VIDEO"));
            t.Controls.Add(L("Picture quality"));
            var cQ = C(PlayerSettings.QualityLabels, cfg.Quality); t.Controls.Add(cQ);
            t.Controls.Add(L("Decoding"));
            var cH = C(PlayerSettings.HwdecLabels, cfg.Hwdec); t.Controls.Add(cH);
            t.Controls.Add(L("Renderer (shaders)"));
            var cR = C(PlayerSettings.RendererLabels, cfg.Renderer); t.Controls.Add(cR);
            ComboBox cD = null, cA = null;
            List<string> adapters = AppPaths.IsWindows ? DisplayAdapters() : new List<string>();
            if (AppPaths.IsWindows)
            {
                t.Controls.Add(L("Output colour depth"));
                cD = C(PlayerSettings.DepthLabels, cfg.OutDepth); t.Controls.Add(cD);
                t.Controls.Add(L("Graphics card"));
                var names = new List<string> { "Windows' choice" }; names.AddRange(adapters);
                cA = C(names.ToArray(), Math.Max(0, adapters.IndexOf(cfg.Adapter) + 1)); t.Controls.Add(cA);
            }
            t.Controls.Add(L("HDR video"));
            var cHdr = C(PlayerSettings.HdrLabels, cfg.Hdr); t.Controls.Add(cHdr);
            t.Controls.Add(L("Transparency (alpha channel)"));
            var cB = C(PlayerSettings.BackgroundLabels, cfg.Background); t.Controls.Add(cB);
            CheckBox kGpu = null;
            if (AppPaths.IsWindows)
            {
                kGpu = K("Run FFmpeg Forge on the high-performance graphics card (laptops)", GpuPreference.IsHighPerformance);
                t.Controls.Add(kGpu);
            }

            t.Controls.Add(H("AUDIO"));
            t.Controls.Add(L("Output device"));
            var devs = new List<KeyValuePair<string, string>>();
            if (mpv != null) devs = mpv.AudioDevices();
            if (devs.Count == 0) devs.Add(new KeyValuePair<string, string>("auto", "Default output"));
            var cDev = C(devs.Select(d => d.Key == "auto" ? "Default output (follows Windows)" : d.Value).ToArray(), Math.Max(0, devs.FindIndex(d => d.Key == cfg.AudioDevice)));
            t.Controls.Add(cDev);
            var kEx = K("Exclusive mode: bit-perfect, original sample rate and depth", cfg.Exclusive); t.Controls.Add(kEx);
            var kPt = K("Passthrough: Dolby / DTS bitstream to an AV receiver", cfg.Passthrough); t.Controls.Add(kPt);
            var note = new Label
            {
                AutoSize = false, Dock = DockStyle.Fill, Height = Theme.S(118), ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f),
                Text = "Audio goes through WASAPI, the Windows audio interface that replaced DirectSound. In exclusive mode the sound card receives " +
                       "the original samples without the Windows mixer. Video is decoded by the graphics card when possible and drawn with " +
                       "GPU shaders; all pixel formats (YUV, YUVA, RGB, RGBA, gray, 8 to 32 bits) are converted on the GPU."
            };
            t.Controls.Add(note);
            var bApply = new FlatBtn("Apply") { Primary = true, Width = Theme.S(140), Height = Theme.S(36), Margin = new Padding(0, Theme.S(6), 0, 0) };
            t.Controls.Add(bApply);
            bApply.Click += (s, e) =>
            {
                cfg.Quality = cQ.SelectedIndex; cfg.Hwdec = cH.SelectedIndex; cfg.Renderer = cR.SelectedIndex; cfg.Hdr = cHdr.SelectedIndex; cfg.Background = cB.SelectedIndex;
                if (cD != null) cfg.OutDepth = cD.SelectedIndex;
                if (cA != null) cfg.Adapter = cA.SelectedIndex <= 0 ? "" : adapters[cA.SelectedIndex - 1];
                cfg.AudioDevice = cDev.SelectedIndex >= 0 && cDev.SelectedIndex < devs.Count ? devs[cDev.SelectedIndex].Key : "auto";
                cfg.Exclusive = kEx.Checked; cfg.Passthrough = kPt.Checked;
                UpdateFxNote();
                if (kGpu != null && kGpu.Checked != GpuPreference.IsHighPerformance)
                {
                    GpuPreference.Set(kGpu.Checked);
                    MessageBox.Show(this, "Windows uses the new graphics card choice the next time FFmpeg Forge starts.", "Forge Player", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                RestartEngine();
            };
            p.Controls.Add(t);
            return p;
        }

        /// Display adapters from the registry (no administrator rights needed), the names Direct3D 11 reports.
        static List<string> DisplayAdapters()
        {
            var l = new List<string>();
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    if (k != null)
                        foreach (var n in k.GetSubKeyNames())
                        {
                            if (n.Length != 4 || !n.All(char.IsDigit)) continue;
                            using (var a = k.OpenSubKey(n))
                            {
                                string d = a != null ? a.GetValue("DriverDesc") as string : null;
                                if (!string.IsNullOrEmpty(d) && !l.Contains(d) && d.IndexOf("Basic Display", StringComparison.OrdinalIgnoreCase) < 0 && d.IndexOf("Remote", StringComparison.OrdinalIgnoreCase) < 0) l.Add(d);
                            }
                        }
            }
            catch { }
            return l;
        }

        void ShowTab(int i)
        {
            cfg.PanelTab = i;
            queuePage.Visible = i == 0; audioPage.Visible = i == 1; infoPage.Visible = i == 2; settingsPage.Visible = i == 3;
            tabQueue.Toggled = i == 0; tabAudio.Toggled = i == 1; tabInfo.Toggled = i == 2; tabSettings.Toggled = i == 3;
            if (i == 2 && mpv != null) RefreshInfo();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            timer.Stop();
            cfg.Save();
            if (mpv != null) { var m = mpv; mpv = null; m.Dispose(); }
            base.OnFormClosing(e);
        }
    }

    /// 4.2: Windows' per-application graphics preference (Settings > System > Display > Graphics), for laptops with two GPUs.
    public static class GpuPreference
    {
        const string Key = @"Software\Microsoft\DirectX\UserGpuPreferences";
        static string Exe { get { return Application.ExecutablePath; } }
        public static bool IsHighPerformance
        {
            get
            {
                if (!AppPaths.IsWindows) return false;
                try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key)) return k != null && ((k.GetValue(Exe) as string) ?? "").Contains("GpuPreference=2"); }
                catch { return false; }
            }
        }
        public static void Set(bool high)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key))
                {
                    if (high) k.SetValue(Exe, "GpuPreference=2;");
                    else if (k.GetValue(Exe) != null) k.DeleteValue(Exe, false);
                }
            }
            catch { }
        }
    }

    /// Seek bar: played part, cached part, drag to seek.
    public class SeekBar : Control
    {
        double value, cache;
        public bool Dragging { get; private set; }
        public event Action<double> Seek;
        public double Value { get { return value; } set { this.value = Math.Max(0, Math.Min(1, value)); Invalidate(); } }
        public double Cache { get { return cache; } set { double c = Math.Max(0, Math.Min(1, value)); if (Math.Abs(c - cache) > 0.002) { cache = c; Invalidate(); } } }
        public SeekBar() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); Cursor = Cursors.Hand; BackColor = Theme.Side; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            float h = Theme.S(5), y = (Height - h) / 2f, w = Width - Theme.S(12), x = Theme.S(6);
            using (var b = new SolidBrush(Theme.Card)) g.FillRectangle(b, x, y, w, h);
            using (var b = new SolidBrush(Theme.Border)) g.FillRectangle(b, x, y, (float)(w * cache), h);
            if (value > 0) using (var b = new LinearGradientBrush(new RectangleF(x, y, Math.Max(1, w), h), Theme.Cyan, Theme.Indigo, 0f)) g.FillRectangle(b, x, y, (float)(w * value), h);
            float cx = x + (float)(w * value), r = Theme.S(7);
            using (var b = new SolidBrush(Theme.Text)) g.FillEllipse(b, cx - r, Height / 2f - r, 2 * r, 2 * r);
        }
        double At(int px) { float w = Width - Theme.S(12); return Math.Max(0, Math.Min(1, (px - Theme.S(6)) / Math.Max(1f, w))); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button != MouseButtons.Left) return; Dragging = true; Value = At(e.X); Capture = true; }
        protected override void OnMouseMove(MouseEventArgs e) { if (Dragging) { Value = At(e.X); if (Seek != null) Seek(value); } }
        protected override void OnMouseUp(MouseEventArgs e) { if (!Dragging) return; Dragging = false; Capture = false; Value = At(e.X); if (Seek != null) Seek(value); }
    }

    /// Volume slider 0..150 %.
    public class VolumeBar : Control
    {
        double v = 100;
        bool drag;
        public event Action<double> Changed;
        public double Value { get { return v; } set { double n = Math.Max(0, Math.Min(150, value)); if (Math.Abs(n - v) < 0.01) return; v = n; Invalidate(); if (Changed != null) Changed(v); } }
        public VolumeBar() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); Cursor = Cursors.Hand; BackColor = Theme.Side; Margin = new Padding(0, 0, 6, 0); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
            float h = Theme.S(4), y = (Height - h) / 2f, w = Width - Theme.S(46), x = Theme.S(4);
            using (var b = new SolidBrush(Theme.Card)) g.FillRectangle(b, x, y, w, h);
            using (var b = new SolidBrush(v > 100 ? Theme.Accent1 : Theme.Cyan)) g.FillRectangle(b, x, y, (float)(w * v / 150), h);
            float cx = x + (float)(w * v / 150); float r = Theme.S(6);
            using (var b = new SolidBrush(Theme.Text)) g.FillEllipse(b, cx - r, Height / 2f - r, 2 * r, 2 * r);
            TextRenderer.DrawText(g, ((int)Math.Round(v)) + "%", Font, new Rectangle((int)(x + w + Theme.S(6)), 0, Theme.S(42), Height), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }
        void SetAt(int px) { float w = Width - Theme.S(46); Value = Math.Round(Math.Max(0, Math.Min(1, (px - Theme.S(4)) / Math.Max(1f, w))) * 150); }
        protected override void OnMouseDown(MouseEventArgs e) { drag = true; Capture = true; SetAt(e.X); }
        protected override void OnMouseMove(MouseEventArgs e) { if (drag) SetAt(e.X); }
        protected override void OnMouseUp(MouseEventArgs e) { drag = false; Capture = false; }
        protected override void OnMouseWheel(MouseEventArgs e) { Value = v + (e.Delta > 0 ? 5 : -5); }
    }
}
