using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.1 — Node view of the filter chains: SOURCE → video filters → ENCODER and SOURCE → audio filters → ENCODER, as
    /// connected nodes. Drag a node to change the order, double-click to edit it, right-click to enable / disable / delete.
    /// It edits the same list as the FILTERS section (and shows the advanced -filter_complex graph when one is used).
    public class NodeEditorForm : Form
    {
        readonly List<FilterEntry> filters;
        readonly Action<int> edit;           // host: edit the filter at this index
        readonly Action add;                 // host: add a filter (filter library)
        readonly Action changed;             // host: refresh its list
        readonly Func<string> complexGraph;
        readonly NodeCanvas canvas;
        readonly TextBox chain;

        public NodeEditorForm(List<FilterEntry> list, Action<int> editAt, Action addOne, Action onChanged, Func<string> graph)
        {
            filters = list; edit = editAt; add = addOne; changed = onChanged; complexGraph = graph;
            Text = "FFmpeg Forge Lite — Filter graph (node view)";
            Font = new Font("Segoe UI", 9f);
            BackColor = Theme.Bg; ForeColor = Theme.Text;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(Theme.S(1120), Theme.S(560));
            MinimumSize = new Size(Theme.S(700), Theme.S(420));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            canvas = new NodeCanvas(this) { Dock = DockStyle.Top,Height=Theme.S(320) };
            var canvasHost=new Panel{Dock=DockStyle.Fill,AutoScroll=true};canvasHost.Controls.Add(canvas);
            chain = new TextBox { Dock = DockStyle.Bottom, Height = Theme.S(78), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Card, ForeColor = Theme.Muted, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(50), BackColor = Theme.Side, Padding = new Padding(Theme.S(10), Theme.S(8), 0, 0) };
            Func<string, EventHandler, bool, FlatBtn> B = (t, h, primary) => { var b = new FlatBtn(t) { Width = Theme.S(150), Height = Theme.S(34), Primary = primary, Margin = new Padding(0, 0, Theme.S(8), 0) }; b.Click += h; btns.Controls.Add(b); return b; };
            B("+ Add filter…", (s, e) => { add(); Changed(); }, true);
            B("Edit", (s, e) => { if (canvas.Selected >= 0) { edit(canvas.Selected); Changed(); } }, false);
            B("Enable / disable", (s, e) => { if (canvas.Selected >= 0) { filters[canvas.Selected].Enabled = !filters[canvas.Selected].Enabled; Changed(); } }, false);
            B("Delete", (s, e) => { if (canvas.Selected >= 0) { filters.RemoveAt(canvas.Selected); canvas.Selected = -1; Changed(); } }, false);
            B("Close", (s, e) => Close(), false);
            var help = new Label { Dock = DockStyle.Top, Height = Theme.S(28), ForeColor = Theme.Muted, Padding = new Padding(Theme.S(12), Theme.S(6), 0, 0),
                                   Text = "Drag a node left or right to change the order · double-click to edit · right-click for more. Filters run from left to right." };
            Controls.Add(canvasHost); Controls.Add(help); Controls.Add(chain); Controls.Add(btns);
            Resize+=(s,e)=>UpdateCanvasSize();UpdateCanvasSize();
            UpdateChain();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        public List<FilterEntry> Filters { get { return filters; } }

        void UpdateCanvasSize(){int count=Math.Max(filters.Count(f=>f.Kind=='V'),filters.Count(f=>f.Kind=='A'));canvas.Dock=DockStyle.None;canvas.Width=Math.Max(ClientSize.Width-Theme.S(24),(count+2)*Theme.S(148)+Theme.S(24));}
        public void Changed() { if(canvas.Selected>=filters.Count)canvas.Selected=-1;changed();UpdateCanvasSize();canvas.Invalidate();UpdateChain(); }
        public void EditAt(int i) { edit(i); Changed(); }

        void UpdateChain()
        {
            string v = string.Join(",", filters.Where(f => f.Kind == 'V' && f.Enabled).Select(f => f.Expr).ToArray());
            string a = string.Join(",", filters.Where(f => f.Kind == 'A' && f.Enabled).Select(f => f.Expr).ToArray());
            string g = complexGraph != null ? complexGraph() : null;
            chain.Text = "-vf  " + (v.Length > 0 ? v : "(none)") + "\r\n-af  " + (a.Length > 0 ? a : "(none)") +
                         (string.IsNullOrWhiteSpace(g) ? "" : "\r\n-filter_complex  " + g.Trim());
        }

        /// Moves filter i to position "slot" among the filters of the same kind (other filters keep their place).
        public void MoveWithinKind(int i, int slot)
        {
            if(i<0||i>=filters.Count)return;
            var f = filters[i];
            var same = filters.Where(x => x.Kind == f.Kind).ToList();
            same.Remove(f);
            slot = Math.Max(0, Math.Min(same.Count, slot));
            same.Insert(slot, f);
            var positions = filters.Select((x, k) => new { x, k }).Where(p => p.x.Kind == f.Kind).Select(p => p.k).ToList();
            for (int k = 0; k < positions.Count; k++) filters[positions[k]] = same[k];
            Changed();
        }
    }

    public class NodeCanvas : Control
    {
        readonly NodeEditorForm host;
        public int Selected = -1;
        int dragIdx = -1; Point dragStart; Point dragNow; bool dragging;
        readonly List<KeyValuePair<RectangleF, int>> boxes = new List<KeyValuePair<RectangleF, int>>();

        public NodeCanvas(NodeEditorForm h)
        {
            host = h;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            var m = new ContextMenuStrip();
            m.Items.Add("Edit…", null, (s, e) => { if (Selected >= 0) host.EditAt(Selected); });
            m.Items.Add("Enable / disable", null, (s, e) => { if (Selected >= 0) { host.Filters[Selected].Enabled = !host.Filters[Selected].Enabled; host.Changed(); } });
            m.Items.Add("Delete", null, (s, e) => { if (Selected >= 0) { host.Filters.RemoveAt(Selected); Selected = -1; host.Changed(); } });
            ContextMenuStrip = m;
        }

        int Hit(Point p) { foreach (var b in boxes) if (b.Key.Contains(p)) return b.Value; return -1; }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Selected = Hit(e.Location);
            if (e.Button == MouseButtons.Left && Selected >= 0) { dragIdx = Selected; dragStart = e.Location; dragNow = e.Location; }
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragIdx >= 0 && (Math.Abs(e.X - dragStart.X) > 6 || dragging)) { dragging = true; dragNow = e.Location; Invalidate(); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragging && dragIdx >= 0)
            {
                var f = host.Filters[dragIdx];
                // slot = number of same-kind nodes whose centre is left of the drop point
                int slot = boxes.Where(b => b.Value != dragIdx && host.Filters[b.Value].Kind == f.Kind && b.Key.X + b.Key.Width / 2 < e.X).Count();
                host.MoveWithinKind(dragIdx, slot);
                Selected = host.Filters.IndexOf(f);
            }
            dragging = false; dragIdx = -1; Invalidate();
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);int i=Hit(e.Location);if(i>=0)host.EditAt(i);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);var g=e.Graphics;g.Clear(Theme.Bg);boxes.Clear();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            int w=Theme.S(122),h=Theme.S(62),gap=Theme.S(26),left=Theme.S(12);
            foreach(char kind in new[]{'V','A'}){
                int y=kind=='V'?Theme.S(52):Theme.S(196);
                TextRenderer.DrawText(g,kind=='V'?"VIDEO FILTERS":"AUDIO FILTERS",Font,new Point(left,y-Theme.S(24)),Theme.Muted);
                var chain=host.Filters.Select((f,i)=>new{f,i}).Where(x=>x.f.Kind==kind).ToArray();
                int count=chain.Length+2;
                for(int k=0;k<count;k++){
                    var rect=new Rectangle(left+k*(w+gap),y,w,h);
                    if(k>0)using(var pen=new Pen(Theme.Muted,2)){pen.EndCap=LineCap.ArrowAnchor;g.DrawLine(pen,rect.X-gap,rect.Y+h/2,rect.X-3,rect.Y+h/2);}
                    int idx=k==0||k==count-1?-1:chain[k-1].i;
                    bool enabled=idx<0||host.Filters[idx].Enabled;
                    using(var b=new SolidBrush(Theme.Card))g.FillRectangle(b,rect);
                    using(var pen=new Pen(idx>=0&&idx==Selected?Theme.Accent1:Theme.Border,idx>=0&&idx==Selected?2:1))g.DrawRectangle(pen,rect);
                    string title=k==0?"SOURCE":k==count-1?"ENCODER":host.Filters[idx].Name;
                    if(!enabled)title+=" (off)";
                    TextRenderer.DrawText(g,title,Font,new Rectangle(rect.X+4,rect.Y+4,rect.Width-8,rect.Height-8),enabled?Theme.Text:Theme.Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
                    if(idx>=0)boxes.Add(new KeyValuePair<RectangleF,int>(rect,idx));
                }
            }
            if(dragging)using(var pen=new Pen(Theme.Accent1,2)){g.DrawLine(pen,dragNow.X,Theme.S(42),dragNow.X,Theme.S(272));}
        }
    }
}
