using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// A video frame shown "zoom to fit", with image ↔ screen coordinate mapping for drawing tools.
    public class FrameView : Control
    {
        Bitmap img; public Bitmap Image { get { return img; } set { var o = img; img = value; if (o != null && o != value) o.Dispose(); Invalidate(); } }
        public Bitmap Under;                // drawn behind (checkerboard / background) when the image has alpha
        public bool Checker;
        public event PaintEventHandler Overlay;
        public string Hint;
        public FrameView() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Color.Black; }
        public RectangleF Fit
        {
            get
            {
                if (img == null) return RectangleF.Empty;
                float s = Math.Min(Width / (float)img.Width, Height / (float)img.Height);
                float w = img.Width * s, h = img.Height * s;
                return new RectangleF((Width - w) / 2, (Height - h) / 2, w, h);
            }
        }
        public PointF ToImage(Point p) { var r = Fit; if (img == null || r.Width <= 0) return PointF.Empty; return new PointF((p.X - r.X) * img.Width / r.Width, (p.Y - r.Y) * img.Height / r.Height); }
        public PointF ToScreen(PointF p) { var r = Fit; if (img == null) return PointF.Empty; return new PointF(r.X + p.X * r.Width / img.Width, r.Y + p.Y * r.Height / img.Height); }
        public float ScreenScale { get { var r = Fit; return img == null ? 1 : r.Width / img.Width; } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor);
            var r = Fit;
            if (img == null)
            {
                TextRenderer.DrawText(g, Hint ?? "No picture", Font, ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }
            if (Checker)
            {
                int c = Theme.S(12);
                using (var b1 = new SolidBrush(Color.FromArgb(70, 70, 76))) using (var b2 = new SolidBrush(Color.FromArgb(110, 110, 118)))
                    for (float y = r.Y; y < r.Bottom; y += c) for (float x = r.X; x < r.Right; x += c)
                            g.FillRectangle((((int)((x - r.X) / c) + (int)((y - r.Y) / c)) & 1) == 0 ? b1 : b2, x, y, Math.Min(c, r.Right - x), Math.Min(c, r.Bottom - y));
            }
            if (Under != null) g.DrawImage(Under, r);
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(img, r);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Overlay != null) Overlay(this, e);
        }
        protected override void Dispose(bool disposing) { if (disposing) Image = null; base.Dispose(disposing); }

        /// One frame of a file as a bitmap (max width), from FFmpeg.
        public static Bitmap Grab(string file, double t, int maxW, string vf = null, bool rgba = false)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return null;
            string png = Fx.Temp("toolbox", ".png");
            string chain = (string.IsNullOrEmpty(vf) ? "" : vf + ",") + "scale='min(" + maxW + ",iw)':-2" + (rgba ? ",format=rgba" : "");
            try { Fx.Capture("-n -loglevel error -ss " + Fx.F(Math.Max(0, t)) + " -i " + Fx.Q(file) + " -map 0:v:0 -frames:v 1 -vf " + Fx.Q(chain) + " " + Fx.Q(png), 60000); if (!File.Exists(png)) return null; using (var ms = new MemoryStream(File.ReadAllBytes(png))) using (var img = new Bitmap(ms)) return new Bitmap(img); }
            catch { return null; }
            finally { try { File.Delete(png); } catch { } }
        }
    }

    /// Common layout of the toolbox editors: file + time slider on top, picture in the middle, options on the right, log + buttons below.
    public class EditorBase : Form
    {
        protected readonly FrameView View;
        protected readonly TrackBar Time;
        protected readonly Label TimeLbl;
        protected readonly Panel Side, Foot;
        protected readonly TextBox LogBox;
        protected readonly TextBox FileBox;
        protected Job Src;
        protected volatile bool Busy, Cancel;
        protected double Seconds { get { return Src == null ? 0 : Time.Value / 10.0; } }
        System.Windows.Forms.Timer deb;

        public EditorBase(string title, string file)
        {
            Text = "FFmpeg Forge Lite" + " — " + title;
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(1280), Theme.S(800)); MinimumSize = new Size(Theme.S(980), Theme.S(620));
            try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(48), ColumnCount = 3, Padding = new Padding(Theme.S(12), Theme.S(8), Theme.S(12), Theme.S(4)), BackColor = Theme.Bg };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(60))); top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(50)));
            FileBox = new TextBox { Dock = DockStyle.Fill, Text = file ?? "", BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, ReadOnly = true };
            var bB = new FlatBtn("…") { Dock = DockStyle.Fill };
            bB.Click += (s, e) => { using (var d = new OpenFileDialog { Filter = "Videos and pictures|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m2ts;*.ts;*.mxf;*.png;*.jpg;*.jpeg;*.tif;*.tiff|All files|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) LoadFile(d.FileName); };
            top.Controls.Add(new Label { Text = "File", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted }, 0, 0);
            top.Controls.Add(FileBox, 1, 0); top.Controls.Add(bB, 2, 0);
            Side = new Panel { Dock = DockStyle.Right, Width = Theme.S(340), BackColor = Theme.Panel, Padding = new Padding(Theme.S(12)), AutoScroll = true };
            Foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(150), BackColor = Theme.Side, Padding = new Padding(Theme.S(12), Theme.S(8), Theme.S(12), Theme.S(8)) };
            LogBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            Foot.Controls.Add(LogBox);
            var mid = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(Theme.S(12), Theme.S(4), Theme.S(12), Theme.S(4)) };
            var tl = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(40), BackColor = Theme.Bg };
            Time = new TrackBar { Dock = DockStyle.Fill, TickStyle = TickStyle.None, Minimum = 0, Maximum = 10, BackColor = Theme.Bg };
            TimeLbl = new Label { Dock = DockStyle.Right, Width = Theme.S(110), TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Muted, Font = new Font("Consolas", 9.5f) };
            tl.Controls.Add(Time); tl.Controls.Add(TimeLbl);
            View = new FrameView { Dock = DockStyle.Fill, Hint = "Choose a video (…)" };
            mid.Controls.Add(View); mid.Controls.Add(tl);
            Controls.Add(mid); Controls.Add(Side); Controls.Add(Foot); Controls.Add(top);
            deb = new System.Windows.Forms.Timer { Interval = 300 };
            deb.Tick += (s, e) => { deb.Stop(); Refresh2(); };
            Time.ValueChanged += (s, e) => { TimeLbl.Text = Fx.Time(Seconds); Changed(); };
            if (!string.IsNullOrEmpty(file)) Shown += (s, e) => LoadFile(file);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this); }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (Busy) { Cancel = true; e.Cancel = true; Log("Cancelling…"); } base.OnFormClosing(e); }

        protected override void OnFormClosed(FormClosedEventArgs e) { deb.Stop(); deb.Dispose(); base.OnFormClosed(e); }

        protected virtual void LoadFile(string f)
        {
            if (!File.Exists(f)) return;
            FileBox.Text = f;
            Src = Fx.Info(f);
            Time.Maximum = Math.Max(1, (int)Math.Min(int.MaxValue, Math.Max(0, Src.Duration * 10)));
            Time.Value = Math.Min(Time.Maximum, (int)(Src.Duration * 10 / 3));
            TimeLbl.Text = Fx.Time(Seconds);
            Refresh2();
        }

        /// Called (debounced) when a setting changes.
        protected void Changed() { deb.Stop(); deb.Start(); }
        protected virtual void Refresh2() { }

        public void Log(string s)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke((Action)(() => Log(s))); } catch { } return; }
            if (LogBox.TextLength > 60000) LogBox.Text = LogBox.Text.Substring(30000);
            LogBox.AppendText(s + Environment.NewLine);
        }

        protected Label Head(string t) { var l = new Label { Text = t, Dock = DockStyle.Top, Height = Theme.S(30), Font = new Font("Segoe UI Semibold", 10.5f), ForeColor = Theme.Cyan, TextAlign = ContentAlignment.BottomLeft }; AddSide(l); return l; }
        protected void AddSide(Control c) { Side.Controls.Add(c); c.BringToFront(); }
        protected ComboBox Combo(string label, int def, params string[] items)
        {
            AddSide(new Label { Text = label, Dock = DockStyle.Top, Height = Theme.S(22), ForeColor = Theme.Muted, TextAlign = ContentAlignment.BottomLeft });
            var c = new DarkCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Dock = DockStyle.Top };
            c.Items.AddRange(items); c.SelectedIndex = def;
            c.SelectedIndexChanged += (o, e) => Changed();
            AddSide(c); return c;
        }
        protected CheckBox Check(string label, bool def)
        {
            var c = new CheckBox { Text = label, Checked = def, Dock = DockStyle.Top, Height = Theme.S(28), ForeColor = Theme.Text };
            c.CheckedChanged += (o, e) => Changed();
            AddSide(c); return c;
        }
        protected FlatBtn Button(string t, Action a, bool primary = false)
        {
            var g = new Panel { Dock = DockStyle.Top, Height = Theme.S(6), BackColor = Theme.Panel }; AddSide(g);
            var b = new FlatBtn(t) { Dock = DockStyle.Top, Height = Theme.S(34), Primary = primary };
            b.Click += (s, e) => a(); AddSide(b); return b;
        }

        /// Runs work on a background thread with the log; one at a time.
        protected void Work(string title, Action a)
        {
            if (Busy) return;
            Busy = true; Cancel = false;
            Log("— " + title);
            new Thread(() =>
            {
                try { a(); } catch (Exception ex) { Log("Error: " + ex.Message); }
                Busy = false;
            }) { IsBackground = true }.Start();
        }
    }

}
