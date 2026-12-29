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
    /// 5.0 - Explorer menu: a short menu with icons, then one window with everything in sight (format, size, enhancement)
    /// instead of a chain of small windows.
    public class ChoiceRow
    {
        public string Key, Name, Desc, Right, Badge; public Color BadgeColor = Theme.Muted; public bool Head;
        public static ChoiceRow Title(string t) { return new ChoiceRow { Name = t, Head = true }; }
        public ChoiceRow() { }
        public ChoiceRow(string key, string name, string desc) { Key = key; Name = name; Desc = desc; }
    }

    /// List of choices: a name, a few words under it, a badge. One is always selected.
    public class ChoiceList : Control
    {
        readonly List<ChoiceRow> rows = new List<ChoiceRow>(); int hover = -1, top, drag = -1; public string Note; string sel;
        readonly Font fName = new Font("Segoe UI Semibold", 10f), fDesc = new Font("Segoe UI", 9f), fHead = new Font("Segoe UI Semibold", 9f), fBadge = new Font("Segoe UI", 8f);
        public event Action Changed, Accepted;
        public ChoiceList() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true); BackColor = Theme.Panel; TabStop = true; }
        public IList<ChoiceRow> Rows { get { return rows; } }
        public string Selected { get { return sel; } }
        public ChoiceRow Row { get { return rows.FirstOrDefault(r => !r.Head && r.Key == sel); } }
        public void Set(IEnumerable<ChoiceRow> r, string select) { rows.Clear(); rows.AddRange(r); hover = -1; top = 0; Choose(select ?? "", false); if (Row == null) { var f = rows.FirstOrDefault(x => !x.Head); sel = f != null ? f.Key : null; } Show_(); Invalidate(); }
        public void Choose(string key, bool tell) { if (sel == key) return; sel = key; Show_(); Invalidate(); if (tell && Changed != null) Changed(); }
        int H(ChoiceRow r) { return Theme.S(r.Head ? 32 : string.IsNullOrEmpty(r.Desc) ? 38 : 52); }
        int Total { get { return rows.Sum(r => H(r)) + Theme.S(6); } }
        int Max { get { return Math.Max(0, Total - Height); } }
        void Show_() { int y = 0; foreach (var r in rows) { int h = H(r); if (!r.Head && r.Key == sel) { if (y < top + Theme.S(32)) top = Math.Max(0, y - Theme.S(32)); if (y + h > top + Height) top = y + h - Height + Theme.S(6); break; } y += h; } top = Math.Max(0, Math.Min(top, Max)); }
        int At(int py) { int y = -top; for (int i = 0; i < rows.Count; i++) { int h = H(rows[i]); if (py >= y && py < y + h) return rows[i].Head ? -1 : i; y += h; } return -1; }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (rows.Count > 0) Show_(); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); if (drag >= 0 && Height > 0) { top = Math.Max(0, Math.Min(Max, (int)((e.Y - drag) * (double)Total / Height))); Invalidate(); return; }
            int h = Max > 0 && e.X > Width - Theme.S(12) ? -1 : At(e.Y); if (h != hover) { hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus(); if (Max > 0 && e.X > Width - Theme.S(12)) { int th = Math.Max(Theme.S(30), Height * Height / Total), ty = (int)((double)top / Total * Height); drag = e.Y >= ty && e.Y <= ty + th ? e.Y - ty : th / 2; OnMouseMove(e); return; }
            int i = At(e.Y); if (i >= 0) Choose(rows[i].Key, true);
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = -1; }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); if (At(e.Y) >= 0 && Accepted != null) Accepted(); }
        protected override void OnMouseWheel(MouseEventArgs e) { top = Math.Max(0, Math.Min(Max, top - Math.Sign(e.Delta) * Theme.S(78))); Invalidate(); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e); var l = rows.Where(r => !r.Head).ToList(); if (l.Count == 0) return; int i = l.FindIndex(r => r.Key == sel), n = i;
            if (e.KeyCode == Keys.Down) n = i + 1; else if (e.KeyCode == Keys.Up) n = i - 1; else if (e.KeyCode == Keys.Home) n = 0; else if (e.KeyCode == Keys.End) n = l.Count - 1; else return; n = Math.Max(0, Math.Min(l.Count - 1, n)); e.Handled = true; Choose(l[n].Key, true);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias; const TextFormatFlags one = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
            if (rows.Count == 0) { TextRenderer.DrawText(g, Note ?? "", fDesc, Rectangle.Inflate(ClientRectangle, -Theme.S(20), -Theme.S(20)), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix); return; }
            int y = -top, bar = Max > 0 ? Theme.S(12) : 0, x = Theme.S(8), w = Width - 2 * x - bar + (bar > 0 ? Theme.S(4) : 0);
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i]; int h = H(r); if (y + h < 0 || y > Height) { y += h; continue; }
                if (r.Head) { TextRenderer.DrawText(g, r.Name, fHead, new Rectangle(x + Theme.S(8), y + Theme.S(6), w - Theme.S(16), h - Theme.S(6)), Theme.Cyan, one); y += h; continue; }
                bool on = r.Key == sel; var box = new RectangleF(x + 0.5f, y + 2.5f, w - 1, h - 5);
                if (on || i == hover) using (var p = Theme.Round(box, Theme.S(6))) { using (var b = new SolidBrush(on ? Theme.AccentMuted : Theme.CardHover)) g.FillPath(b, p); if (on) using (var pen = new Pen(Theme.Cyan, Focused ? 1.6f : 1f)) g.DrawPath(pen, p); }
                int tx = x + Theme.S(12), rx = x + w - Theme.S(10); if (on) { Icons.Draw(g, "check", new RectangleF(rx - Theme.S(18), y + (h - Theme.S(18)) / 2f, Theme.S(18), Theme.S(18)), Theme.Cyan); } rx -= Theme.S(26);
                if (!string.IsNullOrEmpty(r.Badge)) { int bw = TextRenderer.MeasureText(g, r.Badge, fBadge, new Size(4000, 200), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + Theme.S(14); var br = new RectangleF(rx - bw, y + (h - Theme.S(20)) / 2f, bw, Theme.S(20)); using (var p = Theme.Round(br, Theme.S(10))) using (var pen = new Pen(Color.FromArgb(150, r.BadgeColor))) g.DrawPath(pen, p); TextRenderer.DrawText(g, r.Badge, fBadge, Rectangle.Round(br), r.BadgeColor, one | TextFormatFlags.HorizontalCenter); rx -= bw + Theme.S(8); }
                if (!string.IsNullOrEmpty(r.Right)) { int rw = TextRenderer.MeasureText(g, r.Right, fDesc, new Size(4000, 200), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + 4; TextRenderer.DrawText(g, r.Right, fDesc, new Rectangle(rx - rw, y, rw, h), Theme.Muted, one | TextFormatFlags.Right); rx -= rw + Theme.S(6); }
                if (string.IsNullOrEmpty(r.Desc)) TextRenderer.DrawText(g, r.Name, fName, new Rectangle(tx, y, rx - tx, h), Theme.Text, one);
                else { TextRenderer.DrawText(g, r.Name, fName, new Rectangle(tx, y + Theme.S(6), rx - tx, Theme.S(21)), Theme.Text, one); TextRenderer.DrawText(g, r.Desc, fDesc, new Rectangle(tx, y + Theme.S(26), rx - tx, Theme.S(19)), Theme.Muted, one); }
                y += h;
            }
            if (Max > 0) { float th = Math.Max(Theme.S(30), Height * (float)Height / Total), ty = (float)top / Max * (Height - th); using (var p = Theme.Round(new RectangleF(Width - Theme.S(9), ty + 2, Theme.S(5), th - 4), Theme.S(2))) using (var b = new SolidBrush(drag >= 0 ? Theme.Muted : Color.FromArgb(78, 81, 88))) g.FillPath(b, p); }
        }
    }

    /// Everything the Explorer window offers, in plain words.
    public static class ExplorerMenu
    {
        public class Fam { public string Tab, Name, Desc, Badge; public string[] Keys, Vers; public Fam(string tab, string name, string desc, string badge, params string[] keys) { Tab = tab; Name = name; Desc = desc; Badge = badge; Keys = keys; } }
        public static readonly string[] Tabs = { "Simple", "AI", "Restore", "Fast", "OpenModelDB" };
        public static readonly Fam[] Models =
        {
            new Fam("Simple", "Forge HQ", "Sharp and quick, on any computer", null, "fhq"),
            new Fam("Simple", "Forge 4KHQ", "Fine sharpness for a large 4K screen", null, "f4k"),
            new Fam("Simple", "Forge XQ Super", "Best quality without AI, slower", null, "fxq"),
            new Fam("AI", "WinkyUpscaler 2", "Sharp and natural, on any recent card", "Included", "winky", "winkyfast") { Vers = new[] { "Detailed: best quality", "Fast: several times faster, for videos" } },     // 5.1
            new Fam("AI", "Steppe 2.1", "Redraws natural detail: fur, skin, fabric", "Included", "steppe"),     // 5.1
            new Fam("AI", "MIRNet-v2", "Smooth and faithful, non-commercial use", "Included", "mirnet", "mirnetdn") { Vers = new[] { "Enlarge and clean", "Denoise: removes camera noise" } },     // 5.1
            new Fam("AI", "LTX 2.5 CQ Enhancer", "Repairs old, damaged pictures, slow", "NVIDIA", "cq"),     // 5.1
            new Fam("AI", "SeedVR2 1.4B", "Rebuilds detail, the lightest version", "NVIDIA", "seedvr2"),
            new Fam("AI", "SeedVR2 3B", "Rebuilds detail, good balance", "NVIDIA", "sv2m0", "sv2m1", "sv2m2", "sv2m3") { Vers = new[] { "Q4: about 8 GB of video memory", "Q8: about 12 GB", "FP8: about 16 GB", "FP16: about 18 GB" } },
            new Fam("AI", "SeedVR2 7B", "Rebuilds detail, best quality", "NVIDIA", "sv2m4", "sv2m5", "sv2m6") { Vers = new[] { "Q4: about 12 GB of video memory", "FP8: about 24 GB", "FP16: 24 GB or more" } },
            new Fam("AI", "SeedVR2 7B Sharp", "Same, with a crisper picture", "NVIDIA", "sv2m7", "sv2m8", "sv2m9") { Vers = new[] { "Q4: about 12 GB of video memory", "FP8: about 24 GB", "FP16: 24 GB or more" } },
            new Fam("AI", "Kandinsky ImageSR 2.0", "Rebuilds hair, skin and text, slow", "NVIDIA", "kdsr4", "kdsr2", "kdsr1") { Vers = new[] { "×4: strongest", "×2: closer to the source", "×1: repairs without enlarging" } },
            new Fam("AI", "FlashVSR 1.1", "Repairs compressed videos", "NVIDIA", "flashvsr"),
            new Fam("AI", "ReCaVSR", "Steady video enlargement, slow", "NVIDIA", "recavsr"),
            new Fam("AI", "VOSR 2.0", "Natural enlargement ×2, slow", "NVIDIA", "vosr"),
            new Fam("AI", "HEART", "Faithful enlargement ×4", null, "heart"),
            new Fam("AI", "RTX Video Super Resolution", "Fast, for GeForce RTX cards", "NVIDIA", "rtxvsr"),
            new Fam("AI", "RTX TrueHDR", "Turns a standard video into HDR", "NVIDIA", "rtxhdr"),
            new Fam("AI", "DLSS", "NVIDIA super resolution", "NVIDIA", "dlss"),
            new Fam("Restore", "VHS SECAM 4K", "Cleans SECAM tapes, then enlarges", null, "secam"),
            new Fam("Restore", "DVD to 1080p", "Deinterlaces and enlarges DVDs", null, "dvd1080"),
            new Fam("Restore", "Motion deblur", "Removes motion blur", null, "unideblur"),
            new Fam("Restore", "Normal map (MoGe-2)", "3D surfaces as colours, non-commercial", null, "mogenormal"),
            new Fam("Fast", "FSR 1", "AMD, sharp edges", null, "fsr"),
            new Fam("Fast", "FSR 2", "AMD, uses the neighbouring frames", null, "fsr2"),
            new Fam("Fast", "FSR 3", "Same, with twice as many frames", null, "fsr3"),
            new Fam("Fast", "NIS", "NVIDIA Image Scaling, any card", null, "nis"),
            new Fam("Fast", "SGSR", "Snapdragon, very light", null, "sgsr"),
            new Fam("Fast", "Anime4K", "For cartoons and anime", null, "anime4k"),
            new Fam("Fast", "EWA Lanczos", "Soft and natural", null, "ewa"),
            new Fam("Fast", "Classic", "Plain resizing", null, "lanczos", "spline", "bicubic", "nearest") { Vers = new[] { "Lanczos: sharp", "Spline: balanced", "Bicubic: soft", "Nearest: hard pixels" } },
        };
        /// 2027.0: a model of OpenModelDB is a family of its own.
        public static Fam FamOf(string key) { var om = OpenModelDb.Get(key); if (om != null) return new Fam("OpenModelDB", om.Name, OpenModelDb.Use(om), null, key); return Models.FirstOrDefault(m => m.Keys.Contains(key)); }

        static ChoiceRow R(string k, string n, string d) { return new ChoiceRow(k, n, d); }
        /// Formats offered for the kind of files that was clicked. Keys: "s:codec", "i:format", a preset id, or "demucs:71".
        public static List<ChoiceRow> Formats_(MediaKind kind)
        {
            var sound = new[] { ChoiceRow.Title(kind == MediaKind.Video ? "Sound only" : "Everyday"), R("mp3", "MP3", "320 kb/s, plays everywhere"), R("m4a", "M4A (AAC)", "Phones, iTunes"), R("flac", "FLAC", "Lossless"), R("wav", "WAV", "Uncompressed, for editing"), R("opus", "Opus", "Very light"), R("alac", "Apple Lossless", "Lossless, for Apple devices") };
            var remix = new[] { ChoiceRow.Title("Voices and instruments (AI)"), R("demucs:stems", "Stem Studio…", "Listen to each stem, solo, mute, export"), ChoiceRow.Title("Surround remix (AI)"), R("demucs:71", "7.1 surround", "Separates voice and instruments, FLAC"), R("demucs:716", "7.1.6 Dolby Atmos", "Voice in front, synth and strings behind") };
            if (kind == MediaKind.Audio) return sound.Concat(remix).ToList();
            if (kind == MediaKind.Image) return new List<ChoiceRow> { ChoiceRow.Title("Everyday"), R("i:jpeg", "JPEG", "Photos, opens everywhere"), R("i:png8", "PNG", "Lossless, keeps transparency"), R("i:webp", "WebP", "Lossless and light, for the web"), ChoiceRow.Title("Modern"), R("i:avif", "AVIF", "Very light, recent browsers"), R("i:heic", "HEIC", "iPhone photos"), ChoiceRow.Title("Professional"), R("i:png16", "PNG 16-bit", "For retouching") };
            return new List<ChoiceRow> {
                ChoiceRow.Title("Everyday"), R("s:easy", "MP4", "Plays everywhere, reasonable size"), R("s:small", "MP4 light", "H.265, about half the size"), R("webm", "WebM", "For the web"), R("gif", "Animated GIF", "Short clips, no sound"),
                ChoiceRow.Title("Best quality, large files"), R("s:h264-8", "H.264", "8-bit, no loss"), R("s:h264-10", "H.264 10-bit", "Smoother gradients"), R("s:h265-8", "H.265", "8-bit, no loss"), R("s:h265-10", "H.265 10-bit", "Recommended for 4K and HDR"), R("s:av1", "AV1", "10-bit, light but slow"), R("s:h266", "H.266 (VVC)", "Very recent, few players"),
                ChoiceRow.Title("Editing"), R("s:prores-hq", "ProRes 422 HQ", "Final Cut, Premiere, Resolve"), R("s:prores-xq", "ProRes 4444 XQ", "Maximum quality"), R("s:dnxhr", "DNxHR HQX", "Avid, 10-bit"), R("s:dnxhr444", "DNxHR 444", "Avid, full colour"), R("s:dnxhd", "DNxHD", "Avid, 720p and 1080p"),
                ChoiceRow.Title("Archive, lossless"), R("s:ffv1", "FFV1", "The archive standard, MKV"), R("s:hevc422", "H.265 4:2:2", "10-bit"), R("s:hevc444", "H.265 4:4:4", "10-bit, full colour"), R("s:magicyuv", "MagicYUV", "Fast, AVI"), R("s:huffyuv", "HuffYUV", "Classic, AVI"),
                ChoiceRow.Title("Pictures and special"), R("s:seqpng", "PNG pictures", "One lossless file per frame"), R("s:seqjpg", "JPG pictures", "One light file per frame"), R("s:h263", "H.263", "Old phones") }.Concat(sound).Concat(remix).ToList();
        }

        // ---- the last choice of each kind of file, kept in Settings\explorer.ini
        static string Ini { get { return Path.Combine(AppPaths.DataDir, "explorer.ini"); } }
        public static string Last(string kind) { try { return File.ReadAllLines(Ini, Encoding.UTF8).Where(l => l.StartsWith(kind + "=")).Select(l => l.Substring(kind.Length + 1)).FirstOrDefault(); } catch { return null; } }
        public static void SaveLast(string kind, string id)
        {
            try { var l = File.Exists(Ini) ? File.ReadAllLines(Ini, Encoding.UTF8).Where(x => !x.StartsWith(kind + "=")).ToList() : new List<string>(); l.Add(kind + "=" + id); Directory.CreateDirectory(AppPaths.DataDir); File.WriteAllLines(Ini, l.ToArray(), Encoding.UTF8); } catch { }
            QuickConvert.UpdateLast(kind);
        }
        public static string KindName(MediaKind k) { return k == MediaKind.Image ? "image" : k == MediaKind.Audio ? "audio" : "video"; }

        /// "H.265 10-bit, 4K, SeedVR2 3B"
        public static string Describe(string id)
        {
            if (string.IsNullOrEmpty(id)) return ""; var p = id.Split(':'); string fk = p[0] == "s" || p[0] == "i" || p[0] == "demucs" ? p[0] + ":" + (p.Length > 1 ? p[1] : "") : id;
            var r = new[] { MediaKind.Video, MediaKind.Image, MediaKind.Audio }.SelectMany(k => Formats_(k)).FirstOrDefault(x => x.Key == fk); if (r == null) return ""; string s = r.Name;
            if (p.Length > 2 && p[0] != "demucs") { s += ", " + SizeName(p[2]).ToLowerInvariant().Replace("k", "K"); if (p.Length > 3) { var f = FamOf(p[3]); if (f != null) s += ", " + f.Name; } } return s;
        }
        public static string SizeName(string key) { if (key == "src") return "Original size"; var c = QuickConvert.CustomSize(key); if (c != null) return c.W + " × " + c.H; var z = QuickConvert.StudioSizes.Concat(QuickConvert.H263Sizes).FirstOrDefault(x => x.Key == key); return z == null ? key : z.Label.Split(new[] { " — " }, StringSplitOptions.None)[0].Replace(" UHD", ""); }

        /// Icon of a menu entry, drawn in the accent colour and kept in Settings\menu (Explorer reads .ico files).
        public static string IconFile(string name)
        {
            try
            {
                string dir = Path.Combine(AppPaths.DataDir, "menu"), f = Path.Combine(dir, name + ".ico"); Directory.CreateDirectory(dir); int[] sz = { 16, 20, 24, 32, 48 }; var im = new List<byte[]>();
                foreach (int n in sz)
                    using (var bmp = new Bitmap(n, n, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    {
                        using (var g = Graphics.FromImage(bmp)) { g.SmoothingMode = SmoothingMode.AntiAlias; Icons.Draw(g, name, new RectangleF(0, 0, n, n), Color.FromArgb(232, 140, 24)); }      // a little darker than the accent: readable on a light menu too
                        var ms = new MemoryStream(); var w = new BinaryWriter(ms); int mask = (n + 31) / 32 * 4 * n; w.Write(40); w.Write(n); w.Write(n * 2); w.Write((short)1); w.Write((short)32); w.Write(0); w.Write(n * n * 4 + mask); w.Write(0L); w.Write(0L);
                        for (int y = n - 1; y >= 0; y--) for (int x = 0; x < n; x++) w.Write(bmp.GetPixel(x, y).ToArgb()); w.Write(new byte[mask]); w.Flush(); im.Add(ms.ToArray());
                    }
                using (var o = new BinaryWriter(File.Create(f))) { o.Write((short)0); o.Write((short)1); o.Write((short)sz.Length); int off = 6 + 16 * sz.Length; for (int i = 0; i < sz.Length; i++) { o.Write((byte)sz[i]); o.Write((byte)sz[i]); o.Write((short)0); o.Write((short)1); o.Write((short)32); o.Write(im[i].Length); o.Write(off); off += im[i].Length; } foreach (var b in im) o.Write(b); }
                return f;
            }
            catch { return null; }
        }
    }

    /// The window of "Convert..." in the Explorer menu: format, size, enhancement, then CONVERT.
    public class ConvertForm : Form
    {
        public string Choice; readonly MediaKind kind; readonly List<string> files; readonly ChoiceList lf = new ChoiceList(), ls = new ChoiceList(), lm = new ChoiceList(); readonly ForgeTabs tabs = new ForgeTabs(ExplorerMenu.Tabs); readonly ForgeCombo ver = new ForgeCombo(); readonly Panel verBox = new Panel(), custom = new Panel(); readonly ForgeNum nw = new ForgeNum(), nh = new ForgeNum();
        readonly Panel findBox = new Panel(); readonly TextBox find = new TextBox(); readonly ForgeCombo subj = new ForgeCombo(), fac = new ForgeCombo(); static readonly int[] Facs = { 0, 1, 2, 3, 4, 8, 16 }; readonly System.Windows.Forms.Timer wait = new System.Windows.Forms.Timer { Interval = 220 }; bool omdbUsed;
        readonly Panel head = new Panel(), foot = new Panel(); readonly FlatBtn go = new FlatBtn("CONVERT") { Primary = true, Icon = "play" }; string size = "src", model = "fhq", info = "", sum1 = "", sum2 = ""; int shownFiles = -1; Bitmap pic; Job probe; volatile bool closed; bool busy; readonly Dictionary<string, bool> missing = new Dictionary<string, bool>(); readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 300 };
        const TextFormatFlags One = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;

        public ConvertForm(MediaKind kind, string start, string focus, List<string> files)
        {
            this.kind = kind; this.files = files; Text = "FFmpeg Forge: convert"; Font = new Font("Segoe UI", 9f); BackColor = Theme.Bg; ForeColor = Theme.Text; AppIcon.Apply(this); KeyPreview = true; StartPosition = FormStartPosition.CenterScreen; TopMost = true; MaximizeBox = false; MinimizeBox = false;
            var wa = Screen.PrimaryScreen.WorkingArea; bool audio = kind == MediaKind.Audio; ClientSize = new Size(Math.Min(Theme.S(audio ? 460 : 1010), wa.Width - 40), Math.Min(Theme.S(660), wa.Height - Theme.S(60))); MinimumSize = new Size(Math.Min(Theme.S(audio ? 420 : 900), Width), Math.Min(Theme.S(520), Height));
            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = audio ? 1 : 3, RowCount = 1, Padding = new Padding(Theme.S(8), Theme.S(4), Theme.S(8), Theme.S(4)), BackColor = Theme.Bg }; body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            if (audio) body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); else { body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40)); }
            body.Controls.Add(Col(audio ? "Format" : "1   Format", lf, null, null), 0, 0);
            if (!audio)
            {
                custom.Height = Theme.S(76); custom.Dock = DockStyle.Bottom; custom.BackColor = Theme.Panel; custom.Visible = false; foreach (var n in new[] { nw, nh }) { n.Minimum = 16; n.Maximum = 21504; n.Width = Theme.S(84); n.Top = Theme.S(10); custom.Controls.Add(n); n.ValueChanged += (s, e) => Sum(); n.KeyUp += (s, e) => Sum(); }
                nw.Left = Theme.S(16); nh.Left = Theme.S(124); nw.Value = 2560; nh.Value = 1440; custom.Controls.Add(new Label { Text = "×", AutoSize = true, ForeColor = Theme.Text, Location = new Point(Theme.S(105), Theme.S(13)) }); custom.Controls.Add(new Label { Text = kind == MediaKind.Image ? "The picture keeps its shape." : "The shape is kept, with black bars.", ForeColor = Theme.Muted, AutoSize = false, Location = new Point(Theme.S(16), Theme.S(44)), Size = new Size(Theme.S(230), Theme.S(20)) });
                body.Controls.Add(Col("2   Size", ls, null, custom), 1, 0);
                verBox.Height = Theme.S(48); verBox.Dock = DockStyle.Bottom; verBox.BackColor = Theme.Panel; verBox.Visible = false; verBox.Controls.Add(new Label { Text = "Version", ForeColor = Theme.Muted, AutoSize = true, Location = new Point(Theme.S(16), Theme.S(14)) }); ver.Location = new Point(Theme.S(76), Theme.S(9)); ver.Width = Theme.S(270); verBox.Controls.Add(ver); verBox.Resize += (s, e) => ver.Width = Math.Max(Theme.S(120), verBox.Width - Theme.S(92));
                // 2027.0: OpenModelDB: search, subject and factor above the list
                findBox.Dock = DockStyle.Fill; findBox.BackColor = Theme.Panel; find.BorderStyle = BorderStyle.FixedSingle; find.BackColor = Theme.Card; find.ForeColor = Theme.Text; find.Font = new Font("Segoe UI", 10f); subj.Items.AddRange(new object[] { "All subjects" }.Concat(OpenModelDb.Groups).ToArray()); subj.SelectedIndex = 0; fac.Items.AddRange(new object[] { "Any size", "×1", "×2", "×3", "×4", "×8", "×16" }); fac.SelectedIndex = 0; subj.DropDownWidth = Theme.S(230); findBox.Controls.Add(find); findBox.Controls.Add(subj); findBox.Controls.Add(fac);
                findBox.Resize += (s, e) => { int w = findBox.Width, y = Theme.S(44); find.SetBounds(0, y, Math.Max(40, w - Theme.S(232)), Theme.S(26)); subj.SetBounds(find.Right + Theme.S(6), y, Theme.S(144), Theme.S(26)); fac.SetBounds(subj.Right + Theme.S(6), y, Theme.S(76), Theme.S(26)); }; wait.Tick += (s, e) => { wait.Stop(); FillModels(false); Sum(); }; find.TextChanged += (s, e) => { wait.Stop(); wait.Start(); }; subj.SelectedIndexChanged += (s, e) => { FillModels(false); Sum(); }; fac.SelectedIndexChanged += (s, e) => { FillModels(false); Sum(); };
                tabs.Share = new[] { 0.95f, 0.6f, 0.98f, 0.75f, 1.6f }; Cue(find, "Search"); tabs.Dock = DockStyle.Top; findBox.Controls.Add(tabs); body.Controls.Add(Col("3   Enhancement", lm, findBox, verBox), 2, 0); underTabs = findBox.Parent; tabs.Dock = DockStyle.Top;
            }
            head.Dock = DockStyle.Top; head.Height = Theme.S(84); head.BackColor = Theme.Side; head.Paint += HeadPaint; foot.Dock = DockStyle.Bottom; foot.Height = Theme.S(audio ? 122 : 74); foot.BackColor = Theme.Side; foot.Paint += FootPaint;
            go.Size = new Size(Theme.S(160), Theme.S(42)); go.Font = new Font("Segoe UI Semibold", 11f); var no = new FlatBtn("Cancel") { Size = new Size(Theme.S(96), Theme.S(42)) }; foot.Controls.Add(go); foot.Controls.Add(no); Action place = () => { int y = foot.Height - go.Height - Theme.S(16); go.Location = new Point(foot.Width - go.Width - Theme.S(16), y); no.Location = new Point(go.Left - no.Width - Theme.S(10), y); }; foot.Resize += (s, e) => { place(); foot.Invalidate(); }; place(); no.Click += (s, e) => Close(); go.Click += (s, e) => Accept();
            Controls.Add(body); Controls.Add(foot); Controls.Add(head); body.BringToFront();
            lf.Changed += () => { FillSizes(); Sum(); }; ls.Changed += () => { size = ls.Selected; FillModels(true); Sum(); }; lm.Changed += () => { if (OnOmdb) { if (OpenModelDb.Is(lm.Selected)) { model = lm.Selected; omdbUsed = true; FillVer(); Sum(); } return; } var f = ExplorerMenu.Models.First(m => m.Name == lm.Selected); model = Allowed().First(k => f.Keys.Contains(k)); FillVer(); Sum(); }; tabs.Changed += i => { FillModels(false); }; ver.SelectedIndexChanged += (s, e) => { if (!busy && ver.SelectedIndex >= 0) { model = (string)((object[])ver.Tag)[ver.SelectedIndex]; Sum(); } };
            foreach (var l in new[] { lf, ls, lm }) l.Accepted += Accept; KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } else if (e.KeyCode == Keys.Enter && !(ActiveControl is FlatBtn) && !find.Focused) { e.Handled = e.SuppressKeyPress = true; Accept(); } };
            Start(start, focus); tick.Tick += (s, e) => { if (files.Count != shownFiles) { shownFiles = files.Count; head.Invalidate(); Sum(); } }; tick.Start(); shownFiles = files.Count;
            string first = files.FirstOrDefault(); new Thread(() => Look(first)) { IsBackground = true }.Start();
        }

        Panel Col(string title, ChoiceList l, Control under, Control bottom)
        {
            var p = new Panel { Dock = DockStyle.Fill, Margin = new Padding(Theme.S(5)), BackColor = Theme.Panel, Padding = new Padding(1) }; p.Paint += (s, e) => { using (var pen = new Pen(Theme.Border)) e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); }; p.Resize += (s, e) => p.Invalidate();
            l.Dock = DockStyle.Fill; p.Controls.Add(l); if (bottom != null) p.Controls.Add(bottom); if (under != null) { var u = new Panel { Dock = DockStyle.Top, Height = Theme.S(48), Padding = new Padding(Theme.S(10), Theme.S(2), Theme.S(10), Theme.S(8)), BackColor = Theme.Panel }; under.Dock = DockStyle.Fill; u.Controls.Add(under); p.Controls.Add(u); }
            p.Controls.Add(new Label { Text = title, Dock = DockStyle.Top, Height = Theme.S(40), Font = new Font("Segoe UI Semibold", 11.5f), ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(Theme.S(12), 0, 0, 0) }); l.BringToFront(); return p;
        }

        void Start(string id, string focus)
        {
            var p = (id ?? "").Split(':'); string fk = p[0] == "s" || p[0] == "i" || p[0] == "demucs" ? (p.Length > 1 ? p[0] + ":" + p[1] : null) : id; if (p.Length > 2 && p[2] != "?" && p[0] != "demucs") { size = p[2]; var c = QuickConvert.CustomSize(size); if (c != null) { nw.Value = c.W; nh.Value = c.H; size = QuickConvert.CustomKey; } if (p.Length > 3) model = p[3]; }
            var rows = ExplorerMenu.Formats_(kind); if (focus == "audio") { fk = "mp3"; } if (focus == "ai") { if (fk == null || !(fk.StartsWith("s:") || fk.StartsWith("i:"))) fk = kind == MediaKind.Image ? "i:png8" : "s:easy"; if (size == "src") size = "4k"; }
            if (focus == "omdb" && (fk == null || !(fk.StartsWith("s:") || fk.StartsWith("i:")))) fk = kind == MediaKind.Image ? "i:png8" : "s:easy";
            lf.Set(rows, fk ?? ""); FillSizes(); if (focus == "omdb") tabs.Select_(ExplorerMenu.Tabs.Length - 1); if (focus == "ai" && ExplorerMenu.FamOf(model) != null && ExplorerMenu.FamOf(model).Tab != "AI" && !OpenModelDb.Is(model)) tabs.Select_(1); Sum();
        }

        bool Sized { get { string f = lf.Selected ?? ""; return f.StartsWith("s:") || f.StartsWith("i:"); } }
        StudioCodec Codec { get { var p = lf.Selected.Split(':'); return (p[0] == "i" ? QuickConvert.StudioImages : QuickConvert.StudioCodecs).First(c => c.Key == p[1]); } }

        void FillSizes()
        {
            if (kind == MediaKind.Audio) return;
            if (!Sized) { bool demucs = lf.Selected.StartsWith("demucs"), snd = !demucs && lf.Selected != "gif" && lf.Selected != "webm"; ls.Note = demucs || snd ? "Sound only:\nno size to choose." : "This format keeps\nthe original size."; ls.Set(new ChoiceRow[0], null); custom.Visible = false; FillModels(true); return; }
            string f = lf.Selected; var c = Codec; var l = new List<ChoiceRow>(); foreach (var z in QuickConvert.SizesFor(c).OrderBy(z => z.W)) l.Add(new ChoiceRow(z.Key, ExplorerMenu.SizeName(z.Key), null) { Right = z.W > 0 ? z.W + " × " + z.H : null }); int mx = QuickConvert.CustomMax(f.Substring(0, 1), c.Key);
            if (mx > 0) { l.Add(new ChoiceRow(QuickConvert.CustomKey, "Custom", null) { Right = "your numbers" }); foreach (var n in new[] { nw, nh }) { if (n.Value > mx) n.Value = mx; n.Maximum = mx; } }
            if (!l.Any(x => x.Key == size)) size = l.Any(x => x.Key == "src") ? "src" : l[l.Count - 1].Key; ls.Set(l, size); FillModels(true);
        }

        string SizeKey { get { if (size != QuickConvert.CustomKey) return size; int w = (int)nw.Value, h = (int)nh.Value; if (kind != MediaKind.Image) { w += w % 2; h += h % 2; } return QuickConvert.CustomKeyOf(w, h); } }
        List<string> Allowed() { string t; var c = Sized ? QuickConvert.ModelChoices(lf.Selected + ":" + SizeKey, out t) : null; return c == null ? new List<string>() : c.Select(x => x.Key.Substring(x.Key.LastIndexOf(':') + 1)).ToList(); }

        /// follow: shows the tab of the current model
        void FillModels(bool follow)
        {
            if (kind == MediaKind.Audio) return; custom.Visible = Sized && size == QuickConvert.CustomKey; var ok = Allowed(); bool on = ok.Count > 0; bool om = Sized && QuickConvert.OmdbSize(lf.Selected + ":" + SizeKey); if (!om && OpenModelDb.Is(model)) { model = "fhq"; omdbUsed = false; } tabs.Enabled = on || om;
            if (om && follow && OpenModelDb.Is(model)) { int oi = ExplorerMenu.Tabs.Length - 1; if (tabs.Sel != oi) { tabs.Sel = oi; tabs.Invalidate(); } } if (underTabs != null) underTabs.Height = Theme.S(OnOmdb ? 84 : 48);
            if (om && OnOmdb) { FillOmdb(); return; }
            if (!on) { lm.Note = !Sized ? "Nothing to enhance\nfor this format." : "The picture keeps its size.\nChoose a larger size to enhance it."; lm.Set(new ChoiceRow[0], null); verBox.Visible = false; return; }
            if (!ok.Contains(model) && !OpenModelDb.Is(model)) model = ok.Contains("fhq") ? "fhq" : ok[0]; var cur = ExplorerMenu.FamOf(model); if (follow && cur != null) { int ti = Array.IndexOf(ExplorerMenu.Tabs, cur.Tab); if (ti != tabs.Sel) { tabs.Sel = ti; tabs.Invalidate(); } }
            string tab = ExplorerMenu.Tabs[tabs.Sel]; var rows = new List<ChoiceRow>(); foreach (var f in ExplorerMenu.Models.Where(m => m.Tab == tab && m.Keys.Any(ok.Contains))) { bool miss; lock (missing) missing.TryGetValue(f.Keys[0], out miss); rows.Add(new ChoiceRow(f.Name, f.Name, f.Desc) { Badge = miss ? "to install" : f.Badge, BadgeColor = miss ? Theme.Accent1 : Theme.Success }); }
            lm.Note = "Nothing in this group\nfor this format and size."; string keep = cur != null && cur.Tab == tab ? cur.Name : null; int none = keep == null ? 1 : 0; lm.Set(rows, keep ?? "?"); if (none == 1 && rows.Count > 0) lm.Choose("", false); FillVer();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, string l);
        /// Grey words in an empty box (Windows).
        public static void Cue(TextBox t, string words) { if (AppPaths.IsWindows) t.HandleCreated += (s, e) => { try { SendMessage(t.Handle, 0x1501, (IntPtr)1, words); } catch { } }; }
        Control underTabs; bool OnOmdb { get { return tabs.Sel == ExplorerMenu.Tabs.Length - 1; } }
        void FillOmdb()
        {
            var l = OpenModelDb.Search(find.Text, subj.SelectedIndex, Facs[Math.Max(0, fac.SelectedIndex)], false, false).ToList(); var rows = new List<ChoiceRow>(); var have = new HashSet<string>(OpenModelDb.InstalledModels().Select(m => m.Id)); Func<OpenModelDb.M, ChoiceRow> row = m => new ChoiceRow(m.Key, m.Name, (m.Commercial == false ? "Non-commercial · " : "") + OpenModelDb.Use(m)) { Right = "×" + m.Scale, Badge = have.Contains(m.Id) ? "Ready" : MainForm.FmtSize(m.Main.Size), BadgeColor = have.Contains(m.Id) ? Theme.Success : Theme.Muted };
            var mine = l.Where(m => have.Contains(m.Id)).ToList(); if (mine.Count > 0) { rows.Add(ChoiceRow.Title("Already downloaded")); rows.AddRange(mine.Select(row)); }
            foreach (var g in OpenModelDb.Groups) { var q = l.Where(m => m.Group == g && !have.Contains(m.Id)).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList(); if (q.Count == 0) continue; rows.Add(ChoiceRow.Title(g + " (" + q.Count + ")")); rows.AddRange(q.Select(row)); }
            lm.Note = "No model with these words."; lm.Set(rows, OpenModelDb.Is(model) && rows.Any(r => r.Key == model) ? model : "?"); if (!OpenModelDb.Is(model) && rows.Count > 0) lm.Choose("", false); verBox.Visible = false;
        }

        void FillVer()
        {
            var f = ExplorerMenu.FamOf(model); var ok = Allowed(); var keys = f == null ? new string[0] : f.Keys.Where(ok.Contains).ToArray(); bool show = f != null && f.Vers != null && keys.Length > 1 && lm.Selected == f.Name; verBox.Visible = show; if (!show) return;
            busy = true; ver.Items.Clear(); foreach (var k in keys) ver.Items.Add(f.Vers[Array.IndexOf(f.Keys, k)]); ver.Tag = keys.Cast<object>().ToArray(); ver.SelectedIndex = Math.Max(0, Array.IndexOf(keys, model)); busy = false;
        }

        string Id { get { if (!Sized) { string f = lf.Selected; return kind == MediaKind.Video && (f == "mp3" || f == "m4a" || f == "flac" || f == "wav") ? "v-" + f : f; } string id = lf.Selected + ":" + SizeKey; if (OpenModelDb.Is(model) && QuickConvert.OmdbSize(id)) return id + ":" + model; return Allowed().Count > 0 ? id + ":" + model : id; } }

        void Sum()
        {
            if (lf.Selected == null) return; string id = Id, dir = null, f = files.FirstOrDefault() ?? ""; try { dir = QuickConvert.OutputFolder(f); } catch { } bool same = dir == null || string.Equals(dir, Path.GetDirectoryName(f), StringComparison.OrdinalIgnoreCase);
            var p = id.StartsWith("demucs") ? null : QuickConvert.Find(id); go.Enabled = p != null || id.StartsWith("demucs"); string d = lf.Row == null ? "" : lf.Row.Name; if (Sized) { d += ", " + (size == QuickConvert.CustomKey ? SizeKey.Substring(1).Replace("x", " × ") : ExplorerMenu.SizeName(size)); var fam = Allowed().Count > 0 || OpenModelDb.Is(model) ? ExplorerMenu.FamOf(model) : null; if (fam != null) d += ", " + fam.Name; }
            sum1 = d; bool miss; lock (missing) missing.TryGetValue(model, out miss); var omd = Sized ? OpenModelDb.Get(model) : null; sum2 = omd != null ? OmdbNote(omd) : miss && Sized && Allowed().Count > 0 ? "This model is installed first, once, after you agree." : Sized && lm.Rows.Count > 0 && lm.Selected == "" ? Allowed().Count == 0 ? "Choose a model in the list, or convert without one." : "Choose a model in the list, or keep " + ExplorerMenu.FamOf(model).Name + "." : same ? "Saved next to the original, which is never changed." : "Saved in " + dir; foot.Invalidate();
        }

        string OmdbNote(OpenModelDb.M m)
        {
            string t = OpenModelDb.Installed(m) != null ? "Ready." : OpenModelDb.ByHand(m) ? "This one is downloaded by hand: FFmpeg Forge > OpenModelDB." : "Downloaded first, once (" + MainForm.FmtSize(m.Main.Size) + ")."; if (size == "src") t += m.Scale == 1 ? " The size does not change." : " The picture becomes " + m.Scale + " times larger."; return t + "  " + m.Arch + ", " + m.Author + ", " + (m.License == "" ? "no licence stated" : m.License);
        }

        void HeadPaint(object s, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; var box = new Rectangle(Theme.S(14), Theme.S(12), Theme.S(107), Theme.S(60)); using (var b = new SolidBrush(Theme.Card)) g.FillRectangle(b, box); if (pic != null) { float k = Math.Min((float)box.Width / pic.Width, (float)box.Height / pic.Height); float w = pic.Width * k, h = pic.Height * k; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(pic, box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h); } else Icons.Draw(g, kind == MediaKind.Audio ? "note" : kind == MediaKind.Image ? "image" : "film", new RectangleF(box.X + (box.Width - Theme.S(26)) / 2f, box.Y + (box.Height - Theme.S(26)) / 2f, Theme.S(26), Theme.S(26)), Theme.Muted);
            int x = box.Right + Theme.S(16), w2 = head.Width - x - Theme.S(60); string t = files.Count == 1 ? Path.GetFileName(files[0]) : files.Count + " files"; string u = files.Count == 1 ? info : string.Join(", ", files.Take(6).Select(Path.GetFileName).ToArray()) + (files.Count > 6 ? "…" : "");
            using (var f1 = new Font("Segoe UI Semibold", 13.5f)) TextRenderer.DrawText(g, t, f1, new Rectangle(x, Theme.S(16), w2, Theme.S(28)), Theme.Text, One); using (var f2 = new Font("Segoe UI", 9.5f)) TextRenderer.DrawText(g, u, f2, new Rectangle(x, Theme.S(44), w2, Theme.S(22)), Theme.Muted, One); Header.DrawLogo(g, new RectangleF(head.Width - Theme.S(48), Theme.S(26), Theme.S(32), Theme.S(32))); using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, 0, head.Height - 1, head.Width, head.Height - 1);
        }
        void FootPaint(object s, PaintEventArgs e)
        {
            var g = e.Graphics; using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, 0, 0, foot.Width, 0); bool a = kind == MediaKind.Audio; int w = a ? foot.Width - Theme.S(32) : foot.Width - Theme.S(320), y = a ? Theme.S(6) : Theme.S(14);
            using (var f1 = new Font("Segoe UI Semibold", 11f)) TextRenderer.DrawText(g, sum1, f1, new Rectangle(Theme.S(18), y, w, Theme.S(24)), Theme.Cyan, One); using (var f2 = new Font("Segoe UI", 9f)) TextRenderer.DrawText(g, sum2, f2, new Rectangle(Theme.S(18), y + Theme.S(23), w, Theme.S(20)), Theme.Muted, One);
        }

        /// Picture, size and length of the file, then what is installed: in the background.
        void Look(string f)
        {
            try
            {
                if (f != null && QuickConvert.InitFFmpeg())
                {
                    var j = new Job { Path = f, Kind = Formats.KindFromExt(f) }; Runner.Probe(j); probe = j; var l = new List<string>(); if (j.Width > 0 && kind != MediaKind.Audio) l.Add(j.Width + " × " + j.Height); if (j.Duration > 0 && kind != MediaKind.Image) l.Add(TimeSpan.FromSeconds(j.Duration).ToString(j.Duration >= 3600 ? @"h\:mm\:ss" : @"m\:ss")); if (!string.IsNullOrEmpty(kind == MediaKind.Audio ? j.AudioCodec : j.VideoCodec)) l.Add((kind == MediaKind.Audio ? j.AudioCodec : j.VideoCodec).ToUpperInvariant()); try { l.Add(MainForm.FmtSize(new FileInfo(f).Length)); } catch { }
                    info = string.Join("  ·  ", l.ToArray()); Bitmap b = null; if (kind != MediaKind.Audio) try { b = FrameView.Grab(f, kind == MediaKind.Image ? 0 : Math.Min(j.Duration * 0.2, 20), 214); } catch { } UI(() => { pic = b; head.Invalidate(); });
                }
            }
            catch { }
            if (kind == MediaKind.Audio) return;
            try { QuickConvert.InitSeed(); } catch { }
            foreach (var m in ExplorerMenu.Models) foreach (var k in m.Keys) { bool miss = false; try { miss = IsMissing(k); } catch { } lock (missing) missing[k] = miss; if (closed) return; }
            UI(() => { string s = lm.Selected; int i = tabs.Sel; FillModels(false); if (s != null && lm.Selected != s) lm.Choose(s, false); Sum(); });
        }
        static bool IsMissing(string k)
        {
            if (SeedEngine.IsQuickKey(k)) return SeedEngine.ScriptDir(SeedEngine.Dir) == null; if (k == RecaVsr.Key) return RecaVsr.Missing() != null; var a = AiUpscale.Find(k); return a != null && AiUpscale.Missing(a) != null;
        }
        void UI(Action a) { try { for (int i = 0; i < 100 && !IsHandleCreated && !closed; i++) Thread.Sleep(30); if (!closed) BeginInvoke(a); } catch { } }
        void Accept() { if (!go.Enabled) return; Choice = Id; DialogResult = DialogResult.OK; Close(); }
        protected override void OnFormClosed(FormClosedEventArgs e) { closed = true; tick.Stop(); base.OnFormClosed(e); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        protected override void OnShown(EventArgs e) { base.OnShown(e); Activate(); lf.Focus(); }
    }

    /// A single short question in the same style (surround remix).
    public class PickForm : Form
    {
        public string Choice;
        public PickForm(string title, List<ChoiceRow> rows, List<string> files)
        {
            Text = "FFmpeg Forge: " + title; Font = new Font("Segoe UI", 9f); BackColor = Theme.Bg; ForeColor = Theme.Text; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen; TopMost = true; KeyPreview = true; AppIcon.Apply(this); ClientSize = new Size(Theme.S(440), Theme.S(150) + rows.Count * Theme.S(52));
            var l = new ChoiceList { Location = new Point(Theme.S(12), Theme.S(70)), Size = new Size(ClientSize.Width - Theme.S(24), rows.Count * Theme.S(52) + Theme.S(8)) }; l.Set(rows, null); Controls.Add(new Label { Text = title, Font = new Font("Segoe UI Semibold", 13f), Location = new Point(Theme.S(16), Theme.S(12)), Size = new Size(ClientSize.Width - Theme.S(32), Theme.S(28)) }); Controls.Add(new Label { Text = files.Count == 1 ? Path.GetFileName(files[0]) : files.Count + " files", ForeColor = Theme.Muted, AutoEllipsis = true, Location = new Point(Theme.S(17), Theme.S(41)), Size = new Size(ClientSize.Width - Theme.S(34), Theme.S(20)) }); Controls.Add(l);
            var ok = new FlatBtn("CONTINUE") { Primary = true, Size = new Size(Theme.S(130), Theme.S(38)) }; var no = new FlatBtn("Cancel") { Size = new Size(Theme.S(90), Theme.S(38)) }; int y = ClientSize.Height - Theme.S(52); ok.Location = new Point(ClientSize.Width - ok.Width - Theme.S(14), y); no.Location = new Point(ok.Left - no.Width - Theme.S(10), y); Controls.Add(ok); Controls.Add(no);
            Action go = () => { Choice = l.Selected; DialogResult = DialogResult.OK; Close(); }; ok.Click += (s, e) => go(); l.Accepted += go; no.Click += (s, e) => Close(); KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); else if (e.KeyCode == Keys.Enter) go(); };
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        protected override void OnShown(EventArgs e) { base.OnShown(e); Activate(); }
    }
}
