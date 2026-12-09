using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    public static partial class ForgeCli
    {
        static string LocalDirectory(string text){
            Arg(!String.IsNullOrWhiteSpace(text)&&!text.StartsWith(@"\\")&&!text.Contains("://")&&text.IndexOfAny(new[]{'\0','\r','\n','"'})<0,"Expected a local output folder.");
            string path=Path.GetFullPath(text);
            Arg(path.Length>=3&&Char.IsLetter(path[0])&&path[1]==':'&&path[2]=='\\'&&path.Substring(2).IndexOf(':')<0,"Output must be a local folder.");
            var drive=new DriveInfo(Path.GetPathRoot(path));
            Arg(drive.DriveType==DriveType.Fixed||drive.DriveType==DriveType.Removable||drive.DriveType==DriveType.Ram,"Output must be on a local writable drive.");
            for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)Arg(d.Exists&&(d.Attributes&FileAttributes.ReparsePoint)==0,"Output folder missing or a reparse point.");
            return path;
        }
        static readonly Dictionary<string,string[]> VideoFormats=new Dictionary<string,string[]>{
            {"mp4",new[]{"h264","h265","av1","nvh264","nvh265","nvav1","qsvh264","amfh264"}},
            {"mkv",new[]{"h264","h265","av1","vp9","vp8","ffv1","nvh264","nvh265","nvav1","qsvh264","amfh264"}},
            {"mov",new[]{"h264","h265","prores_proxy","prores_lt","prores_std","prores","prores_4444","prores_4444xq","dnxhr_lb","dnxhr_sq","dnxhr","dnxhr_hqx","dnxhr_444","nvh264","nvh265"}},
            {"webm",new[]{"vp9","vp8","av1","nvav1"}}
        };
        static readonly Dictionary<string,string> VideoNames=new Dictionary<string,string>{
            {"h264","h264"},{"h265","hevc"},{"av1","av1"},{"vp9","vp9"},{"vp8","vp8"},{"ffv1","ffv1"},
            {"nvh264","h264"},{"nvh265","hevc"},{"nvav1","av1"},{"qsvh264","h264"},{"amfh264","h264"},
            {"prores_proxy","prores"},{"prores_lt","prores"},{"prores_std","prores"},{"prores","prores"},{"prores_4444","prores"},{"prores_4444xq","prores"},
            {"dnxhr_lb","dnxhd"},{"dnxhr_sq","dnxhd"},{"dnxhr","dnxhd"},{"dnxhr_hqx","dnxhd"},{"dnxhr_444","dnxhd"}
        };
        static readonly string[] AudioFormats={"mp3","flac","wav","m4a","aac","ogg","opus"};
        static readonly string[] ImageFormats={"png","jpg","jpeg","bmp","tiff"};
        static readonly Dictionary<string,string> AudioNames=new Dictionary<string,string>{{"mp3","mp3"},{"flac","flac"},{"pcm16","pcm_s16le"},{"pcm24","pcm_s24le"},{"aac","aac"},{"opus","opus"},{"vorbis","vorbis"},{"alac","alac"}};
        sealed class Conversion{
            public Job Job;
            public ConvSettings Settings;
            public string Output,Temp,Args,Codec;
            public double Expected;
            public long Size;
            public DateTime Write;
        }
        static Conversion PlanConversion(string path,Options o,string dir){
            var job=Fx.Info(path);Need(job.Probed&&(job.HasVideo||job.HasAudio),"No readable local media: "+path);
            string ext=o.Get("format",job.Kind==MediaKind.Image?"png":job.Kind==MediaKind.Audio||!job.HasVideo?"mp3":"mp4").TrimStart('.').ToLowerInvariant();
            string key=o.Get("vcodec","auto");
            MediaKind kind;string[] keys;
            if(VideoFormats.TryGetValue(ext,out keys)){
                kind=MediaKind.Video;
                Arg(key=="auto"||keys.Contains(key),"Unsupported video codec/container pair: "+key+" / "+ext);
                Need(job.HasVideo&&job.Kind!=MediaKind.Image&&!job.IsInterlaced&&!job.IsHdr&&!job.Is10Bit&&job.PixFmt=="yuv420p"&&job.ColorPrimaries!="bt2020","CLI video conversion currently requires progressive SDR 8-bit video; use GUI for other routes.");
            }else if(AudioFormats.Contains(ext)){
                kind=MediaKind.Audio;Arg(key=="auto","--vcodec is only valid for video output.");Need(job.HasAudio,"Audio output requires audio.");
            }else if(ImageFormats.Contains(ext)){
                kind=MediaKind.Image;Arg(key=="auto","--vcodec is only valid for video output.");Need(job.Kind==MediaKind.Image&&job.HasVideo&&!CommandBuilder.IsAnimatedImageSource(job)&&!job.IsHdr&&!job.Is10Bit,"CLI image conversion currently requires SDR still images.");
            }else throw new ArgumentError("Unsupported output format: "+ext);
            var choices=Formats.All.Where(f=>!f.Dynamic&&f.Kind==kind&&f.Ext==ext).ToArray();
            var fmt=key=="auto"?choices.FirstOrDefault():choices.FirstOrDefault(f=>f.VCodec==key)??choices.FirstOrDefault();
            Arg(fmt!=null,"Output format unavailable.");
            Need(kind==MediaKind.Image||job.AudioStreams<=1,"CLI conversion currently accepts one audio track; use GUI for multitrack.");
            Need(kind!=MediaKind.Video||job.SubtitleStreams==0,"CLI video conversion does not yet preserve subtitles; use GUI.");
            string actual=kind==MediaKind.Video?(key=="auto"?fmt.VCodec:key):null;
            if(kind==MediaKind.Video)Arg(keys.Contains(actual),"Unsupported default codec.");
            int quality=o.Int("quality",1,0,4),ak=o.Int("akbps",0,0,1536);
            Arg(kind!=MediaKind.Image||ak==0,"--akbps is not valid for image output.");
            var settings=new ConvSettings{Format=fmt,VCodec=actual??"auto",QualityIdx=quality,AKbps=ak,ImgQuality=new[]{100,90,80,65,50}[quality]};
            // Fix the default audio selection explicitly; no alternate codec fallback.
            settings.ACodec=kind==MediaKind.Video&&!job.HasAudio?"none":fmt.ACodec;
            string destination=dir??LocalDirectory(Path.GetDirectoryName(path));
            string output=Fx.OutPath(path,"converted","."+fmt.Ext,destination);
            string temp=Path.Combine(destination,".forge-cli-"+Guid.NewGuid().ToString("N")+"."+fmt.Ext);
            double expected;string error;
            string args=CommandBuilder.Build(job,settings,temp,out expected,out error);
            Need(args!=null,error??"Unable to build conversion command.");
            Need(args.StartsWith("-hide_banner -nostdin -y ",StringComparison.Ordinal),"Unexpected production command prefix.");
            args="-hide_banner -nostdin -n "+args.Substring("-hide_banner -nostdin -y ".Length);
            var info=new FileInfo(path);
            return new Conversion{Job=job,Settings=settings,Output=output,Temp=temp,Args=args,Expected=expected,Codec=actual,Size=info.Length,Write=info.LastWriteTimeUtc};
        }
        static void VerifyConversion(Conversion p){
            Need(File.Exists(p.Temp)&&new FileInfo(p.Temp).Length>0,"Conversion produced no output.");
            var j=Fx.Info(p.Temp);
            Need(j.Probed,"Cannot probe encoded output.");
            var kind=p.Settings.Format.Kind;
            if(kind==MediaKind.Video){
                Need(j.HasVideo&&VideoNames[p.Codec]==j.VideoCodec,"Output video codec mismatch.");
                Need(j.HasAudio==p.Job.HasAudio,"Output audio presence mismatch.");
            }else if(kind==MediaKind.Audio)Need(j.HasAudio&&!j.HasVideo,"Output is not audio-only.");
            else Need(j.HasVideo&&!j.HasAudio,"Output image is unreadable.");
            string ak=p.Settings.ACodec,an;
            if(j.HasAudio&&AudioNames.TryGetValue(ak,out an))Need(j.AudioCodec==an,"Output audio codec mismatch.");
            if(kind!=MediaKind.Image&&p.Expected>0)Need(j.Duration>0&&Math.Abs(j.Duration-p.Expected)<=Math.Max(0.25,p.Expected*0.005),"Output duration mismatch.");
            var source=new FileInfo(p.Job.Path);Need(source.Exists&&source.Length==p.Size&&source.LastWriteTimeUtc==p.Write,"Source changed during conversion.");
        }
        static int ConvertFiles(Options o,TextWriter output,TextWriter error,Func<bool> cancel){
            var files=o.Files.Select(LocalFile).ToArray();
            Arg(files.Distinct(StringComparer.OrdinalIgnoreCase).Count()==files.Length,"Duplicate input path.");
            string dir=o.Values.ContainsKey("out")?LocalDirectory(o.Get("out",null)):null;
            Init(o.Get("ffmpeg",null));
            var plans=new List<Conversion>();
            foreach(var file in files){Toolkit.CheckCancel(cancel);plans.Add(PlanConversion(file,o,dir));}
            Arg(plans.Select(p=>p.Output).Distinct(StringComparer.OrdinalIgnoreCase).Count()==plans.Count,"Batch contains colliding output names; use separate output folders.");
            var results=new List<Dictionary<string,object>>();int rc=0;
            foreach(var p in plans){
                Toolkit.CheckCancel(cancel);
                var row=new Dictionary<string,object>{{"file",p.Job.Path}};
                bool owned=false;
                try{
                    LocalDirectory(Path.GetDirectoryName(p.Output));
                    Need(!File.Exists(p.Output)&&!Directory.Exists(p.Output)&&!File.Exists(p.Temp),"Output or staging path already exists.");
                    var source=new FileInfo(LocalFile(p.Job.Path));Need(source.Length==p.Size&&source.LastWriteTimeUtc==p.Write,"Source changed after preflight.");
                    owned=true;
                    string err;int code=Runner.Run(p.Args,p.Expected,x=>{},l=>{},cancel,out err);
                    Toolkit.CheckCancel(cancel);
                    Need(code==0,"FFmpeg failed ("+code+"): "+err);
                    VerifyConversion(p);Toolkit.CheckCancel(cancel);
                    LocalDirectory(Path.GetDirectoryName(p.Output));File.Move(p.Temp,p.Output);
                    row["output"]=p.Output;row["status"]="ok";
                }catch(OperationCanceledException){throw;}
                catch(Exception ex){rc=3;row["status"]="failed";row["error"]=ex.Message;error.WriteLine(p.Job.Path+": "+ex.Message);}
                finally{try{if(owned&&File.Exists(p.Temp))File.Delete(p.Temp);}catch(Exception ex){error.WriteLine("Staging cleanup failed: "+ex.Message);}}
                results.Add(row);
            }
            output.WriteLine(MiniJson.Write(new Dictionary<string,object>{{"tool","convert"},{"results",results}},true));return rc;
        }
        static int ExportMedia(Options o,Job j,TextWriter output,TextWriter error,Func<bool> cancel){
            var c=new TCtx{Cancel=cancel,Progress=p=>{},Log=l=>error.WriteLine(l)};
            string result;
            LocalDirectory(Path.GetDirectoryName(j.Path));
            switch(o.Command){
                case "thumbs":
                    c.V["n"]=(double)o.Int("count",6,1,50);c.V["w"]=(double)o.Int("width",1280,160,3840);
                    c.V["title"]=o.Get("title","");Arg(((string)c.V["title"]).Length<=512,"Title too long.");
                    result=ToolkitMedia.Thumbnails(c,j.Path);break;
                case "sheet":
                    c.V["cols"]=(double)o.Int("cols",4,1,12);c.V["rows"]=(double)o.Int("rows",5,1,20);c.V["tw"]=(double)o.Int("tile",400,120,1280);
                    c.V["header"]=true;c.V["stamps"]=true;c.V["fmt"]=0;result=ToolkitMedia.Sheet(c,j.Path);break;
                default:
                    c.V["fmt"]=o.Values.ContainsKey("webp")?1:0;c.V["fps"]=(double)o.Int("fps",15,1,60);c.V["w"]=(double)o.Int("width",480,0,3840);
                    c.V["start"]=o.Num("start",0,0,86400);c.V["dur"]=o.Num("dur",5,0.001,86400);
                    c.V["colors"]=256d;c.V["q"]=75d;c.V["dither"]=0;c.V["loop"]=true;result=ToolkitMedia.Animate(c,j.Path);break;
            }
            Need(!String.IsNullOrEmpty(result)&&File.Exists(result),"Media export did not produce a file.");
            output.WriteLine(MiniJson.Write(new Dictionary<string,object>{{"tool",o.Command},{"file",j.Path},{"output",result},{"outputs",c.Outputs.Count>0?c.Outputs.ToArray():new[]{result}}},true));return 0;
        }
    }
}
