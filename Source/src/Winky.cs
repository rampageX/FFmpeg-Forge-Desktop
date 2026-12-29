using System;
using System.Globalization;
using System.IO;

namespace FFmpegForge
{
    /// 5.1: WinkyUpscaler 2 ×4 (Luca Castelli, getwinky.me, Apache-2.0), two models: Detailed and Fast. Included in the program (folder winky\):
    /// the author's ONNX files, run by ForgeWinky (winkyhelper/ForgeWinky.cpp) with ONNX Runtime. No Python, no PyTorch, no installation.
    /// Windows: any DirectX 12 graphics card (DirectML), else the processor. Linux and macOS: the processor.
    public static class WinkyEngine
    {
        public const string Url = "https://github.com/zyromay/WinkyUpscaler-2";
        public const string License = "Apache-2.0 (Luca Castelli / Winky)";
        public static string Dir { get { return Path.Combine(AppPaths.AppDir, "winky"); } }
        public static string Exe { get { return Path.Combine(Dir, AppPaths.ExeName("ForgeWinky")); } }
        public static bool Is(string key) { return key == "winky" || key == "winkyfast"; }
        public static string Name(string key) { return key == "winkyfast" ? "WinkyUpscaler 2 Fast" : "WinkyUpscaler 2 Detailed"; }
        public static string ModelFile(string key) { return Path.Combine(Dir, "WinkyUpscaler2-" + (key == "winkyfast" ? "Fast" : "Detailed") + "_x4_dynamic.onnx"); }

        /// null when the model can run, else what is missing.
        public static string Missing(string key)
        {
            string r = MissingRuntime(Name(key)); if (r != null) return r;
            return File.Exists(ModelFile(key)) ? null : "the file " + ModelFile(key) + " is missing. WinkyUpscaler 2 is part of FFmpeg Forge: extract the archive again, with its winky folder.";
        }
        /// The helper and ONNX Runtime (also used by MIRNet-v2).
        public static string MissingRuntime(string name)
        {
            if (AppPaths.IsWindows && !Environment.Is64BitOperatingSystem) return name + " needs a 64-bit Windows.";
            foreach (var f in new[] { Exe, Path.Combine(Dir, AppPaths.IsWindows ? "onnxruntime.dll" : AppPaths.IsMac ? "libonnxruntime.dylib" : "libonnxruntime.so.1") })
                if (!File.Exists(f)) return "the file " + f + " is missing. " + name + " is part of FFmpeg Forge: extract the archive again, with its winky folder.";
            return null;
        }
        public static bool Ready { get { return Missing("winky") == null && Missing("winkyfast") == null; } }

        /// Raw RGB24 frames w x h in, w*scale x h*scale out. The network is ×4; ×1, ×2 and ×3 are the exact average of its result.
        public static string Args(string key, int w, int h, int scale, bool gpu) { return ArgsFor(ModelFile(key), w, h, scale, gpu); }
        public static string ArgsFor(string model, int w, int h, int scale, bool gpu)
        {
            // the graphics cards that passed the check against the processor are remembered here
            string state = null; try { Directory.CreateDirectory(AppPaths.DataDir); state = Path.Combine(AppPaths.DataDir, "winky-gpu.txt"); } catch { }
            return string.Format(CultureInfo.InvariantCulture, "-w {0} -h {1} -s {2} -device {3} -model \"{4}\"", w, h, scale, gpu ? "auto" : "cpu", model) + (state == null ? "" : " -state \"" + state + "\"");
        }

        public static string Status(string key) { string m = Missing(key); return m == null ? "Ready: included in FFmpeg Forge, nothing to install." : m; }
    }
}
