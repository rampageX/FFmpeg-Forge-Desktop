using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.1 Forge Pipeline Studio: node graph canvas.
    public class PipeCanvas : Control
    {
        public Pipeline P;
        public float Zoom = 1; public PointF Pan = new PointF(40, 20);
        public readonly HashSet<int> Sel = new HashSet<int>();
        public PGroup SelGroup;
        public PLink SelLink;
        public readonly Dictionary<int, string> RunState = new Dictionary<int, string>();
        public event EventHandler SelectionChanged, Edited, Editing;
        public event Action<PointF> AddMenuAt;
        const float NW = 210, NH = 64, PortR = 6;
        string drag; PointF dragStart, lastMouse; int linkFrom = -1, linkFromPort; PointF linkEnd; RectangleF rubber;
        Dictionary<int, PointF> origPos; RectangleF origGroup;

        public PipeCanvas() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true); BackColor = Color.FromArgb(18, 19, 23); AllowDrop = true; }

        PointF W2S(PointF w) { return new PointF(w.X * Zoom + Pan.X, w.Y * Zoom + Pan.Y); }
        PointF S2W(Point s) { return new PointF((s.X - Pan.X) / Zoom, (s.Y - Pan.Y) / Zoom); }
        RectangleF NodeRect(PNode n) { return new RectangleF(n.X, n.Y, NW, NH); }
        // vertical flow: inputs on the top edge, outputs on the bottom edge
        PointF InPort(PNode n, int i) { var t = PipelineTypes.Get(n.Type); return new PointF(n.X + NW * (i + 1) / (Math.Max(1, t.Inputs) + 1), n.Y); }
        PointF OutPort(PNode n, int i) { var t = PipelineTypes.Get(n.Type); int c = Math.Max(1, t.Outputs.Length); return new PointF(n.X + NW * (i + 1) / (c + 1), n.Y + NH); }

        static GraphicsPath Curve(PointF a, PointF b)
        {
            var g = new GraphicsPath(); float dy = Math.Max(30, Math.Abs(b.Y - a.Y) * 0.5f);
            g.AddBezier(a, new PointF(a.X, a.Y + dy), new PointF(b.X, b.Y - dy), b); return g;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor);
            if (P == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // grid
            float step = 24 * Zoom;
            if (step > 6) using (var pen = new Pen(Color.FromArgb(28, 30, 36)))
                {
                    for (float x = Pan.X % step; x < Width; x += step) g.DrawLine(pen, x, 0, x, Height);
                    for (float y = Pan.Y % step; y < Height; y += step) g.DrawLine(pen, 0, y, Width, y);
                }
            g.TranslateTransform(Pan.X, Pan.Y); g.ScaleTransform(Zoom, Zoom);
            Color[] gc = { Color.FromArgb(60, 84, 140, 200), Color.FromArgb(60, 46, 160, 110), Color.FromArgb(60, 190, 130, 50), Color.FromArgb(60, 150, 90, 190) };
            using (var f = new Font("Segoe UI Semibold", 9.5f)) using (var fs = new Font("Segoe UI", 8.5f))
            {
                foreach (var gr in P.Groups)
                {
                    var c = gc[Math.Abs(gr.Color) % gc.Length];
                    using (var path = Theme.Round(gr.R, 8)) using (var b = new SolidBrush(c)) g.FillPath(b, path);
                    using (var path = Theme.Round(gr.R, 8)) using (var pen = new Pen(gr == SelGroup ? Color.White : Color.FromArgb(160, c.R, c.G, c.B), gr == SelGroup ? 2 : 1)) g.DrawPath(pen, path);
                    g.DrawString(gr.Title, f, Brushes.White, gr.R.X + 8, gr.R.Y + 5);
                }
                foreach (var l in P.Links)
                {
                    var a = P.Node(l.From); var b = P.Node(l.To); if (a == null || b == null) continue;
                    var ta = PipelineTypes.Get(a.Type);
                    bool bypassed = b.Bypass || a.Bypass;
                    Color col = ta.Outputs.Length > 1 ? (l.FromPort == 0 ? Theme.Success : Theme.Error) : Color.FromArgb(150, 160, 180);
                    using (var path = Curve(OutPort(a, l.FromPort), InPort(b, l.ToPort)))
                    using (var pen = new Pen(l == SelLink ? Color.White : col, l == SelLink ? 3.5f : 2.2f) { DashStyle = bypassed ? DashStyle.Dash : DashStyle.Solid })
                        g.DrawPath(pen, path);
                }
                if (linkFrom >= 0) { var a = P.Node(linkFrom); using (var path = Curve(OutPort(a, linkFromPort), linkEnd)) using (var pen = new Pen(Theme.Cyan, 2) { DashStyle = DashStyle.Dash }) g.DrawPath(pen, path); }
                foreach (var n in P.Nodes)
                {
                    var t = PipelineTypes.Get(n.Type); var r = NodeRect(n);
                    string st; RunState.TryGetValue(n.Id, out st);
                    using (var sh = Theme.Round(new RectangleF(r.X + 3, r.Y + 4, r.Width, r.Height), 8)) using (var b = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillPath(b, sh);
                    using (var path = Theme.Round(r, 8)) using (var b = new SolidBrush(n.Bypass ? Color.FromArgb(70, t.Color) : t.Color)) g.FillPath(b, path);
                    Color border = st == "running" ? Theme.Cyan : st == "done" ? Theme.Success : st == "cached" ? Color.FromArgb(120, 200, 255) : st == "error" ? Theme.Error : Sel.Contains(n.Id) ? Color.White : Color.FromArgb(60, 255, 255, 255);
                    using (var path = Theme.Round(r, 8)) using (var pen = new Pen(border, Sel.Contains(n.Id) || !string.IsNullOrEmpty(st) ? 2.5f : 1) { DashStyle = n.Bypass ? DashStyle.Dash : DashStyle.Solid }) g.DrawPath(pen, path);
                    g.DrawString(n.Name + (n.Bypass ? "  (bypass)" : ""), f, Brushes.White, new RectangleF(r.X + 12, r.Y + 9, r.Width - 20, 20));
                    using (var b = new SolidBrush(Color.FromArgb(220, 235, 240, 250))) g.DrawString(PipelineTypes.Summary(n), fs, b, new RectangleF(r.X + 12, r.Y + 32, r.Width - 20, 18), new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
                    if (!string.IsNullOrEmpty(st) && st != "bypass") using (var b = new SolidBrush(Color.FromArgb(200, 0, 0, 0))) { var sz = g.MeasureString(st, fs); g.FillRectangle(b, r.Right - sz.Width - 6, r.Y - sz.Height - 1, sz.Width + 6, sz.Height); g.DrawString(st, fs, Brushes.White, r.Right - sz.Width - 3, r.Y - sz.Height - 1); }
                    if (t.Engine && n.Cache) g.DrawString("◆", fs, Brushes.White, r.Right - 18, r.Y + 10);
                    for (int i = 0; i < t.Inputs; i++) { var p = InPort(n, i); g.FillEllipse(Brushes.White, p.X - PortR, p.Y - PortR, PortR * 2, PortR * 2); }
                    for (int i = 0; i < t.Outputs.Length; i++)
                    {
                        var p = OutPort(n, i);
                        using (var b = new SolidBrush(t.Outputs.Length > 1 ? (i == 0 ? Theme.Success : Theme.Error) : Color.White)) g.FillEllipse(b, p.X - PortR, p.Y - PortR, PortR * 2, PortR * 2);
                        if (t.Outputs[i].Length > 0) g.DrawString(t.Outputs[i], fs, Brushes.White, p.X + 8, p.Y + 2);
                    }
                }
            }
            g.ResetTransform();
            if (rubber.Width > 0) using (var pen = new Pen(Theme.Cyan) { DashStyle = DashStyle.Dash }) g.DrawRectangle(pen, rubber.X, rubber.Y, rubber.Width, rubber.Height);
            TextRenderer.DrawText(g, "Right-click: add a node · drag from a port (bottom) to a port (top) to connect · wheel: zoom · middle / right drag: pan · Ctrl+drag: select · Del: delete · ×" + Zoom.ToString("0.0"), Font, new Point(8, Height - 20), Theme.Muted);
        }

        PNode HitNode(PointF w) { return P.Nodes.LastOrDefault(n => NodeRect(n).Contains(w)); }
        bool HitOut(PointF w, out PNode node, out int port)
        {
            foreach (var n in P.Nodes) { var t = PipelineTypes.Get(n.Type); for (int i = 0; i < t.Outputs.Length; i++) { var p = OutPort(n, i); if (Math.Abs(p.X - w.X) < 10 && Math.Abs(p.Y - w.Y) < 10) { node = n; port = i; return true; } } }
            node = null; port = 0; return false;
        }
        bool HitIn(PointF w, out PNode node, out int port)
        {
            foreach (var n in P.Nodes) { var t = PipelineTypes.Get(n.Type); for (int i = 0; i < t.Inputs; i++) { var p = InPort(n, i); if (Math.Abs(p.X - w.X) < 12 && Math.Abs(p.Y - w.Y) < 12) { node = n; port = i; return true; } } }
            node = null; port = 0; return false;
        }
        PLink HitLink(PointF w)
        {
            foreach (var l in P.Links)
            {
                var a = P.Node(l.From); var b = P.Node(l.To); if (a == null || b == null) continue;
                using (var path = Curve(OutPort(a, l.FromPort), InPort(b, l.ToPort))) using (var pen = new Pen(Color.Black, 10)) if (path.IsOutlineVisible(w, pen)) return l;
            }
            return null;
        }

        void Changed() { if (Edited != null) Edited(this, EventArgs.Empty); }
        void SelChanged() { if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty); Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus();
            if (P == null) return;
            var w = S2W(e.Location); lastMouse = e.Location; dragStart = w;
            if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Right && (ModifierKeys & Keys.Shift) != 0)) { drag = "pan"; return; }
            if (e.Button == MouseButtons.Right) { drag = "rpan"; return; }
            if (Editing != null) Editing(this, EventArgs.Empty);
            PNode n; int port;
            if (HitOut(w, out n, out port)) { linkFrom = n.Id; linkFromPort = port; linkEnd = w; drag = "link"; return; }
            if (HitIn(w, out n, out port))
            {
                var l = P.Links.FirstOrDefault(x => x.To == n.Id && x.ToPort == port);
                if (l != null) { P.Links.Remove(l); linkFrom = l.From; linkFromPort = l.FromPort; linkEnd = w; drag = "link"; Changed(); return; }
            }
            var hit = HitNode(w);
            if ((ModifierKeys & Keys.Control) != 0 && hit == null) { drag = "rubber"; rubber = new RectangleF(e.X, e.Y, 0, 0); return; }
            SelLink = null; SelGroup = null;
            if (hit != null)
            {
                if ((ModifierKeys & Keys.Control) != 0) { if (!Sel.Remove(hit.Id)) Sel.Add(hit.Id); }
                else if (!Sel.Contains(hit.Id)) { Sel.Clear(); Sel.Add(hit.Id); }
                drag = "move"; origPos = P.Nodes.Where(x => Sel.Contains(x.Id)).ToDictionary(x => x.Id, x => new PointF(x.X, x.Y));
                SelChanged(); return;
            }
            var link = HitLink(w);
            if (link != null) { Sel.Clear(); SelLink = link; SelChanged(); return; }
            var grp = P.Groups.LastOrDefault(gr => new RectangleF(gr.R.X, gr.R.Y, gr.R.Width, 26).Contains(w));
            if (grp != null)
            {
                Sel.Clear(); SelGroup = grp; drag = "group"; origGroup = grp.R;
                origPos = P.Nodes.Where(x => grp.R.Contains(NodeRect(x))).ToDictionary(x => x.Id, x => new PointF(x.X, x.Y));
                SelChanged(); return;
            }
            var corner = P.Groups.LastOrDefault(gr => Math.Abs(gr.R.Right - w.X) < 12 && Math.Abs(gr.R.Bottom - w.Y) < 12);
            if (corner != null) { SelGroup = corner; drag = "gresize"; origGroup = corner.R; return; }
            Sel.Clear(); SelChanged(); drag = "pan";
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (P == null || drag == null) return;
            var w = S2W(e.Location);
            switch (drag)
            {
                case "pan": case "rpan": Pan = new PointF(Pan.X + e.X - lastMouse.X, Pan.Y + e.Y - lastMouse.Y); if (drag == "rpan" && Math.Abs(e.X - lastMouse.X) + Math.Abs(e.Y - lastMouse.Y) > 0) drag = "pan!"; break;
                case "pan!": Pan = new PointF(Pan.X + e.X - lastMouse.X, Pan.Y + e.Y - lastMouse.Y); break;
                case "link": linkEnd = w; break;
                case "move": foreach (var n in P.Nodes) { PointF o; if (origPos.TryGetValue(n.Id, out o)) { n.X = Snap(o.X + w.X - dragStart.X); n.Y = Snap(o.Y + w.Y - dragStart.Y); } } break;
                case "group":
                    SelGroup.R = new RectangleF(origGroup.X + w.X - dragStart.X, origGroup.Y + w.Y - dragStart.Y, origGroup.Width, origGroup.Height);
                    foreach (var n in P.Nodes) { PointF o; if (origPos.TryGetValue(n.Id, out o)) { n.X = o.X + w.X - dragStart.X; n.Y = o.Y + w.Y - dragStart.Y; } }
                    break;
                case "gresize": SelGroup.R = new RectangleF(origGroup.X, origGroup.Y, Math.Max(120, origGroup.Width + w.X - dragStart.X), Math.Max(60, origGroup.Height + w.Y - dragStart.Y)); break;
                case "rubber": rubber = RectangleF.FromLTRB(Math.Min(e.X, rubber.X), Math.Min(e.Y, rubber.Y), Math.Max(e.X, rubber.X), Math.Max(e.Y, rubber.Y)); if (e.X < rubber.X || e.Y < rubber.Y) { } rubber = Norm(dragStartScreen(), e.Location); break;
            }
            lastMouse = e.Location; Invalidate();
        }

        PointF dragStartScreen() { return W2S(dragStart); }
        static RectangleF Norm(PointF a, Point b) { return RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)); }
        static float Snap(float v) { return (float)Math.Round(v / 12) * 12; }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (P == null) return;
            var w = S2W(e.Location);
            if (drag == "link")
            {
                PNode n; int port;
                if (HitIn(w, out n, out port) && n.Id != linkFrom) { P.Link(P.Node(linkFrom), n, linkFromPort, port); Changed(); }
                linkFrom = -1;
            }
            else if (drag == "rpan" && AddMenuAt != null) AddMenuAt(w);
            else if (drag == "rubber")
            {
                var a = S2W(new Point((int)rubber.X, (int)rubber.Y)); var b = S2W(new Point((int)rubber.Right, (int)rubber.Bottom));
                var wr = RectangleF.FromLTRB(a.X, a.Y, b.X, b.Y);
                foreach (var n in P.Nodes) if (wr.IntersectsWith(NodeRect(n))) Sel.Add(n.Id);
                rubber = RectangleF.Empty; SelChanged();
            }
            else if (drag == "move" || drag == "group" || drag == "gresize") Changed();
            drag = null; Invalidate();
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            var w = S2W(e.Location);
            var grp = P.Groups.LastOrDefault(gr => new RectangleF(gr.R.X, gr.R.Y, gr.R.Width, 26).Contains(w));
            if (grp != null) { string t = InputBox.Show("Group title:", grp.Title); if (!string.IsNullOrEmpty(t)) { if (Editing != null) Editing(this, EventArgs.Empty); grp.Title = t; Changed(); Invalidate(); } }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            var w = S2W(e.Location);
            Zoom = Math.Max(0.3f, Math.Min(2.5f, Zoom * (e.Delta > 0 ? 1.12f : 0.89f)));
            Pan = new PointF(e.X - w.X * Zoom, e.Y - w.Y * Zoom);
            Invalidate();
        }

        public void FitAll()
        {
            if (P == null || P.Nodes.Count == 0) return;
            float x0 = P.Nodes.Min(n => n.X) - 40, y0 = P.Nodes.Min(n => n.Y) - 40, x1 = P.Nodes.Max(n => n.X) + NW + 60, y1 = P.Nodes.Max(n => n.Y) + NH + 60;
            foreach (var g in P.Groups) { x0 = Math.Min(x0, g.R.X - 20); y0 = Math.Min(y0, g.R.Y - 20); x1 = Math.Max(x1, g.R.Right + 20); y1 = Math.Max(y1, g.R.Bottom + 20); }
            Zoom = Math.Max(0.3f, Math.Min(1.3f, Math.Min(Width / (x1 - x0), (Height - 24) / (y1 - y0))));
            Pan = new PointF(-x0 * Zoom + (Width - (x1 - x0) * Zoom) / 2, -y0 * Zoom + 10);
            Invalidate();
        }
    }

    public class PipelineStudioForm : Form
    {
        readonly IToolHost host;
        readonly GradeSettings[] mainGrades;
        Pipeline P = new Pipeline();
        readonly PipeCanvas canvas;
        readonly Panel inspector;
        readonly ListBox files;
        readonly TextBox logBox;
        readonly GradientBar bar;
        readonly FlatBtn runButton, stopButton;
        readonly Stack<string> undo = new Stack<string>();
        string path;
        volatile bool busy, cancel;
        bool loading;

        public static string CommunityDir { get { return Path.Combine(AppPaths.Portable ? AppPaths.AppDir : AppPaths.DataDir, "Pipelines"); } }

        public PipelineStudioForm(IToolHost host,GradeSettings[] grades=null)
        {
            this.host = host;
            mainGrades=grades==null?null:grades.Select(g=>g==null?null:g.Clone()).ToArray();
            Text = "FFmpeg Forge Lite" + " — Forge Pipeline Studio";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f); KeyPreview = true;
            StartPosition = FormStartPosition.CenterParent; var area = Screen.FromPoint(Cursor.Position).WorkingArea; ClientSize = new Size(Math.Min(Theme.S(1380),area.Width-40),Math.Min(Theme.S(820),area.Height-80)); MinimumSize = new Size(Theme.S(900),Theme.S(560));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            var bar1 = new FlowLayoutPanel { Dock = DockStyle.Top, AutoScroll = true, Height = Theme.S(60), BackColor = Theme.Side, Padding = new Padding(Theme.S(8), Theme.S(7), Theme.S(8), 0), WrapContents = false };
            Action<string, Action> tb = (t, a) => { var b = new FlatBtn(t) { Height = Theme.S(32), Width = TextRenderer.MeasureText(t, Font).Width + Theme.S(24), Margin = new Padding(0, 0, Theme.S(4), 0) }; b.Click += (s, e) => a(); bar1.Controls.Add(b); };
            tb("New", () => { if (Confirm()) SetPipeline(new Pipeline(), null); });
            tb("Templates ▾", () => TemplatesMenu());
            tb("Open…", Open);
            tb("Save…", () => Save(false));
            tb("Local library ▾",CommunityMenu);
            tb("Manage cache…",()=>{if(busy)return;var m=host as MainForm;if(m!=null)m.OpenToolboxModule("42",this);else Log("Use the main window Cache management to clean inactive cache sessions.");});

            tb("+ Node ▾", () => { var pn = canvas.Pan; AddMenu(new PointF((canvas.Width / 2 - pn.X) / canvas.Zoom, (canvas.Height / 2 - pn.Y) / canvas.Zoom)); });
            tb("Group", GroupSelection);
            tb("Bypass", () => { Snapshot(); foreach (var n in SelNodes) n.Bypass = !n.Bypass; canvas.Invalidate(); ShowNode(); });
            tb("Undo", Undo);
            tb("Fit", () => canvas.FitAll());
            tb("Check", () => { var w = P.Validate(); Log(w.Count == 0 ? "The pipeline is valid." : string.Join(Environment.NewLine, w.Select(x => "! " + x).ToArray())); });
            tb("Copy JSON", () => { Clipboard.SetText(P.ToJson()); Log("Pipeline copied."); });

            canvas = new PipeCanvas { Dock = DockStyle.Fill, P = P, Font = new Font("Segoe UI", 8.5f) };
            canvas.SelectionChanged += (s, e) => ShowNode();
            canvas.Editing += (s, e) => Snapshot();
            canvas.AddMenuAt += w => AddMenu(w);
            inspector = new Panel { Dock = DockStyle.Right, Width = Theme.S(360), BackColor = Theme.Panel, Padding = new Padding(Theme.S(12)), AutoScroll = true };
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(190), BackColor = Theme.Side, Padding = new Padding(Theme.S(8)) };
            var fp = new Panel { Dock = DockStyle.Left, Width = Theme.S(460), BackColor = Theme.Side, Padding = new Padding(0, 0, Theme.S(8), 0) };
            files = new ListBox { Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, HorizontalScrollbar = true, AllowDrop = true, SelectionMode = SelectionMode.MultiExtended };
            files.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            files.DragDrop += (s, e) => { foreach (var f in (string[])e.Data.GetData(DataFormats.FileDrop)) if (!files.Items.Contains(f)) files.Items.Add(f); };
            var fb = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(38), BackColor = Theme.Side, Padding = new Padding(0, Theme.S(4), 0, 0) };
            Action<string, Action> fbtn = (t, a) => { var b = new FlatBtn(t) { Height = Theme.S(30), Width = TextRenderer.MeasureText(t, Font).Width + Theme.S(22), Margin = new Padding(0, 0, Theme.S(4), 0) }; b.Click += (s, e) => a(); fb.Controls.Add(b); };
            fbtn("Add files…", () => { using (var d = new OpenFileDialog { Multiselect = true }) if (d.ShowDialog(this) == DialogResult.OK) foreach (var f in d.FileNames) if (!files.Items.Contains(f)) files.Items.Add(f); });
            fbtn("From the queue", () => { if (host != null) foreach (var f in host.QueueFiles()) if (!files.Items.Contains(f)) files.Items.Add(f); });
            fbtn("Remove", () => { foreach (var i in files.SelectedIndices.Cast<int>().OrderByDescending(x => x).ToList()) files.Items.RemoveAt(i); });
            fp.Controls.Add(files); fp.Controls.Add(fb);
            fp.Controls.Add(new Label { Text = "Local input files (verified video / audio routes)", Dock = DockStyle.Top, Height = Theme.S(20), ForeColor = Theme.Muted });
            logBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            bar = new GradientBar { Dock = DockStyle.Bottom, Height = Theme.S(8) };
            var runRow = new FlowLayoutPanel {Dock=DockStyle.Top, Height=Theme.S(38),WrapContents=false};
            runButton = new FlatBtn("Run pipeline…") {Width=Theme.S(132),Height=Theme.S(30),Primary=true};
            stopButton = new FlatBtn("Stop") {Width=Theme.S(76),Height=Theme.S(30),Enabled=false};
            runButton.Click += (s,e) => RunPipeline();
            stopButton.Click += (s,e) => {cancel=true;stopButton.Enabled=false;Log("Cancelling…");};
            runRow.Controls.Add(runButton);runRow.Controls.Add(stopButton);
            var logs = new Panel {Dock=DockStyle.Fill};logs.Controls.Add(logBox);logs.Controls.Add(runRow);
            bottom.Controls.Add(logs); bottom.Controls.Add(bar); bottom.Controls.Add(fp);
            Controls.Add(canvas); Controls.Add(inspector); Controls.Add(bottom); Controls.Add(bar1);
            if (host != null) foreach (var f in host.QueueFiles().Distinct(StringComparer.OrdinalIgnoreCase)) files.Items.Add(f);
            SetPipeline(PipelineTemplates.Templates()[0], null);
            Log("Pipeline Studio — verified local video/audio, SDR and selected HDR routes. Unsupported routes are rejected.");
            Log("Local video/audio processing with explicit supported format, track and filter combinations. No overwrite or silent fallback. Each output has its own FFmpeg pass.");
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this); }
        protected override void OnShown(EventArgs e) { base.OnShown(e); canvas.FitAll(); }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (busy) { cancel = true; e.Cancel = true; Log("Stopping — close again when it has stopped."); } base.OnFormClosing(e); }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (busy) return base.ProcessCmdKey(ref msg,k);
            if (ActiveControl is TextBoxBase || ActiveControl is NumericUpDown || ActiveControl is ComboBox) return base.ProcessCmdKey(ref msg, k);
            if (k == Keys.Delete) { DeleteSelection(); return true; }
            if (k == (Keys.Control | Keys.Z)) { Undo(); return true; }
            if (k == (Keys.Control | Keys.S)) { Save(false); return true; }
            if (k == (Keys.Control | Keys.D)) { Duplicate(); return true; }
            if (k == Keys.B) { Snapshot(); foreach (var n in SelNodes) n.Bypass = !n.Bypass; canvas.Invalidate(); return true; }
            return base.ProcessCmdKey(ref msg, k);
        }

        void Log(string s)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke((Action)(() => Log(s))); } catch { } return; }
            if (logBox.TextLength > 80000) logBox.Text = logBox.Text.Substring(40000);
            logBox.AppendText(s + Environment.NewLine);
        }

        IEnumerable<PNode> SelNodes { get { return P.Nodes.Where(n => canvas.Sel.Contains(n.Id)).ToList(); } }
        void PostRun(Action a)
        {
            try { if(!IsDisposed && IsHandleCreated) BeginInvoke((Action)(()=>{if(!IsDisposed)a();})); } catch(InvalidOperationException) {}
        }
        bool ApproveLocalCode(Pipeline graph)
        {
            var nodes=graph.Nodes.Where(n=>!n.Bypass&&(n.Type=="python"||n.Type=="vapoursynth"||n.Type=="avisynth")).ToArray();
            if(nodes.Length==0)return true;
            using(var f=new Form{Text="Review local Pipeline scripts",StartPosition=FormStartPosition.CenterParent,BackColor=Theme.Bg,ForeColor=Theme.Text,Font=Font,ClientSize=new Size(Theme.S(880),Theme.S(620)),MinimumSize=new Size(Theme.S(640),Theme.S(420))}){
                var warning=new Label{Dock=DockStyle.Top,Height=Theme.S(88),Padding=new Padding(Theme.S(10)),Text="These scripts execute with your Windows user permissions and are NOT sandboxed. They can access files, launch processes or use the network. Only authorize code and runtimes you trust. Permission applies to this run only.",ForeColor=Theme.Text};
                var text=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,WordWrap=false,ScrollBars=ScrollBars.Both,BackColor=Theme.Card,ForeColor=Theme.Text,Font=new Font("Consolas",9f),
                    Text=String.Join("\r\n\r\n",nodes.Select(n=>n.Name+" ["+n.Type+"]\r\nRuntime: "+(n.Type=="avisynth"?"selected FFmpeg + local AviSynth+ DLL":String.IsNullOrWhiteSpace(n.Get("runtime"))?"existing local QTGMC (VapourSynth only)":n.Get("runtime"))+"\r\n"+(n.Type=="avisynth"?"Source loader: "+PipelineTypes.Get(n.Type).Params.First(p=>p.Key=="loader").Choices[n.Int("loader",0)]+"\r\nWorking folder: "+n.Get("folder"):"Parameters: "+n.Get("params"))+"\r\n\r\n"+n.Get("code").Replace("\r\n","\n").Replace("\n","\r\n")).ToArray())};
                var buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=Theme.S(52),Padding=new Padding(Theme.S(8)),FlowDirection=FlowDirection.RightToLeft};
                var no=new FlatBtn("Cancel"){Width=Theme.S(100),Height=Theme.S(34)};no.Click+=(s,e)=>{f.DialogResult=DialogResult.Cancel;f.Close();};
                var yes=new FlatBtn("Allow this run"){Width=Theme.S(150),Height=Theme.S(34)};yes.Click+=(s,e)=>{f.DialogResult=DialogResult.OK;f.Close();};
                buttons.Controls.Add(no);buttons.Controls.Add(yes);f.Controls.Add(text);f.Controls.Add(warning);f.Controls.Add(buttons);
                f.KeyPreview=true;f.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape){f.DialogResult=DialogResult.Cancel;f.Close();}};return f.ShowDialog(this)==DialogResult.OK;
            }
        }
        void RunPipeline()
        {
            if(busy)return;
            if(!File.Exists(Runner.FFmpeg)||!File.Exists(Runner.FFprobe)){Log("Choose FFmpeg and FFprobe first.");return;}
            var inputs=files.Items.Cast<string>().ToArray();
            if(inputs.Length==0){Log("Add input files first.");return;}
            string destination;
            using(var d=new FolderBrowserDialog {Description="Choose the output folder for this run; no files will be overwritten."})
            {if(d.ShowDialog(this)!=DialogResult.OK)return;destination=d.SelectedPath;}
            string err;var graph=Pipeline.FromJson(P.ToJson(),out err);
            if(graph==null){Log(err);return;}
            bool trusted=ApproveLocalCode(graph);
            if(!trusted){Log("Local script execution not authorized.");return;}
            busy=true;cancel=false;bar.Value=0;runButton.Enabled=false;stopButton.Enabled=true;
            new Thread(()=>{
                try {
                    var plan=PipelineExec.Plan(graph,inputs,destination,Log,()=>cancel,mainGrades,trusted);
                    if(cancel)throw new OperationCanceledException();
                    Log("Preflight passed: "+plan.Count+" output(s), "+(plan.Any(x=>x.Cache!=null)?"shared verified cache where selected.":"independently encoded."));
                    PipelineExec.Execute(plan,p=>PostRun(()=>bar.Value=p),Log,()=>cancel);
                    Log("Pipeline completed.");
                } catch(OperationCanceledException){Log("Cancelled. Previously completed outputs are retained.");}
                catch(Exception ex){Log("Pipeline failed: "+ex.Message);}
                finally {PostRun(()=>{busy=false;runButton.Enabled=true;stopButton.Enabled=false;});}
            }){IsBackground=true}.Start();
        }

        void Snapshot() { undo.Push(P.ToJson()); while (undo.Count > 80) { var a = undo.ToArray().Take(80).Reverse().ToArray(); undo.Clear(); foreach (var x in a) undo.Push(x); } }
        void Undo() { if (undo.Count == 0) return; string e; var p = Pipeline.FromJson(undo.Pop(), out e); if (p != null) { P = p; canvas.P = p; canvas.Sel.Clear(); canvas.Invalidate(); ShowNode(); } }
        bool Confirm() { return P.Nodes.Count == 0 || MessageBox.Show(this, "Replace the current pipeline? (Save it first if you want to keep it.)", "FFmpeg Forge Lite", MessageBoxButtons.OKCancel) == DialogResult.OK; }

        void SetPipeline(Pipeline p, string file)
        {
            P = p; path = file; canvas.P = p; canvas.Sel.Clear(); canvas.SelLink = null; canvas.SelGroup = null; canvas.RunState.Clear();
            Text = "FFmpeg Forge Lite" + " — Forge Pipeline Studio — " + p.Name;
            undo.Clear(); ShowNode(); canvas.FitAll();
        }

        // Main-window batch entry shares the same graph editor and per-run
        // code review. Loading a script never probes or executes that script.
        public void LoadAviSynthBatch(string script,IEnumerable<string> inputs)
        {
            string local=AdvancedRecovery.RequireLocalResource(script);
            string code=LocalAviSynth.ReadScript(local);
            var selected=inputs.Select(AdvancedRecovery.RequireLocalResource).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if(selected.Length==0||selected.Length>100)throw new InvalidOperationException("Select 1–100 local source files for AviSynth.");
            SetPipeline(PipelineTemplates.AviSynthBatch(code,Path.GetDirectoryName(local)),null);
            files.Items.Clear();foreach(string input in selected)files.Items.Add(input);
            canvas.Sel.Add(P.Nodes.Single(n=>n.Type=="avisynth").Id);ShowNode();canvas.Invalidate();
            Log("AviSynth batch loaded from the main file queue; review source loader, script and Pipeline output settings. Main conversion settings are not used.");
            WarnCode(P);
        }

        public void LoadFile(string f)
        {
            try
            {
                if (new FileInfo(f).Length > 1048576) { Log("Pipeline exceeds 1 MiB."); return; }
                string e; var p = Pipeline.FromJson(File.ReadAllText(f), out e);
                if (p == null) { Log(e); return; }
                if (e != null) Log("! " + e);
                SetPipeline(p, f); Log("Opened: " + f + (p.Description.Length > 0 ? "  — " + p.Description : ""));
                WarnCode(p);
            }
            catch (Exception ex) { Log("Open: " + ex.Message); }
        }

        void WarnCode(Pipeline p)
        {
            var code = p.Nodes.Where(n => n.Type == "python" || n.Type == "vapoursynth" || n.Type == "avisynth").ToList();
            if (code.Count > 0) Log("! This pipeline contains " + code.Count + " code node(s) (" + string.Join(", ", code.Select(n => n.Name).ToArray()) + "). Read their code before running it: you must explicitly allow the scripts for each run.");
        }

        void Open()
        {
            if (!Confirm()) return;
            using (var d = new OpenFileDialog { Filter = "FFmpeg Forge pipeline|*.forgepipe;*.json|All files|*.*", InitialDirectory = Directory.Exists(CommunityDir) ? CommunityDir : "" })
                if (d.ShowDialog(this) == DialogResult.OK) LoadFile(d.FileName);
        }

        void Save(bool asCommunity)
        {
            string name = InputBox.Show("Pipeline name:", P.Name); if (string.IsNullOrEmpty(name)) return;
            P.Name = name;
            if (asCommunity) { string desc = InputBox.Show("Short description (shown to the people you share it with):", P.Description); if (desc != null) P.Description = desc; string au = InputBox.Show("Author (optional):", P.Author); if (au != null) P.Author = au; }
            string safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            if (asCommunity)
            {
                Directory.CreateDirectory(CommunityDir);
                string f = Path.Combine(CommunityDir, safe + ".forgepipe");
                if(File.Exists(f)&&MessageBox.Show(this,"Replace "+Path.GetFileName(f)+"?","Local pipeline library",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;
                File.WriteAllText(f, P.ToJson(), new UTF8Encoding(false)); path = f;
                Log("Saved in the local pipeline library: " + f);
                try { Process.Start("explorer.exe", "/select,\"" + f + "\""); } catch { }
                return;
            }
            using (var d = new SaveFileDialog { Filter = "FFmpeg Forge pipeline|*.forgepipe|JSON|*.json", FileName = path != null ? Path.GetFileName(path) : safe + ".forgepipe" })
                if (d.ShowDialog(this) == DialogResult.OK) { File.WriteAllText(d.FileName, P.ToJson(), new UTF8Encoding(false)); path = d.FileName; Log("Saved: " + d.FileName); }
            Text = "FFmpeg Forge Lite" + " — Forge Pipeline Studio — " + P.Name;
        }

        ContextMenuStrip DarkMenu2()
        {
            var m = new ContextMenuStrip { BackColor = Theme.Panel, ForeColor = Theme.Text, ShowImageMargin = false };
            m.Renderer = new ToolStripProfessionalRenderer(new DarkColors());
            return m;
        }
        class DarkColors : ProfessionalColorTable
        {
            public override Color MenuItemSelected { get { return Theme.Selection; } }
            public override Color MenuItemBorder { get { return Theme.Border; } }
            public override Color ToolStripDropDownBackground { get { return Theme.Panel; } }
            public override Color MenuBorder { get { return Theme.Border; } }
            public override Color MenuItemSelectedGradientBegin { get { return Theme.Selection; } }
            public override Color MenuItemSelectedGradientEnd { get { return Theme.Selection; } }
        }

        void Show(ContextMenuStrip m) { TransientMenu.DisposeAfterClose(this,m); m.Show(Cursor.Position); }

        public bool ImportClipboardJson(string json){
            if(busy||String.IsNullOrEmpty(json)||json.Length>1048576){Log("Invalid or oversized pipeline JSON.");return false;}
            string error;var p=Pipeline.FromJson(json,out error);
            if(p==null){Log(error);return false;}
            SetPipeline(p,null);if(error!=null)Log("! "+error);WarnCode(p);return true;
        }
        void CommunityMenu(){
            if(busy)return;
            var m=DarkMenu2();
            m.Items.Add("Save to local library…",null,(s,e)=>Save(true));
            m.Items.Add("Open local library folder",null,(s,e)=>{try{Directory.CreateDirectory(CommunityDir);Process.Start("explorer.exe",Fx.Q(CommunityDir));}catch(Exception ex){Log(ex.Message);}});
            m.Items.Add("Import clipboard JSON",null,(s,e)=>{if(Clipboard.ContainsText()&&Confirm())ImportClipboardJson(Clipboard.GetText());});
            m.Items.Add("Copy JSON",null,(s,e)=>{Clipboard.SetText(P.ToJson());Log("Pipeline copied.");});
            if(Directory.Exists(CommunityDir)){
                foreach(var f in Directory.GetFiles(CommunityDir,"*.forgepipe").OrderBy(x=>x).Take(30)){
                    string file=f;m.Items.Add(Path.GetFileNameWithoutExtension(file),null,(s,e)=>{if(Confirm())LoadFile(file);});
                }
            }
            Show(m);
        }
        void TemplatesMenu()
        {
            var m = DarkMenu2();
            foreach (var t in PipelineTemplates.Templates()) { var tt = t; m.Items.Add(t.Name, null, (s, e) => { if (Confirm()) { SetPipeline(PipelineTemplates.Templates().First(x => x.Name == tt.Name), null); Log(tt.Name + " — " + tt.Description); } }); }
            Show(m);
        }

        void AddMenu(PointF at)
        {
            var m = DarkMenu2();
            foreach (var cat in PipelineTypes.All.Select(t => t.Cat).Distinct())
            {
                var sub = new ToolStripMenuItem(cat) { ForeColor = Theme.Text, BackColor = Theme.Panel };
                foreach (var t in PipelineTypes.All.Where(x => x.Cat == cat))
                {
                    var tt = t;
                    var it = new ToolStripMenuItem(t.Title, null, (s, e) => { if (P.Nodes.Count >= 128) { Log("Node limit reached."); return; } Snapshot(); var n = P.Add(tt.Key, at.X, at.Y); canvas.Sel.Clear(); canvas.Sel.Add(n.Id); AutoLink(n); canvas.Invalidate(); ShowNode(); }) { ForeColor = Theme.Text, BackColor = Theme.Panel, ToolTipText = t.Desc };
                    sub.DropDownItems.Add(it);
                }
                sub.DropDown.BackColor = Theme.Panel;
                m.Items.Add(sub);
            }
            Show(m);
        }

        /// A new node is connected after the selected one (when it was the only one selected before).
        PNode lastSelected;
        void AutoLink(PNode n)
        {
            var prev = lastSelected;
            if (prev != null && !P.Nodes.Contains(prev)) return;
            if (prev == null || prev == n) return;
            var tp = PipelineTypes.Get(prev.Type); var tn = PipelineTypes.Get(n.Type);
            if (tp.Outputs.Length == 0 || tn.Inputs == 0) return;
            // insert between the previous node and what followed it
            var next = P.Links.Where(l => l.From == prev.Id && l.FromPort == 0).ToList();
            P.Link(prev, n);
            if (tn.Outputs.Length > 0) foreach (var l in next) { P.Links.Remove(l); P.Links.Add(new PLink { From = n.Id, FromPort = 0, To = l.To, ToPort = l.ToPort }); }
            n.X = prev.X; n.Y = prev.Y + 110;
            foreach (var l in next) { var t = P.Node(l.To); if (t != null && t.Y <= n.Y + 60) ShiftDown(t, 110); }
        }
        void ShiftDown(PNode n, float dy) { n.Y += dy; foreach (var l in P.Links.Where(x => x.From == n.Id)) { var t = P.Node(l.To); if (t != null && t.Y < n.Y + 60) ShiftDown(t, dy); } }

        void DeleteSelection()
        {
            Snapshot();
            if (canvas.SelLink != null) { P.Links.Remove(canvas.SelLink); canvas.SelLink = null; }
            else if (canvas.SelGroup != null) { P.Groups.Remove(canvas.SelGroup); canvas.SelGroup = null; }
            else
            {
                foreach (var n in SelNodes)
                {
                    // keep the chain connected: input → outputs of the deleted node
                    var inL = P.Links.FirstOrDefault(l => l.To == n.Id && l.ToPort == 0);
                    var outs = P.Links.Where(l => l.From == n.Id).ToList();
                    P.Links.RemoveAll(l => l.From == n.Id || l.To == n.Id);
                    if (inL != null) foreach (var o in outs) P.Links.Add(new PLink { From = inL.From, FromPort = inL.FromPort, To = o.To, ToPort = o.ToPort });
                    P.Nodes.Remove(n);
                }
                canvas.Sel.Clear();
            }
            canvas.Invalidate(); ShowNode();
        }

        void Duplicate()
        {
            if (P.Nodes.Count + SelNodes.Count() > 128) { Log("Node limit reached."); return; }
            Snapshot();
            var map = new Dictionary<int, int>();
            foreach (var n in SelNodes) { var c = P.Add(n.Type, n.X + 40, n.Y + 40); c.Name = n.Name; c.Bypass = n.Bypass; c.Cache = n.Cache; c.P = new Dictionary<string, string>(n.P); map[n.Id] = c.Id; }
            foreach (var l in P.Links.ToList()) if (map.ContainsKey(l.From) && map.ContainsKey(l.To)) P.Links.Add(new PLink { From = map[l.From], FromPort = l.FromPort, To = map[l.To], ToPort = l.ToPort });
            canvas.Sel.Clear(); foreach (var v in map.Values) canvas.Sel.Add(v);
            canvas.Invalidate();
        }

        void GroupSelection()
        {
            var sel = SelNodes.ToList();
            if (sel.Count == 0) { Log("Select nodes first (Ctrl+click or Ctrl+drag), then Group."); return; }
            Snapshot();
            float x0 = sel.Min(n => n.X) - 20, y0 = sel.Min(n => n.Y) - 40, x1 = sel.Max(n => n.X) + 230, y1 = sel.Max(n => n.Y) + 84;
            if (P.Groups.Count >= 64) { Log("Group limit reached."); return; }
            string t = InputBox.Show("Group title:", "Group " + (P.Groups.Count + 1));
            P.Groups.Add(new PGroup { Title = string.IsNullOrEmpty(t) ? "Group" : t, R = RectangleF.FromLTRB(x0, y0, x1, y1), Color = P.Groups.Count });
            canvas.Invalidate();
        }

        // ------------------------------------------------------------------ inspector
        void ShowNode()
        {
            loading = true;
            inspector.SuspendLayout();
            while (inspector.Controls.Count > 0) inspector.Controls[0].Dispose();
            var sel = SelNodes.ToList();
            lastSelected = sel.Count == 1 ? sel[0] : null;
            Action<Control> add = c => { inspector.Controls.Add(c); c.BringToFront(); };
            Action<string> head = t => add(new Label { Text = t, Dock = DockStyle.Top, Height = Theme.S(30), Font = new Font("Segoe UI Semibold", 10.5f), ForeColor = Theme.Cyan, TextAlign = ContentAlignment.BottomLeft });
            if (sel.Count != 1)
            {
                head(P.Name);
                add(new Label { Dock = DockStyle.Top, Height = Theme.S(320), ForeColor = Theme.Muted, Text = (P.Description.Length > 0 ? P.Description + "\n\n" : "") + P.Nodes.Count + " nodes, " + P.Links.Count + " links, " + P.Groups.Count + " groups.\n\n" +
                    "• Right-click the canvas (or + Node) to add a node; with one node selected, the new node is inserted after it.\n• Drag from an output port (bottom of a node) to an input port (top).\n• A condition has two outputs (yes / no); 'Join branches' merges them again.\n• Several Encoder nodes describe multiple outputs.\n• Bypass (B) skips a node; ◆ = materialisation point.\n• Ctrl+drag selects, Group frames the selection, Ctrl+D duplicates." });
                inspector.ResumeLayout(); loading = false; return;
            }
            var n = sel[0]; var t0 = PipelineTypes.Get(n.Type);
            head(t0.Title);
            add(new Label { Text = t0.Desc, Dock = DockStyle.Top, Height = Theme.S(58), ForeColor = Theme.Muted });
            var name = new TextBox { Dock = DockStyle.Top, Text = n.Name, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            name.TextChanged += (s, e) => { if (!loading) { n.Name = name.Text; canvas.Invalidate(); } };
            add(new Label { Text = "Name", Dock = DockStyle.Top, Height = Theme.S(20), ForeColor = Theme.Muted }); add(name);
            var byp = new CheckBox { Text = "Bypass (pass the video through unchanged)", Dock = DockStyle.Top, Height = Theme.S(28), Checked = n.Bypass, ForeColor = Theme.Text };
            byp.CheckedChanged += (s, e) => { if (!loading) { Snapshot(); n.Bypass = byp.Checked; canvas.Invalidate(); } };
            if (t0.Inputs > 0 && n.Type != "join") add(byp);
            if (t0.Engine)
            {
                var cache = new CheckBox { Text = "Cache the result (reuse within the current run)", Dock = DockStyle.Top, Height = Theme.S(28), Checked = n.Cache, ForeColor = Theme.Text };
                cache.CheckedChanged += (s, e) => { if (!loading) { n.Cache = cache.Checked; canvas.Invalidate(); } };
                add(cache);
            }
            if(n.Type=="avisynth"){
                var loadAvs=new FlatBtn("Load local .avs…"){Dock=DockStyle.Top,Height=Theme.S(32)};
                loadAvs.Click+=(sender,eventArgs)=>{
                    using(var d=new OpenFileDialog{Filter="AviSynth script|*.avs"})if(d.ShowDialog(this)==DialogResult.OK){
                        try{
                            string path=AdvancedRecovery.RequireLocalResource(d.FileName);
                            string code=LocalAviSynth.ReadScript(path);
                            Snapshot();n.P["code"]=code.Replace("\r\n","\n");n.P["folder"]=Path.GetDirectoryName(path);ShowNode();canvas.Invalidate();
                        }catch(Exception error){Log("AviSynth import failed: "+error.Message);}
                    }
                };
                add(loadAvs);
            }
            foreach (var p in t0.Params)
            {
                if (p.Kind == "hidden") continue;
                var pp = p;
                add(new Label { Text = p.Label, Dock = DockStyle.Top, Height = Theme.S(22), ForeColor = Theme.Muted, TextAlign = ContentAlignment.BottomLeft });
                Control c;
                switch (p.Kind)
                {
                    case "choice":
                        var cb = new DarkCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Dock = DockStyle.Top, DropDownWidth = Theme.S(420) };
                        cb.Items.AddRange(p.Choices); cb.SelectedIndex = Math.Max(0, Math.Min(p.Choices.Length - 1, n.Int(p.Key, p.DefI)));
                        cb.SelectedIndexChanged += (s, e) => Set(n, pp.Key, cb.SelectedIndex.ToString()); c = cb; break;
                    case "bool":
                        var ch = new CheckBox { Text = "", Checked = n.Bool(p.Key, p.DefB), Dock = DockStyle.Top, Height = Theme.S(24), ForeColor = Theme.Text };
                        ch.CheckedChanged += (s, e) => Set(n, pp.Key, ch.Checked ? "1" : "0"); c = ch; break;
                    case "num":
                        var nu = new DarkNumeric { Minimum = (decimal)p.Min, Maximum = (decimal)p.Max, DecimalPlaces = p.Dec, Increment = (decimal)p.Step, Value = (decimal)Math.Max(p.Min, Math.Min(p.Max, n.Num(p.Key, p.Def))), Dock = DockStyle.Top, BackColor = Theme.Card, ForeColor = Theme.Text };
                        nu.ValueChanged += (s, e) => Set(n, pp.Key, Fx.F((double)nu.Value)); c = nu; break;
                    case "code":
                        var code = new TextBox { Multiline = true, Dock = DockStyle.Top, Height = Theme.S(220), Text = n.Get(p.Key, p.DefS).Replace("\r\n", "\n").Replace("\n", "\r\n"), BackColor = Theme.Card, ForeColor = Theme.Text, Font = new Font("Consolas", 9f), ScrollBars = ScrollBars.Both, WordWrap = false, AcceptsTab = true, AcceptsReturn = true };
                        code.TextChanged += (s, e) => Set(n, pp.Key, code.Text.Replace("\r\n", "\n")); c = code; break;
                    case "file":
                    case "folder":
                        var pn = new Panel { Dock = DockStyle.Top, Height = Theme.S(28), BackColor = Theme.Panel };
                        var tb = new TextBox { Dock = DockStyle.Fill, Text = n.Get(p.Key), BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
                        var bb = new FlatBtn("…") { Dock = DockStyle.Right, Width = Theme.S(36) };
                        bb.Click += (s, e) =>
                        {
                            if (pp.Kind == "folder") { using (var d = new FolderBrowserDialog()) if (d.ShowDialog(this) == DialogResult.OK) tb.Text = d.SelectedPath; }
                            else using (var d = new OpenFileDialog { Filter = pp.Filter ?? "All files|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) tb.Text = d.FileName;
                        };
                        tb.TextChanged += (s, e) => Set(n, pp.Key, tb.Text);
                        pn.Controls.Add(tb); pn.Controls.Add(bb); c = pn; break;
                    default:
                        var tx = new TextBox { Dock = DockStyle.Top, Text = n.Get(p.Key, p.DefS), BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
                        tx.TextChanged += (s, e) => Set(n, pp.Key, tx.Text); c = tx; break;
                }
                add(c);
            }
            if (n.Type == "color")
            {
                var b = new FlatBtn("Edit the node's grade in Color Studio…") { Dock = DockStyle.Top, Height = Theme.S(34), Primary = true, Margin = new Padding(0, Theme.S(8), 0, 0) };
                b.Click += (s, e) => EditGrade(n);
                add(new Panel { Dock = DockStyle.Top, Height = Theme.S(8), BackColor = Theme.Panel }); add(b);
            }
            if(n.Type=="python"){
                var reset=new FlatBtn("Reset to the template"){Dock=DockStyle.Top,Height=Theme.S(32)};
                reset.Click+=(s,e)=>{Snapshot();n.P["code"]=t0.Params.First(x=>x.Key=="code").DefS;ShowNode();canvas.Invalidate();};add(reset);
            }
            inspector.ResumeLayout();
            loading = false;
        }

        void Set(PNode n, string k, string v) { if (loading) return; n.P[k] = v; canvas.Invalidate(); }

        void EditGrade(PNode n)
        {
            string f = files.SelectedItem as string ?? files.Items.Cast<string>().FirstOrDefault();
            if (f == null || !File.Exists(f)) { Log("Add a video to the file list first (Color Studio grades a frame of it)."); return; }
            var j = new Job { Path = f }; Runner.Probe(j);
            var g = GradeSettings.Parse(n.Get("grade")) ?? new GradeSettings { Name = "A" };

            var vers = new[] { g, new GradeSettings { Name = "B" }, new GradeSettings { Name = "C" }, new GradeSettings { Name = "D" } };
            using (var d = new ColorStudioForm(j, vers, 0))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                if(!string.IsNullOrEmpty(d.Versions[d.Current].MatchLut)){Log("Auto Color Match is not serialized in node grades; export it as a LUT first.");return;}
                Snapshot();
                n.P["grade"] = d.Versions[d.Current].Serialize(); n.P["src"] = "4";
                ShowNode(); canvas.Invalidate();
                Log(n.Name + ": the node now uses its own grade.");
            }
        }

    }
}
