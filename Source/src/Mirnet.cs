using System;
using System.Globalization;
using System.IO;

namespace FFmpegForge
{
    /// 5.1: MIRNet-v2 (Syed Waqas Zamir et al., TPAMI 2022, github.com/swz30/MIRNetv2, Academic Public License: NON-COMMERCIAL use only).
    /// Included in the program (folder mirnet\), run by the same helper as WinkyUpscaler 2 (winky\ForgeWinky), without Python.
    /// The network keeps the size: the picture is first enlarged (bicubic, like the pictures it was trained on), then restored. The authors
    /// trained one set of weights per factor (×2, ×3, ×4) and one for camera noise.
    public static class MirnetEngine
    {
        public const string Url = "https://github.com/swz30/MIRNetv2";
        public const string License = "Academic Public License: NON-COMMERCIAL use only (S. W. Zamir et al.)";
        public static string Dir { get { return Path.Combine(AppPaths.AppDir, "mirnet"); } }
        public static bool Is(string key) { return key == "mirnet" || key == "mirnetdn"; }
        public static string ModelFile(int factor) { return Path.Combine(Dir, factor <= 1 ? "MIRNetv2-Denoise.onnx" : "MIRNetv2-SR_x" + Math.Min(4, factor) + ".onnx"); }

        /// null when the model can run, else what is missing.
        public static string Missing()
        {
            string w = WinkyEngine.MissingRuntime("MIRNet-v2"); if (w != null) return w;
            for (int f = 1; f <= 4; f++) if (!File.Exists(ModelFile(f))) return "the file " + ModelFile(f) + " is missing. MIRNet-v2 is part of FFmpeg Forge: extract the archive again, with its mirnet folder.";
            return null;
        }

        /// Weights for a real enlargement (1.5 -> ×2, 2.4 -> ×2, 2.6 -> ×3...).
        public static int Factor(double enlargement) { return enlargement < 2.5 ? 2 : enlargement < 3.5 ? 3 : 4; }

        /// Raw RGB24 frames w x h in (already enlarged), the same size out. factor: 1 = denoise, 2, 3, 4.
        public static string Args(int factor, int w, int h, bool gpu) { return WinkyEngine.ArgsFor(ModelFile(factor), w, h, 1, gpu) + " -net 1"; }

        /// FFmpeg filter in front of the network.
        public static string Enlarge(int w, int h) { return "scale=" + w.ToString(CultureInfo.InvariantCulture) + ":" + h.ToString(CultureInfo.InvariantCulture) + ":flags=bicubic+accurate_rnd+full_chroma_int+full_chroma_inp"; }

        public static string Status() { return Missing() ?? "Ready: included in FFmpeg Forge, nothing to install. NON-COMMERCIAL use only."; }
    }
}
