using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    // Lite implementation of the upstream scene split / EDL functions, reusing the
    // migrated scdet detector, preserving the verified FFV1 route.
    public static class SceneDelivery
    {
        public sealed class Plan
        {
            public int Fps, Count;
            public List<int> Cuts = new List<int>();
            public bool Audio;
        }
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        static object Get(object o,string k){var d=o as Dictionary<string,object>;object x;return d!=null&&d.TryGetValue(k,out x)?x:null;}
        static string S(object o,string k){return MiniJson.Str(o,k)??"";}
        static List<object> Items(object o,string k){return Get(o,k) as List<object>??new List<object>();}
        static int Frames(string path,int fps,Func<bool> cancel)
        {
            int n=0; var psi=new ProcessStartInfo(Runner.FFprobe,"-v error -select_streams v:0 -show_frames -show_entries frame=best_effort_timestamp_time -of compact=p=0:nk=0 "+Fx.Q(path)){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var p=Process.Start(psi)){
                var err=p.StandardError.ReadToEndAsync();
                try{
                    for(;;){
                        var t=p.StandardOutput.ReadLineAsync();while(!t.Wait(200))Toolkit.CheckCancel(cancel);
                        Toolkit.CheckCancel(cancel);string line=t.Result;if(line==null)break;
                        var m=Regex.Match(line,@"(?:^|\|)best_effort_timestamp_time=([^|]+)");
                        if(!m.Success){if(string.IsNullOrWhiteSpace(line)||line.StartsWith("side_data"))continue;throw new InvalidOperationException("Decoded frame has no timestamp.");}
                        double pts=Fx.D(m.Groups[1].Value);
                        Need(Math.Abs(pts-(double)n/fps)<=0.0015,"Nonzero start, variable frame rate or discontinuous timestamps; frame-accurate route refused.");
                        n++;Need(n<=2000000,"Too many frames for this route.");
                    }
                    while(!p.WaitForExit(200))Toolkit.CheckCancel(cancel);
                    Need(err.Wait(5000)&&p.ExitCode==0&&string.IsNullOrWhiteSpace(err.Result)&&n>0,"Frame timestamp scan failed.");
                    return n;
                }finally{if(!p.HasExited)try{p.Kill();p.WaitForExit(5000);}catch{}}
            }
        }
        public static Plan Analyse(TCtx c,string path,bool split){return Analyse(c,path,split,null);}
        static Plan Analyse(TCtx c,string path,bool split,List<KeyValuePair<double,double>> scenes)
        {
            Toolkit.CheckCancel(c.Cancel);
            Need(File.Exists(path),"Missing source.");
            var j=Fx.Info(path);
            Need(j.Probed&&j.HasVideo&&!j.IsHdr&&!j.Is10Bit&&!j.IsInterlaced&&j.PixFmt=="yuv420p","Only progressive SDR 8-bit yuv420p sources are enabled.");
            Need(j.FpsDen>0&&j.FpsNum%j.FpsDen==0,"Only integer non-drop frame rates are enabled.");
            int fps=j.FpsNum/j.FpsDen;
            Need(fps==24||fps==25||fps==30,"Only 24, 25 and 30 fps non-drop EDL and split are enabled.");
            var p=new Plan{Fps=fps,Count=Frames(path,fps,c.Cancel)};
            Need(p.Count/(double)fps<23*3600,"Source exceeds the EDL timecode range.");
            if(split){
                var root=MiniJson.Parse(Toolkit.Inventory(path));var streams=Items(root,"streams");
                var v=streams.Where(x=>S(x,"codec_type")=="video").ToList();var a=streams.Where(x=>S(x,"codec_type")=="audio").ToList();
                Need(v.Count==1&&a.Count<=1&&streams.Count==v.Count+a.Count&&Items(root,"chapters").Count==0,"Split requires one video, optional single PCM16 audio, no chapters or additional streams.");
                if(a.Count==1){
                    Need(S(a[0],"codec_name")=="pcm_s16le"&&S(a[0],"sample_rate")=="48000"&&MiniJson.Num(a[0],"channels",0)>=1&&MiniJson.Num(a[0],"channels",0)<=2&&Math.Abs(MiniJson.Num(a[0],"start_time",double.NaN))<=0.001,"Split audio must be zero-based 48 kHz mono/stereo PCM16.");
                    p.Audio=true;
                }
            }
            double threshold=c.N("thr"),gap=c.N("gap");
            Need(threshold>=1&&threshold<=60&&gap>=0.1&&gap<=600,"Invalid scene detection parameters.");
            p.Cuts.Add(0);
            foreach(var x in scenes??Toolkit.Scenes(path,threshold,gap,c.Cancel,v=>c.Progress(v*0.3))){
                int f=(int)Math.Round(x.Key*fps);
                Need(Math.Abs(x.Key-(double)f/fps)<=0.0015,"Scene time not on a verified frame boundary.");
                if(f>p.Cuts.Last()&&f<p.Count)p.Cuts.Add(f);
            }
            p.Cuts.Add(p.Count);
            Need(p.Cuts.Count<=1000,"Too many scenes (maximum 999); increase minimum interval.");
            c.Log((p.Cuts.Count-1)+" scenes; verified "+p.Count+" CFR frames at "+fps+" fps.");
            return p;
        }
        static string TC(int frames,int fps)
        {
            return (frames/(fps*3600)).ToString("00")+":"+((frames/(fps*60))%60).ToString("00")+":"+((frames/fps)%60).ToString("00")+":"+(frames%fps).ToString("00");
        }
        public static string Edl(TCtx c,string path){return Edl(c,path,null);}
        public static string Edl(TCtx c,string path,List<KeyValuePair<double,double>> scenes)
        {
            var p=Analyse(c,path,false,scenes);var b=new StringBuilder("TITLE: FORGE SCENES\nFCM: NON-DROP FRAME\n\n");
            for(int i=0;i<p.Cuts.Count-1;i++){
                int a=p.Cuts[i],z=p.Cuts[i+1],offset=3600*p.Fps;
                b.Append((i+1).ToString("000")+"  AX       V     C        "+TC(a,p.Fps)+" "+TC(z,p.Fps)+" "+TC(a+offset,p.Fps)+" "+TC(z+offset,p.Fps)+"\n");
                b.Append("* FROM CLIP NAME: "+Path.GetFileName(path).Replace('\r',' ').Replace('\n',' ')+"\n\n");
            }
            string output=Fx.OutPath(path,"scenes",".edl");
            Toolkit.CheckCancel(c.Cancel);
            string temp=Path.Combine(Path.GetDirectoryName(output),".forge-"+Guid.NewGuid().ToString("N")+".edl");
            try{File.WriteAllText(temp,b.ToString(),new UTF8Encoding(false));Toolkit.CheckCancel(c.Cancel);File.Move(temp,output);c.Progress(1);return output;}
            finally{try{File.Delete(temp);}catch{}}
        }
        // Upstream 4.1 segment muxer routes; copy cuts at the next keyframe,
        // while forced H.264 keyframes make re-encoded cuts frame-accurate.
        public static string SplitByMode(TCtx c,string path)
        {
            int mode=c.I("mode");
            if(mode==2)return Split(c,path);
            Need(mode==0||mode==1,"Unknown scene splitting mode.");
            Toolkit.CheckCancel(c.Cancel);
            path=AdvancedRecovery.RequireLocalResource(path);
            var j=Fx.Info(path);
            Need(j.Probed&&j.HasVideo&&j.Duration>0,"Readable video and duration required.");
            if(mode==1)Need(!j.IsHdr&&!j.Is10Bit&&!j.IsInterlaced&&j.PixFmt=="yuv420p","H.264 scene split supports progressive SDR 8-bit yuv420p.");
            var inventory=MiniJson.Parse(Toolkit.Inventory(path));var streams=Items(inventory,"streams");
            Need(streams.Count(x=>S(x,"codec_type")=="video")==1&&streams.All(x=>S(x,"codec_type")=="video"||S(x,"codec_type")=="audio")&&Items(inventory,"chapters").Count==0,"Scene segmentation requires one video, optional audio and no additional streams or chapters.");
            double thr=c.N("thr"),gap=c.N("gap");
            Need(thr>=1&&thr<=60&&gap>=0.1&&gap<=600,"Invalid scene detection parameters.");
            var cuts=Toolkit.Scenes(path,thr,gap,c.Cancel,p=>c.Progress(p*0.4)).Select(x=>x.Key).Where(x=>x>0.05&&x<j.Duration-0.05).Distinct().OrderBy(x=>x).ToList();
            if(cuts.Count==0){c.Log("No scene change found; no output written.");return null;}
            string times=String.Join(",",cuts.Select(x=>x.ToString("0.######",Fx.IC)).ToArray());
            string ext=mode==0?Path.GetExtension(path).ToLowerInvariant():".mp4";
            Need(new[]{".mkv",".mp4",".mov",".m4v",".avi",".webm",".ts",".m2ts",".mpg",".mpeg"}.Contains(ext),"Unsupported source container for stream-copy segmentation.");
            string output=Fx.OutPath(path,"scenes",""),tmp=Path.Combine(Path.GetDirectoryName(output),".forge-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try{
                string pattern=Path.Combine(tmp.Replace("%","%%"),"scene-%03d"+ext);
                string enc=mode==0?"-map 0 -c copy":"-map 0:v:0 -map 0:a? -c:v libx264 -crf 18 -preset medium -pix_fmt yuv420p -c:a aac -b:a 192k -force_key_frames "+times;
                string delta=mode==1&&j.FpsNum>0&&j.FpsDen>0?" -segment_time_delta "+((double)j.FpsDen/(2*j.FpsNum)).ToString("0.######",Fx.IC):"";
                string error;int rc=Fx.Run("-xerror -protocol_whitelist file -i "+Fx.Q(path)+" "+enc+" -map_chapters -1 -f segment -segment_times "+times+delta+" -reset_timestamps 1 "+Fx.Q(pattern),j.Duration,p=>c.Progress(0.4+0.6*p),c.Log,c.Cancel,out error);
                Toolkit.CheckCancel(c.Cancel);Need(rc==0,"Scene split failed: "+error);
                var files=Directory.GetFiles(tmp,"*"+ext).OrderBy(x=>x).ToArray();
                Need(files.Length>0&&files.All(x=>new FileInfo(x).Length>0),"No usable segments.");
                if(mode==1)Need(files.Length==cuts.Count+1,"H.264 split did not produce all requested scene boundaries.");
                if(mode==0&&files.Length<2){c.Log("No usable keyframe after the scene changes; no output written.");return null;}
                if(mode==0&&files.Length!=cuts.Count+1)c.Log("Some scene changes share a keyframe; "+files.Length+" actual parts for "+(cuts.Count+1)+" requested.");
                c.Log(mode==0?"Stream copy: cuts land on the next available keyframe.":"H.264 re-encode with forced scene keyframes.");
                Toolkit.CheckCancel(c.Cancel);Directory.Move(tmp,output);
                foreach(var f in files)c.Outputs.Add(Path.Combine(output,Path.GetFileName(f)));
                c.Progress(1);return c.Outputs.Last();
            }finally{try{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}catch{}}
        }
        public static string Split(TCtx c,string path)
        {
            var p=Analyse(c,path,true);string output=Fx.OutPath(path,"scenes","");
            string tmp=Path.Combine(Path.GetDirectoryName(output),".forge-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try{
                for(int i=0;i<p.Cuts.Count-1;i++){
                    Toolkit.CheckCancel(c.Cancel);
                    int a=p.Cuts[i],z=p.Cuts[i+1],n=z-a;double dur=(double)n/p.Fps;
                    string f=Path.Combine(tmp,"scene-"+(i+1).ToString("000")+".mkv");
                    string args="-i "+Fx.Q(path)+" -map 0:v:0 -vf "+Fx.Q("trim=start_frame="+a+":end_frame="+z+",setpts=PTS-STARTPTS")+" -c:v ffv1 -pix_fmt yuv420p -fps_mode passthrough";
                    if(p.Audio)args+=" -map 0:a:0 -af "+Fx.Q("atrim=start_sample="+((long)a*48000/p.Fps)+":end_sample="+((long)z*48000/p.Fps)+",asetpts=PTS-STARTPTS")+" -c:a flac -sample_fmt s16";
                    else args+=" -an";
                    args+=" -sn -dn -map_metadata -1 -map_chapters -1 "+Fx.Q(f);
                    string error;int code=Fx.Run(args,dur,null,c.Log,c.Cancel,out error);
                    Toolkit.CheckCancel(c.Cancel);Need(code==0&&File.Exists(f),"Scene export failed: "+error);
                    Need(Frames(f,p.Fps,c.Cancel)==n,"Output frame count or timestamps mismatch.");
                    if(p.Audio){
                        var d=MiniJson.Parse(Toolkit.Inventory(f));var au=Items(d,"streams").Where(x=>S(x,"codec_type")=="audio").ToList();
                        Need(au.Count==1&&S(au[0],"codec_name")=="flac"&&S(au[0],"sample_rate")=="48000","Output audio stream mismatch.");
                        // Verify decoded sample count without storing PCM or relying on container duration.
                        string pcm=Fx.Temp("scene",".pcm");
                        try{
                            int ec=Fx.Run("-i "+Fx.Q(f)+" -map 0:a:0 -vn -c:a pcm_s16le -f s16le "+Fx.Q(pcm),dur,null,null,c.Cancel,out error);
                            Toolkit.CheckCancel(c.Cancel);
                            Need(ec==0&&File.Exists(pcm)&&new FileInfo(pcm).Length==(long)n*48000/p.Fps*(int)MiniJson.Num(au[0],"channels",0)*2,"Output audio sample count mismatch.");
                        }finally{try{File.Delete(pcm);}catch{}}
                    }
                    c.Progress(0.3+0.7*(i+1)/(p.Cuts.Count-1));
                }
                Toolkit.CheckCancel(c.Cancel);Directory.Move(tmp,output);
                foreach(var f in Directory.GetFiles(output,"*.mkv").OrderBy(x=>x))c.Outputs.Add(f);
                return c.Outputs.Last();
            }finally{try{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}catch{}}
        }
    }
}
