using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace FFmpegForge
{
    /// 5.0 — Region analysis of a picture, without Python: faces (YuNet, a small neural network by Shiqi Yu et al., MIT, run here in C#), text
    /// (stroke density) and moving / textured areas. Used by AutoPilot 3.0, Smart Encode 2.0 and Forge Face Preserve.
    public static class RegionAi
    {
        public class Face { public RectangleF Box; public float Score; public PointF[] Marks; }      // 0..1 of the picture
        public class Regions
        {
            public List<Face> Faces = new List<Face>(); public List<RectangleF> Text = new List<RectangleF>();
            public double Texture, Flat, Sharp;            // share of textured / flat blocks (0..1), mean gradient of the edges
            public double FaceArea { get { return Faces.Sum(f => (double)f.Box.Width * f.Box.Height); } }
            public double TextArea { get { return Text.Sum(f => (double)f.Width * f.Height); } }
        }

        class Conv { public int O, I, K, G, S; public float[] W, B; }
        static Conv[] net; static readonly object lk = new object();

        static void Load()
        {
            lock (lk)
            {
                if (net != null) return;
                using (var s = typeof(RegionAi).Assembly.GetManifestResourceStream("yunet.bin")) using (var r = new BinaryReader(s))
                {
                    r.ReadBytes(4); int n = r.ReadInt16(); var l = new Conv[n];
                    for (int i = 0; i < n; i++)
                    {
                        var c = new Conv { O = r.ReadInt16(), I = r.ReadInt16(), K = r.ReadInt16(), G = r.ReadInt16(), S = r.ReadInt16() };
                        int cnt = c.O * (c.G > 1 ? 1 : c.I) * c.K * c.K; c.W = new float[cnt]; for (int k = 0; k < cnt; k++) c.W[k] = Half(r.ReadUInt16()); c.B = new float[c.O]; for (int k = 0; k < c.O; k++) c.B[k] = r.ReadSingle(); l[i] = c;
                    }
                    net = l;
                }
            }
        }
        static float Half(ushort h) { int e = (h >> 10) & 31, m = h & 1023; double v = e == 0 ? m / 1024.0 * Math.Pow(2, -14) : (1 + m / 1024.0) * Math.Pow(2, e - 15); return (float)((h & 0x8000) != 0 ? -v : v); }

        class T { public int C, H, W; public float[] D; public T(int c, int h, int w) { C = c; H = h; W = w; D = new float[c * h * w]; } }

        static T Run(T x, int idx, bool relu)
        {
            var c = net[idx]; int oh = c.S == 1 ? x.H : (x.H + 1) / 2, ow = c.S == 1 ? x.W : (x.W + 1) / 2; var o = new T(c.O, oh, ow); int hw = oh * ow;
            System.Threading.Tasks.Parallel.For(0, c.O, oc =>
            {
                int q = oc * hw; float b = c.B[oc]; for (int i = 0; i < hw; i++) o.D[q + i] = b;
                if (c.K == 1)
                    for (int ic = 0; ic < c.I; ic++) { float w = c.W[oc * c.I + ic]; int p = ic * hw; for (int i = 0; i < hw; i++) o.D[q + i] += w * x.D[p + i]; }
                else
                {
                    int ich = c.G > 1 ? 1 : c.I;
                    for (int ic = 0; ic < ich; ic++)
                        for (int ky = 0; ky < 3; ky++) for (int kx = 0; kx < 3; kx++)
                            {
                                float w = c.W[(oc * ich + ic) * 9 + ky * 3 + kx]; if (w == 0) continue; int p = (c.G > 1 ? oc : ic) * x.H * x.W;
                                for (int y = 0; y < oh; y++)
                                {
                                    int sy = y * c.S + ky - 1; if (sy < 0 || sy >= x.H) continue; int po = p + sy * x.W + kx - 1, qo = q + y * ow; int xs = kx == 0 ? 1 : 0, xe = ow; while ((xe - 1) * c.S + kx - 1 >= x.W) xe--;
                                    if (c.S == 1) for (int z = xs; z < xe; z++) o.D[qo + z] += w * x.D[po + z]; else for (int z = xs; z < xe; z++) o.D[qo + z] += w * x.D[po + z * c.S];
                                }
                            }
                }
                if (relu) for (int i = 0; i < hw; i++) if (o.D[q + i] < 0) o.D[q + i] = 0;
            });
            return o;
        }
        static T Pool(T x) { var o = new T(x.C, x.H / 2, x.W / 2); for (int c = 0; c < x.C; c++) for (int y = 0; y < o.H; y++) for (int z = 0; z < o.W; z++) { int p = c * x.H * x.W + y * 2 * x.W + z * 2; o.D[c * o.H * o.W + y * o.W + z] = Math.Max(Math.Max(x.D[p], x.D[p + 1]), Math.Max(x.D[p + x.W], x.D[p + x.W + 1])); } return o; }
        static T UpAdd(T s, T l) { var o = new T(l.C, l.H, l.W); for (int c = 0; c < l.C; c++) for (int y = 0; y < l.H; y++) for (int z = 0; z < l.W; z++) o.D[(c * l.H + y) * l.W + z] = l.D[(c * l.H + y) * l.W + z] + s.D[(c * s.H + y / 2) * s.W + z / 2]; return o; }
        static T DP(T x, ref int i) { x = Run(x, i++, false); return Run(x, i++, true); }
        static float Sig(float v) { return (float)(1 / (1 + Math.Exp(-v))); }

        /// Faces of a BGR picture (w x h, bytes B G R). The picture is worked on at a size whose sides are multiples of 32.
        public static List<Face> Faces(byte[] bgr, int w, int h, float min = 0.6f)
        {
            Load(); var x = new T(3, h, w); int n = w * h; for (int i = 0; i < n; i++) { x.D[i] = bgr[i * 3]; x.D[n + i] = bgr[i * 3 + 1]; x.D[2 * n + i] = bgr[i * 3 + 2]; }
            int k = 0; x = Run(x, k++, true); x = DP(x, ref k); x = Pool(x); x = DP(x, ref k); x = DP(x, ref k); x = DP(x, ref k); x = DP(x, ref k); x = Pool(x);
            x = DP(x, ref k); x = DP(x, ref k); var p3 = x; x = Pool(x); x = DP(x, ref k); x = DP(x, ref k); var p4 = x; x = Pool(x); x = DP(x, ref k); x = DP(x, ref k);
            var f5 = DP(x, ref k); var f4 = UpAdd(f5, p4); f4 = DP(f4, ref k); var f3 = UpAdd(f4, p3); f3 = DP(f3, ref k);
            var lv = new[] { f3, f4, f5 }; var cls = new T[3]; var box = new T[3]; var obj = new T[3]; var kps = new T[3];
            foreach (var a in new[] { cls, box, obj, kps }) for (int i = 0; i < 3; i++) { a[i] = Run(lv[i], k++, false); a[i] = Run(a[i], k++, false); }
            var r = new List<Face>();
            for (int i = 0; i < 3; i++)
            {
                int st = 8 << i, gh = lv[i].H, gw = lv[i].W, m = gh * gw;
                for (int y = 0; y < gh; y++) for (int z = 0; z < gw; z++)
                    {
                        int q = y * gw + z; float s = (float)Math.Sqrt(Sig(cls[i].D[q]) * Sig(obj[i].D[q])); if (s < min) continue;
                        float cx = (z + box[i].D[q]) * st, cy = (y + box[i].D[m + q]) * st, bw = (float)Math.Exp(box[i].D[2 * m + q]) * st, bh = (float)Math.Exp(box[i].D[3 * m + q]) * st;
                        var f = new Face { Score = s, Box = new RectangleF((cx - bw / 2) / w, (cy - bh / 2) / h, bw / w, bh / h), Marks = new PointF[5] };
                        for (int j = 0; j < 5; j++) f.Marks[j] = new PointF((kps[i].D[2 * j * m + q] + z) * st / w, (kps[i].D[(2 * j + 1) * m + q] + y) * st / h); r.Add(f);
                    }
            }
            var keep = new List<Face>(); foreach (var f in r.OrderByDescending(v => v.Score)) if ((f.Score > 0.86f || f.Box.Width > 0.1f && f.Score > 0.7f) && !keep.Any(o => Iou(o.Box, f.Box) > 0.3f)) keep.Add(f); return keep;
        }
        public static float Iou(RectangleF a, RectangleF b) { var i = RectangleF.Intersect(a, b); if (i.Width <= 0 || i.Height <= 0) return 0; float s = i.Width * i.Height; return s / (a.Width * a.Height + b.Width * b.Height - s); }

        /// Text: rows of dense vertical strokes with high contrast (subtitles, titles, signs). A classic detector, not a neural network.
        public static List<RectangleF> Text(byte[] g, int w, int h)
        {
            const int C = 8; int gw = w / C, gh = h / C; var hot = new bool[gw * gh];
            for (int by = 0; by < gh; by++) for (int bx = 0; bx < gw; bx++)
                {
                    int sw = 0, lo = 255, hi = 0, hz = 0; for (int y = 0; y < C; y++) { int last = 0; for (int x = 0; x < C; x++) { int i = (by * C + y) * w + bx * C + x, v = g[i]; if (v < lo) lo = v; if (v > hi) hi = v; int d = x + 1 < C ? g[i + 1] - v : 0; if (Math.Abs(d) > 34) { int s = Math.Sign(d); if (s != last) { sw++; last = s; } } if (y + 1 < C && Math.Abs(g[i + w] - v) > 34) hz++; } }
                    hot[by * gw + bx] = sw >= 7 && hi - lo > 100 && hz > 2;
                }
            var r = new List<RectangleF>(); var seen = new bool[hot.Length];
            for (int i = 0; i < hot.Length; i++)
            {
                if (!hot[i] || seen[i]) continue; int x0 = i % gw, x1 = x0, y0 = i / gw, y1 = y0, cnt = 0; var st = new Stack<int>(); st.Push(i); seen[i] = true;
                while (st.Count > 0) { int q = st.Pop(), qx = q % gw, qy = q / gw; cnt++; x0 = Math.Min(x0, qx); x1 = Math.Max(x1, qx); y0 = Math.Min(y0, qy); y1 = Math.Max(y1, qy); for (int dy = -1; dy <= 1; dy++) for (int dx = -3; dx <= 3; dx++) { int nx = qx + dx, ny = qy + dy; if (nx < 0 || ny < 0 || nx >= gw || ny >= gh) continue; int z = ny * gw + nx; if (hot[z] && !seen[z]) { seen[z] = true; st.Push(z); } } }
                int bw = x1 - x0 + 1, bh = y1 - y0 + 1; if (bw >= 5 && bw >= bh * 2 && bh <= gh / 4 && cnt > bw * bh * 0.3) r.Add(new RectangleF((x0 - 0.5f) / gw, (y0 - 0.5f) / gh, (bw + 1f) / gw, (bh + 1f) / gh));
            }
            return r;
        }

        /// One frame of a video, analysed.
        public static Regions Analyse(string path, double at, string preVf = null)
        {
            var j = Fx.Info(path); return Analyse(path, at, j.Width, j.Height, preVf);
        }
        public static Regions Analyse(string path, double at, int srcW, int srcH, string preVf)
        {
            int w = 640, h = Math.Max(64, (int)Math.Round(640.0 * srcH / Math.Max(1, srcW) / 32) * 32); if (h > 960) { h = 640; w = Math.Max(64, (int)Math.Round(640.0 * srcW / srcH / 32) * 32); }
            var b = new byte[w * h * 3];
            using (var p = FrameLab.Start("-hide_banner -nostdin -loglevel error -ss " + Fx.F(Math.Max(0, at)) + " -i " + Fx.Q(path) + " -map 0:v:0 -frames:v 1 -an -sn -vf \"" + (string.IsNullOrEmpty(preVf) ? "" : preVf + ",") + "scale=" + w + ":" + h + ",format=bgr24\" -f rawvideo -", false))
            {
                p.ErrorDataReceived += (s, e) => { }; p.BeginErrorReadLine(); int got = 0; while (got < b.Length) { int n = p.StandardOutput.BaseStream.Read(b, got, b.Length - got); if (n <= 0) break; got += n; }
                if (got < b.Length) return null;
            }
            return Analyse(b, w, h);
        }
        public static Regions Analyse(byte[] b, int w, int h)
        {
            var r = new Regions { Faces = Faces(b, w, h) }; var g = new byte[w * h]; for (int i = 0; i < g.Length; i++) g[i] = (byte)((b[i * 3] * 29 + b[i * 3 + 1] * 150 + b[i * 3 + 2] * 77) >> 8);
            r.Text = Text(g, w, h).Where(t => !r.Faces.Any(f => Iou(f.Box, t) > 0.05f)).ToList(); if (r.TextArea < 0.012) r.Text.Clear();      // small bright marks (stars, lamps) are not a text
            int tex = 0, flat = 0, n2 = 0; double sh = 0; int shn = 0;
            for (int by = 0; by + 16 <= h; by += 16) for (int bx = 0; bx + 16 <= w; bx += 16)
                {
                    int s = 0, mx = 0; for (int y = 0; y < 15; y++) for (int x = 0; x < 15; x++) { int i = (by + y) * w + bx + x, d = Math.Abs(g[i + 1] - g[i]) + Math.Abs(g[i + w] - g[i]); s += d; if (d > mx) mx = d; }
                    double m = s / 225.0; n2++; if (m > 9) tex++; else if (m < 2.5) flat++; if (mx > 40) { sh += mx / (m + 6); shn++; }
                }
            r.Texture = tex / (double)Math.Max(1, n2); r.Flat = flat / (double)Math.Max(1, n2); r.Sharp = shn > 0 ? sh / shn : 0; return r;
        }
    }
}
