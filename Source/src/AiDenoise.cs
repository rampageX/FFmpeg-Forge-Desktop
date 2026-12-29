using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace FFmpegForge
{
    /// AI Denoiser (one checkbox): SCUNet "real" blind denoising network (Kai Zhang et al., Apache-2.0) run by
    /// a small Python / PyTorch helper, plus Neat Video-style temporal stabilisation.
    ///   ffmpeg (trim, decode → RGB) → forge_ai_denoise.py (GPU) → ffmpeg (lossless UT Video / PNG intermediate, ~10× faster than FFV1)
    /// The intermediate then goes through the normal export (Scale, RTX, SeedVR2, VisionNext, codecs, audio…).
    /// When the AI engine is not installed, FFmpeg Forge's FFmpeg denoiser (auto noise profile) is used instead.
    public static class AiDenoise
    {
        public static string Dir = "";
        public const string ModelFile = "scunet_color_real_psnr.pth";
        public const string ModelUrl = "https://github.com/cszn/KAIR/releases/download/v1.0/scunet_color_real_psnr.pth";
        public const string UvZip = "https://github.com/astral-sh/uv/releases/latest/download/uv-x86_64-pc-windows-msvc.zip";
        public const string TorchIndex = "https://download.pytorch.org/whl/cu128";

        public static string DefaultInstallDir
        {
            get
            {
                if (AppPaths.Portable) return Path.Combine(AppPaths.AppDir, "AI-Denoiser");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FFmpegForge", "AI-Denoiser");
            }
        }

        public static string Root { get { return string.IsNullOrEmpty(Dir) ? DefaultInstallDir : Dir; } }

        public class ModelInfo
        {
            public string Key, Label, Arch, Note;
            public ModelInfo(string k, string l, string a, string n) { Key = k; Label = l; Arch = a; Note = n; }
        }

        /// AI Denoiser models. "scunet" is built in; the others are .pth files (models\ folder) run through spandrel.
        public static readonly ModelInfo[] Models =
        {
            new ModelInfo("scunet", "SCUNet (built-in)", "SCUNet", "real camera noise and film grain, with temporal stabilisation"),
            new ModelInfo("4xNomos8kHAT-L_otf.pth", "Nomos8k HAT-L (best, slowest)", "HAT-L", "strong restoration with the finest detail (noise, blur, JPEG) — very heavy"),
            new ModelInfo("4xNomosUniDAT_otf.pth", "NomosUni DAT (strong denoise)", "DAT", "strong denoising and compression clean-up, natural look — heavy"),
            new ModelInfo("4xPurePhoto-Span.pth", "PurePhoto SPAN (fast)", "SPAN", "light clean-up for good-quality sources — very fast"),
        };

        public static ModelInfo FindModel(string key)
        {
            foreach (var m in Models) if (m.Key == key) return m;
            return Models[0];
        }

        /// Folders searched for the model files: AI-Denoiser\models, then models\ next to FFmpegForge.exe.
        public static string[] ModelDirs { get { return new[] { Path.Combine(Root, "models"), Path.Combine(AppPaths.AppDir, "models") }; } }

        public static string ModelPath(string key)
        {
            if (key == null || key == "scunet") return Path.Combine(Root, ModelFile);
            foreach (var d in ModelDirs)
                try { string p = Path.Combine(d, key); if (File.Exists(p)) return p; } catch { }
            return null;
        }

        /// spandrel (+ torchvision) in the AI Denoiser's Python environment.
        public static bool HasSpandrel
        {
            get
            {
                try
                {
                    if (Directory.Exists(Path.Combine(Root, "venv", "Lib", "site-packages", "spandrel"))) return true;
                    string lib = Path.Combine(Root, "venv", "lib");
                    if (Directory.Exists(lib))
                        foreach (var py in Directory.GetDirectories(lib))
                            if (Directory.Exists(Path.Combine(py, "site-packages", "spandrel"))) return true;
                }
                catch { }
                return false;
            }
        }

        public static bool ReadyFor(ConvSettings s)
        {
            if (!Ready) return false;
            if (s == null || s.DnModel == null || s.DnModel == "scunet") return true;
            return HasSpandrel && ModelPath(s.DnModel) != null;
        }

        public static string StatusFor(string key)
        {
            var m = FindModel(key);
            if (!Ready) return "AI Denoiser not installed: FFmpeg Forge's classic denoiser is used until you install it (tick again to install).";
            if (m.Key == "scunet") return "AI model ready (SCUNet) · runs on your GPU before the other effects.";
            if (ModelPath(m.Key) == null) return "Model file missing: put " + m.Key + " in " + ModelDirs[1] + " (or " + ModelDirs[0] + ").";
            if (!HasSpandrel) return "This model needs the spandrel loader: click \"Install model support\" (one time).";
            return "Ready: " + m.Label + " · " + m.Note + ".";
        }
        public static string Script { get { return Path.Combine(Root, "forge_ai_denoise.py"); } }

        public static string Python
        {
            get
            {
                foreach (var p in new[] { Path.Combine(Root, "venv", "Scripts", "python.exe"), Path.Combine(Root, "venv", "bin", "python") })
                    try { if (File.Exists(p)) return p; } catch { }
                return null;
            }
        }

        public static bool Ready
        {
            get
            {
                try
                {
                    var m = new FileInfo(Path.Combine(Root, ModelFile));
                    if (Python == null || !m.Exists || m.Length <= 60000000) return false;
                    // 4.3: the helper scripts are embedded in FFmpegForge.exe: rewritten when they are missing
                    if (!File.Exists(Script) || !File.Exists(Path.Combine(Root, "network_scunet.py"))) SyncScripts();
                    return File.Exists(Script) && File.Exists(Path.Combine(Root, "network_scunet.py"));
                }
                catch { return false; }
            }
        }

        static string Res(string name)
        {
            using (var s = typeof(AiDenoise).Assembly.GetManifestResourceStream(name))
            using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
        }

        /// Writes the helper scripts (embedded in FFmpegForge.exe) and the installation script.
        public static string WriteInstaller(string root)
        {
            return Installers.Prepare("install_ai_denoiser.bat", root);     // plain-text script from the installers folder
        }

        /// One-time installation of spandrel (+ torchvision) into an existing AI Denoiser environment.
        public static string WriteModelSupportInstaller(string root)
        {
            return Installers.Prepare("install_model_support.bat", root);     // plain-text script from the installers folder
        }

        /// Keeps the helper scripts of an existing installation up to date with this FFmpeg Forge version.
        public static void SyncScripts()
        {
            foreach (var f in new[] { "forge_ai_denoise.py", "network_scunet.py", "forge_custom_ai.py", "forge_omdb_arch.py", "forge_vsr_arch.py", "forge_interp.py", "forge_gpu_engine.py" })
            {
                try
                {
                    string want = Res(f).Replace("\r\n", "\n"), path = Path.Combine(Root, f);
                    if (!File.Exists(path) || File.ReadAllText(path) != want) File.WriteAllText(path, want, new UTF8Encoding(false));
                }
                catch { }
            }
            AiExtras.SyncLibraryScripts();
        }

        static string Q(string x) { return "\"" + x.Replace("\"", "\\\"") + "\""; }

        public class Stage
        {
            public Rtx.DriverPlan Plan;
            public string Intermediate, TempDir;
            public bool Picture;
            public double Seconds;
        }

        /// Stage 1: source → AI denoiser → lossless intermediate (trim applied, audio copied for videos).
        public static Stage Build(Job job, ConvSettings s, bool pictureOutput, out string error)
        {
            error = null;
            if (!ReadyFor(s)) { error = StatusFor(s.DnModel); return null; }
            SyncScripts();
            int w = job.Width, h = job.Height;
            if (w < 16 || h < 16) { error = "Could not read the picture size (ffprobe)."; return null; }
            bool srcVideo = job.Kind == MediaKind.Video || CommandBuilder.IsAnimatedImageSource(job);
            bool picture = pictureOutput || !srcVideo;
            var st = new Stage { Picture = picture };
            st.TempDir = Path.Combine(Path.GetTempPath(), "FFmpegForge-AIDenoise-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            st.Intermediate = Path.Combine(st.TempDir, picture ? "denoised.png" : "denoised.mkv");

            int fn = job.FpsNum > 0 ? job.FpsNum : 30, fd = job.FpsDen > 0 ? job.FpsDen : 1;
            if (s.Fps > 0 && !picture) { fn = (int)Math.Round(s.Fps * 1000); fd = 1000; }
            string rate = fn + "/" + fd;
            double ss = s.TrimStart > 0 ? s.TrimStart : 0, to = s.TrimEnd > 0 ? s.TrimEnd : -1;
            string trim = picture ? "" : (ss > 0 ? "-ss " + Formats.Inv(ss) + " " : "") + (to > ss && to > 0 ? "-to " + Formats.Inv(to) + " " : "");
            double dur = job.Duration;
            if (to > 0 && (dur <= 0 || to < dur)) dur = to;
            dur = Math.Max(0, dur - ss);
            st.Seconds = picture ? 0 : dur;
            string m709 = h >= 720 ? "bt709" : "smpte170m";

            var p = new Rtx.DriverPlan { W = w, H = h, OW = w, OH = h, Expected = st.Seconds, Helper = Python, HelperName = "ForgeAI" };
            p.DecArgs = "-hide_banner -nostdin -loglevel error " + trim + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -dn" +
                        (picture ? " -frames:v 1" : " -r " + rate) + " -vf " + Q("scale=" + w + ":" + h + ",format=rgb24") + " -f rawvideo -";
            p.HelperArgs = "-u " + Q(Script) + " -w " + w + " -h " + h + " -tile 0 -temporal " + (picture ? 0 : 1) + " -model " + Q(ModelPath(s.DnModel));
            if (picture)
                p.EncArgs = "-hide_banner -nostdin -y -loglevel warning -f rawvideo -pix_fmt rgb24 -s " + w + "x" + h + " -i - -frames:v 1 -update 1 " + Q(st.Intermediate);
            else
                p.EncArgs = "-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats " +
                            "-f rawvideo -pix_fmt rgb24 -s " + w + "x" + h + " -framerate " + rate + " -i - " + trim + "-i " + Q(job.Path) +
                            " -map 0:v:0 -map 1:a? -vf " + Q("scale=out_color_matrix=" + m709 + ":out_range=tv,format=yuv444p") +
                            " -c:v utvideo -pred median -color_primaries " + (h >= 720 ? "bt709" : "smpte170m") + " -color_trc " + (h >= 720 ? "bt709" : "smpte170m") +
                            " -colorspace " + m709 + (job.IsDsdAudio
                                ? " -af " + Q("aresample=176400,lowpass=f=40000,lowpass=f=40000,volume=2.0,alimiter=limit=0.98:attack=1:release=50:level=disabled") + " -c:a flac"
                                : " -c:a copy") + " -shortest " + Q(st.Intermediate);
            st.Plan = p;
            return st;
        }

        public static void Cleanup(Stage st)
        {
            try { if (st != null && st.TempDir != null && Directory.Exists(st.TempDir)) Directory.Delete(st.TempDir, true); } catch { }
        }
    }
}
