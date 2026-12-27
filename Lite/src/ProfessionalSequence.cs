using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    // Explicit display-referred Rec.709 signal -> linear RGB. No log DPX,
    // ACES or scene-referred exposure reconstruction is implied.
    public static class ProfessionalSequence
    {
        const int MaxFrames=18000;
        static void Need(bool condition,string why){if(!condition)throw new InvalidOperationException(why);}
        static string S(object x,string k){return MiniJson.Str(x,k)??"";}
        static Dictionary<string,string> Fields(string line){
            var d=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(string part in line.Split('|')){int i=part.IndexOf('=');if(i>0)d[part.Substring(0,i)]=part.Substring(i+1);}
            return d;
        }
        static string Get(Dictionary<string,string> d,string k){string v;return d.TryGetValue(k,out v)?v:"";}
        static bool Compatible(string actual,string expected){return actual==expected||actual==""||actual=="unknown"||actual=="unspecified";}
        internal static List<string> Scan(string args,int w,int h,string pix,bool source,Func<bool> cancel){
            var timestamps=new List<string>();
            ScanFrames(args,w,h,pix,source,MaxFrames,(time,index)=>timestamps.Add(time),cancel);
            return timestamps;
        }
        // The same decoded geometry/color validation, without storing a frame
        // timestamp array or inheriting the image-sequence export size limit.
        internal static int CountCfr(string args,int w,int h,string pix,int fps,Func<bool> cancel){
            Need(new[]{24,25,30,50,60}.Contains(fps),"Unsupported CFR.");
            return ScanFrames(args,w,h,pix,true,2000000,(time,index)=>Need(Math.Abs(Fx.D(time)-index/(double)fps)<=0.0015,"Nonzero, VFR or discontinuous video timestamp."),cancel);
        }
        internal static int VerifyTimeline(string args,int w,int h,string pix,int fps,IList<int> expected,Func<bool> cancel){
            return ScanFrames(args,w,h,pix,true,2000000,(time,index)=>Need(index<expected.Count&&Math.Abs(Fx.D(time)-expected[index]/(double)fps)<=0.0015,"Output decoded presentation timestamp mismatch."),cancel);
        }
        static int ScanFrames(string args,int w,int h,string pix,bool source,int maximum,Action<string,int> accept,Func<bool> cancel){
            int count=0;decimal prev=0;
            var psi=new ProcessStartInfo(Runner.FFprobe,"-v error -protocol_whitelist file "+args+" -select_streams v:0 -show_frames -show_entries frame=best_effort_timestamp_time,width,height,pix_fmt,interlaced_frame,color_range,color_space,color_primaries,color_transfer:frame_side_data=side_data_type -of compact=p=1:nk=0"){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var p=Process.Start(psi)){
                var err=p.StandardError.ReadToEndAsync();
                try{
                    while(true){
                        var task=p.StandardOutput.ReadLineAsync();while(!task.Wait(200))Toolkit.CheckCancel(cancel);
                        string line=task.Result;if(line==null)break;Toolkit.CheckCancel(cancel);
                        if(source)Need(line.IndexOf("Dolby Vision",StringComparison.OrdinalIgnoreCase)<0&&line.IndexOf("DOVI",StringComparison.OrdinalIgnoreCase)<0&&line.IndexOf("HDR10+",StringComparison.OrdinalIgnoreCase)<0&&line.IndexOf("Mastering display",StringComparison.OrdinalIgnoreCase)<0&&line.IndexOf("Content light level",StringComparison.OrdinalIgnoreCase)<0,"HDR metadata is not supported on this SDR sequence route.");
                        if(!line.StartsWith("frame|",StringComparison.Ordinal))continue;
                        var f=Fields(line);
                        Need(Get(f,"width")==w.ToString(Fx.IC)&&Get(f,"height")==h.ToString(Fx.IC)&&pix.Split('|').Contains(Get(f,"pix_fmt"))&&Get(f,"interlaced_frame")=="0","Frame geometry, pixel format or field order changed: "+line+" (expected "+pix+").");
                        if(source)Need(Compatible(Get(f,"color_range"),"tv")&&Compatible(Get(f,"color_space"),"bt709")&&Compatible(Get(f,"color_primaries"),"bt709")&&Compatible(Get(f,"color_transfer"),"bt709"),"Source frame colour tags conflict with Rec.709.");
                        string t=Get(f,"best_effort_timestamp_time");decimal seconds;
                        Need(decimal.TryParse(t,NumberStyles.Float,Fx.IC,out seconds)&&(count==0||seconds>prev),"Frame timestamps missing or not increasing.");
                        prev=seconds;Need(count<maximum,"Decoded frame limit exceeded: "+maximum);accept(t,count);count++;
                    }
                    while(!p.WaitForExit(200))Toolkit.CheckCancel(cancel);
                    Need(p.ExitCode==0&&string.IsNullOrWhiteSpace(err.Result)&&count>0,"Frame scan failed: "+err.Result);
                }finally{if(!p.HasExited){try{p.Kill();p.WaitForExit(5000);}catch{}}}
            }
            return count;
        }
        public static string Export(TCtx c,string path){
            Toolkit.CheckCancel(c.Cancel);
            path=AdvancedRecovery.RequireLocalResource(Path.GetFullPath(path));
            Need(File.Exists(path),"Local video required.");
            int kind=c.I("format");Need(kind>=0&&kind<=5,"Unknown sequence format.");
            double start=c.N("start"),duration=c.N("dur");
            int first=c.V.ContainsKey("first")?(int)c.N("first"):1;
            Need(start>=0&&duration>=0&&first>=0&&first<=10000000,"Invalid sequence range or numbering.");
            var inputInfo=new FileInfo(path);long size=inputInfo.Length;DateTime stamp=inputInfo.LastWriteTimeUtc;
            var inventory=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -select_streams v -show_streams -of json "+Fx.Q(path)));
            var root=inventory as Dictionary<string,object>;object value;
            var streams=root!=null&&root.TryGetValue("streams",out value)?value as List<object>:null;
            Need(streams!=null&&streams.Count==1,"Exactly one video stream is required.");
            var v=streams[0];
            string pix=S(v,"pix_fmt");int w=(int)MiniJson.Num(v,"width",0),h=(int)MiniJson.Num(v,"height",0);
            Need((pix=="yuv420p"||pix=="yuv420p10le")&&w>0&&h>0&&(long)w*h<=33554432&&S(v,"field_order")=="progressive"&&S(v,"sample_aspect_ratio")=="1:1","Progressive square-pixel 8/10-bit 4:2:0 video required.");
            Need(S(v,"color_range")=="tv"&&S(v,"color_space")=="bt709"&&S(v,"color_primaries")=="bt709"&&S(v,"color_transfer")=="bt709","Explicit limited-range Rec.709 matrix, primaries and transfer tags required. Found range="+S(v,"color_range")+", matrix="+S(v,"color_space")+", primaries="+S(v,"color_primaries")+", transfer="+S(v,"color_transfer")+".");
            var stream=v as Dictionary<string,object>;
            Need(stream!=null&&!stream.ContainsKey("side_data_list"),"Video stream side data (rotation or HDR, for example) is not supported.");
            c.Log("Scanning source frame order and timestamps…");
            var all=Scan("-i "+Fx.Q(path),w,h,pix,true,c.Cancel);
            double origin=Fx.D(all[0]);
            int begin=all.FindIndex(t=>Fx.D(t)-origin>=start-0.0000005);
            Need(begin>=0,"Start lies beyond the source.");
            int end=duration==0?all.Count:all.FindIndex(begin,t=>Fx.D(t)-origin>=start+duration-0.0000005);
            if(end<0)end=all.Count;
            Need(end>begin,"Selected interval contains no frames.");
            var timestamps=all.GetRange(begin,end-begin);
            string[] exts={".dpx",".exr",".exr",".dpx",".tif",".png"};
            string[] pixels={"gbrp10le","gbrpf32le","gbrpf32le","rgb48le","rgb48le","rgb48be"};
            string[] names={"DPX RGB 10-bit linear","OpenEXR RGB float32 ZIP16","OpenEXR RGB half ZIP1","DPX RGB 16-bit","TIFF RGB 16-bit","PNG RGB 16-bit"};
            string ext=exts[kind],outPix=pixels[kind];
            bool linear=kind<=2;
            string dest=Fx.OutPath(path,names[kind],"");
            long required=checked((long)timestamps.Count*((long)w*h*(kind==0?4:kind<=2?16:8)+65536));
            var drive=new DriveInfo(Path.GetPathRoot(dest));Need(drive.AvailableFreeSpace>required,"Insufficient free space for conservative sequence size estimate.");
            string tmp=Path.Combine(Path.GetDirectoryName(dest),".forge-sequence-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try{
                string pattern=Path.Combine(tmp.Replace("%","%%"),"frame_%06d"+ext);
                string filter=(begin==0&&end==all.Count?"":"trim=start_frame="+begin+":end_frame="+end+",setpts=PTS-STARTPTS,")+
                    (linear?"zscale=matrixin=709:primariesin=709:transferin=709:rangein=limited:matrix=gbr:primaries=709:transfer=linear:range=full,format=":"scale=in_color_matrix=bt709:in_range=tv:out_range=pc:flags=accurate_rnd,format=")+outPix;
                string encoder=new[]{"-c:v dpx -pix_fmt gbrp10le","-c:v exr -pix_fmt gbrpf32le -format float -compression zip16","-c:v exr -pix_fmt gbrpf32le -format half -compression zip1","-c:v dpx -pix_fmt rgb48le","-c:v tiff -pix_fmt rgb48le -compression_algo deflate","-c:v png -pix_fmt rgb48be"}[kind];
                string args="-xerror -protocol_whitelist file -noautorotate -i "+Fx.Q(path)+" -map 0:v:0 -an -sn -dn -vf "+Fx.Q(filter)+" -fps_mode passthrough "+encoder+" -color_trc "+(linear?"linear":"bt709")+" -color_primaries bt709 -colorspace rgb -color_range pc -start_number "+first+" -f image2 "+Fx.Q(pattern);
                c.Log("Exporting "+timestamps.Count+" frames to "+names[kind]+"…");
                string error;int code=c.Ff(args,0,out error);Toolkit.CheckCancel(c.Cancel);Need(code==0,"Sequence export failed: "+error);
                var files=Directory.GetFiles(tmp);Need(files.Length==timestamps.Count,"Output frame count differs from decoded source.");
                for(int i=0;i<timestamps.Count;i++){
                    Toolkit.CheckCancel(c.Cancel);
                    var p=Path.Combine(tmp,"frame_"+(i+first).ToString("D6",Fx.IC)+ext);
                    Need(File.Exists(p)&&new FileInfo(p).Length>0,"Missing or empty sequence frame: "+p);
                }
                c.Log("Decoding the complete exported sequence for verification…");
                var verified=Scan("-f image2 -framerate 25 -start_number "+first+" -i "+Fx.Q(pattern),w,h,kind==2?"gbrpf16le|gbrpf32le":outPix,false,c.Cancel);
                Need(verified.Count==timestamps.Count,"Decoded output frame count mismatch.");
                var frames=new List<object>();
                for(int i=0;i<timestamps.Count;i++)frames.Add(new Dictionary<string,object>{{"frame",i+first},{"file","frame_"+(i+first).ToString("D6",Fx.IC)+ext},{"source_pts_seconds",timestamps[i]}});
                var manifest=new Dictionary<string,object>{{"schema",1},{"source",Path.GetFileName(path)},{"source_pix_fmt",pix},{"source_signal","limited-range BT.709"},{"output_signal",linear?"full-range linear RGB, Rec.709 primaries":"full-range RGB, Rec.709 transfer and primaries"},{"format",names[kind]},{"width",w},{"height",h},{"audio","not exported"},{"note",(linear?"Display-referred inverse BT.709 OETF; not scene-referred ACES or log DPX. ":"Rec.709 transfer retained. ")+"Source decoded presentation timestamps are decimal seconds; image files do not contain the original timeline."},{"frames",frames}};
                File.WriteAllText(Path.Combine(tmp,"sequence.json"),MiniJson.Write(manifest,true),new UTF8Encoding(false));
                inputInfo.Refresh();Need(inputInfo.Length==size&&inputInfo.LastWriteTimeUtc==stamp,"Source changed during export.");
                Toolkit.CheckCancel(c.Cancel);Directory.Move(tmp,dest);c.Progress(1);
                return Path.Combine(dest,"sequence.json");
            }finally{try{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}catch{}}
        }
    }
}
