using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    // Bounded frame-exact foundation for the upstream Multitrack editor.
    // Track 0 is topmost. Frame intervals are half-open. No implicit transitions.
    public sealed class MtTrack
    {
        public bool Video=true, Mute;
        public string Name="V1";
        public double Gain=1;
    }
    public sealed class MtClip
    {
        public string Path;
        public int Track, Start, In, Length;
        public bool MuteAudio;
        public double Gain=1;
        public int End {get{return checked(Start+Length);}}
        public MtClip Copy(){return (MtClip)MemberwiseClone();}
    }
    public sealed class MtProject
    {
        public int W=1920,H=1080,Fps=25;
        public List<MtTrack> Tracks=new List<MtTrack>();
        public List<MtClip> Clips=new List<MtClip>();
        public int Frames {get{return Clips.Count==0?0:Clips.Max(x=>x.End);}}
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        public void Validate(){
            Need(W>=16&&H>=16&&W<=4096&&H<=4096&&W%2==0&&H%2==0&&(long)W*H<=16777216,"Invalid even canvas geometry.");
            Need(new[]{24,25,30,50,60}.Contains(Fps),"Only 24/25/30/50/60 integer CFR is enabled.");
            Need(Tracks!=null&&Tracks.Count>=1&&Tracks.Count<=16&&Clips!=null&&Clips.Count<=32,"Timeline supports 1-16 tracks and up to 32 clips.");
            foreach(var t in Tracks)Need(t!=null&&!string.IsNullOrWhiteSpace(t.Name)&&t.Name.Length<=80&&t.Gain>=0&&t.Gain<=1,"Invalid track settings.");
            foreach(var c in Clips){
                Need(c!=null&&!string.IsNullOrWhiteSpace(c.Path)&&c.Track>=0&&c.Track<Tracks.Count&&c.Start>=0&&c.Start<=18000&&c.In>=0&&c.In<=18000&&c.Length>=1&&c.Length<=18000&&c.End<=18000&&c.In+c.Length<=18000&&c.Gain>=0&&c.Gain<=1,"Invalid clip settings or frame bounds.");
                VerifiedMkv.CheckPath(c.Path);
            }
            foreach(var t in Enumerable.Range(0,Tracks.Count)){
                int end=0;
                foreach(var c in Clips.Where(x=>x.Track==t).OrderBy(x=>x.Start)){
                    Need(c.Start>=end,"Overlapping clips on one track require a transition; not enabled yet.");end=c.End;
                }
            }
        }
        public void Split(MtClip c,int frame){
            Need(Clips.Contains(c)&&frame>c.Start&&frame<c.End&&Clips.Count<32,"Split must lie inside the clip.");
            var b=c.Copy();int cut=frame-c.Start;b.Start=frame;b.In+=cut;b.Length-=cut;c.Length=cut;Clips.Add(b);
        }
        public string Save(){
            Validate();
            return MiniJson.Write(new Dictionary<string,object>{
                {"schema",1},{"width",W},{"height",H},{"fps",Fps},
                {"tracks",Tracks.Select(t=>(object)new Dictionary<string,object>{{"video",t.Video},{"mute",t.Mute},{"name",t.Name},{"gain",t.Gain}}).ToList()},
                {"clips",Clips.Select(c=>(object)new Dictionary<string,object>{{"path",c.Path},{"track",c.Track},{"start",c.Start},{"in",c.In},{"length",c.Length},{"mute_audio",c.MuteAudio},{"gain",c.Gain}}).ToList()}},true);
        }
        static Dictionary<string,object> Obj(object o,params string[] keys){
            var d=o as Dictionary<string,object>;Need(d!=null&&d.Count==keys.Length&&keys.All(k=>d.ContainsKey(k)),"Unknown or missing project fields.");return d;
        }
        static double Number(object o){double d;Need(o is double||o is int||o is long||o is decimal,"Numeric project field required.");d=Convert.ToDouble(o,Fx.IC);Need(!double.IsNaN(d)&&!double.IsInfinity(d),"Invalid numeric field.");return d;}
        static int Integer(object o){double d=Number(o);Need(d>=int.MinValue&&d<=int.MaxValue&&d==Math.Truncate(d),"Integer project field required.");return (int)d;}
        static string Str(object o){Need(o is string,"String project field required.");return (string)o;}
        static bool Bool(object o){Need(o is bool,"Boolean project field required.");return (bool)o;}
        static List<object> Array(object o){var a=o as List<object>;Need(a!=null&&a.Count<=32,"Invalid project array.");return a;}
        public static MtProject Load(string json){
            Need(json!=null&&json.Length<=262144,"Project exceeds size limit.");
            var d=Obj(MiniJson.Parse(json),"schema","width","height","fps","tracks","clips");Need(Integer(d["schema"])==1,"Unsupported project schema.");
            var p=new MtProject{W=Integer(d["width"]),H=Integer(d["height"]),Fps=Integer(d["fps"])};
            foreach(var item in Array(d["tracks"])){
                var t=Obj(item,"video","mute","name","gain");
                p.Tracks.Add(new MtTrack{Video=Bool(t["video"]),Mute=Bool(t["mute"]),Name=Str(t["name"]),Gain=Number(t["gain"])});
            }
            foreach(var item in Array(d["clips"])){
                var c=Obj(item,"path","track","start","in","length","mute_audio","gain");
                p.Clips.Add(new MtClip{Path=Str(c["path"]),Track=Integer(c["track"]),Start=Integer(c["start"]),In=Integer(c["in"]),Length=Integer(c["length"]),MuteAudio=Bool(c["mute_audio"]),Gain=Number(c["gain"])});
            }
            p.Validate();return p;
        }
    }
    public static class MultitrackRender
    {
        sealed class Media {public bool Video,Audio;public int Frames,Channels;public long Samples,Size;public DateTime Stamp;}
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        static object Get(object x,string k){var d=x as Dictionary<string,object>;object v;return d!=null&&d.TryGetValue(k,out v)?v:null;}
        static string S(object x,string k){return MiniJson.Str(x,k)??"";}
        static int N(object x,string k){return (int)MiniJson.Num(x,k,0);}
        static List<object> Items(object x,string k){return Get(x,k) as List<object>??new List<object>();}
        const string ColorTags="setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709";
        static Media Inspect(string path,int fps,Func<bool> cancel){
            var f=new FileInfo(path);var m=new Media{Size=f.Length,Stamp=f.LastWriteTimeUtc};
            var d=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f matroska -show_streams -show_chapters -of json "+Fx.Q(path)));
            var st=Items(d,"streams");var vs=st.Where(x=>S(x,"codec_type")=="video").ToList();var au=st.Where(x=>S(x,"codec_type")=="audio").ToList();
            Need(vs.Count<=1&&au.Count<=1&&st.Count==vs.Count+au.Count&&st.Count>=1&&Items(d,"chapters").Count==0,"Timeline requires one video and/or one audio stream, no chapters or additional streams.");
            if(vs.Count==1){
                var v=vs[0];int w=N(v,"width"),h=N(v,"height");
                Need(w>0&&h>0&&w%2==0&&h%2==0&&(long)w*h<=33554432&&S(v,"pix_fmt")=="yuv420p"&&S(v,"field_order")=="progressive"&&S(v,"sample_aspect_ratio")=="1:1"&&Items(v,"side_data_list").Count==0,"Timeline video must be progressive square-pixel SDR 8-bit 4:2:0 without side data.");
                Need(S(v,"color_range")=="tv"&&S(v,"color_space")=="bt709"&&S(v,"color_primaries")=="bt709"&&S(v,"color_transfer")=="bt709","Timeline video requires explicit limited-range Rec.709 tags.");
                var times=ProfessionalSequence.Scan("-f matroska -i "+Fx.Q(path),w,h,"yuv420p",true,cancel);
                for(int i=0;i<times.Count;i++)Need(Math.Abs(Fx.D(times[i])-i/(double)fps)<=0.0015,"Video must match project CFR and start at zero.");
                m.Video=true;m.Frames=times.Count;
            }
            if(au.Count==1){
                var a=au[0];int ch=N(a,"channels");
                Need((S(a,"codec_name")=="flac"||S(a,"codec_name")=="pcm_s16le")&&S(a,"sample_fmt")=="s16"&&S(a,"sample_rate")=="48000"&&(ch==1||ch==2),"Timeline audio requires 48 kHz PCM16/FLAC16 mono/stereo.");
                m.Audio=true;m.Channels=ch;m.Samples=MulticamDelivery.AudioSamples(path,ch,cancel);
            }
            f.Refresh();Need(f.Length==m.Size&&f.LastWriteTimeUtc==m.Stamp,"Source changed during inspection.");return m;
        }
        // The editor uses the same decoded-source admission checks as the renderer.
        public static int SourceLength(string path,int fps,bool video,Func<bool> cancel)
        {
            VerifiedMkv.CheckPath(path);
            Need(new[]{24,25,30,50,60}.Contains(fps),"Unsupported frame rate.");
            var m=Inspect(path,fps,cancel);
            Need(video?m.Video:m.Audio,"Source type does not match track.");
            int audio=m.Audio?(int)Math.Min(18000,m.Samples/(48000/fps)):18000;
            int length=video?Math.Min(m.Frames,audio):audio;
            Need(length>0,"Source has no complete timeline frame.");
            return length;
        }
        public static string Render(MtProject project,string output,TCtx c){
            Toolkit.CheckCancel(c.Cancel);project.Validate();
            Need(project.Frames>0&&project.Clips.Count>0,"Empty timeline.");
            output=Path.GetFullPath(output);
            Need(output.Length>=3&&output[1]==':'&&output[2]=='\\'&&output.Substring(2).IndexOf(':')<0&&Path.GetExtension(output).Equals(".mkv",StringComparison.OrdinalIgnoreCase)&&Directory.Exists(Path.GetDirectoryName(output))&&!File.Exists(output)&&!Directory.Exists(output),"Choose a new local MKV destination.");
            var media=new Dictionary<string,Media>(StringComparer.OrdinalIgnoreCase);
            int fps=project.Fps,frames=project.Frames,spf=48000/fps;
            long samples=(long)frames*spf;
            foreach(var clip in project.Clips){
                string path=Path.GetFullPath(clip.Path);
                Need(!path.Equals(output,StringComparison.OrdinalIgnoreCase),"Output cannot be a source.");
                if(!media.ContainsKey(path))media.Add(path,Inspect(path,fps,c.Cancel));
                var m=media[path];var track=project.Tracks[clip.Track];
                Need(track.Video?m.Video:m.Audio,"Clip type does not match track.");
                if(track.Video)Need(clip.In+clip.Length<=m.Frames,"Clip exceeds decoded video.");
                if(m.Audio&&!clip.MuteAudio&&!track.Mute&&track.Gain*clip.Gain>0)Need((long)(clip.In+clip.Length)*spf<=m.Samples,"Clip exceeds decoded audio.");
            }
            var visible=project.Clips.Where(x=>project.Tracks[x.Track].Video&&!project.Tracks[x.Track].Mute).OrderByDescending(x=>x.Track).ThenBy(x=>x.Start).ToList();
            var audible=project.Clips.Where(x=>!project.Tracks[x.Track].Mute&&!x.MuteAudio&&media[Path.GetFullPath(x.Path)].Audio&&x.Gain*project.Tracks[x.Track].Gain>0).ToList();
            // Explicit gain only, no automatic attenuation or clipped sum.
            foreach(int start in audible.Select(x=>x.Start).Distinct()){
                double sum=audible.Where(x=>x.Start<=start&&x.End>start).Sum(x=>x.Gain*project.Tracks[x.Track].Gain);
                Need(sum<=1.00000001,"Overlapping audio gains exceed unity; lower clip/track gain explicitly.");
            }
            string destDir=Path.GetDirectoryName(output);
            Need(new DriveInfo(Path.GetPathRoot(output)).AvailableFreeSpace>(long)project.W*project.H*2*frames+samples*4+1048576,"Insufficient free space for lossless timeline render.");
            string tmp=Path.Combine(destDir,".forge-timeline-"+Guid.NewGuid().ToString("N")+".mkv");
            try{
                var inputs=new StringBuilder();var graph=new StringBuilder();
                var ids=new Dictionary<MtClip,int>();int id=0;
                foreach(var clip in project.Clips.Where(x=>visible.Contains(x)||audible.Contains(x))){
                    ids[clip]=id++;inputs.Append("-f matroska -i "+Fx.Q(clip.Path)+" ");
                }
                graph.Append("color=c=black:s="+project.W+"x"+project.H+":r="+fps+",trim=end_frame="+frames+",settb=1/"+fps+",setpts=N,"+ColorTags+"[base0];");
                int k=0;
                foreach(var clip in visible){
                    int i=ids[clip];
                    graph.Append("["+i+":v:0]trim=start_frame="+clip.In+":end_frame="+(clip.In+clip.Length)+",scale="+project.W+":"+project.H+":force_original_aspect_ratio=decrease:force_divisible_by=2:flags=lanczos,pad="+project.W+":"+project.H+":(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p,settb=1/"+fps+",setpts=N+"+clip.Start+","+ColorTags+"[v"+k+"];");
                    graph.Append("[base"+k+"][v"+k+"]overlay=eof_action=pass:repeatlast=0:shortest=0:enable='gte(t,"+Fx.F((clip.Start-0.5)/fps)+")*lt(t,"+Fx.F((clip.End-0.5)/fps)+")'[base"+(k+1)+"];");k++;
                }
                graph.Append("[base"+k+"]setsar=1,"+ColorTags+"[outv];");
                graph.Append("anullsrc=r=48000:cl=stereo,atrim=end_sample="+samples+",asetpts=N/SR/TB[basea];");
                k=0;
                foreach(var clip in audible){
                    int i=ids[clip];var m=media[Path.GetFullPath(clip.Path)];
                    string pan=m.Channels==1?",pan=stereo|c0=c0|c1=c0":"";
                    graph.Append("["+i+":a:0]atrim=start_sample="+((long)clip.In*spf)+":end_sample="+((long)(clip.In+clip.Length)*spf)+",asetpts=N/SR/TB"+pan+",volume="+Fx.F(clip.Gain*project.Tracks[clip.Track].Gain)+",adelay="+((long)clip.Start*spf)+"S:all=1[a"+k+"];");k++;
                }
                graph.Append("[basea]");for(int i=0;i<k;i++)graph.Append("[a"+i+"]");
                graph.Append(k==0?"anull":"amix=inputs="+(k+1)+":duration=first:normalize=0:dropout_transition=0");
                graph.Append(",atrim=end_sample="+samples+",asetpts=N/SR/TB,aformat=sample_fmts=s16:sample_rates=48000:channel_layouts=stereo[outa]");
                string args="-xerror -protocol_whitelist file "+inputs+"-filter_complex_threads 1 -filter_complex "+Fx.Q(graph.ToString())+" -map \"[outv]\" -map \"[outa]\" -c:v ffv1 -pix_fmt yuv420p -fps_mode passthrough -c:a flac -sample_fmt s16 -map_metadata -1 -map_chapters -1 "+Fx.Q(tmp);
                Need(args.Length<30000,"Too many or too long source paths for Windows command line.");
                c.Log("Rendering "+frames+" frames at "+fps+" fps, stereo 48 kHz FLAC, FFV1.");
                string err;int rc=c.Ff(args,frames/(double)fps,out err);Toolkit.CheckCancel(c.Cancel);Need(rc==0&&File.Exists(tmp),"Timeline render failed: "+err);
                var result=Inspect(tmp,fps,c.Cancel);
                Need(result.Video&&result.Audio&&result.Frames==frames&&result.Samples==samples&&result.Channels==2,"Timeline output frame/sample count mismatch.");
                var j=Fx.Info(tmp);Need(j.Width==project.W&&j.Height==project.H,"Timeline output canvas mismatch.");
                foreach(var entry in media){var f=new FileInfo(entry.Key);Need(f.Length==entry.Value.Size&&f.LastWriteTimeUtc==entry.Value.Stamp,"Source changed during rendering.");}
                Toolkit.CheckCancel(c.Cancel);File.Move(tmp,output);c.Progress(1);return output;
            }finally{try{File.Delete(tmp);}catch{}}
        }
    }
}
