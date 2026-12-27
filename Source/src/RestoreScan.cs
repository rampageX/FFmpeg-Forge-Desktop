using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    /// 4.2 Restoration Studio 2.0: measurements made on each video before it is restored.
    ///   Field   - idet on three samples: progressive, interlaced (TFF / BFF), telecine (3:2 pull-down) or mixed
    ///   Content - one fast pass at 480 px: per-frame difference with the previous frame (YDIF), brightness, saturation,
    ///             scene changes -> damaged frames, isolated duplicated frames, scenes and their look
    ///   Grain   - 12 s at full size: mean difference between the frames and a denoised copy = grain / noise level
    ///   Chroma  - three frames at full size: shift of the colour planes against the picture (edges of Cb / Cr vs Y)
    public class RestoreScan
    {
        public string Field = "unknown";                  // progressive | interlaced-tff | interlaced-bff | telecine | mixed | unknown
        public string FieldDetail = "";
        public List<int> Damaged = new List<int>();         // frame numbers (input of the restoration chain)
        public int Duplicates;                              // isolated duplicated frames found
        public int Frames;
        public List<double> SceneStart = new List<double>();
        public List<double> SceneY = new List<double>(), SceneSat = new List<double>();
        public double MedianY, MedianSat;
        public double Grain = -1;                           // mean absolute grain amplitude (8-bit levels), -1 = not measured
        public int CbX, CbY, CrX, CrY;                      // chroma shift to apply, in pixels (4:4:4)
        public bool ChromaMeasured;

        static string F(double v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }
        static string Q(string x) { return "\"" + x + "\""; }

        static string Capture(string args, int timeoutMs, Func<bool> cancel)
        {
            var psi = new ProcessStartInfo(Runner.FFmpeg, args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8 };
            var sb = new StringBuilder();
            using (var p = new Process { StartInfo = psi })
            {
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                p.OutputDataReceived += (s, e) => { };
                p.Start(); p.BeginErrorReadLine(); p.BeginOutputReadLine();
                var sw = Stopwatch.StartNew();
                while (!p.WaitForExit(200))
                    if ((cancel != null && cancel()) || sw.ElapsedMilliseconds > timeoutMs) { try { p.Kill(); } catch { } break; }
                p.WaitForExit();
            }
            lock (sb) return sb.ToString();
        }

        // ------------------------------------------------------------------ field structure
        /// idet on 3 x 300 frames (25 %, 50 %, 75 % of the video).
        public static string ScanField(Job job, Func<bool> cancel, out string detail)
        {
            detail = "";
            if (string.IsNullOrEmpty(Runner.FFmpeg) || job.Duration <= 0) return "unknown";
            long tff = 0, bff = 0, prog = 0, neither = 0, rep = 0;
            foreach (double at in new[] { 0.25, 0.5, 0.75 })
            {
                if (cancel != null && cancel()) break;
                double t = Math.Max(0, job.Duration * at - 5);
                string o = Capture("-hide_banner -nostdin -ss " + F(t) + " -i " + Q(job.Path) + " -map 0:v:0 -an -sn -frames:v 300 -vf idet -f null -", 120000, cancel);
                foreach (var line in o.Split('\n'))
                {
                    if (line.Contains("Multi frame detection:"))
                    {
                        tff += Num(line, "TFF:"); bff += Num(line, "BFF:"); prog += Num(line, "Progressive:");
                    }
                    else if (line.Contains("Repeated Fields:"))
                    {
                        neither += Num(line, "Neither:"); rep += Num(line, "Top:") + Num(line, "Bottom:");
                    }
                }
            }
            long inter = tff + bff, total = inter + prog;
            double fps = job.FpsDen > 0 ? (double)job.FpsNum / job.FpsDen : 0;
            detail = "TFF " + tff + ", BFF " + bff + ", progressive " + prog + ", repeated fields " + rep + " / " + (rep + neither);
            if (total < 50) return "unknown";
            double fi = (double)inter / total, fr = rep + neither > 0 ? (double)rep / (rep + neither) : 0;
            // 3:2 pull-down: 2 frames out of 5 repeat a field (film at 29.97 / 30 fps); idet often calls those frames interlaced
            if (fps > 29 && fps < 30.5 && fr > 0.2 && fr < 0.6) return "telecine";
            // real interlacing has one field order; TFF and BFF found together come from fine detail of progressive pictures
            bool dominant = Math.Max(tff, bff) > 4 * Math.Min(tff, bff) + 10;
            if (!dominant) return "progressive";
            if (fi > 0.6) return tff >= bff ? "interlaced-tff" : "interlaced-bff";
            if (fi > 0.08) return "mixed";
            return "progressive";
        }

        static long Num(string line, string key)
        {
            int i = line.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return 0;
            i += key.Length;
            while (i < line.Length && line[i] == ' ') i++;
            int j = i;
            while (j < line.Length && char.IsDigit(line[j])) j++;
            long v; return long.TryParse(line.Substring(i, j - i), out v) ? v : 0;
        }

        // ------------------------------------------------------------------ content
        /// One pass at 480 px over the part that will be restored. prefix: filter already applied before the chain.
        public static RestoreScan ScanContent(Job job, string trim, string prefix, int strength, Func<bool> cancel, Action<double> progress, out string error)
        {
            error = null;
            var sc = new RestoreScan();
            string meta = Path.Combine(Restoration.TempDir, "scan_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt");
            string vf = (string.IsNullOrEmpty(prefix) ? "" : prefix + ",") + "scale=480:-2:flags=area,signalstats,scdet=threshold=12,metadata=mode=print:file='" + Restoration.FilterPath(meta) + "'";
            string err;
            int code = Runner.Run("-hide_banner -nostdin -y -loglevel error -progress pipe:1 -nostats " + trim + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -vf " + Q(vf) + " -f null -",
                                  Math.Max(0.1, job.Duration), p => { if (progress != null) progress(p); }, l => { }, cancel, out err);
            try
            {
                if (code != 0 || !File.Exists(meta)) { error = (err ?? "").Trim(); return null; }
                var ydif = new List<double>(); var yavg = new List<double>(); var sat = new List<double>(); var pts = new List<double>(); var cut = new List<bool>();
                foreach (var raw in File.ReadLines(meta))
                {
                    string l = raw.Trim();
                    if (l.StartsWith("frame:"))
                    {
                        int i = l.IndexOf("pts_time:", StringComparison.Ordinal);
                        double t = 0; if (i >= 0) double.TryParse(l.Substring(i + 9).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out t);
                        pts.Add(t); ydif.Add(0); yavg.Add(0); sat.Add(0); cut.Add(false);
                        continue;
                    }
                    if (pts.Count == 0) continue;
                    int k = pts.Count - 1;
                    int eq = l.IndexOf('='); if (eq < 0) continue;
                    string key = l.Substring(0, eq); double v;
                    if (!double.TryParse(l.Substring(eq + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) continue;
                    if (key == "lavfi.signalstats.YDIF") ydif[k] = v;
                    else if (key == "lavfi.signalstats.YAVG") yavg[k] = v;
                    else if (key == "lavfi.signalstats.SATAVG") sat[k] = v;
                    else if (key == "lavfi.scd.time") cut[k] = true;
                }
                int n = pts.Count;
                sc.Frames = n;
                if (n < 3) return sc;
                var sorted = ydif.Skip(1).OrderBy(x => x).ToList();
                double med = sorted[sorted.Count / 2];
                // damaged frames: one frame that differs from both neighbours while they agree (not a scene cut)
                double fk = new[] { 5.0, 4.0, 3.0 }[Math.Max(0, Math.Min(2, strength))];
                double spike = Math.Max(fk * med, med + 6);
                for (int i = 1; i < n - 2; i++)
                {
                    if (ydif[i] > spike && ydif[i + 1] > spike && ydif[i - 1] < Math.Max(2 * med, med + 3) && ydif[i + 2] < Math.Max(2 * med, med + 3) && !cut[i + 1])
                        if (sc.Damaged.Count < 400) sc.Damaged.Add(i);
                }
                // isolated duplicated frames: no change at all between two frames inside motion
                if (med > 0.6)
                    for (int i = 1; i < n - 1; i++)
                        if (ydif[i] < Math.Max(0.05, med * 0.04) && ydif[i - 1] > med * 0.5 && ydif[i + 1] > med * 0.5) sc.Duplicates++;
                // scenes (at least 1 s long) and their look
                var starts = new List<int> { 0 };
                for (int i = 1; i < n; i++) if (cut[i] && pts[i] - pts[starts[starts.Count - 1]] >= 1.0) starts.Add(i);
                sc.MedianY = yavg.OrderBy(x => x).ElementAt(n / 2);
                sc.MedianSat = sat.OrderBy(x => x).ElementAt(n / 2);
                for (int s = 0; s < starts.Count; s++)
                {
                    int a = starts[s], b = s + 1 < starts.Count ? starts[s + 1] : n;
                    sc.SceneStart.Add(pts[a]);
                    sc.SceneY.Add(yavg.Skip(a).Take(b - a).Average());
                    sc.SceneSat.Add(sat.Skip(a).Take(b - a).Average());
                }
                return sc;
            }
            finally { try { File.Delete(meta); } catch { } }
        }

        // ------------------------------------------------------------------ grain
        /// Mean absolute difference between 12 s of the video and a strongly denoised copy (8-bit levels).
        public static double ScanGrain(Job job, string trim, string prefix, Func<bool> cancel)
        {
            string meta = Path.Combine(Restoration.TempDir, "grain_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt");
            try
            {
                string vf = (string.IsNullOrEmpty(prefix) ? "" : prefix + ",") + "format=yuv420p,split[ga][gb];[gb]hqdn3d=6:4:9:6[gd];[ga][gd]blend=all_mode=difference,signalstats,metadata=mode=print:key=lavfi.signalstats.YAVG:file='" + Restoration.FilterPath(meta) + "'";
                Capture("-hide_banner -nostdin " + trim + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -t 12 -vf " + Q(vf) + " -f null -", 300000, cancel);
                if (!File.Exists(meta)) return -1;
                var v = new List<double>();
                foreach (var l in File.ReadLines(meta))
                {
                    int eq = l.IndexOf("YAVG=", StringComparison.Ordinal);
                    double d; if (eq >= 0 && double.TryParse(l.Substring(eq + 5), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) v.Add(d);
                }
                if (v.Count == 0) return -1;
                v.Sort();
                return v[v.Count / 2];
            }
            finally { try { File.Delete(meta); } catch { } }
        }

        // ------------------------------------------------------------------ chroma shift
        /// Shift of Cb and Cr against Y that best lines up their edges (three frames, central area, ±6 px).
        public bool ScanChroma(Job job, string prefix, Func<bool> cancel)
        {
            if (job.Width < 64 || job.Height < 64 || job.Duration <= 0) return false;
            int W = job.Width, H = job.Height;
            int cw = Math.Min(W - 16, 768), ch = Math.Min(H - 16, 432);
            int cx = (W - cw) / 2, cy = (H - ch) / 2;
            var sumCb = new double[13, 13]; var sumCr = new double[13, 13];
            int got = 0;
            foreach (double at in new[] { 0.25, 0.5, 0.75 })
            {
                if (cancel != null && cancel()) return false;
                byte[] buf = Raw("-hide_banner -nostdin -loglevel error -ss " + F(job.Duration * at) + " -i " + Q(job.Path) + " -map 0:v:0 -frames:v 1 -vf " +
                                 Q((string.IsNullOrEmpty(prefix) ? "" : prefix + ",") + "crop=" + cw + ":" + ch + ":" + cx + ":" + cy + ",format=yuv444p") + " -f rawvideo -", cw * ch * 3);
                if (buf == null) continue;
                var gy = Grad(buf, 0, cw, ch); var gb = Grad(buf, cw * ch, cw, ch); var gr = Grad(buf, 2 * cw * ch, cw, ch);
                Corr(gy, gb, cw, ch, sumCb); Corr(gy, gr, cw, ch, sumCr);
                got++;
            }
            if (got == 0) return false;
            int bx, by; double best, zero;
            Best(sumCb, out bx, out by, out best, out zero);
            if (best > zero * 1.03) { CbX = bx; CbY = by; }
            Best(sumCr, out bx, out by, out best, out zero);
            if (best > zero * 1.03) { CrX = bx; CrY = by; }
            ChromaMeasured = true;
            return true;
        }

        static byte[] Raw(string args, int size)
        {
            try
            {
                var psi = new ProcessStartInfo(Runner.FFmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    p.ErrorDataReceived += (s, e) => { }; p.BeginErrorReadLine();
                    var ms = new MemoryStream();
                    p.StandardOutput.BaseStream.CopyTo(ms);
                    p.WaitForExit(30000);
                    return ms.Length >= size ? ms.ToArray() : null;
                }
            }
            catch { return null; }
        }

        static float[] Grad(byte[] b, int off, int w, int h)
        {
            var g = new float[w * h];
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int i = off + y * w + x;
                    g[y * w + x] = Math.Abs(b[i + 1] - b[i - 1]) + Math.Abs(b[i + w] - b[i - w]);
                }
            return g;
        }

        /// s[dy+6, dx+6] += normalised correlation of Y edges with the chroma edges moved by (dx, dy)
        static void Corr(float[] a, float[] b, int w, int h, double[,] s)
        {
            for (int dy = -6; dy <= 6; dy++)
                for (int dx = -6; dx <= 6; dx++)
                {
                    double sab = 0, saa = 0, sbb = 0;
                    for (int y = 8; y < h - 8; y += 2)
                    {
                        int ra = y * w, rb = (y + dy) * w + dx;
                        for (int x = 8; x < w - 8; x += 2)
                        {
                            float va = a[ra + x], vb = b[rb + x];
                            sab += va * vb; saa += va * va; sbb += vb * vb;
                        }
                    }
                    s[dy + 6, dx + 6] += saa > 0 && sbb > 0 ? sab / Math.Sqrt(saa * sbb) : 0;
                }
        }

        static void Best(double[,] s, out int bx, out int by, out double best, out double zero)
        {
            bx = by = 0; best = double.MinValue; zero = s[6, 6];
            for (int dy = -6; dy <= 6; dy++)
                for (int dx = -6; dx <= 6; dx++)
                    if (s[dy + 6, dx + 6] > best) { best = s[dy + 6, dx + 6]; bx = dx; by = dy; }
        }
    }
}
