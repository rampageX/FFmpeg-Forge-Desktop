using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    /// 4.1 Forge Toolbox AI vision (forge_vision.py in the AI runtime): smart reframing, horizontal → vertical,
    /// face / licence plate blurring, object tracking, background removal, Depth Anything depth maps, 2D → 3D.
    public static class VisionAi
    {
        public const string RvmUrl = "https://github.com/PeterL1n/RobustVideoMatting/releases/download/v1.0.0/rvm_mobilenetv3_fp32.torchscript";
        public static string RvmFile { get { return Path.Combine(AiExtras.WeightsDir, "rvm_mobilenetv3_fp32.torchscript"); } }

        public static string Python { get { return AiDenoise.Python; } }

        public static string Missing(string mode)
        {
            if (Python == null) return "The AI runtime is not installed (AI Models > AI runtime).";
            if ((mode == "reframe" || mode == "blur" || mode == "track" || mode == "stereo") && !AiExtras.Vision) return "OpenCV (contrib) is not installed: AI Models > Vision tools.";
            if ((mode == "depth" || mode == "stereo") && !AiExtras.Clap) return "Depth Anything needs Hugging Face transformers: AI Models > Vision tools.";
            if (mode == "object" && !AiExtras.Vision) return "OpenCV (contrib) is not installed: AI Models > Vision tools.";
            if (mode == "object" && !AiExtras.Sam2) return "SAM 2 is not installed: AI Models > SAM 2.";
            return null;
        }

        static string Script()
        {
            string p = Path.Combine(AiDenoise.Root, "forge_vision.py");
            using (var s = typeof(VisionAi).Assembly.GetManifestResourceStream("forge_vision.py"))
            using (var r = new StreamReader(s, Encoding.UTF8)) File.WriteAllText(p, r.ReadToEnd().Replace("\r\n", "\n"), new UTF8Encoding(false));
            return p;
        }

        public static List<object> Dec(string src, double start, double dur, string vf)
        {
            var l = new List<object> { "-hide_banner", "-loglevel", "error", "-nostdin" };
            if (start > 0) { l.Add("-ss"); l.Add(Fx.F(start)); }
            if (dur > 0) { l.Add("-t"); l.Add(Fx.F(dur)); }
            l.Add("-i"); l.Add(src); l.Add("-map"); l.Add("0:v:0"); l.Add("-an"); l.Add("-sn");
            if (!string.IsNullOrEmpty(vf)) { l.Add("-vf"); l.Add(vf); }
            return l;
        }

        /// Encoder of the processed frames; the sound is taken from the source (same trim).
        public static List<object> Enc(string src, double start, double dur, string outPath, string kind)
        {
            var l = new List<object>();
            if (start > 0) { l.Add("-ss"); l.Add(Fx.F(start)); }
            if (dur > 0) { l.Add("-t"); l.Add(Fx.F(dur)); }
            l.Add("-i"); l.Add(src); l.Add("-map"); l.Add("0:v:0"); l.Add("-map"); l.Add("1:a?");
            switch (kind)
            {
                case "prores4444": l.AddRange(new object[] { "-c:v", "prores_ks", "-profile:v", "4", "-pix_fmt", "yuva444p10le", "-c:a", "pcm_s16le" }); break;
                case "vp9alpha": l.AddRange(new object[] { "-c:v", "libvpx-vp9", "-pix_fmt", "yuva420p", "-b:v", "0", "-crf", "24", "-row-mt", "1", "-c:a", "libopus", "-b:a", "160k" }); break;
                case "gray16": l.AddRange(new object[] { "-c:v", "ffv1", "-level", "3", "-pix_fmt", "gray16le", "-an" }); break;
                case "ffv1": l.AddRange(new object[] { "-c:v", "ffv1", "-level", "3", "-g", "1", "-slices", "16", "-c:a", "flac" }); break;
                case "gray": l.AddRange(new object[] { "-c:v", "libx264", "-crf", "16", "-preset", "medium", "-pix_fmt", "yuv420p", "-an" }); break;
                default: l.AddRange(new object[] { "-c:v", "libx264", "-crf", "17", "-preset", "medium", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "256k" }); break;
            }
            l.Add("-shortest"); l.Add(outPath);
            return l;
        }

        public static Dictionary<string, object> NewJob(string mode, Job j, double start, double dur)
        {
            double fps = j.FpsDen > 0 && j.FpsNum > 0 ? (double)j.FpsNum / j.FpsDen : 25;
            double len = dur > 0 ? dur : Math.Max(0.04, j.Duration - Math.Max(0, start));
            return new Dictionary<string, object> {
                { "mode", mode }, { "ffmpeg", Runner.FFmpeg }, { "w", j.Width }, { "h", j.Height },
                { "fps", j.FpsDen > 0 && j.FpsNum > 0 ? j.FpsNum + "/" + j.FpsDen : "25" }, { "frames", (int)Math.Ceiling(len * fps) } };
        }

        /// Runs forge_vision.py with the job; progress from "PROGRESS x" lines.
        public static int Run(Dictionary<string, object> job, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            err = Missing((string)job["mode"]);
            if (err != null) return 2;
            string jf = Fx.Temp("vision", ".json");
            File.WriteAllText(jf, MiniJson.Write(job), new UTF8Encoding(false));
            var psi = new ProcessStartInfo(Python, "-u " + Fx.Q(Script()) + " " + Fx.Q(jf))
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = AiDenoise.Root };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            psi.EnvironmentVariables["HF_HOME"] = Path.Combine(AiDenoise.Root, "hf");
            psi.EnvironmentVariables["TORCH_HOME"] = Path.Combine(AiDenoise.Root, "torch-hub");
            var tail = new List<string>();
            string error = null;
            using (var p = new Process { StartInfo = psi })
            {
                p.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    if (e.Data.StartsWith("PROGRESS ")) { RunStatus.Working(); double v = Fx.D(e.Data.Substring(9)); if (!double.IsNaN(v) && prog != null) prog(v); }
                    else if (e.Data.StartsWith("LOG ")) log("  " + e.Data.Substring(4));
                    else if (e.Data.StartsWith("ERROR ")) { error = e.Data.Substring(6); log("  " + error); }
                };
                p.ErrorDataReceived += (s, e) => { if (!string.IsNullOrWhiteSpace(e.Data) && !RunStatus.Feed(e.Data)) lock (tail) { tail.Add(e.Data); if (tail.Count > 12) tail.RemoveAt(0); } };
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                while (!p.WaitForExit(300)) if (cancel()) { try { p.Kill(); } catch { } err = "Cancelled"; return -1; }
                p.WaitForExit();
                try { File.Delete(jf); } catch { }
                if (p.ExitCode != 0) { lock (tail) err = error ?? string.Join("\n", tail.ToArray()); return p.ExitCode; }
            }
            return 0;
        }

        // ------------------------------------------------------------------ smart reframing
        public class Path2 { public double T, X, Y; public string Src; }

        public static List<Path2> SubjectPath(string src, double step, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            var j = Fx.Info(src);
            var job = NewJob("reframe", j, 0, 0);
            job["dec"] = Dec(src, 0, 0, "fps=" + Fx.F(1 / step));
            job["step"] = step;
            job["frames"] = (int)Math.Ceiling(j.Duration / step);
            string o = Fx.Temp("vision", ".json"); job["out"] = o;
            if (Run(job, prog, log, cancel, out err) != 0) return null;
            var arr = MiniJson.Parse(File.ReadAllText(o)) as List<object>;
            try { File.Delete(o); } catch { }
            if (arr == null) { err = "No result."; return null; }
            return arr.Select(a => { var l = (List<object>)a; return new Path2 { T = Convert.ToDouble(l[0]), X = Convert.ToDouble(l[1]), Y = Convert.ToDouble(l[2]), Src = (string)l[3] }; }).ToList();
        }

        /// Camera path: dead zone + critically damped smoothing, then the crop window clamped inside the picture.
        /// Returns an FFmpeg sendcmd script driving crop@rf.
        public static string CropScript(List<Path2> path, int w, int h, int cw, int ch, double smooth, double deadZone)
        {
            var sb = new StringBuilder();
            double cx = path.Count > 0 ? path[0].X : w / 2.0, cy = path.Count > 0 ? path[0].Y : h / 2.0, vx = 0, vy = 0;
            double tx = cx, ty = cy;
            for (int i = 0; i < path.Count; i++)
            {
                var p = path[i];
                if (Math.Abs(p.X - tx) > deadZone * cw) tx = p.X;
                if (Math.Abs(p.Y - ty) > deadZone * ch) ty = p.Y;
                // exponential approach to the target: smooth, never overshoots; speed capped (no whip pans)
                double k = 1 - smooth, maxStep = Math.Max(cw, ch) * 0.1;
                vx = Math.Max(-maxStep, Math.Min(maxStep, (tx - cx) * k)); vy = Math.Max(-maxStep, Math.Min(maxStep, (ty - cy) * k));
                cx += vx; cy += vy;
                int x = (int)Math.Round(Math.Max(0, Math.Min(w - cw, cx - cw / 2.0))) & ~1;
                int y = (int)Math.Round(Math.Max(0, Math.Min(h - ch, cy - ch / 2.0))) & ~1;
                sb.Append(Fx.F(p.T) + " crop@rf x " + x + ", crop@rf y " + y + ";\n");
            }
            return sb.ToString();
        }

        /// Crop size of the target aspect inside the source picture.
        public static void CropSize(int w, int h, double aspect, out int cw, out int ch)
        {
            if ((double)w / h > aspect) { ch = h; cw = (int)Math.Round(h * aspect) & ~1; }
            else { cw = w; ch = (int)Math.Round(w / aspect) & ~1; }
        }

        /// Smart reframe export: follow-crop (subject tracking) or fit with a blurred copy of the picture behind.
        public static string Reframe(string src, double aspect, int outW, int outH, bool blurFill, double smooth, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            var j = Fx.Info(src);
            if (j.Width <= 0) { err = "No video stream."; return null; }
            string tag = aspect < 1 ? "vertical" : aspect == 1 ? "square" : "reframed";
            string o = Fx.OutPath(src, tag, ".mp4");
            string vf;
            if (blurFill)
                vf = "-filter_complex \"[0:v:0]split[a][b];[a]scale=" + outW + ":" + outH + ":force_original_aspect_ratio=increase,crop=" + outW + ":" + outH + ",boxblur=24:4,eq=brightness=-0.08[bg];[b]scale=" + outW + ":" + outH + ":force_original_aspect_ratio=decrease[fg];[bg][fg]overlay=(W-w)/2:(H-h)/2,setsar=1[v]\" -map \"[v]\"";
            else
            {
                log("Finding the subject (faces, people, visual saliency)…");
                var path = SubjectPath(src, 0.2, p => prog(p * 0.4), log, cancel, out err);
                if (path == null) return null;
                log("  " + path.GroupBy(p => p.Src).Select(g => g.Key + " " + (100 * g.Count() / Math.Max(1, path.Count)) + " %").Aggregate((a, b) => a + ", " + b));
                int cw, ch; CropSize(j.Width, j.Height, aspect, out cw, out ch);
                string scr = Fx.Temp("vision", ".cmd");
                File.WriteAllText(scr, CropScript(path, j.Width, j.Height, cw, ch, smooth, 0.08));
                int x0 = (j.Width - cw) / 2 & ~1, y0 = (j.Height - ch) / 2 & ~1;
                vf = "-vf \"sendcmd=f='" + Fx.FilterPath(scr) + "',crop@rf=" + cw + ":" + ch + ":" + x0 + ":" + y0 + ",scale=" + outW + ":" + outH + ":flags=lanczos,setsar=1\" -map 0:v:0";
            }
            int code = Fx.Run("-i " + Fx.Q(src) + " " + vf + " -map 0:a? -c:v libx264 -crf 18 -preset medium -pix_fmt yuv420p -c:a aac -b:a 192k -movflags +faststart " + Fx.Q(o),
                j.Duration, p => prog(blurFill ? p : 0.4 + 0.6 * p), log, cancel, out err);
            return code == 0 ? o : null;
        }

        // ------------------------------------------------------------------ frame-by-frame AI exports
        public static string Process(string mode, string src, Dictionary<string, object> extra, string tag, string ext, string encKind, int outW, int outH, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            var j = Fx.Info(src);
            if (j.Width <= 0) { err = "No video stream."; return null; }
            var job = NewJob(mode, j, 0, 0);
            if (outW > 0) { job["ow"] = outW; job["oh"] = outH; }
            string o = Fx.OutPath(src, tag, ext);
            job["dec"] = Dec(src, 0, 0, null);
            job["enc"] = Enc(src, 0, 0, o, encKind);
            if (extra != null) foreach (var kv in extra) job[kv.Key] = kv.Value;
            int code = Run(job, prog, log, cancel, out err);
            return code == 0 && File.Exists(o) ? o : null;
        }
    }
}
