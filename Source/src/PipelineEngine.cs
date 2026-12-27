using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace FFmpegForge
{
    // ====================================================================== model
    public class PNode
    {
        public int Id; public string Type, Name = ""; public float X, Y;
        public bool Bypass, Cache = true;
        public Dictionary<string, string> P = new Dictionary<string, string>();
        public string Get(string k, string def = "") { string v; return P.TryGetValue(k, out v) && v != null ? v : def; }
        public double Num(string k, double def) { double v = Fx.D(Get(k, "")); return double.IsNaN(v) ? def : v; }
        public int Int(string k, int def) { int v; return int.TryParse(Get(k, ""), out v) ? v : def; }
        public bool Bool(string k, bool def) { string v = Get(k, ""); return v == "" ? def : v == "1" || v == "true"; }
    }
    public class PLink { public int From, FromPort, To, ToPort; }
    public class PGroup { public string Title = "Group"; public RectangleF R; public int Color; }

    public class Pipeline
    {
        public string Name = "Untitled pipeline", Description = "", Author = "";
        public List<PNode> Nodes = new List<PNode>();
        public List<PLink> Links = new List<PLink>();
        public List<PGroup> Groups = new List<PGroup>();
        public int NextId { get { return Nodes.Count == 0 ? 1 : Nodes.Max(n => n.Id) + 1; } }
        public PNode Node(int id) { return Nodes.FirstOrDefault(n => n.Id == id); }

        public PNode Add(string type, float x, float y, params string[] kv)
        {
            var t = PipelineTypes.Get(type);
            var n = new PNode { Id = NextId, Type = type, Name = t != null ? t.Title : type, X = x, Y = y };
            if (t != null) foreach (var p in t.Params) n.P[p.Key] = PipelineTypes.Default(p);
            for (int i = 0; i + 1 < kv.Length; i += 2) n.P[kv[i]] = kv[i + 1];
            Nodes.Add(n);
            return n;
        }
        public void Link(PNode a, PNode b, int fromPort = 0, int toPort = 0)
        {
            Links.RemoveAll(l => l.To == b.Id && l.ToPort == toPort);
            Links.Add(new PLink { From = a.Id, FromPort = fromPort, To = b.Id, ToPort = toPort });
        }

        public string ToJson()
        {
            var root = new Dictionary<string, object> { { "format", "forge-pipeline" }, { "version", 1 }, { "app", AppInfo.NameAndVersion }, { "name", Name }, { "description", Description }, { "author", Author } };
            root["nodes"] = Nodes.Select(n => (object)new Dictionary<string, object> { { "id", n.Id }, { "type", n.Type }, { "name", n.Name }, { "x", (double)n.X }, { "y", (double)n.Y }, { "bypass", n.Bypass }, { "cache", n.Cache }, { "params", n.P.ToDictionary(k => k.Key, k => (object)k.Value) } }).ToList();
            root["links"] = Links.Select(l => (object)new Dictionary<string, object> { { "from", l.From }, { "fromPort", l.FromPort }, { "to", l.To }, { "toPort", l.ToPort } }).ToList();
            root["groups"] = Groups.Select(g => (object)new Dictionary<string, object> { { "title", g.Title }, { "x", (double)g.R.X }, { "y", (double)g.R.Y }, { "w", (double)g.R.Width }, { "h", (double)g.R.Height }, { "color", g.Color } }).ToList();
            return MiniJson.Write(root, true);
        }

        public static Pipeline FromJson(string json, out string error)
        {
            error = null;
            var d = MiniJson.Parse(json) as Dictionary<string, object>;
            if (d == null || MiniJson.Str(d, "format") != "forge-pipeline") { error = "Not an FFmpeg Forge pipeline (forge-pipeline JSON)."; return null; }
            var p = new Pipeline { Name = MiniJson.Str(d, "name") ?? "Pipeline", Description = MiniJson.Str(d, "description") ?? "", Author = MiniJson.Str(d, "author") ?? "" };
            var unknown = new List<string>();
            foreach (Dictionary<string, object> n in (d.ContainsKey("nodes") ? (List<object>)d["nodes"] : new List<object>()))
            {
                var node = new PNode { Id = (int)MiniJson.Num(n, "id", 0), Type = MiniJson.Str(n, "type"), Name = MiniJson.Str(n, "name") ?? "", X = (float)MiniJson.Num(n, "x", 0), Y = (float)MiniJson.Num(n, "y", 0),
                                       Bypass = n.ContainsKey("bypass") && n["bypass"] is bool && (bool)n["bypass"], Cache = !n.ContainsKey("cache") || !(n["cache"] is bool) || (bool)n["cache"] };
                if (PipelineTypes.Get(node.Type) == null) { unknown.Add(node.Type); continue; }
                var pr = n.ContainsKey("params") ? n["params"] as Dictionary<string, object> : null;
                if (pr != null) foreach (var kv in pr) node.P[kv.Key] = kv.Value == null ? "" : Convert.ToString(kv.Value, Fx.IC);
                p.Nodes.Add(node);
            }
            foreach (Dictionary<string, object> l in (d.ContainsKey("links") ? (List<object>)d["links"] : new List<object>()))
            {
                var link = new PLink { From = (int)MiniJson.Num(l, "from", 0), FromPort = (int)MiniJson.Num(l, "fromPort", 0), To = (int)MiniJson.Num(l, "to", 0), ToPort = (int)MiniJson.Num(l, "toPort", 0) };
                if (p.Node(link.From) != null && p.Node(link.To) != null) p.Links.Add(link);
            }
            foreach (Dictionary<string, object> g in (d.ContainsKey("groups") ? (List<object>)d["groups"] : new List<object>()))
                p.Groups.Add(new PGroup { Title = MiniJson.Str(g, "title") ?? "Group", R = new RectangleF((float)MiniJson.Num(g, "x", 0), (float)MiniJson.Num(g, "y", 0), (float)MiniJson.Num(g, "w", 200), (float)MiniJson.Num(g, "h", 120)), Color = (int)MiniJson.Num(g, "color", 0) });
            if (unknown.Count > 0) error = "Unknown node types skipped: " + string.Join(", ", unknown.Distinct().ToArray());
            return p;
        }
    }

    // ====================================================================== node types
    public class PType
    {
        public string Key, Title, Cat, Desc; public Color Color;
        public int Inputs = 1; public string[] Outputs = { "" };
        public bool Engine;                 // materialises a lossless intermediate (separate pass, cacheable)
        public List<TParam> Params = new List<TParam>();
        public PType Add(TParam p) { Params.Add(p); return this; }
    }

    public static class PipelineTypes
    {
        static readonly Color CIn = Color.FromArgb(84, 104, 140), CFf = Color.FromArgb(32, 128, 140), CAi = Color.FromArgb(120, 92, 170), CCol = Color.FromArgb(160, 120, 60),
                              CAud = Color.FromArgb(46, 140, 96), CLog = Color.FromArgb(190, 110, 40), COut = Color.FromArgb(52, 136, 100), CCode = Color.FromArgb(150, 70, 110);
        public static readonly string[] Props = { "height", "width", "frame rate", "duration (s)", "interlaced", "HDR", "has audio", "audio channels", "video codec", "bitrate (Mb/s)", "file name" };
        public static readonly string[] Ops = { ">", ">=", "<", "<=", "=", "≠", "contains" };
        public static readonly string[] Grades = { "Grade A of the main window", "Grade B of the main window", "Grade C of the main window", "Grade D of the main window", "This node's own grade (Edit…)" };

        static List<PType> all;
        public static List<PType> All
        {
            get
            {
                if (all != null) return all;
                var l = new List<PType>();
                Func<string, string, string, Color, string, PType> T = (k, t, c, col, d) => { var x = new PType { Key = k, Title = t, Cat = c, Color = col, Desc = d }; l.Add(x); return x; };
                // inputs / logic
                T("source", "Source video", "Input & logic", CIn, "Every file of the run, decoded by FFmpeg. Optional trim.").Inputs = 0;
                l[l.Count - 1].Add(TParam.Num("start", "Start (s)", 0, 86400, 0, 1, 2)).Add(TParam.Num("dur", "Duration (s, 0 = all)", 0, 86400, 0, 1, 2));
                var cond = T("condition", "Condition", "Input & logic", CLog, "Sends the video to 'yes' or 'no' depending on a property of the incoming video (measured on its file; FFmpeg filters still waiting to run are not counted).");
                cond.Outputs = new[] { "yes", "no" };
                cond.Add(TParam.Pick("prop", "Property", 4, Props)).Add(TParam.Pick("op", "Test", 4, Ops)).Add(TParam.Text("value", "Value", "1"));
                var join = T("join", "Join branches", "Input & logic", CLog, "Continues with whichever input is active (after a condition: 'yes' branch or 'no' branch).");
                join.Inputs = 2;
                T("cache", "Cache point", "Input & logic", CIn, "Writes a lossless intermediate here; a new run with the same upstream nodes reuses it instead of computing again.").Engine = true;
                // FFmpeg (merged into one pass)
                T("ffmpeg", "FFmpeg filters (video)", "FFmpeg", CFf, "Any FFmpeg video filter chain, e.g. hqdn3d=3,eq=contrast=1.05").Add(TParam.Text("chain", "Filter chain", "eq=contrast=1.05:saturation=1.1"));
                T("ffaudio", "FFmpeg filters (audio)", "FFmpeg", CFf, "Any FFmpeg audio filter chain, e.g. highpass=f=80,acompressor").Add(TParam.Text("chain", "Filter chain", "highpass=f=80"));
                T("deint", "Deinterlace (bwdif)", "FFmpeg", CFf, "Fast FFmpeg deinterlacing (use QTGMC for the best quality).").Add(TParam.Pick("mode", "Rate", 0, "Double rate (50 / 60p)", "Same rate (25 / 30p)"));
                T("denoise", "Denoise (FFmpeg)", "FFmpeg", CFf, "hqdn3d (fast) or nlmeans (strong, slow).").Add(TParam.Pick("algo", "Filter", 0, "hqdn3d", "nlmeans")).Add(TParam.Pick("str", "Strength", 1, "Light", "Medium", "Strong"));
                T("scale", "Scale", "FFmpeg", CFf, "Resize: FFmpeg Forge's upscalers (FSR, NIS, Anime4K… through libplacebo) or Lanczos to a height.")
                    .Add(TParam.Pick("type", "Scaler", 0, new[] { "Lanczos (to the height below)" }.Concat(Scaling.Types.Select(s => s.ToString())).ToArray())).Add(TParam.Num("factor", "Factor (upscalers)", 1, 4, 2, 0.5, 1)).Add(TParam.Num("height", "Height (Lanczos)", 144, 8640, 1080, 2));
                T("autocrop", "Remove black bars", "FFmpeg", CFf, "cropdetect on the incoming video; the crop is computed for each file.");
                T("fps", "Frame rate", "FFmpeg", CFf, "Change the frame rate: drop / duplicate frames, or motion interpolation (FFmpeg minterpolate, slow).").Add(TParam.Num("fps", "Frames per second", 1, 240, 60, 1, 3)).Add(TParam.Pick("mode", "Method", 0, "Drop / duplicate", "Motion interpolation"));
                T("sharpen", "Sharpen (CAS)", "FFmpeg", CFf, "Contrast-adaptive sharpening.").Add(TParam.Num("str", "Strength", 0, 1, 0.4, 0.05, 2));
                T("lut", "3D LUT", "FFmpeg", CCol, "Applies a .cube / .3dl LUT.").Add(TParam.File("file", "LUT file", "LUT|*.cube;*.3dl;*.dat;*.m3d;*.csp")).Add(TParam.Num("mix", "Strength (%)", 0, 100, 100));
                T("color", "Color Studio", "Color", CCol, "A Color Studio grade (wheels, curves, HSL, LUT, colour management, ACES / OpenColorIO, HDR → SDR).").Add(TParam.Pick("src", "Grade", 0, Grades)).Add(new TParam { Key = "grade", Label = "Own grade", Kind = "hidden" });
                T("loudnorm", "Loudness", "Audio", CAud, "Loudness normalisation (FFmpeg loudnorm, one pass).").Add(TParam.Pick("target", "Target", 0, "Streaming -16 LUFS", "EBU R128 -23 LUFS", "ATSC A/85 -24 LKFS", "Loud -14 LUFS"));
                T("audiolab", "Audio Lab", "Audio", CAud, "Audio Lab FFmpeg treatments: spectral denoise / RNNoise, declip, declick, vinyl, multiband compressor.")
                    .Add(TParam.Pick("dn", "Noise reduction", 1, "Off", "FFmpeg spectral (afftdn)", "RNNoise")).Add(TParam.Pick("str", "Strength", 1, "Light", "Balanced", "Strong")).Add(TParam.Bool("declip", "Declip")).Add(TParam.Bool("declick", "Declick / crackle")).Add(TParam.Bool("vinyl", "Vinyl restoration")).Add(TParam.Pick("mbc", "Multiband compressor", 0, "Off", "Gentle", "Broadcast", "Loud"));
                // engines (separate pass, lossless intermediate)
                T("qtgmc", "QTGMC", "Engines", CFf, "QTGMC deinterlacing (VapourSynth). bwdif when QTGMC is not installed.").Engine = true;
                l[l.Count - 1].Add(TParam.Pick("mode", "Rate", 0, "Double rate (50 / 60p)", "Same rate (25 / 30p)")).Add(TParam.Pick("order", "Field order", 0, "Automatic", "Top field first", "Bottom field first"));
                var seed = T("seedvr2", "SeedVR2", "AI", CAi, "SeedVR2 AI restoration / upscaling (ByteDance-Seed, Apache-2.0).");
                seed.Engine = true; seed.Add(TParam.Pick("size", "Output size", 8, SeedEngine.Sizes)).Add(TParam.Pick("model", "Model", 0, SeedEngine.Models.Select(m => m.ToString()).ToArray()));
                var rest = T("restore", "Restoration Studio", "AI", CAi, "Restoration Studio treatments for a kind of source (VHS, DVD, film, anime…); faces / colorization run the AI engine.");
                rest.Engine = true;
                rest.Add(TParam.Pick("src", "Source", 1, Restoration.SourceNames.Skip(1).Take(7).ToArray())).Add(TParam.Pick("str", "Strength", 1, "Light", "Balanced", "Strong")).Add(TParam.Bool("faces", "Faces (CodeFormer / GFPGAN)")).Add(TParam.Bool("colorize", "Colorize (black & white)")).Add(TParam.Bool("stab", "Stabilise"));
                var dn = T("aidenoise", "AI Denoiser", "AI", CAi, "SCUNet (built in) or a denoising model of the AI Denoiser, with temporal stabilisation.");
                dn.Engine = true; dn.Add(TParam.Pick("model", "Model", 0, AiDenoise.Models.Select(m => m.Label).ToArray()));
                var cai = T("customai", "AI model (library)", "AI", CAi, "Any model of the Python / ONNX AI library (Real-ESRGAN, your own .pth / .onnx…).");
                cai.Engine = true; cai.Add(TParam.Text("model", "Model file name (library)", "RealESRGAN_x4plus.pth")).Add(TParam.Num("factor", "Output factor (0 = model's own)", 0, 8, 2, 0.5, 1));
                var rife = T("rife", "RIFE", "AI", CAi, "RIFE ×2 frame interpolation (rife-ncnn-vulkan, any Vulkan GPU): 25 → 50, 30 → 60 fps.");
                rife.Engine = true;
                var vis = T("vision", "AI vision", "AI", CAi, "Forge Toolbox AI vision: blur faces / licence plates, remove the background, depth map.");
                vis.Engine = true; vis.Add(TParam.Pick("op", "Operation", 0, "Blur faces", "Blur licence plates", "Blur faces + plates", "Remove background (green)", "Remove background (blur)", "Depth map"));
                var vs = T("vapoursynth", "VapourSynth script", "Code", CCode, "A VapourSynth script; 'src' is the incoming video. Installed with QTGMC.");
                vs.Engine = true; vs.Add(new TParam { Key = "code", Label = "Script", Kind = "code", DefS = Integrations.VpyTemplate });
                var py = T("python", "Python node", "Code", CCode, "Your own Python code on every frame: def process(frame, t, index, params) → frame (NumPy RGB). Runs in the AI runtime.");
                py.Engine = true; py.Add(new TParam { Key = "code", Label = "Code", Kind = "code", DefS = PythonTemplate }).Add(TParam.Text("params", "Parameters (key=value; …)", "strength=0.5"));
                // outputs
                var o = T("output", "Encoder / output", "Output", COut, "Encodes the result (FFmpeg Forge's formats and encoders). Several outputs can run from the same pipeline.");
                o.Outputs = new string[0];
                o.Add(TParam.Pick("format", "Format", 0, OutFormats)).Add(TParam.Pick("vcodec", "Video codec", 0, Formats.VideoCodecs.Select(c => c.Label).ToArray())).Add(TParam.Pick("quality", "Quality", 1, "Maximum", "Very high", "Balanced", "Compact", "Very compact"))
                 .Add(TParam.Num("akbps", "Audio kb/s (0 = auto)", 0, 1024, 0, 32)).Add(TParam.Text("suffix", "File name suffix", " (pipeline)")).Add(TParam.Folder("dir", "Folder (empty = next to the source)"));
                all = l;
                return l;
            }
        }

        public static string[] OutFormats { get { return Formats.All.Where(f => f.Kind == MediaKind.Video || f.Kind == MediaKind.Audio).Select(f => f.Label).ToArray(); } }

        public static PType Get(string key) { return All.FirstOrDefault(t => t.Key == key); }

        public static string Default(TParam p)
        {
            switch (p.Kind)
            {
                case "choice": return p.DefI.ToString();
                case "bool": return p.DefB ? "1" : "0";
                case "num": return Fx.F(p.Def);
                default: return p.DefS ?? "";
            }
        }

        public const string PythonTemplate =
            "# FFmpeg Forge Python node. 'frame' is a NumPy array (height x width x 3, RGB, uint8).\n" +
            "# Return the new frame (any size: the first frame decides the output size). np is NumPy.\n" +
            "# params: the 'Parameters' field of the node (strings), e.g. strength=0.5\n\n" +
            "def setup(params, width, height, fps):\n" +
            "    pass\n\n" +
            "def process(frame, t, index, params):\n" +
            "    s = float(params.get('strength', '0.5'))\n" +
            "    gray = frame.mean(axis=2, keepdims=True)\n" +
            "    return frame * (1 - s) + gray * s          # example: partial desaturation\n";

        /// One-line description of a node's settings (shown under its title).
        public static string Summary(PNode n)
        {
            var t = Get(n.Type); if (t == null) return "";
            switch (n.Type)
            {
                case "source": return n.Num("dur", 0) > 0 ? "trim " + Fx.F(n.Num("start", 0)) + " s +" + Fx.F(n.Num("dur", 0)) + " s" : "files of the run";
                case "condition": return Props[Math.Min(Props.Length - 1, n.Int("prop", 0))] + " " + Ops[Math.Min(Ops.Length - 1, n.Int("op", 0))] + " " + n.Get("value");
                case "ffmpeg": case "ffaudio": return n.Get("chain");
                case "scale": return n.Int("type", 0) == 0 ? "Lanczos → " + n.Int("height", 1080) + "p" : Scaling.Types[Math.Min(Scaling.Types.Count - 1, n.Int("type", 1) - 1)].Key.ToUpperInvariant() + " ×" + Fx.F(n.Num("factor", 2));
                case "color": return Grades[Math.Min(4, n.Int("src", 0))].Replace(" of the main window", "").Replace("This node's own grade (Edit…)", "own grade");
                case "seedvr2": return SeedEngine.Sizes[Math.Min(SeedEngine.Sizes.Length - 1, n.Int("size", 8))];
                case "restore": return Restoration.SourceNames[1 + Math.Min(6, n.Int("src", 1))];
                case "aidenoise": return AiDenoise.Models[Math.Min(AiDenoise.Models.Length - 1, n.Int("model", 0))].Label;
                case "customai": return n.Get("model");
                case "rife": return "interpolation ×2";
                case "qtgmc": return n.Int("mode", 0) == 0 ? "double rate" : "same rate";
                case "fps": return Fx.F(n.Num("fps", 60)) + " fps" + (n.Int("mode", 0) == 1 ? " (motion)" : "");
                case "output":
                    var f = OutFormats; int fi = Math.Min(f.Length - 1, n.Int("format", 0));
                    int ci = Math.Min(Formats.VideoCodecs.Count - 1, n.Int("vcodec", 0));
                    return f[fi].Split('—')[0].Trim() + " · " + (ci == 0 ? "auto" : Formats.VideoCodecs[ci].Label.Split(' ')[0]);
                default:
                    var p = t.Params.FirstOrDefault(x => x.Kind == "choice");
                    return p != null ? p.Choices[Math.Min(p.Choices.Length - 1, n.Int(p.Key, p.DefI))] : t.Desc.Split('.')[0];
            }
        }
    }

    // ====================================================================== execution
    public class PVal
    {
        public string File;                      // current materialised media file
        public List<FilterEntry> Pending = new List<FilterEntry>();   // FFmpeg filters merged into the next pass
        public string Sig;                       // what produced it (cache key)
        public PVal With(FilterEntry f, string sig) { var v = new PVal { File = File, Sig = Sig + "|" + sig }; v.Pending.AddRange(Pending); v.Pending.Add(f); return v; }
    }

    public class PipelineRunner
    {
        readonly Pipeline P;
        public Action<string> Log = s => { };
        public Action<int, string> State = (id, s) => { };     // running, done, cached, skipped, error, bypass
        public Action<double> Progress = p => { };
        public Func<bool> Cancel = () => false;
        public Func<string, string, bool> Trust;            // (node title, code) → allowed?
        public List<string> Outputs = new List<string>();
        Dictionary<string, PVal> memo;
        Dictionary<int, bool> tests;
        string srcFile;
        double nodeShare = 1; int nodesDone;

        public PipelineRunner(Pipeline p) { P = p; }

        public static string CacheDir { get { return Fx.TempDir("pipeline-cache"); } }

        static string Hash(string s) { using (var sha = SHA1.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "").Substring(0, 20); }
        static string NodeSig(PNode n) { return n.Type + "{" + string.Join(";", n.P.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value).ToArray()) + "}"; }

        /// Checks the graph: a source, outputs, no loops, unconnected inputs.
        public List<string> Validate()
        {
            var w = new List<string>();
            if (!P.Nodes.Any(n => n.Type == "source")) w.Add("There is no Source node.");
            if (!P.Nodes.Any(n => n.Type == "output")) w.Add("There is no Encoder / output node.");
            foreach (var n in P.Nodes)
            {
                var t = PipelineTypes.Get(n.Type);
                for (int i = 0; i < t.Inputs; i++)
                    if (!P.Links.Any(l => l.To == n.Id && l.ToPort == i) && !(n.Type == "join" && i == 1)) w.Add(n.Name + ": input " + (i + 1) + " is not connected.");
            }
            // loops
            var state = new Dictionary<int, int>();
            Func<int, bool> dfs = null;
            dfs = id => { int s; if (state.TryGetValue(id, out s)) return s == 1; state[id] = 1; foreach (var l in P.Links.Where(x => x.From == id)) if (dfs(l.To)) return true; state[id] = 2; return false; };
            foreach (var n in P.Nodes) if (dfs(n.Id)) { w.Add("The graph contains a loop."); break; }
            return w;
        }

        public bool Run(IEnumerable<string> files)
        {
            var fl = files.ToList();
            var issues = Validate();
            if (issues.Any(i => i.Contains("no Source") || i.Contains("no Encoder") || i.Contains("loop"))) { foreach (var i in issues) Log("✗ " + i); return false; }
            foreach (var i in issues) Log("! " + i);
            bool ok = true;
            for (int k = 0; k < fl.Count; k++)
            {
                if (Cancel()) return false;
                srcFile = fl[k]; memo = new Dictionary<string, PVal>(); tests = new Dictionary<int, bool>();
                foreach (var n in P.Nodes) State(n.Id, "");
                Log("▶ " + Path.GetFileName(srcFile) + "  (" + (k + 1) + "/" + fl.Count + ")");
                var outs = P.Nodes.Where(n => n.Type == "output").OrderBy(n => n.Y).ToList();
                nodeShare = 1.0 / Math.Max(1, P.Nodes.Count) / fl.Count; nodesDone = 0;
                foreach (var o in outs)
                {
                    if (Cancel()) return false;
                    try
                    {
                        if (o.Bypass) { State(o.Id, "bypass"); continue; }
                        var v = Input(o, 0);
                        if (v == null) { State(o.Id, "skipped"); Log("  " + o.Name + ": branch not taken."); continue; }
                        State(o.Id, "running");
                        string res = Encode(o, v);
                        if (res != null) { Outputs.Add(res); State(o.Id, "done"); Log("  ✓ " + o.Name + " → " + res); }
                        else { State(o.Id, "error"); ok = false; }
                    }
                    catch (PipelineError ex) { Log("  ✗ " + ex.Message); ok = false; }
                    catch (Exception ex) { Log("  ✗ " + o.Name + ": " + ex.Message); State(o.Id, "error"); ok = false; }
                }
                Progress((k + 1) / (double)fl.Count);
            }
            return ok;
        }

        class PipelineError : Exception { public PipelineError(string m) : base(m) { } }

        PVal Input(PNode n, int port)
        {
            var l = P.Links.FirstOrDefault(x => x.To == n.Id && x.ToPort == port);
            if (l == null) return null;
            return Eval(P.Node(l.From), l.FromPort);
        }

        /// Value on an output port of a node (memoised: branches share their upstream work).
        PVal Eval(PNode n, int port)
        {
            string key = n.Id + ":" + port;
            PVal v;
            if (memo.TryGetValue(key, out v)) return v;
            if (Cancel()) throw new PipelineError("Cancelled.");
            v = Compute(n, port);
            memo[key] = v;
            nodesDone++; Progress(Math.Min(0.99, nodesDone * nodeShare));
            return v;
        }

        PVal Compute(PNode n, int port)
        {
            if (n.Type == "source")
            {
                var fi = new FileInfo(srcFile);
                var v0 = new PVal { File = srcFile, Sig = srcFile + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks };
                double st = n.Num("start", 0), du = n.Num("dur", 0);
                if (st > 0 || du > 0) v0 = v0.With(new FilterEntry { Kind = 'V', Expr = "trim=start=" + Fx.F(st) + (du > 0 ? ":duration=" + Fx.F(du) : "") + ",setpts=PTS-STARTPTS" }, "trimv" + st + "/" + du)
                                            .With(new FilterEntry { Kind = 'A', Expr = "atrim=start=" + Fx.F(st) + (du > 0 ? ":duration=" + Fx.F(du) : "") + ",asetpts=PTS-STARTPTS" }, "trima");
                State(n.Id, "done");
                return v0;
            }
            if (n.Type == "join")
            {
                var a = Input(n, 0) ?? Input(n, 1);
                State(n.Id, a == null ? "skipped" : "done");
                return a;
            }
            var input = Input(n, 0);
            if (input == null) { State(n.Id, "skipped"); return null; }
            if (n.Bypass) { State(n.Id, "bypass"); return input; }
            if (n.Type == "condition")
            {
                bool r;
                if (!tests.TryGetValue(n.Id, out r))
                {
                    r = Test(n, input); tests[n.Id] = r;
                    Log("  " + n.Name + ": " + PipelineTypes.Summary(n) + " → " + (r ? "yes" : "no"));
                }
                State(n.Id, "done");
                return (port == 0) == r ? input : null;
            }
            State(n.Id, "running");
            try
            {
                var t = PipelineTypes.Get(n.Type);
                PVal res = t.Engine ? RunEngine(n, input) : AddFilters(n, input);
                State(n.Id, res == null ? "error" : (res.Sig != null && res.Sig.EndsWith("#cached") ? "cached" : "done"));
                if (res == null) throw new PipelineError(n.Name + " failed.");
                if (res.Sig.EndsWith("#cached")) res.Sig = res.Sig.Substring(0, res.Sig.Length - 7);
                return res;
            }
            catch (PipelineError) { State(n.Id, "error"); throw; }
        }

        Job Probe(string f) { var j = new Job { Path = f }; Runner.Probe(j); return j; }

        bool Test(PNode n, PVal v)
        {
            var j = Probe(v.File);
            string prop = PipelineTypes.Props[Math.Min(PipelineTypes.Props.Length - 1, n.Int("prop", 0))], op = PipelineTypes.Ops[Math.Min(PipelineTypes.Ops.Length - 1, n.Int("op", 0))], want = n.Get("value").Trim();
            object have;
            switch (prop)
            {
                case "height": have = (double)j.Height; break;
                case "width": have = (double)j.Width; break;
                case "frame rate": have = j.FpsDen > 0 ? (double)j.FpsNum / j.FpsDen : 0; break;
                case "duration (s)": have = j.Duration; break;
                case "interlaced": have = j.IsInterlaced ? 1.0 : 0.0; break;
                case "HDR": have = j.IsHdr ? 1.0 : 0.0; break;
                case "has audio": have = j.HasAudio ? 1.0 : 0.0; break;
                case "audio channels": have = (double)j.AudioChannels; break;
                case "bitrate (Mb/s)": have = (j.TotalBitrate > 0 ? j.TotalBitrate : (j.Duration > 0 ? j.Size * 8 / j.Duration : 0)) / 1e6; break;
                case "video codec": have = j.VideoCodec ?? ""; break;
                default: have = Path.GetFileName(srcFile); break;
            }
            if (have is double)
            {
                double h = (double)have, w = want.ToLowerInvariant() == "yes" || want.ToLowerInvariant() == "true" ? 1 : want.ToLowerInvariant() == "no" || want.ToLowerInvariant() == "false" ? 0 : Fx.D(want);
                switch (op)
                {
                    case ">": return h > w; case ">=": return h >= w; case "<": return h < w; case "<=": return h <= w;
                    case "=": return Math.Abs(h - w) < 1e-6; case "≠": return Math.Abs(h - w) >= 1e-6;
                    default: return h.ToString(Fx.IC).Contains(want);
                }
            }
            string hs = ((string)have).ToLowerInvariant(), ws = want.ToLowerInvariant();
            return op == "=" ? hs == ws : op == "≠" ? hs != ws : hs.Contains(ws);
        }

        // ------------------------------------------------------------------ FFmpeg nodes (merged)
        PVal AddFilters(PNode n, PVal v)
        {
            string sig = NodeSig(n);
            Func<string, PVal> V = e => string.IsNullOrEmpty(e) ? v : v.With(new FilterEntry { Kind = 'V', Expr = e }, sig);
            Func<string, PVal> A = e => string.IsNullOrEmpty(e) ? v : v.With(new FilterEntry { Kind = 'A', Expr = e }, sig);
            int str = n.Int("str", 1);
            switch (n.Type)
            {
                case "ffmpeg": return V(n.Get("chain").Trim());
                case "ffaudio": return A(n.Get("chain").Trim());
                case "deint": return V("bwdif=mode=" + (n.Int("mode", 0) == 0 ? "send_field" : "send_frame") + ":deint=all");
                case "denoise": return V(n.Int("algo", 0) == 0 ? "hqdn3d=" + new[] { "2:1.5:3:3", "4:3:6:4.5", "7:5:10:8" }[Math.Min(2, str)] : "nlmeans=s=" + new[] { "1.5", "3", "5" }[Math.Min(2, str)]);
                case "sharpen": return V("cas=strength=" + Fx.F(n.Num("str", 0.4)));
                case "fps": return V(n.Int("mode", 0) == 0 ? "fps=" + Fx.F(n.Num("fps", 60)) : "minterpolate=fps=" + Fx.F(n.Num("fps", 60)) + ":mi_mode=mci:mc_mode=aobmc:vsbmc=1");
                case "autocrop":
                    {
                        var j = Probe(Materialize(v, null));
                        string c = Toolkit.CropFilter(j);
                        Log("  " + n.Name + ": " + (c ?? "no black bars"));
                        return c == null ? v : V(c);
                    }
                case "lut":
                    {
                        string f = n.Get("file");
                        if (!File.Exists(f)) throw new PipelineError(n.Name + ": choose the LUT file.");
                        double mix = n.Num("mix", 100) / 100;
                        string lut = "lut3d=file='" + Fx.FilterPath(f) + "':interp=tetrahedral";
                        return V(mix >= 0.999 ? lut : "split[lo][lf];[lf]" + lut + "[lg];[lo][lg]blend=all_expr='A*" + Fx.F(1 - mix) + "+B*" + Fx.F(mix) + "'");
                    }
                case "scale":
                    {
                        int ti = n.Int("type", 0);
                        if (ti == 0) return V("scale=-2:" + n.Int("height", 1080) + ":flags=lanczos");
                        var j = Probe(v.File);
                        var s = new ConvSettings { Format = Ffv1, ScaleEnabled = true, ScaleType = Scaling.Types[Math.Min(Scaling.Types.Count - 1, ti - 1)].Key, ScaleFactor = n.Num("factor", 2) };
                        bool vk; string err; string f = Scaling.Filter(s, j, false, out vk, out err);
                        if (f == null) throw new PipelineError(n.Name + ": " + err);
                        if (vk) { var r = V(f); r.Pending[r.Pending.Count - 1].Values = new Dictionary<string, string> { { "vulkan", "1" } }; return r; }
                        return V(f);
                    }
                case "color":
                    {
                        GradeSettings g = null;
                        int src = n.Int("src", 0);
                        if (src == 4) g = GradeSettings.Parse(n.Get("grade"));
                        else if (MainForm.Instance != null) g = MainForm.Instance.GradeSnapshot(src);
                        if (g == null) throw new PipelineError(n.Name + ": no grade (open the node's grade with Edit… or grade in the main window).");
                        g.Enabled = true;
                        string err; string chain = ColorGrade.Chain(g, Probe(v.File), null, out err);
                        if (chain == null && err != null) throw new PipelineError(n.Name + ": " + err);
                        return V(chain);
                    }
                case "loudnorm": return A("loudnorm=I=" + new[] { "-16", "-23", "-24", "-14" }[Math.Min(3, n.Int("target", 0))] + ":TP=" + new[] { "-1", "-1", "-2", "-1" }[Math.Min(3, n.Int("target", 0))] + ":LRA=11,aresample=48000");
                case "audiolab":
                    {
                        var a = new AudioLabSettings { Enabled = true, Denoise = n.Int("dn", 1), Strength = n.Int("str", 1), Declip = n.Bool("declip", false), Declick = n.Bool("declick", false), Vinyl = n.Bool("vinyl", false), Mbc = n.Int("mbc", 0) };
                        string err; string pre = AudioLab.PreChain(a, out err), post = AudioLab.PostChain(a);
                        if (err != null) Log("  " + n.Name + ": " + err);
                        string c = string.Join(",", new[] { pre, post }.Where(x => !string.IsNullOrEmpty(x)).ToArray());
                        return A(c);
                    }
            }
            return v;
        }

        static OutFormat Ffv1 { get { return Formats.All.FirstOrDefault(f => f.Label == "MKV — FFV1 lossless archive") ?? Formats.All.First(f => f.Ext == "mkv"); } }

        /// The pending FFmpeg filters written into a lossless intermediate (cached).
        string Materialize(PVal v, PNode forNode)
        {
            if (v.Pending.Count == 0) return v.File;
            string outp = Path.Combine(CacheDir, Hash(v.Sig) + ".mkv");
            if (File.Exists(outp) && new FileInfo(outp).Length > 0) { Log("  (cache) FFmpeg filters"); return outp; }
            var j = Probe(v.File);
            bool vk = v.Pending.Any(f => f.Values != null && f.Values.ContainsKey("vulkan"));
            string vf = string.Join(",", v.Pending.Where(f => f.Kind == 'V').Select(f => f.Expr).ToArray());
            string af = string.Join(",", v.Pending.Where(f => f.Kind == 'A').Select(f => f.Expr).ToArray());
            string fc = (vf.Length > 0 ? "[0:v:0]" + vf + "[v]" : "") + (j.HasAudio && af.Length > 0 ? (vf.Length > 0 ? ";" : "") + "[0:a:0]" + af + "[a]" : "");
            string script = Fx.Temp("pipeline", ".txt");
            string maps = (vf.Length > 0 ? "-map \"[v]\" " : "-map 0:v:0 ") + (j.HasAudio ? (af.Length > 0 ? "-map \"[a]\" " : "-map 0:a:0 ") : "");
            string args = (vk ? Scaling.VulkanArgs : "") + "-i " + Fx.Q(v.File) + " ";
            if (fc.Length > 0) { File.WriteAllText(script, fc); args += Fx.GraphFile(script) + " "; }
            args += maps + "-c:v ffv1 -level 3 -g 1 -slices 16 -slicecrc 0 -c:a flac " + Fx.Q(outp + ".part.mkv");
            string err;
            Log("  FFmpeg pass: " + (vf + (af.Length > 0 ? " | " + af : "")));
            int code = Fx.Run(args, j.Duration, null, l => Log("    " + l), Cancel, out err);
            try { File.Delete(script); } catch { }
            if (code != 0) { try { File.Delete(outp + ".part.mkv"); } catch { } throw new PipelineError("FFmpeg filters" + (forNode != null ? " before " + forNode.Name : "") + ": " + err); }
            File.Move(outp + ".part.mkv", outp);
            return outp;
        }

        // ------------------------------------------------------------------ engines (lossless intermediate)
        PVal RunEngine(PNode n, PVal v)
        {
            string sig = v.Sig + "|" + NodeSig(n);
            string outp = Path.Combine(CacheDir, Hash(sig) + ".mkv");
            if (n.Cache && File.Exists(outp) && new FileInfo(outp).Length > 0) { Log("  (cache) " + n.Name); return new PVal { File = outp, Sig = sig + "#cached" }; }
            string inFile = Materialize(v, n);
            if (n.Type == "cache") { return new PVal { File = inFile, Sig = sig }; }
            var job = Probe(inFile);
            var s = new ConvSettings { Format = Ffv1, VCodec = "ffv1" };
            string err = null, res = null;
            Log("  " + n.Name + "…");
            Action<double> prog = p => { };
            Action<string> log = l => Log("    " + l);
            switch (n.Type)
            {
                case "qtgmc":
                    {
                        s.Deint = n.Int("mode", 0) == 0 ? 1 : 2; s.DeintOrder = n.Int("order", 0);
                        bool q = Qtgmc.Ready;
                        if (!q) Log("    QTGMC is not installed: bwdif is used (AI Models > QTGMC).");
                        res = Stage(Qtgmc.Build(job, s, q, out err), out err, err);
                        break;
                    }
                case "seedvr2":
                    {
                        s.Seed = new SeedSettings { Enabled = true, SizeIdx = n.Int("size", 8), Model = SeedEngine.Models[Math.Min(SeedEngine.Models.Count - 1, n.Int("model", 0))].File };
                        string o = Fx.Temp("pipeline", ".mkv");
                        var plan = SeedEngine.Build(job, s, o, out err);
                        if (plan != null && SeedEngine.Run(plan, prog, log, Cancel, out err) == 0 && File.Exists(o)) res = o;
                        break;
                    }
                case "aidenoise":
                    {
                        s.DnEnabled = true; s.DnModel = AiDenoise.Models[Math.Min(AiDenoise.Models.Length - 1, n.Int("model", 0))].Key;
                        if (!AiDenoise.ReadyFor(s)) { err = AiDenoise.StatusFor(s.DnModel); break; }
                        res = Stage(AiDenoise.Build(job, s, false, out err), out err, err);
                        break;
                    }
                case "customai":
                    res = Stage(CustomAi.BuildModel(job, s, false, n.Get("model"), true, false, 0, n.Num("factor", 2), "pipeline", out err), out err, err);
                    break;
                case "rife":
                    { double fps; res = RifeEngine.Run(job, s, Cancel, prog, log, out fps, out err); break; }
                case "restore":
                    {
                        var r = new RestoreSettings { Enabled = true, Strength = n.Int("str", 1), AutoDeint = false };
                        Restoration.ApplyPreset(r, Restoration.SourceKeys[1 + Math.Min(6, n.Int("src", 1))]);
                        r.Faces = n.Bool("faces", false); r.Colorize = n.Bool("colorize", false); r.Stabilize = n.Bool("stab", false); r.Interp = false;
                        s.Restore = r;
                        string cur = inFile;
                        if (r.AnyAi)
                        {
                            var s2 = Restoration.Prepare(job, s, log);
                            if (s2.CaiEnabled)
                            {
                                string a = Stage(CustomAi.BuildModel(job, s2, false, s2.CaiModel, true, false, 0, 1.0, "restore", out err), out err, err);
                                if (a == null) break;
                                cur = a; job = Probe(cur);
                            }
                        }
                        string trf = r.Stabilize ? Restoration.DetectStab(job, s, null, Cancel, prog, out err) : null;
                        string chain = Restoration.PreChain(job, s, trf), post = Restoration.PostChain(s);
                        chain = string.Join(",", new[] { chain, post }.Where(x => !string.IsNullOrEmpty(x)).ToArray());
                        res = chain.Length > 0 ? Restoration.RunPreStage(job, s, chain, Cancel, prog, out err) : cur;
                        break;
                    }
                case "vision":
                    {
                        int op = n.Int("op", 0);
                        var ex = new Dictionary<string, object>();
                        string mode = op <= 2 ? "blur" : op <= 4 ? "matte" : "depth";
                        if (op <= 2) { ex["what"] = op == 0 ? "faces" : op == 1 ? "plates" : "both"; ex["method"] = "blur"; ex["strength"] = 60; ex["every"] = 2; }
                        else if (op <= 4) { ex["model"] = File.Exists(VisionAi.RvmFile) ? "rvm" : "deeplab"; ex["rvm"] = VisionAi.RvmFile; ex["bg"] = op == 3 ? "color:00FF00" : "blur"; }
                        res = VisionAi.Process(mode, inFile, ex, "pipeline", ".mkv", "ffv1", 0, 0, prog, log, Cancel, out err);
                        break;
                    }
                case "vapoursynth":
                    {
                        if (Qtgmc.Python == null) { err = "VapourSynth is installed with QTGMC (AI Models > QTGMC)."; break; }
                        string code = n.Get("code");
                        if (!Allowed(n, code)) { err = "not allowed to run."; break; }
                        string vpy = Fx.Temp("pipeline", ".vpy"); File.WriteAllText(vpy, code);
                        res = Integrations.VapourSynth(inFile, vpy, 2, log, prog, Cancel, out err);
                        break;
                    }
                case "python":
                    res = Python(n, inFile, job, out err);
                    break;
            }
            if (res == null || !File.Exists(res)) throw new PipelineError(n.Name + ": " + (err ?? "no result").Trim());
            if (n.Cache)
            {
                try { if (File.Exists(outp)) File.Delete(outp); if (res.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase) && res != inFile) File.Move(res, outp); else File.Copy(res, outp); res = outp; }
                catch { }
            }
            return new PVal { File = res, Sig = sig };
        }

        /// Runs a decoder → helper → encoder stage and returns its lossless intermediate.
        string Stage(AiDenoise.Stage st, out string err, string buildErr)
        {
            err = buildErr;
            if (st == null) return null;
            try { Directory.CreateDirectory(st.TempDir); } catch { }
            int code = Rtx.RunDriver(st.Plan, p => { }, l => Log("    " + l), Cancel, out err);
            if (code != 0 || !File.Exists(st.Intermediate)) return null;
            string o = Fx.Temp("pipeline", ".mkv");
            File.Move(st.Intermediate, o);
            try { Directory.Delete(st.TempDir, true); } catch { }
            return o;
        }

        bool Allowed(PNode n, string code)
        {
            string h; using (var sha = SHA256.Create()) h = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(code ?? ""))).Replace("-", "");
            string key = "pipe_trust_" + h.Substring(0, 32).ToLowerInvariant();
            if (MainForm.Setting(key, "") == "1") return true;
            bool ok = Trust != null && Trust(n.Name, code);
            if (ok) MainForm.SetSetting(key, "1");
            else Log("  " + n.Name + ": the code was not allowed to run.");
            return ok;
        }

        string Python(PNode n, string inFile, Job job, out string err)
        {
            err = null;
            string py = AiDenoise.Python ?? ColorTools.Python;
            if (py == null) { err = "No Python environment: install the AI runtime (AI Models)."; return null; }
            string code = n.Get("code");
            if (!Allowed(n, code)) { err = "not allowed to run."; return null; }
            string dir = Fx.TempDir("pipeline");
            string codeFile = Path.Combine(dir, Guid.NewGuid().ToString("N").Substring(0, 8) + "_node.py");
            File.WriteAllText(codeFile, code, new UTF8Encoding(false));
            string runner = Path.Combine(dir, "forge_pynode.py");
            using (var s = typeof(PipelineRunner).Assembly.GetManifestResourceStream("forge_pynode.py"))
            using (var r = new StreamReader(s, Encoding.UTF8)) File.WriteAllText(runner, r.ReadToEnd().Replace("\r\n", "\n"), new UTF8Encoding(false));
            string o = Fx.Temp("pipeline", ".mkv");
            var prm = new Dictionary<string, object>();
            foreach (var kv in n.Get("params").Split(';')) { int i = kv.IndexOf('='); if (i > 0) prm[kv.Substring(0, i).Trim()] = kv.Substring(i + 1).Trim(); }
            double fps = job.FpsDen > 0 ? (double)job.FpsNum / job.FpsDen : 25;
            var jobj = new Dictionary<string, object> { { "ffmpeg", Runner.FFmpeg }, { "input", inFile }, { "output", o }, { "code", codeFile }, { "w", job.Width }, { "h", job.Height },
                                                       { "fps", job.FpsDen > 0 ? job.FpsNum + "/" + job.FpsDen : "25" }, { "frames", (int)(job.Duration * fps) }, { "params", prm } };
            string jf = Path.Combine(dir, Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            File.WriteAllText(jf, MiniJson.Write(jobj), new UTF8Encoding(false));
            var psi = new ProcessStartInfo(py, "-u " + Fx.Q(runner) + " " + Fx.Q(jf)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            var tail = new List<string>();
            using (var p = new Process { StartInfo = psi })
            {
                p.OutputDataReceived += (s2, e) => { if (e.Data != null && e.Data.StartsWith("ERROR ")) lock (tail) tail.Add(e.Data.Substring(6)); };
                p.ErrorDataReceived += (s2, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) lock (tail) { tail.Add(e.Data); if (tail.Count > 15) tail.RemoveAt(0); } };
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                while (!p.WaitForExit(300)) if (Cancel()) { try { p.Kill(); } catch { } err = "Cancelled"; return null; }
                p.WaitForExit();
                try { File.Delete(jf); File.Delete(codeFile); } catch { }
                if (p.ExitCode != 0 || !File.Exists(o)) { lock (tail) err = string.Join("\n", tail.ToArray()); return null; }
            }
            return o;
        }

        // ------------------------------------------------------------------ outputs
        string Encode(PNode n, PVal v)
        {
            var j = Probe(v.File);
            var fmts = PipelineTypes.OutFormats;
            var fmt = Formats.All.FirstOrDefault(f => f.Label == fmts[Math.Min(fmts.Length - 1, n.Int("format", 0))]);
            var s = new ConvSettings { Format = fmt, VCodec = Formats.VideoCodecs[Math.Min(Formats.VideoCodecs.Count - 1, n.Int("vcodec", 0))].Key, QualityIdx = n.Int("quality", 1), AKbps = (int)n.Num("akbps", 0) };
            bool vk = v.Pending.Any(f => f.Values != null && f.Values.ContainsKey("vulkan"));
            if (vk) s.ForceVulkan = true;
            s.Filters = v.Pending.Where(f => j.HasAudio || f.Kind == 'V').Select(f => new FilterEntry { Kind = f.Kind, Expr = f.Expr }).ToList();
            string dir = n.Get("dir").Trim(); if (dir.Length == 0 || !Directory.Exists(dir)) dir = Path.GetDirectoryName(Path.GetFullPath(srcFile));
            string o = Path.Combine(dir, Path.GetFileNameWithoutExtension(srcFile) + n.Get("suffix", " (pipeline)") + "." + fmt.Ext);
            for (int i = 2; File.Exists(o); i++) o = Path.Combine(dir, Path.GetFileNameWithoutExtension(srcFile) + n.Get("suffix", " (pipeline)") + " " + i + "." + fmt.Ext);
            var job = new Job { Path = v.File }; Runner.Probe(job);
            double exp; string err;
            string args = CommandBuilder.Build(job, s, o, out exp, out err);
            if (args == null) throw new PipelineError(n.Name + ": " + err);
            Log("  Encoding " + Path.GetFileName(o) + (s.Filters.Count > 0 ? "  (+" + s.Filters.Count + " filter(s))" : ""));
            int code = Runner.Run(args, exp, p => { }, l => Log("    " + l), Cancel, out err);
            if (code != 0 || !File.Exists(o)) throw new PipelineError(n.Name + ": " + err);
            return o;
        }

        // ------------------------------------------------------------------ templates
        public static List<Pipeline> Templates()
        {
            var r = new List<Pipeline>();
            {
                var p = new Pipeline { Name = "Archive restoration (QTGMC → SeedVR2 → Color → RIFE → AV1)", Description = "Deinterlace, AI restoration, grade, 60 fps, AV1 — the SeedVR2 node can be bypassed." };
                var a = p.Add("source", 60, 60); var b = p.Add("qtgmc", 60, 170); var c = p.Add("seedvr2", 60, 280); var d = p.Add("color", 60, 390); var e = p.Add("rife", 60, 500);
                var f = p.Add("output", 60, 610, "format", Idx(PipelineTypes.OutFormats, "MKV — Matroska").ToString(), "vcodec", Formats.VideoCodecs.FindIndex(x => x.Key == "av1").ToString(), "suffix", " (restored AV1)");
                p.Link(a, b); p.Link(b, c); p.Link(c, d); p.Link(d, e); p.Link(e, f);
                r.Add(p);
            }
            {
                var p = new Pipeline { Name = "Smart deinterlace (condition + join)", Description = "QTGMC only when the video is interlaced, then H.265 10-bit." };
                var a = p.Add("source", 60, 60); var c = p.Add("condition", 60, 170, "prop", "4", "op", "4", "value", "1");
                var q = p.Add("qtgmc", -60, 290); var j = p.Add("join", 60, 410);
                var o = p.Add("output", 60, 520, "format", Idx(PipelineTypes.OutFormats, "MKV — Matroska").ToString(), "vcodec", Formats.VideoCodecs.FindIndex(x => x.Key == "h265bd10").ToString());
                p.Link(a, c); p.Link(c, q, 0); p.Link(q, j, 0, 0); p.Link(c, j, 1, 1); p.Link(j, o);
                r.Add(p);
            }
            {
                var p = new Pipeline { Name = "Master + web (two outputs)", Description = "One decode, a ProRes master and a 1080p H.264 copy for the web." };
                var a = p.Add("source", 200, 60); var dn = p.Add("denoise", 200, 170, "algo", "0", "str", "0"); var ln = p.Add("loudnorm", 200, 280);
                var m = p.Add("output", 40, 410, "format", Idx(PipelineTypes.OutFormats, "MOV — Apple ProRes 422 HQ").ToString(), "suffix", " (master)");
                var s = p.Add("scale", 300, 410, "type", "0", "height", "1080");
                var w = p.Add("output", 300, 520, "format", Idx(PipelineTypes.OutFormats, "MP4 — H.264 + AAC (universal)").ToString(), "suffix", " (web 1080p)");
                p.Link(a, dn); p.Link(dn, ln); p.Link(ln, m); p.Link(ln, s); p.Link(s, w);
                p.Groups.Add(new PGroup { Title = "Clean-up", R = new RectangleF(180, 150, 260, 230), Color = 1 });
                r.Add(p);
            }
            {
                var p = new Pipeline { Name = "VHS tape restoration", Description = "Restoration Studio (VHS) + AI denoiser + H.265 10-bit." };
                var a = p.Add("source", 60, 60); var d = p.Add("qtgmc", 60, 170); var rs = p.Add("restore", 60, 280, "src", "0"); var dn = p.Add("aidenoise", 60, 390); var al = p.Add("audiolab", 60, 500, "dn", "1", "declick", "1");
                var o = p.Add("output", 60, 610, "format", Idx(PipelineTypes.OutFormats, "MKV — Matroska").ToString(), "vcodec", Formats.VideoCodecs.FindIndex(x => x.Key == "h265bd10").ToString(), "suffix", " (VHS restored)");
                p.Link(a, d); p.Link(d, rs); p.Link(rs, dn); p.Link(dn, al); p.Link(al, o);
                r.Add(p);
            }
            {
                var p = new Pipeline { Name = "HDR and SDR deliveries", Description = "HDR sources: an HDR10 copy and an SDR copy graded by Color Studio; SDR sources: one copy." };
                var a = p.Add("source", 200, 60); var c = p.Add("condition", 200, 170, "prop", "5", "op", "4", "value", "1");
                var hdr = p.Add("output", -50, 300, "format", Idx(PipelineTypes.OutFormats, "MKV — Matroska").ToString(), "vcodec", Formats.VideoCodecs.FindIndex(x => x.Key == "h265bd10").ToString(), "suffix", " (HDR)");
                var g = new GradeSettings { Enabled = true, Name = "SDR", CmOut = "709" };
                var col = p.Add("color", 200, 300, "src", "4", "grade", g.Serialize());
                var sdr = p.Add("output", 200, 410, "format", Idx(PipelineTypes.OutFormats, "MP4 — H.264 + AAC (universal)").ToString(), "suffix", " (SDR)");
                var plain = p.Add("output", 450, 300, "format", Idx(PipelineTypes.OutFormats, "MP4 — H.264 + AAC (universal)").ToString(), "suffix", " (web)");
                p.Link(a, c); p.Link(c, hdr, 0); p.Link(c, col, 0); p.Link(col, sdr); p.Link(c, plain, 1);
                r.Add(p);
            }
            return r;
        }

        static int Idx(string[] a, string v) { int i = Array.IndexOf(a, v); return i < 0 ? 0 : i; }
    }
}
