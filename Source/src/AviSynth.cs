using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    /// 4.1: AviSynth scripts (.avs) applied to every video of the list. FFmpeg reads the script through its avisynth
    /// demuxer (AviSynth+ must be installed: AviSynth.dll). For each file a small script is written in the temp folder:
    ///   - "%SOURCE%" in the user's script is replaced by the path of the file (e.g. LWLibavVideoSource("%SOURCE%"));
    ///   - without "%SOURCE%", the file is opened first (LWLibav, then FFMS2, then DirectShow) and the user's script
    ///     goes on from it (the clip is "last").
    /// The sound is taken from the original file by default (scripts often have no audio).
    public static class AviSynth
    {
        public const string Placeholder = "%SOURCE%";
        public const string DownloadUrl = "https://github.com/AviSynth/AviSynthPlus/releases";

        /// AviSynth+ found on this PC (AviSynth.dll in the system folder or next to FFmpeg / on the PATH).
        public static bool Installed
        {
            get
            {
                if (!AppPaths.IsWindows) return false;
                try
                {
                    if (File.Exists(Path.Combine(Environment.SystemDirectory, "AviSynth.dll"))) return true;
                    string ff = Runner.FFmpeg;
                    if (!string.IsNullOrEmpty(ff) && File.Exists(Path.Combine(Path.GetDirectoryName(ff) ?? "", "AviSynth.dll"))) return true;
                    foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                        if (d.Trim().Length > 0 && File.Exists(Path.Combine(d.Trim(), "AviSynth.dll"))) return true;
                }
                catch { }
                return false;
            }
        }

        public static bool UsesPlaceholder(string script)
        {
            try { return File.ReadAllText(script).IndexOf(Placeholder, StringComparison.OrdinalIgnoreCase) >= 0; } catch { return false; }
        }

        /// Writes the script of one file and returns its path (null + error when the script cannot be read).
        public static string Prepare(string source, string script, out string error)
        {
            error = null;
            string text;
            try { text = File.ReadAllText(script, Encoding.Default); }
            catch (Exception ex) { error = "AviSynth: the script " + Path.GetFileName(script) + " cannot be read (" + ex.Message + ")."; return null; }
            string src = Path.GetFullPath(source);
            var sb = new StringBuilder();
            sb.AppendLine("# Written by FFmpeg Forge for " + Path.GetFileName(src) + " from " + Path.GetFileName(script));
            string dir = Path.GetDirectoryName(Path.GetFullPath(script));
            if (!string.IsNullOrEmpty(dir)) sb.AppendLine("SetWorkingDir(\"" + dir + "\")");      // relative Import / LoadPlugin paths of the script keep working
            if (text.IndexOf(Placeholder, StringComparison.OrdinalIgnoreCase) >= 0)
                sb.AppendLine(Regex.Replace(text, Regex.Escape(Placeholder), src.Replace("$", "$$"), RegexOptions.IgnoreCase));
            else
            {
                sb.AppendLine("FFmpegForge_Source = \"" + src + "\"");
                sb.AppendLine("try { LWLibavVideoSource(FFmpegForge_Source) } catch (e1) { try { FFVideoSource(FFmpegForge_Source) } catch (e2) { DirectShowSource(FFmpegForge_Source, audio=false) } }");
                sb.AppendLine("# ---- " + Path.GetFileName(script) + " ----");
                sb.AppendLine(text);
            }
            try
            {
                string tdir = Path.Combine(Path.GetTempPath(), "FFmpegForge", "avs");
                Directory.CreateDirectory(tdir);
                string key = ((uint)(src + "|" + Path.GetFullPath(script) + "|" + text.GetHashCode()).GetHashCode()).ToString("x8");
                string outp = Path.Combine(tdir, Path.GetFileNameWithoutExtension(src) + "_" + key + ".avs");
                File.WriteAllText(outp, sb.ToString(), Encoding.Default);
                return outp;
            }
            catch (Exception ex) { error = "AviSynth: the job script could not be written (" + ex.Message + ")."; return null; }
        }

        /// Moves the audio / subtitle / data references of input 0 to input n (the original file).
        public static string Remap(string arg, int n)
        {
            if (string.IsNullOrEmpty(arg)) return arg;
            string r = Regex.Replace(arg, @"(?<=^|[\s\[;,])0:(a|s|t|d)\b", n + ":$1");
            r = Regex.Replace(r, @"-map 0(\?)?(?=\s|$)", "-map 0:v -map " + n + ":a? -map " + n + ":s?");
            return r;
        }
    }
}
