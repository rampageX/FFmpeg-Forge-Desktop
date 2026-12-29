using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace FFmpegForge
{
    /// 5.1: LTX 2.5 CQ Enhancer: the "CQ Video and Image Enhancer" LoRAs of CQdesign (huggingface.co/CQdesign/LTX-2.5-CQ-Video-and-Image-Enhancer-LoRAs)
    /// on Lightricks' LTX-2.5 22B, run by the WanGP that "LTX 2.5 Upscale" already uses (forge_ltx_cq.py, the author's settings).
    /// It redraws and repairs the picture; the size asked for comes from the usual resize afterwards.
    /// Nothing is shipped: the LoRA (1.3 GB) is downloaded from the author's page at the first use and checked (SHA-256),
    /// WanGP downloads LTX-2.5 Dev itself (tens of GB).
    public static class CqEnhancer
    {
        public const string Name = "LTX 2.5 CQ Enhancer";
        public const string Url = "https://huggingface.co/CQdesign/LTX-2.5-CQ-Video-and-Image-Enhancer-LoRAs";
        public const string License = "LoRA: no licence stated (personal use) · LTX-2 Community License · WanGP Community License 2.0";
        public const string VideoFile = "ltx2.5-CQ-enhancer-lora-V2.safetensors", PictureFile = "ltx2.5-CQ-enhancer-lora-for-images-rank128.safetensors";
        const string VideoSha = "bc0924477007509db63a5a1a6c51c83194e724e8db6f04bc1fc3ba8225a5b730", PictureSha = "c62abb5ef784c24b5bffc798c0ed9098404f3118ab8c446693de647821c6ee96";
        public const int VideoShort = 720, PictureLong = 1920;      // sizes of the author's workflows
        public static bool Is(string key) { return key == "cq"; }

        /// The Explorer option runs without the main window: the WanGP folder chosen there is read from the settings.
        static void LoadDir()
        {
            try
            {
                string v;
                if (string.IsNullOrEmpty(LtxEngine.Dir) && QuickConvert.Settings.TryGetValue("ltx_dir", out v) && !string.IsNullOrWhiteSpace(v)) LtxEngine.Dir = v.Trim();
                if (LtxEngine.App == null && LtxEngine.AppFolder(LtxEngine.DefaultInstallDir) != null) LtxEngine.Dir = LtxEngine.DefaultInstallDir;
            }
            catch { }
        }

        public static bool Ready { get { LoadDir(); return LtxEngine.Ready; } }
        /// null when WanGP is there, else what to do. The LoRA itself is downloaded at the first use.
        public static string Missing()
        {
            if (Ready) return null;
            return AppPaths.IsWindows ? Name + " runs on WanGP, which is not installed: open FFmpeg Forge > AI Models > \"" + Name + "\" > Install (NVIDIA card, tens of GB)."
                                      : Name + " runs on WanGP: install WanGP yourself (NVIDIA card), then choose its folder in the \"LTX 2.5 Upscale\" section.";
        }

        public static string LoraDir { get { return Path.Combine(LtxEngine.Root, "loras"); } }

        /// The LoRA in FFmpeg Forge's folder, or in WanGP's own one. null when it is not there yet.
        public static string Lora(bool picture)
        {
            LoadDir();
            string f = picture ? PictureFile : VideoFile, app = LtxEngine.App;
            foreach (var d in new[] { LoraDir, app == null ? null : Path.Combine(app, "loras", "ltx2"), app == null ? null : Path.Combine(app, "loras") })
                try { if (d != null && File.Exists(Path.Combine(d, f))) return Path.Combine(d, f); } catch { }
            return null;
        }

        static readonly object fetchLock = new object();
        /// Downloads the LoRA when it is missing (once, checked against the SHA-256 of the author's page). null + error on failure.
        public static string Ensure(bool picture, Action<string, double> progress, Func<bool> cancel, out string error)
        {
            error = Missing(); if (error != null) return null;
            lock (fetchLock)
            {
                string have = Lora(picture); if (have != null) return have;
                string f = picture ? PictureFile : VideoFile, dest = Path.Combine(LoraDir, f), tmp = dest + ".download";
                try
                {
                    Directory.CreateDirectory(LoraDir);
                    try { var di = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(LoraDir))); if (di.AvailableFreeSpace < 2L << 30) { error = "there is not enough free space on " + di.Name + " for the CQ LoRA (1.3 GB)."; return null; } } catch { }
                    YtDlpSetup.Fetch(Url + "/resolve/main/" + f, tmp, "Downloading the CQ LoRA (1.3 GB)", progress, cancel, true);
                    progress("Checking the file", 1);
                    string h = YtDlpSetup.Sha256(tmp), want = picture ? PictureSha : VideoSha;
                    if (!h.Equals(want, StringComparison.OrdinalIgnoreCase)) { error = "the downloaded " + f + " does not have the expected SHA-256 (" + h + "): deleted, not used. The author may have changed the file."; return null; }
                    if (File.Exists(dest)) File.Delete(dest);
                    File.Move(tmp, dest);
                    return dest;
                }
                catch (Exception ex)
                {
                    error = cancel() ? "Cancelled." : "the CQ LoRA could not be downloaded (" + ex.Message + "). You can download " + f + " from " + Url + " and put it in " + LoraDir + ".";
                    return null;
                }
                finally { foreach (var t in new[] { tmp, tmp + ".part" }) try { if (File.Exists(t)) File.Delete(t); } catch { } }
            }
        }

        /// Size the model works at: short side 720 for videos, long side 1920 for pictures (smaller sources are enlarged, larger ones reduced),
        /// at most 1920 x 1088 pixels in all once rounded up to multiples of 64: WanGP refuses more, for pictures too (a 4:3 photo: about 1600 x 1200).
        public static void WorkSize(double w, double h, bool picture, out int gw, out int gh)
        {
            double k = picture ? PictureLong / Math.Max(w, h) : VideoShort / Math.Min(w, h);
            while (true)
            {
                gw = Math.Max(64, (int)Math.Round(w * k / 2) * 2); gh = Math.Max(64, (int)Math.Round(h * k / 2) * 2);
                if ((long)((gw + 63) / 64 * 64) * ((gh + 63) / 64 * 64) <= 1920L * 1088 || Math.Max(gw, gh) <= 128) return;
                k *= 0.98;
            }
        }

        static string Q(string x) { return "\"" + x.Replace("\"", "\\\"") + "\""; }

        static string Script()
        {
            string path = Path.Combine(LtxEngine.Root, "forge_ltx_cq.py");
            try
            {
                string want;
                using (var st = typeof(CqEnhancer).Assembly.GetManifestResourceStream("forge_ltx_cq.py"))
                using (var r = new StreamReader(st, Encoding.UTF8)) want = r.ReadToEnd().Replace("\r\n", "\n");
                if (!File.Exists(path) || File.ReadAllText(path) != want) File.WriteAllText(path, want, new UTF8Encoding(false));
            }
            catch { }
            return path;
        }

        /// Fills the "helper" part of a decoder -> model -> encoder pass (raw RGB24, w x h in, ow x oh out).
        public static void Fill(Rtx.DriverPlan p, string lora, int w, int h, int ow, int oh, bool picture, string profile, string attention)
        {
            p.Helper = LtxEngine.Python(LtxEngine.App); p.HelperName = "ForgeCQ";
            p.HelperArgs = string.Format(CultureInfo.InvariantCulture, "-u {0} -w {1} -h {2} -ow {3} -oh {4} -short {5} -long {6}{7} -profile {8} -attention {9}", Q(Script()), w, h, ow, oh,
                               VideoShort, PictureLong, picture ? " -picture" : "", profile ?? "4", attention ?? "sdpa") +
                           " -wangp " + Q(Path.GetFullPath(LtxEngine.App)) + " -lora " + Q(lora ?? Path.Combine(LoraDir, picture ? PictureFile : VideoFile)) +
                           " -tmp " + Q(Path.Combine(Path.GetFullPath(LtxEngine.Root), "cq-temp")) + " -ffmpeg " + Q(Runner.FFmpeg);
        }

        /// "ForgeCQ status ..." line of the helper -> the text to show, null for the other lines.
        public static string StatusOf(string line) { const string k = "ForgeCQ status "; return line != null && line.StartsWith(k) ? line.Substring(k.Length).Trim() : null; }      // the loading is told by FORGE_LOADING

        public static string Status()
        {
            string m = Missing(); if (m != null) return m;
            return "Ready: WanGP in " + LtxEngine.App + "\n" + (Lora(false) != null || Lora(true) != null ? "" : "First use: the CQ LoRA (1.3 GB) is downloaded, then ") +
                   (Lora(false) != null || Lora(true) != null ? "WanGP downloads the LTX 2.5 Dev model (tens of GB) if it is not there yet." : "WanGP downloads the LTX 2.5 Dev model (tens of GB).");
        }

        public static string Uninstall()
        {
            try { foreach (var f in new[] { VideoFile, PictureFile }) { string p = Path.Combine(LoraDir, f); if (File.Exists(p)) File.Delete(p); } return null; }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
