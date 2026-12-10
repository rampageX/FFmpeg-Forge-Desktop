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
        public Action<double> Fps;
        public Func<bool> Cancel = () => false;
        public Func<string,bool> ConfirmLocalTool;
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
            tools = Toolbox.All(host!=null);
            Text = "FFmpeg Forge Lite" + " — Forge Toolbox";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; var area = Screen.FromPoint(Cursor.Position).WorkingArea; ClientSize = new Size(Math.Min(Theme.S(1340),area.Width-40),Math.Min(Theme.S(800),area.Height-80)); MinimumSize = new Size(Theme.S(900),Theme.S(560));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            toolList = new ListBox { Dock = DockStyle.Left, Width = Theme.S(245), BackColor = Theme.Side, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Theme.S(27), IntegralHeight = false };
            string lastCat = null;
            foreach (var t in tools) { if (t.Cat != lastCat) { toolList.Items.Add(t.Cat); lastCat = t.Cat; } toolList.Items.Add(t); }
            toolList.DrawItem += DrawTool;
            toolList.SelectedIndexChanged += (s, e) => { var t = toolList.SelectedItem as TTool; if (t != null) Select(t); };

            var center = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(16), Theme.S(12), Theme.S(16), Theme.S(8)), BackColor = Theme.Bg };
            title = new Label { Dock = DockStyle.Top, Height = Theme.S(34), Font = new Font("Segoe UI Semibold", 14f), ForeColor = Theme.Text };
            desc = new Label { Dock = DockStyle.Top, Height = Theme.S(84), ForeColor = Theme.Muted };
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
            parms.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(175))); parms.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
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

            var right = new Panel { Dock = DockStyle.Right, Width = Theme.S(340), BackColor = Theme.Panel, Padding = new Padding(Theme.S(10)) };
            preview = new PictureBox { Dock = DockStyle.Top, Height = Theme.S(0), Visible = false, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
            logBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var outBox = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(170), BackColor = Theme.Panel, Padding = new Padding(0, Theme.S(8), 0, 0) };
            outputs = new ListBox { Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, HorizontalScrollbar = true };
            outputs.DoubleClick += (s, e) => OpenOutput();
            var ob = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(40), BackColor = Theme.Panel, Padding = new Padding(0, Theme.S(6), 0, 0) };
            Func<string, EventHandler, FlatBtn> mk2 = (t, h) => { var b = new FlatBtn(t) { Width = Theme.S(136), Height = Theme.S(30), Margin = new Padding(0, 0, Theme.S(4), 0) }; b.Click += h; return b; };
            ob.Controls.Add(mk2("Open", (s, e) => OpenOutput()));
            ob.Controls.Add(mk2("Show in folder", (s, e) => { var o = outputs.SelectedItem as string; if (o != null) try { Process.Start("explorer.exe", "/select,\"" + o + "\""); } catch { } }));
            
            outBox.Controls.Add(outputs); outBox.Controls.Add(ob);
            outBox.Controls.Add(new Label { Text = "Results (double-click to open)", Dock = DockStyle.Top, Height = Theme.S(20), ForeColor = Theme.Muted });
            right.Controls.Add(logBox); right.Controls.Add(new Panel { Dock = DockStyle.Top, Height = Theme.S(8), BackColor = Theme.Panel }); right.Controls.Add(preview); right.Controls.Add(outBox);

            Controls.Add(center); Controls.Add(right); Controls.Add(toolList);
            if (host != null) foreach (var f in host.QueueFiles().Take(1)) AddFile(f);
            var first = tools.FirstOrDefault(t => selectTool != null && (t.Name == selectTool || t.No == selectTool)) ?? tools[0];
            toolList.SelectedItem = first;
            Log("FFmpeg Forge Lite" + " — Forge Toolbox: " + tools.Count + " tools. Choose a tool on the left, add files, set the options, Run.");
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this); }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (busy) { cancel = true; e.Cancel = true; Log("Cancelling — close again when it has stopped."); } base.OnFormClosing(e); }

        public void AddFile(string f) { if (!files.Items.Contains(f)) files.Items.Add(f); }

        void DrawTool(object s, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var it = toolList.Items[e.Index];
            var g = e.Graphics;
            bool sel = (e.State & DrawItemState.Selected) != 0 && it is TTool;
            using (var b = new SolidBrush(sel ? Theme.Selection : Theme.Side)) g.FillRectangle(b, e.Bounds);
            if (it is string)
                TextRenderer.DrawText(g, ((string)it).ToUpperInvariant(), Font, new Rectangle(e.Bounds.X + Theme.S(12), e.Bounds.Y + Theme.S(6), e.Bounds.Width, e.Bounds.Height), Theme.Cyan, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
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
            while(parms.Controls.Count>0) parms.Controls[0].Dispose(); parms.RowStyles.Clear(); inputs.Clear();
            int row = 0;
            foreach (var p in t.P)
            {
                var lbl = new Label { Text = p.Label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted, AutoEllipsis = true };
                Control c;
                switch (p.Kind)
                {
                    case "choice":
                        var cb = new DarkCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Dock = DockStyle.Fill };
                        cb.Items.AddRange(p.Choices); cb.SelectedIndex = Math.Min(p.DefI, p.Choices.Length - 1); c = cb; break;
                    case "bool":
                        c = new CheckBox { Text = "", Checked = p.DefB, Dock = DockStyle.Fill, ForeColor = Theme.Text }; break;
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
                        c = new DarkNumeric { Minimum = (decimal)p.Min, Maximum = (decimal)p.Max, Value = (decimal)Math.Max(p.Min, Math.Min(p.Max, p.Def)), Increment = (decimal)p.Step, DecimalPlaces = p.Dec, Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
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
            try { BeginInvoke((Action)(() => { var old = preview.Image; try { using(var im=Image.FromFile(png)) preview.Image=new Bitmap(im); preview.Height=Theme.S(220); preview.Visible=true; if(old!=null)old.Dispose(); } catch { } })); } catch { }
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
            if (t.Open != null) { try{t.Open(this, host, files.SelectedItem as string ?? files.Items.Cast<string>().FirstOrDefault());}catch(Exception ex){Log("Error: "+ex.Message);} return; }
            string m = t.Missing != null ? t.Missing() : null;
            if (m != null) { Log(m); return; }
            var c = Ctx();
            c.ConfirmLocalTool=message=>(bool)Invoke(new Func<bool>(()=>MessageBox.Show(this,message,"Trusted local tool",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)==DialogResult.Yes));
            if(t.No=="33"&&c.B("editor")){if(!c.B("copies")){Log("Opening the aligned editor requires retained lossless copies.");return;}c.V["timeline"]=true;}
            bool standalone = new[]{"24","25","26","28","29"}.Contains(t.No) || (t.No=="27" && String.IsNullOrWhiteSpace(c.S("script")));
            if (!standalone && (!File.Exists(Runner.FFmpeg) || !File.Exists(Runner.FFprobe))) { Log("FFmpeg was not found (main window > FFmpeg location…)."); return; }
            if (t.Input != "none" && c.Files.Count == 0) { Log("Add a file first (Add files…, From the queue, or drag files onto the list)."); return; }
            if (t.No=="31" && c.B("over") && MessageBox.Show(this,"Replace existing proxy files after successful encoding?","Editing proxies",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes) return;
            if (t.No=="25" && c.I("op")==3 && MessageBox.Show(this,"Set the title in place? This modifies the original MKV files.","MKVToolNix",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes) return;
            if (t.No=="27" && !String.IsNullOrWhiteSpace(c.S("script")) && MessageBox.Show(this,"Run this local script with your account permissions? Review it first.\n"+c.S("script"),"VapourSynth",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes) return;
            busy = true; cancel = false; bRun.Enabled = false; bCancel.Enabled = true; bar.Value = 0;
            Log("— " + t.Name);
            var sw = Stopwatch.StartNew();
            bool failed = false;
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
                            if (!File.Exists(f)) { failed = true; Log("Missing: " + f); continue; }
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
                catch (OperationCanceledException) { cancel = true; }
                catch (Exception ex) { failed = true; Log("Error: " + ex.Message); }
                double secs = sw.Elapsed.TotalSeconds;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        busy = false; bRun.Enabled = true; bCancel.Enabled = false; bar.Value = cancel || failed ? 0 : 1;
                        foreach (var o in c.Outputs.Distinct()) { if (!outputs.Items.Contains(o)) outputs.Items.Insert(0, o); Log("→ " + o); }
                        Log(cancel ? "Cancelled." : failed ? "Failed; see log." : "Finished in " + secs.ToString("0.0") + " s.");
                        if(!cancel&&!failed&&t.No=="33"&&c.B("editor"))try{string project=c.Outputs.Single(x=>Path.GetFileName(x)=="aligned.forgetimeline");MultitrackForm.OpenAligned(project,host);}catch(Exception ex){Log("Open aligned timeline: "+ex.Message);}
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        }
    }


    public static partial class Toolbox
    {
        static void OpenMainModule(IToolHost h,IWin32Window w,string id){var m=h as MainForm;if(m==null)throw new InvalidOperationException("Open this tool from the main conversion window.");m.OpenToolboxModule(id,w);}
        static string Save(TCtx c,string path,string tag,string ext,string content)
        {
            Toolkit.CheckCancel(c.Cancel);
            string dest=Fx.OutPath(path,tag,ext);
            // CreateNew refuses overwriting even if another process races with OutPath.
            using(var fs=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                using(var w=new StreamWriter(fs,new UTF8Encoding(false))) w.Write(content);
            }
            return dest;
        }

        static Job Video(string f)
        {
            var j=Fx.Info(f);
            if(!j.Probed || !j.HasVideo || !(j.Duration>0)) throw new InvalidOperationException("Readable video and duration required.");
            if(j.IsHdr || j.Is10Bit || j.PixFmt!="yuv420p") throw new InvalidOperationException("This visual analysis is currently calibrated for SDR 8-bit yuv420p.");
            return j;
        }
        static void IntegrationTools(List<TTool> l)
        {
            const string C = "Integrations";
            l.Add(new TTool { Cat = C, No = "24", Name = "MediaInfo", Desc = "The full MediaInfo report (MediaInfoLib through pymediainfo): every technical property of every track, as text or JSON.", Input = "media", Missing = () => Integrations.MediaInfoReady ? null : "Install pymediainfo in local Tools/venv.", Run = Integrations.MediaInfoReport }.Add(TParam.Pick("fmt", "Report", 0, "Text", "JSON")));
            l.Add(new TTool { Cat = C, No = "25", Name = "MKVToolNix", Desc = "Uses your MKVToolNix installation: track list (mkvmerge -J), lossless remux to MKV, extract all tracks / attachments / chapters (mkvextract), set the title in place (modifies original, confirmation required).", Missing = () => Integrations.MkvMerge != null ? null : "MKVToolNix not found in Program Files, Tools or PATH.", Run = Integrations.MkvAction }.Add(TParam.Pick("op", "Operation", 0, "Track list (mkvmerge -J)", "Remux to MKV (mkvmerge)", "Extract every track + chapters + attachments", "Set the title in place (mkvpropedit)")).Add(TParam.Text("title", "Title (for mkvpropedit)")));
            l.Add(new TTool { Cat = C, No = "26", Name = "ExifTool", Desc = "Phil Harvey's ExifTool: read every tag (EXIF, XMP, IPTC, QuickTime, maker notes), remove GPS location, remove writable metadata (retains orientation and color tags), or copy the metadata of another file — on pictures and videos.", Input = "media", Missing = () => Integrations.ExifTool != null ? null : "ExifTool not found in Tools or PATH.", Run = Integrations.ExifAction }.Add(TParam.Pick("op", "Operation", 0, "Read every tag (report)", "Remove GPS location (copy)", "Remove all metadata (copy)", "Copy the metadata of another file (copy)")).Add(TParam.File("src", "Metadata source file", "All files|*.*")));
            l.Add(new TTool { Cat = C, No = "27", Name = "VapourSynth", Desc = "Runs a VapourSynth script (.vpy) and encodes its output with FFmpeg. The script gets the selected video as 'src' (BestSource is installed with QTGMC). Leave the script empty to create a template next to the video.", Run = Integrations.VpyAction }.Add(TParam.File("script", "Script (.vpy)", "VapourSynth scripts|*.vpy;*.py")).Add(TParam.Pick("enc", "Encode", 0, "H.264 MP4 (CRF 16)", "H.265 10-bit MKV", "FFV1 lossless MKV", "ProRes 422 HQ MOV")));
            l.Add(new TTool { Cat = C, No = "28", Name = "OpenImageIO", Desc = "OpenImageIO (Academy Software Foundation): detailed picture information, and conversion between EXR, TIFF, DPX, PNG, JPEG, HDR, PSD (read), JPEG 2000, WebP… with the bit depth you choose.", Input = "image", Missing = () => Integrations.OiioReady ? null : "Install OpenImageIO in local Tools/venv.", Run = Integrations.OiioReport }.Add(TParam.Pick("to", "Operation", 0, "Information only", "Convert to OpenEXR", "Convert to TIFF", "Convert to PNG", "Convert to JPEG", "Convert to DPX", "Convert to WebP", "Convert to Radiance HDR")).Add(TParam.Pick("bits", "Bit depth", 0, "Keep", "8-bit", "16-bit", "16-bit half float", "32-bit float")));
            l.Add(new TTool { Cat = C, No = "29", Name = "Advanced RAW pictures", Desc = "Develops camera RAW files (CR2/CR3, NEF, ARW, DNG, RAF, ORF, RW2… through LibRaw / rawpy): camera or automatic white balance, exposure, highlight recovery, demosaicing algorithm, 16-bit TIFF / PNG or linear EXR. Batch: add many files.", Input = "image", Missing = () => Integrations.RawReady ? null : "Install rawpy and OpenImageIO in local Tools/venv.", Run = Integrations.RawDevelop }.Add(TParam.Pick("wb", "White balance", 0, "As shot (camera)", "Automatic", "Daylight (none)")).Add(TParam.Num("ev", "Exposure (EV)", -4, 4, 0, 0.25, 2)).Add(TParam.Pick("hl", "Highlights", 2, "Clip", "Unclip", "Blend", "Rebuild")).Add(TParam.Pick("demosaic", "Demosaicing", 0, "AHD", "DCB", "VNG", "PPG", "Linear")).Add(TParam.Pick("out", "Output", 0, "16-bit TIFF", "16-bit PNG", "Linear OpenEXR (half)", "JPEG (preview)")).Add(TParam.Bool("half", "Half size (fast)")));
        }

        public static List<TTool> All(){return All(false);}
        public static List<TTool> All(bool includePluginApply)
        {
            var l=new List<TTool>();
            const string C="Analyse";
            l.Add(new TTool {Cat=C,No="1",Name="Detect black bars",Desc="Samples 12 points; reports a suggested crop only. Review it before applying.",Run=(c,f)=>{
                var j=Video(f);int w,h,x,y;
                if(!Toolkit.CropDetect(j,out w,out h,out x,out y,c.Cancel)){c.Log("No crop suggested.");return null;}
                c.Log("crop="+w+":"+h+":"+x+":"+y);return null;
            }});
            l.Add(new TTool {Cat=C,No="CROP",Name="Remove black bars (verified copy)",Desc="Scan every decoded frame, retain the union of all detected content, align crop to chroma boundaries. Export FFV1 MKV with all audio packets copied. Tagged Rec.709 8-bit progressive CFR local MKV; no chapters/extra streams. Near-black detail may affect measurement. Add-to-filters uses one source and affects the global conversion filter list; review before encoding.",Run=CropTools.Export}
                .Add(includePluginApply?TParam.Pick("action","Action",0,"Measure only","Export cropped copy","Add to conversion filters"):TParam.Pick("action","Action",0,"Measure only","Export cropped copy")));
            l.Add(new TTool {Cat=C,No="2",Name="Detect scenes",Desc="FFmpeg scdet scene timestamps and scores in CSV, verified CFR EDL when supported, optional timecoded scene contact sheet (first 100 scenes).",Run=(c,f)=>{
                var j=Video(f);var sc=Toolkit.Scenes(f,c.N("thr"),c.N("gap"),c.Cancel,c.Progress);
                var sb=new StringBuilder("scene,start,end,score\n");var starts=new List<double>{0};starts.AddRange(sc.Where(x=>x.Key>0&&x.Key<j.Duration).Select(x=>x.Key));
                var scores=sc.Where(x=>x.Key>0&&x.Key<j.Duration).ToList();
                for(int i=0;i<starts.Count;i++) {
                    double a=starts[i],b=i+1<starts.Count?starts[i+1]:j.Duration;
                    sb.Append((i+1)+","+Fx.Time(a)+","+Fx.Time(b)+","+(i==0?"":Fx.F(scores[i-1].Value))+"\n");
                }
                c.Log((starts.Count-1)+" scene changes");string csv=Save(c,f,"scenes",".csv",sb.ToString());
                c.Outputs.Add(csv);
                try{c.Outputs.Add(SceneDelivery.Edl(c,f,sc));}catch(InvalidOperationException ex){c.Log("EDL unavailable: "+ex.Message);}
                if(c.B("sheet")&&starts.Count>1)c.Outputs.Add(ToolkitMedia.SceneSheet(c,f,starts));
                c.Progress(1);return csv;
            }}.Add(TParam.Num("thr","Sensitivity threshold",1,60,10)).Add(TParam.Num("gap","Minimum interval (s)",0.1,60,0.5,0.1,1)).Add(TParam.Bool("sheet","Make scene contact sheet",true)));
            l.Add(new TTool {Cat=C,No="3",Name="Split detected scenes",Desc="Stream copy at the next available keyframe; H.264 MP4 re-encode at scene changes; or existing frame-exact SDR CFR FFV1 MKV with optional PCM16-to-FLAC audio. Additional streams and chapters rejected.",Run=SceneDelivery.SplitByMode}
                .Add(TParam.Num("thr","Sensitivity threshold",1,60,10)).Add(TParam.Num("gap","Minimum interval (s)",0.1,600,2,0.5,1)).Add(TParam.Pick("mode","Cutting",0,"Stream copy (keyframe accurate)","Re-encode H.264 (frame accurate)","Re-encode FFV1 (verified frame accurate)")));
            l.Add(new TTool {Cat=C,No="EDL",Name="Scene EDL (CMX 3600)",Desc="Video-only non-drop frame EDL, verified CFR 24/25/30 fps, source timecode relative to first frame, record start 01:00:00:00.",Run=SceneDelivery.Edl}
                .Add(TParam.Num("thr","Sensitivity threshold",1,60,10)).Add(TParam.Num("gap","Minimum interval (s)",0.1,60,0.5,0.1,1)));
            l.Add(new TTool {Cat=C,No="4",Name="Detect silent passages",Desc="First audio stream: detect and export silence intervals. Does not modify the source.",Input="media",Run=(c,f)=>{
                var sil=Toolkit.Silences(f,c.N("db"),c.N("dur"),c.Cancel,c.Progress);
                var sb=new StringBuilder("start,end,duration\n");
                foreach(var s in sil)sb.Append(Fx.Time(s.Key)+","+Fx.Time(s.Value)+","+Fx.F(s.Value-s.Key)+"\n");
                c.Log(sil.Count+" silence intervals");return Save(c,f,"silences",".csv",sb.ToString());
            }}.Add(TParam.Num("db","Threshold (dB)",-90,-10,-40)).Add(TParam.Num("dur","Minimum duration (s)",0.1,30,0.8,0.1,1)));
            l.Add(new TTool {Cat=C,No="SCUT",Name="Cut silent passages",Desc="Remove detected silence with optional audible-edge padding. New lossless FFV1/FLAC MKV or audio-only MKA. Local PCM16/FLAC16 48 kHz; video tagged Rec.709 8-bit CFR 24/25/30/50/60 fps, up to 2 million frames, matched audio duration, no extra tracks/chapters.",Input="media",Run=SmartEditing.CutSilence}
                .Add(TParam.Num("db","Threshold (dB)",-90,-10,-40)).Add(TParam.Num("dur","Minimum silence (s)",0.1,30,0.8,0.1,1)).Add(TParam.Num("pad","Keep padding (s)",0,5,0.2,0.1,1)));
            l.Add(new TTool {Cat=C,No="5",Name="Remove duplicate frames",Desc="FFmpeg mpdecimate, lossless retained-frame FFV1. VFR keeps original timeline and copies audio; a held final frame preserves the tail. Compact shortens the timeline and explicitly omits audio. Tagged progressive Rec.709 8-bit local CFR MKV; no chapters or other tracks.",Run=DuplicateFrames.Export}
                .Add(TParam.Pick("mode","Timing",0,"VFR — keep audio and timeline","Compact — video only")).Add(TParam.Num("hi","High threshold (per pixel)",1,200,12)).Add(TParam.Num("lo","Low threshold (per pixel)",1,100,5)));
            l.Add(new TTool {Cat=C,No="7",Name="Horizontal to vertical (blurred background)",Desc="Fit the entire picture over a blurred copy of itself, 1080×1920. Conventional FFmpeg filters only, no subject detection or AI runtime.",Run=ToolkitMedia.VerticalBlur});
            l.Add(new TTool {Cat=C,No="12",Name="Chroma key (visual settings)",Desc="Pick the green/blue screen colour on the picture, tune similarity, softness, edge shrink and despill, preview transparency or background, export or add key filter to conversion.",Open=(w,h,f)=>{using(var form=new ChromaKeyForm(f,h))form.ShowDialog(w);}});
            l.Add(new TTool {Cat="Metadata",No="SMARTCH",Name="Smart chapters",Desc="Strongest scene changes and/or silence midpoints, minimum length, periodic fallback, optional local subtitle titles and OGM text. Optional packet-verified MKV/MP4/MOV copy or chapter text only; source unchanged.",Input="media",Run=SmartEditing.Chapters}
                .Add(TParam.Bool("scenes","Use scene changes",true)).Add(TParam.Bool("silence","Use silent passages",true)).Add(TParam.Bool("titles","Title from local subtitles",true)).Add(TParam.Bool("text","Export OGM text",true)).Add(TParam.Bool("write","Write into a copy",true)).Add(TParam.Num("min","Minimum chapter length (s)",1,3600,60)).Add(TParam.Num("thr","Scene threshold",1,60,10)).Add(TParam.Num("db","Silence threshold (dB)",-90,-10,-40)).Add(TParam.Num("dur","Minimum silence (s)",0.1,30,0.8,0.1,1)));
            l.Add(new TTool {Cat="Metadata",No="C",Name="Export chapter list",Desc="Read chapter start, end and title without changing the source.",Input="media",Run=(c,f)=>{
                var ch=Toolkit.ReadChapters(f);
                var data=ch.Select(x=>(object)new Dictionary<string,object>{{"start",x.Start},{"end",x.End},{"title",x.Title}}).ToList();
                c.Log(ch.Count+" chapters");return Save(c,f,"chapters",".json",MiniJson.Write(data,true));
            }});
            l.Add(new TTool {Cat="Metadata",No="22",Name="MKV / MP4 chapter editor",Desc="Edit chapter starts, ends and titles; OGM/YouTube/FFmetadata import and export. Verified copy without re-encoding.",Open=(w,h,f)=>{using(var d=new ChapterEditorForm(f))d.ShowDialog(w);}});
            l.Add(new TTool {Cat="Metadata",No="23",Name="Advanced metadata editor",Desc="Edit supported global and track text tags and default/forced flags in MKV/MP4/MOV. Verified copy; preserves encoded media.",Input="media",Open=(w,h,f)=>{using(var d=new MetadataEditorForm(f))d.ShowDialog(w);}});
            IntegrationTools(l);
            const string M="Media outputs";
            l.Add(new TTool {Cat=M,No="15",Name="VR 180 / 360 projection",Desc="Explicit projection conversion using FFmpeg v360. Tagged progressive SDR MKV; audio copied; no spherical playback metadata is authored. Output width divisible by 96.",Run=SpatialVideo.Vr}
                .Add(TParam.Pick("mode","Projection",0,SpatialVideo.VrKinds)).Add(TParam.Num("yaw","Yaw (degrees)",-180,180,0)).Add(TParam.Num("pitch","Pitch (degrees)",-90,90,0)).Add(TParam.Num("fov","Horizontal FOV",30,150,100)).Add(TParam.Num("w","Output width",96,7680,1920,96)).Add(TParam.Pick("enc","Output codec",0,"H.264 CRF17","FFV1 lossless")).Add(TParam.Bool("tofilters","Add to conversion filters (no export)",false)));
            l.Add(new TTool {Cat=M,No="16",Name="SBS / Top-Bottom 3D conversion",Desc="Explicit packed stereo layouts including row interleaved, independent eye scaling and MKV stereo flags. Tagged progressive SDR MKV with audio copied. No other streams or chapters.",Run=SpatialVideo.Stereo}
                .Add(TParam.Pick("mode","Layout",0,SpatialVideo.StereoKinds)).Add(TParam.Pick("enc","Output codec",0,"H.264 CRF17","FFV1 lossless")).Add(TParam.Bool("tofilters","Add to conversion filters (no export)",false)));
            l.Add(new TTool {Cat=M,No="17",Name="Optimised GIF / animated WebP",Desc="SDR video to GIF, animated WebP or APNG; palette/dither, clip, frame rate and size.",Run=ToolkitMedia.Animate}
                .Add(TParam.Pick("fmt","Format",0,"GIF","Animated WebP","APNG")).Add(TParam.Num("start","Start (s)",0,86400,0,0.5,1)).Add(TParam.Num("dur","Duration (s, 0 = all)",0,3600,5,0.5,1)).Add(TParam.Num("fps","Frame rate",1,60,15)).Add(TParam.Num("w","Width (0 = original)",0,3840,480,16)).Add(TParam.Num("colors","GIF colours",8,256,256)).Add(TParam.Pick("dither","GIF dithering",0,"Sierra 2-4A","Floyd-Steinberg","Bayer","None")).Add(TParam.Num("q","WebP quality",1,100,75)).Add(TParam.Bool("loop","Loop forever",true)));
            l.Add(new TTool {Cat=M,No="18",Name="Animated stickers",Desc="Upstream 4.1 platform presets: transparent square canvas, optional RGB colour key, explicit quality retries to fit the size limit. SDR 8-bit only; platform upload acceptance not guaranteed.",Run=ToolkitMedia.Sticker}
                .Add(TParam.Pick("kind","Preset",0,ToolkitMedia.StickerKinds)).Add(TParam.Num("start","Start (s)",0,86400,0,0.5,1)).Add(TParam.Bool("key","Remove background by colour",false)).Add(TParam.Text("keycol","RGB hex colour","00FF00")));
            l.Add(new TTool {Cat=M,No="19",Name="Video contact sheet",Desc="Evenly spaced SDR frames with optional time codes and file information.",Run=ToolkitMedia.Sheet}
                .Add(TParam.Num("cols","Columns",1,12,4)).Add(TParam.Num("rows","Rows",1,20,5)).Add(TParam.Num("tw","Thumbnail width",120,1280,400,20)).Add(TParam.Bool("stamps","Time codes",true)).Add(TParam.Bool("header","File information",true)).Add(TParam.Pick("fmt","Format",0,"JPEG","PNG")));
            l.Add(new TTool {Cat=M,No="20",Name="Automatic thumbnails",Desc="Representative frames from equal sections, JPEG with optional title. Does not guarantee avoidance of black or blurred frames.",Run=ToolkitMedia.Thumbnails}
                .Add(TParam.Num("n","Number of thumbnails",1,50,6)).Add(TParam.Num("w","Width (px)",160,3840,1280,16)).Add(TParam.Text("title","Optional title")));
            l.Add(new TTool {Cat=M,No="31",Name="Editing proxies",Desc="SDR editing copies in a Proxy folder; video and all audio tracks. Optional zero-based burnt-in time code; source timecode metadata preserved when present. Overwrite is opt-in. Subtitles omitted.",Run=ToolkitMedia.Proxy}
                .Add(TParam.Pick("kind","Codec",0,ToolkitMedia.ProxyKinds)).Add(TParam.Pick("h","Height",1,"360p","540p","720p","1080p")).Add(TParam.Bool("tc","Burn in the time code",false)).Add(TParam.Bool("over","Overwrite existing proxies",false)));
            l.Add(new TTool {Cat=M,No="EXR/DPX",Name="Professional image sequence",Desc="Tagged progressive Rec.709 8/10-bit video to DPX 10/16-bit, EXR half/float, TIFF or PNG 16-bit. Trim and first frame number; timing manifest, no audio. Existing linear DPX/EXR routes retained.",Run=ProfessionalSequence.Export}
                .Add(TParam.Pick("format","Image format",0,"DPX RGB 10-bit linear","OpenEXR RGB float32 linear","OpenEXR RGB half linear","DPX RGB 16-bit","TIFF RGB 16-bit","PNG RGB 16-bit")).Add(TParam.Num("start","Start (s)",0,86400,0,1,2)).Add(TParam.Num("dur","Duration (s, 0 = all)",0,86400,0,1,2)).Add(TParam.Num("first","First frame number",0,10000000,1001)));
            const string SY="Sync & editing";
            l.Add(new TTool {Cat=SY,No="32",Name="Automatic audio / video sync",Desc="Camera MKV first, separate mono/stereo audio recording second. FFT onset correlation; reject ambiguous matches. Replace or add aligned FLAC, copy video without truncation. Constant offset only.",Input="multi",RunAll=AudioSync.Sync}
                .Add(TParam.Pick("mode","Result",0,"Replace camera audio","Add as first track; keep camera audio")).Add(TParam.Num("win","Analysis window (s)",5,300,120,5)).Add(TParam.Num("lag","Maximum offset (s)",0.1,120,30,0.1,1)));
            l.Add(new TTool {Cat=SY,No="33",Name="Multi-camera sync",Desc="2-9 camera MKVs, reference first. Export offsets, optional lossless common-interval copies, 60s multiview and editable camera-cut timeline. Copies require matching tagged Rec.709 CFR and single 48kHz PCM16/FLAC16 audio. Audio sample precision; nearest video frame with residual reported. No clock drift correction.",Input="multi",RunAll=AudioSync.Multicam}
                .Add(TParam.Num("win","Analysis window (s)",5,300,120,5)).Add(TParam.Num("lag","Maximum offset (s)",0.1,120,30,0.1,1)).Add(TParam.Bool("copies","Aligned lossless copies",true)).Add(TParam.Bool("mosaic","Multiview check (up to 60s)",true)).Add(TParam.Bool("timeline","Create multicam timeline (requires copies)",false)).Add(TParam.Bool("editor","Open aligned timeline in editor (requires copies)",false)));
            l.Add(new TTool {Cat=SY,No="34",Name="Multitrack editing",Desc="Frame-based video and audio tracks, move, trim, split, mute, explicit gain, undo, project files and verified FFV1/FLAC render. Local tagged Rec.709 CFR MKV; same-track transitions, fades and clip-local keyframes available.",Input="none",Open=(w,h,f)=>{MultitrackForm.OpenFromToolbox(h,f,null);}});
            l.Add(new TTool {Cat=SY,No="35",Name="Video transitions",Desc="Open the multitrack editor and select Transition / fade. Fourteen explicit same-track overlap transitions, black fades and matching rendered preview. Audio gains remain explicit.",Input="none",Open=(w,h,f)=>{MultitrackForm.OpenFromToolbox(h,f,"transitions");}});
            l.Add(new TTool {Cat=SY,No="36",Name="Keyframe parameter animation",Desc="Open the multitrack editor and select Keyframes. Animate opacity, fit scale, XY offset and volume with linear or smooth cubic interpolation. Visual keyframes and same-track transitions cannot be combined yet.",Input="none",Open=(w,h,f)=>{MultitrackForm.OpenFromToolbox(h,f,"keyframes");}});
            l.Add(new TTool {Cat=SY,No="37",Name="Graphic mask editor",Desc="Draw rectangles, ellipses and polygons, feather/invert, nine local effects and frame range. Verified MKV export with copied audio. Tagged SDR CFR; export or add to the main conversion filters.",Open=(w,h,f)=>{using(var ed=new MaskEditorForm(f,h))ed.ShowDialog(w);}});
            l.Add(new TTool {Cat="Quality control",No="51",Name="Measured technical report",Desc="Full-file black/freeze/silence and loudness analysis. SDR 8-bit video, first audio track. Missing metrics explicitly marked.",Input="media",Run=(c,f)=>ToolkitQc.Report(c,f,false)}
                .Add(TParam.Pick("fmt","Format",2,"HTML","JSON","HTML + JSON")).Add(TParam.Bool("measure","Decode and measure",true)));
            l.Add(new TTool {Cat="Quality control",No="50",Name="Broadcast preset screening",Desc="Compare measured properties with upstream delivery presets. Not formal compliance certification; unsupported measurements remain incomplete.",Input="media",Run=(c,f)=>ToolkitQc.Report(c,f,true)}
                .Add(TParam.Pick("profile","Delivery preset",0,ToolkitQc.Profiles.Select(x=>x.Name).ToArray())));
            l.Add(new TTool {Cat="Quality control",No="49",Name="Technical inventory (JSON)",Desc="Complete FFprobe stream, format and chapter metadata. No decode, loudness or compliance assessment in this tool.",Input="media",Run=(c,f)=>Save(c,f,"inventory",".json",Toolkit.Inventory(f))});
            l.Add(new TTool {Cat="Performance",No="39",Name="CPU / GPU benchmark",Desc="18 fixed upstream encoder, scaling and decoder tests; 1080p or 4K generated video. Explicit hardware routes, verified frame counts, cancellable, saved history.",Input="none",Open=(w,h,f)=>{using(var d=new BenchmarkForm())d.ShowDialog(w);}});
            l.Add(new TTool {Cat="Performance",No="40",Name="Resumable encoding",Desc="Encode in verified 60-second segments. Cancel and rerun the same source/settings to resume. Tagged Rec.709 8-bit or BT.2020 PQ/HLG 10-bit 25/50 CFR MKV, FFV1, x264/x265/SVT-AV1, or NVENC/QSV/AMF H.264/HEVC/AV1; optional verified audio stream copy. HDR only FFV1/x265/SVT-AV1 or HEVC/AV1 NVENC; Static HDR10 metadata: x265 only; dynamic HDR side data refused. No hardware fallback.",Run=ResumeEncoding.Export}.Add(TParam.Pick("enc","Encoder",0,"FFV1 lossless","x264 CRF23","x265","SVT-AV1","NVENC H.264","NVENC HEVC","NVENC AV1","QSV H.264","QSV HEVC","QSV AV1","AMF H.264","AMF HEVC","AMF AV1")).Add(TParam.Bool("copyaudio","Copy all existing audio tracks without encoding",false))); 
            l.Add(new TTool {Cat="Performance",No="40b",Name="Manage interrupted encodes",Desc="List saved resume states, segment counts and sizes. Delete selected or all inactive checkpoints with explicit confirmation. Active encodes, source and final output files are protected.",Input="none",Open=(w,h,f)=>{using(var d=new ResumeStateForm())d.ShowDialog(w);}});
            l.Add(new TTool{Cat="Performance",No="P",Name="Forge Pipeline Studio",Desc="Local node editor, templates, branches, outputs and JSON workflows.",Input="none",Open=(w,h,f)=>{var m=h as MainForm;if(m!=null)m.OpenToolboxModule("P",w);else using(var d=new PipelineStudioForm(h))d.ShowDialog(w);}});
            l.Add(new TTool{Cat="Performance",No="41",Name="Projects / automatic saving",Desc="Save/open local projects, restore the last autosave and configure automatic saving.",Input="none",Open=(w,h,f)=>OpenMainModule(h,w,"41")});
            l.Add(new TTool{Cat="Performance",No="42",Name="Smart cache management",Desc="Review cache usage, clean inactive sessions and configure cleanup policy.",Input="none",Open=(w,h,f)=>OpenMainModule(h,w,"42")});
            l.Add(new TTool{Cat="Plugins",No="47",Name="Local plugins",Desc="Manage locally installed plugins.",Input="none",Open=(w,h,f)=>{using(var d=new LocalPluginForm(LocalPlugins.Root))d.ShowDialog(w);}});
            l.Add(new TTool{Cat="Plugins",No="48",Name="Local preset center",Desc="Browse, apply, save, import and export local presets.",Input="none",Open=(w,h,f)=>OpenMainModule(h,w,"48")});
            var pluginErrors=new List<string>();
            try{l.AddRange(LocalPlugins.Tools(LocalPlugins.Root,pluginErrors,includePluginApply));}catch(Exception ex){pluginErrors.Add(ex.Message);}
            if(pluginErrors.Count>0){string note=String.Join("; ",pluginErrors.ToArray());l.Add(new TTool{Cat="Plugins",Name="Plugin library warnings",Desc=note,Input="none",Open=(w,h,f)=>{using(var d=new LocalPluginForm(LocalPlugins.Root))d.ShowDialog(w);}});}
            return l;
        }
    }
}
