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
    /// 4.0 — Objective quality check after a video export: VMAF (libvmaf, Netflix model built into FFmpeg), PSNR and SSIM
    /// of the converted file against its source. The output is scaled to the source size (VMAF compares at the reference
    /// resolution); both are converted to the same 10-bit 4:2:0 format and their timestamps start at zero.
    public static class QualityCheck
    {
        public class Result
        {
            public double Vmaf = double.NaN, Psnr = double.NaN, Ssim = double.NaN;
            public bool PsnrInf;
            public string Summary
            {
                get
                {
                    var p = new List<string>();
                    if (!double.IsNaN(Vmaf)) p.Add("VMAF " + Vmaf.ToString("0.00", CultureInfo.InvariantCulture));
                    else p.Add("VMAF unavailable");
                    if (PsnrInf) p.Add("PSNR ∞ (identical normalized samples)");
                    else if (!double.IsNaN(Psnr)) p.Add("PSNR " + Psnr.ToString("0.00", CultureInfo.InvariantCulture) + " dB");
                    if (!double.IsNaN(Ssim)) p.Add("SSIM " + Ssim.ToString("0.0000", CultureInfo.InvariantCulture));
                    return string.Join("  ·  ", p.ToArray());
                }
            }
            /// Plain-language reading of the scores.
            public string Verdict
            {
                get
                {
                    if (PsnrInf || (!double.IsNaN(Psnr) && Psnr >= 60)) return "mathematically identical or practically lossless";
                    double v = Vmaf;
                    if (double.IsNaN(v)) return !double.IsNaN(Ssim) && Ssim >= 0.99 ? "visually transparent" : "see the scores";
                    if (v >= 95) return "visually transparent (no visible loss)";
                    if (v >= 90) return "excellent, differences hard to see";
                    if (v >= 80) return "good, some loss visible on close inspection";
                    return "visible quality loss";
                }
            }
        }

        static readonly Regex VmafRx = new Regex(@"VMAF score[:=]\s*([0-9.]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex PsnrRx = new Regex(@"PSNR .*average:(inf|[0-9.]+)", RegexOptions.Compiled);
        static readonly Regex SsimRx = new Regex(@"SSIM .*All:([0-9.]+)", RegexOptions.Compiled);

        static string Q(string x) { return "\"" + x.Replace("\"", "\\\"") + "\""; }

        /// Why the check cannot compare these two files, or null when it can.
        public static string Skip(Job src, ConvSettings s, string output)
        {
            if (s.Format == null || s.Format.Kind != MediaKind.Video) return "the quality check compares videos";
            if (src.Kind != MediaKind.Video || !src.HasVideo) return "the source is not a video";
            if (output == null || !File.Exists(output)) return "the converted file was not found";
            if (src.Width <= 0 || src.Height <= 0) return "the source size is unknown";
            if (s.Fps > 0) return "the frame rate was changed (frames no longer match)";
            if (s.ScaleActive && s.ScaleType == "fsr3") return "FSR 3 frame generation adds frames";
            if (s.Rotate != 0) return "the picture was rotated";
            if (s.SeqExport > 0 || new[]{"gif","apng","webpanim"}.Contains(s.Format.VCodec)) return "the output is an image sequence or animated image";
            if (s.SmartDedup || s.Deint > 0) return "frame correspondence changed";
            if (!String.IsNullOrEmpty(s.SmartCropExpression)) return "the source was cropped";
            if (s.SdrHdr > 0 || s.RtxHdr || ColorProduction.Managed(s)) return "the color signal was transformed";
            if (!String.IsNullOrWhiteSpace(s.FilterComplex) || !String.IsNullOrWhiteSpace(s.CustomArgs) || s.ExtraInputs.Count > 0 ||
                Regex.IsMatch(s.UserVideoChain(),@"(?:^|[,;])\s*(?:crop|pad|fps|framerate|setpts|select|trim|mpdecimate|decimate|bwdif|yadif|transpose|hflip|vflip|minterpolate|tinterlace|interlace|reverse|loop|tpad)\s*(?:=|[,;]|$)",RegexOptions.IgnoreCase))
                return "the custom processing may change reference correspondence";
            return null;
        }

        /// Runs the check (blocking). log receives a short status; cancelled stops it.
        public static Result Run(string output, Job src, ConvSettings s, Func<bool> cancelled, out string error)
        {
            error = null;
            if (cancelled != null && cancelled()) { error = "cancelled"; return null; }
            string why = Skip(src,s,output);
            if (why != null) { error = why; return null; }
            int w = src.Width - src.Width % 2, h = src.Height - src.Height % 2;
            if (w < 2 || h < 2) { error = "invalid reference dimensions"; return null; }
            try {
                AdvancedRecovery.RequireLocalResource(src.Path);
                AdvancedRecovery.RequireLocalResource(output);
            } catch (Exception ex) { error = ex.Message; return null; }
            if (!FilterCatalog.Has("psnr") || !FilterCatalog.Has("ssim")) { error = "PSNR or SSIM filter unavailable in selected FFmpeg"; return null; }
            bool vmaf = !src.IsHdr && FilterCatalog.Has("libvmaf");
            int n = vmaf ? 3 : 2;
            string common = "format=yuv420p10le,setpts=PTS-STARTPTS";
            string trim = "";
            if (s.TrimStart > 0) trim += "-ss " + Formats.Inv(s.TrimStart) + " ";
            if (s.TrimEnd > 0) trim += "-to " + Formats.Inv(s.TrimEnd) + " ";
            var g = new StringBuilder();
            g.Append("[0:v]scale=" + w + ":" + h + ":flags=bicubic," + common + ",split=" + n + "[d1][d2]" + (vmaf ? "[d3]" : "") + ";");
            g.Append("[1:v]scale=" + w + ":" + h + ":flags=bicubic," + common + ",split=" + n + "[r1][r2]" + (vmaf ? "[r3]" : "") + ";");
            g.Append("[d1][r1]psnr=shortest=1;[d2][r2]ssim=shortest=1");
            if (vmaf) g.Append(";[d3][r3]libvmaf=shortest=1:n_threads=" + Math.Max(1, Math.Min(16, Environment.ProcessorCount)));
            string args = "-hide_banner -nostdin -xerror -loglevel info -protocol_whitelist file -i " + Q(output) + " " + trim + "-protocol_whitelist file -i " + Q(src.Path) + " -lavfi " + Q(g.ToString()) + " -an -sn -dn -f null -";
            var r = new Result();
            var tail = new List<string>();
            try
            {
                var psi = new ProcessStartInfo(Runner.FFmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8 };
                using (var p = new Process { StartInfo = psi })
                {
                    p.ErrorDataReceived += (o, e) =>
                    {
                        if (e.Data == null) return;
                        string l = e.Data;
                        var m = VmafRx.Match(l); if (m.Success) r.Vmaf = Num(m.Groups[1].Value);
                        m = PsnrRx.Match(l); if (m.Success) { if (m.Groups[1].Value == "inf") r.PsnrInf = true; else r.Psnr = Num(m.Groups[1].Value); }
                        m = SsimRx.Match(l); if (m.Success) r.Ssim = Num(m.Groups[1].Value);
                        lock (tail) { tail.Add(l); if (tail.Count > 12) tail.RemoveAt(0); }
                    };
                    p.Start();
                    p.BeginErrorReadLine();
                    p.StandardOutput.ReadToEndAsync();
                    while (!p.WaitForExit(300))
                        if (cancelled != null && cancelled()) { try { p.Kill(); p.WaitForExit(5000); } catch { } error = "cancelled"; return null; }
                    p.WaitForExit();
                    if (p.ExitCode != 0 || (double.IsNaN(r.Psnr) && !r.PsnrInf) || double.IsNaN(r.Ssim) || (vmaf && double.IsNaN(r.Vmaf)))
                    {
                        lock (tail) error = "FFmpeg could not compare the files: " + string.Join(" / ", tail.ToArray());
                        return null;
                    }
                }
            }
            catch (Exception ex) { error = ex.Message; return null; }
            return r;
        }

        static double Num(string v)
        {
            double d;
            return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : double.NaN;
        }
    }
}
