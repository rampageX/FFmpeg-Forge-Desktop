using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 5.0 — final encoders offered by the 5.0 studios.
    public static class Enc5
    {
        public static readonly string[] Keys = { "h265", "h264", "av1", "nvh265", "nvav1", "prores", "ffv1" };
        public static readonly string[] Names = { "HEVC 10-bit (x265)", "H.264 (x264, plays everywhere)", "AV1 10-bit (SVT-AV1)", "HEVC 10-bit (NVIDIA)", "AV1 10-bit (NVIDIA)", "ProRes 422 HQ (editing)", "FFV1 (lossless archive)" };
        public static string Ext(string k) { return k == "prores" ? ".mov" : k == "ffv1" ? ".mkv" : ".mp4"; }
        public static string Args(string k, int q)
        {
            if (k == "prores") return "-c:v prores_ks -profile:v 3 -vendor apl0 -pix_fmt yuv422p10le"; if (k == "ffv1") return AiRun.Lossless;
            var c = SmartEncode.Find(k); if (c == null || (c.Gpu && !SmartEncode.Usable(c))) c = SmartEncode.Find(k == "nvav1" ? "av1" : "h265"); return c.Args(q > 0 ? q : 18, 3, "mp4");
        }
        /// Sound for the output file: copied when the container accepts it.
        public static string Audio(Job j, string ext)
        {
            if (!j.HasAudio) return "-an"; string c = (j.AudioCodec ?? "").ToLowerInvariant(); if (ext == ".mkv") return "-c:a copy"; if (ext == ".mov") return c.StartsWith("pcm") || c == "aac" ? "-c:a copy" : "-c:a pcm_s24le";
            return c == "aac" || c == "ac3" || c == "eac3" || c == "mp3" ? "-c:a copy" : "-c:a aac -b:a 256k";
        }
    }

    public class R3Settings
    {
        public Dictionary<string, double> On = new Dictionary<string, double>();       // engine -> strength 0..1
        public string Standard = "auto", Model = "none", Codec = "h265", FaceModel = "gfpgan", Preset = "";      // Standard: auto, pal, secam, ntsc
        public int BoxW, BoxH, Quality = 17;
        public double Get(string k) { double v; return On.TryGetValue(k, out v) ? v : 0; }
        public R3Settings Clone() { return Parse(Write()); }
        public Dictionary<string, object> Write() { return new Dictionary<string, object> { { "on", On.ToDictionary(k => k.Key, k => (object)k.Value) }, { "standard", Standard }, { "model", Model }, { "codec", Codec }, { "face", FaceModel }, { "preset", Preset }, { "w", BoxW }, { "h", BoxH }, { "q", Quality } }; }
        public static R3Settings Parse(object o)
        {
            var r = new R3Settings(); var d = o as Dictionary<string, object>; if (d == null) return r; object on; if (d.TryGetValue("on", out on) && on is Dictionary<string, object>) foreach (var kv in (Dictionary<string, object>)on) { double v = Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture); if (Restoration3.Engines.Any(e => e.Key == kv.Key)) r.On[kv.Key] = Math.Max(0, Math.Min(1, v)); }
            r.Standard = MiniJson.Str(d, "standard") ?? "auto"; r.Model = MiniJson.Str(d, "model") ?? "none"; r.Codec = MiniJson.Str(d, "codec") ?? "h265"; r.FaceModel = MiniJson.Str(d, "face") ?? "gfpgan"; r.Preset = MiniJson.Str(d, "preset") ?? "";
            r.BoxW = (int)MiniJson.Num(d, "w", 0); r.BoxH = (int)MiniJson.Num(d, "h", 0); r.Quality = (int)MiniJson.Num(d, "q", 17); return r;
        }
    }

    /// 5.0 — Forge Restoration Studio 3.0: ten engines on FrameLab (no Python needed), plus the AI models that are installed.
    public static class Restoration3
    {
        public class Engine { public string Key, Name, Desc, Icon; public double Def; }
        public static readonly Engine[] Engines =
        {
            new Engine { Key = "vhs", Name = "Forge VHS Ultimate", Desc = "Advanced restoration of PAL, SECAM and NTSC tapes", Icon = "film", Def = 0.6 },
            new Engine { Key = "film", Name = "Forge Film Restore", Desc = "Removes scratches and dust along the motion", Icon = "clapper", Def = 0.6 },
            new Engine { Key = "face", Name = "Forge Face Preserve", Desc = "Restores faces and keeps the identity", Icon = "ai", Def = 0.6 },
            new Engine { Key = "chroma", Name = "Forge Chroma AI", Desc = "Rebuilds colour detail from the picture", Icon = "sliders", Def = 0.6 },
            new Engine { Key = "flicker", Name = "Forge Anti-Flicker", Desc = "Adaptive correction of the flicker", Icon = "bolt", Def = 0.7 },
            new Engine { Key = "motion", Name = "Forge Motion Repair", Desc = "Rebuilds damaged frames and blocks", Icon = "wave", Def = 0.5 },
            new Engine { Key = "grain", Name = "Forge Grain Match", Desc = "Gives back the original film grain", Icon = "denoise", Def = 0.8 },
            new Engine { Key = "dvd", Name = "Forge DVD Remaster", Desc = "Complete restoration of DVDs", Icon = "disc", Def = 0.6 },
            new Engine { Key = "halo", Name = "Forge Anti-Halo", Desc = "Removes sharpening halos", Icon = "sparkle", Def = 0.6 },
            new Engine { Key = "texture", Name = "Forge Texture Recovery", Desc = "Recovers textures without smoothing", Icon = "stack", Def = 0.5 },
        };
        public static readonly string[] PresetNames = { "VHS tape", "DVD", "Super 8 film", "16 / 35 mm film", "Old photo film, faces", "Web video", "Custom" };
        public static R3Settings Preset(int i)
        {
            var r = new R3Settings { Preset = PresetNames[Math.Max(0, Math.Min(PresetNames.Length - 1, i))] };
            switch (i)
            {
                case 0: r.On["vhs"] = 0.6; r.On["face"] = 0.6; break;
                case 1: r.On["dvd"] = 0.6; r.BoxW = 1920; r.BoxH = 1080; break;
                case 2: r.On["film"] = 0.7; r.On["flicker"] = 0.8; r.On["motion"] = 0.5; r.On["texture"] = 0.5; r.On["grain"] = 0.6; break;
                case 3: r.On["film"] = 0.55; r.On["flicker"] = 0.6; r.On["motion"] = 0.4; r.On["grain"] = 0.9; break;
                case 4: r.On["film"] = 0.6; r.On["flicker"] = 0.6; r.On["face"] = 0.7; r.On["chroma"] = 0.4; break;
                case 5: r.On["chroma"] = 0.4; r.On["texture"] = 0.6; r.On["halo"] = 0.5; break;
            }
            return r;
        }

        public class Plan { public string PreVf, PostVf; public List<LabNode> Nodes = new List<LabNode>(); public GrainNode Grain; public int W, H, FpsNum, FpsDen; public string Fields = "progressive", Standard = ""; public double Fps { get { return (double)FpsNum / FpsDen; } } }

        /// Broadcast standard of a tape: from the frame rate and the lines; SECAM is recognised by its colour streaks.
        public static string DetectStandard(Job j, Func<bool> cancel)
        {
            double f = j.FpsDen > 0 ? (double)j.FpsNum / j.FpsDen : 25; if (Math.Abs(f - 29.97) < 0.1 || Math.Abs(f - 59.94) < 0.1 || j.Height == 480 || j.Height == 486) return "ntsc"; double fire = 0; long n = 0; int w = j.Width - j.Width % 2, h = j.Height - j.Height % 4;
            for (int s = 0; s < 4 && !cancel(); s++) foreach (var fr in FrameLab.Grab(j.Path, j.Duration * (s + 0.5) / 4, 1, null, w, h))
                    foreach (var p in new[] { fr.U, fr.V }) for (int y = 2; y < fr.CH - 2; y++) for (int x = 0; x < fr.CW; x++) { int i = y * fr.CW + x, u = p[i - 2 * fr.CW], d = p[i + 2 * fr.CW]; if (Math.Abs(u - d) < 24 && Math.Abs(p[i] - (u + d) / 2) > 60) fire++; n++; }
            return n > 0 && fire / n > 0.004 ? "secam" : "pal";
        }

        public static Plan Build(Job j, R3Settings s, bool preview, Action<string> log, Func<bool> cancel)
        {
            var p = new Plan(); var pre = new List<string>(); double vhs = s.Get("vhs"), dvd = s.Get("dvd"); p.FpsNum = j.FpsNum > 0 ? j.FpsNum : 25; p.FpsDen = j.FpsDen > 0 ? j.FpsDen : 1;
            string det = ""; bool flag = !string.IsNullOrEmpty(j.FieldOrder) && j.FieldOrder != "progressive" && j.FieldOrder != "unknown"; string ft = "progressive";
            if (vhs > 0 || dvd > 0 || flag) { ft = RestoreScan.ScanField(j, cancel, out det); if (ft == "unknown") ft = flag ? (j.FieldOrder.StartsWith("b") ? "interlaced-bff" : "interlaced-tff") : "progressive"; }
            p.Fields = ft;
            if (ft == "telecine") { pre.Add(AiUpscale.Ivtc); p.FpsNum *= 4; p.FpsDen *= 5; }
            else if (ft.StartsWith("interlaced") || ft == "mixed")
            {
                bool dbl = vhs > 0 && ft != "mixed"; pre.Add("bwdif=mode=" + (dbl ? "send_field" : "send_frame") + ":parity=" + (ft.EndsWith("bff") ? "bff" : ft.EndsWith("tff") ? "tff" : "auto") + (ft == "mixed" ? ":deint=interlaced" : "")); if (dbl) p.FpsNum *= 2;
            }
            if (ft != "progressive") log("Fields: " + ft + " — " + (ft == "telecine" ? "the film frames are recovered" : "deinterlaced to " + p.Fps.ToString("0.##") + " frames per second"));
            if (vhs > 0) { p.Standard = s.Standard == "auto" ? DetectStandard(j, cancel) : s.Standard; log("Tape standard: " + p.Standard.ToUpperInvariant() + (s.Standard == "auto" ? " (detected)" : "")); int rows = Math.Max(4, (int)Math.Round(j.Height * 0.014 * (0.7 + vhs))); rows += rows % 2; pre.Add("fillborders=bottom=" + rows + ":mode=smear"); }
            if (dvd > 0) pre.Add("deblock=filter=" + (dvd > 0.7 ? "strong" : "weak") + ":block=8");
            double sar = AiUpscale.Sar(j); FrameLab.WorkSize(j, sar, true, out p.W, out p.H); p.PreVf = pre.Count > 0 ? string.Join(",", pre.ToArray()) : null;
            double fl = Math.Max(s.Get("flicker"), vhs * 0.35), mo = Math.Max(s.Get("motion"), vhs * 0.7), fi = s.Get("film"), ch = Math.Max(s.Get("chroma"), Math.Max(vhs, dvd * 0.55)), tx = Math.Max(s.Get("texture"), Math.Max(vhs * 0.45, dvd * 0.6)), dn = Math.Max(s.Get("texture") * 0.7, Math.Max(vhs * 1.1, dvd * 0.7)), ha = Math.Max(s.Get("halo"), Math.Max(vhs * 0.7, dvd * 0.65)), fc = s.Get("face"), gr = s.Get("grain");
            Dictionary<int, LabFrame> tap = null; bool work = tx > 0 || ha > 0 || ch > 0;
            // the order matters: brightness first (so the motion search is not fooled), then damage, colour, noise, outlines
            if (fl > 0) p.Nodes.Add(new AntiFlickerNode(Math.Min(1, fl))); if (mo > 0) p.Nodes.Add(new MotionRepairNode(Math.Min(1, mo))); if (fi > 0 || vhs > 0) p.Nodes.Add(new FilmRestoreNode(Math.Min(1, Math.Max(fi, vhs * 0.6)), fi > 0) { Name = fi > 0 ? "Film Restore" : "Drop-out repair" }); if (ch > 0) p.Nodes.Add(new ChromaNode(Math.Min(1, ch), p.Standard == "secam"));
            FaceTrack ftk = null; if (fc > 0 && work && (tx > 0 || ha > 0)) { tap = new Dictionary<int, LabFrame>(); ftk = new FaceTrack(tap); p.Nodes.Add(ftk); }
            if (tx > 0) p.Nodes.Add(new TextureNode(Math.Min(1, tx), Math.Min(1, dn))); if (ha > 0) p.Nodes.Add(new AntiHaloNode(Math.Min(1, ha)));
            if (ftk != null) p.Nodes.Add(new ProtectNode(ftk.At, 0.25 + 0.35 * fc, tap)); if (gr > 0) p.Grain = new GrainNode(gr);
            if (dvd > 0 || vhs > 0) p.PostVf = "deband=1thr=0.012:2thr=0.012:3thr=0.012:range=12:blur=1"; return p;
        }

        /// Finds the faces every few frames on the way and keeps the frames of the original for ProtectNode.
        internal class FaceTrack : LabNode
        {
            readonly Dictionary<int, LabFrame> tap; readonly SortedDictionary<int, List<RectangleF>> seen = new SortedDictionary<int, List<RectangleF>>(); int last = -1000; public int Count;
            public FaceTrack(Dictionary<int, LabFrame> t) { tap = t; Name = "Face Preserve"; }
            public override string Report() { return "Face Preserve: " + Count + " face positions protected (YuNet detector)"; }
            public override LabFrame Process(LabFrame[] win)
            {
                var f = win[0]; lock (tap) tap[f.N] = f;
                if (f.N - last >= 8 || f.Cut || f.N < last)
                {
                    last = f.N; int w = 640, h = Math.Max(64, (int)Math.Round(640.0 * f.H / f.W / 32) * 32); if (h > 900) { h = 640; w = Math.Max(64, (int)Math.Round(640.0 * f.W / f.H / 32) * 32); }
                    var b = new byte[w * h * 3]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            int sx = x * f.W / w, sy = y * f.H / h; float Y = (f.Y[sy * f.W + sx] - 64) * 1.1644f / 4; int c = Math.Min(f.CH - 1, sy / 2) * f.CW + Math.Min(f.CW - 1, sx / 2); float u = (f.U[c] - 512) / 4f, v = (f.V[c] - 512) / 4f; int o = (y * w + x) * 3; b[o] = Cl(Y + 2.017f * u); b[o + 1] = Cl(Y - 0.392f * u - 0.813f * v); b[o + 2] = Cl(Y + 1.596f * v);
                        }
                    var l = RegionAi.Faces(b, w, h, 0.55f).Select(x => x.Box).ToList(); lock (seen) { seen[f.N] = l; if (seen.Count > 40) seen.Remove(seen.Keys.First()); } Count += l.Count;
                }
                return f;
            }
            static byte Cl(float v) { return (byte)(v < 0 ? 0 : v > 255 ? 255 : v); }
            public List<RectangleF> At(int n) { lock (seen) { if (seen.Count == 0) return null; int k = seen.Keys.LastOrDefault(x => x <= n); List<RectangleF> l; return seen.TryGetValue(k, out l) ? l : null; } }
        }

        /// Scene changes (seconds) of the part to process.
        public static List<double> Cuts(string path, double from, double len, string preVf, Func<bool> cancel)
        {
            var l = new List<double>(); Fx.Scan("-loglevel info " + (from > 0 ? "-ss " + Fx.F(from) + " " : "") + (len > 0 ? "-t " + Fx.F(len) + " " : "") + "-i " + Fx.Q(path) + " -map 0:v:0 -an -sn -vf \"" + (string.IsNullOrEmpty(preVf) ? "" : preVf + ",") + "scale=320:-2,format=yuv420p,scdet=threshold=12\" -f null -",
                x => { var m = Regex.Match(x, @"lavfi\.scd\.time:\s*([\d.]+)"); if (m.Success) l.Add(Fx.D(m.Groups[1].Value)); }, cancel); return l;
        }

        /// The picture at a given time, before and after (real engines on a few frames around it).
        public static void Preview(Job j, R3Settings s, double at, Func<bool> cancel, Action<string> log, out Bitmap before, out Bitmap after)
        {
            before = after = null; var p = Build(j, s, true, log, cancel); int w = p.W, h = p.H; if (w > 1280) { h = (int)Math.Round(h * 1280.0 / w / 2) * 2; w = 1280; }
            var ctx = new LabContext { Src = j, PreVf = p.PreVf, W = w, H = h, Fps = p.Fps, From = Math.Max(0, at - 3), Duration = Math.Min(6, Math.Max(0.5, j.Duration - Math.Max(0, at - 3))), Cancel = cancel, Log = log };
            // the flicker needs a few seconds of context, the other engines a few frames
            foreach (var n in p.Nodes) { if (cancel()) return; n.Prepare(ctx); }
            int back = 6; double t0 = Math.Max(0, at - back / p.Fps); var fr = FrameLab.Grab(j.Path, t0, back * 2 + 1, p.PreVf, w, h); if (fr.Count == 0 || cancel()) return; int off = (int)Math.Round((t0 - ctx.From) * p.Fps); foreach (var f in fr) f.N += off; int mid = Math.Min(fr.Count - 1, (int)Math.Round((at - t0) * p.Fps));
            before = FrameLab.ToBitmap(fr[mid]); var o = FrameLab.Preview(fr, p.Nodes, mid); if (p.Grain != null && !cancel()) { p.Grain.Prepare(ctx); o.N = 1; o = p.Grain.Process(new[] { o }); } after = FrameLab.ToBitmap(o);
            foreach (var n in p.Nodes) { var r = n.Report(); if (r != null) log(r); } if (p.Grain != null) log(p.Grain.Report());
        }

        public static string FaceMissing(string model) { return !AiDenoise.Ready ? "AI runtime not installed" : model == "codeformer" ? (AiExtras.CodeFormer ? null : "CodeFormer is not installed") : AiExtras.Gfpgan ? null : "GFPGAN is not installed"; }

        /// Complete restoration of one file. work: folder kept between runs when it is given (a stopped task continues after its finished stages).
        public static int Run(Job j, R3Settings s, string outPath, string work, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            err = null; string dir = work ?? Fx.TempDir(Path.Combine("restore3", Guid.NewGuid().ToString("N").Substring(0, 8))); Directory.CreateDirectory(dir);
            try
            {
                if (s.On.Count(k => k.Value > 0) == 0 && s.BoxW == 0) { err = "No engine is switched on."; return 2; }
                var p = Build(j, s, false, log, cancel); int ow, oh; AiRun.Fit(p.W, p.H, s.BoxW, s.BoxH, out ow, out oh); bool up = ow != p.W || oh != p.H; string model = up ? s.Model : "none"; if (up && (model == "none" || string.IsNullOrEmpty(model))) model = "fhq"; if (model == "auto") { model = PickModel(p, ow); log("Upscaling model chosen: " + AiRun.Find(model).Name); }
                var am = AiRun.Find(model); if (am != null && AiRun.Missing(am) != null) { log(am.Name + ": " + AiRun.Missing(am) + " — Forge HQ is used instead."); model = "fhq"; am = AiRun.Find(model); }
                bool faceAi = s.Get("face") > 0 && FaceMissing(s.FaceModel) == null; if (s.Get("face") > 0 && !faceAi) log("Face Preserve: " + FaceMissing(s.FaceModel) + " — faces are protected from the other engines, not rebuilt.");
                bool aiUp = up && am != null && am.Family != "ff", grainLast = p.Grain != null && up; string ext = Path.GetExtension(outPath).ToLowerInvariant(), fin = Enc5.Args(s.Codec, s.Quality) + " " + Enc5.Audio(j, ext) + (ext == ".mp4" ? " -movflags +faststart" : "") + " -map_metadata 1";
                int stages = 1 + (faceAi ? 1 : 0) + (aiUp ? 1 : 0) + (grainLast ? 1 : 0), done = 0; Func<double, Action<double>> part = x => (v => prog((done + v) / stages));
                bool one = !faceAi && !aiUp && !grainLast; if (p.Grain != null && !grainLast) { if (!faceAi) p.Nodes.Add(p.Grain); else grainLast = true; if (grainLast) stages++; }
                var ctx = new LabContext { Src = j, PreVf = p.PreVf, W = p.W, H = p.H, Fps = p.Fps, Duration = j.Duration, Cancel = cancel, Log = log };
                string cur = one ? outPath : Path.Combine(dir, "1-restored.mkv"), okf = cur + ".ok"; one = one && !(faceAi || aiUp || grainLast);
                string upVf = up && !aiUp ? AiRun.FitFilter(p.W, ow, oh, true) : null; string post = p.PostVf; string ovf = string.Join(",", new[] { upVf, post }.Where(x => !string.IsNullOrEmpty(x)).ToArray()); if (ovf.Length > 0) ovf = "-vf \"" + ovf + (one ? "" : ",format=yuv420p10le") + "\" ";
                if (one || !File.Exists(okf))
                {
                    if (p.Nodes.Any(n => n.Radius > 0)) { log("Looking for the scene changes…"); ctx.Cuts = Cuts(j.Path, 0, 0, p.PreVf, cancel); log(ctx.Cuts.Count + " scene changes"); }
                    foreach (var n in p.Nodes) { if (cancel()) { err = "Cancelled."; return -1; } log("Measuring: " + n.Name); n.Prepare(ctx); }
                    log("Restoring at " + p.W + "×" + p.H + ", " + p.Fps.ToString("0.###") + " fps (" + string.Join(" → ", p.Nodes.Select(n => n.Name).Distinct().ToArray()) + ")");
                    int c = FrameLab.Run(ctx, p.Nodes, p.FpsNum, p.FpsDen, 0, "-map 0:v:0 -map 1:a? " + ovf + (one ? fin : AiRun.Lossless + " -c:a copy"), cur, part(0), out err); if (c != 0) return c; foreach (var n in p.Nodes) { var r = n.Report(); if (r != null) log(r); } if (!one) File.WriteAllText(okf, "1");
                }
                else log("Restored picture found from the previous run: continuing after it.");
                done++; if (one) { prog(1); return 0; }
                if (faceAi)
                {
                    string f2 = Path.Combine(dir, "2-faces.mkv"); if (!File.Exists(f2 + ".ok")) { int c = Faces(cur, f2, s, part(0), log, cancel, out err); if (c < 0) return c; if (c == 0) { File.WriteAllText(f2 + ".ok", "1"); cur = f2; } else { log("Face Preserve could not run (" + (err ?? "").Split('\n')[0] + "): continuing without the face model."); err = null; } } else cur = f2; done++;
                }
                bool last = !grainLast;
                if (aiUp)
                {
                    string f3 = last ? outPath : Path.Combine(dir, "3-upscaled.mkv"); if (last || !File.Exists(f3 + ".ok")) { var cj = Fx.Info(cur); cj.FpsNum = p.FpsNum; cj.FpsDen = p.FpsDen; string tmp = last ? Path.Combine(dir, "3-upscaled.mkv") : f3; int c = AiRun.Video(cj, model, ow, oh, last ? Enc5.Args(s.Codec, s.Quality) : AiRun.Lossless, last ? Path.Combine(dir, "3-final.mkv") : tmp, true, part(0), log, cancel, out err); if (c != 0) return c; if (last) { c = Mux(Path.Combine(dir, "3-final.mkv"), j, outPath, ext, cancel, out err); if (c != 0) return c; } else File.WriteAllText(f3 + ".ok", "1"); } cur = f3; done++;
                }
                if (grainLast)
                {
                    var cj = Fx.Info(cur); if (!p.Grain.Measured) p.Grain.Measure(ctx); p.Grain.ScaleBy = Math.Max(1, cj.Width / (double)p.W) * 0.75 + 0.25; log(p.Grain.Report()); var c2 = new LabContext { Src = cj, W = cj.Width, H = cj.Height, Fps = p.Fps, Duration = j.Duration, Cancel = cancel, Log = log };
                    int c = FrameLab.Run(c2, new LabNode[] { p.Grain }, p.FpsNum, p.FpsDen, 0, "-map 0:v:0 -map 1:a? " + fin, outPath, part(0), out err); if (c != 0) return c; done++; last = true;
                }
                else if (!aiUp) { int c = Fx.Run("-i " + Fx.Q(cur) + " -i " + Fx.Q(j.Path) + " -map 0:v:0 -map 1:a? " + fin + " " + Fx.Q(outPath), j.Duration, part(0), l => { }, cancel, out err); if (c != 0) return c; }
                prog(1); return 0;
            }
            catch (Exception ex) { err = ex.Message; return -2; }
            finally { if (work == null) try { Directory.Delete(dir, true); } catch { } }
        }
        public static int Mux(string video, Job src, string outPath, string ext, Func<bool> cancel, out string err) { return Fx.Run("-i " + Fx.Q(video) + " -i " + Fx.Q(src.Path) + " -map 0:v:0 -map 1:a? -map_metadata 1 -map_chapters 1 -c:v copy " + Enc5.Audio(src, ext) + (ext == ".mp4" ? " -movflags +faststart" : "") + " " + Fx.Q(outPath), src.Duration, null, null, cancel, out err); }

        static string PickModel(Plan p, int ow) { double free = GpuEngine.FreeVram(); return AiRun.Ready.Where(m => !m.Manual && (m.MinGb <= free + 0.5 || m.MinGb == 0)).OrderByDescending(m => m.Compressed * 0.3 + m.Texture * 0.25 + m.Faithful * 0.35 + m.Temporal * 0.3 + (m.Key == "fhq" ? 0.1 : 0)).Select(m => m.Key).FirstOrDefault() ?? "fhq"; }

        /// Face model with identity control over a whole file (lossless result).
        public static int Faces(string src, string dst, R3Settings s, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            GpuEngine.Apply(); string name = AiExtras.WriteRestoreScript(false, s.FaceModel, false, true, 0, 0.3 + 0.6 * s.Get("face"), out err); if (name == null) return 2;
            var j = Fx.Info(src); var cs = new ConvSettings { Format = Formats.All.First(f => f.Kind == MediaKind.Video && f.Ext == "mkv") }; var st = CustomAi.BuildModel(j, cs, false, name, true, false, 0, 1.0, "faces", out err); if (st == null) return 2;
            try { Directory.CreateDirectory(st.TempDir); log("Face Preserve: " + (s.FaceModel == "codeformer" ? "CodeFormer (non-commercial)" : "GFPGAN") + " with identity check"); int c = Rtx.RunDriver(st.Plan, prog, l => { if (l.Contains("Face Preserve")) log(l.Trim()); }, cancel, out err); if (c == 0 && File.Exists(st.Intermediate)) { if (File.Exists(dst)) File.Delete(dst); File.Move(st.Intermediate, dst); return 0; } return cancel() ? -1 : c == 0 ? 3 : Math.Abs(c); }
            finally { AiDenoise.Cleanup(st); }
        }
    }
}
