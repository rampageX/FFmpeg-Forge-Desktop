using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    /// 4.1 — Broadcast loudness, two passes: the integrated loudness, true peak, loudness range and threshold of the file are
    /// measured with FFmpeg's loudnorm (EBU R128 / ITU-R BS.1770), then the correction is applied linearly to reach the target
    /// exactly, without dynamic compression (loudnorm "linear" mode, true-peak limited).
    public static class Loudness
    {
        public static readonly double[] TargetI = { -16, -23, -24 }, TargetTp = { -1.5, -1, -2 };

        static string F(double d) { return d.ToString("0.0#", CultureInfo.InvariantCulture); }

        static double Get(string json, string key)
        {
            var m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"(-?inf|-?[0-9.]+)\"");
            if (!m.Success) return double.NaN;
            if (m.Groups[1].Value.EndsWith("inf")) return m.Groups[1].Value.StartsWith("-") ? -99 : 99;
            double v; return double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : double.NaN;
        }

        /// Returns the loudnorm expression with the measured values (second pass), or null when the measure failed.
        public static string Measure(Job job, ConvSettings s, int target, Func<bool> cancelled, out string info)
        {
            info = null;
            if (target < 0 || target >= TargetI.Length) throw new ArgumentOutOfRangeException("target");
            double ti = TargetI[target], tp = TargetTp[target];
            string trim = (s.TrimStart > 0 ? "-ss " + Formats.Inv(s.TrimStart) + " " : "") + (s.TrimEnd > 0 ? "-to " + Formats.Inv(s.TrimEnd) + " " : "");
            string args = "-hide_banner -nostdin " + trim + "-i \"" + job.Path + "\" -map 0:a:0 -vn -sn -af loudnorm=I=" + F(ti) + ":TP=" + F(tp) + ":LRA=20:print_format=json -f null -";
            var err = new StringBuilder();
            try
            {
                var psi = new ProcessStartInfo(Runner.FFmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8 };
                using (var p = new Process { StartInfo = psi })
                {
                    p.ErrorDataReceived += (o, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
                    p.Start(); p.BeginErrorReadLine(); p.StandardOutput.ReadToEndAsync();
                    while (!p.WaitForExit(300)) if (cancelled()) { try { p.Kill(); } catch { } return null; }
                    p.WaitForExit();
                    if (p.ExitCode != 0) return null;
                }
            }
            catch { return null; }
            string j; lock (err) j = err.ToString();
            int a = j.LastIndexOf('{'), b = j.LastIndexOf('}');
            if (a < 0 || b < a) return null;
            j = j.Substring(a, b - a + 1);
            double mi = Get(j, "input_i"), mtp = Get(j, "input_tp"), mlra = Get(j, "input_lra"), mth = Get(j, "input_thresh"), off = Get(j, "target_offset");
            if (double.IsNaN(mi) || double.IsNaN(mtp) || double.IsNaN(mlra) || double.IsNaN(mth) || mi < -70) return null;
            info = "measured " + F(mi) + " LUFS, true peak " + F(mtp) + " dBTP, range " + F(mlra) + " LU → target " + F(ti) + " LUFS / " + F(tp) + " dBTP";
            return "loudnorm=I=" + F(ti) + ":TP=" + F(tp) + ":LRA=20:measured_I=" + F(mi) + ":measured_TP=" + F(mtp) + ":measured_LRA=" + F(mlra) +
                   ":measured_thresh=" + F(mth) + (double.IsNaN(off) ? "" : ":offset=" + F(off)) + ":linear=true:print_format=summary";
        }
    }
}
