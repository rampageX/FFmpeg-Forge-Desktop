using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    /// 4.2 — Forge AutoPilot 2.0: the video is cut into its scenes, each scene is measured (noise, blur, compression) and gets
    /// only the treatment it needs (AI Denoiser, SeedVR2 restoration, FFmpeg denoise / sharpen / deblock, or nothing). The
    /// scenes are put back together in one pass and the result is encoded with Forge Smart Encode.
    public class ApScene
    {
        public int Index, F0, F1;                 // frames [F0, F1] (inclusive)
        public double Start, End;
        public double Noise = double.NaN, Blur = double.NaN, Block = double.NaN, Luma = double.NaN;
        public string Kind = "clean";            // clean | noisy | blurry | compressed
        public int Level;                          // 1 light, 2 strong
        public string Treatment = "none";        // none | denoise | ai-denoise | sharpen | seedvr2 | deblock
        public int Frames { get { return F1 - F0 + 1; } }
    }

    public class ApPlan
    {
        public string Source, Error;
        public int W, H, FpsNum = 25, FpsDen = 1, TotalFrames;
        public double Duration, Fps;
        public List<ApScene> Scenes = new List<ApScene>();
    }

    public class ApOptions
    {
        public string Output;                  // final file (.mkv / .mp4)
        public SmartSettings Smart = new SmartSettings { Mode = 1, Vmaf = 95, AllCodecs = true };
        public string Codec = "auto";          // auto (Smart Encode picks) or a Smart Encode codec key
        public int Preset = 3;
        public ConvSettings Ai;                // main window snapshot: AI Denoiser model, SeedVR2 settings
    }

    public static class AutoPilot2
    {
        public static readonly string[] Treatments = { "none", "denoise", "ai-denoise", "sharpen", "seedvr2", "deblock" };
        public static readonly string[] TreatmentLabels = { "No filter", "Denoise (FFmpeg)", "AI Denoiser", "Sharpen (FFmpeg CAS)", "SeedVR2 restoration", "Deblock (FFmpeg)" };
        public static readonly string[] KindLabels = { "Clean picture", "High noise", "Blurry picture", "Compression artefacts" };
        static readonly string[] Kinds = { "clean", "noisy", "blurry", "compressed" };
        public static string KindLabel(string k) { int i = Array.IndexOf(Kinds, k); return i >= 0 ? KindLabels[i] : k; }
        public static string TreatmentLabel(string t) { int i = Array.IndexOf(Treatments, t); return i >= 0 ? TreatmentLabels[i] : t; }

        static string Inv(double d) { return d.ToString("0.######", CultureInfo.InvariantCulture); }
        static string Q(string x) { return "\"" + x.Replace("\"", "\\\"") + "\""; }
        static double Num(string s) { double v; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : double.NaN; }

        public static bool AiDenoiseReady(ConvSettings ai) { var s = ai ?? new ConvSettings(); return AiDenoise.ReadyFor(s); }
        public static bool SeedReady { get { return SeedEngine.Ready; } }

        // ------------------------------------------------------------------ analysis
        public static ApPlan Analyze(Job job, ConvSettings ai, Action<string> status, Action<double> progress, Func<bool> cancel)
        {
            var plan = new ApPlan { Source = job.Path };
            string dir = Path.Combine(Path.GetTempPath(), "FFmpegForge-ap2-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(dir);
                if (!job.Probed) Runner.Probe(job);
                if (!job.HasVideo || job.Width <= 0) { plan.Error = "This file has no video picture."; return plan; }
                plan.W = job.Width; plan.H = job.Height; plan.Duration = job.Duration;
                plan.FpsNum = job.FpsNum > 0 ? job.FpsNum : 25; plan.FpsDen = job.FpsDen > 0 ? job.FpsDen : 1;
                plan.Fps = (double)plan.FpsNum / plan.FpsDen;
                // 1. scene cuts (every frame, small picture) + frame count
                status("Finding the scenes…");
                string e;
                int code = SmartEncode.Exec(Runner.FFmpeg, "-hide_banner -nostdin -loglevel error -i " + Q(job.Path) + " -map 0:v:0 -an -sn -dn -vf \"setpts=N/(" + plan.FpsNum + "/" + plan.FpsDen +
                                            ")/TB,scale=320:-2,format=yuv420p,scdet=threshold=11,metadata=print:file=cuts.txt\" -f null -", dir, cancel, null, out e);
                if (cancel()) return null;
                if (code != 0) { plan.Error = "Scene detection failed: " + e; return plan; }
                progress(0.45);
                var cuts = new List<int>();
                string cur = null;
                foreach (var l in File.Exists(Path.Combine(dir, "cuts.txt")) ? File.ReadAllLines(Path.Combine(dir, "cuts.txt")) : new string[0])
                {
                    var m = Regex.Match(l, @"^frame:(\d+)");
                    if (m.Success) { cur = m.Groups[1].Value; continue; }
                    if (cur != null && l.StartsWith("lavfi.scd.time=")) { int f; if (int.TryParse(cur, out f)) cuts.Add(f); }
                }
                plan.TotalFrames = SmartEncode.CountFrames(job.Path);
                if (plan.TotalFrames <= 0) plan.TotalFrames = (int)Math.Round(plan.Duration * plan.Fps);
                if (plan.TotalFrames < 2) { plan.Error = "The video is too short."; return plan; }
                // scenes of at least 1 s (shorter ones join the previous scene)
                int minLen = Math.Max(2, (int)Math.Round(plan.Fps));
                var starts = new List<int> { 0 };
                foreach (var c in cuts.Distinct().OrderBy(x => x)) if (c - starts[starts.Count - 1] >= minLen && plan.TotalFrames - c >= minLen) starts.Add(c);
                // at most 400 scenes: the shortest ones are merged first
                while (starts.Count > 400)
                {
                    int bestI = 1, bestLen = int.MaxValue;
                    for (int i = 1; i < starts.Count; i++) { int len = (i + 1 < starts.Count ? starts[i + 1] : plan.TotalFrames) - starts[i]; if (len < bestLen) { bestLen = len; bestI = i; } }
                    starts.RemoveAt(bestI);
                }
                for (int i = 0; i < starts.Count; i++)
                {
                    int f1 = (i + 1 < starts.Count ? starts[i + 1] : plan.TotalFrames) - 1;
                    plan.Scenes.Add(new ApScene { Index = i + 1, F0 = starts[i], F1 = f1, Start = starts[i] / plan.Fps, End = (f1 + 1) / plan.Fps });
                }
                // 2. measures at 5 frames per second: blur / blocks / brightness, and noise = difference with a denoised copy
                status("Measuring noise, blur and compression in each scene…");
                code = SmartEncode.Exec(Runner.FFmpeg, "-hide_banner -nostdin -loglevel error -i " + Q(job.Path) + " -map 0:v:0 -an -sn -dn -vf \"setpts=N/(" + plan.FpsNum + "/" + plan.FpsDen +
                                        ")/TB,fps=5,scale=640:-2,format=yuv420p,blurdetect,blockdetect,signalstats,metadata=print:file=m1.txt\" -f null -", dir, cancel, null, out e);
                if (cancel()) return null;
                if (code != 0) { plan.Error = "Measuring failed: " + e; return plan; }
                progress(0.75);
                var m1 = ReadMeta(Path.Combine(dir, "m1.txt"));
                // noise: Immerkaer's estimate on 2 grey frames per second (spatial only, so camera motion does not count as noise)
                status("Measuring the noise of each scene…");
                var m2 = NoiseTrack(job.Path, plan, cancel);
                if (cancel()) return null;
                progress(0.95);
                foreach (var sc in plan.Scenes)
                {
                    Func<List<KeyValuePair<double, Dictionary<string, double>>>, string, List<double>> vals = (list, key) =>
                        list.Where(x => x.Key >= sc.Start && x.Key < sc.End && x.Value.ContainsKey(key)).Select(x => x.Value[key]).ToList();
                    var n = vals(m2, "noise"); var b = vals(m1, "lavfi.blur"); var k = vals(m1, "lavfi.block"); var y = vals(m1, "lavfi.signalstats.YAVG");
                    if (n.Count == 0) { var mid = (sc.Start + sc.End) / 2; var near = m2.OrderBy(x => Math.Abs(x.Key - mid)).FirstOrDefault(); if (near.Value != null && near.Value.ContainsKey("noise")) n.Add(near.Value["noise"]); }
                    sc.Noise = Median(n); sc.Blur = Median(b); sc.Block = Median(k); sc.Luma = Median(y);
                    Classify(sc, ai);
                }
                return plan;
            }
            catch (Exception ex) { plan.Error = ex.Message; return plan; }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        static List<KeyValuePair<double, Dictionary<string, double>>> NoiseTrack(string path, ApPlan plan, Func<bool> cancel)
        {
            var r = new List<KeyValuePair<double, Dictionary<string, double>>>();
            int w = 480, h = Math.Max(16, (int)Math.Round(480.0 * plan.H / Math.Max(1, plan.W) / 2) * 2);
            var psi = new System.Diagnostics.ProcessStartInfo(Runner.FFmpeg, "-hide_banner -nostdin -loglevel error -i " + Q(path) + " -map 0:v:0 -an -sn -dn -vf \"setpts=N/(" + plan.FpsNum + "/" + plan.FpsDen +
                                                                ")/TB,fps=2,scale=" + w + ":" + h + ",format=gray\" -f rawvideo -") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                p.ErrorDataReceived += (o, e) => { };
                p.BeginErrorReadLine();
                var st = p.StandardOutput.BaseStream;
                var buf = new byte[w * h];
                int k = 0;
                while (true)
                {
                    if (cancel()) { try { p.Kill(); } catch { } break; }
                    int got = 0;
                    while (got < buf.Length) { int n = st.Read(buf, got, buf.Length - got); if (n <= 0) break; got += n; }
                    if (got < buf.Length) break;
                    var d = new Dictionary<string, double>();
                    d["noise"] = AutoPilot.NoiseSigma(buf, w, h);
                    r.Add(new KeyValuePair<double, Dictionary<string, double>>(k / 2.0, d));
                    k++;
                }
                try { p.WaitForExit(5000); } catch { }
            }
            return r;
        }

        /// Median Immerkaer noise sigma of a file (2 grey frames per second, 480 px wide).
        public static double NoiseOf(string path, int srcW, int srcH, Func<bool> cancel) { double mx; return NoiseOf(path, srcW, srcH, cancel, out mx); }

        public static double NoiseOf(string path, int srcW, int srcH, Func<bool> cancel, out double max)
        {
            var p = new ApPlan { W = srcW, H = srcH, FpsNum = 25, FpsDen = 1 };
            var j = new Job { Path = path }; Runner.Probe(j);
            if (j.FpsNum > 0 && j.FpsDen > 0) { p.FpsNum = j.FpsNum; p.FpsDen = j.FpsDen; }
            var t = NoiseTrack(path, p, cancel).Select(x => x.Value["noise"]).ToList();
            max = t.Count > 0 ? t.Max() : double.NaN;
            return Median(t);
        }

        static double Median(List<double> v) { if (v.Count == 0) return double.NaN; v.Sort(); return v[v.Count / 2]; }

        static List<KeyValuePair<double, Dictionary<string, double>>> ReadMeta(string path)
        {
            var r = new List<KeyValuePair<double, Dictionary<string, double>>>();
            if (!File.Exists(path)) return r;
            Dictionary<string, double> cur = null;
            foreach (var l in File.ReadLines(path))
            {
                var m = Regex.Match(l, @"pts_time:([-0-9.eE+]+)");
                if (l.StartsWith("frame:") && m.Success) { cur = new Dictionary<string, double>(); r.Add(new KeyValuePair<double, Dictionary<string, double>>(Num(m.Groups[1].Value), cur)); continue; }
                int eq = l.IndexOf('=');
                if (cur != null && eq > 0) { double v = Num(l.Substring(eq + 1)); if (!double.IsNaN(v)) cur[l.Substring(0, eq)] = v; }
            }
            return r;
        }

        /// Thresholds: noise = Immerkaer sigma on 480-px grey frames (8-bit levels), blur = FFmpeg
        /// blurdetect, block = FFmpeg blockdetect. The worst defect of the scene decides its treatment.
        public static void Classify(ApScene sc, ConvSettings ai)
        {
            double nz = double.IsNaN(sc.Noise) ? 0 : (sc.Noise - 1.8) / 1.2;     // sigma 1.8 -> 0, 3.0 -> 1 (AutoPilot: 1.9 = noticeable noise)
            double bl = double.IsNaN(sc.Blur) ? 0 : (sc.Blur - 6.6) / 2.4;        // 6.6 -> 0, 9.0 -> 1
            double bk = double.IsNaN(sc.Block) ? 0 : (sc.Block - 1.6) / 1.2;      // 1.6 -> 0, 2.8 -> 1
            double worst = Math.Max(nz, Math.Max(bl, bk));
            if (worst <= 0) { sc.Kind = "clean"; sc.Level = 0; sc.Treatment = "none"; return; }
            sc.Level = worst >= 1 ? 2 : 1;
            if (nz >= bl && nz >= bk) { sc.Kind = "noisy"; sc.Treatment = AiDenoiseReady(ai) ? "ai-denoise" : "denoise"; }
            else if (bl >= bk) { sc.Kind = "blurry"; sc.Treatment = SeedReady ? "seedvr2" : "sharpen"; }
            else { sc.Kind = "compressed"; sc.Treatment = "deblock"; }
        }

        // ------------------------------------------------------------------ processing
        /// Runs the plan: AI scenes are processed one by one, the whole video is rebuilt in one FFmpeg pass with the FFmpeg
        /// treatments switched on scene by scene, then Smart Encode picks the encoder settings and the final file is written.
        public static int Process(ApPlan plan, Job job, ApOptions o, Action<string> log, Action<double> progress, Func<bool> cancel, out string error)
        {
            error = null;
            string dir = Path.Combine(Path.GetTempPath(), "FFmpegForge-ap2-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            SmartEncode.Session ses = null;
            try
            {
                Directory.CreateDirectory(dir);
                string rate = plan.FpsNum + "/" + plan.FpsDen;
                // the lossless copy of the whole video (FFV1 10-bit 4:2:0, about 0.9 byte per pixel) must fit in the temp folder
                try
                {
                    long need = (long)(plan.W * (double)plan.H * plan.TotalFrames * 0.9) + 200L * 1024 * 1024;
                    var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir)));
                    if (drive.IsReady && drive.AvailableFreeSpace < need)
                    { error = "Not enough free space for the temporary lossless copy: about " + SmartEncode.Size(need) + " needed on " + drive.Name + ", " + SmartEncode.Size(drive.AvailableFreeSpace) + " free."; return 3; }
                }
                catch { }
                // 1. AI scenes: adjacent scenes with the same AI treatment form one range
                var ranges = new List<ApScene>();
                foreach (var sc in plan.Scenes.Where(s => s.Treatment == "ai-denoise" || s.Treatment == "seedvr2"))
                {
                    var last = ranges.Count > 0 ? ranges[ranges.Count - 1] : null;
                    if (last != null && last.Treatment == sc.Treatment && last.F1 + 1 == sc.F0) { last.F1 = sc.F1; last.End = sc.End; }
                    else ranges.Add(new ApScene { Index = sc.Index, F0 = sc.F0, F1 = sc.F1, Start = sc.Start, End = sc.End, Treatment = sc.Treatment });
                }
                const int MaxAi = 60;
                var fallback = new HashSet<int>();
                if (ranges.Count > MaxAi)
                {
                    log("AutoPilot 2.0: " + ranges.Count + " AI ranges; the " + (ranges.Count - MaxAi) + " shortest use the FFmpeg treatment instead.");
                    foreach (var r in ranges.OrderBy(r => r.Frames).Take(ranges.Count - MaxAi)) fallback.Add(r.F0);
                    ranges = ranges.Where(r => !fallback.Contains(r.F0)).ToList();
                }
                var segs = new List<KeyValuePair<ApScene, string>>();
                double aiShare = ranges.Count > 0 ? 0.55 : 0, done = 0, total = Math.Max(1, ranges.Sum(r => r.Frames));
                int ri = 0;
                foreach (var r in ranges)
                {
                    if (cancel()) { error = "Cancelled."; return -1; }
                    ri++;
                    string src = Path.Combine(dir, "seg" + ri + "_src.mkv");
                    string e;
                    // accurate seek to the first frame of the range (frame / frame rate), then exactly its frame count
                    int code = SmartEncode.Exec(Runner.FFmpeg, "-hide_banner -nostdin -y -loglevel error -ss " + Inv(r.F0 / plan.Fps) + " -i " + Q(job.Path) + " -map 0:v:0 -an -sn -dn -frames:v " + r.Frames +
                                                " -vf \"setpts=N/(" + rate + ")/TB\" -r " + rate + " -c:v ffv1 -level 3 -g 1 -slices 4 " + Q(src), dir, cancel, null, out e);
                    if (code != 0 || !File.Exists(src)) { error = code == -1 ? "Cancelled." : "Could not cut scene " + r.Index + ": " + e; return code == -1 ? -1 : 3; }
                    var sj = new Job { Path = src }; Runner.Probe(sj);
                    string outSeg = Path.Combine(dir, "seg" + ri + "_ai.mkv");
                    string what = r.Treatment == "seedvr2" ? "SeedVR2" : "AI Denoiser";
                    log("AutoPilot 2.0: " + what + " on scene " + r.Index + " (" + FmtT(r.Start) + " – " + FmtT(r.End) + ", " + r.Frames + " frames)");
                    double baseP = done / total;
                    Action<double> prog = p => progress(aiShare * (baseP + p * r.Frames / total));
                    string aerr;
                    bool ok = r.Treatment == "seedvr2" ? RunSeed(sj, o.Ai, outSeg, log, prog, cancel, out aerr) : RunAiDenoise(sj, o.Ai, outSeg, log, prog, cancel, out aerr);
                    if (cancel()) { error = "Cancelled."; return -1; }
                    if (!ok) { log("AutoPilot 2.0: " + what + " failed on scene " + r.Index + " (" + aerr + "): the FFmpeg treatment is used there."); fallback.Add(r.F0); }
                    else
                    {
                        int nf = SmartEncode.CountFrames(outSeg);
                        if (nf != r.Frames) { log("AutoPilot 2.0: " + what + " returned " + nf + " frames instead of " + r.Frames + " on scene " + r.Index + ": the FFmpeg treatment is used there."); fallback.Add(r.F0); }
                        else segs.Add(new KeyValuePair<ApScene, string>(r, outSeg));
                    }
                    done += r.Frames;
                }
                // 2. one pass: FFmpeg treatments per scene + AI scenes laid over their frames -> lossless intermediate
                var fx = new Dictionary<string, List<ApScene>>();
                foreach (var sc in plan.Scenes)
                {
                    string t = sc.Treatment;
                    bool aiDone = segs.Any(kv => sc.F0 >= kv.Key.F0 && sc.F1 <= kv.Key.F1);
                    if (t == "ai-denoise" && !aiDone) t = "denoise";
                    if (t == "seedvr2" && !aiDone) t = "sharpen";
                    if (t == "none" || t == "ai-denoise" || t == "seedvr2") continue;
                    string key = t + (sc.Level >= 2 ? "2" : "1");
                    List<ApScene> l; if (!fx.TryGetValue(key, out l)) fx[key] = l = new List<ApScene>();
                    l.Add(sc);
                }
                var g = new StringBuilder();
                g.Append("[0:v]setpts=N/(" + rate + ")/TB,format=yuv444p");
                foreach (var kv in fx.OrderBy(k => k.Key))
                {
                    string en = string.Join("+", kv.Value.Select(sc => "between(n," + sc.F0 + "," + sc.F1 + ")").ToArray());
                    string f;
                    switch (kv.Key)
                    {
                        case "denoise1": f = "hqdn3d=3:2.5:4:3"; break;
                        case "denoise2": f = "hqdn3d=6:4.5:8:6"; break;
                        case "sharpen1": f = "cas=strength=0.45"; break;
                        case "sharpen2": f = "cas=strength=0.8"; break;
                        case "deblock1": f = "deblock=filter=weak:block=8"; break;
                        default: f = "deblock=filter=strong:block=8"; break;
                    }
                    g.Append("," + f + ":enable='" + en + "'");
                }
                g.Append("[b0]");
                int inputs = 1;
                var inArgs = new StringBuilder();
                string lastLbl = "b0";
                foreach (var kv in segs)
                {
                    inArgs.Append(" -i " + Q(kv.Value));
                    g.Append(";[" + inputs + ":v]format=yuv444p,setpts=(N+" + kv.Key.F0 + ")/(" + rate + ")/TB[a" + inputs + "];[" + lastLbl + "][a" + inputs + "]overlay=eof_action=pass:repeatlast=0[b" + inputs + "]");
                    lastLbl = "b" + inputs; inputs++;
                }
                g.Append(";[" + lastLbl + "]format=yuv420p10le[vout]");
                string mid = Path.Combine(dir, "autopilot.mkv");
                string graphArg;
                if (g.Length > 24000) { File.WriteAllText(Path.Combine(dir, "graph.txt"), g.ToString()); graphArg = "-/filter_complex graph.txt"; }
                else graphArg = "-filter_complex " + Q(g.ToString());
                log("AutoPilot 2.0: rebuilding the video (" + plan.Scenes.Count + " scenes: " + Summary(plan) + ")");
                string err2;
                int c2 = Runner.Run(Runner.FFmpeg, "-hide_banner -nostdin -y -loglevel error -progress pipe:1 -nostats -i " + Q(job.Path) + inArgs + " " + graphArg +
                                   " -map \"[vout]\" -map 0:a? -r " + rate + " -c:v ffv1 -level 3 -g 1 -slices 16 -c:a flac -sn -dn " + Q(mid), plan.Duration,
                                   p => progress(aiShare + (1 - aiShare) * 0.35 * p), l => { }, cancel, out err2);
                if (c2 != 0 || !File.Exists(mid)) { error = c2 == -1 ? "Cancelled." : "Rebuilding the video failed: " + err2; return c2 == -1 ? -1 : 3; }
                int mf = SmartEncode.CountFrames(mid);
                if (mf > 0 && Math.Abs(mf - plan.TotalFrames) > 1) log("AutoPilot 2.0: note — " + mf + " frames written for " + plan.TotalFrames + " in the source.");
                // 3. Smart Encode on the result, then the final encode
                var midJob = new Job { Path = mid }; Runner.Probe(midJob);
                string ext = Path.GetExtension(o.Output).TrimStart('.').ToLowerInvariant();
                var allowed = SmartEncode.ForContainer(ext) ?? new[] { "h264" };
                var codecs = (o.Codec == "auto" ? allowed.Where(k => o.Smart.Gpu || !SmartEncode.Find(k).Gpu) : new[] { o.Codec }).Select(SmartEncode.Find).Where(c => c != null && SmartEncode.Usable(c)).ToList();
                if (codecs.Count == 0) codecs.Add(SmartEncode.Find("h264"));
                string vargs;
                if (o.Smart.Hq)
                {
                    // 4.3: Forge HQ engine — best quality of the codec (CRF 0), no Smart Encode search; HEVC 10-bit when automatic
                    var hc = SmartEncode.Find(o.Codec == "auto" ? (codecs.Any(c => c.Key == "h265") ? "h265" : codecs[0].Key) : o.Codec) ?? codecs[0];
                    // the sharpening is decided scene by scene by AutoPilot (Sharpen treatment): not added a second time here
                    vargs = ForgeHq.Tune(ForgeHq.BestArgs(hc.Args(hc.QDef, o.Preset, ext)));
                    log("AutoPilot 2.0: encoding engine " + ForgeHq.Name + " — " + hc.Label + " at its best quality (CRF 0), no Smart Encode search.");
                    progress(aiShare + (1 - aiShare) * 0.6);
                }
                else
                {
                    log("AutoPilot 2.0: Smart Encode (" + (o.Smart.Mode == 2 ? "target " + o.Smart.SizeMB.ToString("0", CultureInfo.InvariantCulture) + " MB" : SmartEncode.MetricName + " " + o.Smart.Target.ToString("0.#", CultureInfo.InvariantCulture)) + ", " + string.Join(", ", codecs.Select(c => c.Short).ToArray()) + ")");
                    ses = SmartEncode.SamplesFromSource(midJob, SmartEncode.PlanWindows(0, midJob.Duration > 0 ? midJob.Duration : plan.Duration, 0, 2.0), null, l => { }, cancel, out err2);
                    if (err2 != null) { error = err2; return cancel() ? -1 : 3; }
                    ses.FullSeconds = midJob.Duration > 0 ? midJob.Duration : plan.Duration;
                    double audio = job.HasAudio ? 192 : 0;
                    double budget = SmartEncode.VideoBudgetKbps(o.Smart.SizeMB, ses.FullSeconds, audio);
                    var results = new List<SmartEncode.Result>();
                    int ci = 0;
                    foreach (var c in codecs)
                    {
                        var r = SmartEncode.Search(ses, c, o.Smart, budget, o.Preset, ext, l => log("   " + l), cancel);
                        if (cancel()) { error = "Cancelled."; return -1; }
                        results.Add(r);
                        ci++; progress(aiShare + (1 - aiShare) * (0.35 + 0.25 * ci / codecs.Count));
                    }
                    var win = SmartEncode.Pick(results, o.Smart);
                    if (win == null) { error = "Smart Encode could not measure any codec."; return 3; }
                    vargs = win.Codec.Args(win.Q, o.Preset, ext);
                    log("AutoPilot 2.0: " + win.Codec.Label + ", " + win.Codec.Param + " " + win.Q + " (" + SmartEncode.MetricName + " " + win.Score.ToString("0.0", CultureInfo.InvariantCulture) + ", video about " + SmartEncode.Size(win.PredictedBytes) + ")");
                }
                string aargs = !job.HasAudio ? "-an" : ext == "webm" ? "-c:a libopus -b:a 160k" : "-c:a aac -b:a 192k";
                try { string od = Path.GetDirectoryName(o.Output); if (!string.IsNullOrEmpty(od)) Directory.CreateDirectory(od); } catch { }
                int c3 = Runner.Run(Runner.FFmpeg, "-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats -i " + Q(mid) + " -map 0:v:0 -map 0:a? " + vargs + " " + aargs +
                                   (ext == "mp4" || ext == "mov" ? " -movflags +faststart" : "") + " -sn " + Q(o.Output), ses != null ? ses.FullSeconds : (midJob.Duration > 0 ? midJob.Duration : plan.Duration),
                                   p => progress(aiShare + (1 - aiShare) * (0.6 + 0.4 * p)), l => { }, cancel, out err2);
                if (c3 != 0) { error = c3 == -1 ? "Cancelled." : "Final encode failed: " + err2; return c3 == -1 ? -1 : 3; }
                progress(1);
                return 0;
            }
            catch (Exception ex) { error = ex.Message; return -2; }
            finally { if (ses != null) ses.Cleanup(); try { Directory.Delete(dir, true); } catch { } }
        }

        public static string Summary(ApPlan plan)
        {
            var parts = new List<string>();
            foreach (var g in plan.Scenes.GroupBy(s => s.Treatment).OrderByDescending(g => g.Count()))
                parts.Add(g.Count() + " × " + TreatmentLabel(g.Key));
            return string.Join(", ", parts.ToArray());
        }

        static string FmtT(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss\.f") : t.ToString(@"m\:ss\.f"); }

        static bool RunAiDenoise(Job seg, ConvSettings ai, string outPath, Action<string> log, Action<double> prog, Func<bool> cancel, out string err)
        {
            err = null;
            var s = (ai ?? new ConvSettings()).Clone();
            s.DnEnabled = true; s.TrimStart = -1; s.TrimEnd = -1; s.Fps = 0;
            s.Format = Formats.All.First(f => f.Kind == MediaKind.Video && f.Ext == "mkv");
            var st = AiDenoise.Build(seg, s, false, out err);
            if (st == null) return false;
            try
            {
                Directory.CreateDirectory(st.TempDir);
                int code = Rtx.RunDriver(st.Plan, prog, l => { }, cancel, out err);
                if (code != 0 || !File.Exists(st.Intermediate)) { if (err == null) err = "code " + code; return false; }
                File.Copy(st.Intermediate, outPath, true);
                return true;
            }
            catch (Exception ex) { err = ex.Message; return false; }
            finally { AiDenoise.Cleanup(st); }
        }

        static bool RunSeed(Job seg, ConvSettings ai, string outPath, Action<string> log, Action<double> prog, Func<bool> cancel, out string err)
        {
            err = null;
            var s = (ai ?? new ConvSettings()).Clone();
            s.Seed = s.Seed ?? new SeedSettings();
            var seed = new SeedSettings();
            foreach (var f in typeof(SeedSettings).GetFields()) f.SetValue(seed, f.GetValue(s.Seed));
            seed.Enabled = true; seed.SizeIdx = Array.IndexOf(SeedEngine.Sizes, "Restore only (same size)");
            s.Seed = seed;
            s.Vision = null; s.Ltx = new LtxSettings(); s.Lora = new LoraSettings(); s.RtxVsr = s.RtxHdr = s.Dlss = false; s.FilterComplex = "";
            s.TrimStart = -1; s.TrimEnd = -1; s.Fps = 0; s.Rotate = 0; s.DnEnabled = false; s.Filters = new List<FilterEntry>();
            s.Restore = null; s.Grade = null; s.Lab = null; s.SmartCrop = s.SmartDedup = false; s.OptiEnabled = false; s.ScaleEnabled = false; s.Smart = null;
            s.Format = Formats.All.First(f => f.Kind == MediaKind.Video && f.Ext == "mkv" && f.VCodec == "ffv1");
            s.VCodec = "ffv1"; s.ACodec = "none";
            var plan = SeedEngine.Build(seg, s, outPath, out err);
            if (plan == null) return false;
            int code = SeedEngine.Run(plan, prog, l => { }, cancel, out err);
            if (code != 0 || !File.Exists(outPath)) { if (err == null) err = "code " + code; return false; }
            return true;
        }
    }
}
