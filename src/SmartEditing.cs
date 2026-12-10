using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    // All intervals refer to the original zero-based decoded timeline.
    public static class SmartEditing
    {
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        static object Get(object o,string k){var d=o as Dictionary<string,object>;object v;return d!=null&&d.TryGetValue(k,out v)?v:null;}
        static List<object> Items(object o,string k){return Get(o,k) as List<object>??new List<object>();}
        static string S(object o,string k){return MiniJson.Str(o,k)??"";}
        static double N(object o,string k,double def=0){return MiniJson.Num(o,k,def);}
        static object Inventory(string path){
            var d=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f "+(VerifiedMkv.IsMp4(path)?"mov":"matroska")+" -show_format -show_streams -show_chapters -of json "+Fx.Q(path)));
            Need(d!=null&&Items(d,"streams").Count>0,"Invalid stream inventory.");return d;
        }
        static string Local(string path){
            path=AdvancedRecovery.RequireLocalResource(path);
            Need(new[]{"mkv","mka"}.Contains(Formats.ExtOf(path)),"Choose a local Matroska MKV/MKA source.");
            AdvancedRecovery.RequireLocalResource(Runner.FFmpeg);AdvancedRecovery.RequireLocalResource(Runner.FFprobe);
            LocalQuickConvert.LocalDirectory(Path.GetDirectoryName(path),false);return path;
        }
        static void Zero(object s){Need(Math.Abs(N(s,"start_time",double.NaN))<=0.001,"Analysis requires zero-based stream timestamps.");}
        public static List<Chapter> ChapterList(double duration,double minLength,IEnumerable<double> candidates){
            return ChapterList(duration,minLength,candidates.Select(x=>new KeyValuePair<double,double>(x,1)));
        }
        public static List<Chapter> ChapterList(double duration,double minLength,IEnumerable<KeyValuePair<double,double>> candidates){
            Need(duration>0&&duration<=86400&&minLength>=1&&minLength<=3600,"Invalid chapter duration or minimum length.");
            long total=(long)Math.Round(duration*1000),gap=(long)Math.Ceiling(minLength*1000);
            var cuts=new SortedSet<long>{0};
            // Strongest scene change or longest pause wins inside the exclusion interval.
            foreach(var t in candidates.Where(x=>x.Key>0&&x.Key<duration&&!double.IsInfinity(x.Key)&&!double.IsNaN(x.Value)&&!double.IsInfinity(x.Value)).OrderByDescending(x=>x.Value).ThenBy(x=>x.Key)){
                long ms=(long)Math.Round(t.Key*1000);
                if(ms<gap||total-ms<gap||cuts.GetViewBetween(ms-gap+1,ms+gap-1).Count>0)continue;
                cuts.Add(ms);Need(cuts.Count<=10000,"Too many chapter boundaries.");
            }
            if(cuts.Count==1)for(long ms=gap;ms<=total-gap;ms+=gap){cuts.Add(ms);Need(cuts.Count<=10000,"Too many chapter boundaries.");}
            var ordered=cuts.ToArray();var result=new List<Chapter>();
            for(int i=0;i<ordered.Length;i++)result.Add(new Chapter{Start=ordered[i]/1000.0,End=(i+1<ordered.Length?ordered[i+1]:total)/1000.0,Title="Chapter "+(i+1)});
            return result;
        }
        public static List<Chapter> SubtitleCues(string text){
            Need(text!=null&&text.Length<=4*1024*1024,"Subtitle text exceeds 4 MiB.");
            var r=new List<Chapter>();
            foreach(string block in Regex.Split(text.Replace("\r","").Trim(),@"\n[ \t]*\n")){
                var m=Regex.Match(block.Trim(),@"^(?:\d+\s*\n)?(\d+:\d{2}:\d{2}[,.]\d{3})[ \t]*-->[ \t]*(\d+:\d{2}:\d{2}[,.]\d{3})[^\n]*\n([\s\S]+)$");
                if(!m.Success)continue;
                double a=VerifiedMkv.ParseTime(m.Groups[1].Value.Replace(',','.')),b=VerifiedMkv.ParseTime(m.Groups[2].Value.Replace(',','.'));
                if(b<=a)continue;
                string clean=Regex.Replace(m.Groups[3].Value,@"<[^>]+>|\{[^}]+\}"," ");
                clean=Regex.Replace(clean,@"\s+"," ").Trim();
                var words=clean.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                string title=String.Join(" ",words.Take(7).ToArray())+(words.Length>7?"…":"");
                if(title.Length>256)title=title.Substring(0,255)+"…";
                title=new string(title.Where(ch=>!Char.IsControl(ch)).ToArray());
                if(title.Length>0)r.Add(new Chapter{Start=a,End=b,Title=title});
                Need(r.Count<=100000,"Too many subtitle cues.");
            }
            return r.OrderBy(x=>x.Start).ToList();
        }
        static void TitleChapters(TCtx c,string path,object inventory,List<Chapter> chapters){
            string sidecar=Path.ChangeExtension(path,".srt"),tmp=null,subtitle=null;
            try{
                if(File.Exists(sidecar))subtitle=AdvancedRecovery.RequireLocalResource(sidecar);
                else{
                    var stream=Items(inventory,"streams").FirstOrDefault(s=>S(s,"codec_type")=="subtitle");
                    if(stream==null){c.Log("No subtitle track or local SRT; numbered chapter titles used.");return;}
                    if(!new[]{"subrip","ass","ssa","webvtt","mov_text","text"}.Contains(S(stream,"codec_name"))){c.Log("First subtitle track is not textual; numbered chapter titles used (no OCR).");return;}
                    Need(N(stream,"start_time",0)>=0,"Negative subtitle timestamp is not supported.");
                    tmp=Path.Combine(Path.GetDirectoryName(path),".forge-"+Guid.NewGuid().ToString("N")+".srt");
                    string error;int rc=Fx.Run("-copyts -protocol_whitelist file -f "+(VerifiedMkv.IsMp4(path)?"mov":"matroska")+" -i "+Fx.Q(path)+" -map 0:s:0 -c:s srt -f srt "+Fx.Q(tmp),chapters.Last().End,null,c.Log,c.Cancel,out error);
                    Toolkit.CheckCancel(c.Cancel);Need(rc==0&&File.Exists(tmp),"Text subtitle extraction failed: "+error);subtitle=tmp;
                }
                Need(new FileInfo(subtitle).Length<=4*1024*1024,"Subtitle file exceeds 4 MiB.");
                var cues=SubtitleCues(File.ReadAllText(subtitle,new UTF8Encoding(false,true)));
                int count=0;
                foreach(var chapter in chapters){
                    var cue=cues.FirstOrDefault(x=>x.Start>=Math.Max(0,chapter.Start-0.5)&&x.Start<chapter.End);
                    if(cue!=null){chapter.Title=cue.Title;count++;}
                }
                c.Log(count+" subtitle-derived chapter titles.");
            }finally{if(tmp!=null)try{File.Delete(tmp);}catch{}}
        }
        public static string Chapters(TCtx c,string path){
            Toolkit.CheckCancel(c.Cancel);path=VerifiedMkv.EditorPath(path);
            double min=c.N("min"),threshold=c.N("thr"),db=c.N("db"),dur=c.N("dur");
            Need(min>=1&&min<=3600&&threshold>=1&&threshold<=60&&db>=-90&&db<=-10&&dur>=0.1&&dur<=30&&(c.B("scenes")||c.B("silence")),"Invalid smart chapter settings.");
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                var j=Fx.Info(path);var inv=Inventory(path);var st=Items(inv,"streams");var candidates=new List<KeyValuePair<double,double>>();
                Need(j.Probed&&j.Duration>0&&j.Duration<=86400,"Readable source duration required.");
                if(c.B("scenes")){
                    var v=st.Where(x=>S(x,"codec_type")=="video").ToArray();
                    Need(v.Length==1&&!j.IsHdr&&!j.Is10Bit&&j.PixFmt=="yuv420p","Scene chapters require one SDR 8-bit 4:2:0 video.");Zero(v[0]);
                    candidates.AddRange(Toolkit.Scenes(path,threshold,0.1,c.Cancel,vp=>c.Progress(vp*0.25)));
                }
                if(c.B("silence")){
                    var a=st.FirstOrDefault(x=>S(x,"codec_type")=="audio");Need(a!=null,"Silence chapters require a first audio stream.");Zero(a);
                    candidates.AddRange(Toolkit.Silences(path,db,dur,c.Cancel,vp=>c.Progress(0.25+vp*0.25)).Where(x=>x.Value>x.Key).Select(x=>new KeyValuePair<double,double>((x.Key+x.Value)/2,40+20*Math.Min(3,x.Value-x.Key))));
                }
                var chapters=ChapterList(j.Duration,min,candidates);
                if(c.B("titles"))TitleChapters(c,path,inv,chapters);
                c.Log(chapters.Count+" chapters from "+candidates.Count+" detected boundaries; existing chapters in the new copy will be replaced.");
                bool write=!c.V.ContainsKey("write")||c.B("write");
                string output=Fx.OutPath(path,"smart chapters",Path.GetExtension(path));
                Toolkit.CheckCancel(c.Cancel);
                // Optional OGM export is prepared before the verified media copy.
                string textPath=c.B("text")||!write?Fx.OutPath(path,"smart chapters",".txt"):null;
                string temp=textPath==null?null:Path.Combine(Path.GetDirectoryName(textPath),".forge-"+Guid.NewGuid().ToString("N")+".txt");
                bool published=false;
                try{
                    if(temp!=null)File.WriteAllText(temp,VerifiedMkv.ChaptersToText(chapters),new UTF8Encoding(false,true));
                    if(!write){Toolkit.CheckCancel(c.Cancel);File.Move(temp,textPath);c.Progress(1);return textPath;}
                    string result=VerifiedMkv.WriteEditorChapters(path,chapters,output,c.Log,c.Cancel);published=true;
                    if(temp!=null){Toolkit.CheckCancel(c.Cancel);File.Move(temp,textPath);c.Outputs.Add(textPath);}
                    c.Progress(1);return result;
                }catch{if(published)try{File.Delete(output);}catch{}throw;}
                finally{if(temp!=null)try{File.Delete(temp);}catch{}}
            }
        }

        public sealed class CutPlan{
            public int Fps,Width,Height,Channels;
            public long Count;
            public readonly List<KeyValuePair<long,long>> Keep=new List<KeyValuePair<long,long>>();
            public long Kept{get{return Keep.Sum(x=>x.Value-x.Key);}}
            public bool Video{get{return Fps>0;}}
            public int UnitsPerSecond{get{return Video?Fps:48000;}}
            public int SamplesPerUnit{get{return Video?48000/Fps:1;}}
        }
        static CutPlan Inspect(string path,Func<bool> cancel){
            var d=Inventory(path);var st=Items(d,"streams");
            var v=st.Where(x=>S(x,"codec_type")=="video").ToArray();var a=st.Where(x=>S(x,"codec_type")=="audio").ToArray();
            Need(v.Length<=1&&a.Length==1&&st.Count==v.Length+a.Length&&Items(d,"chapters").Count==0,"Silence cut requires one audio and optional single video, no chapters or extra tracks.");
            var j=Fx.Info(path);int ch=(int)N(a[0],"channels");
            Need(new[]{"flac","pcm_s16le"}.Contains(S(a[0],"codec_name"))&&S(a[0],"sample_fmt")=="s16"&&S(a[0],"sample_rate")=="48000"&&(ch==1||ch==2)&&Items(a[0],"side_data_list").Count==0,"Silence cut requires 48 kHz PCM16/FLAC16 mono/stereo audio.");
            Zero(a[0]);long samples=MulticamDelivery.AudioSamples(path,ch,cancel);
            var p=new CutPlan{Channels=ch,Count=samples};
            if(v.Length==1){
                Zero(v[0]);Need(j.Probed&&ColorProduction.SdrSpace(j)=="709"&&j.PixFmt=="yuv420p"&&S(v[0],"sample_aspect_ratio")=="1:1"&&Items(v[0],"side_data_list").Count==0&&j.Width>0&&j.Height>0&&j.Width%2==0&&j.Height%2==0&&(long)j.Width*j.Height<=33554432,"Silence cut video requires square-pixel progressive tagged Rec.709 8-bit 4:2:0.");
                Need(j.FpsDen>0&&j.FpsNum%j.FpsDen==0,"Integer CFR required.");p.Fps=j.FpsNum/j.FpsDen;
                Need(new[]{24,25,30,50,60}.Contains(p.Fps),"Choose 24/25/30/50/60 fps CFR.");
                p.Width=j.Width;p.Height=j.Height;
                p.Count=ProfessionalSequence.CountCfr("-f matroska -i "+Fx.Q(path),p.Width,p.Height,"yuv420p",p.Fps,cancel);
                Need(samples==p.Count*p.SamplesPerUnit,"Source video and audio durations must match exactly.");
            }
            return p;
        }
        public static CutPlan Select(CutPlan p,IEnumerable<KeyValuePair<double,double>> silent,double pad){
            Need(p.Count>0&&p.Channels>=1&&p.Channels<=2&&pad>=0&&pad<=5,"Invalid silence cut plan.");
            int rate=p.UnitsPerSecond;long cursor=0;
            p.Keep.Clear();
            // Round inward, never cut an entire frame or sample outside the
            // detected silence. Padding is kept next to audible material.
            double endTime=p.Count/(double)rate;
            foreach(var interval in silent.OrderBy(x=>x.Key)){
                Need(interval.Key>=0&&interval.Value>=interval.Key&&!double.IsInfinity(interval.Value)&&interval.Value<=endTime+0.002,"Invalid silence interval.");
                double from=interval.Key<=0.000001?0:interval.Key+pad;
                double to=interval.Value>=endTime-0.000001?endTime:interval.Value-pad;
                long a=Math.Max(0,(long)Math.Ceiling(from*rate-1e-7)),b=Math.Min(p.Count,(long)Math.Floor(to*rate+1e-7));
                if(b<=a||b<=cursor)continue;
                if(a>cursor)p.Keep.Add(new KeyValuePair<long,long>(cursor,a));
                cursor=Math.Max(cursor,b);
            }
            if(cursor<p.Count)p.Keep.Add(new KeyValuePair<long,long>(cursor,p.Count));
            Need(p.Kept>0&&p.Kept<p.Count,"No nonempty cut result (no removable silence or entire source silent).");
            Need(p.Keep.Count<=(p.Video?512:64),"Too many retained intervals (512 video, 64 audio-only); increase minimum silence duration.");
            return p;
        }
        static string Graph(CutPlan p){
            int n=p.Keep.Count,spf=p.SamplesPerUnit;
            if(p.Video){
                // Fixed-size audio blocks contain exactly one frame's samples.
                // Both streams use the same frame-index selection, so no large
                // fan-out/concat queue and no sample-boundary approximation.
                string expr=String.Join("+",p.Keep.Select(k=>"between(n,"+k.Key+","+(k.Value-1)+")").ToArray());
                return "[0:v:0]select='"+expr+"',settb=1/"+p.Fps+",setpts=N,setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709[vout];"+
                    "[0:a:0]asetnsamples=n="+spf+":p=0,aselect='"+expr+"',asetpts=N/SR/TB[aout]";
            }
            var b=new StringBuilder();
            foreach(bool video in p.Video?new[]{true,false}:new[]{false}){
                string type=video?"v":"a",input="[0:"+type+":0]";
                if(n>1){b.Append(input+(video?"split=":"asplit=")+n);for(int i=0;i<n;i++)b.Append("["+type+"i"+i+"]");b.Append(';');}
                for(int i=0;i<n;i++){
                    var k=p.Keep[i];
                    b.Append(n==1?input:"["+type+"i"+i+"]");
                    b.Append(video?"trim=start_frame="+k.Key+":end_frame="+k.Value+",setpts=PTS-STARTPTS":"atrim=start_sample="+(k.Key*spf)+":end_sample="+(k.Value*spf)+",asetpts=PTS-STARTPTS");
                    b.Append("["+type+"s"+i+"];");
                }
                for(int i=0;i<n;i++)b.Append("["+type+"s"+i+"]");
                if(n>1)b.Append("concat=n="+n+":v="+(video?"1:a=0":"0:a=1")+",");
                b.Append(video?"settb=1/"+p.Fps+",setpts=N,setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709":"asetpts=N/SR/TB");
                b.Append("["+type+"out];");
            }
            return b.ToString().TrimEnd(';');
        }
        public static string CutSilence(TCtx c,string path){
            Toolkit.CheckCancel(c.Cancel);path=Local(path);double db=c.N("db"),dur=c.N("dur"),pad=c.N("pad");
            Need(db>=-90&&db<=-10&&dur>=0.1&&dur<=30&&pad>=0&&pad<=5,"Invalid silence cut settings.");
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                var p=Inspect(path,c.Cancel);
                Select(p,Toolkit.Silences(path,db,dur,c.Cancel,vp=>c.Progress(vp*0.3)),pad);
                c.Log("Keep "+p.Keep.Count+" intervals; "+Fx.F(p.Kept/(double)p.UnitsPerSecond)+" s of "+Fx.F(p.Count/(double)p.UnitsPerSecond)+" s. Lossless re-encode, no stream-copy splice.");
                foreach(var k in p.Keep)c.Log("Keep "+Fx.F(k.Key/(double)p.UnitsPerSecond)+" – "+Fx.F(k.Value/(double)p.UnitsPerSecond));
                string output=Fx.OutPath(path,"silence cut",p.Video?".mkv":".mka"),dir=Path.GetDirectoryName(output),temp=Path.Combine(dir,".forge-"+Guid.NewGuid().ToString("N")+(p.Video?".mkv":".mka"));
                string graph=Path.Combine(dir,".forge-"+Guid.NewGuid().ToString("N")+".txt");
                try{
                    long bytes=checked((p.Video?(long)p.Width*p.Height*2*p.Kept:0)+p.Kept*p.SamplesPerUnit*p.Channels*2+1048576);
                    Need(new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace>bytes,"Insufficient free space for lossless result.");
                    File.WriteAllText(graph,Graph(p),new UTF8Encoding(false));
                    string args="-protocol_whitelist file -f matroska -i "+Fx.Q(path)+" "+Fx.GraphFile(graph);
                    if(p.Video)args+=" -map \"[vout]\" -c:v ffv1 -pix_fmt yuv420p -fps_mode passthrough -field_order progressive -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709";
                    args+=" -map \"[aout]\" -c:a flac -sample_fmt s16 -sn -dn -map_metadata -1 -map_chapters -1 ";
                    Need(args.Length<24000,"Cut graph exceeds Windows argument limit.");
                    string err;int rc=Fx.Run(args+Fx.Q(temp),p.Kept/(double)p.UnitsPerSecond,vp=>c.Progress(0.3+vp*0.6),c.Log,c.Cancel,out err);
                    Toolkit.CheckCancel(c.Cancel);Need(rc==0&&File.Exists(temp),"Silence cut failed: "+err);
                    var q=Inspect(temp,c.Cancel);Need(q.Fps==p.Fps&&q.Width==p.Width&&q.Height==p.Height&&q.Channels==p.Channels&&q.Count==p.Kept,"Cut output geometry/frame/sample count mismatch.");
                    Toolkit.CheckCancel(c.Cancel);LocalQuickConvert.LocalDirectory(dir,false);File.Move(temp,output);c.Progress(1);return output;
                }finally{try{File.Delete(temp);}catch{}try{File.Delete(graph);}catch{}}
            }
        }
    }
}
