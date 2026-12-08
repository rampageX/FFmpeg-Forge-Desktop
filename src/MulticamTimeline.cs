using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FFmpegForge
{
    // Non-destructive camera cuts on aligned lossless copies. The program
    // track is separate from muted camera sources and the fixed audio master.
    public static class MulticamTimeline
    {
        const string Program="Multicam program", Master="Reference audio";
        static string Camera(int i){return "Camera "+i.ToString("00",Fx.IC);}
        static void Need(bool b,string m){if(!b)throw new InvalidOperationException(m);}
        public static MtProject Create(IList<string> paths,int w,int h,int fps,int frames){
            Need(paths!=null&&paths.Count>=2&&paths.Count<=9&&frames>=2,"Two to nine aligned cameras required.");
            var p=new MtProject{W=w,H=h,Fps=fps};
            p.Tracks.Add(new MtTrack{Name=Program});
            p.Clips.Add(new MtClip{Path=paths[0],Track=0,Length=frames,MuteAudio=true});
            for(int i=0;i<paths.Count;i++){
                p.Tracks.Add(new MtTrack{Name=Camera(i+1),Mute=true});
                p.Clips.Add(new MtClip{Path=paths[i],Track=i+1,Length=frames,MuteAudio=true});
            }
            p.Tracks.Add(new MtTrack{Name=Master,Video=false});
            p.Clips.Add(new MtClip{Path=paths[0],Track=p.Tracks.Count-1,Length=frames});
            p.Validate();Validate(p);return p;
        }
        // Project is generated in the delivery staging directory. Rewrite
        // only known source path fields to the final atomic directory name.
        internal static string ForPublishedDirectory(MtProject p,string destination){
            Validate(p);var d=(Dictionary<string,object>)MiniJson.Parse(p.Save());
            foreach(var item in (List<object>)d["clips"]){
                var c=(Dictionary<string,object>)item;
                c["path"]=Path.Combine(destination,Path.GetFileName((string)c["path"]));
            }
            return MiniJson.Write(d,true);
        }
        static bool Plain(MtClip c){return c.Keys.Count==0&&c.Transition==0&&c.FadeIn==0&&c.FadeOut==0&&c.Gain==1;}
        static List<MtClip> Validate(MtProject p){
            p.Validate();int n=p.Tracks.Count-2;
            Need(n>=2&&n<=9&&p.Tracks[0].Name==Program&&p.Tracks[0].Video&&!p.Tracks[0].Mute&&p.Tracks[n+1].Name==Master&&!p.Tracks[n+1].Video&&!p.Tracks[n+1].Mute,"Open an unmodified multicam timeline layout.");
            var cameras=new List<MtClip>();int frames=p.Frames;
            for(int i=1;i<=n;i++){
                var t=p.Tracks[i];var clips=p.Clips.Where(c=>c.Track==i).ToList();
                Need(t.Name==Camera(i)&&t.Video&&t.Mute&&clips.Count==1,"Camera source tracks must remain muted and unedited.");
                var c=clips[0];Need(c.Start==0&&c.In==0&&c.Length==frames&&c.MuteAudio&&Plain(c),"Camera source track interval changed.");
                cameras.Add(c);
            }
            Need(cameras.Select(c=>Path.GetFullPath(c.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Count()==n,"Duplicate camera sources.");
            var audio=p.Clips.Where(c=>c.Track==n+1).ToList();
            Need(audio.Count==1&&audio[0].Path==cameras[0].Path&&audio[0].Start==0&&audio[0].In==0&&audio[0].Length==frames&&!audio[0].MuteAudio&&Plain(audio[0]),"Reference audio track must remain continuous.");
            int end=0;
            foreach(var c in p.Clips.Where(c=>c.Track==0).OrderBy(c=>c.Start)){
                Need(c.Start==end&&c.In==c.Start&&c.MuteAudio&&Plain(c)&&cameras.Any(x=>x.Path==c.Path),"Program cuts must cover the aligned interval without effects or gaps.");
                end=c.End;
            }
            Need(end==frames,"Incomplete multicam program.");
            return cameras;
        }
        public static string[] CameraNames(MtProject p){return Validate(p).Select((c,i)=>Camera(i+1)+" — "+Path.GetFileName(c.Path)).ToArray();}
        public static void Cut(MtProject p,int camera,int frame){
            var cameras=Validate(p);Need(camera>=0&&camera<cameras.Count&&frame>=0&&frame<p.Frames,"Choose an available camera and a frame inside the timeline.");
            var c=p.Clips.Single(x=>x.Track==0&&x.Start<=frame&&x.End>frame);
            string path=cameras[camera].Path;
            if(c.Path==path)return;
            if(frame==c.Start)c.Path=path;
            else{
                Need(p.Clips.Count<32,"Timeline clip limit reached.");
                int end=c.End;var next=c.Copy();next.Path=path;next.Start=frame;next.In=frame;next.Length=end-frame;c.Length=frame-c.Start;p.Clips.Add(next);
            }
            // Coalesce consecutive cuts to the same camera, retaining frame identity.
            MtClip prev=null;
            foreach(var x in p.Clips.Where(x=>x.Track==0).OrderBy(x=>x.Start).ToList()){
                if(prev!=null&&prev.Path==x.Path&&prev.End==x.Start){prev.Length+=x.Length;p.Clips.Remove(x);}
                else prev=x;
            }
            Validate(p);
        }
    }
}
