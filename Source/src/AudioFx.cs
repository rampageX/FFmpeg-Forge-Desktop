using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.2: Forge Player audio effects: graphic equalizer (12, 16 or 32 bands) with preamp, compressor, pitch.
    /// The same settings make the mpv filter chain (live) and the FFmpeg filter chain (export to WAV).
    public class AudioFx
    {
        public bool EqOn;
        public int Bands = 16;
        public double[] Gains = new double[16];      // dB, -12..+12
        public double Preamp;                         // dB, -12..+12
        public bool CompOn;
        public double Threshold = -18, Ratio = 3, Attack = 20, Release = 250, Makeup = 2, Knee = 2.8;
        public double Pitch;                          // semitones, -12..+12

        public static readonly int[] BandChoices = { 12, 16, 32 };
        public bool Active { get { return EqOn || CompOn || Math.Abs(Pitch) > 0.001 || Math.Abs(Preamp) > 0.001; } }

        /// Band centres, log-spaced from about 25 Hz to 16 kHz.
        public static double[] Freqs(int n)
        {
            var f = new double[n];
            double lo = Math.Log(25), hi = Math.Log(16000);
            for (int i = 0; i < n; i++) f[i] = Math.Exp(lo + (hi - lo) * i / (n - 1));
            return f;
        }
        public static string FreqLabel(double f) { return f >= 1000 ? (f / 1000).ToString(f >= 10000 ? "0" : "0.#", CultureInfo.InvariantCulture) + "k" : Math.Round(f).ToString(CultureInfo.InvariantCulture); }
        /// width of a band in octaves: the bands touch each other
        public double Width { get { return Math.Log(16000.0 / 25) / Math.Log(2) / (Bands - 1) * 1.15; } }

        public void SetBands(int n)
        {
            if (n == Bands && Gains.Length == n) return;
            var oldF = Freqs(Gains.Length); var newF = Freqs(n); var g = new double[n];
            for (int i = 0; i < n; i++) g[i] = Interp(oldF, Gains, newF[i]);
            Bands = n; Gains = g;
        }

        static double Interp(double[] fx, double[] gy, double f)
        {
            if (fx.Length == 0) return 0;
            if (f <= fx[0]) return gy[0];
            if (f >= fx[fx.Length - 1]) return gy[gy.Length - 1];
            for (int i = 1; i < fx.Length; i++)
                if (f <= fx[i])
                {
                    double t = (Math.Log(f) - Math.Log(fx[i - 1])) / (Math.Log(fx[i]) - Math.Log(fx[i - 1]));
                    return gy[i - 1] + (gy[i] - gy[i - 1]) * t;
                }
            return 0;
        }

        // ---------------------------------------------------------------- presets (gains at 31 Hz ... 16 kHz, 10 points)
        static readonly double[] PresetF = { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
        public static readonly string[] PresetNames = { "Flat", "Bass boost", "Bass and treble", "Treble boost", "Vocal / speech", "Rock", "Pop", "Jazz", "Classical", "Electronic", "Hip-hop", "Acoustic", "Small speakers / laptop", "Headphones (warm)", "Loudness (quiet listening)", "Reduce bass" };
        static readonly double[][] PresetG =
        {
            new double[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
            new double[] { 7, 6, 4.5, 2.5, 0.5, 0, 0, 0, 0, 0 },
            new double[] { 5.5, 4.5, 2.5, 0.5, -1, -1, 0.5, 2.5, 4.5, 5 },
            new double[] { 0, 0, 0, 0, 0, 0.5, 2, 4, 5.5, 6 },
            new double[] { -4, -3, -1, 1, 3, 4, 3.5, 2.5, 1, -1 },
            new double[] { 5, 4, 2.5, 0.5, -1, -0.5, 1.5, 3, 4, 4.5 },
            new double[] { -1, 0.5, 2, 3.5, 4, 2.5, 0.5, -0.5, -1, -1 },
            new double[] { 3.5, 2.5, 1, 1.5, -1, -1, 0, 1, 2.5, 3.5 },
            new double[] { 4, 3, 2, 1, -1, -1, 0, 2, 3, 3.5 },
            new double[] { 5.5, 5, 2, 0, -1.5, 1, 0.5, 1.5, 4.5, 5 },
            new double[] { 5.5, 5, 1.5, 3, -1, -1, 1.5, -0.5, 1.5, 3 },
            new double[] { 3, 3, 2, 1, 1.5, 1, 2, 3, 2.5, 1.5 },
            new double[] { -6, -4, 1, 3, 2, 0.5, 1, 2, 2.5, 2 },
            new double[] { 3, 2.5, 1.5, 0.5, 0, -0.5, -1, -0.5, 0.5, 1 },
            new double[] { 6, 5, 3, 1, 0, 0, 0, 1, 3, 4 },
            new double[] { -6, -5, -3.5, -2, -0.5, 0, 0, 0, 0, 0 },
        };
        public void ApplyPreset(int k)
        {
            if (k < 0 || k >= PresetG.Length) return;
            var f = Freqs(Bands);
            for (int i = 0; i < Bands; i++) Gains[i] = Math.Round(Interp(PresetF, PresetG[k], f[i]) * 2) / 2;
            // keep the loudest band at 0 dB or below: the preamp compensates the boost
            double max = Gains.Max();
            Preamp = max > 0 ? -Math.Round(max * 0.5 * 2) / 2 : 0;
        }

        public static readonly string[] CompPresetNames = { "Gentle (music)", "Voice / podcast", "Broadcast (strong)", "Night mode (quiet loud scenes)" };
        public void ApplyCompPreset(int k)
        {
            switch (k)
            {
                case 0: Threshold = -18; Ratio = 2; Attack = 20; Release = 250; Makeup = 2; Knee = 4; break;
                case 1: Threshold = -22; Ratio = 3.5; Attack = 8; Release = 160; Makeup = 5; Knee = 3; break;
                case 2: Threshold = -24; Ratio = 6; Attack = 5; Release = 120; Makeup = 7; Knee = 2; break;
                case 3: Threshold = -30; Ratio = 8; Attack = 3; Release = 400; Makeup = 9; Knee = 2.8; break;
            }
        }

        // ---------------------------------------------------------------- filter chains
        static string N(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
        public double PitchScale { get { return Math.Pow(2, Pitch / 12.0); } }

        string EqGraph()
        {
            var f = Freqs(Bands); var sb = new StringBuilder();
            for (int i = 0; i < Bands; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("equalizer@b" + i + "=f=" + N(f[i]) + ":t=o:w=" + N(Width) + ":g=" + N(Gains[i]));
            }
            return sb.ToString();
        }
        string CompFilter()
        {
            return "acompressor=threshold=" + N(Threshold) + "dB:ratio=" + N(Ratio) + ":attack=" + N(Attack) + ":release=" + N(Release) +
                   ":makeup=" + N(Math.Max(0, Makeup)) + "dB:knee=" + N(Knee) + ":detection=rms:link=average";
        }
        const string Limiter = "alimiter=limit=0.98:attack=5:release=50:level=0";

        /// mpv "af" value (empty = no effect). Labels: @fpre, @feq (bands equalizer@b<i>), @fcomp, @flim, @fpitch.
        public string MpvChain()
        {
            var l = new List<string>();
            if (Math.Abs(Preamp) > 0.001) l.Add("@fpre:lavfi=[volume=" + N(Preamp) + "dB]");
            if (EqOn) l.Add("@feq:lavfi=[" + EqGraph() + "]");
            if (CompOn) l.Add("@fcomp:lavfi=[" + CompFilter() + "]");
            if (EqOn || CompOn || Preamp > 0.001) l.Add("@flim:lavfi=[" + Limiter + "]");
            // last: a lavfi filter after mpv's rubberband gets a wrong channel layout
            if (Math.Abs(Pitch) > 0.001) l.Add("@fpitch:rubberband=pitch-scale=" + N(PitchScale));
            return string.Join(",", l.ToArray());
        }

        /// FFmpeg -af value for the export (empty = no effect).
        public string FfmpegChain()
        {
            var l = new List<string>();
            if (Math.Abs(Pitch) > 0.001) l.Add("rubberband=pitch=" + N(PitchScale) + ":pitchq=quality");
            if (Math.Abs(Preamp) > 0.001) l.Add("volume=" + N(Preamp) + "dB");
            if (EqOn) l.Add(EqGraph());
            if (CompOn) l.Add(CompFilter());
            if (EqOn || CompOn || Preamp > 0.001) l.Add(Limiter);
            return string.Join(",", l.ToArray());
        }

        public string Serialize()
        {
            return string.Join(";", new[] {
                "eq=" + (EqOn ? 1 : 0), "bands=" + Bands, "gains=" + string.Join(",", Gains.Select(N).ToArray()), "pre=" + N(Preamp),
                "comp=" + (CompOn ? 1 : 0), "thr=" + N(Threshold), "ratio=" + N(Ratio), "att=" + N(Attack), "rel=" + N(Release), "mk=" + N(Makeup), "knee=" + N(Knee),
                "pitch=" + N(Pitch) });
        }

        public static AudioFx Parse(string s)
        {
            var fx = new AudioFx();
            if (string.IsNullOrEmpty(s)) return fx;
            Func<string, double, double, double, double> D = (v, def, lo, hi) => { double d; return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? Math.Max(lo, Math.Min(hi, d)) : def; };
            string gains = null;
            foreach (var kv in s.Split(';'))
            {
                int eq = kv.IndexOf('='); if (eq <= 0) continue;
                string k = kv.Substring(0, eq), v = kv.Substring(eq + 1);
                switch (k)
                {
                    case "eq": fx.EqOn = v == "1"; break;
                    case "bands": int b; if (int.TryParse(v, out b) && BandChoices.Contains(b)) fx.Bands = b; break;
                    case "gains": gains = v; break;
                    case "pre": fx.Preamp = D(v, 0, -12, 12); break;
                    case "comp": fx.CompOn = v == "1"; break;
                    case "thr": fx.Threshold = D(v, -18, -60, 0); break;
                    case "ratio": fx.Ratio = D(v, 3, 1, 20); break;
                    case "att": fx.Attack = D(v, 20, 0.1, 500); break;
                    case "rel": fx.Release = D(v, 250, 10, 3000); break;
                    case "mk": fx.Makeup = D(v, 2, 0, 24); break;
                    case "knee": fx.Knee = D(v, 2.8, 1, 8); break;
                    case "pitch": fx.Pitch = D(v, 0, -12, 12); break;
                }
            }
            fx.Gains = new double[fx.Bands];
            if (gains != null)
            {
                var g = gains.Split(',');
                if (g.Length == fx.Bands) for (int i = 0; i < g.Length; i++) fx.Gains[i] = D(g[i], 0, -12, 12);
            }
            return fx;
        }
    }

    /// Graphic equalizer: one vertical slider per band, -12..+12 dB. Drag a band (or across bands), double-click = 0 dB.
    public class EqControl : Control
    {
        AudioFx fx;
        int drag = -1;
        public event Action<int> BandChanged;          // while dragging
        public event Action Committed;                 // mouse released
        public EqControl() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Card; Cursor = Cursors.Hand; }
        public AudioFx Fx { get { return fx; } set { fx = value; Invalidate(); } }

        Rectangle Plot { get { return new Rectangle(Theme.S(30), Theme.S(10), Width - Theme.S(38), Height - Theme.S(34)); } }
        float ColW { get { return fx == null ? 1 : Plot.Width / (float)fx.Bands; } }
        float Y(double g) { var p = Plot; return p.Top + (float)((12 - g) / 24.0 * p.Height); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
            if (fx == null) return;
            var p = Plot;
            using (var pen = new Pen(Theme.Border)) foreach (var db in new[] { 12, 6, 0, -6, -12 }) { float y = Y(db); g.DrawLine(pen, p.Left, y, p.Right, y); }
            using (var f = new Font("Segoe UI", 7.5f))
            {
                foreach (var db in new[] { 12, 0, -12 }) TextRenderer.DrawText(g, (db > 0 ? "+" : "") + db, f, new Rectangle(0, (int)Y(db) - 8, Theme.S(26), 16), Theme.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                var freqs = AudioFx.Freqs(fx.Bands);
                int every = fx.Bands <= 12 ? 1 : fx.Bands <= 16 ? 2 : 4;
                for (int i = 0; i < fx.Bands; i++)
                {
                    float cx = p.Left + ColW * (i + 0.5f);
                    bool on = fx.EqOn;
                    float w = Math.Max(2, Math.Min(Theme.S(10), ColW * 0.45f));
                    using (var b = new SolidBrush(Theme.Panel)) g.FillRectangle(b, cx - w / 2, p.Top, w, p.Height);
                    float y0 = Y(0), y1 = Y(fx.Gains[i]);
                    using (var b = new SolidBrush(on ? (fx.Gains[i] >= 0 ? Theme.Cyan : Theme.Indigo) : Theme.Border)) g.FillRectangle(b, cx - w / 2, Math.Min(y0, y1), w, Math.Max(1, Math.Abs(y1 - y0)));
                    float r = Math.Max(3, Math.Min(Theme.S(6), ColW * 0.42f));
                    using (var b = new SolidBrush(on ? Theme.Text : Theme.Muted)) g.FillEllipse(b, cx - r, y1 - r, 2 * r, 2 * r);
                    if (i % every == 0) TextRenderer.DrawText(g, AudioFx.FreqLabel(freqs[i]), f, new Rectangle((int)(cx - 20), p.Bottom + Theme.S(4), 40, Theme.S(16)), Theme.Muted, TextFormatFlags.HorizontalCenter);
                }
                if (drag >= 0) TextRenderer.DrawText(g, AudioFx.FreqLabel(AudioFx.Freqs(fx.Bands)[drag]) + " Hz  " + (fx.Gains[drag] > 0 ? "+" : "") + fx.Gains[drag].ToString("0.0", CultureInfo.InvariantCulture) + " dB", Font, new Rectangle(p.Left, 0, p.Width, Theme.S(14)), Theme.Cyan, TextFormatFlags.HorizontalCenter);
            }
        }

        int BandAt(int x) { if (fx == null) return -1; int i = (int)((x - Plot.Left) / ColW); return i < 0 || i >= fx.Bands ? -1 : i; }
        void SetAt(int band, int y)
        {
            var p = Plot;
            double gdb = 12 - (y - p.Top) / (double)p.Height * 24;
            gdb = Math.Round(Math.Max(-12, Math.Min(12, gdb)) * 2) / 2;
            if (Math.Abs(fx.Gains[band] - gdb) < 0.01) return;
            fx.Gains[band] = gdb; Invalidate();
            if (BandChanged != null) BandChanged(band);
        }
        protected override void OnMouseDown(MouseEventArgs e) { if (fx == null || e.Button != MouseButtons.Left) return; drag = BandAt(e.X); if (drag >= 0) { Capture = true; SetAt(drag, e.Y); } }
        protected override void OnMouseMove(MouseEventArgs e) { if (drag < 0) return; int b = BandAt(e.X); if (b >= 0) drag = b; SetAt(drag, e.Y); }
        protected override void OnMouseUp(MouseEventArgs e) { if (drag < 0) return; drag = -1; Capture = false; Invalidate(); if (Committed != null) Committed(); }
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            int b = BandAt(e.X); if (b < 0 || fx == null) return;
            fx.Gains[b] = 0; Invalidate(); if (BandChanged != null) BandChanged(b); if (Committed != null) Committed();
        }
    }

    /// Horizontal slider with its name and value: drag, wheel, double-click = default value.
    public class FxSlider : Control
    {
        public string Caption = "", Unit = "", Format = "0.#";
        public double Min, Max = 1, Step = 0.1, Default;
        double v;
        bool drag;
        public event Action<double> Changed, Committed;
        public FxSlider() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; Height = Theme.S(42); Cursor = Cursors.Hand; }
        public double Value { get { return v; } set { double n = Math.Max(Min, Math.Min(Max, Math.Round(value / Step) * Step)); if (Math.Abs(n - v) < 1e-9) return; v = n; Invalidate(); } }
        Rectangle Track { get { return new Rectangle(Theme.S(2), Theme.S(28), Width - Theme.S(8), Theme.S(4)); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
            TextRenderer.DrawText(g, Caption, Font, new Rectangle(0, 0, Width, Theme.S(20)), Enabled ? Theme.Muted : Theme.Border, TextFormatFlags.Left);
            string val = (v > 0 && Min < 0 ? "+" : "") + v.ToString(Format, CultureInfo.InvariantCulture) + (Unit.Length > 0 ? " " + Unit : "");
            TextRenderer.DrawText(g, val, Font, new Rectangle(0, 0, Width - Theme.S(4), Theme.S(20)), Enabled ? Theme.Text : Theme.Border, TextFormatFlags.Right);
            var t = Track;
            using (var b = new SolidBrush(Theme.Card)) g.FillRectangle(b, t);
            float x = t.Left + (float)((v - Min) / (Max - Min) * t.Width);
            float x0 = Min < 0 && Max > 0 ? t.Left + (float)((0 - Min) / (Max - Min) * t.Width) : t.Left;
            using (var b = new SolidBrush(Enabled ? Theme.Cyan : Theme.Border)) g.FillRectangle(b, Math.Min(x0, x), t.Top, Math.Abs(x - x0), t.Height);
            float r = Theme.S(6);
            using (var b = new SolidBrush(Enabled ? Theme.Text : Theme.Border)) g.FillEllipse(b, x - r, t.Top + t.Height / 2f - r, 2 * r, 2 * r);
        }
        void SetAt(int px) { var t = Track; double f = Math.Max(0, Math.Min(1, (px - t.Left) / (double)Math.Max(1, t.Width))); double old = v; Value = Min + f * (Max - Min); if (Math.Abs(old - v) > 1e-9 && Changed != null) Changed(v); }
        protected override void OnMouseDown(MouseEventArgs e) { if (!Enabled || e.Button != MouseButtons.Left) return; drag = true; Capture = true; SetAt(e.X); }
        protected override void OnMouseMove(MouseEventArgs e) { if (drag) SetAt(e.X); }
        protected override void OnMouseUp(MouseEventArgs e) { if (!drag) return; drag = false; Capture = false; if (Committed != null) Committed(v); }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { if (!Enabled) return; Value = Default; if (Changed != null) Changed(v); if (Committed != null) Committed(v); }
        protected override void OnMouseWheel(MouseEventArgs e) { if (!Enabled) return; Value = v + (e.Delta > 0 ? Step : -Step); if (Changed != null) Changed(v); if (Committed != null) Committed(v); }
    }
}
