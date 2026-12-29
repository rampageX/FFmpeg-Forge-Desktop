using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// The tracks of the Stem Studio: name, Solo, Mute and level on the left, the sound on the right, the playhead over all of them.
    class StemLanes : Control
    {
        public StemJob Job; public long Head; public bool Raw; public event Action<double> Seek; public event Action Levels; int top, drag = -1; bool seeking; int hover = -1, hot = -1;
        readonly Dictionary<Stem, Bitmap> cache = new Dictionary<Stem, Bitmap>(); Bitmap over; readonly Font fn = new Font("Segoe UI Semibold", 10f), fs = new Font("Segoe UI", 8.5f), fb = new Font("Segoe UI Semibold", 8.5f);
        public string Note = "";
        public StemLanes() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true); BackColor = Theme.Bg; AllowDrop = true; }
        int HW { get { return Theme.S(248); } } int OH { get { return Theme.S(58); } }
        List<Stem> L { get { return Job == null ? new List<Stem>() : Job.Stems; } }
        int LH { get { int n = L.Count; if (n == 0) return Theme.S(64); return Math.Max(Theme.S(52), Math.Min(Theme.S(104), (Height - OH - Theme.S(4)) / n)); } }
        int Max { get { return Math.Max(0, OH + L.Count * LH + Theme.S(4) - Height); } }
        Rectangle Wave { get { return new Rectangle(HW, 0, Math.Max(1, Width - HW - Theme.S(10)), Height); } }
        Rectangle Lane(int i) { return new Rectangle(0, OH + i * LH - top, Width, LH); }
        Rectangle Btn(int i, int k) { var r = Lane(i); return new Rectangle(HW - Theme.S(k == 0 ? 78 : 42), r.Y + Theme.S(9), Theme.S(30), Theme.S(22)); }
        Rectangle Bar(int i) { var r = Lane(i); return new Rectangle(Theme.S(22), r.Bottom - Theme.S(19), Theme.S(150), Theme.S(12)); }
        public void Fresh() { foreach (var b in cache.Values) b.Dispose(); cache.Clear(); if (over != null) { over.Dispose(); over = null; } top = 0; Invalidate(); }
        public void Dirty() { foreach (var b in cache.Values) b.Dispose(); cache.Clear(); Invalidate(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Fresh(); }
        protected override void OnMouseWheel(MouseEventArgs e) { top = Math.Max(0, Math.Min(Max, top - Math.Sign(e.Delta) * Theme.S(52))); Invalidate(); }
        int At(int y) { if (y < OH) return -1; int i = (y - OH + top) / LH; return i < L.Count ? i : -1; }
        void SeekTo(int x) { var w = Wave; if (Seek != null) Seek(Math.Max(0, Math.Min(1, (x - w.X) / (double)w.Width))); }
        void SetDb(int i, int x) { var b = Bar(i); double t = Math.Max(0, Math.Min(1, (x - b.X) / (double)b.Width)); double db = t < 0.75 ? -48 * Math.Pow(1 - t / 0.75, 1.6) : (t - 0.75) / 0.25 * 9; if (Math.Abs(db) < 0.5) db = 0; L[i].Db = t < 0.01 ? -90 : db; if (Levels != null) Levels(); Invalidate(); }
        static double Pos(double db) { return db <= -48 ? 0 : db <= 0 ? 0.75 * (1 - Math.Pow(-db / 48, 1 / 1.6)) : 0.75 + 0.25 * db / 9; }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus(); if (Job == null || e.Button != MouseButtons.Left) return; if (e.X >= HW) { seeking = true; SeekTo(e.X); return; } int i = At(e.Y); if (i < 0) return; var s = L[i];
            if (Btn(i, 0).Contains(e.Location)) { if ((ModifierKeys & Keys.Control) != 0) { bool on = !s.Solo; foreach (var x in L) x.Solo = false; s.Solo = on; } else s.Solo = !s.Solo; if (Levels != null) Levels(); Invalidate(); } else if (Btn(i, 1).Contains(e.Location)) { s.Mute = !s.Mute; if (Levels != null) Levels(); Invalidate(); } else if (Rectangle.Inflate(Bar(i), Theme.S(6), Theme.S(5)).Contains(e.Location)) { drag = i; SetDb(i, e.X); }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); if (seeking) { SeekTo(e.X); return; } if (drag >= 0) { SetDb(drag, e.X); return; } int i = At(e.Y), h = -1; if (i >= 0 && e.X < HW) h = Btn(i, 0).Contains(e.Location) ? i * 4 : Btn(i, 1).Contains(e.Location) ? i * 4 + 1 : Rectangle.Inflate(Bar(i), Theme.S(6), Theme.S(5)).Contains(e.Location) ? i * 4 + 2 : -1; if (h != hot || i != hover) { hot = h; hover = i; Cursor = h >= 0 ? Cursors.Hand : e.X >= HW ? Cursors.IBeam : Cursors.Default; Invalidate(); }
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = -1; seeking = false; }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); int i = At(e.Y); if (i >= 0 && e.X < HW && Bar(i).Contains(e.Location)) { L[i].Db = 0; if (Levels != null) Levels(); Invalidate(); } }

        static Bitmap Draw(float[] pk, int w, int h, Color c, Func<double, bool> has)
        {
            var b = new Bitmap(Math.Max(1, w), Math.Max(1, h)); if (pk == null) return b;
            using (var g = Graphics.FromImage(b))
            {
                float mid = h / 2f; g.SmoothingMode = SmoothingMode.AntiAlias; int step = Math.Max(3, Theme.S(3)); float bw = step - 1f; using (var br = new SolidBrush(c)) using (var no = new SolidBrush(Color.FromArgb(40, 150, 155, 165)))
                    for (int x = 0; x < w; x += step) { int k0 = (int)((long)x * pk.Length / w), k1 = Math.Min(pk.Length, Math.Max(k0 + 1, (int)((long)(x + step) * pk.Length / w))); if (has != null && !has((x + 0.5) / w)) { g.FillRectangle(no, x, mid - 1, bw, 2); continue; } float v = 0; for (int k = k0; k < k1; k++) v = Math.Max(v, pk[k]); v = (float)Math.Pow(Math.Min(1, v), 0.7); float q = Math.Max(1f, v * (mid - 3)); g.FillRectangle(br, x, mid - q, bw, q * 2); }
            }
            return b;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); const TextFormatFlags one = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter; g.SmoothingMode = SmoothingMode.AntiAlias; var w = Wave;
            if (Job == null || Job.MixPeak == null) { Icons.Draw(g, "wave", new RectangleF(Width / 2f - Theme.S(26), Height / 2f - Theme.S(64), Theme.S(52), Theme.S(52)), Theme.Muted); TextRenderer.DrawText(g, Note, new Font("Segoe UI", 11f), new Rectangle(0, Height / 2, Width, Theme.S(60)), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak); return; }
            bool solo = L.Any(s => s.Solo); top = Math.Max(0, Math.Min(top, Max));
            g.SetClip(new Rectangle(0, OH, Width, Math.Max(0, Height - OH)));
            for (int i = 0; i < L.Count; i++)
            {
                var s = L[i]; var r = Lane(i); if (r.Bottom < OH || r.Y > Height) continue; bool on = !Raw && !s.Mute && (!solo || s.Solo); var box = new RectangleF(Theme.S(6), r.Y + 2.5f, Width - Theme.S(12), r.Height - 5); using (var p = Theme.Round(box, Theme.S(7))) using (var b = new SolidBrush(i == hover ? Theme.Card : Theme.Panel)) g.FillPath(b, p);
                using (var b = new SolidBrush(on ? s.Color : Color.FromArgb(70, s.Color))) using (var p = Theme.Round(new RectangleF(Theme.S(11), r.Y + Theme.S(11), Theme.S(4), r.Height - Theme.S(22)), Theme.S(2))) g.FillPath(b, p);
                TextRenderer.DrawText(g, s.Name, fn, new Rectangle(Theme.S(22), r.Y + Theme.S(8), HW - Theme.S(106), Theme.S(24)), on ? Theme.Text : Theme.Muted, one);
                for (int k = 0; k < 2; k++) { var q = Btn(i, k); bool act = k == 0 ? s.Solo : s.Mute; var c = k == 0 ? Theme.Cyan : Theme.Error; using (var p = Theme.Round(q, Theme.S(5))) { using (var b = new SolidBrush(act ? c : hot == i * 4 + k ? Theme.CardHover : Theme.Card)) g.FillPath(b, p); using (var pen = new Pen(act ? c : Theme.Border)) g.DrawPath(pen, p); } TextRenderer.DrawText(g, k == 0 ? "S" : "M", fb, q, act ? Theme.Ink : Theme.Muted, one | TextFormatFlags.HorizontalCenter); }
                var a = Bar(i); float y = a.Y + a.Height / 2f, px = a.X + (float)(Pos(s.Db) * a.Width); using (var pen = new Pen(Theme.Border, Theme.S(4)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, a.X, y, a.Right, y); if (on && s.Meter > 0.002f) using (var pen = new Pen(Color.FromArgb(200, s.Color), Theme.S(4)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, a.X, y, a.X + (float)(Pos(Math.Max(-48, 20 * Math.Log10(Math.Max(1e-5, s.Meter)))) * a.Width), y); using (var b = new SolidBrush(hot == i * 4 + 2 || drag == i ? Color.White : Theme.Text)) g.FillEllipse(b, px - Theme.S(5), y - Theme.S(5), Theme.S(10), Theme.S(10));
                TextRenderer.DrawText(g, s.Db <= -90 ? "off" : s.Db.ToString("+0.0;-0.0;0.0") + " dB", fs, new Rectangle(a.Right + Theme.S(8), a.Y - Theme.S(4), HW - a.Right - Theme.S(12), Theme.S(20)), Theme.Muted, one);
                Bitmap bm; if (!cache.TryGetValue(s, out bm)) { var jj = Job; cache[s] = bm = Draw(s.Peak, w.Width, r.Height - Theme.S(14), s.Color, x => jj.HasAt(x)); } if (on) g.DrawImage(bm, w.X, r.Y + Theme.S(7)); else using (var ia = new System.Drawing.Imaging.ImageAttributes()) { ia.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.25f }); g.DrawImage(bm, new Rectangle(w.X, r.Y + Theme.S(7), bm.Width, bm.Height), 0, 0, bm.Width, bm.Height, GraphicsUnit.Pixel, ia); }
            }
            g.ResetClip(); using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, 0, 0, Width, OH - 2); TextRenderer.DrawText(g, "Song", fn, new Rectangle(Theme.S(22), Theme.S(6), Theme.S(120), Theme.S(22)), Theme.Text, one); TextRenderer.DrawText(g, Time(Job.Seconds) + "  ·  click to move", fs, new Rectangle(Theme.S(22), Theme.S(27), HW - Theme.S(30), Theme.S(18)), Theme.Muted, one);
            if (over == null) over = Draw(Job.MixPeak, w.Width, OH - Theme.S(14), Color.FromArgb(150, 156, 160, 167), null); g.DrawImage(over, w.X, Theme.S(4));
            float hx = w.X + (float)(Head / (double)Math.Max(1, Job.Frames)) * w.Width; using (var pen = new Pen(Color.FromArgb(235, 255, 255, 255), Math.Max(1f, Theme.S(2) * 0.75f))) g.DrawLine(pen, hx, 0, hx, Math.Min(Height, OH + L.Count * LH)); using (var b = new SolidBrush(Theme.Cyan)) g.FillPolygon(b, new[] { new PointF(hx - Theme.S(5), 0), new PointF(hx + Theme.S(5), 0), new PointF(hx, Theme.S(7)) });
            if (Max > 0) { float th = Math.Max(30, (Height - OH) * (float)(Height - OH) / (L.Count * LH)), ty = OH + (float)top / Max * (Height - OH - th); using (var p = Theme.Round(new RectangleF(Width - Theme.S(6), ty, Theme.S(4), th), Theme.S(2))) using (var b = new SolidBrush(Color.FromArgb(90, 94, 102))) g.FillPath(b, p); }
        }
        public static string Time(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss"); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
    }

    /// 2027.0 Stem Studio: opens a song, separates it with the chosen model while it plays, solo / mute / level of each stem, export.
    public class StemForm : Form
    {
        readonly StemLanes lanes = new StemLanes { Dock = DockStyle.Fill }; readonly ChoiceList models = new ChoiceList(); readonly FlatBtn bPlay = new FlatBtn("Play") { Primary = true, Icon = "play" }, bOrig = new FlatBtn("Original"), bExport = new FlatBtn("Export stems…") { Icon = "output" }, bOpen = new FlatBtn("Open a song…") { Icon = "folder" }, bStems = new FlatBtn("Choose the instruments…") { Icon = "sliders" }, bReset = new FlatBtn("Reset levels"); readonly ForgeCheck first = new ForgeCheck { Text = "Take the voices out first", Checked = true, AutoSize = false }; readonly ForgeCombo qual = new ForgeCombo(), dev = new ForgeCombo(); readonly MiniSlider vol = new MiniSlider("Volume", 0, 1, 1) { Format = v => (int)Math.Round(v * 100) + " %" };
        readonly Panel head = new Panel(), side = new Panel(), foot = new Panel(); readonly Label state = new Label(), warn = new Label(), pick = new Label(); StemJob job; LiveSound sound; StemPlayer play; long at; string model = "vocals"; List<string> chosen; volatile bool closed, cancel, busy; int run; readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 45 }; double prog = -1; int lastLeft = -1; string file;
        static readonly Color[] Pal = { Color.FromArgb(245, 163, 48), Color.FromArgb(92, 178, 255), Color.FromArgb(120, 210, 120), Color.FromArgb(236, 110, 140), Color.FromArgb(176, 140, 255), Color.FromArgb(80, 210, 200), Color.FromArgb(240, 206, 88), Color.FromArgb(230, 130, 230), Color.FromArgb(150, 200, 90), Color.FromArgb(255, 140, 100) };
        const string StartSet = "lead-vocal,back-vocal,drums,bass,guitar,piano,synth,strings";

        public StemForm(string f)
        {
            Text = AppInfo.Name + " — Stem Studio"; Font = new Font("Segoe UI", 9.5f); BackColor = Theme.Bg; ForeColor = Theme.Text; AppIcon.Apply(this); StartPosition = FormStartPosition.CenterScreen; var wa = Screen.PrimaryScreen.WorkingArea; ClientSize = new Size(Math.Min(Theme.S(1240), wa.Width - 30), Math.Min(Theme.S(780), wa.Height - 60)); MinimumSize = new Size(Theme.S(940), Theme.S(560)); KeyPreview = true; AllowDrop = true;
            chosen = Get("stems_pick", StartSet).Split(',').Where(x => StemModels.HeadOf(x) >= 0).Distinct().ToList(); if (chosen.Count == 0) chosen = StartSet.Split(',').ToList(); model = Get("stems_model", "vocals"); if (!StemModels.All.Any(m => m.Key == model)) model = "vocals";
            head.Dock = DockStyle.Top; head.Height = Theme.S(66); head.BackColor = Theme.Side; head.Paint += HeadPaint; bOpen.Size = new Size(Theme.S(150), Theme.S(36)); head.Controls.Add(bOpen); head.Resize += (s, e) => { bOpen.Location = new Point(head.Width - bOpen.Width - Theme.S(16), Theme.S(15)); head.Invalidate(); };
            side.Dock = DockStyle.Left; side.Width = Theme.S(304); side.BackColor = Theme.Panel; int y = Theme.S(10), W = side.Width; Func<string, int, Label> lab = (t, yy) => { var l = new Label { Text = t, Font = new Font("Segoe UI Semibold", 11f), ForeColor = Theme.Text, Location = new Point(Theme.S(16), yy), Size = new Size(W - Theme.S(32), Theme.S(26)) }; side.Controls.Add(l); return l; };
            lab("1   Model", y); y += Theme.S(30); models.SetBounds(Theme.S(8), y, W - Theme.S(16), Theme.S(3 * 52 + 8)); models.Set(StemModels.All.Select(Card), model); side.Controls.Add(models); y += models.Height + Theme.S(8);
            first.SetBounds(Theme.S(16), y, W - Theme.S(32), Theme.S(26)); side.Controls.Add(first); bStems.SetBounds(Theme.S(16), y, W - Theme.S(32), Theme.S(34)); side.Controls.Add(bStems); y += Theme.S(38); pick.SetBounds(Theme.S(16), y, W - Theme.S(32), Theme.S(74)); pick.ForeColor = Theme.Muted; side.Controls.Add(pick); y += Theme.S(80);
            lab("2   Settings", y); y += Theme.S(30); qual.Items.AddRange(new object[] { "Fast: hear it sooner", "Best: overlaps more, slower" }); qual.SelectedIndex = 1; dev.Items.AddRange(new object[] { "Graphics card (NVIDIA)", "Processor (very slow)" }); dev.SelectedIndex = 0; foreach (var c in new[] { qual, dev }) { c.SetBounds(Theme.S(16), y, W - Theme.S(32), Theme.S(28)); side.Controls.Add(c); y += Theme.S(36); }
            warn.SetBounds(Theme.S(16), y + Theme.S(4), W - Theme.S(32), Theme.S(120)); warn.ForeColor = Theme.Muted; warn.Text = "S = solo, M = mute. Ctrl + S keeps one alone. Drag the point for the level, double-click it for 0 dB. Space plays and stops."; side.Controls.Add(warn);
            foot.Dock = DockStyle.Bottom; foot.Height = Theme.S(72); foot.BackColor = Theme.Side; foot.Paint += FootPaint; int by = Theme.S(16), bh = Theme.S(40); bPlay.SetBounds(Theme.S(16), by, Theme.S(116), bh); bOrig.SetBounds(Theme.S(140), by, Theme.S(92), bh); bReset.SetBounds(Theme.S(240), by, Theme.S(110), bh); bExport.Size = new Size(Theme.S(160), bh); vol.Size = new Size(Theme.S(150), Theme.S(34)); vol.BackColor = Theme.Side; state.ForeColor = Theme.Muted; state.AutoEllipsis = true; state.TextAlign = ContentAlignment.MiddleLeft; foreach (Control c in new Control[] { bPlay, bOrig, bReset, bExport, vol, state }) foot.Controls.Add(c);
            foot.Resize += (s, e) => { bExport.Location = new Point(foot.Width - bExport.Width - Theme.S(16), by); vol.Location = new Point(bExport.Left - vol.Width - Theme.S(16), Theme.S(18)); state.SetBounds(Theme.S(490), by, Math.Max(20, vol.Left - Theme.S(500)), bh); foot.Invalidate(); };
            Controls.Add(lanes); Controls.Add(side); Controls.Add(foot); Controls.Add(head); lanes.BringToFront(); lanes.Note = "Open a song or drop it here.\nMP3, FLAC, WAV, M4A, a video…";
            bOpen.Click += (s, e) => { using (var d = new OpenFileDialog { Title = "Open a song", Filter = Formats.OpenDialogFilter(), FilterIndex = 3 }) if (d.ShowDialog(this) == DialogResult.OK) Load_(d.FileName); };
            bPlay.Click += (s, e) => Toggle(); bOrig.Click += (s, e) => { bOrig.Toggled = !bOrig.Toggled; lanes.Raw = bOrig.Toggled; if (play != null) play.Raw = bOrig.Toggled; lanes.Invalidate(); }; bReset.Click += (s, e) => { if (job != null) foreach (var x in job.Stems) { x.Solo = x.Mute = false; x.Db = 0; } lanes.Invalidate(); }; bExport.Click += (s, e) => Export(); bStems.Click += (s, e) => Pick();
            vol.Changed += (s, e) => LiveSound.Volume = (float)vol.Value; LiveSound.Volume = 1; models.Changed += () => { model = models.Selected; Put("stems_model", model); Show_(); Go(); }; first.CheckedChanged += (s, e) => { if (model == "gender") Go(); }; qual.SelectedIndexChanged += (s, e) => Go(); dev.SelectedIndexChanged += (s, e) => Go();
            lanes.Seek += x => { if (job == null) return; at = (long)(x * job.Frames); lanes.Head = at; if (play != null) play.Seek_(at); else job.Head(at); lanes.Invalidate(); foot.Invalidate(); };
            DragEventHandler over = (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; }; DragEventHandler drop = (s, e) => { var a = e.Data.GetData(DataFormats.FileDrop) as string[]; if (a != null && a.Length > 0) Load_(a[0]); }; foreach (Control c in new Control[] { this, lanes }) { c.AllowDrop = true; c.DragEnter += over; c.DragDrop += drop; }
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Space) { Toggle(); e.Handled = e.SuppressKeyPress = true; } else if ((e.KeyCode == Keys.Left || e.KeyCode == Keys.Right) && job != null) { long n = Math.Max(0, Math.Min(job.Frames, (play != null ? play.Pos : at) + (e.KeyCode == Keys.Left ? -5 : 5) * StemJob.Rate)); at = n; if (play != null) play.Seek_(n); lanes.Head = n; lanes.Invalidate(); e.Handled = true; } };
            tick.Tick += Tick; tick.Start(); Show_(); Shown += (s, e) => { StemJob.CleanOld(); if (!string.IsNullOrEmpty(f) && File.Exists(f)) Load_(f); };
        }
        static ChoiceRow Card(StemModels.M m) { bool h = StemModels.Have(m); return new ChoiceRow(m.Key, m.Name, m.Desc) { Badge = h ? null : MainForm.FmtSize(m.Size), BadgeColor = Theme.Accent1 }; }
        void Show_() { first.Visible = model == "gender"; bStems.Visible = pick.Visible = model == "mega"; string o = StemModels.Overlap(chosen); pick.Text = chosen.Count + " chosen: " + string.Join(", ", chosen.Select(x => StemModels.Mega53[StemModels.HeadOf(x)][1]).ToArray()) + (o == null ? "." : ".\n" + o); pick.ForeColor = o == null ? Theme.Muted : Theme.Accent1; }
        void UI(Action a) { try { if (!closed && IsHandleCreated) BeginInvoke(a); } catch { } }
        bool Ask(string t) { bool r = false; try { Invoke((Action)(() => r = MessageBox.Show(this, t, AppInfo.Name + " — Stem Studio", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)); } catch { } return r; }
        void Say(string t, bool bad = false) { state.Text = t; state.ForeColor = bad ? Theme.Error : Theme.Muted; }

        void Load_(string f)
        {
            Stop(); int me = ++run; file = f; at = 0; var old = job; job = null; lanes.Job = null; lanes.Note = "Reading " + Path.GetFileName(f) + "…"; lanes.Fresh(); head.Invalidate(); cancel = true;
            new Thread(() =>
            {
                lock (gate) { cancel = false; if (old != null) old.Dispose(); if (me != run) return; string e = null; var j = new StemJob(f); bool ok = false; try { ok = j.Decode(() => me != run || closed, out e); } catch (Exception ex) { e = ex.Message; } if (!ok || me != run) { j.Dispose(); if (me == run) UI(() => { lanes.Note = e; lanes.Invalidate(); }); return; } UI(() => { if (me != run) { j.Dispose(); return; } job = j; lanes.Job = j; lanes.Fresh(); j.Changed += () => UI(() => { lanes.Dirty(); foot.Invalidate(); }); Go(); }); }
            }) { IsBackground = true }.Start();
        }
        readonly object gate = new object();

        /// Starts the separation of the open song with the settings of the window (the old one stops).
        void Go()
        {
            if (job == null) return; int me = ++run; var j = job; var m = StemModels.Find(model); bool two = model == "gender" && first.Checked; var ids = chosen.ToList(); double margin = qual.SelectedIndex == 0 ? 0.6 : 2.0; string device = dev.SelectedIndex == 0 ? "auto" : "cpu"; bool resume = play != null && !play.Raw; cancel = true; Say("Preparing…"); prog = -1;
            var need = new List<StemModels.M> { m }; if (two) need.Insert(0, StemModels.Find("vocals")); if (model == "mega") { double gb = j.Frames * 8.0 * (ids.Count + 1) / 1e9; try { if (new DriveInfo(Path.GetPathRoot(j.Dir)).AvailableFreeSpace / 1e9 < gb + 1) { Say("Not enough space on the temporary disk: " + gb.ToString("0.0") + " GB are needed.", true); return; } } catch { } }
            new Thread(() =>
            {
                lock (gate)
                {
                    if (me != run || closed) return; cancel = false; Func<bool> c = () => me != run || closed; string err; var paths = new List<string>();
                    if (!AiRuntimeSetup.Ensure("The Stem Studio", Ask, t => UI(() => Say(t)), c, out err)) { if (me == run) UI(() => Say(err, true)); return; }
                    foreach (var x in need) { string p = StemModels.Ensure(x, (t, v) => UI(() => { if (me != run) return; Say(t + "  " + (int)(v * 100) + " %"); prog = v; foot.Invalidate(); }), c, out err); if (p == null) { if (me == run) UI(() => { prog = -1; Say(err, true); }); return; } paths.Add(p); }
                    if (me != run) return; var st = new List<Stem>(); string steps; Func<string, string> q = s => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
                    if (model == "mega") { foreach (var x in ids) st.Add(new Stem { Name = StemModels.Mega53[StemModels.HeadOf(x)][1], Id = x }); st.Add(new Stem { Name = "Everything else", Id = "rest" }); steps = "[{\"model\":" + q(paths[0]) + ",\"kind\":\"mega\",\"heads\":[" + string.Join(",", ids.Select(x => StemModels.HeadOf(x).ToString()).ToArray()) + "]}]"; }
                    else if (m.Key == "gender") { st.Add(new Stem { Name = "Male voice" }); st.Add(new Stem { Name = "Female voice" }); st.Add(new Stem { Name = two ? "Music" : "Everything else" }); steps = "[" + (two ? "{\"model\":" + q(paths[0]) + ",\"kind\":\"vocals\",\"heads\":[0]}," : "") + "{\"model\":" + q(paths[paths.Count - 1]) + ",\"kind\":\"gender\",\"heads\":[0,1]}]"; }
                    else { st.Add(new Stem { Name = "Vocals" }); st.Add(new Stem { Name = "Instrumental" }); steps = "[{\"model\":" + q(paths[0]) + ",\"kind\":\"vocals\",\"heads\":[0]}]"; }
                    for (int i = 0; i < st.Count; i++) st[i].Color = i == st.Count - 1 && st.Count > 2 ? Color.FromArgb(150, 156, 166) : Pal[i % Pal.Length]; foreach (var s in st) { var o = j.Stems.FirstOrDefault(x => x.Name == s.Name); if (o != null) { s.Solo = o.Solo; s.Mute = o.Mute; s.Db = o.Db; } }
                    try { j.Start(steps, st, margin, device); j.Head(play != null ? play.Pos : at); UI(() => { if (me != run) return; prog = 0; lastLeft = -1; models.Set(StemModels.All.Select(Card), model); Say("Loading the model…"); lanes.Fresh(); head.Invalidate(); }); } catch (Exception ex) { UI(() => Say("The separation could not start: " + ex.Message, true)); }
                }
            }) { IsBackground = true }.Start();
        }

        void Toggle() { if (play != null) Stop(); else if (job != null) { if (at >= job.Frames - StemJob.Rate / 10) at = 0; play = new StemPlayer(job, at) { Raw = bOrig.Toggled }; job.Head(at); sound = new LiveSound { Rate = StemJob.Rate }; sound.Play(play); bPlay.Text = "Pause"; bPlay.Icon = "pause"; bPlay.Invalidate(); } }
        void Stop() { if (play == null) return; at = Math.Max(0, play.Pos - StemJob.Rate / 6); play.Stop = true; var s = sound; play = null; sound = null; if (s != null) s.Dispose(); bPlay.Text = "Play"; bPlay.Icon = "play"; bPlay.Invalidate(); if (job != null) foreach (var x in job.Stems) x.Meter = 0; lanes.Invalidate(); }
        void Tick(object o, EventArgs e)
        {
            if (job == null) return; if (play != null) { if (play.Ended && play.Pos >= job.Frames - 10) { Stop(); at = 0; lanes.Head = 0; } else { at = play.Pos; lanes.Head = Math.Max(0, at - (long)(0.27 * StemJob.Rate)); } lanes.Invalidate(); foot.Invalidate(); }
            if (job.Error != null) { if (state.Text != job.Error) Say(job.Error, true); prog = -1; } else if (job.Ready || job.Done) { prog = job.Done ? -1 : job.Progress; string t = job.Done ? "Separated. " + job.Device : (play != null && play.Waiting ? "Separating this part first…  " : "Separating…  ") + (int)(job.Progress * 100) + " %" + (job.Speed > 0 ? "  ·  " + job.Speed.ToString("0.0") + "× the speed of the song" : ""); if (!busy && state.Text != t) Say(t); }
        }

        void Pick()
        {
            using (var d = new Form { Text = "Choose the instruments", BackColor = Theme.Bg, ForeColor = Theme.Text, Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(Theme.S(860), Theme.S(570)) })
            {
                AppIcon.Apply(d); d.HandleCreated += (s, e) => DarkTitle.Apply(d.Handle); var set = new HashSet<string>(chosen); var info = new Label { Location = new Point(Theme.S(20), Theme.S(506)), Size = new Size(Theme.S(440), Theme.S(50)), ForeColor = Theme.Muted }; d.Controls.Add(info); Action tell = () => { string o = StemModels.Overlap(set); info.Text = set.Count == 0 ? "Choose at least one." : o ?? set.Count + " stems, plus everything else. Fewer stems need less memory and disk space."; info.ForeColor = o == null ? Theme.Muted : Theme.Accent1; };
                string[] fam = { "Voices", "Drums", "Bass", "Guitars", "Keys", "Synth", "Strings", "Wind", "Percussion" }; int y = Theme.S(14); var btn = new List<FlatBtn>();
                foreach (var f in fam) { d.Controls.Add(new Label { Text = f, Font = new Font("Segoe UI Semibold", 10f), ForeColor = Theme.Cyan, Location = new Point(Theme.S(20), y + Theme.S(5)), Size = new Size(Theme.S(100), Theme.S(24)) }); int x = Theme.S(124); foreach (var m in StemModels.Mega53.Where(q => q[2] == f)) { int w = TextRenderer.MeasureText(m[1], d.Font).Width + Theme.S(26); if (x + w > d.ClientSize.Width - Theme.S(16)) { x = Theme.S(124); y += Theme.S(36); } string id = m[0]; var b = new FlatBtn(m[1]) { Toggled = set.Contains(id), Tag = id, Location = new Point(x, y), Size = new Size(w, Theme.S(30)) }; b.Click += (s, e) => { if (!set.Remove(id)) set.Add(id); b.Toggled = set.Contains(id); tell(); }; d.Controls.Add(b); btn.Add(b); x += w + Theme.S(6); } y += Theme.S(44); }
                Action<string> use = l => { set.Clear(); foreach (var q in l.Split(',')) set.Add(q); foreach (var b in btn) b.Toggled = set.Contains((string)b.Tag); tell(); }; var std = new FlatBtn("Usual set") { Location = new Point(Theme.S(470), Theme.S(516)), Size = new Size(Theme.S(100), Theme.S(36)) }; std.Click += (s, e) => use(StartSet); var dr = new FlatBtn("Drum kit") { Location = new Point(Theme.S(576), Theme.S(516)), Size = new Size(Theme.S(90), Theme.S(36)) }; dr.Click += (s, e) => use("kick,snare,hh,toms"); var ok = new FlatBtn("Separate") { Primary = true, Location = new Point(Theme.S(740), Theme.S(516)), Size = new Size(Theme.S(104), Theme.S(36)) }; ok.Click += (s, e) => { if (set.Count > 0) d.DialogResult = DialogResult.OK; }; d.Controls.Add(std); d.Controls.Add(dr); d.Controls.Add(ok); tell();
                if (d.ShowDialog(this) != DialogResult.OK) return; chosen = StemModels.Mega53.Select(q => q[0]).Where(set.Contains).ToList(); Put("stems_pick", string.Join(",", chosen.ToArray())); Show_(); Go();
            }
        }

        void Export()
        {
            if (busy || job == null || job.Stems.Count == 0) return; if (!job.Done) { MessageBox.Show(this, "The whole song must be separated first (" + (int)(job.Progress * 100) + " %).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; } var j = job;
            using (var d = new Form { Text = "Export the stems", BackColor = Theme.Bg, ForeColor = Theme.Text, Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent })
            {
                AppIcon.Apply(d); d.HandleCreated += (s, e) => DarkTitle.Apply(d.Handle); int y = Theme.S(16), W = Theme.S(460); Func<string, Label> lab = t => { var l = new Label { Text = t, ForeColor = Theme.Muted, Location = new Point(Theme.S(20), y + Theme.S(4)), Size = new Size(Theme.S(110), Theme.S(22)) }; d.Controls.Add(l); return l; }; Func<string, bool, ForgeCheck> chk = (t, on) => { var c = new ForgeCheck { Text = t, Checked = on, AutoSize = false, ForeColor = Theme.Text, Location = new Point(Theme.S(132), y), Size = new Size(W - Theme.S(150), Theme.S(26)) }; d.Controls.Add(c); y += Theme.S(28); return c; };
                lab("Stems"); bool solo = j.Stems.Any(s => s.Solo); var list = new Panel { AutoScroll = true, Location = new Point(Theme.S(132), y), Size = new Size(W - Theme.S(150), Math.Min(Theme.S(280), j.Stems.Count * Theme.S(28) + 4)) }; d.Controls.Add(list); var cs = j.Stems.Select((s, i) => { var c = new ForgeCheck { Text = s.Name, Checked = !s.Mute && (!solo || s.Solo), AutoSize = false, ForeColor = Theme.Text, Location = new Point(0, i * Theme.S(28)), Size = new Size(list.Width - Theme.S(24), Theme.S(26)) }; list.Controls.Add(c); return c; }).ToList(); y += list.Height + Theme.S(12);
                lab("Also"); var mix = chk("My mix (what I hear now, one file)", false); var lev = chk("Use my levels for the stems", false); y += Theme.S(8); lab("Format"); var fmt = new ForgeCombo(); fmt.Items.AddRange(StemJob.Formats); int fi; fmt.SelectedIndex = int.TryParse(Get("stems_format", "0"), out fi) && fi >= 0 && fi < 5 ? fi : 0; fmt.SetBounds(Theme.S(132), y, W - Theme.S(150), Theme.S(28)); d.Controls.Add(fmt); y += Theme.S(40);
                lab("Folder"); string where = Path.GetDirectoryName(Path.GetFullPath(j.Source)); var fo = new FlatBtn(Path.GetFileName(where.TrimEnd('\\', '/')).Length > 0 ? Path.GetFileName(where) : where) { Icon = "folder", Location = new Point(Theme.S(132), y), Size = new Size(W - Theme.S(150), Theme.S(32)) }; fo.Click += (s, e) => { using (var b = new FolderBrowserDialog { SelectedPath = where }) if (b.ShowDialog(d) == DialogResult.OK) { where = b.SelectedPath; fo.Text = Path.GetFileName(where).Length > 0 ? Path.GetFileName(where) : where; fo.Invalidate(); } }; d.Controls.Add(fo); y += Theme.S(48);
                var ok = new FlatBtn("Export") { Primary = true, Icon = "output", Location = new Point(W - Theme.S(136), y), Size = new Size(Theme.S(118), Theme.S(38)) }; ok.Click += (s, e) => { if (cs.Any(c => c.Checked) || mix.Checked) d.DialogResult = DialogResult.OK; }; d.Controls.Add(ok); d.ClientSize = new Size(W, y + Theme.S(54)); if (d.ShowDialog(this) != DialogResult.OK) return;
                Put("stems_format", fmt.SelectedIndex.ToString()); var which = j.Stems.Where((s, i) => cs[i].Checked).ToList(); int f = fmt.SelectedIndex; bool lv = lev.Checked, mx = mix.Checked; int me = run; busy = true; bExport.Enabled = false;
                new Thread(() => { string err = null, dir = null; try { dir = j.Export(where, which, lv, mx, f, 0, (t, p) => UI(() => { Say("Exporting " + t + "…"); prog = p; foot.Invalidate(); }), () => closed || me != run, out err); } catch (Exception ex) { err = ex.Message; } UI(() => { busy = false; bExport.Enabled = true; prog = -1; foot.Invalidate(); if (dir == null) { Say("The export failed: " + err, true); return; } Say("Exported in " + dir); try { System.Diagnostics.Process.Start(AppPaths.IsWindows ? Installers.WindowsDir("explorer.exe") : "xdg-open", "\"" + dir + "\""); } catch { } }); }) { IsBackground = true }.Start();
            }
        }

        const TextFormatFlags One = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        void HeadPaint(object s, PaintEventArgs e) { var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; Icons.Draw(g, "wave", new RectangleF(Theme.S(18), Theme.S(18), Theme.S(30), Theme.S(30)), Theme.Cyan); using (var f = new Font("Segoe UI Semibold", 14f)) TextRenderer.DrawText(g, "Stem Studio", f, new Rectangle(Theme.S(60), Theme.S(9), Theme.S(300), Theme.S(28)), Theme.Text, One); TextRenderer.DrawText(g, file == null ? "Separate voices and instruments, listen, export" : Path.GetFileName(file), Font, new Rectangle(Theme.S(61), Theme.S(36), Math.Max(10, bOpen.Left - Theme.S(80)), Theme.S(20)), Theme.Muted, One); using (var p = new Pen(Theme.Border)) g.DrawLine(p, 0, head.Height - 1, head.Width, head.Height - 1); }
        void FootPaint(object s, PaintEventArgs e)
        {
            var g = e.Graphics; using (var p = new Pen(Theme.Border)) g.DrawLine(p, 0, 0, foot.Width, 0); if (prog >= 0) using (var b = new SolidBrush(Theme.Cyan)) g.FillRectangle(b, 0, 0, (float)(foot.Width * prog), Theme.S(3)); if (job != null) using (var f = new Font("Segoe UI Semibold", 11.5f)) TextRenderer.DrawText(g, StemLanes.Time(lanes.Head / (double)StemJob.Rate) + " / " + StemLanes.Time(job.Seconds), f, new Rectangle(Theme.S(366), Theme.S(16), Theme.S(120), Theme.S(40)), Theme.Text, One);
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        protected override void OnFormClosed(FormClosedEventArgs e) { closed = true; run++; tick.Stop(); Stop(); var j = job; job = null; lanes.Job = null; if (j != null) { var t = new Thread(j.Dispose); t.Start(); t.Join(2500); } base.OnFormClosed(e); }

        // ---- the choices of the window, in Settings\stems.ini
        static string Ini { get { return Path.Combine(AppPaths.DataDir, "stems.ini"); } }
        static string Get(string k, string def) { try { return File.ReadAllLines(Ini).Where(l => l.StartsWith(k + "=")).Select(l => l.Substring(k.Length + 1)).FirstOrDefault() ?? def; } catch { return def; } }
        static void Put(string k, string v) { try { var l = File.Exists(Ini) ? File.ReadAllLines(Ini).Where(x => !x.StartsWith(k + "=")).ToList() : new List<string>(); l.Add(k + "=" + v); Directory.CreateDirectory(AppPaths.DataDir); File.WriteAllLines(Ini, l.ToArray()); } catch { } }

        /// From the Explorer menu: "--stems <file>".
        public static void Run(string f) { AiRun.Init(); Application.Run(new StemForm(f)); }
    }
}
