using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    public class Ap3Options
    {
        public string Mode = "balanced", Codec = "h265"; public int BoxW, BoxH, Quality = 18; public bool Smart;      // fidelity | balanced | max
        public Dictionary<string, object> Write() { return new Dictionary<string, object> { { "mode", Mode }, { "codec", Codec }, { "w", BoxW }, { "h", BoxH }, { "q", Quality }, { "smart", Smart ? 1 : 0 } }; }
        public static Ap3Options Parse(Dictionary<string, object> d) { return new Ap3Options { Mode = MiniJson.Str(d, "mode") ?? "balanced", Codec = MiniJson.Str(d, "codec") ?? "h265", BoxW = (int)MiniJson.Num(d, "w", 0), BoxH = (int)MiniJson.Num(d, "h", 0), Quality = (int)MiniJson.Num(d, "q", 18), Smart = MiniJson.Num(d, "smart", 0) == 1 }; }
    }

    /// One scene as AutoPilot 3.0 sees it: the measures of AutoPilot 2.0, plus what is in the picture and where.
    public class Ap3Scene { public ApScene A; public double Motion, Texture, FaceArea, TextArea, Flat; public int Faces, Texts; public string Content = "general", Model = "none", Why = ""; public double Denoise, Halo, Detail, FaceKeep, Weight = 1, Invented = -1, Flicker = -1; public List<RectangleF> FaceBox = new List<RectangleF>(), TextBox = new List<RectangleF>(); }
    public class Ap3Plan { public ApPlan P; public List<Ap3Scene> Scenes = new List<Ap3Scene>(); public int OW, OH; public double Seconds, VramGb, DiskGb; public string Error; public List<string> Models = new List<string>(); }

    /// 5.0 — Forge AutoPilot 3.0. The video is analysed scene by scene and region by region (faces, texts, landscape, motion); the AI model that suits the
    /// content and the graphics card is chosen; its result is compared with the source, and wherever the model invented something, or flickers, the safe picture comes back.
    public static class AutoPilot3
    {
        public static readonly string[] Modes = { "fidelity", "balanced", "max" }; public static readonly string[] ModeNames = { "Original fidelity", "Balanced", "Maximum restoration" };
        static double Limit(string mode) { return mode == "fidelity" ? 0.02 : mode == "max" ? 0.16 : 0.07; }

        public static Ap3Plan Analyze(Job j, Ap3Options o, Action<string> status, Action<double> prog, Func<bool> cancel)
        {
            var r = new Ap3Plan(); r.P = AutoPilot2.Analyze(j, new ConvSettings(), status, p => prog(p * 0.6), cancel); if (r.P == null || r.P.Error != null) { r.Error = r.P == null ? "Cancelled." : r.P.Error; return r; }
            AiRun.Fit(j.Width, j.Height, o.BoxW, o.BoxH, out r.OW, out r.OH); double free = Free(o); int i = 0; var ready = AiRun.Ready;
            foreach (var a in r.P.Scenes)
            {
                if (cancel()) { r.Error = "Cancelled."; return r; } var s = new Ap3Scene { A = a }; r.Scenes.Add(s); double len = a.End - a.Start; int n = 0; status("Scene " + (++i) + " / " + r.P.Scenes.Count + ": faces, texts, motion…"); prog(0.6 + 0.4 * i / r.P.Scenes.Count);
                foreach (double t in len > 6 ? new[] { 0.2, 0.5, 0.8 } : new[] { 0.5 }) { var g = RegionAi.Analyse(j.Path, a.Start + len * t, j.Width, j.Height, null); if (g == null) continue; n++; s.Faces = Math.Max(s.Faces, g.Faces.Count); s.Texts = Math.Max(s.Texts, g.Text.Count); s.FaceArea = Math.Max(s.FaceArea, g.FaceArea); s.TextArea = Math.Max(s.TextArea, g.TextArea); s.Texture += g.Texture; s.Flat += g.Flat; s.FaceBox.AddRange(g.Faces.Select(x => x.Box)); s.TextBox.AddRange(g.Text); }
                if (n > 0) { s.Texture /= n; s.Flat /= n; } s.Motion = MotionOf(j, a.Start + len / 2); Decide(s, r, o, ready, free);
            }
            Estimate(r, j); r.Models = r.Scenes.Select(s => s.Model).Distinct().ToList(); return r;
        }

        static double MotionOf(Job j, double t)
        {
            int w = 480, h = Math.Max(64, (int)Math.Round(480.0 * j.Height / j.Width / 2) * 2); var l = FrameLab.Grab(j.Path, t, 2, null, w, h); if (l.Count < 2) return 0; var m = FrameLab.Estimate(l[1], l[0]); double s = 0; for (int i = 0; i < m.X.Length; i++) s += Math.Sqrt(m.X[i] * m.X[i] + m.Y[i] * m.Y[i]); return s / m.X.Length / w * 100;      // % of the width per frame
        }

        /// Content, model, strengths of one scene. free: video memory available now (GB).
        public static void Decide(Ap3Scene s, Ap3Plan r, Ap3Options o, List<AiRun.M> ready, double free)
        {
            var a = s.A; s.Content = s.FaceArea > 0.03 ? "portrait" : s.TextArea > 0.02 ? "text" : s.Motion > 1.6 ? "action" : s.Flat > 0.62 && a.Noise < 1.2 && s.Texture < 0.2 ? "animation" : s.Texture > 0.35 ? "landscape" : s.Faces > 0 ? "people" : "general";
            double noise = double.IsNaN(a.Noise) ? 0 : Math.Max(0, (a.Noise - 1.0) / 3.0), block = double.IsNaN(a.Block) ? 0 : Math.Max(0, (a.Block - 1.3) / 1.6), blur = double.IsNaN(a.Blur) ? 0 : Math.Max(0, (a.Blur - 5.5) / 4), dmg = Math.Min(1, Math.Max(noise, Math.Max(block, blur))); double mode = o.Mode == "fidelity" ? 0.55 : o.Mode == "max" ? 1.25 : 0.9;
            s.Denoise = Math.Min(1, Math.Max(noise, block * 0.7) * mode); s.Detail = Math.Min(1, (0.15 + blur * 0.5) * mode); s.Halo = 0; s.FaceKeep = o.Mode == "max" ? 0.5 : o.Mode == "fidelity" ? 1 : 0.8; bool up = r.OW > r.P.W * 1.05;
            // score of each installed model for this content
            double wf = o.Mode == "fidelity" ? 2.4 : o.Mode == "max" ? 0.4 : 1.1; AiRun.M best = null; double bs = double.NegativeInfinity;
            foreach (var m in ready)
            {
                if (m.Key == "lanczos" || m.Manual) continue; if (m.Family != "ff" && m.MinGb > free + 0.4) continue; if (!up && m.Family == "ff") continue; if (o.Mode == "fidelity" && m.Diffusion && s.Content == "text") continue;
                double v = wf * m.Faithful + 0.6 * m.Temporal + (s.Content == "portrait" || s.Content == "people" ? 1.0 : 0.3) * m.Faces + (s.Content == "landscape" ? 1.0 : 0.4) * m.Texture + 1.4 * dmg * m.Compressed + (s.Content == "animation" ? 2.2 * m.Anime : 0) - (s.Content == "text" && m.Diffusion ? 0.8 : 0); if (s.Motion > 1.6) v += 0.5 * m.Temporal; if (m.Family == "ff") v += o.Mode == "max" ? 0 : dmg < 0.15 ? 0.7 : 0.1; else if (up && o.Mode != "fidelity") v += (o.Mode == "max" ? 0.7 : 0.45) * Math.Min(1, r.OW / (double)r.P.W - 1); /* a large enlargement needs real detail */ if (v > bs) { bs = v; best = m; }
            }
            s.Model = best == null || (!up && dmg < (o.Mode == "max" ? 0.1 : 0.3)) ? (up ? "fhq" : "none") : best.Key; var bm = AiRun.Find(s.Model);
            s.Why = (dmg > 0.6 ? "strongly degraded" : dmg > 0.2 ? "degraded" : "clean") + (noise > 0.2 ? ", noise" : "") + (block > 0.2 ? ", compression" : "") + (blur > 0.3 ? ", blur" : "") + (bm != null && bm.Diffusion ? "; generative model, checked against the source" : bm != null && bm.Family == "ai" ? "; checked against the source" : "");
        }

        /// Memory for the AI models. Without any graphics card the light models still run on the processor, very slowly: only when the maximum was asked for.
        public static double Free(Ap3Options o) { double v = GpuEngine.FreeVram(); return v > 0 ? v : GpuEngine.Best == null ? (o.Mode == "max" ? 2 : 0) : 4; }
        /// Time (seconds), video memory and disk space. The speeds come from the AI Benchmark of this computer when it was run.
        public static void Estimate(Ap3Plan r, Job j)
        {
            double sec = 0, vr = 0, mpx = r.OW * (double)r.OH / 2073600; double free = Math.Max(2, GpuEngine.FreeVram()); double labFps = AiBenchmark.LabFps(r.P.W, r.P.H);
            foreach (var g in Groups(r)) { int f = g.Sum(s => s.A.Frames); var m = AiRun.Find(g[0].Model); sec += f / labFps + f * mpx / 9; if (m != null) { double fp = AiBenchmark.SpeedOf(m) / mpx; sec += f / Math.Max(0.05, fp) + (m.Family == "ff" ? 0 : 25); vr = Math.Max(vr, m.Family == "ff" ? m.MinGb : Math.Max(m.MinGb, Math.Min(free, m.GbPerMpx * r.P.W * (double)r.P.H / 1e6 + 1.5))); } }
            r.Seconds = sec + r.P.TotalFrames * mpx / 22; r.VramGb = vr; r.DiskGb = (r.P.W * (double)r.P.H + r.OW * (double)r.OH * 2) * r.P.TotalFrames * 1.05 / 1e9;
        }
        /// Neighbouring scenes with the same model go through it together (the model is loaded once).
        public static List<List<Ap3Scene>> Groups(Ap3Plan r) { var l = new List<List<Ap3Scene>>(); foreach (var s in r.Scenes) { var g = l.LastOrDefault(); if (g != null && g[0].Model == s.Model && s.A.F1 - g[0].A.F0 < 1500) g.Add(s); else l.Add(new List<Ap3Scene> { s }); } return l; }

        /// Scene settings followed frame by frame.
        class SceneNode : LabNode
        {
            readonly List<Ap3Scene> g; readonly int f0; readonly Dictionary<int, LabNode[]> cache = new Dictionary<int, LabNode[]>(); public SceneNode(List<Ap3Scene> l) { g = l; f0 = l[0].A.F0; Name = "AutoPilot"; }
            public override int Radius { get { return 2; } }
            public override LabFrame Process(LabFrame[] w)
            {
                int n = w[2].N + f0; var s = g.LastOrDefault(x => x.A.F0 <= n) ?? g[0]; if (s.Denoise < 0.03 && s.Detail < 0.03) return w[2]; LabNode[] c; lock (cache) if (!cache.TryGetValue(s.A.Index, out c)) cache[s.A.Index] = c = new LabNode[] { new ChromaNode(Math.Max(0.15, s.Denoise * 0.7), false), new TextureNode(s.Detail, s.Denoise) };
                var o = w[2]; if (s.Denoise > 0.15) { o = c[0].Process(new[] { w[1], w[2], w[3] }); o.N = w[2].N; o.Mv = w[2].Mv; } return c[1].Process(new[] { w[0], w[1], o, w[3], w[4] });
            }
        }

        public static int Run(Job j, Ap3Options o, string outPath, string work, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            err = null; string dir = work ?? Fx.TempDir(Path.Combine("ap3", Guid.NewGuid().ToString("N").Substring(0, 8))); Directory.CreateDirectory(dir);
            try
            {
                var r = Analyze(j, o, log, p => prog(p * 0.08), cancel); if (r.Error != null) { err = r.Error; return cancel() ? -1 : 3; } var gs = Groups(r); log(r.Scenes.Count + " scenes, output " + r.OW + "×" + r.OH + ", models: " + string.Join(", ", r.Models.Select(m => { var x = AiRun.Find(m); return x == null ? "none" : x.Name; }).ToArray()) + " — about " + Time(r.Seconds)); long need = (long)(r.DiskGb * 1e9 * 0.6);
                try { var d = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))); if (d.IsReady && d.AvailableFreeSpace < need) { err = "Not enough free space for the lossless working files: about " + SmartEncode.Size(need) + " needed on " + d.Name; return 3; } } catch { }
                string rate = r.P.FpsNum + "/" + r.P.FpsDen; int total = r.P.TotalFrames, done = 0, gi = 0; var segs = new List<string>(); bool face = o.Mode != "fidelity" && r.Scenes.Any(s => s.Faces > 0) && Restoration3.FaceMissing("gfpgan") == null; double lim = Limit(o.Mode);
                foreach (var g in gs)
                {
                    gi++; int f0 = g[0].A.F0, n = g.Sum(s => s.A.Frames); string seg = Path.Combine(dir, "part" + f0.ToString("0000000") + "-" + g[0].Model + ".mkv"); segs.Add(seg); if (File.Exists(seg + ".ok")) { done += n; log("Part " + gi + " / " + gs.Count + ": already done"); continue; } Func<double, double, Action<double>> P = (a, b) => (v => prog(0.08 + 0.82 * (done + n * (a + (b - a) * v)) / total));
                    log("Part " + gi + " / " + gs.Count + ": scenes " + g[0].A.Index + (g.Count > 1 ? " – " + g[g.Count - 1].A.Index : "") + ", " + g[0].Content + ", " + (AiRun.Find(g[0].Model) == null ? "no model" : AiRun.Find(g[0].Model).Name));
                    // 1. clean-up at the source size
                    string bas = Path.Combine(dir, "base.mkv"); var c1 = new LabContext { Src = j, W = r.P.W - r.P.W % 2, H = r.P.H - r.P.H % 2, Fps = r.P.Fps, From = Math.Max(0, (f0 - 0.4) / r.P.Fps), Duration = j.Duration, Cancel = cancel, Log = log, Cuts = g.Skip(1).Select(s => (s.A.F0 - f0) / r.P.Fps).ToList() }; int c = FrameLab.Run(c1, new LabNode[] { new SceneNode(g) }, r.P.FpsNum, r.P.FpsDen, n / r.P.Fps, "-map 0:v:0 -an " + AiRun.Lossless, bas, P(0, 0.2), out err); if (c != 0) return c;
                    var bj = Fx.Info(bas); bj.FpsNum = r.P.FpsNum; bj.FpsDen = r.P.FpsDen; string ai = null, safeVf = "scale=" + r.OW + ":" + r.OH + ":flags=" + ForgeHq.ScaleFlags + ",setsar=1" + (r.OW > r.P.W ? "," + ForgeHq.Sharpen((double)r.OW / r.P.W) : ""); var m = AiRun.Find(g[0].Model);
                    // 2. the model (background and everything), 3. the faces
                    if (m != null && m.Family != "ff") { ai = Path.Combine(dir, "ai.mkv"); c = AiRun.Video(bj, m.Key, r.OW, r.OH, AiRun.Lossless, ai, false, P(0.2, 0.7), log, cancel, out err); if (cancel()) { err = "Cancelled."; return -1; } if (c != 0) { log(m.Name + " failed (" + (err ?? "").Split('\n')[0].Trim() + "): Forge HQ is used for this part."); ai = null; err = null; } }
                    if (face && g.Any(s => s.Faces > 0)) { string src = ai; if (src == null) { src = Path.Combine(dir, "safe.mkv"); c = Fx.Run("-i " + Fx.Q(bas) + " -an -vf \"" + safeVf + "\" " + AiRun.Lossless + " " + Fx.Q(src), n / r.P.Fps, null, null, cancel, out err); if (c != 0) return c; } var rs = new R3Settings(); rs.On["face"] = o.Mode == "max" ? 0.4 : 0.75; string ff = Path.Combine(dir, "faces.mkv"); if (Restoration3.Faces(src, ff, rs, P(0.7, 0.85), log, cancel, out err) == 0) ai = ff; else if (cancel()) return -1; else err = null; }
                    // 4. adaptive fusion with the safety checks
                    if (ai == null) c = Fx.Run("-i " + Fx.Q(bas) + " -an -vf \"" + safeVf + "\" " + AiRun.Lossless + " " + Fx.Q(seg), n / r.P.Fps, P(0.85, 1), null, cancel, out err); else c = Fuse(bas, ai, safeVf, seg, g, r, o, lim, rate, P(0.85, 1), log, cancel, out err); if (c != 0) return c; File.WriteAllText(seg + ".ok", "1"); done += n; foreach (var x in new[] { "base.mkv", "ai.mkv", "faces.mkv", "safe.mkv" }) try { File.Delete(Path.Combine(dir, x)); } catch { }
                }
                // 5. final encode
                string list = Path.Combine(dir, "list.txt"); File.WriteAllText(list, string.Join("\n", segs.Select(s => "file '" + Path.GetFileName(s) + "'").ToArray()) + "\n"); string ext = Path.GetExtension(outPath).ToLowerInvariant(), snd = " -map 1:a? " + Enc5.Audio(j, ext) + " -map_metadata 1 -map_chapters 1" + (ext == ".mp4" ? " -movflags +faststart" : "");
                if (o.Smart) { string mid = Path.Combine(dir, "mid.mkv"); int c = Fx.Run("-f concat -safe 0 -i " + Fx.Q(list) + " -i " + Fx.Q(j.Path) + " -map 0:v:0 -map 1:a? -c copy " + Fx.Q(mid), j.Duration, null, null, cancel, out err); if (c != 0) return c; return SmartEncode2.Run(Fx.Info(mid), new Se2Goal { Score = 96 }, outPath, Path.Combine(dir, "smart"), p => prog(0.9 + 0.1 * p), log, cancel, out err); }
                log("Final encode"); return Fx.Run("-f concat -safe 0 -i " + Fx.Q(list) + " -i " + Fx.Q(j.Path) + " -map 0:v:0 " + Enc5.Args(o.Codec, o.Quality) + snd + " " + Fx.Q(outPath), j.Duration, p => prog(0.9 + 0.1 * p), l => { }, cancel, out err);
            }
            catch (Exception ex) { err = ex.Message; return -2; }
            finally { if (work == null) try { Directory.Delete(dir, true); } catch { } }
        }
        public static string Time(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return t.TotalHours >= 1 ? (int)t.TotalHours + " h " + t.Minutes.ToString("00") + " min" : t.TotalMinutes >= 1 ? (int)Math.Ceiling(t.TotalMinutes) + " min" : (int)Math.Ceiling(t.TotalSeconds) + " s"; }

        /// Adaptive fusion: safe picture + AI picture, with a weight for every block: lower on texts, on the parts the model invented, and when it flickers.
        static int Fuse(string bas, string ai, string safeVf, string dst, List<Ap3Scene> g, Ap3Plan r, Ap3Options o, double lim, string rate, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            // measure on three moments of each scene first: how much is invented, how stable is the result
            int bw = r.P.W - r.P.W % 2, bh = r.P.H - r.P.H % 2; while (bw > 1000) { bw = bw / 2 - bw / 2 % 2; bh = bh / 2 - bh / 2 % 2; } int f0 = g[0].A.F0;
            foreach (var s in g)
            {
                double inv = 0, fk = 0; int k = 0; foreach (double t in s.A.Frames > 60 ? new[] { 0.2, 0.5, 0.8 } : new[] { 0.5 }) { double at = (s.A.F0 - f0 + s.A.Frames * t) / r.P.Fps; if (cancel()) { err = "Cancelled."; return -1; } var a = FrameLab.Grab(ai, at, 3, null, bw, bh); var b = FrameLab.Grab(bas, at, 3, null, bw, bh); if (a.Count == 0 || b.Count == 0) continue; var q = AiMeasure.Compare(a, b); inv += q.Invented / 100; fk += q.Flicker; k++; }
                if (k > 0) { s.Invented = inv / k; s.Flicker = fk / k; } double w = o.Mode == "fidelity" ? 0.7 : 1; if (s.Invented > lim) w *= Math.Max(0.35, 1 - (s.Invented - lim) * 2.2); if (s.Flicker > 1.35) w *= Math.Max(0.5, 1 - (s.Flicker - 1.35) * 0.5); s.Weight = w;
                log("Scene " + s.A.Index + ": " + (s.Invented * 100).ToString("0.0") + " % of the picture does not follow the source, stability ×" + s.Flicker.ToString("0.00") + " → model strength " + (w * 100).ToString("0") + " %" + (s.Invented > 0.005 ? ", source kept in those places" : ""));
            }
            int cols = 0, rows = 0; float[] map = null, held = null; int mapN = -100; LabFrame prev = null, prevSafe = null; int W = r.OW, H = r.OH; double tw = o.Mode == "fidelity" ? 0 : o.Mode == "max" ? 0.6 : 0.3;
            return FrameLab.Zip(bas, safeVf, ai, "scale=" + W + ":" + H + ",setsar=1", W, H, rate, (safe, a, n) =>
            {
                var s = g.LastOrDefault(x => x.A.F0 <= n + f0) ?? g[0]; bool cut = g.Any(x => x.A.F0 == n + f0); if (cut) { prev = null; held = null; }
                if (n - mapN >= 3 || cut) { mapN = n; var sa = Small(a, bw, bh); var ss = Small(safe, bw, bh); int c2, r2; AiMeasure.Invented(sa, ss, out map, out c2, out r2); cols = c2; rows = r2; map = FrameLab.Box(map.Select(v => v > 0.35f ? Math.Min(1f, v * 1.4f) : 0f).ToArray(), cols, rows, 1); if (held != null && held.Length == map.Length) for (int i = 0; i < map.Length; i++) map[i] = Math.Max(map[i], held[i] * 0.7f); held = map; }      // rises at once, falls slowly: no pumping
                var o2 = new LabFrame(W, H) { N = n }; float gw = (float)s.Weight; bool still = s.Flicker > 1.2 && prev != null; float mix = still ? (float)Math.Min(0.45, (s.Flicker - 1.2) * 0.8) : 0; var tb = s.TextBox;
                FrameLab.Rows(H, (y0, y1) =>
                {
                    for (int y = y0; y < y1; y++)
                    {
                        float ny = y / (float)H, my = (y + 0.5f) * rows / H - 0.5f;
                        for (int x0 = 0; x0 < W; x0 += 8)
                        {
                            float nx = (x0 + 4) / (float)W, wt = gw * (1 - 0.92f * Math.Min(1, MotionRepairNode.Bil(map, cols, rows, (x0 + 4f) * cols / W - 0.5f, my))); foreach (var t in tb) if (nx >= t.X - 0.01f && nx <= t.Right + 0.01f && ny >= t.Y - 0.01f && ny <= t.Bottom + 0.01f) { wt = Math.Min(wt, (float)tw); break; }
                            for (int x = x0; x < Math.Min(W, x0 + 8); x++)
                            {
                                int i = y * W + x; float v = safe.Y[i] + wt * (a.Y[i] - safe.Y[i]); if (still) { float ch = Math.Abs(safe.Y[i] - prevSafe.Y[i]); if (ch < 24) v += mix * (1 - ch / 24) * (prev.Y[i] - v); } o2.Y[i] = FrameLab.U10(v);
                                if ((x & 1) == 0 && (y & 1) == 0) { int q = y / 2 * o2.CW + x / 2; o2.U[q] = FrameLab.U10(safe.U[q] + wt * (a.U[q] - safe.U[q])); o2.V[q] = FrameLab.U10(safe.V[q] + wt * (a.V[q] - safe.V[q])); }
                            }
                        }
                    }
                });
                prev = o2; prevSafe = safe; return o2;
            }, "-map 0:v:0 -an " + AiRun.Lossless, dst, g.Sum(x => x.A.Frames), prog, cancel, out err);
        }
        static LabFrame Small(LabFrame f, int w, int h)
        {
            var o = new LabFrame(w, h) { N = f.N }; FrameLab.Rows(h, (a, b) => { for (int y = a; y < b; y++) { int y0 = y * f.H / h, y1 = Math.Max(y0 + 1, (y + 1) * f.H / h); for (int x = 0; x < w; x++) { int x0 = (int)((long)x * f.W / w), x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * f.W / w)), s = 0, n = 0; for (int yy = y0; yy < y1; yy++) for (int xx = x0; xx < x1; xx++) { s += f.Y[yy * f.W + xx]; n++; } o.Y[y * w + x] = (ushort)(s / n); } } }); return o;
        }
    }
}
