using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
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
        public int MotionRate,MotionFrames;
        public string ProfessionalProfile,ProfessionalPixel,ProfessionalCodec,ProfessionalMuxer;
        public string DeliveryMuxer,DeliveryVideo,DeliveryAudio,DeliveryLayout;
        public int DeliveryChannels,DeliveryRate,CopiedAudioCount;
        public string AllAudioCodec,AllAudioMuxer;
        public string DeepPixel,DeepMatrix,DeepPrimaries,DeepTransfer,DeepRange,DeepCodec,DeepMuxer,DeepMaster,DeepLight,DeepNativeMaster;
        public long DeepFrames;
        public int ProfessionalWidth,ProfessionalHeight,ProfessionalChannels,ProfessionalAudioRate;
        public long InputSize;
        public DateTime InputWriteTime;
        public PipelineCache Cache;
    }

    public sealed class PipelineCache
    {
        public string Path, Arguments;
        public bool Persistent;
        public string QtgmcOrder,QtgmcMode;
        public string ScriptKind,ScriptCode,ScriptParams,ScriptPython,ScriptFolder;
        public int ScriptLoader;
        public int ScriptRate,ScriptFrames,ScriptWidth,ScriptHeight;
        public int NodeId,QtgmcRate,QtgmcFrames;
    }

    // Local SDR video, explicit original-track extraction, and verified MKV audio copy.
    // Unverified multi-track processing routes fail closed.
    public static class PipelineExec
    {
        static readonly HashSet<string> Supported = new HashSet<string> {
            "source","condition","join","ffmpeg","ffaudio","deint","denoise","scale","fps","sharpen","loudnorm","audiolab","restore","color","lut","cache","autocrop","qtgmc","python","vapoursynth","avisynth","output"
        };
        static readonly HashSet<string> VideoKeys = new HashSet<string> { "h264","h265","av1","nvh264","nvh265","nvav1","ffv1" };
        sealed class ProProfile
        {
            public string Codec,Profile,Pixel;
            public ProProfile(string codec,string profile,string pixel){Codec=codec;Profile=profile;Pixel=pixel;}
        }
        static readonly Dictionary<string,ProProfile> Professional=new Dictionary<string,ProProfile>{
            {"prores_proxy",new ProProfile("prores","Proxy","yuv422p10le")},
            {"prores_lt",new ProProfile("prores","LT","yuv422p10le")},
            {"prores_std",new ProProfile("prores","Standard","yuv422p10le")},
            {"prores",new ProProfile("prores","HQ","yuv422p10le")},
            {"dnxhr_lb",new ProProfile("dnxhd","DNXHR LB","yuv422p")},
            {"dnxhr_sq",new ProProfile("dnxhd","DNXHR SQ","yuv422p")},
            {"dnxhr",new ProProfile("dnxhd","DNXHR HQ","yuv422p")},
            {"dnxhr_hqx",new ProProfile("dnxhd","DNXHR HQX","yuv422p10le")},
            {"dnxhr_444",new ProProfile("dnxhd","DNXHR 444","yuv444p10le")}
        };
        static bool ProfessionalOutput(OutFormat fmt,string key){
            return !fmt.Dynamic&&fmt.Kind==MediaKind.Video&&fmt.ACodec=="pcm24"&&key==fmt.VCodec&&Professional.ContainsKey(key)&&
                (fmt.Ext=="mov"||fmt.Ext=="mkv"&&key=="prores"||fmt.Ext=="mxf"&&key=="dnxhr");
        }
        sealed class Delivery
        {
            public string Muxer,Video,Audio;
            public Delivery(string muxer,string video,string audio){Muxer=muxer;Video=video;Audio=audio;}
        }
        // Match curated presets, not extensions alone. These codecs and muxers
        // are fixed local output choices, never arbitrary user arguments.
        static readonly Dictionary<string,string> AudioNames=new Dictionary<string,string>{
            {"aac","aac"},{"mp3","mp3"},{"opus","opus"},{"vorbis","vorbis"},{"flac","flac"},{"pcm16","pcm_s16le"},{"pcm24","pcm_s24le"},{"pcm16be","pcm_s16be"},{"alac","alac"},{"ac3","ac3"},{"eac3","eac3"},{"mp2","mp2"},{"wmav2","wmav2"},{"wavpack","wavpack"},{"tta","tta"}
        };
        static readonly Dictionary<string,string> AudioMuxers=new Dictionary<string,string>{
            {"mp3","mp3"},{"m4a","ipod"},{"aac","adts"},{"wav","wav"},{"flac","flac"},{"ogg","ogg"},{"opus","opus"},{"wma","asf"},{"aiff","aiff"},{"ac3","ac3"},{"eac3","eac3"},{"mp2","mp2"},{"mka","matroska"},{"wv","wv"},{"tta","tta"},{"au","au"},{"w64","w64"},{"oga","ogg"}
        };
        static readonly Dictionary<string,string> VideoNames=new Dictionary<string,string>{
            {"h264","h264"},{"h265","hevc"},{"av1","av1"},{"vp9","vp9"},{"vp8","vp8"},{"mpeg4","mpeg4"},{"mpeg2","mpeg2video"},{"wmv2","wmv2"},{"theora","theora"}
        };
        static Delivery Conventional(OutFormat fmt,string key){
            if(fmt.Dynamic)return null;
            string audio,mux,video;
            if(!AudioNames.TryGetValue(fmt.ACodec,out audio))return null;
            if(fmt.Kind==MediaKind.Audio)
                return (key==null||key=="auto")&&AudioMuxers.TryGetValue(fmt.Ext,out mux)?new Delivery(mux,null,audio):null;
            if(fmt.Kind!=MediaKind.Video||!VideoNames.TryGetValue(key,out video))return null;
            switch(fmt.Ext){
                case "mov":case "m4v":case "3gp":case "3g2":if(key!="h264"||fmt.ACodec!="aac")return null;mux=fmt.Ext=="m4v"?"ipod":fmt.Ext;break;
                case "webm":if((key!="vp9"&&key!="vp8")||fmt.ACodec!="opus")return null;mux="webm";break;
                case "avi":if(key!="mpeg4"||fmt.ACodec!="mp3")return null;mux="avi";break;
                case "wmv":case "asf":if(key!="wmv2"||fmt.ACodec!="wmav2")return null;mux="asf";break;
                case "flv":if(key!="h264"||fmt.ACodec!="aac")return null;mux="flv";break;
                case "ts":case "m2ts":if(key!="h264"||!(fmt.ACodec=="aac"||fmt.ACodec=="ac3"))return null;mux="mpegts";break;
                case "mpg":case "vob":if(key!="mpeg2"||!(fmt.ACodec=="mp2"||fmt.ACodec=="ac3"))return null;mux=fmt.Ext=="mpg"?"mpeg":"vob";break;
                case "ogv":if(key!="theora"||fmt.ACodec!="vorbis")return null;mux="ogg";break;
                case "nut":if(key!="h264"||fmt.ACodec!="flac")return null;mux="nut";break;
                default:return null;
            }
            return new Delivery(mux,video,audio);
        }
        static bool SupportedLayout(int channels,string layout){return channels==1||channels==2||channels==6&&layout=="5.1"||channels==8&&layout=="7.1";}
        static bool LosslessNativeRate(int rate){return new[]{44100,48000,88200,96000,176400,192000}.Contains(rate);}
        static bool NativePcm24(OutFormat fmt){return fmt.Kind==MediaKind.Audio&&(fmt.Ext=="flac"&&fmt.ACodec=="flac"||fmt.Ext=="wav"&&fmt.ACodec=="pcm24"||fmt.Ext=="w64"&&fmt.ACodec=="pcm24");}
        static bool FixedAudio(string key){return new[]{"flac","pcm16","pcm24","pcm16be","alac","wavpack","tta"}.Contains(key);}
        static readonly Dictionary<string,string> Demuxers = new Dictionary<string,string> {
            {"mkv","matroska"},{"mp4","mov"},{"m4v","mov"},{"mov","mov"},{"avi","avi"},{"webm","matroska"},{"mpg","mpeg"},{"ts","mpegts"},{"m2ts","mpegts"},
            {"wav","wav"},{"flac","flac"},{"mka","matroska"},{"mp3","mp3"},{"m4a","mov"},{"aac","aac"},{"ogg","ogg"},{"opus","ogg"},{"wma","asf"},{"aiff","aiff"},{"aif","aiff"},{"ac3","ac3"},{"eac3","eac3"},{"mp2","mp3"},{"wv","wv"},{"tta","tta"},{"au","au"},{"w64","w64"},{"oga","ogg"}
        };
        // Only filter-specific numeric options from this small allowlist are executable.
        // A general FFmpeg expression can read files, start streams or use command filters.
        static readonly Dictionary<string,string[]> VOptions = new Dictionary<string,string[]> {
            {"eq",new[]{"contrast","brightness","saturation","gamma"}},
            {"hflip",new string[0]},{"vflip",new string[0]},{"negate",new string[0]},{"null",new string[0]},
            {"hqdn3d",new[]{"luma_spatial","chroma_spatial","luma_tmp","chroma_tmp"}},
            {"unsharp",new[]{"lx","ly","la","cx","cy","ca"}},
            {"median",new[]{"radius","radiusV","percentile","planes"}}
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
                    if(a[0]=="hqdn3d"&&(value<0||value>20)||
                       a[0]=="unsharp"&&((kv[0]=="la"||kv[0]=="ca")?(value< -1.5||value>1.5):(value<3||value>13||value!=Math.Truncate(value)||((int)value)%2==0))||
                       a[0]=="median"&&(kv[0]=="percentile"?(value<0||value>1):kv[0]=="planes"?(value<1||value>7||value!=Math.Truncate(value)):(value<1||value>5||value!=Math.Truncate(value))))
                        throw new InvalidOperationException("Filter option outside execution limits: "+o);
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
            return AdvancedRecovery.RequireLocalResource(p);
        }
        sealed class Info
        {
            public string Path, Demuxer, Field, Codec, Matrix, Primaries, Transfer, Range, TimeBase, AudioTimeBase, AudioCodec;
            public int W,H,Channels,Rate,AudioIndex,AudioCount;
            public bool AudioOnly,ExplicitAudio,CopyAllAudio,EncodeAllAudio;
            public string Sar,AudioLayout,Pixel;
            public bool Deep,Hdr,Sdr2020;
            public double Duration,Fps,Bitrate;
            public bool Interlaced { get { return Field=="tt"||Field=="bb"||Field=="tb"||Field=="bt"; } }
        }
        static Info Inspect(string p,int track=0,bool allowAudio=false,bool copyAllAudio=false,bool encodeAllAudio=false)
        {
            p=LocalFile(p); string demuxer;
            Require(Demuxers.TryGetValue(Formats.ExtOf(p),out demuxer),"Input container not enabled: "+p);
            var root=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f "+demuxer+
                " -show_entries stream=codec_type,codec_name,pix_fmt,width,height,field_order,color_space,color_primaries,color_transfer,color_range,sample_aspect_ratio,avg_frame_rate,time_base,channels,sample_rate,channel_layout:stream_disposition=attached_pic:format=duration,bit_rate -show_chapters -of json "+Fx.Q(p),30000));
            var streams=ArrayAt(root,"streams");
            Require(streams!=null,"Could not probe source.");
            var chapters=ArrayAt(root,"chapters");
            Require(chapters==null||chapters.Count==0,"Chapter preservation is not enabled in this slice.");
            var v=streams.Where(x=>S(x,"codec_type")=="video").ToList();
            var a=streams.Where(x=>S(x,"codec_type")=="audio").ToList();
            Require(v.Count<=1 && a.Count<=16 && streams.Count==v.Count+a.Count && track>=0 && (copyAllAudio||encodeAllAudio|| (track==0?a.Count<=1:allowAudio&&track<=a.Count)),"Select an explicit audio track for multiple audio streams; subtitles, attachments and extra video streams are not supported.");
            Require(v.Count==1||allowAudio&&a.Count>0,"No admitted video or audio source.");
            if(copyAllAudio||encodeAllAudio)Require(Formats.ExtOf(p)=="mkv"&&v.Count==1&&a.Count>0&&S(streams[0],"codec_type")=="video","Copy all audio requires a local MKV with video first and at least one audio track.");
            object format=((Dictionary<string,object>)root)["format"];
            int ai=track>0?track-1:0;
            var selected=a.Count==0?null:a[ai];
            var info=new Info {Path=p,Demuxer=demuxer,Duration=N(format,"duration"),Bitrate=N(format,"bit_rate"),AudioIndex=ai,AudioCount=a.Count,ExplicitAudio=track>0,CopyAllAudio=copyAllAudio,EncodeAllAudio=encodeAllAudio,
                Channels=selected==null?0:(int)N(selected,"channels"),Rate=selected==null?0:(int)N(selected,"sample_rate"),AudioTimeBase=selected==null?"":S(selected,"time_base"),AudioCodec=selected==null?"":S(selected,"codec_name"),AudioLayout=selected==null?"":S(selected,"channel_layout")};
            Require(info.Duration>0&&!double.IsInfinity(info.Duration),"Invalid source duration.");
            Require(copyAllAudio||encodeAllAudio||selected==null||SupportedLayout(info.Channels,info.AudioLayout)&&info.Rate>=8000&&info.Rate<=192000,"Audio requires mono/stereo or explicitly tagged 5.1/7.1 channels and a supported rate.");
            if(v.Count==0){info.AudioOnly=true;info.Fps=double.NaN;return info;}
            var video=v[0];
            var disp=((Dictionary<string,object>)video).ContainsKey("disposition")?((Dictionary<string,object>)video)["disposition"]:null;
            Require(MiniJson.Num(disp,"attached_pic",0)==0,"Attached artwork is not a video source.");
            string pix=S(video,"pix_fmt"),trc=S(video,"color_transfer"),prim=S(video,"color_primaries"),matrix=S(video,"color_space");
            bool sdr2020=trc=="bt709"&&prim=="bt2020"&&matrix=="bt2020nc"&&S(video,"color_range")=="tv";
            bool sdr8=pix=="yuv420p"&&(trc=="unknown"||trc==""||trc=="bt709"||trc=="smpte170m"||trc=="bt470bg"||trc=="gamma22"||trc=="gamma28")&&(!prim.StartsWith("bt2020")&&!matrix.StartsWith("bt2020")||sdr2020);
            bool hdr=(trc=="smpte2084"||trc=="arib-std-b67")&&prim=="bt2020"&&matrix=="bt2020nc";
            bool deep=pix=="yuv420p10le"&&S(video,"color_range")=="tv"&&(hdr||sdr2020||trc=="bt709"&&prim=="bt709"&&matrix=="bt709");
            Require(sdr8||deep&&allowAudio,"Only SDR 8-bit or explicitly tagged limited-range SDR/PQ/HLG 10-bit yuv420p is enabled.");
            info.Pixel=pix;info.Deep=deep;info.Hdr=hdr;info.Sdr2020=sdr2020;
            info.W=(int)N(video,"width");info.H=(int)N(video,"height");info.Field=S(video,"field_order");info.Codec=S(video,"codec_name");
            info.Matrix=matrix;info.Primaries=prim;info.Transfer=trc;info.Range=S(video,"color_range");info.Sar=S(video,"sample_aspect_ratio");info.TimeBase=S(video,"time_base");
            Require(info.W>0&&info.H>0,"Invalid source dimensions.");
            var fps=S(video,"avg_frame_rate").Split('/');
            info.Fps=fps.Length==2?Fx.D(fps[0])/Fx.D(fps[1]):double.NaN;
            return info;
        }

        sealed class Route
        {
            public List<string> V=new List<string>(), A=new List<string>();
            public bool Deinterlaced, TimingChanged, GeometryChanged, ToneMapped;
            public string ManagedSdr;
            public int MotionRate,MotionFrames;
            public PipelineCache Cache;
            public Route Copy() { return new Route {V=new List<string>(V),A=new List<string>(A),Deinterlaced=Deinterlaced,TimingChanged=TimingChanged,GeometryChanged=GeometryChanged,ToneMapped=ToneMapped,ManagedSdr=ManagedSdr,MotionRate=MotionRate,MotionFrames=MotionFrames,Cache=Cache}; }
        }
        sealed class Evaluator
        {
            readonly Pipeline p; readonly Info i; readonly GradeSettings[] grades;
            readonly string destination;readonly double start,duration;
            readonly Action<string> log;readonly Func<bool> cancel;
            string crop;bool cropMeasured;
            readonly Dictionary<int,Route[]> memo=new Dictionary<int,Route[]>();
            public Evaluator(Pipeline p,Info i,GradeSettings[] grades,string destination,double start,double duration,Action<string> log,Func<bool> cancel) {this.p=p;this.i=i;this.grades=grades;this.destination=destination;this.start=start;this.duration=duration;this.log=log;this.cancel=cancel;}
            Route Input(PNode n,int port)
            {
                var l=p.Links.FirstOrDefault(x=>x.To==n.Id && x.ToPort==port);
                return l==null?null:Eval(p.Node(l.From))[l.FromPort];
            }
            bool Condition(PNode n)
            {
                int prop=n.Int("prop",4),op=n.Int("op",4); string value=n.Get("value").Trim(),s=null; double x=double.NaN;
                Require(!i.AudioOnly||prop==3||prop==6||prop==7||prop==9||prop==10,"Video condition cannot be evaluated on an audio-only source.");
                Require(!(i.CopyAllAudio||i.EncodeAllAudio)||i.AudioCount==1||prop!=7,"Audio channel condition is ambiguous when copying multiple tracks.");
                switch(prop) {
                    case 0:x=i.H;break; case 1:x=i.W;break; case 2:x=i.Fps;break; case 3:x=i.Duration;break;
                    case 4:Require(i.Interlaced||i.Field=="progressive","Field order unknown; condition cannot be evaluated.");x=i.Interlaced?1:0;break;
                    case 5:x=i.Hdr?1:0;break; case 6:x=i.Channels>0?1:0;break; case 7:x=i.Channels;break;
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
            Job GradeJob(Route r)
            {
                Require(i.Field=="progressive"||r.Deinterlaced,"Color Studio requires a progressive or explicitly deinterlaced source.");
                return new Job {Path=i.Path,Kind=MediaKind.Video,Probed=true,HasVideo=true,Width=i.W,Height=i.H,
                    PixFmt=i.Pixel,FieldOrder="progressive",ColorSpace=i.Matrix,ColorPrimaries=i.Primaries,ColorTransfer=i.Transfer,ColorRange=i.Range};
            }
            string GradeChain(Route r,GradeSettings g)
            {
                Require(g!=null,"Missing Color Studio grade.");
                g=g.Clone();g.Enabled=true;
                Require(g.HdrMaxCll==0&&g.HdrMaxFall==0,"HDR metadata writing is not enabled in Pipeline.");
                if(!string.IsNullOrEmpty(g.Lut))g.Lut=LocalFile(g.Lut);
                if(!string.IsNullOrEmpty(g.MatchLut))g.MatchLut=LocalFile(g.MatchLut);
                var job=GradeJob(r);
                var settings=new ConvSettings {Grade=g,Format=Formats.All.First(f=>f.Ext=="mkv"&&f.VCodec=="ffv1")};
                string error;var chain=ColorProduction.Chain(job,settings,out error);
                Require(error==null,error);
                return chain;
            }
            void Grade(Route r,GradeSettings g)
            {
                if(i.Hdr){
                    Require(g!=null&&g.CmOut=="709"&&(g.CmIn=="auto"||g.CmIn==(i.Transfer=="smpte2084"?"pq":"hlg"))&&ColorProduction.ConversionOnly(g),
                        "HDR color requires explicit PQ/HLG to Rec.709 conversion only.");
                    Require(!r.ToneMapped&&r.V.Count==0&&r.Cache==null&&i.Field=="progressive"&&i.W%2==0&&i.H%2==0,
                        "HDR tone mapping must be the first and only color/video processing node.");
                    var job=GradeJob(r);
                    var settings=new ConvSettings {Grade=g.Clone(),Format=Formats.All.First(f=>f.Ext=="mkv"&&f.VCodec=="ffv1"),VCodec="ffv1"};
                    settings.Grade.Enabled=true;
                    var error=ColorProduction.HdrManagedCheck(job,settings);
                    Require(error==null,error);
                    r.V.Add(ColorProduction.HdrManagedChain(job));r.ToneMapped=true;return;
                }
                Require(g!=null&&g.Aces>=0&&g.Aces<=2&&!g.OcioOn,"Generic OCIO/unknown ACES Pipeline grades require separate verification.");
                if(g.Aces!=0){
                    Require(!i.Sdr2020&&r.ManagedSdr==null&&r.V.Count==0&&r.Cache==null&&!r.GeometryChanged&&!r.TimingChanged&&i.Field=="progressive"&&i.W%2==0&&i.H%2==0&&start==0&&Math.Abs(duration-i.Duration)<0.000001,
                        "ACES must be the sole video node on the full native-size progressive Rec.709 source.");
                    var aces=GradeChain(r,g);
                    Require(!String.IsNullOrEmpty(aces),"ACES did not produce a color chain.");
                    r.V.Add(aces);r.ManagedSdr="709";return;
                }
                if(g.CmIn!="auto"||g.CmOut!="auto"){
                    Require(r.ManagedSdr==null&&r.V.Count==0&&r.Cache==null&&!r.GeometryChanged&&!r.TimingChanged&&i.Field=="progressive"&&i.W%2==0&&i.H%2==0&&start==0&&Math.Abs(duration-i.Duration)<0.000001,
                        "Managed SDR must be the sole video node on the full native-size progressive source.");
                    var job=GradeJob(r);var settings=new ConvSettings{Grade=g.Clone(),Format=Formats.All.First(f=>f.Ext=="mkv"&&f.VCodec=="ffv1"),VCodec="ffv1"};settings.Grade.Enabled=true;
                    string err=ColorProduction.ManagedCheck(job,settings);Require(err==null,err);
                    r.V.Add(ColorProduction.ManagedChain(job,settings));r.ManagedSdr=g.CmOut;return;
                }
                Require(!i.Sdr2020,"Rec.2020 SDR requires an explicit managed color-space node.");
                var chain=GradeChain(r,g);
                if(!string.IsNullOrEmpty(chain))r.V.Add(chain);
            }
            void Lut(Route r,PNode n)
            {
                double mix=n.Num("mix",100);
                if(mix==0)return;
                Require(!i.Hdr,"Creative LUT requires tagged Rec.709; HDR tone mapping is a separate verified route.");
                var chain=GradeChain(r,new GradeSettings {Lut=LocalFile(n.Get("file"))});
                Require(!string.IsNullOrEmpty(chain),"LUT did not produce a filter.");
                if(mix==100){r.V.Add(chain);return;}
                // Blend in the established limited-range Rec.709 YUV420 output domain.
                // Node-specific labels are safe even when several LUT nodes are chained.
                string label="pl"+n.Id.ToString(Fx.IC);
                r.V.Add("format="+i.Pixel+",split["+label+"a]["+label+"b];["+label+"b]"+chain+
                    "["+label+"g];["+label+"a]["+label+"g]blend=all_expr='A*(1-"+J(mix/100)+")+B*"+J(mix/100)+"':shortest=1");
            }
            void AutoCrop(Route r)
            {
                Require(r.V.Count==0&&r.Cache==null&&i.Field=="progressive"&&i.Range=="tv"&&i.Matrix=="bt709"&&i.Primaries=="bt709"&&i.Transfer=="bt709",
                    "Auto crop currently requires tagged limited-range progressive Rec.709 video before any video filter or cache.");
                Require(start==0&&Math.Abs(duration-i.Duration)<0.000001,"Auto crop currently requires the full source.");
                Require(i.W%2==0&&i.H%2==0,"Auto crop requires even source dimensions.");
                if(!cropMeasured) {
                    if(log!=null)log("Scanning every frame for black borders: "+i.Path);
                    int left=i.W,top=i.H,right=-1,bottom=-1,found=0;bool invalid=false;
                    var rx=new Regex(@"x1:(-?\d+) x2:(-?\d+) y1:(-?\d+) y2:(-?\d+)");
                    int code=Fx.Scan("-loglevel info -protocol_whitelist file -f "+i.Demuxer+" -i "+Fx.Q(i.Path)+
                        " -map 0:v:0 -vf cropdetect=limit=16:round=2:reset=1:skip=0 -an -sn -dn -f null -",line=>{
                        if(!line.Contains("crop=")||!line.Contains("cropdetect"))return;
                        var m=rx.Match(line);int x1,x2,y1,y2;
                        if(!m.Success||!int.TryParse(m.Groups[1].Value,out x1)||!int.TryParse(m.Groups[2].Value,out x2)||
                            !int.TryParse(m.Groups[3].Value,out y1)||!int.TryParse(m.Groups[4].Value,out y2)||
                            x1<0||y1<0||x2>=i.W||y2>=i.H||x2<x1||y2<y1){invalid=true;return;}
                        left=Math.Min(left,x1);top=Math.Min(top,y1);right=Math.Max(right,x2);bottom=Math.Max(bottom,y2);found++;
                    },cancel);
                    Cancel(cancel);
                    Require(code==0&&!invalid&&found>0,"Black-border measurement failed or contained indeterminate frames.");
                    left=left&~1;top=top&~1;right=(right+2)&~1;bottom=(bottom+2)&~1;
                    int w=right-left,h=bottom-top;
                    Require(w>=16&&h>=16&&right<=i.W&&bottom<=i.H,"Invalid black-border measurement.");
                    crop=w==i.W&&h==i.H?null:"crop="+w+":"+h+":"+left+":"+top;
                    cropMeasured=true;
                    if(log!=null)log(crop==null?"Auto crop: no consistent black border found.":"Auto crop: "+crop);
                }
                if(crop!=null){r.V.Add(crop);r.GeometryChanged=true;}
            }
            void Cache(Route r,PNode n)
            {
                if(!n.Cache)return; // explicitly disabled cache is an inline route
                Require(r.Cache==null,"Only one active cache point per route is enabled.");
                Require(Formats.ExtOf(i.Path)=="mkv"&&i.TimeBase=="1/1000"&&i.Field=="progressive"&&
                    (i.Fps==25||i.Fps==50)&&i.Matrix=="bt709"&&i.Primaries=="bt709"&&i.Transfer=="bt709"&&
                    (i.Range=="tv"||i.Range=="mpeg"),"Cache currently requires tagged limited-range progressive Rec.709 MKV, 25 or 50 fps, millisecond video time base.");
                Require(start==0&&Math.Abs(duration-i.Duration)<0.000001&&!r.TimingChanged&&r.A.Count==0,
                    "Cache requires full source duration, no preceding frame-rate changes, deinterlacing or audio filters.");
                Require(i.Channels==0||i.AudioTimeBase=="1/1000","Cache requires a millisecond audio time base.");
                var path=Path.Combine(CacheStore.TempDir("pipeline-cache"),".forge-cache-"+Guid.NewGuid().ToString("N")+".mkv");
                string args="-protocol_whitelist file -f matroska -i "+Fx.Q(i.Path)+" -map 0:v:0 -map 0:a:0? -sn -dn";
                if(r.V.Count>0)args+=" -vf "+Fx.Q(string.Join(",",r.V.ToArray()));
                args+=" -c:v ffv1 -pix_fmt yuv420p -fps_mode passthrough -c:a copy -map_metadata 0 -map_chapters -1";
                bool persistent=n.Bool("reuse",false);
                if(persistent){
                    // Only deterministic inline filters without external resources.
                    // A LUT/script may change independently of the graph text.
                    Require(r.V.SelectMany(x=>x.Split(',')).All(x=>Regex.IsMatch(x,@"\A(?:hflip|vflip|null|negate|eq|hqdn3d|cas|median|unsharp|scale)(?:=[a-zA-Z0-9_+.:=\-]+)?\z")),
                        "Persistent cache requires deterministic inline filters without external LUTs, scripts or complex graphs.");
                    AdvancedRecovery.RequireLocalResource(i.Path);
                    AdvancedRecovery.RequireLocalResource(Runner.FFmpeg);
                }
                r.Cache=new PipelineCache {Path=path,Arguments=args,NodeId=n.Id,Persistent=persistent};
                r.V.Clear();r.A.Clear();
            }
            void QtgmcStage(Route r,PNode n)
            {
                Require(Qtgmc.Ready,"QTGMC is not installed. Use the existing local QTGMC installation entry point; no fallback.");
                Require(r.V.Count==0&&r.A.Count==0&&r.Cache==null&&!r.TimingChanged&&i.Interlaced&&i.Sar=="1:1"&&i.W>=32&&i.H>=32&&i.W%2==0&&i.H%2==0&&i.W<=1920&&i.H<=1080,
                    "QTGMC requires interlaced square-pixel video up to 1080p as the first processing node.");
                Require(i.Demuxer=="matroska"&&i.TimeBase=="1/1000"&&i.Fps==25&&i.Range=="tv"&&i.Matrix=="bt709"&&i.Primaries=="bt709"&&i.Transfer=="bt709",
                    "QTGMC requires tagged limited-range Rec.709 25 fps MKV.");
                Require(i.Channels==0||(i.AudioTimeBase=="1/1000"&&(i.AudioCodec=="pcm_s16le"||i.AudioCodec=="flac")),"QTGMC audio requires PCM16 or FLAC with millisecond timestamps.");
                Require(start==0&&Math.Abs(duration-i.Duration)<0.000001&&duration<=720,"QTGMC requires the full source, at most 720 seconds.");
                AdvancedRecovery.RequireLocalResource(i.Path);
                AdvancedRecovery.RequireLocalResource(Qtgmc.Python);
                Cancel(cancel);
                int count=VideoTimes(i.Path,i.Fps).Split(',').Length;
                Require(count>=4&&count<=18000&&Math.Abs(count/i.Fps-duration)<=0.0011,"QTGMC requires exact complete CFR input.");
                int order=n.Int("order",0);bool same=n.Int("mode",0)==1;
                string parity=order==1?"tff":order==2?"bff":i.Field=="tt"||i.Field=="tb"?"tff":"bff";
                r.Cache=new PipelineCache{NodeId=n.Id,Path=Path.Combine(CacheStore.TempDir("pipeline-cache"),".forge-qtgmc-"+Guid.NewGuid().ToString("N")+".mkv"),QtgmcOrder=parity,QtgmcMode=same?"same":"bob",QtgmcRate=same?25:50,QtgmcFrames=count*(same?1:2)};
                r.Deinterlaced=true;r.TimingChanged=true;
                r.MotionRate=r.Cache.QtgmcRate;r.MotionFrames=r.Cache.QtgmcFrames;
            }

            void ScriptStage(Route r,PNode n)
            {
                Require(!i.Deep&&!i.AudioOnly&&r.V.Count==0&&r.A.Count==0&&r.Cache==null&&!r.TimingChanged&&i.Field=="progressive"&&i.Sar=="1:1"&&i.W>=32&&i.H>=32&&i.W%2==0&&i.H%2==0&&i.W<=1920&&i.H<=1080,
                    "Local scripts require tagged progressive SDR 8-bit square-pixel video up to 1080p as the first processing node.");
                Require(i.Demuxer=="matroska"&&i.TimeBase=="1/1000"&&(i.Fps==25||i.Fps==50)&&i.Range=="tv"&&i.Matrix=="bt709"&&i.Primaries=="bt709"&&i.Transfer=="bt709",
                    "Local scripts require limited-range Rec.709 25/50 fps MKV.");
                Require(i.Channels==0||(i.AudioTimeBase=="1/1000"&&(i.AudioCodec=="pcm_s16le"||i.AudioCodec=="flac")),"Script audio requires PCM16 or FLAC with millisecond timestamps.");
                Require(start==0&&Math.Abs(duration-i.Duration)<0.000001&&duration<=720,"Local scripts require the full source, up to 720 seconds.");
                AdvancedRecovery.RequireLocalResource(i.Path);
                string runtime=n.Type=="avisynth"?null:LocalPipelineScript.Runtime(n.Type,n.Get("runtime"));
                string code=n.Get("code");
                Require(!String.IsNullOrWhiteSpace(code)&&code.Length<=65536&&code.IndexOf('\0')<0,"Missing or invalid local script.");
                string parameters=n.Type=="python"?LocalPipelineScript.Parameters(n.Get("params")):"{}";
                if(n.Type=="avisynth")LocalAviSynth.Prepare(i.Path,code,n.Int("loader",0),n.Get("folder"));
                Cancel(cancel);
                int count=VideoTimes(i.Path,i.Fps).Split(',').Length;
                Require(count>=4&&count<=36000&&Math.Abs(count/i.Fps-duration)<=0.0011,"Local scripts require an exact uninterrupted CFR timeline.");
                r.Cache=new PipelineCache{NodeId=n.Id,Path=Path.Combine(CacheStore.TempDir("pipeline-cache"),".forge-script-"+Guid.NewGuid().ToString("N")+".mkv"),
                    ScriptKind=n.Type,ScriptCode=code,ScriptParams=parameters,ScriptPython=runtime,ScriptFolder=n.Get("folder"),ScriptLoader=n.Int("loader",0),ScriptRate=(int)i.Fps,ScriptFrames=count,ScriptWidth=i.W,ScriptHeight=i.H};
                r.MotionRate=(int)i.Fps;r.MotionFrames=count;
            }
            void Motion(Route r,PNode n)
            {
                double target=n.Num("fps",60);
                Require(r.V.Count==0&&r.Cache==null&&!r.TimingChanged&&i.Field=="progressive"&&i.Sar=="1:1"&&i.W>=32&&i.H>=32&&i.W<=1920&&i.H<=1080&&i.W%2==0&&i.H%2==0,
                    "Motion interpolation currently requires progressive square-pixel video up to 1080p, before other video filters or cache.");
                Require(i.Demuxer=="matroska"&&i.TimeBase=="1/1000"&&(i.Fps==25||i.Fps==50)&&i.Range=="tv"&&i.Matrix=="bt709"&&i.Primaries=="bt709"&&i.Transfer=="bt709",
                    "Motion interpolation requires tagged limited-range Rec.709 25/50 fps MKV.");
                Require(start==0&&Math.Abs(duration-i.Duration)<0.000001&&duration<=720,"Motion interpolation currently requires the full source, at most 720 seconds.");
                double multiple=target/i.Fps;
                Require(target==Math.Floor(target)&&target<=120&&multiple==Math.Floor(multiple)&&multiple>=2&&multiple<=4,"Select an integer 2–4x source frame rate, at most 120 fps.");
                Cancel(cancel);
                int count=VideoTimes(i.Path,i.Fps).Split(',').Length;
                Require(count>=4&&count<=18000&&Math.Abs(count/i.Fps-duration)<=0.0011&&count*multiple<=36000,"Motion interpolation requires an exact complete CFR video timeline and at most 36000 output frames.");
                Cancel(cancel);
                r.MotionRate=(int)target;r.MotionFrames=(int)(count*multiple);
                // minterpolate needs future frames. Clone the end only for its
                // lookahead, then trim to the precise original timeline.
                r.V.Add("tpad=stop=3:stop_mode=clone,minterpolate=fps="+r.MotionRate+":mi_mode=mci:mc_mode=aobmc:vsbmc=1,trim=end_frame="+r.MotionFrames+",setpts=PTS-STARTPTS");
                r.TimingChanged=true;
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
                        Require(!(i.AudioOnly||i.ExplicitAudio)||n.Type=="ffaudio"||n.Type=="loudnorm"||n.Type=="audiolab","Audio-only input or explicit audio track cannot use a video/cache processing node.");
                        Require(!i.CopyAllAudio||!new[]{"ffaudio","loudnorm","audiolab","cache","qtgmc","fps","deint"}.Contains(n.Type),"Copy all audio cannot use audio filters, cache, QTGMC or timing changes.");
                        Require(!i.EncodeAllAudio||!new[]{"audiolab","cache","qtgmc","fps","deint","restore"}.Contains(n.Type),"Encode all audio currently excludes Audio Lab, Restoration, cache, QTGMC and timing changes.");
                        Require(!r.ToneMapped&&r.ManagedSdr==null||n.Type=="ffaudio"||n.Type=="loudnorm"||n.Type=="audiolab","Managed color conversion cannot yet be followed by another video processing node.");
                        if(i.Deep)Require(n.Type=="color"||n.Type=="lut"||n.Type=="ffaudio"||n.Type=="loudnorm"||n.Type=="audiolab"||n.Type=="ffmpeg"&&n.Get("chain").Split(',').All(x=>new[]{"hflip","vflip","null","hqdn3d","unsharp","median"}.Contains(x.Trim().Split('=')[0]))||n.Type=="scale"&&n.Int("type",0)==0||n.Type=="denoise"&&n.Int("algo",0)==0||n.Type=="sharpen","10-bit route supports native resize, flips, hqdn3d, CAS, unsharp, median, admitted Color Studio/LUT, audio filters and logic; nlmeans and other unverified processing are refused.");
                        switch(n.Type) {
                            case "ffmpeg":r.V.Add(CheckedFilter(n.Get("chain"),false));break;
                            case "ffaudio":r.A.Add(CheckedFilter(n.Get("chain"),true));break;
                            case "deint":Require(r.MotionRate==0,"Deinterlacing after motion interpolation is not enabled.");r.V.Add("bwdif=mode="+(n.Int("mode",0)==0?"send_field":"send_frame")+":parity=auto:deint=all");r.Deinterlaced=true;r.TimingChanged=true;break;
                            case "denoise":
                                int k=n.Int("str",1);
                                r.V.Add(n.Int("algo",0)==0? "hqdn3d="+new[]{"2","4","6"}[k] : "nlmeans=s="+new[]{"2","4","7"}[k]);break;
                            case "scale":
                                int type=n.Int("type",0);
                                if(type==0){
                                    int h=(int)n.Num("height",1080);h+=h%2;
                                    r.V.Add("scale=-2:"+h+":flags=lanczos");
                                }else{
                                    var scaler=Scaling.Types[type-1];
                                    Require(!scaler.GpuOnly,"GPU scaler requires a separately verified Vulkan route.");
                                    Require(!r.GeometryChanged&&i.Sar=="1:1"&&i.W%2==0&&i.H%2==0&&(i.Field=="progressive"||r.Deinterlaced),
                                        "Factor scaling requires square pixels, even dimensions and no preceding resize/crop.");
                                    Require(i.Matrix=="bt709"&&i.Primaries=="bt709"&&i.Transfer=="bt709"&&i.Range=="tv","Factor scaling requires explicitly tagged limited-range Rec.709.");
                                    double factor=n.Num("factor",2);
                                    double w=Math.Round(i.W*factor),scaledH=Math.Round(i.H*factor);w+=w%2;scaledH+=scaledH%2;
                                    Require(w<=7680&&scaledH<=7680&&w*scaledH<=33554432,"Scaled dimensions exceed the bounded CPU route.");
                                    if(scaler.Key=="xbr"||scaler.Key=="hqx"){
                                        double f=Math.Max(2,Math.Min(4,Math.Ceiling(factor-1e-6)));
                                        Require(i.W*f*i.H*f<=33554432,"Pixel-art intermediate exceeds the bounded CPU route.");
                                    }
                                    var ss=new ConvSettings{ScaleEnabled=true,ScaleType=scaler.Key,ScaleFactor=factor,ScaleSharpness=50,ScaleOptimized=false,ScaleFidelity=false,ScaleFullChroma=false};
                                    bool gpu;string scaleError;
                                    var vf=Scaling.Filter(ss,new Job{Width=i.W,Height=i.H},false,out gpu,out scaleError);
                                    Require(!gpu&&!String.IsNullOrEmpty(vf)&&scaleError==null,scaleError??"CPU scale chain unavailable.");
                                    r.V.Add(vf+",format=yuv420p,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709");
                                }
                                r.GeometryChanged=true;break;
                            case "fps":
                                Require(r.MotionRate==0,"Further frame-rate changes after motion interpolation are not enabled.");
                                if(n.Int("mode",0)==1)Motion(r,n);
                                else {r.V.Add("fps="+J(n.Num("fps",60)));r.TimingChanged=true;}
                                break;
                            case "sharpen":r.V.Add("cas=strength="+J(n.Num("str",0.4)));break;
                            case "loudnorm":r.A.Add("loudnorm=I="+new[]{-16,-23,-24,-14}[n.Int("target",0)]+":TP=-1.5:LRA=11");break;
                            case "cache":Cache(r,n);break;
                            case "qtgmc":QtgmcStage(r,n);break;
                            case "python":case "vapoursynth":case "avisynth":ScriptStage(r,n);break;
                            case "autocrop":AutoCrop(r);break;
                            case "restore":
                                string preset=Restoration.SourceKeys[1+n.Int("src",1)];
                                Require(!n.Bool("stab",false)&&(preset=="dvd"||preset=="anime"||preset=="compressed"),
                                    "Only DVD, anime and compressed Restoration presets without stabilization are enabled.");
                                Require(i.Field=="progressive"||i.Interlaced||r.Deinterlaced,"Restoration requires known field order.");
                                var restore=new RestoreSettings {Enabled=true,Strength=n.Int("str",1)};
                                Restoration.ApplyPreset(restore,preset);
                                Require(!restore.Repair&&!restore.Dust&&!restore.Color&&!restore.Stabilize&&!restore.ChromaAb,
                                    "Restoration preset requires an unsupported complex or multipass filter.");
                                if(i.Interlaced&&!r.Deinterlaced){r.V.Add("bwdif=mode=send_frame:parity=auto:deint=all");r.Deinterlaced=true;}
                                var restoreSettings=new ConvSettings {Restore=restore};
                                var clean=Restoration.PreChain(new Job {Width=i.W,Height=i.H},restoreSettings,null);
                                var grain=Restoration.PostChain(restoreSettings);
                                if(!string.IsNullOrEmpty(clean))r.V.Add(clean);
                                if(!string.IsNullOrEmpty(grain))r.V.Add(grain);
                                break;
                            case "color":
                                int slot=n.Int("src",0);
                                GradeSettings grade;
                                if(slot==4){
                                    string raw=n.Get("grade");
                                    Require(!string.IsNullOrEmpty(raw)&&raw.Length<=16000,"Set the node's own grade in Color Studio first.");
                                    grade=GradeSettings.Parse(raw);
                                    Require(grade.Serialize()==raw,"Unsupported or malformed serialized Color Studio grade; re-save the grade in the editor.");
                                }else{
                                    Require(grades!=null&&grades.Length==4&&grades[slot]!=null,"Main-window grade is not available.");
                                    grade=grades[slot];
                                }
                                Grade(r,grade);break;
                            case "lut":Lut(r,n);break;
                            case "audiolab":
                                Require(i.Channels<=2,"Audio Lab multichannel processing is not yet verified.");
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

        public static List<PipelineOutput> Plan(Pipeline graph,IEnumerable<string> inputs,string destination,Action<string> log,Func<bool> cancel,GradeSettings[] grades=null,bool trustedCode=false)
        {
            string error; var p=Pipeline.FromJson(graph.ToJson(),out error);
            Require(p!=null,error);var issues=p.Validate();Require(issues.Count==0,string.Join("; ",issues.ToArray()));
            Require(p.Nodes.Count(n=>n.Type=="source")==1,"Exactly one source node is required.");
            Require(trustedCode||!p.Nodes.Any(n=>!n.Bypass&&(n.Type=="python"||n.Type=="vapoursynth"||n.Type=="avisynth")),"Local script execution requires explicit trust for this run.");
            Require(p.Nodes.All(n=>Supported.Contains(n.Type)),"Graph contains a node not enabled for execution: "+string.Join(", ",p.Nodes.Where(n=>!Supported.Contains(n.Type)).Select(n=>n.Type).Distinct().ToArray()));
            Require(!p.Nodes.Any(n=>n.Bypass&&(n.Type=="source"||n.Type=="condition"||n.Type=="join"||n.Type=="output")),"Source, logic and output nodes cannot be bypassed.");
            foreach(var n in p.Nodes) {
                if(n.Type=="ffmpeg"||n.Type=="ffaudio")CheckedFilter(n.Get("chain"),n.Type=="ffaudio");
                if(n.Type=="scale"&&n.Int("type",0)>0&&!n.Bypass)Require(!Scaling.Types[n.Int("type",0)-1].GpuOnly,"GPU scaler requires a separately verified Vulkan route.");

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
                bool pro=ProfessionalOutput(fmt,key);var delivery=Conventional(fmt,key);
                Require(delivery!=null||pro||!fmt.Dynamic&&fmt.Kind==MediaKind.Video&&(fmt.Ext=="mkv"||fmt.Ext=="mp4")&&VideoKeys.Contains(key)&&!(fmt.Ext=="mp4"&&key=="ffv1"),"Output codec/container not enabled: "+fmt.Label+" / "+key);
                Require(delivery!=null||pro||fmt.ACodec=="aac"||fmt.ACodec=="flac","Output audio codec is not enabled.");
                if(delivery!=null&&FixedAudio(fmt.ACodec))Require(n.Int("akbps",0)==0,"Lossless/PCM output does not accept an audio bitrate.");
                if(pro)Require(n.Int("akbps",0)==0,"Professional PCM audio has a fixed sample format, not a bitrate setting.");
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
                var inputInfo=new FileInfo(path);long originalSize=inputInfo.Length;DateTime originalWrite=inputInfo.LastWriteTimeUtc;
                // Share evaluation for outputs with the same audio selection, including cache nodes.
                // Different selections have different audio-channel conditions and filter admission.
                var infos=new Dictionary<int,Info>();var evaluators=new Dictionary<int,Evaluator>();int count=0;StaticHdr deep=null;
                foreach(var n in outputs) {
                    Cancel(cancel);
                    int selection=n.Int("atrack",0);if(selection==0)selection=src.Int("atrack",0);
                    bool copyAll=selection==17,encodeAll=selection==18,allTracks=copyAll||encodeAll;
                    Require(!allTracks||src.Int("atrack",0)==0,"Copy all audio conflicts with source-level track selection.");
                    Info i;
                    if(!infos.TryGetValue(selection,out i)){i=Inspect(path,allTracks?0:selection,true,copyAll,encodeAll);infos.Add(selection,i);}
                    double start=src.Num("start",0),dur=src.Num("dur",0);
                    Require(start<i.Duration,"Trim starts beyond EOF: "+path);
                    dur=dur>0?Math.Min(dur,i.Duration-start):i.Duration-start;
                    Evaluator e;
                    if(!evaluators.TryGetValue(selection,out e)){e=new Evaluator(p,i,grades,destination,start,dur,log,cancel);evaluators.Add(selection,e);}
                    var r=e.Output(n);if(r==null)continue;r=r.Copy(); // output-specific audio filters must not mutate a memoized route

                    Require(r.A.Count==0||i.Channels>0,"Active audio filters require an audio track.");
                    var fmt=outputFormats[n.Int("format",0)];
                    string key=Formats.VideoCodecs[n.Int("vcodec",0)].Key;if(key=="auto")key=fmt.VCodec;
                    bool pro=ProfessionalOutput(fmt,key);int proFrames=0;
                    var delivery=Conventional(fmt,key);bool audioOnly=fmt.Kind==MediaKind.Audio;
                    Require(audioOnly||!i.AudioOnly&&!i.ExplicitAudio,"Audio-only input or explicit track selection requires audio-only output.");
                    Require(audioOnly||!i.Sdr2020||r.ManagedSdr!=null,"Rec.2020 SDR requires an explicit managed color-space node.");
                    if(r.ManagedSdr!=null)Require(!audioOnly&&!pro&&delivery==null&&(fmt.Ext=="mkv"||fmt.Ext=="mp4")&&(key=="ffv1"||key=="h265"||key=="av1"||!i.Deep&&key=="h264")&&!(fmt.Ext=="mp4"&&key=="ffv1"),"Managed SDR requires verified software MKV/MP4 output at native bit depth.");
                    if((i.Deep||r.ManagedSdr!=null)&&!audioOnly){
                        Require(!pro&&delivery==null&&(fmt.Ext=="mkv"||fmt.Ext=="mp4")&&(key=="ffv1"||key=="h265"||key=="av1"||key=="nvh265"||key=="nvav1"||!i.Hdr&&key=="h264")&&i.Field=="progressive"&&i.W%2==0&&i.H%2==0&&r.Cache==null&&!r.TimingChanged&&start==0&&Math.Abs(dur-i.Duration)<0.000001,"10-bit video requires full progressive source and native 10-bit MKV/MP4 encoder, without cache or timing changes.");
                        if(deep==null){if(log!=null)log("Checking 10-bit source frame color and HDR side data.");deep=VerifyDeep(path,i.Demuxer,i.Pixel,i.Matrix,i.Primaries,i.Transfer,i.Range,null,cancel);}
                        Require(r.ManagedSdr==null||!deep.Any,"SDR color conversion refuses HDR metadata.");
                        Require(r.ToneMapped||!deep.Any||i.Transfer=="smpte2084"&&(key=="ffv1"||key=="h265"||key=="av1"),"Static HDR10 metadata preservation currently requires PQ FFV1, software HEVC or software AV1.");
                        if(r.ToneMapped){Require(key=="ffv1"||key=="h265"||key=="av1","HDR tone mapping currently requires a software 10-bit encoder.");if(deep.Any&&log!=null)log("HDR to SDR: use source mastering/light metadata during tone mapping; remove obsolete HDR static metadata from output.");}
                        if(!r.ToneMapped&&deep.NativeMaster!=null&&deep.Master==null&&key=="h265")St2086Master(deep.NativeMaster); // reject out-of-range conversion before encoding
                    }
                    if(copyAll)Require(!audioOnly&&fmt.Ext=="mkv"&&!pro&&delivery==null&&VideoKeys.Contains(key)&&n.Int("akbps",0)==0&&start==0&&Math.Abs(dur-i.Duration)<0.000001&&r.A.Count==0&&r.Cache==null&&!r.TimingChanged&&!r.Deinterlaced,"Copy all audio requires ordinary MKV video output, full source, no audio bitrate, audio filters, cache or timing changes.");
                    if(encodeAll)Require(!audioOnly&&!pro&&delivery==null&&(fmt.Ext=="mkv"||fmt.Ext=="mp4")&&VideoKeys.Contains(key)&&(fmt.ACodec=="aac"||fmt.ACodec=="flac")&&(!FixedAudio(fmt.ACodec)||n.Int("akbps",0)==0)&&start==0&&Math.Abs(dur-i.Duration)<0.000001&&r.Cache==null&&!r.TimingChanged&&!r.Deinterlaced&&i.Field=="progressive","Encode all audio requires full progressive MKV source and ordinary MKV/MP4 output without timing changes or cache; FLAC has no bitrate setting.");
                    Require(audioOnly||!i.Interlaced||r.Deinterlaced,"Interlaced source requires a deinterlacing node before video output.");
                    if(audioOnly)Require(i.Channels>0&&r.V.Count==0&&r.Cache==null&&!r.TimingChanged&&!r.GeometryChanged,"Audio-only output requires an audio track and no upstream video processing.");
                    if(!allTracks&&i.Channels>2)Require(audioOnly&&NativePcm24(fmt),"Multichannel single-track output currently requires native FLAC or PCM24 WAV/W64.");
                    if(delivery!=null){
                        Require(i.Rate==0||i.Rate==48000||i.Rate==44100||NativePcm24(fmt)&&LosslessNativeRate(i.Rate),"This output requires 44.1/48 kHz or an admitted high-resolution lossless rate.");
                        if(fmt.ACodec=="opus"||fmt.ACodec=="ac3"||fmt.ACodec=="eac3"||fmt.Ext=="m2ts")Require(i.Channels==0||i.Rate==48000,"This output requires 48 kHz audio.");
                        Require(r.MotionRate==0,"Exact motion/QTGMC output is not yet verified for this container.");
                        if(!audioOnly)Require(!r.GeometryChanged&&!r.TimingChanged&&i.Field=="progressive"&&i.W%2==0&&i.H%2==0,"Conventional delivery requires progressive even dimensions with unchanged geometry/timing.");
                    }
                    if(pro){
                        Require(i.Field=="progressive"&&i.Sar=="1:1"&&i.W>=256&&i.H>=120&&i.W<=3840&&i.H<=2160&&i.W%2==0&&i.H%2==0&&!r.GeometryChanged&&!r.TimingChanged,
                            "Professional output currently requires progressive even square-pixel video, 256x120 through 3840x2160, with unchanged geometry and timing.");
                        Require(i.Demuxer=="matroska"&&i.TimeBase=="1/1000"&&(i.Fps==25||i.Fps==50)&&i.Matrix=="bt709"&&i.Primaries=="bt709"&&i.Transfer=="bt709"&&i.Range=="tv",
                            "Professional output requires tagged limited-range Rec.709 25/50 fps MKV.");
                        Require(start==0&&Math.Abs(dur-i.Duration)<0.000001&&dur<=720,"Professional output requires full source up to 720 seconds.");
                        Require(fmt.Ext!="mxf"||(i.Channels>0&&i.Rate==48000),"MXF professional output requires 48 kHz mono/stereo audio.");
                        Cancel(cancel);
                        proFrames=VideoTimes(path,i.Fps).Split(',').Length;
                        Require(proFrames>=4&&proFrames<=36000&&Math.Abs(proFrames/i.Fps-dur)<=0.0011,"Professional output requires exact complete CFR input.");
                    }
                    string target=Path.GetFullPath(Path.Combine(destination,Path.GetFileNameWithoutExtension(path)+n.Get("suffix")+"."+fmt.Ext));
                    Require(occupied.Add(target)&&!File.Exists(target)&&!Directory.Exists(target),"Output exists or conflicts with another source/output: "+target);
                    var settings=new ConvSettings {QualityIdx=n.Int("quality",1)};
                    string args="-protocol_whitelist file -f "+(r.Cache==null?i.Demuxer:"matroska")+(allTracks?"":" -ss "+J(start)+" -t "+J(dur))+" -i "+Fx.Q(r.Cache==null?path:r.Cache.Path)+
                        (audioOnly?" -map 0:a:"+i.AudioIndex+" -vn -sn -dn":allTracks?" -map 0:v:0 -map 0:a -sn -dn":" -map 0:v:0 -map 0:a:0? -sn -dn");
                    string outPrim=r.ManagedSdr!=null?(r.ManagedSdr=="2020sdr"?"bt2020":"bt709"):r.ToneMapped?"bt709":i.Primaries;
                    string outMatrix=r.ManagedSdr!=null?(r.ManagedSdr=="2020sdr"?"bt2020nc":"bt709"):r.ToneMapped?"bt709":i.Matrix;
                    string outTransfer=r.ToneMapped||r.ManagedSdr!=null?"bt709":i.Transfer;
                    bool verifySignal=!audioOnly&&(i.Deep||r.ManagedSdr!=null);
                    if(i.Deep&&!audioOnly&&!r.ToneMapped&&key=="h265"&&deep.NativeMaster!=null)r.V.Add("sidedata=mode=delete:type=MASTERING_DISPLAY_METADATA"); // x265 writes explicit converted metadata; do not let the muxer inherit stale AV1 frame side data
                    if(pro)r.V.Add("setsar=1,setparams=field_mode=prog:range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709");
                    if(r.V.Count>0)args+=" -vf "+Fx.Q(string.Join(",",r.V.ToArray()));
                    if(!audioOnly){
                        string va=CommandBuilder.VideoArgs(key,settings,fmt.Ext);
                        if(verifySignal){string pix=key=="nvh265"||key=="nvav1"?"p010le":i.Pixel;va=va.Contains("-pix_fmt yuv420p")?va.Replace("-pix_fmt yuv420p","-pix_fmt "+pix):va+" -pix_fmt "+pix;
                            va+=" -color_range "+i.Range+" -color_primaries "+outPrim+" -color_trc "+outTransfer+" -colorspace "+outMatrix+" -field_order progressive -fps_mode passthrough";
                            if(!r.ToneMapped&&deep.Any&&key=="h265"){
                                string master=deep.Master??(deep.NativeMaster==null?null:St2086Master(deep.NativeMaster));
                                va+=" -x265-params "+Fx.Q("hdr10=1:repeat-headers=1"+(master==null?"":":master-display="+master)+(deep.Light==null?"":":max-cll="+deep.Light));
                                if(log!=null&&deep.NativeMaster!=null&&deep.Master==null)log("Converting AV1-native mastering display to nearest ST 2086 integer precision.");
                            }
                        }
                        args+=" "+va;
                    }
                    if(r.MotionRate>0||pro)args+=" -fps_mode passthrough";
                    if(pro)args+=" -field_order progressive -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709";
                    if(copyAll){
                        args+=" -c:a copy"+VerifiedMkv.AudioDispositionArgs(path,i.AudioCount).Replace(" 1:s:a:"," 0:s:a:");
                    }else if(encodeAll){
                        args+=" "+CommandBuilder.AudioArgs(fmt.ACodec,n.Int("akbps",0))+AllAudioArgs(path,i.AudioCount,i.Duration,fmt.Ext,fmt.ACodec,r.A,cancel);
                    }else if(i.Channels>0) {
                        // Recent FFmpeg may deliver a whole short loudnorm clip as one huge audio frame.
                        // FLAC cannot encode a frame larger than its maximum block size. Resample first,
                        // then bound frame size without padding the last frame or changing duration.
                        if(fmt.ACodec=="flac") { r.A.Add("aresample="+i.Rate); r.A.Add("asetnsamples=n=4096:p=0"); }
                        if(r.A.Count>0)args+=" -af "+Fx.Q(string.Join(",",r.A.ToArray()));
                        args+=" "+CommandBuilder.AudioArgs(fmt.ACodec,n.Int("akbps",0))+" -ar "+i.Rate;
                        if(i.Channels>2)args+=" -ac "+i.Channels+" -channel_layout "+i.AudioLayout;
                    } else args+=" -an";
                    args+=" -map_metadata 0 -map_chapters -1"+(fmt.Ext=="mp4"?" -movflags +faststart":"");
                    if(pro)args+=" -f "+(fmt.Ext=="mov"?"mov":fmt.Ext=="mxf"?"mxf":"matroska");
                    if(delivery!=null){if(fmt.Ext=="m2ts")args+=" -mpegts_m2ts_mode 1";args+=" -f "+delivery.Muxer;}
                    inputInfo.Refresh();Require(inputInfo.Exists&&inputInfo.Length==originalSize&&inputInfo.LastWriteTimeUtc==originalWrite,"Source changed during preflight: "+path);
                    plans.Add(new PipelineOutput {Source=path,Destination=target,Demuxer=i.Demuxer,Encoder=audioOnly?fmt.ACodec:key,Arguments=args,Start=start,Duration=dur,NodeId=n.Id,InputSize=originalSize,InputWriteTime=originalWrite,MotionRate=pro?(int)i.Fps:r.MotionRate,MotionFrames=pro?proFrames:r.MotionFrames,Cache=r.Cache,
                        ProfessionalCodec=pro?Professional[key].Codec:null,ProfessionalProfile=pro?Professional[key].Profile:null,ProfessionalPixel=pro?Professional[key].Pixel:null,ProfessionalMuxer=pro?(fmt.Ext=="mkv"?"matroska":fmt.Ext):null,ProfessionalWidth=i.W,ProfessionalHeight=i.H,ProfessionalChannels=i.Channels,ProfessionalAudioRate=i.Rate,
                        DeliveryMuxer=delivery==null?null:delivery.Muxer,DeliveryVideo=delivery==null?null:delivery.Video,DeliveryAudio=delivery==null?null:delivery.Audio,DeliveryChannels=i.Channels,DeliveryRate=i.Rate,DeliveryLayout=i.Channels>2?i.AudioLayout:null,CopiedAudioCount=copyAll?i.AudioCount:0,AllAudioCodec=encodeAll?fmt.ACodec:null,AllAudioMuxer=encodeAll?fmt.Ext:null,
                        DeepPixel=verifySignal?i.Pixel:null,DeepMatrix=outMatrix,DeepPrimaries=outPrim,DeepTransfer=outTransfer,DeepRange=i.Range,DeepCodec=key=="nvh265"||key=="h265"?"hevc":key=="nvav1"?"av1":key,DeepMuxer=fmt.Ext=="mp4"?"mov":"matroska",DeepMaster=i.Deep&&!audioOnly&&!r.ToneMapped?(key=="h265"&&deep.Master==null&&deep.NativeMaster!=null?St2086Master(deep.NativeMaster):deep.Master):null,DeepLight=i.Deep&&!audioOnly&&!r.ToneMapped?deep.Light:null,DeepFrames=verifySignal?deep.Frames:0,DeepNativeMaster=i.Deep&&!audioOnly&&!r.ToneMapped?(key=="av1"?(deep.NativeMaster??(deep.Master==null?null:Av1Master(deep.Master))):key=="ffv1"?deep.NativeMaster:null):null});
                    count++;
                }
                Require(count>0,"No output branch active for "+path);
            }
            return plans;
        }

        static object Child(object x,string key)
        {
            object v;var d=x as Dictionary<string,object>;return d!=null&&d.TryGetValue(key,out v)?v:null;
        }
        static string Tag(object x,string key)
        {
            var d=Child(x,"tags") as Dictionary<string,object>;
            if(d==null)return "";
            foreach(var kv in d)if(string.Equals(kv.Key,key,StringComparison.OrdinalIgnoreCase))return Convert.ToString(kv.Value,Fx.IC);
            return "";
        }
        static double TrackDuration(object x)
        {
            double d=N(x,"duration");if(!double.IsNaN(d))return d;
            // Matroska DURATION tags have nanoseconds; TimeSpan supports seven fractional digits.
            string tag=Tag(x,"DURATION");int dot=tag.IndexOf('.');
            if(dot>=0&&tag.Length>dot+8)tag=tag.Substring(0,dot+8);
            TimeSpan t;return TimeSpan.TryParse(tag,Fx.IC,out t)?t.TotalSeconds:double.NaN;
        }
        static object[] AudioStreams(string path,string demuxer,bool video,Func<bool> cancel)
        {
            Cancel(cancel);
            var streams=ArrayAt(MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f "+demuxer+" -show_streams -of json "+Fx.Q(path),30000)),"streams");
            Require(streams!=null,"Cannot verify audio stream inventory.");
            var audio=streams.Where(s=>S(s,"codec_type")=="audio").ToArray();
            Require(audio.Length>0&&streams.Count==audio.Length+(video?1:0)&&(!video||S(streams[0],"codec_type")=="video"),"Unexpected audio stream inventory.");
            Cancel(cancel);return audio;
        }
        static string AllAudioArgs(string path,int count,double duration,string mux,string codec,List<string> filters,Func<bool> cancel)
        {
            var tracks=AudioStreams(path,"matroska",true,cancel);
            Require(tracks.Length==count,"Audio inventory changed during planning.");
            var args=VerifiedMkv.AudioDispositionArgs(path,count).Replace(" 1:s:a:"," 0:s:a:");
            int defaults=0;
            for(int k=0;k<count;k++){
                var a=tracks[k];int rate=(int)N(a,"sample_rate"),channels=(int)N(a,"channels");
                Require((S(a,"codec_name")=="pcm_s16le"||S(a,"codec_name")=="pcm_s24le"||S(a,"codec_name")=="flac")&&(codec=="flac"?LosslessNativeRate(rate)&&SupportedLayout(channels,S(a,"channel_layout")):(rate==44100||rate==48000)&&(channels==1||channels==2)),"All-track encoding requires PCM16/24 or FLAC; high-rate and 5.1/7.1 routes require FLAC output.");
                Require(Math.Abs(N(a,"start_time"))<=0.001&&Math.Abs(TrackDuration(a)-duration)<=0.002,"All-track encoding requires complete zero-based audio tracks of source duration.");
                var chain=new List<string>(filters);
                if(codec=="flac"){chain.Add("aresample="+rate);chain.Add("asetnsamples=n=4096:p=0");}
                if(chain.Count>0)args+=" -filter:a:"+k+" "+Fx.Q(string.Join(",",chain.ToArray()));
                args+=" -ar:a:"+k+" "+rate+" -ac:a:"+k+" "+channels;
                if(channels>2)args+=" -channel_layout:a:"+k+" "+S(a,"channel_layout");
                if(mux=="mp4"){
                    var flags=Child(a,"disposition") as Dictionary<string,object>;
                    Require(flags!=null&&flags.All(x=>x.Key=="default"||Convert.ToString(x.Value,Fx.IC)=="0"),"MP4 route currently preserves only default audio disposition.");
                    if(N(Child(a,"disposition"),"default")==1)defaults++;
                    string language=Tag(a,"language"),title=Tag(a,"title");
                    Require(language==""||Regex.IsMatch(language,@"\A[a-z]{3}\z"),"MP4 requires a three-letter audio language tag.");
                    Require(title.Length<=1024&&title.IndexOfAny(new[]{'\\','"','\r','\n','\0'})<0,"MP4 track title contains unsupported command-line characters.");
                    if(title!="")args+=" -metadata:s:a:"+k+" "+Fx.Q("handler_name="+title);
                }
            }
            Require(mux!="mp4"||defaults==1,"MP4 all-track encoding requires exactly one default audio track.");
            return args;
        }
        sealed class StaticHdr
        {
            public string Master,Light,NativeMaster;
            public long Frames;
            public bool Any {get{return Master!=null||NativeMaster!=null||Light!=null;}}
            public StaticHdr Copy(){return new StaticHdr{Master=Master,Light=Light,NativeMaster=NativeMaster};}
            public bool Same(StaticHdr other){return Master==other.Master&&Light==other.Light&&NativeMaster==other.NativeMaster;}
        }
        // Normalize the exact rational values to the integer units of ST 2086/HEVC.
        // Reject missing, out-of-range or nonrepresentable metadata, never round it.
        static long HdrUnits(object o,string key,long scale,long maximum)
        {
            string raw=S(o,key);
            string[] parts=raw.Split('/');
            long num=0,den=1;
            Require((parts.Length==1||parts.Length==2)&&long.TryParse(parts[0],System.Globalization.NumberStyles.None,Fx.IC,out num)&&num>=0&&num<=uint.MaxValue&&
                (parts.Length==1||long.TryParse(parts[1],System.Globalization.NumberStyles.None,Fx.IC,out den)&&den>0&&den<=int.MaxValue),"Invalid HDR metadata value: "+key);
            long scaled=num*scale;
            Require(scaled%den==0&&scaled/den<=maximum,"HDR metadata cannot be preserved exactly: "+key);
            return scaled/den;
        }
        static string HdrPair(object x,string key,bool av1)
        {
            long scale=av1?65536:50000,max=av1?65535:50000;
            return "("+HdrUnits(x,key+"_x",scale,max).ToString(Fx.IC)+","+HdrUnits(x,key+"_y",scale,max).ToString(Fx.IC)+")";
        }
        static string HdrMaster(object x,bool av1)
        {
            long min=HdrUnits(x,"min_luminance",av1?16384:10000,uint.MaxValue),max=HdrUnits(x,"max_luminance",av1?256:10000,uint.MaxValue);
            Require((av1?max*64:max)>min,"Invalid HDR mastering luminance range.");
            return "G"+HdrPair(x,"green",av1)+"B"+HdrPair(x,"blue",av1)+"R"+HdrPair(x,"red",av1)+"WP"+HdrPair(x,"white_point",av1)+"L("+max.ToString(Fx.IC)+","+min.ToString(Fx.IC)+")";
        }
        // AV1 MDCV uses Q0.16 chromaticity, Q24.8 maximum and Q18.14 minimum
        // luminance. Compare the exact nearest representable integer, not a loose epsilon.
        static string Av1Master(string master)
        {
            int k=0;
            string value=Regex.Replace(master,@"\d+",m=>{
                long n=long.Parse(m.Value,Fx.IC),from=k<8?50000:10000,to=k<8?65536:k==8?256:16384;
                long q=(n*to+from/2)/from;
                Require(q<=(k<8?65535L:uint.MaxValue),"Mastering display cannot be represented by AV1.");
                k++;return q.ToString(Fx.IC);
            });
            Require(k==10,"Invalid canonical mastering display.");return value;
        }
        // FFV1 can retain the original rational values. Unlike AV1/HEVC
        // transcodes, do not accept a rounded equivalent for lossless FFV1.
        static bool SameMasterRational(string st,string native)
        {
            var a=Regex.Matches(st,@"\d+");var b=Regex.Matches(native,@"\d+");
            if(a.Count!=10||b.Count!=10)return false;
            for(int k=0;k<10;k++){
                long x=long.Parse(a[k].Value,Fx.IC),y=long.Parse(b[k].Value,Fx.IC);
                long stScale=k<8?50000:10000,nativeScale=k<8?65536:k==8?256:16384;
                if(x*nativeScale!=y*stScale)return false;
            }
            return true;
        }
        static string St2086Master(string master)
        {
            int k=0;long maxL=0,minL=0;
            string value=Regex.Replace(master,@"\d+",m=>{
                long n=long.Parse(m.Value,Fx.IC),from=k<8?65536:k==8?256:16384,to=k<8?50000:10000;
                long q=(n*to+from/2)/from;
                Require(q<=(k<8?50000L:uint.MaxValue),"AV1 mastering display cannot be represented by ST 2086.");
                if(k==8)maxL=q;if(k==9)minL=q;
                k++;return q.ToString(Fx.IC);
            });
            Require(k==10&&maxL>minL,"AV1 mastering luminance range cannot be represented by ST 2086.");return value;
        }
        static void ReadStaticHdr(object stream,StaticHdr hdr,bool av1Frame=false,bool ffv1=false)
        {
            var data=ArrayAt(stream,"side_data_list");
            if(data==null)return;
            foreach(var x in data){
                string type=S(x,"side_data_type");
                if(type=="Mastering display metadata"){
                    if(av1Frame){
                        // AV1 containers may retain original ST 2086 values or store the coded
                        // AV1 fixed-point values. Normalize both, retaining original ST 2086
                        // data when present. Never accept a difference in the native integers.
                        string exact=null;try{exact=HdrMaster(x,false);}catch(InvalidOperationException){}
                        string native=exact!=null?Av1Master(exact):HdrMaster(x,true);
                        Require(hdr.NativeMaster==null||hdr.NativeMaster==native,"AV1 mastering display differs beyond its native fixed-point precision.");
                        if(hdr.NativeMaster==null)hdr.Master=exact;
                        hdr.NativeMaster=native;
                    }else{
                        string m=null;
                        if(ffv1){try{m=HdrMaster(x,false);}catch(InvalidOperationException){}}
                        else m=HdrMaster(x,false);
                        if(m!=null){
                            Require(hdr.NativeMaster==null&&(hdr.Master==null||hdr.Master==m),"Mastering display metadata changes within source/output.");
                            hdr.Master=m;
                        }else{
                            // FFV1 in Matroska can retain the decoded AV1 rational values exactly.
                            string native=HdrMaster(x,true);
                            Require(hdr.Master==null&&(hdr.NativeMaster==null||hdr.NativeMaster==native),"FFV1 native mastering display changes within source/output.");
                            hdr.NativeMaster=native;
                        }
                    }
                }else if(type=="Content light level metadata"){
                    long cll=HdrUnits(x,"max_content",1,65535),fall=HdrUnits(x,"max_average",1,65535);
                    string light=cll.ToString(Fx.IC)+","+fall.ToString(Fx.IC);
                    Require(hdr.Light==null||hdr.Light==light,"Content light level metadata changes within source/output.");
                    hdr.Light=light;
                }else Require(type=="H.26[45] User Data Unregistered SEI message"||type=="H.264 User Data Unregistered SEI message"||type=="H.265 User Data Unregistered SEI message","10-bit side data requires a separately verified preservation route: "+type);
            }
        }
        // Shared bounded streaming metadata gate for the standalone Color Studio.
        // It admits uniform static HDR on input only; dynamic or unknown side
        // data is rejected by the same parser used for verified Pipeline routes.
        internal static long InspectToneMappingSignal(string path,string transfer,bool mapped,Func<bool> cancel)
        {
            path=AdvancedRecovery.RequireLocalResource(path);
            string ext=Formats.ExtOf(path);
            Require(new[]{"mkv","mp4","mov","m4v"}.Contains(ext),"Tone mapping requires local MKV/MP4/MOV input.");
            Require(mapped?transfer=="bt709":transfer=="smpte2084"||transfer=="arib-std-b67","Unexpected tone mapping transfer.");
            var result=VerifyDeep(path,ext=="mkv"?"matroska":"mov","yuv420p10le",mapped?"bt709":"bt2020nc",mapped?"bt709":"bt2020",transfer,"tv",null,cancel);
            Require(!result.Any||!mapped&&transfer=="smpte2084","Unexpected static HDR side data in the selected signal.");
            return result.Frames;
        }
        static StaticHdr VerifyDeep(string path,string demux,string pix,string matrix,string prim,string transfer,string range,string codec,Func<bool> cancel)
        {
            Cancel(cancel);
            string probe="-protocol_whitelist file -f "+demux+" -select_streams v:0 ";
            const string fields="side_data_type,red_x,red_y,green_x,green_y,blue_x,blue_y,white_point_x,white_point_y,min_luminance,max_luminance,max_content,max_average";
            var streamRoot=MiniJson.Parse(Fx.Probe(probe+"-show_streams -show_entries stream=codec_name,pix_fmt,color_space,color_primaries,color_transfer,color_range:stream_side_data="+fields+" -of json "+Fx.Q(path),30000));
            var streams=ArrayAt(streamRoot,"streams");
            Require(streams!=null&&streams.Count==1,"Cannot verify 10-bit video stream.");
            string[] keys={"pix_fmt","color_space","color_primaries","color_transfer","color_range"};
            string[] expected={pix,matrix,prim,transfer,range};
            for(int k=0;k<keys.Length;k++)Require(S(streams[0],keys[k])==expected[k],"10-bit stream "+keys[k]+" mismatch.");
            if(codec!=null)Require(S(streams[0],"codec_name")==codec,"10-bit encoder codec mismatch.");
            string actualCodec=S(streams[0],"codec_name");
            var containerHdr=new StaticHdr();ReadStaticHdr(streams[0],containerHdr,actualCodec=="av1",actualCodec=="ffv1");
            return ScanDeepFrames(probe+"-show_frames -show_entries frame=pix_fmt,color_space,color_primaries,color_transfer,color_range,interlaced_frame:frame_side_data="+fields+" -of xml "+Fx.Q(path),keys,expected,containerHdr,actualCodec=="av1",actualCodec=="ffv1",cancel);
        }
        static Dictionary<string,object> XmlAttributes(XmlReader r)
        {
            var result=new Dictionary<string,object>();
            if(r.MoveToFirstAttribute()){do{result.Add(r.Name,r.Value);}while(r.MoveToNextAttribute());r.MoveToElement();}
            return result;
        }
        static Dictionary<string,object> ReadDeepFrame(XmlReader reader)
        {
            var frame=XmlAttributes(reader);var data=new List<object>();
            using(var r=reader.ReadSubtree()){
                Dictionary<string,object> side=null;
                while(r.Read()){
                    if(r.NodeType==XmlNodeType.Element&&r.Name=="side_data"){
                        Require(side==null,"Nested HDR side data.");
                        side=XmlAttributes(r);data.Add(side);
                        if(r.IsEmptyElement)side=null;
                    }else if(r.NodeType==XmlNodeType.Element&&r.Name=="side_datum"){
                        Require(side!=null,"Unexpected HDR side data field.");
                        string key=r.GetAttribute("key"),value=r.GetAttribute("value");
                        Require(!String.IsNullOrEmpty(key)&&value!=null&&!side.ContainsKey(key),"Invalid or duplicate HDR side data field.");
                        side.Add(key,value);
                    }else if(r.NodeType==XmlNodeType.EndElement&&r.Name=="side_data")side=null;
                    else if(r.NodeType==XmlNodeType.Element)Require(r.Name=="frame"||r.Name=="side_data_list","Unexpected decoded frame XML element: "+r.Name);
                }
            }
            frame.Add("side_data_list",data);return frame;
        }
        static StaticHdr ScanDeepFrames(string args,string[] keys,string[] expected,StaticHdr containerHdr,bool av1,bool ffv1,Func<bool> cancel)
        {
            var psi=new ProcessStartInfo(Runner.FFprobe,"-v error "+args){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            using(var p=Process.Start(psi)){
                // Drain stderr concurrently; retain only bounded diagnostics.
                var errors=new StringBuilder();bool reportedError=false;
                p.ErrorDataReceived+=(sender,ev)=>{if(!String.IsNullOrEmpty(ev.Data)){reportedError=true;if(errors.Length<4096)errors.AppendLine(ev.Data.Substring(0,Math.Min(1024,ev.Data.Length)));}};
                p.BeginErrorReadLine();
                var task=Task.Factory.StartNew(()=>{
                    StaticHdr first=null;long count=0;bool root=false,complete=false;
                    var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,IgnoreWhitespace=true,CloseInput=false};
                    using(var r=XmlReader.Create(p.StandardOutput,settings)){
                        while(r.Read()){
                            if(r.NodeType==XmlNodeType.Element&&r.Name=="ffprobe"&&r.Depth==0)root=true;
                            else if(r.NodeType==XmlNodeType.EndElement&&r.Name=="ffprobe"&&r.Depth==0)complete=true;
                            else if(r.NodeType==XmlNodeType.Element&&r.Name=="frame"&&r.Depth==2){
                                var frame=ReadDeepFrame(r);
                                for(int k=0;k<keys.Length;k++)Require(S(frame,keys[k])==expected[k],"Decoded 10-bit frame "+keys[k]+" mismatch.");
                                Require(N(frame,"interlaced_frame")==0,"Interlaced 10-bit frames not yet verified.");
                                var effective=containerHdr.Copy();ReadStaticHdr(frame,effective,av1,ffv1);
                                if(first==null)first=effective;
                                else Require(first.Same(effective),"Static HDR metadata is missing or changes across decoded frames.");
                                count++;
                            }else if(r.NodeType==XmlNodeType.Element)Require(r.Name=="frames"&&r.Depth==1,"Unexpected decoded frame XML structure.");
                        }
                    }
                    Require(root&&complete&&count>0,"Incomplete decoded 10-bit frame scan.");
                    first.Frames=count;return first;
                });
                try{
                    while(!task.IsCompleted){Cancel(cancel);System.Threading.Thread.Sleep(100);}
                    Cancel(cancel);
                    if(task.IsFaulted)throw task.Exception.GetBaseException();
                    while(!p.WaitForExit(200))Cancel(cancel);
                    p.WaitForExit(); // also wait for asynchronous stderr delivery
                    Require(p.ExitCode==0&&!reportedError,"10-bit frame probe failed: "+errors.ToString());
                    return task.Result;
                }finally{
                    if(!p.HasExited){try{p.Kill();p.WaitForExit(5000);}catch{}}
                    // Observe a worker fault after cancellation and ensure the pipe is released.
                    try{task.Wait(5000);}catch(AggregateException){}
                }
            }
        }
        static void VerifyAllAudio(PipelineOutput p,string output,Func<bool> cancel)
        {
            if(p.AllAudioCodec==null)return;
            var a=AudioStreams(p.Source,"matroska",true,cancel);
            var b=AudioStreams(output,p.AllAudioMuxer=="mp4"?"mov":"matroska",true,cancel);
            Require(a.Length==b.Length,"Encoded audio track count changed.");
            bool mp4=p.AllAudioMuxer=="mp4";
            for(int k=0;k<a.Length;k++){
                Require(S(b[k],"codec_name")==p.AllAudioCodec&&N(a[k],"sample_rate")==N(b[k],"sample_rate")&&N(a[k],"channels")==N(b[k],"channels"),"Encoded audio codec/rate/channels mismatch: track "+(k+1));
                if(N(a[k],"channels")>2)Require(S(a[k],"channel_layout")==S(b[k],"channel_layout"),"Encoded audio channel layout changed: track "+(k+1));
                Require(Math.Abs(N(b[k],"start_time"))<=(p.AllAudioCodec=="aac"?0.05:0.002)&&Math.Abs(TrackDuration(a[k])-TrackDuration(b[k]))<=(p.AllAudioCodec=="aac"?0.06:0.002),"Encoded audio timing mismatch: track "+(k+1));
                string language=Tag(a[k],"language"),actualLanguage=Tag(b[k],"language");
                Require(language==actualLanguage||mp4&&language==""&&actualLanguage=="und","Audio language changed.");
                string title=Tag(a[k],"title");
                Require(mp4&&title==""||title==Tag(b[k],mp4?"handler_name":"title"),"Audio title changed.");
                var flags=Child(a[k],"disposition") as Dictionary<string,object>;
                var result=Child(b[k],"disposition") as Dictionary<string,object>;
                Require(flags!=null&&result!=null&&flags.Count==result.Count&&flags.All(x=>result.ContainsKey(x.Key)&&Convert.ToString(x.Value,Fx.IC)==Convert.ToString(result[x.Key],Fx.IC)),"Audio disposition changed.");
            }
            Cancel(cancel);
        }
        static string VideoTimes(string path,double fps)
        {
            string raw=Fx.Probe("-protocol_whitelist file -f matroska -select_streams v:0 -show_packets -show_entries packet=pts,duration -of csv=p=0 "+Fx.Q(path),120000);
            var pts=new List<long>();long step=(long)(1000/fps);
            foreach(string line in raw.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)) {
                var kv=line.Trim().Split(',');long p,d;
                Require(kv.Length==2&&long.TryParse(kv[0],out p)&&long.TryParse(kv[1],out d)&&p>=0&&d==step,"Cache requires exact CFR video packet timestamps and durations.");
                pts.Add(long.Parse(kv[0],Fx.IC));
            }
            pts.Sort();Require(pts.Count>0,"Cache video contains no packets.");
            for(int k=0;k<pts.Count;k++)Require(pts[k]==k*step,"Cache requires a zero-based uninterrupted CFR video timeline.");
            return string.Join(",",pts.Select(x=>x.ToString(Fx.IC)).ToArray());
        }
        static string AudioFingerprint(string path)
        {
            return Fx.Probe("-protocol_whitelist file -f matroska -select_streams a:0 -show_packets -show_data_hash sha256 -show_entries packet=pts,dts,duration,size,data_hash -of compact=p=0 "+Fx.Q(path),120000).Trim();
        }
        static void VerifyCache(PipelineOutput p,Func<bool> cancel)
        {
            var a=Inspect(p.Source);var b=Inspect(p.Cache.Path);
            if(p.Cache.QtgmcRate>0||p.Cache.ScriptRate>0){
                string[] names={"codec","field order","fps","width","height","SAR","matrix","primaries","transfer","range","audio channels","audio rate","audio codec","audio time base"};
                object[] expected={"ffv1","progressive",(double)(p.Cache.ScriptRate>0?p.Cache.ScriptRate:p.Cache.QtgmcRate),a.W,a.H,a.Sar,a.Matrix,a.Primaries,a.Transfer,a.Range,a.Channels,a.Rate,a.AudioCodec,a.AudioTimeBase};
                object[] actual={b.Codec,b.Field,b.Fps,b.W,b.H,b.Sar,b.Matrix,b.Primaries,b.Transfer,b.Range,b.Channels,b.Rate,b.AudioCodec,b.AudioTimeBase};
                for(int k=0;k<names.Length;k++)Require(Object.Equals(expected[k],actual[k]),"Local engine intermediate "+names[k]+" mismatch: expected "+expected[k]+", found "+actual[k]+".");
                VerifyMotion(p,p.Cache.Path,cancel);
                if(a.Channels>0){string hash=AudioFingerprint(p.Source);Require(!string.IsNullOrWhiteSpace(hash)&&hash==AudioFingerprint(p.Cache.Path),"Local engine intermediate audio packet data or timestamps changed.");}
                Cancel(cancel);return;
            }
            Require(b.Codec=="ffv1"&&b.TimeBase==a.TimeBase&&b.Field=="progressive"&&b.Fps==a.Fps&&
                b.Matrix==a.Matrix&&b.Primaries==a.Primaries&&b.Transfer==a.Transfer&&b.Range==a.Range&&
                b.Channels==a.Channels&&b.Rate==a.Rate&&b.AudioCodec==a.AudioCodec&&b.AudioTimeBase==a.AudioTimeBase,
                "Cache stream format or color metadata changed.");
            Cancel(cancel);
            Require(VideoTimes(p.Source,a.Fps)==VideoTimes(p.Cache.Path,b.Fps),"Cache video timeline changed.");
            Cancel(cancel);
            if(a.Channels>0) {
                string source=AudioFingerprint(p.Source);Cancel(cancel);
                Require(!string.IsNullOrWhiteSpace(source)&&source==AudioFingerprint(p.Cache.Path),"Cache audio packet data or timestamps changed.");
            }
            Cancel(cancel);
        }
        static void VerifyMotion(PipelineOutput p,string output,Func<bool> cancel)
        {
            if(p.MotionRate==0)return;
            Cancel(cancel);
            string ext=Path.GetExtension(output).ToLowerInvariant();
            string demuxer=ext==".mp4"||ext==".mov"?"mov":ext==".mxf"?"mxf":"matroska";
            string raw=Fx.Probe("-protocol_whitelist file -f "+demuxer+" -select_streams v:0 -show_frames -show_entries frame=best_effort_timestamp_time,interlaced_frame -of json "+Fx.Q(output),120000);
            var frames=ArrayAt(MiniJson.Parse(raw),"frames");
            Require(frames!=null&&frames.Count==p.MotionFrames,"Motion output frame count mismatch.");
            for(int k=0;k<frames.Count;k++){
                if(p.ProfessionalCodec!=null)Require(N(frames[k],"interlaced_frame")==0,"Professional output has an interlaced or unverified decoded frame at "+k+".");
                double t=N(frames[k],"best_effort_timestamp_time");
                Require(!double.IsNaN(t)&&Math.Abs(t-(double)k/p.MotionRate)<=0.0011,"Motion output presentation timestamp mismatch at frame "+k+".");
            }
            Cancel(cancel);
        }
        static void VerifyDelivery(PipelineOutput p,string output,Func<bool> cancel)
        {
            if(p.DeliveryMuxer==null)return;
            Cancel(cancel);
            string mux=p.DeliveryMuxer;
            string demux=mux=="ipod"||mux=="3gp"||mux=="3g2"?"mov":mux=="webm"?"matroska":mux=="adts"?"aac":mux=="vob"?"mpeg":mux=="opus"?"ogg":mux=="mp2"?"mp3":mux=="w64"?"w64":mux;
            var root=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f "+demux+" -show_entries stream=codec_type,codec_name,channels,sample_rate,channel_layout:format=duration -of json "+Fx.Q(output),30000));
            var streams=ArrayAt(root,"streams");
            Require(streams!=null,"Cannot probe delivery output.");
            var v=streams.Where(x=>S(x,"codec_type")=="video").ToArray();var a=streams.Where(x=>S(x,"codec_type")=="audio").ToArray();
            Require(v.Length==(p.DeliveryVideo==null?0:1)&&a.Length==(p.DeliveryChannels>0?1:0)&&streams.Count==v.Length+a.Length,"Delivery stream inventory mismatch.");
            if(v.Length>0)Require(S(v[0],"codec_name")==p.DeliveryVideo,"Delivery video codec mismatch.");
            if(a.Length>0)Require(S(a[0],"codec_name")==p.DeliveryAudio&&N(a[0],"channels")==p.DeliveryChannels&&N(a[0],"sample_rate")==p.DeliveryRate,"Delivery audio codec, rate or channels mismatch.");
            if(p.DeliveryLayout!=null)Require(a.Length==1&&S(a[0],"channel_layout")==p.DeliveryLayout,"Delivery audio channel layout changed.");
            object format=((Dictionary<string,object>)root)["format"];
            double duration=N(format,"duration");
            Require(!double.IsNaN(duration)&&Math.Abs(duration-p.Duration)<=Math.Max(0.15,p.Duration*0.01),"Delivery duration mismatch: "+J(duration)+" / "+J(p.Duration));
            Cancel(cancel);
        }
        static void VerifyProfessional(PipelineOutput p,string output,Func<bool> cancel)
        {
            if(p.ProfessionalCodec==null)return;
            Cancel(cancel);
            var root=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f "+p.ProfessionalMuxer+" -show_entries stream=codec_type,codec_name,profile,pix_fmt,width,height,sample_aspect_ratio,field_order,color_space,color_primaries,color_transfer,color_range,channels,sample_rate:format=duration -of json "+Fx.Q(output),30000));
            var streams=ArrayAt(root,"streams");
            Require(streams!=null,"Cannot probe professional output.");
            var v=streams.Where(x=>S(x,"codec_type")=="video").ToArray();var a=streams.Where(x=>S(x,"codec_type")=="audio").ToArray();
            Require(v.Length==1&&a.Length==(p.ProfessionalChannels>0?1:0)&&streams.Count==v.Length+a.Length,"Professional stream inventory mismatch.");
            string[] keys={"codec_name","profile","pix_fmt","sample_aspect_ratio","field_order","color_space","color_primaries","color_transfer","color_range"};
            string[] expected={p.ProfessionalCodec,p.ProfessionalProfile,p.ProfessionalPixel,"1:1","progressive","bt709","bt709","bt709","tv"};
            for(int k=0;k<keys.Length;k++){
                string actual=S(v[0],keys[k]);
                // DNxHR streams may omit stream-level field order. Require
                // the decoded interlaced_frame flags in VerifyMotion instead.
                if(p.ProfessionalCodec=="dnxhd"&&keys[k]=="field_order"&&(actual==""||actual=="unknown"))continue;
                Require(String.Equals(actual,expected[k],StringComparison.OrdinalIgnoreCase),"Professional "+keys[k]+" mismatch: expected "+expected[k]+", found "+actual+".");
            }
            Require(N(v[0],"width")==p.ProfessionalWidth&&N(v[0],"height")==p.ProfessionalHeight,"Professional dimensions changed.");
            if(a.Length>0)Require(S(a[0],"codec_name")=="pcm_s24le"&&N(a[0],"channels")==p.ProfessionalChannels&&N(a[0],"sample_rate")==p.ProfessionalAudioRate,"Professional PCM audio format mismatch.");
            object format=((Dictionary<string,object>)root)["format"];
            Require(Math.Abs(N(format,"duration")-p.Duration)<=0.05,"Professional output duration mismatch.");
            Cancel(cancel);
        }
        public static void Execute(List<PipelineOutput> plans,Action<double> progress,Action<string> log,Func<bool> cancel)
        {
            int done=0;
            var ready=new HashSet<PipelineCache>();
            var owned=new List<string>();
            try {
            foreach(var p in plans) {
                Cancel(cancel);var source=new FileInfo(p.Source);
                Require(source.Exists&&source.Length==p.InputSize&&source.LastWriteTimeUtc==p.InputWriteTime,"Source changed after planning: "+p.Source);
                Require(!File.Exists(p.Destination)&&!Directory.Exists(p.Destination),"Output exists: "+p.Destination);
                if(p.Cache!=null && !ready.Contains(p.Cache)) {
                    Require(!File.Exists(p.Cache.Path)&&!Directory.Exists(p.Cache.Path),"Cache path already exists.");
                    owned.Add(p.Cache.Path);
                    string ce;
                    if(log!=null)log("Caching node "+p.Cache.NodeId+" (once for this run).");
                    Cancel(cancel);
                    string persistentKey=null;bool restored=false;
                    if(p.Cache.Persistent){
                        persistentKey=CacheStore.PipelineKey(p.Source,Runner.FFmpeg,p.Cache.Arguments,cancel);
                        restored=CacheStore.RestorePipeline(persistentKey,p.Cache.Path,log,cancel);
                        if(restored){
                            try{VerifyCache(p,cancel);}
                            catch(OperationCanceledException){throw;}
                            catch(Exception ex){File.Delete(p.Cache.Path);restored=false;if(log!=null)log("Persistent cache verification failed: "+ex.Message);}
                        }
                        if(log!=null)log(restored?"Persistent Pipeline cache hit (verified).":"Persistent Pipeline cache miss; rendering.");
                    }
                    int cc=0;ce=null;
                    if(restored){}
                    else if(p.Cache.ScriptRate>0)cc=LocalPipelineScript.Run(p,log,cancel,out ce);
                    else if(p.Cache.QtgmcRate>0){
                        Require(Qtgmc.Ready,"QTGMC installation no longer available.");
                        string python=AdvancedRecovery.RequireLocalResource(Qtgmc.Python);
                        // Use the shipped script from the assembly in the managed
                        // cache, not a mutable external script in the install folder.
                        string script=Path.Combine(Path.GetDirectoryName(p.Cache.Path),".forge-qtgmc-"+Guid.NewGuid().ToString("N")+".py");
                        owned.Add(script);
                        using(var resource=typeof(Qtgmc).Assembly.GetManifestResourceStream("forge_qtgmc.py"))
                        using(var file=new FileStream(script,FileMode.CreateNew,FileAccess.Write,FileShare.None)){Require(resource!=null,"Missing QTGMC script.");resource.CopyTo(file);}
                        var driver=new Rtx.DriverPlan{NoHelper=true,BinaryY4m=true,DecExe=python,DecName="QTGMC",Expected=p.Duration,
                            DecArgs="-I -u "+Fx.Q(script)+" -strict-local -src "+Fx.Q(AdvancedRecovery.RequireLocalResource(p.Source))+" -mode "+p.Cache.QtgmcMode+" -order "+p.Cache.QtgmcOrder+" -threads 2",
                            DecEnv=new Dictionary<string,string>{{"PYTHONIOENCODING","utf-8"},{"__CWD",Qtgmc.Root}},
                            EncArgs="-hide_banner -nostdin -n -loglevel warning -progress pipe:1 -nostats -thread_queue_size 64 -f yuv4mpegpipe -i - -protocol_whitelist file -f matroska -i "+Fx.Q(p.Source)+" -map 0:v:0 -map 1:a:0? -vf setsar=1,setparams=field_mode=prog:range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709 -c:v ffv1 -pix_fmt yuv420p -fps_mode passthrough -field_order progressive -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709 -c:a copy -map_chapters -1 "+Fx.Q(p.Cache.Path)};
                        cc=Rtx.RunDriver(driver,x=>{},log??(x=>{}),cancel??(()=>false),out ce);
                    }else cc=Fx.Run(p.Cache.Arguments+" "+Fx.Q(p.Cache.Path),p.Duration,null,log,cancel,out ce);
                    Cancel(cancel);
                    Require(cc==0&&File.Exists(p.Cache.Path)&&new FileInfo(p.Cache.Path).Length>0,"Cache encoding failed ("+cc+"): "+ce);
                    VerifyCache(p,cancel);
                    source.Refresh();Require(source.Exists&&source.Length==p.InputSize&&source.LastWriteTimeUtc==p.InputWriteTime,"Source changed while caching.");
                    if(persistentKey!=null){
                        Require(persistentKey==CacheStore.PipelineKey(p.Source,Runner.FFmpeg,p.Cache.Arguments,cancel),"Persistent cache source or encoder changed.");
                        if(!restored){
                            CacheStore.PublishPipeline(persistentKey,p.Cache.Path,cancel);
                            if(log!=null)log("Persistent Pipeline cache saved.");
                        }
                    }
                    ready.Add(p.Cache);
                    if(log!=null)log("Cache verified: node "+p.Cache.NodeId+".");
                } else if(p.Cache!=null&&log!=null)log("Reusing cache node "+p.Cache.NodeId+".");
                string temp=Path.Combine(Path.GetDirectoryName(p.Destination),".forge-"+Guid.NewGuid().ToString("N")+Path.GetExtension(p.Destination));
                try {
                    string error;if(log!=null)log("Encoding "+p.Encoder+" → "+p.Destination);
                    int code=Fx.Run(p.Arguments+" "+Fx.Q(temp),p.Duration,x=>{if(progress!=null)progress((done+x)/plans.Count);},log,cancel,out error);
                    Cancel(cancel);Require(code==0&&File.Exists(temp)&&new FileInfo(temp).Length>0,"FFmpeg failed ("+code+"): "+error);
                    if(p.CopiedAudioCount>0){
                        VerifiedMkv.VerifyCopiedAudio(p.Source,temp,cancel,p.CopiedAudioCount);
                        VerifiedMkv.VerifyResumeAudioMetadata(p.Source,temp,p.CopiedAudioCount);
                        if(log!=null)log("Verified copied audio packets, timing and metadata: "+p.CopiedAudioCount+" track(s).");
                    }
                    if(p.DeepPixel!=null){var actual=VerifyDeep(temp,p.DeepMuxer,p.DeepPixel,p.DeepMatrix,p.DeepPrimaries,p.DeepTransfer,p.DeepRange,p.DeepCodec,cancel);bool masterMatches=p.DeepCodec=="av1"?actual.NativeMaster==p.DeepNativeMaster&&(actual.Master==null||p.DeepMaster==null||actual.Master==p.DeepMaster):p.DeepCodec=="ffv1"&&p.DeepNativeMaster!=null?actual.NativeMaster==p.DeepNativeMaster||actual.NativeMaster==null&&actual.Master!=null&&SameMasterRational(actual.Master,p.DeepNativeMaster):actual.Master==p.DeepMaster&&actual.NativeMaster==null;
                        Require(masterMatches&&actual.Light==p.DeepLight,"Static HDR mastering or content light metadata changed or disappeared.");Require(actual.Frames==p.DeepFrames,"10-bit output decoded frame count changed.");
                        if(log!=null&&p.DeepCodec=="av1"&&p.DeepNativeMaster!=null)log("AV1 mastering display verified at exact native fixed-point precision; container representation may be quantized.");if(log!=null)log("Verified native 10-bit stream, decoded frame color tags and static HDR metadata.");}
                    VerifyAllAudio(p,temp,cancel);
                    VerifyDelivery(p,temp,cancel);
                    VerifyProfessional(p,temp,cancel);
                    VerifyMotion(p,temp,cancel);
                    source.Refresh();Require(source.Exists&&source.Length==p.InputSize&&source.LastWriteTimeUtc==p.InputWriteTime,"Source changed during encoding.");
                    File.Move(temp,p.Destination); // atomically refuses overwrites, even after a race
                    done++;if(progress!=null)progress((double)done/plans.Count);
                    if(log!=null)log("Written: "+p.Destination);
                } finally {try{File.Delete(temp);}catch{}}
            }
            } finally {foreach(string path in owned)try{File.Delete(path);}catch(Exception ex){if(log!=null)log("Cache cleanup failed: "+path+" ("+ex.Message+")");}}
        }
    }
}
