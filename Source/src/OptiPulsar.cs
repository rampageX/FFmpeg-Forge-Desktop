using System;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    /// 3.0.1 — Built-in OptiPulsar engine. OptiPulsar is Visual Enhancer's name for NERVE (Philip Hofmann,
    /// huggingface.co/Phips/NERVE, Apache-2.0), a small norm-free convolutional super-resolution network (x2 / x4).
    /// FFmpeg Forge installs Python / PyTorch and the official NERVE weights in its own folder and runs its own
    /// implementation of the architecture (forge_optipulsar.py) — no Visual Enhancer needed. Videos and pictures.
    public static class OptiBuiltin
    {
        public static string Dir = "";
        public const string HfBase = "https://huggingface.co/Phips/NERVE/resolve/main/models/";
        public static readonly string[] HfFiles = { "2x_NERVE_release.safetensors", "4x_NERVE_release.safetensors" };

        public static string DefaultInstallDir
        {
            get
            {
                string app = Path.Combine(AppPaths.AppDir, "OptiPulsar");
                try
                {
                    string probeDir = Directory.Exists(app) ? app : AppPaths.AppDir;
                    string t = Path.Combine(probeDir, ".ffmpegforge-write-test"); File.WriteAllText(t, "x"); File.Delete(t);
                    return app;
                }
                catch { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FFmpegForge", "OptiPulsar"); }
            }
        }

        public static string Root { get { return string.IsNullOrEmpty(Dir) ? DefaultInstallDir : Dir; } }
        public static string Weights { get { return Path.Combine(Root, "models"); } }
        public static string Model2x { get { return Path.Combine(Weights, HfFiles[0]); } }
        public static string Model4x { get { return Path.Combine(Weights, HfFiles[1]); } }
        public static string Helper { get { return Path.Combine(Root, "forge_optipulsar.py"); } }

        public static string Python
        {
            get
            {
                foreach (var p in new[] { Path.Combine(Root, "venv", "Scripts", "python.exe"), Path.Combine(Root, "venv", "bin", "python") })
                    try { if (File.Exists(p)) return p; } catch { }
                return null;
            }
        }

        static bool Big(string f) { try { var i = new FileInfo(f); return i.Exists && i.Length > 1000000; } catch { return false; } }

        public static bool Ready { get { return Python != null && Big(Model2x) && Big(Model4x); } }

        public static string Status()
        {
            if (Ready) return "Ready: OptiPulsar model (NERVE) installed in " + Root;
            if (Python != null) return "OptiPulsar is partly installed in " + Root + ": click \"Install OptiPulsar model\" again to finish.";
            return "OptiPulsar model not installed yet: click \"Install OptiPulsar model\" (about 3 GB with PyTorch). No Visual Enhancer needed.";
        }

        /// Writes the streaming helper (embedded in FFmpegForge.exe) into the install folder.
        public static void SyncHelper()
        {
            try
            {
                Directory.CreateDirectory(Root);
                string want;
                using (var st = typeof(OptiBuiltin).Assembly.GetManifestResourceStream("forge_optipulsar.py"))
                using (var r = new StreamReader(st, Encoding.UTF8)) want = r.ReadToEnd().Replace("\r\n", "\n");
                if (!File.Exists(Helper) || File.ReadAllText(Helper) != want) File.WriteAllText(Helper, want, new UTF8Encoding(false));
            }
            catch { }
        }

        public static string WriteInstaller(string root)
        {
            return Installers.Prepare("install_optipulsar.bat", root);     // plain-text script from the installers folder
        }
    }
}
