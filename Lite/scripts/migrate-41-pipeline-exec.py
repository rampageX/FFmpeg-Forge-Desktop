"""Stage bounded conventional Pipeline execution using the verified imported model.
No network/AI/code nodes. No arbitrary filter scripts. No persistent cache.
"""
from pathlib import Path

def edit(p, pairs):
    p=Path(p);s=p.read_text(encoding="utf-8-sig")
    for a,b in pairs:
        if s.count(a)!=1: raise ValueError("Unexpected anchor: "+a[:100])
        s=s.replace(a,b,1)
    p.write_bytes(s.encode("utf-8-sig"))

Path("src/PipelineExec.cs").write_bytes(r'''using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    public sealed class PipelineOutput
    {
        public string Source, Destination, Demuxer, Encoder, Arguments;
        public double Start, Duration;
        public int NodeId;
        public long InputSize;
        public DateTime InputWriteTime;
    }

    // The first executable slice is deliberately bounded: local SDR 8-bit, one video
    // and at most one audio track, no extra streams. Other routes fail closed.
    public static class PipelineExec
    {
        static readonly HashSet<string> Supported = new HashSet<string> {
            "source","condition","join","ffmpeg","ffaudio","deint","denoise","scale","fps","sharpen","loudnorm","audiolab","output"
        };
        static readonly HashSet<string> VideoKeys = new HashSet<string> { "h264","h265","av1","nvh264","nvh265","nvav1","ffv1" };
        static readonly Dictionary<string,string> Demuxers = new Dictionary<string,string> {
            {"mkv","matroska"},{"mp4","mov"},{"m4v","mov"},{"mov","mov"},{"avi","avi"},{"webm","matroska"},{"mpg","mpeg"},{"ts","mpegts"},{"m2ts","mpegts"}
        };
        // Only filter-specific numeric options from this small allowlist are executable.
        // A general FFmpeg expression can read files, start streams or use command filters.
        static readonly Dictionary<string,string[]> VOptions = new Dictionary<string,string[]> {
            {"eq",new[]{"contrast","brightness","saturation","gamma"}},
            {"hflip",new string[0]},{"vflip",new string[0]},{"negate",new string[0]},{"null",new string[0]}
        };
        static readonly Dictionary<string,string[]> AOptions = new Dictionary<string,string[]> {
            {"highpass",new[]{"f"}},{"lowpass",new[]{"f"}},{"volume",new[]{"volume"}},{"anull",new string[0]}
        };

        static string CheckedFilter(string chain, bool audio)
        {
            var allowed=audio?AOptions:VOptions;
            if(string.IsNullOrWhiteSpace(chain) || chain.Length>1024) throw new InvalidOperationException("Empty or oversized filter chain.");
            var parts=chain.Split(',');
            if(parts.Length>16) throw new InvalidOperationException("Too many custom filters.");
            foreach(var f in parts) {
                var a=f.Trim().Split(new[]{'='},2); string[] opts;
                if(!allowed.TryGetValue(a[0],out opts)) throw new InvalidOperationException("Filter not enabled for Pipeline execution: "+a[0]);
                if(a.Length==1) { if(opts.Length!=0) throw new InvalidOperationException("Explicit numeric options required: "+a[0]); continue; }
                if(opts.Length==0) throw new InvalidOperationException("Unexpected filter options.");
                foreach(var o in a[1].Split(':')) {
                    var kv=o.Split('=');
                    double value;
                    if(kv.Length!=2 || !opts.Contains(kv[0]) || !Regex.IsMatch(kv[1],@"^[+-]?\d{1,5}(\.\d{1,6})?$") ||
                        !double.TryParse(kv[1],System.Globalization.NumberStyles.Float,Fx.IC,out value) || Math.Abs(value)>20000)
                        throw new InvalidOperationException("Unsupported filter option: "+o);
                    if(a[0]=="eq" && Math.Abs(value)>10 || a[0]=="volume" && (value<0 || value>10) ||
                       (a[0]=="highpass" || a[0]=="lowpass") && (value<1 || value>20000))
                        throw new InvalidOperationException("Filter option outside execution limits.");
                }
            }
            return string.Join(",",parts.Select(x=>x.Trim()).ToArray());
        }

        static void Require(bool ok,string error) { if(!ok) throw new InvalidOperationException(error); }
        static void Cancel(Func<bool> cancel) { if(cancel!=null && cancel()) throw new OperationCanceledException(); }
        static string J(double x) { return Fx.F(x); }
        static string S(object o,string key) { return MiniJson.Str(o,key)??""; }
        static double N(object o,string key) { return MiniJson.Num(o,key,double.NaN); }
        static List<object> ArrayAt(object o,string key)
        {
            var d=o as Dictionary<string,object>; object v;
            return d!=null && d.TryGetValue(key,out v) ? v as List<object> : null;
        }
        static string LocalFile(string p)
        {
            Require(!string.IsNullOrWhiteSpace(p) && Path.IsPathRooted(p),"Use an absolute local file path.");
            p=Path.GetFullPath(p);
            Require(File.Exists(p) && p.Length>=3 && char.IsLetter(p[0]) && p[1]==':' && p[2]=='\\' && p.Substring(2).IndexOf(':')<0,"Only ordinary local drive files are supported.");
            return p;
        }
        sealed class Info
        {
            public string Path, Demuxer, Field, Codec;
            public int W,H,Channels,Rate;
            public double Duration,Fps,Bitrate;
            public bool Interlaced { get { return Field=="tt"||Field=="bb"||Field=="tb"||Field=="bt"; } }
        }
        static Info Inspect(string p)
        {
            p=LocalFile(p); string demuxer;
            Require(Demuxers.TryGetValue(Formats.ExtOf(p),out demuxer),"Input container not enabled: "+p);
            var root=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f "+demuxer+
                " -show_entries stream=codec_type,codec_name,pix_fmt,width,height,field_order,color_space,color_primaries,color_transfer,avg_frame_rate,channels,sample_rate:stream_disposition=attached_pic:format=duration,bit_rate -show_chapters -of json "+Fx.Q(p),30000));
            var streams=ArrayAt(root,"streams");
            Require(streams!=null,"Could not probe source.");
            var chapters=ArrayAt(root,"chapters");
            Require(chapters==null||chapters.Count==0,"Chapter preservation is not enabled in this slice.");
            var v=streams.Where(x=>S(x,"codec_type")=="video").ToList();
            var a=streams.Where(x=>S(x,"codec_type")=="audio").ToList();
            Require(v.Count==1 && a.Count<=1 && streams.Count==v.Count+a.Count,"Pipeline execution currently requires one video and at most one audio track; subtitles, attachments and extra tracks are not yet supported.");
            var video=v[0]; object format=((Dictionary<string,object>)root)["format"];
            var disp=((Dictionary<string,object>)video).ContainsKey("disposition")?((Dictionary<string,object>)video)["disposition"]:null;
            Require(MiniJson.Num(disp,"attached_pic",0)==0,"Attached artwork is not a video source.");
            string pix=S(video,"pix_fmt"),trc=S(video,"color_transfer"),prim=S(video,"color_primaries"),matrix=S(video,"color_space");
            Require(pix=="yuv420p" && (trc=="unknown"||trc==""||trc=="bt709"||trc=="smpte170m"||trc=="bt470bg"||trc=="gamma22"||trc=="gamma28") &&
                !prim.StartsWith("bt2020") && !matrix.StartsWith("bt2020"),"Only SDR 8-bit yuv420p is enabled; HDR, wide gamut and high bit depth remain gated.");
            var i=new Info {Path=p,Demuxer=demuxer,W=(int)N(video,"width"),H=(int)N(video,"height"),Field=S(video,"field_order"),Codec=S(video,"codec_name"),
                Duration=N(format,"duration"),Bitrate=N(format,"bit_rate"),Channels=a.Count==0?0:(int)N(a[0],"channels"),Rate=a.Count==0?0:(int)N(a[0],"sample_rate")};
            Require(i.W>0 && i.H>0 && i.Duration>0 && !double.IsInfinity(i.Duration),"Invalid source dimensions or duration.");
            var fps=S(video,"avg_frame_rate").Split('/');
            i.Fps=fps.Length==2?Fx.D(fps[0])/Fx.D(fps[1]):double.NaN;
            Require(a.Count==0 || i.Channels>=1 && i.Channels<=2 && i.Rate>=8000 && i.Rate<=192000,"Only mono/stereo audio is enabled.");
            return i;
        }

        sealed class Route
        {
            public List<string> V=new List<string>(), A=new List<string>();
            public bool Deinterlaced;
            public Route Copy() { return new Route {V=new List<string>(V),A=new List<string>(A),Deinterlaced=Deinterlaced}; }
        }
        sealed class Evaluator
        {
            readonly Pipeline p; readonly Info i;
            readonly Dictionary<int,Route[]> memo=new Dictionary<int,Route[]>();
            public Evaluator(Pipeline p,Info i) {this.p=p;this.i=i;}
            Route Input(PNode n,int port)
            {
                var l=p.Links.FirstOrDefault(x=>x.To==n.Id && x.ToPort==port);
                return l==null?null:Eval(p.Node(l.From))[l.FromPort];
            }
            bool Condition(PNode n)
            {
                int prop=n.Int("prop",4),op=n.Int("op",4); string value=n.Get("value").Trim(),s=null; double x=double.NaN;
                switch(prop) {
                    case 0:x=i.H;break; case 1:x=i.W;break; case 2:x=i.Fps;break; case 3:x=i.Duration;break;
                    case 4:Require(i.Interlaced||i.Field=="progressive","Field order unknown; condition cannot be evaluated.");x=i.Interlaced?1:0;break;
                    case 5:x=0;break; case 6:x=i.Channels>0?1:0;break; case 7:x=i.Channels;break;
                    case 8:s=i.Codec;break; case 9:x=i.Bitrate/1000000;break; case 10:s=Path.GetFileName(i.Path);break;
                }
                if(s!=null) {
                    if(op==4)return string.Equals(s,value,StringComparison.OrdinalIgnoreCase);
                    if(op==5)return !string.Equals(s,value,StringComparison.OrdinalIgnoreCase);
                    if(op==6)return s.IndexOf(value,StringComparison.OrdinalIgnoreCase)>=0;
                    throw new InvalidOperationException("String conditions support equals, not equal or contains.");
                }
                double y=Fx.D(value);
                Require(!double.IsNaN(x)&&!double.IsInfinity(x)&&!double.IsNaN(y)&&!double.IsInfinity(y)&&op!=6,"Invalid numeric condition.");
                switch(op) {case 0:return x>y;case 1:return x>=y;case 2:return x<y;case 3:return x<=y;case 4:return x==y;case 5:return x!=y;}
                throw new InvalidOperationException("Unknown condition.");
            }
            Route[] Eval(PNode n)
            {
                Route[] old;if(memo.TryGetValue(n.Id,out old))return old;
                Route[] result;
                if(n.Type=="source")result=new[]{new Route()};
                else if(n.Type=="join") {
                    var a=Input(n,0);var b=Input(n,1);
                    Require(a==null||b==null,"Both inputs of a Join are active; use mutually exclusive branches.");
                    result=new[]{a??b};
                } else {
                    var a=Input(n,0);
                    if(n.Type=="condition") result=a==null?new Route[2]:(Condition(n)?new[]{a,null}:new[]{null,a});
                    else if(a==null || n.Bypass)result=new[]{a};
                    else {
                        var r=a.Copy();
                        switch(n.Type) {
                            case "ffmpeg":r.V.Add(CheckedFilter(n.Get("chain"),false));break;
                            case "ffaudio":r.A.Add(CheckedFilter(n.Get("chain"),true));break;
                            case "deint":r.V.Add("bwdif=mode="+(n.Int("mode",0)==0?"send_field":"send_frame")+":parity=auto:deint=all");r.Deinterlaced=true;break;
                            case "denoise":
                                int k=n.Int("str",1);
                                r.V.Add(n.Int("algo",0)==0? "hqdn3d="+new[]{"2","4","6"}[k] : "nlmeans=s="+new[]{"2","4","7"}[k]);break;
                            case "scale":
                                Require(n.Int("type",0)==0,"Only Lanczos scale is enabled.");
                                int h=(int)n.Num("height",1080);h+=h%2;
                                r.V.Add("scale=-2:"+h+":flags=lanczos");break;
                            case "fps":
                                Require(n.Int("mode",0)==0,"Motion interpolation is not yet enabled.");
                                r.V.Add("fps="+J(n.Num("fps",60)));break;
                            case "sharpen":r.V.Add("cas=strength="+J(n.Num("str",0.4)));break;
                            case "loudnorm":r.A.Add("loudnorm=I="+new[]{-16,-23,-24,-14}[n.Int("target",0)]+":TP=-1.5:LRA=11");break;
                            case "audiolab":
                                var settings=new AudioLabSettings {Enabled=true,Denoise=n.Int("dn",1),Strength=n.Int("str",1),Declip=n.Bool("declip",false),Declick=n.Bool("declick",false),Vinyl=n.Bool("vinyl",false),Mbc=n.Int("mbc",0)};
                                Require(settings.Mbc==0||i.Rate>=48000,"Multiband compressor requires at least 48 kHz in this slice.");
                                string error;var pre=AudioLab.PreChain(settings,out error);Require(error==null,error);
                                var post=AudioLab.PostChain(settings);if(!string.IsNullOrEmpty(pre))r.A.Add(pre);if(!string.IsNullOrEmpty(post))r.A.Add(post);break;
                            default:throw new InvalidOperationException("Unimplemented processing node: "+n.Type);
                        }
                        result=new[]{r};
                    }
                }
                memo[n.Id]=result;return result;
            }
            public Route Output(PNode n) { return Input(n,0); }
        }

        public static List<PipelineOutput> Plan(Pipeline graph,IEnumerable<string> inputs,string destination,Action<string> log,Func<bool> cancel)
        {
            string error; var p=Pipeline.FromJson(graph.ToJson(),out error);
            Require(p!=null,error);var issues=p.Validate();Require(issues.Count==0,string.Join("; ",issues.ToArray()));
            Require(p.Nodes.Count(n=>n.Type=="source")==1,"Exactly one source node is required.");
            Require(p.Nodes.All(n=>Supported.Contains(n.Type)),"Graph contains a node not enabled for execution: "+string.Join(", ",p.Nodes.Where(n=>!Supported.Contains(n.Type)).Select(n=>n.Type).Distinct().ToArray()));
            Require(!p.Nodes.Any(n=>n.Bypass&&(n.Type=="source"||n.Type=="condition"||n.Type=="join"||n.Type=="output")),"Source, logic and output nodes cannot be bypassed.");
            foreach(var n in p.Nodes) {
                if(n.Type=="ffmpeg"||n.Type=="ffaudio")CheckedFilter(n.Get("chain"),n.Type=="ffaudio");
                if(n.Type=="scale")Require(n.Int("type",0)==0,"Only Lanczos scale is enabled.");
                if(n.Type=="fps")Require(n.Int("mode",0)==0,"Motion interpolation is not yet enabled.");
            }
            var outputs=p.Nodes.Where(n=>n.Type=="output").ToList();
            Require(outputs.Count<=16,"At most 16 output nodes are supported.");
            var reached=new HashSet<int>();var todo=new Stack<int>(outputs.Select(n=>n.Id));
            while(todo.Count>0){int id=todo.Pop();if(!reached.Add(id))continue;foreach(var l in p.Links.Where(l=>l.To==id))todo.Push(l.From);}
            Require(reached.Count==p.Nodes.Count,"Every node must connect to an output.");
            var outputFormats=Formats.All.Where(f=>f.Kind==MediaKind.Video||f.Kind==MediaKind.Audio).ToList();
            foreach(var n in outputs) {
                Require(string.IsNullOrWhiteSpace(n.Get("dir")),"Clear per-node output folders; choose a destination for this run.");
                var fmt=outputFormats[n.Int("format",0)];
                string key=Formats.VideoCodecs[n.Int("vcodec",0)].Key;
                if(key=="auto")key=fmt.VCodec;
                Require(!fmt.Dynamic&&fmt.Kind==MediaKind.Video&&(fmt.Ext=="mkv"||fmt.Ext=="mp4")&&VideoKeys.Contains(key)&&!(fmt.Ext=="mp4"&&key=="ffv1"),"Output codec/container not enabled: "+fmt.Label+" / "+key);
                Require(fmt.ACodec=="aac"||fmt.ACodec=="flac","Only AAC or FLAC audio output is enabled.");
                var suffix=n.Get("suffix");
                Require(!string.IsNullOrWhiteSpace(suffix)&&suffix.Length<=80&&suffix.IndexOfAny(Path.GetInvalidFileNameChars())<0&&!suffix.EndsWith(".")&&!suffix.EndsWith(" "),"Invalid output filename suffix.");
            }
            destination=Path.GetFullPath(destination);
            Require(Directory.Exists(destination),"Choose an existing output folder.");
            var inputList=inputs.Select(LocalFile).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Require(inputList.Count>0&&inputList.Count<=100,"Select 1–100 input files.");
            var occupied=new HashSet<string>(inputList,StringComparer.OrdinalIgnoreCase);
            var plans=new List<PipelineOutput>();
            var src=p.Nodes.Single(n=>n.Type=="source");
            foreach(var path in inputList) {
                Cancel(cancel); if(log!=null)log("Checking "+path);
                var i=Inspect(path); double start=src.Num("start",0),dur=src.Num("dur",0);
                Require(start<i.Duration,"Trim starts beyond EOF: "+path);
                dur=dur>0?Math.Min(dur,i.Duration-start):i.Duration-start;
                var e=new Evaluator(p,i);int count=0;
                foreach(var n in outputs) {
                    Cancel(cancel);var r=e.Output(n);if(r==null)continue;
                    Require(!i.Interlaced||r.Deinterlaced,"Interlaced source requires a deinterlacing node before output.");
                    Require(r.A.Count==0||i.Channels>0,"Active audio filters require an audio track.");
                    var fmt=outputFormats[n.Int("format",0)];
                    string key=Formats.VideoCodecs[n.Int("vcodec",0)].Key;if(key=="auto")key=fmt.VCodec;
                    string target=Path.GetFullPath(Path.Combine(destination,Path.GetFileNameWithoutExtension(path)+n.Get("suffix")+"."+fmt.Ext));
                    Require(occupied.Add(target)&&!File.Exists(target)&&!Directory.Exists(target),"Output exists or conflicts with another source/output: "+target);
                    var settings=new ConvSettings {QualityIdx=n.Int("quality",1)};
                    string args="-protocol_whitelist file -f "+i.Demuxer+" -ss "+J(start)+" -t "+J(dur)+" -i "+Fx.Q(path)+
                        " -map 0:v:0 -map 0:a:0? -sn -dn";
                    if(r.V.Count>0)args+=" -vf "+Fx.Q(string.Join(",",r.V.ToArray()));
                    args+=" "+CommandBuilder.VideoArgs(key,settings,fmt.Ext);
                    if(i.Channels>0) {
                        // Recent FFmpeg may deliver a whole short loudnorm clip as one huge audio frame.
                        // FLAC cannot encode a frame larger than its maximum block size. Resample first,
                        // then bound frame size without padding the last frame or changing duration.
                        if(fmt.ACodec=="flac") { r.A.Add("aresample="+i.Rate); r.A.Add("asetnsamples=n=4096:p=0"); }
                        if(r.A.Count>0)args+=" -af "+Fx.Q(string.Join(",",r.A.ToArray()));
                        args+=" "+CommandBuilder.AudioArgs(fmt.ACodec,n.Int("akbps",0))+" -ar "+i.Rate;
                    } else args+=" -an";
                    args+=" -map_metadata 0 -map_chapters -1"+(fmt.Ext=="mp4"?" -movflags +faststart":"");
                    var info=new FileInfo(path);
                    plans.Add(new PipelineOutput {Source=path,Destination=target,Demuxer=i.Demuxer,Encoder=key,Arguments=args,Start=start,Duration=dur,NodeId=n.Id,InputSize=info.Length,InputWriteTime=info.LastWriteTimeUtc});
                    count++;
                }
                Require(count>0,"No output branch active for "+path);
            }
            return plans;
        }

        public static void Execute(List<PipelineOutput> plans,Action<double> progress,Action<string> log,Func<bool> cancel)
        {
            int done=0;
            foreach(var p in plans) {
                Cancel(cancel);var source=new FileInfo(p.Source);
                Require(source.Exists&&source.Length==p.InputSize&&source.LastWriteTimeUtc==p.InputWriteTime,"Source changed after planning: "+p.Source);
                Require(!File.Exists(p.Destination)&&!Directory.Exists(p.Destination),"Output exists: "+p.Destination);
                string temp=Path.Combine(Path.GetDirectoryName(p.Destination),".forge-"+Guid.NewGuid().ToString("N")+Path.GetExtension(p.Destination));
                try {
                    string error;if(log!=null)log("Encoding "+p.Encoder+" → "+p.Destination);
                    int code=Fx.Run(p.Arguments+" "+Fx.Q(temp),p.Duration,x=>{if(progress!=null)progress((done+x)/plans.Count);},log,cancel,out error);
                    Cancel(cancel);Require(code==0&&File.Exists(temp)&&new FileInfo(temp).Length>0,"FFmpeg failed ("+code+"): "+error);
                    File.Move(temp,p.Destination); // atomically refuses overwrites, even after a race
                    done++;if(progress!=null)progress((double)done/plans.Count);
                    if(log!=null)log("Written: "+p.Destination);
                } finally {try{File.Delete(temp);}catch{}}
            }
        }
    }
}
'''.encode("utf-8-sig"))

