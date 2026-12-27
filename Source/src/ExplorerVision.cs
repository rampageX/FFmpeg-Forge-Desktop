using System;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    /// 4.3 — AI models of the Explorer menu that run in the AI runtime (AI-Denoiser) through forge_custom_ai.py:
    ///   heart      HEART ×4 (Philip Hofmann, Apache-2.0) — the ONNX export of the 4x OTF v2 model, run by ONNX Runtime
    ///   unideblur  UniMotionDeblur (DeepRFTv3 / UniDeblur, DeepMed Lab ECNU) — model script forge_xm_unideblur.py
    ///   moge       MoGe-2 ViT-B normal map (Microsoft) — model script forge_xm_moge.py (weights CC BY-NC-SA 4.0)
    /// Installed by installers\install_explorer_vision.bat into AI-Denoiser\explorer-models\<pack> (each with ok.txt
    /// once its check passed). VOSR 2.0 of the Explorer menu is the VisionNext engine (VisionBuiltin), not installed here.
    public static class ExplorerVision
    {
        public static readonly string[] Scripts = { "forge_xm_fetch.py", "forge_xm_unideblur.py", "forge_xm_moge.py" };
        public const string Installer = "install_explorer_vision.bat";

        public static string Root { get { return Path.Combine(AiDenoise.Root, "explorer-models"); } }
        public static string Dir(string pack) { return Path.Combine(Root, pack); }

        /// The file forge_custom_ai.py is given with -model: the ONNX file (HEART) or the model script (others).
        public static string ModelFile(string pack)
        {
            try
            {
                string d = Dir(pack);
                if (!Directory.Exists(d)) return null;
                if (pack == "heart")
                {
                    var onnx = Directory.GetFiles(d, "*.onnx", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                    return onnx.FirstOrDefault(f => Path.GetFileName(f).ToLowerInvariant().Contains("otf_v2")) ?? onnx.FirstOrDefault();
                }
                if (pack == "unideblur")
                {
                    bool code = File.Exists(Path.Combine(d, "DeepRFTv3", "basicsr", "archs", "uniDeblur_arch.py"));
                    bool weights = Directory.GetFiles(d, "*.pth", SearchOption.AllDirectories).Any(f => f.IndexOf(Path.DirectorySeparatorChar + "DeepRFTv3" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) < 0);
                    return code && weights ? Path.Combine(AiDenoise.Root, "forge_xm_unideblur.py") : null;
                }
                if (pack == "moge")
                    return Directory.GetFiles(d, "model.pt", SearchOption.AllDirectories).Any() ? Path.Combine(AiDenoise.Root, "forge_xm_moge.py") : null;
            }
            catch { }
            return null;
        }

        public static bool Ready(string pack)
        {
            try { return AiDenoise.Ready && File.Exists(Path.Combine(Dir(pack), "ok.txt")) && ModelFile(pack) != null; }
            catch { return false; }
        }

        /// null when the model can run, else what to do.
        public static string Missing(string pack, string name)
        {
            if (!AiDenoise.Ready) return "the AI runtime (Python + PyTorch) is not installed: open FFmpeg Forge > AI Models > \"AI runtime + AI Denoiser (SCUNet)\" > Install, then " + name + ".";
            if (Ready(pack)) return null;
            return name + " is not installed: open FFmpeg Forge > AI Models (AI Model Manager) > " + name + " > Install.";
        }

        /// The helper scripts (embedded in FFmpegForge.exe) written into the AI runtime folder, with forge_custom_ai.py.
        public static void SyncScripts()
        {
            AiDenoise.SyncScripts();
            foreach (var f in Scripts)
            {
                try
                {
                    string want;
                    using (var s = typeof(ExplorerVision).Assembly.GetManifestResourceStream(f))
                    using (var r = new StreamReader(s, Encoding.UTF8)) want = r.ReadToEnd().Replace("\r\n", "\n");
                    string path = Path.Combine(AiDenoise.Root, f);
                    if (!File.Exists(path) || File.ReadAllText(path) != want) File.WriteAllText(path, want, new UTF8Encoding(false));
                }
                catch { }
            }
        }

        /// 4.3: the Explorer menu runs without the main window: VisionNext's folder (vn_builtin_dir) is read from
        /// the settings, as the main window does; empty = the default folder (VisionNext next to FFmpegForge.exe).
        public static void LoadVisionDir()
        {
            try
            {
                if (!string.IsNullOrEmpty(VisionBuiltin.Dir)) return;
                string v;
                if (QuickConvert.Settings.TryGetValue("vn_builtin_dir", out v) && !string.IsNullOrWhiteSpace(v) && Directory.Exists(v.Trim()))
                    VisionBuiltin.Dir = v.Trim();
            }
            catch { }
        }

        public static string WriteInstaller()
        {
            SyncScripts();
            return Installers.Prepare(Installer, AiDenoise.Root);
        }

        /// Deletes one model's files (the AI runtime itself and its Python packages are kept).
        public static string Uninstall(string pack)
        {
            try { string d = Dir(pack); if (Directory.Exists(d)) Directory.Delete(d, true); return null; }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
