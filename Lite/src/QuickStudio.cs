using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Drawing;

namespace FFmpegForge
{
    // P11: pinned QuickConvert.cs:97-192, 618-627, 702-792.
    // New mastering presets are explicit choices, not a fallback for existing GPU presets.
    public static class QuickStudio
    {
        public sealed class SizeChoice {
            public readonly string Key,Label;public readonly int W,H;
            public SizeChoice(string key,string label,int w,int h){Key=key;Label=label;W=w;H=h;}
            public override string ToString(){return Label;}
        }
        sealed class Entry {
            public LocalQuickConvert.Profile Profile;public int MaxW;public string Expected,Pixel;
            public Entry(string key,string label,MediaKind kind,string ext,string codec,string audio,int max,string expected,string pixel){
                Profile=new LocalQuickConvert.Profile("studio-"+key,label,kind,ext,codec,audio);MaxW=max;Expected=expected;Pixel=pixel;
            }
        }
        static Entry V(string k,string l,string ext,string c,string a,int max,string expected,string pixel){return new Entry(k,l,MediaKind.Video,ext,c,a,max,expected,pixel);}
        static Entry I(string k,string l,string ext,string c,int max,string expected,string pixel){return new Entry(k,l,MediaKind.Image,ext,c,null,max,expected,pixel);}
        static readonly Entry[] Entries={
            V("h264-8","Mastering · H.264 8-bit (GPU)","mp4","h264","alac",15360,"h264","yuv420p"),
            V("h264-10","Mastering · H.264 10-bit (GPU)","mp4","h264","alac",15360,"h264","yuv420p10le"),
            V("h265-8","Mastering · HEVC 8-bit (GPU)","mp4","h265","alac",15360,"hevc","yuv420p"),
            V("h265-10","Mastering · HEVC 10-bit (GPU)","mp4","h265","alac",15360,"hevc","yuv420p10le"),
            V("h266","Mastering · VVC 10-bit (QP 0)","mp4","libvvenc","alac",15360,"vvc","yuv420p10le"),
            V("prores-hq","Mastering · ProRes 422 HQ (GPU)","mov","prores","pcm24",21504,"prores","yuv422p10le"),
            V("prores-xq","Mastering · ProRes 4444 XQ (GPU)","mov","prores_4444xq","pcm24",21504,"prores","yuva444p10le"),
            V("ffv1","Mastering · FFV1 lossless (GPU)","mkv","ffv1","flac",15360,"ffv1",null),
            V("av1","Mastering · AV1 10-bit (SVT-AV1)","mp4","av1","alac",7680,"av1","yuv420p10le"),
            V("hevc422","Mastering · HEVC 4:2:2 10-bit lossless","mkv","h265","flac",7680,"hevc","yuv422p10le"),
            V("hevc444","Mastering · HEVC 4:4:4 10-bit lossless","mkv","h265","flac",7680,"hevc","yuv444p10le"),
            V("dnxhd","Mastering · DNxHD 10-bit","mov","dnxhd","pcm24",1920,"dnxhd","yuv422p10le"),
            V("dnxhr","Mastering · DNxHR HQX 10-bit","mov","dnxhr_hqx","pcm24",7680,"dnxhd","yuv422p10le"),
            V("dnxhr444","Mastering · DNxHR 444 10-bit","mov","dnxhr_444","pcm24",7680,"dnxhd","yuv444p10le"),
            V("h263","Mastering · H.263 (CIF)","mov","h263","alac",1408,"h263","yuv420p"),
            V("huffyuv","Mastering · HuffYUV lossless","avi","huffyuv","pcm24",15360,"huffyuv","yuv422p"),
            V("magicyuv","Mastering · MagicYUV lossless","avi","magicyuv","pcm24",21504,"magicyuv","yuv420p"),
            V("seqpng","Mastering · PNG sequence","png","png",null,30720,"png","rgb24"),
            V("seqjpg","Mastering · JPEG sequence","jpg","mjpeg",null,21504,"mjpeg","yuvj444p"),
            I("png8","Mastering · PNG 8-bit","png","png",30720,"png","rgb24"),
            I("png16","Mastering · PNG 16-bit","png","png",30720,"png","rgb48be"),
            I("jpeg","Mastering · JPEG (best quality)","jpg","mjpeg",21504,"mjpeg","yuvj444p"),
            I("avif","Mastering · AVIF (GPU)","avif","libaom-av1",21504,"av1","yuv444p"),
            I("webp","Mastering · WebP lossless","webp","libwebp",15360,"webp","bgra"),
            I("heic","Mastering · HEIC (GPU)","heic","libx265",15360,"hevc","rgb24")
        };
        static readonly SizeChoice[] Sizes={
            new SizeChoice("src","Original size",0,0),new SizeChoice("720","720p — 1280 × 720",1280,720),
            new SizeChoice("1080","1080p — 1920 × 1080",1920,1080),new SizeChoice("4k","4K — 3840 × 2160",3840,2160),
            new SizeChoice("8k","8K — 7680 × 4320",7680,4320),new SizeChoice("16k","16K — 15360 × 8640",15360,8640),
            new SizeChoice("22k","22K — 21504 × 12096",21504,12096),new SizeChoice("32k","32K — 30720 × 17280",30720,17280)
        };
        static readonly SizeChoice[] Cif={
            new SizeChoice("sqcif","SQCIF — 128 × 96",128,96),new SizeChoice("qcif","QCIF — 176 × 144",176,144),
            new SizeChoice("cif","CIF — 352 × 288",352,288),new SizeChoice("4cif","4CIF — 704 × 576",704,576),
            new SizeChoice("16cif","16CIF — 1408 × 1152",1408,1152)
        };
        static readonly string[] VideoDemuxKeys={"mkv","mp4","m4v","mov","avi","webm","mpg","ts","m2ts"};
        static readonly string[] VideoDemuxValues={"matroska","mov","mov","mov","avi","matroska","mpeg","mpegts","mpegts"};
        static readonly string[] Cpu={"lanczos","spline","bicubic","nearest"};
        static readonly string[] Gpu={"fsr","fsr2","fsr3","nis","sgsr","ewa"};
        static void Need(bool b,string msg){if(!b)throw new InvalidOperationException(msg);}
        public static LocalQuickConvert.Profile[] Profiles {get{return Entries.Select(e=>e.Profile).ToArray();}}
        static Entry Get(string key){var e=Entries.FirstOrDefault(x=>x.Profile.Key==key);Need(e!=null,"Unknown mastering preset.");return e;}
        public static LocalQuickConvert.Profile Find(string key){return Profiles.FirstOrDefault(x=>x.Key==key);}
        public static string GpuFamily(string key){
            Get(key);string family=key.Substring(7);
            if(family=="heic")return "hevc-image";if(family=="avif")return "av1-image";
            return new[]{"h264-8","h264-10","h265-8","h265-10","prores-hq","prores-xq","ffv1"}.Contains(family)?family:null;
        }
        public static SizeChoice[] SizesFor(string key){
            var e=Get(key);
            if(key=="studio-h263")return Cif.Reverse().ToArray();
            if(key=="studio-dnxhd")return Sizes.Where(s=>s.Key=="720"||s.Key=="1080").ToArray();
            return Sizes.Where(s=>s.W<=e.MaxW).ToArray();
        }
        public static string[] ScalersFor(string key,string size){
            Get(key);Need(SizesFor(key).Any(s=>s.Key==size),"Resolution not admitted for this preset.");
            if(size=="src")return new[]{"lanczos"};
            // FSR3 changes the temporal rate and is intentionally offered only on ordinary videos.
            bool video=Get(key).Profile.Kind==MediaKind.Video;
            return Cpu.Concat(Gpu.Where(s=>video||s!="fsr2"&&s!="fsr3").Where(s=>s!="fsr3"||!key.StartsWith("studio-seq")&&key!="studio-dnxhd"&&key!="studio-h263")).ToArray();
        }
        public static void Geometry(string key,string size,int sw,int sh,out int w,out int h,out int fw,out int fh){
            var e=Get(key);var z=SizesFor(key).FirstOrDefault(s=>s.Key==size);Need(z!=null&&sw>0&&sh>0,"Invalid mastering resolution or source geometry.");
            if(z.W==0){w=fw=sw;h=fh=sh;Need(Math.Max(w,h)<=e.MaxW,"Source exceeds the selected codec size limit.");return;}
            int bw=z.W,bh=z.H;bool video=e.Profile.Kind==MediaKind.Video;
            if(sh>sw&&key!="studio-h263"&&key!="studio-dnxhd"){int t=bw;bw=bh;bh=t;}
            double f=Math.Min(bw/(double)sw,bh/(double)sh);
            fw=Math.Max(2,(int)Math.Round(sw*f));fh=Math.Max(2,(int)Math.Round(sh*f));
            if(video){fw-=fw%2;fh-=fh%2;w=bw;h=bh;}else{w=fw;h=fh;}
        }
        static string Scale(string model,int sw,int sh,int w,int h,int fw,int fh,int fpsNum,int fpsDen,bool image,bool resize,out bool vk){
            vk=false;if(!resize)return "";
            string error;
            var ss=new ConvSettings{ScaleEnabled=true,ScaleType=model,ResW=fw,ResH=fh,ScaleMode=0,ScaleFactor=0,ScaleSharpness=Math.Max(w,h)>=3840?85:70,ScaleOptimized=false,ScaleFidelity=false,ScaleFullChroma=false};
            string chain=Scaling.Filter(ss,new Job{Width=sw,Height=sh,FpsNum=fpsNum,FpsDen=fpsDen},image,out vk,out error);
            Need(!String.IsNullOrEmpty(chain)&&error==null,error??"Selected scaler is unavailable.");
            if(w!=fw||h!=fh)chain+=",pad="+w+":"+h+":(ow-iw)/2:(oh-ih)/2:color=black";
            return chain+",setsar=1";
        }
        static string VideoArgs(Entry e,int w,int h,bool alpha,string sourcePixel){
            string key=e.Profile.Key;
            Need(GpuFamily(key)==null,"GPU mastering family cannot fall back to CPU.");
            switch(key){
                case "studio-h266":return "-c:v libvvenc -preset medium -qp 0 -pix_fmt yuv420p10le";
                case "studio-av1":return CommandBuilder.VideoArgs("av1",new ConvSettings{QualityIdx=0,PresetIdx=Math.Max(w,h)>=7680?3:4},"mp4").Replace("-pix_fmt yuv420p","-pix_fmt yuv420p10le");
                case "studio-hevc422":case "studio-hevc444":return "-c:v libx265 -preset fast -x265-params lossless=1:log-level=error -pix_fmt "+e.Pixel;
                case "studio-dnxhd":return "-c:v dnxhd -b:v "+(h<=720?"90M":"185M")+" -pix_fmt yuv422p10le";
                case "studio-h263":return "-c:v h263 -qmin 1 -q:v 1 -pix_fmt yuv420p";
                case "studio-huffyuv":return "-c:v huffyuv -pix_fmt yuv422p";
                case "studio-magicyuv":return "-c:v magicyuv -pix_fmt yuv420p";
                case "studio-seqpng":return "-c:v png -pix_fmt "+(alpha?"rgba":"rgb24");
                case "studio-seqjpg":return "-c:v mjpeg -qmin 1 -qmax 1 -q:v 1 -pix_fmt yuvj444p";
                default:return CommandBuilder.VideoArgs(e.Profile.Codec,new ConvSettings{QualityIdx=0,PresetIdx=4},e.Profile.Ext);
            }
        }
        static List<object> ListAt(object o,string k){object value;var d=o as Dictionary<string,object>;return d!=null&&d.TryGetValue(k,out value)?value as List<object>:null;}
        static string S(object o,string k){return MiniJson.Str(o,k)??"";}
        static int N(object o,string k){return (int)MiniJson.Num(o,k,0);}
        static bool Alpha(string pix){return pix.StartsWith("yuva")||pix.StartsWith("rgba")||pix.StartsWith("bgra")||pix.StartsWith("gbrap")||pix.StartsWith("ya")||pix=="argb"||pix=="abgr";}
        static string ImageArgs(Entry e,bool alpha){
            switch(e.Profile.Key){
                case "studio-png8":return "-c:v png -pix_fmt "+(alpha?"rgba":"rgb24")+" -f image2 -update 1";
                case "studio-png16":return "-c:v png -pix_fmt "+(alpha?"rgba64be":"rgb48be")+" -f image2 -update 1";
                case "studio-jpeg":return "-c:v mjpeg -qmin 1 -qmax 1 -q:v 1 -pix_fmt yuvj444p -f image2 -update 1";
                case "studio-webp":return "-c:v libwebp -lossless 1 -quality 100 -compression_level 6 -pix_fmt bgra -f webp";
                default:throw new InvalidOperationException("Unknown still mastering preset.");
            }
        }
        static void Run(string args,double duration,Action<string> log,Func<bool> cancel){
            Toolkit.CheckCancel(cancel);string error;
            int rc=Fx.Run(args,duration,null,log,cancel,out error);Toolkit.CheckCancel(cancel);
            Need(rc==0,"Selected mastering route failed (no fallback): "+error);
        }
        static void VerifyPngHeader(string path,int w,int h,bool deep,bool alpha){
            using(var s=File.OpenRead(path)){
                byte[] b=new byte[26];Need(s.Read(b,0,b.Length)==b.Length&&b.Take(8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}),"Invalid PNG output.");
                Func<int,int> be=i=>(b[i]<<24)|(b[i+1]<<16)|(b[i+2]<<8)|b[i+3];
                Need(be(16)==w&&be(20)==h&&b[24]==(deep?16:8)&&b[25]==(alpha?6:2),"PNG geometry/bit depth/alpha mismatch.");
            }
        }
        public static string Convert(string path,string directory,string key,string size,string model,Action<string> log,Func<bool> cancel){
            var e=Get(key);var p=e.Profile;Need(ScalersFor(key,size).Contains(model),"Invalid scaler for selected resolution.");
            path=AdvancedRecovery.RequireLocalResource(path);directory=LocalQuickConvert.LocalDirectory(directory,false);
            AdvancedRecovery.RequireLocalResource(Runner.FFmpeg);AdvancedRecovery.RequireLocalResource(Runner.FFprobe);
            Need(Formats.KindFromExt(path)==p.Kind,"Input kind does not match mastering preset.");
            var stamp=new FileInfo(path);long length=stamp.Length;DateTime write=stamp.LastWriteTimeUtc;
            bool image=p.Kind==MediaKind.Image,seq=key.StartsWith("studio-seq"),huge=size=="32k";
            string demux,pix;int sw,sh,frames=1,fpsNum=0,fpsDen=1,audioCount=0;double duration=0;
            if(image){
                Need(LocalQuickConvert.ImageDemuxers.TryGetValue(Formats.ExtOf(path),out demux),"Unsupported local still image input.");
                LocalQuickConvert.RejectAnimation(path,demux);
                var src=LocalQuickConvert.ImageProbe(path,demux);
                sw=src.Width;sh=src.Height;pix=src.Pixel;
                Need(!String.IsNullOrEmpty(pix)&&pix!="pal8","Indexed still input is not admitted by the existing Lite image route.");
            }else{
                int di=Array.IndexOf(VideoDemuxKeys,Formats.ExtOf(path));Need(di>=0,"Unsupported local video container.");
                demux=VideoDemuxValues[di];
                var inv=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f "+demux+" -count_frames -show_streams -show_chapters -show_format -of json "+Fx.Q(path),600000));
                var streams=ListAt(inv,"streams");Need(streams!=null&&streams.Count(x=>S(x,"codec_type")=="video")==1,"Mastering requires one video stream.");
                var v=streams.Single(x=>S(x,"codec_type")=="video");audioCount=streams.Count(x=>S(x,"codec_type")=="audio");
                Need(seq||audioCount<=1&&streams.Count==1+audioCount&&(ListAt(inv,"chapters")??new List<object>()).Count==0,"Extra streams or chapters need the main conversion workflow.");
                sw=N(v,"width");sh=N(v,"height");pix=S(v,"pix_fmt");frames=N(v,"nb_read_frames");
                Need(frames>0&&sw>=16&&sh>=16&&S(v,"field_order")=="progressive"&&S(v,"sample_aspect_ratio")=="1:1","Progressive square-pixel video required.");
                Need(new[]{"yuv420p","yuv420p10le","yuv422p","yuv422p10le","yuv444p","yuv444p10le","yuva420p","yuva444p10le"}.Contains(pix),"Source pixel format not admitted by mastering route.");
                Need(S(v,"color_primaries")=="bt709"&&S(v,"color_transfer")=="bt709"&&S(v,"color_space")=="bt709"&&S(v,"color_range")=="tv","Mastering route retains the existing explicit limited-range Rec.709 SDR boundary.");
                string[] fps=S(v,"avg_frame_rate").Split('/');if(fps.Length==2){Int32.TryParse(fps[0],out fpsNum);Int32.TryParse(fps[1],out fpsDen);}
                Need(fpsNum>0&&fpsDen>0,"Invalid video frame rate.");duration=frames*fpsDen/(double)fpsNum;
            }
            bool alpha=Alpha(pix);
            Need(!alpha||(image?(key=="studio-png8"||key=="studio-png16"||key=="studio-webp"):(key=="studio-prores-xq"||key=="studio-ffv1"||key=="studio-seqpng")),"Selected codec cannot retain source transparency.");
            Need(!huge||key=="studio-png8"||key=="studio-png16"||key=="studio-seqpng","32K is PNG only.");
            int w,h,fw,fh;Geometry(key,size,sw,sh,out w,out h,out fw,out fh);
            if(key=="studio-avif"||key=="studio-heic"){w-=w%2;h-=h%2;fw=w;fh=h;Need(w>=2&&h>=2,"HEIC/AVIF requires even dimensions.");}
            if(!image){Need(w%2==0&&h%2==0,"Selected video codec requires even dimensions.");}
            if(huge){w-=w%2;h-=h%2;fw-=fw%2;fh-=fh%2;Need(w>0&&h>0&&fw>0&&fh>0,"Invalid 32K geometry.");}
            if(key=="studio-dnxhd")Need(fpsNum==25*fpsDen,"Pinned DNxHD 90/185 Mb/s presets require 25 fps; other rates are not silently converted.");
            if(!huge)Need((long)w*h<=268000000,"Selected size exceeds FFmpeg frame-size limit.");
            int tw=huge?w/2:w,th=huge?h/2:h,tfw=huge?fw/2:fw,tfh=huge?fh/2:fh;
            string family=GpuFamily(key);GpuEncoders.Encoder encoder=null;
            if(family!=null){
                Toolkit.CheckCancel(cancel);encoder=GpuEncoders.Find(family,0);Toolkit.CheckCancel(cancel);
                Need(encoder!=null,"No working GPU encoder for "+p.Label+". "+GpuEncoders.Requirement(family)+" No CPU fallback.");
                if(log!=null)log("Selected hardware: "+encoder.Name);
            }
            bool vk;string vf=Scale(model,sw,sh,tw,th,tfw,tfh,fpsNum,fpsDen,image,size!="src",out vk);
            if(image&&size=="src"&&(key=="studio-avif"||key=="studio-heic")&&(w!=sw||h!=sh))vf="crop="+w+":"+h;
            if(encoder!=null&&key!="studio-heic"){
                string evf=encoder.Vf;
                if(key=="studio-prores-xq"&&alpha)evf=evf.Replace("format=yuv444p10le","format=yuva444p10le");
                if(key=="studio-ffv1")evf="format="+pix+","+evf;
                if(key=="studio-avif")vf+=(vf==""?"":",")+"format=yuv420p";
                if(!String.IsNullOrEmpty(evf))vf+=(vf==""?"":",")+evf;
            }
            string input=((vk||encoder!=null&&encoder.Vulkan&&key!="studio-heic")?Scaling.VulkanArgs:"")+"-xerror -protocol_whitelist file -f "+demux+" -noautorotate -i "+Fx.Q(path)+" -map 0:v:0";
            string name=Path.GetFileNameWithoutExtension(path)+" (quick "+key.Substring(7)+" "+size+")";
            string dest=Path.Combine(directory,name+(seq?"":"."+p.Ext));
            Need(!File.Exists(dest)&&!Directory.Exists(dest),"Output exists: "+dest);
            string tmp=Path.Combine(directory,".forge-"+Guid.NewGuid().ToString("N")+(seq?"":"."+p.Ext));
            string pre=null;
            try{
                if(seq)Directory.CreateDirectory(tmp);
                if(log!=null)log(p.Label+" / "+size+" / "+model+" → "+w+" × "+h);
                if(huge){
                    bool deep=key=="studio-png16";string raw=deep?(alpha?"rgba64be":"rgb48be"):(alpha?"rgba":"rgb24");
                    string filter=(vf==""?"":vf+",")+"format="+raw;
                    string args="-hide_banner -nostdin -loglevel error "+input+" -an -sn -dn -vf "+Fx.Q(filter)+(image?" -frames:v 1":" -fps_mode passthrough")+" -f rawvideo -pix_fmt "+raw+" pipe:1";
                    string pattern=seq?Path.Combine(tmp.Replace("{","{{").Replace("}","}}"),"frame_{0:000000}.png"):tmp,error;
                    int rc=Huge32K.Run(args,tw,th,alpha?4:3,deep,pattern,seq,frames,null,cancel??(()=>false),out error);
                    Toolkit.CheckCancel(cancel);Need(rc==0,"32K PNG writer failed: "+error);
                    var files=seq?Directory.GetFiles(tmp):new[]{tmp};
                    Need(files.Length==frames,"32K output frame count mismatch.");
                    foreach(string file in files)VerifyPngHeader(file,w,h,deep,alpha);
                }else if(image&&key=="studio-heic"){
                    Need(!alpha,"HEIC requires opaque input.");
                    string source=path;
                    if(vf!=""){
                        pre=Path.Combine(directory,".forge-"+Guid.NewGuid().ToString("N")+".png");
                        Run(input+" -vf "+Fx.Q(vf)+" -frames:v 1 -an -sn -dn -c:v png -pix_fmt rgb24 -f image2 -update 1 "+Fx.Q(pre),1,log,cancel);source=pre;
                    }
                    LocalHeif.Encode(source,tmp,90,0,0,0,0,log,cancel,encoder);
                }else{
                    string args=input+(vf==""?"":" -vf "+Fx.Q(vf))+" -sn -dn -map_chapters -1";
                    if(image)args+=" -frames:v 1 -an "+(key=="studio-avif"?encoder.Args+" -f avif":ImageArgs(e,alpha))+" "+Fx.Q(tmp);
                    else{
                        args+=" -fps_mode passthrough "+(encoder==null?VideoArgs(e,w,h,alpha,pix):encoder.Args+(key=="studio-h265-8"||key=="studio-h265-10"?" -tag:v hvc1":""));
                        if(seq)args+=" -an -start_number 1 -f image2 "+Fx.Q(Path.Combine(tmp.Replace("%","%%"),"frame_%06d."+p.Ext));
                        else args+=(audioCount==0?" -an":" -map 0:a:0 "+CommandBuilder.AudioArgs(p.Audio,0))+
                            " -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709"+(p.Ext=="mp4"?" -movflags +faststart":"")+" "+Fx.Q(tmp);
                    }
                    Run(args,duration,log,cancel);
                    if(seq){
                        var files=Directory.GetFiles(tmp);Need(files.Length==frames,"Image sequence frame count mismatch.");
                        for(int n=1;n<=frames;n++)Need(File.Exists(Path.Combine(tmp,"frame_"+n.ToString("D6",Fx.IC)+"."+p.Ext)),"Missing sequence frame.");
                        string first=Path.Combine(tmp,"frame_000001."+p.Ext);
                        var still=LocalQuickConvert.ImageProbe(first,p.Ext=="png"?"png_pipe":"jpeg_pipe",268000000);
                        Need(still.Width==w&&still.Height==h&&still.Codec==e.Expected&&(!alpha||still.Alpha),"Sequence output verification failed.");
                    }else if(image){
                        var still=LocalQuickConvert.ImageProbe(tmp,p.Ext=="png"?"png_pipe":p.Ext=="jpg"?"jpeg_pipe":p.Ext=="webp"?"webp_pipe":"mov",268000000);
                        Need(still.Width==w&&still.Height==h&&still.Codec==e.Expected&&(!alpha||still.Alpha),"Still output verification failed.");
                        if(key=="studio-png8"||key=="studio-png16")VerifyPngHeader(tmp,w,h,key=="studio-png16",alpha);
                    }else{
                        var inv=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -count_frames -show_streams -of json "+Fx.Q(tmp),600000));
                        var ss=ListAt(inv,"streams");Need(ss!=null&&ss.Count==1+audioCount&&ss.Count(x=>S(x,"codec_type")=="video")==1,"Output stream inventory mismatch.");
                        var v=ss.Single(x=>S(x,"codec_type")=="video");
                        Need(S(v,"codec_name")==e.Expected&&N(v,"width")==w&&N(v,"height")==h&&(model=="fsr3"?N(v,"nb_read_frames")>frames:N(v,"nb_read_frames")==frames),"Output codec, dimensions or frame count mismatch.");
                        if(key=="studio-prores-xq")Need(S(v,"profile")=="XQ"&&(!alpha||Alpha(S(v,"pix_fmt"))),"ProRes XQ profile or alpha mismatch.");
                        else if(key=="studio-ffv1")Need(S(v,"pix_fmt")==pix,"FFV1 source pixel format not retained.");
                        else if(e.Pixel!=null)Need(S(v,"pix_fmt")==e.Pixel||key=="studio-h264-8"&&encoder!=null&&encoder.Args.Contains("-pix_fmt yuv444p")&&S(v,"pix_fmt")=="yuv444p","Selected output pixel format was not retained: "+S(v,"pix_fmt"));
                        if(audioCount>0){var a=ss.Single(x=>S(x,"codec_type")=="audio");Need(S(a,"codec_name")==(p.Audio=="pcm24"?"pcm_s24le":p.Audio),"Audio codec mismatch.");}
                    }
                }
                Toolkit.CheckCancel(cancel);stamp.Refresh();Need(stamp.Exists&&stamp.Length==length&&stamp.LastWriteTimeUtc==write,"Source changed during mastering.");
                LocalQuickConvert.LocalDirectory(directory,false);
                if(seq)Directory.Move(tmp,dest);else File.Move(tmp,dest);
                return dest;
            }finally{
                if(pre!=null&&File.Exists(pre))File.Delete(pre);
                if(seq){if(Directory.Exists(tmp))Directory.Delete(tmp,true);}else if(File.Exists(tmp))File.Delete(tmp);
            }
        }
    }

    // A small selector reusing the existing Lite dark controls. No conversion starts here.
    public sealed class QuickStudioSizeForm:Form
    {
        readonly DarkCombo sizes,models;
        public string SizeKey{get{return ((QuickStudio.SizeChoice)sizes.SelectedItem).Key;}}
        public string ModelKey{get{return (string)models.SelectedItem;}}
        public QuickStudioSizeForm(string preset){
            Text="Mastering resolution";StartPosition=FormStartPosition.CenterParent;BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9.5f);
            ClientSize=new Size(Theme.S(450),Theme.S(174));FormBorderStyle=FormBorderStyle.FixedDialog;MinimizeBox=false;MaximizeBox=false;
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(Theme.S(12)),ColumnCount=2,RowCount=4};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Theme.S(100)));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<3;i++)layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(32)));
            sizes=new DarkCombo{Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};
            models=new DarkCombo{Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};
            layout.Controls.Add(new Label{Text="Resolution",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,0);layout.Controls.Add(sizes,1,0);
            layout.Controls.Add(new Label{Text="Scaler",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,1);layout.Controls.Add(models,1,1);
            var hint=new Label{Text="Video fits the selected frame; still images keep their aspect ratio. No encoder fallback.",Dock=DockStyle.Fill,ForeColor=Theme.Muted};layout.Controls.Add(hint,0,2);layout.SetColumnSpan(hint,2);
            sizes.SelectedIndexChanged+=(s,e)=>{models.Items.Clear();models.Items.AddRange(QuickStudio.ScalersFor(preset,SizeKey));models.SelectedIndex=SizeKey=="src"?0:Math.Max(0,Array.IndexOf(QuickStudio.ScalersFor(preset,SizeKey),"fsr"));models.Enabled=SizeKey!="src";};
            sizes.Items.AddRange(QuickStudio.SizesFor(preset));sizes.SelectedIndex=0;
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
            var ok=new FlatBtn("Continue"){Width=Theme.S(105),Height=Theme.S(30),Primary=true};ok.Click+=(s,e)=>{DialogResult=DialogResult.OK;Close();};
            var cancel=new FlatBtn("Cancel"){Width=Theme.S(95),Height=Theme.S(30)};cancel.Click+=(s,e)=>{DialogResult=DialogResult.Cancel;Close();};
            buttons.Controls.Add(ok);buttons.Controls.Add(cancel);layout.Controls.Add(buttons,0,3);layout.SetColumnSpan(buttons,2);Controls.Add(layout);
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);}
    }
}
