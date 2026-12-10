using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
namespace FFmpegForge
{
    // Shared full-frame conservative union measurement. Unlike sampled
    // crop detection, any detected content in any frame expands the union.
    public static class CropTools
    {
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        static object Get(object o,string k){var d=o as Dictionary<string,object>;object v;return d!=null&&d.TryGetValue(k,out v)?v:null;}
        static List<object> Items(object o,string k){return Get(o,k) as List<object>??new List<object>();}
        static string S(object o,string k){return MiniJson.Str(o,k)??"";}
        public sealed class Bounds{
            public int X,Y,W,H,Frames;public string Expression;
        }
        public static Bounds Measure(string path,string demux,int width,int height,int expected,Func<bool> cancel,Action<double> progress){
            path=AdvancedRecovery.RequireLocalResource(path);
            Need(new[]{"matroska","mov","avi","mpeg","mpegts","webm"}.Contains(demux),"Unsupported crop measurement demuxer.");
            Need(width>=16&&height>=16&&width%2==0&&height%2==0,"Crop requires even source dimensions.");
            int left=width,top=height,right=-1,bottom=-1,found=0;bool invalid=false;
            var rx=new Regex(@"x1:(-?\d+) x2:(-?\d+) y1:(-?\d+) y2:(-?\d+)");
            int rc=Fx.Scan("-xerror -loglevel info -protocol_whitelist file -f "+demux+" -i "+Fx.Q(path)+" -map 0:v:0 -vf cropdetect=limit=16:round=2:reset=1:skip=0 -an -sn -dn -f null -",line=>{
                if(!line.Contains("crop=")||!line.Contains("cropdetect"))return;
                var m=rx.Match(line);int x1,x2,y1,y2;
                if(!m.Success||!int.TryParse(m.Groups[1].Value,out x1)||!int.TryParse(m.Groups[2].Value,out x2)||!int.TryParse(m.Groups[3].Value,out y1)||!int.TryParse(m.Groups[4].Value,out y2)||x1<0||y1<0||x2>=width||y2>=height||x2<x1||y2<y1){invalid=true;return;}
                left=Math.Min(left,x1);top=Math.Min(top,y1);right=Math.Max(right,x2);bottom=Math.Max(bottom,y2);found++;
            },cancel,progress,progress==null?0:Fx.Info(path).Duration);
            Toolkit.CheckCancel(cancel);Need(rc==0&&!invalid&&found>0&&(expected==0||found==expected),"Black-border measurement failed, indeterminate frame, or incomplete scan.");
            left&=~1;top&=~1;right=(right+2)&~1;bottom=(bottom+2)&~1;
            int w=right-left,h=bottom-top;Need(w>=16&&h>=16&&right<=width&&bottom<=height,"Invalid black-border measurement.");
            return new Bounds{X=left,Y=top,W=w,H=h,Frames=found,Expression=w==width&&h==height?null:"crop="+w+":"+h+":"+left+":"+top};
        }
        static object Inventory(string path){
            var inv=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f matroska -show_streams -show_chapters -show_format -of json "+Fx.Q(path)));
            Need(inv!=null&&Items(inv,"streams").Count>0,"Invalid MKV inventory.");return inv;
        }
        public static string Export(TCtx c,string path){
            Toolkit.CheckCancel(c.Cancel);VerifiedMkv.CheckPath(path);path=AdvancedRecovery.RequireLocalResource(path);
            AdvancedRecovery.RequireLocalResource(Runner.FFmpeg);AdvancedRecovery.RequireLocalResource(Runner.FFprobe);
            string dir=LocalQuickConvert.LocalDirectory(Path.GetDirectoryName(path),false);
            int action=c.I("action");Need(action>=0&&action<=2,"Unknown crop action.");
            if(action==2)Need(c.Host!=null&&c.Files.Count==1,"Select exactly one source to add a crop filter to the main window.");
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                var j=Fx.Info(path);var inv=Inventory(path);var streams=Items(inv,"streams");
                Need(ColorProduction.SdrSpace(j)=="709"&&j.PixFmt=="yuv420p"&&j.Width>=16&&j.Height>=16&&j.Width%2==0&&j.Height%2==0&&(long)j.Width*j.Height<=33554432&&j.FpsDen>0&&j.FpsNum%j.FpsDen==0,"Crop export requires tagged progressive Rec.709 8-bit CFR.");
                int fps=j.FpsNum/j.FpsDen;Need(new[]{24,25,30,50,60}.Contains(fps),"Supported crop CFR: 24/25/30/50/60.");
                Need(streams.Count<=17&&S(streams[0],"codec_type")=="video"&&streams.Skip(1).All(x=>S(x,"codec_type")=="audio")&&Items(inv,"chapters").Count==0&&S(streams[0],"sample_aspect_ratio")=="1:1"&&Items(streams[0],"side_data_list").Count==0,"Crop requires one square-pixel video, optional audio, no chapters/other streams.");
                Need(streams.All(x=>Math.Abs(MiniJson.Num(x,"start_time",double.NaN))<=0.001),"Source streams must start at zero.");
                int frames=ProfessionalSequence.CountCfr("-f matroska -i "+Fx.Q(path),j.Width,j.Height,j.PixFmt,fps,c.Cancel);
                double duration=frames/(double)fps;Need(Math.Abs(j.Duration-duration)<=0.002,"Source video and container duration differ.");
                var crop=Measure(path,"matroska",j.Width,j.Height,frames,c.Cancel,vp=>c.Progress(vp*0.3));
                c.Log("Scanned "+crop.Frames+" frames: "+(crop.Expression??"no consistent black bars."));
                if(action==0||crop.Expression==null){c.Progress(1);return null;}
                if(action==2){Toolkit.CheckCancel(c.Cancel);c.Host.AddVideoFilter(crop.Expression);c.Log("Crop added to global conversion filters; review its geometry before converting other sources.");c.Progress(1);return null;}
                string output=Fx.OutPath(path,"cropped",".mkv"),temp=Path.Combine(dir,".forge-"+Guid.NewGuid().ToString("N")+".mkv");
                try{
                    Need(new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace>checked((long)crop.W*crop.H*2*frames+locked.Length+1048576),"Insufficient free space for lossless crop.");
                    string vf=crop.Expression+",setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709";
                    string args="-xerror -protocol_whitelist file -f matroska -i "+Fx.Q(path)+" -map 0:v:0 -map 0:a? -vf "+Fx.Q(vf)+" -c:v ffv1 -pix_fmt yuv420p -fps_mode passthrough -enc_time_base 1:"+fps+" -field_order progressive -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709 -c:a copy"+VerifiedMkv.AudioDispositionArgs(path,streams.Count-1,0)+" -sn -dn -map_chapters -1 "+Fx.Q(temp);
                    string err;int rc=Fx.Run(args,duration,vp=>c.Progress(0.3+vp*0.6),c.Log,c.Cancel,out err);
                    Toolkit.CheckCancel(c.Cancel);Need(rc==0&&File.Exists(temp),"Crop encoding failed: "+err);
                    var outJob=Fx.Info(temp);var outStreams=Items(Inventory(temp),"streams");
                    Need(ColorProduction.SdrSpace(outJob)=="709"&&outJob.PixFmt=="yuv420p"&&outJob.VideoCodec=="ffv1"&&outJob.Width==crop.W&&outJob.Height==crop.H&&outStreams.Count==streams.Count&&S(outStreams[0],"sample_aspect_ratio")=="1:1"&&Math.Abs(outJob.Duration-duration)<=0.002,"Crop output signal, geometry, stream count or duration differs.");
                    Need(ProfessionalSequence.CountCfr("-f matroska -i "+Fx.Q(temp),crop.W,crop.H,"yuv420p",fps,c.Cancel)==frames,"Crop output frame count mismatch.");
                    if(streams.Count>1){VerifiedMkv.VerifyCopiedAudio(path,temp,c.Cancel,streams.Count-1);VerifiedMkv.VerifyResumeAudioMetadata(path,temp,streams.Count-1);}
                    Toolkit.CheckCancel(c.Cancel);LocalQuickConvert.LocalDirectory(dir,false);File.Move(temp,output);c.Progress(1);return output;
                }finally{try{File.Delete(temp);}catch{}}
            }
        }
    }

    // Main conversion integration only: reuse the Toolbox detector and FFmpeg's upstream dedup filter.
    public static class SmartProcessing
    {
        public static bool Active(Job j,ConvSettings s){
            return (s.SmartCrop||s.SmartDedup)&&s.Format!=null&&s.Format.Kind==MediaKind.Video&&j.Kind==MediaKind.Video&&j.HasVideo;
        }
        public static string Check(Job j,ConvSettings s,bool prepared){
            if(!Active(j,s))return null;
            string v=s.VCodec=="auto"?s.Format.VCodec:s.VCodec;
            if(v=="copy"||s.KeepVideo||s.SeqExport>0||s.SmartResume||AudioTracks.Active(s)||s.Deint>0||s.RtxActive||s.DnEnabled||s.CaiEnabled||(s.Vision!=null&&s.Vision.Enabled)||(s.Seed!=null&&s.Seed.Enabled)||!String.IsNullOrWhiteSpace(s.FilterComplex)||s.ExtraInputs.Count>0)
                return "Smart processing requires a normal FFmpeg video re-encode, without separate processing stages or a custom graph.";
            if(new[]{"gif","apng","webpanim"}.Contains(s.Format.VCodec))return "Smart processing is not supported by animated-image output.";
            if(s.SmartDedup&&(s.Fps>0||!new[]{"mkv","mp4","m4v","mov","webm"}.Contains(s.Format.Ext)||Regex.IsMatch(s.CustomArgs??"",@"(?:^|\s)-(?:r|fps_mode|vsync|vf|filter:v|filter_complex|enc_time_base)(?::\S+)?(?:\s|$)")))
                return "Smart Dedup requires Original frame rate, VFR-capable MKV/MP4/MOV/WebM and no conflicting custom arguments.";
            if(prepared&&!s.SmartPrepared)return "Smart processing is prepared per file when conversion starts.";
            return null;
        }
        public static ConvSettings Prepare(Job j,ConvSettings shared,Func<bool> cancel){
            var s=shared.Clone();s.SmartPrepared=false;s.SmartCropExpression=null;
            if(!Active(j,s))return s;
            string error=Check(j,s,false);if(error!=null)throw new InvalidOperationException(error);
            Toolkit.CheckCancel(cancel);
            if(s.SmartCrop){
                string path=AdvancedRecovery.RequireLocalResource(j.Path);
                string formats=Fx.Probe("-protocol_whitelist file -show_entries format=format_name -of default=nw=1:nk=1 "+Fx.Q(path)).Trim();
                string demux=formats.Split(',').FirstOrDefault(x=>new[]{"matroska","mov","avi","mpeg","mpegts","webm"}.Contains(x));
                if(demux==null)throw new InvalidOperationException("Smart Crop: unsupported source demuxer.");
                s.SmartCropExpression=CropTools.Measure(path,demux,j.Width,j.Height,0,cancel,null).Expression;
            }
            Toolkit.CheckCancel(cancel);s.SmartPrepared=true;return s;
        }
        public static string Chain(Job j,ConvSettings s){
            if(!Active(j,s))return null;
            return String.Join(",",new[]{s.SmartDedup?"mpdecimate=hi=768:lo=320:frac=0.33":null,s.SmartCropExpression}.Where(x=>!String.IsNullOrEmpty(x)).ToArray());
        }
    }
}
