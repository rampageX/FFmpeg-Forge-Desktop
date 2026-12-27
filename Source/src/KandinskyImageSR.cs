using System;
using System.IO;
using System.Text;

namespace FFmpegForge
{
    /// 4.3 — Kandinsky ImageSR 2.0 in the Explorer menu (right-click a picture or a video > FFmpeg Forge > format > size >
    /// model). Kandinsky ImageSR 2.0 by Kandinsky Lab (github.com/kandinskylab/kandinsky-image-sr, MIT; its VAE is the
    /// FLUX.1-schnell VAE, Apache-2.0): a one-step diffusion transformer of about 4B parameters, no text prompt, ×1
    /// enhancement and ×2 / ×4 super-resolution that rebuilds hair, skin, fabric and small text.
    /// It needs diffusers 0.41+ and transformers 5.x, so it has its own Python environment (not the AI runtime's):
    /// installers\install_kandinsky_imagesr.bat installs uv, Python 3.12, PyTorch CUDA, the official package (pinned
    /// commit) and the official Hugging Face bundle (pinned revision) into the KandinskyImageSR folder, then runs one small
    /// picture through the model (ok.txt). The frames are streamed through forge_kandinsky_imagesr.py like the other AI
    /// upscalers of the Explorer menu (AiUpscale, Engine "kdsr").
    public static class KandinskyImageSR
    {
        public const string Installer = "install_kandinsky_imagesr.bat";
        public const string Script = "forge_kandinsky_imagesr.py";
        public const string Repo = "kandinskylab/Kandinsky-ImageSR-2.0";
        public const int DefaultCreativity = 4;           // 0..8, 4 = the model's calibrated default
        public static string Dir = "";

        public static string DefaultInstallDir
        {
            get
            {
                string app = Path.Combine(AppPaths.AppDir, "KandinskyImageSR");
                try
                {
                    string probeDir = Directory.Exists(app) ? app : AppPaths.AppDir;
                    string t = Path.Combine(probeDir, ".ffmpegforge-write-test"); File.WriteAllText(t, "x"); File.Delete(t);
                    return app;
                }
                catch { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FFmpegForge", "KandinskyImageSR"); }
            }
        }

        public static string Root { get { return string.IsNullOrEmpty(Dir) ? DefaultInstallDir : Dir; } }
        public static string Helper { get { return Path.Combine(Root, Script); } }

        public static string Python
        {
            get
            {
                foreach (var p in new[] { Path.Combine(Root, "venv", "Scripts", "python.exe"), Path.Combine(Root, "venv", "bin", "python") })
                    try { if (File.Exists(p)) return p; } catch { }
                return null;
            }
        }

        /// The Hugging Face bundle is downloaded (hf\hub\models--kandinskylab--Kandinsky-ImageSR-2.0\snapshots\<rev>\transformer).
        public static bool ModelDownloaded
        {
            get
            {
                try
                {
                    string d = Path.Combine(Root, "hf", "hub", "models--" + Repo.Replace("/", "--"), "snapshots");
                    if (!Directory.Exists(d)) return false;
                    foreach (var snap in Directory.GetDirectories(d))
                        if (Directory.Exists(Path.Combine(snap, "transformer")) && Directory.Exists(Path.Combine(snap, "vae"))) return true;
                }
                catch { }
                return false;
            }
        }

        /// ok.txt is written by the installer once one picture went through the model.
        public static bool Ready
        {
            get { try { return Python != null && ModelDownloaded && File.Exists(Path.Combine(Root, "ok.txt")); } catch { return false; } }
        }

        /// null when it can run, else what to do.
        public static string Missing()
        {
            if (!AppPaths.IsWindows && Python == null) return "Kandinsky ImageSR 2.0 is installed from FFmpeg Forge on Windows (AI Models > Kandinsky ImageSR 2.0 > Install).";
            if (Ready) return null;
            if (Python != null) return "Kandinsky ImageSR 2.0 is only partly installed in " + Root + ": open FFmpeg Forge > AI Models (AI Model Manager) > Kandinsky ImageSR 2.0 > Install to finish.";
            return "Kandinsky ImageSR 2.0 is not installed: open FFmpeg Forge > AI Models (AI Model Manager) > Kandinsky ImageSR 2.0 > Install (about 12 GB, NVIDIA GPU).";
        }

        /// The helper (embedded in FFmpegForge.exe) written into the install folder.
        public static void SyncHelper()
        {
            try
            {
                Directory.CreateDirectory(Root);
                string want;
                using (var st = typeof(KandinskyImageSR).Assembly.GetManifestResourceStream(Script))
                using (var r = new StreamReader(st, Encoding.UTF8)) want = r.ReadToEnd().Replace("\r\n", "\n");
                if (!File.Exists(Helper) || File.ReadAllText(Helper) != want) File.WriteAllText(Helper, want, new UTF8Encoding(false));
            }
            catch { }
        }

        /// installers\install_kandinsky_imagesr.bat copied into the install folder (with the helper it checks the model with).
        public static string WriteInstaller()
        {
            SyncHelper();
            return Installers.Prepare(Installer, Root);
        }

        /// Deletes the whole installation (Python environment and model).
        public static string Uninstall()
        {
            try { if (Directory.Exists(Root)) Directory.Delete(Root, true); return null; }
            catch (Exception ex) { return ex.Message; }
        }

        static string Q(string x) { return "\"" + x.Replace("\"", "\\\"") + "\""; }

        /// Arguments of forge_kandinsky_imagesr.py for one decoder -> model -> encoder pass.
        public static string HelperArgs(int iw, int ih, int scale)
        {
            int cr = DefaultCreativity;
            try
            {
                string v;
                if (QuickConvert.Settings.TryGetValue("kdsr_creativity", out v)) { int c; if (int.TryParse(v.Trim(), out c) && c >= 0 && c <= 8) cr = c; }
            }
            catch { }
            return "-u " + Q(Helper) + " -w " + iw + " -h " + ih + " -s " + scale + " -creativity " + cr + " -root " + Q(Root) + " -device cuda -lowvram auto";
        }
    }
}
