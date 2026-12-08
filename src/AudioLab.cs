using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    /// 4.1 Audio Lab: conventional restoration and mastering.
    public class AudioLabSettings
    {
        public bool Enabled;
        public int Denoise;          // 0 off, 1 FFmpeg spectral (afftdn)
        public int Strength = 1;     // 0 light, 1 balanced, 2 strong
        public bool Declip, Declick, Vinyl;
        public int Mbc;              // multiband compressor: 0 off, 1 gentle, 2 broadcast, 3 loud
        public List<EqBand> Eq = new List<EqBand>();
        public bool EqOn;

        public AudioLabSettings Clone() { var c = (AudioLabSettings)MemberwiseClone(); c.Eq = Eq.Select(b => b.Clone()).ToList(); return c; }

        public string Summary()
        {
            var l = new List<string>();
            if (Declip) l.Add("declip"); if (Declick) l.Add("declick / crackle"); if (Vinyl) l.Add("vinyl restoration");
            if (Denoise == 1) l.Add("spectral denoise");
            if (EqOn && Eq.Count > 0) l.Add("EQ " + Eq.Count + " bands"); if (Mbc > 0) l.Add("multiband compressor");
            return l.Count == 0 ? "nothing selected" : string.Join(", ", l.ToArray());
        }

        public string SerializeEq() { return string.Join(";", Eq.Select(b => b.Type + "," + b.F.ToString(CultureInfo.InvariantCulture) + "," + b.G.ToString(CultureInfo.InvariantCulture) + "," + b.Q.ToString(CultureInfo.InvariantCulture)).ToArray()); }
        public void ParseEq(string s)
        {
            Eq.Clear();
            foreach (var p in (s ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var v = p.Split(','); if (v.Length < 4) continue;
                double f, g, q; int t;
                if (int.TryParse(v[0], out t) && double.TryParse(v[1], NumberStyles.Float, CultureInfo.InvariantCulture, out f) && double.TryParse(v[2], NumberStyles.Float, CultureInfo.InvariantCulture, out g) && double.TryParse(v[3], NumberStyles.Float, CultureInfo.InvariantCulture, out q))
                    if (Eq.Count < 12 && t >= 0 && t <= 4 && f >= 20 && f <= 20000 && g >= -18 && g <= 18 && q >= 0.1 && q <= 12)
                        Eq.Add(new EqBand { Type = t, F = f, G = g, Q = q });
            }
        }
    }

    public class EqBand
    {
        public int Type;             // 0 peak, 1 low shelf, 2 high shelf, 3 high-pass, 4 low-pass
        public double F = 1000, G, Q = 1;
        public EqBand Clone() { return (EqBand)MemberwiseClone(); }
        public static readonly string[] Names = { "Peak", "Low shelf", "High shelf", "High-pass", "Low-pass" };

        public string Filter()
        {
            if (!(Type >= 0 && Type <= 4 && F >= 20 && F <= 20000 && G >= -18 && G <= 18 && Q >= 0.1 && Q <= 12))
                throw new ArgumentException("Invalid EQ band.");
            string f = F.ToString("0.#", CultureInfo.InvariantCulture), g = G.ToString("0.##", CultureInfo.InvariantCulture), q = Q.ToString("0.###", CultureInfo.InvariantCulture);
            switch (Type)
            {
                case 1: return "lowshelf=f=" + f + ":g=" + g + ":t=q:w=" + q;
                case 2: return "highshelf=f=" + f + ":g=" + g + ":t=q:w=" + q;
                case 3: return "highpass=f=" + f + ":t=q:w=" + q;
                case 4: return "lowpass=f=" + f + ":t=q:w=" + q;
                default: return Math.Abs(G) < 0.05 ? null : "equalizer=f=" + f + ":t=q:w=" + q + ":g=" + g;
            }
        }

        /// Magnitude (dB) at frequency fr (RBJ cookbook biquads, 48 kHz) — for the EQ display.
        public double Response(double fr)
        {
            double fs = 48000, w0 = 2 * Math.PI * F / fs, A = Math.Pow(10, G / 40), al = Math.Sin(w0) / (2 * Q), cs = Math.Cos(w0);
            double b0, b1, b2, a0, a1, a2;
            switch (Type)
            {
                case 1: { double sq = 2 * Math.Sqrt(A) * al; b0 = A * ((A + 1) - (A - 1) * cs + sq); b1 = 2 * A * ((A - 1) - (A + 1) * cs); b2 = A * ((A + 1) - (A - 1) * cs - sq); a0 = (A + 1) + (A - 1) * cs + sq; a1 = -2 * ((A - 1) + (A + 1) * cs); a2 = (A + 1) + (A - 1) * cs - sq; break; }
                case 2: { double sq = 2 * Math.Sqrt(A) * al; b0 = A * ((A + 1) + (A - 1) * cs + sq); b1 = -2 * A * ((A - 1) + (A + 1) * cs); b2 = A * ((A + 1) + (A - 1) * cs - sq); a0 = (A + 1) - (A - 1) * cs + sq; a1 = 2 * ((A - 1) - (A + 1) * cs); a2 = (A + 1) - (A - 1) * cs - sq; break; }
                case 3: b0 = (1 + cs) / 2; b1 = -(1 + cs); b2 = (1 + cs) / 2; a0 = 1 + al; a1 = -2 * cs; a2 = 1 - al; break;
                case 4: b0 = (1 - cs) / 2; b1 = 1 - cs; b2 = (1 - cs) / 2; a0 = 1 + al; a1 = -2 * cs; a2 = 1 - al; break;
                default: b0 = 1 + al * A; b1 = -2 * cs; b2 = 1 - al * A; a0 = 1 + al / A; a1 = -2 * cs; a2 = 1 - al / A; break;
            }
            double w = 2 * Math.PI * fr / fs;
            double cr = Math.Cos(w), ci = -Math.Sin(w), c2r = Math.Cos(2 * w), c2i = -Math.Sin(2 * w);
            double nr = b0 + b1 * cr + b2 * c2r, ni = b1 * ci + b2 * c2i, dr = a0 + a1 * cr + a2 * c2r, di = a1 * ci + a2 * c2i;
            return 10 * Math.Log10((nr * nr + ni * ni) / Math.Max(1e-20, dr * dr + di * di));
        }
    }

    public static class AudioLab
    {
        public static string PreChain(AudioLabSettings a, out string error)
        {
            error = null;
            if (a == null || !a.Enabled) return null;
            int k = Math.Max(0, Math.Min(2, a.Strength));
            var c = new List<string>();
            if (a.Vinyl) c.Add("highpass=f=18:poles=2");                                            // rumble
            if (a.Declip) c.Add("adeclip=t=" + new[] { 15, 10, 6 }[k]);
            if (a.Declick || a.Vinyl) { c.Add("adeclick=t=" + new[] { 4, 2.5, 1.5 }[k].ToString(CultureInfo.InvariantCulture)); c.Add("adeclick=w=" + new[] { 30, 55, 80 }[k] + ":o=75:t=" + new[] { 6, 4, 3 }[k]); }   // clicks, then crackle
            if (a.Denoise == 1 || (a.Vinyl && a.Denoise == 0)) c.Add("afftdn=nr=" + new[] { 8, 14, 22 }[k] + ":nf=-" + new[] { 50, 45, 40 }[k] + ":tn=1");
            if (a.Denoise != 0 && a.Denoise != 1) { error = "Unsupported denoising mode."; return null; }
            return c.Count == 0 ? null : string.Join(",", c.ToArray());
        }

        static readonly string[] Mbc =
        {
            null,
            "0.005,0.1 6 -47/-47,-30/-30,-20/-24,0/-12 160 | 0.003,0.05 6 -47/-47,-30/-30,-20/-23,0/-12 1200 | 0.001,0.025 6 -47/-47,-30/-30,-20/-23,0/-12 6000 | 0,0.025 6 -47/-47,-30/-30,-20/-24,0/-12 22000",
            "0.005,0.1 6 -47/-40,-34/-34,-17/-33 100 | 0.003,0.05 6 -47/-40,-34/-34,-17/-33 400 | 0.000625,0.0125 6 -47/-40,-34/-34,-15/-33 1600 | 0.0001,0.025 6 -47/-40,-34/-34,-31/-31,-0/-30 6400 | 0,0.025 6 -38/-31,-28/-28,-0/-25 22000",
            "0.003,0.08 6 -60/-45,-40/-30,-20/-18,0/-9 120 | 0.002,0.05 6 -60/-45,-40/-30,-20/-17,0/-9 1000 | 0.001,0.03 6 -60/-45,-40/-30,-20/-17,0/-9 5000 | 0,0.02 6 -60/-45,-40/-30,-20/-18,0/-10 22000",
        };

        /// Mastering (after everything): parametric EQ and multiband compressor (+ limiter).
        public static string PostChain(AudioLabSettings a)
        {
            if (a == null || !a.Enabled) return null;
            var c = new List<string>();
            if (a.EqOn) foreach (var b in a.Eq) { var f = b.Filter(); if (f != null) c.Add(f); }
            if (a.Mbc > 0 && a.Mbc < Mbc.Length) { c.Add("mcompand=args='" + Mbc[a.Mbc] + "'"); c.Add("alimiter=limit=0.95:level=disabled"); }
            return c.Count == 0 ? null : string.Join(",", c.ToArray());
        }

        static string Q(string x) { return Fx.Q(x); }
        static string F(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
        public static string TempDir { get { return Fx.TempDir("audiolab"); } }

        public static string ExportArgs(string input, string output, AudioLabSettings settings)
        {
            string error;
            string pre = PreChain(settings, out error);
            if (error != null) throw new ArgumentException(error);
            string post = PostChain(settings);
            string chain = string.Join(",", new[] { pre, post }.Where(x => !string.IsNullOrEmpty(x)).ToArray());
            return "-i " + Q(input) + " -map 0:a:0 -vn -sn -dn" +
                (chain.Length > 0 ? " -af " + Q(chain) : "") +
                " -c:a pcm_f32le -rf64 auto " + Q(output);
        }

        // ------------------------------------------------------------------ analysis
        /// Stereo PCM (float, interleaved) of `seconds` from `at`, at `rate` Hz.
        public static float[] Pcm(string path, double at, double seconds, int rate, int channels)
        {
            if (!(at >= 0 && seconds > 0 && seconds <= 60 && rate == 48000 && (channels == 1 || channels == 2)))
                throw new ArgumentException("Unsupported analysis range.");
            var psi = new ProcessStartInfo(Runner.FFmpeg, "-hide_banner -nostdin -loglevel error -ss " + F(at) + " -i " + Q(path)
                + " -t " + F(seconds) + " -map 0:a:0 -vn -ac " + channels + " -ar " + rate + " -f f32le -")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            using (var ms = new MemoryStream())
            {
                var err = p.StandardError.ReadToEndAsync();
                var copy = p.StandardOutput.BaseStream.CopyToAsync(ms);
                if (!p.WaitForExit(30000))
                {
                    try { p.Kill(); } catch { }
                    p.WaitForExit(5000);
                    throw new TimeoutException("PCM analysis timed out.");
                }
                if (!copy.Wait(5000) || !err.Wait(5000)) throw new TimeoutException("PCM pipe timeout.");
                if (p.ExitCode != 0) throw new InvalidOperationException(err.Result);
                var b = ms.ToArray();
                if (b.Length == 0 || b.Length % (channels * 4) != 0) throw new InvalidOperationException("No valid PCM.");
                var f = new float[b.Length / 4]; Buffer.BlockCopy(b, 0, f, 0, b.Length); return f;
            }
        }

        /// Average magnitude spectrum (dB) on `bins` log-spaced bands 20 Hz - 20 kHz.
        public static double[] Spectrum(float[] mono, int rate, int bins)
        {
            int n = 8192; var acc = new double[n / 2]; int frames = 0;
            var re = new double[n]; var im = new double[n];
            for (int start = 0; start + n <= mono.Length; start += n / 2)
            {
                for (int i = 0; i < n; i++) { double w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1)); re[i] = mono[start + i] * w; im[i] = 0; }
                Fft(re, im);
                for (int i = 0; i < n / 2; i++) acc[i] += re[i] * re[i] + im[i] * im[i];
                frames++;
            }
            var o = new double[bins];
            if (frames == 0) { for (int i = 0; i < bins; i++) o[i] = -120; return o; }
            for (int b = 0; b < bins; b++)
            {
                double f0 = 20 * Math.Pow(1000, b / (double)bins), f1 = 20 * Math.Pow(1000, (b + 1) / (double)bins);
                int i0 = Math.Max(1, (int)(f0 * n / rate)), i1 = Math.Max(i0 + 1, (int)(f1 * n / rate));
                double s = 0; for (int i = i0; i < i1 && i < n / 2; i++) s += acc[i];
                o[b] = 10 * Math.Log10(s / Math.Max(1, i1 - i0) / frames / (n * n / 4.0) + 1e-12);
            }
            return o;
        }

        static void Fft(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++) { int bit = n >> 1; for (; (j & bit) != 0; bit >>= 1) j ^= bit; j ^= bit; if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; } }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = i + k + len / 2;
                        double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti; re[a] += tr; im[a] += ti;
                        double nr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = nr;
                    }
                }
            }
        }

    }
}
