"""Migrate the 4.1 chapter/metadata editors to a verified MKV-copy-only path."""
from pathlib import Path
import hashlib,sys
src=Path(sys.argv[1])
def read(n,h):
    b=(src/n).read_bytes()
    if hashlib.sha256(b).hexdigest()!=h: raise ValueError("Source mismatch: "+n)
    return b.decode("utf-8-sig").replace("\r\n","\n")
def rep(s,a,b):
    if s.count(a)!=1: raise ValueError("Unexpected anchor: "+a[:100])
    return s.replace(a,b,1)
def write(p,s): Path(p).write_bytes(s.encode("utf-8-sig"))
# Keep the upstream layout; replace its synchronous, unchecked remux path.
up=read("EditorForms.cs","2fb5fad8acdb18210a3014e0779729fe5ebd6571ae4f7feb5f7b3ff8b457a924")
header=up[:up.index("    /// A video frame")]
ch=up[up.index("    public class ChapterEditorForm"):up.index("    // ====================================================================== metadata editor")]
me=up[up.index("    public class MetadataEditorForm"):up.index("    /// Small text prompt.")]
ch=rep(ch,"ChapterEditorForm : Form","ChapterEditorForm : VerifiedEditor")
me=rep(me,"MetadataEditorForm : Form","MetadataEditorForm : VerifiedEditor")
for key in ("ch","me"):
    s=locals()[key]
    s=s.replace("AppInfo.Name",'"FFmpeg Forge Lite"').replace("ForeColor = Color.Black","ForeColor = Theme.Text")
    s=rep(s,"            grid.Columns.Add(", "            StyleGrid(grid);\n            grid.Columns.Add(") if s.count("            grid.Columns.Add(")==1 else s.replace("            grid.Columns.Add(","            StyleGrid(grid);\n            grid.Columns.Add(",1)
    s=s.replace("DarkTitle.Apply(Handle);","DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this);")
    s=rep(s,"x.Click += (s, e) => a();","x.Click += (s, e) => { if (!Busy) Guard(a); };")
    s=rep(s,"bB.Click += (s, e) => { using", "bB.Click += (s, e) => { if (Busy) return; using")
    s=s.replace("LoadFile(d.FileName);","Guard(() => LoadFile(d.FileName));")
    s=s.replace("Shown += (s, e) => LoadFile(file);","Shown += (s, e) => Guard(() => LoadFile(file));")
    s=rep(s,"save.Click += (s, e) => Write(); side.Controls.Add(save);","save.Click += (s, e) => { if (!Busy) Guard(Write); }; side.Controls.Add(save);\n            var stop = new FlatBtn(\"Cancel write\") { Width = save.Width, Height = Theme.S(32), Enabled = false }; stop.Click += (s,e) => CancelWrite(); side.Controls.Add(stop); BindEditor(grid, top, save, stop);")
    s=rep(s,"void Log(string s) { logBox.AppendText(s + Environment.NewLine); }","protected override void Log(string s) { logBox.AppendText(s + Environment.NewLine); }")
    locals()[key]=s
