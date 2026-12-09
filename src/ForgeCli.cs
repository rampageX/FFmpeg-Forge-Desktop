using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace FFmpegForge
{
    // A local console frontend only. No listener, remote execution or implicit
    // GUI startup. All analysis routes reuse the existing validated toolbox.
    public static partial class ForgeCli
    {
        public const string Usage =
            "FFmpeg Forge Lite — local CLI\n"+
            "forge help\n"+
            "forge info <file> [--ffmpeg <path>]\n"+
            "forge scenes <file> [--threshold 10] [--min 0.5]\n"+
            "forge silence <file> [--db -40] [--min 0.8]\n"+
            "forge crop <file>\n"+
            "forge report <file> [--json]\n"+
            "forge check <file> [--profile 0]\n"+
            "forge profiles\n"+
            "forge convert <file...> [--format mp4|mkv|mov|webm|mp3|flac|wav|m4a|png|jpg] [--vcodec <key>] [--quality 0-4] [--akbps N] [--out <existing folder>]\n"+
            "forge thumbs <file> [--count 6] [--width 1280] [--title <text>]\n"+
            "forge sheet <file> [--cols 4] [--rows 5] [--tile 400]\n"+
            "forge gif <file> [--start 0] [--dur 5] [--width 480] [--fps 15] [--webp]\n"+
            "All media commands accept --ffmpeg <local ffmpeg.exe>.\n"+
            "Output: JSON on stdout, errors on stderr. Ctrl+C cancels scans.\n"+
            "Exit: 0 success; check: 1 review/incomplete, 2 outside preset; 2 invalid arguments; 3 processing error; 130 cancelled.\n";
        [ThreadStatic] static bool localMode;
        // Input protocol/demuxer guard only for CLI calls, never alter the
        // baseline GUI's existing download/install or media behavior.
        internal static string InputOptions(string exe,string args){
            if(!localMode)return args;
            bool probe=String.Equals(exe,Runner.FFprobe,StringComparison.OrdinalIgnoreCase);
            bool ff=String.Equals(exe,Runner.FFmpeg,StringComparison.OrdinalIgnoreCase);
            if(!probe&&!(ff&&args.Contains(" -i ")))return args;
            return "-protocol_whitelist file -format_whitelist matroska,webm,mov,mp4,m4a,3gp,3g2,mj2,avi,mpeg,mpegts,mpegvideo,flac,wav,mp3,aac,ogg,asf,flv,ac3,eac3,dts,aiff,ape,amr,hevc,h264,av1,ivf,image2,png_pipe,jpeg_pipe,bmp_pipe,tiff_pipe,webp_pipe,gif,apng "+args;
        }
        internal static bool LocalMode{get{return localMode;}}
        sealed class ArgumentError:Exception{public ArgumentError(string message):base(message){}}
        static void Arg(bool ok,string message){if(!ok)throw new ArgumentError(message);}
        static void Need(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        static string LocalFile(string text){
            Arg(!String.IsNullOrWhiteSpace(text)&&text.IndexOfAny(new[]{'\0','\r','\n','"'})<0&&!text.StartsWith(@"\\")&&!text.Contains("://"),"Expected a local file path.");
            try{return AdvancedRecovery.RequireLocalResource(Path.GetFullPath(text));}
            catch(Exception ex){throw new ArgumentError("Local file refused: "+ex.Message);}
        }
        internal static bool IsLocalBinary(string path){
            try{LocalFile(path);return true;}catch{return false;}
        }
        sealed class Options{
            public string File{get{return Files.FirstOrDefault();}} public string Command;
            public List<string> Files=new List<string>();
            public Dictionary<string,string> Values=new Dictionary<string,string>(StringComparer.Ordinal);
            public string Get(string k,string def){string v;return Values.TryGetValue(k,out v)?v:def;}
            public double Num(string k,double def,double lo,double hi){
                string v;if(!Values.TryGetValue(k,out v))return def;
                double n;Arg(Double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out n)&&!Double.IsNaN(n)&&!Double.IsInfinity(n)&&n>=lo&&n<=hi,"Invalid --"+k+" value.");return n;
            }
            public int Int(string k,int def,int lo,int hi){
                string v;if(!Values.TryGetValue(k,out v))return def;
                int n;Arg(Int32.TryParse(v,NumberStyles.None,CultureInfo.InvariantCulture,out n)&&n>=lo&&n<=hi,"Invalid --"+k+" value.");return n;
            }
        }
        static Options Parse(string[] args){
            var o=new Options{Command=args[0]};
            string[] allowed;
            switch(o.Command){
                case "info":case "crop":allowed=new[]{"ffmpeg"};break;
                case "scenes":allowed=new[]{"threshold","min","ffmpeg"};break;
                case "silence":allowed=new[]{"db","min","ffmpeg"};break;
                case "report":allowed=new[]{"json","ffmpeg"};break;
                case "check":allowed=new[]{"profile","ffmpeg"};break;
                case "convert":allowed=new[]{"format","vcodec","quality","akbps","out","ffmpeg"};break;
                case "thumbs":allowed=new[]{"count","width","title","ffmpeg"};break;
                case "sheet":allowed=new[]{"cols","rows","tile","ffmpeg"};break;
                case "gif":allowed=new[]{"start","dur","width","fps","webp","ffmpeg"};break;
                default:throw new ArgumentError("Unknown local command: "+o.Command);
            }
            bool literal=false;
            for(int i=1;i<args.Length;i++){
                string a=args[i];
                if(!literal&&a=="--"){literal=true;continue;}
                if(!literal&&a.StartsWith("--",StringComparison.Ordinal)){
                    string key=a.Substring(2);
                    Arg(allowed.Contains(key)&&!o.Values.ContainsKey(key),"Unknown or repeated option: "+a);
                    if(key=="json"||key=="webp")o.Values.Add(key,"1");
                    else{Arg(i+1<args.Length&&!args[i+1].StartsWith("--",StringComparison.Ordinal),"Missing value for "+a);o.Values.Add(key,args[++i]);}
                }else{
                    Arg(o.Files.Count<(o.Command=="convert"?1000:1),"Too many input files.");
                    o.Files.Add(a);
                }
            }
            Arg(o.File!=null,"Missing input file.");
            return o;
        }
        static void Init(string requested){
            if(requested!=null){
                string exe=LocalFile(requested);
                Arg(String.Equals(Path.GetFileName(exe),"ffmpeg.exe",StringComparison.OrdinalIgnoreCase),"--ffmpeg must identify ffmpeg.exe.");
                Need(Runner.SetFFmpeg(exe),"Cannot select FFmpeg.");
            }else{
                string saved=null,p=Path.Combine(AppPaths.DataDir,"settings.ini");
                if(File.Exists(p))foreach(string line in File.ReadLines(p))if(line.StartsWith("ffmpeg=",StringComparison.OrdinalIgnoreCase)){saved=line.Substring(7);break;}
                // No network discovery. The standard bundled/saved/PATH lookup
                // is reused; the selected binaries are revalidated before use.
                Need(Runner.AutoDetect(saved),"FFmpeg not found. Specify --ffmpeg <path>.");
            }
            Need(!String.IsNullOrEmpty(Runner.FFprobe),"ffprobe.exe must accompany FFmpeg.");
            Runner.FFmpeg=LocalFile(Runner.FFmpeg);Runner.FFprobe=LocalFile(Runner.FFprobe);
        }
        static Dictionary<string,object> Info(Job j,string cmd){
            var r=new Dictionary<string,object>{{"file",j.Path},{"tool",cmd},{"duration",j.Duration},{"size",j.Size},{"kind",j.Kind.ToString()}};
            if(j.HasVideo)r["video"]=new Dictionary<string,object>{{"codec",j.VideoCodec},{"width",j.Width},{"height",j.Height},{"fps",j.FpsDen>0?(double)j.FpsNum/j.FpsDen:0},{"pix_fmt",j.PixFmt},{"hdr",j.IsHdr},{"interlaced",j.IsInterlaced}};
            if(j.HasAudio)r["audio"]=new Dictionary<string,object>{{"codec",j.AudioCodec},{"channels",j.AudioChannels},{"layout",j.AudioLayout},{"tracks",j.AudioStreams},{"sample_rate",j.AudioRate}};
            r["subtitles"]=j.SubtitleStreams;return r;
        }
        public static int Execute(string[] args,TextWriter output,TextWriter error,Func<bool> cancel){
            bool previous=localMode;string old=Runner.FFmpeg,oldProbe=Runner.FFprobe;
            localMode=true;
            try{
                if(args.Length==0||args.Length==1&&new[]{"help","--help","-h"}.Contains(args[0])){output.WriteLine(Usage);return 0;}
                if(args[0]=="profiles"){
                    Arg(args.Length==1,"profiles takes no options.");
                    output.WriteLine(MiniJson.Write(ToolkitQc.Profiles.Select((p,i)=>new Dictionary<string,object>{{"id",i},{"name",p.Name}}).ToArray(),true));return 0;
                }
                var o=Parse(args);
                if(o.Command=="convert")return ConvertFiles(o,output,error,cancel);
                string file=LocalFile(o.File);
                double threshold=o.Num("threshold",10,0,100),min=o.Num("min",o.Command=="scenes"?0.5:0.8,0.001,86400),db=o.Num("db",-40,-120,0);
                int profile=o.Int("profile",0,0,ToolkitQc.Profiles.Length-1);
                Toolkit.CheckCancel(cancel);
                Init(o.Get("ffmpeg",null));var j=Fx.Info(file);Need(j.Probed&&(j.HasVideo||j.HasAudio),"No readable local media streams.");
                var result=Info(j,o.Command);
                int rc=0;
                if(new[]{"thumbs","sheet","gif"}.Contains(o.Command))return ExportMedia(o,j,output,error,cancel);
                switch(o.Command){
                    case "info":result["inventory"]=MiniJson.Parse(Toolkit.Inventory(file));break;
                    case "scenes":
                        Need(j.HasVideo,"Scene detection requires video.");
                        result["scenes"]=Toolkit.Scenes(file,threshold,min,cancel,p=>{}).Select(x=>new Dictionary<string,object>{{"time",x.Key},{"score",x.Value}}).ToArray();break;
                    case "silence":
                        Need(j.HasAudio,"Silence detection requires audio.");
                        result["silences"]=Toolkit.Silences(file,db,min,cancel,p=>{}).Select(x=>new Dictionary<string,object>{{"start",x.Key},{"end",x.Value}}).ToArray();break;
                    case "crop":
                        Need(j.HasVideo&&j.Width>0&&j.Height>0,"Crop requires video dimensions.");
                        int w,h,xp,yp;
                        bool found=Toolkit.CropDetect(j,out w,out h,out xp,out yp,cancel);
                        result["crop"]=found?"crop="+w+":"+h+":"+xp+":"+yp:null;
                        result["note"]=found?"Sampled crop suggestion; review before applying.":"No crop suggestion from sampled positions.";break;
                    case "report":
                        var ctx=new TCtx{Cancel=cancel,Progress=p=>{},Log=l=>error.WriteLine(l)};
                        ctx.V["fmt"]=o.Values.ContainsKey("json")?1:0;ctx.V["measure"]=true;
                        result["output"]=ToolkitQc.Report(ctx,file,false);break;
                    case "check":
                        var a=ToolkitQc.Analyse(j,true,true,cancel,p=>{});
                        var pr=ToolkitQc.Profiles[profile];var checks=ToolkitQc.Compliance(j,pr,a);
                        result=MiniJson.Parse(ToolkitQc.ReportJson(j,a,checks,pr.Name)) as Dictionary<string,object>;
                        Need(result!=null,"Invalid screening result.");
                        rc=checks.Any(c=>c.Status==2)?2:checks.Any(c=>c.Status==1||c.Status==4)?1:0;break;
                }
                Toolkit.CheckCancel(cancel);output.WriteLine(MiniJson.Write(result,true));return rc;
            }catch(OperationCanceledException){error.WriteLine("Cancelled.");return 130;}
            catch(ArgumentError ex){error.WriteLine(ex.Message);return 2;}
            catch(Exception ex){error.WriteLine(ex.Message);return cancel!=null&&cancel()?130:3;}
            finally{localMode=previous;Runner.FFmpeg=old;Runner.FFprobe=oldProbe;}
        }
    }
}
