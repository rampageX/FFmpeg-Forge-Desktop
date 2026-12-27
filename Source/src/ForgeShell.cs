using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// Icons of the 5.0 interface (20 x 20 grid), next to those of Icons.
    public static class ForgeIcons
    {
        public static bool Draw(Graphics g, string name, RectangleF r, Color c)
        {
            float u = r.Width / 20f; Func<float, float, PointF> P = (x, y) => new PointF(r.X + x * u, r.Y + y * u); Func<float, float, float, float, RectangleF> R = (x, y, w, h) => new RectangleF(r.X + x * u, r.Y + y * u, w * u, h * u);
            using (var pen = new Pen(c, 1.6f * u) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round }) using (var br = new SolidBrush(c))
            {
                Action<float> tri = x => g.FillPolygon(br, new[] { P(x, 4), P(x + 9, 10), P(x, 16) }); Action<float> trl = x => g.FillPolygon(br, new[] { P(x + 9, 4), P(x, 10), P(x + 9, 16) });
                switch (name)
                {
                    case "minus": g.DrawLine(pen, P(4, 10), P(16, 10)); return true;
                    case "first": g.FillRectangle(br, R(2, 4, 2, 12)); trl(3.5f); trl(10.5f); return true;
                    case "last": tri(1); tri(8); g.FillRectangle(br, R(16.5f, 4, 2, 12)); return true;
                    case "stepback": trl(3); g.FillRectangle(br, R(13.5f, 4, 2.4f, 12)); return true;
                    case "stepnext": g.FillRectangle(br, R(4, 4, 2.4f, 12)); tri(8); return true;
                    case "stop": g.FillRectangle(br, R(4, 4, 12, 12)); return true;
                    case "playfill": g.FillPolygon(br, new[] { P(4, 2), P(18, 10), P(4, 18) }); return true;
                    case "loop": g.DrawArc(pen, R(2, 4.5f, 11, 11), 90, 180); g.DrawArc(pen, R(7, 4.5f, 11, 11), -90, 180); g.DrawLine(pen, P(7.5f, 4.5f), P(12, 4.5f)); g.DrawLine(pen, P(8, 15.5f), P(12.5f, 15.5f)); g.FillPolygon(br, new[] { P(11, 1.6f), P(15, 4.5f), P(11, 7.4f) }); g.FillPolygon(br, new[] { P(9, 12.6f), P(5, 15.5f), P(9, 18.4f) }); return true;
                    case "volume": case "mute": g.FillPolygon(br, new[] { P(1, 7), P(5, 7), P(10, 3), P(10, 17), P(5, 13), P(1, 13) }); if (name == "volume") { g.DrawArc(pen, R(8, 6, 6, 8), -60, 120); g.DrawArc(pen, R(8, 3, 10, 14), -60, 120); } else { g.DrawLine(pen, P(13, 7), P(18, 13)); g.DrawLine(pen, P(18, 7), P(13, 13)); } return true;
                    case "expand": g.DrawLines(pen, new[] { P(3, 8), P(3, 3), P(8, 3) }); g.DrawLines(pen, new[] { P(12, 3), P(17, 3), P(17, 8) }); g.DrawLines(pen, new[] { P(17, 12), P(17, 17), P(12, 17) }); g.DrawLines(pen, new[] { P(8, 17), P(3, 17), P(3, 12) }); return true;
                    case "list": for (int i = 0; i < 3; i++) { float y = 5 + i * 5; g.FillRectangle(br, R(2, y - 1, 2.4f, 2.4f)); g.DrawLine(pen, P(7.5f, y), P(18, y)); } return true;
                    case "copy": g.DrawRectangle(pen, r.X + 7 * u, r.Y + 7 * u, 10 * u, 10 * u); g.DrawLines(pen, new[] { P(4, 13), P(3, 13), P(3, 3), P(13, 3), P(13, 4) }); return true;
                    case "star": case "starline": { var p = new PointF[10]; for (int i = 0; i < 10; i++) { double a = -Math.PI / 2 + i * Math.PI / 5, d = i % 2 == 0 ? 8.6 : 3.7; p[i] = P(10 + (float)(Math.Cos(a) * d), 10.6f + (float)(Math.Sin(a) * d)); } if (name == "star") g.FillPolygon(br, p); else g.DrawPolygon(pen, p); return true; }
                    case "grid4": g.DrawRectangle(pen, r.X + 3 * u, r.Y + 3 * u, 14 * u, 14 * u); g.DrawLine(pen, P(10, 3), P(10, 17)); g.DrawLine(pen, P(3, 10), P(17, 10)); return true;
                    case "compare": g.DrawRectangle(pen, r.X + 2 * u, r.Y + 4 * u, 16 * u, 12 * u); g.DrawLine(pen, P(10, 4), P(10, 16)); g.FillRectangle(br, R(11.5f, 6, 5, 8)); return true;
                    case "lock": case "unlock": g.FillRectangle(br, R(4.5f, 9, 11, 8.5f)); if (name == "lock") { g.DrawArc(pen, R(6.4f, 2.5f, 7.2f, 9), 180, 180); g.DrawLine(pen, P(6.4f, 7), P(6.4f, 9)); g.DrawLine(pen, P(13.6f, 7), P(13.6f, 9)); } else { g.DrawArc(pen, R(6.4f, 1.5f, 7.2f, 9), 160, 200); g.DrawLine(pen, P(13.6f, 6), P(13.6f, 9)); } return true;
                    case "eye": case "eyeoff": g.DrawArc(pen, R(1, 4, 18, 16), 210, 120); g.DrawArc(pen, R(1, 0, 18, 16), 30, 120); g.FillEllipse(br, R(7.2f, 7.2f, 5.6f, 5.6f)); if (name == "eyeoff") g.DrawLine(pen, P(3, 17), P(17, 3)); return true;
                    case "dots": for (int i = 0; i < 3; i++) g.FillEllipse(br, R(8.7f, 3 + i * 5.6f, 2.6f, 2.6f)); return true;
                    case "cursor": g.FillPolygon(br, new[] { P(5, 2), P(15.5f, 11.5f), P(10.8f, 12), P(13.4f, 17.2f), P(11, 18.2f), P(8.6f, 13), P(5, 16) }); return true;
                    case "razor": { var s = g.Save(); g.TranslateTransform(r.X + 10 * u, r.Y + 10 * u); g.RotateTransform(45); g.DrawRectangle(pen, -3 * u, -9 * u, 6 * u, 9 * u); g.FillPolygon(br, new[] { new PointF(-3 * u, 1.5f * u), new PointF(3 * u, 1.5f * u), new PointF(0, 9 * u) }); g.Restore(s); return true; }
                    case "range": g.DrawLines(pen, new[] { P(7, 3), P(3, 3), P(3, 17), P(7, 17) }); g.DrawLines(pen, new[] { P(13, 3), P(17, 3), P(17, 17), P(13, 17) }); g.DrawLine(pen, P(6.5f, 10), P(13.5f, 10)); return true;
                    case "studio": g.DrawLine(pen, P(2, 5), P(18, 5)); g.DrawRectangle(pen, r.X + 4 * u, r.Y + 8 * u, 8 * u, 3.4f * u); g.DrawRectangle(pen, r.X + 8 * u, r.Y + 14 * u, 9 * u, 3.4f * u); return true;
                    case "clipcheck": g.DrawRectangle(pen, r.X + 3.5f * u, r.Y + 3 * u, 13 * u, 15 * u); g.FillRectangle(br, R(7, 1.4f, 6, 3.4f)); g.DrawLines(pen, new[] { P(6.8f, 11), P(9.2f, 13.6f), P(13.6f, 8.4f) }); return true;
                    case "process": g.DrawLines(pen, new[] { P(7, 2.5f), P(2.5f, 2.5f), P(2.5f, 7) }); g.DrawLines(pen, new[] { P(13, 2.5f), P(17.5f, 2.5f), P(17.5f, 7) }); g.DrawLines(pen, new[] { P(7, 17.5f), P(2.5f, 17.5f), P(2.5f, 13) }); g.DrawLines(pen, new[] { P(13, 17.5f), P(17.5f, 17.5f), P(17.5f, 13) }); g.DrawLine(pen, P(6, 8), P(14, 8)); g.DrawLine(pen, P(6, 12), P(14, 12)); g.FillEllipse(br, R(10.4f, 6.2f, 3.6f, 3.6f)); g.FillEllipse(br, R(6, 10.2f, 3.6f, 3.6f)); return true;
                    case "send": g.DrawPolygon(pen, new[] { P(3, 3), P(18, 10), P(3, 17), P(6, 10) }); g.DrawLine(pen, P(6, 10), P(12, 10)); return true;
                    case "down": g.DrawLines(pen, new[] { P(4, 7), P(10, 13), P(16, 7) }); return true;
                }
            }
            return false;
        }
    }

    /// Dark native parts (Windows 10 / 11): scroll bars, list headers, drop-down lists.
    public static class DarkNative
    {
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);
        public static T Apply<T>(T c, string theme = "DarkMode_Explorer") where T : Control { if (AppPaths.IsWindows) { EventHandler a = (s, e) => { try { SetWindowTheme(c.Handle, theme, null); } catch { } }; if (c.IsHandleCreated) a(c, EventArgs.Empty); c.HandleCreated += a; } return c; }
        // Apply the existing native theme to scrollable controls throughout every form,
        // including controls added later and the separate HWND of a combo's drop-down.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> scrollAttached =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();
        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct ComboInfo
        {
            public int Size;
            public NativeRect Item, Button;
            public int State;
            public IntPtr Combo, Edit, List;
        }
        [DllImport("user32.dll")] static extern bool GetComboBoxInfo(IntPtr hwnd, ref ComboInfo info);
        public static void AttachScrollbars(Control c)
        {
            if (!AppPaths.IsWindows || c == null || c.IsDisposed) return;
            object marker;
            if (scrollAttached.TryGetValue(c, out marker)) return;
            scrollAttached.Add(c, new object());
            c.ControlAdded += (s, e) => AttachScrollbars(e.Control);
            c.HandleCreated += (s, e) => ApplyScrollbars(c);
            var combo = c as ComboBox;
            if (combo != null) combo.DropDown += (s, e) => ApplyScrollbars(combo);
            ApplyScrollbars(c);
            foreach (Control child in c.Controls) AttachScrollbars(child);
        }
        static void ApplyScrollbars(Control c)
        {
            if (!c.IsHandleCreated || c.IsDisposed || c.Disposing) return;
            try
            {
                var combo = c as ComboBox;
                if (combo != null)
                {
                    var info = new ComboInfo { Size = Marshal.SizeOf(typeof(ComboInfo)) };
                    if (GetComboBoxInfo(combo.Handle, ref info) && info.List != IntPtr.Zero)
                        SetWindowTheme(info.List, "DarkMode_Explorer", null);
                    return;
                }
                var scroll = c as ScrollableControl;
                var box = c as TextBoxBase;
                if (c is ListView || c is ListBox || c is TreeView || c is DataGridView ||
                    c is ScrollBar || (box != null && box.Multiline) || (scroll != null && scroll.AutoScroll))
                    SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }
        /// Paints the part of a list header beyond the last column, which Windows leaves white.
        public static void Header(ListView l) { if (AppPaths.IsWindows) { EventHandler a = (s, e) => { try { IntPtr h = SendMessage(l.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero); if (h != IntPtr.Zero) new HeaderFill { List = l }.AssignHandle(h); } catch { } }; if (l.IsHandleCreated) a(l, EventArgs.Empty); l.HandleCreated += a; } }
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        class HeaderFill : NativeWindow
        {
            public ListView List;
            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m); if (m.Msg == 0x82) { ReleaseHandle(); return; } if (m.Msg != 0x0F) return;
                try { int x = 0; foreach (ColumnHeader c in List.Columns) x += c.Width; using (var g = Graphics.FromHwnd(Handle)) using (var b = new SolidBrush(Theme.Panel)) { var r = Rectangle.Ceiling(g.VisibleClipBounds); if (r.Right > x) g.FillRectangle(b, x, 0, r.Right - x, r.Bottom); } } catch { }
            }
        }
        /// Arrows of a numeric box, in the colours of the interface.
        public static void Spin(NumericUpDown n) { if (n.Controls.Count == 0) return; var b = n.Controls[0]; b.Paint += (s, e) => { var g = e.Graphics; g.Clear(Theme.Card); g.SmoothingMode = SmoothingMode.AntiAlias; float w = b.Width, h = b.Height, d = Theme.S(3); using (var p = new Pen(n.Enabled ? Theme.Muted : Theme.Border, 1.4f)) { g.DrawLines(p, new[] { new PointF(w / 2 - d, h * 0.34f), new PointF(w / 2, h * 0.34f - d), new PointF(w / 2 + d, h * 0.34f) }); g.DrawLines(p, new[] { new PointF(w / 2 - d, h * 0.66f), new PointF(w / 2, h * 0.66f + d), new PointF(w / 2 + d, h * 0.66f) }); } }; }
    }

    /// Drop-down list drawn in the colours of the interface (border, arrow, items).
    public class ForgeCombo : ComboBox
    {
        public ForgeCombo() { DropDownStyle = ComboBoxStyle.DropDownList; FlatStyle = FlatStyle.Flat; BackColor = Theme.Card; ForeColor = Theme.Text; DrawMode = DrawMode.OwnerDrawFixed; ItemHeight = Theme.S(20); MouseEnter += (s, e) => { hot = true; Invalidate(); }; MouseLeave += (s, e) => { hot = false; Invalidate(); }; DarkNative.Apply(this, "DarkMode_CFD"); }
        bool hot;
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            bool field = (e.State & DrawItemState.ComboBoxEdit) != 0, sel = !field && (e.State & DrawItemState.Selected) != 0; using (var b = new SolidBrush(sel ? Theme.Selection : Theme.Card)) e.Graphics.FillRectangle(b, e.Bounds); if (e.Index < 0) return;
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, new Rectangle(e.Bounds.X + Theme.S(3), e.Bounds.Y, e.Bounds.Width - Theme.S(4), e.Bounds.Height), Enabled ? Theme.Text : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m); if (m.Msg != 0x0F || Width < 24) return; try { using (var g = Graphics.FromHwnd(Handle)) Skin(g); } catch { }
        }
        void Skin(Graphics g)
        {
            int bw = Theme.S(20); using (var b = new SolidBrush(Theme.Card)) g.FillRectangle(b, Width - bw - 1, 1, bw, Height - 2); g.SmoothingMode = SmoothingMode.AntiAlias; float cx = Width - bw / 2f - 2, cy = Height / 2f, d = Theme.S(4); using (var p = new Pen(Enabled ? Color.FromArgb(205, 208, 214) : Theme.Border, 1.5f)) g.DrawLines(p, new[] { new PointF(cx - d, cy - d / 2), new PointF(cx, cy + d / 2), new PointF(cx + d, cy - d / 2) }); g.SmoothingMode = SmoothingMode.None; using (var p = new Pen(hot && Enabled ? Color.FromArgb(96, 100, 108) : Theme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }

    /// Tick box in the colours of the interface.
    public class ForgeCheck : CheckBox
    {
        bool hot; public ForgeCheck() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); AutoSize = true; ForeColor = Theme.Text; }
        const TextFormatFlags O = TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        public override Size GetPreferredSize(Size p) { int mx = MaximumSize.Width > 0 ? MaximumSize.Width : p.Width > 1 && p.Width < 32000 ? p.Width : 4000; var z = TextRenderer.MeasureText(Text, Font, new Size(Math.Max(40, mx - Theme.S(26)), 4000), O); return new Size(z.Width + Theme.S(28), Math.Max(Theme.S(20), z.Height + Theme.S(3))); }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); } protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor.A < 255 && Parent != null ? Parent.BackColor : BackColor); g.SmoothingMode = SmoothingMode.AntiAlias; float s = Theme.S(15); var r = new RectangleF(1, Math.Min(Theme.S(3), (Height - s) / 2f), s, s); bool on = Checked; using (var p = Theme.Round(r, Theme.S(2))) { if (on) using (var b = new SolidBrush(Enabled ? Theme.Cyan : Theme.Border)) g.FillPath(b, p); else { using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p); using (var pen = new Pen(hot || Focused ? Theme.Cyan : Color.FromArgb(120, 124, 131), 1.2f)) g.DrawPath(pen, p); } } if (on) using (var pen = new Pen(Theme.Ink, Theme.S(2))) g.DrawLines(pen, new[] { new PointF(r.X + s * 0.22f, r.Y + s * 0.52f), new PointF(r.X + s * 0.43f, r.Y + s * 0.74f), new PointF(r.X + s * 0.8f, r.Y + s * 0.28f) });
            TextRenderer.DrawText(g, Text, Font, new Rectangle(Theme.S(24), Theme.S(1), Width - Theme.S(24), Height), Enabled ? ForeColor : Theme.Muted, O);
        }
    }

    /// Numeric box in the colours of the interface; ZeroText is shown after a zero ("0 (Auto)").
    public class ForgeNum : NumericUpDown
    {
        string zero; public string ZeroText { get { return zero; } set { zero = value; UpdateEditText(); } } public ForgeNum() { BackColor = Theme.Card; ForeColor = Theme.Text; BorderStyle = BorderStyle.FixedSingle; DarkNative.Spin(this); }
        protected override void UpdateEditText() { if (zero != null && Value == 0 && !ContainsFocus) { ChangingText = true; Text = "0 (" + zero + ")"; } else base.UpdateEditText(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); UpdateEditText(); } protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); UpdateEditText(); }
    }

    /// Small button with an icon (and sometimes a text), flat.
    public class IconBtn : Control
    {
        public string Icon; public bool Boxed = true, Accent; bool on, hover, down; public bool On { get { return on; } set { if (on == value) return; on = value; Invalidate(); } }
        public IconBtn(string icon, int w, int h, Action click, string tip = null, ToolTip tips = null) { Icon = icon; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true); Size = new Size(Theme.S(w), Theme.S(h)); Cursor = Cursors.Hand; BackColor = Color.Transparent; ForeColor = Theme.Text; Font = new Font("Segoe UI Semibold", 9f); if (click != null) Click += (s, e) => click(); if (tip != null && tips != null) tips.SetToolTip(this, tip); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); } protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); } protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); } protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); } protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f); if (Boxed || hover || on) using (var p = Theme.Round(r, Theme.S(4))) { using (var b = new SolidBrush(on ? Theme.AccentMuted : down ? Theme.Border : hover ? Theme.CardHover : Color.FromArgb(32, 34, 37))) g.FillPath(b, p); if (Boxed || on) using (var pen = new Pen(on ? Theme.Cyan : Theme.Border)) g.DrawPath(pen, p); }
            var c = !Enabled ? Theme.Border : Accent || on ? Theme.Cyan : ForeColor; bool t = !string.IsNullOrEmpty(Text); float s = Math.Min(Height * 0.52f, Theme.S(17)); if (Icon == null) { TextRenderer.DrawText(g, Text, Font, ClientRectangle, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding); return; } if (!t) { Icons.Draw(g, Icon, new RectangleF((Width - s) / 2f, (Height - s) / 2f, s, s), c); return; }
            bool menu = Icon == "down"; float ds = menu ? s * 0.7f : s; Icons.Draw(g, Icon, menu ? new RectangleF(Width - ds - Theme.S(7), (Height - ds) / 2f, ds, ds) : new RectangleF(Theme.S(8), (Height - ds) / 2f, ds, ds), c); TextRenderer.DrawText(g, Text, Font, menu ? new Rectangle(Theme.S(9), 0, Width - (int)ds - Theme.S(16), Height) : new Rectangle(Theme.S(14) + (int)ds, 0, Width - (int)ds - Theme.S(16), Height), c, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    /// Panel of the main window: border, title with its icon, small buttons on the right.
    public class ForgePanel : Panel
    {
        public string Title, Icon; public int HeadH = Theme.S(36); public readonly FlowLayoutPanel Tools; public readonly Panel Body;
        public ForgePanel(string title, string icon)
        {
            Title = title; Icon = icon; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; if (title == null) HeadH = 1;
            Tools = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Theme.Panel, Visible = title != null }; Body = new Panel { BackColor = Theme.Panel }; Controls.Add(Tools); Controls.Add(Body); Resize += (s, e) => Lay(); Lay();
        }
        public void Set(string t) { if (Title == t) return; Title = t; Invalidate(new Rectangle(0, 0, Width, HeadH)); }
        void Lay() { if (Tools == null) return; int tw = Math.Min(Width - Theme.S(110), Theme.S(300)); if (tw > 0) Tools.SetBounds(Width - tw - Theme.S(4), Theme.S(4), tw, HeadH - Theme.S(5)); Body.SetBounds(1, HeadH, Math.Max(0, Width - 2), Math.Max(0, Height - HeadH - 2)); }
        public IconBtn Tool(string icon, string tip, ToolTip tips, Action a) { var b = new IconBtn(icon, 30, 28, a, tip, tips) { Margin = new Padding(Theme.S(6), 0, 0, 0) }; Tools.Controls.Add(b); return b; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Bg); g.SmoothingMode = SmoothingMode.AntiAlias; using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Theme.S(5))) { using (var b = new SolidBrush(BackColor)) g.FillPath(b, p); using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p); } if (Title == null) return;
            int s = Theme.S(17); if (Icon != null) Icons.Draw(g, Icon, new RectangleF(Theme.S(14), (HeadH - s) / 2f, s, s), Color.FromArgb(205, 208, 214)); using (var f = new Font("Segoe UI Semibold", 11f)) TextRenderer.DrawText(g, Title, f, new Rectangle(Icon != null ? Theme.S(41) : Theme.S(14), 0, Width, HeadH), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    /// Row of tabs (settings, on the right).
    public class ForgeTabs : Control
    {
        public string[] Items; public int Sel; int hover = -1; public event Action<int> Changed; public ForgeTabs(params string[] t) { Items = t; Height = Theme.S(40); SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); Cursor = Cursors.Hand; Font = new Font("Segoe UI Semibold", 9.5f); }
        int Hit(int x) { return Math.Max(0, Math.Min(Items.Length - 1, x * Items.Length / Math.Max(1, Width))); } protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e.X); if (h != hover) { hover = h; Invalidate(); } } protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); } protected override void OnMouseDown(MouseEventArgs e) { Select_(Hit(e.X)); }
        public void Select_(int i) { if (i == Sel) return; Sel = i; Invalidate(); if (Changed != null) Changed(i); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Bg); g.SmoothingMode = SmoothingMode.AntiAlias; var all = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f); using (var p = Theme.Round(all, Theme.S(4))) { using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, p); var clip = g.Clip; g.SetClip(p, CombineMode.Intersect); for (int i = 0; i < Items.Length; i++) { var r = new RectangleF(i * Width / (float)Items.Length, 0, Width / (float)Items.Length, Height); if (i == Sel) { using (var b = new SolidBrush(Theme.AccentMuted)) g.FillRectangle(b, r); using (var b = new SolidBrush(Theme.Cyan)) g.FillRectangle(b, r.X, Height - Theme.S(4), r.Width, Theme.S(4)); } else if (i == hover) using (var b = new SolidBrush(Theme.CardHover)) g.FillRectangle(b, r); if (i > 0) using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, r.X, 0, r.X, Height); } g.Clip = clip; using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p); }
            for (int i = 0; i < Items.Length; i++) TextRenderer.DrawText(g, Items[i], Font, new Rectangle(i * Width / Items.Length, 0, Width / Items.Length, Height - Theme.S(2)), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    /// Settings section: title with a triangle, folds up; the sections that switch a treatment have their switch on the right.
    public class SectionTable : CardTable
    {
        bool folded; public bool Folded { get { return folded; } set { if (folded == value) return; folded = value; if (Head != null) Head.Invalidate(); if (Parent != null) Parent.PerformLayout(); PerformLayout(); } } public Control Head;
        public SectionTable() { Border = false; }
        public override Size GetPreferredSize(Size p) { var s = base.GetPreferredSize(p); if (folded && Head != null) s.Height = Head.Height + Head.Margin.Vertical + Padding.Top; return s; }
        protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); using (var pen = new Pen(Theme.Border)) e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1); }
    }

    /// Bar at the top: logo, the five pages, state of FFmpeg, settings, and the buttons of the window.
    public class TitleBar : Control
    {
        public static readonly string[] Pages = { "MEDIA", "PROCESS", "QC", "OUTPUT", "RENDER" }; static readonly string[] Ico = { "folder", "process", "clipcheck", "output", "send" };
        public string Right1 = ""; public Color Right1Color = Theme.Muted; public int FilterCount, FormatCount, Page; public event Action<int> PageClicked; public event Action AboutRequested, StatusClicked; public event Action<Point> GearClicked; int hover = -1; public bool Buttons = AppPaths.IsWindows;
        // hit zones: 0-4 pages, 10 logo, 11 status, 12 settings, 20 minimise, 21 maximise, 22 close
        readonly Dictionary<int, RectangleF> z = new Dictionary<int, RectangleF>();
        public TitleBar() { Height = Theme.S(60); Dock = DockStyle.Top; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Side; Lay(); }
        void Lay()
        {
            z.Clear(); float W = Width, h = Height, s = Theme.Scale; float x = W; if (Buttons) { for (int i = 2; i >= 0; i--) { x -= 38 * s; z[20 + i] = new RectangleF(x, 0, 38 * s, h - 6 * s); } x -= 10 * s; } x -= 34 * s + 8 * s; z[12] = new RectangleF(x, (h - 34 * s) / 2, 34 * s, 34 * s);
            bool small = W < 1420 * s; float pw = small ? 110 * s : 138 * s, total = pw * 5, px = Math.Max(small ? 300 * s : 380 * s, (W - total) / 2); if (px + total > x - 40 * s) px = Math.Max(250 * s, x - 40 * s - total); for (int i = 0; i < 5; i++) z[i] = new RectangleF(px + i * pw, 6 * s, pw, h - 12 * s); z[10] = new RectangleF(0, 0, Math.Min(px, 240 * s), h); float sw = Math.Max(0, Math.Min(210 * s, x - (px + total) - 14 * s)); z[11] = new RectangleF(x - sw - 6 * s, 0, sw, h);
        }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); if (z != null) Lay(); }
        int Hit(Point p) { foreach (var k in z) if (k.Value.Contains(p)) return k.Key; return -1; }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = Hit(e.Location); if (h != hover) { hover = h; Cursor = h >= 0 && h < 20 ? Cursors.Hand : Cursors.Default; Invalidate(); } } protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover >= 0) { hover = -1; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e); if (e.Button != MouseButtons.Left) return; int h = Hit(e.Location); var f = FindForm(); if (h >= 0 && h < 5) { if (PageClicked != null) PageClicked(h); } else if (h == 10 && AboutRequested != null) AboutRequested(); else if (h == 11 && StatusClicked != null) StatusClicked(); else if (h == 12 && GearClicked != null) GearClicked(PointToScreen(new Point((int)z[12].X, (int)z[12].Bottom))); else if (h == 20) f.WindowState = FormWindowState.Minimized; else if (h == 21) { f.WindowState = f.WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; } else if (h == 22) f.Close();
        }
        // the empty parts of the bar move the window (Windows then handles snapping, double click and the system menu)
        protected override void WndProc(ref Message m) { if (m.Msg == 0x84 && AppPaths.IsWindows) { long l = m.LParam.ToInt64(); var p = PointToClient(new Point((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF))); if (p.Y < Theme.S(5) || Hit(p) < 0) { m.Result = (IntPtr)(-1); return; } } base.WndProc(ref m); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; float s = Theme.Scale; using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, 0, Height - 1, Width, Height - 1); Header.DrawLogo(g, new RectangleF(26 * s, 9 * s, 40 * s, 40 * s)); bool tag = z[0].X > 370 * s;
            using (var f1 = new Font("Segoe UI Semibold", 15.5f)) using (var f2 = new Font("Segoe UI", 12f)) using (var f3 = new Font("Segoe UI", 9.5f)) using (var ft = new Font("Segoe UI Semibold", 11f))
            {
                var o = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding; int w1 = TextRenderer.MeasureText(g, AppInfo.Name, f1, Size.Empty, o).Width; int ty = tag ? Theme.S(6) : Theme.S(15); TextRenderer.DrawText(g, AppInfo.Name, f1, new Point(Theme.S(86), ty), Theme.Text, o); TextRenderer.DrawText(g, AppInfo.Version, f2, new Point(Theme.S(96) + w1, ty + Theme.S(4)), Theme.Muted, o); if (tag) TextRenderer.DrawText(g, "Professional Media Transcoding & Processing", f3, new Point(Theme.S(87), Theme.S(36)), Theme.Muted, o);
                var all = new RectangleF(z[0].X, z[0].Y, z[0].Width * 5, z[0].Height); using (var p = Theme.Round(all, 5 * s))
                {
                    using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, p); var clip = g.Clip; g.SetClip(p, CombineMode.Intersect); for (int i = 0; i < 5; i++) { var r = z[i]; if (i == Page) { using (var b = new SolidBrush(Color.FromArgb(32, 35, 38))) g.FillRectangle(b, r); using (var b = new SolidBrush(Theme.Cyan)) g.FillRectangle(b, r.X, r.Bottom - 3.5f * s, r.Width, 3.5f * s); } else if (i == hover) using (var b = new SolidBrush(Theme.CardHover)) g.FillRectangle(b, r); if (i > 0) using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, r.X, r.Y, r.X, r.Bottom); } g.Clip = clip; using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
                }
                for (int i = 0; i < 5; i++) { var r = z[i]; int tw = TextRenderer.MeasureText(g, Pages[i], ft, Size.Empty, o).Width; float iw = 18 * s, x = r.X + (r.Width - tw - iw - 10 * s) / 2; Icons.Draw(g, Ico[i], new RectangleF(x, r.Y + (r.Height - iw) / 2, iw, iw), i == Page ? Theme.Cyan : Color.FromArgb(205, 208, 214)); TextRenderer.DrawText(g, Pages[i], ft, new Rectangle((int)(x + iw + 10 * s), (int)r.Y, tw + 8, (int)r.Height), Theme.Text, o | TextFormatFlags.VerticalCenter); }
                string st = Status; var sr = z[11]; if (sr.Width > 40 * s) { int tw = Math.Min((int)sr.Width - Theme.S(20), TextRenderer.MeasureText(g, st, f3, Size.Empty, o).Width + 4); using (var b = new SolidBrush(Right1Color)) g.FillEllipse(b, sr.Right - tw - 22 * s, Height / 2f - 6 * s, 11 * s, 11 * s); TextRenderer.DrawText(g, st, f3, new Rectangle((int)(sr.Right - tw - 4 * s), 0, tw + 4, Height - 2), Theme.Text, o | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis); }
                var gr = z[12]; using (var p = Theme.Round(gr, 4 * s)) { using (var b = new SolidBrush(hover == 12 ? Theme.CardHover : Color.FromArgb(32, 34, 37))) g.FillPath(b, p); using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p); } Icons.Draw(g, "gear", RectangleF.Inflate(gr, -7 * s, -7 * s), Theme.Text);
                if (Buttons) { using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, z[20].X - 4 * s, 14 * s, z[20].X - 4 * s, Height - 14 * s); for (int i = 0; i < 3; i++) { var r = z[20 + i]; if (hover == 20 + i) using (var b = new SolidBrush(i == 2 ? Color.FromArgb(196, 43, 28) : Theme.CardHover)) g.FillRectangle(b, r); float cx = r.X + r.Width / 2, cy = Height / 2f - 1, d = 6.5f * s; using (var pen = new Pen(Theme.Text, 1.3f * s)) { if (i == 0) g.DrawLine(pen, cx - d, cy, cx + d, cy); else if (i == 1) { var f = FindForm(); if (f != null && f.WindowState == FormWindowState.Maximized) { g.DrawRectangle(pen, cx - d, cy - d + 3 * s, 2 * d - 3 * s, 2 * d - 3 * s); g.DrawLines(pen, new[] { new PointF(cx - d + 3 * s, cy - d + 3 * s), new PointF(cx - d + 3 * s, cy - d), new PointF(cx + d, cy - d), new PointF(cx + d, cy + d - 3 * s), new PointF(cx + d - 3 * s, cy + d - 3 * s) }); } else g.DrawRectangle(pen, cx - d, cy - d, 2 * d, 2 * d); } else { g.DrawLine(pen, cx - d, cy - d, cx + d, cy + d); g.DrawLine(pen, cx + d, cy - d, cx - d, cy + d); } } } }
            }
        }
        /// "FFmpeg 6.1.1 detected"
        public string Status { get { string t = Right1.TrimStart('●', '▲', ' '); if (Right1Color == Theme.Success) { string v = Short(t); return "FFmpeg " + v + " detected"; } return t; } }