edit("src/PipelineStudio.cs",[
('readonly GradientBar bar;', 'readonly GradientBar bar;\n        readonly FlatBtn runButton, stopButton;'),
('var bar1 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(46),','var bar1 = new FlowLayoutPanel { Dock = DockStyle.Top, AutoScroll = true, Height = Theme.S(60),'),
('Text = "Reference files (grade preview)"','Text = "Input files (local SDR video)"'),
('            bottom.Controls.Add(logBox); bottom.Controls.Add(bar); bottom.Controls.Add(fp);','''            var runRow = new FlowLayoutPanel {Dock=DockStyle.Top, Height=Theme.S(38),WrapContents=false};
            runButton = new FlatBtn("Run pipeline…") {Width=Theme.S(132),Height=Theme.S(30),Primary=true};
            stopButton = new FlatBtn("Stop") {Width=Theme.S(76),Height=Theme.S(30),Enabled=false};
            runButton.Click += (s,e) => RunPipeline();
            stopButton.Click += (s,e) => {cancel=true;stopButton.Enabled=false;Log("Cancelling…");};
            runRow.Controls.Add(runButton);runRow.Controls.Add(stopButton);
            var logs = new Panel {Dock=DockStyle.Fill};logs.Controls.Add(logBox);logs.Controls.Add(runRow);
            bottom.Controls.Add(logs); bottom.Controls.Add(bar); bottom.Controls.Add(fp);'''),
('            Log("Pipeline Studio — editor only. Execution is not enabled in this candidate.");','            Log("Pipeline Studio — bounded local SDR execution. Unsupported routes are rejected.");'),
('            Log("Open, edit, validate and save conventional .forgepipe graphs. Unsupported nodes are rejected.");','            Log("One video + optional mono/stereo audio, MP4/MKV outputs. No overwrite. Each output has its own FFmpeg pass.");'),
('            if (ActiveControl is TextBoxBase', '            if (busy) return base.ProcessCmdKey(ref msg,k);\n            if (ActiveControl is TextBoxBase'),
('        void Snapshot() {','''        void PostRun(Action a)
        {
            try { if(!IsDisposed && IsHandleCreated) BeginInvoke((Action)(()=>{if(!IsDisposed)a();})); } catch(InvalidOperationException) {}
        }
        void RunPipeline()
        {
            if(busy)return;
            if(!File.Exists(Runner.FFmpeg)||!File.Exists(Runner.FFprobe)){Log("Choose FFmpeg and FFprobe first.");return;}
            var inputs=files.Items.Cast<string>().ToArray();
            if(inputs.Length==0){Log("Add input files first.");return;}
            string destination;
            using(var d=new FolderBrowserDialog {Description="Choose the output folder for this run; no files will be overwritten."})
            {if(d.ShowDialog(this)!=DialogResult.OK)return;destination=d.SelectedPath;}
            string err;var graph=Pipeline.FromJson(P.ToJson(),out err);
            if(graph==null){Log(err);return;}
            busy=true;cancel=false;bar.Value=0;runButton.Enabled=false;stopButton.Enabled=true;
            new Thread(()=>{
                try {
                    var plan=PipelineExec.Plan(graph,inputs,destination,Log,()=>cancel);
                    if(cancel)throw new OperationCanceledException();
                    Log("Preflight passed: "+plan.Count+" output(s), independently encoded.");
                    PipelineExec.Execute(plan,p=>PostRun(()=>bar.Value=p),Log,()=>cancel);
                    Log("Pipeline completed.");
                } catch(OperationCanceledException){Log("Cancelled. Previously completed outputs are retained.");}
                catch(Exception ex){Log("Pipeline failed: "+ex.Message);}
                finally {PostRun(()=>{busy=false;runButton.Enabled=true;stopButton.Enabled=false;});}
            }){IsBackground=true}.Start();
        }

        void Snapshot() {''')
])
edit("src/MainForm.cs",[
('m.Items.Add("Pipeline Studio (editor only)…"','m.Items.Add("Pipeline Studio…"'),
('                using (var f = new PipelineStudioForm(null)) f.ShowDialog(this);','                if (!ReadyForLiteTool()) return;\n                using (var f = new PipelineStudioForm(null)) f.ShowDialog(this);')
])
edit("src/PipelineModel.cs",[
('Description="Edit-only: source, denoise, scale and output."','Description="Conventional source, denoise, Lanczos scale and output."'),
('Description="Edit-only: select a branch according to the source field order."','Description="Select a branch according to the source field order."')
])
print("Staged bounded conventional Pipeline executor and explicit run/stop UI.")