ch=rep(ch,'Filter = "Videos|*.mkv;*.mp4;*.m4v;*.mov;*.webm|All files|*.*"','Filter = "Matroska video|*.mkv"')
ch=rep(ch,'grid.Columns.Add("t", "Start (hh:mm:ss.mmm)"); grid.Columns.Add("n", "Title");','grid.Columns.Add("t", "Start (hh:mm:ss.mmm)"); grid.Columns.Add("end", "End (hh:mm:ss.mmm)"); grid.Columns.Add("n", "Title"); grid.Columns[1].FillWeight = 30;')
ch=rep(ch,'b("Every N minutes…", () => { if (src == null) return; double n = 5; for (double t = 0; t < src.Duration; t += n * 60) grid.Rows.Add(Fx.Time(t), "Chapter " + (grid.Rows.Count)); });','''b("Every 5 minutes", () => { if (src == null) return; if (MessageBox.Show(this,"Replace the current chapter list?","Chapters",MessageBoxButtons.YesNo)!=DialogResult.Yes) return; var l=new List<Chapter>(); for(double t=0;t<src.Duration;t+=300) l.Add(new Chapter {Start=t,End=Math.Min(t+300,src.Duration),Title="Chapter "+(l.Count+1)}); Fill(l); });''')
ch=rep(ch,'Filter = "Chapter files|*.txt;*.ffmeta;*.xml|All files|*.*"','Filter = "OGM / YouTube chapter text|*.txt"')
ch=rep(ch,'Fill(Toolkit.ParseChapterText(File.ReadAllText(d.FileName)))','Fill(VerifiedMkv.ParseText(File.ReadAllText(d.FileName),src==null?0:src.Duration))')
ch=rep(ch,'Fill(Toolkit.ParseChapterText(Clipboard.GetText()))','Fill(VerifiedMkv.ParseText(Clipboard.GetText(),src==null?0:src.Duration))')
ch=rep(ch,'Toolkit.ChaptersToText(Read())','VerifiedMkv.ChaptersToText(Read())')
ch=rep(ch,'            fileBox.Text = f; src = Fx.Info(f);\n            var ch = Toolkit.ReadChapters(f);','            VerifiedMkv.CheckPath(f);\n            var next=Fx.Info(f); if(!next.Probed || !(next.Duration>0)) throw new InvalidOperationException("Cannot read source duration.");\n            var ch = Toolkit.ReadChapters(f);\n            fileBox.Text=f; src=next;')
ch=rep(ch,'grid.Rows.Add(Fx.Time(c.Start), c.Title);','grid.Rows.Add(Fx.Time(c.Start), Fx.Time(c.End), c.Title);')
ch=rep(ch,'                double t = Fx.ParseTime(Convert.ToString(row.Cells[0].Value));\n                if (double.IsNaN(t)) continue;\n                r.Add(new Chapter { Start = t, Title = Convert.ToString(row.Cells[1].Value) ?? "" });','''                double t = VerifiedMkv.ParseTime(Convert.ToString(row.Cells[0].Value));
                double end = VerifiedMkv.ParseTime(Convert.ToString(row.Cells[1].Value));
                r.Add(new Chapter { Start = t, End=end, Title = Convert.ToString(row.Cells[2].Value) ?? "" });''')
