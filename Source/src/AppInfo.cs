using System;
using System.Reflection;

namespace FFmpegForge
{
    /// Product identity in one place: name, version, tagline, copyright and the third-party notices shown in the
    /// About window. Every window, log, file header and message takes the product name and version from here.
    public static class AppInfo
    {
        public const string Name = "FFmpeg Forge";
        public const string Tagline = "Convert anything into everything";
        public const string Description = "Universal video, audio and image converter";
        public const string Copyright = "Copyright © 2026 FFmpeg Forge contributors";
        public const string License = "Free software under the GNU General Public License v3";

        static string version;
        /// Full version, e.g. 3.0.1.2 (from the assembly's informational version).
        public static string Version
        {
            get
            {
                if (version != null) return version;
                try
                {
                    var a = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(typeof(AppInfo).Assembly, typeof(AssemblyInformationalVersionAttribute));
                    version = a != null && !string.IsNullOrEmpty(a.InformationalVersion) ? a.InformationalVersion : typeof(AppInfo).Assembly.GetName().Version.ToString();
                }
                catch { version = "3.0"; }
                return version;
            }
        }

        /// Major.minor, e.g. 3.0 (film-strip edge printing).
        public static string ShortVersion
        {
            get { var p = Version.Split('.'); return p.Length >= 2 ? p[0] + "." + p[1] : Version; }
        }

        public static string NameAndVersion { get { return Name + " " + Version; } }

        /// Components shipped with FFmpeg Forge and their licences (full texts in the files named).
        public static string[][] Bundled
        {
            get
            {
                var l = new System.Collections.Generic.List<string[]>(BundledAll);
                if (!System.IO.File.Exists(System.IO.Path.Combine(AppPaths.AppDir, "ForgeOptiX.exe")) && AppPaths.IsWindows) l.RemoveAll(x => x[0].Contains("ForgeOptiX"));   // ARM64 package
#if FORGE_UNIX     // what the Linux and macOS packages contain
                l.RemoveAll(x => x[0].Contains("ForgeOptiX") || x[0].StartsWith("libmpv") || x[0].StartsWith("forge-engine") || x[0].StartsWith("dovi_tool") || x[0].StartsWith("FFmpeg "));
                l.Insert(0, AppPaths.IsMac ? new[] { "FFmpeg 9.0 (ffmpeg) and 9.1 (ffprobe)", "GNU GPL v3", "FFmpeg developers, ffmpeg.org. Apple Silicon builds distributed by imageio-ffmpeg and conda-forge." } : new[] { "FFmpeg 9.1 (ffmpeg, ffprobe, ffplay)", "GNU GPL v3", "FFmpeg developers, ffmpeg.org. Linux build by BtbN (github.com/BtbN/FFmpeg-Builds)." });
                l.Add(new[] { ".NET 10 runtime", "MIT", "Microsoft and contributors, github.com/dotnet." });
                l.Add(new[] { "System.Windows.Forms and System.Drawing of Mono 6.8 (adapted), libgdiplus 6.1 (adapted)", "MIT", "Mono contributors, mono-project.com. Changes: Source/unix." });
                l.Add(new[] { "cairo, GLib, fontconfig, FreeType, libX11 and their libraries", "their own licences (LGPL, MIT, BSD...)", "conda-forge builds. Texts: runtime/licenses." });
                l.Add(new[] { "Inter and DejaVu Sans Mono fonts", "SIL OFL 1.1 / Bitstream Vera licence", "runtime/fonts." });
                if (AppPaths.IsMac) l.Add(new[] { "XQuartz 2.8.5 (installer)", "MIT / X11 and others", "XQuartz contributors, xquartz.org." });
#endif
                return l.ToArray();
            }
        }
        static readonly string[][] BundledAll =
        {
            FfmpegCredit(),
            new[] { "forge-engine 4.2 (Rust), the process engine (bin\\forge-engine.exe)", "GNU GPL v3; Rust standard library MIT / Apache-2.0", "Part of FFmpeg Forge, source in Source\\engine. Built with rustc 1.97.0. Includes the Rust standard library (The Rust Project Developers, MIT or Apache-2.0) and the mingw-w64 runtime (ZPL / public domain); the ARM64 build also includes LLVM libunwind (Apache-2.0 WITH LLVM-exception, llvm-mingw 20261020)." },
            new[] { "libmpv (mpv v0.42.0-269-gafd386480), the Forge Player engine", "GNU GPL v2 or later", "mpv developers, mpv.io. Windows build by zhongfly (github.com/zhongfly/mpv-winbuild). bin\\mpv\\LICENSE-mpv.txt, bin\\mpv\\README-mpv.txt" },
            new[] { "dovi_tool 2.3.1", "MIT", "quietvoid, github.com/quietvoid/dovi_tool. LICENSE-dovi_tool.txt" },
            new[] { "AMD FidelityFX Super Resolution 1.0 (FSR shader port)", "MIT", "Advanced Micro Devices, Inc. SHADER_LICENSES.txt" },
            new[] { "NVIDIA Image Scaling SDK 1.0.3 (NIS shader port)", "MIT", "NVIDIA Corporation & affiliates. SHADER_LICENSES.txt" },
            new[] { "Snapdragon Game Super Resolution 1 (SGSR shader port)", "BSD-3-Clause", "Qualcomm Innovation Center, Inc. SHADER_LICENSES.txt" },
            new[] { "Anime4K v4", "MIT", "bloc97. SHADER_LICENSES.txt" },
            new[] { "OptiScaler RCAS / Output Scaling shaders (port)", "GNU GPL v3", "OptiScaler contributors. SHADER_LICENSES.txt" },
            new[] { "IRCAM LISTEN HRTF database (as redistributed in WebKit)", "BSD-style", "IRCAM / AKG; Google Inc. SHADER_LICENSES.txt" },
            new[] { "SCUNet network definition", "Apache-2.0", "Kai Zhang et al., github.com/cszn/SCUNet. Source\\aidenoise\\LICENSE-SCUNet.txt" },
            new[] { "YuNet face detector (model, 5.0)", "MIT", "Shiqi Yu, github.com/ShiqiYu/libfacedetection and OpenCV Zoo. Source\\aidenoise\\LICENSE-YuNet.txt" },
            new[] { "NVIDIA OptiX SDK headers (ForgeOptiX.exe)", "NVIDIA SDK licence", "NVIDIA Corporation. LICENSE-OptiX.txt" },
        };

