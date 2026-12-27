using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    public abstract class VerifiedEditor : Form
    {
        volatile bool busy,cancel;
        Control grid,top,save,stop;
        protected bool Busy {get{return busy;}}
        protected abstract void Log(string s);
        protected void Guard(Action a){try{a();}catch(Exception ex){Log("Error: "+ex.Message);}}
        protected void BindEditor(Control g,Control t,Control s,Control c){grid=g;top=t;save=s;stop=c;}
        protected void CancelWrite(){cancel=true;stop.Enabled=false;Log("Cancelling…");}
        protected override void OnFormClosing(FormClosingEventArgs e){if(busy){CancelWrite();e.Cancel=true;}base.OnFormClosing(e);}
        void Post(Action a){try{if(!IsDisposed&&IsHandleCreated)BeginInvoke((Action)(()=>{if(!IsDisposed)a();}));}catch(InvalidOperationException){}}
        protected void StartWrite(Func<Action<string>,Func<bool>,string> work)
        {
            if(busy)return;busy=true;cancel=false;grid.Enabled=top.Enabled=save.Enabled=false;stop.Enabled=true;
            new Thread(()=>{
                try{string p=work(s=>Post(()=>Log(s)),()=>cancel);Post(()=>Log("Verified copy: "+p));}
                catch(OperationCanceledException){Post(()=>Log("Cancelled; no incomplete output kept."));}
                catch(Exception ex){Post(()=>Log("Failed: "+ex.Message));}
                finally{Post(()=>{busy=false;grid.Enabled=top.Enabled=save.Enabled=true;stop.Enabled=false;});}
            }){IsBackground=true}.Start();
        }
        protected static void StyleGrid(DataGridView g)
        {
            g.EnableHeadersVisualStyles=false;g.GridColor=Theme.Border;
            g.ColumnHeadersDefaultCellStyle.BackColor=Theme.Panel;g.ColumnHeadersDefaultCellStyle.ForeColor=Theme.Text;
            g.DefaultCellStyle.BackColor=Theme.Card;g.DefaultCellStyle.ForeColor=Theme.Text;
            g.DefaultCellStyle.SelectionBackColor=Theme.Selection;g.DefaultCellStyle.SelectionForeColor=Theme.Text;
        }
    }

    public static partial class VerifiedMkv
    {
        public sealed class Tag {public int Stream=-1; public string Type="",Key="",Value="";}
        static readonly HashSet<string> Global=new HashSet<string>(new[]{"title","artist","album","date","genre","comment","description","copyright","encoded_by"},StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Track=new HashSet<string>(new[]{"title","language"},StringComparer.OrdinalIgnoreCase);
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        static Dictionary<string,object> Obj(object o){return o as Dictionary<string,object>??new Dictionary<string,object>();}
        static List<object> Arr(object o,string key){object x;return Obj(o).TryGetValue(key,out x)?x as List<object>:null;}
        static object Get(object o,string key){object x;return Obj(o).TryGetValue(key,out x)?x:null;}
        static string S(object o,string k){return MiniJson.Str(o,k)??"";}
        static string F(double d){return Fx.F(d);}
        public static void CheckPath(string p)
        {
            Need(!string.IsNullOrEmpty(p)&&Path.IsPathRooted(p)&&File.Exists(p)&&Path.GetExtension(p).Equals(".mkv",StringComparison.OrdinalIgnoreCase),"Only existing local MKV files are enabled.");
            AdvancedRecovery.RequireLocalResource(p);
        }
        static object Probe(string p)
        {
            var d=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f matroska -show_format -show_streams -show_chapters -show_data_hash sha256 -of json "+Fx.Q(p),60000));
            Need(d!=null&&Arr(d,"streams")!=null,"Invalid or oversized stream inventory.");return d;
        }
        static bool Mutable(int index,string key){return (index<0?Global:Track).Contains(key);}
        // Dispositions are stream flags, not Matroska text metadata.
        static string FlagName(string key){
            if(string.Equals(key,"disposition:default",StringComparison.OrdinalIgnoreCase))return "default";
            if(string.Equals(key,"disposition:forced",StringComparison.OrdinalIgnoreCase))return "forced";
            return null;
        }
        static bool EditableFlag(string kind,string flag){
            return flag=="default"&&(kind=="video"||kind=="audio"||kind=="subtitle")||flag=="forced"&&kind=="subtitle";
        }
        static Dictionary<string,object> Dispositions(object stream,int index,List<Tag> edits){
            var result=new Dictionary<string,object>(Obj(Get(stream,"disposition")));
            foreach(var t in edits.Where(t=>t.Stream==index&&FlagName(t.Key)!=null)){
                string flag=FlagName(t.Key);
                Need(EditableFlag(S(stream,"codec_type"),flag)&&result.ContainsKey(flag),"Unsupported disposition for this track.");
                Need(t.Value=="0"||t.Value=="1","Disposition values must be 0 or 1.");
                result[flag]=t.Value=="1"?1:0;
            }
            return result;
        }
        static bool Generated(string k){return k.Equals("encoder",StringComparison.OrdinalIgnoreCase)||k.Equals("duration",StringComparison.OrdinalIgnoreCase);}
        // Do not remove playback-relevant track metadata, attachment file
        // names/types, chapter data or codec-side metadata. This is not a
        // privacy scrub of the encoded media.
        static readonly HashSet<string> PlaybackTags=new HashSet<string>(new[]{"language","filename","mimetype","stereo_mode","alpha_mode","rotate","rotation","projection","handler_name","codec_name","codec_id","timecode","display_matrix","field_order","color_range","color_space","color_transfer","color_primaries","sample_aspect_ratio"},StringComparer.OrdinalIgnoreCase);
        static bool SafeTagName(string key){return !String.IsNullOrEmpty(key)&&Regex.IsMatch(key,@"\A[A-Za-z0-9_][A-Za-z0-9_. -]{0,127}\z");}
        static bool StripTextKey(int index,string key){return !Generated(key)&&!PlaybackTags.Contains(key);}
        static List<Tag> TextRemovals(object inv){
            var edits=new List<Tag>();
            foreach(var kv in Tags(Get(inv,"format")).Where(x=>StripTextKey(-1,x.Key))){
                Need(SafeTagName(kv.Key),"Unsupported metadata key for stripping: "+kv.Key);
                edits.Add(new Tag{Stream=-1,Key=kv.Key,Value=""});
            }
            foreach(var stream in Arr(inv,"streams")){
                if(S(stream,"codec_type")=="attachment")continue;
                int index=(int)MiniJson.Num(stream,"index",-1);
                foreach(var kv in Tags(stream).Where(x=>StripTextKey(index,x.Key))){
                    Need(SafeTagName(kv.Key),"Unsupported metadata key for stripping: "+kv.Key);
                    edits.Add(new Tag{Stream=index,Key=kv.Key,Value=""});
                }
            }
            Need(edits.Count<=1000,"Too many text tags for this route.");return edits;
        }
        static Dictionary<string,string> Tags(object o)
        {
            var r=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var x in Obj(Get(o,"tags")))r.Add(x.Key,Convert.ToString(x.Value,Fx.IC));return r;
        }
        public static List<Tag> ReadTags(string path,out List<string> streams){CheckPath(path);return ReadTagRows(Probe(path),out streams,false,false);}
        static List<Tag> ReadTagRows(object d,out List<string> streams,bool advanced,bool mp4)
        {
            streams=new List<string>();var r=new List<Tag>();
            foreach(var kv in Tags(Get(d,"format")).Where(kv=>advanced?EditorMutable(-1,kv.Key,mp4):Global.Contains(kv.Key)))r.Add(new Tag{Key=kv.Key.ToLowerInvariant(),Value=kv.Value,Type="file"});
            foreach(var s in Arr(d,"streams")) {
                int i=(int)MiniJson.Num(s,"index",-1);string kind=S(s,"codec_type");
                streams.Add("#"+i+" "+kind+" ("+S(s,"codec_name")+")");
                if(kind=="attachment")continue;
                foreach(var kv in Tags(s).Where(kv=>advanced?EditorMutable(i,kv.Key,mp4):Track.Contains(kv.Key)))r.Add(new Tag{Stream=i,Key=kv.Key.ToLowerInvariant(),Value=kv.Value,Type=kind});
                foreach(var kv in Obj(Get(s,"disposition")).Where(kv=>EditableFlag(kind,kv.Key)))
                    r.Add(new Tag{Stream=i,Key="disposition:"+kv.Key,Value=Convert.ToString(kv.Value,Fx.IC),Type=kind});
            }return r;
        }
        public static double ParseTime(string text)
        {
            var s=(text??"").Trim();Need(Regex.IsMatch(s,@"^(?:\d+:){0,2}\d+(?:\.\d{1,3})?$"),"Invalid chapter time: "+s);
            var parts=s.Split(':');double t=0;
            for(int i=0;i<parts.Length;i++){double n=Fx.D(parts[i]);Need(n>=0&&!double.IsInfinity(n)&&(i==0||n<60),"Invalid chapter time: "+s);t=t*60+n;}
            return t;
        }
        public static List<Chapter> ParseText(string text,double duration)
        {
            Need(text!=null&&text.Length<=1048576&&duration>0,"Choose a source before importing (maximum 1 MiB).");
            if(text.TrimStart('\uFEFF').StartsWith(";FFMETADATA1",StringComparison.Ordinal))return ParseFfmetadata(text,duration);
            var r=new List<Chapter>();var numbered=new Dictionary<int,Chapter>();
            foreach(var raw in text.Replace("\r","").Split('\n')){
                string line=raw.Trim();if(line.Length==0)continue;
                var m=Regex.Match(line,@"^CHAPTER(\d+)(NAME)?=(.*)$",RegexOptions.IgnoreCase);
                if(m.Success){
                    int id=int.Parse(m.Groups[1].Value);Chapter c;
                    if(!numbered.TryGetValue(id,out c)){c=new Chapter{Start=double.NaN};numbered.Add(id,c);r.Add(c);}
                    if(m.Groups[2].Success)c.Title=m.Groups[3].Value;else c.Start=ParseTime(m.Groups[3].Value);
                }else{
                    m=Regex.Match(line,@"^((?:\d+:){1,2}\d{2}(?:\.\d{1,3})?)\s+[-–]?\s*(.+)$");
                    Need(m.Success,"Unsupported chapter text line: "+line);
                    r.Add(new Chapter{Start=ParseTime(m.Groups[1].Value),Title=m.Groups[2].Value});
                }
            }
            if(numbered.Count>0)r=numbered.Values.ToList(); // upstream smart chapter text may also contain YouTube lines
            Need(r.Count>0&&r.Count<=10000,"No chapters or too many chapters.");
            r=r.OrderBy(c=>c.Start).ToList();for(int i=0;i<r.Count;i++)r[i].End=i+1<r.Count?r[i+1].Start:duration;
            ValidateChapters(r,duration);return r;
        }
        public static string ChaptersToText(List<Chapter> ch)
        {
            var b=new StringBuilder();int i=1;
            foreach(var c in ch.OrderBy(x=>x.Start)){
                Need(c.Title!=null&&c.Title.IndexOfAny(new[]{'\r','\n','\0'})<0,"Chapter title cannot contain line breaks in OGM export.");
                string id="CHAPTER"+(i++).ToString("00");b.Append(id+"="+Fx.Time(c.Start)+"\n"+id+"NAME="+c.Title+"\n");
            }return b.ToString();
        }
        static List<Chapter> ValidateChapters(List<Chapter> input,double duration)
        {
            Need(input!=null&&input.Count<=10000&&duration>0,"Invalid chapter list or source duration.");
            var list=input.OrderBy(x=>x.Start).Select(x=>new Chapter{Start=Math.Round(x.Start*1000)/1000,End=Math.Round(x.End*1000)/1000,Title=x.Title??""}).ToList();
            double last=0;
            foreach(var c in list){
                Need(c.Start>=last&&c.End>c.Start&&c.End<=duration+0.001,"Chapters must be ordered, nonoverlapping and inside the file.");
                Need(c.Title.Length<=4096&&c.Title.IndexOfAny(new[]{'\r','\n','\0'})<0,"Invalid chapter title.");
                last=c.End;
            }return list;
        }
        static string Esc(string s){return s.Replace("\\","\\\\").Replace("=","\\=").Replace(";","\\;").Replace("#","\\#");}
        static string ChapterFile(List<Chapter> list)
        {
            var b=new StringBuilder(";FFMETADATA1\n");
            foreach(var c in list)b.Append("[CHAPTER]\nTIMEBASE=1/1000\nSTART="+(long)Math.Round(c.Start*1000)+"\nEND="+(long)Math.Round(c.End*1000)+"\n");
            return b.ToString();
        }
        static void EqualChapters(List<Chapter> a,List<Chapter> b)
        {
            Need(a.Count==b.Count,"Chapter count changed unexpectedly.");
            for(int i=0;i<a.Count;i++)Need(Math.Abs(a[i].Start-b[i].Start)<=0.001&&Math.Abs(a[i].End-b[i].End)<=0.001&&a[i].Title==b[i].Title,"Chapter values differ after remux.");
        }

        // Streaming packet fingerprint; per-stream order, exact integer PTS/DTS/duration and data hashes.
        // Container interleaving is not part of the comparison. Never buffer the packet list.
        internal static Dictionary<int,string> PacketHashes(string path,Func<bool> cancel,int changedVideo=-1,int indexOffset=0,bool mp4=false,int chapterTrack=-1)
        {
            Toolkit.CheckCancel(cancel);
            var sha=new Dictionary<int,SHA256>();var result=new Dictionary<int,string>();
            var psi=new ProcessStartInfo(Runner.FFprobe,"-v error -protocol_whitelist file -f "+(mp4?"mov":"matroska")+" -show_packets -show_data_hash sha256 -show_entries packet=stream_index,pts,dts,duration,size,flags,data_hash -of compact=p=0:nk=0 "+Fx.Q(path)){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            using(var p=Process.Start(psi)){
                var errors=p.StandardError.ReadToEndAsync();
                try{
                    for(;;){
                        var task=p.StandardOutput.ReadLineAsync();
                        while(!task.Wait(200))Toolkit.CheckCancel(cancel);
                        string line=task.Result;if(line==null)break;Toolkit.CheckCancel(cancel);
                        var m=Regex.Match(line,@"(?:^|\|)stream_index=(\d+)(?:\||$)");
                        Need(m.Success&&line.Contains("data_hash=SHA256:"),"Packet fingerprint missing.");
                        int index=int.Parse(m.Groups[1].Value);SHA256 h;
                        Need(index!=chapterTrack,"Chapter-like data track exposes independent packets; refusing to discard it.");
                        if(indexOffset!=0)line=line.Substring(0,m.Groups[1].Index)+(index+indexOffset).ToString(Fx.IC)+line.Substring(m.Groups[1].Index+m.Groups[1].Length);
                        if(index==changedVideo)line=Regex.Replace(line,@"(?:^|\|)(?:size|data_hash)=[^|]*","");
                        if(!sha.TryGetValue(index,out h)){h=SHA256.Create();sha.Add(index,h);}
                        byte[] bytes=Encoding.UTF8.GetBytes(line+"\n");h.TransformBlock(bytes,0,bytes.Length,bytes,0);
                    }
                    while(!p.WaitForExit(200))Toolkit.CheckCancel(cancel);
                    Need(errors.Wait(5000)&&p.ExitCode==0,"Packet probe failed.");
                    foreach(var x in sha){x.Value.TransformFinalBlock(new byte[0],0,0);result.Add(x.Key,Convert.ToBase64String(x.Value.Hash));}
                    Need(result.Count>0,"No packets to verify.");return result;
                }finally{if(!p.HasExited){try{p.Kill();p.WaitForExit(5000);}catch{}}foreach(var h in sha.Values)h.Dispose();}
            }
        }
        internal static void VerifyCopiedAudio(string input,string output,Func<bool> cancel,int audioCount)
        {
            var before=PacketHashes(input,cancel);var after=PacketHashes(output,cancel);
            Need(before.Count==audioCount+1&&after.Count==before.Count,"Stream packet inventory changed.");
            for(int i=1;i<=audioCount;i++)Need(before.ContainsKey(i)&&after.ContainsKey(i)&&before[i]==after[i],"Audio packet data or timing changed for track "+i);
        }
        internal static string AudioDispositionArgs(string input,int count,int inputIndex=1)
        {
            var streams=Arr(Probe(input),"streams");
            Need(streams.Count==count+1,"Unexpected audio stream inventory.");
            var args=new StringBuilder();
            for(int i=1;i<=count;i++){
                Need(S(streams[i],"codec_type")=="audio","Unexpected non-audio stream.");
                var flags=Obj(Get(streams[i],"disposition")).Where(kv=>Convert.ToString(kv.Value,Fx.IC)=="1").Select(kv=>kv.Key).ToArray();
                Need(flags.All(x=>Regex.IsMatch(x,@"\A[a-z_]+\z")),"Invalid disposition flag.");
                args.Append(" -disposition:a:").Append(i-1).Append(' ').Append(flags.Length==0?"0":String.Join("+",flags));
                // Explicit per-stream mapping keeps user track tags even though global metadata is dropped.
                args.Append(" -map_metadata:s:a:").Append(i-1).Append(" ").Append(inputIndex).Append(":s:a:").Append(i-1);
            }
            return args.ToString();
        }
        internal static void VerifyResumeAudioMetadata(string input,string output,int count)
        {
            var before=Arr(Probe(input),"streams");var after=Arr(Probe(output),"streams");
            Need(before.Count==count+1&&after.Count==count+1,"Audio stream inventory changed.");
            for(int i=1;i<=count;i++){
                foreach(var k in new[]{"index","codec_type","codec_name","time_base","extradata_hash","sample_rate","channels","channel_layout","sample_fmt","start_time"})
                    Need(S(before[i],k)==S(after[i],k),"Copied audio stream "+i+" changed: "+k);
                var a=Obj(Get(before[i],"disposition"));var b=Obj(Get(after[i],"disposition"));
                Need(a.Count==b.Count&&a.All(v=>b.ContainsKey(v.Key)&&Convert.ToString(v.Value)==Convert.ToString(b[v.Key])),"Copied audio disposition changed: "+i);
                EqualTags(before[i],after[i],i,new List<Tag>());
            }
        }
        static void EqualTags(object before,object after,int index,List<Tag> edits,bool mp4=false)
        {
            var expected=Tags(before);var actual=Tags(after);
            if(mp4&&index<0)foreach(var k in Mp4Structural){expected.Remove(k);actual.Remove(k);}
            foreach(var t in edits.Where(t=>t.Stream==index&&FlagName(t.Key)==null)){if(t.Value=="")expected.Remove(t.Key);else expected[t.Key]=t.Value;}
            foreach(var kv in expected)if(!Generated(kv.Key)){
                string val;Need(actual.TryGetValue(kv.Key,out val)&&val==kv.Value,"Tag changed or missing: "+index+" "+kv.Key);
            }
            foreach(var kv in actual)if(!Generated(kv.Key))Need(expected.ContainsKey(kv.Key),"Unexpected tag: "+index+" "+kv.Key);
        }
        static void EqualStreams(object a,object b,List<Tag> edits,int changedVideo=-1,bool mp4=false)
        {
            var x=Arr(a,"streams");var y=Arr(b,"streams");Need(x.Count==y.Count,"Stream count changed.");
            for(int i=0;i<x.Count;i++){
                foreach(var k in new[]{"index","codec_name","codec_type","time_base","extradata_hash","pix_fmt","width","height","sample_rate","channels","channel_layout","color_range","color_space","color_transfer","color_primaries","field_order"})
                    if(i!=changedVideo||k!="extradata_hash")Need(S(x[i],k)==S(y[i],k),"Stream "+i+" changed: "+k);
                var da=Dispositions(x[i],i,edits);var db=Obj(Get(y[i],"disposition"));
                Need(da.Count==db.Count&&da.All(v=>db.ContainsKey(v.Key)&&Convert.ToString(v.Value)==Convert.ToString(db[v.Key])),"Stream dispositions changed.");
                if(S(x[i],"codec_type")=="attachment")Need(S(x[i],"extradata_hash")!="","Attachment hash unavailable.");
                EqualTags(x[i],y[i],i,edits,mp4);
                if(mp4){foreach(string k in new[]{"codec_tag_string","sample_aspect_ratio","profile","level"})Need(S(x[i],k)==S(y[i],k),"MP4 stream property changed: "+k);Need(MiniJson.Write(Get(x[i],"side_data_list"),false)==MiniJson.Write(Get(y[i],"side_data_list"),false),"MP4 stream side data changed.");}
            }
            EqualTags(Get(a,"format"),Get(b,"format"),-1,edits,mp4);
        }
        public static string WriteChapters(string input,List<Chapter> chapters,string output,Action<string> log,Func<bool> cancel)
        {
            return Write(input,output,chapters,new List<Tag>(),log,cancel);
        }
        public static string WriteTags(string input,List<Tag> edits,string output,Action<string> log,Func<bool> cancel)
        {
            return Write(input,output,null,edits,log,cancel);
        }
        public static string StripTextTags(string input,string output,Action<string> log,Func<bool> cancel)
        {
            CheckPath(input);
            using(var locked=new FileStream(input,FileMode.Open,FileAccess.Read,FileShare.Read))
                return Write(input,output,null,new List<Tag>(),log,cancel,false,false,true);
        }
        static object DvRecord(object stream){
            var list=Arr(stream,"side_data_list");
            return list==null?null:list.FirstOrDefault(v=>S(v,"side_data_type")=="DOVI configuration record");
        }
        static int DvVideo(object inventory){
            var vs=Arr(inventory,"streams").Where(stream=>S(stream,"codec_type")=="video").ToList();
            Need(vs.Count==1,"Dolby Vision removal requires exactly one video stream.");
            var v=vs[0];var record=DvRecord(v);
            Need(S(v,"codec_name")=="hevc"&&S(v,"pix_fmt")=="yuv420p10le"&&S(v,"color_primaries")=="bt2020"&&S(v,"color_transfer")=="smpte2084"&&S(v,"color_space")=="bt2020nc"&&S(v,"color_range")=="tv","Dolby Vision removal requires tagged limited-range PQ HEVC 10-bit 4:2:0.");
            Need(record!=null&&MiniJson.Num(record,"dv_profile",-1)==8&&MiniJson.Num(record,"dv_bl_signal_compatibility_id",-1)==1&&MiniJson.Num(record,"rpu_present_flag",-1)==1&&MiniJson.Num(record,"el_present_flag",-1)==0&&MiniJson.Num(record,"bl_present_flag",-1)==1,"Only single-layer Dolby Vision profile 8.1 (HDR10 compatible) is supported.");
            return (int)MiniJson.Num(v,"index",-1);
        }
        static string VerifyVideoHash(string path,bool decoded,Func<bool> cancel){
            Toolkit.CheckCancel(cancel);
            string args="-hide_banner -nostdin -xerror -loglevel error -protocol_whitelist file -f matroska -i "+Fx.Q(path)+" -map 0:v:0 -an -sn "+
                (decoded?"-c:v rawvideo -pix_fmt yuv420p10le -fps_mode passthrough ":"-c:v copy -bsf:v dovi_rpu=strip=1 ")+ "-f hash -hash sha256 pipe:1";
            var psi=new ProcessStartInfo(Runner.FFmpeg,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var proc=Process.Start(psi)){
                var o=proc.StandardOutput.ReadToEndAsync();var e=proc.StandardError.ReadToEndAsync();
                try{while(!proc.WaitForExit(200))Toolkit.CheckCancel(cancel);proc.WaitForExit();Toolkit.CheckCancel(cancel);
                    string hash=o.Result.Trim();Need(proc.ExitCode==0&&string.IsNullOrWhiteSpace(e.Result)&&Regex.IsMatch(hash,@"^SHA256=[0-9a-fA-F]{64}$"),"Video verification failed: "+e.Result);
                    return hash;
                }finally{if(!proc.HasExited){try{proc.Kill();proc.WaitForExit(5000);}catch{}}}
            }
        }
        static void VerifyNoDv(string path,Func<bool> cancel){
            var psi=new ProcessStartInfo(Runner.FFprobe,"-v error -protocol_whitelist file -f matroska -select_streams v:0 -show_frames -show_entries frame=pts:frame_side_data=side_data_type -of compact=p=1:nk=0 "+Fx.Q(path)){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var proc=Process.Start(psi)){
                var e=proc.StandardError.ReadToEndAsync();long frames=0;
                try{for(;;){var t=proc.StandardOutput.ReadLineAsync();while(!t.Wait(200))Toolkit.CheckCancel(cancel);string line=t.Result;if(line==null)break;Toolkit.CheckCancel(cancel);
                    Need(line.IndexOf("Dolby Vision",StringComparison.OrdinalIgnoreCase)<0&&line.IndexOf("DOVI",StringComparison.OrdinalIgnoreCase)<0,"Dolby Vision frame metadata remains.");
                    if(line.StartsWith("frame|"))frames++;
                }while(!proc.WaitForExit(200))Toolkit.CheckCancel(cancel);Need(proc.ExitCode==0&&string.IsNullOrWhiteSpace(e.Result)&&frames>0,"Output frame metadata scan failed.");
                }finally{if(!proc.HasExited){try{proc.Kill();proc.WaitForExit(5000);}catch{}}}
            }
        }
        // Candidate HDR10+ path: edit only an FFmpeg-generated, CRC-disabled temporary
        // MKV. Retaining non-HDR10+ SEI and adding equal-length filler avoids
        // rebuilding EBML, changing timestamps or deleting unrelated messages.
        static int HdrVideo(object inventory){
            var vs=Arr(inventory,"streams").Where(stream=>S(stream,"codec_type")=="video").ToList();
            Need(vs.Count==1,"HDR10+ removal requires exactly one video stream.");
            var v=vs[0];
            Need(S(v,"codec_name")=="hevc"&&S(v,"pix_fmt")=="yuv420p10le"&&S(v,"color_primaries")=="bt2020"&&S(v,"color_transfer")=="smpte2084"&&S(v,"color_space")=="bt2020nc"&&S(v,"color_range")=="tv","HDR10+ removal requires tagged limited-range PQ HEVC 10-bit 4:2:0.");
            Need(DvRecord(v)==null,"Combined Dolby Vision / HDR10+ is not enabled.");
            return (int)MiniJson.Num(v,"index",-1);
        }
        static void VerifyHdrFrames(string path,bool expected,Func<bool> cancel){
            var psi=new ProcessStartInfo(Runner.FFprobe,"-v error -protocol_whitelist file -f matroska -select_streams v:0 -show_frames -show_entries frame=pts:frame_side_data=side_data_type -of compact=p=1:nk=0 "+Fx.Q(path)){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var proc=Process.Start(psi)){
                var e=proc.StandardError.ReadToEndAsync();long frames=0;bool found=false;
                try{
                    for(;;){var t=proc.StandardOutput.ReadLineAsync();while(!t.Wait(200))Toolkit.CheckCancel(cancel);string line=t.Result;if(line==null)break;Toolkit.CheckCancel(cancel);
                        if(line.StartsWith("frame|"))frames++;
                        if(line.IndexOf("HDR10+",StringComparison.OrdinalIgnoreCase)>=0||line.IndexOf("SMPTE2094-40",StringComparison.OrdinalIgnoreCase)>=0)found=true;
                        Need(line.IndexOf("Dolby Vision",StringComparison.OrdinalIgnoreCase)<0&&line.IndexOf("DOVI",StringComparison.OrdinalIgnoreCase)<0,"Combined Dolby Vision / HDR10+ is not enabled.");
                    }
                    while(!proc.WaitForExit(200))Toolkit.CheckCancel(cancel);
                    Need(proc.ExitCode==0&&string.IsNullOrWhiteSpace(e.Result)&&frames>0,"HDR frame metadata scan failed.");
                    Need(found==expected,expected?"No decoded HDR10+ metadata found.":"HDR10+ metadata remains.");
                }finally{if(!proc.HasExited){try{proc.Kill();proc.WaitForExit(5000);}catch{}}}
            }
        }
        static int SeiNumber(byte[] rbsp,ref int p){
            int value=0;
            for(;;){Need(p<rbsp.Length&&value<=rbsp.Length+255,"Malformed HEVC SEI message.");int b=rbsp[p++];value+=b;if(b!=255)return value;}
        }
        // Return a same-size length-prefixed replacement. Preserve the complete
        // encoded type/size and payload bytes of every unrelated SEI message.
        // Re-escape retained RBSP; fill the remaining region with a filler NAL.
        // No EBML or block length changes, and never drop an unrelated message.
        static byte[] HdrSeiReplacement(byte[] packet,int start,int size){
            var bytes=new List<byte>(size);int zeros=0;
            for(int i=start+2;i<start+size;i++){
                byte b=packet[i];
                if(zeros>=2&&b==3){Need(i+1<start+size&&packet[i+1]<=3,"Malformed HEVC SEI emulation prevention.");zeros=0;continue;}
                Need(zeros<2||b>2,"Missing HEVC SEI emulation prevention.");
                bytes.Add(b);zeros=b==0?zeros+1:0;
            }
            byte[] rbsp=bytes.ToArray();int p=0,hdr=0;
            var keep=new List<byte>();
            while(p<rbsp.Length&&!(p==rbsp.Length-1&&rbsp[p]==128)){
                int begin=p,type=SeiNumber(rbsp,ref p),n=SeiNumber(rbsp,ref p);
                Need(n>=0&&n<=rbsp.Length-p-1,"Malformed HEVC SEI payload length.");
                bool dynamic=type==4&&n>=7&&rbsp[p]==0xb5&&rbsp[p+1]==0&&rbsp[p+2]==0x3c&&rbsp[p+3]==0&&rbsp[p+4]==1&&rbsp[p+5]==4;
                p+=n;
                if(dynamic)hdr++;
                else for(int k=begin;k<p;k++)keep.Add(rbsp[k]);
            }
            Need(p==rbsp.Length-1&&rbsp[p]==128,"Malformed HEVC SEI trailing bits.");
            if(hdr==0)return null;
            var replacement=new byte[size+4];int offset=0;
            if(keep.Count>0){
                keep.Add(128);var escaped=new List<byte>(keep.Count);zeros=0;
                foreach(byte b in keep){
                    if(zeros>=2&&b<=3){escaped.Add(3);zeros=0;}
                    escaped.Add(b);zeros=b==0?zeros+1:0;
                }
                int retained=escaped.Count+2;
                Need(retained+4<=replacement.Length-7,"Not enough room for a verified filler NAL.");
                PutNalLength(replacement,0,retained);
                replacement[4]=packet[start];replacement[5]=packet[start+1];
                escaped.CopyTo(replacement,6);offset=retained+4;
            }
            int filler=replacement.Length-offset-4;Need(filler>=3,"Invalid filler NAL size.");
            PutNalLength(replacement,offset,filler);
            replacement[offset+4]=(byte)((packet[start]&129)|(38<<1));replacement[offset+5]=packet[start+1];
            for(int k=offset+6;k<replacement.Length-1;k++)replacement[k]=255;
            replacement[replacement.Length-1]=128;
            return replacement;
        }
        static void PutNalLength(byte[] data,int offset,int length){
            data[offset]=(byte)(length>>24);data[offset+1]=(byte)(length>>16);
            data[offset+2]=(byte)(length>>8);data[offset+3]=(byte)length;
        }
        sealed class HdrPatch {public long Offset;public byte[] Data;}
        static byte[] ReadBytes(FileStream file,int size){
            var data=new byte[size];int done=0;
            while(done<size){int n=file.Read(data,done,size-done);Need(n>0,"Truncated MKV packet.");done+=n;}
            return data;
        }
        static string PacketField(string line,string key){
            var m=Regex.Match(line,@"(?:^|\|)"+key+@"=([^|]+)(?:\||$)");
            Need(m.Success,"Missing video packet "+key+".");return m.Groups[1].Value;
        }
        static string HdrPacketHash(string path,bool patch,Func<bool> cancel){
            var patches=new List<HdrPatch>();long patchBytes=0;
            var psi=new ProcessStartInfo(Runner.FFprobe,"-v error -protocol_whitelist file -f matroska -select_streams v:0 -show_packets -show_data_hash sha256 -show_entries packet=pos,size,data_hash -of compact=p=0:nk=0 "+Fx.Q(path)){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            string result;
            using(var hash=SHA256.Create())using(var packetHash=SHA256.Create())
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var proc=Process.Start(psi)){
                var errors=proc.StandardError.ReadToEndAsync();long packets=0;
                try{
                    for(;;){
                        var t=proc.StandardOutput.ReadLineAsync();while(!t.Wait(200))Toolkit.CheckCancel(cancel);string line=t.Result;if(line==null)break;Toolkit.CheckCancel(cancel);
                        long pos;int size;
                        Need(long.TryParse(PacketField(line,"pos"),out pos)&&pos>=0&&pos<file.Length,"Video packet position unavailable.");
                        Need(int.TryParse(PacketField(line,"size"),out size)&&size>0&&size<=64*1024*1024,"Video packet size unsupported.");
                        file.Position=pos;int first=file.ReadByte(),mask=128,n=1;
                        Need(first>0,"Invalid MKV block header.");
                        while((first&mask)==0){mask>>=1;n++;Need(n<=8,"Invalid MKV track number.");}
                        file.Position=pos+n+2;int flags=file.ReadByte();
                        Need(flags>=0&&(flags&6)==0,"Laced MKV video packets are not enabled.");
                        long offset=file.Position;
                        Need(offset<=file.Length-size,"Video packet outside MKV.");
                        byte[] data=ReadBytes(file,size);
                        string actual="SHA256:"+BitConverter.ToString(packetHash.ComputeHash(data)).Replace("-","");
                        Need(actual.Equals(PacketField(line,"data_hash"),StringComparison.OrdinalIgnoreCase),"MKV packet offset/hash mismatch.");
                        for(int i=0;i<size;){
                            Need(size-i>=6,"Expected four-byte length-prefixed HEVC NAL.");
                            long length=((long)data[i]<<24)|((long)data[i+1]<<16)|((long)data[i+2]<<8)|data[i+3];i+=4;
                            Need(length>=2&&length<=size-i,"Invalid HEVC NAL length.");
                            int count=(int)length,type=(data[i]>>1)&63;
                            Need((data[i]&128)==0&&(data[i+1]&7)!=0,"Invalid HEVC NAL header.");
                            byte[] replacement=(type==39||type==40)?HdrSeiReplacement(data,i,count):null;
                            if(replacement!=null){
                                Need(patch,"HDR10+ SEI remains in output.");
                                patchBytes+=replacement.Length;
                                Need(patches.Count<2000000&&replacement.Length<=1024*1024&&patchBytes<=256L*1024*1024,"HDR10+ patch memory limit reached.");
                                patches.Add(new HdrPatch{Offset=offset+i-4,Data=replacement});
                                Buffer.BlockCopy(replacement,0,data,i-4,replacement.Length);
                            }
                            i+=count;
                        }
                        byte[] fingerprint=packetHash.ComputeHash(data);hash.TransformBlock(fingerprint,0,fingerprint.Length,fingerprint,0);packets++;
                    }
                    while(!proc.WaitForExit(200))Toolkit.CheckCancel(cancel);
                    Need(proc.ExitCode==0&&string.IsNullOrWhiteSpace(errors.Result)&&packets>0,"HDR10+ packet scan failed.");
                    hash.TransformFinalBlock(new byte[0],0,0);result=Convert.ToBase64String(hash.Hash);
                }finally{if(!proc.HasExited){try{proc.Kill();proc.WaitForExit(5000);}catch{}}}
            }
            if(patch){
                Need(patches.Count>0,"No HDR10+ SEI message found.");
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Write,FileShare.None)){
                    foreach(var item in patches){
                        Toolkit.CheckCancel(cancel);file.Position=item.Offset;
                        file.Write(item.Data,0,item.Data.Length);
                    }
                    file.Flush();
                }
            }
            return result;
        }
        public static string RemoveHdr10Plus(string input,string output,Action<string> log,Func<bool> cancel){
            return Write(input,output,null,new List<Tag>(),log,cancel,false,true);
        }
        public static string RemoveDolbyVision81(string input,string output,Action<string> log,Func<bool> cancel){
            return Write(input,output,null,new List<Tag>(),log,cancel,true);
        }
        static string Write(string input,string output,List<Chapter> chapters,List<Tag> edits,Action<string> log,Func<bool> cancel,bool stripDv=false,bool stripHdr=false,bool stripText=false,bool advanced=false)
        {
            CheckPath(input);input=AdvancedRecovery.RequireLocalResource(input);output=Path.GetFullPath(output);
            string directory=LocalQuickConvert.LocalDirectory(Path.GetDirectoryName(output),false);
            output=Path.Combine(directory,Path.GetFileName(output));
            Need(output.Substring(2).IndexOf(':')<0,"Alternate data streams are not supported.");
            Need(Path.GetExtension(output).Equals(".mkv",StringComparison.OrdinalIgnoreCase)&&!File.Exists(output)&&!Directory.Exists(output)&&!input.Equals(output,StringComparison.OrdinalIgnoreCase),"Choose a new MKV output.");
            var original=new FileInfo(input);long len=original.Length;DateTime stamp=original.LastWriteTimeUtc;
            Toolkit.CheckCancel(cancel);var before=Probe(input);
            double duration=MiniJson.Num(Get(before,"format"),"duration",0);
            var streams=Arr(before,"streams");var oldChapters=Toolkit.ReadChapters(input);
            if(stripText){Need(edits.Count==0&&chapters==null&&!stripDv&&!stripHdr,"Invalid mixed metadata operation.");edits=TextRemovals(before);if(log!=null)log("Removing "+edits.Count+" container text tags; retaining playback tags, chapters, attachment metadata and codec payload.");}
            int changedVideo=stripDv?DvVideo(before):stripHdr?HdrVideo(before):-1;
            if(stripHdr){Need(changedVideo>=0,"Invalid HDR10+ video stream.");VerifyHdrFrames(input,true,cancel);}
            if(stripDv)Need(changedVideo>=0&&Fx.Capture("-h bsf=dovi_rpu",20000).Contains("strip"),"FFmpeg dovi_rpu strip filter unavailable.");
            var targetChapters=chapters==null?oldChapters:ValidateChapters(chapters,duration);
            var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var args=new StringBuilder("-copyts -protocol_whitelist file -f matroska -i "+Fx.Q(input));
            foreach(var t in edits){
                Need(t.Stream>=-1&&t.Stream<streams.Count&&keys.Add(t.Stream+":"+t.Key),"Invalid or duplicate editable tag: "+t.Key);
                string flag=FlagName(t.Key);
                if(flag!=null){
                    Need(t.Stream>=0&&EditableFlag(S(streams[t.Stream],"codec_type"),flag)&&Obj(Get(streams[t.Stream],"disposition")).ContainsKey(flag),"Unsupported disposition for this track.");
                    Need(t.Value=="0"||t.Value=="1","Disposition values must be 0 or 1.");
                    continue;
                }
                Need(Mutable(t.Stream,t.Key)||advanced&&EditorMutable(t.Stream,t.Key,false)||stripText&&t.Value==""&&SafeTagName(t.Key)&&StripTextKey(t.Stream,t.Key),"Invalid editable tag: "+t.Key);
                Need(t.Value!=null&&t.Value.Length<=4096&&t.Value.IndexOf('\0')<0,"Invalid tag value.");
                if(t.Stream>=0)Need(S(streams[t.Stream],"codec_type")!="attachment","Attachment tags cannot be edited.");
                if(t.Key.Equals("language",StringComparison.OrdinalIgnoreCase)&&t.Value!="")Need(Regex.IsMatch(t.Value,@"^[A-Za-z]{3}$"),"Use a three-letter language code.");
            }
            string temp=Path.Combine(Path.GetDirectoryName(output),".forge-"+Guid.NewGuid().ToString("N")+".mkv"),meta=null;
            try{
                if(chapters!=null&&targetChapters.Count>0){meta=Fx.Temp("toolbox",".ffmeta");File.WriteAllText(meta,ChapterFile(targetChapters),new UTF8Encoding(false));args.Append(" -protocol_whitelist file -f ffmetadata -i "+Fx.Q(meta));}
                args.Append(" -map 0 -map_metadata 0 -map_chapters "+(chapters==null?"0":meta==null?"-1":"1")+" -c copy -copy_unknown -avoid_negative_ts disabled");
                if(stripDv)args.Append(" -bsf:v:0 dovi_rpu=strip=1");
                if(stripHdr)args.Append(" -write_crc32 0");
                if(chapters!=null)for(int k=0;k<targetChapters.Count;k++)args.Append(" -metadata:c:"+k+" "+Fx.Q("title="+targetChapters[k].Title));
                foreach(var t in edits.Where(t=>FlagName(t.Key)==null))args.Append((t.Stream<0?" -metadata ":" -metadata:s:"+t.Stream+" ")+Fx.Q(t.Key+"="+t.Value));
                foreach(var s in streams){
                    int index=(int)MiniJson.Num(s,"index",-1);Need(index>=0,"Invalid stream index.");
                    var flags=Dispositions(s,index,edits).Where(x=>Convert.ToString(x.Value)=="1").Select(x=>x.Key).ToArray();
                    args.Append(" -disposition:"+index+" "+(flags.Length==0?"0":string.Join("+",flags)));
                }
                Need(args.Length<24000,"Too many metadata arguments for a Windows command line.");
                if(log!=null)log("Hashing original packets…");var hash=PacketHashes(input,cancel,changedVideo);
                string baseHash=stripDv?VerifyVideoHash(input,false,cancel):null;
                string pixelHash=stripDv||stripHdr?VerifyVideoHash(input,true,cancel):null;
                var originalFull=stripHdr?PacketHashes(input,cancel):null;
                Toolkit.CheckCancel(cancel);if(log!=null)log("Stream copy…");
                string error;int code=Fx.Run(args+" "+Fx.Q(temp),duration,null,log,cancel,out error);
                Toolkit.CheckCancel(cancel);Need(code==0&&File.Exists(temp),"Remux failed: "+error);
                var after=Probe(temp);EqualStreams(before,after,edits,stripDv?changedVideo:-1);
                if(stripText){
                    var outputStreams=Arr(after,"streams");
                    for(int i=0;i<streams.Count;i++){
                        foreach(string k in new[]{"sample_aspect_ratio","profile","level","codec_tag","codec_tag_string","bits_per_raw_sample"})Need(S(streams[i],k)==S(outputStreams[i],k),"Playback property changed: "+k);
                        Need(MiniJson.Write(Get(streams[i],"side_data_list"),false)==MiniJson.Write(Get(outputStreams[i],"side_data_list"),false),"Stream side data changed during text metadata removal.");
                    }
                    Need(TextRemovals(after).Count==0,"Removable container text metadata remains.");
                }
                if(stripHdr){
                    var copied=PacketHashes(temp,cancel);
                    Need(originalFull.Count==copied.Count&&originalFull.All(x=>copied.ContainsKey(x.Key)&&copied[x.Key]==x.Value),"Stream copy changed original packets; HDR10+ rewrite refused.");
                    if(log!=null)log("Removing HDR10+ SEI messages, retaining unrelated messages and packet lengths…");
                    string normalized=HdrPacketHash(temp,true,cancel);
                    Need(normalized==HdrPacketHash(temp,false,cancel),"Non-HDR10+ compressed payload changed.");
                    VerifyHdrFrames(temp,false,cancel);
                    EqualStreams(before,Probe(temp),edits,-1);
                    Need(pixelHash==VerifyVideoHash(temp,true,cancel),"Decoded HDR10 base-layer pixels changed.");
                }
                if(stripDv){
                    Need(DvRecord(Arr(after,"streams")[changedVideo])==null,"Dolby Vision configuration record remains.");
                    VerifyNoDv(temp,cancel);
                    Need(baseHash==VerifyVideoHash(temp,false,cancel),"Non-Dolby Vision compressed payload changed.");
                    Need(pixelHash==VerifyVideoHash(temp,true,cancel),"Decoded HDR10 base-layer pixels changed.");
                }
                EqualChapters(targetChapters,Toolkit.ReadChapters(temp));
                if(log!=null)log("Verifying every packet and timestamp…");
                var check=PacketHashes(temp,cancel,changedVideo);
                Need(hash.Count==check.Count&&hash.All(x=>check.ContainsKey(x.Key)&&check[x.Key]==x.Value),"Compressed packets or timestamps changed; output rejected.");
                original.Refresh();Need(original.Length==len&&original.LastWriteTimeUtc==stamp,"Source changed during verification.");
                Toolkit.CheckCancel(cancel);LocalQuickConvert.LocalDirectory(directory,false);File.Move(temp,output);return output;
            }finally{try{File.Delete(temp);}catch{}if(meta!=null)try{File.Delete(meta);}catch{}}
        }
    }
}
