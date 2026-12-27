using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// What the toolbox needs from the main window.
    public interface IToolHost
    {
        void AddFiles(IEnumerable<string> files);
        void AddVideoFilter(string expr);
        List<string> QueueFiles();
    }

    public class TParam
    {
        public string Key, Label, Kind = "num", Filter, DefS = "", Tip;
        public string[] Choices; public int DefI;
        public double Min, Max = 100, Def, Step = 1; public int Dec;
        public bool DefB;
        public static TParam Num(string k, string l, double min, double max, double def, double step = 1, int dec = 0) { return new TParam { Key = k, Label = l, Kind = "num", Min = min, Max = max, Def = def, Step = step, Dec = dec }; }
        public static TParam Pick(string k, string l, int def, params string[] c) { return new TParam { Key = k, Label = l, Kind = "choice", Choices = c, DefI = def }; }
        public static TParam Text(string k, string l, string def = "") { return new TParam { Key = k, Label = l, Kind = "text", DefS = def }; }
        public static TParam Bool(string k, string l, bool def = false) { return new TParam { Key = k, Label = l, Kind = "bool", DefB = def }; }
        public static TParam File(string k, string l, string filter) { return new TParam { Key = k, Label = l, Kind = "file", Filter = filter }; }
        public static TParam Folder(string k, string l) { return new TParam { Key = k, Label = l, Kind = "folder" }; }
    }

    public class TTool
    {
        public string Cat, Name, Desc, No = "";
        public string Input = "video";        // video | audio | media | image | multi | none
        public List<TParam> P = new List<TParam>();
        public Func<TCtx, string, string> Run;     // one file → output (null = failed / nothing written)
        public Func<TCtx, string> RunAll;          // multi / none
        public Action<IWin32Window, IToolHost, string> Open;   // own window
        public Func<string> Missing;
        public TTool Add(TParam p) { P.Add(p); return this; }
    }

    public class TCtx
    {
        public Dictionary<string, object> V = new Dictionary<string, object>();
        public List<string> Files = new List<string>();
        public Action<string> Log = s => { };
        public Action<double> Progress = p => { };
        public Func<bool> Cancel = () => false;
        public Action<string> Image = s => { };
        public IToolHost Host;
        public List<string> Outputs = new List<string>();
        public string S(string k) { object v; return V.TryGetValue(k, out v) && v != null ? v.ToString() : ""; }
        public double N(string k) { object v; return V.TryGetValue(k, out v) && v is double ? (double)v : 0; }
        public int I(string k) { object v; return V.TryGetValue(k, out v) && v is int ? (int)v : 0; }
        public bool B(string k) { object v; return V.TryGetValue(k, out v) && v is bool && (bool)v; }
        public int Ff(string args, double expected, out string err) { return Fx.Run(args, expected, Progress, l => Log("  " + l), Cancel, out err); }
    }

    public class ToolboxForm : Form
    {
        readonly IToolHost host;
        readonly List<TTool> tools;
        readonly ListBox toolList, files, outputs;
        readonly Label title, desc, missing;
        readonly TableLayoutPanel parms;
        readonly TextBox logBox;
        readonly PictureBox preview;
        readonly FlatBtn bRun, bCancel;
        readonly GradientBar bar;
        readonly Dictionary<string, Control> inputs = new Dictionary<string, Control>();
        TTool cur;
        volatile bool busy, cancel;

        public ToolboxForm(IToolHost host, string selectTool)
        {
            this.host = host;
            tools = Toolbox.All();
            Text = AppInfo.Name + " — Forge Toolbox";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(1340), Theme.S(840)); MinimumSize = new Size(Theme.S(1000), Theme.S(640));
            AppIcon.Apply(this);

            toolList = new ListBox { Dock = DockStyle.Left, Width = Theme.S(330), BackColor = Theme.Side, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Theme.S(27), IntegralHeight = false };
            string lastCat = null;
            foreach (var t in tools) { if (t.Cat != lastCat) { toolList.Items.Add(t.Cat); lastCat = t.Cat; } toolList.Items.Add(t); }
            toolList.DrawItem += DrawTool;
            toolList.SelectedIndexChanged += (s, e) => { var t = toolList.SelectedItem as TTool; if (t != null) Select(t); };

            var center = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(16), Theme.S(12), Theme.S(16), Theme.S(8)), BackColor = Theme.Bg };
            title = new Label { Dock = DockStyle.Top, Height = Theme.S(34), Font = new Font("Segoe UI Semibold", 14f), ForeColor = Theme.Text };
            desc = new Label { Dock = DockStyle.Top, Height = Theme.S(54), ForeColor = Theme.Muted };
            missing = new Label { Dock = DockStyle.Top, Height = Theme.S(24), ForeColor = Theme.Accent1, Visible = false };
            var filesBox = new Panel { Dock = DockStyle.Top, Height = Theme.S(118), BackColor = Theme.Bg, Padding = new Padding(0, Theme.S(4), 0, Theme.S(6)) };
            files = new ListBox { Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, HorizontalScrollbar = true, SelectionMode = SelectionMode.MultiExtended };
            var fb = new FlowLayoutPanel { Dock = DockStyle.Right, Width = Theme.S(150), FlowDirection = FlowDirection.TopDown, BackColor = Theme.Bg, Padding = new Padding(Theme.S(6), 0, 0, 0) };
            Func<string, EventHandler, FlatBtn> mk = (t, h) => { var b = new FlatBtn(t) { Width = Theme.S(140), Height = Theme.S(30), Margin = new Padding(0, 0, 0, Theme.S(4)) }; b.Click += h; return b; };
            fb.Controls.Add(mk("Add files…", (s, e) => { using (var d = new OpenFileDialog { Multiselect = true, Filter = "All files|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) foreach (var f in d.FileNames) AddFile(f); }));
            fb.Controls.Add(mk("From the queue", (s, e) => { if (host != null) foreach (var f in host.QueueFiles()) AddFile(f); }));
            fb.Controls.Add(mk("Remove", (s, e) => { foreach (var i in files.SelectedIndices.Cast<int>().OrderByDescending(x => x).ToList()) files.Items.RemoveAt(i); }));
            filesBox.Controls.Add(files); filesBox.Controls.Add(fb);
            files.AllowDrop = true;
            files.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            files.DragDrop += (s, e) => { foreach (var f in (string[])e.Data.GetData(DataFormats.FileDrop)) AddFile(f); };
            parms = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, BackColor = Theme.Bg, Padding = new Padding(0, Theme.S(6), Theme.S(8), 0) };
            parms.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(250))); parms.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var runBar = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(52), BackColor = Theme.Bg, Padding = new Padding(0, Theme.S(8), 0, Theme.S(4)) };
            bRun = new FlatBtn("Run") { Dock = DockStyle.Left, Width = Theme.S(150), Primary = true, Icon = "play" };
            bCancel = new FlatBtn("Cancel") { Dock = DockStyle.Left, Width = Theme.S(110), Enabled = false };
            bar = new GradientBar { Dock = DockStyle.Fill, Height = Theme.S(10) };
            var barWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(12), Theme.S(13), 0, Theme.S(13)), BackColor = Theme.Bg };
            barWrap.Controls.Add(bar);
            bRun.Click += (s, e) => RunTool();
            bCancel.Click += (s, e) => { cancel = true; Log("Cancelling…"); };
            runBar.Controls.Add(barWrap); runBar.Controls.Add(bCancel); runBar.Controls.Add(new Panel { Dock = DockStyle.Left, Width = Theme.S(8), BackColor = Theme.Bg }); runBar.Controls.Add(bRun);
            center.Controls.Add(parms); center.Controls.Add(runBar); center.Controls.Add(filesBox); center.Controls.Add(missing); center.Controls.Add(desc); center.Controls.Add(title);

            var right = new Panel { Dock = DockStyle.Right, Width = Theme.S(440), BackColor = Theme.Panel, Padding = new Padding(Theme.S(10)) };
            preview = new PictureBox { Dock = DockStyle.Top, Height = Theme.S(260), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
            logBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var outBox = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(170), BackColor = Theme.Panel, Padding = new Padding(0, Theme.S(8), 0, 0) };
            outputs = new ListBox { Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, HorizontalScrollbar = true };
            outputs.DoubleClick += (s, e) => OpenOutput();
            var ob = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(40), BackColor = Theme.Panel, Padding = new Padding(0, Theme.S(6), 0, 0) };
            Func<string, EventHandler, FlatBtn> mk2 = (t, h) => { var b = new FlatBtn(t) { Width = Theme.S(136), Height = Theme.S(30), Margin = new Padding(0, 0, Theme.S(4), 0) }; b.Click += h; return b; };
            ob.Controls.Add(mk2("Open", (s, e) => OpenOutput()));
            ob.Controls.Add(mk2("Show in folder", (s, e) => { var o = outputs.SelectedItem as string; if (o != null) try { Process.Start("explorer.exe", "/select,\"" + o + "\""); } catch { } }));
            ob.Controls.Add(mk2("Add to the queue", (s, e) => { if (host != null) host.AddFiles(outputs.Items.Cast<string>().Where(File.Exists)); Log("Outputs added to the conversion queue."); }));
            outBox.Controls.Add(outputs); outBox.Controls.Add(ob);
            outBox.Controls.Add(new Label { Text = "Results (double-click to open)", Dock = DockStyle.Top, Height = Theme.S(20), ForeColor = Theme.Muted });
            right.Controls.Add(logBox); right.Controls.Add(new Panel { Dock = DockStyle.Top, Height = Theme.S(8), BackColor = Theme.Panel }); right.Controls.Add(preview); right.Controls.Add(outBox);

            Controls.Add(center); Controls.Add(right); Controls.Add(toolList);
            if (host != null) foreach (var f in host.QueueFiles().Take(1)) AddFile(f);
            var first = tools.FirstOrDefault(t => selectTool != null && (t.Name == selectTool || t.No == selectTool)) ?? tools[0];
            toolList.SelectedItem = first;
            Log(AppInfo.Name + " — Forge Toolbox: " + tools.Count + " tools. Choose a tool on the left, add files, set the options, Run.");
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (busy) { cancel = true; e.Cancel = true; Log("Cancelling — close again when it has stopped."); } base.OnFormClosing(e); }

        void AddFile(string f) { if (!files.Items.Contains(f)) files.Items.Add(f); }

        void DrawTool(object s, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var it = toolList.Items[e.Index];
            var g = e.Graphics;
            bool sel = (e.State & DrawItemState.Selected) != 0 && it is TTool;
            using (var b = new SolidBrush(sel ? Theme.Selection : Theme.Side)) g.FillRectangle(b, e.Bounds);
            if (it is string)
                TextRenderer.DrawText(g, ((string)it).ToUpperInvariant(), new Font("Segoe UI Semibold", 8.5f), new Rectangle(e.Bounds.X + Theme.S(12), e.Bounds.Y + Theme.S(6), e.Bounds.Width, e.Bounds.Height), Theme.Cyan, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            else
            {
                var t = (TTool)it;
                TextRenderer.DrawText(g, t.No, Font, new Rectangle(e.Bounds.X + Theme.S(8), e.Bounds.Y, Theme.S(30), e.Bounds.Height), Theme.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, t.Name, Font, new Rectangle(e.Bounds.X + Theme.S(44), e.Bounds.Y, e.Bounds.Width - Theme.S(44), e.Bounds.Height), sel ? Theme.Text : Color.FromArgb(214, 218, 226), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (sel) using (var b = new SolidBrush(Theme.Cyan)) g.FillRectangle(b, e.Bounds.X, e.Bounds.Y + 4, Theme.S(3), e.Bounds.Height - 8);
            }
        }

        void Select(TTool t)
        {
            cur = t;
            title.Text = t.Name;
            desc.Text = t.Desc;
            string m = t.Missing != null ? t.Missing() : null;
            missing.Text = m ?? ""; missing.Visible = m != null;
            bRun.Text = t.Open != null ? "Open…" : "Run";
            parms.SuspendLayout();
            parms.Controls.Clear(); parms.RowStyles.Clear(); inputs.Clear();
            int row = 0;
            foreach (var p in t.P)
            {
                var lbl = new Label { Text = p.Label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted, AutoEllipsis = true };
                Control c;
                switch (p.Kind)
                {
                    case "choice":
                        var cb = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Dock = DockStyle.Fill };
                        cb.Items.AddRange(p.Choices); cb.SelectedIndex = Math.Min(p.DefI, p.Choices.Length - 1); c = cb; break;
                    case "bool":
                        c = new ForgeCheck { Text = "", Checked = p.DefB, Dock = DockStyle.Fill, ForeColor = Theme.Text }; break;
                    case "text":
                        c = new TextBox { Text = p.DefS, Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle }; break;
                    case "file":
                    case "folder":
                        var pn = new Panel { Dock = DockStyle.Fill, Height = Theme.S(28), BackColor = Theme.Bg };
                        var tb = new TextBox { Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Text = p.DefS };
                        var bb = new FlatBtn("…") { Dock = DockStyle.Right, Width = Theme.S(40) };
                        var pp = p;
                        bb.Click += (s, e) =>
                        {
                            if (pp.Kind == "folder") { using (var d = new FolderBrowserDialog()) if (d.ShowDialog(this) == DialogResult.OK) tb.Text = d.SelectedPath; }
                            else using (var d = new OpenFileDialog { Filter = pp.Filter ?? "All files|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) tb.Text = d.FileName;
                        };
                        pn.Controls.Add(tb); pn.Controls.Add(bb); pn.Tag = tb; c = pn; break;
                    default:
                        c = new ForgeNum { Minimum = (decimal)p.Min, Maximum = (decimal)p.Max, Value = (decimal)Math.Max(p.Min, Math.Min(p.Max, p.Def)), Increment = (decimal)p.Step, DecimalPlaces = p.Dec, Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
                        break;
                }
                parms.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(34)));
                parms.Controls.Add(lbl, 0, row); parms.Controls.Add(c, 1, row);
                inputs[p.Key] = c; row++;
            }
            parms.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            parms.RowCount = row + 1;
            parms.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg }, 0, row);
            parms.ResumeLayout();
        }

        void Log(string s)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke((Action)(() => Log(s))); } catch { } return; }
            if (logBox.TextLength > 120000) logBox.Text = logBox.Text.Substring(60000);
            logBox.AppendText(s + Environment.NewLine);
        }

        void ShowImage(string png)
        {
            if (png == null || !File.Exists(png)) return;
            try { BeginInvoke((Action)(() => { var old = preview.Image; try { preview.Image = Image.FromStream(new MemoryStream(File.ReadAllBytes(png))); } catch { } if (old != null) old.Dispose(); })); } catch { }
        }

        void OpenOutput() { var o = outputs.SelectedItem as string; if (o != null) try { Process.Start(o); } catch { } }

        TCtx Ctx()
        {
            var c = new TCtx { Host = host, Log = Log, Image = ShowImage, Cancel = () => cancel };
            c.Progress = p => { try { BeginInvoke((Action)(() => bar.Value = Math.Max(0, Math.Min(1, p)))); } catch { } };
            foreach (var p in cur.P)
            {
                var ctl = inputs[p.Key];
                if (ctl is ComboBox) c.V[p.Key] = ((ComboBox)ctl).SelectedIndex;
                else if (ctl is CheckBox) c.V[p.Key] = ((CheckBox)ctl).Checked;
                else if (ctl is NumericUpDown) c.V[p.Key] = (double)((NumericUpDown)ctl).Value;
                else if (ctl is TextBox) c.V[p.Key] = ((TextBox)ctl).Text;
                else if (ctl.Tag is TextBox) c.V[p.Key] = ((TextBox)ctl.Tag).Text.Trim();
            }
            c.Files = files.Items.Cast<string>().ToList();
            return c;
        }

        void RunTool()
        {
            if (busy || cur == null) return;
            var t = cur;
            if (t.Open != null) { t.Open(this, host, files.SelectedItem as string ?? files.Items.Cast<string>().FirstOrDefault()); return; }
            string m = t.Missing != null ? t.Missing() : null;
            if (m != null) { Log(m); return; }
            if (string.IsNullOrEmpty(Runner.FFmpeg)) { Log("FFmpeg was not found (main window > FFmpeg location…)."); return; }
            var c = Ctx();
            if (t.Input != "none" && c.Files.Count == 0) { Log("Add a file first (Add files…, From the queue, or drag files onto the list)."); return; }
            busy = true; cancel = false; bRun.Enabled = false; bCancel.Enabled = true; bar.Value = 0;
            Log("— " + t.Name);
            var sw = Stopwatch.StartNew();
            new Thread(() =>
            {
                try
                {
                    if (t.RunAll != null)
                    {
                        string o = t.RunAll(c);
                        if (o != null) c.Outputs.Add(o);
                    }
                    else
                    {
                        int n = 0;
                        foreach (var f in c.Files)
                        {
                            if (cancel) break;
                            int k = n++;
                            if (!File.Exists(f) && !Directory.Exists(f)) { Log("Missing: " + f); continue; }
                            Log(Path.GetFileName(f));
                            var inner = c.Progress;
                            var cc = c; var baseProg = c.Progress; int count = c.Files.Count;
                            c.Progress = p => baseProg((k + Math.Max(0, Math.Min(1, p))) / count);
                            string o = t.Run(c, f);
                            c.Progress = baseProg;
                            if (o != null) c.Outputs.Add(o);
                        }
                    }
                }
                catch (Exception ex) { Log("Error: " + ex.Message); }
                double secs = sw.Elapsed.TotalSeconds;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        busy = false; bRun.Enabled = true; bCancel.Enabled = false; bar.Value = cancel ? 0 : 1;
                        foreach (var o in c.Outputs.Distinct()) { if (!outputs.Items.Contains(o)) outputs.Items.Insert(0, o); Log("→ " + o); }
                        Log(cancel ? "Cancelled." : "Finished in " + secs.ToString("0.0") + " s.");
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        }
    }

    /// The tool catalogue (the 50 toolbox functions + installed plugins).
    public static partial class Toolbox
    {
        public static List<TTool> All()
        {
            var l = new List<TTool>();
            AnalyseTools(l); VisionTools(l); ThreeDTools(l); PictureTools(l); ChapterTools(l); IntegrationTools(l); ProTools(l); EditTools(l); SystemTools(l);
            try { l.AddRange(Plugins.Tools()); } catch { }
            return l;
        }

        static string EncV(bool alpha = false) { return alpha ? "-c:v prores_ks -profile:v 4 -pix_fmt yuva444p10le -c:a pcm_s16le" : "-c:v libx264 -crf 17 -preset medium -pix_fmt yuv420p -c:a aac -b:a 256k -movflags +faststart"; }

        static string FilterOrExport(TCtx c, string f, string vf, string tag, bool keepAudio = true)
        {
            if (c.B("tofilters") && c.Host != null) { c.Host.AddVideoFilter(vf); c.Log("  added to the conversion filters: " + vf); return null; }
            var j = Fx.Info(f);
            string o = Fx.OutPath(f, tag, ".mp4"), err;
            int code = c.Ff("-i " + Fx.Q(f) + " -map 0:v:0 " + (keepAudio ? "-map 0:a? " : "-an ") + "-vf \"" + vf + "\" " + EncV() + " " + Fx.Q(o), j.Duration, out err);
            if (code != 0) { c.Log("  failed: " + err); return null; }
            return o;
        }

        static string Preview(string f, double t, string vf)
        {
            string png = Fx.Temp("toolbox", ".png");
            Fx.Capture("-y -loglevel error -ss " + Fx.F(t) + " -i " + Fx.Q(f) + " -map 0:v:0 -frames:v 1 " + (string.IsNullOrEmpty(vf) ? "" : "-vf \"" + vf + "\" ") + Fx.Q(png), 60000);
            return File.Exists(png) ? png : null;
        }

        // ================================================================== analyse & cut
        static void AnalyseTools(List<TTool> l)
        {
            const string C = "Analyse & cut";
            l.Add(new TTool { Cat = C, No = "1", Name = "Remove black bars automatically", Desc = "Detects the black bars (letterbox / pillarbox) on 12 points of the video and crops them, without ever cutting into the picture. Export a cropped copy or add the crop to the conversion filters.", Run = (c, f) =>
                {
                    var j = Fx.Info(f);
                    int w, h, x, y;
                    if (!Toolkit.CropDetect(j, out w, out h, out x, out y)) { c.Log("  no black bars found (" + j.Width + "×" + j.Height + ")."); return null; }
                    string vf = "crop=" + w + ":" + h + ":" + x + ":" + y;
                    c.Log("  " + j.Width + "×" + j.Height + " → " + w + "×" + h + "  (" + vf + ")");
                    c.Image(Preview(f, j.Duration / 2, vf));
                    return FilterOrExport(c, f, vf, "cropped");
                } }.Add(TParam.Bool("tofilters", "Add to the conversion filters (no export)")));

            l.Add(new TTool { Cat = C, No = "2", Name = "Detect scenes", Desc = "Finds every cut / scene change (FFmpeg scdet). Writes the list (time codes, CSV and an EDL for editors) and a picture of the first frame of each scene.", Run = (c, f) =>
                {
                    var sc = Toolkit.Scenes(f, c.N("thr"), c.N("gap"), c.Cancel, c.Progress);
                    c.Log("  " + sc.Count + " scene changes");
                    var j = Fx.Info(f);
                    var sb = new StringBuilder("scene,start,end,score\n");
                    var edl = new StringBuilder("TITLE: " + Path.GetFileNameWithoutExtension(f) + "\nFCM: NON-DROP FRAME\n\n");
                    var starts = new List<double> { 0 }; starts.AddRange(sc.Select(s => s.Key));
                    double fps = j.FpsDen > 0 ? (double)j.FpsNum / j.FpsDen : 25;
                    Func<double, string> tc = t => { int fr = (int)Math.Round(t * fps); int r = (int)Math.Round(fps); return (fr / (3600 * r)).ToString("00") + ":" + (fr / (60 * r) % 60).ToString("00") + ":" + (fr / r % 60).ToString("00") + ":" + (fr % r).ToString("00"); };
                    for (int i = 0; i < starts.Count; i++)
                    {
                        double a = starts[i], b = i + 1 < starts.Count ? starts[i + 1] : j.Duration;
                        sb.Append((i + 1) + "," + Fx.Time(a) + "," + Fx.Time(b) + "," + (i == 0 ? "" : sc[i - 1].Value.ToString("0.0", Fx.IC)) + "\n");
                        edl.Append((i + 1).ToString("000") + "  AX       V     C        " + tc(a) + " " + tc(b) + " " + tc(a) + " " + tc(b) + "\n* FROM CLIP NAME: " + Path.GetFileName(f) + "\n\n");
                        if (i < 60) c.Log("  " + (i + 1).ToString("000") + "  " + Fx.Time(a) + " → " + Fx.Time(b));
                    }
                    string csv = Fx.OutPath(f, "scenes", ".csv"); File.WriteAllText(csv, sb.ToString());
                    File.WriteAllText(Path.ChangeExtension(csv, ".edl"), edl.ToString());
                    if (c.B("sheet") && starts.Count > 1)
                    {
                        string dir = Fx.TempDir(Path.Combine("toolbox", "sc" + Guid.NewGuid().ToString("N").Substring(0, 6)));
                        for (int i = 0; i < Math.Min(starts.Count, 100); i++) Fx.Capture("-y -loglevel error -ss " + Fx.F(starts[i] + 0.05) + " -i " + Fx.Q(f) + " -map 0:v:0 -frames:v 1 -vf \"scale=320:-2,drawtext=" + Toolkit.FontArg() + "text='" + (i + 1) + "  " + Fx.Esc(Fx.Time(starts[i], false)) + "':x=6:y=6:fontsize=18:fontcolor=white:box=1:boxcolor=black@0.6\" " + Fx.Q(Path.Combine(dir, i.ToString("0000") + ".png")), 30000);
                        int cols = 6, rows = (Math.Min(starts.Count, 100) + cols - 1) / cols;
                        string png = Fx.OutPath(f, "scenes", ".jpg"), err;
                        Fx.Run("-framerate 1 -i " + Fx.Q(Path.Combine(dir, "%04d.png")) + " -vf tile=" + cols + "x" + rows + ":margin=4:padding=4 -frames:v 1 -q:v 3 -update 1 " + Fx.Q(png), 0, null, null, null, out err);
                        try { Directory.Delete(dir, true); } catch { }
                        if (File.Exists(png)) { c.Image(png); c.Outputs.Add(png); }
                    }
                    return csv;
                } }.Add(TParam.Num("thr", "Sensitivity threshold (lower = more cuts)", 1, 60, 10)).Add(TParam.Num("gap", "Minimum scene length (s)", 0.1, 60, 0.5, 0.1, 1)).Add(TParam.Bool("sheet", "Make a picture of every scene", true)));

            l.Add(new TTool { Cat = C, No = "3", Name = "Split at scene changes", Desc = "Cuts the video into one file per scene. Stream copy is instant and lossless (the cut lands on the nearest keyframe); re-encoding cuts exactly on the scene change.", Run = (c, f) =>
                {
                    var sc = Toolkit.Scenes(f, c.N("thr"), c.N("gap"), c.Cancel, p => c.Progress(p * 0.4));
                    if (sc.Count == 0) { c.Log("  no scene change found."); return null; }
                    c.Log("  " + (sc.Count + 1) + " parts");
                    string dir = Path.Combine(Path.GetDirectoryName(f), Path.GetFileNameWithoutExtension(f) + " - scenes"), err;
                    string o = Toolkit.Split(f, sc.Select(s => s.Key).ToList(), c.I("mode") == 0, dir, p => c.Progress(0.4 + 0.6 * p), l2 => c.Log("  " + l2), c.Cancel, out err);
                    if (o == null) c.Log("  failed: " + err);
                    return o;
                } }.Add(TParam.Num("thr", "Sensitivity threshold", 1, 60, 10)).Add(TParam.Num("gap", "Minimum scene length (s)", 0.2, 600, 2, 0.5, 1)).Add(TParam.Pick("mode", "Cutting", 0, "Stream copy (instant, keyframe accurate)", "Re-encode H.264 (frame accurate)")));

            l.Add(new TTool { Cat = C, No = "4", Name = "Detect silent passages", Desc = "Lists the silences (level below the threshold for longer than the minimum duration). Optionally removes them: the video and the sound are cut together (good for talks, tutorials, podcasts).", Input = "media", Run = (c, f) =>
                {
                    var sil = Toolkit.Silences(f, c.N("db"), c.N("dur"), c.Cancel, p => c.Progress(c.B("cut") ? p * 0.3 : p));
                    double total = sil.Sum(s => s.Value - s.Key);
                    c.Log("  " + sil.Count + " silences, " + total.ToString("0.0") + " s in total");
                    var sb = new StringBuilder("start,end,duration\n");
                    foreach (var s in sil) { sb.Append(Fx.Time(s.Key) + "," + Fx.Time(s.Value) + "," + (s.Value - s.Key).ToString("0.000", Fx.IC) + "\n"); if (sb.Length < 4000) c.Log("  " + Fx.Time(s.Key) + " → " + Fx.Time(s.Value)); }
                    string csv = Fx.OutPath(f, "silences", ".csv"); File.WriteAllText(csv, sb.ToString());
                    if (!c.B("cut") || sil.Count == 0) return csv;
                    c.Outputs.Add(csv);
                    string err; string o = Toolkit.CutSilences(f, sil, c.N("pad"), p => c.Progress(0.3 + 0.7 * p), l2 => c.Log("  " + l2), c.Cancel, out err);
                    if (o == null) c.Log("  failed: " + err);
                    return o;
                } }.Add(TParam.Num("db", "Silence threshold (dB)", -90, -10, -40)).Add(TParam.Num("dur", "Minimum duration (s)", 0.1, 30, 0.8, 0.1, 1)).Add(TParam.Bool("cut", "Remove the silences (export a cut copy)")).Add(TParam.Num("pad", "Keep around the sound (s)", 0, 2, 0.15, 0.05, 2)));

            l.Add(new TTool { Cat = C, No = "5", Name = "Remove duplicate frames", Desc = "Drops the repeated frames (animation on twos, screen recordings, frozen picture, telecine leftovers) with FFmpeg mpdecimate. Variable frame rate keeps the sound in sync; 'compact' removes the time too (time-lapse of the changes only).", Run = (c, f) =>
                {
                    var j = Fx.Info(f);
                    string md = "mpdecimate=hi=" + (int)(64 * c.N("hi")) + ":lo=" + (int)(64 * c.N("lo")) + ":frac=0.33";
                    if (c.B("tofilters") && c.Host != null && c.I("mode") == 0) { c.Host.AddVideoFilter(md); c.Log("  added: " + md + " (use a VFR-capable container: MKV / MP4)"); return null; }
                    string o = Fx.OutPath(f, "deduplicated", c.I("mode") == 0 ? ".mkv" : ".mp4"), err;
                    string args = c.I("mode") == 0
                        ? "-i " + Fx.Q(f) + " -map 0:v:0 -map 0:a? -vf " + md + " -fps_mode vfr -c:v libx264 -crf 17 -preset medium -pix_fmt yuv420p -c:a copy " + Fx.Q(o)
                        : "-i " + Fx.Q(f) + " -map 0:v:0 -an -vf \"" + md + ",setpts=N/FRAME_RATE/TB\" -c:v libx264 -crf 17 -preset medium -pix_fmt yuv420p " + Fx.Q(o);
                    int code = c.Ff(args, j.Duration, out err);
                    if (code != 0) { c.Log("  failed: " + err); return null; }
                    var k = Fx.Info(o);
                    c.Log("  frames kept: about " + (int)(k.Duration * (k.FpsDen > 0 ? (double)k.FpsNum / k.FpsDen : 25)) + " — size " + (new FileInfo(o).Length / 1048576.0).ToString("0.0") + " MB");
                    return o;
                } }.Add(TParam.Pick("mode", "Timing", 0, "Variable frame rate (keeps sync with the sound)", "Compact (removes the time, no sound)")).Add(TParam.Num("hi", "Difference threshold (high)", 1, 200, 12)).Add(TParam.Num("lo", "Difference threshold (low)", 1, 100, 5)).Add(TParam.Bool("tofilters", "Add to the conversion filters (VFR mode)")));
        }

        // ================================================================== AI vision
        static void VisionTools(List<TTool> l)
        {
            const string C = "AI vision";
            string[] aspects = { "9:16 vertical (1080×1920)", "1:1 square (1080×1080)", "4:5 portrait (1080×1350)", "4:3 (1440×1080)", "16:9 (1920×1080)", "21:9 cinema (2560×1080)" };
            double[] ar = { 9 / 16.0, 1, 0.8, 4 / 3.0, 16 / 9.0, 64 / 27.0 };
            int[][] sz = { new[] { 1080, 1920 }, new[] { 1080, 1080 }, new[] { 1080, 1350 }, new[] { 1440, 1080 }, new[] { 1920, 1080 }, new[] { 2560, 1080 } };
            Func<string> visionMissing = () => VisionAi.Missing("reframe");
            l.Add(new TTool { Cat = C, No = "6", Name = "Smart reframing (subject tracking)", Desc = "Reframes the video to another aspect ratio; the frame follows the subject (faces, then people, then the most salient area) with a smooth, steady camera move.", Missing = visionMissing, Run = (c, f) =>
                {
                    int a = c.I("ar"); string err;
                    string o = VisionAi.Reframe(f, ar[a], sz[a][0], sz[a][1], false, c.N("smooth") / 100.0, c.Progress, c.Log, c.Cancel, out err);
                    if (o == null) c.Log("  failed: " + err); else c.Image(Preview(o, 1, null));
                    return o;
                } }.Add(TParam.Pick("ar", "Output format", 1, aspects)).Add(TParam.Num("smooth", "Camera smoothness (%)", 50, 98, 88)));
            l.Add(new TTool { Cat = C, No = "7", Name = "Horizontal → vertical (AI)", Desc = "Turns a 16:9 video into a 9:16 one for Shorts / Reels / TikTok: the AI frame follows the subject, or the whole picture is kept over a blurred copy of itself.", Missing = () => null, Run = (c, f) =>
                {
                    bool blur = c.I("mode") == 1;
                    if (!blur && visionMissing() != null) { c.Log("  " + visionMissing() + " — using the blurred background layout."); blur = true; }
                    string err;
                    string o = VisionAi.Reframe(f, 9 / 16.0, 1080, 1920, blur, c.N("smooth") / 100.0, c.Progress, c.Log, c.Cancel, out err);
                    if (o == null) c.Log("  failed: " + err); else c.Image(Preview(o, 1, null));
                    return o;
                } }.Add(TParam.Pick("mode", "Layout", 0, "Follow the subject (AI crop)", "Whole picture over a blurred background")).Add(TParam.Num("smooth", "Camera smoothness (%)", 50, 98, 90)));
            Func<string, TTool> blurTool = what => new TTool { Cat = C, Missing = visionMissing, Run = (c, f) =>
                {
                    var ex = new Dictionary<string, object> { { "what", what }, { "method", new[] { "blur", "pixel", "box" }[c.I("method")] }, { "strength", (int)c.N("strength") }, { "every", c.I("speed") == 0 ? 1 : c.I("speed") == 1 ? 2 : 4 } };
                    string err;
                    string o = VisionAi.Process("blur", f, ex, what == "faces" ? "faces blurred" : what == "plates" ? "plates blurred" : "anonymised", ".mp4", "h264", 0, 0, c.Progress, c.Log, c.Cancel, out err);
                    if (o == null) c.Log("  failed: " + err); else c.Image(Preview(o, Fx.Info(o).Duration / 2, null));
                    return o;
                } }.Add(TParam.Pick("method", "Masking", 0, "Gaussian blur (soft oval)", "Pixelate (mosaic)", "Black box")).Add(TParam.Num("strength", "Strength", 10, 100, 60)).Add(TParam.Pick("speed", "Detection", 1, "Every frame (most reliable)", "Every 2nd frame", "Every 4th frame (fast)"));
            var tf = blurTool("faces"); tf.No = "8"; tf.Name = "Blur faces automatically"; tf.Desc = "Finds the faces on every frame (RetinaFace when the face restoration models are installed, otherwise OpenCV) and blurs or pixelates them. Detections are held a few frames so a face is never shown for a frame."; l.Add(tf);
            var tp = blurTool("plates"); tp.No = "9"; tp.Name = "Blur licence plates"; tp.Desc = "Finds vehicles (torchvision COCO detector) and the plates on them (OpenCV plate cascades), then blurs or pixelates them. Plate detection is a classic detector: check the result, and use the object tracking tool for a plate it misses."; l.Add(tp);
            l.Add(new TTool { Cat = C, No = "10", Name = "Object tracking", Desc = "Draw a box around an object on a frame: OpenCV's CSRT tracker follows it through the video. Draw the box, blur or pixelate the object, or export its positions (JSON / CSV) for other tools.", Missing = visionMissing, Open = (w, h, f) => { using (var d = new TrackForm(f)) d.ShowDialog(w); } });
            l.Add(new TTool { Cat = C, No = "11", Name = "Remove the background (AI segmentation)", Desc = "Separates the subject from the background: Robust Video Matting (people, temporal, hair-level detail), DeepLabV3 (any object class) or BiRefNet (4.2: any subject, sharp high-resolution edges, MIT). Transparent output (ProRes 4444 / WebM VP9 alpha) or a new background (colour, picture, blur).", Missing = () => VisionAi.Python == null ? "The AI runtime is not installed (AI Models > AI runtime)." : null, Run = (c, f) =>
                {
                    bool rvm = c.I("model") == 0, birefnet = c.I("model") == 2;
                    if (rvm && !File.Exists(VisionAi.RvmFile)) { c.Log("  Robust Video Matting is not installed: AI Models > Vision tools."); return null; }
                    if (birefnet && !AiExtras.BiRefNet) { c.Log("  BiRefNet is not installed: AI Models > BiRefNet."); return null; }
                    int bg = c.I("bg");
                    string bgs = bg == 0 ? "transparent" : bg == 1 ? "color:00FF00" : bg == 2 ? "color:" + (c.S("color").TrimStart('#') + "000000").Substring(0, 6) : bg == 3 ? "blur" : "image:" + c.S("image");
                    if (bg == 4 && !File.Exists(c.S("image"))) { c.Log("  choose the background picture."); return null; }
                    var ex = new Dictionary<string, object> { { "model", rvm ? "rvm" : birefnet ? "birefnet" : "deeplab" }, { "rvm", VisionAi.RvmFile }, { "bg", bgs }, { "person_only", c.B("person") },
                                                             { "birefnet", AiExtras.BiRefNetFile }, { "birefnet_dir", AiExtras.BiRefNetDir } };
                    bool alpha = bg == 0;
                    string kind = alpha ? (c.I("alpha") == 0 ? "prores4444" : "vp9alpha") : "h264";
                    string err;
                    string o = VisionAi.Process("matte", f, ex, alpha ? "alpha" : "new background", alpha ? (kind == "prores4444" ? ".mov" : ".webm") : ".mp4", kind, 0, 0, c.Progress, c.Log, c.Cancel, out err);
                    if (o == null) c.Log("  failed: " + err); else c.Image(Preview(o, 1, alpha ? "format=rgba,split[a][b];[a]drawbox=c=0x404040:t=fill[bg];[bg][b]overlay" : null));
                    return o;
                } }.Add(TParam.Pick("model", "Model", 0, "Robust Video Matting (people)", "DeepLabV3 (objects)", "BiRefNet (any subject, high resolution)")).Add(TParam.Pick("bg", "Background", 0, "Transparent (alpha)", "Green screen", "Colour (below)", "Blurred original", "Picture (below)")).Add(TParam.Text("color", "Colour (hex RRGGBB)", "FFFFFF")).Add(TParam.File("image", "Background picture", "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp")).Add(TParam.Pick("alpha", "Transparent format", 0, "ProRes 4444 MOV (editing)", "WebM VP9 alpha (web)")).Add(TParam.Bool("person", "DeepLabV3: people only")));
            l.Add(new TTool { Cat = C, No = "12", Name = "Chroma key (visual settings)", Desc = "Green / blue screen keying with a live preview: pick the key colour on the picture, tune similarity, softness and spill suppression, see the result over a checkerboard, a colour or your background.", Open = (w, h, f) => { using (var d = new ChromaKeyForm(f, h)) d.ShowDialog(w); } });
            l.Add(new TTool { Cat = C, No = "13", Name = "Depth maps (Depth Anything)", Desc = "Depth Anything V2 computes a depth map of every frame (white = near), temporally smoothed: Small (Apache-2.0, fast) or, in 4.2, Base / Large (more precise, CC-BY-NC-4.0 non-commercial; downloaded once from Hugging Face). 8-bit H.264 or 16-bit lossless FFV1 for compositing / relighting / 3D.", Missing = () => VisionAi.Missing("depth"), Run = (c, f) =>
                {
                    bool deep = c.I("fmt") == 1; string err;
                    string dm = new[] { "small", "base", "large" }[Math.Max(0, Math.Min(2, c.I("size")))];
                    if (dm != "small") c.Log("  Depth Anything V2 " + dm + ": CC-BY-NC-4.0 licence, non-commercial use only.");
                    string o = VisionAi.Process("depth", f, new Dictionary<string, object> { { "deep", deep }, { "depth_model", dm } }, "depth", deep ? ".mkv" : ".mp4", deep ? "gray16" : "gray", 0, 0, c.Progress, c.Log, c.Cancel, out err);
                    if (o == null) c.Log("  failed: " + err); else c.Image(Preview(o, 1, null));
                    return o;
                } }.Add(TParam.Pick("fmt", "Format", 0, "8-bit grey H.264 MP4", "16-bit grey FFV1 MKV (lossless)")).Add(TParam.Pick("size", "Model", 0, "Small (Apache-2.0, fast)", "Base (non-commercial)", "Large (best, non-commercial)")));
            l.Add(new TTool { Cat = C, No = "13b", Name = "Object: remove, cut out or blur (SAM 2, ProPainter, LaMa)", Desc = "4.2: draw a box around an object on a frame or a picture. SAM 2 (Meta) segments it and follows it through the video; then it is removed (ProPainter fills it from the other frames; LaMa for pictures), cut out with transparency, blurred or pixelated along its exact outline, or exported as a mask.", Missing = () => VisionAi.Missing("object"), Open = (w, h, f) => { using (var d = new ObjectForm(f)) d.ShowDialog(w); } });
        }

        // ================================================================== 3D & VR
        static void ThreeDTools(List<TTool> l)
        {
            const string C = "3D & VR";
            l.Add(new TTool { Cat = C, No = "14", Name = "2D → 3D conversion (experimental)", Desc = "Builds a stereo pair from Depth Anything depth maps (depth-image-based rendering): side-by-side, top/bottom or anaglyph. Experimental: best on shots with clear depth, moderate strength recommended.", Missing = () => VisionAi.Missing("stereo"), Run = (c, f) =>
                {
                    int lay = c.I("layout");
                    var ex = new Dictionary<string, object> { { "layout", lay == 1 ? "tb" : "sbs" }, { "strength", c.N("strength") }, { "convergence", c.N("conv") / 100.0 } };
                    string err;
                    string tmp = VisionAi.Process("stereo", f, ex, "3D " + (lay == 1 ? "TB" : "SBS"), ".mkv", "h264", 0, 0, c.Progress, c.Log, c.Cancel, out err);
                    if (tmp == null) { c.Log("  failed: " + err); return null; }
                    string tag = lay == 1 ? "top_bottom" : "left_right";
                    string chain = lay == 2 ? "stereo3d=sbsl:arcd" : lay == 3 ? "stereo3d=sbsl:sbs2l" : null;
                    string o = Fx.OutPath(f, lay == 2 ? "3D anaglyph" : lay == 3 ? "3D half SBS" : lay == 1 ? "3D TB" : "3D SBS", ".mkv");
                    int code = c.Ff("-i " + Fx.Q(tmp) + " -map 0 " + (chain != null ? "-vf " + chain + " -c:v libx264 -crf 17 -preset medium -pix_fmt yuv420p -c:a copy" : "-c copy") + " -metadata:s:v:0 stereo_mode=" + (lay == 2 ? "anaglyph_cyan_red" : tag) + " " + Fx.Q(o), Fx.Info(tmp).Duration, out err);
                    try { File.Delete(tmp); } catch { }
                    if (code != 0) { c.Log("  failed: " + err); return null; }
                    c.Image(Preview(o, 1, null));
                    return o;
                } }.Add(TParam.Pick("layout", "Output", 0, "Full side-by-side (VR headsets, 3D TVs)", "Full top/bottom", "Anaglyph red / cyan (glasses)", "Half side-by-side")).Add(TParam.Num("strength", "Depth strength (% of width)", 0.5, 8, 2.5, 0.5, 1)).Add(TParam.Num("conv", "Screen plane (0 = all behind, 100 = all in front)", 0, 100, 40)));
            l.Add(new TTool { Cat = C, No = "15", Name = "VR 180° / 360° conversion", Desc = "Converts between VR projections with FFmpeg v360: 360 camera fisheye → equirectangular, VR180, cubemap / EAC, little planet, flat view extracted from a 360 video, rotation.", Run = (c, f) =>
                {
                    string chain = Toolkit.VrModes[c.I("mode")][1].Replace("{yaw}", Fx.F(c.N("yaw"))).Replace("{pitch}", Fx.F(c.N("pitch"))).Replace("{fov}", Fx.F(c.N("fov"))).Replace("{vfov}", Fx.F(c.N("fov") * 9 / 16));
                    int w = (int)c.N("w");
                    if (w > 0) chain += ":w=" + w + ":h=" + (chain.Contains(":flat") || chain.EndsWith(":flat") ? (w * 9 / 16) & ~1 : chain.Contains("c3x2") ? (w * 2 / 3) & ~1 : chain.Contains("eac") ? (w * 2 / 3) & ~1 : (chain.Contains("hequirect") && !chain.Contains("sbs") ? w : w / 2) & ~1);
                    chain += ":interp=lanczos";
                    c.Image(Preview(f, Fx.Info(f).Duration / 2, chain));
                    return FilterOrExport(c, f, chain, "VR");
                } }.Add(TParam.Pick("mode", "Conversion", 0, Toolkit.VrModes.Select(m => m[0]).ToArray())).Add(TParam.Num("yaw", "Yaw (°)", -180, 180, 0)).Add(TParam.Num("pitch", "Pitch (°)", -90, 90, 0)).Add(TParam.Num("fov", "Field of view (°)", 30, 180, 100)).Add(TParam.Num("w", "Output width (0 = automatic)", 0, 15360, 0, 64)).Add(TParam.Bool("tofilters", "Add to the conversion filters (no export)")));
            l.Add(new TTool { Cat = C, No = "16", Name = "SBS / Top-Bottom 3D conversion", Desc = "Converts stereoscopic 3D layouts (FFmpeg stereo3d): side-by-side ↔ top/bottom, half ↔ full, anaglyph, single eye, interleaved, swapped eyes. The Matroska 3D flag is written so players switch to 3D.", Run = (c, f) =>
                {
                    string chain = Toolkit.Stereo3d[c.I("mode")][1];
                    if (c.B("tofilters") && c.Host != null) { c.Host.AddVideoFilter(chain); return null; }
                    var j = Fx.Info(f);
                    string o = Fx.OutPath(f, "3D", ".mkv"), err;
                    c.Image(Preview(f, j.Duration / 2, chain));
                    int code = c.Ff("-i " + Fx.Q(f) + " -map 0:v:0 -map 0:a? -vf " + chain + " -c:v libx264 -crf 17 -preset medium -pix_fmt yuv420p -c:a copy -metadata:s:v:0 stereo_mode=" + Toolkit.StereoTag(chain) + " " + Fx.Q(o), j.Duration, out err);
                    if (code != 0) { c.Log("  failed: " + err); return null; }
                    return o;
                } }.Add(TParam.Pick("mode", "Conversion", 0, Toolkit.Stereo3d.Select(m => m[0]).ToArray())).Add(TParam.Bool("tofilters", "Add to the conversion filters (no export)")));
        }

        // ================================================================== animated pictures, sheets, thumbnails
        static void PictureTools(List<TTool> l)
        {
            const string C = "Animations & pictures";
            l.Add(new TTool { Cat = C, No = "17", Name = "Optimised GIF / animated WebP", Desc = "Animated GIF with a palette computed for the clip (stats_mode=diff) and your dithering, or animated WebP / APNG (millions of colours, transparency). Shows the size of the result.", Run = (c, f) =>
                {
                    string[] fmt = { "gif", "webp", "apng" }; string[] ext = { ".gif", ".webp", ".png" }; string[] dith = { "sierra2_4a", "floyd_steinberg", "bayer", "none" };
                    int k = c.I("fmt");
                    double start = Math.Max(0, c.N("start")), dur = c.N("dur");
                    string o = Fx.OutPath(f, "animated", ext[k]), err;
                    string args = (start > 0 ? "-ss " + Fx.F(start) + " " : "") + (dur > 0 ? "-t " + Fx.F(dur) + " " : "") + "-i " + Fx.Q(f) + " " + Toolkit.AnimArgs(fmt[k], c.N("fps"), (int)c.N("w"), 0, (int)c.N("colors"), dith[c.I("dither")], (int)c.N("q"), c.B("loop"), null) + " " + Fx.Q(o);
                    int code = c.Ff(args, dur > 0 ? dur : Fx.Info(f).Duration - start, out err);
                    if (code != 0) { c.Log("  failed: " + err); return null; }
                    c.Log("  " + (new FileInfo(o).Length / 1024) + " KB");
                    c.Image(Preview(o, 0, null));
                    return o;
                } }.Add(TParam.Pick("fmt", "Format", 0, "GIF", "Animated WebP", "APNG")).Add(TParam.Num("start", "Start (s)", 0, 86400, 0, 0.5, 1)).Add(TParam.Num("dur", "Duration (s, 0 = all)", 0, 3600, 5, 0.5, 1)).Add(TParam.Num("fps", "Frame rate", 1, 60, 15)).Add(TParam.Num("w", "Width (px, 0 = original)", 0, 3840, 480, 16)).Add(TParam.Num("colors", "GIF colours", 8, 256, 256)).Add(TParam.Pick("dither", "GIF dithering", 0, "Sierra 2-4A (smooth)", "Floyd-Steinberg", "Bayer (small files)", "None (flat art)")).Add(TParam.Num("q", "WebP quality", 1, 100, 75)).Add(TParam.Bool("loop", "Loop forever", true)));
            l.Add(new TTool { Cat = C, No = "18", Name = "Animated stickers", Desc = "Stickers within the platform limits: square canvas with transparent padding, length and frame rate capped, quality lowered step by step until the file fits (Telegram WEBM, WhatsApp WebP, Discord APNG, Signal WebP). Optional colour key for a plain background.", Run = (c, f) =>
                {
                    var sp = Toolkit.Stickers[c.I("kind")]; string err;
                    string key = c.B("key") ? (c.S("keycol").TrimStart('#') + "00FF00").Substring(0, 6) : null;
                    string o = Toolkit.MakeSticker(f, sp, c.N("start"), key, c.Log, c.Cancel, out err);
                    if (err != null) c.Log("  " + err);
                    if (o != null) c.Image(Preview(o, 0, null));
                    return o;
                } }.Add(TParam.Pick("kind", "Platform", 0, Toolkit.Stickers.Select(s => s.Name).ToArray())).Add(TParam.Num("start", "Start (s)", 0, 86400, 0, 0.5, 1)).Add(TParam.Bool("key", "Remove a plain background colour")).Add(TParam.Text("keycol", "Background colour (hex)", "00FF00")));
            l.Add(new TTool { Cat = C, No = "19", Name = "Video contact sheet", Desc = "A grid of evenly spaced frames with their time codes and a header with the file information (size, duration, codecs). JPEG or PNG.", Run = (c, f) =>
                {
                    string o = Fx.OutPath(f, "contact sheet", c.I("fmt") == 0 ? ".jpg" : ".png"), err;
                    string r = Toolkit.ContactSheet(f, (int)c.N("cols"), (int)c.N("rows"), (int)c.N("tw"), c.B("stamps"), c.B("header"), o, l2 => c.Log("  " + l2), c.Cancel, out err);
                    if (r == null) c.Log("  failed: " + err); else c.Image(r);
                    return r;
                } }.Add(TParam.Num("cols", "Columns", 1, 12, 4)).Add(TParam.Num("rows", "Rows", 1, 20, 5)).Add(TParam.Num("tw", "Thumbnail width (px)", 120, 1280, 400, 20)).Add(TParam.Bool("stamps", "Time codes", true)).Add(TParam.Bool("header", "File information header", true)).Add(TParam.Pick("fmt", "Format", 0, "JPEG", "PNG")));
            l.Add(new TTool { Cat = C, No = "20", Name = "Automatic thumbnails", Desc = "Picks the most representative frame of each part of the video (FFmpeg thumbnail filter, black / blurry frames avoided) and saves them as JPEG, optionally with a title. 1280 px = YouTube thumbnail size.", Run = (c, f) =>
                {
                    string dir = Path.Combine(Path.GetDirectoryName(f), Path.GetFileNameWithoutExtension(f) + " - thumbnails"), err;
                    var r = Toolkit.Thumbnails(f, (int)c.N("n"), (int)c.N("w"), c.S("title"), dir, l2 => c.Log("  " + l2), c.Cancel, out err);
                    c.Log("  " + r.Count + " thumbnails");
                    if (r.Count > 0) c.Image(r[0]);
                    return r.Count > 0 ? dir : null;
                } }.Add(TParam.Num("n", "Number of thumbnails", 1, 50, 6)).Add(TParam.Num("w", "Width (px)", 160, 3840, 1280, 16)).Add(TParam.Text("title", "Title text (optional)")));
        }

        // ================================================================== chapters & metadata
        static void ChapterTools(List<TTool> l)
        {
            const string C = "Chapters & metadata";
            l.Add(new TTool { Cat = C, No = "21", Name = "Smart chapters", Desc = "Places chapters on the strongest scene changes and long pauses, at least the minimum length apart, and titles them with the first words spoken (subtitles of the file or a .srt next to it — make one with Whisper). Written into a copy (MKV / MP4) and as text.", Run = (c, f) =>
                {
                    var ch = Toolkit.SmartChapters(f, c.N("len") * 60, c.B("scenes"), c.B("pauses"), c.Cancel, c.Progress, s => c.Log("  " + s));
                    foreach (var x in ch) c.Log("  " + Fx.Time(x.Start, false) + "  " + x.Title);
                    string txt = Fx.OutPath(f, "chapters", ".txt");
                    File.WriteAllText(txt, Toolkit.ChaptersToText(ch) + "\n\n" + string.Join("\n", ch.Select(x => Fx.Time(x.Start, false).TrimStart('0', ':').PadLeft(4, '0') + " " + x.Title).ToArray()));
                    if (!c.B("write")) return txt;
                    c.Outputs.Add(txt);
                    string ext = Path.GetExtension(f).ToLowerInvariant(); if (ext != ".mkv" && ext != ".mp4" && ext != ".m4v" && ext != ".mov") ext = ".mkv";
                    string err; string o = Toolkit.WriteChapters(f, ch, Fx.OutPath(f, "chapters", ext), s => c.Log("  " + s), out err);
                    if (o == null) c.Log("  failed: " + err);
                    return o;
                } }.Add(TParam.Num("len", "Minimum chapter length (min)", 0.5, 60, 3, 0.5, 1)).Add(TParam.Bool("scenes", "Use scene changes", true)).Add(TParam.Bool("pauses", "Use pauses in the sound", true)).Add(TParam.Bool("write", "Write them into a copy of the video", true)));
            l.Add(new TTool { Cat = C, No = "22", Name = "MKV / MP4 chapter editor", Desc = "Reads, edits, adds and removes chapters (time + title), imports / exports OGM text, YouTube description lines or FFmpeg metadata, and writes them into a copy of the file without re-encoding.", Input = "video", Open = (w, h, f) => { using (var d = new ChapterEditorForm(f)) d.ShowDialog(w); } });
            l.Add(new TTool { Cat = C, No = "23", Name = "Advanced metadata editor", Desc = "Every tag of the file and of each track (title, artist, date, comment, language, track names…), default / forced flags, strip all metadata. Writes a copy without re-encoding; ExifTool is used for pictures when installed.", Input = "media", Open = (w, h, f) => { using (var d = new MetadataEditorForm(f)) d.ShowDialog(w); } });
        }

        // ================================================================== integrations
        static void IntegrationTools(List<TTool> l)
        {
            const string C = "Integrations";
            l.Add(new TTool { Cat = C, No = "24", Name = "MediaInfo", Desc = "The full MediaInfo report (MediaInfoLib through pymediainfo): every technical property of every track, as text or JSON.", Input = "media", Missing = () => Integrations.MediaInfoReady ? null : "MediaInfo is not installed: AI Models > MediaInfo / OpenImageIO / RAW.", Run = (c, f) =>
                {
                    string err; string r = Integrations.MediaInfo(f, c.I("fmt") == 1, out err);
                    if (r == null) { c.Log("  failed: " + err); return null; }
                    foreach (var line in r.Split('\n').Take(80)) c.Log("  " + line.TrimEnd());
                    string o = Fx.OutPath(f, "MediaInfo", c.I("fmt") == 1 ? ".json" : ".txt"); File.WriteAllText(o, r); return o;
                } }.Add(TParam.Pick("fmt", "Report", 0, "Text", "JSON")));
            l.Add(new TTool { Cat = C, No = "25", Name = "MKVToolNix", Desc = "Uses your MKVToolNix installation: track list (mkvmerge -J), lossless remux to MKV, extract all tracks / attachments / chapters (mkvextract), set the title in place (mkvpropedit, instant, no copy).", Missing = () => Integrations.MkvMerge != null ? null : "MKVToolNix was not found: install it from mkvtoolnix.download (Program Files or the Tools folder).", Run = (c, f) =>
                {
                    string err; string o = Integrations.Mkv(f, c.I("op"), c.S("title"), c.Log, c.Cancel, out err);
                    if (o == null && err != null) c.Log("  failed: " + err);
                    return o;
                } }.Add(TParam.Pick("op", "Operation", 0, "Track list (mkvmerge -J)", "Remux to MKV (mkvmerge)", "Extract every track + chapters + attachments", "Set the title in place (mkvpropedit)")).Add(TParam.Text("title", "Title (for mkvpropedit)")));
            l.Add(new TTool { Cat = C, No = "26", Name = "ExifTool", Desc = "Phil Harvey's ExifTool: read every tag (EXIF, XMP, IPTC, QuickTime, maker notes), remove GPS location, remove all metadata, or copy the metadata of another file — on pictures and videos.", Input = "media", Missing = () => Integrations.ExifTool != null ? null : "ExifTool is not installed: AI Models > ExifTool.", Run = (c, f) =>
                {
                    string err; string o = Integrations.Exif(f, c.I("op"), c.S("src"), c.Log, out err);
                    if (o == null && err != null) c.Log("  failed: " + err);
                    return o;
                } }.Add(TParam.Pick("op", "Operation", 0, "Read every tag (report)", "Remove GPS location (copy)", "Remove all metadata (copy)", "Copy the metadata of another file (copy)")).Add(TParam.File("src", "Metadata source file", "All files|*.*")));
            l.Add(new TTool { Cat = C, No = "27", Name = "VapourSynth", Desc = "Runs a VapourSynth script (.vpy) and encodes its output with FFmpeg. The script gets the selected video as 'src' (BestSource is installed with QTGMC). Leave the script empty to create a template next to the video.", Missing = () => Qtgmc.Python == null ? "VapourSynth is installed with QTGMC: AI Models > QTGMC." : null, Run = (c, f) =>
                {
                    string err; string o = Integrations.VapourSynth(f, c.S("script"), c.I("enc"), c.Log, c.Progress, c.Cancel, out err);
                    if (o == null && err != null) c.Log("  " + err);
                    return o;
                } }.Add(TParam.File("script", "Script (.vpy)", "VapourSynth scripts|*.vpy;*.py")).Add(TParam.Pick("enc", "Encode", 0, "H.264 MP4 (CRF 16)", "H.265 10-bit MKV", "FFV1 lossless MKV", "ProRes 422 HQ MOV")));
            l.Add(new TTool { Cat = C, No = "28", Name = "OpenImageIO", Desc = "OpenImageIO (Academy Software Foundation): detailed picture information, and conversion between EXR, TIFF, DPX, PNG, JPEG, HDR, PSD (read), JPEG 2000, WebP… with the bit depth you choose.", Input = "image", Missing = () => Integrations.MediaToolsReady ? null : "OpenImageIO is not installed: AI Models > MediaInfo / OpenImageIO / RAW.", Run = (c, f) =>
                {
                    string[] ext = { "", ".exr", ".tif", ".png", ".jpg", ".dpx", ".webp", ".hdr" };
                    string err; string o = Integrations.Oiio(f, ext[c.I("to")], new[] { "", "uint8", "uint16", "half", "float" }[c.I("bits")], c.Log, out err);
                    if (o == null && err != null) c.Log("  failed: " + err);
                    else if (o != null && (o.EndsWith(".png") || o.EndsWith(".jpg"))) c.Image(o);
                    return o;
                } }.Add(TParam.Pick("to", "Operation", 0, "Information only", "Convert to OpenEXR", "Convert to TIFF", "Convert to PNG", "Convert to JPEG", "Convert to DPX", "Convert to WebP", "Convert to Radiance HDR")).Add(TParam.Pick("bits", "Bit depth", 0, "Keep", "8-bit", "16-bit", "16-bit half float", "32-bit float")));
            l.Add(new TTool { Cat = C, No = "29", Name = "Advanced RAW pictures", Desc = "Develops camera RAW files (CR2/CR3, NEF, ARW, DNG, RAF, ORF, RW2… through LibRaw / rawpy): camera or automatic white balance, exposure, highlight recovery, demosaicing algorithm, 16-bit TIFF / PNG or linear EXR. Batch: add many files.", Input = "image", Missing = () => Integrations.MediaToolsReady ? null : "RAW support is not installed: AI Models > MediaInfo / OpenImageIO / RAW.", Run = (c, f) =>
                {
                    string err; string o = Integrations.Raw(f, c.I("wb"), c.N("ev"), c.I("hl"), c.I("demosaic"), c.I("out"), c.B("half"), c.Log, out err);
                    if (o == null) c.Log("  failed: " + err); else if (!o.EndsWith(".exr")) c.Image(Preview(o, 0, "scale=1200:-2"));
                    return o;
                } }.Add(TParam.Pick("wb", "White balance", 0, "As shot (camera)", "Automatic", "Daylight (none)")).Add(TParam.Num("ev", "Exposure (EV)", -4, 4, 0, 0.25, 2)).Add(TParam.Pick("hl", "Highlights", 2, "Clip", "Unclip", "Blend", "Rebuild")).Add(TParam.Pick("demosaic", "Demosaicing", 0, "AHD", "DCB", "VNG", "PPG", "Linear")).Add(TParam.Pick("out", "Output", 0, "16-bit TIFF", "16-bit PNG", "Linear OpenEXR (half)", "JPEG (preview)")).Add(TParam.Bool("half", "Half size (fast)")));
        }

        // ================================================================== professional exports
        static void ProTools(List<TTool> l)
        {
            const string C = "Professional export";
            l.Add(new TTool { Cat = C, No = "30", Name = "OpenEXR and DPX sequences", Desc = "Exports the video as a numbered picture sequence for VFX and grading: OpenEXR half / float (linear light), DPX 10 / 16-bit, TIFF or PNG 16-bit. One folder per video.", Run = (c, f) =>
                {
                    var j = Fx.Info(f);
                    string ext; string a = Toolkit.SeqArgs(c.I("kind"), j, out ext);
                    string dir = Path.Combine(Path.GetDirectoryName(f), Path.GetFileNameWithoutExtension(f) + " - " + ext.TrimStart('.').ToUpperInvariant());
                    Directory.CreateDirectory(dir);
                    double s = c.N("start"), d = c.N("dur");
                    string err;
                    int code = c.Ff((s > 0 ? "-ss " + Fx.F(s) + " " : "") + (d > 0 ? "-t " + Fx.F(d) + " " : "") + "-i " + Fx.Q(f) + " -map 0:v:0 " + a + " -start_number " + (int)c.N("first") + " " + Fx.Q(Path.Combine(dir, Path.GetFileNameWithoutExtension(f) + ".%07d" + ext)), d > 0 ? d : j.Duration - s, out err);
                    if (code != 0) { c.Log("  failed: " + err); return null; }
                    int n = Directory.GetFiles(dir, "*" + ext).Length;
                    c.Log("  " + n + " frames");
                    return dir;
                } }.Add(TParam.Pick("kind", "Format", 0, Toolkit.ExrKinds)).Add(TParam.Num("start", "Start (s)", 0, 86400, 0, 1, 2)).Add(TParam.Num("dur", "Duration (s, 0 = all)", 0, 86400, 0, 1, 2)).Add(TParam.Num("first", "First frame number", 0, 10000000, 1001)));
            l.Add(new TTool { Cat = C, No = "31", Name = "Editing proxies", Desc = "Light copies of your rushes for smooth editing, with the same names in a 'Proxy' folder (DaVinci Resolve, Premiere Pro, Final Cut conventions): ProRes Proxy, DNxHR LB, H.264 or MJPEG, optional burnt-in time code.", Run = (c, f) =>
                {
                    var j = Fx.Info(f);
                    string dir = Path.Combine(Path.GetDirectoryName(f), "Proxy"); Directory.CreateDirectory(dir);
                    string ext = c.I("kind") == 2 ? ".mp4" : ".mov";
                    string o = Path.Combine(dir, Path.GetFileNameWithoutExtension(f) + ext), err;
                    if (File.Exists(o) && !c.B("over")) { c.Log("  already there: " + o); return o; }
                    string rate = j.FpsNum > 0 && j.FpsDen > 0 ? j.FpsNum + "/" + j.FpsDen : "25";
                    int code = c.Ff("-i " + Fx.Q(f) + " -map 0:v:0 -map 0:a? " + Toolkit.ProxyArgs(c.I("kind"), new[] { 360, 540, 720, 1080 }[c.I("h")], c.B("tc"), rate) + " -map_metadata 0 " + (j.Timecode != null ? "-timecode " + j.Timecode + " " : "") + Fx.Q(o), j.Duration, out err);
                    if (code != 0) { c.Log("  failed: " + err); return null; }
                    return o;
                } }.Add(TParam.Pick("kind", "Codec", 0, Toolkit.ProxyKinds)).Add(TParam.Pick("h", "Height", 1, "360p", "540p", "720p", "1080p")).Add(TParam.Bool("tc", "Burn in the time code")).Add(TParam.Bool("over", "Overwrite existing proxies")));
        }

        // ================================================================== sync & editing
        static void EditTools(List<TTool> l)
        {
            const string C = "Sync & editing";
            l.Add(new TTool { Cat = C, No = "32", Name = "Automatic audio / video sync", Desc = "Lines up a separate audio recording (field recorder, lavalier, phone) with the camera's own sound by cross-correlation, then replaces or adds it in a copy of the video. First file = the video, second file = the audio.", Input = "multi", RunAll = c =>
                {
                    if (c.Files.Count < 2) { c.Log("Add the video first, then the audio recording."); return null; }
                    string v = c.Files[0], a = c.Files[1];
                    double conf; double off = Toolkit.SyncOffset(v, a, c.N("win"), c.N("lag"), out conf);
                    if (double.IsNaN(off)) { c.Log("Could not read both sounds."); return null; }
                    c.Log("Offset: " + off.ToString("+0.000;-0.000", Fx.IC) + " s  (confidence " + conf.ToString("0.0") + (conf < 4 ? " — low: check the result" : "") + ")");
                    var j = Fx.Info(v);
                    string o = Fx.OutPath(v, "synced", ".mkv"), err;
                    string inA = off >= 0 ? "-itsoffset " + Fx.F(off) + " -i " + Fx.Q(a) : "-ss " + Fx.F(-off) + " -i " + Fx.Q(a);
                    string maps = c.I("mode") == 0 ? "-map 0:v -map 1:a:0" : "-map 0:v -map 1:a:0 -map 0:a";
                    int code = c.Ff("-i " + Fx.Q(v) + " " + inA + " " + maps + " -c:v copy -c:a flac -metadata:s:a:0 title=\"Synced recording\" -shortest " + Fx.Q(o), j.Duration, out err);
                    if (code != 0) { c.Log("failed: " + err); return null; }
                    return o;
                } }.Add(TParam.Pick("mode", "Result", 0, "Replace the camera sound", "Add as first track, keep the camera sound")).Add(TParam.Num("win", "Analysed length (s)", 10, 900, 120, 10)).Add(TParam.Num("lag", "Maximum offset searched (s)", 1, 300, 30)));
            l.Add(new TTool { Cat = C, No = "33", Name = "Multi-camera sync", Desc = "Finds the offset of every camera against the first one from their sound, writes the offsets (CSV), trimmed synchronised copies, a multiview mosaic to check the sync, and can open all cameras in the multitrack editor at the right place.", Input = "multi", RunAll = c =>
                {
                    if (c.Files.Count < 2) { c.Log("Add two cameras or more (the first one is the reference)."); return null; }
                    var offs = new List<double> { 0 };
                    for (int i = 1; i < c.Files.Count; i++)
                    {
                        if (c.Cancel()) return null;
                        double conf; double off = Toolkit.SyncOffset(c.Files[0], c.Files[i], c.N("win"), c.N("lag"), out conf);
                        offs.Add(double.IsNaN(off) ? 0 : off);
                        c.Log(Path.GetFileName(c.Files[i]) + ": " + (double.IsNaN(off) ? "no sound" : off.ToString("+0.000;-0.000", Fx.IC) + " s (confidence " + conf.ToString("0.0") + ")"));
                        c.Progress(i / (double)c.Files.Count * 0.5);
                    }
                    double first = offs.Min();
                    string dir = Path.Combine(Path.GetDirectoryName(c.Files[0]), "Multicam sync"); Directory.CreateDirectory(dir);
                    var csv = new StringBuilder("file,offset_s,timeline_start_s\n");
                    for (int i = 0; i < c.Files.Count; i++) csv.Append("\"" + c.Files[i] + "\"," + offs[i].ToString("0.000", Fx.IC) + "," + (offs[i] - first).ToString("0.000", Fx.IC) + "\n");
                    File.WriteAllText(Path.Combine(dir, "offsets.csv"), csv.ToString());
                    if (c.B("copies"))
                        for (int i = 0; i < c.Files.Count; i++)
                        {
                            // every copy starts at the moment the latest camera started
                            double cut = (offs.Max() - offs[i]); string err;
                            string o = Path.Combine(dir, Path.GetFileNameWithoutExtension(c.Files[i]) + " (synced)" + Path.GetExtension(c.Files[i]));
                            c.Ff("-ss " + Fx.F(Math.Max(0, cut)) + " -i " + Fx.Q(c.Files[i]) + " -map 0 -c copy -avoid_negative_ts make_zero " + Fx.Q(o), 0, out err);
                        }
                    if (c.B("mosaic"))
                    {
                        int n = Math.Min(9, c.Files.Count), cols = n <= 4 ? 2 : 3;
                        var sb = new StringBuilder(); var lay = new List<string>();
                        string ins = "";
                        for (int i = 0; i < n; i++)
                        {
                            double cut = offs.Max() - offs[i];
                            ins += "-ss " + Fx.F(Math.Max(0, cut)) + " -t 60 -i " + Fx.Q(c.Files[i]) + " ";
                            sb.Append("[" + i + ":v:0]scale=640:360:force_original_aspect_ratio=decrease,pad=640:360:(ow-iw)/2:(oh-ih)/2,setsar=1,drawtext=" + Toolkit.FontArg() + "text='" + (i + 1) + "':x=10:y=10:fontsize=28:fontcolor=white:box=1:boxcolor=black@0.5[v" + i + "];");
                            lay.Add((i % cols) * 640 + "_" + (i / cols) * 360);
                        }
                        string inputs = string.Join("", Enumerable.Range(0, n).Select(i => "[v" + i + "]").ToArray());
                        string fc = n == 1 ? sb.ToString() + "[v0]null[m]" : sb.ToString() + inputs + "xstack=inputs=" + n + ":layout=" + string.Join("|", lay.ToArray()) + ":fill=black[m]";
                        string err; string mo = Path.Combine(dir, "multiview check.mp4");
                        c.Ff(ins + "-filter_complex \"" + fc + "\" -map \"[m]\" -map 0:a? -c:v libx264 -crf 22 -preset veryfast -pix_fmt yuv420p -c:a aac -shortest " + Fx.Q(mo), 60, out err);
                        if (File.Exists(mo)) c.Outputs.Add(mo);
                    }
                    if (c.B("editor"))
                    {
                        var files = c.Files.ToList(); var o2 = offs.Select(x => x - first).ToList();
                        Application.OpenForms[0].BeginInvoke((Action)(() => { var ed = new MultitrackForm(c.Host); ed.LoadCameras(files, o2); ed.Show(); }));
                    }
                    return dir;
                } }.Add(TParam.Num("win", "Analysed length (s)", 10, 900, 120, 10)).Add(TParam.Num("lag", "Maximum offset searched (s)", 1, 600, 60)).Add(TParam.Bool("copies", "Write trimmed synchronised copies (lossless)", true)).Add(TParam.Bool("mosaic", "Multiview check video (first 60 s)", true)).Add(TParam.Bool("editor", "Open in the multitrack editor")));
            l.Add(new TTool { Cat = C, No = "34", Name = "Multitrack editing", Desc = "A timeline with several video and audio tracks: place, trim and split clips, stack them in layers, mix the sound, render with FFmpeg.", Input = "none", Open = (w, h, f) => { var d = new MultitrackForm(h); if (f != null) d.AddMedia(new[] { f }); d.Show(); } });
            l.Add(new TTool { Cat = C, No = "35", Name = "Video transitions", Desc = "In the multitrack editor: overlap two clips on a track and choose the transition of the second one (dissolve, fade through black / white, wipes, slides, circle, pixelize, radial, zoom… — the FFmpeg xfade set).", Input = "none", Open = (w, h, f) => { var d = new MultitrackForm(h); if (f != null) d.AddMedia(new[] { f }); d.Show(); d.ShowHelp("transitions"); } });
            l.Add(new TTool { Cat = C, No = "36", Name = "Keyframe parameter animation", Desc = "In the multitrack editor: animate opacity, scale, position X / Y and volume of a clip with keyframes (linear or smooth interpolation).", Input = "none", Open = (w, h, f) => { var d = new MultitrackForm(h); if (f != null) d.AddMedia(new[] { f }); d.Show(); d.ShowHelp("keyframes"); } });
            l.Add(new TTool { Cat = C, No = "37", Name = "Graphic mask editor", Desc = "Draw rectangles, ellipses and polygons on the picture, feather and invert them, then blur, pixelate, darken, colour or keep only the masked area — exported, or added to the conversion filters.", Open = (w, h, f) => { using (var d = new MaskEditorForm(f, h)) d.ShowDialog(w); } });
        }

        // ================================================================== performance, network, automation, quality
        static void SystemTools(List<TTool> l)
        {
            const string C = "Performance & automation";
            l.Add(new TTool { Cat = C, No = "P", Name = "Forge Pipeline Studio (node editor)", Desc = "Every engine of FFmpeg Forge as nodes: QTGMC, SeedVR2, Restoration Studio, AI denoiser, AI models, RIFE, Color Studio, Audio Lab, FFmpeg filters, VapourSynth and Python nodes, conditions, branches, several outputs, cache, groups, JSON workflows to share.", Input = "none", Open = (w, h, f) => { var mf = h as MainForm; if (mf != null) mf.OpenPipelineStudio(null); else new PipelineStudioForm(h).Show(); } });
            l.Add(new TTool { Cat = C, No = "38", Name = "Compare four AI models", Desc = "The same frame processed by four engines side by side (synchronised zoom / pan): AI super-resolution models of the library, AI denoisers, FFmpeg Forge's scalers — with the time each took.", Open = (w, h, f) => { using (var d = new ModelCompareForm(f)) d.ShowDialog(w); } });
            l.Add(new TTool { Cat = C, No = "39", Name = "CPU / GPU benchmark", Desc = "Measures this computer: encoding speed of every available encoder (x264, x265, SVT-AV1, NVENC, Quick Sync, AMF), decoding and scaling, on a generated 1080p / 4K clip. Results are kept to compare.", Input = "none", Open = (w, h, f) => { using (var d = new BenchmarkForm()) d.ShowDialog(w); } });
            l.Add(new TTool { Cat = C, No = "40", Name = "Resume interrupted encodes", Desc = "With 'Resumable encoding' ticked (main window > SMART PROCESSING), long encodes are written in segments: after a crash, a power cut or Cancel, converting the same file with the same settings continues where it stopped. This tool lists and cleans the saved states.", Input = "none", Open = (w, h, f) => { using (var d = new ResumeForm()) d.ShowDialog(w); } });
            l.Add(new TTool { Cat = C, No = "41", Name = "Automatic project saving", Desc = "The queue and every setting are saved automatically (every minute and on each change); after an unexpected close FFmpeg Forge offers to restore them. Save / open projects (.forgeproj) by hand too.", Input = "none", Open = (w, h, f) => { using (var d = new ProjectForm(h)) d.ShowDialog(w); } });
            l.Add(new TTool { Cat = C, No = "42", Name = "Smart cache management", Desc = "Shows what FFmpeg Forge keeps in its temporary / cache folders (previews, LUTs, AI intermediates, resume segments, model downloads), cleans old or oversized items automatically within the limit you set.", Input = "none", Open = (w, h, f) => { using (var d = new CacheForm()) d.ShowDialog(w); } });
            l.Add(new TTool { Cat = C, No = "43", Name = "Distributed encoding", Desc = "Splits a video into segments and encodes them in parallel on this computer and on other computers of the network running the FFmpeg Forge encoding server, then joins the result losslessly.", Input = "none", Open = (w, h, f) => { using (var d = new DistributedForm(f)) d.ShowDialog(w); } });
            l.Add(new TTool { Cat = C, No = "44", Name = "LAN encoding server", Desc = "Makes this computer an encoding node for the other FFmpeg Forge computers of the network (distributed encoding). Protected by an access key; only FFmpeg Forge's own encoder settings are accepted.", Input = "none", Open = (w, h, f) => { using (var d = new ServerForm(h, true)) d.ShowDialog(w); } });
            l.Add(new TTool { Cat = C, No = "45", Name = "Local REST API", Desc = "An HTTP JSON API on this computer (localhost): add files to the queue, start / cancel, read the progress, run toolbox analyses — for scripts, Stream Deck, home automation. Protected by an access key.", Input = "none", Open = (w, h, f) => { using (var d = new ServerForm(h, false)) d.ShowDialog(w); } });
            l.Add(new TTool { Cat = C, No = "46", Name = "Forge CLI (command line)", Desc = "FFmpeg Forge from a terminal or a script: forge info / convert / scenes / silence / crop / thumbs / sheet / gif / chapters / report / check / bench / server. Writes forge.cmd next to FFmpegForge.exe.", Input = "none", Open = (w, h, f) => ForgeCli.ShowHelp(w) });
            l.Add(new TTool { Cat = C, No = "47", Name = "Third-party plugins", Desc = "Plugins are folders with a plain-text plugin.ini: FFmpeg filter presets with their own settings, external command-line tools, or presets. They appear in this toolbox. No code is loaded into FFmpeg Forge.", Input = "none", Open = (w, h, f) => { using (var d = new PluginsForm()) d.ShowDialog(w); } });
            l.Add(new TTool { Cat = C, No = "48", Name = "Preset download centre", Desc = "Browse and install conversion presets (built-in collection and online catalogues), import / export your own, apply one to the main window in one click.", Input = "none", Open = (w, h, f) => { using (var d = new PresetCenterForm(h as MainForm)) d.ShowDialog(w); } });
            const string Q = "Quality control";
            l.Add(new TTool { Cat = Q, No = "49", Name = "Technical report (HTML / JSON)", Desc = "A complete report of the file: format, every stream, loudness (EBU R128), true peak, luma levels, black / frozen segments, silences, full ffprobe data — as an HTML page and / or JSON.", Input = "media", Run = (c, f) =>
                {
                    var j = Fx.Info(f);
                    var a = c.B("measure") ? Toolkit.Analyse(j, true, true, c.Cancel, c.Progress) : null;
                    string o = null;
                    if (c.I("fmt") != 1) { o = Fx.OutPath(f, "report", ".html"); File.WriteAllText(o, Toolkit.ReportHtml(j, a, null, null), Encoding.UTF8); }
                    if (c.I("fmt") != 0) { string js = Fx.OutPath(f, "report", ".json"); File.WriteAllText(js, Toolkit.ReportJson(j, a, null, null), new UTF8Encoding(false)); if (o == null) o = js; else c.Outputs.Add(js); }
                    if (a != null) c.Log("  " + (double.IsNaN(a.Lufs) ? "" : a.Lufs.ToString("0.0") + " LUFS, ") + "Y " + a.YMin.ToString("0") + "–" + a.YMax.ToString("0") + ", black " + a.Black.Count + ", frozen " + a.Freeze.Count + ", silences " + a.Silence.Count);
                    return o;
                } }.Add(TParam.Pick("fmt", "Format", 2, "HTML", "JSON", "HTML + JSON")).Add(TParam.Bool("measure", "Measure (decodes the whole file)", true)));
            l.Add(new TTool { Cat = Q, No = "50", Name = "Broadcast compliance check", Desc = "Checks the file against a delivery profile (EBU R128, ATSC A/85, ARIB, OP-59, streaming): frame size and rate, legal video levels, out-of-gamut pixels, black / frozen picture, loudness, true peak, channels. PASS / WARNING / FAIL report in HTML and JSON.", Input = "media", Run = (c, f) =>
                {
                    var j = Fx.Info(f);
                    var p = Toolkit.Profiles[c.I("profile")];
                    var a = Toolkit.Analyse(j, true, true, c.Cancel, c.Progress);
                    var checks = Toolkit.Compliance(j, p, a);
                    foreach (var k in checks) c.Log("  " + new[] { "PASS ", "WARN ", "FAIL ", "info " }[k.Status] + k.Group + " · " + k.Name + ": " + k.Value + (k.Expected.Length > 0 ? "  (expected " + k.Expected + ")" : ""));
                    int worst = checks.Where(k => k.Status < 3).Select(k => k.Status).DefaultIfEmpty(0).Max();
                    c.Log("  RESULT: " + (worst == 0 ? "PASS" : worst == 1 ? "PASS WITH WARNINGS" : "FAIL"));
                    string o = Fx.OutPath(f, "compliance", ".html");
                    File.WriteAllText(o, Toolkit.ReportHtml(j, a, checks, p.Name), Encoding.UTF8);
                    File.WriteAllText(Path.ChangeExtension(o, ".json"), Toolkit.ReportJson(j, a, checks, p.Name), new UTF8Encoding(false));
                    return o;
                } }.Add(TParam.Pick("profile", "Delivery profile", 0, Toolkit.Profiles.Select(p => p.Name).ToArray())));
        }
    }
}
