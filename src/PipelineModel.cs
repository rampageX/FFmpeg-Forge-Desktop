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
            if (t == null || Nodes.Count >= 128) throw new InvalidOperationException("Unsupported node or node limit reached.");
            foreach (var p in t.Params) n.P[p.Key] = PipelineTypes.Default(p);
            for (int i = 0; i + 1 < kv.Length; i += 2) n.P[kv[i]] = kv[i + 1];
            Nodes.Add(n);
            return n;
        }
        public void Link(PNode a, PNode b, int fromPort = 0, int toPort = 0)
        {
            if (a == null || b == null || a == b || !Nodes.Contains(a) || !Nodes.Contains(b)) return;
            var ta = PipelineTypes.Get(a.Type); var tb = PipelineTypes.Get(b.Type);
            if (fromPort < 0 || fromPort >= ta.Outputs.Length || toPort < 0 || toPort >= tb.Inputs) return;
            if (Reaches(b.Id, a.Id)) return;
            Links.RemoveAll(l => l.To == b.Id && l.ToPort == toPort);
            Links.Add(new PLink { From = a.Id, FromPort = fromPort, To = b.Id, ToPort = toPort });
        }

        public string ToJson()
        {
            var root = new Dictionary<string, object> { { "format", "forge-pipeline" }, { "version", 1 }, { "app", "FFmpeg Forge Lite" }, { "name", Name }, { "description", Description }, { "author", Author } };
            root["nodes"] = Nodes.Select(n => (object)new Dictionary<string, object> { { "id", n.Id }, { "type", n.Type }, { "name", n.Name }, { "x", (double)n.X }, { "y", (double)n.Y }, { "bypass", n.Bypass }, { "cache", n.Cache }, { "params", n.P.ToDictionary(k => k.Key, k => (object)k.Value) } }).ToList();
            root["links"] = Links.Select(l => (object)new Dictionary<string, object> { { "from", l.From }, { "fromPort", l.FromPort }, { "to", l.To }, { "toPort", l.ToPort } }).ToList();
            root["groups"] = Groups.Select(g => (object)new Dictionary<string, object> { { "title", g.Title }, { "x", (double)g.R.X }, { "y", (double)g.R.Y }, { "w", (double)g.R.Width }, { "h", (double)g.R.Height }, { "color", g.Color } }).ToList();
            return MiniJson.Write(root, true);
        }

        bool Reaches(int from, int target)
        {
            var seen = new HashSet<int>(); var todo = new Stack<int>(); todo.Push(from);
            while (todo.Count > 0) { int id = todo.Pop(); if (id == target) return true; if (!seen.Add(id)) continue;
                foreach (var l in Links.Where(x => x.From == id)) todo.Push(l.To); }
            return false;
        }

        static int Integer(Dictionary<string, object> d, string key)
        {
            double n = MiniJson.Num(d, key, double.NaN);
            if (!(n >= 0 && n <= 1000000 && n == Math.Floor(n))) throw new FormatException("Invalid integer: " + key);
            return (int)n;
        }
        static float Coordinate(Dictionary<string, object> d, string key, double def)
        {
            double n = MiniJson.Num(d, key, def);
            if (!(n >= -100000 && n <= 100000)) throw new FormatException("Invalid coordinate: " + key);
            return (float)n;
        }
        static List<object> Items(Dictionary<string, object> d, string key, int limit, bool optional = false)
        {
            object o;
            if (!d.TryGetValue(key, out o) && optional) return new List<object>();
            var l = o as List<object>;
            if (l == null || l.Count > limit) throw new FormatException("Invalid " + key);
            return l;
        }
        static string CheckedParam(TParam p, object value)
        {
            if (!(value is string || value is bool || value is int || value is long || value is double || value is decimal))
                throw new FormatException("Invalid parameter type: " + p.Key);
            string v = Convert.ToString(value, Fx.IC);
            if (v.Length > 65536) throw new FormatException("Parameter too long: " + p.Key);
            double n;
            if (p.Kind == "choice") {
                int i; if (!int.TryParse(v, out i) || i < 0 || i >= p.Choices.Length) throw new FormatException("Invalid choice: " + p.Key);
            } else if (p.Kind == "num") {
                if (!double.TryParse(v, System.Globalization.NumberStyles.Float, Fx.IC, out n) || !(n >= p.Min && n <= p.Max)) throw new FormatException("Invalid number: " + p.Key);
            } else if (p.Kind == "bool") {
                if (v == "True") v = "1"; else if (v == "False") v = "0";
                if (v != "0" && v != "1" && v != "true" && v != "false") throw new FormatException("Invalid boolean: " + p.Key);
            }
            return v;
        }
        public static Pipeline FromJson(string json, out string error)
        {
            error = null;
            try {
                var d = MiniJson.Parse(json) as Dictionary<string, object>;
                if (d == null || MiniJson.Str(d, "format") != "forge-pipeline" || MiniJson.Num(d, "version", 0) != 1)
                    throw new FormatException("Not a supported forge-pipeline version 1 file.");
                var p = new Pipeline { Name = MiniJson.Str(d,"name") ?? "Pipeline", Description = MiniJson.Str(d,"description") ?? "", Author = MiniJson.Str(d,"author") ?? "" };
                foreach (var item in Items(d,"nodes",128)) {
                    var n = item as Dictionary<string, object>; if (n == null) throw new FormatException("Invalid node.");
                    string type = MiniJson.Str(n,"type"); var t = PipelineTypes.Get(type);
                    if (t == null) throw new FormatException("Unsupported node type: " + type);
                    int id = Integer(n,"id");
                    if (id == 0 || p.Node(id) != null) throw new FormatException("Invalid/duplicate node ID.");
                    var node = new PNode { Id=id, Type=type, Name=MiniJson.Str(n,"name") ?? t.Title, X=Coordinate(n,"x",0), Y=Coordinate(n,"y",0),
                        Bypass=n.ContainsKey("bypass") && n["bypass"] is bool && (bool)n["bypass"], Cache=!n.ContainsKey("cache") || !(n["cache"] is bool) || (bool)n["cache"] };
                    foreach (var par in t.Params) node.P[par.Key]=PipelineTypes.Default(par);
                    object raw;
                    if (n.TryGetValue("params",out raw)) {
                        var pr=raw as Dictionary<string,object>; if (pr==null) throw new FormatException("Invalid parameters.");
                        foreach (var kv in pr) {
                            var par=t.Params.FirstOrDefault(x=>x.Key==kv.Key);
                            if (par==null) throw new FormatException("Unsupported parameter: "+type+"."+kv.Key);
                            node.P[kv.Key]=CheckedParam(par,kv.Value);
                        }
                    }
                    p.Nodes.Add(node);
                }
                foreach (var item in Items(d,"links",256)) {
                    var l=item as Dictionary<string,object>; if(l==null) throw new FormatException("Invalid link.");
                    var a=p.Node(Integer(l,"from")); var b=p.Node(Integer(l,"to"));
                    int fp=Integer(l,"fromPort"), tp=Integer(l,"toPort");
                    if(a==null || b==null || a==b || fp>=PipelineTypes.Get(a.Type).Outputs.Length || tp>=PipelineTypes.Get(b.Type).Inputs ||
                        p.Links.Any(x=>x.To==b.Id && x.ToPort==tp) || p.Reaches(b.Id,a.Id)) throw new FormatException("Invalid, duplicate or cyclic link.");
                    p.Link(a,b,fp,tp);
                }
                foreach (var item in Items(d,"groups",64,true)) {
                    var g=item as Dictionary<string,object>; if(g==null) throw new FormatException("Invalid group.");
                    float w=Coordinate(g,"w",200), h=Coordinate(g,"h",120);
                    if(w<=0 || h<=0) throw new FormatException("Invalid group size.");
                    p.Groups.Add(new PGroup { Title=MiniJson.Str(g,"title")??"Group", R=new RectangleF(Coordinate(g,"x",0),Coordinate(g,"y",0),w,h), Color=Integer(g,"color") });
                }
                return p;
            } catch(Exception ex) { error=ex.Message; return null; }
        }

        public List<string> Validate()
        {
            var issues=new List<string>(); string error;
            if(FromJson(ToJson(),out error)==null) { issues.Add(error); return issues; }
            if(!Nodes.Any(n=>n.Type=="source")) issues.Add("There is no Source node.");
            if(!Nodes.Any(n=>n.Type=="output")) issues.Add("There is no Encoder / output node.");
            foreach(var n in Nodes) {
                var t=PipelineTypes.Get(n.Type);
                if(n.Type=="join") {
                    if(!Links.Any(l=>l.To==n.Id)) issues.Add(n.Name+": neither input is connected.");
                } else for(int i=0;i<t.Inputs;i++)
                    if(!Links.Any(l=>l.To==n.Id && l.ToPort==i)) issues.Add(n.Name+": input "+(i+1)+" is not connected.");
            }
            return issues;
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
                T("source", "Source media", "Input & logic", CIn, "Local video or audio. Optional trim. Explicit 1-based audio track selection is for audio-only exports.").Inputs = 0;
                l[l.Count - 1].Add(TParam.Num("start", "Start (s)", 0, 86400, 0, 1, 2)).Add(TParam.Num("dur", "Duration (s, 0 = all)", 0, 86400, 0, 1, 2)).Add(TParam.Num("atrack", "Audio track (0 = only track)", 0, 16, 0, 1));
                var cond = T("condition", "Condition", "Input & logic", CLog, "Sends the video to 'yes' or 'no' depending on a property of the incoming video (measured on its file; FFmpeg filters still waiting to run are not counted).");
                cond.Outputs = new[] { "yes", "no" };
                cond.Add(TParam.Pick("prop", "Property", 4, Props)).Add(TParam.Pick("op", "Test", 4, Ops)).Add(TParam.Text("value", "Value", "1"));
                var join = T("join", "Join branches", "Input & logic", CLog, "Continues with whichever input is active (after a condition: 'yes' branch or 'no' branch).");
                join.Inputs = 2;
                T("cache", "Cache point", "Input & logic", CIn, "Writes a verified lossless intermediate; downstream outputs share it. Optional cross-run reuse hashes the source, FFmpeg and filter chain. Limited SDR CFR MKV route.").Add(TParam.Bool("reuse", "Reuse across runs")).Engine = true;
                // FFmpeg (merged into one pass)
                T("ffmpeg", "FFmpeg filters (video)", "FFmpeg", CFf, "Allowlisted local numeric filters only. SDR: eq, hflip, vflip, negate, null, hqdn3d, unsharp, median; native 10-bit excludes eq/negate. Example: hqdn3d=luma_spatial=3,unsharp=lx=5:ly=5:la=0.5.").Add(TParam.Text("chain", "Filter chain", "eq=contrast=1.05:saturation=1.1"));
                T("ffaudio", "FFmpeg filters (audio)", "FFmpeg", CFf, "Allowlisted local numeric filters only: highpass, lowpass, volume, anull. Example: highpass=f=80,volume=volume=0.8.").Add(TParam.Text("chain", "Filter chain", "highpass=f=80"));
                T("deint", "Deinterlace (bwdif)", "FFmpeg", CFf, "Fast FFmpeg deinterlacing (use QTGMC for the best quality).").Add(TParam.Pick("mode", "Rate", 0, "Double rate (50 / 60p)", "Same rate (25 / 30p)"));
                T("denoise", "Denoise (FFmpeg)", "FFmpeg", CFf, "hqdn3d (fast) or nlmeans (strong, slow).").Add(TParam.Pick("algo", "Filter", 0, "hqdn3d", "nlmeans")).Add(TParam.Pick("str", "Strength", 1, "Light", "Medium", "Strong"));
                T("scale", "Scale", "FFmpeg", CFf, "Resize with Lanczos to a height or existing CPU/Vulkan scalers by factor. Factor mode requires tagged square-pixel Rec.709 and no earlier resize/crop. GPU modes require libplacebo/Vulkan; no CPU fallback. FSR3 uses the existing exact-rate motion interpolation route.")
                    .Add(TParam.Pick("type", "Scaler", 0, new[] { "Lanczos (to the height below)" }.Concat(Scaling.Types.Select(s => s.ToString())).ToArray())).Add(TParam.Num("factor", "Factor (upscalers)", 1, 4, 2, 0.5, 1)).Add(TParam.Num("height", "Height (Lanczos)", 144, 8640, 1080, 2));
                T("autocrop", "Remove black bars", "FFmpeg", CFf, "Full-frame scan of the entire tagged Rec.709 progressive source before any video filters or cache. Uses the union of detected content.");
                T("fps", "Frame rate", "FFmpeg", CFf, "Change frame rate by drop/duplicate or conventional motion interpolation (CPU minterpolate). Motion mode: full tagged progressive Rec.709 MKV, 25/50 fps, 2–4x integer multiple up to 120 fps, up to 1080p; first video node.").Add(TParam.Num("fps", "Frames per second", 1, 240, 60, 1, 3)).Add(TParam.Pick("mode", "Method", 0, "Drop / duplicate", "Motion interpolation"));
                T("sharpen", "Sharpen (CAS)", "FFmpeg", CFf, "Contrast-adaptive sharpening.").Add(TParam.Num("str", "Strength", 0, 1, 0.4, 0.05, 2));
                T("lut", "3D LUT", "FFmpeg", CCol, "Applies a .cube / .3dl / .dat / .m3d / .csp LUT to tagged Rec.709 SDR 8/10-bit. Mixes the original and graded image in the native-depth output YUV domain.").Add(TParam.File("file", "LUT file", "LUT|*.cube;*.3dl;*.dat;*.m3d;*.csp")).Add(TParam.Num("mix", "Strength (%)", 0, 100, 100));
                T("color", "Color Studio", "Color", CCol, "Tagged Rec.709 SDR 8-bit grade or 10-bit wheels/curves/LUT. Explicit PQ/HLG to Rec.709 tone mapping, including uniform static HDR10 metadata, is also admitted as the sole video node. Dynamic HDR is refused. Rec.709 ↔ Rec.2020 SDR managed conversion at native 8/10-bit is verified as the sole video node; Built-in ACES approximation and optional local official OCIO ACES are admitted at native 8/10-bit as sole video nodes on tagged Rec.709. Pinned local OCIO Rec.709 display transforms are also admitted; other color spaces and external configurations remain preview-only or refused.").Add(TParam.Pick("src", "Grade", 0, Grades)).Add(new TParam { Key = "grade", Label = "Own grade", Kind = "hidden" });
                T("loudnorm", "Loudness", "Audio", CAud, "Loudness normalisation (FFmpeg loudnorm, one pass).").Add(TParam.Pick("target", "Target", 0, "Streaming -16 LUFS", "EBU R128 -23 LUFS", "ATSC A/85 -24 LKFS", "Loud -14 LUFS"));
                T("audiolab", "Audio Lab", "Audio", CAud, "Audio Lab FFmpeg treatments: spectral denoise, declip, declick, vinyl, multiband compressor.")
                    .Add(TParam.Pick("dn", "Noise reduction", 1, "Off", "FFmpeg spectral (afftdn)")).Add(TParam.Pick("str", "Strength", 1, "Light", "Balanced", "Strong")).Add(TParam.Bool("declip", "Declip")).Add(TParam.Bool("declick", "Declick / crackle")).Add(TParam.Bool("vinyl", "Vinyl restoration")).Add(TParam.Pick("mbc", "Multiband compressor", 0, "Off", "Gentle", "Broadcast", "Loud"));
                // engines (separate pass, lossless intermediate)
                T("qtgmc", "QTGMC", "Engines", CFf, "QTGMC deinterlacing (existing local VapourSynth installation). Full tagged Rec.709 interlaced 25 fps MKV, first processing node; no bwdif fallback.").Engine = true;
                l[l.Count - 1].Add(TParam.Pick("mode", "Rate", 0, "Double rate (50 / 60p)", "Same rate (25 / 30p)")).Add(TParam.Pick("order", "Field order", 0, "Automatic", "Top field first", "Bottom field first"));
                var rest = T("restore", "Restoration Studio", "Engines", CFf, "Single-pass DVD, anime, compressed and progressive VHS restoration; multi-pass presets retain the existing main Restoration route limits.");
                rest.Add(TParam.Pick("src", "Source", 1, Restoration.SourceNames.Skip(1).Take(7).ToArray())).Add(TParam.Pick("str", "Strength", 1, "Light", "Balanced", "Strong")).Add(TParam.Bool("stab", "Stabilise"));
                var vs=T("vapoursynth","VapourSynth script","Code",CCode,"Trusted local code. src is the incoming clip; set_output(0) must keep size, format and frame rate. Blank runtime uses the existing local QTGMC environment.");
                vs.Engine=true;vs.Add(new TParam{Key="code",Label="Script",Kind="code",DefS="clip = src\nclip.set_output(0)\n"}).Add(TParam.File("runtime","Local Python (optional)","Python|python.exe;python3.exe"));
                var py=T("python","Python node","Code",CCode,"Trusted local NumPy RGB per-frame process(frame,t,index,params). Choose a local Python with NumPy; no AI runtime or downloads. Same size/rate, SDR 8-bit.");
                py.Engine=true;py.Add(new TParam{Key="code",Label="Code",Kind="code",DefS="def process(frame, t, index, params):\n    return frame\n"}).Add(TParam.Text("params","Parameters (key=value; …)","strength=0.5")).Add(TParam.File("runtime","Local Python","Python|python.exe;python3.exe"));
                var avs=T("avisynth","AviSynth+ script","Code",CCode,"Trusted local AviSynth+ code through FFmpeg. Use %SOURCE% or one explicit installed source plugin. Retain native 8-bit YUV420 size/rate; original audio copied; no fallback or automatic install.");
                avs.Engine=true;avs.Add(TParam.Pick("loader","Source loader",0,"Script owns %SOURCE%","LWLibavVideoSource","FFVideoSource","DirectShowSource")).Add(TParam.Folder("folder","Local working folder (optional)")).Add(new TParam{Key="code",Label="Script",Kind="code",DefS="FFVideoSource(\"%SOURCE%\", cache=false)\n"});
                // outputs
                var o = T("output", "Encoder / output", "Output", COut, "Encodes the result (FFmpeg Forge's formats and encoders). Several outputs can run from the same pipeline.");
                o.Outputs = new string[0];
                o.Add(TParam.Pick("format", "Format", 0, OutFormats)).Add(TParam.Pick("vcodec", "Video codec", 0, Formats.VideoCodecs.Select(c => c.Label).ToArray())).Add(TParam.Pick("quality", "Quality", 1, "Maximum", "Very high", "Balanced", "Compact", "Very compact"))
                 .Add(TParam.Pick("atrack", "Audio routing", 0, new[]{"Source setting"}.Concat(Enumerable.Range(1,16).Select(x=>"Export track "+x)).Concat(new[]{"Copy all audio tracks (MKV video)","Encode all audio tracks (MKV/MP4 video)"}).ToArray()))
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

        /// One-line description of a node's settings (shown under its title).
        public static string Summary(PNode n)
        {
            try {
            var t = Get(n.Type); if (t == null) return "";
            switch (n.Type)
            {
                case "source": return n.Num("dur", 0) > 0 ? "trim " + Fx.F(n.Num("start", 0)) + " s +" + Fx.F(n.Num("dur", 0)) + " s" : "files of the run";
                case "condition": return Props[Math.Min(Props.Length - 1, n.Int("prop", 0))] + " " + Ops[Math.Min(Ops.Length - 1, n.Int("op", 0))] + " " + n.Get("value");
                case "ffmpeg": case "ffaudio": return n.Get("chain");
                case "scale": return n.Int("type", 0) == 0 ? "Lanczos → " + n.Int("height", 1080) + "p" : Scaling.Types[Math.Min(Scaling.Types.Count - 1, n.Int("type", 1) - 1)].Key.ToUpperInvariant() + " ×" + Fx.F(n.Num("factor", 2));
                case "color": return Grades[Math.Min(4, n.Int("src", 0))].Replace(" of the main window", "").Replace("This node's own grade (Edit…)", "own grade");
                case "restore": return Restoration.SourceNames[1 + Math.Min(6, n.Int("src", 1))];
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
            } catch { return "Invalid settings"; }
        }
    }

    public static class PipelineTemplates
    {
        public static Pipeline AviSynthBatch(string code,string folder){
            var p=new Pipeline{Name="AviSynth+ batch",Description="Run one explicitly reviewed local script on each input. Select an installed source loader if the script does not contain %SOURCE%. Independent Pipeline output settings, not the main conversion settings."};
            var a=p.Add("source",60,60);
            var b=p.Add("avisynth",60,180,"code",code??"FFVideoSource(\"%SOURCE%\", cache=false)\n","folder",folder??"","loader","0");
            var formats=Formats.All.Where(f=>f.Kind==MediaKind.Video||f.Kind==MediaKind.Audio).ToList();
            var o=p.Add("output",60,300,"format",formats.FindIndex(f=>f.Ext=="mkv"&&f.VCodec=="ffv1").ToString(),"suffix"," (AviSynth)");
            p.Link(a,b);p.Link(b,o);return p;
        }
        public static List<Pipeline> Templates()
        {
            var r=new List<Pipeline>();
            var p=new Pipeline { Name="Conventional cleanup", Description="Conventional source, denoise, Lanczos scale and output." };
            var a=p.Add("source",60,60); var b=p.Add("denoise",60,170); var c=p.Add("scale",60,280); var d=p.Add("output",60,390);
            p.Link(a,b); p.Link(b,c); p.Link(c,d); r.Add(p);
            p=new Pipeline { Name="Conditional deinterlace", Description="Select a branch according to the source field order." };
            a=p.Add("source",160,60); b=p.Add("condition",160,170,"prop","4","op","4","value","1");
            c=p.Add("deint",40,280); d=p.Add("join",160,390); var e=p.Add("output",160,500);
            p.Link(a,b);p.Link(b,c,0);p.Link(c,d,0,0);p.Link(b,d,1,1);p.Link(d,e);r.Add(p);
            r.Add(AviSynthBatch(null,null));
            return r;
        }
    }
}
