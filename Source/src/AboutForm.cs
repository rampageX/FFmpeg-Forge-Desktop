using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// About FFmpeg Forge: product identity, version, copyright, licence and the notices of the third-party
    /// components (opened from the logo in the header).
    public class AboutForm : Form
    {
        public AboutForm()
        {
            Text = "About " + AppInfo.Name;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg; ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(Theme.S(620), Theme.S(560));
            AppIcon.Apply(this);

            var head = new HeadPanel { Dock = DockStyle.Top, Height = Theme.S(168) };
            Controls.Add(head);

            var notes = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true,
                BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 8.75f), Text = AppInfo.NoticesText().Replace("\r\n", "\n").Replace("\n", "\r\n"),
                Dock = DockStyle.Fill, TabStop = false
            };
            var wrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(22), Theme.S(6), Theme.S(22), Theme.S(8)), BackColor = Theme.Bg };
            var inner = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(12), Theme.S(10), Theme.S(4), Theme.S(10)), BackColor = Theme.Card };
            inner.Controls.Add(notes);
            wrap.Controls.Add(inner);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(62), FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(Theme.S(18), Theme.S(12), Theme.S(18), 0), BackColor = Theme.Side };
            var bClose = new FlatBtn("Close") { Primary = true, Width = Theme.S(110), Height = Theme.S(36), Margin = new Padding(Theme.S(8), 0, 0, 0) };
            var bSec = new FlatBtn("Security & provenance") { Icon = "search", Width = Theme.S(190), Height = Theme.S(36), Margin = new Padding(Theme.S(8), 0, 0, 0) };
            var bLic = new FlatBtn("Licence files") { Icon = "file", Width = Theme.S(140), Height = Theme.S(36), Margin = new Padding(Theme.S(8), 0, 0, 0) };
            bClose.Click += (s, e) => Close();
            bSec.Click += (s, e) => Open(Path.Combine(AppPaths.AppDir, "SECURITY.md"));
            bLic.Click += (s, e) => Open(AppPaths.AppDir);
            bar.Controls.Add(bClose); bar.Controls.Add(bSec); bar.Controls.Add(bLic);

            Controls.Add(wrap);
            Controls.Add(bar);
            wrap.BringToFront();
            AcceptButton = null;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Enter) Close(); };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        static void Open(string path)
        {
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path)) return;
                if (AppPaths.IsWindows) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                else Process.Start(new ProcessStartInfo(AppPaths.IsMac ? "open" : "xdg-open", "\"" + path + "\"") { UseShellExecute = false });
            }
            catch { }
        }

        /// Logo, product name, version, tagline, copyright and licence.
        class HeadPanel : Control
        {
            public HeadPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                BackColor = Theme.Side;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Theme.Side);
                using (var glow = new GraphicsPath())
                {
                    glow.AddEllipse(-Theme.S(160), -Theme.S(200), Theme.S(620), Theme.S(380));
                    using (var pb = new PathGradientBrush(glow) { CenterColor = Color.FromArgb(34, Theme.CyanDeep), SurroundColors = new[] { Color.FromArgb(0, Theme.CyanDeep) } })
                        g.FillPath(pb, glow);
                }
                int ls = Theme.S(72);
                var lr = new RectangleF(Theme.S(26), Theme.S(30), ls, ls);
                Header.DrawLogo(g, lr);
                int x = (int)lr.Right + Theme.S(20), y = Theme.S(26);
                using (var f1 = new Font("Segoe UI Semibold", 20f))
                using (var f2 = new Font("Segoe UI", 9.5f))
                using (var f3 = new Font("Segoe UI Semibold", 8f))
                using (var f4 = new Font("Segoe UI", 8.5f))
                {
                    var sz = TextRenderer.MeasureText(g, AppInfo.Name, f1, Size.Empty, TextFormatFlags.NoPadding);
                    TextRenderer.DrawText(g, AppInfo.Name, f1, new Point(x, y), Theme.Text, TextFormatFlags.NoPadding);
                    string v = "Version " + AppInfo.Version;
                    var vs = TextRenderer.MeasureText(v, f3);
                    var vr = new RectangleF(x + sz.Width + Theme.S(12), y + (sz.Height - Theme.S(22)) / 2f + Theme.S(2), vs.Width + Theme.S(10), Theme.S(22));
                    using (var p = Theme.Round(vr, Theme.S(5)))
                    {
                        using (var bb = new SolidBrush(Theme.AccentMuted)) g.FillPath(bb, p);
                        using (var pen = new Pen(Color.FromArgb(150, Theme.Cyan))) g.DrawPath(pen, p);
                    }
                    TextRenderer.DrawText(g, v, f3, Rectangle.Round(vr), Theme.Cyan, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    int ty = y + sz.Height + Theme.S(6);
                    TextRenderer.DrawText(g, AppInfo.Tagline, f2, new Point(x, ty), Theme.Cyan, TextFormatFlags.NoPadding);
                    ty += Theme.S(22);
                    TextRenderer.DrawText(g, AppInfo.Description + "  ·  " + AppPaths.OsName + (AppPaths.Portable ? " portable edition" : ""), f4, new Point(x, ty), Theme.Muted, TextFormatFlags.NoPadding);
                    ty += Theme.S(19);
                    TextRenderer.DrawText(g, AppInfo.Copyright, f4, new Point(x, ty), Theme.Muted, TextFormatFlags.NoPadding);
                    ty += Theme.S(19);
                    TextRenderer.DrawText(g, AppInfo.License, f4, new Point(x, ty), Theme.Muted, TextFormatFlags.NoPadding);
                }
                using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
            }
        }
    }
}
