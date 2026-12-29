using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FFmpegForge
{
    /// 5.0 — FrameLab: FFmpeg Forge's own picture engine. FFmpeg decodes to 10-bit planar YUV 4:2:0, the frames go through a
    /// chain of temporal nodes written in C# (all processor cores, no Python, no graphics card needed), then to the encoder.
    public class LabFrame
    {
        public int W, H, CW, CH, N;
        public bool Cut;                        // first frame of a scene
        public ushort[] Y, U, V;                // 0..1023, limited range (64-940)
        public ConcurrentDictionary<int, FrameLab.Motion> Mv = new ConcurrentDictionary<int, FrameLab.Motion>();     // motion towards other frames, measured once for the whole chain
        public LabFrame(int w, int h) { W = w; H = h; CW = w / 2; CH = h / 2; Y = new ushort[w * h]; U = new ushort[CW * CH]; V = new ushort[CW * CH]; }
        public LabFrame Copy() { var f = new LabFrame(W, H) { N = N, Cut = Cut, Mv = Mv }; Buffer.BlockCopy(Y, 0, f.Y, 0, Y.Length * 2); Buffer.BlockCopy(U, 0, f.U, 0, U.Length * 2); Buffer.BlockCopy(V, 0, f.V, 0, V.Length * 2); return f; }
        public int Bytes { get { return (Y.Length + U.Length + V.Length) * 2; } }
        public void FromBytes(byte[] b) { int a = Y.Length * 2, c = U.Length * 2; Buffer.BlockCopy(b, 0, Y, 0, a); Buffer.BlockCopy(b, a, U, 0, c); Buffer.BlockCopy(b, a + c, V, 0, c); }
        public void ToBytes(byte[] b) { int a = Y.Length * 2, c = U.Length * 2; Buffer.BlockCopy(Y, 0, b, 0, a); Buffer.BlockCopy(U, 0, b, a, c); Buffer.BlockCopy(V, 0, b, a + c, c); }
    }

    /// One step of the chain. Radius = frames needed before and after. win[Radius] is the frame to process; the others are
    /// null at the ends of the video and across a scene change. Process returns a new frame (or the same one, unchanged).
    public abstract class LabNode
    {
        public string Name = "";
        public virtual int Radius { get { return 0; } }
        public abstract LabFrame Process(LabFrame[] win);
        /// Measures the whole file before the run (null = nothing to measure).
        public virtual void Prepare(LabContext c) { }
        public virtual string Report() { return null; }
    }

    public class LabContext
    {
        public Job Src; public string PreVf; public int W, H; public double Fps, Duration;
        public Func<bool> Cancel = () => false; public Action<string> Log = l => { };
        public double From;                     // start of the processed part (seconds)
        public List<double> Cuts = new List<double>();      // scene changes (seconds from the start of the processed part)
    }

    public static class FrameLab
    {
        // ------------------------------------------------------------------ helpers
        public static int Clamp(int v, int lo, int hi) { return v < lo ? lo : v > hi ? hi : v; }
        public static ushort U10(double v) { return (ushort)(v < 0 ? 0 : v > 1023 ? 1023 : v + 0.5); }

        public static void Rows(int h, Action<int, int> body)
        {
            int n = Math.Max(1, Math.Min(Environment.ProcessorCount, 32)), step = Math.Max(8, (h + n - 1) / n);
            int parts = (h + step - 1) / step;
            if (parts <= 1) { body(0, h); return; }
            Parallel.For(0, parts, i => body(i * step, Math.Min(h, (i + 1) * step)));
        }

        /// Half-size picture (2 x 2 mean).
        public static ushort[] Half(ushort[] s, int w, int h, out int w2, out int h2)
        {
            int ww = w / 2, hh = h / 2; var d = new ushort[Math.Max(1, ww * hh)];
            Rows(hh, (a, b) => { for (int y = a; y < b; y++) { int o = y * 2 * w, p = o + w, q = y * ww; for (int x = 0; x < ww; x++, o += 2, p += 2) d[q + x] = (ushort)((s[o] + s[o + 1] + s[p] + s[p + 1] + 2) >> 2); } });
            w2 = ww; h2 = hh; return d;
        }

        /// Box blur (radius r) of a plane, float result.
        public static float[] Box(float[] s, int w, int h, int r)
        {
            var t = new float[s.Length]; var d = new float[s.Length]; float k = 1f / (2 * r + 1);
            Rows(h, (a, b) =>
            {
                for (int y = a; y < b; y++)
                {
                    int o = y * w; float sum = 0;
                    for (int i = -r; i <= r; i++) sum += s[o + Clamp(i, 0, w - 1)];
                    for (int x = 0; x < w; x++) { t[o + x] = sum * k; sum += s[o + Math.Min(w - 1, x + r + 1)] - s[o + Math.Max(0, x - r)]; }
                }
            });
            Rows(w, (a, b) =>
            {
                for (int x = a; x < b; x++)
                {
                    float sum = 0;
                    for (int i = -r; i <= r; i++) sum += t[Clamp(i, 0, h - 1) * w + x];
                    for (int y = 0; y < h; y++) { d[y * w + x] = sum * k; sum += t[Math.Min(h - 1, y + r + 1) * w + x] - t[Math.Max(0, y - r) * w + x]; }
                }
            });
            return d;
        }
        public static float[] F(ushort[] s) { var d = new float[s.Length]; for (int i = 0; i < d.Length; i++) d[i] = s[i]; return d; }

        // ------------------------------------------------------------------ motion
        public class Motion { public int B, Cols, Rows_; public short[] X, Y; public int[] Cost; }

        /// Block motion from cur to rf (3-level pyramid, 8-px blocks matched on 16-px windows).
        public static Motion Estimate(LabFrame cur, LabFrame rf)
        {
            Motion known; if (cur.Mv.TryGetValue(rf.N, out known)) return known;
            known = Search(cur, rf); cur.Mv[rf.N] = known; return known;
        }

        /// The compensated frame brought to the brightness of the current one (32-px zones): flicker is not taken for a defect.
        public static LabFrame Match(LabFrame rf, LabFrame cur)
        {
            var o = Compensate(rf, Estimate(cur, rf)); int w = cur.W, h = cur.H, gx = Math.Max(2, w / 32), gy = Math.Max(2, h / 32); var g = new float[gx * gy]; bool any = false;
            for (int zy = 0; zy < gy; zy++) for (int zx = 0; zx < gx; zx++)
                {
                    // median of the ratios inside the zone: dirt and objects do not count
                    var q = new List<float>(40); int x0 = zx * w / gx, x1 = (zx + 1) * w / gx, y0 = zy * h / gy, y1 = (zy + 1) * h / gy;
                    for (int y = y0; y + 4 <= y1; y += 5) for (int x = x0; x + 4 <= x1; x += 5) { int a = 0, b = 0; for (int yy = 0; yy < 4; yy++) for (int xx = 0; xx < 4; xx++) { int i = (y + yy) * w + x + xx; a += cur.Y[i]; b += o.Y[i]; } q.Add((a - 1024 + 160) / (float)Math.Max(80, b - 1024 + 160)); }
                    q.Sort(); float m = q.Count > 0 ? q[q.Count / 2] : 1; if (m < 0.6f || m > 1.7f) m = 1; g[zy * gx + zx] = m; if (Math.Abs(m - 1) > 0.012f) any = true;
                }
            if (!any) return o;
            Rows(h, (a, b) => { for (int y = a; y < b; y++) { float fy = (y + 0.5f) * gy / h - 0.5f; for (int x0 = 0; x0 < w; x0 += 4) { float m = MotionRepairNode.Bil(g, gx, gy, (x0 + 2f) * gx / w - 0.5f, fy); for (int x = x0; x < Math.Min(w, x0 + 4); x++) { float v = (o.Y[y * w + x] - 54) * m + 54; o.Y[y * w + x] = (ushort)(v < 0 ? 0 : v > 1023 ? 1023 : v + 0.5f); } } } });
            return o;
        }

        static Motion Search(LabFrame cur, LabFrame rf)
        {
            // flicker: the reference is brought to the brightness of the current frame before the blocks are compared
            double ma = 0, mb = 0; int mc = 0; for (int i = 0; i < cur.Y.Length; i += 53) { ma += Math.Max(0, cur.Y[i] - 64); mb += Math.Max(0, rf.Y[i] - 64); mc++; }
            double gain = mb > mc * 4 ? ma / mb : 1;
            if (Math.Abs(gain - 1) > 0.015 && gain > 0.6 && gain < 1.67) { var e = new LabFrame(rf.W, rf.H) { N = rf.N }; for (int i = 0; i < e.Y.Length; i++) e.Y[i] = U10((rf.Y[i] - 64) * gain + 64); rf = e; }
            int w1, h1, w2, h2, wt, ht;
            var c1 = Half(cur.Y, cur.W, cur.H, out w1, out h1); var r1 = Half(rf.Y, rf.W, rf.H, out wt, out ht);
            var c2 = Half(c1, w1, h1, out w2, out h2); var r2 = Half(r1, w1, h1, out wt, out ht);
            var m2 = Level(c2, r2, w2, h2, null, 5);
            var m1 = Level(c1, r1, w1, h1, m2, 2);
            return Level(cur.Y, rf.Y, cur.W, cur.H, m1, 1);
        }

        static Motion Level(ushort[] c, ushort[] r, int w, int h, Motion up, int range)
        {
            const int B = 8;
            var m = new Motion { B = B, Cols = (w + B - 1) / B, Rows_ = (h + B - 1) / B };
            m.X = new short[m.Cols * m.Rows_]; m.Y = new short[m.X.Length]; m.Cost = new int[m.X.Length];
            Rows(m.Rows_, (a, b) =>
            {
                var cand = new int[24];
                for (int by = a; by < b; by++)
                    for (int bx = 0; bx < m.Cols; bx++)
                    {
                        int i = by * m.Cols + bx, best = int.MaxValue, mx = 0, my = 0, n = 0;
                        cand[n++] = 0; cand[n++] = 0;
                        if (up != null)
                            for (int k = 0; k < 5; k++)
                            {
                                int ux = Clamp(bx / 2 + (k == 1 ? 1 : k == 2 ? -1 : 0), 0, up.Cols - 1), uy = Clamp(by / 2 + (k == 3 ? 1 : k == 4 ? -1 : 0), 0, up.Rows_ - 1), u = uy * up.Cols + ux;
                                cand[n++] = up.X[u] * 2; cand[n++] = up.Y[u] * 2;
                            }
                        if (bx > 0) { cand[n++] = m.X[i - 1]; cand[n++] = m.Y[i - 1]; }
                        for (int k = 0; k < n; k += 2)
                        {
                            bool dup = false; for (int q = 0; q < k; q += 2) if (cand[q] == cand[k] && cand[q + 1] == cand[k + 1]) { dup = true; break; }
                            if (dup) continue;
                            int s = Sad(c, r, w, h, bx * B, by * B, cand[k], cand[k + 1], best) ; s += k == 0 ? 0 : 24;      // still blocks stay still
                            if (s < best) { best = s; mx = cand[k]; my = cand[k + 1]; }
                        }
                        int step = range;
                        if (up == null)
                            for (int dy = -range; dy <= range; dy++) for (int dx = -range; dx <= range; dx++)
                                { int s = Sad(c, r, w, h, bx * B, by * B, dx, dy, best); if (s < best - 24) { best = s; mx = dx; my = dy; } }
                        else
                            while (step > 0)
                            {
                                int ox = mx, oy = my; bool better = false;
                                for (int k = 0; k < 8; k++)
                                {
                                    int dx = ox + (k == 0 || k == 3 || k == 5 ? -step : k == 2 || k == 4 || k == 7 ? step : 0), dy = oy + (k < 3 ? -step : k > 4 ? step : 0);
                                    int s = Sad(c, r, w, h, bx * B, by * B, dx, dy, best); if (s < best) { best = s; mx = dx; my = dy; better = true; }
                                }
                                if (!better) step--; else if (Math.Abs(mx - ox) + Math.Abs(my - oy) == 0) step--;
                            }
                        m.X[i] = (short)mx; m.Y[i] = (short)my; m.Cost[i] = best;
                    }
            });
            return m;
        }

        /// Sum of absolute differences on a 16 x 16 window centred on an 8 x 8 block (every second row), stops above limit.
        static int Sad(ushort[] c, ushort[] r, int w, int h, int x0, int y0, int mx, int my, int limit)
        {
            int xs = Math.Max(0, x0 - 4), xe = Math.Min(w, x0 + 12), ys = Math.Max(0, y0 - 4), ye = Math.Min(h, y0 + 12);
            int s = 0;
            bool inside = xs + mx >= 0 && xe + mx <= w && ys + my >= 0 && ye + my <= h;
            for (int y = ys; y < ye; y += 2)
            {
                int o = y * w;
                if (inside) { int p = (y + my) * w + mx; for (int x = xs; x < xe; x++) { int d = c[o + x] - r[p + x]; s += d < 0 ? -d : d; } }
                else { int p = Clamp(y + my, 0, h - 1) * w; for (int x = xs; x < xe; x++) { int d = c[o + x] - r[p + Clamp(x + mx, 0, w - 1)]; s += d < 0 ? -d : d; } }
                if (s >= limit) return s;
            }
            return s;
        }

        /// The reference frame moved onto the current one (block vectors, luma and chroma).
        public static LabFrame Compensate(LabFrame rf, Motion m)
        {
            var o = new LabFrame(rf.W, rf.H) { N = rf.N };
            int B = m.B;
            Rows(m.Rows_, (a, b) =>
            {
                for (int by = a; by < b; by++)
                    for (int bx = 0; bx < m.Cols; bx++)
                    {
                        int i = by * m.Cols + bx, mx = m.X[i], my = m.Y[i];
                        int xe = Math.Min(rf.W, (bx + 1) * B), ye = Math.Min(rf.H, (by + 1) * B);
                        for (int y = by * B; y < ye; y++) { int q = y * rf.W, p = Clamp(y + my, 0, rf.H - 1) * rf.W; for (int x = bx * B; x < xe; x++) o.Y[q + x] = rf.Y[p + Clamp(x + mx, 0, rf.W - 1)]; }
                        int cx = (int)Math.Round(mx / 2.0), cy = (int)Math.Round(my / 2.0), hb = B / 2;
                        int cxe = Math.Min(rf.CW, (bx + 1) * hb), cye = Math.Min(rf.CH, (by + 1) * hb);
                        for (int y = by * hb; y < cye; y++) { int q = y * rf.CW, p = Clamp(y + cy, 0, rf.CH - 1) * rf.CW; for (int x = bx * hb; x < cxe; x++) { int z = p + Clamp(x + cx, 0, rf.CW - 1); o.U[q + x] = rf.U[z]; o.V[q + x] = rf.V[z]; } }
                    }
            });
            return o;
        }

        /// The frame between a and b predicted from both without looking at it (symmetric vectors: a(x-v), b(x+v)).
        public static LabFrame Between(LabFrame a, LabFrame b, out int[] cost, out int cols)
        {
            // motion a -> b on half size, then halved: enough to rebuild a lost frame
            var m = Estimate(a, b);
            var o = new LabFrame(a.W, a.H); int B = m.B; var cst = new int[m.X.Length];
            Rows(m.Rows_, (r0, r1) =>
            {
                for (int by = r0; by < r1; by++)
                    for (int bx = 0; bx < m.Cols; bx++)
                    {
                        int i = by * m.Cols + bx, best = int.MaxValue, vx = 0, vy = 0;
                        // candidates: half of the vectors around (and no motion), checked symmetrically
                        for (int k = 0; k < 10; k++)
                        {
                            int nx = Clamp(bx + (k % 3) - 1, 0, m.Cols - 1), ny = Clamp(by + (k / 3) - 1, 0, m.Rows_ - 1), j = ny * m.Cols + nx;
                            int hx = k == 9 ? 0 : m.X[j] / 2, hy = k == 9 ? 0 : m.Y[j] / 2;
                            int s = 0;
                            for (int y = Math.Max(0, by * B - 4); y < Math.Min(a.H, by * B + 12) && s < best; y += 2)
                                for (int x = Math.Max(0, bx * B - 4); x < Math.Min(a.W, bx * B + 12); x++)
                                { int d = a.Y[Clamp(y - hy, 0, a.H - 1) * a.W + Clamp(x - hx, 0, a.W - 1)] - b.Y[Clamp(y + hy, 0, a.H - 1) * a.W + Clamp(x + hx, 0, a.W - 1)]; s += d < 0 ? -d : d; }
                            if (s < best) { best = s; vx = hx; vy = hy; }
                        }
                        cst[i] = best;
                        for (int y = by * B; y < Math.Min(a.H, (by + 1) * B); y++) for (int x = bx * B; x < Math.Min(a.W, (bx + 1) * B); x++)
                                o.Y[y * a.W + x] = (ushort)((a.Y[Clamp(y - vy, 0, a.H - 1) * a.W + Clamp(x - vx, 0, a.W - 1)] + b.Y[Clamp(y + vy, 0, a.H - 1) * a.W + Clamp(x + vx, 0, a.W - 1)] + 1) >> 1);
                        int cx = vx / 2, cy = vy / 2, hb = B / 2;
                        for (int y = by * hb; y < Math.Min(a.CH, (by + 1) * hb); y++) for (int x = bx * hb; x < Math.Min(a.CW, (bx + 1) * hb); x++)
                            {
                                int p = Clamp(y - cy, 0, a.CH - 1) * a.CW + Clamp(x - cx, 0, a.CW - 1), q = Clamp(y + cy, 0, a.CH - 1) * a.CW + Clamp(x + cx, 0, a.CW - 1);
                                o.U[y * a.CW + x] = (ushort)((a.U[p] + b.U[q] + 1) >> 1); o.V[y * a.CW + x] = (ushort)((a.V[p] + b.V[q] + 1) >> 1);
                            }
                    }
            });
            cost = cst; cols = m.Cols; return o;
        }

        // ------------------------------------------------------------------ frame input / output
        public static string DecodeArgs(string path, double ss, double t, string preVf, int w, int h)
        {
            return "-hide_banner -nostdin -loglevel error " + (ss > 0 ? "-ss " + Fx.F(ss) + " " : "") + (t > 0 ? "-t " + Fx.F(t) + " " : "") + "-i " + Fx.Q(path) + " -map 0:v:0 -an -sn -dn -vf \"" +
                   (string.IsNullOrEmpty(preVf) ? "" : preVf + ",") + "scale=" + w + ":" + h + ":flags=lanczos+accurate_rnd+full_chroma_int,setsar=1,format=yuv420p10le\" -f rawvideo -";
        }

        static bool ReadFull(Stream s, byte[] b) { int got = 0; while (got < b.Length) { int n = s.Read(b, got, b.Length - got); if (n <= 0) return false; got += n; } return true; }

        public static Process Start(string args, bool stdin)
        {
            var psi = new ProcessStartInfo(Runner.FFmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = stdin, StandardErrorEncoding = Encoding.UTF8 };
            return Process.Start(psi);
        }

        /// A single picture (Photoshop plug-in): the measures get it once, instead of frames taken along a file.
        [ThreadStatic] public static LabFrame Still;
        /// Width the engines are set for (0 = width of the frame): a detail of a picture is treated as the whole picture will be.
        [ThreadStatic] public static int RefW;
        public static int Ref(int w) { return RefW > 0 ? RefW : w; }

        /// A few frames in memory (previews and measures).
        public static List<LabFrame> Grab(string path, double at, int count, string preVf, int w, int h)
        {
            var l = new List<LabFrame>();
            if (Still != null) { if (Still.W == w && Still.H == h) { l.Add(Still); Still = new LabFrame(2, 2); } return l; }
            var sb = new StringBuilder();
            using (var p = Start(DecodeArgs(path, at, 0, preVf, w, h).Replace(" -f rawvideo -", " -frames:v " + count + " -f rawvideo -"), false))
            {
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) sb.AppendLine(e.Data); }; p.BeginErrorReadLine();
                var st = p.StandardOutput.BaseStream;
                for (int i = 0; i < count; i++) { var f = new LabFrame(w, h) { N = i }; var b = new byte[f.Bytes]; if (!ReadFull(st, b)) break; f.FromBytes(b); l.Add(f); }
                try { if (!p.WaitForExit(3000)) p.Kill(); } catch { }
            }
            return l;
        }

        /// Runs the nodes on frames held in memory and returns the frame of index i (preview).
        public static LabFrame Preview(List<LabFrame> src, IList<LabNode> nodes, int i)
        {
            var cur = src;
            foreach (var n in nodes)
            {
                var next = new List<LabFrame>();
                for (int k = 0; k < cur.Count; k++) { var o = n.Process(Window(cur, k, n.Radius)); o.N = cur[k].N; o.Cut = cur[k].Cut; o.Mv = cur[k].Mv; next.Add(o); }
                cur = next;
            }
            return cur[Math.Max(0, Math.Min(cur.Count - 1, i))];
        }
        static LabFrame[] Window(IList<LabFrame> l, int k, int r)
        {
            var w = new LabFrame[2 * r + 1]; w[r] = l[k];
            for (int d = 1; d <= r; d++) { w[r - d] = k - d >= 0 && w[r - d + 1] != null && !w[r - d + 1].Cut ? l[k - d] : null; w[r + d] = k + d < l.Count && w[r + d - 1] != null && !l[k + d].Cut ? l[k + d] : null; }
            return w;
        }

        /// The size FrameLab works at: even, square pixels when square is true.
        public static void WorkSize(Job j, double sar, bool square, out int w, out int h)
        {
            double dw = j.Width, dh = j.Height;
            if (square && Math.Abs(sar - 1) > 0.004) dw = dw * sar;
            w = Math.Max(16, (int)Math.Round(dw / 2) * 2); h = Math.Max(16, (int)Math.Round(dh / 2) * 2);
        }

        /// Whole run: decoder -> nodes -> encoder (enc = output arguments after the inputs; input 1 is the original file, for the sound).
        public static int Run(LabContext c, IList<LabNode> nodes, int rateNum, int rateDen, double length, string enc, string outPath, Action<double> prog, out string error)
        {
            error = null;
            int w = c.W, h = c.H;
            string rate = rateNum + "/" + rateDen;
            Process dec = null, en = null;
            var errs = new StringBuilder();
            var inQ = new BlockingCollection<LabFrame>(4); var outQ = new BlockingCollection<LabFrame>(4);
            long written = 0; bool readerOk = true; Exception fail = null;
            try
            {
                dec = Start(DecodeArgs(c.Src.Path, c.From, length > 0 ? length : 0, c.PreVf, w, h), false);
                en = Start("-hide_banner -nostdin -y -loglevel error -f rawvideo -pix_fmt yuv420p10le -s " + w + "x" + h + " -framerate " + rate + " -color_range tv -i - " +
                           (c.From > 0 ? "-ss " + Fx.F(c.From) + " " : "") + (length > 0 ? "-t " + Fx.F(length) + " " : "") + "-i " + Fx.Q(c.Src.Path) + " " + enc + " " + Fx.Q(outPath), true);
                DataReceivedEventHandler eh = (s, e) => { if (e.Data != null) lock (errs) if (errs.Length < 8000) errs.AppendLine(e.Data); };
                dec.ErrorDataReceived += eh; en.ErrorDataReceived += eh; dec.BeginErrorReadLine(); en.BeginErrorReadLine(); en.BeginOutputReadLine();
                var dd = dec; var ee = en; var cuts = new Queue<double>(c.Cuts.OrderBy(x => x)); double fps = (double)rateNum / rateDen;
                var tr = new Thread(() =>
                {
                    try
                    {
                        var st = dd.StandardOutput.BaseStream; int n = 0;
                        while (true)
                        {
                            var f = new LabFrame(w, h) { N = n }; var b = new byte[f.Bytes];
                            if (!ReadFull(st, b)) break;
                            f.FromBytes(b);
                            while (cuts.Count > 0 && (n + 0.5) / fps >= cuts.Peek()) { cuts.Dequeue(); f.Cut = n > 0; }
                            n++; inQ.Add(f);
                        }
                    }
                    catch (Exception ex) { readerOk = false; if (!(ex is InvalidOperationException)) fail = ex; }
                    finally { try { inQ.CompleteAdding(); } catch { } }
                }) { IsBackground = true };
                var tw = new Thread(() =>
                {
                    try
                    {
                        var st = ee.StandardInput.BaseStream; byte[] b = null;
                        foreach (var f in outQ.GetConsumingEnumerable()) { if (b == null) b = new byte[f.Bytes]; f.ToBytes(b); st.Write(b, 0, b.Length); Interlocked.Increment(ref written); }
                        st.Flush(); st.Close();
                    }
                    catch (Exception ex) { if (fail == null) fail = ex; }
                }) { IsBackground = true };
                tr.Start(); tw.Start();
                // chain of nodes, each with its own window of frames
                var stages = nodes.Select(n => new Stage(n)).ToList();
                double total = Math.Max(1, (length > 0 ? length : c.Duration - c.From) * fps);
                Action<int, LabFrame> push = null;
                push = (k, f) => { if (k == stages.Count) { while (!outQ.TryAdd(f, 500)) if (fail != null || c.Cancel()) throw new OperationCanceledException(); return; } foreach (var o in stages[k].Push(f)) push(k + 1, o); };
                foreach (var f in inQ.GetConsumingEnumerable())
                {
                    if (c.Cancel() || fail != null) break;
                    push(0, f);
                    if (prog != null) prog(Math.Min(0.999, written / total));
                }
                if (!c.Cancel() && fail == null) for (int k = 0; k < stages.Count; k++) foreach (var o in stages[k].Flush()) push(k + 1, o);
                outQ.CompleteAdding();
                if (c.Cancel()) { error = "Cancelled."; return -1; }
                tw.Join();
                en.WaitForExit(600000);
                if (fail != null || en.ExitCode != 0 || written == 0)
                { error = errs.Length > 0 ? errs.ToString().Trim() : fail != null ? fail.Message : !readerOk ? "decoding failed" : "no frame was written"; return 3; }
                if (prog != null) prog(1);
                return 0;
            }
            catch (OperationCanceledException) { error = c.Cancel() ? "Cancelled." : (errs.Length > 0 ? errs.ToString().Trim() : fail != null ? fail.Message : "stopped"); return c.Cancel() ? -1 : 3; }
            catch (Exception ex) { error = ex.Message; return -2; }
            finally
            {
                try { outQ.CompleteAdding(); } catch { } try { inQ.CompleteAdding(); } catch { }
                foreach (var p in new[] { dec, en }) if (p != null) { try { if (!p.HasExited) p.Kill(); } catch { } p.Dispose(); }
            }
        }

        /// Two videos of the same length combined frame by frame.
        public static int Zip(string pa, string va, string pb, string vb, int w, int h, string rate, Func<LabFrame, LabFrame, int, LabFrame> f, string enc, string outPath, int frames, Action<double> prog, Func<bool> cancel, out string error)
        {
            error = null; Process a = null, b = null, en = null; var sb = new StringBuilder(); int n = 0;
            try
            {
                a = Start(DecodeArgs(pa, 0, 0, va, w, h), false); b = Start(DecodeArgs(pb, 0, 0, vb, w, h), false); en = Start("-hide_banner -nostdin -y -loglevel error -f rawvideo -pix_fmt yuv420p10le -s " + w + "x" + h + " -framerate " + rate + " -color_range tv -i - " + enc + " " + Fx.Q(outPath), true);
                DataReceivedEventHandler eh = (s, e) => { if (e.Data != null) lock (sb) if (sb.Length < 4000) sb.AppendLine(e.Data); }; foreach (var p in new[] { a, b, en }) { p.ErrorDataReceived += eh; p.BeginErrorReadLine(); } en.BeginOutputReadLine(); var st = en.StandardInput.BaseStream; byte[] ba = null, bb = null;
                while (true)
                {
                    if (cancel()) { error = "Cancelled."; return -1; } var fa = new LabFrame(w, h) { N = n }; var fb = new LabFrame(w, h) { N = n }; if (ba == null) { ba = new byte[fa.Bytes]; bb = new byte[fa.Bytes]; } var tb = System.Threading.Tasks.Task.Factory.StartNew(() => ReadFull(b.StandardOutput.BaseStream, bb)); bool oa = ReadFull(a.StandardOutput.BaseStream, ba); bool ob = tb.Result; if (!oa) break; fa.FromBytes(ba); if (ob) fb.FromBytes(bb);
                    var o = ob ? f(fa, fb, n) : fa; o.ToBytes(ba); st.Write(ba, 0, ba.Length); n++; if (prog != null) prog(Math.Min(0.999, n / (double)Math.Max(1, frames)));
                }
                st.Flush(); st.Close(); en.WaitForExit(600000); if (en.ExitCode != 0 || n == 0) { error = sb.Length > 0 ? sb.ToString().Trim() : "no frame"; return 3; } return 0;
            }
            catch (Exception ex) { error = sb.Length > 0 ? sb.ToString().Trim() : ex.Message; return -2; }
            finally { foreach (var p in new[] { a, b, en }) if (p != null) { try { if (!p.HasExited) p.Kill(); } catch { } p.Dispose(); } }
        }

        class Stage
        {
            readonly LabNode n; readonly List<LabFrame> buf = new List<LabFrame>(); int next;
            public Stage(LabNode node) { n = node; }
            public List<LabFrame> Push(LabFrame f)
            {
                var r = new List<LabFrame>(); buf.Add(f);
                while (next + n.Radius < buf.Count) Emit(r);
                return r;
            }
            public List<LabFrame> Flush() { var r = new List<LabFrame>(); while (next < buf.Count) Emit(r); return r; }
            void Emit(List<LabFrame> r)
            {
                var src = buf[next]; var o = n.Process(Window(buf, next, n.Radius)); o.Cut = src.Cut; o.N = src.N; o.Mv = src.Mv; r.Add(o); next++;
                while (next > n.Radius) { buf.RemoveAt(0); next--; }
            }
        }

        /// 8-bit RGB picture of a frame (BT.709 from 720 lines, else BT.601).
        public static System.Drawing.Bitmap ToBitmap(LabFrame f)
        {
            var bmp = new System.Drawing.Bitmap(f.W, f.H, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            var d = bmp.LockBits(new System.Drawing.Rectangle(0, 0, f.W, f.H), System.Drawing.Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
            try
            {
                bool hd = f.H >= 720; float rv = hd ? 1.7927f : 1.5960f, gu = hd ? 0.2132f : 0.3918f, gv = hd ? 0.5329f : 0.8130f, bu = hd ? 2.1124f : 2.0172f;
                Rows(f.H, (a, b) =>
                {
                    var row = new byte[f.W * 3];
                    for (int y = a; y < b; y++)
                    {
                        for (int x = 0; x < f.W; x++)
                        {
                            float Y = (f.Y[y * f.W + x] - 64) * 1.1644f; int c = Math.Min(f.CH - 1, y / 2) * f.CW + Math.Min(f.CW - 1, x / 2); float u = f.U[c] - 512, v = f.V[c] - 512;
                            row[x * 3 + 2] = B8(Y + rv * v); row[x * 3 + 1] = B8(Y - gu * u - gv * v); row[x * 3] = B8(Y + bu * u);
                        }
                        System.Runtime.InteropServices.Marshal.Copy(row, 0, d.Scan0 + y * d.Stride, row.Length);
                    }
                });
            }
            finally { bmp.UnlockBits(d); }
            return bmp;
        }
        static byte B8(float v) { v = v / 4f + 0.5f; return (byte)(v < 0 ? 0 : v > 255 ? 255 : v); }
    }

    // ====================================================================== nodes
    /// Forge Film Restore: dust, dirt, splices and vertical scratches. A pixel is a defect when it is far outside the range of the
    /// motion-compensated previous AND next frames while these two agree; it is rebuilt from them.
    public class FilmRestoreNode : LabNode
    {
        readonly double k; readonly bool scratches; long fixedPx, lines, frames;
        public FilmRestoreNode(double strength, bool scratch) { k = strength; scratches = scratch; Name = "Film Restore"; }
        public override int Radius { get { return 1; } }
        public override string Report() { return "Film Restore: " + (frames == 0 ? "0" : (fixedPx / (double)frames).ToString("0")) + " defect pixels rebuilt per frame" + (scratches ? ", " + lines + " scratch columns repaired" : ""); }
        public override LabFrame Process(LabFrame[] win)
        {
            var c = win[1]; var o = c.Copy(); int w = c.W, h = c.H; Interlocked.Increment(ref frames);
            if (win[0] != null && win[2] != null)
            {
                var p = FrameLab.Match(win[0], c); var n = FrameLab.Match(win[2], c);
                int T = (int)(96 - 62 * k), T2 = (int)(28 + 44 * k), low = T / 3;
                var mask = new byte[w * h]; long cnt = 0;
                FrameLab.Rows(h, (a, b) =>
                {
                    long q = 0;
                    for (int i = a * w; i < b * w; i++)
                    {
                        int pv = p.Y[i], nv = n.Y[i], lo = Math.Min(pv, nv), hi = Math.Max(pv, nv), v = c.Y[i], d = v > hi ? v - hi : v < lo ? lo - v : 0;
                        if (hi - lo < T2) { if (d > T) { mask[i] = 2; q++; } else if (d > low) mask[i] = 1; }
                    }
                    Interlocked.Add(ref cnt, q);
                });
                // grow the certain pixels over their weaker neighbours (soft border of the dirt)
                if (cnt > 0 && cnt < w * (long)h / 6)
                {
                    for (int pass = 0; pass < 3; pass++)
                        for (int y = 1; y < h - 1; y++) for (int x = 1; x < w - 1; x++)
                            {
                                int i = y * w + x; if (mask[i] != 1) continue;
                                if (mask[i - 1] == 2 || mask[i + 1] == 2 || mask[i - w] == 2 || mask[i + w] == 2 || mask[i - w - 1] == 2 || mask[i - w + 1] == 2 || mask[i + w - 1] == 2 || mask[i + w + 1] == 2) mask[i] = 2;
                            }
                    FrameLab.Rows(h, (a, b) =>
                    {
                        for (int y = a; y < b; y++) for (int x = 0; x < w; x++)
                            {
                                int s = 0, cN = 0;
                                for (int yy = Math.Max(0, y - 1); yy <= Math.Min(h - 1, y + 1); yy++) for (int xx = Math.Max(0, x - 1); xx <= Math.Min(w - 1, x + 1); xx++) { cN++; if (mask[yy * w + xx] == 2) s++; }
                                int i = y * w + x; if (s == 0) continue;
                                float al = mask[i] == 2 ? 1f : s / (float)cN; o.Y[i] = (ushort)(c.Y[i] + al * ((p.Y[i] + n.Y[i]) / 2f - c.Y[i]) + 0.5f);
                            }
                    });
                    FrameLab.Rows(c.CH, (a, b) =>
                    {
                        for (int y = a; y < b; y++) for (int x = 0; x < c.CW; x++)
                            {
                                int i = y * 2 * w + x * 2; if (mask[i] != 2 && mask[i + 1] != 2 && mask[i + w] != 2 && mask[i + w + 1] != 2) continue;
                                int q = y * c.CW + x; o.U[q] = (ushort)((p.U[q] + n.U[q] + 1) >> 1); o.V[q] = (ushort)((p.V[q] + n.V[q] + 1) >> 1);
                            }
                    });
                    Interlocked.Add(ref fixedPx, cnt);
                }
            }
            if (scratches) Scratches(o);
            return o;
        }

        /// Thin vertical lines that run through at least 40 % of the height with the same sign.
        void Scratches(LabFrame f)
        {
            int w = f.W, h = f.H, t = (int)(26 - 12 * k), rad = Math.Max(3, FrameLab.Ref(w) / 320 + 2);
            var pos = new int[w]; var neg = new int[w]; const int SEG = 12; int segs = h / SEG; var row = new int[w];
            for (int sg = 0; sg < segs; sg++)
            {
                Array.Clear(row, 0, w); for (int y = sg * SEG; y < (sg + 1) * SEG; y++) { int o = y * w; for (int x = 0; x < w; x++) row[x] += f.Y[o + x]; }
                for (int x = rad; x < w - rad; x++)
                {
                    int l = row[x - rad] / SEG, r = row[x + rad] / SEG, v = row[x] / SEG;
                    if (Math.Abs(l - r) > t * 2) continue;
                    int m = (l + r) / 2; if (v - m > t) pos[x]++; else if (m - v > t) neg[x]++;
                }
            }
            int need = Math.Max(4, (int)(segs * (0.62 - 0.22 * k)));
            for (int x = rad; x < w - rad; x++)
            {
                bool hit = pos[x] > need || neg[x] > need; if (!hit) continue;
                int x1 = x; bool up = pos[x] > need; while (x1 + 1 < w - rad && (up ? pos : neg)[x1 + 1] > need * 0.6) x1++;
                if (x1 - x + 1 <= rad)
                {
                    int a = x - 2, b = x1 + 2; bool here = false; lines++;
                    for (int y = 0; y < h; y++)
                    {
                        int o = y * w; float va = f.Y[o + a], vb = f.Y[o + b];
                        // only where the line really is (a scratch may stop half way)
                        int yy = y / SEG * SEG, ye = Math.Min(h, yy + SEG); if (y == yy) { float dm = 0; for (int z = yy; z < ye; z++) dm += f.Y[z * w + (x + x1) / 2] - (f.Y[z * w + a] + f.Y[z * w + b]) / 2f; here = Math.Abs(dm / (ye - yy)) >= t * 0.5f; } if (!here) continue;
                        for (int q = a + 1; q < b; q++) f.Y[o + q] = (ushort)(va + (vb - va) * (q - a) / (b - a) + 0.5f);
                    }
                }
                x = x1;
            }
        }
    }

    /// Forge Motion Repair: torn, dropped-out or broken pictures. Blocks (or whole frames) that match neither neighbour while the
    /// neighbours match each other are rebuilt by motion interpolation.
    public class MotionRepairNode : LabNode
    {
        readonly double k; int whole, blocks;
        public MotionRepairNode(double strength) { k = strength; Name = "Motion Repair"; }
        public override int Radius { get { return 1; } }
        public override string Report() { return "Motion Repair: " + whole + " frames rebuilt, " + blocks + " damaged blocks repaired"; }
        public override LabFrame Process(LabFrame[] win)
        {
            var c = win[1]; if (win[0] == null || win[2] == null) return c;
            // cheap test first: the frame is compared with the mean of its neighbours
            long far = 0, nb = 0; for (int i = 0; i < c.Y.Length; i += 37) { int m = (win[0].Y[i] + win[2].Y[i]) / 2, d = Math.Abs(c.Y[i] - m), e = Math.Abs(win[0].Y[i] - win[2].Y[i]); if (d > 70 && e < 50) far++; nb++; }
            if (far * 400 < nb) return c;
            int cols; int[] cost; var mid = FrameLab.Between(win[0], win[2], out cost, out cols);
            // a flash or flicker of the whole picture is not damage: the prediction gets the brightness of the frame
            { var q = new List<float>(); for (int i = 0; i < c.Y.Length; i += 211) q.Add((c.Y[i] - 54 + 40) / (float)Math.Max(20, mid.Y[i] - 54 + 40)); q.Sort(); float gn = q[q.Count / 2]; if (gn > 0.5f && gn < 2f && Math.Abs(gn - 1) > 0.01f) for (int i = 0; i < mid.Y.Length; i++) mid.Y[i] = FrameLab.U10((mid.Y[i] - 54) * gn + 54); }
            int rows = cost.Length / cols, w = c.W, h = c.H; var bad = new float[cost.Length]; int cnt = 0;
            double T = 78 - 44 * k, ok = 22 + 14 * k;
            FrameLab.Rows(rows, (a, b) =>
            {
                for (int by = a; by < b; by++) for (int bx = 0; bx < cols; bx++)
                    {
                        int s = 0, n = 0; for (int y = by * 8; y < Math.Min(h, by * 8 + 8); y++) for (int x = bx * 8; x < Math.Min(w, bx * 8 + 8); x++) { s += Math.Abs(c.Y[y * w + x] - mid.Y[y * w + x]); n++; }
                        double e = s / (double)Math.Max(1, n), agree = cost[by * cols + bx] / 128.0;
                        if (e > T && agree < ok && e > agree * 3) { bad[by * cols + bx] = 1; Interlocked.Increment(ref cnt); }
                    }
            });
            if (cnt == 0) return c;
            if (cnt > cost.Length * 0.45) { Interlocked.Increment(ref whole); mid.N = c.N; return mid; }
            Interlocked.Add(ref blocks, cnt);
            // grow by one block, soft edges
            var o = c.Copy(); var g = FrameLab.Box(bad, cols, rows, 1);
            FrameLab.Rows(h, (a, b) =>
            {
                for (int y = a; y < b; y++) for (int x = 0; x < w; x++)
                    {
                        float al = Weight(g, cols, rows, (x - 3.5f) / 8f, (y - 3.5f) / 8f); if (al <= 0) continue;
                        int i = y * w + x; o.Y[i] = (ushort)(c.Y[i] + al * (mid.Y[i] - c.Y[i]) + 0.5f);
                        if ((x & 1) == 0 && (y & 1) == 0 && x / 2 < c.CW && y / 2 < c.CH) { int q = y / 2 * c.CW + x / 2; o.U[q] = (ushort)(c.U[q] + al * (mid.U[q] - c.U[q]) + 0.5f); o.V[q] = (ushort)(c.V[q] + al * (mid.V[q] - c.V[q]) + 0.5f); }
                    }
            });
            return o;
        }
        public static float Bil(float[] g, int cols, int rows, float fx, float fy)
        {
            fx = Math.Max(0, Math.Min(cols - 1.001f, fx)); fy = Math.Max(0, Math.Min(rows - 1.001f, fy)); int x = (int)fx, y = (int)fy; fx -= x; fy -= y; int x1 = Math.Min(cols - 1, x + 1), y1 = Math.Min(rows - 1, y + 1);
            return (g[y * cols + x] * (1 - fx) + g[y * cols + x1] * fx) * (1 - fy) + (g[y1 * cols + x] * (1 - fx) + g[y1 * cols + x1] * fx) * fy;
        }
        static float Weight(float[] g, int cols, int rows, float fx, float fy) { return Math.Min(1f, Bil(g, cols, rows, fx, fy) * 4.5f); }
    }

    /// Forge Anti-Flicker: the brightness curve of the video is measured first (whole picture and 8 x 6 zones, median of the
    /// zone-to-zone ratios so moving objects do not count), smoothed inside each scene, and the difference is removed.
    public class AntiFlickerNode : LabNode
    {
        const int GX = 8, GY = 6;
        readonly double k; List<float[]> gains; double before, after;
        public AntiFlickerNode(double strength) { k = strength; Name = "Anti-Flicker"; }
        public override string Report() { return "Anti-Flicker: brightness jitter " + before.ToString("0.00") + " % → " + after.ToString("0.00") + " %"; }
        public override void Prepare(LabContext c)
        {
            const int sw = GX * 8, sh = GY * 8; var means = new List<float[]>(); var cut = new HashSet<int>();
            using (var p = FrameLab.Start("-hide_banner -nostdin -loglevel error " + (c.From > 0 ? "-ss " + Fx.F(c.From) + " " : "") + (c.Duration > 0 ? "-t " + Fx.F(c.Duration) + " " : "") + "-i " + Fx.Q(c.Src.Path) + " -map 0:v:0 -an -sn -vf \"" + (string.IsNullOrEmpty(c.PreVf) ? "" : c.PreVf + ",") + "scale=" + sw + ":" + sh + ":flags=area,format=gray\" -f rawvideo -", false))
            {
                p.ErrorDataReceived += (s, e) => { }; p.BeginErrorReadLine(); var b = new byte[sw * sh]; var st = p.StandardOutput.BaseStream;
                while (!c.Cancel())
                {
                    int got = 0; while (got < b.Length) { int n = st.Read(b, got, b.Length - got); if (n <= 0) break; got += n; }
                    if (got < b.Length) break;
                    var m = new float[GX * GY]; for (int y = 0; y < sh; y++) for (int x = 0; x < sw; x++) m[y / 8 * GX + x / 8] += b[y * sw + x] / 64f; means.Add(m);
                }
                try { p.Kill(); } catch { }
            }
            foreach (var t in c.Cuts) cut.Add((int)Math.Round(t * c.Fps));
            Curve(means, cut);
        }
        public void Curve(List<float[]> means, HashSet<int> cut)
        {
            int n = means.Count; gains = new List<float[]>(); if (n == 0) return;
            for (int i = 0; i < n; i++) gains.Add(new float[GX * GY]);
            double sigma = 5 + 11 * k; int R = (int)(sigma * 2.5);
            var kern = new double[R + 1]; for (int d = 0; d <= R; d++) kern[d] = Math.Exp(-d * d / (2 * sigma * sigma));
            int s0 = 0; double jb = 0, ja = 0; int jn = 0;
            for (int i = 1; i <= n; i++)
            {
                if (i < n && !cut.Contains(i)) continue;
                int len = i - s0; if (len >= 3)
                {
                    // zone curves: log ratio to the previous frame, median over the 3 x 3 zones around, then accumulated
                    var glob = new double[len]; var zone = new double[len, GX * GY];
                    for (int f = 1; f < len; f++)
                    {
                        var r = new double[GX * GY]; for (int z = 0; z < r.Length; z++) r[z] = Math.Log((means[s0 + f][z] + 2) / (means[s0 + f - 1][z] + 2));
                        double md = Med(r); glob[f] = glob[f - 1] + md;
                        for (int z = 0; z < r.Length; z++)
                        {
                            var nb = new List<double>(); int zx = z % GX, zy = z / GX; for (int yy = Math.Max(0, zy - 1); yy <= Math.Min(GY - 1, zy + 1); yy++) for (int xx = Math.Max(0, zx - 1); xx <= Math.Min(GX - 1, zx + 1); xx++) nb.Add(r[yy * GX + xx]);
                            double lv = Med(nb.ToArray()) - md; zone[f, z] = zone[f - 1, z] + (Math.Abs(lv) < 0.08 ? lv : 0);
                        }
                    }
                    for (int f = 0; f < len; f++)
                    {
                        double sg = Smooth(q => glob[q], f, len, kern) - glob[f];
                        for (int z = 0; z < GX * GY; z++) { int zz = z; double sl = Smooth(q => zone[q, zz], f, len, kern) - zone[f, z]; gains[s0 + f][z] = (float)Math.Max(-0.35, Math.Min(0.35, sg * (0.6 + 0.4 * k) + sl * 0.6 * k)); }
                        if (f > 0) { jb += Math.Abs(glob[f] - glob[f - 1]); double g1 = Med(gains[s0 + f].Select(v => (double)v).ToArray()), g0 = Med(gains[s0 + f - 1].Select(v => (double)v).ToArray()); ja += Math.Abs(glob[f] + g1 - glob[f - 1] - g0); jn++; }
                    }
                }
                s0 = i;
            }
            if (jn > 0) { before = jb / jn * 100; after = ja / jn * 100; }
        }
        static double Med(double[] v) { Array.Sort(v); return v[v.Length / 2]; }
        static double Smooth(Func<int, double> f, int i, int len, double[] kern)
        {
            // symmetric window (shorter near the cuts), so ramps are kept
            double s = 0, w = 0; int R = Math.Min(kern.Length - 1, Math.Max(Math.Min(i, len - 1 - i), Math.Min(3, len - 1)));
            for (int d = -R; d <= R; d++) { int j = i + d; if (j < 0 || j >= len) continue; double q = kern[Math.Abs(d)]; s += f(j) * q; w += q; }
            return s / w;
        }
        public override LabFrame Process(LabFrame[] win)
        {
            var c = win[0]; if (gains == null || gains.Count == 0) return c;
            var g = gains[Math.Min(gains.Count - 1, c.N)]; float mx = 0; foreach (var v in g) mx = Math.Max(mx, Math.Abs(v)); if (mx < 0.002) return c;
            var gl = g.Select(v => (float)Math.Exp(v)).ToArray(); var o = c.Copy(); int w = c.W, h = c.H;
            FrameLab.Rows(h, (a, b) =>
            {
                for (int y = a; y < b; y++)
                {
                    float fy = (y + 0.5f) * GY / h - 0.5f;
                    for (int x0 = 0; x0 < w; x0 += 8)
                    {
                        float q = MotionRepairNode.Bil(gl, GX, GY, (x0 + 4f) * GX / w - 0.5f, fy);
                        for (int x = x0; x < Math.Min(w, x0 + 8); x++) { float v = (c.Y[y * w + x] - 64) * q + 64; o.Y[y * w + x] = (ushort)(v < 0 ? 0 : v > 1019 ? 1019 : v + 0.5f); }
                    }
                }
            });
            return o;
        }
    }

    /// Forge Chroma AI: the colour planes are moved back onto the picture (measured shift), averaged along the motion, then rebuilt with
    /// the luma as a guide: colour edges follow the edges of the picture, which brings back the detail that VHS or MPEG-2 colour has lost.
    public class ChromaNode : LabNode
    {
        readonly double k; readonly bool secam; int dx, dy; bool measured;
        public ChromaNode(double strength, bool secamFire) { k = strength; secam = secamFire; Name = "Chroma AI"; }
        public override int Radius { get { return 1; } }
        public override string Report() { return "Chroma AI: colour shift " + (measured ? dx + " / " + dy + " px corrected" : "none") + ", luma-guided reconstruction" + (secam ? ", SECAM fire removed" : ""); }
        public override void Prepare(LabContext c)
        {
            // edges of the luma and of the colour (differences over 7 pixels: VHS colour is very soft), correlated for every shift
            var sc = new Dictionary<int, double>(); double z = 0; const int SP = 3;
            for (int s = 0; s < 6 && !c.Cancel(); s++)
                foreach (var f in FrameLab.Grab(c.Src.Path, c.From + (c.Duration > 0 ? c.Duration : 1) * (s + 0.5) / 6, 1, c.PreVf, c.W, c.H))
                {
                    int w2, h2; var l = FrameLab.Box(FrameLab.F(FrameLab.Half(f.Y, f.W, f.H, out w2, out h2)), w2, h2, 2); var u = FrameLab.Box(FrameLab.F(f.U), w2, h2, 1); var v = FrameLab.Box(FrameLab.F(f.V), w2, h2, 1);
                    for (int yy = -2; yy <= 2; yy++) for (int xx = -6; xx <= 6; xx++)
                        {
                            double a = 0;
                            for (int y = 10; y < h2 - 10; y += 3) for (int x = 12; x < w2 - 12; x += 2)
                                {
                                    float gx = Math.Abs(l[y * w2 + x + SP] - l[y * w2 + x - SP]), gy = Math.Abs(l[(y + SP) * w2 + x] - l[(y - SP) * w2 + x]); if (gx < 30 && gy < 30) continue; int q = (y + yy) * w2 + x + xx;
                                    a += Math.Min(260, gx) * (double)(Math.Min(160, Math.Abs(u[q + SP] - u[q - SP])) + Math.Min(160, Math.Abs(v[q + SP] - v[q - SP]))) + Math.Min(260, gy) * (double)(Math.Min(160, Math.Abs(u[q + SP * w2] - u[q - SP * w2])) + Math.Min(160, Math.Abs(v[q + SP * w2] - v[q - SP * w2])));
                                }
                            int key = yy * 100 + xx; double o; sc.TryGetValue(key, out o); sc[key] = o + a; if (key == 0) z += a;
                        }
                }
            if (sc.Count == 0 || z <= 0) return;
            var best = sc.OrderByDescending(v => v.Value).First();
            if (best.Key != 0 && best.Value > z * 1.025) { dy = (int)Math.Round(best.Key / 100.0); dx = best.Key - dy * 100; measured = true; }
        }
        public override LabFrame Process(LabFrame[] win)
        {
            var c = win[1]; var o = c.Copy(); int cw = c.CW, ch = c.CH;
            if (measured) { Shift(c.U, o.U, cw, ch); Shift(c.V, o.V, cw, ch); }
            if (secam) { Fire(o.U, cw, ch); Fire(o.V, cw, ch); }
            // colour noise: motion-compensated mean where the neighbours agree
            float lim = (float)(18 + 40 * k);
            foreach (int s in new[] { 0, 2 })
            {
                if (win[s] == null) continue;
                var m = FrameLab.Compensate(win[s], FrameLab.Estimate(c, win[s]));
                if (measured) { var u = new ushort[m.U.Length]; var v = new ushort[m.V.Length]; Shift(m.U, u, cw, ch); Shift(m.V, v, cw, ch); m.U = u; m.V = v; }
                for (int pl = 0; pl < 2; pl++)
                {
                    var d = pl == 0 ? o.U : o.V; var q = pl == 0 ? m.U : m.V;
                    FrameLab.Rows(ch, (a, b) => { for (int i = a * cw; i < b * cw; i++) { float e = q[i] - d[i], al = 0.42f * Math.Max(0, 1 - Math.Abs(e) / lim); d[i] = (ushort)(d[i] + al * e + 0.5f); } });
                }
            }
            int w2, h2; var g = FrameLab.F(FrameLab.Half(c.Y, c.W, c.H, out w2, out h2));
            g = FrameLab.Box(g, cw, ch, 1); int r = Math.Max(2, (int)Math.Round(FrameLab.Ref(c.W) / 720.0 * (3 + 6 * k)));
            o.U = Joint(g, o.U, cw, ch, r, (float)k); o.V = Joint(g, o.V, cw, ch, r, (float)k);
            return o;
        }
        void Shift(ushort[] s, ushort[] d, int w, int h) { for (int y = 0; y < h; y++) { int p = FrameLab.Clamp(y + dy, 0, h - 1) * w; for (int x = 0; x < w; x++) d[y * w + x] = s[p + FrameLab.Clamp(x + dx, 0, w - 1)]; } }
        /// SECAM fire: short horizontal colour streaks far from the lines above and below.
        static void Fire(ushort[] p, int w, int h)
        {
            var s = (ushort[])p.Clone();
            FrameLab.Rows(h, (a, b) => { for (int y = Math.Max(2, a); y < Math.Min(h - 2, b); y++) for (int x = 0; x < w; x++) { int i = y * w + x, u = s[i - 2 * w], v = s[i + 2 * w], c = s[i], hi = Math.Max(u, v), lo = Math.Min(u, v); if (hi - lo < 40 && (c > hi + 24 || c < lo - 24)) p[i] = (ushort)((u + v) / 2); } });
        }
        /// Colour taken from the same side of the luma edges: every pixel looks along its line, then its column, and trusts the pixels whose
        /// brightness is close to its own. Soft colour borders move back onto the real edges, without spilling over them.
        static ushort[] Joint(float[] g, ushort[] p, int w, int h, int r, float amount)
        {
            var f = FrameLab.F(p); var t = new float[f.Length]; var o = new ushort[f.Length]; var lut = new float[1024]; float sg = 26f; for (int i = 0; i < 1024; i++) lut[i] = (float)Math.Exp(-i * i / (2 * sg * sg)); int rv = Math.Max(1, r / 3); float am = 0.6f + 0.4f * amount;
            FrameLab.Rows(h, (a, b) => { for (int y = a; y < b; y++) { int q = y * w; for (int x = 0; x < w; x++) { float c = g[q + x], s = 0, n = 0; int x1 = Math.Min(w - 1, x + r); for (int k2 = Math.Max(0, x - r); k2 <= x1; k2++) { int d = (int)(g[q + k2] - c); float e = lut[d < 0 ? Math.Min(1023, -d) : Math.Min(1023, d)]; s += e * f[q + k2]; n += e; } t[q + x] = s / n; } } });
            FrameLab.Rows(h, (a, b) => { for (int y = a; y < b; y++) for (int x = 0; x < w; x++) { float c = g[y * w + x], s = 0, n = 0; for (int k2 = Math.Max(0, y - rv); k2 <= Math.Min(h - 1, y + rv); k2++) { int d = (int)(g[k2 * w + x] - c); float e = lut[d < 0 ? Math.Min(1023, -d) : Math.Min(1023, d)]; s += e * t[k2 * w + x]; n += e; } int i = y * w + x; o[i] = FrameLab.U10(f[i] + am * (s / n - f[i])); } });
            return o;
        }
    }

    /// Forge Texture Recovery: noise is averaged along the motion (5 frames), not over the picture, so the texture stays; detail that is
    /// the same in several frames is then lifted, inside the local range (no halo, no plastic look).
    public class TextureNode : LabNode
    {
        readonly double k, denoise; public TextureNode(double strength, double dn) { k = strength; denoise = dn; Name = "Texture Recovery"; }
        public override int Radius { get { return 2; } }
        public override string Report() { return "Texture Recovery: motion-compensated clean-up over 5 frames, coherent detail lifted"; }
        public override LabFrame Process(LabFrame[] win)
        {
            var c = win[2]; int w = c.W, h = c.H, n = w * h; var sum = FrameLab.F(c.Y); var wt = new float[n]; for (int i = 0; i < n; i++) wt[i] = 1; float lim = (float)(16 + 56 * denoise);
            var coh = new float[n];
            if (denoise > 0.01)
                foreach (int s in new[] { 1, 3, 0, 4 })
                {
                    if (win[s] == null) continue;
                    var m = FrameLab.Match(win[s], c); float q = s == 1 || s == 3 ? 1f : 0.7f;
                    // weight from the local mean difference (3 x 3), so noise itself does not block the averaging
                    var df = new float[n]; for (int i = 0; i < n; i++) df[i] = m.Y[i] - c.Y[i]; var sm = FrameLab.Box(df, w, h, 1);
                    FrameLab.Rows(h, (a, b) => { for (int i = a * w; i < b * w; i++) { float e = Math.Abs(sm[i]) * 1.6f + Math.Abs(df[i]) * 0.25f, al = q * Math.Max(0, 1 - e / lim); sum[i] += al * m.Y[i]; wt[i] += al; coh[i] += al; } });
                }
            for (int i = 0; i < n; i++) sum[i] /= wt[i];
            int r = Math.Max(1, FrameLab.RefW > 0 ? 1 : h / 720); var b1 = FrameLab.Box(FrameLab.Box(sum, w, h, r), w, h, r); var o = c.Copy(); float gain = (float)(1.1 * k);
            FrameLab.Rows(h, (a, b) =>
            {
                for (int y = a; y < b; y++) for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x; float v = sum[i], d = v - b1[i], ad = Math.Abs(d);
                        // fine texture is lifted most, strong edges hardly (they need nothing), almost nothing below the noise floor
                        float t = ad < 3 ? ad / 3 : ad < 40 ? 1 : Math.Max(0, 1 - (ad - 40) / 90); float cf = denoise > 0.01 ? Math.Min(1, 0.35f + coh[i] / 2.4f) : 1;
                        float z = v + gain * d * t * cf;
                        float lo = v, hi = v; for (int yy = Math.Max(0, y - 1); yy <= Math.Min(h - 1, y + 1); yy++) for (int xx = Math.Max(0, x - 1); xx <= Math.Min(w - 1, x + 1); xx++) { float q = sum[yy * w + xx]; if (q < lo) lo = q; if (q > hi) hi = q; }
                        float ov = 6 + 10 * gain; o.Y[i] = FrameLab.U10(Math.Max(lo - ov, Math.Min(hi + ov, z)));
                    }
            });
            return o;
        }
    }

    /// Forge Anti-Halo: the bright / dark outlines left by the sharpness control of tape decks, cameras and DVD mastering.
    public class AntiHaloNode : LabNode
    {
        readonly double k; public AntiHaloNode(double strength) { k = strength; Name = "Anti-Halo"; }
        public override string Report() { return "Anti-Halo: sharpening outlines reduced"; }
        public override LabFrame Process(LabFrame[] win)
        {
            var c = win[0]; int w = c.W, h = c.H, n = w * h, r = Math.Max(2, (int)Math.Round(FrameLab.Ref(w) / 480.0) + 1); var s = FrameLab.F(c.Y); var bl = FrameLab.Box(FrameLab.Box(s, w, h, r), w, h, Math.Max(1, r - 1)); var o = c.Copy();
            // local contrast of the picture and of its blurred copy: a halo exists only in the first one, next to a strong edge
            float dark = (float)(0.25 + 0.45 * k), bright = (float)(0.45 + 0.55 * k);
            var mn = new float[n]; var mx = new float[n]; var bn = new float[n]; var bx = new float[n]; MinMax(s, mn, mx, w, h, r); MinMax(bl, bn, bx, w, h, r);
            FrameLab.Rows(h, (a, b) =>
            {
                for (int i = a * w; i < b * w; i++)
                {
                    float hs = bx[i] - bn[i], os = mx[i] - mn[i]; if (os < 60) continue;
                    // near an edge the blurred range is the "true" step: what goes beyond it is the outline
                    float v = s[i], over = v - bx[i], under = bn[i] - v, q = Math.Min(1, (os - 60) / 120) * Math.Min(1, hs / 40);
                    if (over > 0 && over < os * 0.6f) v -= over * bright * q; else if (under > 0 && under < os * 0.6f) v += under * dark * q;
                    o.Y[i] = FrameLab.U10(v);
                }
            });
            return o;
        }
        static void MinMax(float[] s, float[] mn, float[] mx, int w, int h, int r)
        {
            var a1 = new float[s.Length]; var b1 = new float[s.Length];
            FrameLab.Rows(h, (a, b) => { for (int y = a; y < b; y++) for (int x = 0; x < w; x++) { float lo = float.MaxValue, hi = 0; for (int q = Math.Max(0, x - r); q <= Math.Min(w - 1, x + r); q++) { float v = s[y * w + q]; if (v < lo) lo = v; if (v > hi) hi = v; } a1[y * w + x] = lo; b1[y * w + x] = hi; } });
            FrameLab.Rows(h, (a, b) => { for (int y = a; y < b; y++) for (int x = 0; x < w; x++) { float lo = float.MaxValue, hi = 0; for (int q = Math.Max(0, y - r); q <= Math.Min(h - 1, y + r); q++) { float v = a1[q * w + x]; if (v < lo) lo = v; v = b1[q * w + x]; if (v > hi) hi = v; } mn[y * w + x] = lo; mx[y * w + x] = hi; } });
        }
    }

    /// Forge Grain Match: the grain of the original is measured (strength for 8 brightness bands, size) and the same grain is given back at the end.
    public class GrainNode : LabNode
    {
        readonly double k; double[] amp = new double[8]; double sigma = 0.6; float[] tile; const int TS = 512; public bool Measured; public double ScaleBy = 1;
        public GrainNode(double strength) { k = strength; Name = "Grain Match"; }
        public override string Report() { return "Grain Match: grain " + amp.Average().ToString("0.0") + " / 1023, size " + (sigma * 2.35 * ScaleBy).ToString("0.0") + " px, rebuilt"; }
        public override void Prepare(LabContext c) { Measure(c); }
        public void Measure(LabContext c)
        {
            var band = new List<double>[8]; for (int i = 0; i < 8; i++) band[i] = new List<double>(); var cor = new List<double>();
            for (int s = 0; s < 8 && !c.Cancel(); s++)
                foreach (var f in FrameLab.Grab(c.Src.Path, c.From + (c.Duration > 0 ? c.Duration : 1) * (s + 0.5) / 8, 1, c.PreVf, c.W, c.H)) Sample(f, band, cor);
            double all = Low(band.SelectMany(b => b).ToList());
            for (int i = 0; i < 8; i++) amp[i] = band[i].Count >= 12 ? Low(band[i]) : all;
            for (int p = 0; p < 2; p++) for (int i = 1; i < 7; i++) amp[i] = (amp[i - 1] + 2 * amp[i] + amp[i + 1]) / 4;
            if (cor.Count > 0) { cor.Sort(); double r = Math.Max(0.02, Math.Min(0.92, cor[cor.Count / 2])); sigma = Math.Max(0.3, Math.Min(2.2, Math.Sqrt(-1 / (4 * Math.Log(r))))); }
            Measured = all > 0;
        }
        static double Low(List<double> v) { if (v.Count == 0) return 0; v.Sort(); return v[Math.Min(v.Count - 1, v.Count / 5)]; }     // flat blocks only: texture is not grain
        static void Sample(LabFrame f, List<double>[] band, List<double> cor)
        {
            const int B = 16; int w = f.W;
            for (int by = 1; by < f.H / B - 1; by += 2) for (int bx = 1; bx < w / B - 1; bx += 2)
                {
                    // plane fit removed from the block, what is left is grain (or texture: the flattest blocks are kept later)
                    double m = 0, gx = 0, gy = 0, q = 0; for (int y = 0; y < B; y++) for (int x = 0; x < B; x++) { double v = f.Y[(by * B + y) * w + bx * B + x]; m += v; gx += v * (x - 7.5); gy += v * (y - 7.5); }
                    m /= 256; gx /= 256 * 21.25; gy /= 256 * 21.25; if (m < 90 || m > 900) continue;
                    double s2 = 0, c1 = 0; var pv = new double[B, B]; for (int y = 0; y < B; y++) for (int x = 0; x < B; x++) { q = f.Y[(by * B + y) * w + bx * B + x] - m - gx * (x - 7.5) - gy * (y - 7.5); pv[y, x] = q; s2 += q * q; }
                    for (int y = 0; y < B; y++) for (int x = 1; x < B; x++) c1 += pv[y, x] * pv[y, x - 1];
                    double sd = Math.Sqrt(s2 / 253); int b = Math.Max(0, Math.Min(7, (int)((m - 64) / 110))); lock (band) { band[b].Add(sd); if (s2 > 0 && sd < 40) cor.Add(c1 / (s2 * 15 / 16)); }
                }
        }
        /// Same grain on a picture enlarged by this factor.
        public override LabFrame Process(LabFrame[] win)
        {
            var c = win[0]; if (!Measured) return c; if (tile == null) tile = Make(sigma * ScaleBy);
            // what is still there is taken into account
            var band = new List<double>[8]; for (int i = 0; i < 8; i++) band[i] = new List<double>(); Sample(c, band, new List<double>()); double have = Low(band.SelectMany(b => b).ToList());
            var add = new float[8]; for (int i = 0; i < 8; i++) add[i] = (float)(k * Math.Sqrt(Math.Max(0, amp[i] * amp[i] - have * have))); var o = c.Copy(); int w = c.W; var rnd = new Random(c.N * 7919 + 13); int ox = rnd.Next(TS), oy = rnd.Next(TS); bool fl = rnd.Next(2) == 0;
            FrameLab.Rows(c.H, (a, b) =>
            {
                for (int y = a; y < b; y++) { int ty = ((y + oy) & (TS - 1)) * TS; for (int x = 0; x < w; x++) { int i = y * w + x; float v = c.Y[i], fb = Math.Max(0, Math.Min(6.99f, (v - 119) / 110f)); int q = (int)fb; float am = add[q] + (add[q + 1] - add[q]) * (fb - q); int tx = fl ? (TS - 1 - x + ox) & (TS - 1) : (x + ox) & (TS - 1); o.Y[i] = FrameLab.U10(v + am * tile[ty + tx]); } }
            });
            return o;
        }
        static float[] Make(double sigma)
        {
            var r = new Random(20261225); var t = new float[TS * TS]; for (int i = 0; i < t.Length; i++) t[i] = (float)(Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble()));
            if (sigma > 0.32)
            {
                int R = Math.Max(1, (int)Math.Ceiling(sigma * 3)); var g = new double[R + 1]; for (int i = 0; i <= R; i++) g[i] = Math.Exp(-i * i / (2 * sigma * sigma)); var u = new float[t.Length];
                for (int y = 0; y < TS; y++) for (int x = 0; x < TS; x++) { double s = 0; for (int d = -R; d <= R; d++) s += g[Math.Abs(d)] * t[y * TS + ((x + d) & (TS - 1))]; u[y * TS + x] = (float)s; }
                for (int y = 0; y < TS; y++) for (int x = 0; x < TS; x++) { double s = 0; for (int d = -R; d <= R; d++) s += g[Math.Abs(d)] * u[((y + d) & (TS - 1)) * TS + x]; t[y * TS + x] = (float)s; }
            }
            double v2 = 0; foreach (var v in t) v2 += v * v; float n = (float)(1 / Math.Sqrt(v2 / t.Length)); for (int i = 0; i < t.Length; i++) t[i] *= n; return t;
        }
    }

    /// Regions (faces, text) kept closer to the original while the other nodes work: base = the frame before them.
    public class ProtectNode : LabNode
    {
        readonly Func<int, List<System.Drawing.RectangleF>> boxes; readonly double keep; readonly Dictionary<int, LabFrame> store;
        public ProtectNode(Func<int, List<System.Drawing.RectangleF>> b, double k, Dictionary<int, LabFrame> originals) { boxes = b; keep = k; store = originals; Name = "Face Preserve"; }
        public override LabFrame Process(LabFrame[] win)
        {
            var c = win[0]; LabFrame org; lock (store) { if (!store.TryGetValue(c.N, out org)) return c; store.Remove(c.N); }
            var l = boxes(c.N); if (l == null || l.Count == 0) return c; var o = c.Copy(); int w = c.W, h = c.H;
            foreach (var r in l)
            {
                float cx = (r.X + r.Width / 2) * w, cy = (r.Y + r.Height / 2) * h, rx = r.Width * w * 0.68f, ry = r.Height * h * 0.68f;
                for (int y = Math.Max(0, (int)(cy - ry)); y < Math.Min(h, (int)(cy + ry)); y++) for (int x = Math.Max(0, (int)(cx - rx)); x < Math.Min(w, (int)(cx + rx)); x++)
                    {
                        float d = ((x - cx) / rx) * ((x - cx) / rx) + ((y - cy) / ry) * ((y - cy) / ry); if (d >= 1) continue; float al = (float)keep * Math.Min(1, (1 - d) * 2.2f); int i = y * w + x; o.Y[i] = (ushort)(o.Y[i] + al * (org.Y[i] - o.Y[i]) + 0.5f);
                    }
            }
            return o;
        }
    }
    /// Remembers the frames that enter the chain (for ProtectNode).
    public class TapNode : LabNode { readonly Dictionary<int, LabFrame> store; public TapNode(Dictionary<int, LabFrame> s) { store = s; } public override LabFrame Process(LabFrame[] win) { lock (store) store[win[0].N] = win[0]; return win[0]; } }
}
