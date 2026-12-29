using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace FFmpegForge
{
    /// 4.3 — ReCaVSR video super-resolution (USTC; one-step streaming diffusion VSR on Wan2.2 TI2V-5B), run by the
    /// ComfyUI-ReCaVSR nodes (PedroMarinhoDev, GPL-3.0) on a minimal ComfyUI in its own folder, without the ComfyUI server:
    /// forge_recavsr.py loads the two nodes in-process and writes the upscaled video (with the source's sound).
    /// Installed by installers\install_recavsr.bat (Python 3.12, PyTorch CUDA, ComfyUI pinned to a commit, the int8
    /// transformer, FlashDecoder and prompt from Hugging Face). The weights state no licence (personal use).
    public static class RecaVsr
    {
        public const string Key = "recavsr";
        public const string Label = "ReCaVSR — diffusion video super-resolution (Wan2.2, NVIDIA GPU 8 GB+, slow)";
        public const string Short = "ReCaVSR";
        public const string Marker = "recavsr_ok.txt";

        public static string Root
        {
            get
            {
                if (AppPaths.Portable) return Path.Combine(AppPaths.AppDir, "ReCaVSR");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FFmpegForge", "ReCaVSR");
            }
        }
        public static string Comfy { get { return Path.Combine(Root, "ComfyUI"); } }
        public static string ModelDir { get { return Path.Combine(Comfy, "models", "recavsr"); } }
        public static string Script { get { return Path.Combine(Root, "forge_recavsr.py"); } }

        public static string Python
        {
            get
            {
                foreach (var p in new[] { Path.Combine(Root, "venv", "Scripts", "python.exe"), Path.Combine(Root, "venv", "bin", "python") })
                    try { if (File.Exists(p)) return p; } catch { }
                return null;
            }
        }

        static bool HasTransformer()
        {
            try
            {
                if (!Directory.Exists(ModelDir)) return false;
                foreach (var f in Directory.GetFiles(ModelDir, "*.safetensors"))
                {
                    string n = Path.GetFileName(f).ToLowerInvariant();
                    if (n != "prompt.safetensors" && n != "flashdecoder.safetensors" && new FileInfo(f).Length > 10000000L) return true;     // downloads are written as .part first
                }
            }
            catch { }
            return false;
        }

        public static bool Ready
        {
            get
            {
                try
                {
                    return Python != null && File.Exists(Path.Combine(Root, Marker)) &&
                           File.Exists(Path.Combine(Comfy, "comfy", "model_management.py")) &&
                           File.Exists(Path.Combine(Comfy, "custom_nodes", "ComfyUI-ReCaVSR", "nodes.py")) &&
                           File.Exists(Path.Combine(ModelDir, "prompt.safetensors")) && File.Exists(Path.Combine(ModelDir, "flashdecoder.safetensors")) &&
                           HasTransformer();
                }
                catch { return false; }
            }
        }

        public static string Missing()
        {
            if (Ready) return null;
            return "ReCaVSR is not installed: open FFmpeg Forge > Tools > AI Model Manager > ReCaVSR > Install (about 10 GB, NVIDIA GPU).";
        }

        /// The driver script, embedded in FFmpegForge.exe, written next to the installation.
        public static void SyncScript()
        {
            try
            {
                Directory.CreateDirectory(Root);
                string want;
                using (var s = typeof(RecaVsr).Assembly.GetManifestResourceStream("forge_recavsr.py"))
                using (var r = new StreamReader(s, Encoding.UTF8)) want = r.ReadToEnd().Replace("\r\n", "\n");
                if (!File.Exists(Script) || File.ReadAllText(Script) != want) File.WriteAllText(Script, want, new UTF8Encoding(false));
            }
            catch { }
        }

        public static string WriteInstaller()
        {
            SyncScript();
            return Installers.Prepare("install_recavsr.bat", Root);
        }

        /// Scale ReCaVSR runs at for a source fitted into a frame: the fit, between 1.5 and 4 (4 is what the model was trained for).
        public static double ScaleFor(int w, int h, int boxW, int boxH)
        {
            if (w <= 0 || h <= 0 || boxW <= 0 || boxH <= 0) return 4;
            double fit = Math.Min((double)boxW / w, (double)boxH / h);
            double s = Math.Max(1.5, Math.Min(4.0, fit));
            return Math.Round(s * 4) / 4;      // steps of 0.25, as the node's own control
        }

        /// Runs ReCaVSR on a video: returns 0 and writes outPath (mp4, with the sound), or an error code with error set.
        public static int Run(string src, string outPath, double scale, Action<double> progress, Action<string> log, Func<bool> cancel, out string error)
        {
            error = null;
            SyncScript();
            var psi = new ProcessStartInfo(Python, "-u " + Q(Script) + " -comfy " + Q(Comfy) + " -in " + Q(src) + " -out " + Q(outPath) +
                                                   " -scale " + scale.ToString("0.##", CultureInfo.InvariantCulture))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Root
            };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            var tail = new StringBuilder();
            string err = null;
            try
            {
                using (var p = Process.Start(psi))
                {
                    p.ErrorDataReceived += (o, e) =>
                    {
                        if (e.Data == null || RunStatus.Feed(e.Data)) return;
                        lock (tail) { tail.AppendLine(e.Data); if (tail.Length > 8000) tail.Remove(0, tail.Length - 6000); }
                        if (log != null && e.Data.StartsWith("ReCaVSR")) log(e.Data);
                    };
                    p.OutputDataReceived += (o, e) =>
                    {
                        string l = e.Data;
                        if (l == null || !l.StartsWith("ForgeReCaVSR ")) return;
                        l = l.Substring(13);
                        if (l.StartsWith("frame "))
                        {
                            var nm = l.Substring(6).Split('/');
                            double a, b;
                            if (nm.Length == 2 && double.TryParse(nm[0], NumberStyles.Float, CultureInfo.InvariantCulture, out a) &&
                                double.TryParse(nm[1], NumberStyles.Float, CultureInfo.InvariantCulture, out b) && b > 0) progress(Math.Min(1, a / b));
                        }
                        else if (l.StartsWith("ERROR ")) err = l.Substring(6);
                        else if (log != null) log(l);
                    };
                    p.BeginErrorReadLine(); p.BeginOutputReadLine();
                    while (!p.WaitForExit(300))
                        if (cancel()) { try { p.Kill(); } catch { } error = "Cancelled."; return -1; }
                    p.WaitForExit();
                    if (p.ExitCode == 0 && File.Exists(outPath) && new FileInfo(outPath).Length > 0) return 0;
                    lock (tail) error = (err ?? "ReCaVSR stopped with code " + p.ExitCode) + Environment.NewLine + tail.ToString().Trim();
                    return p.ExitCode == 0 ? 3 : p.ExitCode;
                }
            }
            catch (Exception ex) { error = ex.Message; return -2; }
        }

        static string Q(string p) { return "\"" + p + "\""; }
    }
}
