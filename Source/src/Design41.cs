using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.1 design helpers: title-case section names, banner artwork, the aurora wave.
    public static class Design41
    {
        static readonly HashSet<string> Keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "AI", "RTX", "NVIDIA", "ONNX", "HDR", "SDR", "LTX", "DSD", "GPU", "RCAS", "FFMPEG", "PNG", "JPG", "MP4", "VMAF", "LUFS", "EBU", "R128",
          "SEEDVR2", "VISIONNEXT", "OPTISCALER", "AVISYNTH", "AVS", "3", "2", "1.4B", "DVD", "BD", "UI", "CPU", "FX", "3D", "XDCAM", "DNXHR" };
        static readonly Dictionary<string, string> Spell = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        { { "SEEDVR2", "SeedVR2" }, { "VISIONNEXT", "VisionNext" }, { "OPTISCALER", "OptiScaler" }, { "AVISYNTH", "AviSynth" }, { "FFMPEG", "FFmpeg" },
          { "ONNX", "ONNX" }, { "FOCUSPULSAR", "FocusPulsar" }, { "DNXHR", "DNxHR" }, { "NVIDIA", "NVIDIA" }, { "WANGP", "WanGP" }, { "LORAS", "LoRAs" }, { "LTX-2", "LTX-2" } };

        /// "OUTPUT FORMAT" → "Output Format", "NVIDIA RTX AI  (RTX GPU)" → "NVIDIA RTX AI  (RTX GPU)".
        public static string TitleCase(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            bool hasLower = false;
            foreach (char ch in s) if (char.IsLower(ch)) { hasLower = true; break; }
            if (hasLower) return s;
            var sb = new System.Text.StringBuilder(s.Length);
            int i = 0;
            while (i < s.Length)
            {
                if (!char.IsLetterOrDigit(s[i])) { sb.Append(s[i]); i++; continue; }
                int j = i; while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '.' || s[j] == '\'')) j++;
                string w = s.Substring(i, j - i), sp;
                if (Spell.TryGetValue(w, out sp)) sb.Append(sp);
                else if (Keep.Contains(w)) sb.Append(w.ToUpperInvariant());
                else if (w.Length <= 3 && (w == "AND" || w == "OR" || w == "OF" || w == "TO" || w == "THE" || w == "IN") && i > 0) sb.Append(w.ToLowerInvariant());
                else sb.Append(char.ToUpper(w[0], CultureInfo.InvariantCulture)).Append(w.Substring(1).ToLower(CultureInfo.InvariantCulture));
                i = j;
            }
            return sb.ToString();
        }
}
}
