using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Net;
using System.IO.Compression;
using System.Security.Cryptography;

namespace FFmpegForge
{
    /// 4.2: online video download with yt-dlp (Unlicense, github.com/yt-dlp/yt-dlp) and Deno (MIT, the JavaScript
    /// runtime yt-dlp needs for YouTube), both installed by installers\install_tools.bat ytdlp into Tools\yt-dlp.
    /// The video is downloaded at its best quality, then kept as it is (exact copy) or converted by FFmpeg to the
    /// resolution and the codec chosen.
    public static class YtDlp
    {
        public static string Dir { get { return Path.Combine(ColorTools.Root, "yt-dlp"); } }
        public static string Exe { get { string p = Path.Combine(Dir, AppPaths.ExeName("yt-dlp")); return File.Exists(p) ? p : null; } }
        public static string Deno { get { string p = Path.Combine(Dir, AppPaths.ExeName("deno")); return File.Exists(p) ? p : null; } }
        public static bool Ready { get { return Exe != null && Deno != null; } }     // Deno is needed for YouTube

        /// common arguments: the JavaScript runtime, FFmpeg for merging, no configuration file of the user
        public static string BaseArgs()
        {
            var sb = new StringBuilder("--ignore-config --no-playlist --no-warnings ");
            if (Deno != null) sb.Append("--js-runtimes \"deno:" + Deno + "\" ");
            if (!string.IsNullOrEmpty(Runner.FFmpeg) && File.Exists(Runner.FFmpeg)) sb.Append("--ffmpeg-location \"" + Path.GetDirectoryName(Runner.FFmpeg) + "\" ");
            return sb.ToString();
        }

