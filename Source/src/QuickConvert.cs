using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 3.0.1.3 — Quick Convert: "FFmpeg Forge" in the Windows Explorer right-click menu.
    /// Right-click one or more media files, pick a preset, and FFmpeg Forge converts them in a small progress window,
    /// without opening the main window. The files are written next to the originals (or in the destination folder
    /// chosen in FFmpeg Forge), never over them.
    public class QuickPreset
    {
        public string Id, Label, FormatLabel, VCodec = "auto";
        public MediaKind Source;          // menu the preset appears in (kind of the right-clicked file)
        public int QualityIdx = 1, AKbps;
        public int BoxW, BoxH;            // 3.0.1.4: output frame (16:9 box), 0 = original size
        public bool Studio;               // 3.0.1.4: mastering preset (codec + resolution submenus)
        public string Group;              // submenu of the video menu ("Web & sharing", "Audio only")
        public string Suffix = "";
        public string PixFmt;             // 3.0.1.4 images: forced pixel format (PNG 8 / 16-bit), "auto-alpha" picks rgb / rgba
        public bool Heic;                 // 3.0.1.4 images: HEVC frame wrapped into .heic
        public string Family;             // 3.0.1.4: GPU encoder family (GpuEncoders), null = no GPU encoder exists for it
        public string CodecKey;           // 4.1: StudioCodec key ("s:<key>:<size>")
        public bool Custom;               // 4.3: custom resolution typed by the user ("c<W>x<H>"): the frame keeps its orientation
        public string Seq;                // 4.1: image sequence from a video ("png" / "jpg")
        public string AOverride;          // 4.1: audio codec forced for the container (AVI: PCM)
        public string Model;              // 3.0.1.5: upscaling model chosen after the resolution (Scaling key or "seedvr2"), null = automatic
        public int GpuQuality;            // 0 mastering, 1 high, 2 sharing        // added to the output name, e.g. " (4K, H.265 10-bit)"
        public QuickPreset(string id, MediaKind src, string label, string format) { Id = id; Source = src; Label = label; FormatLabel = format; }
    }

    /// 3.0.1.4: mastering codecs of the Explorer menu and the output sizes each one offers.
    public class StudioCodec
    {
        public string Key, Label, FormatLabel, VCodec; public int AKbps; public int MaxW;
        static readonly string[] GpuFamilies = { "h264-8", "h264-10", "h265-8", "h265-10", "prores-hq", "prores-xq", "ffv1" };
        public string Family { get { return Key == "heic" ? "hevc-image" : Key == "avif" ? "av1-image" : Array.IndexOf(GpuFamilies, Key) >= 0 ? Key : null; } }
        public string Seq, AOverride, Args, Short;   // 4.1: Short = name added to the output file; image sequence kind, forced audio codec, forced FFmpeg video arguments (CPU encoders)
        public StudioCodec(string key, string label, string format, string vcodec, int akbps, int maxW) { Key = key; Label = label; FormatLabel = format; VCodec = vcodec; AKbps = akbps; MaxW = maxW; }
    }

    public class StudioSize
    {
        public string Key, Label; public int W, H;
        public StudioSize(string key, string label, int w, int h) { Key = key; Label = label; W = w; H = h; }
    }

    public static class QuickConvert
    {
        public static readonly QuickPreset[] Presets =
        {
            new QuickPreset("mp4",       MediaKind.Video, "MP4 — H.264 lossless",                 "MP4 — H.264 + AAC (universal)") { Family = "h264-8", GpuQuality = 0, AKbps = 320, Group = "Web & sharing" },
            new QuickPreset("mp4-hevc",  MediaKind.Video, "MP4 — H.265 lossless",                 "MP4 — H.264 + AAC (universal)") { Family = "h265-8", GpuQuality = 0, AKbps = 320, VCodec = "h265", Group = "Web & sharing" },
            new QuickPreset("mkv",       MediaKind.Video, "MKV — H.264 lossless (Matroska)",      "MKV — Matroska") { Family = "h264-8", GpuQuality = 0, AKbps = 320, Group = "Web & sharing" },
            new QuickPreset("webm",      MediaKind.Video, "WEBM — VP9 / AV1 (best quality)",      "WEBM — VP9 + Opus (web)") { Family = "webm", GpuQuality = 0, AKbps = 320, Group = "Web & sharing" },
            new QuickPreset("mov",       MediaKind.Video, "MOV — H.264 lossless (QuickTime)",     "MOV — QuickTime / Apple") { Family = "h264-8", GpuQuality = 0, AKbps = 320, Group = "Web & sharing" },
            new QuickPreset("gif",       MediaKind.Video, "GIF — animation",                      "GIF — Animation") { Group = "Web & sharing" },
            new QuickPreset("v-mp3",     MediaKind.Video, "MP3 — extract the audio",              "MP3 — MPEG Layer 3") { AKbps = 320, Group = "Audio only" },
            new QuickPreset("v-m4a",     MediaKind.Video, "M4A — extract the audio (AAC)",        "M4A — AAC (Apple / iTunes)") { AKbps = 256, Group = "Audio only" },
            new QuickPreset("v-flac",    MediaKind.Video, "FLAC — extract the audio, lossless",   "FLAC — Lossless") { Group = "Audio only" },
            new QuickPreset("v-wav",     MediaKind.Video, "WAV — extract the audio",              "WAV — PCM 16-bit") { Group = "Audio only" },
            new QuickPreset("mp3",       MediaKind.Audio, "MP3 — 320 kbps",                       "MP3 — MPEG Layer 3") { AKbps = 320 },
            new QuickPreset("m4a",       MediaKind.Audio, "M4A — AAC 256 kbps",                   "M4A — AAC (Apple / iTunes)") { AKbps = 256 },
            new QuickPreset("flac",      MediaKind.Audio, "FLAC — lossless",                      "FLAC — Lossless"),
            new QuickPreset("wav",       MediaKind.Audio, "WAV — PCM 16-bit",                     "WAV — PCM 16-bit"),
            new QuickPreset("opus",      MediaKind.Audio, "OPUS — Opus",                          "OPUS — Opus"),
            new QuickPreset("alac",      MediaKind.Audio, "M4A — ALAC Apple Lossless",            "M4A — ALAC Apple Lossless"),
            new QuickPreset("png",       MediaKind.Image, "PNG — lossless",                       "PNG — Lossless + transparence"),
            new QuickPreset("jpg",       MediaKind.Image, "JPG — photo",                          "JPG — Compressed photo"),
            new QuickPreset("webp",      MediaKind.Image, "WEBP — modern web",                    "WEBP — Modern web"),
            new QuickPreset("avif",      MediaKind.Image, "AVIF — next-gen (AV1)",                "AVIF — Next-gen (AV1)"),
        };

        static QuickPreset FindImage(string id)
        {
            var parts = id.Split(':');
            if (parts.Length != 3) return null;
            var c = StudioImages.FirstOrDefault(x => x.Key == parts[1]);
            var z = SizeOf(parts[2]);
            if (c == null || !SizeOk(c, z)) return null;
            string size = z.W > 0 ? z.Label.Split(new[] { " — " }, StringSplitOptions.None)[0] : "original size";
            var q = new QuickPreset(id, MediaKind.Image, c.Label + "  ·  " + size, c.FormatLabel)
            {
                BoxW = z.W, BoxH = z.H, Studio = true, QualityIdx = 0, Family = c.Family,
                Suffix = " (" + (z.W > 0 ? size + ", " : "") + c.Label.Split(new[] { " — " }, StringSplitOptions.None)[0] + (c.Key == "png8" ? " 8-bit" : c.Key == "png16" ? " 16-bit" : "") + ")"
            };
            q.Custom = CustomSize(z.Key) != null;
            if (c.Key == "png8") q.PixFmt = "8";
            if (c.Key == "png16") q.PixFmt = "16";
            if (c.Key == "heic") { q.Heic = true; q.VCodec = "heicframe"; }
            return q;
        }

        /// Mastering codecs (Explorer menu > Convert with FFmpeg Forge > codec > resolution).
        /// MaxW: largest output width each encoder accepts (FFmpeg / encoder limits measured for 3.0.1.4).
        public static readonly StudioCodec[] StudioCodecs =
        {
            // 5.0: files for everyday use: every other entry is made for quality and gives large files
            new StudioCodec("easy",      "MP4 — plays everywhere (H.264)", "MP4 — H.264 + AAC (universal)",   "h264",     256, 4096) { Short = "MP4", Args = "-c:v libx264 -preset medium -crf 18 -pix_fmt yuv420p" },
            new StudioCodec("small",     "MP4 — light (H.265)",        "MP4 — H.264 + AAC (universal)",        "h265",     192, 7680) { Short = "MP4 light", Args = "-c:v libx265 -preset medium -crf 23 -pix_fmt yuv420p10le -tag:v hvc1 -x265-params log-level=error" },
            new StudioCodec("h264-8",    "H.264 — 8-bit",              "MP4 — H.264 + AAC (universal)",        "h264bd8",  320, 15360),
            new StudioCodec("h264-10",   "H.264 — 10-bit",             "MP4 — H.264 + AAC (universal)",        "h264bd10", 320, 15360),
            new StudioCodec("h265-8",    "H.265 (HEVC) — 8-bit",       "MP4 — H.264 + AAC (universal)",        "h265bd8",  320, 15360),
            new StudioCodec("h265-10",   "H.265 (HEVC) — 10-bit",      "MP4 — H.264 + AAC (universal)",        "h265bd10", 320, 15360),
            new StudioCodec("h266",      "H.266 (VVC) — 10-bit",       "MP4 — H.264 + AAC (universal)",        "h266",     320, 15360),
            new StudioCodec("prores-hq", "Apple ProRes 422 HQ",        "MOV — Apple ProRes 422 HQ",            "auto",     0,   21504),
            new StudioCodec("prores-xq", "Apple ProRes 4444 XQ",       "MOV — Apple ProRes 4444 XQ (alpha)",   "prores_4444xq_video", 0, 21504),
            new StudioCodec("ffv1",      "FFV1 — lossless archive",    "MKV — FFV1 lossless archive",          "auto",     0,   15360),
            // 4.1 (CPU encoders: true lossless when the codec has a lossless mode, otherwise its best quality)
            new StudioCodec("av1",       "AV1 — 10-bit (SVT-AV1, best quality)", "MP4 — H.264 + AAC (universal)", "av1q", 320, 7680) { Short = "AV1 10-bit" },
            new StudioCodec("hevc422",   "HEVC 4:2:2 10-bit — lossless (x265)",  "MKV — Matroska",               "h265", 0, 7680) { Short = "HEVC 422 10-bit lossless", Args = "-c:v libx265 -preset fast -x265-params lossless=1:log-level=error -pix_fmt yuv422p10le" },
            new StudioCodec("hevc444",   "HEVC 4:4:4 10-bit — lossless (x265)",  "MKV — Matroska",               "h265", 0, 7680) { Short = "HEVC 444 10-bit lossless", Args = "-c:v libx265 -preset fast -x265-params lossless=1:log-level=error -pix_fmt yuv444p10le" },
            new StudioCodec("dnxhd",     "Avid DNxHD 10-bit (720p / 1080p)",     "MOV — Avid DNxHR HQ",          "dnxhr", 0, 1920) { Short = "DNxHD 10-bit" },
            new StudioCodec("dnxhr",     "Avid DNxHR HQX 10-bit (4:2:2)",        "MOV — Avid DNxHR HQX (10-bit)", "dnxhr_hqx", 0, 7680) { Short = "DNxHR HQX" },
            new StudioCodec("dnxhr444",  "Avid DNxHR 444 10-bit",                "MOV — Avid DNxHR 444 (10-bit)", "dnxhr_444", 0, 7680) { Short = "DNxHR 444" },
            new StudioCodec("h263",      "H.263 (CIF family)",                   "MOV — QuickTime / Apple",      "mpeg4", 0, 1408) { Short = "H.263", Args = "-c:v h263 -qmin 1 -q:v 1 -pix_fmt yuv420p" },
            new StudioCodec("huffyuv",   "HuffYUV — lossless (AVI)",             "AVI — MPEG-4 + MP3",           "mpeg4", 0, 15360) { Short = "HuffYUV", Args = "-c:v huffyuv", AOverride = "pcm24" },
            new StudioCodec("magicyuv",  "MagicYUV — lossless (AVI)",            "AVI — MPEG-4 + MP3",           "mpeg4", 0, 21504) { Short = "MagicYUV", Args = "-c:v magicyuv", AOverride = "pcm24" },
            new StudioCodec("seqpng",    "PNG sequence — lossless",              "MKV — FFV1 lossless archive",  "ffv1", 0, 30720) { Short = "PNG sequence", Seq = "png" },
            new StudioCodec("seqjpg",    "JPG sequence — best quality",          "MKV — FFV1 lossless archive",  "ffv1", 0, 21504) { Short = "JPG sequence", Seq = "jpg" },
        };

        /// H.263 only accepts the CIF family of sizes.
        public static readonly StudioSize[] H263Sizes =
        {
            new StudioSize("sqcif", "SQCIF — 128 × 96",    128,  96),
            new StudioSize("qcif",  "QCIF — 176 × 144",    176,  144),
            new StudioSize("cif",   "CIF — 352 × 288",     352,  288),
            new StudioSize("4cif",  "4CIF — 704 × 576",    704,  576),
            new StudioSize("16cif", "16CIF — 1408 × 1152", 1408, 1152),
        };
        static IEnumerable<StudioSize> AllSizes { get { return StudioSizes.Concat(H263Sizes); } }
        static StudioSize SizeOf(string key) { return CustomSize(key) ?? AllSizes.FirstOrDefault(x => x.Key == key); }

        /// 4.3: "Personnalisation Resolution" — a size typed by the user, key "c<W>x<H>" (e.g. c2560x1080).
        public const string CustomKey = "custom";
        public const string CustomLabel = "Custom size…";
        public static StudioSize CustomSize(string key)
        {
            if (key == null || key.Length < 4 || key[0] != 'c' || key == CustomKey) return null;
            var p = key.Substring(1).Split('x');
            int w, h;
            if (p.Length != 2 || !int.TryParse(p[0], out w) || !int.TryParse(p[1], out h) || w < 16 || h < 16 || w > 30720 || h > 30720) return null;
            return new StudioSize(key, w + "x" + h + " — custom", w, h);
        }
        public static string CustomKeyOf(int w, int h) { return "c" + w + "x" + h; }

        /// Largest custom width / height a codec accepts (its normal largest size), 0 = no custom size (fixed-size codecs).
        public static int CustomMax(string kind, string codecKey)
        {
            var c = (kind == "i" ? StudioImages : StudioCodecs).FirstOrDefault(x => x.Key == codecKey);
            if (c == null || c.Key == "h263" || c.Key == "dnxhd") return 0;
            return Math.Min(c.MaxW, 21504);
        }

        /// Output frames (16:9; portrait sources get the same frame turned 90°). 22K is 21504 × 12096, the largest
        /// 16:9 picture FFmpeg can process (its frame-size limit), ProRes only.
        public static readonly StudioSize[] StudioSizes =
        {
            new StudioSize("src",   "Original size",           0,     0),
            new StudioSize("720",   "720p — 1280 × 720",       1280,  720),
            new StudioSize("1080",  "1080p — 1920 × 1080",     1920,  1080),
            new StudioSize("4k",    "4K UHD — 3840 × 2160",    3840,  2160),
            new StudioSize("8k",    "8K — 7680 × 4320",        7680,  4320),
            new StudioSize("16k",   "16K — 15360 × 8640",      15360, 8640),
            new StudioSize("22k",   "22K — 21504 × 12096",     21504, 12096),
            // 4.1: 32K, above FFmpeg's frame-size limit: PNG pictures and PNG sequences only (rendered at 16K, enlarged ×2 by Huge32K)
            new StudioSize("32k",   "32K — 30720 × 17280",     30720, 17280),
        };

        public static IEnumerable<StudioSize> SizesFor(StudioCodec c)
        {
            if (c.Key == "h263") return H263Sizes.Reverse();
            if (c.Key == "dnxhd") return StudioSizes.Where(z => z.Key == "720" || z.Key == "1080");
            return StudioSizes.Where(z => z.W <= c.MaxW);
        }
        static bool SizeOk(StudioCodec c, StudioSize z)
        {
            if (z == null) return false;
            if (z.Key.StartsWith("c") && CustomSize(z.Key) != null)
            {
                int max = c.Key == "h263" || c.Key == "dnxhd" ? 0 : Math.Min(c.MaxW, 21504);
                return z.W <= max && z.H <= max;
            }
            return SizesFor(c).Contains(z);
        }

        /// 3.0.1.4: picture formats of the Explorer menu (format > resolution). MaxW: largest width each encoder
        /// accepts (WebP is limited to 16383 px, HEVC encoders to 16K; PNG / JPEG / AVIF go to 22K).
        public static readonly StudioCodec[] StudioImages =
        {
            new StudioCodec("png8",  "PNG — 8-bit",            "PNG — Lossless + transparence", "png8",  0, 30720),
            new StudioCodec("png16", "PNG — 16-bit",           "PNG — Lossless + transparence", "png16", 0, 30720),
            new StudioCodec("jpeg",  "JPEG — photo",           "JPG — Compressed photo",        "jpeg",  0, 21504),
            new StudioCodec("avif",  "AVIF — next-gen (AV1)",  "AVIF — Next-gen (AV1)",         "avif",  0, 21504),
            new StudioCodec("webp",  "WEBP — modern web",      "WEBP — Modern web",             "webp",  0, 15360),
            new StudioCodec("heic",  "HEIC — HEVC image",      "MP4 — H.264 + AAC (universal)", "heic",  0, 15360),
        };

        /// 3.0.1.5: upscaling models offered after the resolution (GPU: libplacebo shaders / scalers, SeedVR2: CUDA).
        // 4.3: ResolveNext Lite, Real-ESRGAN (AnimeVideo v3, General v3, x4plus), NomosUni SPAN, Nomos2 / NomosWebPhoto RealPLKSR and
        // NomosUni DAT removed from the Explorer menu (ResolveNext Lite stays in the AI Upscale section of the main window)
        public static readonly string[] QuickModels = { "winky", "winkyfast", "steppe", "mirnet", "mirnetdn", "cq", "secam", "recavsr", "dvd1080", "heart", "vosr", "flashvsr", "kdsr4", "kdsr2", "kdsr1", "unideblur", "mogenormal", "fxq", "fhq", "f4k", "fsr", "fsr2", "fsr3", "nis", "sgsr", "anime4k", "ewa", "lanczos", "spline", "bicubic", "nearest", "rtxvsr", "rtxhdr", "dlss", "seedvr2", "sv2m0", "sv2m1", "sv2m2", "sv2m3", "sv2m4", "sv2m5", "sv2m6", "sv2m7", "sv2m8", "sv2m9" };      // 4.3: every SeedVR2 model

        /// RTX TrueHDR writes 10-bit HDR10: offered for the 10-bit codecs only.
        static readonly string[] HdrCodecs = { "h265-10", "h266", "prores-hq", "prores-xq", "ffv1" };
        public const string SeedLabel = "SeedVR2 1.4B — AI restoration (NVIDIA CUDA)";

        public const string F4kLabel = "Forge 4KHQ — CRF 0, fine 4K sharpness";
        public const string FxqLabel = "Forge XQ Super — Forge HQ + FSR 1 + 4KHQ, CRF 0 (best quality)";
        public const string FhqLabel = "Forge HQ Upscale — CRF 0, GPU upscaling + sharpening";

        public static string ModelLabel(string key)
        {
            if (key == "fxq") return FxqLabel;
            if (key == "fhq") return FhqLabel;
            if (key == "f4k") return F4kLabel;
            if (key == VhsSecam.Key) return VhsSecam.Label;
            var aim = AiUpscale.Find(key); if (aim != null) return aim.Label;
            if (key == RecaVsr.Key) return RecaVsr.Label;
            if (key == ResolveNextLite.Key) return ResolveNextLite.Label;
            if (key == "seedvr2") return SeedLabel;
            { string sl = SeedEngine.QuickLabel(key); if (sl != null) return sl; }      // 4.3: SeedVR2 3B / 7B / 7B Sharp
            if (key == "rtxvsr") return "NVIDIA RTX Video Super Resolution (AI, RTX GPU)";
            if (key == "rtxhdr") return "NVIDIA RTX TrueHDR (SDR → HDR10) + RTX Video SR";
            if (key == "dlss") return "NVIDIA DLSS Super Resolution (NGX AI)";
            if (key == "fsr3") return "FSR 3 — temporal + frame generation ×2 (generation on CPU)";
            if (key == "fsr2") return "FSR 2 — temporal upscaling";
            return Scaling.Get(key).Label;
        }

        public static string ModelShort(string key)
        {
            switch (key)
            {
                case "fxq": return "Forge XQ Super";
                case "fhq": return "Forge HQ Upscale";
                case "f4k": return "Forge 4KHQ";
                case "secam": return VhsSecam.Short;
                case "recavsr": return RecaVsr.Short;
                case "resolvenextlite": return ResolveNextLite.Short;
                case "nomosdat": case "dvd1080": case "esranime": case "esrgen": case "spanuni": case "plksr": case "plksrphoto": case "esrx4":
                case "winky": case "winkyfast": case "steppe": case "mirnet": case "mirnetdn": case "cq": case "heart": case "vosr": case "unideblur": case "mogenormal": case "kdsr4": case "kdsr2": case "kdsr1": case "flashvsr": return AiUpscale.Find(key).Short;      // 4.3
                case "seedvr2": return "SeedVR2 1.4B";
                case "sv2m0": case "sv2m1": case "sv2m2": case "sv2m3": case "sv2m4": case "sv2m5": case "sv2m6": case "sv2m7": case "sv2m8": case "sv2m9": return SeedEngine.QuickShort(key);
                case "rtxvsr": return "RTX Video SR";
                case "rtxhdr": return "RTX TrueHDR";
                case "dlss": return "DLSS SR";
                case "fsr": return "FSR 1"; case "fsr2": return "FSR 2"; case "fsr3": return "FSR 3";
                case "nis": return "NIS"; case "sgsr": return "SGSR"; case "anime4k": return "Anime4K";
                case "ewa": return "EWA Lanczos Sharp"; case "lanczos": return "Lanczos"; case "spline": return "Spline";
                case "bicubic": return "Bicubic"; case "nearest": return "Nearest";
                default: { if (OpenModelDb.Is(key)) { var od = OpenModelDb.ToModel(key); if (od != null) return od.Short; } return key; }     // 2027.0
            }
        }

        /// Models for a chosen preset id ("s:<codec>:<size>" / "i:<format>:<size>"); null = no model step
        /// (original size, other presets). SeedVR2 up to 4K (VRAM), FSR 2 / 3 for videos only.
        public static List<KeyValuePair<string, string>> ModelChoices(string id, out string title)
        {
            title = null;
            var parts = (id ?? "").Split(':');
            if (parts.Length != 3 || (parts[0] != "s" && parts[0] != "i")) return null;
            var z = SizeOf(parts[2]);
            if (z == null || z.W <= 0) return null;
            bool video = parts[0] == "s";
            var sc = video ? StudioCodecs.FirstOrDefault(x => x.Key == parts[1]) : null;
            bool plain = sc != null && (sc.Seq != null || sc.Key == "h263");     // sequences / H.263: GPU shader models only
            title = "Upscaling model  ·  " + z.Label.Split(new[] { " — " }, StringSplitOptions.None)[0];
            var l = new List<KeyValuePair<string, string>>();
            foreach (var m in QuickModels)
            {
                if (!video && (m == "fsr2" || m == "fsr3")) continue;
                if (SeedEngine.IsQuickKey(m) && z.W > 3840) continue;
                if (m.StartsWith("kdsr") && z.W > 7680) continue;
                if (m == "flashvsr" && z.W > 7680) continue;      // 4.3: Kandinsky ImageSR 2.0: up to 8K (video memory)
                { var am = AiUpscale.Find(m); if (am != null && am.OnlySize != null && parts[2] != am.OnlySize) continue; }
                if (m == RecaVsr.Key && !video) continue;      // 4.3: ReCaVSR is a video model     // 4.3: Forge DVD 1080p: 1080p only
                if (plain && (SeedEngine.IsQuickKey(m) || m == "rtxvsr" || m == "rtxhdr" || m == "dlss")) continue;
                if (m == "rtxvsr" && z.W > 7680) continue;      // NVIDIA RTX Video: up to 8K
                if (m == "rtxhdr" && (!video || z.W > 7680 || !HdrCodecs.Contains(parts[1]))) continue;
                if (m == "dlss" && (!video || z.W > 7680 || !Rtx.NativeDlss)) continue;     // only with an FFmpeg build that has NVIDIA's NGX filter
                l.Add(new KeyValuePair<string, string>(id + ":" + m, ModelLabel(m)));
            }
            return l;
        }

        /// 2027.0: the formats and sizes a model of OpenModelDB can be used for.
        public static bool OmdbSize(string id) { var p = (id ?? "").Split(':'); if (p.Length != 3 || (p[0] != "s" && p[0] != "i")) return false; var c = (p[0] == "s" ? StudioCodecs : StudioImages).FirstOrDefault(x => x.Key == p[1]); var z = SizeOf(p[2]); return c != null && z != null && c.Key != "h263" && z.W <= 21504; }

        /// Ids that open the window: "open:video", "open:image:ai", "last:video" (nothing chosen yet), and those of the menus of 4.x.
        public static bool IsAsk(string id) { return id != null && (id.EndsWith(":?") || id.StartsWith("pick:") || id.StartsWith("open:")); }
        public static void Ask(string id, out MediaKind kind, out string start, out string focus)
        {
            var p = id.Split(':'); string k = p[0] == "open" && p.Length > 1 ? p[1] : p[0] == "i" ? "image" : "video"; kind = k == "image" ? MediaKind.Image : k == "audio" ? MediaKind.Audio : MediaKind.Video; focus = p[0] == "open" && p.Length > 2 ? p[2] : id == "pick:audio" ? "audio" : null;
            start = p[0] == "s" || p[0] == "i" ? p[0] + ":" + p[1] + ":src" : ExplorerMenu.Last(k);
        }
        /// "last:video": the last choice, or the window when there is none.
        public static string Resolve(string id) { if (id == null || !id.StartsWith("last:")) return id; string l = ExplorerMenu.Last(id.Substring(5)); return l != null && (l.StartsWith("demucs:") || Find(l) != null) ? l : "open:" + id.Substring(5); }

        /// Title and choices (preset id, label) of an "ask" id; null when the id is unknown.
        public static List<KeyValuePair<string, string>> Choices(string id, out string title)
        {
            title = null;
            var l = new List<KeyValuePair<string, string>>();
            var parts = (id ?? "").Split(':');
            if (parts.Length != 3 || parts[2] != "?") return null;
            var c = (parts[0] == "s" ? StudioCodecs : parts[0] == "i" ? StudioImages : new StudioCodec[0]).FirstOrDefault(x => x.Key == parts[1]);
            if (c == null) return null;
            title = c.Label;
            foreach (var z in SizesFor(c)) l.Add(new KeyValuePair<string, string>(parts[0] + ":" + c.Key + ":" + z.Key, z.Label));
            if (CustomMax(parts[0], c.Key) > 0) l.Add(new KeyValuePair<string, string>(parts[0] + ":" + c.Key + ":" + CustomKey, CustomLabel));     // 4.3
            return l;
        }

        public static QuickPreset Find(string id)
        {
            // 3.0.1.5: "s:<codec>:<size>:<model>" / "i:<format>:<size>:<model>"
            var pm = (id ?? "").Split(':');
            if (pm.Length == 4 && (pm[0] == "s" || pm[0] == "i"))
            {
                if (OpenModelDb.Is(pm[3]))      // 2027.0: any model of OpenModelDB, also at the original size (the picture then gets the size of the model)
                {
                    var om = OpenModelDb.Get(pm[3]); var ob = om == null || !OmdbSize(pm[0] + ":" + pm[1] + ":" + pm[2]) ? null : Find(pm[0] + ":" + pm[1] + ":" + pm[2]); if (ob == null) return null; ob.Id = id; ob.Model = pm[3]; string osh = ModelShort(pm[3]); ob.Label += "  ·  " + osh;
                    if (ob.Suffix != null && ob.Suffix.EndsWith(")")) ob.Suffix = ob.Suffix.Substring(0, ob.Suffix.Length - 1) + ", " + osh + ")"; return ob;
                }
                if (!QuickModels.Contains(pm[3]) || (pm[0] == "i" && (pm[3] == "fsr2" || pm[3] == "fsr3"))) return null;
                string mt; var allowed = ModelChoices(pm[0] + ":" + pm[1] + ":" + pm[2], out mt);
                if (allowed == null || !allowed.Any(x => x.Key == id)) return null;
                var b = Find(pm[0] + ":" + pm[1] + ":" + pm[2]);
                if (b == null || b.BoxW <= 0 || (SeedEngine.IsQuickKey(pm[3]) && b.BoxW > 3840) || ((pm[3] == "rtxvsr" || pm[3] == "rtxhdr" || pm[3] == "dlss") && b.BoxW > 7680)) return null;
                if ((pm[3] == "rtxhdr" || pm[3] == "dlss") && (pm[0] != "s" || (pm[3] == "rtxhdr" && !HdrCodecs.Contains(pm[1])))) return null;
                b.Id = id; b.Model = pm[3];
                b.Label += "  ·  " + ModelShort(pm[3]);
                if (b.Suffix != null && b.Suffix.EndsWith(")")) b.Suffix = b.Suffix.Substring(0, b.Suffix.Length - 1) + ", " + ModelShort(pm[3]) + ")";
                return b;
            }
            var p = Presets.FirstOrDefault(x => x.Id == id);
            if (p == null && id != null && id.StartsWith("i:")) return FindImage(id);
            if (p != null || id == null || !id.StartsWith("s:")) return p;
            // s:<codec>:<size>
            var parts = id.Split(':');
            if (parts.Length != 3) return null;
            var c = StudioCodecs.FirstOrDefault(x => x.Key == parts[1]);
            var z = SizeOf(parts[2]);
            if (c == null || !SizeOk(c, z)) return null;
            return new QuickPreset(id, MediaKind.Video, c.Label + "  ·  " + (z.W > 0 ? z.Label.Split(new[] { " — " }, StringSplitOptions.None)[0] : "original size"), c.FormatLabel)
            { VCodec = c.VCodec, AKbps = c.AKbps, QualityIdx = 0, BoxW = z.W, BoxH = z.H, Studio = true, Family = c.Family, CodecKey = c.Key, Seq = c.Seq, AOverride = c.AOverride,
              Suffix = " (" + (z.W > 0 ? z.Label.Split(new[] { " — " }, StringSplitOptions.None)[0] + ", " : "") + (c.Short ?? c.Label.Replace(" — ", " ").Replace(" (HEVC)", "").Replace(" (VVC)", "").Replace("Apple ", "").Replace(" lossless archive", "")) + ")",
              Custom = CustomSize(z.Key) != null };
        }

        // ---------------------------------------------------------------------------------------------
        //  Explorer menu (current user only: HKEY_CURRENT_USER\Software\Classes, no administrator rights)
        // ---------------------------------------------------------------------------------------------
        const string VerbName = "FFmpegForge.Convert";
        const string DemucsVerb = "FFmpegForge.AudioDemucs";     // 4.1: "Audio Demucs" entry of audio files (videos: in the video menu)
        const string MenuPrefix = "FFmpegForge.QuickConvert.";      // HKCU\Software\Classes\FFmpegForge.QuickConvert.Video …
        public const string MenuTitle = "FFmpeg Forge";

        static IEnumerable<KeyValuePair<string, MediaKind>> Extensions()
        {
            foreach (var set in new[] { Formats.VideoExt, Formats.AudioExt, Formats.ImageExt })
                foreach (var e in set)
                {
                    var k = Formats.KindFromExt("x." + e);
                    if (k != MediaKind.Unknown) yield return new KeyValuePair<string, MediaKind>(e, k);
                }
        }

        static string Exe { get { try { return Path.GetFullPath(typeof(QuickConvert).Assembly.Location); } catch { return Application.ExecutablePath; } } }
        static string Q(string s) { return "\"" + s + "\""; }

        public static bool IsRegistered
        {
            get
            {
                if (!AppPaths.IsWindows) return false;
                try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\SystemFileAssociations\.mp4\shell\" + VerbName)) return k != null; }
                catch { return false; }
            }
        }

        /// The menu points to another copy / folder of FFmpeg Forge (portable folder moved).
        public static bool RegisteredElsewhere
        {
            get
            {
                if (!AppPaths.IsWindows) return false;
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + MenuPrefix + @"Image\shell\1\command"))
                    {
                        string v = k != null ? k.GetValue("") as string : null;
                        return v != null && v.IndexOf(Exe, StringComparison.OrdinalIgnoreCase) < 0;
                    }
                }
                catch { return false; }
            }
        }

        static void Command(Microsoft.Win32.RegistryKey k, string label, string icon, string args, bool separatorBefore = false)
        {
            k.SetValue("MUIVerb", label); string ico = ExplorerMenu.IconFile(icon); if (ico != null) k.SetValue("Icon", ico);
            k.SetValue("MultiSelectModel", "Player");      // any number of selected files
            if (separatorBefore) k.SetValue("CommandFlags", 0x20, Microsoft.Win32.RegistryValueKind.DWord);
            using (var c = k.CreateSubKey("command")) c.SetValue("", Q(Exe) + " " + args);
        }

        /// The menu was written by another copy or another version of FFmpeg Forge: write it again.
        /// Changes whenever the menu layout changes, so an existing menu is rebuilt (r4: flat menu + resolution window).
        static readonly string MenuStamp = AppInfo.Version + "-r12";

        public static bool NeedsRefresh
        {
            get
            {
                if (!IsRegistered) return false;
                if (RegisteredElsewhere) return true;
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + MenuPrefix + "Video"))
                        return k == null || (k.GetValue("MenuVersion") as string) != MenuStamp;
                }
                catch { return false; }
            }
        }

        public static void Register()
        {
            if (!AppPaths.IsWindows) throw new PlatformNotSupportedException("The Explorer menu is available on Windows.");
            Unregister();
            var cu = Microsoft.Win32.Registry.CurrentUser;
            using (var v = cu.CreateSubKey(@"Software\Classes\" + MenuPrefix + "Video")) v.SetValue("MenuVersion", MenuStamp);
            // 5.0: a short menu, the same for every kind of file: the window, the last choice, one or two direct conversions
            foreach (var kind in new[] { MediaKind.Video, MediaKind.Image, MediaKind.Audio })
                using (var shell = cu.CreateSubKey(@"Software\Classes\" + MenuPrefix + kind + @"\shell"))
                {
                    int n = 1; string kn = ExplorerMenu.KindName(kind); Action<string, string, string, bool, bool> add = (label, icon, args, sep, single) => { using (var k = shell.CreateSubKey((n++).ToString())) { Command(k, label, icon, args + " \"%1\"", sep); if (single) k.SetValue("MultiSelectModel", "Single"); } };
                    add("Convert…", "sliders", "--quick open:" + kn, false, false); add(LastLabel(kn), "refresh", "--quick last:" + kn, false, false);
                    if (kind == MediaKind.Video) { add("To MP4", "film", "--quick s:easy:src", true, false); add("To MP3 (sound only)", "note", "--quick v-mp3", false, false); add("Enlarge or repair with AI…", "sparkle", "--quick open:video:ai", true, false); add("664 AI models (OpenModelDB)…", "search", "--quick open:video:omdb", false, false); add("Stem Studio: voices and instruments…", "wave", "--stems", false, true); add("AutoPilot: analyse and improve…", "ai", "--autopilot", false, true); }
                    else if (kind == MediaKind.Image) { add("To JPEG", "image", "--quick i:jpeg:src", true, false); add("To PNG", "image", "--quick i:png8:src", false, false); add("Enlarge or repair with AI…", "sparkle", "--quick open:image:ai", true, false); add("664 AI models (OpenModelDB)…", "search", "--quick open:image:omdb", false, false); }
                    else { add("To MP3", "note", "--quick mp3", true, false); add("To FLAC (lossless)", "note", "--quick flac", false, false); add("Stem Studio: voices and instruments…", "wave", "--stems", true, true); add("Surround remix 7.1 / Dolby Atmos…", "speaker", "--demucs ?", false, false); }
                    add("Open in FFmpeg Forge", "bolt", "", true, true);
                }
            foreach (var e in Extensions())
                using (var k = cu.CreateSubKey(@"Software\Classes\SystemFileAssociations\." + e.Key + @"\shell\" + VerbName))
                {
                    k.SetValue("MUIVerb", MenuTitle);
                    k.SetValue("Icon", Q(Exe) + ",0");
                    k.SetValue("ExtendedSubCommandsKey", MenuPrefix + e.Value);
                    k.SetValue("MultiSelectModel", "Player");
                }
        }

        static string LastLabel(string kind) { string d = ExplorerMenu.Describe(ExplorerMenu.Last(kind)); return d == "" ? "Same as last time" : "Same as last time: " + d.Replace("&", "&&"); }
        /// The second line of the menu names the last choice.
        public static void UpdateLast(string kind)
        {
            if (!AppPaths.IsWindows) return; string c = kind == "image" ? "Image" : kind == "audio" ? "Audio" : "Video";
            try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + MenuPrefix + c + @"\shell\2", true)) if (k != null) k.SetValue("MUIVerb", LastLabel(kind)); } catch { }
        }

        /// Removes every key the menu created (and only those).
        public static void Unregister()
        {
            if (!AppPaths.IsWindows) return;
            var cu = Microsoft.Win32.Registry.CurrentUser;
            foreach (var e in Extensions())
            {
                string ext = @"Software\Classes\SystemFileAssociations\." + e.Key;
                try { cu.DeleteSubKeyTree(ext + @"\shell\" + VerbName, false); } catch { }
                try { cu.DeleteSubKeyTree(ext + @"\shell\" + DemucsVerb, false); } catch { }
                DeleteIfEmpty(cu, ext + @"\shell");      // the keys created for the menu, only when nothing else uses them
                DeleteIfEmpty(cu, ext);
            }
            try
            {
                using (var classes = cu.OpenSubKey(@"Software\Classes"))
                    if (classes != null)
                        foreach (var n in classes.GetSubKeyNames())
                            if (n.StartsWith(MenuPrefix, StringComparison.OrdinalIgnoreCase))     // the menu containers (and only them)
                                try { cu.DeleteSubKeyTree(@"Software\Classes\" + n, false); } catch { }
            }
            catch { }
            DeleteIfEmpty(cu, @"Software\Classes\SystemFileAssociations");
            try { Directory.Delete(Path.Combine(AppPaths.DataDir, "menu"), true); } catch { }     // the icons of the menu
        }

        static void DeleteIfEmpty(Microsoft.Win32.RegistryKey root, string path)
        {
            try
            {
                using (var k = root.OpenSubKey(path))
                    if (k == null || k.SubKeyCount > 0 || k.ValueCount > 0) return;
                root.DeleteSubKey(path, false);
            }
            catch { }
        }

        // ---------------------------------------------------------------------------------------------
        //  One small window for all the files of a right-click: Explorer starts FFmpeg Forge once per file;
        //  the first copy shows the window and the next ones hand it their file through a local pipe.
        // ---------------------------------------------------------------------------------------------
        // 4.3: the pipe and mutex names carry this build's identity (module version id): a Quick Convert window of an
        // older FFmpegForge.exe still open never receives the right-clicks of a new version (it showed its old lists)
        static string Build { get { try { return typeof(QuickConvert).Assembly.ManifestModule.ModuleVersionId.ToString("N").Substring(0, 8); } catch { return "0"; } } }
        static string PipeName { get { return "FFmpegForge.QuickConvert." + Environment.UserName.GetHashCode().ToString("x8") + "." + Build; } }
        static string MutexName { get { return @"Local\FFmpegForge.QuickConvert." + Build; } }

        /// Entry point for: FFmpegForge.exe --quick <preset> <file> [file…]
        public static void Run(string presetId, string[] files)
        {
            // 4.0 watch folders: --quick <preset> --out <folder> <file…>; the output folder travels with the preset id
            if (files.Length >= 2 && files[0] == "--out") { presetId = presetId + "\t" + files[1]; files = files.Skip(2).ToArray(); }
            presetId = Resolve(presetId);
            string idOnly = presetId.Split('\t')[0];
            if (idOnly.StartsWith("demucs:")) { DemucsQuickForm.Run(idOnly.Substring(7), files); return; }
            if (!IsAsk(idOnly) && Find(idOnly) == null) { MessageBox.Show("Unknown preset: " + idOnly, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            bool first;
            using (var m = new Mutex(true, MutexName, out first))
            {
                if (!first)
                {
                    if (SendToHost(presetId, files)) return;
                    // the window is closing: wait for it and become the new host
                    try { first = m.WaitOne(5000); } catch (AbandonedMutexException) { first = true; }
                    if (!first) return;
                }
                var form = new QuickForm();
                foreach (var f in files) form.Add(presetId, f);
                var server = new Thread(() => Serve(form)) { IsBackground = true };
                server.Start();
                Application.Run(form);
                try { m.ReleaseMutex(); } catch { }
            }
        }

        static bool SendToHost(string preset, string[] files)
        {
            for (int attempt = 0; attempt < 100; attempt++)     // up to about 30 s: the first copy may still be starting
            {
                try
                {
                    using (var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                    {
                        c.Connect(200);
                        var b = Encoding.UTF8.GetBytes(preset + "\n" + string.Join("\n", files) + "\n");
                        c.Write(b, 0, b.Length);
                        c.Flush();
                        return true;
                    }
                }
                catch { Thread.Sleep(100); }
            }
            return false;
        }

        static void Serve(QuickForm form)
        {
            while (!form.IsDisposed && !form.Ready) Thread.Sleep(50);     // files are added once the window exists
            while (!form.IsDisposed)
            {
                try
                {
                    using (var s = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte))
                    {
                        s.WaitForConnection();
                        string text;
                        using (var m = new MemoryStream())
                        {
                            var buf = new byte[8192]; int n;
                            try { while ((n = s.Read(buf, 0, buf.Length)) > 0) m.Write(buf, 0, n); } catch { }     /* the sender has gone: keep what arrived */
                            text = Encoding.UTF8.GetString(m.ToArray());
                        }
                        var lines = text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim('\r')).ToArray();
                        if (lines.Length < 2) continue;
                        string id = lines[0], id0 = lines[0].Split('\t')[0];
                        if (!IsAsk(id0) && Find(id0) == null) continue;
                        foreach (var f in lines.Skip(1))
                        {
                            string ff = f;
                            try { form.BeginInvoke((Action)(() => form.Add(id, ff))); } catch { }
                        }
                    }
                }
                catch { Thread.Sleep(200); }
            }
        }

        // ---------------------------------------------------------------------------------------------
        //  Conversion (the same CommandBuilder as the main window, with the preset's settings)
        // ---------------------------------------------------------------------------------------------
        static Dictionary<string, string> settings;
        internal static Dictionary<string, string> Settings
        {
            get
            {
                if (settings != null) return settings;
                var d = new Dictionary<string, string>();
                try
                {
                    string p = Path.Combine(AppPaths.DataDir, "settings.ini");
                    if (File.Exists(p))
                        foreach (var line in File.ReadAllLines(p, Encoding.UTF8))
                        {
                            int i = line.IndexOf('=');
                            if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1);
                        }
                }
                catch { }
                settings = d;
                return d;
            }
        }

        public static bool InitFFmpeg()
        {
            string saved; Settings.TryGetValue("ffmpeg", out saved);
            string saved0; if (string.IsNullOrEmpty(AiDenoise.Dir) && Settings.TryGetValue("ai_dn_dir", out saved0)) AiDenoise.Dir = saved0;      // 2027.0: the AI runtime installed in another folder
            return Runner.AutoDetect(saved);
        }

        /// SeedVR2 folder chosen in FFmpeg Forge (or the default install).
        public static void InitSeed()
        {
            string v;
            if (Settings.TryGetValue("seed_dir", out v)) SeedEngine.Dir = v;
            if (SeedEngine.ScriptDir(SeedEngine.Dir) == null && SeedEngine.ScriptDir(SeedEngine.DefaultInstallDir) != null) SeedEngine.Dir = SeedEngine.DefaultInstallDir;
        }

        /// The picture fitted into the chosen frame (even size), e.g. 1280×720 into 4K → 3840×2160.
        public static bool FitSize(QuickPreset p, Job job, out int ow, out int oh)
        {
            ow = oh = 0;
            int bw = p.BoxW, bh = p.BoxH, w = job.Width, h = job.Height;
            if (w <= 0 || h <= 0 || bw <= 0) return false;
            if (h > w && !p.Custom) { int t = bw; bw = bh; bh = t; }
            double f = Math.Min((double)bw / w, (double)bh / h);
            ow = (int)Math.Round(w * f); oh = (int)Math.Round(h * f);
            ow -= ow % 2; oh -= oh % 2;
            return ow >= 16 && oh >= 16;
        }

        /// Short side SeedVR2 restores to: the picture fitted into the chosen frame.
        public static int SeedTarget(QuickPreset p, Job job)
        {
            int bw = p.BoxW, bh = p.BoxH, w = job.Width, h = job.Height;
            if (w <= 0 || h <= 0 || bw <= 0) return 0;
            if (h > w && !p.Custom) { int t = bw; bw = bh; bh = t; }
            double f = Math.Min((double)bw / w, (double)bh / h);
            int ow = (int)Math.Round(w * f), oh = (int)Math.Round(h * f);
            ow -= ow % 2; oh -= oh % 2;
            return Math.Min(ow, oh);
        }

        static IEnumerable<string> Words(string a) { return (a ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); }

        /// 3.0.1.5 SeedVR2 video: the final encode fed by SeedVR2's frames (raw RGB on stdin): fitted into the exact
        /// frame (bars like a Blu-ray), BT.709, GPU encoder of the preset, audio from the source.
        public static void SeedEncode(QuickPreset p, ConvSettings s, Job job, string output, List<string> pre, List<string> post)
        {
            int bw = p.BoxW, bh = p.BoxH;
            if (job.Height > job.Width && !p.Custom) { int t = bw; bw = bh; bh = t; }
            var fmt = s.Format;
            string vkey = s.VCodec != null && s.VCodec != "auto" ? s.VCodec : fmt.VCodec;
            bool even = CommandBuilder.NeedsEven(vkey) || s.ForceVideoArgs != null;
            pre.AddRange(new[] { "-hide_banner", "-y", "-loglevel", "error" });
            if (s.ForceVulkan) pre.AddRange(Words(Scaling.VulkanArgs));
            string vf = "scale=" + bw + ":" + bh + ":force_original_aspect_ratio=decrease:flags=lanczos" + (even ? ":force_divisible_by=2" : "") +
                        ",pad=" + bw + ":" + bh + ":(ow-iw)/2:(oh-ih)/2:color=black,setsar=1,scale=out_color_matrix=bt709:out_range=tv,format=yuv444p10le" +
                        (string.IsNullOrEmpty(s.AppendVf) ? "" : "," + s.AppendVf);
            post.AddRange(new[] { "-i", job.Path, "-map", "0:v:0" });
            string akey = s.ACodec != null && s.ACodec != "auto" ? s.ACodec : fmt.ACodec;
            if (akey == null || akey == "none" || (job.Probed && !job.HasAudio)) post.Add("-an");
            else { post.AddRange(new[] { "-map", "1:a:0?" }); post.AddRange(Words(CommandBuilder.AudioArgs(akey, s.AKbps))); }
            post.AddRange(new[] { "-vf", vf });
            post.AddRange(Words(s.ForceVideoArgs ?? CommandBuilder.VideoArgs(vkey, s, fmt.Ext)));
            post.AddRange(new[] { "-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709", "-sn", "-shortest" });
            post.AddRange(Words(fmt.Extra));
            post.AddRange(new[] { "-strict", "-2", output });
        }

        /// 4.0 watch folders: output folder of the file being converted (set by the conversion thread), null = the usual rule.
        [ThreadStatic] public static string CurrentOut;

        public static string OutputFolder(string src)
        {
            if (!string.IsNullOrEmpty(CurrentOut)) { try { Directory.CreateDirectory(CurrentOut); return CurrentOut; } catch { } }
            string same, dir;
            if (Settings.TryGetValue("samedir", out same) && same == "0" && Settings.TryGetValue("outdir", out dir) && !string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                return dir;
            return Path.GetDirectoryName(src);
        }

        public static ConvSettings SettingsFor(QuickPreset p) { string e; return SettingsFor(p, null, out e); }

        /// GPU encoder for the preset (NVENC, AMF, Quick Sync or Vulkan Video), applied to the settings.
        static bool ApplyGpuEncoder(QuickPreset p, ConvSettings s, string extra, out string error)
        {
            error = null;
            if (p.Family == null) return true;                      // no GPU encoder exists for this format
            var e = GpuEncoders.Find(p.Family, p.GpuQuality);
            if (e == null) { error = "No GPU encoder for " + p.Label + " on this PC. " + GpuEncoders.Requirement(p.Family); return false; }
            bool hevc = e.Args.Contains("hevc_");
            bool apple = s.Format.Ext == "mp4" || s.Format.Ext == "mov" || s.Format.Ext == "m4v";
            s.ForceVideoArgs = e.Args + (hevc && apple && !p.Heic ? " -tag:v hvc1" : "") + (extra ?? "");
            s.AppendVf = e.Vf;
            s.ForceVulkan = e.Vulkan;
            s.GpuName = e.Name;
            return true;
        }

        /// Settings of a preset for this file — GPU only (3.0.1.4): resizing with libplacebo on the GPU (FSR 1 for
        /// enlargements: EASU edge-directed upscaling + RCAS sharpening; EWA Lanczos for reductions) and encoding with
        /// the GPU's video encoder. Videos are fitted into the exact 16:9 frame with black bars, like a Blu-ray.
        public static ConvSettings SettingsFor(QuickPreset p, Job job, out string error)
        {
            error = null;
            var fmt = Formats.All.FirstOrDefault(x => x.Label == p.FormatLabel);
            if (fmt == null) { error = "This preset's format is not available in your FFmpeg build."; return null; }
            var s = new ConvSettings { Format = fmt, VCodec = p.VCodec, QualityIdx = p.QualityIdx, AKbps = p.AKbps };
            s.ScaleFidelity = false; s.ScaleFullChroma = false;      // keep exactly the chosen codec / bit depth
            if (p.Source == MediaKind.Image) return ImageSettings(p, s, job, out error);
            if (p.Source != MediaKind.Video) return s;
            if (!ApplyGpuEncoder(p, s, null, out error))
            {
                if (!IsForgeHqModel(p.Model) && p.BoxW > 0) return null;
                error = null;       // 5.0: without a GPU encoder and at the original size, the CPU encoder of the codec: the conversion no longer fails
                if (p.Family == "webm") s.ForceVideoArgs = "-c:v libvpx-vp9 -b:v 0 -crf 24 -row-mt 1 -deadline good -cpu-used 3 -pix_fmt yuv420p";
                // 4.3: Forge HQ Upscale runs on the CPU: without a GPU encoder, the CPU encoder of the codec (CRF 0)
            }
            // 3.0.1.5, no quality loss: lossless audio (ALAC in MP4 / MOV, FLAC in MKV); WEBM only allows Opus (510 kb/s)
            string fa = fmt.ACodec ?? "";
            bool light = p.CodecKey == "easy" || p.CodecKey == "small";      // 5.0: everyday files keep AAC
            if (!light && p.Id != "v-m4a" && p.Id != "v-mp3") if (fa == "aac" || fa == "mp3" || fa == "ac3" || fa == "eac3" || fa == "vorbis") s.ACodec = fmt.Ext == "mkv" ? "flac" : "alac";
            if (fa == "opus") s.AKbps = job != null && job.AudioChannels == 1 ? 256 : 510;
            if (!p.Studio) return s;
            int bw = p.BoxW, bh = p.BoxH;
            s.PresetIdx = bw >= 7680 ? 3 : 4;                       // H.266 (CPU encoder): slow up to 4K, medium above
            // 3.0.1.5: H.266 has no lossless mode (libvvenc): its best quality, QP 0
            if (p.VCodec == "h266") s.ForceVideoArgs = System.Text.RegularExpressions.Regex.Replace(CommandBuilder.VideoArgs("h266", s, fmt.Ext), @"-qp \d+", "-qp 0");
            // 4.1: CPU codecs of the Explorer menu (lossless when the codec has a lossless mode, otherwise its best quality)
            var sc = p.CodecKey != null ? StudioCodecs.FirstOrDefault(x => x.Key == p.CodecKey) : null;
            if (sc != null && sc.Args != null) s.ForceVideoArgs = sc.Args;
            if (p.CodecKey == "dnxhd") s.ForceVideoArgs = "-c:v dnxhd -b:v " + (p.BoxH <= 720 ? "90M" : "185M") + " -pix_fmt yuv422p10le";     // DNxHD 10-bit: one bit budget per frame size
            if (p.AOverride != null) s.ACodec = p.AOverride;
            if (p.Seq != null)
            {
                s.ACodec = "none"; s.KeepSubs = false;
                bool alpha = HasAlpha(job);
                s.ForceVideoArgs = p.Seq == "png" ? "-c:v png -pix_fmt " + (alpha ? "rgba" : "rgb24") : "-c:v mjpeg -qmin 1 -qmax 1 -q:v 1 -pix_fmt yuvj444p";
                s.CustomArgs = "-f image2";
            }
            if (bw <= 0 || job == null) return s;
            int w = job.Width, h = job.Height;
            if (w > 0 && h > w && p.CodecKey != "h263" && p.CodecKey != "dnxhd" && !p.Custom) { int t = bw; bw = bh; bh = t; }    // portrait video: portrait frame (H.263 / DNxHD: fixed sizes)
            s.ResW = bw; s.ResH = bh; s.ScaleMode = 1;              // fit + bars to the exact frame
            double f = w > 0 && h > 0 ? Math.Min((double)bw / w, (double)bh / h) : 2;
            s.ScaleEnabled = true;
            s.ScaleFactor = 0;                                      // the Resolution setting decides the size
            s.ScaleType = f > 1.05 ? "fsr" : "ewa";                 // both run on the GPU (Vulkan)
            s.ScaleSharpness = Math.Max(bw, bh) >= 3840 ? 85 : 70;  // crisper for 4K and more (Blu-ray / UHD look)
            if (IsForgeHqModel(p.Model)) { string keep = p.CodecKey == "easy" || p.CodecKey == "small" ? s.ForceVideoArgs : null; ApplyForgeHq(s, IsK4(p.Model), IsFastModel(p.Model), p.Model == "fxq"); if (keep != null) s.ForceVideoArgs = keep; return s; }   // 4.3: fit + bars with the Forge HQ scaler (ResW / ResH, ScaleMode 1)
            ApplyModel(p, s, f);
            return s;
        }

        /// 3.0.1.5: the model chosen in the Explorer menu, for enlargements (reductions keep EWA Lanczos). All run on the
        /// GPU through libplacebo; SeedVR2 is handled by QuickForm (its output is then only fitted into the frame).
        static void ApplyModel(QuickPreset p, ConvSettings s, double f)
        {
            if (p.Model == null || SeedEngine.IsQuickKey(p.Model) || p.Model == "rtxvsr" || p.Model == "rtxhdr" || p.Model == "dlss" || f <= 1.05) return;
            s.ScaleType = p.Model;
            if (p.Model == "nearest" || p.Model == "bicubic" || p.Model == "lanczos" || p.Model == "spline") s.ScaleOptimized = true;    // libplacebo (GPU), not swscale
        }

        /// 4.3: "Forge HQ Upscale" of the Explorer menu — the Forge HQ engine: FSR 1 on the GPU for the enlargements when Vulkan works,
        /// otherwise FFmpeg's Lanczos scaler with accurate rounding and
        /// full chroma (CPU), contrast adaptive sharpening after it, and the encoder at its best quality (CRF 0 / CQ 1 / QP 1).
        /// 4.3: Explorer models finished by the Forge HQ engine (CRF 0, Lanczos / GPU upscale, sharpening).
        public static bool IsForgeHqModel(string m) { return m == "fxq" || m == "fhq" || m == "f4k" || m == VhsSecam.Key || m == RecaVsr.Key || m == ResolveNextLite.Key || AiUpscale.Find(m) != null; }
        /// ... with the fine 4K sharpness of Forge 4KHQ
        public static bool IsK4(string m) { return m == "fxq" || m == "f4k" || m == VhsSecam.Key; }

        static void ApplyForgeHq(ConvSettings s, bool k4, bool fast = false, bool xq = false)
        {
            s.HqEngine = true; s.Hq4K = k4 || xq; s.HqFast = fast && !xq; s.HqXq = xq;     // 4.3: Forge XQ Super = Forge HQ + FSR 1 + 4KHQ
            s.ScaleEnabled = false; s.ScaleOptimized = false; s.ScaleFactor = 0;
            if (!string.IsNullOrEmpty(s.ForceVideoArgs)) s.ForceVideoArgs = ForgeHq.Tune(ForgeHq.BestArgs(s.ForceVideoArgs));
            if (fast && !string.IsNullOrEmpty(s.ForceVideoArgs)) s.ForceVideoArgs = ForgeHq.Fast(s.ForceVideoArgs);
        }

        static bool IsFastModel(string m) { var a = AiUpscale.Find(m); return m == RecaVsr.Key || m == ResolveNextLite.Key || (a != null && a.FastEncode); }

        static bool HasAlpha(Job job)
        {
            string f = (job != null ? job.PixFmt : null) ?? "";
            return f.StartsWith("rgba") || f.StartsWith("bgra") || f.StartsWith("argb") || f.StartsWith("abgr") || f.StartsWith("ya") ||
                   f.StartsWith("yuva") || f.StartsWith("gbrap") || f == "pal8";
        }

        /// Pictures: fitted inside the frame (no bars on photos), resized on the GPU like the videos. HEIC and AVIF are
        /// encoded by the GPU's HEVC / AV1 encoder; PNG, JPEG and WEBP have no GPU encoder (the file is written by
        /// FFmpeg after the GPU processing).
        static ConvSettings ImageSettings(QuickPreset p, ConvSettings s, Job job, out string error)
        {
            error = null;
            s.ImgQuality = 100;
            bool alpha = HasAlpha(job);
            // 3.0.1.5, no quality loss: WEBP lossless; JPEG has no lossless mode: its best quality (q 1, full 4:4:4 colour)
            if (p.FormatLabel.StartsWith("WEBP")) s.ForceVideoArgs = CommandBuilder.ImageArgs("webpll", 100);
            if (p.FormatLabel.StartsWith("JPG")) s.ForceVideoArgs = "-c:v mjpeg -qmin 1 -qmax 1 -q:v 1 -pix_fmt yuvj444p";
            if (p.PixFmt == "8") s.CustomArgs = "-pix_fmt " + (alpha ? "rgba" : "rgb24");
            if (p.PixFmt == "16") s.CustomArgs = "-pix_fmt " + (alpha ? "rgba64be" : "rgb48be");
            if (p.Heic) s.StillDuration = 1;
            if (p.Heic && !ApplyGpuEncoder(p, s, " -color_primaries bt709 -color_trc iec61966-2-1 -colorspace smpte170m -tag:v hvc1 -frames:v 1", out error)) return null;
            if (p.FormatLabel.StartsWith("AVIF"))
            {
                if (!ApplyGpuEncoder(p, s, " -frames:v 1", out error))
                {
                    if (!IsForgeHqModel(p.Model)) return null;
                    error = null;       // 4.3: Forge HQ Upscale without an AV1 GPU encoder: AV1 still picture on the CPU (libaom)
                }
                else
                s.AppendVf = "crop=trunc(iw/2)*2:trunc(ih/2)*2" + (s.AppendVf != null ? "," + s.AppendVf : "");     // AV1 4:2:0: even size
            }
            int bw = p.BoxW, bh = p.BoxH;
            if (bw <= 0 || job == null || job.Width <= 0 || job.Height <= 0) return s;
            int w = job.Width, h = job.Height;
            if (h > w && !p.Custom) { int t = bw; bw = bh; bh = t; }
            double f = Math.Min((double)bw / w, (double)bh / h);
            s.ScaleEnabled = true;
            s.ScaleType = f > 1.05 ? "fsr" : "ewa";                 // GPU (Vulkan)
            s.ScaleFactor = f;                                      // exact fit, no bars
            s.ScaleSharpness = Math.Max(bw, bh) >= 3840 ? 85 : 70;
            if (IsForgeHqModel(p.Model))
            {
                // 4.3: exact fit, no bars, with the Forge HQ scaler (even size for the 4:2:0 formats)
                bool even = p.Heic || p.FormatLabel.StartsWith("AVIF");
                int ow = Math.Max(1, (int)Math.Round(w * f)), oh = Math.Max(1, (int)Math.Round(h * f));
                if (even) { ow += ow % 2; oh += oh % 2; }
                s.ResW = ow; s.ResH = oh; s.ScaleMode = 0;
                ApplyForgeHq(s, IsK4(p.Model), IsFastModel(p.Model), p.Model == "fxq");
                return s;
            }
            ApplyModel(p, s, f);
            return s;
        }

        /// Free output path next to the source: name.ext, name (2).ext… — never the source itself, never an existing file.
        public static string OutputPath(string src, ConvSettings s, string suffix = "", string extOverride = null)
        {
            string dir = OutputFolder(src), name = Path.GetFileNameWithoutExtension(src) + (suffix ?? ""), ext = "." + (extOverride ?? s.Format.Ext);
            string p = Path.Combine(dir, name + ext);
            for (int n = 2; File.Exists(p) || string.Equals(Path.GetFullPath(p), Path.GetFullPath(src), StringComparison.OrdinalIgnoreCase); n++)
                p = Path.Combine(dir, name + " (" + n + ")" + ext);
            return p;
        }
    }

    /// The small Quick Convert window: one line per file, overall progress, Cancel / Open folder / Close.
    public class QuickForm : Form
    {
        class Item { public QuickPreset Preset; public string Path, Output, OutDir, Status = "Waiting"; public double Progress; public bool Done, Failed; }

        readonly List<Item> items = new List<Item>();
        readonly Cards list;
        readonly ProgressBar2 bar;
        readonly Label status;
        readonly FlatBtn bCancel, bOpen, bClose;
        Thread worker;
        string pendingTemp;
        volatile bool cancel;
        string lastFolder;
        bool ffmpegOk;

        /// One card per file: name, what is made of it, progress. A click opens the result or says what went wrong.
        class Cards : Control
        {
            readonly QuickForm f; int top, hover = -1; readonly Font fName = new Font("Segoe UI Semibold", 10f), fSub = new Font("Segoe UI", 9f);
            public Cards(QuickForm form) { f = form; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Bg; }
            public static int RowH { get { return Theme.S(70); } }
            int Max { get { return Math.Max(0, f.items.Count * RowH + Theme.S(8) - Height); } }
            public void Follow() { int i = f.items.FindIndex(x => !x.Done); if (i >= 0 && hover < 0) { int y = i * RowH; if (y < top || y + RowH > top + Height) top = Math.Min(Max, y); } Invalidate(); }
            int At(int y) { int i = (y + top - Theme.S(4)) / RowH; return y + top < Theme.S(4) || i >= f.items.Count ? -1 : i; }
            protected override void OnMouseMove(MouseEventArgs e) { int h = At(e.Y); if (h == hover) return; hover = h; Cursor = h >= 0 && f.items[h].Done ? Cursors.Hand : Cursors.Default; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); }
            protected override void OnMouseWheel(MouseEventArgs e) { top = Math.Max(0, Math.Min(Max, top - Math.Sign(e.Delta) * RowH)); Invalidate(); }
            protected override void OnMouseClick(MouseEventArgs e) { int i = At(e.Y); if (i >= 0) f.Click_(f.items[i]); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; const TextFormatFlags one = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
                for (int i = 0; i < f.items.Count; i++)
                {
                    int y = Theme.S(4) + i * RowH - top; if (y + RowH < 0 || y > Height) continue; var it = f.items[i]; bool run = !it.Done && it.Status != "Waiting"; Color c = it.Failed ? Theme.Error : it.Done ? Theme.Success : run ? Theme.Cyan : Theme.Muted;
                    var box = new RectangleF(Theme.S(12) + 0.5f, y + 3.5f, Width - Theme.S(24) - 1, RowH - 7); using (var p = Theme.Round(box, Theme.S(7))) { using (var b = new SolidBrush(i == hover && it.Done ? Theme.CardHover : Theme.Panel)) g.FillPath(b, p); using (var pen = new Pen(run ? Theme.BlueDeep : Theme.Border)) g.DrawPath(pen, p); }
                    Icons.Draw(g, it.Failed ? "error" : it.Done ? "check" : run ? "process" : "clock", new RectangleF(box.X + Theme.S(14), y + (RowH - Theme.S(24)) / 2f, Theme.S(24), Theme.S(24)), c); int x = (int)box.X + Theme.S(52), w = (int)box.Right - x - Theme.S(14); bool prep = run && RunStatus.Active; string pn = run && !prep ? RunStatus.Note : null, st = it.Failed ? it.Status == "Cancelled" ? "Cancelled" : "Failed, click to see why" : it.Done ? "Done, click to show the file" : prep ? RunStatus.Head : it.Status;
                    int sw = Math.Min(w / 2, TextRenderer.MeasureText(g, st, fSub, new Size(4000, 200), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + 4); TextRenderer.DrawText(g, System.IO.Path.GetFileName(it.Path), fName, new Rectangle(x, y + Theme.S(10), w - sw - Theme.S(12), Theme.S(22)), Theme.Text, one); TextRenderer.DrawText(g, st, fSub, new Rectangle(x + w - sw, y + Theme.S(10), sw, Theme.S(22)), c, one | TextFormatFlags.Right);
                    TextRenderer.DrawText(g, it.Done && it.Output != null ? System.IO.Path.GetFileName(it.Output) : prep && RunStatus.Detail != null ? RunStatus.Detail : "To " + f.Say(it.Preset) + (pn == null ? "" : "  ·  " + pn), fSub, new Rectangle(x, y + Theme.S(31), w, Theme.S(18)), Theme.Muted, one);
                    if (run) { var br = new RectangleF(x, y + RowH - Theme.S(15), w, Theme.S(4)); if (prep) { RunStatus.Paint(g, br, Theme.Card, Theme.Cyan); continue; } using (var p = Theme.Round(br, Theme.S(2))) using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p); if (it.Progress > 0) { br.Width = Math.Max(Theme.S(4), (float)(w * Math.Min(1, it.Progress))); using (var p = Theme.Round(br, Theme.S(2))) using (var b = new SolidBrush(Theme.Cyan)) g.FillPath(b, p); } }
                }
            }
        }
        string Say(QuickPreset p) { string d = ExplorerMenu.Describe(p.Id != null && p.Id.StartsWith("v-") ? p.Id.Substring(2) : p.Id); return d == "" ? p.Label : d; }
        void Click_(Item it)
        {
            string why; if (it.Failed) { lock (errors) if (!errors.TryGetValue(it, out why)) return; MessageBox.Show(this, Path.GetFileName(it.Path) + "\n\n" + (why.Length > 1500 ? why.Substring(why.Length - 1500) : why), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            else if (it.Done && it.Output != null) Reveal(it.Output);
        }
        void Fit()
        {
            var wa = (Ready ? Screen.FromControl(this) : Screen.FromPoint(Cursor.Position)).WorkingArea; int h = Theme.S(58) + Theme.S(96) + Theme.S(8) + Math.Max(1, Math.Min(6, items.Count)) * Cards.RowH; if (ClientSize.Height == h && Left > 0) return; ClientSize = new Size(ClientSize.Width, h); Location = new Point(wa.Right - Width - Theme.S(16), wa.Bottom - Height - Theme.S(16));
        }

        /// True once the window is shown: until then the files wait (a question asked earlier would block the hand-over of the next files).
        public volatile bool Ready;

        public QuickForm()
        {
            Text = AppInfo.Name + ": conversion";
            Font = new Font("Segoe UI", 9f);
            BackColor = Theme.Bg; ForeColor = Theme.Text;
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            ClientSize = new Size(Theme.S(620), Theme.S(232));
            StartPosition = FormStartPosition.Manual; Opacity = 0;     // shown with the first file: never an empty window behind the choice
            AppIcon.Apply(this);

            var head = new Panel { Dock = DockStyle.Top, Height = Theme.S(58), BackColor = Theme.Side };
            head.Paint += (s, e) =>
            {
                var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; Header.DrawLogo(g, new RectangleF(Theme.S(16), Theme.S(11), Theme.S(36), Theme.S(36)));
                using (var f1 = new Font("Segoe UI Semibold", 12f)) TextRenderer.DrawText(g, "Conversion", f1, new Point(Theme.S(64), Theme.S(8)), Theme.Text, TextFormatFlags.NoPadding); using (var f2 = new Font("Segoe UI", 9f)) TextRenderer.DrawText(g, "Your original files are never changed.", f2, new Point(Theme.S(64), Theme.S(32)), Theme.Muted, TextFormatFlags.NoPadding); using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, 0, head.Height - 1, head.Width, head.Height - 1);
            };
            list = new Cards(this) { Dock = DockStyle.Fill };
            var foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(96), BackColor = Theme.Side, Padding = new Padding(Theme.S(16), Theme.S(10), Theme.S(16), Theme.S(10)) };
            status = new Label { Dock = DockStyle.Top, Height = Theme.S(22), ForeColor = Theme.Muted, Text = "Starting…" };
            bar = new ProgressBar2 { Dock = DockStyle.Top, Height = Theme.S(6) };
            var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(40), FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, Theme.S(4), 0, 0) };
            bClose = new FlatBtn("Close") { Width = Theme.S(96), Height = Theme.S(34), Margin = new Padding(Theme.S(8), 0, 0, 0) };
            bOpen = new FlatBtn("Show in folder") { Icon = "folder", Width = Theme.S(150), Height = Theme.S(34), Margin = new Padding(Theme.S(8), 0, 0, 0), Enabled = false };
            bCancel = new FlatBtn("Stop") { Width = Theme.S(90), Height = Theme.S(34), Margin = new Padding(Theme.S(8), 0, 0, 0) };
            bClose.Click += (s, e) => Close();
            bOpen.Click += (s, e) => { if (lastFolder != null) Reveal(lastFolder); };
            bCancel.Click += (s, e) => { cancel = true; bCancel.Enabled = false; status.Text = "Stopping…"; };
            btns.Controls.Add(bClose); btns.Controls.Add(bOpen); btns.Controls.Add(bCancel);
            foot.Controls.Add(btns); foot.Controls.Add(bar); foot.Controls.Add(status);
            status.BringToFront(); bar.BringToFront();
            Controls.Add(list); Controls.Add(foot); Controls.Add(head); list.BringToFront(); Fit();
            ffmpegOk = QuickConvert.InitFFmpeg();
            // 5.1: download and loading of the models, twice a second (nothing else moves during that time)
            var tick = new System.Windows.Forms.Timer { Interval = 400 }; bool was = false;
            tick.Tick += (s, e) =>
            {
                bool on = RunStatus.Active && worker != null && worker.IsAlive && !cancel; if (on || was || RunStatus.Note != null) list.Invalidate();
                if (on) { status.Text = RunStatus.Downloading ? RunStatus.Hint : "Preparing the model…"; if (items.Count == 1) bar.Value = Math.Max(0, RunStatus.Percent); } else if (was) { status.Text = cancel ? "Stopping…" : "Converting…"; UpdateFooter(); }
                was = on;
            };
            tick.Start(); Disposed += (s, e) => tick.Dispose();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (worker != null && worker.IsAlive && !cancel)
            {
                if (MessageBox.Show(this, "A conversion is running. Stop it and close?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { e.Cancel = true; return; }
                cancel = true;
            }
            base.OnFormClosing(e);
        }

        // files of one right-click arrive one per process: one window asks once, the answer is reused while
        // files of the same click keep arriving (a few seconds)
        readonly List<KeyValuePair<string, string>> startup = new List<KeyValuePair<string, string>>();
        readonly Dictionary<string, List<string>> asking = new Dictionary<string, List<string>>();
        readonly Dictionary<string, KeyValuePair<string, DateTime>> answered = new Dictionary<string, KeyValuePair<string, DateTime>>();

        public void Add(string id, string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (id.Contains("\t"))     // 4.0 watch folders: "<preset>\t<output folder>", always a full preset (no window to ask)
            {
                if (!Ready) { startup.Add(new KeyValuePair<string, string>(id, path)); return; }
                var parts = id.Split('\t');
                var wp = QuickConvert.Find(parts[0]);
                if (wp != null) Enqueue(wp, path, parts[1]);
                return;
            }
            if (!Ready) { startup.Add(new KeyValuePair<string, string>(id, path)); return; }
            if (!QuickConvert.IsAsk(id)) { var p = QuickConvert.Find(id); if (p != null) Enqueue(p, path); return; }
            List<string> waiting;
            if (asking.TryGetValue(id, out waiting)) { waiting.Add(path); return; }
            KeyValuePair<string, DateTime> a;
            if (answered.TryGetValue(id, out a) && (DateTime.Now - a.Value).TotalSeconds < 4)
            {
                answered[id] = new KeyValuePair<string, DateTime>(a.Key, DateTime.Now);
                if (a.Key != null) { var p = QuickConvert.Find(a.Key); if (p != null) Enqueue(p, path); }
                CloseIfIdle();
                return;
            }
            var paths = new List<string> { path };
            asking[id] = paths;
            string pick = null, start, focus; MediaKind kind; QuickConvert.Ask(id, out kind, out start, out focus);
            using (var f = new ConvertForm(kind, start, focus, paths))
                if (f.ShowDialog(Visible ? this : null) == DialogResult.OK) pick = f.Choice;
            if (pick != null) ExplorerMenu.SaveLast(ExplorerMenu.KindName(kind), pick.StartsWith("v-") ? pick.Substring(2) : pick);
            if (pick != null && pick.StartsWith("demucs:"))
            {
                try { System.Diagnostics.Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--demucs " + pick.Substring(7) + " " + string.Join(" ", paths.Select(x => "\"" + x + "\"").ToArray())) { UseShellExecute = false }); } catch { }
                pick = null;
            }
            asking.Remove(id);
            answered[id] = new KeyValuePair<string, DateTime>(pick, DateTime.Now);
            if (pick != null) { var p = QuickConvert.Find(pick); if (p != null) foreach (var x in paths) Enqueue(p, x); }
            CloseIfIdle();
        }

        /// Nothing was chosen and nothing is queued: the progress window is not needed.
        void CloseIfIdle()
        {
            if (items.Count == 0 && asking.Count == 0)
            {
                var t = new System.Windows.Forms.Timer { Interval = 4500 };
                t.Tick += (s, e) => { t.Stop(); t.Dispose(); if (items.Count == 0 && asking.Count == 0 && !IsDisposed) Close(); };
                t.Start();
            }
        }

        public void Enqueue(QuickPreset p, string path) { Enqueue(p, path, null); }

        public void Enqueue(QuickPreset p, string path, string outDir)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (items.Any(i => !i.Done && i.Preset == p && string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))) return;
            var it = new Item { Preset = p, Path = path, OutDir = outDir };
            items.Add(it); Fit(); if (Opacity < 1) Opacity = 1; list.Invalidate();
            cancel = false;
            StartWorker();
            UpdateFooter();
        }

        void StartWorker()
        {
            if (!Ready) return;            // started from OnShown once the window exists
            if (worker == null || !worker.IsAlive)
            {
                worker = new Thread(Work) { IsBackground = true };
                worker.Start();
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e); Ready = true;
            StartWorker();
            var first = startup.ToList(); startup.Clear();
            if (first.Count > 0) BeginInvoke((Action)(() => { foreach (var x in first) Add(x.Key, x.Value); }));
        }

        void UI(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch { } }

        void UpdateFooter()
        {
            int total = items.Count, done = items.Count(i => i.Done);
            double prog = total == 0 ? 0 : items.Sum(i => i.Done ? 1.0 : i.Progress) / total;
            bar.Value = prog;
            bool busy = worker != null && worker.IsAlive && done < total;
            bCancel.Enabled = busy && !cancel;
            bOpen.Enabled = lastFolder != null;
            int failed = items.Count(i => i.Failed);
            if (!busy) status.Text = (done - failed) + " of " + total + " file(s) converted" + (failed > 0 ? "  ·  " + failed + " failed" : "") + ".";
        }

        void SetRow(Item it, string st)
        {
            it.Status = st;
            UI(() => { list.Follow(); UpdateFooter(); });
        }

        void Work()
        {
            while (true)
            {
                Item it = null;
                Invoke((Action)(() => { it = items.FirstOrDefault(i => !i.Done); }));
                if (it == null) break;
                if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); continue; }
                Convert(it);
                if (pendingTemp != null) { VhsSecam.Cleanup(pendingTemp); pendingTemp = null; }     // 4.3: VHS SECAM intermediates
            }
            UI(() =>
            {
                UpdateFooter();
                // 3.0.1.5: the window closes by itself when every file is converted (it stays open to show a failure)
                if (items.Count > 0 && items.All(i => i.Done && !i.Failed)) { var t = new System.Windows.Forms.Timer { Interval = 4000 }; t.Tick += (s, e) => { t.Stop(); t.Dispose(); if (!IsDisposed && (worker == null || !worker.IsAlive) && items.All(i => i.Done && !i.Failed)) Close(); }; t.Start(); }
            });
        }

        /// Photoshop plug-in: one picture, without the window. Returns the file written, or null (err: why).
        internal string One(string id, string path, string outDir, Action<string, double> say, Func<bool> stop, out string err)
        {
            err = null; var p = QuickConvert.Find(id); if (p == null) { err = "This size is not possible with this model."; return null; }
            var it = new Item { Preset = p, Path = path, OutDir = outDir }; cancel = false; bool over = false;
            var watch = new Thread(() =>
            {
                while (!over)
                {
                    if (stop()) cancel = true; string head = RunStatus.Active ? RunStatus.Head : null, det = RunStatus.Detail; double pc = RunStatus.Percent;
                    if (head != null) say(head + (det != null ? "\n" + det : ""), pc >= 0 ? pc : -1); else say(it.Status, it.Progress > 0 ? it.Progress : -1); Thread.Sleep(250);
                }
            }) { IsBackground = true }; watch.Start();
            try { Convert(it); } catch (Exception ex) { it.Failed = true; lock (errors) errors[it] = ex.Message; }
            finally { over = true; watch.Join(1500); if (pendingTemp != null) { VhsSecam.Cleanup(pendingTemp); pendingTemp = null; } }
            if (it.Failed || it.Output == null || !File.Exists(it.Output)) { lock (errors) errors.TryGetValue(it, out err); err = err ?? it.Status; return null; }
            return it.Output;
        }

        void Convert(Item it)
        {
            QuickConvert.CurrentOut = it.OutDir;     // 4.0 watch folders
            UI(() => status.Text = "Converting " + Path.GetFileName(it.Path));
            if (!ffmpegOk) { Fail(it, "FFmpeg was not found: open FFmpeg Forge once and choose \"FFmpeg location…\"."); return; }
            if (!File.Exists(it.Path)) { Fail(it, "File not found."); return; }
            SetRow(it, "Analysing…");
            var job = new Job { Path = it.Path, Kind = Formats.KindFromExt(it.Path) };
            Runner.Probe(job);
            if (it.Preset.Studio && it.Preset.Source == MediaKind.Video && !job.HasVideo) { Fail(it, "This file has no video picture."); return; }
            string lastErr = null, serr;
            int code = -2;
            SeedEngine.Plan seedPic = null;
            string rtxPic = null;
            if (it.Preset.Model == "rtxvsr" || it.Preset.Model == "rtxhdr")
            {
                if (!Rtx.HasDriver) { Fail(it, "NVIDIA RTX Video needs ForgeRTX.exe next to FFmpegForge.exe (re-extract the FFmpeg Forge archive) and Windows."); return; }
                int rw, rh;
                if (!QuickConvert.FitSize(it.Preset, job, out rw, out rh)) { Fail(it, "Could not read the picture size (ffprobe)."); return; }
                if (it.Preset.Source == MediaKind.Video) { ConvertRtxVideo(it, job, rw, rh, it.Preset.Model == "rtxhdr"); return; }
                // picture: RTX Video Super Resolution writes a PNG at the frame size, then it is converted like any picture
                rtxPic = Path.Combine(Path.GetTempPath(), "FFmpegForge-rtx-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png");
                var ts = new ConvSettings { Format = Formats.All.FirstOrDefault(x => x.Label == "PNG — Lossless + transparence"), RtxVsr = true, RtxOutW = rw, RtxOutH = rh, ImgQuality = 100 };
                string perr;
                var pplan = ts.Format == null ? null : Rtx.PlanDriver(job, ts, rtxPic, out perr);
                if (pplan == null) { Fail(it, "NVIDIA RTX Video could not prepare this picture."); return; }
                SetRow(it, "RTX Video Super Resolution…");
                code = Rtx.RunDriver(pplan, pr => { }, l => { }, () => cancel, out lastErr);
                if (code != 0 || !File.Exists(rtxPic))
                {
                    try { if (File.Exists(rtxPic)) File.Delete(rtxPic); } catch { }
                    if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; }
                    Fail(it, "NVIDIA RTX Video failed (it needs an NVIDIA RTX GPU and an up-to-date driver with \"RTX Video Enhancement\").\n\n" + (lastErr ?? "").Trim()); return;
                }
                job = new Job { Path = rtxPic, Kind = MediaKind.Image };
                Runner.Probe(job);
            }
            if (SeedEngine.IsQuickKey(it.Preset.Model))
            {
                QuickConvert.InitSeed();
                string ierr;
                if (!EnsureSeed(it, out ierr)) { if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; } Fail(it, ierr); return; }
                int seedShort = QuickConvert.SeedTarget(it.Preset, job);
                if (seedShort <= 0) { Fail(it, "Could not read the picture size (ffprobe)."); return; }
                if (it.Preset.Source == MediaKind.Video) { ConvertSeedVideo(it, job, seedShort); return; }
                // picture: SeedVR2 restores it to the frame size, then it is converted like any picture
                seedPic = SeedEngine.BuildQuickImage(job, seedShort, out serr, SeedEngine.QuickModelFor(it.Preset.Model));
                if (seedPic == null) { Fail(it, serr); return; }
                SetRow(it, SeedEngine.QuickShort(it.Preset.Model) + "…");
                code = SeedEngine.RunQuick(seedPic, false, pr => { it.Progress = pr * 0.9; SetRow(it, SeedEngine.QuickShort(it.Preset.Model) + "  " + (int)Math.Round(pr * 100) + " %"); }, l => { }, () => cancel, out lastErr);
                if (code != 0)
                {
                    SeedEngine.CleanupQuick(seedPic);
                    if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; }
                    Fail(it, "SeedVR2 failed. Full log: " + Path.Combine(Path.GetTempPath(), "FFmpegForge-SeedVR2-last.log") + "\n\n" + (lastErr ?? "").Trim()); return;
                }
                job = new Job { Path = seedPic.SeedOut, Kind = MediaKind.Image };
                Runner.Probe(job);
            }
            if (it.Preset.Model == RecaVsr.Key)
            {
                // 4.3: ReCaVSR — deinterlacing when needed, square pixels, then ReCaVSR (its own encode, sound kept),
                // then the normal Forge HQ fit into the frame below
                string miss = RecaVsr.Missing();
                if (miss != null) { Fail(it, miss); return; }
                if (it.Preset.Source == MediaKind.Image || job.Kind == MediaKind.Image) { Fail(it, "ReCaVSR is a video model."); return; }
                string tmp = Path.Combine(Path.GetTempPath(), "FFmpegForge-ReCaVSR-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try { Directory.CreateDirectory(tmp); } catch (Exception ex) { Fail(it, ex.Message); return; }
                pendingTemp = tmp;
                string derr;
                var src = VhsSecam.Deinterlace(job, tmp, true, (st, pr) => SetRow(it, st), l => { if (l.Contains("failed")) LogError(it, "ReCaVSR (recovered)", l); }, () => cancel, out derr);
                if (src == null) { if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; } Fail(it, "ReCaVSR: " + derr); return; }
                double sar = AiUpscale.Sar(job);
                int srw = src.Width, srh = src.Height;
                bool square = Math.Abs(sar - 1) > 0.01 && srw > 0;
                if (square || !src.Path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || !string.Equals(src.VideoCodec, "h264", StringComparison.OrdinalIgnoreCase))
                {
                    // ReCaVSR reads its input with PyAV and counts the frames from the container: given an MKV it mis-counts and
                    // stops ("size of tensor a must match"). Its input is therefore always a lossless H.264 MP4, with square
                    // pixels for anamorphic sources (DVD, DV, VHS captures) since ReCaVSR keeps the pixel shape it is given.
                    int nw = square ? (int)Math.Round(srw * sar) : srw; nw += nw % 2; int nh = srh + srh % 2;
                    string sq = Path.Combine(tmp, "recavsr-input.mp4"), serr2;
                    SetRow(it, "Preparing the video for ReCaVSR…");
                    int c2 = Runner.Run("-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats -i \"" + src.Path + "\" -map 0:v:0 -map 0:a? -vf \"scale=" + nw + ":" + nh +
                                        ":flags=lanczos+accurate_rnd+full_chroma_int+full_chroma_inp,setsar=1,format=yuv420p\" -c:v libx264 -qp 0 -preset ultrafast -c:a aac -b:a 320k -sn -movflags +faststart \"" + sq + "\"",
                                        src.Duration, p => { }, l => { }, () => cancel, out serr2);
                    if (c2 != 0 || !File.Exists(sq)) { if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; } Fail(it, "ReCaVSR: " + (serr2 ?? "").Trim()); return; }
                    src = new Job { Path = sq, Kind = MediaKind.Video }; Runner.Probe(src);
                }
                int bw = it.Preset.BoxW, bh = it.Preset.BoxH;
                if (src.Height > src.Width && !it.Preset.Custom) { int t = bw; bw = bh; bh = t; }
                double scale = RecaVsr.ScaleFor(src.Width, src.Height, bw, bh);
                string rout = Path.Combine(tmp, "recavsr.mp4"), rerr;
                SetRow(it, "ReCaVSR ×" + scale.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + ": loading the model…");
                var rsw = Stopwatch.StartNew();
                int rc = RecaVsr.Run(src.Path, rout, scale, pr =>
                {
                    it.Progress = pr * 0.85;
                    double el = rsw.Elapsed.TotalSeconds;
                    SetRow(it, "ReCaVSR " + (int)Math.Round(pr * 100) + " %" + (pr > 0.02 ? "  ·  about " + TimeSpan.FromSeconds(el / pr - el).ToString(@"h\:mm\:ss") + " left" : ""));
                }, null, () => cancel, out rerr);
                if (rc != 0)
                {
                    if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; }
                    Fail(it, "ReCaVSR failed: " + (rerr ?? "").Trim()); return;
                }
                job = new Job { Path = rout, Kind = MediaKind.Video };
                Runner.Probe(job);
            }
            if (it.Preset.Model == ResolveNextLite.Key)
            {
                // 4.3: ResolveNext Lite (Visual Enhancer, VE_CLI.exe) — single-step AI restoration + upscale (x1 / x2 / x4),
                // then the normal Forge HQ fit into the frame below. Videos: batches of frames, sound kept; pictures: PNG.
                string rnMiss = ResolveNextLite.Missing();
                if (rnMiss != null) { Fail(it, rnMiss); return; }
                bool rnPic = it.Preset.Source == MediaKind.Image || job.Kind == MediaKind.Image;
                int rnW = it.Preset.BoxW, rnH = it.Preset.BoxH;
                if (job.Height > job.Width && !it.Preset.Custom) { int t = rnW; rnW = rnH; rnH = t; }
                int rnScale = ResolveNextLite.ScaleFor(job.Width, job.Height, rnW, rnH);
                string rnErr;
                var rnStage = ResolveNextLite.Build(job, rnScale, -1, rnPic, out rnErr);
                if (rnStage == null) { Fail(it, "ResolveNext Lite: " + rnErr); return; }
                try { Directory.CreateDirectory(rnStage.TempDir); } catch (Exception ex) { Fail(it, ex.Message); return; }
                pendingTemp = rnStage.TempDir;
                SetRow(it, "ResolveNext Lite ×" + rnScale + ": loading the model…");
                var rnWatch = Stopwatch.StartNew();
                string rnLast;
                int rnCode = VisionEngine.Run(rnStage.Plan, q =>
                {
                    it.Progress = q * 0.85;
                    double el = rnWatch.Elapsed.TotalSeconds;
                    SetRow(it, "ResolveNext Lite ×" + rnScale + "  " + (int)Math.Round(q * 100) + " %" + (q > 0.02 && !rnPic ? "  ·  about " + TimeSpan.FromSeconds(el / q - el).ToString(@"h\:mm\:ss") + " left" : ""));
                }, l => { }, () => cancel, out rnLast);
                if (rnCode != 0 || !File.Exists(rnStage.Intermediate))
                {
                    if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; }
                    string rnTxt = (rnLast ?? "").Trim();
                    string rnWhy = ResolveNextLite.Explain(rnTxt);
                    if (rnWhy != null) { Fail(it, rnWhy + "\n\nVisual Enhancer said: " + rnTxt); return; }
                    Fail(it, "ResolveNext Lite failed (Visual Enhancer, VE_CLI.exe):\n" + rnTxt); return;
                }
                job = new Job { Path = rnStage.Intermediate, Kind = rnPic ? MediaKind.Image : MediaKind.Video };
                Runner.Probe(job);
            }
            var aiModel = AiUpscale.Find(it.Preset.Model);
            if (aiModel != null)
            {
                // 4.3: NomosUni DAT x4 — pictures: a x4 PNG then the normal conversion; videos: one pass (ConvertAiVideo)
                string miss = AiUpscale.Missing(aiModel);          // 4.3: Explorer models (HEART, VOSR, UniMotionDeblur, MoGe-2) have their own check
                if (miss != null && aiModel.Engine != null && aiModel.Engine != "omdbx")
                {
                    // 4.3: offered right here (like SeedVR2): install, wait for the console window, then convert
                    string ierr;
                    if (!EnsureExplorerModel(it, aiModel, out ierr)) { if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; } Fail(it, aiModel.Short + ": " + ierr); return; }
                    miss = AiUpscale.Missing(aiModel);
                }
                if (miss != null && OpenModelDb.Is(aiModel.Key))      // 2027.0: the AI runtime is offered right here
                {
                    string re; if (!AiRuntimeSetup.Ensure(aiModel.Short, t => { var a = DialogResult.No; Invoke((Action)(() => a = MessageBox.Show(this, t, AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question))); return a == DialogResult.Yes; }, t => SetRow(it, t), () => cancel, out re)) { if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; } Fail(it, aiModel.Short + ": " + re); return; } miss = null;
                }
                if (miss != null) { Fail(it, aiModel.Short + ": " + miss); return; }
                string merr;
                string mpath = AiUpscale.EnsureModel(aiModel, (st, pr) => { it.Progress = pr * 0.05; SetRow(it, st + " " + (int)Math.Round(pr * 100) + " %"); }, () => cancel, out merr, it.Preset.Source == MediaKind.Image || job.Kind == MediaKind.Image);
                if (mpath == null) { if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; } Fail(it, aiModel.Short + ": " + merr); return; }
                string tmp = Path.Combine(Path.GetTempPath(), "FFmpegForge-NomosDAT-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try { Directory.CreateDirectory(tmp); } catch (Exception ex) { Fail(it, ex.Message); return; }
                pendingTemp = tmp;
                bool pic = it.Preset.Source == MediaKind.Image || job.Kind == MediaKind.Image;
                Job src = job;
                string preVf = null; int rn = 0, rd = 0;
                if (!pic && aiModel.Dvd)
                {
                    // DVD: NTSC film (3:2 pull-down) -> inverse telecine in the decoder; interlaced video -> bwdif in the decoder
                    SetRow(it, "Analysing the fields…");
                    string fdet;
                    string ft = RestoreScan.ScanField(job, () => cancel, out fdet);
                    if (ft == "telecine" && job.FpsNum > 0 && job.FpsDen > 0) { preVf = AiUpscale.Ivtc; rn = job.FpsNum * 4; rd = job.FpsDen * 5; }
                    else
                    {
                        // fast: bwdif in the same pass (no separate QTGMC step), same frame rate (half the AI work of double rate)
                        bool flag = job.IsInterlaced;
                        if (ft.StartsWith("interlaced") || (ft == "unknown" && flag)) preVf = "bwdif=mode=send_frame:parity=auto:deint=all";
                        else if (ft == "mixed") preVf = "bwdif=mode=send_frame:parity=auto:deint=interlaced";
                    }
                }
                if (!pic && !aiModel.Dvd)
                {
                    string derr;
                    src = VhsSecam.Deinterlace(job, tmp, aiModel.Dvd, (st, pr) => SetRow(it, st), l => { if (l.Contains("failed")) LogError(it, aiModel.Short + " (recovered)", l); }, () => cancel, out derr);
                    if (src == null) { if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; } Fail(it, aiModel.Short + ": " + derr); return; }
                }
                double sar = AiUpscale.Sar(job);
                int bw = it.Preset.BoxW, bh = it.Preset.BoxH;
                if (job.Height > job.Width && !it.Preset.Custom) { int t = bw; bw = bh; bh = t; }
                int iw, ih;
                AiUpscale.InputSize(aiModel, src, sar, bw, bh, out iw, out ih);
                int os = AiUpscale.OutScale(aiModel, iw, ih, bw, bh);
                if (bw <= 0)      // 2027.0, original size: the size of the model, within what the format can hold
                {
                    var oc = (pic ? QuickConvert.StudioImages : QuickConvert.StudioCodecs).FirstOrDefault(x => x.Key == it.Preset.Id.Split(':')[1]); int mx = Math.Min(oc == null ? 16384 : oc.MaxW, 21504); if (!pic && mx > 8192 && it.Preset.CodecKey != null && !it.Preset.CodecKey.StartsWith("prores") && it.Preset.CodecKey != "ffv1") mx = 8192; double big = Math.Max(iw, ih) * (double)os;
                    if (big > mx) { Fail(it, aiModel.Short + ": the result would be " + iw * os + " × " + ih * os + ", more than this format can hold (" + mx + "). Choose a size in the list instead of the original size."); return; }
                }
                if (!pic) { ConvertAiVideo(it, aiModel, mpath, job, src, iw, ih, preVf, rn, rd, os); return; }
                string png = Path.Combine(tmp, "nomosdat.png");
                var plan = AiUpscale.Plan(aiModel, mpath, src, iw, ih, true, null, "-frames:v 1 -update 1 \"" + png + "\"", null, 0, 0, os);
                SetRow(it, aiModel.Short + " (" + iw * os + " x " + ih * os + ")…");
                code = Rtx.RunDriver(plan, pr => { }, l => { string cs = CqEnhancer.StatusOf(l); if (cs != null) SetRow(it, cs); }, () => cancel, out lastErr);
                if (code != 0 || !File.Exists(png))
                {
                    if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; }
                    Fail(it, aiModel.Short + " failed (code " + code + "):\n" + (lastErr ?? "").Trim()); return;
                }
                job = new Job { Path = png, Kind = MediaKind.Image };
                Runner.Probe(job);
            }
            if (it.Preset.Model == VhsSecam.Key)
            {
                // 4.3: Forge VHS SECAM 4K — deinterlacing, SECAM / VHS repair and AI denoise first, then the 4KHQ conversion below
                string vtmp, verr;
                var rj = VhsSecam.Restore(job, it.Preset.Source == MediaKind.Image, (st, pr) => { it.Progress = pr * 0.7; SetRow(it, st); }, l => { if (l.Contains("failed")) LogError(it, "VHS SECAM (recovered)", l); }, () => cancel, out vtmp, out verr);
                pendingTemp = vtmp;
                if (rj == null)
                {
                    if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; }
                    Fail(it, "VHS SECAM restoration: " + verr); return;
                }
                job = rj;
            }
            SetRow(it, "Checking the GPU…");
            var s = QuickConvert.SettingsFor(it.Preset, job, out serr);
            if (s == null) { Fail(it, serr); return; }
            if (it.Preset.BoxW > 21504) { Convert32K(it, job, s); return; }        // 4.1: 32K (PNG / PNG sequence)
            if (it.Preset.Seq != null) { ConvertSeq(it, job, s); return; }          // 4.1: PNG / JPG sequence
            if (it.Preset.Model == "dlss")
            {
                // 3.0.1.6: NVIDIA DLSS Super Resolution through the NGX filter of the FFmpeg build (isr_cuda / dlpp_drv_cuda),
                // like the DLSS option of the main window; the frame / bars come from the Resolution setting
                int dw, dh;
                if (!Rtx.NativeDlss) { Fail(it, "DLSS Super Resolution needs an FFmpeg build with NVIDIA's NGX filter (isr_cuda / dlpp_drv_cuda); the bundled FFmpeg does not have it. Use NVIDIA RTX Video Super Resolution instead."); return; }
                if (!QuickConvert.FitSize(it.Preset, job, out dw, out dh)) { Fail(it, "Could not read the picture size (ffprobe)."); return; }
                s.ScaleEnabled = false;
                s.Dlss = true; s.RtxEnginePref = "native";
                s.DlssScale = Math.Max(1.0, Math.Min(4.0, (double)dw / Math.Max(1, job.Width)));
            }
            it.Output = QuickConvert.OutputPath(it.Path, s, it.Preset.Suffix, it.Preset.Heic ? "heic" : null);
            // HEIC: the GPU writes one HEVC frame into a temporary MP4, HeifWriter turns it into the .heic file
            string target = it.Preset.Heic ? Path.Combine(Path.GetTempPath(), "FFmpegForge-heic-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mp4") : it.Output;
            double expected; string err;
            string args = CommandBuilder.Build(job, s, target, out expected, out err);
            if (args == null) { Fail(it, err ?? "This file cannot be converted with this preset."); return; }
            string tag = (s.ScaleEnabled ? (s.ScaleType == "fsr" ? "FSR" : "GPU scaling") : "") + (s.GpuName != null ? (s.ScaleEnabled ? " + " : "") + s.GpuName : "");
            if (s.HqEngine) tag = (it.Preset.Model == VhsSecam.Key ? "VHS SECAM 4K" : s.HqXq ? "Forge XQ Super" : s.Hq4K ? "Forge 4KHQ" : "Forge HQ") + (tag.Length > 0 ? " + " + tag : "");      // 4.3: Forge HQ Upscale
            SetRow(it, "0 %");
            long lastUi = 0; var sw = Stopwatch.StartNew();
            try
            {
                code = Runner.Run(args, expected, p =>
                {
                    it.Progress = p;
                    long now = sw.ElapsedMilliseconds;
                    if (now - lastUi < 200 && p < 1) return;
                    lastUi = now;
                    SetRow(it, (int)Math.Round(p * 100) + " %" + (tag.Length > 0 ? "  ·  " + tag : ""));
                }, l => { }, () => cancel, out lastErr);
            }
            catch (Exception ex) { code = -2; lastErr = ex.Message; }
            if (code != 0 && !cancel && s.HqEngine && (args.Contains("hwupload_cuda") || args.Contains("libplacebo")))
            {
                // 4.3: the GPU upscale of Forge HQ (CUDA / FSR 1) failed on this PC: the same conversion with the CPU scaler
                LogError(it, "GPU upscale failed, retrying on the CPU", lastErr);
                ForgeHq.GpuOff = true;
                try { if (File.Exists(target)) File.Delete(target); } catch { }
                string args2 = CommandBuilder.Build(job, s, target, out expected, out err);
                if (args2 != null)
                {
                    args = args2;
                    SetRow(it, "Retrying on the CPU…");
                    try { code = Runner.Run(args, expected, p => { it.Progress = p; SetRow(it, (int)Math.Round(p * 100) + " %  ·  CPU scaling"); }, l => { }, () => cancel, out lastErr); }
                    catch (Exception ex) { code = -2; lastErr = ex.Message; }
                }
            }
            if (it.Preset.Heic)
            {
                if (code == 0 && File.Exists(target))
                    try { string herr = HeifWriter.FromMp4(target, it.Output, 0, 0, false); if (herr != null) { code = 3; lastErr = herr; } }
                    catch (Exception ex) { code = 3; lastErr = "HEIC: " + ex.Message; }
                try { if (File.Exists(target)) File.Delete(target); } catch { }
            }
            if (code != 0 && !cancel && (s.ScaleEnabled || s.ForceVulkan))
                lastErr = "GPU processing failed (FSR / scaling and Vulkan encoders need a Vulkan 1.3 graphics driver; very large frames need a GPU that accepts them).\n\n" + (lastErr ?? "");
            if (seedPic != null) SeedEngine.CleanupQuick(seedPic);
            if (rtxPic != null) try { File.Delete(rtxPic); } catch { }
            if (code == 0 && File.Exists(it.Output) && new FileInfo(it.Output).Length > 0)
            {
                it.Done = true; it.Progress = 1;
                lastFolder = it.Output;
                SetRow(it, "Done  ·  " + Path.GetFileName(it.Output));
                return;
            }
            try { if (File.Exists(it.Output)) File.Delete(it.Output); } catch { }
            if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; }
            Fail(it, string.IsNullOrWhiteSpace(lastErr) ? "FFmpeg stopped with code " + code + "." : lastErr.Trim());
        }

        /// 4.1: a new folder next to the output for an image sequence ("name (PNG sequence, 4K)").
        string SeqFolder(Item it, ConvSettings s)
        {
            string b = QuickConvert.OutputPath(it.Path, s, it.Preset.Suffix, "seq");
            string dir = b.Substring(0, b.Length - 4);
            string d = dir;
            for (int n = 2; Directory.Exists(d) || File.Exists(d); n++) d = dir + " (" + n + ")";
            Directory.CreateDirectory(d);
            return d;
        }

        void Finish(Item it, int code, string lastErr, bool ok)
        {
            if (ok)
            {
                it.Done = true; it.Progress = 1;
                lastFolder = it.Output;
                SetRow(it, "Done  ·  " + Path.GetFileName(it.Output));
                return;
            }
            if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; }
            Fail(it, string.IsNullOrWhiteSpace(lastErr) ? "FFmpeg stopped with code " + code + "." : lastErr.Trim());
        }

        static bool HasFiles(string dir) { try { return Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any(); } catch { return false; } }
        static void DropDir(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }

        /// 4.1: every frame of the video as a numbered PNG (lossless) or JPG (best quality) picture in a new folder.
        void ConvertSeq(Item it, Job job, ConvSettings s)
        {
            string dir = SeqFolder(it, s);
            it.Output = dir;
            string pattern = Path.Combine(dir, Path.GetFileNameWithoutExtension(it.Path).Replace("%", "%%") + "_%06d." + (it.Preset.Seq == "png" ? "png" : "jpg"));
            double expected; string err, lastErr = null;
            string args = CommandBuilder.Build(job, s, pattern, out expected, out err);
            if (args == null) { DropDir(dir); Fail(it, err ?? "This file cannot be converted with this preset."); return; }
            SetRow(it, "0 %");
            int code; long lastUi = 0; var sw = Stopwatch.StartNew();
            try
            {
                code = Runner.Run(args, expected, p =>
                {
                    it.Progress = p;
                    long now = sw.ElapsedMilliseconds;
                    if (now - lastUi < 200 && p < 1) return;
                    lastUi = now;
                    SetRow(it, (int)Math.Round(p * 100) + " %  ·  " + (it.Preset.Seq == "png" ? "PNG" : "JPG") + " sequence");
                }, l => { }, () => cancel, out lastErr);
            }
            catch (Exception ex) { code = -2; lastErr = ex.Message; }
            bool ok = code == 0 && HasFiles(dir);
            if (!ok) DropDir(dir);
            Finish(it, code, lastErr, ok);
        }

        /// 4.1: 32K pictures / PNG sequences. FFmpeg renders the picture at 16K with the chosen model (its frame-size
        /// limit is about 268 megapixels); Huge32K enlarges it ×2 and writes the 32K PNG directly, row by row.
        void Convert32K(Item it, Job job, ConvSettings s)
        {
            bool video = it.Preset.Source == MediaKind.Video;
            int sw = job.Width, sh = job.Height;
            if (sw <= 0 || sh <= 0) { Fail(it, "Could not read the picture size (ffprobe)."); return; }
            int bw = Huge32K.BoxW / 2, bh = Huge32K.BoxH / 2;
            if (sh > sw) { int t = bw; bw = bh; bh = t; }
            double f = Math.Min((double)bw / sw, (double)bh / sh);
            int w2 = video ? bw : Math.Max(1, (int)Math.Round(sw * f)), h2 = video ? bh : Math.Max(1, (int)Math.Round(sh * f));
            string model = it.Preset.Model ?? (f > 1.05 ? "fsr" : "ewa");
            var ss = new ConvSettings { Format = s.Format, ScaleEnabled = true, ScaleType = model, ScaleFactor = 0, ResW = bw, ResH = bh, ScaleMode = 1, ScaleSharpness = 85 };
            ss.ScaleFidelity = false; ss.ScaleFullChroma = false;
            if (model == "nearest" || model == "bicubic" || model == "lanczos" || model == "spline") ss.ScaleOptimized = true;
            bool vk; string serr;
            string chain = null;
            if (QuickConvert.IsForgeHqModel(model))
            {
                // 4.3: Forge HQ Upscale — FFmpeg Lanczos (accurate rounding, full chroma) + contrast adaptive sharpening, on the CPU
                chain = (video ? "scale=" + bw + ":" + bh + ":force_original_aspect_ratio=decrease" : "scale=" + w2 + ":" + h2) + ":flags=" + ForgeHq.ScaleFlags + "," + ForgeHq.Sharpen(f, QuickConvert.IsK4(model));
                if (QuickConvert.IsK4(model)) chain = ForgeHq.Prep4K() + "," + chain;
                vk = false;
            }
            else
            try { chain = Scaling.Filter(ss, job, !video, out vk, out serr); } catch { vk = false; }
            if (string.IsNullOrEmpty(chain)) { chain = "scale=" + w2 + ":" + h2 + ":flags=lanczos+accurate_rnd+full_chroma_int"; vk = false; }
            if (video) chain += ",pad=" + bw + ":" + bh + ":(ow-iw)/2:(oh-ih)/2:color=black,setsar=1";
            bool alpha = HasAlphaPix(job) && !video;
            bool deep = !video && it.Preset.PixFmt == "16";
            int ch = alpha ? 4 : 3;
            string pf = deep ? (alpha ? "rgba64be" : "rgb48be") : (alpha ? "rgba" : "rgb24");
            string args = "-hide_banner -nostdin -loglevel error " + (vk ? Scaling.VulkanArgs : "") + "-i \"" + it.Path + "\" -map 0:v:0 -an -sn -dn -vf \"" + chain + ",format=" + pf + "\"" +
                          (video ? "" : " -frames:v 1") + " -f rawvideo -pix_fmt " + pf + " pipe:1";
            string target, dir = null;
            if (video)
            {
                dir = SeqFolder(it, s);
                target = Path.Combine(dir, Path.GetFileNameWithoutExtension(it.Path).Replace("{", "{{").Replace("}", "}}") + "_{0:000000}.png");
                it.Output = dir;
            }
            else { it.Output = QuickConvert.OutputPath(it.Path, s, it.Preset.Suffix, "png"); target = it.Output; }
            double frames = video && job.Duration > 0 && job.FpsNum > 0 && job.FpsDen > 0 ? job.Duration * job.FpsNum / job.FpsDen : 1;
            SetRow(it, "Rendering at 16K…");
            string lastErr; int code;
            long lastUi = 0; var swt = Stopwatch.StartNew();
            try
            {
                code = Huge32K.Run(args, w2, h2, ch, deep, target, video, frames, p =>
                {
                    it.Progress = p;
                    long now = swt.ElapsedMilliseconds;
                    if (now - lastUi < 250 && p < 1) return;
                    lastUi = now;
                    SetRow(it, (int)Math.Round(p * 100) + " %  ·  32K PNG");
                }, () => cancel, out lastErr);
            }
            catch (Exception ex) { code = -2; lastErr = ex.Message; }
            bool ok = code == 0 && (video ? HasFiles(dir) : File.Exists(target) && new FileInfo(target).Length > 0);
            if (!ok && vk && !cancel && args.Contains("init_hw_device vulkan"))
            {
                // no usable Vulkan GPU: the same render with FFmpeg's CPU Lanczos scaler
                string cpu = "scale=" + (video ? "'min(" + bw + ",trunc(iw*" + F(f) + "/2)*2)':'min(" + bh + ",trunc(ih*" + F(f) + "/2)*2)'" : w2 + ":" + h2) + ":flags=lanczos+accurate_rnd+full_chroma_int" +
                             (video ? ",pad=" + bw + ":" + bh + ":(ow-iw)/2:(oh-ih)/2:color=black,setsar=1" : "");
                args = "-hide_banner -nostdin -loglevel error -i \"" + it.Path + "\" -map 0:v:0 -an -sn -dn -vf \"" + cpu + ",format=" + pf + "\"" + (video ? "" : " -frames:v 1") + " -f rawvideo -pix_fmt " + pf + " pipe:1";
                if (video) { foreach (var x in Directory.GetFiles(dir)) try { File.Delete(x); } catch { } }
                SetRow(it, "Rendering at 16K (CPU)…");
                try { code = Huge32K.Run(args, w2, h2, ch, deep, target, video, frames, p => { it.Progress = p; SetRow(it, (int)Math.Round(p * 100) + " %  ·  32K PNG (CPU)"); }, () => cancel, out lastErr); }
                catch (Exception ex) { code = -2; lastErr = ex.Message; }
                ok = code == 0 && (video ? HasFiles(dir) : File.Exists(target) && new FileInfo(target).Length > 0);
                vk = false;
            }
            if (!ok) { if (video) DropDir(dir); else try { File.Delete(target); } catch { } }
            if (!ok && vk && !cancel) lastErr = "GPU processing failed (the upscaling models run on the GPU through Vulkan 1.3).\n\n" + (lastErr ?? "");
            Finish(it, code, lastErr, ok);
        }

        static string F(double v) { return v.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture); }

        static bool HasAlphaPix(Job job)
        {
            string f = (job != null ? job.PixFmt : null) ?? "";
            return f.StartsWith("rgba") || f.StartsWith("bgra") || f.StartsWith("argb") || f.StartsWith("abgr") || f.StartsWith("ya") || f.StartsWith("yuva") || f.StartsWith("gbrap");
        }

        /// 3.0.1.6: NVIDIA RTX Video Super Resolution on a video (ForgeRTX: NVIDIA driver, D3D11 video processor): the
        /// frames are enlarged to the fitted size by RTX VSR, framed like a Blu-ray and encoded by the GPU encoder.
        /// 4.3: NomosUni DAT x4 on a video in one pass: FFmpeg decoder -> AI x4 -> final encoder (the preset's codec, Forge HQ
        /// fit into the frame, audio from the source file).
        void ConvertAiVideo(Item it, AiUpscale.Model m, string mpath, Job orig, Job src, int iw, int ih, string preVf = null, int rn = 0, int rd = 0, int os = 0)
        {
            string serr, err, lastErr = null;
            var fake = (Job)typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(orig, null);
            fake.Path = Path.Combine(pendingTemp ?? Path.GetTempPath(), "ai-input.mkv");
            if (os <= 0) os = m.Scale; fake.Width = iw * os; fake.Height = ih * os; fake.PixFmt = "rgb24"; fake.VideoCodec = "rawvideo";
            fake.FieldOrder = "progressive"; fake.FpsNum = rn > 0 ? rn : src.FpsNum; fake.FpsDen = rn > 0 ? rd : src.FpsDen;
            if (src.Duration > 0) fake.Duration = src.Duration;
            SetRow(it, "Checking the GPU…");
            var s = QuickConvert.SettingsFor(it.Preset, fake, out serr);
            if (s == null) { Fail(it, serr); return; }
            it.Output = QuickConvert.OutputPath(it.Path, s, it.Preset.Suffix, null);
            int code = -2;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                double expected;
                string args = CommandBuilder.Build(fake, s, it.Output, out expected, out err);
                if (args == null) { Fail(it, err ?? "This file cannot be converted with this preset."); return; }
                string marker = "-i \"" + fake.Path + "\"";
                int k = args.IndexOf(marker, StringComparison.Ordinal);
                if (k < 0) { Fail(it, m.Short + ": unexpected command line."); return; }
                string after = args.Substring(k + marker.Length);
                // the picture comes from the AI (input 0), the sound from the source file (input 1)
                after = after.Replace("-map 0:a", "-map 1:a").Replace("-map 0:s", "-map 1:s").Replace("-map 0:t", "-map 1:t").Replace("-map_metadata 0", "-map_metadata 1").Replace("-map_chapters 0", "-map_chapters 1");
                string maps = after.Contains("-map ") ? "" : " -map 0:v:0 -map 1:a?";
                var plan = AiUpscale.Plan(m, mpath, src, iw, ih, false, args.Substring(0, k), "-i \"" + orig.Path + "\"" + maps + " -shortest" + after, preVf, rn, rd, os);
                bool gpuUp = args.Contains("hwupload_cuda") || args.Contains("libplacebo");
                long lastUi = 0; var sw = Stopwatch.StartNew();
                SetRow(it, m.Short + " (" + fake.Width + " x " + fake.Height + ")…");
                try
                {
                    code = Rtx.RunDriver(plan, p =>
                    {
                        it.Progress = p;
                        long now = sw.ElapsedMilliseconds;
                        if (now - lastUi < 500 && p < 1) return;
                        lastUi = now;
                        double el = sw.Elapsed.TotalSeconds;
                        string left = p > 0.01 ? "  ·  about " + TimeSpan.FromSeconds(el / p - el).ToString(@"h\:mm\:ss") + " left" : "";
                        SetRow(it, (int)Math.Round(p * 100) + " %  ·  " + m.Short + left);
                    }, l => { string cs = CqEnhancer.StatusOf(l); if (cs != null) SetRow(it, (int)Math.Round(it.Progress * 100) + " %  ·  " + cs); }, () => cancel, out lastErr);
                }
                catch (Exception ex) { code = -2; lastErr = ex.Message; }
                if (code == 0 || cancel || !gpuUp) break;
                // the GPU upscale after the AI failed: again with the CPU scaler
                LogError(it, "GPU upscale failed, retrying on the CPU", lastErr);
                ForgeHq.GpuOff = true;
                try { if (File.Exists(it.Output)) File.Delete(it.Output); } catch { }
            }
            if (code == 0 && File.Exists(it.Output) && new FileInfo(it.Output).Length > 0)
            {
                it.Done = true; it.Progress = 1;
                lastFolder = it.Output;
                SetRow(it, "Done  ·  " + Path.GetFileName(it.Output));
                return;
            }
            try { if (File.Exists(it.Output)) File.Delete(it.Output); } catch { }
            if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; }
            Fail(it, m.Short + " failed (code " + code + "):\n" + (lastErr ?? "").Trim());
        }

        void ConvertRtxVideo(Item it, Job job, int rw, int rh, bool hdr)
        {
            string serr, lastErr;
            SetRow(it, "Checking the GPU…");
            var s = QuickConvert.SettingsFor(it.Preset, job, out serr);
            if (s == null) { Fail(it, serr); return; }
            s.ScaleEnabled = false;                     // RTX VSR does the enlargement; the frame / bars come from the Resolution setting
            s.RtxVsr = true; s.RtxOutW = rw; s.RtxOutH = rh;
            s.RtxHdr = hdr;                             // 3.0.1.6: RTX TrueHDR, SDR → HDR10 (PQ, BT.2020)
            it.Output = QuickConvert.OutputPath(it.Path, s, it.Preset.Suffix);
            var plan = Rtx.PlanDriver(job, s, it.Output, out serr);
            if (plan == null) { Fail(it, serr); return; }
            string tag = (hdr ? "RTX Video SR + TrueHDR" : "RTX Video SR") + (s.GpuName != null ? " + " + s.GpuName : "");
            SetRow(it, "0 %  ·  " + tag);
            long lastUi = 0; var sw = Stopwatch.StartNew();
            int code;
            try
            {
                code = Rtx.RunDriver(plan, pr =>
                {
                    it.Progress = pr;
                    long now = sw.ElapsedMilliseconds;
                    if (now - lastUi < 200 && pr < 1) return;
                    lastUi = now;
                    SetRow(it, (int)Math.Round(pr * 100) + " %  ·  " + tag);
                }, l => { }, () => cancel, out lastErr);
            }
            catch (Exception ex) { code = -2; lastErr = ex.Message; }
            if (code == 0 && File.Exists(it.Output) && new FileInfo(it.Output).Length > 0)
            {
                it.Done = true; it.Progress = 1;
                lastFolder = it.Output;
                SetRow(it, "Done  ·  " + Path.GetFileName(it.Output));
                return;
            }
            try { if (File.Exists(it.Output)) File.Delete(it.Output); } catch { }
            if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; }
            Fail(it, "NVIDIA RTX Video failed (it needs an NVIDIA RTX GPU and an up-to-date driver with \"RTX Video Enhancement\").\n\n" + (lastErr ?? "").Trim());
        }

        static readonly object seedInstallLock = new object();
        static readonly object explorerInstallLock = new object();

        /// 4.3: an Explorer AI model that is not installed yet is offered here: VOSR 2.0 installs the VisionNext engine
        /// (install_visionnext.bat), HEART / UniMotionDeblur / MoGe-2 are added to the AI runtime (install_explorer_vision.bat).
        /// Asks once, runs the installer in a console window and waits for it, then the conversion goes on.
        bool EnsureExplorerModel(Item it, AiUpscale.Model m, out string error)
        {
            error = null;
            lock (explorerInstallLock)
            {
                if (AiUpscale.Missing(m) == null) return true;
                if (!AppPaths.IsWindows) { error = AiUpscale.Missing(m); return false; }
                bool vosr = m.Engine == "vosr";
                if (m.Engine == "winky" || m.Engine == "mirnet" || m.Engine == "steppe") { error = AiUpscale.Missing(m); return false; }      // 5.1: included, nothing to install
                if (m.Engine == "cq") return EnsureCq(it, out error);        // 5.1: WanGP, shared with LTX 2.5 Upscale
                if (m.Engine == "kdsr") return EnsureKandinskyImageSR(it, m, out error);
                if (m.Engine == "dvsr") return EnsureDiffusionVsr(it, m, out error);        // 4.3: shared DiffusionVSR environment      // 4.3: its own environment
                if (!vosr && !AiDenoise.Ready)
                {
                    error = AiUpscale.Missing(m);
                    return false;
                }
                string root = vosr ? VisionBuiltin.Root : AiDenoise.Root;
                string what = vosr
                    ? "VOSR 2.0 runs on FFmpeg Forge's own VisionNext engine (VOSR 2.0, Apache-2.0; Visual Enhancer is not needed), which is not installed yet.\n\n" +
                      "FFmpeg Forge can install it now in:\n" + root + "\n\nDownload: about 10 GB (Python 3.12, PyTorch with CUDA, the official VOSR code and the VOSR 2.0 weights with their VAE and DINOv2 encoder). Needs an NVIDIA GPU."
                    : m.Short + " is not installed yet. FFmpeg Forge can add it now to the AI runtime in:\n" + root + "\n\n" + m.Label + "\nLicence: " + m.License;
                DialogResult answer = DialogResult.No;
                Invoke((Action)(() =>
                {
                    answer = MessageBox.Show(this, what + "\n\nA console window shows the progress; the conversion starts as soon as the installation is finished (close the console window when it says it is installed).\n\nInstall now?",
                        AppInfo.Name + " — " + (vosr ? "VisionNext (VOSR 2.0)" : m.Short), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                }));
                if (answer != DialogResult.Yes)
                {
                    error = (vosr ? "VisionNext (VOSR 2.0) is not installed (installation declined). Install it from FFmpeg Forge: AI Models > VisionNext > Install."
                                  : m.Short + " is not installed (installation declined). Install it from FFmpeg Forge: AI Models > " + m.Short + " > Install.");
                    return false;
                }
                try
                {
                    SetRow(it, "Installing " + (vosr ? "VisionNext (VOSR 2.0)" : m.Short) + " (console window)…");
                    string bat = vosr ? VisionBuiltin.WriteInstaller(root) : ExplorerVision.WriteInstaller();
                    var p = Installers.RunBatch(bat, root, vosr ? null : m.Pack);
                    if (p != null) while (!p.WaitForExit(500)) if (cancel) { error = "Cancelled"; return false; }
                }
                catch (Exception ex) { error = "Could not start the installation: " + ex.Message; return false; }
                string miss = AiUpscale.Missing(m);
                if (miss != null) { error = "the installation did not finish (see its console window). " + miss; return false; }
                return true;
            }
        }

        /// 5.1: LTX 2.5 CQ Enhancer needs WanGP (install_wangp.bat, the same installation as LTX 2.5 Upscale): asks once, runs the
        /// installer in a console window and waits for it. The LoRA is downloaded afterwards (CqEnhancer.Ensure).
        bool EnsureCq(Item it, out string error)
        {
            error = null;
            if (CqEnhancer.Missing() == null) return true;
            string root = LtxEngine.AppFolder(LtxEngine.Dir) != null && LtxEngine.Python(LtxEngine.App) == null ? LtxEngine.Dir : LtxEngine.DefaultInstallDir;
            DialogResult answer = DialogResult.No;
            Invoke((Action)(() =>
            {
                answer = MessageBox.Show(this,
                    "LTX 2.5 CQ Enhancer runs on WanGP, which is not installed yet. FFmpeg Forge can install it now in:\n" + root + "\n\n" +
                    "It needs a powerful NVIDIA card (16 GB of video memory or more advised), 32 GB of memory and about 100 GB of free disk space.\n" +
                    "Downloads: WanGP, Python and PyTorch now (several GB), then the CQ LoRA (1.3 GB) and the LTX 2.5 model (tens of GB) at the first conversion.\n\n" +
                    "WanGP: WanGP Community License 2.0. LTX 2.5: LTX-2 Community License. CQ LoRA: its author states no licence, keep it to personal use.\n\n" +
                    "A console window shows the progress; the conversion starts as soon as the installation is finished " +
                    "(close the console window when it says it is installed).\n\nInstall now?",
                    AppInfo.Name + " — LTX 2.5 CQ Enhancer", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            }));
            if (answer != DialogResult.Yes)
            {
                error = "WanGP is not installed (installation declined). Install it from FFmpeg Forge: AI Models > LTX 2.5 CQ Enhancer > Install.";
                return false;
            }
            try
            {
                SetRow(it, "Installing WanGP (console window)…");
                string bat = LtxEngine.WriteInstaller(root);
                LtxEngine.Dir = root;
                var p = Installers.RunBatch(bat, root);
                if (p != null) while (!p.WaitForExit(500)) if (cancel) { error = "Cancelled"; return false; }
            }
            catch (Exception ex) { error = "Could not start the installation: " + ex.Message; return false; }
            string miss = CqEnhancer.Missing();
            if (miss != null) { error = "the installation did not finish (see its console window). " + miss; return false; }
            return true;
        }

        /// 4.3: Kandinsky ImageSR 2.0 is installed on first use (own Python environment, install_kandinsky_imagesr.bat):
        /// asks once, runs the installer in a console window and waits for it, then the conversion goes on.
        bool EnsureKandinskyImageSR(Item it, AiUpscale.Model m, out string error)
        {
            error = null;
            if (KandinskyImageSR.Ready) return true;
            if (!AppPaths.IsWindows) { error = KandinskyImageSR.Missing(); return false; }
            string root = KandinskyImageSR.Root;
            DialogResult answer = DialogResult.No;
            Invoke((Action)(() =>
            {
                answer = MessageBox.Show(this,
                    "Kandinsky ImageSR 2.0 (Kandinsky Lab, MIT licence) is not installed yet. FFmpeg Forge can install it now in:\n" + root + "\n\n" +
                    "Download: about 12 GB (Python 3.12, PyTorch with CUDA, the official kandinsky-image-sr package and the model). " +
                    "Needs an NVIDIA GPU (8 GB of video memory or more, 12 GB+ advised).\n\n" +
                    "A console window shows the progress; the conversion starts as soon as the installation is finished " +
                    "(close the console window when it says it is installed).\n\nInstall now?",
                    AppInfo.Name + " — Kandinsky ImageSR 2.0", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            }));
            if (answer != DialogResult.Yes)
            {
                error = "Kandinsky ImageSR 2.0 is not installed (installation declined). Install it from FFmpeg Forge: AI Models > Kandinsky ImageSR 2.0 > Install.";
                return false;
            }
            try
            {
                SetRow(it, "Installing Kandinsky ImageSR 2.0 (console window)…");
                string bat = KandinskyImageSR.WriteInstaller();
                var p = Installers.RunBatch(bat, root);
                if (p != null) while (!p.WaitForExit(500)) if (cancel) { error = "Cancelled"; return false; }
            }
            catch (Exception ex) { error = "Could not start the installation: " + ex.Message; return false; }
            string miss = KandinskyImageSR.Missing();
            if (miss != null) { error = "the installation did not finish (see its console window). " + miss; return false; }
            return true;
        }

        /// 4.3: FlashVSR v1.1 is installed on first use (install_diffusion_vsr.bat <model>): asks once, runs the
        /// installer in a console window and waits for it, then the conversion goes on.
        bool EnsureDiffusionVsr(Item it, AiUpscale.Model m, out string error)
        {
            error = null;
            if (DiffusionVsr.Ready(m.Key)) return true;
            var info = DiffusionVsr.Find(m.Key);
            if (!AppPaths.IsWindows) { error = DiffusionVsr.Missing(m.Key); return false; }
            string root = DiffusionVsr.Root;
            DialogResult answer = DialogResult.No;
            Invoke((Action)(() =>
            {
                answer = MessageBox.Show(this,
                    info.Name + " (" + info.License + ") is not installed yet. FFmpeg Forge can install it now in:\n" + root + "\n\n" +
                    "Download: " + info.Size + " (plus Python and PyTorch with CUDA, about 3 GB). " +
                    "Needs an NVIDIA GPU.\n\nA console window shows the progress; the conversion starts as soon as the installation is " +
                    "finished (close the console window when it says it is installed).\n\nInstall now?",
                    AppInfo.Name + " — " + info.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            }));
            if (answer != DialogResult.Yes)
            {
                error = info.Name + " is not installed (installation declined). Install it from FFmpeg Forge: AI Models > " + info.Name + " > Install.";
                return false;
            }
            try
            {
                SetRow(it, "Installing " + info.Name + " (console window)…");
                string bat = DiffusionVsr.WriteInstaller();
                var p = Installers.RunBatch(bat, root, m.Key);
                if (p != null) while (!p.WaitForExit(500)) if (cancel) { error = "Cancelled"; return false; }
            }
            catch (Exception ex) { error = "Could not start the installation: " + ex.Message; return false; }
            string miss = DiffusionVsr.Missing(m.Key);
            if (miss != null) { error = "the installation did not finish (see its console window). " + miss; return false; }
            return true;
        }

        /// 3.0.1.5: SeedVR2 is installed on first use. Asks once, runs the installer from the "installers" folder (official
        /// SeedVR2 command line, uv + Python 3.12, PyTorch CUDA: about 4 GB) in a console window and waits for it.
        bool EnsureSeed(Item it, out string error)
        {
            error = null;
            lock (seedInstallLock)
            {
                if (SeedEngine.Ready) return true;
                if (!AppPaths.IsWindows) { error = "SeedVR2 is installed from FFmpeg Forge on Windows (SeedVR2 section > Install SeedVR2)."; return false; }
                string root = SeedEngine.DefaultInstallDir;
                DialogResult answer = DialogResult.No;
                Invoke((Action)(() =>
                {
                    answer = MessageBox.Show(this,
                        "SeedVR2 is not installed yet. FFmpeg Forge can install it now in:\n" + root + "\n\n" +
                        "Download: about 4 GB (the official SeedVR2 command line, Python 3.12 and PyTorch with CUDA), then the " +
                        "SeedVR2 1.4B model (2.9 GB) on the first conversion. A console window shows the progress; the conversion " +
                        "starts as soon as the installation is finished (close the console window when it says \"SeedVR2 is installed\").\n\nInstall SeedVR2 now?",
                        AppInfo.Name + " — SeedVR2", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                }));
                if (answer != DialogResult.Yes) { error = "SeedVR2 is not installed (installation declined). Install it from FFmpeg Forge: SeedVR2 section > Install SeedVR2."; return false; }
                try
                {
                    SetRow(it, "Installing SeedVR2 (console window)…");
                    string bat = SeedEngine.WriteInstaller(root);
                    var p = Installers.RunBatch(bat, root);
                    if (p != null) while (!p.WaitForExit(500)) if (cancel) { error = "Cancelled"; return false; }
                    SeedEngine.Dir = root;
                }
                catch (Exception ex) { error = "Could not install SeedVR2: " + ex.Message; return false; }
                if (!SeedEngine.Ready) { error = "The SeedVR2 installation did not finish (see its console window). Run it again from FFmpeg Forge: SeedVR2 section > Install SeedVR2."; return false; }
                return true;
            }
        }

        /// 3.0.1.5: SeedVR2 1.4B on a video, exported directly: SeedVR2's frames go straight into the final GPU
        /// encode (no picture files, no intermediate video, one compression).
        void ConvertSeedVideo(Item it, Job job, int target)
        {
            string serr, lastErr;
            SetRow(it, "Checking the GPU…");
            var s = QuickConvert.SettingsFor(it.Preset, job, out serr);
            if (s == null) { Fail(it, serr); return; }
            s.ScaleEnabled = false;
            it.Output = QuickConvert.OutputPath(it.Path, s, it.Preset.Suffix);
            var pre = new List<string>(); var post = new List<string>();
            QuickConvert.SeedEncode(it.Preset, s, job, it.Output, pre, post);
            var plan = SeedEngine.BuildQuickVideo(job, target, pre, post, it.Output, out serr, SeedEngine.QuickModelFor(it.Preset.Model));
            if (plan == null) { Fail(it, serr); return; }
            string tag = SeedEngine.QuickShort(it.Preset.Model) + (s.GpuName != null ? " + " + s.GpuName : "");
            SetRow(it, "0 %  ·  " + tag);
            long lastUi = 0; var sw = Stopwatch.StartNew();
            int code;
            try
            {
                code = SeedEngine.RunQuick(plan, true, pr =>
                {
                    it.Progress = pr;
                    long now = sw.ElapsedMilliseconds;
                    if (now - lastUi < 300 && pr < 1) return;
                    lastUi = now;
                    SetRow(it, (int)Math.Round(pr * 100) + " %  ·  " + tag);
                }, l => { }, () => cancel, out lastErr);
            }
            catch (Exception ex) { code = -2; lastErr = ex.Message; }
            if (code == 0 && File.Exists(it.Output) && new FileInfo(it.Output).Length > 0 && (lastErr == null || !lastErr.Contains("Final encode:")))
            {
                it.Done = true; it.Progress = 1;
                lastFolder = it.Output;
                SetRow(it, "Done  ·  " + Path.GetFileName(it.Output));
                return;
            }
            try { if (File.Exists(it.Output)) File.Delete(it.Output); } catch { }
            if (cancel) { it.Done = true; it.Failed = true; SetRow(it, "Cancelled"); return; }
            Fail(it, "SeedVR2 export failed (SeedVR2 needs an NVIDIA GPU with CUDA and SeedVR2 installed from FFmpeg Forge). Full log: " +
                     Path.Combine(Path.GetTempPath(), "FFmpegForge-SeedVR2-last.log") + "\n\n" + (lastErr ?? "").Trim());
        }

        /// 4.3: every failure (and GPU fallback) of the Quick Convert window is also written to Settings\quick-convert-errors.log,
        /// so the full message can be read after the window is closed.
        static void LogError(Item it, string what, string detail)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                string f = Path.Combine(AppPaths.DataDir, "quick-convert-errors.log");
                if (File.Exists(f) && new FileInfo(f).Length > 2 * 1024 * 1024) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("s") + "  " + (it != null ? it.Path + "  [" + it.Preset.Id + "]" : "") + Environment.NewLine +
                                      "  " + what + Environment.NewLine + "  " + (detail ?? "").Trim().Replace("\n", Environment.NewLine + "  ") + Environment.NewLine + Environment.NewLine);
            }
            catch { }
        }

        void Fail(Item it, string why)
        {
            LogError(it, "Failed", why);
            it.Done = true; it.Failed = true;
            lock (errors) errors[it] = why;
            it.Output = null;
            SetRow(it, "Failed");
        }

        readonly Dictionary<Item, string> errors = new Dictionary<Item, string>();

        static void Reveal(string path)
        {
            try
            {
                if (AppPaths.IsWindows) Process.Start(new ProcessStartInfo(Installers.WindowsDir("explorer.exe"), "/select,\"" + path + "\"") { UseShellExecute = true });
                else Process.Start(new ProcessStartInfo(AppPaths.IsMac ? "open" : "xdg-open", "\"" + (Directory.Exists(path) ? path : Path.GetDirectoryName(path)) + "\"") { UseShellExecute = false });
            }
            catch { }
        }
    }

    /// Slim themed progress bar (cyan → indigo).
    public class ProgressBar2 : Control
    {
        double v;
        public double Value { get { return v; } set { v = Math.Max(0, Math.Min(1, value)); Invalidate(); } }
        public ProgressBar2() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Side);
            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            using (var p = Theme.Round(r, Height / 2f)) using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
            if (v > 0)
            {
                var f = new RectangleF(0, 0, Math.Max(Height, (float)(r.Width * v)), r.Height);
                using (var p = Theme.Round(f, Height / 2f))
                using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(new RectangleF(0, 0, Math.Max(1, Width), Height), Theme.Cyan, Theme.Indigo, 0f))
                    g.FillPath(b, p);
            }
        }
    }
}
