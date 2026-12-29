using System;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    /// 4.3 — one-step diffusion video super-resolution ×4 in the Explorer menu (right-click a video or a picture >
    /// FFmpeg Forge > format > size > model), in its own Python environment (DiffusionVSR folder):
    ///   FlashVSR v1.1 (OpenImagingLab, Apache-2.0) — streaming Wan 2.1 1.3B, restores compressed video;
    ///                 Block-Sparse Attention replaced by forge_bsa_shim (same maths, PyTorch)
    /// installers\install_diffusion_vsr.bat <model> installs uv, Python 3.12, PyTorch CUDA (once), downloads the official
    /// code (pinned commits) and weights (forge_dvsr_fetch.py), then runs a small picture through the model (ok-<model>.txt).
    /// Frames are streamed through forge_<model>.py like the other AI upscalers (AiUpscale, Engine "dvsr").
    public static class DiffusionVsr
    {
        public class Info
        {
            public string Key, Name, License, Size, Purpose;
            public string Script { get { return "forge_" + Key + ".py"; } }
        }

        public static readonly Info[] Models =
        {
            new Info { Key = "flashvsr", Name = "FlashVSR v1.1", License = "Apache-2.0 (OpenImagingLab)", Size = "about 6 GB",
                       Purpose = "streaming one-step diffusion video super-resolution ×4 (Wan 2.1 1.3B) — restores compressed video, fast" },
        };

        public const string Installer = "install_diffusion_vsr.bat";
        public const string Fetch = "forge_dvsr_fetch.py";
        public const string BsaShim = "forge_bsa_shim.py";
        public static string Dir = "";

        public static Info Find(string key) { return Models.FirstOrDefault(m => m.Key == key); }

        public static string DefaultInstallDir
        {
            get
            {
                string app = Path.Combine(AppPaths.AppDir, "DiffusionVSR");
                try
                {
                    string probeDir = Directory.Exists(app) ? app : AppPaths.AppDir;
                    string t = Path.Combine(probeDir, ".ffmpegforge-write-test"); File.WriteAllText(t, "x"); File.Delete(t);
                    return app;
                }
                catch { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FFmpegForge", "DiffusionVSR"); }
            }
        }

        public static string Root { get { return string.IsNullOrEmpty(Dir) ? DefaultInstallDir : Dir; } }

        public static string Python
        {
            get
            {
                foreach (var p in new[] { Path.Combine(Root, "venv", "Scripts", "python.exe"), Path.Combine(Root, "venv", "bin", "python") })
                    try { if (File.Exists(p)) return p; } catch { }
                return null;
            }
        }

        /// ok-<key>.txt is written by the installer once a picture went through the model.
        public static bool Ready(string key)
        {
            try { return Python != null && File.Exists(Path.Combine(Root, "ok-" + key + ".txt")); } catch { return false; }
        }

        /// null when the model can run, else what to do.
        public static string Missing(string key)
        {
            var m = Find(key);
            if (m == null) return "Unknown model " + key;
            if (Ready(key)) return null;
            if (!AppPaths.IsWindows) return m.Name + " is installed from FFmpeg Forge on Windows (AI Models > " + m.Name + " > Install).";
            return m.Name + " is not installed: open FFmpeg Forge > AI Models (AI Model Manager) > " + m.Name + " > Install (" + m.Size + ", NVIDIA GPU).";
        }

        static string Resource(string name)
        {
            using (var st = typeof(DiffusionVsr).Assembly.GetManifestResourceStream(name))
            using (var r = new StreamReader(st, Encoding.UTF8)) return r.ReadToEnd().Replace("\r\n", "\n");
        }

        static void WriteIfChanged(string path, string text)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (!File.Exists(path) || File.ReadAllText(path) != text) File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            catch { }
        }

        /// The helpers (embedded in FFmpegForge.exe) written into the install folder; the Block-Sparse Attention stand-in as
        /// the module "block_sparse_attn" in shim\ (FlashVSR imports it by that name).
        public static void SyncHelpers()
        {
            try
            {
                foreach (var m in Models) WriteIfChanged(Path.Combine(Root, m.Script), Resource(m.Script));
                WriteIfChanged(Path.Combine(Root, Fetch), Resource(Fetch));
                WriteIfChanged(Path.Combine(Root, "shim", "block_sparse_attn", "__init__.py"), Resource(BsaShim));
            }
            catch { }
        }

        public static string WriteInstaller()
        {
            Directory.CreateDirectory(Root);
            SyncHelpers();
            return Installers.Prepare(Installer, Root);
        }

        /// Removes one model (its code, weights and check file); the shared environment is removed with the last model.
        public static string Uninstall(string key)
        {
            try
            {
                var m = Find(key);
                if (m == null) return "Unknown model " + key;
                string code = "FlashVSR", weights = "FlashVSR-v1.1";
                foreach (var d in new[] { Path.Combine(Root, code), Path.Combine(Root, "models", weights) })
                    if (Directory.Exists(d)) Directory.Delete(d, true);
                string ok = Path.Combine(Root, "ok-" + key + ".txt");
                if (File.Exists(ok)) File.Delete(ok);
                if (!Models.Any(x => Ready(x.Key)) && Directory.Exists(Root)) Directory.Delete(Root, true);
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        static string Q(string x) { return "\"" + x.Replace("\"", "\\\"") + "\""; }

        /// Arguments of forge_<key>.py for one decoder -> model -> encoder pass (input iw x ih, output 4iw x 4ih).
        public static string HelperArgs(string key, int iw, int ih)
        {
            return "-u " + Q(Path.Combine(Root, Find(key).Script)) + " -w " + iw + " -h " + ih + " -root " + Q(Root);
        }
    }
}
