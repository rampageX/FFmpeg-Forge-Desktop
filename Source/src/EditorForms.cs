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
        public float Zoom, SourceW; public bool Fill; public PointF Pan; Point grab; bool panning;      // 5.0: Zoom 0 = whole picture, else 1 = one pixel of the source per pixel of the screen
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if ((Zoom > 0 || Fill) && e.Button == MouseButtons.Left) { panning = true; grab = e.Location; } }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (panning) { Pan = new PointF(Pan.X + e.X - grab.X, Pan.Y + e.Y - grab.Y); grab = e.Location; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); panning = false; }
        public FrameView() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Color.Black; }
        public RectangleF Fit
        {
            get
            {
                if (img == null) return RectangleF.Empty;
                float s = Math.Min(Width / (float)img.Width, Height / (float)img.Height);
                if (Fill) s = Math.Max(Width / (float)img.Width, Height / (float)img.Height); else if (Zoom > 0) s = Zoom * (SourceW > 0 ? SourceW : img.Width) / img.Width;
                float w = img.Width * s, h = img.Height * s;
                if (Fill || Zoom > 0) { float mx = Math.Max(0, (w - Width) / 2), my = Math.Max(0, (h - Height) / 2); Pan = new PointF(Math.Max(-mx, Math.Min(mx, Pan.X)), Math.Max(-my, Math.Min(my, Pan.Y))); return new RectangleF((Width - w) / 2 + Pan.X, (Height - h) / 2 + Pan.Y, w, h); }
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
            Fx.Capture("-y -loglevel error -ss " + Fx.F(Math.Max(0, t)) + " -i " + Fx.Q(file) + " -map 0:v:0 -frames:v 1 -vf \"" + chain + "\" " + Fx.Q(png), 60000);
            if (!File.Exists(png)) return null;
            try { using (var ms = new MemoryStream(File.ReadAllBytes(png))) return new Bitmap(ms); }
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
            Text = AppInfo.Name + " — " + title;
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(1280), Theme.S(800)); MinimumSize = new Size(Theme.S(980), Theme.S(620));
            AppIcon.Apply(this);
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

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (Busy) { Cancel = true; e.Cancel = true; Log("Cancelling…"); } base.OnFormClosing(e); }

        protected virtual void LoadFile(string f)
        {
            if (!File.Exists(f)) return;
            FileBox.Text = f;
            Src = Fx.Info(f);
            Time.Maximum = Math.Max(1, (int)(Src.Duration * 10));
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
        protected MiniSlider Slider(string label, double min, double max, double def, Func<double, string> fmt = null)
        {
            var s = new MiniSlider(label, min, max, def) { Dock = DockStyle.Top };
            if (fmt != null) s.Format = fmt;
            s.Changed += (o, e) => Changed();
            AddSide(s); return s;
        }
        protected ComboBox Combo(string label, int def, params string[] items)
        {
            AddSide(new Label { Text = label, Dock = DockStyle.Top, Height = Theme.S(22), ForeColor = Theme.Muted, TextAlign = ContentAlignment.BottomLeft });
            var c = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Dock = DockStyle.Top };
            c.Items.AddRange(items); c.SelectedIndex = def;
            c.SelectedIndexChanged += (o, e) => Changed();
            AddSide(c); return c;
        }
        protected CheckBox Check(string label, bool def)
        {
            var c = new ForgeCheck { Text = label, Checked = def, Dock = DockStyle.Top, Height = Theme.S(28), ForeColor = Theme.Text };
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

    // ====================================================================== object tracking
    public class TrackForm : EditorBase
    {
        RectangleF box; Point? drag; bool hasBox;
        readonly ComboBox action;
        readonly Label info;

        public TrackForm(string file) : base("Object tracking", file)
        {
            Head("Object tracking");
            info = new Label { Dock = DockStyle.Top, Height = Theme.S(70), ForeColor = Theme.Muted, Text = "Move to a frame where the object is clearly visible, then draw a box around it on the picture." };
            AddSide(info);
            action = Combo("Result", 0, "Draw the box on the video", "Blur the object", "Pixelate the object", "Reframe on the object (follow crop, 9:16)", "Reframe on the object (follow crop, 1:1)", "Positions only (JSON + CSV)");
            Button("Track and export", Run, true);
            View.Overlay += (s, e) =>
            {
                if (!hasBox && drag == null) return;
                var a = View.ToScreen(box.Location); var b = View.ToScreen(new PointF(box.Right, box.Bottom));
                using (var p = new Pen(Theme.Cyan, 2)) e.Graphics.DrawRectangle(p, a.X, a.Y, b.X - a.X, b.Y - a.Y);
            };
            View.MouseDown += (s, e) => { if (View.Image == null) return; drag = e.Location; var p = View.ToImage(e.Location); box = new RectangleF(p, SizeF.Empty); hasBox = false; };
            View.MouseMove += (s, e) =>
            {
                if (drag == null) return;
                var a = View.ToImage(drag.Value); var b = View.ToImage(e.Location);
                box = RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
                View.Invalidate();
            };
            View.MouseUp += (s, e) => { drag = null; hasBox = box.Width > 4 && box.Height > 4; View.Invalidate(); };
            Cursor = Cursors.Default; View.Cursor = Cursors.Cross;
        }

        protected override void Refresh2()
        {
            if (Src == null) return;
            double t = Seconds;
            new Thread(() => { var b = FrameView.Grab(Src.Path, t, 1280); try { BeginInvoke((Action)(() => { View.Image = b; })); } catch { } }) { IsBackground = true }.Start();
        }

        void Run()
        {
            if (Src == null || !hasBox || View.Image == null) { Log("Draw a box around the object first."); return; }
            string miss = VisionAi.Missing("track"); if (miss != null) { Log(miss); return; }
            double k = Src.Width / (double)View.Image.Width;
            var bx = new object[] { (int)(box.X * k), (int)(box.Y * k), (int)(box.Width * k), (int)(box.Height * k) };
            int act = action.SelectedIndex; double t0 = Seconds;
            Work("Tracking from " + Fx.Time(t0), () =>
            {
                var job = VisionAi.NewJob("track", Src, t0, 0);
                string ext = ".mp4", tag = "tracked";
                string o = Fx.OutPath(Src.Path, act == 1 ? "object blurred" : act == 2 ? "object pixelated" : tag, ext);
                string js = Fx.OutPath(Src.Path, "track", ".json");
                job["dec"] = VisionAi.Dec(Src.Path, t0, 0, null);
                job["enc"] = VisionAi.Enc(Src.Path, t0, 0, o, "h264");
                job["box"] = bx.ToList(); job["out_json"] = js;
                job["action"] = act == 0 ? "draw" : act == 1 ? "blur" : act == 2 ? "pixel" : "json";
                string err;
                if (VisionAi.Run(job, p => { }, Log, () => Cancel, out err) != 0) { Log("Failed: " + err); return; }
                var d = MiniJson.Parse(File.ReadAllText(js)) as Dictionary<string, object>;
                var boxes = d["boxes"] as List<object>;
                double fps = Src.FpsDen > 0 ? (double)Src.FpsNum / Src.FpsDen : 25;
                var csv = new StringBuilder("frame,time,found,x,y,w,h\n");
                int lost = 0;
                foreach (List<object> b in boxes) { bool ok = (bool)b[1]; if (!ok) lost++; csv.Append(b[0] + "," + (t0 + Convert.ToDouble(b[0]) / fps).ToString("0.000", Fx.IC) + "," + (ok ? 1 : 0) + "," + b[2] + "," + b[3] + "," + b[4] + "," + b[5] + "\n"); }
                File.WriteAllText(Path.ChangeExtension(js, ".csv"), csv.ToString());
                Log(boxes.Count + " frames tracked" + (lost > 0 ? ", object lost on " + lost : "") + ".  Positions: " + js);
                if (act == 3 || act == 4)
                {
                    var path = new List<VisionAi.Path2>();
                    foreach (List<object> b in boxes) { if (!(bool)b[1]) continue; path.Add(new VisionAi.Path2 { T = Convert.ToDouble(b[0]) / fps, X = Convert.ToDouble(b[2]) + Convert.ToDouble(b[4]) / 2, Y = Convert.ToDouble(b[3]) + Convert.ToDouble(b[5]) / 2 }); }
                    double ar = act == 3 ? 9 / 16.0 : 1; int ow = 1080, oh = act == 3 ? 1920 : 1080;
                    int cw, ch; VisionAi.CropSize(Src.Width, Src.Height, ar, out cw, out ch);
                    string scr = Fx.Temp("vision", ".cmd"); File.WriteAllText(scr, VisionAi.CropScript(path, Src.Width, Src.Height, cw, ch, 0.85, 0.05));
                    o = Fx.OutPath(Src.Path, "follow " + (act == 3 ? "9x16" : "1x1"), ".mp4");
                    int code = Fx.Run("-ss " + Fx.F(t0) + " -i " + Fx.Q(Src.Path) + " -vf \"sendcmd=f='" + Fx.FilterPath(scr) + "',crop@rf=" + cw + ":" + ch + ":0:0,scale=" + ow + ":" + oh + ":flags=lanczos,setsar=1\" -map 0:v:0 -map 0:a? -c:v libx264 -crf 18 -preset medium -pix_fmt yuv420p -c:a aac -b:a 192k " + Fx.Q(o), Src.Duration - t0, null, l => Log("  " + l), () => Cancel, out err);
                    if (code != 0) { Log("Failed: " + err); return; }
                }
                if (act != 5) Log("Written: " + o);
            });
        }
    }

    // ====================================================================== 4.2: object (SAM 2 + ProPainter / LaMa)
    public class ObjectForm : EditorBase
    {
        RectangleF box; Point? drag; bool hasBox;
        readonly ComboBox action, lengthBox, quality;
        readonly MiniSlider grow;

        public ObjectForm(string file) : base("Object: remove, cut out or blur", file)
        {
            Head("Object");
            AddSide(new Label { Dock = DockStyle.Top, Height = Theme.S(92), ForeColor = Theme.Muted, Text = "Move to a frame where the object is clearly visible (the work starts there), then draw a box around it. SAM 2 finds its exact outline and follows it. Pictures work too." });
            action = Combo("Result", 0, "Remove the object (ProPainter / LaMa)", "Cut out the object (transparent)", "Blur the object", "Pixelate the object", "Mask (white object on black)");
            lengthBox = Combo("Length", 0, "From this frame to the end", "10 seconds", "30 seconds", "1 minute");
            grow = Slider("Grow the mask (px)", 0, 30, 6, v => v.ToString("0"));
            quality = Combo("Removal quality (videos)", 1, "Fast (720 px)", "Balanced (960 px)", "High (1280 px, more memory)");
            Button("Run", Run, true);
            Button("Cancel", () => { if (Busy) { Cancel = true; Log("Cancelling…"); } });
            View.Overlay += (s, e) =>
            {
                if (!hasBox && drag == null) return;
                var a = View.ToScreen(box.Location); var b = View.ToScreen(new PointF(box.Right, box.Bottom));
                using (var p = new Pen(Theme.Cyan, 2)) e.Graphics.DrawRectangle(p, a.X, a.Y, b.X - a.X, b.Y - a.Y);
            };
            View.MouseDown += (s, e) => { if (View.Image == null) return; drag = e.Location; var p = View.ToImage(e.Location); box = new RectangleF(p, SizeF.Empty); hasBox = false; };
            View.MouseMove += (s, e) =>
            {
                if (drag == null) return;
                var a = View.ToImage(drag.Value); var b = View.ToImage(e.Location);
                box = RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
                View.Invalidate();
            };
            View.MouseUp += (s, e) => { drag = null; hasBox = box.Width > 4 && box.Height > 4; View.Invalidate(); };
            View.Cursor = Cursors.Cross;
        }

        protected override void Refresh2()
        {
            if (Src == null) return;
            double t = Seconds;
            new Thread(() => { var b = FrameView.Grab(Src.Path, t, 1280); try { BeginInvoke((Action)(() => { View.Image = b; })); } catch { } }) { IsBackground = true }.Start();
        }

        bool Picture { get { return Src != null && (Src.Kind == MediaKind.Image || Src.Duration <= 0.05); } }

        void Run()
        {
            if (Src == null || !hasBox || View.Image == null) { Log("Draw a box around the object first."); return; }
            string miss = VisionAi.Missing("object"); if (miss != null) { Log(miss); return; }
            int act = action.SelectedIndex;
            bool pic = Picture;
            if (act == 0 && !pic && !AiExtras.ProPainter) { Log("ProPainter is not installed: AI Models > ProPainter (needed to remove an object from a video)."); return; }
            if (act == 0 && !pic && !ModelLicenses.ConfirmUse(this, new[] { ModelLicenses.For("ProPainter") })) return;     // 4.2: non-commercial model
            if (act == 0 && pic && !AiExtras.Lama) { Log("LaMa is not installed: AI Models > LaMa (needed to remove an object from a picture)."); return; }
            double k = Src.Width / (double)View.Image.Width;
            var bx = new List<object> { (int)(box.X * k), (int)(box.Y * k), (int)(box.Width * k), (int)(box.Height * k) };
            double t0 = pic ? 0 : Seconds;
            double dur = pic ? 0 : new[] { 0.0, 10, 30, 60 }[Math.Max(0, lengthBox.SelectedIndex)];
            int px = new[] { 720, 960, 1280 }[Math.Max(0, quality.SelectedIndex)];
            int g = (int)Math.Round(grow.Value);
            Work((pic ? "Picture" : "From " + Fx.Time(t0)) + ": SAM 2" + (act == 0 ? (pic ? " + LaMa" : " + ProPainter") : ""), () =>
            {
                if (act == 0 && !pic) Log("ProPainter: S-Lab licence 1.0, non-commercial use only.");
                var job = VisionAi.NewJob("object", Src, t0, dur);
                string[] tags = { "object removed", "object cut out", "object blurred", "object pixelated", "object mask" };
                string ext = pic ? ".png" : act == 1 ? ".mov" : ".mp4";
                string o = Fx.OutPath(Src.Path, tags[act], ext);
                job["dec"] = VisionAi.Dec(Src.Path, t0, dur, null);
                if (pic)
                    job["enc"] = new List<object> { "-frames:v", "1", "-c:v", "png", "-pix_fmt", act == 1 ? "rgba" : act == 4 ? "gray" : "rgb24", o };
                else
                    job["enc"] = VisionAi.Enc(Src.Path, t0, dur, o, act == 1 ? "prores4444" : act == 4 ? "gray" : "h264");
                string tmp = Fx.TempDir(Path.Combine("vision", "object_" + Guid.NewGuid().ToString("N").Substring(0, 8)));
                job["box"] = bx; job["action"] = new[] { "remove", "cutout", "blur", "pixel", "mask" }[act];
                job["tmp"] = tmp; job["dilate"] = g; job["pp_max"] = px;
                job["sam2_dir"] = AiExtras.Sam2Dir; job["sam2"] = AiExtras.Sam2File;
                job["propainter_dir"] = AiExtras.ProPainterDir; job["lama"] = AiExtras.LamaFile;
                string err;
                int code = VisionAi.Run(job, p => { }, Log, () => Cancel, out err);
                try { Directory.Delete(tmp, true); } catch { }
                if (code != 0) { Log("Failed: " + err); return; }
                Log("Written: " + o);
            });
        }
    }

    // ====================================================================== chroma key
    public class ChromaKeyForm : EditorBase
    {
        readonly IToolHost host;
        Color key = Color.FromArgb(0, 177, 64);
        readonly Panel swatch;
        readonly ComboBox mode, spill, bg, outFmt;
        readonly MiniSlider sim, blend, spillMix, shrink;
        readonly TextBox bgFile;
        Bitmap original;
        bool picking;

        public ChromaKeyForm(string file, IToolHost host) : base("Chroma key", file)
        {
            this.host = host;
            Head("Key colour");
            swatch = new Panel { Dock = DockStyle.Top, Height = Theme.S(30), BackColor = key };
            AddSide(swatch);
            Button("Pick the colour on the picture", () => { picking = true; View.Cursor = Cursors.Cross; Log("Click the green / blue screen on the picture."); });
            Button("Choose a colour…", () => { using (var d = new ColorDialog { Color = key, FullOpen = true }) if (d.ShowDialog(this) == DialogResult.OK) { key = d.Color; swatch.BackColor = key; Changed(); } });
            Head("Keying");
            mode = Combo("Method", 0, "chromakey (YUV, soft edges)", "colorkey (RGB)", "hsvkey (hue based)");
            sim = Slider("Similarity", 0.01, 0.6, 0.14, v => v.ToString("0.00"));
            blend = Slider("Softness (blend)", 0, 0.5, 0.06, v => v.ToString("0.00"));
            shrink = Slider("Shrink the edges (px)", 0, 6, 1, v => v.ToString("0"));
            spill = Combo("Spill suppression", 1, "Off", "Green screen", "Blue screen");
            spillMix = Slider("Spill amount", 0, 1, 0.5, v => v.ToString("0.00"));
            Head("Background");
            bg = Combo("Show / export over", 0, "Transparent (checkerboard)", "Black", "White", "Picture or video (below)");
            bgFile = new TextBox { Dock = DockStyle.Top, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            AddSide(bgFile);
            Button("Choose the background…", () => { using (var d = new OpenFileDialog { Filter = "Pictures and videos|*.png;*.jpg;*.jpeg;*.bmp;*.mp4;*.mov;*.mkv;*.webm|All files|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) { bgFile.Text = d.FileName; bg.SelectedIndex = 3; Changed(); } });
            Head("Export");
            outFmt = Combo("Format", 0, "ProRes 4444 with alpha (MOV)", "WebM VP9 with alpha", "PNG sequence with alpha", "H.264 MP4 over the background");
            Button("Export", Export, true);
            Button("Add to the conversion filters", () =>
            {
                if (host == null) return;
                string c = Chain(); if (bg.SelectedIndex == 1 || bg.SelectedIndex == 2) c += ",premultiply=inplace=1";
                host.AddVideoFilter(c); Log("Added to the conversion filters: " + c + "  (transparency is kept by formats with alpha: ProRes 4444, WebM VP9, PNG)");
            });
            View.MouseDown += (s, e) =>
            {
                if (!picking || original == null) return;
                picking = false; View.Cursor = Cursors.Default;
                var p = View.ToImage(e.Location);
                int x = Math.Max(0, Math.Min(original.Width - 1, (int)p.X)), y = Math.Max(0, Math.Min(original.Height - 1, (int)p.Y));
                // average of a 7×7 area: steadier than one pixel
                int r = 0, g = 0, b = 0, n = 0;
                for (int dy = -3; dy <= 3; dy++) for (int dx = -3; dx <= 3; dx++) { int xx = x + dx, yy = y + dy; if (xx < 0 || yy < 0 || xx >= original.Width || yy >= original.Height) continue; var c = original.GetPixel(xx, yy); r += c.R; g += c.G; b += c.B; n++; }
                key = Color.FromArgb(r / n, g / n, b / n); swatch.BackColor = key;
                spill.SelectedIndex = key.G >= key.B ? 1 : 2;
                Log("Key colour: #" + key.R.ToString("X2") + key.G.ToString("X2") + key.B.ToString("X2"));
                Changed();
            };
        }

        string Hex { get { return "0x" + key.R.ToString("X2") + key.G.ToString("X2") + key.B.ToString("X2"); } }

        string Chain()
        {
            var sb = new StringBuilder("format=yuva444p,");
            if (mode.SelectedIndex == 0) sb.Append("chromakey=color=" + Hex + ":similarity=" + Fx.F(sim.Value) + ":blend=" + Fx.F(blend.Value));
            else if (mode.SelectedIndex == 1) sb.Append("format=rgba,colorkey=color=" + Hex + ":similarity=" + Fx.F(sim.Value * 1.6) + ":blend=" + Fx.F(blend.Value));
            else
            {
                float h = key.GetHue(), sat = key.GetSaturation(), val = key.GetBrightness();
                sb.Append("format=yuva444p,hsvkey=hue=" + Fx.F(h) + ":sat=" + Fx.F(Math.Min(1, sat)) + ":val=" + Fx.F(Math.Min(1, val)) + ":similarity=" + Fx.F(sim.Value) + ":blend=" + Fx.F(blend.Value));
            }
            if (spill.SelectedIndex > 0) sb.Append(",format=gbrap,despill=type=" + (spill.SelectedIndex == 1 ? "green" : "blue") + ":mix=" + Fx.F(spillMix.Value) + ":expand=" + Fx.F(spillMix.Value * 0.5));
            int sh = (int)Math.Round(shrink.Value);
            return sh > 0 ? ShrinkChain(sb.ToString(), sh) : sb.ToString();
        }

        static string ShrinkChain(string key, int px)
        {
            // keyed picture → its alpha eroded px times → merged back
            return key + ",split[kc][ka];[ka]alphaextract" + string.Concat(Enumerable.Repeat(",erosion", px)) + ",gblur=sigma=0.8[kae];[kc][kae]alphamerge";
        }

        protected override void Refresh2()
        {
            if (Src == null) return;
            double t = Seconds; string chain = Chain(); int b = bg.SelectedIndex; string bgf = bgFile.Text;
            new Thread(() =>
            {
                var orig = FrameView.Grab(Src.Path, t, 1280);
                var keyed = FrameView.Grab(Src.Path, t, 1280, chain, true);
                Bitmap under = null;
                if (b == 3 && File.Exists(bgf) && keyed != null) { var u = FrameView.Grab(bgf, 0, 1280); if (u != null) { under = new Bitmap(u, keyed.Width, keyed.Height); u.Dispose(); } }
                else if ((b == 1 || b == 2) && keyed != null) { under = new Bitmap(keyed.Width, keyed.Height); using (var g = Graphics.FromImage(under)) g.Clear(b == 1 ? Color.Black : Color.White); }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (original != null) original.Dispose(); original = orig;
                        var old = View.Under; View.Under = under; if (old != null) old.Dispose();
                        View.Checker = b == 0; View.Image = keyed ?? orig;
                        if (keyed == null) Log("The key filter failed on this frame (check the settings).");
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        }

        void Export()
        {
            if (Src == null) return;
            string chain = Chain(); int f = outFmt.SelectedIndex, b = bg.SelectedIndex; string bgf = bgFile.Text;
            Work("Chroma key export", () =>
            {
                string o, args, err;
                string inp = "-i " + Fx.Q(Src.Path);
                if (f == 3)
                {
                    o = Fx.OutPath(Src.Path, "keyed", ".mp4");
                    string bgIn = b == 3 && File.Exists(bgf) ? (IsPicture(bgf) ? " -loop 1 -i " + Fx.Q(bgf) : " -stream_loop -1 -i " + Fx.Q(bgf)) : " -f lavfi -i color=c=" + (b == 2 ? "white" : "black") + ":s=" + Src.Width + "x" + Src.Height;
                    args = inp + bgIn + " -filter_complex \"[1:v]scale=" + Src.Width + ":" + Src.Height + ":force_original_aspect_ratio=increase,crop=" + Src.Width + ":" + Src.Height + ",setsar=1[bg];[0:v:0]" + chain + "[fg];[bg][fg]overlay=shortest=1,format=yuv420p[v]\" -map \"[v]\" -map 0:a? -c:v libx264 -crf 17 -preset medium -c:a aac -b:a 256k -shortest " + Fx.Q(o);
                }
                else if (f == 2)
                {
                    string dir = Path.Combine(Path.GetDirectoryName(Src.Path), Path.GetFileNameWithoutExtension(Src.Path) + " - keyed PNG"); Directory.CreateDirectory(dir);
                    o = dir; args = inp + " -map 0:v:0 -vf \"" + chain + ",format=rgba\" -c:v png " + Fx.Q(Path.Combine(dir, "%06d.png"));
                }
                else
                {
                    o = Fx.OutPath(Src.Path, "keyed", f == 0 ? ".mov" : ".webm");
                    args = inp + " -map 0:v:0 -map 0:a? -vf \"" + chain + "\" " + (f == 0 ? "-c:v prores_ks -profile:v 4 -pix_fmt yuva444p10le -c:a pcm_s16le" : "-c:v libvpx-vp9 -pix_fmt yuva420p -b:v 0 -crf 22 -row-mt 1 -c:a libopus") + " " + Fx.Q(o);
                }
                int code = Fx.Run(args, Src.Duration, null, l => Log("  " + l), () => Cancel, out err);
                Log(code == 0 ? "Written: " + o : "Failed: " + err);
            });
        }

        static bool IsPicture(string f) { string e = Path.GetExtension(f).ToLowerInvariant(); return e == ".png" || e == ".jpg" || e == ".jpeg" || e == ".bmp" || e == ".webp" || e == ".tif"; }
    }

    // ====================================================================== mask editor
    public class MaskEditorForm : EditorBase
    {
        class Shape { public string Kind; public List<PointF> P = new List<PointF>(); }
        readonly List<Shape> shapes = new List<Shape>();
        Shape drawing; string tool = "rect";
        readonly ComboBox effect;
        readonly MiniSlider feather, amount;
        readonly CheckBox invert;
        readonly TextBox tStart, tEnd;
        readonly IToolHost host;
        readonly List<FlatBtn> toolBtns = new List<FlatBtn>();

        public MaskEditorForm(string file, IToolHost host) : base("Graphic mask editor", file)
        {
            this.host = host;
            Head("Draw");
            var row = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(40), BackColor = Theme.Panel };
            foreach (var t in new[] { "rect", "ellipse", "polygon" })
            {
                var b = new FlatBtn(t == "rect" ? "Rectangle" : t == "ellipse" ? "Ellipse" : "Polygon") { Width = Theme.S(96), Height = Theme.S(32), Margin = new Padding(0, 0, Theme.S(4), 0), Toggled = t == "rect" };
                string tt = t; b.Click += (s, e) => { tool = tt; foreach (var x in toolBtns) x.Toggled = x == b; Log(tt == "polygon" ? "Polygon: click the points, double-click to close." : "Drag on the picture."); };
                toolBtns.Add(b); row.Controls.Add(b);
            }
            AddSide(row);
            Button("Undo the last shape", () => { if (shapes.Count > 0) shapes.RemoveAt(shapes.Count - 1); View.Invalidate(); Changed(); });
            Button("Clear all", () => { shapes.Clear(); View.Invalidate(); Changed(); });
            feather = Slider("Feather (edge softness, px)", 0, 80, 12, v => v.ToString("0"));
            invert = Check("Invert (apply outside the shapes)", false);
            Head("Effect in the mask");
            effect = Combo("Effect", 0, "Blur", "Pixelate", "Darken", "Brighten", "Black & white", "Solid black", "Keep only the mask (black outside)", "Warm colour", "Cool colour");
            amount = Slider("Strength", 0, 100, 60, v => v.ToString("0"));
            AddSide(new Label { Text = "Time range (empty = whole video)", Dock = DockStyle.Top, Height = Theme.S(24), ForeColor = Theme.Muted, TextAlign = ContentAlignment.BottomLeft });
            var tr = new TableLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(30), ColumnCount = 2, BackColor = Theme.Panel };
            tr.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); tr.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            tStart = new TextBox { Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            tEnd = new TextBox { Dock = DockStyle.Fill, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            tr.Controls.Add(tStart, 0, 0); tr.Controls.Add(tEnd, 1, 0); AddSide(tr);
            Button("Start / end = current time", () => { if (tStart.Text.Length == 0 || tEnd.Text.Length > 0) { tStart.Text = Fx.Time(Seconds); tEnd.Text = ""; } else tEnd.Text = Fx.Time(Seconds); });
            Head("Result");
            Button("Preview the effect", () => Refresh2());
            Button("Export the video", Export, true);
            Button("Add to the conversion filters", () => { string c = FilterChain(true); if (c != null && host != null) { host.AddVideoFilter(c); Log("Added to the conversion filters."); } });
            View.Overlay += DrawShapes;
            View.MouseDown += (s, e) =>
            {
                if (View.Image == null || e.Button != MouseButtons.Left) return;
                var p = View.ToImage(e.Location);
                if (tool == "polygon")
                {
                    if (drawing == null) { drawing = new Shape { Kind = "polygon" }; }
                    drawing.P.Add(p);
                    if (e.Clicks >= 2 && drawing.P.Count >= 3) { shapes.Add(drawing); drawing = null; Changed(); }
                }
                else drawing = new Shape { Kind = tool, P = { p, p } };
                View.Invalidate();
            };
            View.MouseMove += (s, e) => { if (drawing != null && tool != "polygon" && e.Button == MouseButtons.Left) { drawing.P[1] = View.ToImage(e.Location); View.Invalidate(); } };
            View.MouseUp += (s, e) => { if (drawing != null && tool != "polygon") { if (Math.Abs(drawing.P[1].X - drawing.P[0].X) > 3) shapes.Add(drawing); drawing = null; View.Invalidate(); Changed(); } };
            View.Cursor = Cursors.Cross;
        }

        Bitmap frame;

        void DrawShapes(object s, PaintEventArgs e)
        {
            var g = e.Graphics;
            foreach (var sh in shapes.Concat(drawing != null ? new[] { drawing } : new Shape[0]))
            {
                var pts = sh.P.Select(p => View.ToScreen(p)).ToArray();
                using (var pen = new Pen(Theme.Cyan, 2) { DashStyle = sh == drawing ? DashStyle.Dash : DashStyle.Solid })
                using (var fill = new SolidBrush(Color.FromArgb(50, Theme.Cyan)))
                {
                    if (sh.Kind == "polygon") { if (pts.Length > 1) { if (sh != drawing && pts.Length > 2) { g.FillPolygon(fill, pts); g.DrawPolygon(pen, pts); } else g.DrawLines(pen, pts); } foreach (var p in pts) g.FillEllipse(Brushes.White, p.X - 3, p.Y - 3, 6, 6); }
                    else
                    {
                        var r = RectangleF.FromLTRB(Math.Min(pts[0].X, pts[1].X), Math.Min(pts[0].Y, pts[1].Y), Math.Max(pts[0].X, pts[1].X), Math.Max(pts[0].Y, pts[1].Y));
                        if (sh.Kind == "rect") { g.FillRectangle(fill, r); g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height); } else { g.FillEllipse(fill, r); g.DrawEllipse(pen, r); }
                    }
                }
            }
        }

        /// The mask as a PNG at the video's size (white = effect).
        string MaskPng()
        {
            if (Src == null || frame == null || shapes.Count == 0) return null;
            double k = Src.Width / (double)frame.Width;
            using (var bmp = new Bitmap(Src.Width, Src.Height, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(invert.Checked ? Color.White : Color.Black);
                using (var b = new SolidBrush(invert.Checked ? Color.Black : Color.White))
                    foreach (var sh in shapes)
                    {
                        var pts = sh.P.Select(p => new PointF((float)(p.X * k), (float)(p.Y * k))).ToArray();
                        if (sh.Kind == "polygon") g.FillPolygon(b, pts);
                        else
                        {
                            var r = RectangleF.FromLTRB(Math.Min(pts[0].X, pts[1].X), Math.Min(pts[0].Y, pts[1].Y), Math.Max(pts[0].X, pts[1].X), Math.Max(pts[0].Y, pts[1].Y));
                            if (sh.Kind == "rect") g.FillRectangle(b, r); else g.FillEllipse(b, r);
                        }
                    }
                string dir = Path.Combine(AppPaths.DataDir, "masks"); Directory.CreateDirectory(dir);
                string p2 = Path.Combine(dir, "mask_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png");
                bmp.Save(p2, ImageFormat.Png);
                return p2;
            }
        }

        string Effect()
        {
            double a = amount.Value / 100.0;
            switch (effect.SelectedIndex)
            {
                case 0: return "gblur=sigma=" + Fx.F(4 + a * 40);
                case 1: int px = (int)(6 + a * 40); return "pixelize=w=" + px + ":h=" + px;
                case 2: return "eq=brightness=" + Fx.F(-0.6 * a);
                case 3: return "eq=brightness=" + Fx.F(0.4 * a);
                case 4: return "hue=s=" + Fx.F(1 - a);
                case 5: case 6: return "drawbox=c=black:t=fill";
                case 7: return "colorbalance=rs=" + Fx.F(0.3 * a) + ":bs=" + Fx.F(-0.3 * a) + ":rm=" + Fx.F(0.2 * a) + ":bm=" + Fx.F(-0.2 * a);
                default: return "colorbalance=rs=" + Fx.F(-0.3 * a) + ":bs=" + Fx.F(0.3 * a) + ":rm=" + Fx.F(-0.2 * a) + ":bm=" + Fx.F(0.2 * a);
            }
        }

        string FilterChain(bool keepFile)
        {
            if (shapes.Count == 0) { Log("Draw at least one shape on the picture."); return null; }
            bool keepOnly = effect.SelectedIndex == 6;
            bool inv = invert.Checked;
            if (keepOnly) invert.Checked = !inv;
            string mask = MaskPng();
            if (keepOnly) invert.Checked = inv;
            if (mask == null) return null;
            double a = Fx.ParseTime(tStart.Text), b = Fx.ParseTime(tEnd.Text);
            string en = !double.IsNaN(a) ? ":enable='between(t," + Fx.F(a) + "," + Fx.F(double.IsNaN(b) ? 1e9 : b) + ")'" : "";
            string fe = feather.Value >= 1 ? ",gblur=sigma=" + Fx.F(feather.Value / 2.5) : "";
            return "split[mo][mi];[mi]" + Effect() + "[me];movie='" + Fx.FilterPath(mask) + "',format=gray" + fe + ",scale=" + Src.Width + ":" + Src.Height + "[mm];[me][mm]alphamerge[ma];[mo][ma]overlay=format=auto" + en;
        }

        protected override void Refresh2()
        {
            if (Src == null) return;
            double t = Seconds;
            string chain = shapes.Count > 0 ? FilterChain(false) : null;
            new Thread(() =>
            {
                var f = FrameView.Grab(Src.Path, t, 1280);
                Bitmap fx = chain != null ? FrameView.Grab(Src.Path, t, 1280, chain) : null;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (frame != null) frame.Dispose(); frame = f;
                        View.Image = fx ?? (f != null ? new Bitmap(f) : null);
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        }

        void Export()
        {
            if (Src == null) return;
            string chain = FilterChain(true); if (chain == null) return;
            Work("Mask export", () =>
            {
                string o = Fx.OutPath(Src.Path, "masked", ".mp4"), err;
                int code = Fx.Run("-i " + Fx.Q(Src.Path) + " -map 0:v:0 -map 0:a? -vf \"" + chain + "\" -c:v libx264 -crf 17 -preset medium -pix_fmt yuv420p -c:a copy " + Fx.Q(o), Src.Duration, null, l => Log("  " + l), () => Cancel, out err);
                Log(code == 0 ? "Written: " + o : "Failed: " + err);
            });
        }
    }

    // ====================================================================== chapter editor
    public class ChapterEditorForm : Form
    {
        readonly DataGridView grid;
        readonly TextBox fileBox, logBox;
        Job src;

        public ChapterEditorForm(string file)
        {
            Text = AppInfo.Name + " — Chapter editor";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(900), Theme.S(640));
            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(48), ColumnCount = 2, Padding = new Padding(Theme.S(12), Theme.S(8), Theme.S(12), Theme.S(4)) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(50)));
            fileBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            var bB = new FlatBtn("…") { Dock = DockStyle.Fill };
            bB.Click += (s, e) => { using (var d = new OpenFileDialog { Filter = "Videos|*.mkv;*.mp4;*.m4v;*.mov;*.webm|All files|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) LoadFile(d.FileName); };
            top.Controls.Add(fileBox, 0, 0); top.Controls.Add(bB, 1, 0);
            grid = new DataGridView { Dock = DockStyle.Fill, BackgroundColor = Theme.Card, ForeColor = Color.Black, AllowUserToAddRows = true, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BorderStyle = BorderStyle.None };
            grid.Columns.Add("t", "Start (hh:mm:ss.mmm)"); grid.Columns.Add("n", "Title");
            grid.Columns[0].FillWeight = 30;
            var side = new FlowLayoutPanel { Dock = DockStyle.Right, Width = Theme.S(220), FlowDirection = FlowDirection.TopDown, BackColor = Theme.Panel, Padding = new Padding(Theme.S(10)) };
            Action<string, Action> b = (t, a) => { var x = new FlatBtn(t) { Width = Theme.S(196), Height = Theme.S(32), Margin = new Padding(0, 0, 0, Theme.S(6)) }; x.Click += (s, e) => a(); side.Controls.Add(x); };
            b("Sort by time", () => Fill(Read().OrderBy(c => c.Start).ToList()));
            b("Number the titles", () => { var l = Read(); for (int i = 0; i < l.Count; i++) l[i].Title = "Chapter " + (i + 1); Fill(l); });
            b("Every N minutes…", () => { if (src == null) return; double n = 5; for (double t = 0; t < src.Duration; t += n * 60) grid.Rows.Add(Fx.Time(t), "Chapter " + (grid.Rows.Count)); });
            b("Import text / metadata…", () => { using (var d = new OpenFileDialog { Filter = "Chapter files|*.txt;*.ffmeta;*.xml|All files|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) Fill(Toolkit.ParseChapterText(File.ReadAllText(d.FileName))); });
            b("Paste (YouTube lines)", () => { if (Clipboard.ContainsText()) Fill(Toolkit.ParseChapterText(Clipboard.GetText())); });
            b("Copy as YouTube lines", () => { var l = Read(); Clipboard.SetText(string.Join("\r\n", l.Select(c => Fx.Time(c.Start, false) + " " + c.Title).ToArray())); Log("Copied."); });
            b("Export OGM text…", () => { using (var d = new SaveFileDialog { Filter = "Text|*.txt", FileName = "chapters.txt" }) if (d.ShowDialog(this) == DialogResult.OK) File.WriteAllText(d.FileName, Toolkit.ChaptersToText(Read())); });
            b("Remove all", () => grid.Rows.Clear());
            var save = new FlatBtn("Write into a copy") { Width = Theme.S(196), Height = Theme.S(38), Primary = true, Margin = new Padding(0, Theme.S(12), 0, 0) };
            save.Click += (s, e) => Write(); side.Controls.Add(save);
            logBox = new TextBox { Dock = DockStyle.Bottom, Height = Theme.S(90), Multiline = true, ReadOnly = true, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            Controls.Add(grid); Controls.Add(side); Controls.Add(logBox); Controls.Add(top);
            if (file != null) Shown += (s, e) => LoadFile(file);
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        void Log(string s) { logBox.AppendText(s + Environment.NewLine); }

        void LoadFile(string f)
        {
            if (!File.Exists(f)) return;
            fileBox.Text = f; src = Fx.Info(f);
            var ch = Toolkit.ReadChapters(f);
            Fill(ch);
            Log(Path.GetFileName(f) + ": " + ch.Count + " chapters, " + Fx.Time(src.Duration));
        }

        void Fill(List<Chapter> l) { grid.Rows.Clear(); foreach (var c in l) grid.Rows.Add(Fx.Time(c.Start), c.Title); }

        List<Chapter> Read()
        {
            var r = new List<Chapter>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.IsNewRow) continue;
                double t = Fx.ParseTime(Convert.ToString(row.Cells[0].Value));
                if (double.IsNaN(t)) continue;
                r.Add(new Chapter { Start = t, Title = Convert.ToString(row.Cells[1].Value) ?? "" });
            }
            return r;
        }

        void Write()
        {
            if (src == null) return;
            var l = Read().OrderBy(c => c.Start).ToList();
            string ext = Path.GetExtension(src.Path).ToLowerInvariant(); if (ext != ".mkv" && ext != ".mp4" && ext != ".m4v" && ext != ".mov") ext = ".mkv";
            string err; string o = Toolkit.WriteChapters(src.Path, l, Fx.OutPath(src.Path, "chapters", ext), Log, out err);
            Log(o != null ? "Written: " + o + " (" + l.Count + " chapters)" : "Failed: " + err);
        }
    }

    // ====================================================================== metadata editor
    public class MetadataEditorForm : Form
    {
        readonly DataGridView grid;
        readonly TextBox fileBox, logBox;
        readonly CheckBox strip;
        List<Toolkit.MetaTag> original = new List<Toolkit.MetaTag>();
        string path;

        public MetadataEditorForm(string file)
        {
            Text = AppInfo.Name + " — Metadata editor";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(1000), Theme.S(680));
            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(48), ColumnCount = 2, Padding = new Padding(Theme.S(12), Theme.S(8), Theme.S(12), Theme.S(4)) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(50)));
            fileBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            var bB = new FlatBtn("…") { Dock = DockStyle.Fill };
            bB.Click += (s, e) => { using (var d = new OpenFileDialog { Filter = "All files|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) LoadFile(d.FileName); };
            top.Controls.Add(fileBox, 0, 0); top.Controls.Add(bB, 1, 0);
            grid = new DataGridView { Dock = DockStyle.Fill, BackgroundColor = Theme.Card, ForeColor = Color.Black, AllowUserToAddRows = true, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BorderStyle = BorderStyle.None };
            grid.Columns.Add("s", "Target (file or #stream)"); grid.Columns.Add("k", "Key"); grid.Columns.Add("v", "Value");
            grid.Columns[0].FillWeight = 22; grid.Columns[1].FillWeight = 22;
            var side = new FlowLayoutPanel { Dock = DockStyle.Right, Width = Theme.S(240), FlowDirection = FlowDirection.TopDown, BackColor = Theme.Panel, Padding = new Padding(Theme.S(10)) };
            Action<string, Action> b = (t, a) => { var x = new FlatBtn(t) { Width = Theme.S(216), Height = Theme.S(32), Margin = new Padding(0, 0, 0, Theme.S(6)) }; x.Click += (s, e) => a(); side.Controls.Add(x); };
            b("Add common tags", () => { foreach (var k in new[] { "title", "artist", "album", "date", "genre", "comment", "description", "copyright", "encoded_by" }) if (!Rows().Any(r => r.Stream < 0 && r.Key == k)) grid.Rows.Add("file", k, ""); });
            b("Set language of all audio…", () => SetLang("audio"));
            b("Set language of all subtitles…", () => SetLang("subtitle"));
            strip = new ForgeCheck { Text = "Strip every existing tag first", ForeColor = Theme.Text, Width = Theme.S(216), Height = Theme.S(28) };
            side.Controls.Add(strip);
            var save = new FlatBtn("Write into a copy") { Width = Theme.S(216), Height = Theme.S(38), Primary = true, Margin = new Padding(0, Theme.S(12), 0, 0) };
            save.Click += (s, e) => Write(); side.Controls.Add(save);
            side.Controls.Add(new Label { Text = "Dispositions: rows with key 'default' / 'forced' and value 1 or 0.\nPictures: ExifTool writes the tags when installed (AI Models > ExifTool).", Width = Theme.S(216), Height = Theme.S(110), ForeColor = Theme.Muted });
            logBox = new TextBox { Dock = DockStyle.Bottom, Height = Theme.S(90), Multiline = true, ReadOnly = true, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            Controls.Add(grid); Controls.Add(side); Controls.Add(logBox); Controls.Add(top);
            if (file != null) Shown += (s, e) => LoadFile(file);
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        void Log(string s) { logBox.AppendText(s + Environment.NewLine); }

        static bool IsPicture(string f) { string e = Path.GetExtension(f).ToLowerInvariant(); return new[] { ".jpg", ".jpeg", ".png", ".tif", ".tiff", ".heic", ".webp", ".dng", ".cr2", ".cr3", ".nef", ".arw" }.Contains(e); }

        void LoadFile(string f)
        {
            if (!File.Exists(f)) return;
            path = f; fileBox.Text = f; grid.Rows.Clear();
            List<string> streams;
            original = Toolkit.ReadMetadata(f, out streams);
            foreach (var t in original) grid.Rows.Add(t.Stream < 0 ? "file" : "#" + t.Stream + " " + t.Type, t.Key, t.Value);
            Log(Path.GetFileName(f) + ": " + original.Count + " tags. Streams: " + string.Join(", ", streams.ToArray()));
            if (IsPicture(f) && Integrations.ExifTool != null)
            {
                string o, e;
                Integrations.Exec(Integrations.ExifTool, "-s -G0 -charset filename=utf8 " + Fx.Q(f), out o, out e);
                foreach (var l in o.Split('\n').Take(200)) { int i = l.IndexOf(':', l.IndexOf(']') + 1); if (i < 0) continue; var k = l.Substring(0, i).Trim(); if (k.StartsWith("[EXIF]") || k.StartsWith("[XMP]") || k.StartsWith("[IPTC]")) grid.Rows.Add("exif", k.Substring(k.IndexOf(']') + 1).Trim(), l.Substring(i + 1).Trim()); }
            }
        }

        List<Toolkit.MetaTag> Rows()
        {
            var r = new List<Toolkit.MetaTag>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.IsNewRow) continue;
                string tgt = Convert.ToString(row.Cells[0].Value) ?? "file", k = Convert.ToString(row.Cells[1].Value), v = Convert.ToString(row.Cells[2].Value) ?? "";
                if (string.IsNullOrWhiteSpace(k)) continue;
                int st = -1; string type = tgt == "exif" ? "exif" : "file";
                if (tgt.StartsWith("#")) { var p = tgt.Substring(1).Split(' '); int.TryParse(p[0], out st); type = p.Length > 1 ? p[1] : "stream"; }
                if (k == "default" || k == "forced") type = "disposition";
                r.Add(new Toolkit.MetaTag { Stream = st, Type = type, Key = k.Trim(), Value = v });
            }
            return r;
        }

        void SetLang(string kind)
        {
            string lang = InputBox.Show("ISO 639-2 language code (fra, eng, deu, spa, jpn…):", "eng");
            if (string.IsNullOrEmpty(lang)) return;
            List<string> streams; Toolkit.ReadMetadata(path, out streams);
            foreach (var s in streams.Where(x => x.Contains(" " + kind)))
            {
                string id = s.Split(' ')[0];
                bool found = false;
                foreach (DataGridViewRow row in grid.Rows) if (!row.IsNewRow && Convert.ToString(row.Cells[0].Value).StartsWith(id + " ") && Convert.ToString(row.Cells[1].Value) == "language") { row.Cells[2].Value = lang; found = true; }
                if (!found) grid.Rows.Add(id + " " + kind, "language", lang);
            }
        }

        void Write()
        {
            if (path == null) return;
            var rows = Rows();
            var exif = rows.Where(r => r.Type == "exif").ToList();
            var tags = rows.Where(r => r.Type != "exif").ToList();
            if (IsPicture(path) && Integrations.ExifTool != null)
            {
                string dst = Fx.OutPath(path, "tagged", Path.GetExtension(path));
                File.Copy(path, dst);
                var sb = new StringBuilder("-overwrite_original -charset filename=utf8 " + (strip.Checked ? "-all= " : ""));
                foreach (var t in exif) sb.Append(Fx.Q("-" + t.Key + "=" + t.Value) + " ");
                foreach (var t in tags.Where(x => x.Stream < 0)) sb.Append(Fx.Q("-XMP:" + t.Key + "=" + t.Value) + " ");
                string o, e;
                int code = Integrations.Exec(Integrations.ExifTool, sb + Fx.Q(dst), out o, out e);
                Log(code == 0 ? "Written: " + dst : "ExifTool: " + e + o);
                return;
            }
            var removed = original.Where(t => t.Type != "disposition" && !tags.Any(x => x.Stream == t.Stream && x.Key == t.Key)).ToList();
            string ext = Path.GetExtension(path);
            string err; string res = Toolkit.WriteMetadata(path, tags, removed, Fx.OutPath(path, "tagged", ext), strip.Checked, Log, out err);
            Log(res != null ? "Written: " + res : "Failed: " + err);
        }

    }

    /// Small text prompt.
    public static class InputBox
    {
        public static string Show(string prompt, string def)
        {
            using (var f = new Form { Text = AppInfo.Name, ClientSize = new Size(Theme.S(420), Theme.S(130)), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, BackColor = Theme.Bg, ForeColor = Theme.Text, Font = new Font("Segoe UI", 9.5f) })
            {
                var l = new Label { Text = prompt, Left = Theme.S(12), Top = Theme.S(12), Width = Theme.S(396), Height = Theme.S(36) };
                var t = new TextBox { Text = def, Left = Theme.S(12), Top = Theme.S(52), Width = Theme.S(396), BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = Theme.S(228), Top = Theme.S(90), Width = Theme.S(86), FlatStyle = FlatStyle.Flat };
                var no = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = Theme.S(322), Top = Theme.S(90), Width = Theme.S(86), FlatStyle = FlatStyle.Flat };
                f.Controls.AddRange(new Control[] { l, t, ok, no }); f.AcceptButton = ok; f.CancelButton = no;
                return f.ShowDialog() == DialogResult.OK ? t.Text.Trim() : null;
            }
        }
    }
}
