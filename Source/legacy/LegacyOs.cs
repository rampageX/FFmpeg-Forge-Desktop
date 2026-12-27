// FFmpeg Forge legacy edition: chooses the FFmpeg build that runs on this Windows version and tells which parts of
// the application need a newer Windows. Compiled only in the legacy build (build-legacy.sh, FORGE_LEGACY).
//   bin\        FFmpeg 9.1 (64-bit)  Windows 10 / 11
//   bin-win7\   FFmpeg 7.1 (64-bit)  Windows 7, 8, 8.1 (64-bit)
//   bin-xp\     FFmpeg 3.4 (32-bit)  Windows XP SP3, Vista, and every 32-bit Windows
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FFmpegForge
{
    public static class LegacyOs
    {
        public enum Level { Modern, Win7, Xp }

        [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool IsWow64Process(IntPtr process, out bool wow64);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();

        static Level? level;

        /// 64-bit Windows (also when this program runs as a 32-bit process)
        public static bool Is64BitOs
        {
            get
            {
                if (IntPtr.Size == 8) return true;
                try { bool w; return IsWow64Process(GetCurrentProcess(), out w) && w; } catch { return false; }   // XP without the function: 32-bit
            }
        }

        public static Level Current
        {
            get
            {
                if (level.HasValue) return level.Value;
                Level l = Level.Modern;
                string forced = Environment.GetEnvironmentVariable("FORGE_LEGACY_LEVEL");      // tests: modern, win7, xp
                if (forced == "xp") l = Level.Xp;
                else if (forced == "win7") l = Level.Win7;
                else if (forced != "modern" && Environment.OSVersion.Platform == PlatformID.Win32NT)
                {
                    Version v = Environment.OSVersion.Version;      // the manifest declares Windows 10, so 10.0 is reported there
                    if (!Is64BitOs || v.Major < 6 || (v.Major == 6 && v.Minor == 0)) l = Level.Xp;   // XP, Vista, any 32-bit Windows
                    else if (v.Major == 6) l = Level.Win7;                                              // 7, 8, 8.1
                }
                level = l;
                return l;
            }
        }

        public static string Name
        {
            get
            {
                Version v = Environment.OSVersion.Version;
                string n = v.Major == 5 ? "Windows XP" : v.Major == 6 && v.Minor == 0 ? "Windows Vista" : v.Major == 6 && v.Minor == 1 ? "Windows 7"
                         : v.Major == 6 && v.Minor == 2 ? "Windows 8" : v.Major == 6 && v.Minor == 3 ? "Windows 8.1" : v.Build >= 22000 ? "Windows 11" : "Windows 10";
                return n + (Is64BitOs ? " 64-bit" : " 32-bit");
            }
        }

        /// Called first in Main: on an older Windows a program or DLL made for Windows 10 must fail quietly (the
        /// feature reports that it is not available) instead of opening a Windows error box.
        public static void Init()
        {
            if (Current == Level.Modern) return;
            try { SetErrorMode(0x0001 | 0x0002 | 0x8000); } catch { }    // SEM_FAILCRITICALERRORS | NOGPFAULTERRORBOX | NOOPENFILEERRORBOX
        }

        /// The FFmpeg folder of this Windows version in the portable folder (null: the normal bin folder)
        public static string FFmpegDir(string appDir)
        {
            string sub = Current == Level.Xp ? "bin-xp" : Current == Level.Win7 ? "bin-win7" : null;
            if (sub == null) return null;
            string d = Path.Combine(appDir, sub);
            return File.Exists(Path.Combine(d, "ffmpeg.exe")) ? d : null;
        }

        /// The parts of the application that need Windows 10 (their programs or runtimes do not start on older Windows)
        public static List<string> Unavailable()
        {
            var l = new List<string>();
            if (Current == Level.Modern) return l;
            l.Add("the AI tools (AI Denoiser, SeedVR2, upscalers, faces, colorization, Demucs, Whisper, LoRAs...): their Python runtime needs Windows 10");
            l.Add("Download a video (yt-dlp and Deno need Windows 10)");
            l.Add("Forge Player and the live preview (mpv needs Windows 10)");
            l.Add("the Forge engine (Rust) and Dolby Vision tools (dovi_tool)");
            l.Add("NVIDIA OptiX Denoiser and RTX Video Super Resolution");
            if (Current == Level.Xp)
            {
                l.Add("FFmpeg 3.4 is used: AV1, HEVC (x265), VMAF, libplacebo shaders, AutoPilot 2.0 scene analysis, several Restoration Studio treatments and the filters added after 2017 are not available");
                l.Add("HTTPS downloads (updates, model installation): Windows XP has no TLS 1.2");
            }
            else l.Add("FFmpeg 7.1 is used: libplacebo shaders, VMAF and some recent filters are not available");
            return l;
        }

        /// MP3: LAME when the FFmpeg has it (bin\), otherwise the Shine encoder of the legacy FFmpeg builds
        public static string Mp3Encoder
        {
            get
            {
                if (FormatCatalog.Encoders.Count > 0)
                    return !FormatCatalog.HasEncoder("libmp3lame") && FormatCatalog.HasEncoder("libshine") ? "libshine" : "libmp3lame";
                // command line (forge.cmd): the encoder list of this FFmpeg is read once
                string ff = Runner.FFmpeg ?? "";
                if (mp3For != ff)
                {
                    string list = "";
                    try { list = Runner.RunCapture(ff, "-hide_banner -encoders", 20000) ?? ""; } catch { }
                    mp3 = !list.Contains(" libmp3lame ") && list.Contains(" libshine ") ? "libshine" : "libmp3lame";
                    mp3For = ff;
                }
                return mp3;
            }
        }
        static string mp3 = "libmp3lame", mp3For;

        /// Shine encodes constant bitrate MP3 at 32, 44.1 or 48 kHz, mono or stereo: the audio is brought to 44.1 kHz stereo
        public static string ShineArgs(int kbps, string stream)
        {
            int[] rates = { 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
            int b = 320;
            foreach (int r in rates) if (r >= kbps) { b = r; break; }
            return "-c:a" + stream + " libshine -b:a" + stream + " " + b + "k -ar:a" + stream + " 44100 -ac:a" + stream + " 2";
        }

        /// One-time notice at the first start on an older Windows
        public static void Notice(string settingsDir)
        {
            if (Current == Level.Modern) return;
            try
            {
                string flag = Path.Combine(settingsDir, "legacy-notice-" + Current + ".txt");
                if (File.Exists(flag)) return;
                MessageBox.Show("FFmpeg Forge runs in its legacy edition on " + Name + ".\n\nConversion, audio, images, filters, presets, " +
                                "Restoration (FFmpeg treatments) and the other tools based on FFmpeg work. Not available on this Windows:\n\n- " +
                                string.Join("\n- ", Unavailable().ToArray()) + "\n\nOn Windows 10 or 11 the same folder uses the full edition.",
                                AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Directory.CreateDirectory(settingsDir);
                File.WriteAllText(flag, "shown " + DateTime.Now.ToString("yyyy-MM-dd") + "\r\n");
            }
            catch { }
        }
    }
}
