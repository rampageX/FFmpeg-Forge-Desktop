using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.1 AI Model Manager: every optional AI engine / model in one list, with its state, size and Install / Uninstall.
    public class AiModelEntry
    {
        public string Name, Purpose, License, Folder;
        public Func<bool> Installed;
        public Action Install;           // starts the installer (console window)
        public Func<string> Uninstall;   // null = delete Folder; returns an error or null
        public bool SharedFolder;        // the folder holds other engines too (never deleted as a whole)
        public string Requires;
        public bool Included;            // 5.1: part of the program, nothing to install or remove
    }

    public class ModelManagerForm : Form
    {
        readonly List<AiModelEntry> entries;
        readonly StillPanel list;
        readonly Label foot;
        readonly System.Windows.Forms.Timer refresh;

        /// 5.0: a list that stays where the user left it. Windows Forms scrolls a panel to the control that gets the focus: when a row
        /// was replaced, or when the window came back after an installer, the focus went to another button and the list jumped.
        class StillPanel : Panel { public bool Follow; protected override Point ScrollToControl(Control c) { return Follow ? base.ScrollToControl(c) : AutoScrollPosition; } }
        /// The keyboard (Tab) still brings the next button into view.
        protected override bool ProcessTabKey(bool forward) { list.Follow = true; try { return base.ProcessTabKey(forward); } finally { list.Follow = false; } }

        public ModelManagerForm(List<AiModelEntry> entries)
        {
            this.entries = entries;
            Text = AppInfo.Name + " — AI Model Manager";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(820), Theme.S(780));
            MinimumSize = new Size(Theme.S(640), Theme.S(420));
            AppIcon.Apply(this);
            var head = new Panel { Dock = DockStyle.Top, Height = Theme.S(78), BackColor = Theme.Panel };
            head.Paint += (s, e) =>
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                Icons.Draw(g, "cube", new RectangleF(Theme.S(20), Theme.S(22), Theme.S(30), Theme.S(30)), Theme.Cyan);
                using (var f1 = new Font("Segoe UI Semibold", 15f)) TextRenderer.DrawText(g, "AI Model Manager", f1, new Point(Theme.S(62), Theme.S(14)), Theme.Text);
                using (var f2 = new Font("Segoe UI", 9.5f)) TextRenderer.DrawText(g, "Install or uninstall the optional AI engines. Each badge tells whether its results may be used commercially.", f2, new Point(Theme.S(64), Theme.S(46)), Theme.Muted);
            };
            list = new StillPanel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Bg, Padding = new Padding(Theme.S(16), Theme.S(10), Theme.S(16), Theme.S(10)) };
            Buffer(list);
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(56), BackColor = Theme.Side, Padding = new Padding(Theme.S(16), Theme.S(10), Theme.S(16), Theme.S(10)) };
            foot = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft };
            var bClose = new FlatBtn("Close") { Dock = DockStyle.Right, Width = Theme.S(110) };
            bClose.Click += (s, e) => Close();
            var bLic = new FlatBtn("Model licences…") { Dock = DockStyle.Right, Width = Theme.S(150) };
            bLic.Click += (s, e) => ModelLicenses.ShowWindow(this);
            var bDisk = new FlatBtn("Disk space…") { Dock = DockStyle.Right, Width = Theme.S(120), Visible = AppPaths.IsWindows };
            bDisk.Click += (s, e) => { using (var d = new DiskSpaceForm()) d.ShowDialog(this); Sizes(); };
            bottom.Controls.Add(foot); bottom.Controls.Add(bDisk); bottom.Controls.Add(new Panel { Dock = DockStyle.Right, Width = Theme.S(10), BackColor = Theme.Side }); bottom.Controls.Add(bLic); bottom.Controls.Add(new Panel { Dock = DockStyle.Right, Width = Theme.S(10), BackColor = Theme.Side }); bottom.Controls.Add(bClose);
            Controls.Add(list); Controls.Add(bottom); Controls.Add(head);
            Build();
            // 4.1: no more full rebuild every few seconds (it made the list flicker): the rows stay, only a row whose
            // state changed (an installer finished, a model was removed) is updated, checked in the background.
            refresh = new System.Windows.Forms.Timer { Interval = 2500 };
            refresh.Tick += (s, e) => CheckStates();
            refresh.Start();
            FormClosed += (s, e) => refresh.Stop();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x02000000; return cp; } }   // WS_EX_COMPOSITED: no flicker while scrolling

        volatile bool busy, checking;
        static readonly Dictionary<string, long> sizeCache = new Dictionary<string, long>(), sharedCache = new Dictionary<string, long>();
        readonly Dictionary<AiModelEntry, bool> states = new Dictionary<AiModelEntry, bool>();
        readonly Dictionary<AiModelEntry, Panel> rows = new Dictionary<AiModelEntry, Panel>();

        internal static string SizeText(long b) { return b <= 0 ? "" : b >= 1L << 30 ? (b / (double)(1L << 30)).ToString("0.0") + " GB" : (b / (double)(1L << 20)).ToString("0") + " MB"; }

        static bool IsInstalled(AiModelEntry en) { try { return en.Installed(); } catch { return false; } }

        static void Buffer(Control c)
        {
            try { typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(c, true, null); } catch { }
        }

        void Build()
        {
            var at = list.AutoScrollPosition;
            list.SuspendLayout();
            foreach (Control c in list.Controls.Cast<Control>().ToList()) c.Dispose();
            list.Controls.Clear(); rows.Clear();
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                var en = entries[i];
                bool ok = IsInstalled(en);
                states[en] = ok;
                var r = Row(en, ok);
                rows[en] = (Panel)r;
                list.Controls.Add(r);
            }
            list.ResumeLayout(true);
            list.AutoScrollPosition = new Point(-at.X, -at.Y);
            UpdateFoot(); Sizes();
        }

        void Sizes()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                foreach (var en in entries.Where(x => x.Folder != null && !x.SharedFolder))
                {
                    long sh, s = AiShared.Size(en.Folder, out sh);
                    lock (sizeCache) { sizeCache[en.Folder] = s - sh; sharedCache[en.Folder] = sh; }
                }
                try { BeginInvoke((Action)(() => { foreach (var r in rows.Values) foreach (Control c in r.Controls) c.Invalidate(); })); } catch { }
            });
        }

        void UpdateFoot() { foot.Text = states.Values.Count(v => v) + " of " + entries.Count + " installed  ·  a row updates by itself when its installer finishes"; }

        /// Installed states checked off the UI thread; only the rows that changed are rebuilt.
        void CheckStates()
        {
            if (busy || checking) return;
            checking = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var now = entries.ToDictionary(en => en, en => IsInstalled(en));
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        checking = false;
                        if (IsDisposed) return;
                        var at = list.AutoScrollPosition; bool any = false;
                        foreach (var kv in now)
                        {
                            bool old; if (states.TryGetValue(kv.Key, out old) && old == kv.Value) continue;
                            states[kv.Key] = kv.Value;
                            Panel oldRow; if (!rows.TryGetValue(kv.Key, out oldRow)) continue;
                            int idx = list.Controls.GetChildIndex(oldRow); bool focus = oldRow.ContainsFocus; any = true;
                            list.SuspendLayout();
                            var nr = (Panel)Row(kv.Key, kv.Value);
                            list.Controls.Add(nr); list.Controls.SetChildIndex(nr, idx);
                            list.Controls.Remove(oldRow); oldRow.Dispose();
                            rows[kv.Key] = nr;
                            list.ResumeLayout(true); if (focus) nr.Controls[0].Controls[0].Select();
                        }
                        if (any) { if (list.AutoScrollPosition != at) list.AutoScrollPosition = new Point(-at.X, -at.Y); Sizes(); }
                        UpdateFoot();
                    }));
                }
                catch { checking = false; }
            });
        }

        Control Row(AiModelEntry en, bool ok)
        {
            var row = new Panel { Dock = DockStyle.Top, Height = Theme.S(78), BackColor = Theme.Bg, Padding = new Padding(0, 0, 0, Theme.S(8)) };
            var card = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel };
            Buffer(row); Buffer(card);
            card.Paint += (s, e) =>
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                var tile = new RectangleF(Theme.S(12), Theme.S(12), Theme.S(46), Theme.S(46));
                using (var p = Theme.Round(tile, Theme.S(10))) using (var b = new SolidBrush(ok ? Theme.AccentMuted : Theme.Card)) g.FillPath(b, p);
                Icons.Draw(g, "ai", RectangleF.Inflate(tile, -Theme.S(12), -Theme.S(12)), ok ? Theme.Cyan : Theme.Muted);
                int nameW;
                using (var f1 = new Font("Segoe UI Semibold", 12f)) { TextRenderer.DrawText(g, en.Name, f1, new Point(Theme.S(72), Theme.S(10)), Theme.Text); nameW = TextRenderer.MeasureText(en.Name, f1).Width; }
                // 4.2: what the results of this model may be used for
                var lic = ModelLicenses.For(en.Name);
                int subX = Theme.S(72);
                if (lic != null)
                    using (var fb = new Font("Segoe UI Semibold", 7.5f))
                    {
                        string badge = ModelLicenses.Badge(lic.Use);
                        var bc = ModelLicenses.BadgeColor(lic.Use);
                        var bs = TextRenderer.MeasureText(badge, fb);
                        int bw = bs.Width + Theme.S(12);
                        var br = new Rectangle(Theme.S(72) + nameW + Theme.S(8), Theme.S(13), bw, Theme.S(18));
                        if (br.Right > card.Width - Theme.S(340)) { br = new Rectangle(Theme.S(72), Theme.S(37), bw, Theme.S(18)); subX = br.Right + Theme.S(8); }   // no room after the name
                        using (var p = Theme.Round(br, Theme.S(9))) using (var pen = new Pen(bc, 1.1f)) g.DrawPath(pen, p);
                        TextRenderer.DrawText(g, badge, fb, br, bc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    }
                string sub = en.Purpose + (en.License != null ? "  ·  " + en.License : "");
                using (var f2 = new Font("Segoe UI", 9f)) TextRenderer.DrawText(g, sub, f2, new Rectangle(subX, Theme.S(36), card.Width - subX - Theme.S(330), Theme.S(30)), Theme.Muted, TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
                long sz = 0, sh = 0; if (en.Folder != null) lock (sizeCache) { sizeCache.TryGetValue(en.Folder, out sz); sharedCache.TryGetValue(en.Folder, out sh); }
                string state = ok ? (en.Included ? "Included" : "Installed") + (sz > 0 && !en.SharedFolder ? "  ·  " + SizeText(sz) : "") : "Not installed"; bool two = ok && sh > 0 && !en.SharedFolder;
                using (var f3 = new Font("Segoe UI Semibold", 9.5f))
                    TextRenderer.DrawText(g, state, f3, new Rectangle(card.Width - Theme.S(330), Theme.S(two ? 2 : 10), Theme.S(130), Theme.S(50)), ok ? Theme.Success : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
                if (two) using (var f4 = new Font("Segoe UI", 8.5f)) TextRenderer.DrawText(g, "+ " + SizeText(sh) + " shared", f4, new Rectangle(card.Width - Theme.S(330), Theme.S(36), Theme.S(130), Theme.S(20)), Theme.Muted, TextFormatFlags.Right);
            };
            var b1 = new FlatBtn(ok ? "Uninstall" : "Install") { Width = Theme.S(100), Height = Theme.S(34), Primary = !ok };
            var b2 = new FlatBtn("Folder") { Width = Theme.S(76), Height = Theme.S(34), Enabled = en.Folder != null && Directory.Exists(en.Folder) }; if (en.Included && ok) b1.Visible = false;
            card.Resize += (s, e) => { b1.Location = new Point(card.Width - Theme.S(190), (card.Height - b1.Height) / 2); b2.Location = new Point(card.Width - Theme.S(84), (card.Height - b2.Height) / 2); card.Invalidate(); };
            card.Controls.Add(b1); card.Controls.Add(b2);
            b2.Click += (s, e) => { try { Process.Start(AppPaths.IsWindows ? Installers.WindowsDir("explorer.exe") : "xdg-open", "\"" + en.Folder + "\""); } catch { } };
            b1.Click += (s, e) =>
            {
                if (!ok)
                {
                    if (en.Requires != null && MessageBox.Show(this, en.Requires + "\n\nContinue?", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
                    // 4.2: a model whose results may not be used commercially (or only with conditions) says so before it is installed
                    var lic = ModelLicenses.For(en.Name);
                    if (lic != null && (lic.Use == ModelUse.NonCommercial || lic.Use == ModelUse.Conditions) &&
                        MessageBox.Show(this, ModelLicenses.Sentence(lic) + (lic.Use == ModelUse.NonCommercial && lic.Note != null ? "\n\n" + lic.Note : "") + "\n\nInstall " + en.Name + "?",
                                        Text + " — licence", MessageBoxButtons.OKCancel, lic.Use == ModelUse.NonCommercial ? MessageBoxIcon.Warning : MessageBoxIcon.Information) != DialogResult.OK) return;
                    try { en.Install(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
                    return;
                }
                string what = en.Uninstall != null ? "the files of " + en.Name : "the folder\n" + en.Folder + "\nand everything inside it";
                if (MessageBox.Show(this, "Uninstall " + en.Name + "?\n\nThis permanently deletes " + what + " (it does not go to the Recycle Bin). You can install it again later.",
                                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                busy = true; b1.Enabled = false; b1.Text = "Removing…";
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    string err = null;
                    try
                    {
                        if (en.Uninstall != null) err = en.Uninstall();
                        else if (en.Folder != null && Directory.Exists(en.Folder) && !en.SharedFolder) Directory.Delete(en.Folder, true);
                    }
                    catch (Exception ex) { err = ex.Message; }
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            busy = false;
                            if (err != null) MessageBox.Show(this, en.Name + " could not be removed completely:\n" + err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            lock (sizeCache) if (en.Folder != null) sizeCache.Remove(en.Folder);
                            states.Remove(en); CheckStates();
                        }));
                    }
                    catch { }
                });
            };
            row.Controls.Add(card);
            return row;
        }
    }

    /// 5.0: what the AI engines take on the disk, and how to get room back.
    public class DiskSpaceForm : Form
    {
        readonly Label info, state; readonly FlatBtn bShare, bCache, bClose; readonly ProgressBar2 bar; volatile bool cancel, busy;
        public DiskSpaceForm()
        {
            Text = AppInfo.Name + " — Disk space of the AI engines"; BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(600), Theme.S(330)); AppIcon.Apply(this);
            Action<string, int, int, Color> text = (t, y, h, c) => Controls.Add(new Label { Text = t, ForeColor = c, Location = new Point(Theme.S(24), Theme.S(y)), Size = new Size(Theme.S(552), Theme.S(h)) });
            text("The AI engines share their downloads: PyTorch is downloaded once and stored once, and each engine uses the same files.", 18, 42, Theme.Text);
            info = new Label { ForeColor = Theme.Muted, Location = new Point(Theme.S(24), Theme.S(64)), Size = new Size(Theme.S(552), Theme.S(24)), Text = "Measuring…" }; Controls.Add(info);
            bShare = new FlatBtn("Store identical files once") { Primary = true, Location = new Point(Theme.S(24), Theme.S(100)), Size = new Size(Theme.S(230), Theme.S(36)) }; Controls.Add(bShare);
            text("For engines installed by an earlier version. Close them first. Nothing is removed from them. It reads several GB, so it takes a few minutes.", 142, 42, Theme.Muted);
            bCache = new FlatBtn("Delete the downloads…") { Location = new Point(Theme.S(24), Theme.S(190)), Size = new Size(Theme.S(230), Theme.S(36)) }; Controls.Add(bCache);
            text("The engines go on working. The next one you install downloads PyTorch again.", 232, 22, Theme.Muted);
            state = new Label { ForeColor = Theme.Text, Location = new Point(Theme.S(24), Theme.S(262)), Size = new Size(Theme.S(430), Theme.S(22)), AutoEllipsis = true }; Controls.Add(state);
            bar = new ProgressBar2 { Location = new Point(Theme.S(24), Theme.S(296)), Size = new Size(Theme.S(430), Theme.S(6)) }; Controls.Add(bar);
            bClose = new FlatBtn("Close") { Location = new Point(Theme.S(476), Theme.S(276)), Size = new Size(Theme.S(100), Theme.S(36)) }; bClose.Click += (s, e) => { if (busy) { cancel = true; bClose.Enabled = false; } else Close(); }; Controls.Add(bClose);
            bShare.Click += (s, e) => Work(() => { int n; double last = -1; long f = AiShared.Dedupe(m => UI(() => state.Text = m), p => { if (p - last > 0.005) { last = p; UI(() => bar.Value = p); } }, () => cancel, out n); return (cancel ? "Stopped. " : "Done. ") + (n == 0 ? "No identical file was stored twice." : ModelManagerForm.SizeText(f) + " given back (" + n + " files)."); });
            bCache.Click += (s, e) => { if (MessageBox.Show(this, "Delete the downloads kept for the AI engines?\n\n" + AiShared.Cache + "\n\nThe installed engines go on working. The next one you install downloads PyTorch again (about 2.5 GB).", AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return; Work(() => { UI(() => state.Text = "Deleting…"); if (Directory.Exists(AiShared.Cache)) Directory.Delete(AiShared.Cache, true); return "Done."; }); };
            FormClosing += (s, e) => { if (busy) { cancel = true; e.Cancel = true; } }; Shown += (s, e) => Measure();
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        void UI(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch { } }
        void Measure() { ThreadPool.QueueUserWorkItem(_ => { long sh, all = AiShared.Size(AiShared.Cache, out sh); UI(() => info.Text = all == 0 ? "No download is kept at the moment." : "Downloads kept: " + ModelManagerForm.SizeText(all) + (sh > 0 ? " (" + ModelManagerForm.SizeText(sh) + " of them also used by the engines)." : ".")); }); }
        void Work(Func<string> f)
        {
            if (busy) return; busy = true; cancel = false; bShare.Enabled = bCache.Enabled = false; bClose.Text = "Stop"; bar.Value = 0;
            new Thread(() => { string r; try { r = f(); } catch (Exception ex) { r = ex.Message; } UI(() => { busy = false; state.Text = r; bar.Value = 0; bShare.Enabled = bCache.Enabled = bClose.Enabled = true; bClose.Text = "Close"; Measure(); }); }) { IsBackground = true }.Start();
        }
    }

    /// 4.1: Demucs (audio separation) and Whisper (subtitles) on the selected file.
    public class AiToolForm : Form
    {
        readonly TextBox logBox;
        readonly FlatBtn bRun, bCancel;
        CheckBox keep;
        volatile bool cancel;

        public AiToolForm(bool whisper, string file)
        {
            Text = AppInfo.Name + " — " + (whisper ? "Transcription (Whisper)" : "Audio separation (Demucs)");
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(680), Theme.S(540));
            AppIcon.Apply(this);
            var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Padding = new Padding(Theme.S(16)), BackColor = Theme.Bg };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(110))); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(48)));
            var tb = new TextBox { Dock = DockStyle.Fill, Text = file ?? "", BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            var bBrowse = new FlatBtn("…") { Dock = DockStyle.Fill, Height = Theme.S(28) };
            bBrowse.Click += (s, e) => { using (var d = new OpenFileDialog { Filter = Formats.OpenDialogFilter() }) if (d.ShowDialog(this) == DialogResult.OK) tb.Text = d.FileName; };
            Func<string, Label> L = x => new Label { Text = x, AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted, Height = Theme.S(30) };
            t.Controls.Add(L("File"), 0, 0); t.Controls.Add(tb, 1, 0); t.Controls.Add(bBrowse, 2, 0);
            var c1 = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat };
            var c2 = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat };
            if (whisper)
            {
                c1.Items.AddRange(new object[] { "turbo (fast, very good)", "large-v3 (best)", "medium", "small", "base", "tiny" }); c1.SelectedIndex = 0;
                c2.Items.AddRange(new object[] { "Detect the language", "English", "French", "German", "Spanish", "Italian", "Portuguese", "Japanese", "Translate to English" }); c2.SelectedIndex = 0;
                t.Controls.Add(L("Model"), 0, 1); t.Controls.Add(c1, 1, 1); t.Controls.Add(L("Language"), 0, 2); t.Controls.Add(c2, 1, 2);
            }
            else
            {
                c1.Items.AddRange(new object[] { "2 stems: vocals + instrumental (karaoke)", "4 stems: vocals, drums, bass, other", "6 stems: + guitar, piano (htdemucs_6s)",
                                                  "Remix in 7.1 (stems placed like a real 7.1 mix)", "Remix in 7.1.6 Dolby Atmos (voice, then synth, strings, guitar, piano, music)" }); c1.SelectedIndex = 0;
                c1.DropDownWidth = Theme.S(560);
                t.Controls.Add(L("Result"), 0, 1); t.Controls.Add(c1, 1, 1);
                c2.Items.AddRange(new object[] { "FLAC 7.1 / Dolby Atmos WAV 7.1.6 (ADM master, one file)", "WAV 24-bit 7.1 / Dolby Atmos WAV 7.1.6 (one file)", "Into a copy of the video (MKV, video untouched)", "One mono WAV per channel (DAW / Atmos renderer)" }); c2.SelectedIndex = 0;
                keep = new ForgeCheck { Text = "Also keep the separated stems", ForeColor = Theme.Text, Dock = DockStyle.Fill, Checked = false };
                t.Controls.Add(L("Remix file"), 0, 2); t.Controls.Add(c2, 1, 2); t.Controls.Add(keep, 1, 3);
                c1.SelectedIndexChanged += (s, e) => { c2.Enabled = keep.Enabled = c1.SelectedIndex >= 3; };
                c2.Enabled = keep.Enabled = false;
            }
            logBox = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var mid = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(16), 0, Theme.S(16), Theme.S(8)), BackColor = Theme.Bg };
            mid.Controls.Add(logBox);
            var foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(58), BackColor = Theme.Side, Padding = new Padding(Theme.S(16), Theme.S(11), Theme.S(16), Theme.S(11)) };
            bRun = new FlatBtn(whisper ? "Transcribe to .srt" : "Separate") { Dock = DockStyle.Right, Width = Theme.S(170), Primary = true };
            bCancel = new FlatBtn("Close") { Dock = DockStyle.Left, Width = Theme.S(110) };
            foot.Controls.Add(bRun); foot.Controls.Add(bCancel);
            Controls.Add(mid); Controls.Add(foot); Controls.Add(t);
            Log(whisper ? "Whisper (OpenAI, MIT) writes subtitles (.srt) next to the file. The model downloads on its first use." :
                          "Demucs v4 (Meta AI, MIT) writes the separated tracks (WAV) in a folder next to the file. The model downloads on its first use.");
            bool running = false;
            bCancel.Click += (s, e) => { if (running) { cancel = true; Log("Cancelling…"); } else Close(); };
            bRun.Click += (s, e) =>
            {
                string f = tb.Text.Trim();
                if (!File.Exists(f)) { Log("Choose a file first."); return; }
                running = true; cancel = false; bRun.Enabled = false; bCancel.Text = "Cancel";
                string model = whisper ? new[] { "turbo", "large-v3", "medium", "small", "base", "tiny" }[c1.SelectedIndex] : null;
                string lang = whisper ? new[] { "", "en", "fr", "de", "es", "it", "pt", "ja", "" }[c2.SelectedIndex] : null;
                bool translate = whisper && c2.SelectedIndex == 8;
                int mode = whisper ? 0 : c1.SelectedIndex, fmt = whisper ? 0 : c2.SelectedIndex; bool keepStems = !whisper && keep.Checked;
                new Thread(() =>
                {
                    string err, res = whisper ? AiExtras.Transcribe(f, model, lang, translate, Log, () => cancel, out err) : AiExtras.Separate(f, mode, fmt, keepStems, Log, () => cancel, out err);
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            running = false; bRun.Enabled = true; bCancel.Text = "Close";
                            Log(res != null ? "Done: " + res : "Failed: " + err);
                        }));
                    }
                    catch { }
                }) { IsBackground = true }.Start();
            };
            FormClosing += (s, e) => cancel = true;
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        void Log(string s)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke((Action)(() => Log(s))); } catch { } return; }
            if (logBox.TextLength > 60000) logBox.Text = logBox.Text.Substring(30000);
            logBox.AppendText(s + Environment.NewLine);
        }
    }
}