        public static string Version()
        {
            if (Exe == null) return null;
            try
            {
                var psi = new ProcessStartInfo(Exe, "--version") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi)) { string v = p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit(15000); return v; }
            }
            catch { return null; }
        }

        public static bool LooksLikeUrl(string s)
        {
            s = (s ?? "").Trim();
            return Regex.IsMatch(s, @"^https?://\S+$", RegexOptions.IgnoreCase);
        }
    }

    /// 4.2.1: installs yt-dlp and Deno from inside FFmpeg Forge (no console window): the latest official GitHub releases,
    /// each file checked against the SHA-256 published with its release, then put into Tools\yt-dlp. Every step and
    /// every error is shown in the Download window.
    public static class YtDlpSetup
    {
        public static bool Arm64
        {
            get
            {
                if (!AppPaths.IsWindows) return UnixArch() == "arm64" || UnixArch() == "aarch64";
                string a = (Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "") + " " + (Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ?? "");
                return a.IndexOf("ARM64", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        static string unixArch;
        /// macOS / Linux: the machine ("arm64", "aarch64", "x86_64") from uname -m.
        public static string UnixArch()
        {
            if (unixArch != null) return unixArch;
            try
            {
                var p = Process.Start(new ProcessStartInfo("/usr/bin/uname", "-m") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
                unixArch = p.StandardOutput.ReadToEnd().Trim().ToLowerInvariant();
                p.WaitForExit(3000);
            }
            catch { unixArch = ""; }
            return unixArch;
        }

        /// macOS / Linux: makes a downloaded program executable.
        public static void MakeExecutable(string path)
        {
            if (AppPaths.IsWindows) return;
            try { var p = Process.Start(new ProcessStartInfo("/bin/chmod", "755 \"" + path + "\"") { UseShellExecute = false, CreateNoWindow = true }); p.WaitForExit(5000); } catch { }
        }

        public static HttpWebRequest Req(string url)
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)12288; }   // TLS 1.2 / 1.3
            catch { try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { } }
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "FFmpegForge/" + AppInfo.Version;
            r.AllowAutoRedirect = true; r.MaximumAutomaticRedirections = 10;
            r.Timeout = 60000; r.ReadWriteTimeout = 120000;
            return r;
        }

        public static string Text(string url)
        {
            using (var resp = Req(url).GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream())) return sr.ReadToEnd();
        }

        public static void Fetch(string url, string file, string label, Action<string, double> progress, Func<bool> cancelled, bool model = false)
        {
            string part = file + ".part"; string name = Path.GetFileName(file); if (name.EndsWith(".download")) name = name.Substring(0, name.Length - 9); if (model) RunStatus.Begin("Connecting to the server");
            try
            {
            using (var resp = (HttpWebResponse)Req(url).GetResponse())
            using (var src = resp.GetResponseStream())
            using (var dst = File.Create(part))
            {
                long total = resp.ContentLength, done = 0, mark = 0; double speed = 0; var watch = System.Diagnostics.Stopwatch.StartNew(); var buf = new byte[1 << 16]; int n;
                DateTime last = DateTime.MinValue;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    if (cancelled()) throw new OperationCanceledException();
                    dst.Write(buf, 0, n); done += n;
                    if (model && watch.ElapsedMilliseconds > 700) { double v = (done - mark) / watch.Elapsed.TotalSeconds; speed = speed <= 0 ? v : speed * 0.75 + v * 0.25; mark = done; watch.Restart(); RunStatus.Download(name, done, total, speed); }
                    if ((DateTime.Now - last).TotalMilliseconds > 200) { last = DateTime.Now; progress(label + "  " + (done / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB", total > 0 ? (double)done / total : 0); }
                }
            }
            if (File.Exists(file)) File.Delete(file);
            File.Move(part, file);
            }
            finally { if (model) RunStatus.End(); }
        }

        public static string Sha256(string file)
        {
            using (var sha = SHA256.Create()) using (var f = File.OpenRead(file))
                return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        /// the hash for "name" in a checksum file: "hash  name" lines, or PowerShell's "Hash : HASH" form
        public static string FindHash(string sums, string name)
        {
            foreach (var raw in sums.Split('\n'))
            {
                string l = raw.Trim();
                var m = Regex.Match(l, @"^([0-9a-fA-F]{64})\s+\*?(\S+)$");
                if (m.Success && (name == null || string.Equals(m.Groups[2].Value, name, StringComparison.OrdinalIgnoreCase))) return m.Groups[1].Value.ToLowerInvariant();
                m = Regex.Match(l, @"^Hash\s*:\s*([0-9a-fA-F]{64})$", RegexOptions.IgnoreCase);
                if (m.Success) return m.Groups[1].Value.ToLowerInvariant();
                m = Regex.Match(l, @"^([0-9a-fA-F]{64})$");
                if (m.Success) return m.Groups[1].Value.ToLowerInvariant();
            }
            return null;
        }

        /// extracts one file of a ZIP archive (stored or deflate; enough for the Deno release)
        public static void Unzip(string zip, string entry, string dest)
        {
            byte[] d = File.ReadAllBytes(zip);
            int eocd = -1;
            for (int i = d.Length - 22; i >= Math.Max(0, d.Length - 65557); i--) if (BitConverter.ToUInt32(d, i) == 0x06054b50) { eocd = i; break; }
            if (eocd < 0) throw new InvalidDataException("The archive is damaged (no ZIP directory).");
            int count = BitConverter.ToUInt16(d, eocd + 10); long p = BitConverter.ToUInt32(d, eocd + 16);
            for (int k = 0; k < count; k++)
            {
                if (BitConverter.ToUInt32(d, (int)p) != 0x02014b50) throw new InvalidDataException("The archive is damaged (ZIP directory).");
                int method = BitConverter.ToUInt16(d, (int)p + 10);
                long csize = BitConverter.ToUInt32(d, (int)p + 20);
                int nl = BitConverter.ToUInt16(d, (int)p + 28), el = BitConverter.ToUInt16(d, (int)p + 30), cl = BitConverter.ToUInt16(d, (int)p + 32);
                long local = BitConverter.ToUInt32(d, (int)p + 42);
                string name = System.Text.Encoding.UTF8.GetString(d, (int)p + 46, nl).Replace('\\', '/');
                p += 46 + nl + el + cl;
                if (!string.Equals(Path.GetFileName(name), entry, StringComparison.OrdinalIgnoreCase)) continue;
                if (csize == 0xFFFFFFFF || local == 0xFFFFFFFF) throw new InvalidDataException("ZIP64 archives are not supported.");
                if (BitConverter.ToUInt32(d, (int)local) != 0x04034b50) throw new InvalidDataException("The archive is damaged (local header).");
                long data = local + 30 + BitConverter.ToUInt16(d, (int)local + 26) + BitConverter.ToUInt16(d, (int)local + 28);
                string part = dest + ".part";
                using (var outp = File.Create(part))
                {
                    if (method == 0) outp.Write(d, (int)data, (int)csize);
                    else if (method == 8) using (var z = new DeflateStream(new MemoryStream(d, (int)data, (int)csize), CompressionMode.Decompress)) z.CopyTo(outp);
                    else throw new InvalidDataException("Unsupported ZIP compression method " + method + ".");
                }
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(part, dest);
                return;
            }
            throw new FileNotFoundException(entry + " is not in the archive.");
        }

        /// null when done, else the error
        public static string Install(Action<string> log, Action<string, double> progress, Func<bool> cancelled)
        {
            string dir = YtDlp.Dir;
            try
            {
                Directory.CreateDirectory(dir);
                bool arm = Arm64;
                string ytName, denoName;
                if (AppPaths.IsWindows) { ytName = arm ? "yt-dlp_arm64.exe" : "yt-dlp.exe"; denoName = arm ? "deno-aarch64-pc-windows-msvc.zip" : "deno-x86_64-pc-windows-msvc.zip"; }
                else if (AppPaths.IsMac) { ytName = "yt-dlp_macos"; denoName = arm ? "deno-aarch64-apple-darwin.zip" : "deno-x86_64-apple-darwin.zip"; }
                else { ytName = arm ? "yt-dlp_linux_aarch64" : "yt-dlp_linux"; denoName = arm ? "deno-aarch64-unknown-linux-gnu.zip" : "deno-x86_64-unknown-linux-gnu.zip"; }
                string yt = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
                string dn = "https://github.com/denoland/deno/releases/latest/download/";
                log("Installing into " + dir + (arm ? (AppPaths.IsWindows ? " (Windows on ARM: native ARM64 builds)" : " (native ARM64 builds)") : ""));

                log("yt-dlp: reading the published SHA-256 (SHA2-256SUMS)…");
                string ytSha = FindHash(Text(yt + "SHA2-256SUMS"), ytName);
                if (ytSha == null) return "No published SHA-256 was found for " + ytName + ".";
                string tmpYt = Path.Combine(dir, "yt-dlp.download");
                Fetch(yt + ytName, tmpYt, "Downloading yt-dlp", progress, cancelled);
                string got = Sha256(tmpYt);
                if (got != ytSha) { File.Delete(tmpYt); return "SHA-256 mismatch for " + ytName + ": the file was deleted and not used."; }
                log("yt-dlp: SHA-256 verified (" + got + ")");
                string ytExe = Path.Combine(dir, AppPaths.ExeName("yt-dlp"));
                if (File.Exists(ytExe)) File.Delete(ytExe);
                File.Move(tmpYt, ytExe);
                MakeExecutable(ytExe);

                log("Deno: reading the published SHA-256…");
                string dnSha = FindHash(Text(dn + denoName + ".sha256sum"), denoName);
                if (dnSha == null) return "No published SHA-256 was found for " + denoName + ".";
                string zip = Path.Combine(dir, "deno.zip");
                Fetch(dn + denoName, zip, "Downloading Deno", progress, cancelled);
                got = Sha256(zip);
                if (got != dnSha) { File.Delete(zip); return "SHA-256 mismatch for " + denoName + ": the file was deleted and not used."; }
                log("Deno: SHA-256 verified (" + got + ")");
                progress("Extracting Deno", 1);
                Unzip(zip, AppPaths.ExeName("deno"), Path.Combine(dir, AppPaths.ExeName("deno")));
                MakeExecutable(Path.Combine(dir, AppPaths.ExeName("deno")));
                File.Delete(zip);

                string v = YtDlp.Version();
                if (string.IsNullOrEmpty(v)) return "yt-dlp was installed but does not start. Your antivirus may have blocked it: check its quarantine, then try again.";
                log("yt-dlp " + v + " and Deno are installed.");
                return null;
            }
            catch (OperationCanceledException) { return "Cancelled."; }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                return "Download failed: " + (r != null ? "HTTP " + (int)r.StatusCode + " " + r.StatusDescription + " (" + r.ResponseUri + ")" : ex.Message) +
                       ". Check the internet connection, a proxy or a firewall that blocks github.com.";
            }
            catch (UnauthorizedAccessException ex) { return "No write access to " + dir + ": " + ex.Message; }
            catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
            finally
            {
                foreach (var f in new[] { "yt-dlp.download", "yt-dlp.download.part", "deno.zip", "deno.zip.part", AppPaths.ExeName("deno") + ".part" })
                    try { string x = Path.Combine(dir, f); if (File.Exists(x)) File.Delete(x); } catch { }
            }
        }
    }

    /// One format offered by the site.
    public class OnlineFormat
    {
        public string Id, Ext, VCodec, ACodec, Note, Range;
        public int Width, Height; public double Fps, Tbr; public long Size;
        public bool HasVideo { get { return !string.IsNullOrEmpty(VCodec) && VCodec != "none"; } }
        public bool HasAudio { get { return !string.IsNullOrEmpty(ACodec) && ACodec != "none"; } }
        public string CodecFamily
        {
            get
            {
                string v = (VCodec ?? "").ToLowerInvariant();
                return v.StartsWith("av01") ? "AV1" : v.StartsWith("vp9") || v.StartsWith("vp09") ? "VP9" : v.StartsWith("avc") || v.StartsWith("h264") ? "H.264" : v.StartsWith("hev") || v.StartsWith("hvc") ? "H.265" : v.Length > 0 ? v : "?";
            }
        }
        public bool Hdr { get { return !string.IsNullOrEmpty(Range) && Range != "SDR"; } }
    }

    public class OnlineVideo
    {
        public string Id, Title, Uploader, Url, Thumbnail, Extractor;
        public double Duration;
        public bool Live;
        public List<OnlineFormat> Formats = new List<OnlineFormat>();
        public OnlineFormat BestVideo
        {
            get { return Formats.Where(f => f.HasVideo).OrderByDescending(f => f.Height).ThenByDescending(f => f.Fps).ThenByDescending(f => f.Hdr).ThenByDescending(f => f.Tbr).FirstOrDefault(); }
        }

        static int I(object o, string k) { double d; string s = Json.Str(o, k); return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? (int)d : 0; }
        static double D(object o, string k) { double d; string s = Json.Str(o, k); return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0; }

        public static OnlineVideo FromJson(string json)
        {
            var o = Json.Parse(json) as Dictionary<string, object>;
            if (o == null) throw new FormatException("yt-dlp gave no information.");
            var v = new OnlineVideo
            {
                Id = Json.Str(o, "id"), Title = Json.Str(o, "title") ?? "video", Uploader = Json.Str(o, "uploader") ?? Json.Str(o, "channel"),
                Url = Json.Str(o, "webpage_url"), Thumbnail = Json.Str(o, "thumbnail"), Extractor = Json.Str(o, "extractor_key"),
                Duration = D(o, "duration"), Live = string.Equals(Json.Str(o, "is_live"), "true", StringComparison.OrdinalIgnoreCase)
            };
            object fl;
            if (o.TryGetValue("formats", out fl) && fl is List<object>)
                foreach (var f in (List<object>)fl)
                {
                    string proto = Json.Str(f, "protocol") ?? "";
                    if (proto.StartsWith("mhtml")) continue;                  // storyboards
                    var x = new OnlineFormat
                    {
                        Id = Json.Str(f, "format_id"), Ext = Json.Str(f, "ext"), VCodec = Json.Str(f, "vcodec"), ACodec = Json.Str(f, "acodec"),
                        Note = Json.Str(f, "format_note"), Range = Json.Str(f, "dynamic_range"), Width = I(f, "width"), Height = I(f, "height"),
                        Fps = D(f, "fps"), Tbr = D(f, "tbr"), Size = (long)Math.Max(D(f, "filesize"), D(f, "filesize_approx"))
                    };
                    if (x.Id != null && (x.HasVideo || x.HasAudio)) v.Formats.Add(x);
                }
            return v;
        }
    }

    /// Output codecs of the download window.
    public class DlCodec
    {
        public string Key, Label, Encoder, DefaultContainer;
        public bool Lossless, Ten, Chroma420 = true;        // Lossless: offers a mathematically lossless mode
        public int MaxW, MaxH;                              // 0 = no limit of the codec
        public string[] Containers;
        public DlCodec(string key, string label, string enc, string cont, params string[] containers) { Key = key; Label = label; Encoder = enc; DefaultContainer = cont; Containers = containers; }

        public static readonly DlCodec[] All =
        {
            new DlCodec("copy", "Original codec - exact copy, no re-encoding (original resolution only)", null, "mkv", "mkv", "mp4", "mov", "webm"),
            new DlCodec("h264", "H.264 / AVC (libx264)", "libx264", "mp4", "mp4", "mkv", "mov") { Lossless = true, MaxW = 16384, MaxH = 16384 },
            new DlCodec("h265", "H.265 / HEVC 8-bit (libx265)", "libx265", "mp4", "mp4", "mkv", "mov") { Lossless = true, MaxW = 16384, MaxH = 16384 },
            new DlCodec("h265_10", "H.265 / HEVC 10-bit (libx265, keeps HDR)", "libx265", "mp4", "mp4", "mkv", "mov") { Lossless = true, Ten = true, MaxW = 16384, MaxH = 16384 },
            new DlCodec("av1", "AV1 10-bit (SVT-AV1, keeps HDR)", "libsvtav1", "mp4", "mp4", "mkv", "webm") { Ten = true, MaxW = 16384, MaxH = 8704 },
            new DlCodec("vp9", "VP9 (libvpx, keeps HDR)", "libvpx-vp9", "webm", "webm", "mkv") { Lossless = true, Ten = true, MaxW = 65536, MaxH = 65536 },
            new DlCodec("prores_hq", "Apple ProRes 422 HQ 10-bit (editing)", "prores_ks", "mov", "mov", "mkv") { Ten = true, Chroma420 = false },
            new DlCodec("prores_xq", "Apple ProRes 4444 XQ 12-bit (editing, highest)", "prores_ks", "mov", "mov", "mkv") { Ten = true, Chroma420 = false },
            new DlCodec("dnxhr", "Avid DNxHR HQX 10-bit (editing)", "dnxhd", "mov", "mov", "mkv") { Ten = true, Chroma420 = false },
            new DlCodec("ffv1", "FFV1 - lossless archive (always lossless)", "ffv1", "mkv", "mkv") { Ten = true, Chroma420 = false },
            new DlCodec("h264_nvenc", "H.264 NVIDIA NVENC (graphics card)", "h264_nvenc", "mp4", "mp4", "mkv", "mov") { Lossless = true, MaxW = 4096, MaxH = 4096 },
            new DlCodec("hevc_nvenc", "H.265 10-bit NVIDIA NVENC (graphics card)", "hevc_nvenc", "mp4", "mp4", "mkv", "mov") { Lossless = true, Ten = true, MaxW = 8192, MaxH = 8192 },
            new DlCodec("av1_nvenc", "AV1 10-bit NVIDIA NVENC (RTX 40 / 50)", "av1_nvenc", "mp4", "mp4", "mkv", "webm") { Ten = true, MaxW = 8192, MaxH = 8192 },
            new DlCodec("hevc_qsv", "H.265 10-bit Intel Quick Sync (graphics card)", "hevc_qsv", "mp4", "mp4", "mkv", "mov") { Ten = true, MaxW = 8192, MaxH = 8192 },
            new DlCodec("av1_qsv", "AV1 10-bit Intel Quick Sync (Arc / Core Ultra)", "av1_qsv", "mp4", "mp4", "mkv", "webm") { Ten = true, MaxW = 8192, MaxH = 8192 },
            new DlCodec("hevc_amf", "H.265 10-bit AMD AMF (graphics card)", "hevc_amf", "mp4", "mp4", "mkv", "mov") { Ten = true, MaxW = 8192, MaxH = 8192 },
            new DlCodec("av1_amf", "AV1 10-bit AMD AMF (RX 7000 / 9000)", "av1_amf", "mp4", "mp4", "mkv", "webm") { Ten = true, MaxW = 8192, MaxH = 8192 },
        };
        public bool Available { get { return Encoder == null || FormatCatalog.HasEncoder(Encoder); } }
    }

    /// The settings of one download.
    public class DlJob
    {
        public string Url, Format = "bv*+ba/b", OutDir, Title, Id;
        public double Duration;
        public bool Original = true;                // keep the resolution
        public int Width, Height;                   // custom resolution
        public int Fit;                             // always the exact size chosen: 0 black bars (no distortion), 1 fill and crop the edges (no distortion), 2 stretch
        public int Scaler;                          // 0 Lanczos, 1 Spline, 2 Bicubic, 3 Nearest (pixel art)
        public DlCodec Codec = DlCodec.All[0];
        public bool NeedsVulkan;                    // 4.3: the last EncodeArgs uses FSR 1 (libplacebo, Vulkan GPU)
        public bool GpuUp;                          // 4.3: the last EncodeArgs enlarges on the GPU (NVIDIA CUDA or FSR 1 / Vulkan)
        public bool NoFsr;                          // 4.3: the GPU enlargement failed once: Lanczos on the CPU only
        public int Quality = 4;                     // 0 lossless, 1 visually lossless, 2 high, 3 standard, 4 Forge HQ, 5 Forge 4KHQ, 6 Forge XQ Super (4.3)
        public string Container = "auto";
        public int Audio;                           // 0 original (copy), 1 AAC 320k, 2 Opus 256k, 3 FLAC, 4 PCM 24-bit, 5 none
        public bool KeepHdr = true;
        public string SrcTrc;                       // transfer of the downloaded video (PQ or HLG), set by DlRunner

        public string ContainerFor()
        {
            if (Container != "auto") return Container;
            if (Codec.Key == "copy") return "mkv";
            if (Audio == 4 && Codec.DefaultContainer == "mp4") return "mov";
            if (Audio == 3 && Codec.DefaultContainer == "webm") return "mkv";
            return Codec.DefaultContainer;
        }

        /// a custom size with an odd width or height
        public bool OddExact { get { return !Original && ((Width & 1) == 1 || (Height & 1) == 1); } }
        /// codecs that can store 4:4:4 (no chroma subsampling, so any width and height)
        public bool Can444 { get { return Codec.Key == "h264" || Codec.Key == "h265" || Codec.Key == "h265_10" || Codec.Key == "vp9" || Codec.Key == "ffv1"; } }

        /// the chroma layout of the codec needs an even width / height (4:2:0 both, 4:2:2 the width; DNxHR both)
        public bool NeedsEvenW { get { return !Can444 && Codec.Key != "prores_xq"; } }
        public bool NeedsEvenH { get { return !Can444 && Codec.Key != "prores_xq" && Codec.Key != "prores_hq"; } }

        /// null when the settings fit together, else the reason
        public string Check()
        {
            if (!Codec.Available) return Codec.Label + " is not available in this FFmpeg build.";
            if (Codec.Key == "copy" && !Original) return "An exact copy keeps the original resolution: choose a codec to change the resolution.";
            if (!Original)
            {
                if (Width < 16 || Height < 16) return "The width and the height must be 16 pixels or more.";
                if ((Width % 2 == 1 && NeedsEvenW) || (Height % 2 == 1 && NeedsEvenH))
                    return Codec.Label + " can only store an even " + (Width % 2 == 1 && NeedsEvenW ? "width" : "height") + " (" + Width + " x " + Height + "): choose " +
                           (Width + (Width & 1)) + " x " + (Height + (NeedsEvenH ? Height & 1 : 0)) + ", or H.264, H.265, VP9, FFV1 or ProRes 4444 XQ, which store any size exactly.";
                if (Codec.MaxW > 0 && (Width > Codec.MaxW || Height > Codec.MaxH))
                    return Codec.Label + " cannot go above " + Codec.MaxW + " x " + Codec.MaxH + " (a limit of the codec itself). FFV1, ProRes, DNxHR and VP9 have no such limit.";
            }
            string c = ContainerFor();
            if (!Codec.Containers.Contains(c)) return Codec.Label + " cannot be stored in " + c.ToUpperInvariant() + ": choose " + string.Join(", ", Codec.Containers.Select(x => x.ToUpperInvariant()).ToArray()) + ".";
            if (c == "webm" && (Audio == 1 || Audio == 3 || Audio == 4)) return "WebM holds Opus audio only: choose Opus or the original audio.";
            if (c == "mp4" && Audio == 4) return "MP4 cannot hold PCM audio: choose MOV or MKV.";
            if (Quality == 0 && !Codec.Lossless && Codec.Key != "ffv1" && !Codec.Key.StartsWith("prores") && Codec.Key != "dnxhr" && Codec.Key != "copy")
                return Codec.Label + " has no lossless mode: choose FFV1, H.264 / H.265 / VP9, or the visually lossless quality.";
            return null;
        }

        static string N(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        /// FFmpeg arguments after "-i input" (video and audio), for the downloaded file with the given colour info.
        public string EncodeArgs(int srcW, int srcH, bool srcHdr, bool srcTen, out string vfDesc)
        {
            var vf = new List<string>();
            NeedsVulkan = false; GpuUp = false;
            string flags = new[] { "lanczos", "spline", "bicubic", "neighbor" }[Math.Max(0, Math.Min(3, Scaler))] + "+accurate_rnd+full_chroma_int+full_chroma_inp";
            bool hq = Quality >= 4;     // 4.3: Forge HQ — CRF 0, GPU / Lanczos upscaling + sharpening
            bool k4 = Quality >= 5;    // 4.3: Forge 4KHQ — + fine 4K sharpness (also in Forge XQ Super)
            bool xq = Quality == 6;    // 4.3: Forge XQ Super = Forge HQ + FSR 1 + Forge 4KHQ: FSR 1 first, also on NVIDIA
            bool ten = Codec.Ten && (srcTen || srcHdr || Quality <= 1 || hq);
            bool hdrOut = srcHdr && KeepHdr && Codec.Ten;
            if (srcHdr && !hdrOut)
                vf.Add("zscale=t=linear:npl=203,format=gbrpf32le,zscale=p=bt709,tonemap=tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=tv");   // HDR -> SDR
            string pix;
            switch (Codec.Key)
            {
                case "prores_hq": case "dnxhr": pix = "yuv422p10le"; break;
                case "prores_xq": pix = "yuv444p12le"; break;
                case "ffv1": pix = srcTen || srcHdr ? "yuv420p10le" : "yuv420p"; break;
                case "h264": pix = Quality == 0 || hq ? (srcTen ? "yuv420p10le" : "yuv420p") : "yuv420p"; break;
                case "h265": case "h264_nvenc": pix = "yuv420p"; break;
                case "hevc_nvenc": case "av1_nvenc": case "hevc_amf": case "av1_amf": pix = ten ? "p010le" : "yuv420p"; break;
                case "hevc_qsv": case "av1_qsv": pix = ten ? "p010le" : "nv12"; break;
                default: pix = ten ? "yuv420p10le" : "yuv420p"; break;
            }
            // the pixel format first: the resize then runs at the output precision (10 / 12-bit) and chroma layout
            if (OddExact && Can444)
                pix = pix.Contains("10") || pix.Contains("p010") ? "yuv444p10le" : "yuv444p";      // odd width or height: 4:4:4 keeps the exact size
            // 4.3: Forge 4KHQ fine sharpening at the source scale, before the resize (no denoise)
            if (k4 && Codec.Key != "ffv1" && !Codec.Key.StartsWith("prores") && Codec.Key != "dnxhr")
                vf.Add(ForgeHq.Prep4K());
            vf.Add("format=" + pix);
            int w = srcW, h = srcH;
            if (!Original)
            {
                // the output is always exactly Width x Height (Check() refuses sizes a codec cannot store)
                int tw = Width, th = Height;
                bool sub = !pix.Contains("444") && !pix.StartsWith("gbr");
                int div = sub && tw % 2 == 0 && th % 2 == 0 ? 2 : 1;
                // 4.3: Forge HQ — FSR 1 (EASU + RCAS) on the GPU for the enlargements, then the exact size / bars / crop below
                if (hq && !NoFsr && srcW > 0 && srcH > 0 && Codec.Key != "ffv1" && !Codec.Key.StartsWith("prores") && Codec.Key != "dnxhr")
                {
                    double fx = (double)tw / srcW, fy = (double)th / srcH;
                    double f = Fit == 0 ? Math.Min(fx, fy) : Math.Max(fx, fy);
                    int ow = Fit == 2 ? tw : (int)Math.Round(srcW * f), oh = Fit == 2 ? th : (int)Math.Round(srcH * f);
                    if (div == 2) { ow += ow % 2; oh += oh % 2; }
                    if ((Fit == 2 ? Math.Max(fx, fy) : f) > 1.05)
                    {
                        if (ForgeHq.CudaUsable && !(xq && ForgeHq.FsrUsable))
                        {
                            // NVIDIA graphics card: Lanczos with CUDA (no Vulkan); the CAS sharpening is added below
                            vf.Add(ForgeHq.CudaUpscale(ow, oh, pix) + ",format=" + pix);
                            GpuUp = true;
                        }
                        else if (ForgeHq.FsrUsable)
                        {
                            vf.Add(Scaling.FsrFilter(ow.ToString(), oh.ToString(), ForgeHq.FsrSharpness(ow, oh, k4), pix));
                            NeedsVulkan = GpuUp = true;
                        }
                    }
                }
                switch (Fit)
                {
                    case 2: vf.Add("scale=" + tw + ":" + th + ":flags=" + flags); break;
                    case 1: vf.Add("scale=" + tw + ":" + th + ":force_original_aspect_ratio=increase:force_divisible_by=" + div + ":flags=" + flags + ",crop=" + tw + ":" + th); break;
                    default: vf.Add("scale=" + tw + ":" + th + ":force_original_aspect_ratio=decrease:force_divisible_by=" + div + ":flags=" + flags + ",pad=" + tw + ":" + th + ":(ow-iw)/2:(oh-ih)/2:black"); break;
                }
                vf.Add("setsar=1");
                w = tw; h = th;
            }
            // 4.3: Forge HQ sharpening after the resize (not for the editing / archive codecs, kept untouched)
            if (hq && !NeedsVulkan && Codec.Key != "copy" && Codec.Key != "ffv1" && !Codec.Key.StartsWith("prores") && Codec.Key != "dnxhr")
            {
                double f = 1;
                if (!Original && srcW > 0 && srcH > 0)
                {
                    double fx = (double)w / srcW, fy = (double)h / srcH;
                    f = Fit == 0 ? Math.Min(fx, fy) : Math.Max(fx, fy);
                }
                vf.Add(ForgeHq.Sharpen(f, k4));
            }
            var a = new StringBuilder();
            a.Append("-vf \"" + string.Join(",", vf.ToArray()) + "\" ");
            int q = Quality;
            if (hq)
            {
                // 4.3: Forge HQ — the best quality of every codec (CRF 0)
                switch (Codec.Key)
                {
                    case "h264": a.Append("-c:v libx264 -preset slow -crf 0 "); break;
                    case "h265": case "h265_10": a.Append("-c:v libx265 -preset slow -crf 0 -tag:v hvc1 "); break;
                    case "av1": a.Append("-c:v libsvtav1 -preset 5 -crf 1 -svtav1-params tune=0 "); break;
                    case "vp9": a.Append("-c:v libvpx-vp9 -b:v 0 -crf 0 -row-mt 1 -deadline good -cpu-used 2 "); break;
                    case "h264_nvenc": case "hevc_nvenc": case "av1_nvenc":
                        a.Append("-c:v " + Codec.Encoder + " -preset p7 -tune hq -rc vbr -cq 1 -b:v 0 " + (Codec.Key == "hevc_nvenc" ? "-tag:v hvc1 " : "")); break;
                    case "hevc_qsv": case "av1_qsv": a.Append("-c:v " + Codec.Encoder + " -preset veryslow -global_quality 1" + (Codec.Key == "hevc_qsv" ? " -tag:v hvc1 " : " ")); break;
                    case "hevc_amf": case "av1_amf": a.Append("-c:v " + Codec.Encoder + " -quality quality -rc cqp -qp_i 1 -qp_p 1" + (Codec.Key == "hevc_amf" ? " -qp_b 1 -tag:v hvc1 " : " ")); break;
                    default: q = 1; break;      // ProRes, DNxHR, FFV1: their own fixed quality below
                }
            }
            if (!hq || q < 4)
            switch (Codec.Key)
            {
                case "h264": a.Append(q == 0 ? "-c:v libx264 -preset slow -qp 0 " : "-c:v libx264 -preset slow -crf " + new[] { 0, 14, 18, 22 }[q] + " "); break;
                case "h265": case "h265_10": a.Append(q == 0 ? "-c:v libx265 -preset slow -x265-params lossless=1 " : "-c:v libx265 -preset slow -crf " + new[] { 0, 15, 19, 23 }[q] + " -tag:v hvc1 "); break;
                case "av1": a.Append("-c:v libsvtav1 -preset 5 -crf " + new[] { 12, 18, 26, 32 }[q] + " -svtav1-params tune=0 "); break;
                case "vp9": a.Append(q == 0 ? "-c:v libvpx-vp9 -lossless 1 -row-mt 1 " : "-c:v libvpx-vp9 -b:v 0 -crf " + new[] { 0, 15, 24, 31 }[q] + " -row-mt 1 -deadline good -cpu-used 2 "); break;
                case "prores_hq": a.Append("-c:v prores_ks -profile:v 3 -vendor apl0 "); break;
                case "prores_xq": a.Append("-c:v prores_ks -profile:v 5 -vendor apl0 "); break;
                case "dnxhr": a.Append("-c:v dnxhd -profile:v dnxhr_hqx "); break;
                case "ffv1": a.Append("-c:v ffv1 -level 3 -coder 1 -context 1 -g 1 -slices 16 -slicecrc 1 "); break;
                case "h264_nvenc": case "hevc_nvenc": case "av1_nvenc":
                    a.Append("-c:v " + Codec.Encoder + " -preset p7 " + (q == 0 && Codec.Lossless ? "-tune lossless " : "-tune hq -rc vbr -cq " + new[] { 12, 15, 20, 25 }[q] + " -b:v 0 ") + (Codec.Key == "hevc_nvenc" ? "-tag:v hvc1 " : "")); break;
                case "hevc_qsv": case "av1_qsv": a.Append("-c:v " + Codec.Encoder + " -preset veryslow -global_quality " + new[] { 12, 16, 21, 26 }[q] + (Codec.Key == "hevc_qsv" ? " -tag:v hvc1 " : " ")); break;
                case "hevc_amf": case "av1_amf": a.Append("-c:v " + Codec.Encoder + " -quality quality -rc cqp -qp_i " + new[] { 12, 16, 21, 26 }[q] + " -qp_p " + new[] { 14, 18, 23, 28 }[q] + (Codec.Key == "hevc_amf" ? " -qp_b " + new[] { 16, 20, 25, 30 }[q] + " -tag:v hvc1 " : " ")); break;
            }
            if (hdrOut) a.Append("-color_primaries bt2020 -colorspace bt2020nc -color_trc " + (SrcTrc == "arib-std-b67" ? "arib-std-b67" : "smpte2084") + " ");
            else if (srcHdr) a.Append("-color_primaries bt709 -colorspace bt709 -color_trc bt709 ");
            vfDesc = Original ? srcW + " x " + srcH : w + " x " + h;
            return a.ToString();
        }

        /// srcAudio: codec of the downloaded audio. An exact copy is kept when the container takes that codec;
        /// otherwise the audio is converted with the least loss the container allows (Opus for WebM, ALAC lossless for MOV, AAC for MP4).
        public string AudioArgs(string container, string srcAudio)
        {
            srcAudio = srcAudio ?? "";
            if (Audio == 0 && srcAudio.Length > 0)
            {
                bool ok = container == "mkv" || (container == "webm" ? srcAudio == "opus" || srcAudio == "vorbis"
                        : container == "mov" ? srcAudio == "aac" || srcAudio == "alac" || srcAudio == "mp3" || srcAudio == "ac3" || srcAudio == "eac3" || srcAudio.StartsWith("pcm_")
                        : srcAudio == "aac" || srcAudio == "opus" || srcAudio == "mp3" || srcAudio == "ac3" || srcAudio == "eac3" || srcAudio == "flac" || srcAudio == "alac");
                if (!ok) return container == "webm" ? "-c:a libopus -b:a 256k " : container == "mov" ? "-c:a alac " : "-c:a aac -b:a 320k ";
            }
            return AudioArgs();
        }

        public string AudioArgs()
        {
            switch (Audio)
            {
                case 1: return "-c:a aac -b:a 320k ";
                case 2: return "-c:a libopus -b:a 256k ";
                case 3: return "-c:a flac -compression_level 8 ";
                case 4: return "-c:a pcm_s24le ";
                case 5: return "-an ";
                default: return "-c:a copy ";
            }
        }
    }

    /// Runs a download: yt-dlp, then FFmpeg (copy or conversion). Messages and progress go to the callbacks.
    public class DlRunner
    {
        public Action<string> Log;
        public Action<string, double> Progress;     // stage, 0..1
        volatile bool cancel;
        Process current;
        public void Cancel() { cancel = true; try { if (current != null && !current.HasExited) current.Kill(); } catch { } }

        int Run(string exe, string args, Action<string> onOut, Action<string> onErr)
        {
            // 4.2: through the Rust process engine when it is there (yt-dlp, Deno and FFmpeg stop together on cancel)
            int rc; bool wasCancelled;
            if (RustEngine.TryRun(exe, args, 0, true, new Dictionary<string, string> { { "PYTHONIOENCODING", "utf-8" } },
                    (k, t) => { if (k == 'O') onOut(t); else if (k == 'L') onErr(t); }, () => cancel, pr => current = pr, out rc, out wasCancelled))
            {
                current = null;
                return wasCancelled ? -1 : rc;
            }
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            using (var p = Process.Start(psi))
            {
                current = p;
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) onErr(e.Data); };
                p.BeginErrorReadLine();
                string line;
                while ((line = p.StandardOutput.ReadLine()) != null) onOut(line);
                p.WaitForExit();
                current = null;
                return p.ExitCode;
            }
        }

        public OnlineVideo Analyse(string url, out string error)
        {
            error = null;
            var json = new StringBuilder(); var err = new StringBuilder();
            int code;
            try { code = Run(YtDlp.Exe, YtDlp.BaseArgs() + "-J \"" + url + "\"", l => json.AppendLine(l), l => err.AppendLine(l)); }
            catch (Exception ex) { error = ex.Message; return null; }
            if (code != 0 || json.Length == 0) { error = LastError(err.ToString()) ?? "yt-dlp stopped with code " + code; return null; }
            try { return OnlineVideo.FromJson(json.ToString()); }
            catch (Exception ex) { error = "The information could not be read: " + ex.Message; return null; }
        }

        static string LastError(string s)
        {
            var lines = s.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var e = lines.LastOrDefault(x => x.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase)) ?? lines.LastOrDefault();
            return e;
        }

        /// the first meaningful FFmpeg error line (the last lines only say that the output could not be opened)
        static string FfError(string s)
        {
            var lines = s.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var e = lines.FirstOrDefault(x => Regex.IsMatch(x, "Unable|Undefined|not supported|Invalid|No such|Could not|cannot|too (large|big)|exceeds|out of memory", RegexOptions.IgnoreCase));
            return e ?? lines.LastOrDefault();
        }

        static string Safe(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = Regex.Replace(name, @"\s+", " ").Trim().TrimEnd('.');
            return name.Length > 120 ? name.Substring(0, 120).Trim() : name.Length == 0 ? "video" : name;
        }

        static bool ProbeSize(string file, out int w, out int h)
        {
            w = h = 0;
            try
            {
                var psi = new ProcessStartInfo(Runner.FFprobe, "-v error -select_streams v:0 -show_entries stream=width,height -of csv=p=0 \"" + file + "\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    var t = p.StandardOutput.ReadToEnd().Trim().Split('\n')[0].Split(',');
                    p.WaitForExit(20000);
                    return t.Length >= 2 && int.TryParse(t[0], out w) && int.TryParse(t[1].Trim(), out h);
                }
            }
            catch { return false; }
        }

        /// returns the final file, or null (error in error)
        public string Run(DlJob job, out string error)
        {
            error = null;
            string tmp = Path.Combine(Path.GetTempPath(), "FFmpegForge-download-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            try
            {
                // 1. download (best quality, video and audio merged into MKV without re-encoding)
                Log("Downloading with yt-dlp (" + job.Format + ")…");
                var err = new StringBuilder();
                var rx = new Regex(@"FFPROG\s+([\d.]+)%?\s*(\S*)\s*(\S*)");
                int code = Run(YtDlp.Exe, YtDlp.BaseArgs() + "--newline --no-part --progress-template \"download:FFPROG %(progress._percent_str)s %(progress._speed_str)s %(progress._eta_str)s\" " +
                               "-f \"" + job.Format + "\" --merge-output-format mkv -o \"" + Path.Combine(tmp, "dl.%(ext)s") + "\" \"" + job.Url + "\"",
                               l =>
                               {
                                   var m = rx.Match(l.Replace("%", "% "));
                                   double pct;
                                   if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out pct)) Progress("Downloading  " + m.Groups[2].Value + "  ETA " + m.Groups[3].Value, pct / 100);
                                   else if (l.StartsWith("[Merger]") || l.StartsWith("[download] Destination")) Log(l);
                               },
                               l => { err.AppendLine(l); if (l.StartsWith("ERROR") || l.StartsWith("WARNING")) Log(l); });
                if (cancel) { error = "Cancelled."; return null; }
                var got = Directory.GetFiles(tmp).Where(f => !f.EndsWith(".part") && !f.EndsWith(".ytdl")).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
                if (code != 0 || got == null) { error = LastError(err.ToString()) ?? "yt-dlp stopped with code " + code; return null; }

                // 2. what was downloaded
                int sw = 0, sh = 0; bool hdr = false, ten = false; string scodec = "", acodec = "";
                try
                {
                    var psi = new ProcessStartInfo(Runner.FFprobe, "-v error -show_entries stream=codec_type,width,height,pix_fmt,color_transfer,codec_name -of compact=p=0 \"" + got + "\"")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    using (var p = Process.Start(psi))
                    {
                        int nv = 0;
                        foreach (var line in p.StandardOutput.ReadToEnd().Split('\n'))      // one line per stream: key=value|key=value…
                        {
                            var d = new Dictionary<string, string>();
                            foreach (var part in line.Trim().Split('|')) { int eq = part.IndexOf('='); if (eq > 0) d[part.Substring(0, eq)] = part.Substring(eq + 1); }
                            string type, v;
                            if (!d.TryGetValue("codec_type", out type)) continue;
                            if (type == "audio") { if (acodec.Length == 0 && d.TryGetValue("codec_name", out v)) acodec = v; continue; }
                            if (type != "video" || ++nv != 1) continue;
                            if (d.TryGetValue("width", out v)) int.TryParse(v, out sw);
                            if (d.TryGetValue("height", out v)) int.TryParse(v, out sh);
                            if (d.TryGetValue("pix_fmt", out v)) ten = v.Contains("10") || v.Contains("12");
                            if (d.TryGetValue("color_transfer", out v)) { hdr = v == "smpte2084" || v == "arib-std-b67"; job.SrcTrc = v; }
                            if (d.TryGetValue("codec_name", out v)) scodec = v;
                        }
                        p.WaitForExit(20000);
                    }
                }
                catch { }
                Log("Downloaded: " + scodec + " " + sw + " x " + sh + (ten ? " 10-bit" : "") + (hdr ? " HDR" : "") + (acodec.Length > 0 ? ", audio " + acodec : ""));

                // 3. copy or convert
                Directory.CreateDirectory(job.OutDir);
                string ext = job.ContainerFor();
                string desc;
                string vargs = job.Codec.Key == "copy" ? "-c:v copy " : job.EncodeArgs(sw, sh, hdr, ten, out desc);
                string tag = job.Codec.Key == "copy" ? "original" : (job.Original ? sw + "x" + sh : job.Width + "x" + job.Height) + ", " + job.Codec.Key.Replace("_", " ");
                string name = Safe(job.Title ?? "video") + (string.IsNullOrEmpty(job.Id) ? "" : " [" + job.Id + "]") + " (" + tag + ")";
                string outp = Path.Combine(job.OutDir, name + "." + ext);
                for (int n = 2; File.Exists(outp); n++) outp = Path.Combine(job.OutDir, name + " " + n + "." + ext);
                string mov = ext == "mp4" || ext == "mov" ? "-movflags +faststart " : "";
                string args = "-hide_banner -nostdin -y " + (job.NeedsVulkan ? Scaling.VulkanArgs : "") + "-i \"" + got + "\" -map 0:v:0 " + (job.Audio == 5 ? "" : "-map 0:a:0? ") + "-map_metadata 0 " +
                              vargs + job.AudioArgs(ext, acodec) + mov + "-progress pipe:1 -nostats \"" + outp + "\"";
                Log(job.Codec.Key == "copy" ? "Writing the exact copy (" + ext.ToUpperInvariant() + ")…" : "Converting to " + job.Codec.Label + " " + (job.Original ? sw + " x " + sh : job.Width + " x " + job.Height) + "…");
                var ferr = new StringBuilder();
                double dur = job.Duration;
                Func<string, int> encode = ea => Run(Runner.FFmpeg, ea, l =>
                {
                    if (!l.StartsWith("out_time_us=") || dur <= 0) return;
                    double us; if (double.TryParse(l.Substring(12), NumberStyles.Float, CultureInfo.InvariantCulture, out us)) Progress(job.Codec.Key == "copy" ? "Writing" : "Converting", Math.Min(1, us / 1e6 / dur));
                }, l => { ferr.AppendLine(l); if (ferr.Length > 20000) ferr.Remove(0, 10000); });
                if (job.GpuUp) Log(job.NeedsVulkan ? (job.Quality == 6 ? "Forge XQ Super: " : "Forge HQ: ") + "FSR 1 upscaling on the graphics card (Vulkan)." : "Forge HQ: upscaling on the NVIDIA graphics card (CUDA).");
                code = encode(args);
                if (!cancel && (code != 0 || !File.Exists(outp)) && job.GpuUp)
                {
                    // 4.3: the GPU upscaling could not run on this graphics card: the same encode with the Lanczos scaler + sharpening
                    Log("The graphics card could not do the upscaling: converting again with the Lanczos scaler on the processor.");
                    try { if (File.Exists(outp)) File.Delete(outp); } catch { }
                    job.NoFsr = true; ferr.Clear();
                    vargs = job.EncodeArgs(sw, sh, hdr, ten, out desc);
                    args = "-hide_banner -nostdin -y -i \"" + got + "\" -map 0:v:0 " + (job.Audio == 5 ? "" : "-map 0:a:0? ") + "-map_metadata 0 " +
                           vargs + job.AudioArgs(ext, acodec) + mov + "-progress pipe:1 -nostats \"" + outp + "\"";
                    code = encode(args);
                }
                if (cancel) { try { File.Delete(outp); } catch { } error = "Cancelled."; return null; }
                if (code != 0 || !File.Exists(outp))
                {
                    // an exact copy into a container that does not take the original codecs: MKV takes them all
                    if (job.Codec.Key == "copy" && ext != "mkv")
                    {
                        try { File.Delete(outp); } catch { }
                        string mk = Path.ChangeExtension(outp, ".mkv");
                        File.Copy(got, mk, true);
                        Log("The original codecs do not fit in " + ext.ToUpperInvariant() + ": saved as MKV instead.");
                        return mk;
                    }
                    error = FfError(ferr.ToString()) ?? "FFmpeg stopped with code " + code;
                    if (job.Codec.Encoder != null && (job.Codec.Encoder.Contains("nvenc") || job.Codec.Encoder.Contains("qsv") || job.Codec.Encoder.Contains("amf")))
                        error += "  -  the graphics card encoder could not start: check that this graphics card supports it and that its driver is up to date, or choose a software codec.";
                    try { File.Delete(outp); } catch { }
                    return null;
                }
                if (job.Codec.Key != "copy" && !job.Original)
                {
                    int ow, oh;
                    if (ProbeSize(outp, out ow, out oh) && ow > 0)
                    {
                        if (ow == job.Width && oh == job.Height) Log("Output size checked: " + ow + " x " + oh + ", as chosen.");
                        else
                        {
                            try { File.Delete(outp); } catch { }
                            error = "The encoder wrote " + ow + " x " + oh + " instead of " + job.Width + " x " + job.Height + ": the file was deleted. Choose another codec (H.264, H.265, VP9 or FFV1 store any size).";
                            return null;
                        }
                    }
                }
                Progress("Done", 1);
                return outp;
            }
            catch (Exception ex) { error = ex.Message; return null; }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }
    }
}
