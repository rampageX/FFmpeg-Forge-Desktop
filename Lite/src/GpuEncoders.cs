using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace FFmpegForge
{
    /// 3.0.1.4 — GPU encoders for Quick Convert. For each codec family, the first hardware encoder that works on this
    /// PC is used: NVIDIA NVENC, AMD AMF, Intel Quick Sync, then Vulkan Video (any recent GPU). Each candidate is
    /// tried once with a tiny test encode; the result is kept for the rest of the session.
    public static class GpuEncoders
    {
        public class Encoder
        {
            public string Name, Args, Vf; public bool Vulkan;
            public Encoder(string name, string args, string vf = null, bool vulkan = false) { Name = name; Args = args; Vf = vf; Vulkan = vulkan; }
        }

        /// Quality: 0 = mastering, 1 = high, 2 = sharing.
        static List<Encoder> Candidates(string family, int quality)
        {
            int cq = new[] { 16, 20, 26 }[Math.Max(0, Math.Min(2, quality))];
            string nvq = " -preset p7 -tune hq -rc vbr -cq " + cq + " -b:v 0 -spatial-aq 1 -temporal-aq 1 -rc-lookahead 32";
            string amfq = " -usage transcoding -quality quality -rc cqp -qp_i " + cq + " -qp_p " + (cq + 2) + " -qp_b " + (cq + 4);
            string qsvq = " -preset veryslow -global_quality " + (cq + 2) + " -look_ahead 1";
            string vkq = " -rc_mode cqp -qp " + (cq + 2);
            var l = new List<Encoder>();
            // 3.0.1.5: quality 0 = no quality loss. NVIDIA NVENC encodes mathematically lossless; AMD AMF, Intel Quick
            // Sync and Vulkan Video have no lossless mode and are used at their best quality (QP 0 / 1).
            if (quality == 0)
            {
                const string nvll = " -preset p7 -tune lossless";
                const string amf0 = " -usage transcoding -quality quality -rc cqp -qp_i 0 -qp_p 0 -qp_b 0";
                const string qsv0 = " -preset veryslow -global_quality 1";
                const string vk0 = " -rc_mode cqp -qp 0";
                switch (family)
                {
                    case "h264-8":
                        l.Add(new Encoder("NVIDIA NVENC lossless", "-c:v h264_nvenc" + nvll + " -profile:v high444p -pix_fmt yuv420p"));
                        l.Add(new Encoder("NVIDIA NVENC lossless 4:4:4", "-c:v h264_nvenc" + nvll + " -profile:v high444p -pix_fmt yuv444p"));
                        l.Add(new Encoder("AMD AMF (best quality)", "-c:v h264_amf" + amf0 + " -profile:v high -pix_fmt yuv420p"));
                        l.Add(new Encoder("Intel Quick Sync (best quality)", "-c:v h264_qsv" + qsv0 + " -profile:v high -pix_fmt nv12"));
                        l.Add(new Encoder("Vulkan Video (best quality)", "-c:v h264_vulkan" + vk0 + " -profile:v high", "format=nv12,hwupload", true));
                        return l;
                    case "h264-10":
                        l.Add(new Encoder("NVIDIA NVENC lossless", "-c:v h264_nvenc" + nvll + " -profile:v high444p -pix_fmt p010le"));
                        l.Add(new Encoder("NVIDIA NVENC (best quality)", "-c:v h264_nvenc -preset p7 -tune hq -rc constqp -qp 0 -profile:v high10 -pix_fmt p010le"));
                        return l;
                    case "h265-8":
                        l.Add(new Encoder("NVIDIA NVENC lossless", "-c:v hevc_nvenc" + nvll + " -profile:v main -pix_fmt yuv420p"));
                        l.Add(new Encoder("AMD AMF (best quality)", "-c:v hevc_amf" + amf0 + " -profile:v main -pix_fmt yuv420p"));
                        l.Add(new Encoder("Intel Quick Sync (best quality)", "-c:v hevc_qsv" + qsv0 + " -profile:v main -pix_fmt nv12"));
                        l.Add(new Encoder("Vulkan Video (best quality)", "-c:v hevc_vulkan" + vk0 + " -profile:v main", "format=nv12,hwupload", true));
                        return l;
                    case "h265-10":
                        l.Add(new Encoder("NVIDIA NVENC lossless", "-c:v hevc_nvenc" + nvll + " -profile:v main10 -pix_fmt p010le"));
                        l.Add(new Encoder("AMD AMF (best quality)", "-c:v hevc_amf" + amf0 + " -profile:v main10 -pix_fmt p010le"));
                        l.Add(new Encoder("Intel Quick Sync (best quality)", "-c:v hevc_qsv" + qsv0 + " -profile:v main10 -pix_fmt p010le"));
                        l.Add(new Encoder("Vulkan Video (best quality)", "-c:v hevc_vulkan" + vk0 + " -profile:v main10", "format=p010le,hwupload", true));
                        return l;
                    case "webm":     // no lossless GPU mode for VP9 / AV1: best quality
                        l.Add(new Encoder("Intel Quick Sync VP9 (best quality)", "-c:v vp9_qsv -preset veryslow -global_quality 1 -pix_fmt nv12"));
                        l.Add(new Encoder("NVIDIA NVENC AV1 (best quality)", "-c:v av1_nvenc -preset p7 -tune hq -rc constqp -qp 0 -pix_fmt yuv420p"));
                        l.Add(new Encoder("AMD AMF AV1 (best quality)", "-c:v av1_amf" + amf0 + " -pix_fmt yuv420p"));
                        l.Add(new Encoder("Intel Quick Sync AV1 (best quality)", "-c:v av1_qsv" + qsv0 + " -pix_fmt nv12"));
                        l.Add(new Encoder("Vulkan Video AV1 (best quality)", "-c:v av1_vulkan" + vk0, "format=nv12,hwupload", true));
                        return l;
                    case "av1-image":     // AV1 GPU encoders have no lossless mode: best quality
                        l.Add(new Encoder("NVIDIA NVENC (best quality)", "-c:v av1_nvenc -preset p7 -tune hq -rc constqp -qp 0 -pix_fmt yuv420p"));
                        l.Add(new Encoder("AMD AMF (best quality)", "-c:v av1_amf" + amf0 + " -pix_fmt yuv420p"));
                        l.Add(new Encoder("Intel Quick Sync (best quality)", "-c:v av1_qsv" + qsv0 + " -pix_fmt nv12"));
                        l.Add(new Encoder("Vulkan Video (best quality)", "-c:v av1_vulkan" + vk0, "format=nv12,hwupload", true));
                        return l;
                    case "hevc-image":
                        l.Add(new Encoder("NVIDIA NVENC lossless", "-c:v hevc_nvenc" + nvll + " -profile:v main -pix_fmt yuv420p"));
                        l.Add(new Encoder("AMD AMF (best quality)", "-c:v hevc_amf" + amf0 + " -profile:v main -pix_fmt yuv420p"));
                        l.Add(new Encoder("Intel Quick Sync (best quality)", "-c:v hevc_qsv" + qsv0 + " -profile:v main -pix_fmt nv12"));
                        l.Add(new Encoder("Vulkan Video (best quality)", "-c:v hevc_vulkan" + vk0 + " -profile:v main", "format=nv12,hwupload", true));
                        return l;
                }
            }
            switch (family)
            {
                case "h264-8":
                    l.Add(new Encoder("NVIDIA NVENC", "-c:v h264_nvenc" + nvq + " -bf 3 -profile:v high -pix_fmt yuv420p"));
                    l.Add(new Encoder("AMD AMF", "-c:v h264_amf" + amfq + " -profile:v high -pix_fmt yuv420p"));
                    l.Add(new Encoder("Intel Quick Sync", "-c:v h264_qsv" + qsvq + " -profile:v high -pix_fmt nv12"));
                    l.Add(new Encoder("Vulkan Video", "-c:v h264_vulkan" + vkq + " -profile:v high", "format=nv12,hwupload", true));
                    break;
                case "h264-10":
                    // H.264 10-bit (High 10) on the GPU: NVIDIA RTX 50 series and newer
                    l.Add(new Encoder("NVIDIA NVENC", "-c:v h264_nvenc" + nvq + " -bf 3 -profile:v high10 -pix_fmt p010le"));
                    break;
                case "h265-8":
                    l.Add(new Encoder("NVIDIA NVENC", "-c:v hevc_nvenc" + nvq + " -bf 3 -profile:v main -pix_fmt yuv420p"));
                    l.Add(new Encoder("AMD AMF", "-c:v hevc_amf" + amfq + " -profile:v main -pix_fmt yuv420p"));
                    l.Add(new Encoder("Intel Quick Sync", "-c:v hevc_qsv" + qsvq + " -profile:v main -pix_fmt nv12"));
                    l.Add(new Encoder("Vulkan Video", "-c:v hevc_vulkan" + vkq + " -profile:v main", "format=nv12,hwupload", true));
                    break;
                case "h265-10":
                    l.Add(new Encoder("NVIDIA NVENC", "-c:v hevc_nvenc" + nvq + " -bf 3 -profile:v main10 -pix_fmt p010le"));
                    l.Add(new Encoder("AMD AMF", "-c:v hevc_amf" + amfq + " -profile:v main10 -pix_fmt p010le"));
                    l.Add(new Encoder("Intel Quick Sync", "-c:v hevc_qsv" + qsvq + " -profile:v main10 -pix_fmt p010le"));
                    l.Add(new Encoder("Vulkan Video", "-c:v hevc_vulkan" + vkq + " -profile:v main10", "format=p010le,hwupload", true));
                    break;
                case "prores-hq":
                    l.Add(new Encoder("Vulkan (GPU ProRes)", "-c:v prores_ks_vulkan -profile:v hq -vendor apl0", "format=yuv422p10le,hwupload", true));
                    break;
                case "prores-xq":
                    l.Add(new Encoder("Vulkan (GPU ProRes)", "-c:v prores_ks_vulkan -profile:v 4444xq -vendor apl0", "format=yuv444p10le,hwupload", true));
                    break;
                case "ffv1":
                    l.Add(new Encoder("Vulkan (GPU FFV1)", "-c:v ffv1_vulkan -slicecrc 1", "hwupload", true));
                    break;
                case "av1-image":
                    l.Add(new Encoder("NVIDIA NVENC", "-c:v av1_nvenc -preset p7 -tune hq -rc constqp -qp 20 -pix_fmt yuv420p"));
                    l.Add(new Encoder("AMD AMF", "-c:v av1_amf -usage transcoding -quality quality -rc cqp -qp_i 20 -qp_p 20 -pix_fmt yuv420p"));
                    l.Add(new Encoder("Intel Quick Sync", "-c:v av1_qsv -preset veryslow -global_quality 20 -pix_fmt nv12"));
                    l.Add(new Encoder("Vulkan Video", "-c:v av1_vulkan -rc_mode cqp -qp 60", "format=nv12,hwupload", true));
                    break;
                case "webm":
                    // WebM: VP9 on Intel Quick Sync, otherwise AV1 (also a WebM codec) on any GPU with an AV1 encoder
                    l.Add(new Encoder("Intel Quick Sync (VP9)", "-c:v vp9_qsv -preset veryslow -global_quality " + (cq + 2) + " -pix_fmt nv12"));
                    l.Add(new Encoder("NVIDIA NVENC (AV1)", "-c:v av1_nvenc" + nvq + " -pix_fmt yuv420p"));
                    l.Add(new Encoder("AMD AMF (AV1)", "-c:v av1_amf" + amfq + " -pix_fmt yuv420p"));
                    l.Add(new Encoder("Intel Quick Sync (AV1)", "-c:v av1_qsv" + qsvq + " -pix_fmt nv12"));
                    l.Add(new Encoder("Vulkan Video (AV1)", "-c:v av1_vulkan -rc_mode cqp -qp " + (cq * 3 + 4), "format=nv12,hwupload", true));
                    break;
                case "hevc-image":
                    l.Add(new Encoder("NVIDIA NVENC", "-c:v hevc_nvenc -preset p7 -tune hq -rc constqp -qp 18 -profile:v main -pix_fmt yuv420p"));
                    l.Add(new Encoder("AMD AMF", "-c:v hevc_amf -usage transcoding -quality quality -rc cqp -qp_i 18 -qp_p 18 -profile:v main -pix_fmt yuv420p"));
                    l.Add(new Encoder("Intel Quick Sync", "-c:v hevc_qsv -preset veryslow -global_quality 18 -profile:v main -pix_fmt nv12"));
                    l.Add(new Encoder("Vulkan Video", "-c:v hevc_vulkan -rc_mode cqp -qp 18 -profile:v main", "format=nv12,hwupload", true));
                    break;
            }
            return l;
        }

        static readonly Dictionary<string, Encoder> cache = new Dictionary<string, Encoder>();
        static readonly HashSet<string> failed = new HashSet<string>();

        /// The working GPU encoder for this family, or null when this PC has none.
        public static Encoder Find(string family, int quality)
        {
            string key = Runner.FFmpeg + "/" + family + "/" + quality;
            lock (cache)
            {
                Encoder e;
                if (cache.TryGetValue(key, out e)) return e;
                if (failed.Contains(key)) return null;
            }
            foreach (var c in Candidates(family, quality))
                if (Works(c))
                {
                    lock (cache) cache[key] = c;
                    return c;
                }
            lock (cache) failed.Add(key);
            return null;
        }

        /// Tiny test encode: 2 frames of 256x144 to the null muxer.
        static bool Works(Encoder c)
        {
            try
            {
                string enc = c.Args.Split(' ').SkipWhile(a => a != "-c:v").Skip(1).FirstOrDefault();
                if (enc != null && FormatCatalog.Encoders.Count > 0 && !FormatCatalog.HasEncoder(enc)) return false;
                string args = "-hide_banner -nostdin -loglevel error " + (c.Vulkan ? Scaling.VulkanArgs : "") +
                              "-f lavfi -i color=c=gray:s=256x144:r=25:d=0.2 -frames:v 2 " + (c.Vf != null ? "-vf " + c.Vf + " " : "") + c.Args + " -an -f null -";
                var psi = new ProcessStartInfo(Runner.FFmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    var output=p.StandardOutput.ReadToEndAsync(); var errors=p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(20000)) { try { p.Kill(); p.WaitForExit(5000); } catch { } return false; }
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        /// What a family needs, for the error message when no GPU encoder works.
        public static string Requirement(string family)
        {
            switch (family)
            {
                case "h264-10": return "H.264 10-bit is encoded on the GPU only by NVIDIA RTX 50 series cards (NVENC); H.265 10-bit works on more GPUs.";
                case "prores-hq": case "prores-xq": return "ProRes is encoded on the GPU through Vulkan: a recent graphics driver with Vulkan 1.3 is needed.";
                case "ffv1": return "FFV1 is encoded on the GPU through Vulkan: a recent graphics driver with Vulkan 1.3 is needed.";
                case "webm": return "WEBM needs a GPU with a VP9 encoder (Intel Quick Sync) or an AV1 encoder (NVIDIA RTX 40 series or newer, AMD RX 7000 or newer, Intel Arc).";
                case "av1-image": return "AVIF needs a GPU with an AV1 encoder (NVIDIA RTX 40 series or newer, AMD RX 7000 or newer, Intel Arc) or Vulkan Video AV1.";
                default: return "This needs a GPU video encoder: NVIDIA NVENC, AMD AMF, Intel Quick Sync or Vulkan Video, with an up-to-date graphics driver.";
            }
        }
    }
}
