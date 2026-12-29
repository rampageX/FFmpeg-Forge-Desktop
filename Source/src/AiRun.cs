using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    /// 5.0 — every upscaling / restoration model behind one call, without window: used by the AI Benchmark, AutoPilot 3.0, the Restoration
    /// Studio, Forge Studio and the Render Manager.
    public static class AiRun
    {
        public class M
        {
            public string Key, Name, Family; public int Scale = 4;      // Family: ff (FFmpeg / GPU filters), ai (AiUpscale), seed (SeedVR2)
            public double GbPerMpx = 3, MinGb = 2, Fps1080 = 5;         // memory per million input pixels, smallest card, typical speed (frames of 1920 x 1080 written per second, RTX 4070 class)
            public double Faithful = 0.8, Faces = 0.5, Texture = 0.5, Compressed = 0.5, Anime = 0.3, Temporal = 0.5;      // 0..1, how well suited
            public bool Diffusion, Manual /* never chosen automatically (non-commercial licence) */; public string Note = "";
            public override string ToString() { return Name; }
        }
        static readonly M[] Base =
        {
            new M { Key = "lanczos", Name = "Lanczos (processor)", Family = "ff", Scale = 0, GbPerMpx = 0, MinGb = 0, Fps1080 = 90, Faithful = 1, Faces = 0.3, Texture = 0.2, Compressed = 0.1, Anime = 0.3, Temporal = 1, Note = "no invention, soft" },
            new M { Key = "fhq", Name = "Forge HQ GPU", Family = "ff", Scale = 0, GbPerMpx = 0.2, MinGb = 1, Fps1080 = 120, Faithful = 0.97, Faces = 0.45, Texture = 0.4, Compressed = 0.15, Anime = 0.45, Temporal = 1, Note = "CUDA / FSR 1 + sharpening" },
            new M { Key = "esranime", Name = "Real-ESRGAN AnimeVideo v3", Family = "ai", GbPerMpx = 1.2, MinGb = 2, Fps1080 = 35, Faithful = 0.75, Faces = 0.2, Texture = 0.2, Compressed = 0.7, Anime = 1, Temporal = 0.7 },
            new M { Key = "esrgen", Name = "Real-ESRGAN General v3", Family = "ai", GbPerMpx = 1.2, MinGb = 2, Fps1080 = 24, Faithful = 0.75, Faces = 0.45, Texture = 0.45, Compressed = 0.8, Anime = 0.6, Temporal = 0.65 },
            new M { Key = "spanuni", Name = "NomosUni SPAN x2", Family = "ai", Scale = 2, GbPerMpx = 1, MinGb = 2, Fps1080 = 40, Faithful = 0.85, Faces = 0.5, Texture = 0.55, Compressed = 0.4, Anime = 0.5, Temporal = 0.75 },
            new M { Key = "plksr", Name = "Nomos2 RealPLKSR", Family = "ai", GbPerMpx = 4, MinGb = 4, Fps1080 = 6, Faithful = 0.8, Faces = 0.65, Texture = 0.75, Compressed = 0.7, Anime = 0.5, Temporal = 0.7 },
            new M { Key = "winkyfast", Name = "WinkyUpscaler 2 Fast", Family = "ai", GbPerMpx = 2, MinGb = 2, Fps1080 = 14, Faithful = 0.8, Faces = 0.5, Texture = 0.55, Compressed = 0.55, Anime = 0.5, Temporal = 0.65, Note = "included, any DirectX 12 card" },
            new M { Key = "winky", Name = "WinkyUpscaler 2 Detailed", Family = "ai", GbPerMpx = 5, MinGb = 4, Fps1080 = 3, Faithful = 0.82, Faces = 0.65, Texture = 0.75, Compressed = 0.6, Anime = 0.5, Temporal = 0.65, Note = "included, any DirectX 12 card" },
            new M { Key = "steppe", Name = "Steppe 2.1", Family = "ai", GbPerMpx = 4, MinGb = 4, Fps1080 = 1.5, Faithful = 0.65, Faces = 0.65, Texture = 0.85, Compressed = 0.5, Anime = 0.4, Temporal = 0.5, Diffusion = true, Note = "included, generative" },
            new M { Key = "mirnet", Name = "MIRNet-v2", Family = "ai", Scale = 1, GbPerMpx = 6, MinGb = 4, Fps1080 = 2, Faithful = 0.85, Faces = 0.55, Texture = 0.4, Compressed = 0.6, Anime = 0.4, Temporal = 0.65, Manual = true, Note = "included, non-commercial use only" },
            new M { Key = "heart", Name = "HEART x4", Family = "ai", GbPerMpx = 9, MinGb = 6, Fps1080 = 1.5, Faithful = 0.85, Faces = 0.75, Texture = 0.85, Compressed = 0.65, Anime = 0.5, Temporal = 0.7 },
            new M { Key = "flashvsr", Name = "FlashVSR v1.1", Family = "ai", GbPerMpx = 16, MinGb = 8, Fps1080 = 7, Faithful = 0.65, Faces = 0.75, Texture = 0.8, Compressed = 0.95, Anime = 0.5, Temporal = 0.95, Diffusion = true },
            new M { Key = "sv2m0", Name = "SeedVR2 3B (GGUF Q4)", Family = "seed", GbPerMpx = 6, MinGb = 8, Fps1080 = 3, Faithful = 0.65, Faces = 0.85, Texture = 0.85, Compressed = 0.9, Anime = 0.5, Temporal = 0.85, Diffusion = true },
            new M { Key = "sv2m2", Name = "SeedVR2 3B (FP8)", Family = "seed", GbPerMpx = 7, MinGb = 10, Fps1080 = 4, Faithful = 0.66, Faces = 0.87, Texture = 0.87, Compressed = 0.9, Anime = 0.5, Temporal = 0.86, Diffusion = true },
            new M { Key = "sv2m5", Name = "SeedVR2 7B (FP8)", Family = "seed", GbPerMpx = 10, MinGb = 16, Fps1080 = 2, Faithful = 0.7, Faces = 0.93, Texture = 0.93, Compressed = 0.93, Anime = 0.55, Temporal = 0.88, Diffusion = true },
            new M { Key = "seedvr2", Name = "SeedVR2 1.4B", Family = "seed", GbPerMpx = 5, MinGb = 6, Fps1080 = 6, Faithful = 0.62, Faces = 0.8, Texture = 0.82, Compressed = 0.88, Anime = 0.5, Temporal = 0.82, Diffusion = true },
            new M { Key = "vosr", Name = "VOSR 2.0 x2", Family = "ai", Scale = 2, GbPerMpx = 14, MinGb = 8, Fps1080 = 0.8, Faithful = 0.65, Faces = 0.75, Texture = 0.85, Compressed = 0.8, Anime = 0.4, Temporal = 0.55, Diffusion = true },
            new M { Key = "kdsr2", Name = "Kandinsky ImageSR 2.0 x2", Family = "ai", Scale = 2, GbPerMpx = 16, MinGb = 10, Fps1080 = 0.5, Faithful = 0.6, Faces = 0.85, Texture = 0.95, Compressed = 0.8, Anime = 0.4, Temporal = 0.4, Diffusion = true },
        };
        /// 2027.0: the downloaded models of OpenModelDB are offered too, never chosen automatically.
        public static M[] All { get { var l = Base.ToList(); try { foreach (var m in OpenModelDb.InstalledModels()) l.Add(Of(m)); } catch { } return l.ToArray(); } }
        static M Of(OpenModelDb.M m) { bool light = m.Arch == "SPAN" || m.Arch == "Compact" || m.Arch == "SwiftSRGAN"; bool cnn = m.Arch.Contains("ESRGAN") || m.Arch.Contains("PLKSR") || m.Arch == "MoSR"; return new M { Key = m.Key, Name = m.Name + " (OpenModelDB)", Family = "ai", Scale = m.Scale, GbPerMpx = light ? 1.2 : cnn ? 4 : 9, MinGb = light ? 2 : 4, Fps1080 = light ? 24 : cnn ? 4 : 1, Manual = true, Note = m.License == "" ? "no licence stated" : m.License }; }
        public static M Find(string k) { var om = OpenModelDb.Get(k); return om != null ? Of(om) : Base.FirstOrDefault(m => m.Key == k); }

        static readonly Dictionary<string, string> miss = new Dictionary<string, string>(); static DateTime missTime;
        /// null when the model can run here, else what is missing.
        public static string Missing(M m)
        {
            if (m.Family == "ff") return null;
            lock (miss)
            {
                if ((DateTime.Now - missTime).TotalSeconds > 30) { miss.Clear(); missTime = DateTime.Now; } string r; if (miss.TryGetValue(m.Key, out r)) return r;
                try { r = m.Family == "seed" ? (SeedEngine.Ready ? null : "SeedVR2 is not installed") : AiUpscale.Missing(AiUpscale.Find(m.Key)); } catch (Exception ex) { r = ex.Message; } miss[m.Key] = r; return r;
            }
        }
        public static List<M> Ready { get { return All.Where(m => Missing(m) == null).ToList(); } }

        /// FFmpeg and the folders of the AI engines for the processes without the main window (renders, Forge Studio alone).
        public static void Init()
        {
            var e = (Environment.GetEnvironmentVariable("FORGE_DIRS") ?? "").Split('|'); Func<int, string, string> v = (i, k) => e.Length == 4 ? e[i] : MainForm.Setting(k, ""); AiDenoise.Dir = v(0, "ai_dn_dir"); SeedEngine.Dir = v(1, "seed_dir"); string vb = v(2, "vn_builtin_dir"); if (vb.Length > 0) VisionBuiltin.Dir = vb; string ff = v(3, "ffmpeg"); Runner.AutoDetect(ff.Length > 0 ? ff : null);
        }
        public static string Dirs { get { return (AiDenoise.Dir ?? "") + "|" + (SeedEngine.Dir ?? "") + "|" + (VisionBuiltin.Dir ?? "") + "|" + Runner.FFmpeg; } }

        /// Lossless intermediate.
        public const string Lossless = "-c:v ffv1 -level 3 -g 1 -slices 16 -pix_fmt yuv420p10le";

        /// Scale filter to exactly w x h with the Forge HQ engine.
        public static string FitFilter(int inW, int w, int h, bool sharpen)
        {
            double f = inW > 0 ? (double)w / inW : 1; string up = f > 1.05 && ForgeHq.CudaUsable ? ForgeHq.CudaUpscale(w, h, "yuv420p10le") : "scale=" + w + ":" + h + ":flags=" + ForgeHq.ScaleFlags;
            return up + ",setsar=1" + (sharpen ? "," + ForgeHq.Sharpen(f) : "");
        }

        /// One video through one model to exactly outW x outH. enc: video encoder arguments. The sound of the source is copied.
        public static int Video(Job job, string key, int outW, int outH, string enc, string outPath, bool audio, Action<double> prog, Action<string> log, Func<bool> cancel, out string err, string postVf = null)
        {
            err = null; var m = Find(key); if (m == null) { err = "unknown model: " + key; return 2; } string ms = Missing(m); if (ms != null) { err = m.Name + ": " + ms; return 2; }
            GpuEngine.Apply(); prog = prog ?? (p => { }); log = log ?? (l => { }); cancel = cancel ?? (() => false);
            int fn = job.FpsNum > 0 ? job.FpsNum : 25, fd = job.FpsDen > 0 ? job.FpsDen : 1; string snd = audio && job.HasAudio ? "-map 1:a? -c:a copy " : "-an "; string post = string.IsNullOrEmpty(postVf) ? "" : "," + postVf; string col = outH >= 720 ? "bt709" : "smpte170m";
            if (m.Family == "ff")
            {
                string vf = key == "lanczos" ? "scale=" + outW + ":" + outH + ":flags=" + ForgeHq.ScaleFlags + ",setsar=1" : FitFilter(job.Width, outW, outH, true);
                int c = Fx.Run("-i " + Fx.Q(job.Path) + " -map 0:v:0 " + (audio && job.HasAudio ? "-map 0:a? -c:a copy " : "-an ") + "-sn -vf \"" + vf + post + "\" " + enc + " " + Fx.Q(outPath), job.Duration, prog, l => { }, cancel, out err);
                if (c != 0 && vf.Contains("cuda") && !cancel()) { ForgeHq.GpuOff = true; return Video(job, key, outW, outH, enc, outPath, audio, prog, log, cancel, out err, postVf); } return c;
            }
            if (m.Family == "seed")
            {
                string vf = "scale=" + outW + ":" + outH + ":flags=lanczos,setsar=1,scale=out_color_matrix=" + col + ":out_range=tv,format=yuv420p10le" + post;
                var pre = new List<string> { "-hide_banner", "-y", "-loglevel", "error" }; var pst = new List<string> { "-i", job.Path, "-map", "0:v:0" }; if (audio && job.HasAudio) pst.AddRange(new[] { "-map", "1:a?", "-c:a", "copy" }); else pst.Add("-an");
                pst.AddRange(new[] { "-vf", vf }); pst.AddRange(enc.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)); pst.AddRange(new[] { "-color_primaries", col, "-color_trc", col, "-colorspace", col, "-sn", outPath });
                var plan = SeedEngine.BuildQuickVideo(job, Math.Min(outW, outH), pre, pst, outPath, out err, SeedEngine.QuickModelFor(key)); if (plan == null) return 2; log(m.Name + (File.Exists(Path.Combine(SeedEngine.ModelDir(plan.Script), SeedEngine.QuickModelFor(key) ?? SeedEngine.QuickModel)) ? "" : " (first use: the model is downloaded)"));
                int c = SeedEngine.RunQuick(plan, true, prog, l => { }, cancel, out err); return c == 0 && !File.Exists(outPath) ? 3 : c;
            }
            var am = AiUpscale.Find(key); string mp = AiUpscale.EnsureModel(am, (s, p) => { }, cancel, out err); if (mp == null) return 2;
            int iw, ih; AiUpscale.InputSize(am, job, 1, outW, outH, out iw, out ih); var pl = AiUpscale.Plan(am, mp, job, iw, ih, false, "-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats ",
                "-i " + Fx.Q(job.Path) + " -map 0:v:0 " + snd + "-sn -vf \"scale=" + outW + ":" + outH + ":flags=lanczos+accurate_rnd+full_chroma_int:out_color_matrix=" + col + ":out_range=tv,setsar=1,format=yuv420p10le" + post + "\" -color_primaries " + col + " -color_trc " + col + " -colorspace " + col + " " + enc + " " + Fx.Q(outPath), null, 0, 0, AiUpscale.OutScale(am, iw, ih, outW, outH));
            log(m.Name + ": " + iw + "×" + ih + " → " + outW + "×" + outH); int code = Rtx.RunDriver(pl, prog, l => { if (l.Contains("memory") || l.Contains("device")) log(l.Trim()); }, cancel, out err); return code == 0 && !File.Exists(outPath) ? 3 : code;
        }
        /// Output size: longest side fitted in a w x h frame, even numbers.
        public static void Fit(int inW, int inH, int boxW, int boxH, out int w, out int h)
        {
            if (boxW <= 0 || boxH <= 0) { w = inW - inW % 2; h = inH - inH % 2; return; } if (inH > inW && boxW > boxH) { int t = boxW; boxW = boxH; boxH = t; }
            double f = Math.Min(boxW / (double)inW, boxH / (double)inH); w = Math.Max(16, (int)Math.Round(inW * f / 2) * 2); h = Math.Max(16, (int)Math.Round(inH * f / 2) * 2);
        }
    }

    /// Objective measures shared by AutoPilot 3.0 (safety checks) and the AI Benchmark.
    public static class AiMeasure
    {
        public class Result { public double Fidelity, Sharpness, Flicker = 1, Invented; public float[] Map; public int Cols, Rows; }

        /// out: frames of the processed video read at the size of the source; src: the same frames of the source (or of the true original).
        public static Result Compare(List<LabFrame> output, List<LabFrame> src)
        {
            var r = new Result(); int n = Math.Min(output.Count, src.Count); if (n == 0) return r; double fid = 0, sh0 = 0, sh1 = 0, inv = 0;
            for (int i = 0; i < n; i++)
            {
                float[] map; int c, rw; fid += Ssim(output[i], src[i]); inv += Invented(output[i], src[i], out map, out c, out rw); if (r.Map == null || i == n / 2) { r.Map = map; r.Cols = c; r.Rows = rw; } sh0 += Grad(src[i]); sh1 += Grad(output[i]);
            }
            r.Fidelity = fid / n * 100; r.Invented = inv / n * 100; r.Sharpness = sh0 > 0 ? sh1 / sh0 * 100 : 100; r.Flicker = Flicker(output, src); return r;
        }
        static double Grad(LabFrame f) { double s = 0; long c = 0; for (int y = 1; y < f.H - 1; y += 2) for (int x = 1; x < f.W - 1; x += 2) { int i = y * f.W + x; s += Math.Abs(4 * f.Y[i] - f.Y[i - 1] - f.Y[i + 1] - f.Y[i - f.W] - f.Y[i + f.W]); c++; } return s / Math.Max(1, c); }

        /// Mean SSIM of the luma on 8 x 8 windows.
        public static double Ssim(LabFrame a, LabFrame b)
        {
            const int B = 8; int cols = a.W / B, rows = a.H / B; double tot = 0; const double C1 = 104.7, C2 = 941.9;
            for (int by = 0; by < rows; by++) for (int bx = 0; bx < cols; bx++)
                {
                    double sa = 0, sb = 0, aa = 0, bb = 0, ab = 0; for (int y = 0; y < B; y++) { int o = (by * B + y) * a.W + bx * B; for (int x = 0; x < B; x++) { double p = a.Y[o + x], q = b.Y[o + x]; sa += p; sb += q; aa += p * p; bb += q * q; ab += p * q; } }
                    double ma = sa / 64, mb = sb / 64, va = aa / 64 - ma * ma, vb = bb / 64 - mb * mb, cv = ab / 64 - ma * mb; tot += (2 * ma * mb + C1) * (2 * cv + C2) / ((ma * ma + mb * mb + C1) * (va + vb + C2));
                }
            return tot / Math.Max(1, rows * cols);
        }

        /// Share of the picture where the model drew a structure that the source does not have (or erased one): blocks of 16 px whose
        /// low-passed detail no longer matches the source. The map (0..1 per block) is used to put the source back there.
        public static double Invented(LabFrame o, LabFrame s, out float[] map, out int cols, out int rows)
        {
            const int B = 16; int w = o.W, h = o.H, cc = cols = w / B, rr = rows = h / B; var m = new float[Math.Max(1, cc * rr)]; var a = FrameLab.Box(FrameLab.F(o.Y), w, h, 1); var b = FrameLab.Box(FrameLab.F(s.Y), w, h, 1); int bad = 0;
            FrameLab.Rows(rr, (r0, r1) =>
            {
                for (int by = r0; by < r1; by++) for (int bx = 0; bx < cc; bx++)
                    {
                        double sa = 0, sb = 0, aa = 0, bb = 0, ab = 0; int n = 0; for (int y = Math.Max(0, by * B - 4); y < Math.Min(h, by * B + 20); y++) for (int x = Math.Max(0, bx * B - 4); x < Math.Min(w, bx * B + 20); x++) { double p = a[y * w + x], q = b[y * w + x]; sa += p; sb += q; aa += p * p; bb += q * q; ab += p * q; n++; }
                        double va = Math.Max(0, aa / n - sa / n * sa / n), vb = Math.Max(0, bb / n - sb / n * sb / n), cv = ab / n - sa / n * sb / n, da = Math.Sqrt(va), db = Math.Sqrt(vb), shift = Math.Abs(sa - sb) / n; double v = 0;
                        // structure present in the result: does it follow the source?
                        if (da > 14 || db > 14) { double corr = cv / Math.Max(1, da * db); v = Math.Max(0, (0.86 - corr) / 0.4); double gain = da / Math.Max(6, db); if (gain > 1.7) v = Math.Max(v, (gain - 1.7) / 1.3); if (gain < 0.45) v = Math.Max(v, (0.45 - gain) / 0.45); }
                        if (shift > 28) v = Math.Max(v, (shift - 28) / 50); m[by * cc + bx] = (float)Math.Min(1, v); if (v > 0.5) System.Threading.Interlocked.Increment(ref bad);
                    }
            });
            map = m; return bad / (double)Math.Max(1, m.Length);
        }

        /// Change from frame to frame along the motion of the source, compared with the source itself (1 = as stable as the source).
        public static double Flicker(List<LabFrame> o, List<LabFrame> s)
        {
            double a = 0, b = 0; int n = Math.Min(o.Count, s.Count); if (n < 2) return 1;
            for (int i = 1; i < n; i++)
            {
                if (s[i].Cut) continue; var m = FrameLab.Estimate(s[i], s[i - 1]); var po = FrameLab.Compensate(o[i - 1], m); var ps = FrameLab.Compensate(s[i - 1], m); double x = 0, y = 0;
                for (int k = 0; k < po.Y.Length; k += 3) { x += Math.Abs(o[i].Y[k] - po.Y[k]); y += Math.Abs(s[i].Y[k] - ps.Y[k]); } a += x; b += y + po.Y.Length / 3 * 1.5;
            }
            return b <= 0 ? 1 : (a + 1) / b;
        }
    }
}
