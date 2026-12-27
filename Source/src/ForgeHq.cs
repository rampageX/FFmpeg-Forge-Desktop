using System;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    /// 4.3 — Forge HQ engine: the encoding of Forge Downloader, for the conversions of the main window and AutoPilot.
    ///   - the best quality of every codec (CRF 0, see BestArgs) — the quality level and the bitrate are not used;
    ///   - enlargements with AMD FSR 1 (EASU + RCAS) on the GPU when libplacebo / Vulkan works (FsrUsable), otherwise
    ///     Lanczos followed by contrast adaptive sharpening (Sharpen);
    ///   - at least the "slow" preset of x264 / x265, SVT-AV1 preset 5 with tune=0 (sharpness, not PSNR), NVENC p7 + tune hq,
    ///     Quick Sync veryslow, AMF quality, libvpx cpu-used 2 or lower;
    ///   - AV1 / VP9 in 10-bit (less banding, finer gradients);
    ///   - scaling and pixel format conversions with Lanczos + accurate rounding + full chroma interpolation
    ///     (-sws_flags and the resize filters), so the picture is resampled once, at full precision.
    public static class ForgeHq
    {
        public const string ScaleFlags = "lanczos+accurate_rnd+full_chroma_int+full_chroma_inp";
        public const string Name = "Forge HQ (CRF 0, GPU upscale)";


        static readonly Regex CrfRx = new Regex(@"-crf \d+", RegexOptions.Compiled);
        static readonly Regex CqRx = new Regex(@"-cq \d+", RegexOptions.Compiled);
        static readonly Regex GqRx = new Regex(@"-global_quality \d+", RegexOptions.Compiled);
        static readonly Regex X26xPresetRx = new Regex(@"-preset (ultrafast|superfast|veryfast|faster|fast|medium)\b", RegexOptions.Compiled);
        static readonly Regex SvtPresetRx = new Regex(@"-preset (\d+)", RegexOptions.Compiled);
        static readonly Regex NvPresetRx = new Regex(@"-preset p[1-6]\b", RegexOptions.Compiled);
        static readonly Regex QsvPresetRx = new Regex(@"-preset (veryfast|faster|fast|medium|slow|slower)\b", RegexOptions.Compiled);
        static readonly Regex AmfQualityRx = new Regex(@"-quality (speed|balanced)\b", RegexOptions.Compiled);
        static readonly Regex CpuUsedRx = new Regex(@"-cpu-used (\d+)", RegexOptions.Compiled);

        /// Video arguments of the main window (CommandBuilder.VideoArgs result) with the Forge HQ engine.
        /// key: mapped codec key; standard: the standard arguments computed WITHOUT a bitrate (Forge HQ always encodes at the best quality).
        public static string Apply(string key, ConvSettings s, string standard)
        {
            if (string.IsNullOrEmpty(standard) || key == null) return standard;
            if (key == "av1q" || key == "heicframe" || key == "copy") return standard;       // already at their best / single pictures
            return Tune(BestArgs(standard));
        }

        static readonly Regex QvRx = new Regex(@"-q:v \d+", RegexOptions.Compiled);
        static readonly Regex QpRx = new Regex(@"-qp \d+", RegexOptions.Compiled);
        static readonly Regex AmfQpRx = new Regex(@"-qp_(i|p|b) \d+", RegexOptions.Compiled);
        static readonly Regex BvRx = new Regex(@"-b:v \d+k", RegexOptions.Compiled);
        static readonly Regex X264ProfileRx = new Regex(@"-profile:v (high10|high|main|baseline) ?", RegexOptions.Compiled);

        /// 4.3 — best quality of every codec ("CRF 0"):
        ///   x264 CRF 0 (lossless), x265 CRF 0, SVT-AV1 CRF 1 (its minimum) in 10-bit, VP9 CRF 0 in 10-bit, VP8 CRF 4 (its minimum),
        ///   NVENC CQ 1 (CQ 0 means "automatic"), Quick Sync global quality 1, AMF QP 1, VVenC QP 0,
        ///   MPEG-4 / MPEG-2 / MJPEG q 1, Theora q 10, WMV2 40 Mbps. ProRes, DNxHR, FFV1 and broadcast XDCAM are unchanged.
        public static string BestArgs(string a)
        {
            if (string.IsNullOrEmpty(a)) return a;
            if ((a.Contains("-c:v libx264") || a.Contains("-c:v libx265")) && !a.Contains("-crf ") && !a.Contains("-qp ") && !a.Contains("-b:v ") && !a.Contains("lossless=1"))
                a = Regex.Replace(a, @"-c:v (libx26[45])", "-c:v $1 -crf 0");
            if (a.Contains("-c:v libx264"))
            {
                a = CrfRx.Replace(a, "-crf 0", 1);
                a = X264ProfileRx.Replace(a, "", 1);       // the lossless mode of x264 uses the High 4:4:4 Predictive profile
            }
            else if (a.Contains("-c:v libx265")) a = CrfRx.Replace(a, "-crf 0", 1);
            else if (a.Contains("-c:v libsvtav1"))
            {
                a = CrfRx.Replace(a, "-crf 1", 1);
                if (a.Contains("-pix_fmt yuv420p ") || a.EndsWith("-pix_fmt yuv420p")) a = Regex.Replace(a, @"-pix_fmt yuv420p\b", "-pix_fmt yuv420p10le");
            }
            else if (a.Contains("-c:v libvpx-vp9"))
            {
                a = CrfRx.Replace(a, "-crf 0", 1);
                if (a.Contains("-pix_fmt yuv420p ") || a.EndsWith("-pix_fmt yuv420p")) a = Regex.Replace(a, @"-pix_fmt yuv420p\b", "-pix_fmt yuv420p10le");
            }
            else if (a.Contains("-c:v libvpx ")) { a = CrfRx.Replace(a, "-crf 4", 1); a = BvRx.Replace(a, "-b:v 60000k", 1); }
            else if (a.Contains("_nvenc")) a = CqRx.Replace(a, "-cq 1", 1);
            else if (a.Contains("_qsv")) { if (GqRx.IsMatch(a)) a = GqRx.Replace(a, "-global_quality 1", 1); else a += " -global_quality 1"; }
            else if (a.Contains("_amf")) a = AmfQpRx.Replace(a, m => "-qp_" + m.Groups[1].Value + " 1");
            else if (a.Contains("-c:v libvvenc")) a = QpRx.Replace(a, "-qp 0", 1);
            else if (a.Contains("-c:v libtheora")) a = QvRx.Replace(a, "-q:v 10", 1);
            else if (a.Contains("-c:v wmv2")) a = BvRx.Replace(a, "-b:v 40000k", 1);
            else if ((a.Contains("-c:v mpeg4") || a.Contains("-c:v mpeg2video") || a.Contains("-c:v mjpeg")) && QvRx.IsMatch(a))
                a = QvRx.Replace(a, a.Contains("-qmin ") ? "-q:v 1" : "-q:v 1 -qmin 1", 1);
            return a;
        }

        static readonly object fsrLock = new object();
        static bool? fsrOk;

        /// 4.3 — FSR 1 of the Forge HQ engine for the enlargements: FFmpeg with libplacebo and a working Vulkan GPU (any recent NVIDIA,
        /// AMD or Intel graphics card). Tested once with a tiny render; otherwise the Lanczos scaler is used. FORGE_HQ_FSR=0 turns it off.
        public static bool FsrUsable
        {
            get
            {
                if (GpuOff) return false;
                string env = Environment.GetEnvironmentVariable("FORGE_HQ_FSR");
                if (env == "0") return false;
                if (env == "1") return true;
                lock (fsrLock)
                {
                    if (fsrOk.HasValue) return fsrOk.Value;
                    fsrOk = false;
                    try
                    {
                        if (string.IsNullOrEmpty(Runner.FFmpeg) || !Scaling.HasLibplacebo) return false;
                        string args = "-hide_banner -nostdin -loglevel error " + Scaling.VulkanArgs + "-f lavfi -i color=c=gray:s=128x72:r=25:d=0.1 -vf \"" +
                                      Scaling.FsrFilter("256", "144", 0.7, null) + "\" -frames:v 1 -an -f null -";
                        var psi = new System.Diagnostics.ProcessStartInfo(Runner.FFmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                        using (var p = System.Diagnostics.Process.Start(psi))
                        {
                            p.StandardOutput.ReadToEndAsync(); p.StandardError.ReadToEndAsync();
                            if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } return false; }
                            fsrOk = p.ExitCode == 0;
                        }
                    }
                    catch { fsrOk = false; }
                    return fsrOk.Value;
                }
            }
        }

        /// 4.3: set after a GPU upscale failed in this process: Forge HQ uses the CPU scaler from then on.
        public static volatile bool GpuOff;

        static readonly object cudaLock = new object();
        static bool? cudaOk;

        /// 4.3 — NVIDIA graphics card through CUDA (no Vulkan): FFmpeg's scale_cuda with the Lanczos kernel, tested once with a tiny
        /// render. Used first by Forge HQ for the enlargements when it works. FORGE_HQ_CUDA=0 turns it off.
        public static bool CudaUsable
        {
            get
            {
                if (GpuOff) return false;
                string env = Environment.GetEnvironmentVariable("FORGE_HQ_CUDA");
                if (env == "0") return false;
                if (env == "1") return true;
                lock (cudaLock)
                {
                    if (cudaOk.HasValue) return cudaOk.Value;
                    cudaOk = false;
                    try
                    {
                        if (string.IsNullOrEmpty(Runner.FFmpeg) || !FilterCatalog.Has("scale_cuda")) return false;
                        string args = "-hide_banner -nostdin -loglevel error -f lavfi -i color=c=gray:s=128x72:r=25:d=0.1 -vf \"" +
                                      CudaUpscale(256, 144, "yuv420p") + "\" -frames:v 1 -an -f null -";
                        var psi = new System.Diagnostics.ProcessStartInfo(Runner.FFmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                        using (var p = System.Diagnostics.Process.Start(psi))
                        {
                            p.StandardOutput.ReadToEndAsync(); p.StandardError.ReadToEndAsync();
                            if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } return false; }
                            cudaOk = p.ExitCode == 0;
                        }
                    }
                    catch { cudaOk = false; }
                    return cudaOk.Value;
                }
            }
        }

        /// Pixel format scale_cuda works in for a given format (it has no planar 10-bit 4:2:0 nor 10-bit 4:4:4).
        static string CudaFormat(string pix)
        {
            pix = pix ?? "";
            if (pix.StartsWith("yuv444") || pix.StartsWith("gbr") || pix.StartsWith("rgb") || pix.StartsWith("bgr"))
                return pix.Contains("10") || pix.Contains("12") || pix.Contains("16") || pix.Contains("48") || pix.Contains("64") ? "yuv444p16le" : "yuv444p";
            if (pix == "nv12") return "nv12";
            if (pix.Contains("10") || pix.Contains("12") || pix.Contains("16") || pix.StartsWith("p01")) return "p010le";
            return "yuv420p";
        }

        /// 4.3 — enlargement on the NVIDIA GPU: upload, Lanczos resize with CUDA, download. pix: the pixel format to work in
        /// (the source or output format); the result keeps the CUDA format (the next filters / the encoder convert it if needed).
        public static string CudaUpscale(int w, int h, string pix)
        {
            string f = CudaFormat(pix);
            return "format=" + f + ",hwupload_cuda,scale_cuda=w=" + w + ":h=" + h + ":interp_algo=lanczos,hwdownload,format=" + f;
        }

        /// RCAS sharpness of FSR 1 in Forge HQ (0..1): crisper for 4K and more.
        public static double FsrSharpness(int outW, int outH, bool k4 = false) { return k4 ? 0.9 : Math.Max(outW, outH) >= 3840 ? 0.85 : 0.75; }

        /// 4.3 — Forge 4KHQ: Forge HQ (CRF 0, GPU / Lanczos upscaling) with a fine sharpening for a crisp 4K picture, no denoise:
        /// a light luma unsharp mask at the source scale before the resize (the real detail is sharpened, not the interpolation),
        /// then CAS after the resize (FSR 1: RCAS 0.9). Strong sharpening after a large upscale only turned noise and compression
        /// blocks into ripples on low-quality sources, so it is kept fine and split. Choose 3840 x 2160 for a true UHD file.
        public const string Name4K = "Forge 4KHQ (fine 4K sharpness)";

        /// 4.3 — Forge XQ Super: Forge HQ Upscale + FSR 1 + Forge 4KHQ in one model, for pictures and videos:
        ///   1. Forge 4KHQ: fine 5x5 luma unsharp mask at the source scale, before the resize (Prep4K);
        ///   2. FSR 1 always first for the enlargements (EASU edge-adaptive upscale + RCAS 0.9 on the GPU, Vulkan / libplacebo),
        ///      even on NVIDIA; when Vulkan does not work: CUDA Lanczos, else Lanczos on the CPU, followed by the 4KHQ CAS;
        ///   3. Forge HQ: the encoder at its best quality (CRF 0 / CQ 1 / QP 1), slow presets, 10-bit AV1 / VP9,
        ///      Lanczos + accurate rounding + full chroma for every other resize and pixel format conversion.
        public const string NameXq = "Forge XQ Super (HQ + FSR 1 + 4KHQ)";

        /// Before the resize in Forge 4KHQ: fine 5x5 luma unsharp mask at the source scale (any bit depth; chroma untouched).
        public static string Prep4K()
        {
            return "unsharp=5:5:0.5:5:5:0";
        }

        static string Sharpen4K(double factor)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            double st = factor > 1.05 ? 0.6 : 0.4;
            if (FilterCatalog.Has("cas")) return "cas=strength=" + st.ToString("0.##", inv);
            return "unsharp=5:5:" + (st + 0.25).ToString("0.##", inv) + ":3:3:0";
        }

        /// 4.3 — Forge HQ sharpening, placed after the resize: contrast adaptive sharpening (FFmpeg cas), stronger after an upscale.
        /// factor: output size / source size (1 when the size does not change). Unsharp mask when the build has no cas filter.
        public static string Sharpen(double factor, bool k4 = false)
        {
            if (k4) return Sharpen4K(factor);
            double st = factor >= 1.5 ? 0.6 : factor > 1.05 ? 0.5 : 0.35;
            if (FilterCatalog.Has("cas")) return "cas=strength=" + st.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            return "unsharp=5:5:" + (st + 0.25).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + ":3:3:0";
        }

        /// 4.3 — fast Forge HQ encode (Forge DVD 1080p): visually lossless instead of CRF 0 and quicker presets, several
        /// times faster with no visible difference at 1080p (x264 CRF 16 fast, x265 CRF 18 fast, SVT-AV1 CRF 22 preset 8,
        /// VP9 CRF 22, NVENC CQ 17 p4, Quick Sync 17 medium, AMF QP 17 balanced). ProRes / DNxHR / FFV1 unchanged.
        public static string Fast(string a)
        {
            if (string.IsNullOrEmpty(a)) return a;
            Func<string, string, string, string> rep = (x, pat, val) => Regex.Replace(x, pat, val);
            if (a.Contains("-c:v libx264")) { a = rep(a, @"-crf \d+", "-crf 16"); a = rep(a, @"-preset \w+", "-preset fast"); }
            else if (a.Contains("-c:v libx265")) { a = rep(a, @"-crf \d+", "-crf 18"); a = rep(a, @"-preset \w+", "-preset fast"); }
            else if (a.Contains("-c:v libsvtav1")) { a = rep(a, @"-crf \d+", "-crf 22"); a = rep(a, @"-preset \d+", "-preset 8"); }
            else if (a.Contains("-c:v libvpx-vp9")) { a = rep(a, @"-crf \d+", "-crf 22"); a = rep(a, @"-cpu-used \d+", "-cpu-used 4"); }
            else if (a.Contains("_nvenc")) { a = rep(a, @"-cq \d+", "-cq 17"); a = rep(a, @"-preset p\d", "-preset p4"); }
            else if (a.Contains("_qsv")) { a = rep(a, @"-global_quality \d+", "-global_quality 17"); a = rep(a, @"-preset \w+", "-preset medium"); }
            else if (a.Contains("_amf")) { a = rep(a, @"-qp_(i|p|b) \d+", "-qp_$1 17"); a = rep(a, @"-quality \w+", "-quality balanced"); }
            return a;
        }

        /// The encoder tuning of the Forge HQ engine, on any FFmpeg video arguments (also those chosen by Smart Encode).
        public static string Tune(string a)
        {
            if (string.IsNullOrEmpty(a)) return a;
            if (a.Contains("-c:v libx264") && Regex.IsMatch(a, @"-(crf|qp) 0\b") && !a.Contains("10le"))
                a = Regex.Replace(a, @"-preset (ultrafast|superfast|veryfast|faster|fast|medium|slow|slower|veryslow|placebo)\b", "-preset medium");   // lossless: the preset changes only the size, not the picture
            else if (a.Contains("-c:v libx264") || a.Contains("-c:v libx265"))
                a = X26xPresetRx.Replace(a, "-preset slow", 1);
            if (a.Contains("-c:v libsvtav1"))
            {
                a = SvtPresetRx.Replace(a, m => "-preset " + Math.Min(5, int.Parse(m.Groups[1].Value)), 1);
                if (a.Contains("-svtav1-params ")) { if (!a.Contains("tune=")) a = a.Replace("-svtav1-params ", "-svtav1-params tune=0:"); }
                else a += " -svtav1-params tune=0";
            }
            if (a.Contains("-c:v libvpx"))
                a = CpuUsedRx.Replace(a, m => "-cpu-used " + Math.Min(2, int.Parse(m.Groups[1].Value)), 1);
            if (a.Contains("_nvenc"))
            {
                a = NvPresetRx.Replace(a, "-preset p7", 1);
                if (!a.Contains("-tune ")) a += " -tune hq";
            }
            if (a.Contains("_qsv")) a = QsvPresetRx.Replace(a, "-preset veryslow", 1);
            if (a.Contains("_amf")) a = AmfQualityRx.Replace(a, "-quality quality", 1);
            if (!a.Contains("-sws_flags")) a += " -sws_flags " + ScaleFlags;
            return a;
        }
    }
}
