using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.2 — Forge Encoding Lab: codec comparison at a VMAF or size target on representative samples, optimal quality value
    /// per codec, rate / quality curves, CPU / GPU speed, grain analysis, quality per part of the video, compression defect map
    /// and an HTML comparison report. Measured on the user's own video (nothing is simulated).
    public class EncodingLabForm : Form
    {
        public SmartSettings Target = new SmartSettings { Mode = 1 };
        readonly Job job;
        readonly ComboBox cbMode, cbPreset, cbSize, cbSamples, cbMap;
        readonly NumericUpDown nuVmaf, nuMB, nuAudio;
        readonly Label lblVal, lblStatus;
        readonly LabRunProgress progress;
        readonly FlowLayoutPanel codecBox;
        readonly FlatBtn bRun, bStop, bReport, diagnosticZip;LabDiagnostics diagnostics;
        readonly Panel results;
        readonly StatTiles tiles;
        readonly CodecBars bars;
        readonly CurveChart curves, frameChart;
        readonly ListView table;
        readonly Label lblGrain, lblParts, lblMap, lblSourceRate;
        LabSourceRate sourceRate;
        double referenceScore=double.NaN;
        readonly PictureBox mapPic;
        readonly List<CheckBox> codecChecks = new List<CheckBox>();
        SmartEncode.Session session;
        List<SmartEncode.Result> res = new List<SmartEncode.Result>();
        SmartEncode.Result best;
        double grain = -1, grainMax = double.NaN;
        long srcBytes;
        double measuredAudio; string measuredPreset, measuredSize;
        volatile bool cancel;
        Thread worker;
        readonly Dictionary<string, string> maps = new Dictionary<string, string>();

        public static readonly Color[] Palette = { Color.FromArgb(77, 148, 255), Color.FromArgb(52, 211, 153), Color.FromArgb(251, 191, 36), Color.FromArgb(232, 121, 249), Color.FromArgb(248, 113, 113), Color.FromArgb(45, 212, 191), Color.FromArgb(163, 163, 255) };

        public EncodingLabForm(Job job, int preset)
        {
            this.job = job;
            if (!job.Probed) Runner.Probe(job);
            try { srcBytes = new FileInfo(job.Path).Length; } catch { }
            Text = "FFmpeg Forge Lite" + " — Forge Encoding Lab";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(1180), Theme.S(860));
            MinimumSize = new Size(Theme.S(900), Theme.S(600));


            // ---- left: settings
            var left = new Panel { Dock = DockStyle.Left, Width = Theme.S(320), BackColor = Theme.Panel, Padding = new Padding(Theme.S(16)), AutoScroll = true };
            var lt = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, BackColor = Theme.Panel };
            lt.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Func<string, Label> cap = t => new Label { Text = t, AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, Theme.S(10), 0, Theme.S(2)) };
            Func<object[], ComboBox> combo = items => { var c = new DarkCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Dock = DockStyle.Top, Width = Theme.S(280) }; c.Items.AddRange(items); c.SelectedIndex = 0; return c; };
            Func<decimal, decimal, decimal, int, NumericUpDown> num = (a, b, v, d) => new DarkNumeric { Minimum = a, Maximum = b, Value = v, DecimalPlaces = d, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Width = Theme.S(280) };
            lt.Controls.Add(new Label { Text = "Encoding Lab", AutoSize = true, Font = new Font("Segoe UI Semibold", 15f), ForeColor = Theme.Text });
            lt.Controls.Add(new Label { Text = Path.GetFileName(job.Path) + "\n" + job.Width + " × " + job.Height + "  ·  " + FmtTime(job.Duration) + "  ·  " + (job.VideoCodec ?? "?").ToUpperInvariant() + "  ·  " + SmartEncode.Size(srcBytes), AutoSize = true, MaximumSize = new Size(Theme.S(285), 0), ForeColor = Theme.Muted, Margin = new Padding(0, Theme.S(4), 0, Theme.S(6)) });
            lt.Controls.Add(cap("Target"));
            cbMode = combo(new object[] { LabVmafV1.Metric(job) + " target", "File size", "Best quality / size (" + LabVmafV1.Metric(job) + " 95)" });
            lt.Controls.Add(cbMode);
            lblVal = cap("VMAF target");
            lt.Controls.Add(lblVal);
            nuVmaf = num(60, 99.5m, 95, 1); nuVmaf.Increment = 0.5m;
            nuMB = num(1, 10000000, Math.Max(1, Math.Min(10000000, (decimal)Math.Round(srcBytes / 1048576.0 / 3))), 0);
            lt.Controls.Add(nuVmaf); lt.Controls.Add(nuMB);
            lt.Controls.Add(cap("Audio bitrate counted in the size (kb/s)"));
            nuAudio = num(0, 2000, job.HasAudio ? 160 : 0, 0);
            lt.Controls.Add(nuAudio);
            lt.Controls.Add(cap("Encoding speed (also used for the tests)"));
            cbPreset = combo(new object[] { "Ultra fast", "Very fast", "Fast", "Medium", "Slow (better)", "Very slow (best)" });
            cbPreset.SelectedIndex = Math.Max(0, Math.Min(5, preset));
            lt.Controls.Add(cbPreset);
            lt.Controls.Add(cap("Output size"));
            cbSize = combo(new object[] { "Same as the source", "1080p (height 1080)", "720p (height 720)", "2160p (height 2160)" });
            lt.Controls.Add(cbSize);
            lt.Controls.Add(cap("Samples"));
            cbSamples = combo(new object[] { "Automatic (3 to 10 × 2 s)", "3 × 2 s (fast)", "5 × 2 s", "8 × 2 s", "12 × 2 s (precise)" });
            lt.Controls.Add(cbSamples);
            lt.Controls.Add(cap("Codecs to compare"));
            codecBox = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, BackColor = Theme.Panel };
            foreach (var c in SmartEncode.All)
            {
                bool ok = (!job.IsHdr || (c.Key != "h264" && c.Key != "nvh264")) && SmartEncode.Usable(c);
                var cb = new CheckBox { Text = c.Label + (ok ? "" : "  (not available)"), Tag = c, AutoSize = true, ForeColor = ok ? Theme.Text : Theme.Muted, Enabled = ok, Checked = ok && (c.Key == "h264" || c.Key == "h265" || c.Key == "av1" || c.Key == "vvc" || c.Gpu) };
                codecChecks.Add(cb); codecBox.Controls.Add(cb);
            }
            lt.Controls.Add(codecBox);
            lt.Controls.Add(new Label { Text = "Score: " + LabVmafV1.Metric(job) + (LabVmafV1.ToolPath != null ? " (native VMAF v1; no HDR-to-SDR conversion)" : (SmartEncode.HasVmaf ? " (libvmaf v0.6.1)" : " (SSIM × 100)")) + ".", AutoSize = true, MaximumSize = new Size(Theme.S(285), 0), ForeColor = SmartEncode.HasVmaf ? Theme.Muted : Theme.Accent1, Margin = new Padding(0, Theme.S(10), 0, 0) });
            var external = new FlatBtn("Compare external output…") { Width = Theme.S(280), Height = Theme.S(34), Margin = new Padding(0,Theme.S(12),0,0) };
            external.Click += (s,e) => { if (worker != null && worker.IsAlive) return; using (var f = new LabExternalForm(job)) { f.Icon = Icon; f.ShowDialog(this); } };
            lt.Controls.Add(external);
            var matrix = new FlatBtn("Batch / parameter experiments…") { Width = Theme.S(280), Height = Theme.S(34), Margin = new Padding(0,Theme.S(6),0,0) };
            matrix.Click += (s,e) => { if (worker != null && worker.IsAlive) return; using (var f = new LabMatrixForm(job)) { f.Icon = Icon; f.ShowDialog(this); } };
            lt.Controls.Add(matrix);
            var benchmark=new FlatBtn("VMAF Benchmark…"){Width=Theme.S(280),Height=Theme.S(34),Margin=new Padding(0,Theme.S(6),0,0)};
            benchmark.Click+=(s,e)=>{if(worker!=null&&worker.IsAlive)return;using(var f=new LabBenchmarkForm(job)){f.Icon=Icon;f.ShowDialog(this);}};
            lt.Controls.Add(benchmark);
            diagnosticZip=new FlatBtn("Diagnostic ZIP…"){Width=Theme.S(280),Height=Theme.S(34),Enabled=false};
            diagnosticZip.Click+=(s,e)=>{if(diagnostics!=null)diagnostics.ExportDialog(this);};lt.Controls.Add(diagnosticZip);
            var labWorkspace = new FlatBtn("LAB temporary folder…") { Width = Theme.S(280), Height = Theme.S(34), Margin = new Padding(0, Theme.S(6), 0, 0) };
            labWorkspace.Click += (s,e) => { try { if (LabWorkspaceSettings.BrowseTempRoot(this)) lblStatus.Text = "LAB working folder: " + LabWorkspaceSettings.TempRoot; } catch (Exception ex) { lblStatus.Text = ex.Message; } };
            lt.Controls.Add(labWorkspace);
            left.Controls.Add(lt);

            // ---- bottom bar
            var foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(64), BackColor = Theme.Side, Padding = new Padding(Theme.S(16), Theme.S(12), Theme.S(16), Theme.S(12)) };
            bRun = new FlatBtn("Analyse") { Dock = DockStyle.Left, Width = Theme.S(150), Primary = true };
            bStop = new FlatBtn("Stop") { Dock = DockStyle.Left, Width = Theme.S(100), Enabled = false };
            bReport = new FlatBtn("Save report…") { Dock = DockStyle.Right, Width = Theme.S(150), Enabled = false };
            lblStatus = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(Theme.S(12), 0, 0, 0), Text = "Choose the target and the codecs, then Analyse." };
            foot.Controls.Add(lblStatus); foot.Controls.Add(new Panel { Dock = DockStyle.Left, Width = Theme.S(8), BackColor = Theme.Side }); foot.Controls.Add(bStop);
            foot.Controls.Add(new Panel { Dock = DockStyle.Left, Width = Theme.S(8), BackColor = Theme.Side }); foot.Controls.Add(bRun);
            foot.Controls.Add(bReport);
            bRun.SendToBack();

            // ---- results
            results = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Bg, Padding = new Padding(Theme.S(18)) };
            var rt = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, BackColor = Theme.Bg };
            rt.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            int cw = Theme.S(800);
            tiles = new StatTiles { Width = cw, Height = Theme.S(96), Dock = DockStyle.Top };
            var summary = new TableLayoutPanel { AutoSize=true, ColumnCount=1, Dock=DockStyle.Top, BackColor=Theme.Panel };
            summary.Controls.Add(tiles);
            lblSourceRate = new Label { AutoSize=true, MaximumSize=new Size(cw,0), ForeColor=Theme.Muted, Text="Source packet baseline appears after analysis." };
            summary.Controls.Add(lblSourceRate);
            rt.Controls.Add(Card("Encoding Lab", summary, cw));
            bars = new CodecBars { Width = cw, Height = Theme.S(60), Dock = DockStyle.Top };
            rt.Controls.Add(Card("Codec comparison (estimated size of the video stream · score)", bars, cw));
            curves = new CurveChart { Width = cw, Height = Theme.S(300), Dock = DockStyle.Top, XLabel = "kb/s", YLabel = LabVmafV1.Metric(job), LogX = true };
            rt.Controls.Add(Card("Rate / quality curves (every measured point)", curves, cw));
            table = new DarkList { View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Width = cw, Height = Theme.S(170), Dock = DockStyle.Top };
            foreach (var h in new[] { "Codec|200", "Type|56", "Setting|90", "Score|70", "Bitrate|90", "Estimated size|110", "Speed (fps)|90", "Target|80" }) { var p = h.Split('|'); table.Columns.Add(p[0], Theme.S(int.Parse(p[1]))); }
            table.SmallImageList.ImageSize = new Size(1, Theme.S(22));
            table.Height = Theme.S(208);
            table.DrawColumnHeader += (sender, e) =>
            {
                using (var brush = new SolidBrush(Theme.Card)) e.Graphics.FillRectangle(brush, e.Bounds);
                using (var pen = new Pen(Theme.Border)) e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                var bounds = e.Bounds; bounds.X += Theme.S(4); bounds.Width -= Theme.S(6);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, table.Font, bounds, Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
            table.DrawItem += (sender, e) => { };
            table.DrawSubItem += (sender, e) =>
            {
                var bg = e.Item.Selected ? Theme.Selection : (e.ItemIndex % 2 == 0 ? Theme.Panel : Theme.Card);
                using (var brush = new SolidBrush(bg)) e.Graphics.FillRectangle(brush, e.Bounds);
                var bounds = e.Bounds; bounds.X += Theme.S(4); bounds.Width -= Theme.S(6);
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, table.Font, bounds, e.Item.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
            table.SizeChanged += (sender, e) => FitColumns();
            rt.Controls.Add(Card("CPU / GPU comparison (speed measured on the samples)", table, cw));
            lblGrain = new Label { AutoSize = true, MaximumSize = new Size(cw, 0), ForeColor = Theme.Text, Text = "—" };
            rt.Controls.Add(Card("Grain analysis", lblGrain, cw));
            var partsBox = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Top, BackColor = Theme.Panel };
            lblParts = new Label { AutoSize = true, MaximumSize = new Size(cw, 0), ForeColor = Theme.Text, Text = "—" };
            frameChart = new CurveChart { Width = cw, Height = Theme.S(200), XLabel = "frame of the samples", YLabel = LabVmafV1.Metric(job), Lines = true };
            partsBox.Controls.Add(lblParts); partsBox.Controls.Add(frameChart);
            rt.Controls.Add(Card("Quality across the video (each sample is a different part)", partsBox, cw));
            var mapBox = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Top, BackColor = Theme.Panel };
            cbMap = new DarkCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Width = Theme.S(560) };
            lblMap = new Label { AutoSize = true, MaximumSize = new Size(cw, 0), ForeColor = Theme.Muted, Text = job.IsHdr ? "HDR preview is tone-mapped for display only (left); native luma code-value difference (right). Blue = low, red = high. Scores remain native HDR." : "After the analysis: the weakest frame of each codec, the encoded picture (left) and the difference with the source (right, blue = none, red = strong).", Margin = new Padding(0, Theme.S(4), 0, Theme.S(4)) };
            mapPic = new PictureBox { Width = cw, Height = Theme.S(250), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Card };
            mapBox.Controls.Add(cbMap); mapBox.Controls.Add(lblMap); mapBox.Controls.Add(mapPic);
            rt.Controls.Add(Card("Compression defect map", mapBox, cw));
            results.Controls.Add(rt);

            progress=new LabRunProgress();Controls.Add(results); Controls.Add(left); Controls.Add(progress); Controls.Add(foot);
            cbMode.SelectedIndexChanged += (s, e) => SyncMode();
            bRun.Click += (s, e) => Start();
            bStop.Click += (s, e) => { cancel = true; lblStatus.Text = "Stopping…"; };
            bReport.Click += (s, e) => SaveReport();
            cbMap.SelectedIndexChanged += (s, e) => ShowMap();
            results.Resize += (s, e) => FitWidth(rt);
            FormClosing += (s, e) => { if (worker != null && worker.IsAlive) { cancel = true; e.Cancel = true; lblStatus.Text = "Stopping… close again when finished."; } };
            FormClosed += (s, e) => { cancel = true; if (session != null) session.Cleanup(); foreach (var f in maps.Values) try { File.Delete(f); } catch { } };
            SyncMode();
            FitColumns();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this); }

        static string FmtTime(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss"); }

        Control Card(string title, Control body, int w)
        {
            var c = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, BackColor = Theme.Panel, Padding = new Padding(Theme.S(16), Theme.S(12), Theme.S(16), Theme.S(14)), Margin = new Padding(0, 0, 0, Theme.S(14)), Dock = DockStyle.Top };
            c.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            c.Controls.Add(new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI Semibold", 11f), ForeColor = Theme.Text, Margin = new Padding(0, 0, 0, Theme.S(8)) });
            c.Controls.Add(body);
            return c;
        }

        void FitWidth(Control rt)
        {
            int w = Math.Max(Theme.S(500), results.ClientSize.Width - Theme.S(36) - Theme.S(32) - SystemInformation.VerticalScrollBarWidth);
            foreach (var c in new Control[] { tiles, bars, curves, table, frameChart, mapPic }) c.Width = w;
            lblGrain.MaximumSize = lblParts.MaximumSize = lblMap.MaximumSize = lblSourceRate.MaximumSize = new Size(w, 0);
        }

        void FitColumns()
        {
            int[] minimum = { 185, 48, 76, 60, 84, 102, 78, 72 };
            int total = minimum.Sum(x => Theme.S(x));
            int extra = Math.Max(0, table.ClientSize.Width - total - 2);
            for (int i = 0; i < minimum.Length; i++)
                table.Columns[i].Width = Theme.S(minimum[i]) + (i == 0 ? extra : 0);
        }

        void SyncMode()
        {
            int m = cbMode.SelectedIndex;
            nuVmaf.Visible = m == 0; nuMB.Visible = m == 1; lblVal.Visible = m != 2;
            lblVal.Text = m == 1 ? "Target size of the whole file (MB)" : LabVmafV1.Metric(job) + " target";
        }

        SmartSettings Settings()
        {
            int m = cbMode.SelectedIndex;
            return new SmartSettings { Mode = m == 0 ? 1 : m == 1 ? 2 : 3, Vmaf = (double)nuVmaf.Value, SizeMB = (double)nuMB.Value };
        }

        void UI(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch { } }

        void Start()
        {
            var codecs = codecChecks.Where(c => c.Checked && c.Enabled).Select(c => (SmartEncode.Codec)c.Tag).ToList();
            if (codecs.Count == 0) { lblStatus.Text = "Tick at least one codec."; return; }
            Target = Settings();
            var t = Target;
            int preset = cbPreset.SelectedIndex;
            int sizeIdx = cbSize.SelectedIndex;
            int samples = new[] { 0, 3, 5, 8, 12 }[Math.Max(0, cbSamples.SelectedIndex)];
            double audio = measuredAudio = (double)nuAudio.Value; measuredPreset = cbPreset.Text; measuredSize = cbSize.Text;
            cancel = false;progress.Start(codecs.Count);
            cbMode.Enabled = cbPreset.Enabled = cbSize.Enabled = cbSamples.Enabled = nuVmaf.Enabled = nuMB.Enabled = nuAudio.Enabled = codecBox.Enabled = false;
            bRun.Enabled = bReport.Enabled = diagnosticZip.Enabled = false; bStop.Enabled = true;
            res = new List<SmartEncode.Result>(); best = null; sourceRate=null; referenceScore=double.NaN; lblSourceRate.Text="Reading source bitrate…"; grain = -1; grainMax = double.NaN; lblGrain.Text = lblParts.Text = "—"; frameChart.Series.Clear(); frameChart.Invalidate();
            if (session != null) { session.Cleanup(); session = null; }
            foreach (var f in maps.Values) try { File.Delete(f); } catch { }
            maps.Clear(); cbMap.Items.Clear(); if (mapPic.Image != null) mapPic.Image.Dispose(); mapPic.Image = null;
            Redraw();
            worker = new Thread(() =>
            {
                string err = null;
                try{using(var diag=new LabDiagnostics("analysis")){diagnostics=diag;diag.Log("Source "+job.Path+"; codecs "+string.Join(",",codecs.Select(c=>c.Key))+"; preset "+preset+"; samples "+samples+"; size index "+sizeIdx+"; audio "+audio);diag.Xml("settings.xml",t);
                try
                {
                    int th = new[] { 0, 1080, 720, 2160 }[sizeIdx];
                    string vf = th > 0 && th != job.Height ? "scale=-2:" + th + ":flags=lanczos" : null;
                    var wins = SmartEncode.PlanWindows(0, job.Duration, samples, 2.0);
                    if (wins.Count == 0) wins.Add(new[] { 0.0, Math.Max(1, job.Duration) });
                    var s = SmartEncode.SamplesFromSource(job, wins, vf, m => {diag.Log(m);UI(() => lblStatus.Text = m);}, () => cancel, out err);
                    session = s;s.Progress=m=>{diag.Log(m);UI(()=>lblStatus.Text=m);};
                    if (err != null) { UI(() => Done(err)); return; }
                    UI(() => lblStatus.Text = "Reading source packet baseline…");
                    sourceRate=LabSourceRate.Read(s,()=>cancel);
                    UI(()=>{lblSourceRate.Text=sourceRate.Describe();Redraw();});
                    if(cancel){UI(()=>Done("Stopped."));return;}
                    UI(() => lblStatus.Text = "Measuring original reference against itself…");
                    string selfError;
                    referenceScore = SmartEncode.Score(s,Path.GetFileName(s.Ref),"reference-self",null,()=>cancel,out selfError);
                    if(double.IsNaN(referenceScore)){UI(()=>Done("Reference self-test failed: "+selfError));return;}
                    UI(Redraw);
                    UI(() => lblStatus.Text = "Grain analysis…");
                    if (!job.IsHdr) grain = LabGrain.NoiseOf(s.Ref, s.W, s.H, () => cancel, out grainMax);
                    if (double.IsNaN(grain)) grain = -1;
                    double budget = SmartEncode.VideoBudgetKbps(t.SizeMB, s.FullSeconds, audio);
                    int completed=0;
                    foreach (var c in codecs)
                    {
                        if (cancel) break;
                        var r = SmartEncode.Search(s, c, t, budget, preset, "mkv", m => {diag.Log(m);UI(() => lblStatus.Text = m);}, () => cancel);
                        lock (res) res.Add(r);
                        if (r.Best != null) MakeMap(r);
                        int n=++completed;UI(()=>{if(!cancel)progress.Update(n,codecs.Count);Redraw();});
                    }
                    lock (res) best = SmartEncode.Pick(res, t);
                    UI(() => Done(cancel ? "Stopped." : null));
                }
                catch (Exception ex) { diag.Log(ex.ToString());UI(() => Done(ex.Message)); }
                finally{diag.Log(cancel?"Stopped.":err??"Analysis ended.");}}
                }finally{UI(()=>{try{diagnostics.Write("report.html",Report(false));}catch(Exception ex){diagnostics.Log(ex.Message);}diagnosticZip.Enabled=true;});}
            }) { IsBackground = true };
            worker.Start();
        }

        void Done(string err)
        {
            progress.Finish(err==null);
            bRun.Enabled = true; bStop.Enabled = false;
            cbMode.Enabled = cbPreset.Enabled = cbSize.Enabled = cbSamples.Enabled = nuVmaf.Enabled = nuMB.Enabled = nuAudio.Enabled = codecBox.Enabled = true;
            Redraw();
            bReport.Enabled = res.Any(r => r.Best != null);
            if (err != null) lblStatus.Text = err;
            else if (best != null) lblStatus.Text = Decision(best) + " Measured: " + best.Codec.Short + " " + best.Codec.Param + " " + best.Q + " · " + best.Score.ToString("0.0", CultureInfo.InvariantCulture) + " · " + SmartEncode.Size(best.PredictedBytes + AudioBytes());
            else lblStatus.Text = "No codec could be measured.";
        }

        string BaselineText(SmartEncode.Result r)
        {
            string text=sourceRate==null?"":sourceRate.Describe();
            if(!double.IsNaN(referenceScore)){
                text+=" Reference vs itself: "+referenceScore.ToString("0.00",CultureInfo.InvariantCulture)+".";
                if(Target.Mode!=2&&referenceScore<Target.Target)text+=" Reference self-score is below the selected target; absolute model score may include existing defects. Target unchanged.";
            }
            if(r!=null)text+=" "+Decision(r);
            return text;
        }
        bool Saving(SmartEncode.Result r){return SmartEncode.StorageBenefit(r,AudioBytes(),srcBytes);}
        string Decision(SmartEncode.Result r)
        {
            if(r==null)return "No valid measurement.";
            bool larger=srcBytes>0&&r.PredictedBytes+AudioBytes()>=srcBytes;
            if(!r.Reached&&larger)return "Target missed; no estimated storage saving. Keep source for archiving.";
            if(!r.Reached)return "Target missed; no quality-qualified recommendation.";
            if(larger)return "Target reached, but estimated output is not smaller. Keep source for archiving.";
            return "Target reached with estimated storage saving.";
        }
        long AudioBytes() { return session == null ? 0 : (long)(measuredAudio * 1000 / 8 * session.FullSeconds); }

        /// The weakest frame of a result: encoded picture | difference with the source as a heat map.
        void MakeMap(SmartEncode.Result r)
        {
            try
            {
                var fr = r.Best.Frames;
                if (fr.Count == 0 || r.Best.File == null || !File.Exists(r.Best.File)) return;
                int i = 0; for (int k = 1; k < fr.Count; k++) if (fr[k] < fr[i]) i = k;
                string png = "map_" + r.Codec.Key + ".png";
                string path = Path.Combine(session.Dir, png);
                string t;
                if (LabDefectMap.Build(session,r.Best.File,i,path,()=>cancel,out t))
                {
                    string keep = Path.Combine(LabWorkspaceSettings.PrepareTempRoot(null), "FFmpegForge-labmap-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png");
                    File.Copy(path, keep, true);
                    double at = FrameTime(i);
                    lock (maps) maps[r.Codec.Key] = keep;
                    UI(() =>
                    {
                        cbMap.Items.Add(new MapItem { Key = r.Codec.Key, Text = r.Codec.Label + " — weakest frame: " + LabVmafV1.Metric(job) + " " + fr[i].ToString("0.0", CultureInfo.InvariantCulture) + " at " + FmtTime(at) });
                        if (cbMap.SelectedIndex < 0) cbMap.SelectedIndex = 0;
                    });
                }
            }
            catch { }
        }

        class MapItem { public string Key, Text; public override string ToString() { return Text; } }

        /// Source time of a frame of the joined samples.
        double FrameTime(int frame)
        {
            if (session == null) return 0;
            int acc = 0;
            for (int k = 0; k < session.WindowFrames.Count && k < session.Windows.Count; k++)
            {
                if (frame < acc + session.WindowFrames[k]) return session.Windows[k][0] + (session.PartTimelines[k][frame-acc] - session.PartTimelines[k][0]);
                acc += session.WindowFrames[k];
            }
            return 0;
        }

        void ShowMap()
        {
            var it = cbMap.SelectedItem as MapItem;
            string f;
            bool found; lock (maps) found = maps.TryGetValue(it == null ? "" : it.Key, out f);
            if (!found || !File.Exists(f)) { if (mapPic.Image != null) mapPic.Image.Dispose(); mapPic.Image = null; return; }
            try { using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read)) { var ms = new MemoryStream(); fs.CopyTo(ms); ms.Position = 0; using (ms) using (var img = Image.FromStream(ms)) { if (mapPic.Image != null) mapPic.Image.Dispose(); mapPic.Image = new Bitmap(img); } } } catch { }
        }

        void Redraw()
        {
            List<SmartEncode.Result> list; lock (res) list = res.Where(r => r.Best != null).ToList();
            var pick = best ?? SmartEncode.Pick(list, Target);
            string metric = session == null ? LabVmafV1.Metric(job) : session.Metric;
            if(sourceRate!=null)lblSourceRate.Text=BaselineText(pick);
            tiles.Items = new List<string[]> {
                new[] { "Source", SmartEncode.Size(srcBytes), "" },
                new[] { "Estimated output", pick != null ? SmartEncode.Size(pick.PredictedBytes + AudioBytes()) : "—", Saving(pick) ? "good" : "" },
                new[] { metric, pick != null ? pick.Score.ToString("0.0", CultureInfo.InvariantCulture) : "—", "" },
                new[] { "Best measured", pick != null ? pick.Codec.Short + " · " + pick.Codec.Param + " " + pick.Q : "—", "" } };
            tiles.Invalidate();
            bars.Rows = list.Select(r => new CodecBars.Row { Label = r.Codec.Short, Bytes = r.PredictedBytes, Score = r.Score, Best = r == pick && Saving(r), Missed = !r.Reached }).ToList();
            bars.Height = Theme.S(8) + Math.Max(1, bars.Rows.Count) * Theme.S(34);
            bars.Invalidate();
            curves.Series = list.Select((r, i) => new CurveChart.Line { Name = r.Codec.Short, Color = Palette[SmartEncode.All.IndexOf(r.Codec) % Palette.Length], Points = r.Points.Select(p => new PointF((float)p.Kbps, (float)p.Score)).ToList(), Mark = new PointF((float)r.Kbps, (float)r.Score) }).ToList();
            curves.TargetY = Target.Mode != 2 ? Target.Target : double.NaN;
            curves.Invalidate();
            table.BeginUpdate(); table.Items.Clear();
            foreach (var r in list)
            {
                var it = new ListViewItem(new[] { r.Codec.Label, r.Codec.Gpu ? "GPU" : "CPU", r.Codec.Param + " " + r.Q, r.Score.ToString("0.0", CultureInfo.InvariantCulture), r.Kbps.ToString("0", CultureInfo.InvariantCulture) + " kb/s",
                                                  SmartEncode.Size(r.PredictedBytes), r.Best.Fps.ToString("0.0", CultureInfo.InvariantCulture), r.Reached ? (Saving(r) ? "reached" : "no saving") : "missed" });
                if (r == pick) it.ForeColor = Saving(r) ? Theme.Success : Theme.Accent1;
                table.Items.Add(it);
            }
            lock (res) foreach (var r in res.Where(x => x.Best == null)) table.Items.Add(new ListViewItem(new[] { r.Codec.Label, r.Codec.Gpu ? "GPU" : "CPU", "—", "—", "—", "—", "—", r.Error ?? "Failed" }));
            table.EndUpdate();
            // grain
            if (grain >= 0)
                lblGrain.Text = "Grain / fine noise level: sigma " + grain.ToString("0.00", CultureInfo.InvariantCulture) + " (Immerkaer estimate on 8-bit levels, motion is not counted) — " +
                    (grain < 1.4 ? "clean picture: every codec works at its default settings." :
                     grain < 2.4 ? "light grain: keep the speed at Medium or slower so the encoder keeps it; AV1 and HEVC handle it best." :
                     "heavy grain: grain is expensive to encode. Keep it (higher bitrate, x265 or SVT-AV1 at a slow speed), or let AV1 rebuild it: " +
                     "add -svtav1-params film-grain=" + Math.Max(4, Math.Min(25, (int)Math.Round(grain * 3))) + " in the custom arguments (much smaller files; VMAF does not reward synthesized grain, judge by eye).") +
                    (!double.IsNaN(grainMax) && grainMax >= 2.4 && grain < 2.4 ? "\nThe noisiest part reaches sigma " + grainMax.ToString("0.00", CultureInfo.InvariantCulture) + ": that part costs more bits (see Quality across the video), review this sample separately." : "");
            // parts
            if (pick != null && session != null && pick.Best.Frames.Count > 0)
            {
                var fr = pick.Best.Frames;
                var lines = new List<string>();
                int acc = 0;
                for (int k = 0; k < session.Windows.Count && k < session.WindowFrames.Count; k++)
                {
                    int n = session.WindowFrames[k];
                    var part = fr.Skip(acc).Take(n).ToList(); acc += n;
                    if (part.Count == 0) continue;
                    lines.Add("Part " + (k + 1) + " at " + FmtTime(session.Windows[k][0]) + ": " + metric + " " + part.Average().ToString("0.0", CultureInfo.InvariantCulture) + " (min " + part.Min().ToString("0.0", CultureInfo.InvariantCulture) + ")");
                }
                lblParts.Text = pick.Codec.Label + " at " + pick.Codec.Param + " " + pick.Q + ":\n" + string.Join("\n", lines.ToArray());
                frameChart.Series = new List<CurveChart.Line> { new CurveChart.Line { Name = pick.Codec.Short, Color = Palette[SmartEncode.All.IndexOf(pick.Codec) % Palette.Length], Points = fr.Select((v, i) => new PointF(i, (float)v)).ToList(), Mark = PointF.Empty } };
                frameChart.Breaks = new List<int>();
                acc = 0; foreach (var n in session.WindowFrames) { acc += n; frameChart.Breaks.Add(acc); }
                frameChart.TargetY = Target.Mode != 2 ? Target.Target : double.NaN;
                frameChart.Invalidate();
            }
        }

        // ------------------------------------------------------------------ report
        void SaveReport()
        {
            string name = Path.GetFileNameWithoutExtension(job.Path) + " - Encoding Lab report.html";
            using (var d = new SaveFileDialog { Title = "Save the Encoding Lab report", Filter = "HTML report (*.html)|*.html", FileName = name, InitialDirectory = Path.GetDirectoryName(job.Path) })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { File.WriteAllText(d.FileName, Report(), new UTF8Encoding(false)); lblStatus.Text = "Report saved: " + d.FileName; }
                catch (Exception ex) { lblStatus.Text = "Could not save the report: " + ex.Message; }
            }
        }

        static string H(string s) { return System.Net.WebUtility.HtmlEncode(s ?? ""); }
        static string N(double d, string f) { return double.IsNaN(d) ? "—" : d.ToString(f, CultureInfo.InvariantCulture); }

        public string Report(){return Report(true);}
        string Report(bool includeMaps)
        {
            List<SmartEncode.Result> list; lock (res) list = res.Where(r => r.Best != null).ToList();
            var pick = best;
            string metric = session == null ? LabVmafV1.Metric(job) : session.Metric;
            var b = new StringBuilder();
            b.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Encoding Lab — " + H(Path.GetFileName(job.Path)) + "</title><style>" +
                     "body{font-family:Segoe UI,Arial,sans-serif;background:#0b101d;color:#eef2fb;margin:32px;max-width:1100px}h1{font-weight:600}h2{margin-top:32px;font-weight:600}" +
                     ".m{color:#93a0b8}table{border-collapse:collapse;width:100%}td,th{padding:6px 10px;border-bottom:1px solid #24304a;text-align:left}th{color:#93a0b8;font-weight:600}" +
                     ".best{color:#34d399;font-weight:600}.tiles{display:flex;gap:16px}.tile{background:#111828;padding:14px 18px;flex:1}.tile b{font-size:26px;display:block}" +
                     "svg{background:#111828;border-radius:10px}img{max-width:100%;}</style></head><body>");
            b.Append("<h1>Forge Encoding Lab</h1><p class=\"m\">" + H(Path.GetFileName(job.Path)) + " · " + job.Width + "×" + job.Height + " · " + H(FmtTime(job.Duration)) + " · " + H(SmartEncode.Size(srcBytes)) +
                     " · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " · " + H("FFmpeg Forge Lite") + "</p>");
            b.Append("<p class=\"m\">Target: " + H(Target.Mode == 2 ? "file size " + Target.SizeMB.ToString("0", CultureInfo.InvariantCulture) + " MB" : metric + " " + Target.Target.ToString("0.0", CultureInfo.InvariantCulture)) +
                     " · speed " + H(measuredPreset) + " · output " + H(measuredSize) + " · " + (session != null ? session.Windows.Count + " samples, " + session.RefSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s, " + session.W + "×" + session.H : "") +
                     " · score " + H(metric) + (session != null && session.Metric.EndsWith("v1") ? " (" + H(session.Model) + "; frame mean)" : (SmartEncode.HasVmaf ? " (libvmaf v0.6.1)" : " (SSIM × 100)")) + "</p>");
            b.Append("<div class=\"tiles\"><div class=\"tile\"><span class=\"m\">Source</span><b>" + H(SmartEncode.Size(srcBytes)) + "</b></div><div class=\"tile\"><span class=\"m\">Estimated output</span><b" + (Saving(pick) ? " class=\"best\"" : "") + ">" +
                     (pick != null ? H(SmartEncode.Size(pick.PredictedBytes + AudioBytes())) : "—") + "</b></div><div class=\"tile\"><span class=\"m\">" + H(metric) + "</span><b>" + (pick != null ? N(pick.Score, "0.0") : "—") +
                     "</b></div><div class=\"tile\"><span class=\"m\">Best measured</span><b>" + (pick != null ? H(pick.Codec.Short + " · " + pick.Codec.Param + " " + pick.Q) : "—") + "</b></div></div>");
            b.Append("<p>"+H(BaselineText(pick))+"</p>");
            // bars
            b.Append("<h2>Codec comparison</h2>");
            long max = list.Count > 0 ? list.Max(r => r.PredictedBytes) : 1;
            int bh = 34, W = 900;
            b.Append("<svg width=\"" + W + "\" height=\"" + (list.Count * bh + 20) + "\">");
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i]; double fw = (W - 330) * (double)r.PredictedBytes / Math.Max(1, max);
                b.Append("<text x=\"12\" y=\"" + (i * bh + 32) + "\" fill=\"#eef2fb\" font-size=\"14\">" + H(r.Codec.Short) + "</text><rect x=\"120\" y=\"" + (i * bh + 16) + "\" width=\"" + N(Math.Max(4, fw), "0") + "\" height=\"22\" rx=\"0\" fill=\"" + (r == pick && Saving(r) ? "#22a85a" : "#6688bb") + "\"/>" +
                         "<text x=\"" + (W - 200) + "\" y=\"" + (i * bh + 32) + "\" fill=\"#eef2fb\" font-size=\"14\">" + H(SmartEncode.Size(r.PredictedBytes)) + "   " + N(r.Score, "0.0") + (r.Reached ? "" : " (missed)") + "</text>");
            }
            b.Append("</svg>");
            b.Append("<table><tr><th>Codec</th><th>Type</th><th>Setting</th><th>" + H(metric) + "</th><th>Bitrate</th><th>Estimated video size</th><th>Speed (fps)</th><th>Target</th><th>FFmpeg arguments</th></tr>");
            foreach (var r in list)
                b.Append("<tr" + (r == pick && Saving(r) ? " class=\"best\"" : "") + "><td>" + H(r.Codec.Label) + "</td><td>" + (r.Codec.Gpu ? "GPU" : "CPU") + "</td><td>" + H(r.Codec.Param + " " + r.Q) + "</td><td>" + N(r.Score, "0.00") + "</td><td>" +
                         N(r.Kbps, "0") + " kb/s</td><td>" + H(SmartEncode.Size(r.PredictedBytes)) + "</td><td>" + N(r.Best.Fps, "0.0") + "</td><td>" + (r.Reached ? (Saving(r) ? "reached" : "no saving") : "missed") + "</td><td><code>" + H(r.Args) + "</code></td></tr>");
            b.Append("</table>");
            lock (res) foreach (var r in res.Where(x => x.Best == null)) b.Append("<p>" + H(r.Codec.Label + ": " + (r.Error ?? "Failed")) + "</p>");
            // curves
            b.Append("<h2>Rate / quality curves</h2>" + SvgCurves(list, 900, 360));
            b.Append("<table><tr><th>Codec</th><th>Measured points (setting: " + H(metric) + " @ kb/s)</th></tr>");
            foreach (var r in list) b.Append("<tr><td>" + H(r.Codec.Short) + "</td><td>" + string.Join(" · ", r.Points.Select(p => r.Codec.Param + " " + p.Q + ": " + N(p.Score, "0.0") + " @ " + N(p.Kbps, "0")).ToArray()) + "</td></tr>");
            b.Append("</table>");
            // grain + parts
            b.Append("<h2>Grain analysis</h2><p>" + H(lblGrain.Text) + "</p>");
            b.Append("<h2>Quality across the video</h2><p>" + H(lblParts.Text).Replace("\n", "<br>") + "</p>");
            // maps
            b.Append("<h2>Compression defect maps</h2><p class=\"m\">Weakest frame of each codec: encoded picture (left), difference with the source (right, blue = low, red = high). HDR preview is tone-mapped only for display; HDR difference is native luma code-value difference.</p>");
            if(includeMaps)lock (maps)
                foreach (var r in list)
                {
                    string f; if (!maps.TryGetValue(r.Codec.Key, out f) || !File.Exists(f)) continue;
                    b.Append("<h3>" + H(r.Codec.Label) + "</h3><img src=\"data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(f)) + "\">");
                }
            b.Append("<p class=\"m\">Sizes are estimates: the bitrate measured on the samples × the duration. Scores are measured on the samples against a lossless copy.</p></body></html>");
            return b.ToString();
        }

        string SvgCurves(List<SmartEncode.Result> list, int W, int Ht)
        {
            var pts = list.SelectMany(r => r.Points).ToList();
            if (pts.Count == 0) return "";
            double x0 = Math.Log10(Math.Max(1, pts.Min(p => p.Kbps)) * 0.9), x1 = Math.Log10(Math.Max(2, pts.Max(p => p.Kbps)) * 1.1);
            double y0 = Math.Floor(pts.Min(p => p.Score) - 1), y1 = Math.Min(100, Math.Ceiling(pts.Max(p => p.Score) + 1));
            int L = 60, R = 20, T = 20, B = 40;
            Func<double, double> X = k => L + (W - L - R) * (Math.Log10(Math.Max(1, k)) - x0) / Math.Max(1e-6, x1 - x0);
            Func<double, double> Y = v => T + (Ht - T - B) * (1 - (v - y0) / Math.Max(1e-6, y1 - y0));
            var b = new StringBuilder("<svg width=\"" + W + "\" height=\"" + Ht + "\">");
            b.Append("<line x1=\"" + L + "\" y1=\"" + (Ht - B) + "\" x2=\"" + (W - R) + "\" y2=\"" + (Ht - B) + "\" stroke=\"#3a4a6a\"/><line x1=\"" + L + "\" y1=\"" + T + "\" x2=\"" + L + "\" y2=\"" + (Ht - B) + "\" stroke=\"#3a4a6a\"/>");
            b.Append("<text x=\"" + (W - R - 40) + "\" y=\"" + (Ht - 10) + "\" fill=\"#93a0b8\" font-size=\"12\">kb/s</text><text x=\"8\" y=\"" + (T + 4) + "\" fill=\"#93a0b8\" font-size=\"12\">" + N(y1, "0") + "</text><text x=\"8\" y=\"" + (Ht - B) + "\" fill=\"#93a0b8\" font-size=\"12\">" + N(y0, "0") + "</text>");
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i]; var c = Palette[SmartEncode.All.IndexOf(r.Codec) % Palette.Length];
                string col = "#" + c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2");
                var ps = r.Points.OrderBy(p => p.Kbps).ToList();
                b.Append("<polyline fill=\"none\" stroke=\"" + col + "\" stroke-width=\"2\" points=\"" + string.Join(" ", ps.Select(p => N(X(p.Kbps), "0.0") + "," + N(Y(p.Score), "0.0")).ToArray()) + "\"/>");
                foreach (var p in ps) b.Append("<circle cx=\"" + N(X(p.Kbps), "0.0") + "\" cy=\"" + N(Y(p.Score), "0.0") + "\" r=\"3\" fill=\"" + col + "\"/>");
                b.Append("<text x=\"" + (L + 10 + i * 110) + "\" y=\"" + (T + 10) + "\" fill=\"" + col + "\" font-size=\"13\">" + H(r.Codec.Short) + "</text>");
            }
            if (Target.Mode != 2) { double ty = Y(Target.Target); if (ty > T && ty < Ht - B) b.Append("<line x1=\"" + L + "\" y1=\"" + N(ty, "0") + "\" x2=\"" + (W - R) + "\" y2=\"" + N(ty, "0") + "\" stroke=\"#fbbf24\" stroke-dasharray=\"5,4\"/>"); }
            b.Append("</svg>");
            return b.ToString();
        }
    }

    /// Stat tiles (Source / Estimated output / VMAF / Best codec).
    public class StatTiles : Control
    {
        public List<string[]> Items = new List<string[]>();
        public StatTiles() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor);
            if (Items.Count == 0) return;
            int w = Width / Items.Count;
            using (var fs = new Font("Segoe UI", 10f)) using (var fb = new Font("Segoe UI Semibold", 19f))
                for (int i = 0; i < Items.Count; i++)
                {
                    var r = new Rectangle(i * w, 0, w - Theme.S(10), Height);
                    TextRenderer.DrawText(g, Items[i][0], fs, new Rectangle(r.X, Theme.S(6), r.Width, Theme.S(24)), Theme.Muted, TextFormatFlags.Left);
                    float size = fb.Size;
                    while (size > 10f) {
                        using (var test = new Font(fb.FontFamily, size))
                            if (TextRenderer.MeasureText(Items[i][1], test).Width <= r.Width) break;
                        size -= 1f;
                    }
                    using (var valueFont = new Font(fb.FontFamily, size))
                        TextRenderer.DrawText(g, Items[i][1], valueFont, new Rectangle(r.X, Theme.S(34), r.Width, Theme.S(44)), Items[i][2] == "good" ? Theme.Success : Theme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
                }
            using (var p = new Pen(Theme.Border)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
        }
    }

    /// Horizontal bars: estimated size per codec, best one in green.
    public class CodecBars : Control
    {
        public class Row { public string Label; public long Bytes; public double Score; public bool Best, Missed; }
        public List<Row> Rows = new List<Row>();
        public CodecBars() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
            if (Rows.Count == 0) { TextRenderer.DrawText(g, "Results appear here while the codecs are measured.", Font, new Point(0, Theme.S(8)), Theme.Muted); return; }
            long max = Math.Max(1, Rows.Max(r => r.Bytes));
            int lw = Theme.S(100), rw = Theme.S(170), bh = Theme.S(24), y = Theme.S(4);
            using (var f = new Font("Segoe UI Semibold", 10f)) using (var fv = new Font("Segoe UI", 10f))
                foreach (var r in Rows)
                {
                    TextRenderer.DrawText(g, r.Label, f, new Rectangle(0, y, lw, bh), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                    var track = new RectangleF(lw, y, Width - lw - rw, bh);
                    using (var p = Theme.Round(track, Theme.S(6))) using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
                    var fill = new RectangleF(lw, y, Math.Max(Theme.S(12), track.Width * r.Bytes / max), bh);
                    using (var p = Theme.Round(fill, Theme.S(6))) using (var b = new SolidBrush(r.Best ? Color.FromArgb(34, 168, 90) : Color.FromArgb(102, 136, 187))) g.FillPath(b, p);
                    TextRenderer.DrawText(g, SmartEncode.Size(r.Bytes) + "   " + r.Score.ToString("0.0", CultureInfo.InvariantCulture) + (r.Missed ? " (missed)" : ""), fv, new Rectangle(Width - rw + Theme.S(10), y, rw, bh), r.Missed ? Theme.Accent1 : Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                    y += Theme.S(34);
                }
        }
    }

    /// Line chart: one series per codec (x = bitrate, log scale) or per-frame scores (x = frame index).
    public class CurveChart : Control
    {
        public class Line { public string Name; public Color Color; public List<PointF> Points = new List<PointF>(); public PointF Mark; }
        public List<Line> Series = new List<Line>();
        public List<int> Breaks = new List<int>();
        public string XLabel = "", YLabel = "";
        public bool LogX, Lines;
        public double TargetY = double.NaN;
        public CurveChart() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
            var all = Series.SelectMany(s => s.Points).ToList();
            if (all.Count == 0) { TextRenderer.DrawText(g, "—", Font, new Point(0, Theme.S(8)), Theme.Muted); return; }
            Func<double, double> tx = x => LogX ? Math.Log10(Math.Max(1e-3, x)) : x;
            double x0 = tx(all.Min(p => p.X)), x1 = tx(all.Max(p => p.X));
            if (x1 - x0 < 1e-6) { x0 -= 1; x1 += 1; }
            double pad = Lines ? 0 : (x1 - x0) * 0.05; x0 -= pad; x1 += pad;
            double y0 = Math.Floor(all.Min(p => p.Y) - 1), y1 = Math.Min(100, Math.Ceiling(all.Max(p => p.Y) + 1));
            if (!double.IsNaN(TargetY)) { y0 = Math.Min(y0, Math.Floor(TargetY - 1)); y1 = Math.Max(y1, Math.Ceiling(TargetY + 0.5)); }
            int L = Theme.S(46), R = Theme.S(12), T = Theme.S(26), B = Theme.S(26);
            var area = new Rectangle(L, T, Width - L - R, Height - T - B);
            Func<double, float> X = v => (float)(area.X + area.Width * (tx(v) - x0) / (x1 - x0));
            Func<double, float> Y = v => (float)(area.Bottom - area.Height * (v - y0) / Math.Max(1e-6, y1 - y0));
            using (var grid = new Pen(Theme.Border)) using (var f = new Font("Segoe UI", 8.5f))
            {
                for (int k = 0; k <= 4; k++)
                {
                    double v = y0 + (y1 - y0) * k / 4; float yy = Y(v);
                    g.DrawLine(grid, area.X, yy, area.Right, yy);
                    TextRenderer.DrawText(g, v.ToString("0.#", CultureInfo.InvariantCulture), f, new Rectangle(0, (int)yy - Theme.S(8), L - Theme.S(4), Theme.S(16)), Theme.Muted, TextFormatFlags.Right);
                }
                for (int k = 0; k <= 4; k++)
                {
                    double v = x0 + (x1 - x0) * k / 4; double real = LogX ? Math.Pow(10, v) : v;
                    TextRenderer.DrawText(g, real.ToString(real >= 100 ? "0" : "0.#", CultureInfo.InvariantCulture), f, new Rectangle((int)(area.X + area.Width * k / 4.0) - Theme.S(30), area.Bottom + Theme.S(4), Theme.S(60), Theme.S(16)), Theme.Muted, TextFormatFlags.HorizontalCenter);
                }
                string axes = YLabel + "  /  " + XLabel;
                TextRenderer.DrawText(g, axes, f, new Point(area.X, 0), Theme.Muted);
                if (!double.IsNaN(TargetY)) using (var tp = new Pen(Theme.Accent1, 1.2f) { DashStyle = DashStyle.Dash }) g.DrawLine(tp, area.X, Y(TargetY), area.Right, Y(TargetY));
                using (var bp = new Pen(Color.FromArgb(70, Theme.Muted)) { DashStyle = DashStyle.Dot })
                    foreach (var bk in Breaks.Take(Breaks.Count - 1)) g.DrawLine(bp, X(bk), area.Y, X(bk), area.Bottom);
                int lx = area.X + TextRenderer.MeasureText(axes, f).Width + Theme.S(24);
                foreach (var s in Series)
                {
                    var pts = s.Points.OrderBy(p => p.X).Select(p => new PointF(X(p.X), Y(p.Y))).ToArray();
                    using (var pen = new Pen(s.Color, Lines ? 1.3f : 2f))
                    {
                        if (pts.Length > 1) g.DrawLines(pen, pts);
                        if (!Lines) foreach (var p in pts) using (var b = new SolidBrush(s.Color)) g.FillEllipse(b, p.X - 3, p.Y - 3, 6, 6);
                    }
                    if (!s.Mark.IsEmpty) using (var mp = new Pen(Color.White, 2f)) g.DrawEllipse(mp, X(s.Mark.X) - 6, Y(s.Mark.Y) - 6, 12, 12);
                    using (var b = new SolidBrush(s.Color)) g.FillRectangle(b, lx, Theme.S(6), Theme.S(10), Theme.S(10));
                    TextRenderer.DrawText(g, s.Name, f, new Point(lx + Theme.S(14), Theme.S(3)), Theme.Text);
                    lx += Theme.S(14) + TextRenderer.MeasureText(s.Name, f).Width + Theme.S(16);
                }
            }
        }
    }
}
