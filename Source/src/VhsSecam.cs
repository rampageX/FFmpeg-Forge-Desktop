using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace FFmpegForge
{
    /// 4.3 — Forge VHS SECAM 4K: restoration of VHS tapes recorded in SECAM (France, Eastern Europe, Middle East, Africa),
    /// then the Forge 4KHQ upscale. It is a chain of existing tools, not a newly trained network:
    ///   1. smart deinterlacing (field scan): QTGMC when installed, else bwdif, both at double rate (50i -> 50p);
    ///   2. SECAM / VHS repair (FFmpeg): head-switching noise, dropouts (temporal spot removal), deflicker, SECAM "fire"
    ///      (horizontal colour sparkles at saturated edges: chroma-only median), chroma noise (chroma-only temporal denoise),
    ///      measured chroma delay, faded colours (grey-world + normalize), square pixels (720 x 576 4:3 -> 768 x 576);
    ///   3. AI denoise: SCUNet (the AI Denoiser of FFmpeg Forge) when it is installed, otherwise a classic hqdn3d pass;
    ///   4. Forge 4KHQ: CRF 0, GPU upscaling (NVIDIA CUDA / FSR 1, else Lanczos) and fine sharpening, into the 4K frame.
    /// Steps 1 to 3 write lossless intermediates in a temporary folder (Cleanup removes it).
    public static class VhsSecam
    {
        public const string Key = "secam";
        public const string Label = "Forge VHS SECAM 4K — AI restoration of SECAM tapes + 4KHQ";
        public const string Short = "VHS SECAM 4K";

        static string Q(string p) { return "\"" + p + "\""; }
        static string F(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        /// SECAM / VHS repair chain (step 2). video: temporal filters and head-switching repair; shift: measured chroma delay.
        public static string RepairChain(Job job, bool video, RestoreScan shift)
        {
            var c = new List<string>();
            if (video)
            {
                int rows = Math.Max(4, (int)Math.Round((job.Height > 0 ? job.Height : 576) * 0.012)); rows += rows % 2;
                c.Add("fillborders=bottom=" + rows + ":mode=smear");                  // head-switching noise at the bottom
                var r = new RestoreSettings { Enabled = true, Strength = 1, Dust = true, Deflicker = true };
                var s = new ConvSettings { Restore = r };
                string pre = Restoration.PreChain(job, s, null);                          // dropouts / spots, deflicker
                if (!string.IsNullOrEmpty(pre)) c.Add(pre);
            }
            c.Add("format=yuv444p");
            // SECAM fire: short horizontal colour sparkles -> chroma-only median, wider horizontally
            c.Add("median=radius=2:radiusV=1:planes=6");
            // chroma noise and colour bleeding of the FM colour carrier: chroma only, luma untouched
            c.Add(video ? "hqdn3d=0:6:0:10" : "hqdn3d=0:6:0:0");
            if (shift != null && shift.ChromaMeasured && (shift.CbX != 0 || shift.CbY != 0 || shift.CrX != 0 || shift.CrY != 0))
                c.Add("chromashift=cbh=" + (-shift.CbX) + ":cbv=" + (-shift.CbY) + ":crh=" + (-shift.CrX) + ":crv=" + (-shift.CrY) + ":edge=smear");
            // faded tape colours: grey-world balance (45 %) + gentle levels
            c.Add("split[vsa][vsb];[vsb]grayworld[vsg];[vsa][vsg]blend=all_mode=normal:all_opacity=0.45,normalize=blackpt=black:whitept=white:smoothing=40:strength=0.25");
            // square pixels: 720 x 576 with a 4:3 shape (SAR 16:15) becomes 768 x 576
            c.Add(video ? "scale='trunc(iw*if(gt(sar,0),sar,1)/2)*2':ih:flags=lanczos+accurate_rnd+full_chroma_int+full_chroma_inp,setsar=1"
                        : "scale='round(iw*if(gt(sar,0),sar,1))':ih:flags=lanczos+accurate_rnd+full_chroma_int+full_chroma_inp,setsar=1");
            c.Add("format=yuv444p");
            return string.Join(",", c.ToArray());
        }

        /// Steps 1 to 3 on one file. Returns the restored intermediate (progressive, square pixels, audio kept) to give to the
        /// final 4K conversion, or null (error set). tempDir: to remove with Cleanup when the conversion is finished.
        public static Job Restore(Job job, bool picture, Action<string, double> progress, Action<string> log, Func<bool> cancel, out string tempDir, out string error)
        {
            error = null;
            tempDir = Path.Combine(Path.GetTempPath(), "FFmpegForge-VHS-SECAM-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try { Directory.CreateDirectory(tempDir); } catch (Exception ex) { error = ex.Message; return null; }
            if (job.Width < 16 || job.Height < 16) { error = "Could not read the picture size (ffprobe)."; return null; }
            bool video = !picture && job.Kind == MediaKind.Video && job.HasVideo;
            Job cur = job;
            string lastErr;
            int code;

            // 1. deinterlacing
            if (video)
            {
                cur = Deinterlace(job, tempDir, true, (st, p) => progress(st, p * 0.3), log, cancel, out error);
                if (cur == null) return null;
            }
            if (cancel()) { error = "Cancelled."; return null; }

            // 2. SECAM / VHS repair
            progress("SECAM repair…", 0.3);
            RestoreScan shift = null;
            if (video) { shift = new RestoreScan(); if (!shift.ScanChroma(cur, null, cancel)) shift = null; }
            string out2 = Path.Combine(tempDir, video ? "2-repaired.mkv" : "2-repaired.png");
            string vf = RepairChain(cur, video, shift);
            string args = "-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats -i " + Q(cur.Path) + " -map 0:v:0 " +
                          (video ? "-map 0:a? -vf " + Q(vf) + " -c:v ffv1 -level 3 -g 1 -slices 16 -slicecrc 0 -c:a flac -sn " + Q(out2)
                                 : "-frames:v 1 -vf " + Q(vf + ",format=rgb48be") + " -update 1 " + Q(out2));
            if (log != null) log("SECAM / VHS repair: " + vf);
            code = Runner.Run(args, video ? cur.Duration : 0, p => progress("SECAM repair " + (int)Math.Round(p * 100) + " %", 0.3 + p * 0.2), l => { }, cancel, out lastErr);
            if ((code != 0 || !File.Exists(out2)) && !cancel())
            {
                // simpler chain (no spot removal / deflicker graph, no measured chroma shift), audio converted to FLAC or dropped
                string e1 = (lastErr ?? "").Trim();
                if (log != null) log("SECAM repair failed (" + e1 + "): simpler chain");
                try { if (File.Exists(out2)) File.Delete(out2); } catch { }
                string vf2 = RepairChain(cur, false, null).Replace("hqdn3d=0:6:0:0", video ? "hqdn3d=0:6:0:10" : "hqdn3d=0:6:0:0");
                args = "-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats -i " + Q(cur.Path) + " -map 0:v:0 " +
                       (video ? "-map 0:a? -vf " + Q(vf2) + " -c:v ffv1 -level 3 -g 1 -slices 4 -c:a flac -sample_fmt s32 -sn " + Q(out2)
                              : "-frames:v 1 -vf " + Q(vf2 + ",format=rgb48be") + " -update 1 " + Q(out2));
                code = Runner.Run(args, video ? cur.Duration : 0, p => progress("SECAM repair " + (int)Math.Round(p * 100) + " %", 0.3 + p * 0.2), l => { }, cancel, out lastErr);
                if ((code != 0 || !File.Exists(out2)) && video && !cancel())
                {
                    try { if (File.Exists(out2)) File.Delete(out2); } catch { }
                    args = args.Replace("-map 0:a? ", "").Replace("-c:a flac -sample_fmt s32 ", "-an ");
                    code = Runner.Run(args, cur.Duration, p => progress("SECAM repair " + (int)Math.Round(p * 100) + " %", 0.3 + p * 0.2), l => { }, cancel, out lastErr);
                    if (code == 0 && File.Exists(out2) && log != null) log("SECAM repair: the sound could not be kept (" + e1 + ").");
                }
                if (code != 0 || !File.Exists(out2)) lastErr = e1 + Environment.NewLine + "Simpler chain: " + (lastErr ?? "").Trim();
            }
            if (code != 0 || !File.Exists(out2)) { error = cancel() ? "Cancelled." : "SECAM repair failed: " + (lastErr ?? "").Trim(); return null; }
            cur = new Job { Path = out2, Kind = video ? MediaKind.Video : MediaKind.Image }; Runner.Probe(cur);
            if (cancel()) { error = "Cancelled."; return null; }

            // 3. AI denoise (SCUNet), else classic
            var dn = new ConvSettings { DnEnabled = true, DnModel = "scunet" };
            if (AiDenoise.ReadyFor(dn))
            {
                string aerr;
                var st = AiDenoise.Build(cur, dn, !video, out aerr);
                if (st != null)
                {
                    try { Directory.CreateDirectory(st.TempDir); } catch { }
                    if (log != null) log("AI Denoiser (SCUNet + temporal stabilisation)");
                    code = Rtx.RunDriver(st.Plan, p => progress("AI denoise (SCUNet) " + (int)Math.Round(p * 100) + " %", 0.5 + p * 0.25), l => { }, cancel, out lastErr);
                    if (code == 0 && File.Exists(st.Intermediate))
                    {
                        string moved = Path.Combine(tempDir, video ? "3-ai.mkv" : "3-ai.png");
                        try { File.Move(st.Intermediate, moved); } catch { moved = null; }
                        if (moved != null) { AiDenoise.Cleanup(st); cur = new Job { Path = moved, Kind = video ? MediaKind.Video : MediaKind.Image }; Runner.Probe(cur); return cur; }
                    }
                    AiDenoise.Cleanup(st);
                    if (cancel()) { error = "Cancelled."; return null; }
                    if (log != null) log("AI Denoiser failed (" + (lastErr ?? "").Trim() + "): classic denoise used instead.");
                }
                else if (log != null) log("AI Denoiser: " + aerr + " — classic denoise used instead.");
            }
            else if (log != null) log("AI Denoiser (SCUNet) is not installed (AI Models): classic denoise used instead.");
            // classic denoise
            string out3 = Path.Combine(tempDir, video ? "3-denoised.mkv" : "3-denoised.png");
            string dvf = video ? "hqdn3d=3:2.5:5:4" : "hqdn3d=3:2.5:0:0";
            args = "-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats -i " + Q(cur.Path) + " -map 0:v:0 " +
                   (video ? "-map 0:a? -vf " + Q(dvf) + " -c:v ffv1 -level 3 -g 1 -slices 16 -slicecrc 0 -c:a copy -sn " + Q(out3)
                          : "-frames:v 1 -vf " + Q(dvf + ",format=rgb48be") + " -update 1 " + Q(out3));
            code = Runner.Run(args, video ? cur.Duration : 0, p => progress("Denoise " + (int)Math.Round(p * 100) + " %", 0.5 + p * 0.25), l => { }, cancel, out lastErr);
            if (code != 0 || !File.Exists(out3)) { error = cancel() ? "Cancelled." : "Denoise failed: " + (lastErr ?? "").Trim(); return null; }
            cur = new Job { Path = out3, Kind = video ? MediaKind.Video : MediaKind.Image }; Runner.Probe(cur);
            return cur;
        }

        /// 4.3: smart deinterlacing used by the Explorer models (VHS SECAM 4K, NomosUni DAT): field scan, then QTGMC (when
        /// installed) or bwdif into a lossless FFV1 file in tempDir. doubleRate: 50i -> 50p, else 25p. Returns the job itself
        /// when it is progressive, null on error.
        public static Job Deinterlace(Job job, string tempDir, bool doubleRate, Action<string, double> progress, Action<string> log, Func<bool> cancel, out string error)
        {
            error = null;
            progress("Analysing the fields…", 0);
            string detail;
            string ft = RestoreScan.ScanField(job, cancel, out detail);
            bool flag = !string.IsNullOrEmpty(job.FieldOrder) && job.FieldOrder != "progressive" && job.FieldOrder != "unknown";
            if (ft == "unknown") ft = flag ? (job.FieldOrder.StartsWith("b") ? "interlaced-bff" : "interlaced-tff") : "progressive";
            if (!(ft.StartsWith("interlaced") || ft == "mixed" || ft == "telecine")) return job;
            var ds = new ConvSettings { Deint = doubleRate ? 1 : 2, DeintOrder = ft.EndsWith("bff") ? 2 : ft.EndsWith("tff") ? 1 : 0 };
            string moved = null, firstErr = null, lastErr;
            foreach (bool q in Qtgmc.Ready ? new[] { true, false } : new[] { false })
            {
                // QTGMC first; if it fails (VapourSynth, plugin, unusual source format), FFmpeg's bwdif
                string derr;
                var st = Qtgmc.Build(job, ds, q, out derr);
                if (st == null) { firstErr = firstErr ?? derr; continue; }
                try { Directory.CreateDirectory(st.TempDir); } catch { }
                if (log != null) log((q ? "QTGMC" : "bwdif") + " deinterlacing (" + ft + (doubleRate ? ", double rate)" : ", same rate)"));
                bool qq = q;
                int code = Rtx.RunDriver(st.Plan, p => progress((qq ? "QTGMC" : "Deinterlacing") + " " + (int)Math.Round(p * 100) + " %", p), l => { }, cancel, out lastErr);
                if (cancel()) { AiDenoise.Cleanup(st); error = "Cancelled."; return null; }
                if (code != 0 || !File.Exists(st.Intermediate) || new FileInfo(st.Intermediate).Length == 0)
                {
                    firstErr = firstErr ?? ((q ? "QTGMC" : "bwdif") + " failed (code " + code + "): " + (lastErr ?? "").Trim());
                    if (log != null) log(firstErr);
                    AiDenoise.Cleanup(st);
                    continue;
                }
                moved = Path.Combine(tempDir, "1-deinterlaced.mkv");
                try { File.Move(st.Intermediate, moved); AiDenoise.Cleanup(st); } catch { moved = st.Intermediate; }
                break;
            }
            if (moved == null) { error = "Deinterlacing failed: " + firstErr; return null; }
            var cur = new Job { Path = moved, Kind = MediaKind.Video }; Runner.Probe(cur);
            // MKV stores 59.94 as 19001/317: back to the exact broadcast rate
            if (cur.FpsNum > 0 && cur.FpsDen > 0)
            {
                double r = (double)cur.FpsNum / cur.FpsDen;
                foreach (var e in new[] { new[] { 24000, 1001 }, new[] { 30000, 1001 }, new[] { 60000, 1001 }, new[] { 24, 1 }, new[] { 25, 1 }, new[] { 30, 1 }, new[] { 50, 1 }, new[] { 60, 1 } })
                    if (Math.Abs(r - (double)e[0] / e[1]) < 0.005) { cur.FpsNum = e[0]; cur.FpsDen = e[1]; break; }
            }
            return cur;
        }

        public static void Cleanup(string tempDir)
        {
            try { if (!string.IsNullOrEmpty(tempDir) && Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }
    }
}
