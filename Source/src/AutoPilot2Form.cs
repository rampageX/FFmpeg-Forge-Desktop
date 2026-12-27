using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.2 — Forge AutoPilot 2.0 window: scene timeline, per-scene diagnosis and treatment (editable), output and Smart Encode
    /// target, then the processing with its progress.
    public class AutoPilot2Form : Form
    {
        readonly Job job;
        readonly string outDir;
        readonly int preset;
        readonly Action<string, Color> mainLog;
        readonly ConvSettings ai;
        ApPlan plan;
        readonly SceneStrip strip;
        readonly FlowPanel flow;
        readonly ListView list;
        readonly Label lblStatus, lblSummary;
        readonly ProgressBar bar;
        readonly ComboBox cbContainer, cbCodec, cbMode, cbTreat, cbEngine;
        readonly NumericUpDown nuVmaf, nuMB;
        readonly TextBox txtOut;
        readonly FlatBtn bRun, bStop;
        volatile bool cancel, running;

        public static readonly Color[] KindColors = { Color.FromArgb(34, 168, 90), Color.FromArgb(234, 179, 8), Color.FromArgb(168, 85, 247), Color.FromArgb(59, 130, 246) };

        public AutoPilot2Form(Job job, string outDir, int preset, Action<string, Color> mainLog, ConvSettings ai = null)
        {
            this.job = job; this.outDir = outDir; this.preset = preset; this.mainLog = mainLog; this.ai = ai;
            Text = AppInfo.Name + " — Forge AutoPilot 2.0";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(1120), Theme.S(820));
            MinimumSize = new Size(Theme.S(860), Theme.S(600));
            AppIcon.Apply(this);

            var foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(92), BackColor = Theme.Side, Padding = new Padding(Theme.S(16), Theme.S(10), Theme.S(16), Theme.S(12)) };
            bar = new DarkProgressBar { Dock = DockStyle.Top, Height = Theme.S(8), Maximum = 1000 };
            lblStatus = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft, Text = "Analysing " + Path.GetFileName(job.Path) + "…", Padding = new Padding(Theme.S(10), 0, 0, 0) };
            bRun = new FlatBtn("Process the video") { Dock = DockStyle.Right, Width = Theme.S(200), Primary = true, Enabled = false };
            bStop = new FlatBtn("Stop") { Dock = DockStyle.Right, Width = Theme.S(100), Enabled = true };
            var row = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Side, Padding = new Padding(0, Theme.S(10), 0, 0) };
            row.Controls.Add(lblStatus); row.Controls.Add(bStop); row.Controls.Add(new Panel { Dock = DockStyle.Right, Width = Theme.S(8), BackColor = Theme.Side }); row.Controls.Add(bRun);
            foot.Controls.Add(row); foot.Controls.Add(bar);

            var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Bg, Padding = new Padding(Theme.S(18)) };
            var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, BackColor = Theme.Bg };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            int cw = Theme.S(1050);
            var head = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, BackColor = Theme.Bg, Margin = new Padding(0, 0, 0, Theme.S(8)) };
            head.Controls.Add(new Label { Text = "Forge AutoPilot 2.0", AutoSize = true, Font = new Font("Segoe UI Semibold", 17f), ForeColor = Theme.Text });
            head.Controls.Add(new Label { Text = Path.GetFileName(job.Path) + "  ·  " + job.Width + " × " + job.Height + "  ·  each scene gets only the treatments it needs", AutoSize = true, ForeColor = Theme.Muted });
            t.Controls.Add(head);
            strip = new SceneStrip { Width = cw, Height = Theme.S(70) };
            t.Controls.Add(Card("Scenes", strip));
            flow = new FlowPanel { Width = cw, Height = Theme.S(290) };
            t.Controls.Add(Card("Plan", flow));
            var lbox = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, BackColor = Theme.Panel };
            list = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Width = cw, Height = Theme.S(260) };
            foreach (var h in new[] { "#|44", "Start|80", "End|80", "Noise|70", "Blur|70", "Compression|100", "Diagnosis|190", "Treatment|220" }) { var p = h.Split('|'); list.Columns.Add(p[0], Theme.S(int.Parse(p[1]))); }
            var tr = new FlowLayoutPanel { AutoSize = true, BackColor = Theme.Panel, Margin = new Padding(0, Theme.S(6), 0, 0) };
            tr.Controls.Add(new Label { Text = "Treatment of the selected scenes:", AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, Theme.S(7), Theme.S(8), 0) });
            cbTreat = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Width = Theme.S(240) };
            cbTreat.Items.AddRange(AutoPilot2.TreatmentLabels.Cast<object>().ToArray());
            tr.Controls.Add(cbTreat);
            lbox.Controls.Add(list); lbox.Controls.Add(tr);
            t.Controls.Add(Card("Scene by scene", lbox));
            var ob = new TableLayoutPanel { AutoSize = true, ColumnCount = 4, BackColor = Theme.Panel };
            Func<string, Label> lab = s => new Label { Text = s, AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, Theme.S(8), Theme.S(8), 0) };
            Func<object[], int, ComboBox> cmb = (items, w) => { var c = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Width = Theme.S(w) }; c.Items.AddRange(items); c.SelectedIndex = 0; return c; };
            cbContainer = cmb(new object[] { "MKV", "MP4" }, 120);
            cbCodec = cmb(new object[] { "Best codec (Smart Encode)", "H.264", "HEVC 10-bit", "AV1 10-bit" }, 240);
            cbMode = cmb(new object[] { "Target VMAF", "Target size (MB)", "Best quality / size (VMAF 95)" }, 240);
            cbEngine = cmb(new object[] { ForgeHq.Name, "Standard" }, 240);      // 4.3: Forge HQ by default
            nuVmaf = new ForgeNum { Minimum = 60, Maximum = 99.5m, Value = 95, DecimalPlaces = 1, Increment = 0.5m, BackColor = Theme.Card, ForeColor = Theme.Text, Width = Theme.S(100) };
            double mb = 700; try { mb = Math.Max(5, new FileInfo(job.Path).Length / 1048576.0 / 2); } catch { }
            nuMB = new ForgeNum { Minimum = 1, Maximum = 10000000, Value = (decimal)Math.Round(mb), Width = Theme.S(100), BackColor = Theme.Card, ForeColor = Theme.Text, Visible = false };
            txtOut = new TextBox { Width = Theme.S(620), BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            ob.Controls.Add(lab("Container"), 0, 0); ob.Controls.Add(cbContainer, 1, 0); ob.Controls.Add(lab("Codec"), 2, 0); ob.Controls.Add(cbCodec, 3, 0);
            ob.Controls.Add(lab("Smart Encode"), 0, 1); ob.Controls.Add(cbMode, 1, 1); ob.Controls.Add(lab("Target"), 2, 1);
            var tv = new FlowLayoutPanel { AutoSize = true, BackColor = Theme.Panel }; tv.Controls.Add(nuVmaf); tv.Controls.Add(nuMB);
            ob.Controls.Add(tv, 3, 1);
            ob.Controls.Add(lab("Engine"), 0, 2); ob.Controls.Add(cbEngine, 1, 2);
            ob.Controls.Add(lab("Output file"), 0, 3); ob.Controls.Add(txtOut, 1, 3); ob.SetColumnSpan(txtOut, 3);
            lblSummary = new Label { AutoSize = true, ForeColor = Theme.Muted, MaximumSize = new Size(cw, 0), Margin = new Padding(0, Theme.S(8), 0, 0), Text = "" };
            var obox = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, BackColor = Theme.Panel }; obox.Controls.Add(ob); obox.Controls.Add(lblSummary);
            t.Controls.Add(Card("Assembly + Smart Encode", obox));
            body.Controls.Add(t);
            Controls.Add(body); Controls.Add(foot);

            cbContainer.SelectedIndexChanged += (s, e) => SetOut();
            cbMode.SelectedIndexChanged += (s, e) => { nuVmaf.Visible = cbMode.SelectedIndex == 0; nuMB.Visible = cbMode.SelectedIndex == 1; };
            // 4.3: Forge HQ encodes at the best quality of the codec (CRF 0): Smart Encode is not used
            cbEngine.SelectedIndexChanged += (s, e) => { cbMode.Enabled = nuVmaf.Enabled = nuMB.Enabled = cbEngine.SelectedIndex == 1; };
            cbMode.Enabled = nuVmaf.Enabled = nuMB.Enabled = cbEngine.SelectedIndex == 1;
            list.SelectedIndexChanged += (s, e) =>
            {
                var sc = list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as ApScene : null;
                if (sc != null) { cbTreat.Tag = "sync"; cbTreat.SelectedIndex = Array.IndexOf(AutoPilot2.Treatments, sc.Treatment); cbTreat.Tag = null; strip.Selected = sc.Index; strip.Invalidate(); }
            };
            cbTreat.SelectedIndexChanged += (s, e) =>
            {
                if (cbTreat.Tag != null || plan == null || cbTreat.SelectedIndex < 0) return;
                string tk = AutoPilot2.Treatments[cbTreat.SelectedIndex];
                foreach (ListViewItem it in list.SelectedItems) { var sc = (ApScene)it.Tag; sc.Treatment = tk; it.SubItems[7].Text = AutoPilot2.TreatmentLabel(tk) + Avail(tk); }
                Refresh2();
            };
            strip.SceneClicked += i => { foreach (ListViewItem it in list.Items) it.Selected = ((ApScene)it.Tag).Index == i; var x = list.Items.Cast<ListViewItem>().FirstOrDefault(it => it.Selected); if (x != null) x.EnsureVisible(); };
            bRun.Click += (s, e) => Run();
            bStop.Click += (s, e) => { if (running) { cancel = true; lblStatus.Text = "Stopping…"; } else Close(); };
            FormClosing += (s, e) => { if (running) { cancel = true; e.Cancel = true; lblStatus.Text = "Stopping… (the window closes when the current step ends)"; } };
            FormClosed += (s, e) => cancel = true;
            SetOut();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        Control Card(string title, Control inner)
        {
            var c = new CardTable { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, BackColor = Theme.Panel, Padding = new Padding(Theme.S(16), Theme.S(12), Theme.S(16), Theme.S(14)), Margin = new Padding(0, 0, 0, Theme.S(14)) };
            c.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            c.Controls.Add(new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI Semibold", 11f), ForeColor = Theme.Text, Margin = new Padding(0, 0, 0, Theme.S(8)) });
            c.Controls.Add(inner);
            return c;
        }

        void SetOut()
        {
            string ext = cbContainer.SelectedIndex == 1 ? ".mp4" : ".mkv";
            string bn = Path.GetFileNameWithoutExtension(job.Path) + " (AutoPilot 2.0)";
            string p = Path.Combine(outDir ?? Path.GetDirectoryName(job.Path), bn + ext);
            for (int k = 2; File.Exists(p) && string.Equals(p, job.Path, StringComparison.OrdinalIgnoreCase) == false && k < 1000 && File.Exists(p); k++) p = Path.Combine(outDir ?? Path.GetDirectoryName(job.Path), bn + " " + k + ext);
            txtOut.Text = p;
        }

        string Avail(string t)
        {
            if (t == "ai-denoise" && !AutoPilot2.AiDenoiseReady(ai)) return "  (not installed: FFmpeg denoise)";
            if (t == "seedvr2" && !AutoPilot2.SeedReady) return "  (not installed: FFmpeg sharpen)";
            return "";
        }

        void UI(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch { } }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            running = true;
            new Thread(() =>
            {
                var p = AutoPilot2.Analyze(job, ai, s => UI(() => lblStatus.Text = s), v => UI(() => bar.Value = (int)(Math.Max(0, Math.Min(1, v)) * 1000)), () => cancel);
                UI(() => { running = false; Show2(p); });
            }) { IsBackground = true }.Start();
        }

        void Show2(ApPlan p)
        {
            if (IsDisposed) return;
            bar.Value = 0;
            if (p == null) { lblStatus.Text = "Stopped."; return; }
            if (p.Error != null) { lblStatus.Text = "AutoPilot 2.0: " + p.Error; return; }
            plan = p;
            list.BeginUpdate(); list.Items.Clear();
            foreach (var sc in p.Scenes)
            {
                var it = new ListViewItem(new[] { sc.Index.ToString(), FmtT(sc.Start), FmtT(sc.End), N(sc.Noise), N(sc.Blur), N(sc.Block),
                                                  AutoPilot2.KindLabel(sc.Kind) + (sc.Level >= 2 ? " (strong)" : ""), AutoPilot2.TreatmentLabel(sc.Treatment) + Avail(sc.Treatment) }) { Tag = sc };
                it.ForeColor = KindColors[Math.Max(0, Array.IndexOf(new[] { "clean", "noisy", "blurry", "compressed" }, sc.Kind))];
                list.Items.Add(it);
            }
            list.EndUpdate();
            strip.Plan = p; strip.Invalidate();
            Refresh2();
            lblStatus.Text = p.Scenes.Count + " scene" + (p.Scenes.Count > 1 ? "s" : "") + " found. Check the plan, change a treatment if you want, then Process the video.";
            bRun.Enabled = true; bStop.Text = "Close";
        }

        void Refresh2()
        {
            if (plan == null) return;
            flow.Plan = plan; flow.Invalidate();
            int ai = plan.Scenes.Count(s => s.Treatment == "ai-denoise" || s.Treatment == "seedvr2");
            lblSummary.Text = AutoPilot2.Summary(plan) + ".  The scenes are put back together frame-exactly in one pass (lossless), then Smart Encode measures the codecs on samples of the result" +
                              " and writes the final file. " + (ai > 0 ? ai + " scene(s) use an AI engine (NVIDIA GPU)." : "No AI engine is needed for this video.") +
                              " The temporary lossless copy needs about " + SmartEncode.Size((long)(plan.W * (double)plan.H * plan.TotalFrames * 0.9)) + " of free space in the temp folder.";
            strip.Invalidate();
        }

        static string N(double v) { return double.IsNaN(v) ? "—" : v.ToString("0.00", CultureInfo.InvariantCulture); }
        static string FmtT(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss\.f"); }

        void Run()
        {
            if (plan == null || running) return;
            string outp = txtOut.Text.Trim();
            if (outp.Length == 0) return;
            if (string.Equals(Path.GetFullPath(outp), Path.GetFullPath(job.Path), StringComparison.OrdinalIgnoreCase)) { lblStatus.Text = "The output file cannot be the source file."; return; }
            var o = new ApOptions { Output = outp, Preset = preset, Ai = ai };
            o.Smart = new SmartSettings { Mode = cbMode.SelectedIndex == 0 ? 1 : cbMode.SelectedIndex == 1 ? 2 : 3, Vmaf = (double)nuVmaf.Value, SizeMB = (double)nuMB.Value, AllCodecs = true,
                                          Hq = cbEngine.SelectedIndex == 0 };
            o.Codec = new[] { "auto", "h264", "h265", "av1" }[Math.Max(0, cbCodec.SelectedIndex)];
            cancel = false; running = true; bRun.Enabled = false; bStop.Text = "Stop";
            var sw = System.Diagnostics.Stopwatch.StartNew();
            mainLog("✦ Forge AutoPilot 2.0: " + Path.GetFileName(job.Path) + " — " + AutoPilot2.Summary(plan), Theme.Accent1);
            new Thread(() =>
            {
                string err;
                int code = AutoPilot2.Process(plan, job, o, l => { UI(() => lblStatus.Text = l.Trim()); mainLog("   " + l.Trim(), Theme.Muted); },
                                              v => UI(() => bar.Value = (int)(Math.Max(0, Math.Min(1, v)) * 1000)), () => cancel, out err);
                UI(() =>
                {
                    running = false; bRun.Enabled = true; bStop.Text = "Close";
                    if (code == 0)
                    {
                        string size = ""; try { size = " (" + SmartEncode.Size(new FileInfo(outp).Length) + ")"; } catch { }
                        lblStatus.Text = "Done in " + FmtT(sw.Elapsed.TotalSeconds) + ": " + outp + size;
                        mainLog("✓ AutoPilot 2.0 done: " + outp + size, Theme.Success);
                    }
                    else { lblStatus.Text = err ?? "Stopped."; mainLog("✗ AutoPilot 2.0: " + (err ?? "stopped"), Theme.Error); }
                    if (cancel && code != 0 && !Visible) Close();
                });
            }) { IsBackground = true }.Start();
        }

        /// Timeline: one block per scene, coloured by its diagnosis.
        class SceneStrip : Control
        {
            public ApPlan Plan; public int Selected = -1;
            public event Action<int> SceneClicked;
            public SceneStrip() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; Cursor = Cursors.Hand; }
            int At(int x) { if (Plan == null || Plan.TotalFrames <= 0) return -1; int f = (int)((double)x / Width * Plan.TotalFrames); var s = Plan.Scenes.FirstOrDefault(sc => f >= sc.F0 && f <= sc.F1); return s != null ? s.Index : -1; }
            protected override void OnMouseClick(MouseEventArgs e) { int i = At(e.X); if (i > 0 && SceneClicked != null) { Selected = i; SceneClicked(i); Invalidate(); } base.OnMouseClick(e); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(BackColor);
                int h = Height - Theme.S(22);
                if (Plan == null) { using (var b = new SolidBrush(Theme.Card)) g.FillRectangle(b, 0, 0, Width, h); return; }
                foreach (var sc in Plan.Scenes)
                {
                    float x0 = (float)sc.F0 / Plan.TotalFrames * Width, x1 = (float)(sc.F1 + 1) / Plan.TotalFrames * Width;
                    var c = KindColors[Math.Max(0, Array.IndexOf(new[] { "clean", "noisy", "blurry", "compressed" }, sc.Kind))];
                    using (var b = new SolidBrush(sc.Treatment == "none" ? Color.FromArgb(90, c) : c)) g.FillRectangle(b, x0, 0, Math.Max(1, x1 - x0 - 1), h);
                    if (sc.Index == Selected) using (var p = new Pen(Color.White, 2)) g.DrawRectangle(p, x0 + 1, 1, Math.Max(2, x1 - x0 - 3), h - 2);
                }
                using (var f = new Font("Segoe UI", 8.5f))
                {
                    int x = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        using (var b = new SolidBrush(KindColors[i])) g.FillRectangle(b, x, h + Theme.S(8), Theme.S(10), Theme.S(10));
                        string t = AutoPilot2.KindLabels[i]; TextRenderer.DrawText(g, t, f, new Point(x + Theme.S(14), h + Theme.S(5)), Theme.Muted);
                        x += Theme.S(14) + TextRenderer.MeasureText(t, f).Width + Theme.S(18);
                    }
                    TextRenderer.DrawText(g, "faded = no filter", f, new Point(x, h + Theme.S(5)), Theme.Muted);
                }
            }
        }

        /// The plan as boxes: source → analysis → one box per diagnosis with its treatment → assembly + Smart Encode → final video.
        class FlowPanel : Control
        {
            public ApPlan Plan;
            public FlowPanel() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; }
            void Box(Graphics g, RectangleF r, Color border, Color fill, string a, string b, Font fa, Font fb)
            {
                using (var p = Theme.Round(r, Theme.S(10))) { using (var br = new SolidBrush(fill)) g.FillPath(br, p); using (var pen = new Pen(border, 2f)) g.DrawPath(pen, p); }
                var ra = new Rectangle((int)r.X, (int)r.Y + (b == null ? 0 : Theme.S(4)), (int)r.Width, (int)(b == null ? r.Height : r.Height / 2));
                TextRenderer.DrawText(g, a, fa, ra, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                if (b != null) TextRenderer.DrawText(g, b, fb, new Rectangle((int)r.X + 4, (int)(r.Y + r.Height / 2) - Theme.S(4), (int)r.Width - 8, (int)r.Height / 2), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
                if (Plan == null) return;
                var groups = Plan.Scenes.GroupBy(s => s.Kind + "|" + s.Treatment).OrderBy(gr => Array.IndexOf(new[] { "noisy", "blurry", "compressed", "clean" }, gr.First().Kind)).ToList();
                int n = Math.Max(1, groups.Count);
                float W = Width, bh = Theme.S(44), gap = Theme.S(12);
                using (var fa = new Font("Segoe UI Semibold", 10f)) using (var fb = new Font("Segoe UI", 9f)) using (var line = new Pen(Theme.Muted, 1.5f))
                {
                    var top = new RectangleF(W / 2 - Theme.S(200), 0, Theme.S(400), bh);
                    Box(g, top, Theme.Cyan, Color.FromArgb(22, 34, 58), "Source video  →  scene analysis", Plan.Scenes.Count + " scenes, " + Plan.TotalFrames + " frames", fa, fb);
                    float bw = Math.Min(Theme.S(250), (W - gap * (n - 1)) / n), total = n * bw + (n - 1) * gap, x0 = (W - total) / 2, y1 = bh + Theme.S(36), y2 = y1 + bh + Theme.S(24);
                    float yb = bh + Theme.S(18);
                    g.DrawLine(line, W / 2, bh, W / 2, yb);
                    g.DrawLine(line, x0 + bw / 2, yb, x0 + total - bw / 2, yb);
                    for (int i = 0; i < groups.Count; i++)
                    {
                        var s0 = groups[i].First(); int ki = Array.IndexOf(new[] { "clean", "noisy", "blurry", "compressed" }, s0.Kind);
                        var c = AutoPilot2Form.KindColors[Math.Max(0, ki)];
                        float x = x0 + i * (bw + gap);
                        g.DrawLine(line, x + bw / 2, yb, x + bw / 2, y1);
                        Box(g, new RectangleF(x, y1, bw, bh), c, Color.FromArgb(40, c), groups[i].Count() + " scene" + (groups[i].Count() > 1 ? "s" : ""), AutoPilot2.KindLabel(s0.Kind), fa, fb);
                        g.DrawLine(line, x + bw / 2, y1 + bh, x + bw / 2, y2);
                        Box(g, new RectangleF(x, y2, bw, bh * 0.8f), Theme.Border, Theme.Card, AutoPilot2.TreatmentLabel(s0.Treatment), null, fa, fb);
                        g.DrawLine(line, x + bw / 2, y2 + bh * 0.8f, x + bw / 2, y2 + bh * 0.8f + Theme.S(14));
                    }
                    float ya = y2 + bh * 0.8f + Theme.S(14);
                    g.DrawLine(line, x0 + bw / 2, ya, x0 + total - bw / 2, ya);
                    g.DrawLine(line, W / 2, ya, W / 2, ya + Theme.S(14));
                    Box(g, new RectangleF(W / 2 - Theme.S(200), ya + Theme.S(14), Theme.S(400), bh), Theme.Cyan, Color.FromArgb(22, 34, 58), "Assembly + Smart Encode  →  final video", "only the scenes that need it are processed", fa, fb);
                }
            }
        }
    }
}
