using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    // MP4/MOV chapter and metadata editor adapter. Reuses VerifiedMkv's
    // packet fingerprint, stream/tag checks and atomic-output convention.
    public static partial class VerifiedMkv
    {
        static readonly string[] Mp4Structural={"major_brand","minor_version","compatible_brands"};
        public static bool IsMp4(string p){return new[]{".mp4",".m4v",".mov"}.Contains(Path.GetExtension(p??"").ToLowerInvariant());}
        public static string EditorPath(string p){
            p=AdvancedRecovery.RequireLocalResource(p);
            if(!IsMp4(p))CheckPath(p);
            return p;
        }
        static bool EditorMutable(int i,string k,bool mp4){
            if(!SafeTagName(k)||Generated(k)||Mp4Structural.Contains(k,StringComparer.OrdinalIgnoreCase)||k.Equals("vendor_id",StringComparison.OrdinalIgnoreCase))return false;
            if(mp4&&i>=0)return k.Equals("language",StringComparison.OrdinalIgnoreCase)||k.Equals("handler_name",StringComparison.OrdinalIgnoreCase);
            return Mutable(i,k)||!PlaybackTags.Contains(k);
        }
        static List<Chapter> ParseFfmetadata(string text,double duration){
            var r=new List<Chapter>();Chapter c=null;double tb=0.001,start=double.NaN,end=double.NaN;
            Action finish=()=>{if(c==null)return;Need(start>=0&&end>start&&tb>0&&!Double.IsInfinity(tb),"Invalid FFmetadata chapter bounds.");c.Start=start*tb;c.End=end*tb;r.Add(c);};
            foreach(string raw in text.TrimStart('\uFEFF').Replace("\r","").Split('\n')){
                string line=raw.Trim();if(line.Length==0||line.StartsWith(";")||line.StartsWith("#"))continue;
                if(line.StartsWith("[")){finish();c=line=="[CHAPTER]"?new Chapter():null;tb=0.001;start=end=double.NaN;continue;}
                if(c==null)continue;int eq=line.IndexOf('=');if(eq<0)continue;
                string k=line.Substring(0,eq),val=line.Substring(eq+1);
                if(k=="TIMEBASE"){var parts=val.Split('/');Need(parts.Length==2,"Invalid FFmetadata timebase.");tb=Fx.D(parts[0])/Fx.D(parts[1]);}
                else if(k=="START")start=Fx.D(val);
                else if(k=="END")end=Fx.D(val);
                else if(k.Equals("title",StringComparison.OrdinalIgnoreCase))c.Title=Regex.Replace(val,@"\\(.)","$1");
            }
            finish();Need(r.Count>0,"No FFmetadata chapters.");return ValidateChapters(r,duration);
        }
        public static string ChaptersToFfmetadata(List<Chapter> ch,double duration){
            var b=new StringBuilder(";FFMETADATA1\n");
            foreach(var c in ValidateChapters(ch,duration))b.Append("[CHAPTER]\nTIMEBASE=1/1000\nSTART="+(long)Math.Round(c.Start*1000)+"\nEND="+(long)Math.Round(c.End*1000)+"\ntitle="+Esc(c.Title)+"\n");
            return b.ToString();
        }
        static object EditorMp4Probe(string p,out int chapterTrack){
            var d=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f mov -show_format -show_streams -show_chapters -show_data_hash sha256 -of json "+Fx.Q(p),60000));
            var streams=Arr(d,"streams");Need(streams!=null&&streams.Count>0,"Invalid MP4/MOV inventory.");
            chapterTrack=-1;
            var chapters=Arr(d,"chapters");
            for(int i=0;i<streams.Count;i++){
                var s=streams[i];string kind=S(s,"codec_type");Need((int)MiniJson.Num(s,"index",-1)==i,"Unexpected stream indexing.");
                if(kind=="data"){
                    // FFmpeg exposes its native QuickTime text chapter track as
                    // a trailing bin_data stream without independent packets.
                    var tags=Tags(s);string handler;tags.TryGetValue("handler_name",out handler);
                    Need(i==streams.Count-1&&chapters!=null&&chapters.Count>0&&S(s,"codec_name")=="bin_data"&&S(s,"codec_tag_string")=="text"&&handler=="SubtitleHandler"&&MiniJson.Num(s,"nb_frames",-1)==chapters.Count,"Unsupported independent MP4 data track.");
                    chapterTrack=i;
                }else Need(kind=="video"||kind=="audio"||kind=="subtitle","Unsupported MP4 stream type.");
            }
            if(chapterTrack>=0)streams.RemoveAt(chapterTrack);
            Need(streams.Count>0,"No media streams.");
            return d;
        }
        public static List<Tag> ReadEditorTags(string path,out List<string> streams){
            path=EditorPath(path);int chapterTrack;
            return ReadTagRows(IsMp4(path)?EditorMp4Probe(path,out chapterTrack):Probe(path),out streams,true,IsMp4(path));
        }
        public static string WriteEditorChapters(string input,List<Chapter> chapters,string output,Action<string> log,Func<bool> cancel){
            return IsMp4(input)?WriteMp4(input,output,chapters,new List<Tag>(),log,cancel,false):WriteChapters(input,chapters,output,log,cancel);
        }
        public static string WriteEditorTags(string input,List<Tag> edits,string output,Action<string> log,Func<bool> cancel){
            return IsMp4(input)?WriteMp4(input,output,null,edits,log,cancel,false):Write(input,output,null,edits,log,cancel,advanced:true);
        }
        public static string StripEditorTextTags(string input,string output,Action<string> log,Func<bool> cancel){
            return IsMp4(input)?WriteMp4(input,output,null,new List<Tag>(),log,cancel,true):StripTextTags(input,output,log,cancel);
        }
        static string WriteMp4(string input,string output,List<Chapter> chapters,List<Tag> edits,Action<string> log,Func<bool> cancel,bool strip){
            input=EditorPath(input);output=Path.GetFullPath(output);
            string dir=LocalQuickConvert.LocalDirectory(Path.GetDirectoryName(output),false);
            Need(IsMp4(input)&&Path.GetExtension(input).Equals(Path.GetExtension(output),StringComparison.OrdinalIgnoreCase)&&!File.Exists(output)&&!Directory.Exists(output)&&output.Substring(2).IndexOf(':')<0,"Choose a new output with the same MP4/MOV extension.");
            Toolkit.CheckCancel(cancel);
            using(var locked=new FileStream(input,FileMode.Open,FileAccess.Read,FileShare.Read)){
                int chapterTrack;var before=EditorMp4Probe(input,out chapterTrack);var streams=Arr(before,"streams");
                double duration=MiniJson.Num(Get(before,"format"),"duration",0);var old=Toolkit.ReadChapters(input);
                var target=chapters==null?old:ValidateChapters(chapters,duration);
                if(strip){Need(edits.Count==0&&chapters==null,"Mixed metadata operation.");edits=Tags(Get(before,"format")).Where(x=>EditorMutable(-1,x.Key,true)).Select(x=>new Tag{Key=x.Key,Value=""}).ToList();}
                var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var t in edits){
                    Need(t.Stream>=-1&&t.Stream<streams.Count&&keys.Add(t.Stream+":"+t.Key),"Invalid or duplicate tag.");
                    string flag=FlagName(t.Key);
                    if(flag!=null){Need(t.Stream>=0&&EditableFlag(S(streams[t.Stream],"codec_type"),flag)&&(t.Value=="0"||t.Value=="1"),"Unsupported track flag.");continue;}
                    Need(EditorMutable(t.Stream,t.Key,true)&&t.Value!=null&&t.Value.Length<=4096&&t.Value.IndexOf('\0')<0,"Invalid MP4 editable tag: "+t.Key);
                    if(t.Key.Equals("language",StringComparison.OrdinalIgnoreCase))Need(Regex.IsMatch(t.Value??"",@"^[A-Za-z]{3}$"),"MP4 language requires a three-letter code.");
                    if(t.Key.Equals("handler_name",StringComparison.OrdinalIgnoreCase))Need(t.Value!="","MP4 track name cannot be empty.");
                }
                string tmp=Path.Combine(dir,".forge-"+Guid.NewGuid().ToString("N")+Path.GetExtension(output)),meta=null;
                try{
                    var args=new StringBuilder("-copyts -protocol_whitelist file -f mov -i "+Fx.Q(input));
                    // Always regenerate the chapter representation, never copy
                    // the muxer's internal text track as independent data.
                    if(target.Count>0){meta=Fx.Temp("toolbox",".ffmeta");File.WriteAllText(meta,ChapterFile(target),new UTF8Encoding(false));args.Append(" -protocol_whitelist file -f ffmetadata -i "+Fx.Q(meta));}
                    args.Append(" -map 0");if(chapterTrack>=0)args.Append(" -map -0:"+chapterTrack);
                    args.Append(" -map_metadata 0 -map_chapters "+(meta==null?"-1":"1")+" -c copy -avoid_negative_ts disabled");
                    // Match the verified MKV route: ffmetadata stores chapter times only.
                    // FFmpeg treats a final escaped backslash as line continuation in titles.
                    for(int k=0;k<target.Count;k++)args.Append(" -metadata:c:"+k+" "+Fx.Q("title="+target[k].Title));
                    // Preserve arbitrary existing mdta keys even for a chapter-only write.
                    args.Append(" -movflags +use_metadata_tags");
                    foreach(var t in edits.Where(t=>FlagName(t.Key)==null))args.Append((t.Stream<0?" -metadata ":" -metadata:s:"+t.Stream+" ")+Fx.Q(t.Key+"="+t.Value));
                    for(int i=0;i<streams.Count;i++){
                        var flags=Dispositions(streams[i],i,edits).Where(x=>Convert.ToString(x.Value)=="1").Select(x=>x.Key).ToArray();
                        args.Append(" -disposition:"+i+" "+(flags.Length==0?"0":String.Join("+",flags)));
                    }
                    Need(args.Length<24000,"Too many metadata arguments.");
                    if(log!=null)log("Hashing original MP4/MOV packets…");
                    var hash=PacketHashes(input,cancel,mp4:true,chapterTrack:chapterTrack);
                    string error;int rc=Fx.Run(args+" "+Fx.Q(tmp),duration,null,log,cancel,out error);
                    Toolkit.CheckCancel(cancel);Need(rc==0&&File.Exists(tmp),"MP4 remux failed: "+error);
                    int newChapterTrack;var after=EditorMp4Probe(tmp,out newChapterTrack);
                    EqualStreams(before,after,edits,mp4:true);
                    EqualChapters(target,Toolkit.ReadChapters(tmp));
                    var check=PacketHashes(tmp,cancel,mp4:true,chapterTrack:newChapterTrack);
                    Need(hash.Count==check.Count&&hash.All(x=>check.ContainsKey(x.Key)&&check[x.Key]==x.Value),"MP4 media packet or timestamp changed; output rejected.");
                    Toolkit.CheckCancel(cancel);File.Move(tmp,output);return output;
                }finally{try{File.Delete(tmp);}catch{}if(meta!=null)try{File.Delete(meta);}catch{}}
            }
        }
    }
}