        /// The FFmpeg build of this package: gyan.dev (x64) or BtbN (ARM64), read from FFmpeg\README.txt.
        static string[] FfmpegCredit()
        {
            string first = "";
            try { string p = System.IO.Path.Combine(AppPaths.AppDir, "FFmpeg", "README.txt"); if (System.IO.File.Exists(p)) first = System.IO.File.ReadAllText(p); } catch { }
            if (first.IndexOf("BtbN", StringComparison.OrdinalIgnoreCase) >= 0)
                return new[] { "FFmpeg 9.1 (ffmpeg, ffprobe, ffplay) for Windows ARM64", "GNU GPL v3", "FFmpeg developers, ffmpeg.org. Windows ARM64 build by BtbN (github.com/BtbN/FFmpeg-Builds). Licence and build details: FFmpeg\\LICENSE.txt, FFmpeg\\README.txt" };
            return new[] { "FFmpeg 9.1 (ffmpeg, ffprobe, ffplay)", "GNU GPL v3", "FFmpeg developers, ffmpeg.org. Windows build by Gyan Doshi (gyan.dev). Licence and build details: FFmpeg\\LICENSE.txt, FFmpeg\\README.txt" };
        }

        /// Components downloaded only when the user installs an optional engine (not shipped).
        public static readonly string[][] Optional =
        {
            new[] { "uv, Python, PyTorch, NumPy and other Python packages", "their own licences (MIT, Apache-2.0, BSD, PSF)" },
            new[] { "SCUNet model, NERVE (OptiPulsar), VOSR (VisionNext), RelayVSR (RazorNext)", "Apache-2.0 / their own licences" },
            new[] { "SeedVR2, WanGP / LTX 2.5, Kandinsky 6.0 VSR, spandrel, VapourSynth / vsjetpack", "their own licences" },
            new[] { "Monkey's Audio (MAC.exe), Visual Enhancer (VE_CLI.exe)", "your own installation, under its own licence" },
        };

        /// Plain-text notices (About window, THIRD-PARTY-NOTICES.txt).
        public static string NoticesText()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(NameAndVersion + " - " + Description);
            sb.AppendLine(Copyright + ". " + License + " (LICENSE-GPL-3.0.txt). The complete source code is in the Source folder.");
            sb.AppendLine("This program comes with ABSOLUTELY NO WARRANTY.");
            sb.AppendLine();
            sb.AppendLine("Third-party components included:");
            foreach (var c in Bundled) sb.AppendLine("  - " + c[0] + "  [" + c[1] + "]\r\n      " + c[2]);
            sb.AppendLine();
            sb.AppendLine("Downloaded only when you install an optional engine, under their own licences:");
            foreach (var c in Optional) sb.AppendLine("  - " + c[0] + "  [" + c[1] + "]");
            sb.AppendLine();
            sb.AppendLine("All trademarks (NVIDIA, RTX, OptiX, DLSS, AMD, FidelityFX, Dolby, Dolby Vision, Dolby Atmos, DTS, Snapdragon, Windows...) belong to their owners and are used only to name the technologies FFmpeg Forge works with.");
            return sb.ToString();
        }
    }
}
