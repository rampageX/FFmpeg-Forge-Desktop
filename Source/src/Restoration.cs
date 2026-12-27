using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    /// 4.1 Restoration Studio: the treatments chosen for one export.
    /// 4.2 Restoration Studio 2.0: smart deinterlacing (idet), auto IVTC, frame repair (pixel spots and whole damaged
    /// frames), temporal deflicker, chroma shift repair, film gate stabilisation, grain reconstruction, duplicate frame
    /// repair, AI deblur, temporal consistency, scene adaptive restoration, face tracking restoration.
    public class RestoreSettings
    {
        public bool Enabled;
        public string Source = "auto";      // auto, vhs, dvd, super8, film, anime, phone, compressed, custom
        public int Strength = 1;            // 0 light, 1 balanced, 2 strong
        public bool Dust, Deblock, Deflicker, Vhs, Faces, Colorize, Repair, ChromaAb, Moire, Stabilize, Deband, Denoise, Color, Interp;
        public int FaceModel;               // 0 CodeFormer, 1 GFPGAN
        public int InterpEngine;            // 4.2: 0 RIFE, 1 FILM, 2 GMFSS Fortuna
        public int Grain;                   // 0 off, 1 preserve (lighter clean-up), 2 add fine grain, 3 add 35 mm grain, 4 (2.0) rebuild the measured grain
        // 4.2 Restoration Studio 2.0
        public bool Ivtc = true;            // telecine sources (3:2 pull-down) get back their film frames instead of being deinterlaced
        public bool ChromaShift, FilmGate, Dupes, Deblur, Consistency, SceneAdapt, FaceTrack;
        [NonSerialized] public RestoreScan Scan;     // measured on each file (not a setting)
        [NonSerialized] public string FieldType;     // smart deinterlacing result for the file
        public bool AutoDeint = true;       // deinterlace interlaced sources (QTGMC when installed, else bwdif)

        public RestoreSettings Clone() { return (RestoreSettings)MemberwiseClone(); }

        public bool AnyFfmpeg { get { return Dust || Deblock || Deflicker || Vhs || Repair || ChromaAb || Moire || Stabilize || Deband || Denoise || Color || Grain >= 2 || ChromaShift || FilmGate || Dupes || SceneAdapt; } }
        public bool AnyAi { get { return Faces || Colorize || Deblur || Consistency; } }
        /// measurements needed before the chain is built
        public bool NeedsScan { get { return Repair || Dupes || SceneAdapt || ChromaShift || Grain == 4; } }
        public bool Any { get { return AnyFfmpeg || AnyAi || Interp; } }

        public string Summary()
        {
            var l = new List<string>();
            if (Repair) l.Add("damaged frames"); if (Dust) l.Add("dust / scratches"); if (Deblock) l.Add("compression artefacts");
            if (Vhs) l.Add("VHS defects"); if (Deflicker) l.Add("deflicker"); if (Denoise) l.Add("noise"); if (Moire) l.Add("moiré");
            if (ChromaAb) l.Add("chromatic aberration"); if (Stabilize) l.Add("stabilisation"); if (Color) l.Add("colour correction");
            if (Deband) l.Add("banding"); if (Colorize) l.Add("colorization"); if (Faces) l.Add((FaceModel == 0 ? "faces (CodeFormer" : "faces (GFPGAN") + (FaceTrack ? ", tracked)" : ")"));
            if (ChromaShift) l.Add("chroma shift"); if (FilmGate) l.Add("film gate weave"); if (Dupes) l.Add("duplicate frames"); if (Deblur) l.Add("AI deblur");
            if (Consistency) l.Add("temporal consistency"); if (SceneAdapt) l.Add("scene adaptive"); if (Grain == 4) l.Add("grain rebuilt");
            if (Grain == 1) l.Add("grain preserved"); if (Grain == 2) l.Add("fine grain"); if (Grain == 3) l.Add("35 mm grain"); if (Interp) l.Add(AiInterp.Names[Math.Max(0, Math.Min(2, InterpEngine))] + " ×2");
            return l.Count == 0 ? "nothing selected" : string.Join(", ", l.ToArray());
        }
    }

    public static class Restoration
    {
        public static readonly string[] SourceKeys = { "auto", "vhs", "dvd", "super8", "film", "anime", "phone", "compressed", "custom" };
        public static readonly string[] SourceNames = { "Automatic (Forge AutoPilot analysis)", "VHS / analogue tape", "DVD", "Super 8 / 8 mm film", "Old film (16 / 35 mm)", "Anime / cartoon", "Smartphone video", "Heavily compressed video", "Custom" };

        /// The treatments of a source type (the user can change them afterwards).
        public static void ApplyPreset(RestoreSettings r, string src)
        {
            r.Source = src;
            if (src == "custom" || src == "auto") return;
            r.Dust = r.Deblock = r.Deflicker = r.Vhs = r.Faces = r.Colorize = r.Repair = r.ChromaAb = r.Moire = r.Stabilize = r.Deband = r.Denoise = r.Color = r.Interp = false;
            r.Grain = 0; r.AutoDeint = true;
            r.ChromaShift = r.FilmGate = r.Dupes = r.Deblur = r.Consistency = r.SceneAdapt = r.FaceTrack = false; r.Ivtc = true;
            switch (src)
            {
                case "vhs": r.Vhs = true; r.Denoise = true; r.Deflicker = true; r.Color = true; r.Repair = true; r.ChromaShift = true; r.Dupes = true; r.SceneAdapt = true; break;
                case "dvd": r.Deblock = true; r.Denoise = true; r.Deband = true; r.Dupes = true; break;
                case "super8": r.Dust = true; r.Deflicker = true; r.FilmGate = true; r.Color = true; r.Repair = true; r.Grain = 4; r.SceneAdapt = true; break;
                case "film": r.Dust = true; r.Repair = true; r.Deflicker = true; r.FilmGate = true; r.Denoise = true; r.Grain = 4; r.SceneAdapt = true; break;
                case "anime": r.Deblock = true; r.Deband = true; r.Denoise = true; r.AutoDeint = true; r.Dupes = true; break;
                case "phone": r.Stabilize = true; r.Denoise = true; r.Deband = true; break;
                case "compressed": r.Deblock = true; r.Deband = true; r.Denoise = true; r.Moire = true; break;
            }
        }

        static string F(double v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }

        /// Spot removal (dust, scratches, drop-outs): a pixel is replaced by the median of the previous / current / next
        /// frames only when it differs strongly from that median (threshold t) while the previous and next frames agree
        /// with each other (threshold t2) — moving detail is left untouched. label: unique prefix for the graph pads.
        static string TemporalSpot(string l, int t, int t2)
        {
            return "format=yuv420p,split=4[" + l + "c][" + l + "m0][" + l + "p0][" + l + "n0];" +
                   "[" + l + "m0]tmedian=radius=1[" + l + "m];[" + l + "m]split[" + l + "m1][" + l + "m2];" +
                   "[" + l + "p0]tpad=start=1:start_mode=clone[" + l + "p];" +
                   "[" + l + "n0]trim=start_frame=1,setpts=PTS-STARTPTS,tpad=stop=1:stop_mode=clone[" + l + "n];" +
                   "[" + l + "p][" + l + "n]blend=all_expr='abs(A-B)'[" + l + "d1];" +
                   "[" + l + "c]split[" + l + "c1][" + l + "c2];" +
                   "[" + l + "c1][" + l + "m1]blend=all_expr='abs(A-B)'[" + l + "d2];" +
                   "[" + l + "d2][" + l + "d1]blend=all_expr='if(gt(A," + t + ")*lt(B," + t2 + "),255,0)'[" + l + "k];" +
                   "[" + l + "c2][" + l + "m2][" + l + "k]maskedmerge";
        }

        /// Clean-up chain applied before upscaling / AI (null = nothing). trf = vidstab transforms, prefix = filter
        /// already applied before (bwdif), job = the file it runs on (its size).
        public static string PreChain(Job job, ConvSettings s, string trf)
        {
            var r = s.Restore;
            if (r == null || !r.Enabled) return null;
            int k = Math.Max(0, Math.Min(2, r.Strength));
            bool keepGrain = r.Grain == 1;
            var c = new List<string>();
            var scan = r.Scan;
            // 2.0 frame repair, whole frames: a damaged frame (found by the content scan) is replaced by the mean of the
            // frames before and after it (the damaged frame itself has no weight)
            if (r.Repair && scan != null && scan.Damaged.Count > 0)
                c.Add("split=3[fra][frb][frc];[frb]tpad=start=1:start_mode=clone[frp];[frc]trim=start_frame=1,setpts=PTS-STARTPTS,tpad=stop=1:stop_mode=clone[frn];" +
                      "[frp][frn]blend=all_expr='(A+B)/2'[frm];[fra][frm]blend=all_expr='B':enable='" + string.Join("+", scan.Damaged.Select(n => "eq(n," + n + ")").ToArray()) + "'");
            // 2.0 smart deinterlacing / auto IVTC (the field structure was measured by Prepare)
            if (r.FieldType == "telecine" && r.Ivtc) c.Add("fieldmatch=order=auto:combmatch=full,bwdif=mode=send_frame:deint=interlaced,decimate");
            else if (r.FieldType == "mixed" && r.AutoDeint) c.Add("bwdif=mode=send_frame:parity=auto:deint=interlaced");
            if (r.Repair) c.Add(TemporalSpot("rp", new[] { 40, 30, 22 }[k], new[] { 10, 14, 18 }[k]));
            if (r.Dust) c.Add(TemporalSpot("ds", new[] { 30, 22, 15 }[k], new[] { 8, 12, 16 }[k]));
            // 2.0 duplicate frame repair: isolated repeated frames are dropped and rebuilt by motion interpolation
            if (r.Dupes && scan != null && scan.Duplicates >= 3 && r.FieldType != "telecine" && job.FpsNum > 0 && job.FpsDen > 0)
                c.Add("mpdecimate=max=1:hi=" + (64 * 3) + ":lo=" + (64 * 2) + ":frac=0.25,minterpolate=fps=" + job.FpsNum + "/" + job.FpsDen + ":mi_mode=mci:mc_mode=aobmc:me_mode=bidir:vsbmc=1:scd=fdiff");
            // 2.0 chroma shift repair: the measured shift of the colour planes is undone
            if (r.ChromaShift && scan != null && scan.ChromaMeasured && (scan.CbX != 0 || scan.CbY != 0 || scan.CrX != 0 || scan.CrY != 0))
                c.Add("format=yuv444p,chromashift=cbh=" + (-scan.CbX) + ":cbv=" + (-scan.CbY) + ":crh=" + (-scan.CrX) + ":crv=" + (-scan.CrY) + ":edge=smear");
            // 2.0 scene adaptive restoration: exposure, saturation (and denoise strength) set for each scene
            string sceneCmd = null;
            if (r.SceneAdapt && scan != null && scan.SceneStart.Count > 0) sceneCmd = SceneCommands(scan, r, k);
            if (sceneCmd != null) c.Add("sendcmd=f='" + FilterPath(sceneCmd) + "'");
            if (r.Vhs)
            {
                int rows = Math.Max(4, (int)Math.Round((job.Height > 0 ? job.Height : 576) * 0.012)); rows += rows % 2;
                c.Add("fillborders=bottom=" + rows + ":mode=smear");             // head-switching noise at the bottom of the picture
                c.Add("hqdn3d=0:" + F(new[] { 4, 7, 10 }[k]) + ":0:" + F(new[] { 6, 9, 12 }[k]));   // chroma noise and colour bleeding
                c.Add("chromashift=cbh=" + (k == 2 ? -2 : -1) + ":crh=" + (k == 2 ? -2 : -1));        // VHS chroma lags the luma to the right
            }
            if (r.Deblock)
            {
                c.Add("deblock=filter=" + (k == 0 ? "weak" : "strong") + ":block=8");
                if (k == 2) c.Add("fspp=quality=4:qp=6");
            }
            if (r.Deflicker) c.Add("deflicker=size=" + new[] { 5, 7, 11 }[k] + ":mode=pm");      // 2.0 temporal deflicker: longer window
            if (r.Stabilize || r.FilmGate)
            {
                bool gate = r.FilmGate && !r.Stabilize;     // film gate weave: fast small translations only, the camera moves are kept
                if (!string.IsNullOrEmpty(trf) && File.Exists(trf))
                    c.Add("vidstabtransform=input='" + trf.Replace("\\", "/").Replace(":", "\\:").Replace("'", "") + "':smoothing=" + (gate ? new[] { 3, 5, 7 }[k] : new[] { 10, 20, 30 }[k]) +
                          (gate ? ":maxangle=0:relative=1:optzoom=1:zoomspeed=0.1" : ":optzoom=1:zoomspeed=0.25") + ":interpol=bicubic");
                else c.Add(gate ? "deshake=rx=16:ry=16:edge=mirror:blocksize=16" : "deshake=rx=32:ry=32:edge=mirror");
            }
            if (r.Denoise)
            {
                double ls = new[] { 2.0, 3.5, 5.5 }[k], lt = new[] { 3.0, 5.0, 8.0 }[k];
                if (keepGrain) { ls *= 0.5; lt *= 0.55; }
                c.Add((sceneCmd != null ? "hqdn3d@sa=" : "hqdn3d=") + F(ls) + ":" + F(ls * 0.8) + ":" + F(lt) + ":" + F(lt * 0.8));
            }
            if (r.Moire) c.Add("fftdnoiz=sigma=" + new[] { 3, 5, 8 }[k] + ":amount=0.9");
            if (r.ChromaAb && job.Width > 16 && job.Height > 16)
            {
                // lateral chromatic aberration: red channel slightly reduced, blue slightly enlarged, both around the centre
                double d = new[] { 0.0008, 0.0015, 0.003 }[k];
                int W = job.Width, H = job.Height;
                Func<double, string> fit = f =>
                {
                    int w2 = (int)Math.Round(W * f), h2 = (int)Math.Round(H * f);
                    if (w2 == W && h2 == H) return "null";
                    return f > 1 ? "scale=" + w2 + ":" + h2 + ":flags=bicubic,crop=" + W + ":" + H + ",setsar=1"
                                 : "scale=" + w2 + ":" + h2 + ":flags=bicubic,pad=" + W + ":" + H + ":(ow-iw)/2:(oh-ih)/2,setsar=1";
                };
                c.Add("format=gbrp,setsar=1,extractplanes=g+b+r[cag][cab][car];[cab]" + fit(1 + d) + "[cab2];[car]" + fit(1 - d) + "[car2];[cag][cab2][car2]mergeplanes=0x102000:gbrp");
            }
            if (r.Color) c.Add("split[cca][ccb];[ccb]grayworld[ccg];[cca][ccg]blend=all_mode=normal:all_opacity=" + F(new[] { 0.3, 0.45, 0.65 }[k]) + ",normalize=blackpt=black:whitept=white:smoothing=" + new[] { 60, 40, 25 }[k] + ":strength=" + F(new[] { 0.15, 0.25, 0.4 }[k]));
            if (sceneCmd != null) c.Add("eq@sa=brightness=0:saturation=1");
            if (r.Deband) c.Add("deband=1thr=" + F(new[] { 0.012, 0.02, 0.03 }[k]) + ":2thr=" + F(new[] { 0.012, 0.02, 0.03 }[k]) + ":3thr=" + F(new[] { 0.012, 0.02, 0.03 }[k]) + ":4thr=" + F(new[] { 0.012, 0.02, 0.03 }[k]) + ":range=16:blur=1");
            return c.Count == 0 ? null : string.Join(",", c.ToArray());
        }

        /// Grain added at the very end (after upscaling), null = none.
        public static string PostChain(ConvSettings s)
        {
            var r = s.Restore;
            if (r == null || !r.Enabled) return null;
            if (r.Grain == 2) return "noise=c0s=" + new[] { 3, 5, 7 }[Math.Max(0, Math.Min(2, r.Strength))] + ":c0f=t+u";
            if (r.Grain == 3) return "noise=c0s=" + new[] { 7, 10, 14 }[Math.Max(0, Math.Min(2, r.Strength))] + ":c0f=t+u:c1s=2:c1f=t+u:c2s=2:c2f=t+u";
            if (r.Grain == 4)
            {
                // 2.0 grain reconstruction: grain of the measured strength, slightly clumped (film grain is larger than a
                // pixel), mixed in overlay so it is strongest in the mid-tones, like real film
                double g = r.Scan != null && r.Scan.Grain > 0 ? r.Scan.Grain : 2.5;
                int amp = Math.Max(2, Math.Min(40, (int)Math.Round(g * 3.0)));
                return "format=yuv444p,split[grA][grB];[grB]lutyuv=y=128:u=128:v=128,noise=c0s=" + amp + ":c0f=t,gblur=sigma=0.6:planes=1[grN];" +
                       "[grA][grN]blend=c0_mode=overlay:c1_mode=normal:c2_mode=normal";
            }
            return null;
        }

        static string Q(string x) { return "\"" + x + "\""; }

        public static string TrimArgs(ConvSettings s) { return Trim(s); }

        static string Trim(ConvSettings s)
        {
            string t = "";
            if (s.TrimStart > 0) t += "-ss " + F(s.TrimStart) + " ";
            if (s.TrimEnd > 0 && s.TrimEnd > s.TrimStart) t += "-to " + F(s.TrimEnd) + " ";
            return t;
        }

        public static string TempDir { get { string d = Path.Combine(Path.GetTempPath(), "FFmpegForge", "restore"); Directory.CreateDirectory(d); return d; } }

        public static string FilterPath(string p) { return p.Replace("\\", "/").Replace(":", "\\:").Replace("'", ""); }

        /// 2.0 scene adaptive restoration: one sendcmd line per scene; brightness and saturation are moved part of the way
        /// towards the median of the video (gentle, never a full normalisation), dark scenes get a stronger denoise.
        static string SceneCommands(RestoreScan sc, RestoreSettings r, int k)
        {
            double part = new[] { 0.3, 0.5, 0.7 }[k];
            var sb = new StringBuilder();
            double ls = new[] { 2.0, 3.5, 5.5 }[k], lt = new[] { 3.0, 5.0, 8.0 }[k];
            if (r.Grain == 1) { ls *= 0.5; lt *= 0.55; }
            for (int i = 0; i < sc.SceneStart.Count; i++)
            {
                double y = sc.SceneY[i], s = sc.SceneSat[i];
                double b = Math.Max(-0.06, Math.Min(0.06, (sc.MedianY - y) / 255.0 * part));
                double sat = s > 2 && sc.MedianSat > 2 ? Math.Max(0.85, Math.Min(1.2, 1 + (sc.MedianSat / s - 1) * part)) : 1;
                sb.Append(F(sc.SceneStart[i])).Append(" [enter] eq@sa brightness ").Append(F(b)).Append(", [enter] eq@sa saturation ").Append(F(sat));
                if (r.Denoise)
                {
                    double dark = sc.MedianY > 1 ? Math.Max(0, Math.Min(1, 1 - y / sc.MedianY)) : 0;
                    double m = 1 + 0.6 * dark;
                    sb.Append(", [enter] hqdn3d@sa luma_spatial ").Append(F(ls * m)).Append(", [enter] hqdn3d@sa luma_tmp ").Append(F(lt * m));
                }
                sb.Append(";\n");
            }
            string f = Path.Combine(TempDir, "scenes_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".cmd");
            File.WriteAllText(f, sb.ToString(), new UTF8Encoding(false));
            return f;
        }

        /// First pass of the smart stabilisation (libvidstab): measures the camera motion into a .trf file.
        public static string DetectStab(Job job, ConvSettings s, string prefix, Func<bool> cancel, Action<double> progress, out string error)
        {
            error = null;
            string trf = Path.Combine(TempDir, "stab_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".trf");
            int k = s.Restore != null ? Math.Max(0, Math.Min(2, s.Restore.Strength)) : 1;
            bool gate = s.Restore != null && s.Restore.FilmGate && !s.Restore.Stabilize;
            string vf = (string.IsNullOrEmpty(prefix) ? "" : prefix + ",") + "vidstabdetect=shakiness=" + (gate ? 10 : new[] { 4, 6, 8 }[k]) + ":accuracy=" + (gate ? 15 : 12) + (gate ? ":stepsize=4" : "") + ":result='" + trf.Replace("\\", "/").Replace(":", "\\:") + "'";
            string args = "-hide_banner -nostdin -y -loglevel error -progress pipe:1 -nostats " + Trim(s) + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -vf " + Q(vf) + " -f null -";
            double dur = job.Duration;
            if (s.TrimEnd > 0) dur = Math.Min(dur > 0 ? dur : s.TrimEnd, s.TrimEnd);
            if (s.TrimStart > 0) dur -= s.TrimStart;
            string err;
            int code = Runner.Run(args, Math.Max(0.1, dur), p => { if (progress != null) progress(p); }, l => { }, cancel, out err);
            if (code != 0 || !File.Exists(trf)) { error = (err ?? "").Trim(); return null; }
            return trf;
        }

        /// Clean-up pass written to a lossless intermediate (used when AI engines or RIFE come after it).
        public static string RunPreStage(Job job, ConvSettings s, string chain, Func<bool> cancel, Action<double> progress, out string error)
        {
            error = null;
            string outp = Path.Combine(TempDir, "restore_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mkv");
            string args = "-hide_banner -nostdin -y -loglevel error -progress pipe:1 -nostats " + Trim(s) + "-i " + Q(job.Path) +
                          " -map 0:v:0 -map 0:a? -vf " + Q(chain) + " -c:v ffv1 -level 3 -g 1 -slices 16 -c:a pcm_s24le -sn " + Q(outp);
            double dur = job.Duration;
            if (s.TrimEnd > 0) dur = Math.Min(dur > 0 ? dur : s.TrimEnd, s.TrimEnd);
            if (s.TrimStart > 0) dur -= s.TrimStart;
            int code = Runner.Run(args, Math.Max(0.1, dur), p => { if (progress != null) progress(p); }, l => { }, cancel, out error);
            if (code != 0 || !File.Exists(outp)) { try { File.Delete(outp); } catch { } if (string.IsNullOrWhiteSpace(error)) error = "FFmpeg stopped with code " + code + "."; return null; }
            return outp;
        }

        /// Per-file preparation: deinterlacing of interlaced sources and the AI treatments (faces, colorization)
        /// through the Python / ONNX AI engine. Returns the settings to use (a copy when something changed).
        public static ConvSettings Prepare(Job job, ConvSettings s, Action<string> log)
        {
            var r = s.Restore;
            if (r == null || !r.Enabled || s.Format.Kind != MediaKind.Video || job.Kind != MediaKind.Video) return s;
            var o = s.Clone();
            o.Restore = r = r.Clone();
            bool interlaced = !string.IsNullOrEmpty(job.FieldOrder) && job.FieldOrder != "progressive" && job.FieldOrder != "unknown";
            // 2.0 smart deinterlacing: the fields themselves are measured (idet), the container flag is only a fallback
            r.FieldType = null;
            if ((r.AutoDeint || r.Ivtc) && o.Deint == 0)
            {
                string detail;
                string ft = RestoreScan.ScanField(job, null, out detail);
                if (ft == "unknown") ft = interlaced ? (job.FieldOrder.StartsWith("b") ? "interlaced-bff" : "interlaced-tff") : "progressive";
                r.FieldType = ft;
                string what = ft == "telecine" ? (r.Ivtc ? "telecine (3:2 pull-down) — auto IVTC: the film frames are recovered (23.976 fps)" : (r.AutoDeint ? "telecine — deinterlaced (auto IVTC is off)" : "telecine — left as it is"))
                            : ft.StartsWith("interlaced") ? (r.AutoDeint ? "interlaced (" + (ft.EndsWith("bff") ? "bottom" : "top") + " field first) — deinterlacing on (QTGMC when installed, otherwise bwdif)" : "interlaced — left as it is (smart deinterlacing off)")
                            : ft == "mixed" ? (r.AutoDeint ? "partly interlaced — only the interlaced frames are deinterlaced" : "partly interlaced — left as it is")
                            : "progressive — no deinterlacing" + (interlaced ? " (the file says " + job.FieldOrder + ", the picture is progressive)" : "");
                if (log != null) log("Restoration 2.0, smart deinterlacing: " + what + (detail.Length > 0 ? "  [" + detail + "]" : ""));
                if (r.AutoDeint && (ft.StartsWith("interlaced") || (ft == "telecine" && !r.Ivtc))) o.Deint = 1;
            }
            if (r.AnyAi)
            {
                string err;
                string script = AiExtras.WriteRestoreScript(r.Colorize, r.Faces ? (r.FaceModel == 0 ? "codeformer" : "gfpgan") : null, r.Deblur, r.Faces && r.FaceTrack, r.Consistency ? new[] { 0.4, 0.6, 0.8 }[Math.Max(0, Math.Min(2, r.Strength))] : 0, out err);
                if (script == null) { if (log != null) log("Restoration: " + err); }
                else
                {
                    if (o.CaiEnabled && o.CaiModel != script && log != null) log("Restoration: the AI treatments use the Python / ONNX AI engine for this export (your own model is not applied).");
                    o.CaiEnabled = true; o.CaiModel = script; o.CaiKeep = true; o.CaiGpu = true; o.CaiTile = 0;
                }
            }
            return o;
        }
    }

    /// 4.1: RIFE frame interpolation ×2 (rife-ncnn-vulkan by nihui, MIT; runs on any Vulkan GPU).
    public static class RifeEngine
    {
        public const string Url = "https://github.com/nihui/rife-ncnn-vulkan/releases/download/20221029/rife-ncnn-vulkan-20221029-windows.zip";
        public const string Model = "rife-v4.6";

        public static string Root
        {
            get
            {
                if (AppPaths.Portable) return Path.Combine(AppPaths.AppDir, "RIFE");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FFmpegForge", "RIFE");
            }
        }

        public static string Exe
        {
            get
            {
                try
                {
                    if (!Directory.Exists(Root)) return null;
                    foreach (var f in Directory.GetFiles(Root, AppPaths.IsWindows ? "rife-ncnn-vulkan.exe" : "rife-ncnn-vulkan", SearchOption.AllDirectories)) return f;
                }
                catch { }
                return null;
            }
        }

        public static bool Ready { get { string e = Exe; return e != null && Directory.Exists(Path.Combine(Path.GetDirectoryName(e), Model)); } }

        static string Q(string x) { return "\"" + x + "\""; }

        /// Video → PNG frames → RIFE ×2 → lossless intermediate at twice the frame rate (sound kept).
        /// 4.2: FILM and GMFSS take the same path, with forge_interp.py (AI runtime) in place of rife-ncnn-vulkan.
        public static string Run(Job job, ConvSettings s, Func<bool> cancel, Action<double> progress, Action<string> log, out double fps, out string error)
        {
            error = null; fps = 0;
            if (!Ready) { error = "RIFE is not installed: open AI Models and install RIFE."; return null; }
            double srcFps = job.FpsNum > 0 && job.FpsDen > 0 ? (double)job.FpsNum / job.FpsDen : 25;
            string dir = Path.Combine(Restoration.TempDir, "rife_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string inDir = Path.Combine(dir, "in"), outDir = Path.Combine(dir, "out");
            Directory.CreateDirectory(inDir); Directory.CreateDirectory(outDir);
            try
            {
                string t = "";
                if (s.TrimStart > 0) t += "-ss " + s.TrimStart.ToString(CultureInfo.InvariantCulture) + " ";
                if (s.TrimEnd > 0 && s.TrimEnd > s.TrimStart) t += "-to " + s.TrimEnd.ToString(CultureInfo.InvariantCulture) + " ";
                double dur = job.Duration > 0 ? job.Duration : 1;
                string err;
                int code = Runner.Run("-hide_banner -nostdin -y -loglevel error -progress pipe:1 -nostats " + t + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -vsync passthrough -pix_fmt rgb24 " + Q(Path.Combine(inDir, "%08d.png")),
                                      dur, p => progress(0.2 * p), l => { }, cancel, out err);
                int n = Directory.GetFiles(inDir, "*.png").Length;
                if (code != 0 || n == 0) { error = "RIFE: the frames could not be extracted. " + (err ?? ""); return null; }
                if (log != null) log("RIFE " + Model + ": " + n + " frames → " + (n * 2) + " (×2)");
                var psi = new ProcessStartInfo(Exe, "-i " + Q(inDir) + " -o " + Q(outDir) + " -m " + Model + " -n " + (n * 2) + " -f %08d.png")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = Path.GetDirectoryName(Exe) };
                var errSb = new StringBuilder();
                using (var p = Process.Start(psi))
                {
                    p.ErrorDataReceived += (o, e) => { if (e.Data != null) lock (errSb) { if (errSb.Length < 8000) errSb.AppendLine(e.Data); } };
                    p.OutputDataReceived += (o, e) => { };
                    p.BeginErrorReadLine(); p.BeginOutputReadLine();
                    while (!p.WaitForExit(1000))
                    {
                        if (cancel()) { try { p.Kill(); } catch { } return null; }
                        int m = 0; try { m = Directory.GetFiles(outDir, "*.png").Length; } catch { }
                        progress(0.2 + 0.6 * Math.Min(1.0, m / (2.0 * n)));
                    }
                    if (p.ExitCode != 0) { error = "RIFE failed (it needs a Vulkan GPU driver).\n" + errSb.ToString().Trim(); return null; }
                }
                int outN = Directory.GetFiles(outDir, "*.png").Length;
                if (outN == 0) { error = "RIFE wrote no frame.\n" + errSb.ToString().Trim(); return null; }
                fps = srcFps * outN / n;
                string rate = job.FpsNum > 0 && job.FpsDen > 0 && outN == 2 * n ? (job.FpsNum * 2) + "/" + job.FpsDen : fps.ToString("0.###", CultureInfo.InvariantCulture);
                string outp = Path.Combine(Restoration.TempDir, "rife_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mkv");
                code = Runner.Run("-hide_banner -nostdin -y -loglevel error -progress pipe:1 -nostats -framerate " + rate + " -i " + Q(Path.Combine(outDir, "%08d.png")) + " " + t + "-i " + Q(job.Path) +
                                  " -map 0:v:0 -map 1:a? -c:v ffv1 -level 3 -g 1 -slices 16 -pix_fmt yuv444p -c:a pcm_s24le -shortest " + Q(outp),
                                  dur, p => progress(0.8 + 0.2 * p), l => { }, cancel, out err);
                if (code != 0 || !File.Exists(outp)) { error = "RIFE: the interpolated video could not be written. " + (err ?? ""); return null; }
                return outp;
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }

    /// 4.2: frame interpolation ×2 engines of Restoration > Interpolation.
    public static class AiInterp
    {
        public static readonly string[] Names = { "RIFE", "FILM", "GMFSS" };
        public static readonly string[] Labels = { "RIFE v4.6 (fast, any Vulkan GPU)", "FILM (large motion, natural footage)", "GMFSS Fortuna (anime and cartoons)" };

        public static bool Ready(int engine)
        {
            switch (engine)
            {
                case 1: return AiExtras.Film && AiDenoise.Python != null;
                case 2: return AiExtras.Gmfss;
                default: return RifeEngine.Ready;
            }
        }

        public static string Run(int engine, Job job, ConvSettings s, Func<bool> cancel, Action<double> progress, Action<string> log, out double fps, out string error)
        {
            if (engine <= 0) return RifeEngine.Run(job, s, cancel, progress, log, out fps, out error);
            error = null; fps = 0;
            string name = Names[Math.Min(2, engine)];
            if (!Ready(engine)) { error = name + " is not installed: open AI Models and install " + (engine == 1 ? "FILM" : "GMFSS Fortuna") + "."; return null; }
            AiDenoise.SyncScripts();
            double srcFps = job.FpsNum > 0 && job.FpsDen > 0 ? (double)job.FpsNum / job.FpsDen : 25;
            string dir = Path.Combine(Restoration.TempDir, "interp_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string inDir = Path.Combine(dir, "in"), outDir = Path.Combine(dir, "out");
            Directory.CreateDirectory(inDir); Directory.CreateDirectory(outDir);
            try
            {
                string t = "";
                if (s.TrimStart > 0) t += "-ss " + s.TrimStart.ToString(CultureInfo.InvariantCulture) + " ";
                if (s.TrimEnd > 0 && s.TrimEnd > s.TrimStart) t += "-to " + s.TrimEnd.ToString(CultureInfo.InvariantCulture) + " ";
                double dur = job.Duration > 0 ? job.Duration : 1;
                string err;
                int code = Runner.Run("-hide_banner -nostdin -y -loglevel error -progress pipe:1 -nostats " + t + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -vsync passthrough -pix_fmt rgb24 -start_number 1 " + Q(Path.Combine(inDir, "%08d.png")),
                                      dur, p => progress(0.15 * p), l => { }, cancel, out err);
                int n = Directory.GetFiles(inDir, "*.png").Length;
                if (code != 0 || n == 0) { error = name + ": the frames could not be extracted. " + (err ?? ""); return null; }
                if (log != null) log(name + ": " + n + " frames → " + (n * 2) + " (×2)");
                string script = Path.Combine(AiDenoise.Root, "forge_interp.py");
                string a = "-u " + Q(script) + " -i " + Q(inDir) + " -o " + Q(outDir) + " -model " + (engine == 1 ? "film -weights " + Q(AiExtras.FilmFile) : "gmfss") + " -device cuda";
                var tail = new List<string>();
                code = Runner.Run(AiDenoise.Python, a, 0, p => { }, l =>
                {
                    if (l.StartsWith("PROGRESS ")) { double v; if (double.TryParse(l.Substring(9), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) progress(0.15 + 0.65 * v); return; }
                    lock (tail) { tail.Add(l); if (tail.Count > 8) tail.RemoveAt(0); }
                    if (log != null && l.StartsWith("ForgeInterp ")) log(l.Substring(12));
                }, cancel, out err);
                if (cancel()) return null;
                int outN = Directory.GetFiles(outDir, "*.png").Length;
                if (code != 0 || outN == 0) { lock (tail) error = name + " failed: " + string.Join(" | ", tail.ToArray()); return null; }
                fps = srcFps * outN / n;
                string rate = job.FpsNum > 0 && job.FpsDen > 0 && outN == 2 * n ? (job.FpsNum * 2) + "/" + job.FpsDen : fps.ToString("0.###", CultureInfo.InvariantCulture);
                string outp = Path.Combine(Restoration.TempDir, "interp_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mkv");
                code = Runner.Run("-hide_banner -nostdin -y -loglevel error -progress pipe:1 -nostats -framerate " + rate + " -i " + Q(Path.Combine(outDir, "%08d.png")) + " " + t + "-i " + Q(job.Path) +
                                  " -map 0:v:0 -map 1:a? -c:v ffv1 -level 3 -g 1 -slices 16 -pix_fmt yuv444p -c:a pcm_s24le -shortest " + Q(outp),
                                  dur, p => progress(0.8 + 0.2 * p), l => { }, cancel, out err);
                if (code != 0 || !File.Exists(outp)) { error = name + ": the interpolated video could not be written. " + (err ?? ""); return null; }
                return outp;
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        static string Q(string x) { return "\"" + x + "\""; }
    }
}
