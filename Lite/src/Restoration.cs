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
    public class RestoreSettings
    {
        public bool Enabled;
        public string Source = "auto";      // auto, vhs, dvd, super8, film, anime, phone, compressed, custom
        public int Strength = 1;            // 0 light, 1 balanced, 2 strong
        public bool Dust, Deblock, Deflicker, Vhs, Repair, ChromaAb, Moire, Stabilize, Deband, Denoise, Color;
        public int Grain;                   // 0 off, 1 preserve (lighter clean-up), 2 add fine grain, 3 add 35 mm grain
        public bool AutoDeint = true;       // deinterlace interlaced sources (QTGMC when installed, else bwdif)

        public RestoreSettings Clone() { return (RestoreSettings)MemberwiseClone(); }

        public bool AnyFfmpeg { get { return Dust || Deblock || Deflicker || Vhs || Repair || ChromaAb || Moire || Stabilize || Deband || Denoise || Color || Grain >= 2; } }
        public bool Any { get { return AnyFfmpeg; } }

        public string Summary()
        {
            var l = new List<string>();
            if (Repair) l.Add("damaged frames"); if (Dust) l.Add("dust / scratches"); if (Deblock) l.Add("compression artefacts");
            if (Vhs) l.Add("VHS defects"); if (Deflicker) l.Add("deflicker"); if (Denoise) l.Add("noise"); if (Moire) l.Add("moiré");
            if (ChromaAb) l.Add("chromatic aberration"); if (Stabilize) l.Add("stabilisation"); if (Color) l.Add("colour correction");
            if (Deband) l.Add("banding");
            if (Grain == 1) l.Add("grain preserved"); if (Grain == 2) l.Add("fine grain"); if (Grain == 3) l.Add("35 mm grain");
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
            r.Dust = r.Deblock = r.Deflicker = r.Vhs = r.Repair = r.ChromaAb = r.Moire = r.Stabilize = r.Deband = r.Denoise = r.Color = false;
            r.Grain = 0; r.AutoDeint = true;
            switch (src)
            {
                case "vhs": r.Vhs = true; r.Denoise = true; r.Deflicker = true; r.Color = true; r.Repair = true; break;
                case "dvd": r.Deblock = true; r.Denoise = true; r.Deband = true; break;
                case "super8": r.Dust = true; r.Deflicker = true; r.Stabilize = true; r.Color = true; r.Repair = true; r.Grain = 1; break;
                case "film": r.Dust = true; r.Repair = true; r.Deflicker = true; r.Stabilize = true; r.Denoise = true; r.Grain = 1; break;
                case "anime": r.Deblock = true; r.Deband = true; r.Denoise = true; r.AutoDeint = true; break;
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
                   "[" + l + "p][" + l + "n]blend=all_expr='abs(A-B)':shortest=1[" + l + "d1];" +
                   "[" + l + "c]split[" + l + "c1][" + l + "c2];" +
                   "[" + l + "c1][" + l + "m1]blend=all_expr='abs(A-B)':shortest=1[" + l + "d2];" +
                   "[" + l + "d2][" + l + "d1]blend=all_expr='if(gt(A," + t + ")*lt(B," + t2 + "),255,0)':shortest=1[" + l + "k];" +
                   "[" + l + "c2][" + l + "m2][" + l + "k]maskedmerge";
        }

        /// Clean-up chain applied before upscaling (null = nothing). trf = vidstab transforms, prefix = filter
        /// already applied before (bwdif), job = the file it runs on (its size).
        public static string PreChain(Job job, ConvSettings s, string trf)
        {
            var r = s.Restore;
            if (r == null || !r.Enabled) return null;
            int k = Math.Max(0, Math.Min(2, r.Strength));
            bool keepGrain = r.Grain == 1;
            var c = new List<string>();
            if (r.Repair) c.Add(TemporalSpot("rp", new[] { 40, 30, 22 }[k], new[] { 10, 14, 18 }[k]));
            if (r.Dust) c.Add(TemporalSpot("ds", new[] { 30, 22, 15 }[k], new[] { 8, 12, 16 }[k]));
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
            if (r.Deflicker) c.Add("deflicker=size=" + new[] { 3, 5, 9 }[k] + ":mode=pm");
            if (r.Stabilize)
            {
                if (!string.IsNullOrEmpty(trf) && !File.Exists(trf))throw new InvalidOperationException("Motion transform file is missing.");
                if (!string.IsNullOrEmpty(trf))
                    c.Add("vidstabtransform=input='" + trf.Replace("\\", "/").Replace(":", "\\:").Replace("'", "") + "':smoothing=" + new[] { 10, 20, 30 }[k] + ":optzoom=1:zoomspeed=0.25:interpol=bicubic");
                else c.Add("deshake=rx=32:ry=32:edge=mirror");
            }
            if (r.Denoise)
            {
                double ls = new[] { 2.0, 3.5, 5.5 }[k], lt = new[] { 3.0, 5.0, 8.0 }[k];
                if (keepGrain) { ls *= 0.5; lt *= 0.55; }
                c.Add("hqdn3d=" + F(ls) + ":" + F(ls * 0.8) + ":" + F(lt) + ":" + F(lt * 0.8));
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
            return null;
        }

        static string Q(string x) { return "\"" + x + "\""; }

        static string Trim(ConvSettings s)
        {
            string t = "";
            if (s.TrimStart > 0) t += "-ss " + F(s.TrimStart) + " ";
            if (s.TrimEnd > 0 && s.TrimEnd > s.TrimStart) t += "-to " + F(s.TrimEnd) + " ";
            return t;
        }

        public static string TempDir { get { string d = Path.Combine(Path.GetTempPath(), "FFmpegForge", "restore"); Directory.CreateDirectory(d); return d; } }

        /// First pass of the smart stabilisation (libvidstab): measures the camera motion into a .trf file.
        public static string DetectStab(Job job, ConvSettings s, string prefix, Func<bool> cancel, Action<double> progress, out string error)
        {
            error = null;
            string trf = Path.Combine(TempDir, "stab_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".trf");
            int k = s.Restore != null ? Math.Max(0, Math.Min(2, s.Restore.Strength)) : 1;
            string vf = (string.IsNullOrEmpty(prefix) ? "" : prefix + ",") + "vidstabdetect=shakiness=" + new[] { 4, 6, 8 }[k] + ":accuracy=12:result='" + trf.Replace("\\", "/").Replace(":", "\\:") + "'";
            string args = "-hide_banner -nostdin -y -loglevel error -progress pipe:1 -nostats " + Trim(s) + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -vf " + Q(vf) + " -f null -";
            double dur = job.Duration;
            if (s.TrimEnd > 0) dur = Math.Min(dur > 0 ? dur : s.TrimEnd, s.TrimEnd);
            if (s.TrimStart > 0) dur -= s.TrimStart;
            string err;
            int code = Runner.Run(args, Math.Max(0.1, dur), p => { if (progress != null) progress(p); }, l => { }, cancel, out err);
            if (code != 0 || !File.Exists(trf)) { error = (err ?? "").Trim(); return null; }
            return trf;
        }

    }
}
