using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// FFmpeg Forge for Photoshop: a picture held in memory, 16-bit. The filter (photoshop/filter, menu Filter > FFmpeg Forge) writes the layer to a
    /// file, this program shows the studios with their preview and writes the result; nothing leaves the computer.
    public class PsImage
    {
        public int W, H; public ushort[] P; public ushort[] A;      // interleaved RGB 0..65535, alpha when the layer has transparency
        public DateTime Used = DateTime.UtcNow;
        public PsImage(int w, int h, bool alpha) { W = w; H = h; P = new ushort[w * h * 3]; if (alpha) A = new ushort[w * h]; }

        /// Pixels of one rectangle, as Photoshop gives them (8 or 16-bit little endian, 3 or 4 components).
        public void Put(byte[] b, int x0, int y0, int w, int h, int c, int depth)
        {
            if (c != 3 && c != 4) throw new Exception("The picture must be RGB."); int bp = depth == 16 ? 2 : 1; if (x0 < 0 || y0 < 0 || x0 + w > W || y0 + h > H || b.Length < (long)w * h * c * bp) throw new Exception("Incomplete picture.");
            FrameLab.Rows(h, (r0, r1) =>
            {
                for (int y = r0; y < r1; y++)
                {
                    int s = y * w * c * bp, d = (y0 + y) * W + x0;
                    for (int x = 0; x < w; x++, d++, s += c * bp)
                    {
                        if (bp == 1) { P[d * 3] = (ushort)(b[s] * 257); P[d * 3 + 1] = (ushort)(b[s + 1] * 257); P[d * 3 + 2] = (ushort)(b[s + 2] * 257); if (A != null) A[d] = c == 4 ? (ushort)(b[s + 3] * 257) : (ushort)65535; }
                        else { P[d * 3] = (ushort)(b[s] | b[s + 1] << 8); P[d * 3 + 1] = (ushort)(b[s + 2] | b[s + 3] << 8); P[d * 3 + 2] = (ushort)(b[s + 4] | b[s + 5] << 8); if (A != null) A[d] = c == 4 ? (ushort)(b[s + 6] | b[s + 7] << 8) : (ushort)65535; }
                    }
                }
            });
        }
        public byte[] Get(int y0, int h, int depth, bool alpha = true)
        {
            if (y0 < 0 || h < 1 || y0 + h > H) throw new Exception("Rows out of the picture."); int c = alpha && A != null ? 4 : 3, bp = depth == 16 ? 2 : 1; var o = new byte[(long)W * h * c * bp];
            FrameLab.Rows(h, (r0, r1) =>
            {
                for (int y = r0; y < r1; y++)
                {
                    int d = y * W * c * bp, s = (y0 + y) * W;
                    for (int x = 0; x < W; x++, s++)
                        for (int k = 0; k < c; k++) { int v = k == 3 ? A[s] : P[s * 3 + k]; if (bp == 1) o[d++] = (byte)((v + 128) / 257); else { o[d++] = (byte)v; o[d++] = (byte)(v >> 8); } }
                }
            });
            return o;
        }
        /// Portable pixmap (16-bit): read by FFmpeg without any conversion.
        public void WritePpm(string path)
        {
            using (var f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20))
            {
                var h = Encoding.ASCII.GetBytes("P6\n" + W + " " + H + "\n65535\n"); f.Write(h, 0, h.Length); var row = new byte[W * 6];
                for (int y = 0; y < H; y++) { int s = y * W * 3; for (int i = 0; i < W * 3; i++) { row[i * 2] = (byte)(P[s + i] >> 8); row[i * 2 + 1] = (byte)P[s + i]; } f.Write(row, 0, row.Length); }
            }
        }
        /// A file read back as 16-bit RGB at w x h, through a filter chain (null = none).
        public static PsImage Read(string path, string vf, int w, int h, Func<bool> cancel)
        {
            var o = new PsImage(w, h, false); var err = new StringBuilder(); string f = (string.IsNullOrEmpty(vf) ? "" : vf + ",") + "scale=" + w + ":" + h + ":flags=lanczos+accurate_rnd+full_chroma_int,format=rgb48le";
            using (var p = FrameLab.Start("-hide_banner -nostdin -loglevel error -i " + Fx.Q(path) + " -map 0:v:0 -frames:v 1 -vf \"" + f + "\" -f rawvideo -", false))
            {
                p.ErrorDataReceived += (s, e) => { if (e.Data != null && err.Length < 4000) err.AppendLine(e.Data); }; p.BeginErrorReadLine(); var st = p.StandardOutput.BaseStream; var b = new byte[1 << 20]; int at = 0, all = o.P.Length * 2, n;
                while (at < all && (n = st.Read(b, 0, Math.Min(b.Length, all - at))) > 0)
                {
                    if (cancel != null && cancel()) { try { p.Kill(); } catch { } throw new OperationCanceledException(); }
                    Buffer.BlockCopy(b, 0, o.P, at, n); at += n;
                }
                try { if (!p.WaitForExit(5000)) p.Kill(); } catch { } if (at < all) throw new Exception(err.Length > 0 ? err.ToString().Trim() : "FFmpeg gave no picture.");
            }
            return o;
        }
        public Bitmap ToBitmap()
        {
            var bmp = new Bitmap(W, H, PixelFormat.Format24bppRgb);
            {
                var d = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, bmp.PixelFormat);
                try
                {
                    FrameLab.Rows(H, (a, b) =>
                    {
                        var row = new byte[W * 3];
                        for (int y = a; y < b; y++)
                        {
                            for (int x = 0; x < W; x++)
                            {
                                int s = y * W + x; float al = A == null ? 1 : A[s] / 65535f, bg = al >= 1 ? 0 : (((x >> 3) + (y >> 3)) & 1) == 0 ? 60 : 46;       // transparency: a dark checkerboard
                                for (int k = 0; k < 3; k++) row[x * 3 + 2 - k] = (byte)(P[s * 3 + k] / 257f * al + bg * (1 - al) + 0.5f);
                            }
                            System.Runtime.InteropServices.Marshal.Copy(row, 0, new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), row.Length);
                        }
                    });
                }
                finally { bmp.UnlockBits(d); }
                return bmp;
            }
        }
        /// A rectangle, reduced to w x h when it is larger (mean of the pixels).
        public PsImage Part(int x0, int y0, int cw, int ch, int w, int h)
        {
            var o = new PsImage(w, h, A != null); bool one = cw == w && ch == h;
            FrameLab.Rows(h, (a, b) =>
            {
                for (int y = a; y < b; y++)
                {
                    int ya = one ? y : (int)((long)y * ch / h), yb = one ? y + 1 : Math.Max(ya + 1, (int)((long)(y + 1) * ch / h));
                    for (int x = 0; x < w; x++)
                    {
                        int xa = one ? x : (int)((long)x * cw / w), xb = one ? x + 1 : Math.Max(xa + 1, (int)((long)(x + 1) * cw / w)); long R = 0, G = 0, B = 0, L = 0; int n = 0;
                        for (int yy = ya; yy < yb; yy++) { int i = (y0 + yy) * W + x0 + xa; for (int xx = xa; xx < xb; xx++, i++) { R += P[i * 3]; G += P[i * 3 + 1]; B += P[i * 3 + 2]; if (A != null) L += A[i]; n++; } }
                        int d = y * w + x; o.P[d * 3] = (ushort)(R / n); o.P[d * 3 + 1] = (ushort)(G / n); o.P[d * 3 + 2] = (ushort)(B / n); if (A != null) o.A[d] = (ushort)(L / n);
                    }
                }
            });
            return o;
        }
        public PsImage Same() { var o = new PsImage(W, H, false); o.A = A; return o; }
        /// The transparency brought to another size (bilinear).
        public ushort[] AlphaAt(int w, int h)
        {
            if (A == null) return null; if (w == W && h == H) return A; var o = new ushort[w * h];
            FrameLab.Rows(h, (a, b) => { for (int y = a; y < b; y++) { float fy = Math.Max(0, (y + 0.5f) * H / h - 0.5f); int y0 = Math.Min(H - 1, (int)fy), y1 = Math.Min(H - 1, y0 + 1); fy -= y0; for (int x = 0; x < w; x++) { float fx = Math.Max(0, (x + 0.5f) * W / w - 0.5f); int x0 = Math.Min(W - 1, (int)fx), x1 = Math.Min(W - 1, x0 + 1); fx -= x0; float t = A[y0 * W + x0] * (1 - fx) + A[y0 * W + x1] * fx, u = A[y1 * W + x0] * (1 - fx) + A[y1 * W + x1] * fx; o[y * w + x] = (ushort)(t * (1 - fy) + u * fy + 0.5f); } } });
            return o;
        }
    }

    /// The four studios on one picture. zoom: preview pixels for one document pixel (1 = real size); fullW: width of the whole document.
    public static class PsStudio
    {
        public class Req { public string Studio; public Dictionary<string, object> S; public double Zoom = 1; public int FullW; public string Dir; public Func<bool> Cancel = () => false; public Action<string, double> Say = (t, p) => { }; public string Note; public double Light; public PsImage Whole; public Rectangle Part; public Func<bool> Close = () => false; }

        public static PsImage Run(PsImage src, Req r)
        {
            switch (r.Studio) { case "color": return Color_(src, r); case "cinema": return Cinema_(src, r); case "restore": return Restore(src, r); case "ai": return Ai(src, r); case "colorize": return PsOld.Colorize(src, r); }
            throw new Exception("Unknown studio.");
        }

        static double N(object v) { return v == null ? 0 : Convert.ToDouble(v, CultureInfo.InvariantCulture); }
        static double[] Arr(Dictionary<string, object> s, string k, int n) { object o; var d = new double[n]; if (s.TryGetValue(k, out o)) { var l = o as System.Collections.IEnumerable; if (l != null && !(o is string)) { int i = 0; foreach (var x in l) if (i < n) d[i++] = N(x); } } return d; }
        static readonly Regex CurveOk = new Regex(@"^[\d./ ]*$");
        static string Curve(string s) { s = s ?? ""; if (!CurveOk.IsMatch(s)) throw new Exception("Wrong curve."); return s; }

        // ------------------------------------------------------------------ Color Studio
        static readonly Dictionary<string, ColorGrade.Stats> refs = new Dictionary<string, ColorGrade.Stats>();
        static PsImage Color_(PsImage src, Req r)
        {
            var s = r.S; var g = new GradeSettings { Enabled = true, Saturation = MiniJson.Num(s, "sat", 1), Contrast = MiniJson.Num(s, "con", 1), Temperature = MiniJson.Num(s, "tmp", 0), CurveM = Curve(MiniJson.Str(s, "cm")), CurveR = Curve(MiniJson.Str(s, "cr")), CurveG = Curve(MiniJson.Str(s, "cg")), CurveB = Curve(MiniJson.Str(s, "cb")), Aces = MiniJson.Num(s, "aces", 0) > 0 ? 1 : 0 };
            for (int i = 0; i < 4; i++) g.Wheels[i] = Arr(s, "w" + i, 4); g.Wheels[1] = g.Wheels[1].Select(v => -v).ToArray();      // up = lighter, towards a colour = more of it
            for (int i = 0; i < 6; i++) g.Hsl[i] = Arr(s, "h" + i, 3); string lut = MiniJson.Str(s, "lut"); if (!string.IsNullOrEmpty(lut)) { if (!File.Exists(lut)) throw new Exception("LUT not found: " + lut); g.Lut = lut; }
            string ppm = Path.Combine(r.Dir, "in.ppm"), match = null, err, rf = MiniJson.Str(s, "ref"); src.WritePpm(ppm);
            try
            {
                if (!string.IsNullOrEmpty(rf))
                {
                    ColorGrade.Stats t; lock (refs) refs.TryGetValue(rf, out t); if (t == null) { t = ColorGrade.Measure(rf, 0, 1, out err); if (t == null) throw new Exception("The reference picture could not be read. " + err); lock (refs) refs[rf] = t; }
                    var own = ColorGrade.Measure(ppm, 0, 1, out err); if (own == null) throw new Exception(err); match = ColorGrade.MatchLut(own, t, "ps", MiniJson.Num(s, "refk", 0.8));
                }
                string chain = ColorGrade.Chain(g, new Job { Path = ppm, Width = src.W, Height = src.H, Kind = MediaKind.Image }, match, out err); if (err != null) throw new Exception(err); if (chain == null) { var c = src.Same(); Buffer.BlockCopy(src.P, 0, c.P, 0, src.P.Length * 2); return c; }
                chain = NoYuv(chain); var o = PsImage.Read(ppm, chain, src.W, src.H, r.Cancel); o.A = src.A; return o;
            }
            finally { Drop(ppm); if (match != null) Drop(match); }
        }
        /// The studios end in YUV for the video encoders: a picture stays in RGB, 16-bit.
        static string NoYuv(string c) { int k = c.LastIndexOf(",scale=out_color_matrix="); return k > 0 ? c.Substring(0, k) : c; }
        static void Drop(string f) { try { File.Delete(f); } catch { } }

        // ------------------------------------------------------------------ HDR & Cinema Studio
        static PsImage Cinema_(PsImage src, Req r)
        {
            var d = r.S; var c = CinemaSettings.Parse(d); string mode = MiniJson.Str(d, "cmode") ?? "sdr"; bool hdr = mode == "pq" || mode == "hlg", hlg = mode == "hlg"; double peak = 1, gain = 1; int W = src.W, H = src.H;
            if (hdr)
            {
                // light of the picture (nits): the tone mapping keeps the highlights of this very picture
                var all = new List<float>(); int st = Math.Max(1, src.P.Length / 3 / 120000); for (int i = 0; i < src.P.Length / 3; i += st) { int m = Math.Max(src.P[i * 3], Math.Max(src.P[i * 3 + 1], src.P[i * 3 + 2])); all.Add((float)(hlg ? ColorGrade.HlgToNits(m / 65535.0) : ColorGrade.PqToNits(m / 65535.0))); }
                all.Sort(); double measured = all[(int)(all.Count * 0.9995)]; object given; if (d.TryGetValue("light", out given) && N(given) > 0) measured = N(given); peak = c.Adaptive ? Math.Max(220, Math.Min(10000, measured * 1.06)) : 1000; r.Light = measured; r.Note = "Brightest point of the picture: " + measured.ToString("0") + " nits";
            }
            // one 3D table computed in floating point, applied in 16-bit (tetrahedral interpolation), as in the video studio
            int n = hdr ? 49 : 41; var lut = new float[n * n * n * 3]; double q = 1.0 / (n - 1); FrameLab.Rows(n, (a, b) => { for (int R = a; R < b; R++) for (int G = 0; G < n; G++) for (int B = 0; B < n; B++) { var v = Cinema.Pixel(R * q, G * q, B * q, hlg, hdr, false, peak, 100, gain, c); int i = ((R * n + G) * n + B) * 3; lut[i] = (float)v[0]; lut[i + 1] = (float)v[1]; lut[i + 2] = (float)v[2]; } });
            float[] glow = c.Halation ? Halo(src, Math.Max(0.8, Math.Max(4, r.FullW / 160.0) * r.Zoom)) : null; float grain = new[] { 0f, 0.012f, 0.021f, 0.034f }[Math.Max(0, Math.Min(3, c.Grain))]; float[] tile = grain > 0 ? Tile(Math.Max(0.35, 0.75 * Math.Max(1, r.FullW / 2600.0) * r.Zoom)) : null; if (grain > 0) grain *= (float)Math.Max(0.3, Math.Min(1, r.Zoom * 1.6)); var o = src.Same();
            FrameLab.Rows(H, (a, b) =>
            {
                var v = new float[3];
                for (int y = a; y < b; y++) for (int x = 0; x < W; x++)
                    {
                        int i = (y * W + x) * 3; float R = src.P[i] / 65535f, G = src.P[i + 1] / 65535f, B = src.P[i + 2] / 65535f;
                        if (glow != null) { float e = glow[y * W + x]; R = R + 0.55f * ((1 - (1 - R) * (1 - Math.Min(1, e))) - R); G = G + 0.55f * ((1 - (1 - G) * (1 - Math.Min(1, e * 0.27f))) - G); }      // red-orange light around the highlights
                        Tetra(lut, n, R, G, B, v);
                        if (tile != null) { float Y = 0.2126f * v[0] + 0.7152f * v[1] + 0.0722f * v[2], g = tile[((y & 511) << 9) + (x & 511)] * grain * (0.35f + 2.6f * Y * (1 - Y)); v[0] += g; v[1] += g; v[2] += g; }
                        for (int k = 0; k < 3; k++) { float z = v[k] * 65535f + 0.5f; o.P[i + k] = (ushort)(z < 0 ? 0 : z > 65535 ? 65535 : z); }
                    }
            });
            return o;
        }
        static void Tetra(float[] t, int n, float r, float g, float b, float[] o)
        {
            r *= n - 1; g *= n - 1; b *= n - 1; int R = Math.Min(n - 2, (int)r), G = Math.Min(n - 2, (int)g), B = Math.Min(n - 2, (int)b); float x = r - R, y = g - G, z = b - B; int p = ((R * n + G) * n + B) * 3, dr = n * n * 3, dg = n * 3, db = 3, i1, i2; float w1, w2, w3;
            if (x > y) { if (y > z) { i1 = dr; i2 = dr + dg; w1 = x; w2 = y; w3 = z; } else if (x > z) { i1 = dr; i2 = dr + db; w1 = x; w2 = z; w3 = y; } else { i1 = db; i2 = db + dr; w1 = z; w2 = x; w3 = y; } }
            else { if (z > y) { i1 = db; i2 = db + dg; w1 = z; w2 = y; w3 = x; } else if (z > x) { i1 = dg; i2 = dg + db; w1 = y; w2 = z; w3 = x; } else { i1 = dg; i2 = dg + dr; w1 = y; w2 = x; w3 = z; } }
            int i3 = p + dr + dg + db; i1 += p; i2 += p; for (int k = 0; k < 3; k++) o[k] = t[p + k] * (1 - w1) + t[i1 + k] * (w1 - w2) + t[i2 + k] * (w2 - w3) + t[i3 + k] * w3;
        }
        static float[] Halo(PsImage s, double sigma)
        {
            var e = new float[s.W * s.H]; FrameLab.Rows(s.H, (a, b) => { for (int i = a * s.W; i < b * s.W; i++) e[i] = Math.Max(0, s.P[i * 3] / 65535f - 0.72f) * 2.2f; }); int rad = Math.Max(1, (int)Math.Round(sigma * 0.98)); for (int k = 0; k < 3; k++) e = FrameLab.Box(e, s.W, s.H, Math.Min(rad, Math.Max(1, Math.Min(s.W, s.H) / 2 - 1))); return e;
        }
        internal static float[] Tile(double sigma)
        {
            const int T = 512; var r = new Random(20261228); var t = new float[T * T]; for (int i = 0; i < t.Length; i++) t[i] = (float)(Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble())); int R = Math.Max(1, (int)Math.Ceiling(sigma * 2.5)); var g = new double[R + 1]; for (int i = 0; i <= R; i++) g[i] = Math.Exp(-i * i / (2 * sigma * sigma));
            for (int pass = 0; pass < 2; pass++) { var u = new float[t.Length]; int px = pass == 0 ? 1 : 0; var tt = t; FrameLab.Rows(T, (a, b) => { for (int y = a; y < b; y++) for (int x = 0; x < T; x++) { double s = 0; for (int d = -R; d <= R; d++) s += g[Math.Abs(d)] * tt[((y + d * (1 - px)) & 511) * T + ((x + d * px) & 511)]; u[y * T + x] = (float)s; } }); t = u; }
            double v2 = 0; foreach (var v in t) v2 += v * v; float n = (float)(1 / Math.Sqrt(v2 / t.Length)); for (int i = 0; i < t.Length; i++) t[i] *= n; return t;
        }

        // ------------------------------------------------------------------ Restoration Studio 3.0
        /// Eight of the ten engines work on a single picture. Anti-Flicker and Motion Repair compare several frames of a film: not offered.
        public static readonly string[] Still = { "film", "face", "chroma", "texture", "halo", "grain", "vhs", "dvd" };
        static PsImage Restore(PsImage src, Req r)
        {
            // the marks and the grain first (networks), then the engines on the clean picture
            var first = src; src = PsOld.Run(src, r.S, r); if (MiniJson.Num(r.S, "show", 0) > 0 && first != src) return src; string note0 = r.Note ?? "";
            var on = new Dictionary<string, double>(); object o0; if (r.S.TryGetValue("on", out o0) && o0 is Dictionary<string, object>) foreach (var kv in (Dictionary<string, object>)o0) if (Still.Contains(kv.Key)) on[kv.Key] = Math.Max(0, Math.Min(1, N(kv.Value)));
            Func<string, double> G = k => { double v; return on.TryGetValue(k, out v) ? v : 0; }; var o = src.Same(); Buffer.BlockCopy(src.P, 0, o.P, 0, src.P.Length * 2); if (on.All(k => k.Value <= 0) && MiniJson.Num(r.S, "noise", 0) <= 0) return o;
            string ppm = Path.Combine(r.Dir, "in.ppm"); src.WritePpm(ppm); int pw = src.W + src.W % 2, ph = src.H + src.H % 2, w = Math.Max(48, pw), h = Math.Max(48, ph); string pad = "pad=" + w + ":" + h + ":0:0,fillborders=right=" + Math.Min(w - src.W, src.W) + ":bottom=" + Math.Min(h - src.H, src.H) + ":mode=smear"; if (w == src.W && h == src.H) pad = null;
            try
            {
                double vhs = G("vhs"), dvd = G("dvd"), fi = G("film"), fc = G("face"), gr = G("grain"), ch = Math.Max(G("chroma"), Math.Max(vhs, dvd * 0.55)), tx = Math.Max(G("texture"), Math.Max(vhs * 0.45, dvd * 0.6)), ha = Math.Max(G("halo"), Math.Max(vhs * 0.7, dvd * 0.65)), dn = Math.Max(MiniJson.Num(r.S, "noise", 0), Math.Max(vhs * 0.8, dvd * 0.35));
                var pre = new List<string>(); if (dvd > 0) pre.Add("deblock=filter=" + (dvd > 0.7 ? "strong" : "weak") + ":block=8"); if (dn > 0) pre.Add("fftdnoiz=sigma=" + Fx.F(1 + 11 * dn) + ":amount=0.95:block=32:overlap=0.6"); r.Say("Reading the picture…", 0.05);
                var before = FrameLab.Grab(ppm, 0, 1, pad, w, h).FirstOrDefault(); if (before == null) throw new Exception("The picture could not be read."); var cur = before; if (pre.Count > 0) { cur = FrameLab.Grab(ppm, 0, 1, (pad == null ? "" : pad + ",") + "scale=" + w + ":" + h + ":flags=lanczos+accurate_rnd+full_chroma_int,format=yuv420p10le," + string.Join(",", pre.ToArray()), w, h).FirstOrDefault(); if (cur == null) throw new Exception("The picture could not be cleaned."); }
                var nodes = new List<LabNode>(); if (fi > 0 || vhs > 0) nodes.Add(new FilmRestoreNode(Math.Min(1, Math.Max(fi, vhs * 0.6)), fi > 0)); if (fi > 0) nodes.Add(new SpotNode(fi)); if (ch > 0) nodes.Add(new ChromaNode(Math.Min(1, ch), false)); Dictionary<int, LabFrame> tap = null; Restoration3.FaceTrack tr = null; if (fc > 0 && (tx > 0 || ha > 0 || fi > 0)) { tap = new Dictionary<int, LabFrame>(); tr = new Restoration3.FaceTrack(tap); nodes.Insert(0, tr); }
                if (tx > 0) nodes.Add(new TextureNode(Math.Min(1, tx), 0)); if (ha > 0) nodes.Add(new AntiHaloNode(Math.Min(1, ha))); if (tr != null) nodes.Add(new ProtectNode(tr.At, 0.25 + 0.35 * fc, tap)); var gn = gr > 0 ? new GrainNode(gr) : null; if (gn != null) nodes.Add(gn);
                var ctx = new LabContext { Src = new Job { Path = ppm, Width = w, Height = h }, W = w, H = h, Fps = 1, Duration = 1, Cancel = r.Cancel }; FrameLab.RefW = (int)Math.Max(48, Math.Min(1920, Math.Max(64, r.FullW)) * Math.Min(1, r.Zoom)); var says = new List<string>();
                try { int k = 0; foreach (var nd in nodes) { if (r.Cancel()) throw new OperationCanceledException(); r.Say(nd.Name + "…", 0.1 + 0.8 * k++ / nodes.Count); FrameLab.Still = before; nd.Prepare(ctx); FrameLab.Still = null; var win = new LabFrame[2 * nd.Radius + 1]; win[nd.Radius] = cur; var x = nd.Process(win); x.N = cur.N; cur = x; } }
                finally { FrameLab.Still = null; FrameLab.RefW = 0; }
                if (tr != null) says.Add(tr.Count == 0 ? "No face found" : tr.Count + (tr.Count == 1 ? " face protected" : " faces protected")); foreach (var sn in nodes.OfType<SpotNode>()) says.Add(sn.Count + " spots removed"); if (note0 != "") says.Insert(0, note0); r.Note = string.Join("  ·  ", says.ToArray());
                // only the difference made by the engines is added to the original pixels: what they did not touch keeps its full 16-bit quality
                Delta(src, before, cur, o); string fm = MiniJson.Str(r.S, "facemodel") ?? ""; if (fc > 0 && (fm == "gfpgan" || fm == "codeformer")) o = Faces(o, fm, fc, r); return o;
            }
            finally { Drop(ppm); }
        }
        static void Delta(PsImage src, LabFrame a, LabFrame b, PsImage o)
        {
            // limited range 10-bit to RGB (BT.601: the conversion FFmpeg used for this picture)
            const float K = 65535f / 876f, rv = 1.596027f / 1.164383f * K, gu = 0.391762f / 1.164383f * K, gv = 0.812968f / 1.164383f * K, bu = 2.017232f / 1.164383f * K; int cw = a.CW, chh = a.CH;
            FrameLab.Rows(src.H, (r0, r1) =>
            {
                for (int y = r0; y < r1; y++)
                {
                    float cy = Math.Max(0, y * 0.5f - 0.25f); int y0 = (int)cy, y1 = Math.Min(chh - 1, y0 + 1); cy -= y0;
                    for (int x = 0; x < src.W; x++)
                    {
                        float cx = x * 0.5f; int x0 = Math.Min(cw - 1, (int)cx), x1 = Math.Min(cw - 1, x0 + 1); cx -= x0; int p00 = y0 * cw + x0, p01 = y0 * cw + x1, p10 = y1 * cw + x0, p11 = y1 * cw + x1; float w00 = (1 - cx) * (1 - cy), w01 = cx * (1 - cy), w10 = (1 - cx) * cy, w11 = cx * cy;
                        float dU = (b.U[p00] - a.U[p00]) * w00 + (b.U[p01] - a.U[p01]) * w01 + (b.U[p10] - a.U[p10]) * w10 + (b.U[p11] - a.U[p11]) * w11, dV = (b.V[p00] - a.V[p00]) * w00 + (b.V[p01] - a.V[p01]) * w01 + (b.V[p10] - a.V[p10]) * w10 + (b.V[p11] - a.V[p11]) * w11, dY = (b.Y[y * a.W + x] - a.Y[y * a.W + x]) * K; int i = (y * src.W + x) * 3;
                        o.P[i] = U16(src.P[i] + dY + rv * dV); o.P[i + 1] = U16(src.P[i + 1] + dY - gu * dU - gv * dV); o.P[i + 2] = U16(src.P[i + 2] + dY + bu * dU);
                    }
                }
            });
        }
        static ushort U16(float v) { return (ushort)(v < 0 ? 0 : v > 65535 ? 65535 : v + 0.5f); }

        /// GFPGAN / CodeFormer with identity check, when the user has them in FFmpeg Forge.
        static PsImage Faces(PsImage s, string model, double k, Req r)
        {
            string miss = Restoration3.FaceMissing(model); if (miss != null) { r.Note += (r.Note == "" ? "" : "  ·  ") + miss + ": faces are protected, not rebuilt"; return s; }
            string a = Path.Combine(r.Dir, "face.ppm"), v = Path.Combine(r.Dir, "face.mkv"), f = Path.Combine(r.Dir, "faces.mkv"), err; s.WritePpm(a); r.Say("Rebuilding the faces…", 0.9);
            try
            {
                if (Fx.Run("-i " + Fx.Q(a) + " -vf \"scale=trunc(iw/2)*2:trunc(ih/2)*2\" " + AiRun.Lossless + " " + Fx.Q(v), 1, null, l => { }, r.Cancel, out err) != 0) throw new Exception(err); var rs = new R3Settings { FaceModel = model }; rs.On["face"] = k; int c = Restoration3.Faces(v, f, rs, p => r.Say("Rebuilding the faces…", 0.9 + p * 0.09), l => { }, r.Cancel, out err);
                if (r.Cancel()) throw new OperationCanceledException(); if (c != 0 || !File.Exists(f)) { r.Note += "  ·  the face model could not run: " + (err ?? "").Split('\n')[0]; return s; } var o = PsImage.Read(f, null, s.W, s.H, r.Cancel); o.A = s.A; return o;
            }
            finally { Drop(a); Drop(v); Drop(f); }
        }

        // ------------------------------------------------------------------ AI models (those of the Explorer menu, for pictures)
        public static string NotReady(string key)
        {
            if (SeedEngine.IsQuickKey(key)) { QuickConvert.InitSeed(); return SeedEngine.Ready ? null : "SeedVR2 is not installed yet (about 4 GB, then the model)."; } if (key == "rtxvsr") return Rtx.HasDriver ? null : "ForgeRTX.exe is missing in the FFmpeg Forge folder."; var m = AiUpscale.Find(key); return m == null ? null : AiUpscale.Missing(m);
        }
        /// What the engine can install by itself, after asking.
        public static bool CanInstall(string key)
        {
            if (!AppPaths.IsWindows) return false; if (SeedEngine.IsQuickKey(key)) return true; var m = AiUpscale.Find(key); if (m == null) return false; return m.Engine == "cq" || m.Engine == "kdsr" || m.Engine == "dvsr" || m.Engine == "vosr" || (m.Engine == "custom" && AiDenoise.Ready);
        }
        static readonly string[] Shaders = { "fxq", "fhq", "f4k", "fsr", "nis", "sgsr", "anime4k", "ewa", "lanczos", "spline", "bicubic", "nearest" };
        public static List<object> Models()
        {
            string t; var l = new List<object>(); foreach (var m in QuickConvert.ModelChoices("i:png16:1080", out t)) { string k = m.Key.Split(':')[3], miss = null; try { miss = NotReady(k); } catch (Exception e) { miss = e.Message; } l.Add(new Dictionary<string, object> { { "key", k }, { "name", QuickConvert.ModelShort(k) }, { "label", m.Value }, { "group", Shaders.Contains(k) ? "Scalers, no AI" : "AI models" }, { "missing", miss }, { "install", miss != null && CanInstall(k) }, { "only1080", k == "dvd1080" } }); }
            return l;
        }
        /// Size of the result for the whole document.
        public static void Target(string size, int w, int h, out int ow, out int oh)
        {
            double f = 1; int L = 0, S = 0; switch (size) { case "x2": f = 2; break; case "x3": f = 3; break; case "x4": f = 4; break; case "1080": L = 1920; S = 1080; break; case "1440": L = 2560; S = 1440; break; case "4k": L = 3840; S = 2160; break; case "8k": L = 7680; S = 4320; break; case "16k": L = 15360; S = 8640; break; }
            if (L > 0) { int bw = w >= h ? L : S, bh = w >= h ? S : L; f = Math.Min((double)bw / w, (double)bh / h); } ow = Math.Max(1, (int)Math.Round(w * f)); oh = Math.Max(1, (int)Math.Round(h * f));
        }
        public static PsHost Host;
        static PsImage Ai(PsImage src, Req r)
        {
            string key = MiniJson.Str(r.S, "model"), size = MiniJson.Str(r.S, "size") ?? "orig"; int fw = Math.Max(1, (int)MiniJson.Num(r.S, "fullw", src.W)), fh = Math.Max(1, (int)MiniJson.Num(r.S, "fullh", src.H)), tw, th; if (!QuickConvert.QuickModels.Contains(key)) throw new Exception("Choose a model."); Target(size, fw, fh, out tw, out th); int ow = Math.Max(16, (int)Math.Round(src.W * (double)tw / fw)), oh = Math.Max(16, (int)Math.Round(src.H * (double)th / fh)); bool deep = MiniJson.Num(r.S, "depth", 8) == 16;
            if (Math.Max(ow, oh) > 21504) throw new Exception("The result would be larger than 21504 pixels: choose a smaller size."); string id = "i:" + (deep ? "png16" : "png8") + ":" + (key == "dvd1080" ? "1080" : QuickConvert.CustomKeyOf(ow, oh)) + ":" + key; if (key == "dvd1080" && size != "1080") throw new Exception("Forge DVD 1080p gives 1080p only: choose the 1080p size."); if (QuickConvert.Find(id) == null) throw new Exception(QuickConvert.ModelShort(key) + " cannot make " + ow + " × " + oh + ". " + (SeedEngine.IsQuickKey(key) ? "Its largest width is 3840: choose a smaller size." : "Choose a smaller size."));
            string miss = NotReady(key); if (miss != null && MiniJson.Num(r.S, "install", 0) != 1) throw new Exception(miss); string ppm = Path.Combine(r.Dir, "in.ppm"), png = Path.Combine(r.Dir, "picture.png"), err; src.WritePpm(ppm);
            try
            {
                if (Fx.Run("-i " + Fx.Q(ppm) + " -frames:v 1 -update 1 -pix_fmt " + (deep ? "rgb48be" : "rgb24") + " " + Fx.Q(png), 1, null, l => { }, r.Cancel, out err) != 0) throw new Exception(err); Drop(ppm); string res = Host.Convert(id, png, r.Dir, r.Say, r.Cancel, out err); if (r.Cancel()) throw new OperationCanceledException(); if (res == null) throw new Exception(err ?? "The model stopped.");
                var j = Fx.Info(res); int rw = j.Width > 0 ? j.Width : ow, rh = j.Height > 0 ? j.Height : oh; if (Math.Abs(rw - ow) <= 2 && Math.Abs(rh - oh) <= 2) { rw = ow; rh = oh; } var o = PsImage.Read(res, null, rw, rh, r.Cancel); o.A = src.AlphaAt(rw, rh); Drop(res); return o;
            }
            finally { Drop(ppm); Drop(png); }
        }
    }

    /// Dust and small spots of one picture: small isolated marks on calm areas, brighter or darker than everything around them. The film
    /// engine finds them by comparing frames; a single picture has only its own surroundings, so marks on busy detail are left alone.
    public class SpotNode : LabNode
    {
        readonly double k; public int Count; public SpotNode(double strength) { k = strength; Name = "Film Restore"; }
        public override LabFrame Process(LabFrame[] win)
        {
            var c = win[0]; var o = c.Copy(); int w = c.W, h = c.H; double sc = Math.Min(1, FrameLab.Ref(w) / 1100.0); float T0 = (float)(130 - 55 * k), calm = (float)(50 + 130 * k); var s = FrameLab.F(c.Y);
            // small marks first, then larger ones on what is left
            foreach (int r in new[] { 3.0, 5.0, 4 + 7 * k }.Select(v => Math.Max(2, (int)Math.Round(v * sc))).Distinct().OrderBy(v => v)) for (int sign = 0; sign < 2; sign++)
            {
                // closing (dark marks) or opening (bright marks) by a square of radius r
                bool dark = sign == 0; var f = Ext(Ext(s, w, h, r, dark), w, h, r, !dark); var seen = new bool[w * h]; var smp = new List<float>(); for (int i = 0; i < s.Length; i += 97) smp.Add(Math.Abs(f[i] - s[i])); smp.Sort(); float T = Math.Max(T0, 2.6f * smp[smp.Count / 2]);      // above the grain of the picture
                int maxA = (2 * r + 1) * (2 * r + 1); var st = new Stack<int>(); var comp = new List<int>(); var ring = new List<float>();
                for (int i0 = 0; i0 < s.Length; i0++)
                {
                    if (seen[i0] || Math.Abs(f[i0] - s[i0]) < T) continue; comp.Clear(); st.Push(i0); seen[i0] = true; int x0 = w, x1 = 0, y0 = h, y1 = 0;
                    while (st.Count > 0) { int i = st.Pop(), x = i % w, y = i / w; if (comp.Count <= maxA) comp.Add(i); x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); for (int d = 0; d < 4; d++) { int xx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), yy = y + (d == 2 ? 1 : d == 3 ? -1 : 0); if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue; int q = yy * w + xx; if (!seen[q] && Math.Abs(f[q] - s[q]) >= T * 0.6f) { seen[q] = true; st.Push(q); } } }
                    if (comp.Count > maxA || x1 - x0 > 2 * r || y1 - y0 > 2 * r) continue;
                    // the frame around the mark must be calm: no edge, no texture
                    int m = Math.Max(4, r / 2 + 2), n = 0; double sum = 0; ring.Clear(); for (int y = Math.Max(0, y0 - m); y <= Math.Min(h - 1, y1 + m); y++) for (int x = Math.Max(0, x0 - m); x <= Math.Min(w - 1, x1 + m); x++) { if (x >= x0 - 1 && x <= x1 + 1 && y >= y0 - 1 && y <= y1 + 1) continue; float v = s[y * w + x]; ring.Add(v); sum += v; n++; }
                    // calm: 80 % of the frame in a narrow range (noise and one other speck are allowed); the mark must stand out of the noise too
                    if (n < 8) continue; ring.Sort(); float range = ring[n * 9 / 10] - ring[n / 10]; if (range > calm) continue; double own = 0; foreach (int i in comp) own += s[i]; own = own / comp.Count - ring[n / 2]; if ((dark ? -own : own) < Math.Max(T * 0.8, range * 1.15)) continue; Count++;
                    for (int y = Math.Max(0, y0 - 1); y <= Math.Min(h - 1, y1 + 1); y++) for (int x = Math.Max(0, x0 - 1); x <= Math.Min(w - 1, x1 + 1); x++) { int i = y * w + x; float v = Fill(s, w, h, x, y, x0 - 2, y0 - 2, x1 + 2, y1 + 2); o.Y[i] = FrameLab.U10(v); }
                    for (int y = Math.Max(0, y0 - 1); y <= Math.Min(h - 1, y1 + 1); y++) for (int x = Math.Max(0, x0 - 1); x <= Math.Min(w - 1, x1 + 1); x++) s[y * w + x] = o.Y[y * w + x];
                    int cw = c.CW; for (int y = Math.Max(0, y0 / 2 - 1); y <= Math.Min(c.CH - 1, y1 / 2 + 1); y++) for (int x = Math.Max(0, x0 / 2 - 1); x <= Math.Min(cw - 1, x1 / 2 + 1); x++) { int a = Math.Max(0, x0 / 2 - 2), b = Math.Min(cw - 1, x1 / 2 + 2); o.U[y * cw + x] = (ushort)((c.U[y * cw + a] + c.U[y * cw + b] + 1) >> 1); o.V[y * cw + x] = (ushort)((c.V[y * cw + a] + c.V[y * cw + b] + 1) >> 1); }
                }
            }
            return o;
        }
        /// Value rebuilt from the four sides of the box, nearest side first.
        static float Fill(float[] s, int w, int h, int x, int y, int x0, int y0, int x1, int y1)
        {
            x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(w - 1, x1); y1 = Math.Min(h - 1, y1); float a = 1f / (x - x0 + 1), b = 1f / (x1 - x + 1), c = 1f / (y - y0 + 1), d = 1f / (y1 - y + 1); return (s[y * w + x0] * a + s[y * w + x1] * b + s[y0 * w + x] * c + s[y1 * w + x] * d) / (a + b + c + d);
        }
        static float[] Ext(float[] s, int w, int h, int r, bool max)
        {
            var t = new float[s.Length]; var d = new float[s.Length];
            FrameLab.Rows(h, (a, b) => { for (int y = a; y < b; y++) for (int x = 0; x < w; x++) { float v = s[y * w + x]; for (int q = Math.Max(0, x - r); q <= Math.Min(w - 1, x + r); q++) { float z = s[y * w + q]; if (max ? z > v : z < v) v = z; } t[y * w + x] = v; } });
            FrameLab.Rows(h, (a, b) => { for (int y = a; y < b; y++) for (int x = 0; x < w; x++) { float v = t[y * w + x]; for (int q = Math.Max(0, y - r); q <= Math.Min(h - 1, y + r); q++) { float z = t[q * w + x]; if (max ? z > v : z < v) v = z; } d[y * w + x] = v; } });
            return d;
        }
    }
}
