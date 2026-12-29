using System;
using System.Globalization;
using System.IO;

namespace FFmpegForge
{
    /// 5.1: Steppe 2.1 (TensorForger, MIT, github.com/TensorForger/ComfyUI-Steppe): AyVAE encoder, Steppe Recursive 100M (one step per doubling),
    /// AyVAE Medium decoder. Included in the program (folder steppe\), run by winky\ForgeWinky without Python. Generative: it draws the missing
    /// detail, without a prompt. An image model: videos are done frame by frame, with a noise that depends only on the place in the picture.
    public static class SteppeEngine
    {
        public const string Url = "https://github.com/TensorForger/ComfyUI-Steppe";
        public const string License = "MIT (TensorForger; AyVAE adapted from KVAE-2D-3.0, Kandinsky Lab, MIT)";
        public static string Dir { get { return Path.Combine(AppPaths.AppDir, "steppe"); } }
        public static string Graph(int up) { return Path.Combine(Dir, up == 2 ? "steppe_x2.onnx" : "steppe_x4.onnx"); }

        /// null when the model can run, else what is missing.
        public static string Missing()
        {
            string w = WinkyEngine.MissingRuntime("Steppe 2.1"); if (w != null) return w;
            foreach (var f in new[] { Graph(2), Graph(4), Path.Combine(Dir, "steppe.safetensors") })
                if (!File.Exists(f)) return "the file " + f + " is missing. Steppe 2.1 is part of FFmpeg Forge: extract the archive again, with its steppe folder.";
            return null;
        }

        /// Raw RGB24 frames w x h in, w*scale x h*scale out. ×1 and ×2: one pass of the model; ×3 and ×4: two passes. ×1 and ×3 are averaged.
        public static string Args(int w, int h, int scale, bool gpu)
        {
            int up = scale <= 2 ? 2 : 4;
            return WinkyEngine.ArgsFor(Graph(up), w, h, scale, gpu) + " -noise -up " + up + " -tile " + (up == 2 ? 384 : 256);
        }

        public static string Status() { return Missing() ?? "Ready: included in FFmpeg Forge, nothing to install."; }
    }
}
