using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    public static class LocalQuickConvert
    {
        public sealed class Profile
        {
            public readonly string Key,Label,Ext,Codec,Audio;
            public readonly MediaKind Kind;
            public Profile(string key,string label,MediaKind kind,string ext,string codec,string audio)
            {Key=key;Label=label;Kind=kind;Ext=ext;Codec=codec;Audio=audio;}
            public override string ToString(){return Label;}
        }
        public static readonly Profile[] Profiles={
            new Profile("mp4-nv","MP4 / H.264 NVENC",MediaKind.Video,"mp4","nvh264","aac"),
            new Profile("hevc-nv","MP4 / HEVC NVENC",MediaKind.Video,"mp4","nvh265","aac"),
            new Profile("av1-nv","MP4 / AV1 NVENC",MediaKind.Video,"mp4","nvav1","aac"),
            new Profile("mp4","MP4 / H.264 CPU",MediaKind.Video,"mp4","h264","aac"),
            new Profile("hevc","MP4 / HEVC CPU",MediaKind.Video,"mp4","h265","aac"),
            new Profile("mkv","MKV / FFV1 + FLAC lossless",MediaKind.Video,"mkv","ffv1","flac"),
            new Profile("mkv-h264","MKV / H.264 + AAC",MediaKind.Video,"mkv","h264","aac"),
            new Profile("mkv-hevc","MKV / HEVC + AAC",MediaKind.Video,"mkv","h265","aac"),
            new Profile("mkv-av1","MKV / AV1 + AAC",MediaKind.Video,"mkv","av1","aac"),
            new Profile("webm","WebM / VP9 + Opus",MediaKind.Video,"webm","vp9","opus"),
            new Profile("webm-av1","WebM / AV1 + Opus",MediaKind.Video,"webm","av1","opus"),
            new Profile("mov","MOV / H.264 + AAC",MediaKind.Video,"mov","h264","aac"),
            new Profile("prores","MOV / ProRes 422 HQ + PCM24",MediaKind.Video,"mov","prores","pcm24"),
            new Profile("prores-proxy","MOV / ProRes 422 Proxy + PCM24",MediaKind.Video,"mov","prores_proxy","pcm24"),
            new Profile("prores-lt","MOV / ProRes 422 LT + PCM24",MediaKind.Video,"mov","prores_lt","pcm24"),
            new Profile("prores-std","MOV / ProRes 422 + PCM24",MediaKind.Video,"mov","prores_std","pcm24"),
            new Profile("dnxhr-lb","MOV / DNxHR LB + PCM24",MediaKind.Video,"mov","dnxhr_lb","pcm24"),
            new Profile("dnxhr-sq","MOV / DNxHR SQ + PCM24",MediaKind.Video,"mov","dnxhr_sq","pcm24"),
            new Profile("dnxhr-hq","MOV / DNxHR HQ + PCM24",MediaKind.Video,"mov","dnxhr","pcm24"),
            new Profile("dnxhr-hqx","MOV / DNxHR HQX + PCM24",MediaKind.Video,"mov","dnxhr_hqx","pcm24"),
            new Profile("dnxhr-444","MOV / DNxHR 444 + PCM24",MediaKind.Video,"mov","dnxhr_444","pcm24"),
            new Profile("gif","Video to GIF (15 fps, ≤480px, no audio)",MediaKind.Video,"gif","gif",null),
            new Profile("v-mp3","Video to MP3",MediaKind.Video,"mp3",null,"mp3"),
            new Profile("v-m4a","Video to AAC M4A",MediaKind.Video,"m4a",null,"aac"),
            new Profile("mp3","Audio to MP3",MediaKind.Audio,"mp3",null,"mp3"),
            new Profile("m4a","Audio to AAC M4A",MediaKind.Audio,"m4a",null,"aac"),
            new Profile("flac","Audio to FLAC",MediaKind.Audio,"flac",null,"flac"),
            new Profile("wav","Audio to PCM24 WAV",MediaKind.Audio,"wav",null,"pcm24"),
            new Profile("wav16","Audio to PCM16 WAV",MediaKind.Audio,"wav",null,"pcm16"),
            new Profile("opus","Audio to Opus",MediaKind.Audio,"opus",null,"opus"),
            new Profile("alac","Audio to ALAC M4A",MediaKind.Audio,"m4a",null,"alac"),
            new Profile("png","Still image to PNG (lossless RGB)",MediaKind.Image,"png","png",null),
            new Profile("jpg","Still image to JPEG (opaque)",MediaKind.Image,"jpg","mjpeg",null),
            new Profile("webp","Still image to WebP (lossless RGB)",MediaKind.Image,"webp","libwebp",null),
            new Profile("avif","Still image to AVIF (opaque)",MediaKind.Image,"avif","libaom-av1",null),
            new Profile("heic","Still image to HEIC (opaque)",MediaKind.Image,"heic","libx265",null)
        };
        public static Profile Find(string key){return Profiles.FirstOrDefault(p=>p.Key==key);}
        public static string LocalDirectory(string path,bool create)
        {
            if(String.IsNullOrWhiteSpace(path)||path.Length<3||!Char.IsLetter(path[0])||path[1]!=':'||path[2]!='\\'||path.Substring(2).IndexOf(':')>=0||path.Any(Char.IsControl)||Path.GetFullPath(path)!=path)
                throw new InvalidOperationException("Use an absolute local directory.");
            var drive=new DriveInfo(Path.GetPathRoot(path));
            if(drive.DriveType!=DriveType.Fixed&&drive.DriveType!=DriveType.Removable&&drive.DriveType!=DriveType.Ram)throw new InvalidOperationException("Only local storage is supported.");
            var dirs=new Stack<DirectoryInfo>();for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)dirs.Push(d);
            foreach(var d in dirs){
                if(!d.Exists){if(!create)throw new InvalidOperationException("Directory missing: "+d.FullName);Directory.CreateDirectory(d.FullName);d.Refresh();}
                if((d.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("Reparse point refused: "+d.FullName);
            }
            return Path.GetPathRoot(path)==path?path:new DirectoryInfo(path).FullName.TrimEnd('\\');
        }
        public static string ConvertFile(string path,string directory,string key,Action<string> log,Func<bool> cancel)
        {
            var p=Find(key);if(p==null)throw new InvalidOperationException("Unknown local quick preset.");
            AdvancedRecovery.RequireLocalResource(path);
            if(Formats.KindFromExt(path)!=p.Kind)throw new InvalidOperationException("Input type does not match the selected preset.");
            AdvancedRecovery.RequireLocalResource(Runner.FFmpeg);AdvancedRecovery.RequireLocalResource(Runner.FFprobe);
            directory=LocalDirectory(directory,false);
            if(p.Key=="heic"){string target=Path.Combine(directory,Path.GetFileNameWithoutExtension(path)+" (quick heic).heic");LocalHeif.Encode(path,target,90,0,0,0,0,log,cancel);return target;}
            if(p.Kind==MediaKind.Image)return ConvertImage(path,directory,p,log,cancel);
            if(p.Key=="gif")return ConvertGif(path,directory,log,cancel);
            var formats=Formats.All.Where(f=>f.Kind==MediaKind.Video||f.Kind==MediaKind.Audio).ToList();
            int index=formats.FindIndex(f=>!f.Dynamic&&f.Ext==p.Ext&&f.ACodec==p.Audio&&(p.Codec==null?f.Kind==MediaKind.Audio:f.Kind==MediaKind.Video&&(p.Ext=="mp4"||p.Ext=="mkv"&&p.Audio=="aac"?f.VCodec=="h264":p.Ext=="webm"?f.VCodec=="vp9":f.VCodec==p.Codec)));
            if(index<0)throw new InvalidOperationException("Quick preset format unavailable.");
            int codec=p.Codec==null?0:Formats.VideoCodecs.FindIndex(c=>c.Key==p.Codec);
            if(codec<0)throw new InvalidOperationException("Quick preset encoder unavailable.");
            var graph=new Pipeline();var source=graph.Add("source",0,0);
            var output=graph.Add("output",0,0,"format",index.ToString(Fx.IC),"vcodec",codec.ToString(Fx.IC),"quality","0","suffix"," (quick "+p.Key+")");
            graph.Link(source,output);
            var plans=PipelineExec.Plan(graph,new[]{path},directory,log,cancel);
            if(plans.Count!=1)throw new InvalidOperationException("Expected one quick conversion output.");
            PipelineExec.Execute(plans,null,log,cancel);
            return plans[0].Destination;
        }

        static string ConvertGif(string path,string directory,Action<string> log,Func<bool> cancel){
            // Explicit short local GIF preset: bounded palette graph, not a
            // silent clip truncation or audio/container conversion.
            Toolkit.CheckCancel(cancel);VerifiedMkv.CheckPath(path);
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                var j=Fx.Info(path);
                if(ColorProduction.SdrSpace(j)!="709"||j.PixFmt!="yuv420p"||j.Duration<0.2||j.Duration>30||j.Width<2||j.Height<2||j.Width%2!=0||j.Height%2!=0||(long)j.Width*j.Height>33554432)
                    throw new InvalidOperationException("GIF quick preset requires 0.2–30 seconds of tagged progressive Rec.709 8-bit MKV. Found "+j.PixFmt+", "+j.ColorSpace+"/"+j.ColorPrimaries+"/"+j.ColorTransfer+"/"+j.ColorRange+", "+j.FieldOrder+", "+Fx.F(j.Duration)+" s.");
                var inv=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f matroska -show_streams -show_chapters -of json "+Fx.Q(path))) as Dictionary<string,object>;
                object raw;var streams=inv!=null&&inv.TryGetValue("streams",out raw)?raw as List<object>:null;
                if(streams==null||streams.Count(x=>MiniJson.Str(x,"codec_type")=="video")!=1||streams.Any(x=>!new[]{"video","audio"}.Contains(MiniJson.Str(x,"codec_type")))||
                    streams.Any(x=>!(Math.Abs(MiniJson.Num(x,"start_time",double.NaN))<=0.001))||!inv.TryGetValue("chapters",out raw)||((List<object>)raw).Count>0)
                    throw new InvalidOperationException("GIF quick preset requires zero-based video/audio only, no chapters or extra streams.");
                if(j.FpsDen<=0||j.FpsNum%j.FpsDen!=0)throw new InvalidOperationException("GIF quick preset requires integer CFR.");
                int fps=j.FpsNum/j.FpsDen;
                int n=ProfessionalSequence.CountCfr("-f matroska -i "+Fx.Q(path),j.Width,j.Height,j.PixFmt,fps,cancel);
                double duration=n/(double)fps;
                if(Math.Abs(j.Duration-duration)>0.002)throw new InvalidOperationException("GIF video duration differs from container duration.");
                int width=Math.Min(480,j.Width),height=(int)Math.Round(j.Height*(double)width/j.Width/2)*2;
                if(height<2||height>4096)throw new InvalidOperationException("GIF output geometry outside supported range.");
                string dest=Path.Combine(directory,Path.GetFileNameWithoutExtension(path)+" (quick gif).gif");
                if(File.Exists(dest)||Directory.Exists(dest))throw new InvalidOperationException("Quick GIF output already exists.");
                string tmp=Path.Combine(directory,".forge-"+Guid.NewGuid().ToString("N")+".gif");
                try{
                    string a=ToolkitMedia.AnimArgs("gif",15,width,height,256,"sierra2_4a",75,true,"");
                    if(log!=null)log("Quick GIF: full short clip, 15 fps, no audio, palette conversion.");
                    string err;int rc=Fx.Run("-protocol_whitelist file -f matroska -i "+Fx.Q(path)+" "+a+" -sn -dn -map_chapters -1 -f gif "+Fx.Q(tmp),duration,null,log,cancel,out err);
                    Toolkit.CheckCancel(cancel);if(rc!=0||!File.Exists(tmp))throw new InvalidOperationException("GIF encode failed: "+err);
                    var o=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f gif -ignore_loop 1 -count_frames -show_entries stream=codec_type,codec_name,width,height,nb_read_frames:format=duration -of json "+Fx.Q(tmp))) as Dictionary<string,object>;
                    var list=o!=null&&o.TryGetValue("streams",out raw)?raw as List<object>:null;
                    object fmt;double od=o!=null&&o.TryGetValue("format",out fmt)?MiniJson.Num(fmt,"duration",0):0;
                    if(list==null||list.Count!=1||MiniJson.Str(list[0],"codec_name")!="gif"||MiniJson.Num(list[0],"width",0)!=width||MiniJson.Num(list[0],"height",0)!=height||Math.Abs(MiniJson.Num(list[0],"nb_read_frames",0)-Math.Round(duration*15))>1||Math.Abs(od-duration)>0.11)
                        throw new InvalidOperationException("GIF output dimensions, decoded frame count or timing differ.");
                    Toolkit.CheckCancel(cancel);LocalDirectory(directory,false);File.Move(tmp,dest);return dest;
                }finally{try{File.Delete(tmp);}catch{}}
            }
        }

        internal static readonly Dictionary<string,string> ImageDemuxers=new Dictionary<string,string>{
            {"png","png_pipe"},{"jpg","jpeg_pipe"},{"jpeg","jpeg_pipe"},{"bmp","bmp_pipe"},{"webp","webp_pipe"}
        };
        public sealed class ImageInfo {public int Width,Height;public string Pixel,Codec;public bool Alpha;}
        internal static ImageInfo ImageProbe(string path,string demuxer,long maxPixels=33554432)
        {
            string raw=Fx.Probe("-protocol_whitelist file -f "+demuxer+" -count_frames -show_entries stream=codec_type,codec_name,width,height,pix_fmt,nb_read_frames -of json "+Fx.Q(path),30000);
            var root=MiniJson.Parse(raw) as Dictionary<string,object>;object value;
            var streams=root!=null&&root.TryGetValue("streams",out value)?value as List<object>:null;
            if(streams==null||streams.Count!=1||MiniJson.Str(streams[0],"codec_type")!="video"||MiniJson.Num(streams[0],"nb_read_frames",0)!=1)
                throw new InvalidOperationException("Quick image conversion requires exactly one decoded still frame and no other streams.");
            string pixel=MiniJson.Str(streams[0],"pix_fmt");
            var info=new ImageInfo{Width=(int)MiniJson.Num(streams[0],"width",0),Height=(int)MiniJson.Num(streams[0],"height",0),Pixel=pixel,Codec=MiniJson.Str(streams[0],"codec_name")};
            info.Alpha=pixel!=null&&(pixel.StartsWith("rgba")||pixel.StartsWith("bgra")||pixel.StartsWith("yuva")||pixel.StartsWith("gbrap")||pixel.StartsWith("ya")||pixel=="argb"||pixel=="abgr");
            if(info.Width<1||info.Height<1||(long)info.Width*info.Height>maxPixels)
                throw new InvalidOperationException("Quick image size is outside the supported range.");
            return info;
        }

        internal static void RejectAnimation(string path,string demux)
        {
            if(demux!="png_pipe"&&demux!="webp_pipe")return;
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var reader=new BinaryReader(stream)){
                if(demux=="png_pipe"){
                    byte[] sig=reader.ReadBytes(8);
                    if(!sig.SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))throw new InvalidOperationException("Invalid PNG header.");
                    int chunks=0;bool ended=false;
                    while(stream.Position<stream.Length){
                        if(++chunks>100000||stream.Length-stream.Position<12)throw new InvalidOperationException("Invalid PNG chunk structure.");
                        byte[] b=reader.ReadBytes(4);long n=((long)b[0]<<24)|((long)b[1]<<16)|((long)b[2]<<8)|b[3];
                        string kind=Encoding.ASCII.GetString(reader.ReadBytes(4));
                        if(n>stream.Length-stream.Position-4)throw new InvalidOperationException("Truncated PNG chunk.");
                        if(kind=="acTL"||kind=="fcTL"||kind=="fdAT")throw new InvalidOperationException("Animated PNG needs a video/animation route.");
                        stream.Seek(n+4,SeekOrigin.Current);
                        if(kind=="IEND"){ended=true;break;}
                    }
                    if(!ended||stream.Position!=stream.Length)throw new InvalidOperationException("Incomplete or trailing PNG data.");
                }else{
                    if(stream.Length<12||Encoding.ASCII.GetString(reader.ReadBytes(4))!="RIFF")throw new InvalidOperationException("Invalid WebP header.");
                    long size=reader.ReadUInt32();
                    if(size+8!=stream.Length||Encoding.ASCII.GetString(reader.ReadBytes(4))!="WEBP")throw new InvalidOperationException("Invalid WebP RIFF length.");
                    int chunks=0;
                    while(stream.Position<stream.Length){
                        if(++chunks>100000||stream.Length-stream.Position<8)throw new InvalidOperationException("Invalid WebP chunk structure.");
                        string kind=Encoding.ASCII.GetString(reader.ReadBytes(4));long n=reader.ReadUInt32(),start=stream.Position;
                        if(n+(n&1)>stream.Length-start)throw new InvalidOperationException("Truncated WebP chunk.");
                        if(kind=="ANIM"||kind=="ANMF"||kind=="VP8X"&&n>0&&(reader.ReadByte()&2)!=0)
                            throw new InvalidOperationException("Animated WebP needs a video/animation route.");
                        stream.Position=start+n+(n&1);
                    }
                }
            }
        }
        public static ImageInfo ProbeOpaqueStill(string path,out string demux,long maxPixels=33554432){
            if(!ImageDemuxers.TryGetValue(Formats.ExtOf(path),out demux))throw new InvalidOperationException("HEIC input supports PNG, JPEG, BMP and static WebP.");
            RejectAnimation(path,demux);var image=ImageProbe(path,demux,maxPixels);
            if(image.Alpha||!new[]{"rgb24","bgr24","gray","gray8","yuv420p","yuv422p","yuv444p","yuvj420p","yuvj422p","yuvj444p","gbrp"}.Contains(image.Pixel))throw new InvalidOperationException("HEIC requires an opaque non-indexed 8-bit image.");
            return image;
        }
        static string ConvertImage(string path,string directory,Profile p,Action<string> log,Func<bool> cancel)
        {
            string demux;
            if(!ImageDemuxers.TryGetValue(Formats.ExtOf(path),out demux))throw new InvalidOperationException("Quick image input supports PNG, JPEG, BMP and static WebP; multipage formats require a separate route.");
            // The output must not discard transparency, high bit depth or a palette.
            var stamp=new FileInfo(path);long bytes=stamp.Length;DateTime write=stamp.LastWriteTimeUtc;
            if(cancel!=null&&cancel())throw new OperationCanceledException();
            RejectAnimation(path,demux);
            var src=ImageProbe(path,demux);
            if(!new[]{"rgb24","bgr24","rgba","bgra","argb","abgr","gray","gray8","ya8","yuv420p","yuv422p","yuv444p","yuvj420p","yuvj422p","yuvj444p","yuva420p","yuva422p","yuva444p","gbrp","gbrap"}.Contains(src.Pixel))
                throw new InvalidOperationException("Quick image requires supported 8-bit pixels; indexed or higher-bit-depth input is refused.");
            if(src.Alpha&&(p.Key=="jpg"||p.Key=="avif"))throw new InvalidOperationException("Selected quick image preset cannot retain alpha.");
            string target=Path.Combine(directory,Path.GetFileNameWithoutExtension(path)+" (quick "+p.Key+")."+p.Ext);
            if(File.Exists(target)||Directory.Exists(target))throw new InvalidOperationException("Output exists: "+target);
            string temp=Path.Combine(directory,".forge-"+Guid.NewGuid().ToString("N")+"."+p.Ext);
            string encoder,outputDemux,expected;
            switch(p.Key){
                case "png":encoder="-c:v png -compression_level 9 -pix_fmt "+(src.Alpha?"rgba":"rgb24")+" -f image2 -update 1";outputDemux="png_pipe";expected="png";break;
                case "jpg":encoder="-c:v mjpeg -q:v 2 -pix_fmt yuvj444p -f image2 -update 1";outputDemux="jpeg_pipe";expected="mjpeg";break;
                case "webp":encoder="-c:v libwebp -lossless 1 -quality 100 -compression_level 6 -pix_fmt bgra -f webp";outputDemux="webp_pipe";expected="webp";break;
                case "avif":encoder="-c:v libaom-av1 -still-picture 1 -cpu-used 6 -crf 12 -pix_fmt yuv444p -f avif";outputDemux="mov";expected="av1";break;
                default:throw new InvalidOperationException("Unknown quick image encoder.");
            }
            try{
                string error;
                int rc=Fx.Run("-protocol_whitelist file -f "+demux+" -i "+Fx.Q(path)+" -map 0:v:0 -frames:v 1 -an -sn -dn "+encoder+" "+Fx.Q(temp),1,null,log,cancel,out error);
                if(cancel!=null&&cancel())throw new OperationCanceledException();
                if(rc!=0||!File.Exists(temp))throw new InvalidOperationException("Quick image encoding failed: "+error);
                var result=ImageProbe(temp,outputDemux);
                if(result.Codec!=expected||result.Width!=src.Width||result.Height!=src.Height||src.Alpha&&!result.Alpha)throw new InvalidOperationException("Quick image output failed codec, size or alpha verification.");
                stamp.Refresh();if(!stamp.Exists||stamp.Length!=bytes||stamp.LastWriteTimeUtc!=write)throw new InvalidOperationException("Source changed while encoding.");
                LocalDirectory(directory,false);File.Move(temp,target);
                return target;
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }

    public sealed class LocalWatchRule
    {
        public string Folder,Destination,Preset;
        public bool Enabled;
        public override string ToString(){return (Enabled?"On":"Off")+" | "+Folder+" → "+Destination+" | "+Preset;}
    }
    // Polling avoids dropped filesystem notifications; existing files are
    // baselined on start or changed rules; unchanged rules retain their pending files.
    public sealed class LocalWatchScan
    {
        sealed class Stamp {public long Size;public DateTime Write;public int Stable;public bool Done;}
        readonly LocalWatchRule rule;
        readonly Dictionary<string,Stamp> seen=new Dictionary<string,Stamp>(StringComparer.OrdinalIgnoreCase);
        public LocalWatchScan(LocalWatchRule r){rule=r;Scan(true);}
        static bool Match(LocalWatchRule r,string path)
        {
            var p=LocalQuickConvert.Find(r.Preset);
            return p!=null&&Formats.KindFromExt(path)==p.Kind&&!Path.GetFileName(path).StartsWith("~")&&!Path.GetFileName(path).StartsWith(".forge-",StringComparison.OrdinalIgnoreCase);
        }
        public List<string> Scan(bool baseline=false)
        {
            LocalQuickConvert.LocalDirectory(rule.Folder,false);
            var files=Directory.EnumerateFiles(rule.Folder).Take(4097).ToArray();
            if(files.Length>4096)throw new InvalidOperationException("Watch folder exceeds 4096 files.");
            var present=new HashSet<string>(files,StringComparer.OrdinalIgnoreCase);
            foreach(var old in seen.Keys.Where(k=>!present.Contains(k)).ToArray())seen.Remove(old);
            var ready=new List<string>();
            foreach(var path in files.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)){
                if(!Match(rule,path))continue;
                var f=new FileInfo(path);if(!f.Exists||(f.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                Stamp prev;
                if(!seen.TryGetValue(path,out prev)||prev.Size!=f.Length||prev.Write!=f.LastWriteTimeUtc){
                    seen[path]=new Stamp{Size=f.Length,Write=f.LastWriteTimeUtc,Done=baseline};continue;
                }
                if(prev.Done||f.Length==0)continue;
                if(prev.Stable<3)prev.Stable++;
                if(prev.Stable<3)continue;
                try{using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){}}
                catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
                ready.Add(path);
            }
            return ready;
        }
        public void Mark(string path){Stamp s;if(seen.TryGetValue(path,out s))s.Done=true;}
    }
    public sealed class LocalWatchFolders:IDisposable
    {
        readonly string config;
        readonly Action<string> log;
        readonly Func<bool> allowed,autoAllowed;
        readonly System.Windows.Forms.Timer timer;
        readonly List<KeyValuePair<LocalWatchRule,LocalWatchScan>> scans=new List<KeyValuePair<LocalWatchRule,LocalWatchScan>>();
        readonly List<LocalWatchRule> rules=new List<LocalWatchRule>();
        FileStream watchLease;
        public bool CanEditRules{get{return watchLease!=null;}}
        volatile bool stop;
        volatile bool cancelCurrent;
        volatile bool busy;
        public bool Busy{get{return busy;}}
        public LocalWatchRule[] Rules{get{return rules.Select(Clone).ToArray();}}
        static LocalWatchRule Clone(LocalWatchRule r){return new LocalWatchRule{Folder=r.Folder,Destination=r.Destination,Preset=r.Preset,Enabled=r.Enabled};}
        public LocalWatchFolders(string path,Func<bool> allowed,Action<string> log,Func<bool> autoAllowed=null)
        {
            config=path;this.allowed=allowed;this.log=log;this.autoAllowed=autoAllowed??(()=>true);
            timer=new System.Windows.Forms.Timer{Interval=1000};timer.Tick+=(s,e)=>Tick();
            try{
                LocalQuickConvert.LocalDirectory(Path.GetDirectoryName(config),true);
                string lockPath=config+".lock";
                if(File.Exists(lockPath))AdvancedRecovery.RequireLocalResource(lockPath);
                try{watchLease=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
                catch(IOException){log("Another Forge instance owns the watch rules; manual quick conversion remains available.");return;}
                if(File.Exists(config)){
                    AdvancedRecovery.RequireLocalResource(config);
                    if(new FileInfo(config).Length>65536)throw new InvalidOperationException("Watch configuration too large.");
                    var loaded=new List<LocalWatchRule>();
                    foreach(string line in File.ReadAllLines(config,new UTF8Encoding(false,true))){
                        if(String.IsNullOrWhiteSpace(line))continue;
                        var a=line.Split('\t');if(a.Length!=4||(a[0]!="0"&&a[0]!="1"))throw new InvalidOperationException("Invalid watch folder record.");
                        loaded.Add(new LocalWatchRule{Enabled=a[0]=="1",Folder=a[1],Destination=a[2],Preset=a[3]});
                    }
                    Configure(loaded,false);
                }
            }catch(Exception ex){log("Watch folders disabled: "+ex.Message);}
            timer.Start();
        }
        static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        public void Configure(IEnumerable<LocalWatchRule> list,bool save=true)
        {
            if(watchLease==null)throw new InvalidOperationException("Watch rules are owned by another Forge instance.");
            if(busy)throw new InvalidOperationException("A quick conversion is running.");
            var next=list.Select(Clone).ToArray();
            if(next.Length>32)throw new InvalidOperationException("At most 32 watch rules.");
            foreach(var r in next){
                r.Folder=LocalQuickConvert.LocalDirectory(r.Folder,false);
                r.Destination=LocalQuickConvert.LocalDirectory(r.Destination,false);
                if(LocalQuickConvert.Find(r.Preset)==null)throw new InvalidOperationException("Unknown watch preset.");
                if(next.Any(x=>Same(x.Folder,r.Destination)))throw new InvalidOperationException("An output folder cannot itself be watched.");
            }
            if(next.Select(r=>r.Folder).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=next.Length)throw new InvalidOperationException("Duplicate watch folder.");
            var newScans=new List<KeyValuePair<LocalWatchRule,LocalWatchScan>>();
            foreach(var r in next.Where(x=>x.Enabled)){
                var previous=rules.FirstOrDefault(x=>x.Enabled&&Same(x.Folder,r.Folder)&&Same(x.Destination,r.Destination)&&Same(x.Preset,r.Preset));
                if(previous!=null){
                    var existing=scans.FirstOrDefault(x=>ReferenceEquals(x.Key,previous));
                    // A paused/failed rule stays paused until explicitly changed
                    // or toggled. Adding another rule must not lose pending files.
                    if(existing.Value!=null)newScans.Add(new KeyValuePair<LocalWatchRule,LocalWatchScan>(r,existing.Value));
                }else newScans.Add(new KeyValuePair<LocalWatchRule,LocalWatchScan>(r,new LocalWatchScan(r)));
            }
            if(save){
                LocalQuickConvert.LocalDirectory(Path.GetDirectoryName(config),true);
                if(File.Exists(config))AdvancedRecovery.RequireLocalResource(config);
                string tmp=config+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{
                    using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    using(var w=new StreamWriter(f,new UTF8Encoding(false)))foreach(var r in next)w.Write((r.Enabled?"1":"0")+"\t"+r.Folder+"\t"+r.Destination+"\t"+r.Preset+"\n");
                    if(File.Exists(config))File.Replace(tmp,config,null);else File.Move(tmp,config);
                }finally{if(File.Exists(tmp))File.Delete(tmp);}
            }
            rules.Clear();rules.AddRange(next);scans.Clear();scans.AddRange(newScans);
        }
        void Tick()
        {
            if(stop||busy||!allowed()||!autoAllowed()||!File.Exists(Runner.FFmpeg)||!File.Exists(Runner.FFprobe))return;
            foreach(var entry in scans.ToArray()){
                try{
                    var file=entry.Value.Scan().FirstOrDefault();
                    if(file==null)continue;
                    entry.Value.Mark(file);
                    Start(file,entry.Key.Destination,entry.Key.Preset);return;
                }catch(Exception ex){log("Watch folder paused: "+ex.Message);scans.Remove(entry);}
            }
        }
        public void Start(string file,string destination,string preset){StartMany(new[]{file},destination,preset);}
        public void StartMany(IEnumerable<string> files,string destination,string preset,string size=null,string model=null)
        {
            if(stop||busy||!allowed())throw new InvalidOperationException("Another conversion is running.");
            var studio=QuickStudio.Find(preset);var profile=LocalQuickConvert.Find(preset)??studio;
            if(studio!=null&&(size==null||model==null||!QuickStudio.ScalersFor(preset,size).Contains(model)))throw new InvalidOperationException("Choose a valid mastering resolution and scaler.");
            var inputs=files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if(profile==null||inputs.Length==0||inputs.Length>100)throw new InvalidOperationException("Select 1–100 files and a valid quick preset.");
            foreach(string file in inputs){AdvancedRecovery.RequireLocalResource(file);if(Formats.KindFromExt(file)!=profile.Kind)throw new InvalidOperationException("All files must match the selected preset.");}
            destination=LocalQuickConvert.LocalDirectory(destination,false);
            cancelCurrent=false;busy=true;
            new Thread(()=>{
                try{
                    foreach(string file in inputs){
                        if(stop||cancelCurrent)throw new OperationCanceledException();
                        try{log("Local quick conversion: "+file);log("Completed: "+(studio==null?LocalQuickConvert.ConvertFile(file,destination,preset,log,()=>stop||cancelCurrent):QuickStudio.Convert(file,destination,preset,size,model,log,()=>stop||cancelCurrent)));}
                        catch(OperationCanceledException){throw;}
                        catch(Exception ex){log("Local quick conversion failed: "+ex.Message);}
                    }
                }catch(OperationCanceledException){log("Local quick conversion cancelled.");}
                finally{busy=false;}
            }){IsBackground=true,Name="Forge local quick conversion"}.Start();
        }
        public void Cancel(){if(busy)cancelCurrent=true;}
        public void Dispose(){stop=true;timer.Stop();timer.Dispose();if(watchLease!=null){watchLease.Dispose();watchLease=null;}}
    }
    public sealed class LocalWatchForm:Form
    {
        readonly LocalWatchFolders service;
        readonly ListBox list;
        readonly DarkCombo profiles;
        readonly Label status;
        readonly string initialSource;
        public LocalWatchForm(LocalWatchFolders service):this(service,null,null){}
        public LocalWatchForm(LocalWatchFolders service,string source,string preset)
        {
            this.service=service;initialSource=source;Text="FFmpeg Forge Lite — Local quick conversion / watch folders";
            StartPosition=FormStartPosition.CenterParent;BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9.5f);
            ClientSize=new Size(Theme.S(880),Theme.S(420));MinimumSize=new Size(Theme.S(700),Theme.S(360));
            var top=new FlowLayoutPanel{Dock=DockStyle.Top,Height=Theme.S(48),Padding=new Padding(Theme.S(8)),WrapContents=false};
            profiles=new DarkCombo{Width=Theme.S(300),DropDownStyle=ComboBoxStyle.DropDownList};
            var choices=source==null?LocalQuickConvert.Profiles.Concat(QuickStudio.Profiles).ToArray():LocalQuickShell.DialogProfiles(preset);
            foreach(var p in choices)profiles.Items.Add(p);profiles.SelectedIndex=Math.Max(0,Array.FindIndex(choices,p=>p.Key==preset));top.Controls.Add(profiles);
            AddButton(top,"Convert file…",145,()=>Quick());
            AddButton(top,"Add watch…",125,()=>Add());
            AddButton(top,"Explorer menu…",135,()=>ShellMenu());
            var bottom=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=Theme.S(48),Padding=new Padding(Theme.S(8)),WrapContents=false};
            AddButton(bottom,"Edit rule…",115,()=>Edit());AddButton(bottom,"Enable / disable",145,()=>Change(false));AddButton(bottom,"Remove",100,()=>Change(true));AddButton(bottom,"Cancel task",115,()=>{service.Cancel();status.Text="Cancellation requested.";});AddButton(bottom,"Close",100,()=>Close());
            status=new Label{Dock=DockStyle.Bottom,Height=Theme.S(64),Padding=new Padding(Theme.S(8)),ForeColor=Theme.Muted,Text="New stable files only; no overwrite or encoder fallback. Existing files are skipped when a watch rule starts. The main log reports results."};
            list=new ListBox{Dock=DockStyle.Fill,BackColor=Theme.Card,ForeColor=Theme.Text,HorizontalScrollbar=true};
            list.DoubleClick+=(s,e)=>{try{Edit();}catch(Exception ex){status.Text=ex.Message;}};
            Controls.Add(list);Controls.Add(status);Controls.Add(bottom);Controls.Add(top);RefreshRules();
            if(initialSource!=null)status.Text="Selected source: "+initialSource+" — choose Convert file to start.";
            else if(!service.CanEditRules)status.Text="Another Forge instance owns watch rules; manual quick conversion is available.";
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);}
        void AddButton(Control row,string label,int w,Action action){
            var b=new FlatBtn(label){Width=Theme.S(w),Height=Theme.S(32)};b.Click+=(s,e)=>{try{action();}catch(Exception ex){status.Text=ex.Message;}};row.Controls.Add(b);
        }
        LocalQuickConvert.Profile Selected(){return (LocalQuickConvert.Profile)profiles.SelectedItem;}
        void RefreshRules(int selected=-1){list.Items.Clear();foreach(var r in service.Rules)list.Items.Add(r);if(selected>=0&&selected<list.Items.Count)list.SelectedIndex=selected;}
        void Quick(){
            using(var d=new OpenFileDialog{Filter=Formats.OpenDialogFilter(),Multiselect=true,FileName=initialSource??""})if(d.ShowDialog(this)==DialogResult.OK)
            {
                string key=Selected().Key,size=null,model=null;
                if(QuickStudio.Find(key)!=null)using(var chooser=new QuickStudioSizeForm(key)){
                    if(chooser.ShowDialog(this)!=DialogResult.OK)return;size=chooser.SizeKey;model=chooser.ModelKey;
                }
                using(var outdir=new FolderBrowserDialog{Description="Choose local output folder"})if(outdir.ShowDialog(this)==DialogResult.OK){
                    service.StartMany(d.FileNames,outdir.SelectedPath,key,size,model);status.Text="Conversion started; see main log.";
                }
            }
        }
        void ShellMenu(){
            var choice=MessageBox.Show(this,"Install the per-user Explorer quick conversion menu?\nYes = install / update. No = remove. Cancel = leave unchanged.\nThe menu opens a visible Forge dialog; it does not start conversion automatically.","Explorer menu",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
            if(choice==DialogResult.Yes){LocalQuickShell.InstallCurrentUser(Application.ExecutablePath);status.Text="Explorer menu installed for this Windows user.";}
            else if(choice==DialogResult.No){LocalQuickShell.RemoveCurrentUser();status.Text="Explorer menu removed.";}
        }
        void EnsureEditable(){
            if(!service.CanEditRules)throw new InvalidOperationException("Watch rules are owned by another Forge instance.");
            if(service.Busy)throw new InvalidOperationException("Wait until the active conversion finishes.");
        }
        void Edit(){
            int i=list.SelectedIndex;if(i<0)return;EnsureEditable();var next=service.Rules.ToList();var rule=next[i];
            using(var d=new LocalWatchRuleForm(rule)){
                if(d.ShowDialog(this)!=DialogResult.OK)return;
                next[i]=d.Rule;
                service.Configure(next);RefreshRules(i);
                status.Text="Rule saved. Changed or newly enabled rules baseline existing files; unchanged rules keep pending files.";
            }
        }
        void Add(){
            EnsureEditable();
            if(QuickStudio.Find(Selected().Key)!=null)throw new InvalidOperationException("Choose an existing watch preset; mastering size choices apply to manual quick conversion.");
            using(var d=new FolderBrowserDialog{Description="Choose a local watched folder"})if(d.ShowDialog(this)==DialogResult.OK){
                string dest=Path.Combine(d.SelectedPath,"Converted");
                using(var o=new FolderBrowserDialog{Description="Choose output folder (different from every watch folder)",SelectedPath=d.SelectedPath}){
                    if(o.ShowDialog(this)==DialogResult.OK&&o.SelectedPath!=d.SelectedPath)dest=o.SelectedPath;
                    else if(MessageBox.Show(this,"Use the default Converted subfolder?","Watch folders",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
                }
                LocalQuickConvert.LocalDirectory(dest,true);
                var next=service.Rules.ToList();next.Add(new LocalWatchRule{Folder=d.SelectedPath,Destination=dest,Preset=Selected().Key,Enabled=true});service.Configure(next);RefreshRules();
            }
        }
        void Change(bool remove){
            int i=list.SelectedIndex;if(i<0)return;EnsureEditable();var next=service.Rules.ToList();
            if(remove)next.RemoveAt(i);else next[i].Enabled=!next[i].Enabled;
            service.Configure(next);RefreshRules(Math.Min(i,next.Count-1));
        }
    }
    // Small local rule editor, using the same Lite controls and validation.
    public sealed class LocalWatchRuleForm:Form
    {
        readonly TextBox folder,destination;
        readonly DarkCombo profile;
        readonly CheckBox enabled;
        public LocalWatchRule Rule{get;private set;}
        public LocalWatchRuleForm(LocalWatchRule rule){
            Text="Edit local watch rule";StartPosition=FormStartPosition.CenterParent;BackColor=Theme.Bg;ForeColor=Theme.Text;
            Font=new Font("Segoe UI",9.5f);ClientSize=new Size(Theme.S(650),Theme.S(256));FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(Theme.S(12)),ColumnCount=3,RowCount=5};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Theme.S(100)));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Theme.S(54)));
            for(int i=0;i<4;i++)layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(38)));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            folder=PathRow(layout,0,"Watch folder",rule.Folder);destination=PathRow(layout,1,"Output folder",rule.Destination);
            layout.Controls.Add(new Label{Text="Preset",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,2);
            profile=new DarkCombo{Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};
            foreach(var p in LocalQuickConvert.Profiles)profile.Items.Add(p);profile.SelectedIndex=Array.FindIndex(LocalQuickConvert.Profiles,p=>p.Key==rule.Preset);
            layout.Controls.Add(profile,1,2);layout.SetColumnSpan(profile,2);
            enabled=new CheckBox{Text="Enabled",Checked=rule.Enabled,Dock=DockStyle.Fill,ForeColor=Theme.Text};
            layout.Controls.Add(enabled,1,3);
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
            var cancel=new FlatBtn("Cancel"){Width=Theme.S(95),Height=Theme.S(32)};cancel.Click+=(s,e)=>{DialogResult=DialogResult.Cancel;Close();};
            var save=new FlatBtn("Save rule"){Width=Theme.S(115),Height=Theme.S(32),Primary=true};
            save.Click+=(s,e)=>{
                try{
                    var p=profile.SelectedItem as LocalQuickConvert.Profile;if(p==null)throw new InvalidOperationException("Choose a preset.");
                    Rule=new LocalWatchRule{Folder=LocalQuickConvert.LocalDirectory(folder.Text,false),Destination=LocalQuickConvert.LocalDirectory(destination.Text,false),Preset=p.Key,Enabled=enabled.Checked};
                    DialogResult=DialogResult.OK;Close();
                }catch(Exception ex){MessageBox.Show(this,ex.Message,"Watch rule",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
            };
            buttons.Controls.Add(cancel);buttons.Controls.Add(save);layout.Controls.Add(buttons,0,4);layout.SetColumnSpan(buttons,3);
            Controls.Add(layout);KeyPreview=true;KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape){DialogResult=DialogResult.Cancel;Close();}};
        }
        static TextBox PathRow(TableLayoutPanel p,int row,string caption,string value){
            p.Controls.Add(new Label{Text=caption,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,row);
            var text=new TextBox{Text=value,Dock=DockStyle.Fill,ReadOnly=true,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.FixedSingle};
            var choose=new FlatBtn("…"){Dock=DockStyle.Fill};choose.Click+=(s,e)=>{using(var d=new FolderBrowserDialog{Description=caption,SelectedPath=text.Text})if(d.ShowDialog()==DialogResult.OK)text.Text=d.SelectedPath;};
            p.Controls.Add(text,1,row);p.Controls.Add(choose,2,row);return text;
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);}
    }
}
