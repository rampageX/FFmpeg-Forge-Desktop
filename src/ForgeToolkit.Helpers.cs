using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    /// 4.1 Forge Toolbox back end: FFmpeg / ffprobe measurements and the commands of the toolbox tools
    /// (scenes, silences, crop, chapters, metadata, GIF / WebP / stickers, contact sheets, thumbnails,
    /// proxies, audio sync, VR / 3D, EXR / DPX, reports, broadcast compliance). Everything runs FFmpeg.
    public static class Fx
    {
        public static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        public static string F(double v) { return v.ToString("0.######", IC); }
        public static string Q(string s)
        {
            var sb = new StringBuilder("\""); int bs = 0;
            foreach (char c in s ?? "")
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"') { sb.Append('\\', bs * 2 + 1); sb.Append(c); bs = 0; continue; }
                sb.Append('\\', bs); bs = 0; sb.Append(c);
            }
            sb.Append('\\', bs * 2); sb.Append('"'); return sb.ToString();
        }
        public static double D(string s) { double v; return double.TryParse((s ?? "").Trim(), NumberStyles.Float, IC, out v) ? v : double.NaN; }

        public static string TempDir(string sub)
        {
            string d = Path.Combine(Path.GetTempPath(), "FFmpegForge", sub);
            Directory.CreateDirectory(d);
            return d;
        }
        public static string Temp(string sub, string ext)
        {
            // Only audited transient producers move into the leased cache. Do not
            // move shared/persistent resources or user-selected output directories.
            string dir = new[]{"toolbox","sync","benchmark","mask-preview","mask-alpha","audiolab"}.Contains(sub)
                ? CacheStore.TempDir(sub) : TempDir(sub);
            return Path.Combine(dir, Guid.NewGuid().ToString("N") + ext);
        }

        /// A new file next to the source: "name (tag).ext", "name (tag) 2.ext"…
        public static string OutPath(string src, string tag, string ext, string dir = null)
        {
            string d = dir ?? Path.GetDirectoryName(Path.GetFullPath(src));
            string n = Path.GetFileNameWithoutExtension(src) + (string.IsNullOrEmpty(tag) ? "" : " (" + tag + ")");
            string p = Path.Combine(d, n + ext);
            for (int i = 2; File.Exists(p) || Directory.Exists(p); i++) p = Path.Combine(d, n + " " + i + ext);
            return p;
        }

        /// A path written inside a filter argument (movie=, subtitles=, lut3d=…): forward slashes, escaped colon / quote.
        public static string FilterPath(string p) { return p.Replace("\\", "/").Replace(":", "\\:").Replace("'", "\\'"); }

        public static string Capture(string args, int timeoutMs = 600000) { return CaptureProcess(Runner.FFmpeg, "-hide_banner -nostdin " + args, timeoutMs); }
        public static string Probe(string args, int timeoutMs = 60000) { return CaptureProcess(Runner.FFprobe, "-v error " + args, timeoutMs); }

        /// FFmpeg with progress (expected = seconds of output), log lines and cancellation. Returns the exit code.
        public static int Run(string args, double expected, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            return Runner.Run(Runner.FFmpeg, "-hide_banner -nostdin -n -loglevel warning -progress pipe:1 -nostats " + args, expected,
                prog ?? (p => { }), log ?? (l => { }), cancel ?? (() => false), out err);
        }

        /// FFmpeg with every stderr line given to a parser (analysis filters print at info level).
        public static int Scan(string args, Action<string> line, Func<bool> cancel, Action<double> prog = null, double expected = 0)
        {
            var psi = new ProcessStartInfo(Runner.FFmpeg, ForgeCli.InputOptions(Runner.FFmpeg,"-hide_banner -nostdin -nostats -progress pipe:1 " + args))
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, StandardErrorEncoding = Encoding.UTF8 };
            using (var p = new Process { StartInfo = psi })
            {
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) line(e.Data); };
                p.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null || prog == null || expected <= 0) return;
                    if (e.Data.StartsWith("out_time_us=")) { long us; if (long.TryParse(e.Data.Substring(12), out us) && us > 0) prog(Math.Min(1, us / 1e6 / expected)); }
                };
                p.Start(); p.BeginErrorReadLine(); p.BeginOutputReadLine();
                while (!p.WaitForExit(250)) if (cancel != null && cancel()) { try { p.Kill(); } catch { } return -1; }
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        static string CaptureProcess(string exe, string args, int timeoutMs)
        {
            var psi = new ProcessStartInfo(exe, ForgeCli.InputOptions(exe,args)) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardError = true, RedirectStandardOutput = true,
                StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8 };
            using (var p = Process.Start(psi))
            {
                var so = p.StandardOutput.ReadToEndAsync(); var se = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    p.WaitForExit(5000);
                    throw new TimeoutException("FFmpeg tool timed out.");
                }
                p.WaitForExit();
                string log = so.Result + "\n" + se.Result;
                if (p.ExitCode != 0) throw new InvalidOperationException(log);
                return log;
            }
        }

        static int scriptStyle = -1;
        /// The filter graph read from a file: "-/filter_complex file" (FFmpeg 7.1+) or "-filter_complex_script file" (older builds).
        public static string GraphFile(string path)
        {
            if (scriptStyle < 0) scriptStyle = CaptureProcess(Runner.FFmpeg, "-hide_banner -h long", 20000).Contains("filter_complex_script") ? 0 : 1;
            return (scriptStyle == 0 ? "-filter_complex_script " : "-/filter_complex ") + Q(path);
        }

        public static Job Info(string path) { var j = new Job { Path = path }; Runner.Probe(j); return j; }

        public static string Time(double s, bool ms = true)
        {
            if (double.IsNaN(s) || s < 0) s = 0;
            var t = TimeSpan.FromSeconds(s);
            return ((int)t.TotalHours).ToString("00") + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") + (ms ? "." + t.Milliseconds.ToString("000") : "");
        }

        public static double ParseTime(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return double.NaN;
            var parts = s.Split(':');
            double t = 0;
            foreach (var p in parts) { double v = D(p); if (double.IsNaN(v)) return double.NaN; t = t * 60 + v; }
            return t;
        }

        public static string Esc(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("'", "\\'").Replace(":", "\\:").Replace("%", "\\%"); }
        public static string Html(string s) { return System.Security.SecurityElement.Escape(s ?? ""); }
    }

}