#if FORGE_UNIX     // "n9.1-60-g6e8d120": the name of a release build of BtbN
        public static string Short(string t) { var a = t.Split(' '); int i = Array.FindIndex(a, x => x.Length > 0 && (char.IsDigit(x[0]) || x[0] == 'n' && x.Length > 1 && char.IsDigit(x[1]))); if (i < 0) return a.Length > 0 ? a[a.Length - 1] : ""; string v = a[i].TrimStart('n'); int k = v.IndexOf('-'); return k > 0 ? v.Substring(0, k) : v; }
#else
        public static string Short(string t) { var a = t.Split(' '); int i = Array.FindIndex(a, x => x.Length > 0 && char.IsDigit(x[0])); if (i < 0) return a.Length > 0 ? a[a.Length - 1] : ""; string v = a[i]; int k = v.IndexOf('-'); return k > 0 ? v.Substring(0, k) : v; }
#endif
    }

    /// Window without the system title bar, but with everything Windows does with one: moving, snapping, shadow, resizing by the edges.
    public static class Borderless
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; } [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int L, R, T, B; }
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int hh, uint f); [DllImport("user32.dll")] static extern int GetSystemMetrics(int i); [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h); [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);
        public static void Init(Form f) { if (!AppPaths.IsWindows) return; try { var m = new MARGINS { B = 1 }; DwmExtendFrameIntoClientArea(f.Handle, ref m); } catch { } try { SetWindowPos(f.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020); } catch { } }
        /// true = the message is handled.
        public static bool Handle(Form f, ref Message m, int barHeight)
        {
            if (!AppPaths.IsWindows) return false;
            if (m.Msg == 0x83 && m.WParam != IntPtr.Zero)      // WM_NCCALCSIZE: the whole window is ours
            {
                if (IsZoomed(f.Handle)) { var r = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT)); int fx = GetSystemMetrics(32) + GetSystemMetrics(92), fy = GetSystemMetrics(33) + GetSystemMetrics(92); r.L += fx; r.R -= fx; r.T += fy; r.B -= fy; Marshal.StructureToPtr(r, m.LParam, false); } m.Result = IntPtr.Zero; return true;
            }
            if (m.Msg == 0x84)      // WM_NCHITTEST
            {
                long l = m.LParam.ToInt64(); var p = f.PointToClient(new Point((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF))); int e = Theme.S(6), w = f.ClientSize.Width, h = f.ClientSize.Height, r = 1; if (!IsZoomed(f.Handle)) { bool a = p.X < e, b = p.X >= w - e, t = p.Y < e, d = p.Y >= h - e; r = t ? a ? 13 : b ? 14 : 12 : d ? a ? 16 : b ? 17 : 15 : a ? 10 : b ? 11 : 1; } if (r == 1 && p.Y < barHeight) r = 2; m.Result = (IntPtr)r; return true;
            }
            return false;
        }
    }
}
