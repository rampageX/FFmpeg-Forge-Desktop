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
    /// 4.2 — Forge Smart Encode settings (VIDEO SETTINGS): find the encoder settings that reach a quality or a size target.
    public class SmartSettings
    {
        public int Mode;                 // 0 off, 1 target VMAF, 2 target size, 3 best quality / size (VMAF 95)
        public double Vmaf = 95;         // target score (mode 1)
        public double SizeMB = 700;      // target size of the whole file in MB (mode 2)
        public bool AllCodecs;           // also try the other codecs the container accepts
        public bool Gpu = true;          // include NVENC when it is present
        public bool On { get { return Mode > 0; } }
        public double Target { get { return Mode == 3 ? 95 : Vmaf; } }
    }

    /// 4.2 — Forge Smart Encode: representative samples of the video are encoded with several codecs and quality values; each
    /// result is scored against the lossless sample with VMAF (libvmaf, Netflix model built into FFmpeg). A search over the
    /// quality value of each codec finds the lowest bitrate that reaches the VMAF target, or the best VMAF under a size target.
    /// The same engine drives the Encoding Lab and the final encode of AutoPilot 2.0.
    public static class SmartEncode
    {
        public class Codec
        {
            public string Key, Label, Short, Encoder, Param = "CRF";
            public bool Gpu;
            public int QMin, QMax, QDef;
            public Func<int, int, string, string> Make;     // (q, preset 0..5, container ext) -> FFmpeg video arguments
            public string Args(int q, int preset, string ext) { return Make(q, Math.Max(0, Math.Min(5, preset)), ext ?? "mkv"); }
            public override string ToString() { return Label; }
        }

        static readonly string[] X26x = { "ultrafast", "veryfast", "fast", "medium", "slow", "veryslow" };
        static readonly int[] Svt = { 12, 10, 8, 6, 4, 2 };
        static readonly string[] Vvc = { "faster", "faster", "fast", "medium", "medium", "slow" };
        static readonly string[] Nv = { "p1", "p2", "p4", "p5", "p6", "p7" };
        static bool Apple(string ext) { return ext == "mp4" || ext == "mov" || ext == "m4v"; }

        public static readonly List<Codec> All = new List<Codec>
        {
            new Codec { Key = "h264", Label = "H.264 (x264)", Short = "H.264", Encoder = "libx264", QMin = 12, QMax = 40, QDef = 23,
                        Make = (q, p, e) => "-c:v libx264 -preset " + X26x[p] + " -crf " + q + " -pix_fmt yuv420p" },
            new Codec { Key = "h265", Label = "HEVC 10-bit (x265)", Short = "HEVC", Encoder = "libx265", QMin = 12, QMax = 40, QDef = 24,
                        Make = (q, p, e) => "-c:v libx265 -preset " + X26x[p] + " -crf " + q + " -pix_fmt yuv420p10le -x265-params log-level=error" + (Apple(e) ? " -tag:v hvc1" : "") },
            new Codec { Key = "av1", Label = "AV1 10-bit (SVT-AV1)", Short = "AV1", Encoder = "libsvtav1", QMin = 12, QMax = 58, QDef = 32,
                        Make = (q, p, e) => "-c:v libsvtav1 -preset " + Svt[p] + " -crf " + q + " -pix_fmt yuv420p10le" },
            new Codec { Key = "vvc", Label = "VVC / H.266 (VVenC)", Short = "VVC", Encoder = "libvvenc", Param = "QP", QMin = 16, QMax = 48, QDef = 32,
                        Make = (q, p, e) => "-c:v libvvenc -preset " + Vvc[p] + " -qp " + q + " -pix_fmt yuv420p10le" },
            new Codec { Key = "nvh264", Label = "H.264 NVENC (GPU)", Short = "H.264 GPU", Encoder = "h264_nvenc", Param = "CQ", Gpu = true, QMin = 1, QMax = 51, QDef = 24,
                        Make = (q, p, e) => "-c:v h264_nvenc -preset " + Nv[p] + " -tune hq -rc vbr -cq " + q + " -b:v 0 -pix_fmt yuv420p" },
            new Codec { Key = "nvh265", Label = "HEVC 10-bit NVENC (GPU)", Short = "HEVC GPU", Encoder = "hevc_nvenc", Param = "CQ", Gpu = true, QMin = 1, QMax = 51, QDef = 26,
                        Make = (q, p, e) => "-c:v hevc_nvenc -preset " + Nv[p] + " -tune hq -rc vbr -cq " + q + " -b:v 0 -pix_fmt p010le" + (Apple(e) ? " -tag:v hvc1" : "") },
            new Codec { Key = "nvav1", Label = "AV1 10-bit NVENC (GPU)", Short = "AV1 GPU", Encoder = "av1_nvenc", Param = "CQ", Gpu = true, QMin = 1, QMax = 51, QDef = 30,
                        Make = (q, p, e) => "-c:v av1_nvenc -preset " + Nv[p] + " -tune hq -rc vbr -cq " + q + " -b:v 0 -pix_fmt p010le" },
        };

        public static Codec Find(string key) { return All.FirstOrDefault(c => c.Key == key); }

        /// The Smart Encode codec for a FFmpeg Forge video codec key (null when Smart Encode cannot tune it).
        public static string FromVCodec(string vkey)
        {
            switch (vkey ?? "")
            {
                case "h264": case "h264bd8": case "h264bd10": case "enc:libx264": return "h264";
                case "h265": case "h265bd8": case "h265bd10": case "enc:libx265": return "h265";
                case "av1": case "av1q": case "enc:libsvtav1": return "av1";
                case "h266": case "enc:libvvenc": return "vvc";
                case "nvh264": case "enc:h264_nvenc": return "nvh264";
                case "nvh265": case "enc:hevc_nvenc": return "nvh265";
                case "nvav1": case "enc:av1_nvenc": return "nvav1";
            }
            return null;
        }

        /// FFmpeg Forge video codec key for a Smart Encode codec (to select it in the main window).
        public static string ToVCodec(string key)
        {
            switch (key) { case "h264": return "h264"; case "h265": return "h265bd10"; case "av1": return "av1"; case "vvc": return "h266"; default: return key; }
        }

        /// Codecs a container can hold (null = Smart Encode does not handle this container).
        public static string[] ForContainer(string ext)
        {
            switch ((ext ?? "").ToLowerInvariant())
            {
                case "mkv": return new[] { "h264", "h265", "av1", "vvc", "nvh264", "nvh265", "nvav1" };
                case "mp4": return new[] { "h264", "h265", "av1", "vvc", "nvh264", "nvh265", "nvav1" };
                case "mov": case "m4v": return new[] { "h264", "h265", "nvh264", "nvh265" };
                case "webm": return new[] { "av1", "nvav1" };
                case "ts": case "m2ts": return new[] { "h264", "h265", "nvh264", "nvh265" };
            }
            return null;
        }

        static readonly Dictionary<string, bool> gpuOk = new Dictionary<string, bool>();

        /// Is the encoder in this FFmpeg build (and for NVENC: does it open on this PC)?
        public static bool Usable(Codec c)
        {
            if (string.IsNullOrEmpty(Runner.FFmpeg)) return false;
            if (!FormatCatalog.HasEncoder(c.Encoder) || (FormatCatalog.Encoders.Count == 0 && c.Gpu)) return false;
            if (!c.Gpu) return true;
            lock (gpuOk)
            {
                bool ok;
                if (gpuOk.TryGetValue(c.Encoder, out ok)) return ok;
                string err; int code = Exec(Runner.FFmpeg, "-hide_banner -nostdin -loglevel error -f lavfi -i color=c=gray:s=256x256:r=25:d=0.4 -c:v " + c.Encoder + " -f null -", null, () => false, null, out err);
                gpuOk[c.Encoder] = ok = code == 0;
                return ok;
            }
        }

        public static bool HasVmaf { get { return !string.IsNullOrEmpty(Runner.FFmpeg) && FilterCatalog.Has("libvmaf"); } }
        public static string MetricName { get { return HasVmaf ? "VMAF" : "SSIM score"; } }

        // ------------------------------------------------------------------ data
        public class Point
        {
            public int Q; public double Score = double.NaN, Kbps, Fps, Seconds; public long Bytes;
            public List<double> Frames = new List<double>();
            public string File;
        }

        public class Result
        {
            public Codec Codec; public int Q; public bool Reached; public string Error;
            public Point Best;
            public List<Point> Points = new List<Point>();
            public long PredictedBytes;     // video stream of the whole video
            public string Args;
            public double Score { get { return Best != null ? Best.Score : double.NaN; } }
            public double Kbps { get { return Best != null ? Best.Kbps : 0; } }
        }

        /// A set of lossless reference samples in a work folder.
        public class Session
        {
            public string Dir, Ref;
            public double RefSeconds, FullSeconds, Fps;
            public int Frames, W, H;
            public List<double[]> Windows = new List<double[]>();   // source time [start, end] of each sample
            public List<int> WindowFrames = new List<int>();          // frames of each sample in the reference
            public string Metric = "VMAF";
            public Job Source;
            public string Model;
            public List<double> Timeline = new List<double>();
            public List<List<double>> PartTimelines = new List<List<double>>();
            public bool PreserveOnCleanup, GpuScore, CompareScore;
            public LabTiming Timing;
            public Action<string> Progress;
            public void Cleanup() { if (PreserveOnCleanup) return; try { if (Dir != null && Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch { } }
        }

        static string Inv(double d) { return d.ToString("0.###", CultureInfo.InvariantCulture); }
        static string Q(string x) { return "\"" + x.Replace("\"", "\\\"") + "\""; }
        static double Num(string s) { double v; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : double.NaN; }

        /// Representative sample windows: one in each equal part of the range, centred, more parts for longer videos.
        public static List<double[]> PlanWindows(double from, double to, int count, double len)
        {
            var w = new List<double[]>();
            double d = to - from;
            if (d <= 0) return w;
            if (count <= 0) count = d < 30 ? 3 : d < 120 ? 5 : d < 600 ? 8 : 10;
            if (d <= count * len * 1.5) { w.Add(new[] { from, to }); return w; }
            for (int i = 0; i < count; i++)
            {
                double c = from + d * (i + 0.5) / count;
                w.Add(new[] { Math.Max(from, c - len / 2), Math.Min(to, c + len / 2) });
            }
            return w;
        }

        public static Session NewSession(string tag, string workRoot = null)
        {
            string root = LabWorkspaceSettings.PrepareTempRoot(workRoot);
            var s = new Session { Dir = Path.Combine(root, "FFmpegForge-" + tag + "-" + Guid.NewGuid().ToString("N").Substring(0, 8)) };
            Directory.CreateDirectory(s.Dir);
            s.Metric = MetricName;
            return s;
        }

        const string Lossless = "-c:v ffv1 -level 3 -g 1 -slices 4";

        /// Samples straight from a source file (Encoding Lab): optional scale to the output size.
        public static Session SamplesFromSource(Job job, List<double[]> windows, string vf, Action<string> log, Func<bool> cancel, out string error, string workRoot = null)
        {
            error = null;
            var s = NewSession("lab", workRoot);
            s.FullSeconds = job.Duration;
            s.Source = job; s.Metric = LabVmafV1.Metric(job);
            error = LabVmafV1.Validate(job); if (error != null) return s;
            var parts = new List<string>();
            int i = 0;
            foreach (var w in windows)
            {
                if (cancel()) { error = "Cancelled."; return s; }
                string part = "s" + (i++) + ".mkv";
                log("Sample " + i + " / " + windows.Count + " (" + Inv(w[0]) + " s)");
                string e;
                int code = Exec(Runner.FFmpeg, "-hide_banner -nostdin -y -loglevel error -ss " + Inv(w[0]) + " -t " + Inv(w[1] - w[0]) + " -i " + Q(job.Path) +
                                " -map 0:V:0 -an -sn -dn -fps_mode passthrough -enc_time_base demux" + (string.IsNullOrEmpty(vf) ? "" : " -vf " + Q(vf)) + " " + Lossless + LabVmafV1.Tags(job) + " " + part, s.Dir, cancel, null, out e);
                if (code != 0 || !File.Exists(Path.Combine(s.Dir, part))) { error = "Could not cut a sample: " + e; return s; }
                parts.Add(part);
                s.Windows.Add(w);
            }
            if (!Join(s, parts, cancel, out error)) return s;
            return s;
        }

        static bool Join(Session s, List<string> parts, Func<bool> cancel, out string error)
        {
            error = null;
            if (parts.Count == 0) { error = "No sample."; return false; }
            foreach (var p in parts) {
                var stamps = ReadTimeline(Path.Combine(s.Dir,p));
                s.PartTimelines.Add(stamps); s.WindowFrames.Add(stamps.Count);
            }
            if (s.WindowFrames.Any(n => n <= 0)) { error = "Could not count decoded sample frames."; return false; }
            if (parts.Count == 1) s.Ref = Path.Combine(s.Dir, parts[0]);
            else
            {
                File.WriteAllText(Path.Combine(s.Dir, "list.txt"), string.Join("\n", parts.Select(p => "file '" + p + "'").ToArray()) + "\n");
                string e;
                int code = Exec(Runner.FFmpeg, "-hide_banner -nostdin -y -loglevel error -f concat -safe 0 -i list.txt -map 0:v:0 -c copy ref.mkv", s.Dir, cancel, null, out e);
                if (code != 0) { error = "Could not join the samples: " + e; return false; }
                s.Ref = Path.Combine(s.Dir, "ref.mkv");
            }
            var j = new Job { Path = s.Ref }; Runner.Probe(j);
            s.W = j.Width; s.H = j.Height;
            s.Fps = j.FpsNum > 0 && j.FpsDen > 0 ? (double)j.FpsNum / j.FpsDen : 25;
            s.Frames = s.WindowFrames.Sum();
            s.RefSeconds = j.Duration;
            s.Model = LabVmafV1.Model(s.Source, s.H);
            s.Timeline = ReadTimeline(s.Ref);
            if (s.Timeline.Count != s.Frames) { error = "Joined sample frame count differs from individual samples."; return false; }
            if (s.Frames <= 0 || s.RefSeconds <= 0) { error = "The samples are empty."; return false; }
            return true;
        }

        public static List<double> ReadTimeline(string path)
        {
            var result = new List<double>();
            if (string.IsNullOrEmpty(Runner.FFprobe)) return result;
            string output = Runner.RunCapture(Runner.FFprobe,"-v error -select_streams v:0 -show_frames -show_entries frame=best_effort_timestamp_time -of csv=p=0 "+Q(path),120000) ?? "";
            foreach (string line in output.Split('\n')) {
                double stamp;
                string val = line.Trim().Split(',')[0];
                if (double.TryParse(val,NumberStyles.Float,CultureInfo.InvariantCulture,out stamp)) {
                    if (double.IsNaN(stamp)||double.IsInfinity(stamp)||(result.Count>0&&stamp<=result[result.Count-1])) return new List<double>();
                    result.Add(stamp);
                }
            }
            return result;
        }
        public static bool SameTimeline(IList<double> a,IList<double> b)
        {
            if(a.Count==0||a.Count!=b.Count)return false;
            for(int i=0;i<a.Count;i++)if(Math.Abs((a[i]-a[0])-(b[i]-b[0]))>0.0021)return false;
            return true;
        }
        public static int CountFrames(string path)
        {
            if (string.IsNullOrEmpty(Runner.FFprobe)) return 0;
            string o = Runner.RunCapture(Runner.FFprobe, "-v error -select_streams v:0 -count_frames -show_entries stream=nb_read_frames -of csv=p=0 " + Q(path), 120000) ?? "";
            var m = Regex.Match(o, @"(\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        // ------------------------------------------------------------------ measure
        static readonly Regex VmafRx = new Regex(@"VMAF score[:=]\s*([0-9.]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex SsimRx = new Regex(@"SSIM .*All:([0-9.]+)", RegexOptions.Compiled);

        /// Encodes the reference with one codec / quality value and scores it.
        public static Point Measure(Session s, Codec c, int q, int preset, string ext, Func<bool> cancel, out string error)
        {
            error = null;
            var pt = new Point { Q = q };
            string name = "t_" + c.Key + "_" + q + "_" + preset;
            string outName = name + ".mkv";
            string args = c.Args(q, preset, "mkv");
            var sw = Stopwatch.StartNew();
            string e;
            var firstErrors=new List<string>();bool matrix=c.Key.StartsWith("matrix",StringComparison.Ordinal);
            if(s.Progress!=null)s.Progress("Encoding…");
            int code = Exec(Runner.FFmpeg, "-hide_banner -nostdin -y -loglevel "+(matrix?"warning":"error")+" -i " + Q(Path.GetFileName(s.Ref)) + " -map 0:v:0 -an -sn -dn -fps_mode passthrough -enc_time_base demux " + args + LabVmafV1.Tags(s.Source) + " " + outName, s.Dir, cancel, matrix?(Action<string>)(line=>{lock(firstErrors)if(firstErrors.Count<12)firstErrors.Add(line);}):null, out e);
            pt.Seconds = sw.Elapsed.TotalSeconds;
            if(s.Timing!=null)s.Timing.Encode=pt.Seconds;
            string outPath = Path.Combine(s.Dir, outName);
            if (code != 0 || !File.Exists(outPath)) { error = code == -1 ? "Cancelled." : c.Label + " failed: " + (matrix&&firstErrors.Count>0?string.Join(" / ",firstErrors.ToArray())+" / ... / ":"")+e; return null; }
            if(s.Progress!=null)s.Progress("Checking decoded timestamps…");
            sw.Restart();
            bool sameTimeline=SameTimeline(s.Timeline,ReadTimeline(outPath));
            if(s.Timing!=null)s.Timing.Timeline=sw.Elapsed.TotalSeconds;
            if (!sameTimeline) { error = "Encoded frame timestamps differ from the reference; route not measured."; return null; }
            pt.File = outPath;
            sw.Restart();
            pt.Bytes = VideoBytes(outPath);
            if(s.Timing!=null)s.Timing.PacketBytes=sw.Elapsed.TotalSeconds;
            pt.Kbps = pt.Bytes * 8.0 / 1000.0 / s.RefSeconds;
            pt.Fps = s.Frames > 0 && pt.Seconds > 0 ? s.Frames / pt.Seconds : 0;
            sw.Restart();
            pt.Score = Score(s, outName, name, pt.Frames, cancel, out error);
            if(s.Timing!=null)s.Timing.ScoreTotal=sw.Elapsed.TotalSeconds;
            if (double.IsNaN(pt.Score)) return null;
            if (pt.Frames.Count != s.Frames) { error = "Frame score count differs from reference."; return null; }
            return pt;
        }

        /// Bytes of the video stream (packets), so the container overhead of a 12-second file does not skew the prediction.
        public static long VideoStreamBytes(string path) { return VideoBytes(path); }

        static long VideoBytes(string path)
        {
            long total = 0;
            try
            {
                string o = Runner.RunCapture(Runner.FFprobe, "-v error -select_streams v:0 -show_entries packet=size -of csv=p=0 " + Q(path), 120000) ?? "";
                foreach (var line in o.Split('\n')) { long v; if (long.TryParse(line.Trim().TrimEnd(','), out v)) total += v; }
            }
            catch { }
            return total > 0 ? total : new FileInfo(path).Length;
        }

        /// VMAF (or SSIM × 100 when this FFmpeg has no libvmaf) of a file against the reference, with the per-frame values.
        public static double Score(Session s, string distorted, string name, List<double> frames, Func<bool> cancel, out string error)
        {
            error = null;
            // The encoded file may round timestamps differently from the FFV1 reference.
            // This is a compression-only test: compare decoded presentation frame N to N,
            // never let framesync select a neighbouring frame because of sub-frame PTS drift.
            // Reject dropped/extra frames before normalizing the metric-only timeline.
            if (s.GpuScore && !s.Metric.EndsWith("v1")) { error="Vulkan requires native VMAF v1.";return double.NaN; }
            if (s.Metric.EndsWith("v1")) return LabVmafV1.Score(s,distorted,name,frames,cancel,out error);
            if (CountFrames(Path.IsPathRooted(distorted) ? distorted : Path.Combine(s.Dir, distorted)) != s.Frames)
            { error = "Decoded output frame count differs from reference."; return double.NaN; }
            string fmt = "settb=1/1000,setpts=N*40,format=yuv420p10le";
            bool vmaf = s.Metric == "VMAF";
            string stat = name + (vmaf ? ".csv" : ".ssim.log");
            string g = "[0:v]scale=" + s.W + ":" + s.H + ":flags=bicubic," + fmt + "[d];[1:v]" + fmt + "[r];[d][r]" +
                       (vmaf ? "libvmaf=log_fmt=csv:log_path=" + stat + ":n_threads=" + Math.Max(1, Math.Min(16, Environment.ProcessorCount)) : "ssim=stats_file=" + stat);
            string all = null;
            string e;
            int code = Exec(Runner.FFmpeg, "-hide_banner -nostdin -loglevel info -i " + Q(distorted) + " -i " + Q(Path.GetFileName(s.Ref)) + " -lavfi " + Q(g) + " -an -sn -fps_mode passthrough -f null -", s.Dir, cancel,
                            l => { var m = vmaf ? VmafRx.Match(l) : SsimRx.Match(l); if (m.Success) all = m.Groups[1].Value; }, out e);
            if (code != 0 || all == null) { error = code == -1 ? "Cancelled." : "Could not score the sample: " + e; return double.NaN; }
            double v = Num(all);
            if (!vmaf) v *= 100;
            if (frames != null)
            {
                frames.Clear();
                try { frames.AddRange(ReadFrameScores(Path.Combine(s.Dir, stat), vmaf)); } catch { }
            }
            if(LabDiagnostics.Current!=null)LabDiagnostics.Current.Frames(s.Dir+"/"+name,ReadFrameScores(Path.Combine(s.Dir,stat),vmaf));
            return v;
        }

        /// Per-frame scores from a libvmaf CSV log ("Frame,...,vmaf") or an SSIM stats file ("n:1 Y:.. All:0.98 (..)").
        public static List<double> ReadFrameScores(string path, bool vmaf)
        {
            var r = new List<double>();
            if (!File.Exists(path)) return r;
            var lines = File.ReadAllLines(path);
            if (vmaf)
            {
                int col = -1;
                foreach (var l in lines)
                {
                    var f = l.Split(',');
                    if (col < 0) { col = Array.FindIndex(f, x => x.Trim().ToLowerInvariant() == "vmaf"); continue; }
                    if (col < f.Length) { double v = Num(f[col]); if (!double.IsNaN(v)) r.Add(v); }
                }
            }
            else
                foreach (var l in lines) { var m = Regex.Match(l, @"All:([0-9.]+)"); if (m.Success) r.Add(Num(m.Groups[1].Value) * 100); }
            return r;
        }

        // ------------------------------------------------------------------ search
        /// Finds the quality value of a codec for the target: VMAF target (mode 1 / 3) -> the highest value (smallest file) that
        /// still reaches it; size target (mode 2) -> the lowest value (best picture) whose predicted video size fits.
        public static Result Search(Session s, Codec c, SmartSettings t, double videoKbpsBudget, int preset, string ext, Action<string> log, Func<bool> cancel)
        {
            var res = new Result { Codec = c };
            var cache = new Dictionary<int, Point>();
            Func<int, Point> at = q =>
            {
                Point p;
                if (cache.TryGetValue(q, out p)) return p;
                string err;
                if (log != null) log(c.Short + " " + c.Param + " " + q + "…");
                p = Measure(s, c, q, preset, ext, cancel, out err);
                if (p == null) { res.Error = err; return null; }
                cache[q] = p; res.Points.Add(p);
                if (log != null) log(c.Short + " " + c.Param + " " + q + ": " + s.Metric + " " + p.Score.ToString("0.00", CultureInfo.InvariantCulture) + ", " + p.Kbps.ToString("0", CultureInfo.InvariantCulture) + " kb/s");
                return p;
            };
            bool sizeMode = t.Mode == 2;
            double target = t.Target;
            int lo = c.QMin, hi = c.QMax, best = int.MinValue, q0 = c.QDef;
            for (int it = 0; it < 8 && lo <= hi; it++)
            {
                int q = it == 0 ? Math.Max(lo, Math.Min(hi, q0)) : Guess(cache, lo, hi, sizeMode ? videoKbpsBudget : target, sizeMode);
                var p = at(q);
                if (p == null) return res;
                bool ok = sizeMode ? p.Kbps <= videoKbpsBudget : p.Score >= target;
                if (sizeMode) { if (ok) { best = q; hi = q - 1; } else lo = q + 1; }
                else { if (ok) { best = q; lo = q + 1; } else hi = q - 1; }
                if (cancel()) { res.Error = "Cancelled."; return res; }
            }
            if (best == int.MinValue && at(sizeMode ? c.QMax : c.QMin) == null) return res;
            // Select by measured bitrate/score, not by Q alone. Encoders are not strictly monotonic.
            res.Best = SelectMeasured(cache.Values, sizeMode, sizeMode ? videoKbpsBudget : target, out res.Reached);
            if (res.Best == null) return res;
            int qq = res.Q = res.Best.Q;
            res.PredictedBytes = (long)(res.Best.Kbps * 1000 / 8 * s.FullSeconds);
            res.Args = c.Args(qq, preset, ext);
            res.Points = res.Points.OrderBy(p => p.Q).ToList();
            return res;
        }

        public static Point SelectMeasured(IEnumerable<Point> points,bool sizeMode,double target,out bool reached)
        {
            var all=points.Where(p=>p!=null&&!double.IsNaN(p.Score)&&p.Kbps>0).ToList();
            var hit=all.Where(p=>sizeMode?p.Kbps<=target:p.Score>=target).ToList();
            reached=hit.Count>0;
            if(sizeMode)return reached?hit.OrderByDescending(p=>p.Score).ThenBy(p=>p.Kbps).First():all.OrderBy(p=>p.Kbps).ThenByDescending(p=>p.Score).FirstOrDefault();
            return reached?hit.OrderBy(p=>p.Kbps).ThenByDescending(p=>p.Score).First():all.OrderByDescending(p=>p.Score).ThenBy(p=>p.Kbps).FirstOrDefault();
        }

        public static bool StorageBenefit(Result r,long audioBytes,long sourceFileBytes)
        {
            return r!=null&&r.Best!=null&&r.Reached&&sourceFileBytes>0&&r.PredictedBytes>=0&&r.PredictedBytes+audioBytes<sourceFileBytes;
        }

        /// Next value to try: linear interpolation between the measured points around the target, else the middle.
        static int Guess(Dictionary<int, Point> cache, int lo, int hi, double target, bool size)
        {
            int mid = (lo + hi) / 2;
            var pts = cache.Values.OrderBy(p => p.Q).ToList();
            Point a = null, b = null;
            foreach (var p in pts)
            {
                double v = size ? p.Kbps : p.Score;
                bool above = size ? v > target : v >= target;     // lower Q = larger file / better score
                if (above) a = p; else if (b == null) b = p;
            }
            if (a == null || b == null || a.Q == b.Q) return mid;
            double va = size ? Math.Log(a.Kbps) : a.Score, vb = size ? Math.Log(b.Kbps) : b.Score, tv = size ? Math.Log(target) : target;
            if (Math.Abs(va - vb) < 1e-9) return mid;
            int g = (int)Math.Round(a.Q + (b.Q - a.Q) * (va - tv) / (va - vb));
            return Math.Max(lo, Math.Min(hi, g));
        }

        /// The winner: VMAF modes -> the smallest file that reaches the target (else the best score); size mode -> the best
        /// score among the codecs that fit (else the smallest file).
        public static Result Pick(IEnumerable<Result> results, SmartSettings t)
        {
            var ok = results.Where(r => r != null && r.Best != null && r.Error == null).ToList();
            if (ok.Count == 0) return null;
            var hit = ok.Where(r => r.Reached).ToList();
            if (t.Mode == 2) return hit.Count > 0 ? hit.OrderByDescending(r => r.Score).First() : ok.OrderBy(r => r.Kbps).First();
            return hit.Count > 0 ? hit.OrderBy(r => r.Kbps).First() : ok.OrderByDescending(r => r.Score).First();
        }

        /// Video bitrate budget for a size target: total size minus the audio, 1 % container overhead.
        public static double VideoBudgetKbps(double sizeMB, double seconds, double audioKbps)
        {
            if (seconds <= 0) return 0;
            double totalKbps = sizeMB * 1024 * 1024 * 8 / 1000 / seconds * 0.99;
            return Math.Max(50, totalKbps - Math.Max(0, audioKbps));
        }

        public static string Size(long bytes)
        {
            double b = bytes;
            if (b >= 1024.0 * 1024 * 1024) return (b / 1024 / 1024 / 1024).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
            if (b >= 1024.0 * 1024) return (b / 1024 / 1024).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            return (b / 1024).ToString("0", CultureInfo.InvariantCulture) + " KB";
        }

        // ------------------------------------------------------------------ process helper
        /// Runs a tool in a working folder (relative file names keep FFmpeg filter options free of Windows path escaping).
        public static int Exec(string exe, string args, string dir, Func<bool> cancel, Action<string> onLine, out string tail)
        {
            var t = new List<string>();
            var diag=LabDiagnostics.Current;var clock=Stopwatch.StartNew();int result=-2;
            if(diag!=null)diag.Log("Exec: "+exe+" "+args+"; cwd="+dir);
            var stdout=new Queue<string>();var stderr=new Queue<string>();int outCount=0,errCount=0;
            Action<Queue<string>,string,bool> capture=(q,line,isError)=>{if(diag==null||line==null)return;lock(q){int n=isError?++errCount:++outCount;string bounded=line.Length>4096?line.Substring(0,2048)+" ... "+line.Substring(line.Length-2048):line;if(n<=40)diag.Log((isError?"stderr: ":"stdout: ")+bounded);else{q.Enqueue(bounded);if(q.Count>40)q.Dequeue();}}};
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, StandardErrorEncoding = Encoding.UTF8 };
                if (dir != null) psi.WorkingDirectory = dir;
                using (var p = new Process { StartInfo = psi })
                {
                    p.ErrorDataReceived += (o, e) => { if (e.Data == null) return; capture(stderr,e.Data,true); if (onLine != null) onLine(e.Data); lock (t) { t.Add(e.Data); if (t.Count > 8) t.RemoveAt(0); } };
                    p.OutputDataReceived += (o, e) => capture(stdout,e.Data,false);
                    p.Start();
                    p.BeginErrorReadLine(); p.BeginOutputReadLine();
                    while (!p.WaitForExit(200))
                        if (cancel != null && cancel()) { try { p.Kill(); } catch { } try { p.WaitForExit(3000); } catch { } lock (t) tail = "Cancelled"; return result=-1; }
                    p.WaitForExit();
                    lock (t) tail = string.Join(" / ", t.ToArray());
                    return result=p.ExitCode;
                }
            }
            catch (Exception ex) { tail = ex.Message; if(diag!=null)diag.Log(ex.Message);return -2; }
            finally{if(diag!=null){lock(stdout)foreach(var l in stdout)diag.Log("stdout tail: "+l);lock(stderr)foreach(var l in stderr)diag.Log("stderr tail: "+l);diag.Log("Exit "+result+"; "+clock.Elapsed.TotalSeconds.ToString("R",CultureInfo.InvariantCulture)+"s; stdout lines="+outCount+"; stderr lines="+errCount);}}
        }
    }
}
