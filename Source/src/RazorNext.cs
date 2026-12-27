using System;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    /// 2.2.0 — Built-in RazorNext engine. RazorNext is Visual Enhancer's name for RelayVSR
    /// (Xijun Wang, Xin Li, Zirui Lang, Suhang Yao, Haoran Li, Zhibo Chen — Apache-2.0): collaborative streaming 4×
    /// real-world video super-resolution (sparse Wan keyframes + a compact Flash decoder for the frames in between).
    /// FFmpeg Forge installs the official RelayVSR code (github.com/kopperx/RelayVSR) and its two checkpoints
    /// (huggingface.co/kopper/RelayVSR) in its own folder and runs them with Python / PyTorch — no Visual Enhancer needed.
    /// Videos AND pictures: a picture is a one-frame stream.
    public static class RazorBuiltin
    {
        public static string Dir = "";
        // pinned revisions = the ones Visual Enhancer's RazorNext is built from (THIRD-PARTY-NOTICES)
        public const string RepoRev = "e856773350f53036d825404c9ea9228e6dffadca";
        public const string RepoZip = "https://github.com/kopperx/RelayVSR/archive/" + RepoRev + ".zip";
        public const string HfRepo = "kopper/RelayVSR";
        public const string HfRev = "d43dc5545f9a3bd1c7730b68ebff4ab1f9199bd1";
        public static readonly string[] HfFiles = { "wan.safetensors", "flash.safetensors" };
        public static readonly int[] Scales = { 1, 2, 3, 4 };     // native ×4; ×1 / ×2 / ×3 = ×4 result resized down

        public static string DefaultInstallDir
        {
            get
            {
                string app = Path.Combine(AppPaths.AppDir, "RazorNext");
                try
                {
                    string probeDir = Directory.Exists(app) ? app : AppPaths.AppDir;
                    string t = Path.Combine(probeDir, ".ffmpegforge-write-test"); File.WriteAllText(t, "x"); File.Delete(t);
                    return app;
                }
                catch { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FFmpegForge", "RazorNext"); }
            }
        }

        public static string Root { get { return string.IsNullOrEmpty(Dir) ? DefaultInstallDir : Dir; } }
        public static string AppDir { get { return Path.Combine(Root, "app"); } }
        public static string Weights { get { return Path.Combine(AppDir, "weights"); } }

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
                    return Python != null && File.Exists(Path.Combine(AppDir, "inference.py")) &&
                           Directory.Exists(Path.Combine(AppDir, "refvsr_inference")) &&
                           HfFiles.All(f => File.Exists(Path.Combine(Weights, f)));
                }
                catch { return false; }
            }
        }

        public static string Status()
        {
            if (Ready) return "Ready: RazorNext model (RelayVSR) installed in " + Root;
            if (Python != null) return "RazorNext is partly installed in " + Root + ": click \"Install RazorNext model\" again to finish.";
            return "RazorNext model not installed yet: click \"Install RazorNext model\" (about 15 GB with PyTorch). No Visual Enhancer needed.";
        }

        /// Writes the streaming helper (embedded in FFmpegForge.exe) into the RelayVSR folder.
        public static void SyncHelper()
        {
            try
            {
                string want;
                using (var st = typeof(RazorBuiltin).Assembly.GetManifestResourceStream("forge_razornext.py"))
                using (var r = new StreamReader(st, Encoding.UTF8)) want = r.ReadToEnd().Replace("\r\n", "\n");
                string path = Path.Combine(AppDir, "forge_razornext.py");
                if (!File.Exists(path) || File.ReadAllText(path) != want) File.WriteAllText(path, want, new UTF8Encoding(false));
            }
            catch { }
        }

        public static string WriteInstaller(string root)
        {
            return Installers.Prepare("install_razornext.bat", root);     // plain-text script from the installers folder
        }
    }
}
