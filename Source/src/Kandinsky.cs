using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace FFmpegForge
{
    /// 3.0.1.2 — Kandinsky Upscaler (VIDEO SETTINGS). Kandinsky 6.0 Video Super-Resolution by Kandinsky Lab
    /// (github.com/kandinskylab/kandinsky-6-sr, MIT): a generative video upscaler (KVAE → latent upscaler → 2-step
    /// distilled SR DiT, tiled → KVAE decode) that rebuilds detail and texture, ×2, ×2.25 or ×4.
    /// FFmpeg Forge installs Python, PyTorch, the official kandinsky_sr package and the official Hugging Face bundle in
    /// its own Kandinsky folder, and streams the frames through forge_kandinsky.py:
    ///   ffmpeg (trim, decode → RGB) → forge_kandinsky.py (GPU) → ffmpeg (lossless UT Video intermediate, audio copied)
    /// The intermediate then goes through the normal export (codecs, resolution, audio…), like the other stages.
    public static class KandinskyEngine
    {
        public static string Dir = "";
        public static readonly string[] ModelLabels = {
            "VSR 2.0 — 2 steps (recommended)",
            "VSR 1.0 — 2 steps",
            "VSR 1.0 teacher — slower" };
        public static readonly string[] Models = {
            "kandinskylab/Kandinsky-6.0-VSR-2.0-distilled2steps-Diffusers",
            "kandinskylab/Kandinsky-6.0-VSR-distilled2steps-5s-Diffusers",
            "kandinskylab/Kandinsky-6.0-VSR-5s-Diffusers" };
        /// Hugging Face commits the installer pins (empty = the repository's current revision).
        public static readonly string[] Revisions = { "97dec7ebe8b617aecbaac1938d265c7b6cdb35a3", "", "" };
        public static string InstallerArgs(string repo)
        {
            int i = Array.IndexOf(Models, repo);
            string rev = i >= 0 ? Revisions[i] : "";
            return Installers.QuoteArg(repo) + (rev.Length > 0 ? " " + rev : "");
        }
        public static readonly string[] ScaleLabels = { "×2", "×2.25", "×4" };
        public static readonly double[] Scales = { 2, 2.25, 4 };
        public static readonly string[] ChunkLabels = { "121 frames (trained length)", "81 frames (less VRAM)", "49 frames (least VRAM)" };
        public static readonly int[] Chunks = { 121, 81, 49 };
        public const string RepoZip = "https://github.com/kandinskylab/kandinsky-6-sr/archive/refs/heads/main.zip";
        public const string TorchCmd = "torch==2.10.0 torchvision==0.25.0 --index-url https://download.pytorch.org/whl/cu128";
        public const int MaxOutLong = 7680;

        public static string DefaultInstallDir
        {
            get
            {
                string app = Path.Combine(AppPaths.AppDir, "Kandinsky");
                try
                {
                    string probeDir = Directory.Exists(app) ? app : AppPaths.AppDir;
                    string t = Path.Combine(probeDir, ".ffmpegforge-write-test"); File.WriteAllText(t, "x"); File.Delete(t);
                    return app;
                }
                catch { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FFmpegForge", "Kandinsky"); }
            }
        }

        public static string Root { get { return string.IsNullOrEmpty(Dir) ? DefaultInstallDir : Dir; } }
        public static string Cache { get { return Path.Combine(Root, "hf"); } }
        public static string Helper { get { return Path.Combine(Root, "forge_kandinsky.py"); } }

        public static string Python
        {
            get
            {
                foreach (var p in new[] { Path.Combine(Root, "venv", "Scripts", "python.exe"), Path.Combine(Root, "venv", "bin", "python") })
                    try { if (File.Exists(p)) return p; } catch { }
                return null;
            }
        }

        static bool PackageInstalled
        {
            get
            {
                foreach (var sp in new[] { Path.Combine(Root, "venv", "Lib", "site-packages"), Path.Combine(Root, "venv", "lib") })
                {
                    try
                    {
                        if (!Directory.Exists(sp)) continue;
                        if (Directory.GetDirectories(sp, "kandinsky_sr", SearchOption.AllDirectories).Length > 0) return true;
                    }
                    catch { }
                }
                return false;
            }
        }

        /// The Hugging Face bundle is downloaded (models--org--name\snapshots\...).
        public static bool ModelDownloaded(string repo)
        {
            try
            {
                string d = Path.Combine(Cache, "hub", "models--" + repo.Replace("/", "--"), "snapshots");
                if (!Directory.Exists(d)) return false;
                foreach (var snap in Directory.GetDirectories(d))
                    if (Directory.Exists(Path.Combine(snap, "transformer")) && Directory.Exists(Path.Combine(snap, "vae"))) return true;
            }
            catch { }
            return false;
        }

        public static bool Ready { get { return Python != null && PackageInstalled; } }

        public static string Status(string repo)
        {
            if (AppPaths.IsMac) return "Kandinsky Upscaler needs an NVIDIA GPU with CUDA: Windows and Linux only.";
            if (Ready)
                return "Ready: Kandinsky 6.0 VSR installed in " + Root +
                       (repo != null && !ModelDownloaded(repo) ? "\nThis model is downloaded on its first use (several GB)." : "");
            if (Python != null) return "Kandinsky is partly installed in " + Root + ": click \"Install Kandinsky Upscaler\" again to finish.";
            return "Kandinsky Upscaler is not installed yet: click \"Install Kandinsky Upscaler\" (Python, PyTorch CUDA and the model: about 10 GB).";
        }

        public static void SyncHelper()
        {
            try
            {
                Directory.CreateDirectory(Root);
                string want;
                using (var st = typeof(KandinskyEngine).Assembly.GetManifestResourceStream("forge_kandinsky.py"))
                using (var r = new StreamReader(st, Encoding.UTF8)) want = r.ReadToEnd().Replace("\r\n", "\n");
                if (!File.Exists(Helper) || File.ReadAllText(Helper) != want) File.WriteAllText(Helper, want, new UTF8Encoding(false));
            }
            catch { }
        }

        public static string WriteInstaller(string root, string repo)
        {
            return Installers.Prepare("install_kandinsky.bat", root);     // plain-text script from the installers folder
        }

        /// Linux installer (bash): the same steps as install_kandinsky.bat.
        public static string WriteInstallerSh(string root, string repo)
        {
            return Installers.Prepare("install_kandinsky.sh", root);     // plain-text script from the installers folder
        }

        /// Opens a terminal window running the script (Linux desktops), null when none is found.
        public static System.Diagnostics.Process StartInTerminal(string script, string workDir, string args = null)
        {
            var terms = new[] {
                new[] { "x-terminal-emulator", "-e" }, new[] { "gnome-terminal", "--" }, new[] { "konsole", "-e" },
                new[] { "xfce4-terminal", "-x" }, new[] { "mate-terminal", "-x" }, new[] { "tilix", "-e" }, new[] { "alacritty", "-e" },
                new[] { "kitty", "" }, new[] { "xterm", "-e" } };
            string path = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";
            foreach (var t in terms)
            {
                bool found = false;
                foreach (var d in path.Split(':')) { try { if (d.Length > 0 && File.Exists(Path.Combine(d, t[0]))) { found = true; break; } } catch { } }
                if (!found) continue;
                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo(t[0], (t[1].Length > 0 ? t[1] + " " : "") + "bash \"" + script + "\"" + (string.IsNullOrEmpty(args) ? "" : " " + args)) { WorkingDirectory = workDir, UseShellExecute = false };
                    var p = System.Diagnostics.Process.Start(psi);
                    if (p != null) return p;
                }
                catch { }
            }
            return null;
        }

        static string Q(string x) { return "\"" + x.Replace("\"", "\\\"") + "\""; }

        public static string Label(ConvSettings s)
        {
            return "Kandinsky Upscaler ×" + s.KdScale.ToString("0.##", CultureInfo.InvariantCulture);
        }

        /// source → Kandinsky 6.0 VSR → upscaled lossless intermediate (trim applied, audio copied).
        public static AiDenoise.Stage Build(Job job, ConvSettings s, out string error)
        {
            error = null;
            if (!Ready) { error = Status(null); return null; }
            int w = job.Width, h = job.Height;
            if (w < 16 || h < 16) { error = "Could not read the picture size (ffprobe)."; return null; }
            double sc = s.KdScale == 2.25 || s.KdScale == 4 ? s.KdScale : 2;
            int ow = (int)Math.Round(w * sc), oh = (int)Math.Round(h * sc);
            ow -= ow % 2; oh -= oh % 2;
            if (Math.Max(ow, oh) > MaxOutLong)
            { error = "Kandinsky Upscaler: " + w + "×" + h + " ×" + sc.ToString("0.##", CultureInfo.InvariantCulture) + " would give " + ow + "×" + oh + " (8K maximum). Choose ×2 or reduce the resolution first."; return null; }
            SyncHelper();
            var st = new AiDenoise.Stage { Picture = false };
            st.TempDir = Path.Combine(Path.GetTempPath(), "FFmpegForge-Kandinsky-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            st.Intermediate = Path.Combine(st.TempDir, "kandinsky.mkv");
            int fn = job.FpsNum > 0 ? job.FpsNum : 30, fd = job.FpsDen > 0 ? job.FpsDen : 1;
            if (s.Fps > 0) { fn = (int)Math.Round(s.Fps * 1000); fd = 1000; }
            string rate = fn + "/" + fd;
            double ss = s.TrimStart > 0 ? s.TrimStart : 0, to = s.TrimEnd > 0 ? s.TrimEnd : -1;
            string trim = (ss > 0 ? "-ss " + Formats.Inv(ss) + " " : "") + (to > ss && to > 0 ? "-to " + Formats.Inv(to) + " " : "");
            double dur = job.Duration;
            if (to > 0 && (dur <= 0 || to < dur)) dur = to;
            dur = Math.Max(0, dur - ss);
            st.Seconds = dur;
            string m709 = oh >= 720 ? "bt709" : "smpte170m";
            string model = string.IsNullOrEmpty(s.KdModel) ? Models[0] : s.KdModel;
            int chunk = s.KdChunk > 0 ? s.KdChunk : 121;
            var p = new Rtx.DriverPlan { W = w, H = h, OW = ow, OH = oh, Expected = dur, Helper = Python, HelperName = "ForgeKD" };
            p.DecArgs = "-hide_banner -nostdin -loglevel error " + trim + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -dn -r " + rate +
                        " -vf " + Q("scale=" + w + ":" + h + ",format=rgb24") + " -f rawvideo -";
            p.HelperArgs = "-u " + Q(Helper) + " -w " + w + " -h " + h + " -s " + sc.ToString("0.##", CultureInfo.InvariantCulture) +
                           " -m " + model + " -chunk " + chunk + " -overlap 8 -lowvram " + (s.KdLowVram ? "1" : "0") + " -cache " + Q(Cache);
            // the helper returns exactly round(source × scale): an odd size is cropped to an even one for the intermediate
            int rw = (int)Math.Round(w * sc), rh = (int)Math.Round(h * sc);
            p.EncArgs = "-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats " +
                        "-f rawvideo -pix_fmt rgb24 -s " + rw + "x" + rh + " -framerate " + rate + " -i - " + trim + "-i " + Q(job.Path) +
                        " -map 0:v:0 -map 1:a? -vf " + Q((rw != ow || rh != oh ? "crop=" + ow + ":" + oh + ":0:0," : "") + "scale=out_color_matrix=" + m709 + ":out_range=tv,format=yuv444p") +
                        " -c:v utvideo -pred median -color_primaries " + m709 + " -color_trc " + m709 + " -colorspace " + m709 +
                        (job.IsDsdAudio ? " -af " + Q("aresample=176400,lowpass=f=40000,volume=2.0") + " -c:a flac" : " -c:a copy") + " -shortest " + Q(st.Intermediate);
            p.OW = rw; p.OH = rh;
            st.Plan = p;
            return st;
        }
    }
}
