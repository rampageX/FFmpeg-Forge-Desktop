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
            Text = AppInfo.Name + " — Filter graph (node view)";
            Font = new Font("Segoe UI", 9f);
            BackColor = Theme.Bg; ForeColor = Theme.Text;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(Theme.S(1120), Theme.S(560));
            MinimumSize = new Size(Theme.S(700), Theme.S(420));
            AppIcon.Apply(this);
            canvas = new NodeCanvas(this) { Dock = DockStyle.Fill };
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
            Controls.Add(canvas); Controls.Add(help); Controls.Add(chain); Controls.Add(btns);
            UpdateChain();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        public List<FilterEntry> Filters { get { return filters; } }

        public void Changed() { changed(); canvas.Invalidate(); UpdateChain(); }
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
        protected override void OnDoubleClick(EventArgs e) { if (Selected >= 0) host.EditAt(Selected); }

        void Node(Graphics g, RectangleF r, string title, string sub, Color accent, bool selected, bool enabled, bool fixedNode)
        {
            using (var p = Theme.Round(r, Theme.S(8)))
            {
                using (var b = new SolidBrush(fixedNode ? Theme.Side : Theme.Panel)) g.FillPath(b, p);
                using (var pen = new Pen(selected ? Theme.Cyan : Color.FromArgb(enabled ? 90 : 40, accent), selected ? 2.2f : 1.4f)) g.DrawPath(pen, p);
            }
            using (var b = new SolidBrush(Color.FromArgb(enabled ? 255 : 90, accent))) g.FillRectangle(b, r.X + Theme.S(8), r.Y + Theme.S(10), Theme.S(4), r.Height - Theme.S(20));
            using (var f1 = new Font("Segoe UI Semibold", 9.5f))
            using (var f2 = new Font("Consolas", 8f))
            {
                TextRenderer.DrawText(g, title, f1, new Rectangle((int)r.X + Theme.S(18), (int)r.Y + Theme.S(8), (int)r.Width - Theme.S(24), Theme.S(20)), enabled ? Theme.Text : Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (!string.IsNullOrEmpty(sub))
                    TextRenderer.DrawText(g, sub, f2, new Rectangle((int)r.X + Theme.S(18), (int)r.Y + Theme.S(30), (int)r.Width - Theme.S(24), (int)r.Height - Theme.S(34)), Theme.Muted, TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            // ports
            using (var b = new SolidBrush(accent))
            {
                g.FillEllipse(b, r.X - 4, r.Y + r.Height / 2 - 4, 8, 8);
                g.FillEllipse(b, r.Right - 4, r.Y + r.Height / 2 - 4, 8, 8);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            // dotted grid
            using (var b = new SolidBrush(Color.FromArgb(28, 255, 255, 255)))
                for (int x = 0; x < Width; x += Theme.S(22)) for (int y = 0; y < Height; y += Theme.S(22)) g.FillRectangle(b, x, y, 1.2f, 1.2f);
            boxes.Clear();
            float nodeW = Theme.S(170), nodeH = Theme.S(74), gap = Theme.S(42), x0 = Theme.S(20);
            float laneH = (Height - Theme.S(20)) / 2f;
            var lanes = new[] { new { kind = 'V', name = "VIDEO", color = Color.FromArgb(120, 170, 255) }, new { kind = 'A', name = "AUDIO", color = Color.FromArgb(190, 140, 255) } };
            for (int li = 0; li < 2; li++)
            {
                var lane = lanes[li];
                float y = Theme.S(10) + li * laneH + (laneH - nodeH) / 2;
                var idx = host.Filters.Select((f, k) => new { f, k }).Where(p => p.f.Kind == lane.kind).Select(p => p.k).ToList();
                int count = idx.Count + 2;
                float total = count * nodeW + (count - 1) * gap;
                float scale = total > Width - x0 * 2 ? (Width - x0 * 2) / total : 1f;
                float w = nodeW * scale, gp = gap * scale;
                var rects = new List<RectangleF>();
                for (int k = 0; k < count; k++) rects.Add(new RectangleF(x0 + k * (w + gp), y, w, nodeH));
                // wires
                using (var pen = new Pen(Color.FromArgb(150, lane.color), 2f))
                    for (int k = 0; k < count - 1; k++)
                    {
                        var a = new PointF(rects[k].Right, rects[k].Y + nodeH / 2); var b2 = new PointF(rects[k + 1].X, rects[k + 1].Y + nodeH / 2);
                        g.DrawBezier(pen, a, new PointF(a.X + gp / 2, a.Y), new PointF(b2.X - gp / 2, b2.Y), b2);
                    }
                Node(g, rects[0], "SOURCE", lane.name + " input", lane.color, false, true, true);
                for (int k = 0; k < idx.Count; k++)
                {
                    var f = host.Filters[idx[k]];
                    var r = rects[k + 1];
                    if (dragging && idx[k] == dragIdx) r.Offset(dragNow.X - dragStart.X, 0);
                    string args = f.Expr.Length > f.Name.Length ? f.Expr.Substring(f.Name.Length).TrimStart('=') : "";
                    Node(g, r, f.Name + (f.Enabled ? "" : "  (off)"), args, lane.color, idx[k] == Selected, f.Enabled, false);
                    boxes.Add(new KeyValuePair<RectangleF, int>(r, idx[k]));
                }
                Node(g, rects[count - 1], "ENCODER", lane.name + " output", lane.color, false, true, true);
                if (idx.Count == 0)
                    TextRenderer.DrawText(g, "no " + lane.name.ToLowerInvariant() + " filter: + Add filter…", Font, new Point((int)(rects[0].Right + gp / 2), (int)(y - Theme.S(22))), Theme.Muted);
            }
        }
    }
}