a=ch.index('            if (src == null) return;',ch.index('        void Write()'));ch=ch[:a]+'''            if (src == null) throw new InvalidOperationException("Choose an MKV source.");
            grid.EndEdit(); var l = Read().OrderBy(c => c.Start).ToList(); var source=src.Path;
            var output=Fx.OutPath(source,"chapters",".mkv");
            StartWrite((log,cancel) => VerifiedMkv.WriteChapters(source,l,output,log,cancel));
        }
    }

'''
# Metadata: use original editable table, restrict edits to common global tags, track title/language.
me=rep(me,'        readonly CheckBox strip;','')
me=rep(me,'Filter = "All files|*.*"','Filter = "Matroska video|*.mkv"')
a=me.index('            strip = new CheckBox');b=me.index('            var save',a);me=me[:a]+me[b:]
a=me.index('            side.Controls.Add(new Label { Text = "Dispositions:');b=me.index('            logBox',a);me=me[:a]+'''            side.Controls.Add(new Label { Text = "Common file tags and track title/language. Other tags and dispositions stay unchanged. Writes a verified MKV copy.", Width = Theme.S(216), Height = Theme.S(110), ForeColor = Theme.Muted });
'''+me[b:]
a=me.index('        static bool IsPicture');b=me.index('        void SetLang',a)
me=me[:a]+'''        void LoadFile(string f)
        {
            if(!File.Exists(f)) return;
            VerifiedMkv.CheckPath(f);
            List<string> streams;
            var next=VerifiedMkv.ReadTags(f,out streams);
            path=f;fileBox.Text=f;grid.Rows.Clear();original=next;
            foreach(var t in original) grid.Rows.Add(t.Stream<0?"file":"#"+t.Stream+" "+t.Type,t.Key,t.Value);
            Log(Path.GetFileName(f)+": "+original.Count+" editable tags. Streams: "+string.Join(", ",streams.ToArray()));
        }

        List<VerifiedMkv.Tag> Rows()
        {
            var r=new List<VerifiedMkv.Tag>();
            foreach(DataGridViewRow row in grid.Rows) {
                if(row.IsNewRow)continue;
                string target=Convert.ToString(row.Cells[0].Value),key=Convert.ToString(row.Cells[1].Value),value=Convert.ToString(row.Cells[2].Value)??"";
                int st=-1;
                if(target!="file") {
                    if(!target.StartsWith("#")||!int.TryParse(target.Substring(1).Split(' ')[0],out st)||st<0) throw new FormatException("Invalid track target: "+target);
                }
                r.Add(new VerifiedMkv.Tag {Stream=st,Key=key,Value=value});
            }
            return r;
        }

'''+me[b:]
me=me.replace("List<Toolkit.MetaTag> original = new List<Toolkit.MetaTag>();","List<VerifiedMkv.Tag> original = new List<VerifiedMkv.Tag>();")
me=rep(me,'            string lang = InputBox.Show','            if(path==null)throw new InvalidOperationException("Choose an MKV source.");\n            string lang = InputBox.Show')
me=me.replace("Toolkit.ReadMetadata(path, out streams);","VerifiedMkv.ReadTags(path, out streams);")
a=me.index("        void Write()");me=me[:a]+'''        void Write()
        {
            if(path==null)throw new InvalidOperationException("Choose an MKV source.");
            grid.EndEdit();var tags=Rows();var source=path;
            var removed=original.Where(t=>!tags.Any(x=>x.Stream==t.Stream&&string.Equals(x.Key,t.Key,StringComparison.OrdinalIgnoreCase))).ToList();
            foreach(var t in removed)tags.Add(new VerifiedMkv.Tag {Stream=t.Stream,Key=t.Key,Value=""});
            var output=Fx.OutPath(source,"tagged",".mkv");
            StartWrite((log,cancel)=>VerifiedMkv.WriteTags(source,tags,output,log,cancel));
        }
    }
'''
write("src/MetadataEditors.cs",header+ch+me+"}\n")
# Core and UI worker authored for Lite's stricter copy verification.
write("src/VerifiedMkv.cs",r'''using System;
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

    public static class VerifiedMkv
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
            p=Path.GetFullPath(p);Need(p.Length>=3&&p[1]==':'&&p[2]=='\\'&&p.Substring(2).IndexOf(':')<0,"Use a local drive path.");
        }
        static object Probe(string p)
        {
            var d=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f matroska -show_format -show_streams -show_chapters -show_data_hash sha256 -of json "+Fx.Q(p),60000));
            Need(d!=null&&Arr(d,"streams")!=null,"Invalid or oversized stream inventory.");return d;
        }
        static bool Mutable(int index,string key){return (index<0?Global:Track).Contains(key);}
        static bool Generated(string k){return k.Equals("encoder",StringComparison.OrdinalIgnoreCase)||k.Equals("duration",StringComparison.OrdinalIgnoreCase);}
        static Dictionary<string,string> Tags(object o)
        {
            var r=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var x in Obj(Get(o,"tags")))r.Add(x.Key,Convert.ToString(x.Value,Fx.IC));return r;
        }
        public static List<Tag> ReadTags(string path,out List<string> streams)
        {
            CheckPath(path);var d=Probe(path);streams=new List<string>();var r=new List<Tag>();
            foreach(var kv in Tags(Get(d,"format")).Where(kv=>Global.Contains(kv.Key)))r.Add(new Tag{Key=kv.Key.ToLowerInvariant(),Value=kv.Value,Type="file"});
            foreach(var s in Arr(d,"streams")) {
                int i=(int)MiniJson.Num(s,"index",-1);string kind=S(s,"codec_type");
                streams.Add("#"+i+" "+kind+" ("+S(s,"codec_name")+")");
                if(kind=="attachment")continue;
                foreach(var kv in Tags(s).Where(kv=>Track.Contains(kv.Key)))r.Add(new Tag{Stream=i,Key=kv.Key.ToLowerInvariant(),Value=kv.Value,Type=kind});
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
            var r=new List<Chapter>();var numbered=new Dictionary<int,Chapter>();
            foreach(var raw in text.Replace("\r","").Split('\n')){
                string line=raw.Trim();if(line.Length==0)continue;
                var m=Regex.Match(line,@"^CHAPTER(\d+)(NAME)?=(.*)$",RegexOptions.IgnoreCase);
                if(m.Success){
                    int id=int.Parse(m.Groups[1].Value);Chapter c;
                    if(!numbered.TryGetValue(id,out c)){c=new Chapter{Start=double.NaN};numbered.Add(id,c);r.Add(c);}
                    if(m.Groups[2].Success)c.Title=m.Groups[3].Value;else c.Start=ParseTime(m.Groups[3].Value);
                }else{
                    m=Regex.Match(line,@"^((?:\d+:){1,2}\d{2}(?:\.\d{1,3})?)\s+(.+)$");
                    Need(m.Success,"Unsupported chapter text line: "+line);
                    r.Add(new Chapter{Start=ParseTime(m.Groups[1].Value),Title=m.Groups[2].Value});
                }
            }
            Need(r.Count>0&&r.Count<=10000,"No chapters or too many chapters.");
            r=r.OrderBy(c=>c.Start).ToList();for(int i=0;i<r.Count;i++)r[i].End=i+1<r.Count?r[i+1].Start:duration;
            ValidateChapters(r,duration);return r;
        }
        public static string ChaptersToText(List<Chapter> ch)
        {
            var b=new StringBuilder();int i=1;
            foreach(var c in ch.OrderBy(x=>x.Start)){
                Need(c.Title!=null&&c.Title.IndexOfAny(new[]{'\r','\n','\0'})<0,"Chapter title cannot contain line breaks in OGM export.");
                string id="CHAPTER"+i++.ToString("00");b.Append(id+"="+Fx.Time(c.Start)+"\n"+id+"NAME="+c.Title+"\n");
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
        static Dictionary<int,string> PacketHashes(string path,Func<bool> cancel)
        {
            Toolkit.CheckCancel(cancel);
            var sha=new Dictionary<int,SHA256>();var result=new Dictionary<int,string>();
            var psi=new ProcessStartInfo(Runner.FFprobe,"-v error -protocol_whitelist file -f matroska -show_packets -show_data_hash sha256 -show_entries packet=stream_index,pts,dts,duration,size,flags,data_hash -of compact=p=0:nk=0 "+Fx.Q(path)){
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
        static void EqualTags(object before,object after,int index,List<Tag> edits)
        {
            var expected=Tags(before);var actual=Tags(after);
            foreach(var t in edits.Where(t=>t.Stream==index)){if(t.Value=="")expected.Remove(t.Key);else expected[t.Key]=t.Value;}
            foreach(var kv in expected)if(!Generated(kv.Key)){
                string val;Need(actual.TryGetValue(kv.Key,out val)&&val==kv.Value,"Tag changed or missing: "+index+" "+kv.Key);
            }
            foreach(var kv in actual)if(!Generated(kv.Key))Need(expected.ContainsKey(kv.Key),"Unexpected tag: "+index+" "+kv.Key);
        }
        static void EqualStreams(object a,object b,List<Tag> edits)
        {
            var x=Arr(a,"streams");var y=Arr(b,"streams");Need(x.Count==y.Count,"Stream count changed.");
            for(int i=0;i<x.Count;i++){
                foreach(var k in new[]{"index","codec_name","codec_type","time_base","extradata_hash","pix_fmt","width","height","sample_rate","channels","channel_layout","color_range","color_space","color_transfer","color_primaries","field_order"})
                    Need(S(x[i],k)==S(y[i],k),"Stream "+i+" changed: "+k);
                var da=Obj(Get(x[i],"disposition"));var db=Obj(Get(y[i],"disposition"));
                Need(da.Count==db.Count&&da.All(v=>db.ContainsKey(v.Key)&&Convert.ToString(v.Value)==Convert.ToString(db[v.Key])),"Stream dispositions changed.");
                if(S(x[i],"codec_type")=="attachment")Need(S(x[i],"extradata_hash")!="","Attachment hash unavailable.");
                EqualTags(x[i],y[i],i,edits);
            }
            EqualTags(Get(a,"format"),Get(b,"format"),-1,edits);
        }
        public static string WriteChapters(string input,List<Chapter> chapters,string output,Action<string> log,Func<bool> cancel)
        {
            return Write(input,output,chapters,new List<Tag>(),log,cancel);
        }
        public static string WriteTags(string input,List<Tag> edits,string output,Action<string> log,Func<bool> cancel)
        {
            return Write(input,output,null,edits,log,cancel);
        }
        static string Write(string input,string output,List<Chapter> chapters,List<Tag> edits,Action<string> log,Func<bool> cancel)
        {
            CheckPath(input);input=Path.GetFullPath(input);output=Path.GetFullPath(output);
            Need(Path.GetExtension(output).Equals(".mkv",StringComparison.OrdinalIgnoreCase)&&!File.Exists(output)&&!Directory.Exists(output)&&!input.Equals(output,StringComparison.OrdinalIgnoreCase),"Choose a new MKV output.");
            var original=new FileInfo(input);long len=original.Length;DateTime stamp=original.LastWriteTimeUtc;
            Toolkit.CheckCancel(cancel);var before=Probe(input);
            double duration=MiniJson.Num(Get(before,"format"),"duration",0);
            var streams=Arr(before,"streams");var oldChapters=Toolkit.ReadChapters(input);
            var targetChapters=chapters==null?oldChapters:ValidateChapters(chapters,duration);
            var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var args=new StringBuilder("-copyts -protocol_whitelist file -f matroska -i "+Fx.Q(input));
            foreach(var t in edits){
                Need(t.Stream>=-1&&t.Stream<streams.Count&&Mutable(t.Stream,t.Key)&&keys.Add(t.Stream+":"+t.Key),"Invalid or duplicate editable tag: "+t.Key);
                Need(t.Value!=null&&t.Value.Length<=4096&&t.Value.IndexOf('\0')<0,"Invalid tag value.");
                if(t.Stream>=0)Need(S(streams[t.Stream],"codec_type")!="attachment","Attachment tags cannot be edited.");
                if(t.Key.Equals("language",StringComparison.OrdinalIgnoreCase)&&t.Value!="")Need(Regex.IsMatch(t.Value,@"^[A-Za-z]{3}$"),"Use a three-letter language code.");
            }
            string temp=Path.Combine(Path.GetDirectoryName(output),".forge-"+Guid.NewGuid().ToString("N")+".mkv"),meta=null;
            try{
                if(chapters!=null&&targetChapters.Count>0){meta=Fx.Temp("toolbox",".ffmeta");File.WriteAllText(meta,ChapterFile(targetChapters),new UTF8Encoding(false));args.Append(" -protocol_whitelist file -f ffmetadata -i "+Fx.Q(meta));}
                args.Append(" -map 0 -map_metadata 0 -map_chapters "+(chapters==null?"0":meta==null?"-1":"1")+" -c copy -copy_unknown -avoid_negative_ts disabled");
                if(chapters!=null)for(int k=0;k<targetChapters.Count;k++)args.Append(" -metadata:c:"+k+" "+Fx.Q("title="+targetChapters[k].Title));
                foreach(var t in edits)args.Append((t.Stream<0?" -metadata ":" -metadata:s:"+t.Stream+" ")+Fx.Q(t.Key+"="+t.Value));
                foreach(var s in streams){
                    int index=(int)MiniJson.Num(s,"index",-1);Need(index>=0,"Invalid stream index.");
                    var flags=Obj(Get(s,"disposition")).Where(x=>Convert.ToString(x.Value)=="1").Select(x=>x.Key).ToArray();
                    args.Append(" -disposition:"+index+" "+(flags.Length==0?"0":string.Join("+",flags)));
                }
                Need(args.Length<24000,"Too many metadata arguments for a Windows command line.");
                if(log!=null)log("Hashing original packets…");var hash=PacketHashes(input,cancel);
                Toolkit.CheckCancel(cancel);if(log!=null)log("Stream copy…");
                string error;int code=Fx.Run(args+" "+Fx.Q(temp),duration,null,log,cancel,out error);
                Toolkit.CheckCancel(cancel);Need(code==0&&File.Exists(temp),"Remux failed: "+error);
                var after=Probe(temp);EqualStreams(before,after,edits);
                EqualChapters(targetChapters,Toolkit.ReadChapters(temp));
                if(log!=null)log("Verifying every packet and timestamp…");
                var check=PacketHashes(temp,cancel);
                Need(hash.Count==check.Count&&hash.All(x=>check.ContainsKey(x.Key)&&check[x.Key]==x.Value),"Compressed packets or timestamps changed; output rejected.");
                original.Refresh();Need(original.Length==len&&original.LastWriteTimeUtc==stamp,"Source changed during verification.");
                Toolkit.CheckCancel(cancel);File.Move(temp,output);return output;
            }finally{try{File.Delete(temp);}catch{}if(meta!=null)try{File.Delete(meta);}catch{}}
        }
    }
}
'''.replace('i++.ToString("00")','(i++).ToString("00")'))
p=Path("src/ToolboxForm.cs");s=p.read_text(encoding="utf-8-sig")
s=rep(s,'            l.Add(new TTool {Cat="Quality control",No="49"','''            l.Add(new TTool {Cat="Metadata",No="22",Name="MKV chapter editor",Desc="Edit chapter starts, ends and titles. Write a new MKV only after packet, stream and timestamp verification.",Open=(w,h,f)=>{using(var d=new ChapterEditorForm(f))d.ShowDialog(w);}});
            l.Add(new TTool {Cat="Metadata",No="23",Name="MKV metadata editor",Desc="Edit common file tags and track title/language. Verify all compressed packets and timestamps before keeping the copy.",Input="media",Open=(w,h,f)=>{using(var d=new MetadataEditorForm(f))d.ShowDialog(w);}});
            l.Add(new TTool {Cat="Quality control",No="49"''')
write(p,s)
print("MKV editor forms imported with verified-copy backend; other containers and advanced tag/disposition editing gated.")
