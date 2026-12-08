using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    // Constant-offset multicam delivery: audio is trimmed at sample precision;
    // pictures at the nearest decoded frame. No claim of subframe video sync.
    public static class MulticamDelivery
    {
        sealed class CameraPlan { public int W,H,Frames,Channels,StartFrame; public long Samples,StartSample; public double Offset,Residual; }
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        static object Get(object x,string k){var d=x as Dictionary<string,object>;object v;return d!=null&&d.TryGetValue(k,out v)?v:null;}
        static string S(object x,string k){return MiniJson.Str(x,k)??"";}
        static List<object> Items(object x,string k){return Get(x,k) as List<object>??new List<object>();}
        static int N(object x,string k){return (int)MiniJson.Num(x,k,0);}
        static string Num(double d){return d.ToString("0.000000",Fx.IC);}
        static object Probe(string p){return MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f matroska -show_streams -show_chapters -of json "+Fx.Q(p)));}
        static void Run(TCtx c,string args,double dur){
            Toolkit.CheckCancel(c.Cancel);string err;
            int rc=c.Ff("-xerror -protocol_whitelist file "+args,dur,out err);
            Toolkit.CheckCancel(c.Cancel);Need(rc==0,"Multicam render failed: "+err);
        }
        internal static long AudioSamples(string path,int channels,Func<bool> cancel,int track=0){
            var psi=new ProcessStartInfo(Runner.FFprobe,"-v error -protocol_whitelist file -f matroska -select_streams a:"+track.ToString(Fx.IC)+" -show_frames -show_entries frame=best_effort_timestamp_time,nb_samples,channels,sample_fmt -of compact=p=0:nk=0 "+Fx.Q(path)){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            long total=0;
            using(var p=Process.Start(psi)){
                var err=p.StandardError.ReadToEndAsync();
                try{
                    while(true){
                        var t=p.StandardOutput.ReadLineAsync();while(!t.Wait(200))Toolkit.CheckCancel(cancel);
                        Toolkit.CheckCancel(cancel);string line=t.Result;if(line==null)break;
                        var d=new Dictionary<string,string>();foreach(string part in line.Split('|')){int i=part.IndexOf('=');if(i>0)d[part.Substring(0,i)]=part.Substring(i+1);}
                        string pts,count,ch,fmt;int n=0;
                        Need(d.TryGetValue("best_effort_timestamp_time",out pts)&&Math.Abs(Fx.D(pts)-total/48000.0)<=0.0015,"Audio timestamps are discontinuous or nonzero.");
                        Need(d.TryGetValue("nb_samples",out count)&&int.TryParse(count,out n)&&n>0,"Missing audio sample count.");
                        Need(d.TryGetValue("channels",out ch)&&ch==channels.ToString(Fx.IC)&&d.TryGetValue("sample_fmt",out fmt)&&(fmt=="s16"||fmt=="s16p"),"Audio sample format changed.");
                        total+=n;Need(total<=86400L*48000,"Audio exceeds delivery limit.");
                    }
                    while(!p.WaitForExit(200))Toolkit.CheckCancel(cancel);
                    Need(p.ExitCode==0&&string.IsNullOrWhiteSpace(err.Result)&&total>0,"Audio frame scan failed: "+err.Result);
                }finally{if(!p.HasExited)try{p.Kill();p.WaitForExit(5000);}catch{}}
            }
            return total;
        }
        static CameraPlan Inspect(string p,int fps,Func<bool> cancel){
            var st=Items(Probe(p),"streams");Need(st.Count==2&&S(st[0],"codec_type")=="video"&&S(st[1],"codec_type")=="audio","Delivery requires exactly one video and one audio track per camera.");
            var v=st[0];var a=st[1];int w=N(v,"width"),h=N(v,"height"),ch=N(a,"channels");
            Need(w>0&&h>0&&w%2==0&&h%2==0&&(long)w*h<=33554432&&S(v,"pix_fmt")=="yuv420p"&&S(v,"field_order")=="progressive"&&S(v,"sample_aspect_ratio")=="1:1","Delivery requires progressive square-pixel SDR 8-bit 4:2:0.");
            Need(S(v,"color_range")=="tv"&&S(v,"color_space")=="bt709"&&S(v,"color_primaries")=="bt709"&&S(v,"color_transfer")=="bt709"&&Items(v,"side_data_list").Count==0,"Delivery requires tagged limited-range Rec.709 without stream side data.");
            Need((S(a,"codec_name")=="pcm_s16le"||S(a,"codec_name")=="flac")&&S(a,"sample_fmt")=="s16"&&S(a,"sample_rate")=="48000"&&(ch==1||ch==2),"Delivery requires 48 kHz mono/stereo PCM16 or FLAC16 audio.");
            var times=ProfessionalSequence.Scan("-f matroska -i "+Fx.Q(p),w,h,"yuv420p",true,cancel);
            for(int i=0;i<times.Count;i++)Need(Math.Abs(Fx.D(times[i])-i/(double)fps)<=0.0015,"Delivery requires the same zero-based integer CFR on every camera.");
            return new CameraPlan{W=w,H=h,Frames=times.Count,Channels=ch,Samples=AudioSamples(p,ch,cancel)};
        }
        static void CheckCopy(string path,CameraPlan plan,int fps,int frames,Func<bool> cancel){
            var st=Items(Probe(path),"streams");
            Need(st.Count==2&&S(st[0],"codec_name")=="ffv1"&&S(st[1],"codec_name")=="flac"&&S(st[1],"sample_rate")=="48000","Aligned copy codec/track mismatch.");
            var p=Inspect(path,fps,cancel);
            Need(p.W==plan.W&&p.H==plan.H&&p.Channels==plan.Channels&&p.Frames==frames&&p.Samples==(long)frames*48000/fps,"Aligned copy geometry, frame or sample count mismatch.");
        }
        public static string Export(TCtx c,List<AudioSync.Match> matches,string csv,Action checkSources){
            int fps=0;
            var plans=new List<CameraPlan>();
            double latest=matches.Max(x=>x.Offset);
            int frames=int.MaxValue;
            for(int i=0;i<c.Files.Count;i++){
                var j=Fx.Info(c.Files[i]);
                Need(j.Probed&&j.FpsDen>0&&j.FpsNum%j.FpsDen==0,"Delivery requires integer CFR.");
                int f=j.FpsNum/j.FpsDen;
                Need(new[]{24,25,30,50,60}.Contains(f)&&(fps==0||fps==f),"Delivery requires identical 24/25/30/50/60 fps.");
                fps=f;
                var p=Inspect(c.Files[i],fps,c.Cancel);p.Offset=latest-matches[i].Offset;
                p.StartFrame=(int)Math.Round(p.Offset*fps,MidpointRounding.AwayFromZero);
                p.StartSample=(long)Math.Round(p.Offset*48000,MidpointRounding.AwayFromZero);
                p.Residual=p.StartFrame/(double)fps-p.StartSample/48000.0;
                long availableAudio=p.Samples-p.StartSample;
                Need(availableAudio>0&&p.Frames>p.StartFrame,"Cameras have no common interval.");
                frames=Math.Min(frames,Math.Min(p.Frames-p.StartFrame,(int)(availableAudio*fps/48000)));
                plans.Add(p);
            }
            Need(frames>=2,"Common interval is shorter than two frames.");
            long samples=(long)frames*48000/fps;
            bool copies=c.B("copies"),mosaic=c.B("mosaic"),timeline=c.B("timeline");
            Need(!timeline||copies,"Timeline requires retained aligned copies.");
            Need(!timeline||(plans[0].W<=4096&&plans[0].H<=4096&&(long)plans[0].W*plans[0].H<=16777216),"Reference camera exceeds the timeline canvas limit.");
            // Bound temporary storage even for mosaic-only output.
            long estimate=0;foreach(var p in plans)estimate=checked(estimate+(long)p.W*p.H*2*frames+samples*p.Channels*2+1048576);
            string dest=Fx.OutPath(c.Files[0],"multicam","");
            Need(new DriveInfo(Path.GetPathRoot(dest)).AvailableFreeSpace>estimate,"Insufficient free space for lossless aligned copies.");
            string tmp=Path.Combine(Path.GetDirectoryName(dest),".forge-multicam-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try{
                var files=new List<string>();var timing=new StringBuilder("camera,source_cut_s,video_start_frame,audio_start_sample,video_residual_ms,frames,audio_samples\n");
                for(int i=0;i<plans.Count;i++){
                    var p=plans[i];string o=Path.Combine(tmp,"camera-"+(i+1).ToString("00")+".mkv");
                    string vf="trim=start_frame="+p.StartFrame+":end_frame="+(p.StartFrame+frames)+",setpts=PTS-STARTPTS,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709";
                    string af="atrim=start_sample="+p.StartSample+":end_sample="+(p.StartSample+samples)+",asetpts=PTS-STARTPTS";
                    c.Log("Camera "+(i+1)+": video frame "+p.StartFrame+", audio sample "+p.StartSample+", video residual "+Num(p.Residual*1000)+" ms.");
                    Run(c,"-f matroska -i "+Fx.Q(c.Files[i])+" -map 0:v:0 -map 0:a:0 -vf "+Fx.Q(vf)+" -af "+Fx.Q(af)+" -c:v ffv1 -pix_fmt yuv420p -fps_mode passthrough -c:a flac -sample_fmt s16 -map_metadata -1 -map_chapters -1 "+Fx.Q(o),frames/(double)fps);
                    CheckCopy(o,p,fps,frames,c.Cancel);files.Add(o);
                    timing.Append((i+1)+","+Num(p.Offset)+","+p.StartFrame+","+p.StartSample+","+Num(p.Residual*1000)+","+frames+","+samples+"\n");
                }
                if(mosaic){
                    int count=Math.Min(frames,60*fps),cols=plans.Count<=4?2:3,rows=(plans.Count+cols-1)/cols;
                    var args=new StringBuilder();var graph=new StringBuilder();var layout=new List<string>();
                    for(int i=0;i<files.Count;i++){
                        args.Append("-f matroska -i "+Fx.Q(files[i])+" ");
                        graph.Append("["+i+":v:0]trim=end_frame="+count+",setpts=PTS-STARTPTS,scale=640:360:force_original_aspect_ratio=decrease:force_divisible_by=2,pad=640:360:(ow-iw)/2:(oh-ih)/2,setsar=1[v"+i+"];");
                        layout.Add((i%cols*640)+"_"+(i/cols*360));
                    }
                    for(int i=0;i<files.Count;i++)graph.Append("[v"+i+"]");
                    graph.Append("xstack=inputs="+files.Count+":layout="+string.Join("|",layout.ToArray())+":fill=black,pad="+(cols*640)+":"+(rows*360)+":0:0,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709[out];[0:a:0]atrim=end_sample="+((long)count*48000/fps)+",asetpts=PTS-STARTPTS[a]");
                    string o=Path.Combine(tmp,"multiview.mkv");
                    Run(c,args+"-filter_complex "+Fx.Q(graph.ToString())+" -map \"[out]\" -map \"[a]\" -c:v libx264 -preset veryfast -crf 22 -pix_fmt yuv420p -fps_mode passthrough -c:a flac -sample_fmt s16 -map_metadata -1 -map_chapters -1 "+Fx.Q(o),count/(double)fps);
                    var st=Items(Probe(o),"streams");
                    Need(st.Count==2&&S(st[0],"codec_name")=="h264"&&S(st[1],"codec_name")=="flac","Multiview stream mismatch.");
                    // Frame scan validates the decoded grid and native frame timeline.
                    var times=ProfessionalSequence.Scan("-f matroska -i "+Fx.Q(o),cols*640,rows*360,"yuv420p",true,c.Cancel);
                    Need(times.Count==count,"Multiview frame count mismatch.");
                    for(int i=0;i<count;i++)Need(Math.Abs(Fx.D(times[i])-i/(double)fps)<=0.0015,"Multiview timestamp mismatch.");
                    Need(AudioSamples(o,plans[0].Channels,c.Cancel)==(long)count*48000/fps,"Multiview audio sample count mismatch.");
                }
                if(timeline){
                    var project=MulticamTimeline.Create(files,plans[0].W,plans[0].H,fps,frames);
                    File.WriteAllText(Path.Combine(tmp,"aligned.forgetimeline"),MulticamTimeline.ForPublishedDirectory(project,dest),new UTF8Encoding(false));
                }
                if(!copies)foreach(string f in files)File.Delete(f);
                File.WriteAllText(Path.Combine(tmp,"offsets.csv"),csv,new UTF8Encoding(true));
                File.WriteAllText(Path.Combine(tmp,"delivery.csv"),timing.ToString(),new UTF8Encoding(true));
                checkSources();Toolkit.CheckCancel(c.Cancel);Directory.Move(tmp,dest);
                foreach(string f in Directory.GetFiles(dest).OrderBy(x=>x))c.Outputs.Add(f);
                c.Progress(1);return Path.Combine(dest,"delivery.csv");
            }finally{try{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}catch{}}
        }
    }
}
