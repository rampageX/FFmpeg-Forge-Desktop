using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace FFmpegForge
{
    /// Client of photoshop\ForgeNet: the networks of the Photoshop filter, on the graphics card (DirectML) or the processor. No Python.
    public static class PsNet
    {
        public class In { public int[] Dim; public float[] V; public In(float[] v, params int[] d) { V = v; Dim = d; } }
        static readonly object gate = new object(); static Process p; static string last = ""; public static string Device = "";
        public static string Dir { get { return Path.Combine(AppPaths.AppDir, "photoshop"); } } static string Exe { get { return Path.Combine(Dir, AppPaths.ExeName("ForgeNet")); } }
        public static string Missing(params string[] nets) { foreach (var f in new[] { Exe }.Concat(nets.Select(n => Path.Combine(Dir, n + ".onnx")))) if (!File.Exists(f)) return "The file " + f + " is missing: run ForgePhotoshop.exe from the archive of the filter again."; return null; }
        static byte[] I(params int[] v) { var b = new byte[v.Length * 4]; Buffer.BlockCopy(v, 0, b, 0, b.Length); return b; }
        static void Full(Stream s, byte[] b) { int g = 0; while (g < b.Length) { int n = s.Read(b, g, Math.Min(b.Length - g, 1 << 20)); if (n <= 0) throw new IOException("The network program stopped. " + last); g += n; } }
        public static float[] Run(string net, params In[] q)
        {
            lock (gate)
            {
                try
                {
                    if (p == null || p.HasExited) { p = Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Dir }); p.ErrorDataReceived += (s, e) => { if (e.Data == null) return; if (e.Data.StartsWith("[ForgeNet] ")) { int k = e.Data.IndexOf(' ', 11); if (k > 0) Device = e.Data.Substring(k + 1); } else last = e.Data; }; p.BeginErrorReadLine(); }
                    var o = p.StandardInput.BaseStream; var m = Encoding.ASCII.GetBytes("FN01"); o.Write(m, 0, 4); var n = Encoding.ASCII.GetBytes(net); o.Write(I(n.Length), 0, 4); o.Write(n, 0, n.Length); o.Write(I(q.Length), 0, 4); foreach (var x in q) { o.Write(I(x.Dim.Length), 0, 4); var d = I(x.Dim); o.Write(d, 0, d.Length); var b = new byte[x.V.Length * 4]; Buffer.BlockCopy(x.V, 0, b, 0, b.Length); o.Write(b, 0, b.Length); } o.Flush();
                    var r = p.StandardOutput.BaseStream; var h = new byte[8]; Full(r, h); int st = BitConverter.ToInt32(h, 0), c = BitConverter.ToInt32(h, 4); if (st != 0) { var e = new byte[c]; Full(r, e); throw new Exception(Encoding.UTF8.GetString(e)); } var dm = new byte[c * 4]; Full(r, dm); long t = 1; for (int i = 0; i < c; i++) t *= BitConverter.ToInt32(dm, i * 4); var vb = new byte[t * 4]; Full(r, vb); var v = new float[t]; Buffer.BlockCopy(vb, 0, v, 0, vb.Length); return v;
                }
                catch (IOException) { Close(); throw; }
            }
        }
        public static void Close() { lock (gate) { if (p != null) try { if (!p.HasExited) p.Kill(); } catch { } p = null; } }
    }

    /// Restoration of old photographs: what a retoucher does by hand. Dust, hairs, fibres, scratches and cracks are found by two networks (Microsoft
    /// "Bringing Old Photos Back to Life", MIT, and a small one trained for FFmpeg Forge), the picture under them is rebuilt by LaMa (Apache-2.0),
    /// the grain is taken away by SCUNet (Apache-2.0). Only what is damaged is replaced.
    public static class PsOld
    {
        public static readonly string[] Nets = { "cracks", "dust", "faces", "lama", "scunet" }; const int T = 512;

        // ------------------------------------------------------------------ planes 0..1
        public class Pic { public int W, H; public float[] R, G, B; public Pic(int w, int h) { W = w; H = h; R = new float[w * h]; G = new float[w * h]; B = new float[w * h]; } public float[] C(int i) { return i == 0 ? R : i == 1 ? G : B; } public Pic Copy() { var o = new Pic(W, H); for (int c = 0; c < 3; c++) Buffer.BlockCopy(C(c), 0, o.C(c), 0, R.Length * 4); return o; } }
        public static Pic From(PsImage s) { var o = new Pic(s.W, s.H); FrameLab.Rows(s.H, (a, b) => { for (int i = a * s.W; i < b * s.W; i++) { o.R[i] = s.P[i * 3] / 65535f; o.G[i] = s.P[i * 3 + 1] / 65535f; o.B[i] = s.P[i * 3 + 2] / 65535f; } }); return o; }
        static ushort U(float v) { v = v * 65535f + 0.5f; return (ushort)(v < 0 ? 0 : v > 65535 ? 65535 : v); }
        static float[] Gray(Pic s) { var g = new float[s.W * s.H]; FrameLab.Rows(s.H, (a, b) => { for (int i = a * s.W; i < b * s.W; i++) g[i] = 0.299f * s.R[i] + 0.587f * s.G[i] + 0.114f * s.B[i]; }); return g; }
        static float[] Half(float[] s, int w, int h, out int w2, out int h2) { int ww = Math.Max(1, w / 2), hh = Math.Max(1, h / 2); var d = new float[ww * hh]; FrameLab.Rows(hh, (a, b) => { for (int y = a; y < b; y++) for (int x = 0; x < ww; x++) { int i = Math.Min(h - 1, y * 2) * w + Math.Min(w - 1, x * 2), j = x * 2 + 1 < w ? 1 : 0, k = y * 2 + 1 < h ? w : 0; d[y * ww + x] = (s[i] + s[i + j] + s[i + k] + s[i + j + k]) * 0.25f; } }); w2 = ww; h2 = hh; return d; }
        /// Bilinear sampling of a small plane at the size w x h.
        static float[] Up(float[] s, int sw, int sh, int w, int h)
        {
            var d = new float[w * h]; FrameLab.Rows(h, (a, b) => { for (int y = a; y < b; y++) { float fy = Math.Max(0, Math.Min(sh - 1, (y + 0.5f) * sh / h - 0.5f)); int y0 = (int)fy, y1 = Math.Min(sh - 1, y0 + 1); fy -= y0; for (int x = 0; x < w; x++) { float fx = Math.Max(0, Math.Min(sw - 1, (x + 0.5f) * sw / w - 0.5f)); int x0 = (int)fx, x1 = Math.Min(sw - 1, x0 + 1); fx -= x0; d[y * w + x] = (s[y0 * sw + x0] * (1 - fx) + s[y0 * sw + x1] * fx) * (1 - fy) + (s[y1 * sw + x0] * (1 - fx) + s[y1 * sw + x1] * fx) * fy; } } }); return d;
        }
        /// Positions of tiles of size t that cover n pixels with an overlap.
        static List<int> Cut(int n, int t, int ov) { var l = new List<int>(); if (n <= t) { l.Add(0); return l; } int k = (int)Math.Ceiling((n - ov) / (double)(t - ov)); for (int i = 0; i < k; i++) l.Add((int)((long)(n - t) * i / (k - 1))); return l; }
        static int Mir(int v, int n) { if (n == 1) return 0; int p = 2 * (n - 1); v = ((v % p) + p) % p; return v < n ? v : p - v; }
        static float Ramp(int i, int t, int ov, bool first, bool last) { float w = 1; if (!first) w = Math.Min(w, (i + 0.5f) / ov); if (!last) w = Math.Min(w, (t - i - 0.5f) / ov); return Math.Max(1e-3f, w); }

        // ------------------------------------------------------------------ where the damage is: one map for the whole picture
        public class Map { public PsImage Of; public byte[] P; public int W, H; }
        static Map map; static readonly object mapGate = new object();
        public static Map Analyse(PsImage whole, Action<string, double> say, Func<bool> cancel)
        {
            lock (mapGate)
            {
                if (map != null && map.Of == whole) return map; string miss = PsNet.Missing(Nets); if (miss != null) throw new Exception(miss); int w = whole.W, h = whole.H; var g = Gray(From(whole)); var best = new float[w * h];
                var lv = new List<Tuple<float[], int, int>>(); { var c = g; int cw = w, ch = h; while (true) { lv.Add(Tuple.Create(c, cw, ch)); if (Math.Min(cw, ch) < 380 || Math.Max(cw, ch) < 700) break; int nw, nh; c = Half(c, cw, ch, out nw, out nh); cw = nw; ch = nh; } }
                int total = 0, done = 0; foreach (var l in lv) { int k = Cut(l.Item2, T, 48).Count * Cut(l.Item3, T, 48).Count; total += k * (Math.Max(l.Item2, l.Item3) <= 2300 || l == lv[lv.Count - 1] ? 2 : 1); }
                foreach (var l in lv)
                {
                    int cw = l.Item2, ch = l.Item3; var acc = new float[cw * ch]; bool big = Math.Max(cw, ch) > 2300 && l != lv[lv.Count - 1]; var xs = Cut(cw, T, 48); var ys = Cut(ch, T, 48);
                    foreach (string net in big ? new[] { "dust" } : new[] { "dust", "cracks" }) foreach (int ty in ys) foreach (int tx in xs)
                            {
                                if (cancel()) throw new OperationCanceledException(); var q = new float[T * T]; for (int y = 0; y < T; y++) for (int x = 0; x < T; x++) q[y * T + x] = l.Item1[Mir(ty + y, ch) * cw + Mir(tx + x, cw)] * 2 - 1;
                                say("Looking for dust, hairs and scratches…", (double)done++ / total); var r = PsNet.Run(net, new PsNet.In(q, 1, 1, T, T));
                                // the border of a tile is judged by its neighbour
                                for (int y = 0; y < Math.Min(T, ch); y++) for (int x = 0; x < Math.Min(T, cw); x++) { if ((tx > 0 && x < 16) || (ty > 0 && y < 16) || (tx + T < cw && x >= T - 16) || (ty + T < ch && y >= T - 16)) continue; int i = (ty + y) * cw + tx + x; float v = r[y * T + x]; if (v > acc[i]) acc[i] = v; }
                            }
                    if (cw != w || ch != h) acc = Up(acc, cw, ch, w, h); for (int i = 0; i < best.Length; i++) if (acc[i] > best[i]) best[i] = acc[i];
                }
                var m = new Map { Of = whole, W = w, H = h, P = new byte[w * h] }; for (int i = 0; i < best.Length; i++) m.P[i] = (byte)((int)(best[i] * 255 + 0.5f) & 254); say("Protecting the faces…", 0.99); Faces(whole, m, cancel); map = m; return m;
            }
        }
        /// Eyes and mouths look like small marks: there, only a strong setting (or the brush) takes something away. YuNet (S. Yu, BSD-3-Clause).
        static void Faces(PsImage w, Map m, Func<bool> cancel)
        {
            const int N = 640; int big = Math.Max(w.W, w.H); foreach (int n in big > 1000 ? new[] { 1, 2 } : new[] { 1 })
            {
                // the whole picture, then four overlapping parts for the small faces of a group
                int tw = n == 1 ? w.W : w.W * 3 / 5, th = n == 1 ? w.H : w.H * 3 / 5; for (int a = 0; a < n * n; a++)
                {
                    if (cancel()) throw new OperationCanceledException(); int ox = a % n * (w.W - tw), oy = a / n * (w.H - th); double z = Math.Min(1.5, (double)N / Math.Max(tw, th)); int iw = Math.Min(N, Math.Max(1, (int)(tw * z))), ih = Math.Min(N, Math.Max(1, (int)(th * z))); var im = w.Part(ox, oy, tw, th, iw, ih); var q = new float[3 * N * N];
                    for (int y = 0; y < ih; y++) for (int x = 0; x < iw; x++) for (int c = 0; c < 3; c++) q[(2 - c) * N * N + y * N + x] = im.P[(y * iw + x) * 3 + c] / 257f; var f = PsNet.Run("faces", new PsNet.In(q, 1, 3, N, N)); int at = 0;
                    foreach (int s in new[] { 8, 16, 32 }) for (int i = 0; i < N / s * (N / s); i++, at++)
                        {
                            int o = at * 16; if (Math.Sqrt(Math.Max(0, f[o] * f[o + 1])) < 0.6) continue; int gx = i % (N / s), gy = i / (N / s); var p = new double[10]; for (int j = 0; j < 5; j++) { p[j * 2] = ox + (f[o + 6 + j * 2] + gx) * s / z; p[j * 2 + 1] = oy + (f[o + 7 + j * 2] + gy) * s / z; }
                            double d = Math.Sqrt((p[0] - p[2]) * (p[0] - p[2]) + (p[1] - p[3]) * (p[1] - p[3])), t = Math.Atan2(p[3] - p[1], p[2] - p[0]); if (d < 3) d = Math.Abs(p[7] - p[1]) * 0.5; Weak(m, p[0], p[1], d * 0.32, d * 0.18, t); Weak(m, p[2], p[3], d * 0.32, d * 0.18, t); Weak(m, (p[6] + p[8]) / 2, (p[7] + p[9]) / 2, d * 0.45, d * 0.2, t);
                        }
                }
            }
            for (int i = 0; i < m.P.Length; i++) if ((m.P[i] & 1) == 1) m.P[i] = (byte)(m.P[i] * 0.5f);
        }
        /// The lowest bit of the map is set in the ellipse (several boxes give the same face).
        static void Weak(Map m, double cx, double cy, double rx, double ry, double t) { double c = Math.Cos(t), s = Math.Sin(t), r = Math.Max(rx, ry); for (int y = (int)Math.Max(0, cy - r); y <= Math.Min(m.H - 1, cy + r); y++) for (int x = (int)Math.Max(0, cx - r); x <= Math.Min(m.W - 1, cx + r); x++) { double u = ((x - cx) * c + (y - cy) * s) / rx, v = (-(x - cx) * s + (y - cy) * c) / ry; if (u * u + v * v <= 1) m.P[y * m.W + x] |= 1; } }
        /// The marks to remove in the rectangle, at the size w x h. k: 0..1, how much is taken.
        static bool[] Mask(Map m, Rectangle r, int w, int h, double k)
        {
            var o = new bool[w * h]; int th = (int)(255 * (0.86 - 0.7 * k)); bool one = r.Width == w && r.Height == h;
            FrameLab.Rows(h, (a, b) => { for (int y = a; y < b; y++) for (int x = 0; x < w; x++) { if (one) { o[y * w + x] = m.P[(r.Y + y) * m.W + r.X + x] > th; continue; } int ya = r.Y + (int)((long)y * r.Height / h), yb = Math.Max(ya + 1, r.Y + (int)((long)(y + 1) * r.Height / h)), xa = r.X + (int)((long)x * r.Width / w), xb = Math.Max(xa + 1, r.X + (int)((long)(x + 1) * r.Width / w)); int mx = 0; for (int yy = ya; yy < yb; yy++) for (int xx = xa; xx < xb; xx++) mx = Math.Max(mx, m.P[yy * m.W + xx]); o[y * w + x] = mx > th; } });
            int g = one ? 2 + (int)Math.Round(Math.Max(m.W, m.H) / 2200.0) : 1; return Grow(o, w, h, g);
        }
        /// The strokes of the user, "kind radius x y x y…;…" in pixels of the whole picture: 1 removes, 2 protects.
        static void Hand(bool[] o, string marks, Rectangle r, int w, int h)
        {
            double kx = (double)w / r.Width, ky = (double)h / r.Height; foreach (var one in marks.Split(';'))
            {
                var v = one.Split(' ').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray(); if (v.Length < 4) continue; bool on = v[0] < 1.5f; double rd = Math.Max(0.7, v[1] * kx), px = (v[2] - r.X) * kx, py = (v[3] - r.Y) * ky;
                for (int i = 2; i + 1 < v.Length; i += 2) { double qx = (v[i] - r.X) * kx, qy = (v[i + 1] - r.Y) * ky, dx = qx - px, dy = qy - py, l2 = dx * dx + dy * dy; int y0 = (int)Math.Max(0, Math.Min(py, qy) - rd), y1 = (int)Math.Min(h - 1, Math.Max(py, qy) + rd), x0 = (int)Math.Max(0, Math.Min(px, qx) - rd), x1 = (int)Math.Min(w - 1, Math.Max(px, qx) + rd); for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) { double t = l2 <= 0 ? 0 : Math.Max(0, Math.Min(1, ((x + 0.5 - px) * dx + (y + 0.5 - py) * dy) / l2)), ex = px + t * dx - x - 0.5, ey = py + t * dy - y - 0.5; if (ex * ex + ey * ey <= rd * rd) o[y * w + x] = on; } px = qx; py = qy; }
            }
        }
        static bool[] Grow(bool[] s, int w, int h, int r) { var t = new bool[s.Length]; var d = new bool[s.Length]; FrameLab.Rows(h, (a, b) => { for (int y = a; y < b; y++) { int last = -9999; for (int x = 0; x < w; x++) { if (s[y * w + x]) last = x; if (x - last <= r) t[y * w + x] = true; } last = 99999; for (int x = w - 1; x >= 0; x--) { if (s[y * w + x]) last = x; if (last - x <= r) t[y * w + x] = true; } } }); FrameLab.Rows(w, (a, b) => { for (int x = a; x < b; x++) { int last = -9999; for (int y = 0; y < h; y++) { if (t[y * w + x]) last = y; if (y - last <= r) d[y * w + x] = true; } last = 99999; for (int y = h - 1; y >= 0; y--) { if (t[y * w + x]) last = y; if (last - y <= r) d[y * w + x] = true; } } }); return d; }

        /// The picture rebuilt under the marks, tile after tile: a tile sees what the previous ones have already repaired.
        static void Fill(Pic s, bool[] mask, Action<string, double> say, Func<bool> cancel, double p0, double p1)
        {
            int w = s.W, h = s.H, C = 320, pad = (T - C) / 2; var todo = new List<Point>(); for (int y = 0; y < h; y += C) for (int x = 0; x < w; x += C) { bool any = false; for (int yy = y; yy < Math.Min(h, y + C) && !any; yy++) for (int xx = x; xx < Math.Min(w, x + C); xx++) if (mask[yy * w + xx]) { any = true; break; } if (any) todo.Add(new Point(x, y)); }
            var soft = new float[w * h]; for (int i = 0; i < soft.Length; i++) soft[i] = mask[i] ? 1 : 0; var fe = FrameLab.Box(soft, w, h, 1); var left = (bool[])mask.Clone(); int n = 0;
            foreach (var t in todo)
            {
                if (cancel()) throw new OperationCanceledException(); say("Rebuilding the picture under the marks…", p0 + (p1 - p0) * n++ / todo.Count); int ox = w <= T ? 0 : Math.Max(0, Math.Min(w - T, t.X - pad)), oy = h <= T ? 0 : Math.Max(0, Math.Min(h - T, t.Y - pad)); var im = new float[3 * T * T]; var mk = new float[T * T];
                for (int y = 0; y < T; y++) for (int x = 0; x < T; x++) { int i = Mir(oy + y, h) * w + Mir(ox + x, w), j = y * T + x; im[j] = s.R[i]; im[T * T + j] = s.G[i]; im[2 * T * T + j] = s.B[i]; mk[j] = left[i] ? 1 : 0; }
                var r = PsNet.Run("lama", new PsNet.In(im, 1, 3, T, T), new PsNet.In(mk, 1, 1, T, T));
                for (int y = t.Y; y < Math.Min(h, t.Y + C); y++) for (int x = t.X; x < Math.Min(w, t.X + C); x++) { int i = y * w + x; float a = mask[i] ? 1 : fe[i]; if (a <= 0) continue; int j = (y - oy) * T + x - ox; s.R[i] += (r[j] - s.R[i]) * a; s.G[i] += (r[T * T + j] - s.G[i]) * a; s.B[i] += (r[2 * T * T + j] - s.B[i]) * a; left[i] = false; }
            }
        }

        /// The picture without its grain. Grain of a large scan is several pixels wide: it is also removed at half and quarter size.
        static Pic Clean(Pic s, double scan, Action<string, double> say, Func<bool> cancel, double p0, double p1)
        {
            int levels = scan > 4200 ? 3 : scan > 2100 ? 2 : 1; while (levels > 1 && Math.Min(s.W, s.H) >> (levels - 1) < 128) levels--; double c = 0; for (int i = 0; i < levels; i++) c += Math.Pow(0.25, i); var o = One(s, say, cancel, p0, p0 + (p1 - p0) / c); double at = p0 + (p1 - p0) / c; var low = o;
            var st = new List<Pic>(); for (int l = 1; l < levels; l++) { int w2 = 0, h2 = 0; var d = new Pic(Math.Max(1, low.W / 2), Math.Max(1, low.H / 2)); for (int k = 0; k < 3; k++) { var q = Half(low.C(k), low.W, low.H, out w2, out h2); Buffer.BlockCopy(q, 0, d.C(k), 0, q.Length * 4); } double pn = at + (p1 - p0) / c * Math.Pow(0.25, l); var e = One(d, say, cancel, at, pn); at = pn; for (int k = 0; k < 3; k++) { var df = new float[w2 * h2]; var A = e.C(k); var B = d.C(k); for (int i = 0; i < df.Length; i++) df[i] = A[i] - B[i]; var u = Up(df, w2, h2, s.W, s.H); var O = o.C(k); for (int i = 0; i < O.Length; i++) O[i] += u[i]; } low = e; }
            return o;
        }
        static Pic One(Pic s, Action<string, double> say, Func<bool> cancel, double p0, double p1)
        {
            const int N = 256, ov = 32; int w = s.W, h = s.H; var xs = Cut(w, N, ov); var ys = Cut(h, N, ov); var o = new Pic(w, h); var wt = new float[w * h]; int n = 0;
            for (int a = 0; a < ys.Count; a++) for (int b = 0; b < xs.Count; b++)
                {
                    if (cancel()) throw new OperationCanceledException(); say("Removing the grain…", p0 + (p1 - p0) * n++ / (xs.Count * ys.Count)); int ox = xs[b], oy = ys[a]; var im = new float[3 * N * N]; for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) { int i = Mir(oy + y, h) * w + Mir(ox + x, w), j = y * N + x; im[j] = s.R[i]; im[N * N + j] = s.G[i]; im[2 * N * N + j] = s.B[i]; }
                    var r = PsNet.Run("scunet", new PsNet.In(im, 1, 3, N, N)); for (int y = 0; y < Math.Min(N, h); y++) { float wy = Ramp(y, N, ov, a == 0, a == ys.Count - 1); for (int x = 0; x < Math.Min(N, w); x++) { float q = wy * Ramp(x, N, ov, b == 0, b == xs.Count - 1); int i = (oy + y) * w + ox + x, j = y * N + x; o.R[i] += r[j] * q; o.G[i] += r[N * N + j] * q; o.B[i] += r[2 * N * N + j] * q; wt[i] += q; } }
                }
            for (int i = 0; i < wt.Length; i++) { o.R[i] /= wt[i]; o.G[i] /= wt[i]; o.B[i] /= wt[i]; } return o;
        }

        /// Faded print: black, white and balance of each colour brought back, measured on the whole picture.
        static double[] fadeOf; static PsImage fadeFor;
        static double[] Fade(PsImage w)
        {
            if (fadeFor == w && fadeOf != null) return fadeOf; var o = new double[6]; int x0 = w.W / 25, y0 = w.H / 25, st = Math.Max(1, (int)Math.Sqrt((double)w.W * w.H / 200000)); for (int c = 0; c < 3; c++) { var l = new List<ushort>(); for (int y = y0; y < w.H - y0; y += st) for (int x = x0; x < w.W - x0; x += st) l.Add(w.P[(y * w.W + x) * 3 + c]); l.Sort(); o[c * 2] = l[l.Count / 200] / 65535.0; o[c * 2 + 1] = l[l.Count - 1 - l.Count / 200] / 65535.0; } fadeOf = o; fadeFor = w; return o;
        }

        // ------------------------------------------------------------------ the whole treatment
        class Memo { public PsImage Src; public double K; public string Marks; public Pic Filled, Clean; public bool[] Mask; }
        static Memo memo;
        /// s: clean, grain, fade 0..1; show: the marks found, in red.
        public static PsImage Run(PsImage src, Dictionary<string, object> s, PsStudio.Req r)
        {
            double k = MiniJson.Num(s, "clean", 0), gr = MiniJson.Num(s, "grainoff", 0), fd = MiniJson.Num(s, "fade", 0); bool show = MiniJson.Num(s, "show", 0) > 0; string marks = MiniJson.Str(s, "marks") ?? ""; if (k <= 0 && gr <= 0 && fd <= 0 && marks == "") return src; var whole = r.Whole ?? src; var part = r.Whole == null ? new Rectangle(0, 0, src.W, src.H) : r.Part;
            // a detail is computed with the picture around it, so that it is the same as in the final result
            var full = src; int mx = 0, my = 0; var area = part; if (r.Whole != null && part.Width == src.W && part.Height == src.H && (part.Width < whole.W || part.Height < whole.H)) { int x0 = Math.Max(0, part.X - 64), y0 = Math.Max(0, part.Y - 64), x1 = Math.Min(whole.W, part.Right + 64), y1 = Math.Min(whole.H, part.Bottom + 64); area = Rectangle.FromLTRB(x0, y0, x1, y1); mx = part.X - x0; my = part.Y - y0; }
            var m = memo; if (m == null || m.Src != src || m.K != k || m.Marks != marks) { m = new Memo { Src = src, K = k, Marks = marks }; if (area != part) full = whole.Part(area.X, area.Y, area.Width, area.Height, area.Width, area.Height); m.Filled = From(full); if (k > 0 || marks != "") { bool have = k <= 0 || map != null && map.Of == whole; double a = have ? 0 : 0.3; string miss = PsNet.Missing(Nets); if (miss != null) throw new Exception(miss); m.Mask = k > 0 ? Mask(Analyse(whole, (t, p) => r.Say(t, p * 0.3), r.Close), area, full.W, full.H, k) : new bool[full.W * full.H]; if (marks != "") Hand(m.Mask, marks, area, full.W, full.H); if (!show) Fill(m.Filled, m.Mask, r.Say, r.Cancel, a, gr > 0 ? a + 0.3 : 0.98); } if (!show) memo = m; }
            int w = m.Filled.W, h = m.Filled.H; Pic o;
            if (show) { o = From(area != part ? whole.Part(area.X, area.Y, area.Width, area.Height, area.Width, area.Height) : src); if (m.Mask != null) for (int i = 0; i < m.Mask.Length; i++) if (m.Mask[i]) { o.R[i] = 1; o.G[i] *= 0.15f; o.B[i] *= 0.1f; } r.Note = "In red: what will be removed"; }
            else
            {
                if (gr > 0 && m.Clean == null) m.Clean = Clean(m.Filled, Math.Max(whole.W, whole.H) * Math.Min(1, r.Zoom), r.Say, r.Cancel, 0.6, 0.98); o = m.Filled.Copy(); if (gr > 0) for (int c = 0; c < 3; c++) { var a = o.C(c); var b = m.Clean.C(c); float q = (float)gr; for (int i = 0; i < a.Length; i++) a[i] += (b[i] - a[i]) * q; }
                if (gr < 1 && m.Mask != null && gr >= 0) Regrain(o, src, m, area == part, 1 - gr);
            }
            if (fd > 0 && !show) { var f = Fade(whole); double lo = (f[0] + f[2] + f[4]) / 3, hi = (f[1] + f[3] + f[5]) / 3; for (int c = 0; c < 3; c++) { double b = f[c * 2], e = f[c * 2 + 1], g = 1 / Math.Max(0.15, e - b); var a = o.C(c); float q = (float)fd, bb = (float)b, gg = (float)g; FrameLab.Rows(h, (y0, y1) => { for (int i = y0 * w; i < y1 * w; i++) { float v = (a[i] - bb) * gg; v = v < 0 ? 0 : v > 1 ? 1 : v; v = 0.012f + v * 0.976f; a[i] += (v - a[i]) * q; } }); } GC.KeepAlive(lo + hi); }
            var res = src.Same(); int sw = src.W; FrameLab.Rows(src.H, (a, b) => { for (int y = a; y < b; y++) for (int x = 0; x < sw; x++) { int i = (y + my) * w + x + mx, d = (y * sw + x) * 3; res.P[d] = U(o.R[i]); res.P[d + 1] = U(o.G[i]); res.P[d + 2] = U(o.B[i]); } }); if (r.Note == null || r.Note == "") r.Note = PsNet.Device; return res;
        }
        /// When grain is kept, the repaired places get the same grain as the picture around them.
        static void Regrain(Pic o, PsImage src, Memo m, bool same, double keep)
        {
            if (m.Clean == null) return; int w = o.W, h = o.H; double v = 0; long n = 0; for (int i = 0; i < w * h; i += 3) if (!m.Mask[i]) { float d = m.Filled.G[i] - m.Clean.G[i]; if (Math.Abs(d) < 0.15f) { v += d * d; n++; } } if (n < 50) return; float sd = (float)(Math.Sqrt(v / n) * keep * 0.7); var t = PsStudio.Tile(0.7); for (int i = 0; i < w * h; i++) if (m.Mask[i]) { float g = t[((i / w & 511) << 9) + (i % w & 511)] * sd; o.R[i] += g; o.G[i] += g; o.B[i] += g; }
        }

        // ------------------------------------------------------------------ Colorization ECCV16
        static float[] ab; static PsImage abOf;
        static double Lin(double v) { return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        static float Lum(float y) { return y > 0.008856f ? (float)(116 * Math.Pow(y, 1.0 / 3) - 16) : 903.3f * y; }
        static readonly float[] lin = Enumerable.Range(0, 4097).Select(i => (float)Lin(i / 4096.0)).ToArray(), gam = Enumerable.Range(0, 4097).Select(i => { double v = i / 4096.0; v *= v; return (float)(v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055); }).ToArray();
        static float Dec(ushort v) { return lin[(v + 8) >> 4]; }
        static float Enc(float v) { if (v <= 0) return 0; if (v >= 1) return 1; float q = (float)Math.Sqrt(v) * 4096; int i = (int)q; q -= i; return i >= 4096 ? 1 : gam[i] + (gam[i + 1] - gam[i]) * q; }
        /// "Colorful Image Colorization" (R. Zhang, P. Isola, A. A. Efros, ECCV 2016, BSD-2-Clause): the network reads the whole picture once,
        /// then the colours are laid on the picture at any size, held by its outlines.
        public static PsImage Colorize(PsImage src, PsStudio.Req r)
        {
            const int N = 256; var whole = r.Whole ?? src; var part = r.Whole == null ? new Rectangle(0, 0, src.W, src.H) : r.Part; string miss = PsNet.Missing("eccv16"); if (miss != null) throw new Exception(miss);
            if (ab == null || abOf != whole)
            {
                r.Say("Reading the picture…", 0.1); var s = whole.Part(0, 0, whole.W, whole.H, N, N); var L = new float[N * N]; for (int i = 0; i < L.Length; i++) L[i] = Lum(0.2126f * Dec(s.P[i * 3]) + 0.7152f * Dec(s.P[i * 3 + 1]) + 0.0722f * Dec(s.P[i * 3 + 2])); r.Say("Finding the colors…", 0.3); var q = PsNet.Run("eccv16", new PsNet.In(L, 1, 1, N, N)); int M = (int)Math.Sqrt(q.Length / 2); var u = new float[2 * N * N]; var l2 = new float[M * M]; int f = N / M; for (int y = 0; y < M; y++) for (int x = 0; x < M; x++) { float v = 0; for (int a = 0; a < f; a++) for (int b = 0; b < f; b++) v += L[(y * f + a) * N + x * f + b]; l2[y * M + x] = v / (f * f); }
                // each point takes the colours of the neighbours that have its brightness: they stop at the outlines
                for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) { float cy = (y + 0.5f) / f - 0.5f, cx = (x + 0.5f) / f - 0.5f, A = 0, B = 0, W = 0, l = L[y * N + x]; for (int yy = (int)Math.Floor(cy) - 1; yy <= (int)cy + 2; yy++) for (int xx = (int)Math.Floor(cx) - 1; xx <= (int)cx + 2; xx++) { if (yy < 0 || xx < 0 || yy >= M || xx >= M) continue; float d2 = (yy - cy) * (yy - cy) + (xx - cx) * (xx - cx), dl = l2[yy * M + xx] - l, w = (float)Math.Exp(-d2 / 1.6 - dl * dl / 450) + 1e-6f; A += q[yy * M + xx] * w; B += q[M * M + yy * M + xx] * w; W += w; } u[y * N + x] = A / W; u[N * N + y * N + x] = B / W; }
                if (r.Cancel()) throw new OperationCanceledException(); ab = u; abOf = whole;
            }
            float sat = (float)MiniJson.Num(r.S, "csat", 1), warm = (float)MiniJson.Num(r.S, "cwarm", 0) * 14, tint = (float)MiniJson.Num(r.S, "ctint", 0) * 12, mix = (float)MiniJson.Num(r.S, "cmix", 1); var o = src.Same(); int W0 = src.W, H0 = src.H; var c = ab; r.Say("Coloring…", 0.8); double sx = (double)N / whole.W, sy = (double)N / whole.H, kx = (double)part.Width / W0, ky = (double)part.Height / H0;
            FrameLab.Rows(H0, (a0, b0) =>
            {
                for (int y = a0; y < b0; y++)
                {
                    double fy = Math.Max(0, Math.Min(N - 1, (part.Y + (y + 0.5) * ky) * sy - 0.5)); int y0 = (int)fy, y1 = Math.Min(N - 1, y0 + 1); float ty = (float)(fy - y0);
                    for (int x = 0; x < W0; x++)
                    {
                        double fx = Math.Max(0, Math.Min(N - 1, (part.X + (x + 0.5) * kx) * sx - 0.5)); int x0 = (int)fx, x1 = Math.Min(N - 1, x0 + 1); float tx = (float)(fx - x0); int i = (y * W0 + x) * 3; Func<int, float> S = z => (c[z + y0 * N + x0] * (1 - tx) + c[z + y0 * N + x1] * tx) * (1 - ty) + (c[z + y1 * N + x0] * (1 - tx) + c[z + y1 * N + x1] * tx) * ty;
                        float Y = 0.2126f * Dec(src.P[i]) + 0.7152f * Dec(src.P[i + 1]) + 0.0722f * Dec(src.P[i + 2]), L = Lum(Y), roll = Math.Min(1, Math.Min(L / 12, (100 - L) / 6)), A = (S(0) * sat + tint) * Math.Max(0, roll), B = (S(N * N) * sat + warm) * Math.Max(0, roll), v = (L + 16) / 116, xx = v + A / 500, zz = v - B / 200;
                        float X = (xx > 0.206893f ? xx * xx * xx : (xx - 0.137931f) * 0.128419f) * 0.95047f, Z = (zz > 0.206893f ? zz * zz * zz : (zz - 0.137931f) * 0.128419f) * 1.08883f, R = 3.2404542f * X - 1.5371385f * Y - 0.4985314f * Z, G = -0.969266f * X + 1.8760108f * Y + 0.041556f * Z, Bb = 0.0556434f * X - 0.2040259f * Y + 1.0572252f * Z;
                        R = Enc(R); G = Enc(G); Bb = Enc(Bb); o.P[i] = U(src.P[i] / 65535f * (1 - mix) + R * mix); o.P[i + 1] = U(src.P[i + 1] / 65535f * (1 - mix) + G * mix); o.P[i + 2] = U(src.P[i + 2] / 65535f * (1 - mix) + Bb * mix);
                    }
                }
            });
            r.Note = PsNet.Device; return o;
        }
    }
}
