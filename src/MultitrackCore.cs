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
        public int Transition,Overlap,FadeIn,FadeOut;
        public bool SmoothKeys;
        public List<MtKey> Keys=new List<MtKey>();
        public double Gain=1;
        public int End {get{return checked(Start+Length);}}
        public MtClip Copy(){var c=(MtClip)MemberwiseClone();c.Keys=Keys.Select(x=>x.Copy()).ToList();return c;}
    }
    public sealed class MtProject
    {
        public static readonly string[] TransitionNames={"None","Dissolve","Fade through black","Fade through white","Wipe left","Wipe right","Wipe up","Wipe down","Slide left","Slide right","Slide up","Slide down","Circle open","Zoom in","Diagonal wipe"};
        internal static readonly string[] TransitionFilters={"","fade","fadeblack","fadewhite","wipeleft","wiperight","wipeup","wipedown","slideleft","slideright","slideup","slidedown","circleopen","zoomin","diagtl"};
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
                Need(c.Transition>=0&&c.Transition<TransitionNames.Length&&c.Overlap>=0&&c.Overlap<c.Length&&c.FadeIn>=0&&c.FadeOut>=0&&c.FadeIn+c.FadeOut<=c.Length&&(c.Transition==0?c.Overlap==0:c.Overlap>=2&&c.Overlap<=Fps*10),"Invalid transition or fade frame interval.");
                MtAnimation.Validate(c,Tracks[c.Track].Video);
                Need(Tracks[c.Track].Video||(c.Transition==0&&c.FadeIn==0&&c.FadeOut==0),"Video transitions and fades require a video track.");
            }
            foreach(var t in Enumerable.Range(0,Tracks.Count)){
                MtClip previous=null;int beforeEnd=0;
                foreach(var c in Clips.Where(x=>x.Track==t).OrderBy(x=>x.Start)){
                    if(c.Transition==0)Need(previous==null||c.Start>=previous.End,"Overlapping clips on one track require an explicit transition.");
                    else if(previous!=null&&c.Start<previous.End)
                        Need(c.Start>previous.Start&&c.End>previous.End&&previous.End-c.Start==c.Overlap&&c.Start>=beforeEnd&&c.Overlap<previous.Length,"Same-track transition must exactly overlap the preceding clip, without triple overlap.");
                    // A transition without same-track overlap reveals the underlying video layers.
                    beforeEnd=previous==null?0:previous.End;previous=c;
                }
            }
        }
        public void Split(MtClip c,int frame){
            Need(Clips.Contains(c)&&frame>c.Start&&frame<c.End&&Clips.Count<32,"Split must lie inside the clip.");
            Need(c.Keys.Count==0&&c.Transition==0&&c.FadeIn==0&&c.FadeOut==0&&!Clips.Any(x=>x.Track==c.Track&&x.Transition!=0&&x.Start<c.End&&x.Start>c.Start),"Clear keyframes, transitions and fades before splitting this clip.");
            var b=c.Copy();int cut=frame-c.Start;b.Start=frame;b.In+=cut;b.Length-=cut;c.Length=cut;Clips.Add(b);
        }
        public string Save(){
            Validate();
            return MiniJson.Write(new Dictionary<string,object>{
                {"schema",3},{"width",W},{"height",H},{"fps",Fps},
                {"tracks",Tracks.Select(t=>(object)new Dictionary<string,object>{{"video",t.Video},{"mute",t.Mute},{"name",t.Name},{"gain",t.Gain}}).ToList()},
                {"clips",Clips.Select(c=>(object)new Dictionary<string,object>{{"path",c.Path},{"track",c.Track},{"start",c.Start},{"in",c.In},{"length",c.Length},{"mute_audio",c.MuteAudio},{"gain",c.Gain},{"transition",c.Transition},{"overlap",c.Overlap},{"fade_in",c.FadeIn},{"fade_out",c.FadeOut},{"smooth_keys",c.SmoothKeys},{"keys",c.Keys.OrderBy(x=>x.Property).ThenBy(x=>x.Frame).Select(x=>(object)new Dictionary<string,object>{{"property",x.Property},{"frame",x.Frame},{"value",x.Value}}).ToList()}}).ToList()}},true);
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
            var d=Obj(MiniJson.Parse(json),"schema","width","height","fps","tracks","clips");int schema=Integer(d["schema"]);Need(schema>=1&&schema<=3,"Unsupported project schema.");
            var p=new MtProject{W=Integer(d["width"]),H=Integer(d["height"]),Fps=Integer(d["fps"])};
            foreach(var item in Array(d["tracks"])){
                var t=Obj(item,"video","mute","name","gain");
                p.Tracks.Add(new MtTrack{Video=Bool(t["video"]),Mute=Bool(t["mute"]),Name=Str(t["name"]),Gain=Number(t["gain"])});
            }
            foreach(var item in Array(d["clips"])){
                var c=schema==1?Obj(item,"path","track","start","in","length","mute_audio","gain"):schema==2?Obj(item,"path","track","start","in","length","mute_audio","gain","transition","overlap","fade_in","fade_out"):Obj(item,"path","track","start","in","length","mute_audio","gain","transition","overlap","fade_in","fade_out","smooth_keys","keys");
                var clip=new MtClip{Path=Str(c["path"]),Track=Integer(c["track"]),Start=Integer(c["start"]),In=Integer(c["in"]),Length=Integer(c["length"]),MuteAudio=Bool(c["mute_audio"]),Gain=Number(c["gain"]),Transition=schema>=2?Integer(c["transition"]):0,Overlap=schema>=2?Integer(c["overlap"]):0,FadeIn=schema>=2?Integer(c["fade_in"]):0,FadeOut=schema>=2?Integer(c["fade_out"]):0,SmoothKeys=schema>=3&&Bool(c["smooth_keys"])};
                if(schema==3)foreach(var itemKey in Array(c["keys"])){var key=Obj(itemKey,"property","frame","value");clip.Keys.Add(new MtKey{Property=Integer(key["property"]),Frame=Integer(key["frame"]),Value=Number(key["value"])});}
                p.Clips.Add(clip);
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
        // Exact upstream 4.1 Multitrack.cs:639-645 delivery choices. Lossless MKV is retained.
        internal static readonly string[][] DeliveryEncoders={
            new[]{"H.264 MP4 (CRF 18)",".mp4","-c:v libx264 -crf 18 -preset medium -pix_fmt yuv420p -c:a aac -b:a 256k -movflags +faststart","h264","yuv420p","aac"},
            new[]{"H.265 10-bit MKV (CRF 20)",".mkv","-c:v libx265 -crf 20 -preset medium -pix_fmt yuv420p10le -c:a flac","hevc","yuv420p10le","flac"},
            new[]{"ProRes 422 HQ MOV (editing)",".mov","-c:v prores_ks -profile:v 3 -pix_fmt yuv422p10le -c:a pcm_s24le","prores","yuv422p10le","pcm_s24le"},
            new[]{"NVIDIA H.264 MP4 (fast)",".mp4","-c:v h264_nvenc -preset p5 -cq 19 -pix_fmt yuv420p -c:a aac -b:a 256k","h264","yuv420p","aac"}
        };
        static void VerifyDelivery(string path,MtProject project,int count,int delivery){
            var e=DeliveryEncoders[delivery];
            var probe=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -count_frames -show_format -show_streams -of json "+Fx.Q(path),600000));
            var ss=Items(probe,"streams");
            Need(ss.Count==2&&ss.Count(x=>S(x,"codec_type")=="video")==1&&ss.Count(x=>S(x,"codec_type")=="audio")==1,"Delivery stream inventory mismatch.");
            var v=ss.Single(x=>S(x,"codec_type")=="video");var a=ss.Single(x=>S(x,"codec_type")=="audio");
            Need(S(v,"codec_name")==e[3]&&S(v,"pix_fmt")==e[4]&&N(v,"width")==project.W&&N(v,"height")==project.H&&N(v,"nb_read_frames")==count,"Delivery codec, pixel format, canvas or frame count mismatch.");
            Need(S(a,"codec_name")==e[5]&&N(a,"channels")==2&&N(a,"sample_rate")==48000,"Delivery audio codec, channels or sample rate mismatch.");
            double duration=MiniJson.Num(Get(probe,"format"),"duration",0);
            Need(Math.Abs(duration-count/(double)project.Fps)<=Math.Max(0.15,2.0/project.Fps),"Delivery duration mismatch.");
        }
        // Existing unanimated same-track xfade stays unchanged. New combinations
        // use the upstream incoming-layer opacity / geometry transition expressions.
        static string OverlayAlpha(MtClip c){
            string p="clip(N/"+c.Overlap+",0,1)";
            switch(c.Transition){
                case 1:return p;
                case 4:return "lte(X,W*"+p+")";
                case 5:return "gte(X,W*(1-"+p+"))";
                case 6:return "gte(Y,H*(1-"+p+"))";
                case 7:return "lte(Y,H*"+p+")";
                case 12:return "lte(hypot(X-W/2,Y-H/2),hypot(W/2,H/2)*"+p+")";
                case 14:return "lte(X/W+Y/H,2*"+p+")";
                case 13:return c.Keys.Count(k=>k.Property==0)<=1?"clip(N/"+Fx.F(Math.Max(1,c.Overlap*0.6))+",0,1)":null;
                default:return null;
            }
        }
        public static string RenderDelivery(MtProject project,string output,TCtx c,int delivery){
            Need(delivery>=0&&delivery<DeliveryEncoders.Length,"Unknown timeline delivery preset.");
            return RenderRange(project,output,c,0,project.Frames,delivery);
        }
        public static string Render(MtProject project,string output,TCtx c){return RenderRange(project,output,c,0,project.Frames);}
        public static string RenderRange(MtProject project,string output,TCtx c,int first,int count,int delivery=-1){
            Toolkit.CheckCancel(c.Cancel);project.Validate();
            Need(project.Frames>0&&project.Clips.Count>0,"Empty timeline.");
            Need(delivery>=-1&&delivery<DeliveryEncoders.Length,"Unknown timeline delivery preset.");
            string extension=delivery<0?".mkv":DeliveryEncoders[delivery][1];
            output=Path.GetFullPath(output);
            Need(output.Length>=3&&output[1]==':'&&output[2]=='\\'&&output.Substring(2).IndexOf(':')<0&&Path.GetExtension(output).Equals(extension,StringComparison.OrdinalIgnoreCase)&&Directory.Exists(Path.GetDirectoryName(output))&&!File.Exists(output)&&!Directory.Exists(output),"Choose a new local "+extension+" destination.");
            var drive=new DriveInfo(Path.GetPathRoot(output));
            Need(drive.DriveType==DriveType.Fixed||drive.DriveType==DriveType.Removable||drive.DriveType==DriveType.Ram,"Choose ordinary local storage.");
            for(var d=new DirectoryInfo(Path.GetDirectoryName(output));d!=null;d=d.Parent)Need((d.Attributes&FileAttributes.ReparsePoint)==0,"Output directory is a reparse point.");
            var media=new Dictionary<string,Media>(StringComparer.OrdinalIgnoreCase);
            int fps=project.Fps,frames=project.Frames,spf=48000/fps;
            Need(first>=0&&count>0&&first<=frames-count,"Invalid timeline render range.");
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
            var audible=project.Clips.Where(x=>!project.Tracks[x.Track].Mute&&!x.MuteAudio&&media[Path.GetFullPath(x.Path)].Audio&&x.Gain*project.Tracks[x.Track].Gain*MtAnimation.PeakVolume(x)>0).ToList();
            // Explicit gain only, no automatic attenuation or clipped sum.
            foreach(int start in audible.Select(x=>x.Start).Distinct()){
                double sum=audible.Where(x=>x.Start<=start&&x.End>start).Sum(x=>x.Gain*project.Tracks[x.Track].Gain*MtAnimation.PeakVolume(x));
                Need(sum<=1.00000001,"Overlapping audio gains exceed unity; lower clip/track gain explicitly.");
            }
            string destDir=Path.GetDirectoryName(output);
            if(delivery<0)Need(drive.AvailableFreeSpace>(long)project.W*project.H*2*frames+samples*4+1048576,"Insufficient free space for lossless timeline render.");
            string tmp=Path.Combine(destDir,".forge-timeline-"+Guid.NewGuid().ToString("N")+extension);
            try{
                var inputs=new StringBuilder();var graph=new StringBuilder();
                var ids=new Dictionary<MtClip,int>();int id=0;
                foreach(var clip in project.Clips.Where(x=>visible.Contains(x)||audible.Contains(x))){
                    ids[clip]=id++;inputs.Append("-f matroska -i "+Fx.Q(clip.Path)+" ");
                }
                graph.Append("color=c=black:s="+project.W+"x"+project.H+":r="+fps+",trim=end_frame="+frames+",settb=1/"+fps+",setpts=N,"+ColorTags+"[base0];");
                int k=0,serial=0;
                // Normalize each input once. Split off the two overlap segments
                // before the opaque base overlay, so unaffected frames are not
                // converted through xfade's 4:4:4 negotiation.
                foreach(var group in visible.GroupBy(x=>x.Track)){
                    var clips=group.ToList();
                    var xfade=new HashSet<MtClip>();
                    for(int n=1;n<clips.Count;n++){
                        var prev=clips[n-1];var cur=clips[n];
                        if(cur.Transition!=0&&prev.End-cur.Start==cur.Overlap&&!MtAnimation.HasVideo(cur)&&!MtAnimation.HasVideo(prev))xfade.Add(cur);
                    }
                    var incoming=new Dictionary<MtClip,string>();var outgoing=new Dictionary<MtClip,string>();
                    var labels=new Dictionary<MtClip,string>();
                    for(int n=0;n<clips.Count;n++){
                        var clip=clips[n];int i=ids[clip];string label="norm"+serial++;
                        bool next=n+1<clips.Count&&xfade.Contains(clips[n+1]);
                        bool overlayTransition=clip.Transition!=0&&!xfade.Contains(clip);
                        string fade=(clip.FadeIn>0?",fade=t=in:s=0:n="+clip.FadeIn:"")+(clip.FadeOut>0?",fade=t=out:s="+(clip.Length-clip.FadeOut)+":n="+Math.Max(1,clip.FadeOut-1):"");
                        if(overlayTransition&&(clip.Transition==2||clip.Transition==3))fade+=",fade=t=in:s=0:n="+clip.Overlap+(clip.Transition==3?":color=white":"");
                        graph.Append("["+i+":v:0]trim=start_frame="+clip.In+":end_frame="+(clip.In+clip.Length)+",scale="+project.W+":"+project.H+":force_original_aspect_ratio=decrease:force_divisible_by=2:flags=lanczos,pad="+project.W+":"+project.H+":(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p,settb=1/"+fps+",setpts=N"+fade+","+ColorTags+"["+label+"];");
                        string alpha=overlayTransition?OverlayAlpha(clip):null;
                        bool zoom=overlayTransition&&clip.Transition==13;
                        if(MtAnimation.HasVideo(clip)||alpha!=null||zoom){
                            string anim=label+"anim";
                            graph.Append("["+label+"]format=yuva420p");
                            if(MtAnimation.Has(clip,0)||alpha!=null){
                                string opacity=MtAnimation.Expr(clip,0,"N");
                                if(alpha!=null)opacity="("+opacity+")*("+alpha+")";
                                graph.Append(",geq=lum='lum(X,Y)':cb='cb(X,Y)':cr='cr(X,Y)':a='255*"+opacity+"':i=nearest");
                            }
                            if(MtAnimation.Has(clip,1)||zoom){
                                // Use stable clip-local time through dynamic scale reconfiguration.
                                string factor=MtAnimation.Expr(clip,1,"round(t*"+fps+")");
                                if(zoom)factor="("+factor+")*(0.6+0.4*clip(t*"+fps+"/"+clip.Overlap+",0,1))";
                                graph.Append(",scale=w='max(2,2*trunc("+project.W+"*("+factor+")/2))':h='max(2,2*trunc("+project.H+"*("+factor+")/2))':eval=frame:flags=lanczos,setsar=1");
                            }
                            graph.Append("["+anim+"];");label=anim;
                        }
                        int parts=1+(xfade.Contains(clip)?1:0)+(next?1:0);
                        labels[clip]=label;
                        if(parts>1){
                            graph.Append("["+label+"]split="+parts+"["+label+"base]");labels[clip]=label+"base";
                            if(xfade.Contains(clip)){incoming[clip]=label+"in";graph.Append("["+label+"in]");}
                            if(next){outgoing[clip]=label+"out";graph.Append("["+label+"out]");}
                            graph.Append(";");
                        }
                    }
                    foreach(var clip in clips){
                        string lab="v"+serial++;
                        graph.Append("["+labels[clip]+"]setpts=N+"+clip.Start+"["+lab+"];");
                        string place="",local="(round(t*"+fps+")-"+clip.Start+")";
                        bool overlayTransition=clip.Transition!=0&&!xfade.Contains(clip);
                        bool slide=overlayTransition&&clip.Transition>=8&&clip.Transition<=11;
                        bool zoom=overlayTransition&&clip.Transition==13;
                        if(MtAnimation.HasVideo(clip)||slide||zoom){
                            string x="(main_w-overlay_w)/2+("+MtAnimation.Expr(clip,2,local)+")",y="(main_h-overlay_h)/2+("+MtAnimation.Expr(clip,3,local)+")";
                            if(slide){
                                string shift="(1-clip("+local+"/"+clip.Overlap+",0,1))";
                                if(clip.Transition==8)x+="-main_w*"+shift;
                                if(clip.Transition==9)x+="+main_w*"+shift;
                                if(clip.Transition==10)y+="-main_h*"+shift;
                                if(clip.Transition==11)y+="+main_h*"+shift;
                            }
                            place="x='"+x+"':y='"+y+"':eval=frame:";
                        }
                        // Bypass wholly transparent frames, as in the existing keyframe route.
                        string opacityGate=MtAnimation.Has(clip,0)?"*gte("+MtAnimation.Expr(clip,0,local)+",1/255)":"";
                        if(overlayTransition&&(clip.Transition==1||(zoom&&OverlayAlpha(clip)!=null)))opacityGate+="*gt("+local+",0)";
                        graph.Append("[base"+k+"]["+lab+"]overlay="+place+"eof_action=pass:repeatlast=0:shortest=0:enable='gte(t,"+Fx.F((clip.Start+(xfade.Contains(clip)?0.5:-0.5))/fps)+")*lt(t,"+Fx.F((clip.End-0.5)/fps)+")"+opacityGate+"'[base"+(k+1)+"];");k++;
                    }
                    for(int n=1;n<clips.Count;n++){
                        var clip=clips[n];if(!xfade.Contains(clip))continue;var prev=clips[n-1];int len=clip.Overlap;string lab="tr"+serial++;
                        graph.Append("["+outgoing[prev]+"]trim=start_frame="+(prev.Length-len)+":end_frame="+prev.Length+",setpts=N,format=yuv444p["+lab+"a];");
                        graph.Append("["+incoming[clip]+"]trim=end_frame="+len+",setpts=N,format=yuv444p["+lab+"b];");
                        graph.Append("["+lab+"a]["+lab+"b]xfade=transition="+MtProject.TransitionFilters[clip.Transition]+":duration="+(len/(double)fps).ToString("0.000000",Fx.IC)+":offset=0,trim=end_frame="+len+",format=yuv420p,settb=1/"+fps+",setpts=N+"+clip.Start+","+ColorTags+"["+lab+"];");
                        graph.Append("[base"+k+"]["+lab+"]overlay=eof_action=pass:repeatlast=0:shortest=0:enable='gte(t,"+Fx.F((clip.Start+0.5)/fps)+")*lt(t,"+Fx.F((clip.Start+len-0.5)/fps)+")'[base"+(k+1)+"];");k++;
                    }
                }
                graph.Append("[base"+k+"]trim=start_frame="+first+":end_frame="+(first+count)+",setpts=N,setsar=1,"+ColorTags+"[outv];");
                graph.Append("anullsrc=r=48000:cl=stereo,atrim=end_sample="+samples+",asetpts=N/SR/TB[basea];");
                k=0;
                foreach(var clip in audible){
                    int i=ids[clip];var m=media[Path.GetFullPath(clip.Path)];
                    string pan=m.Channels==1?",pan=stereo|c0=c0|c1=c0":"";
                    string gain=Fx.F(clip.Gain*project.Tracks[clip.Track].Gain),volume=",volume="+gain;
                    if(MtAnimation.Has(clip,4)){
                        string expr="("+gain+")*("+MtAnimation.Expr(clip,4,"(n/"+spf+")")+")";
                        volume=",aeval=exprs='val(0)*"+expr+"|val(1)*"+expr+"':channel_layout=stereo";
                    }
                    string afade=(clip.Transition!=0?",afade=t=in:ss=0:ns="+((long)clip.Overlap*spf):"")+(clip.FadeOut>0?",afade=t=out:ss="+((long)(clip.Length-clip.FadeOut)*spf)+":ns="+((long)clip.FadeOut*spf):"");
                    graph.Append("["+i+":a:0]atrim=start_sample="+((long)clip.In*spf)+":end_sample="+((long)(clip.In+clip.Length)*spf)+",asetpts=N/SR/TB"+pan+volume+afade+",adelay="+((long)clip.Start*spf)+"S:all=1[a"+k+"];");k++;
                }
                graph.Append("[basea]");for(int i=0;i<k;i++)graph.Append("[a"+i+"]");
                graph.Append(k==0?"anull":"amix=inputs="+(k+1)+":duration=first:normalize=0:dropout_transition=0");
                graph.Append(",atrim=start_sample="+((long)first*spf)+":end_sample="+((long)(first+count)*spf)+",asetpts=N/SR/TB,aformat=sample_fmts=s16:sample_rates=48000:channel_layouts=stereo[outa]");
                string encoding=delivery<0?"-c:v ffv1 -pix_fmt yuv420p -c:a flac -sample_fmt s16":DeliveryEncoders[delivery][2];
                string args="-xerror -protocol_whitelist file "+inputs+"-filter_complex_threads 1 -filter_complex "+Fx.Q(graph.ToString())+" -map \"[outv]\" -map \"[outa]\" "+encoding+" -fps_mode passthrough -map_metadata -1 -map_chapters -1 "+Fx.Q(tmp);
                Need(args.Length<30000,"Too many or too long source paths for Windows command line.");
                c.Log("Rendering "+count+" frames at "+fps+" fps: "+(delivery<0?"lossless FFV1 / FLAC":DeliveryEncoders[delivery][0]));
                string err;int rc=c.Ff(args,count/(double)fps,out err);Toolkit.CheckCancel(c.Cancel);Need(rc==0&&File.Exists(tmp),"Timeline render failed: "+err);
                if(delivery<0){
                    var result=Inspect(tmp,fps,c.Cancel);
                    Need(result.Video&&result.Audio&&result.Frames==count&&result.Samples==(long)count*spf&&result.Channels==2,"Timeline output frame/sample count mismatch.");
                    var j=Fx.Info(tmp);Need(j.Width==project.W&&j.Height==project.H,"Timeline output canvas mismatch.");
                }else VerifyDelivery(tmp,project,count,delivery);
                foreach(var entry in media){var f=new FileInfo(entry.Key);Need(f.Length==entry.Value.Size&&f.LastWriteTimeUtc==entry.Value.Stamp,"Source changed during rendering.");}
                Toolkit.CheckCancel(c.Cancel);File.Move(tmp,output);c.Progress(1);return output;
            }finally{try{File.Delete(tmp);}catch{}}
        }
    }
}
