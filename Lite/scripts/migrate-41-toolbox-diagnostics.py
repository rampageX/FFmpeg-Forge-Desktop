"""Import upstream Toolbox UI and conventional read-only diagnostics from pinned 4.1 source."""
from pathlib import Path
import hashlib,sys
src=Path(sys.argv[1])
def read(n,h):
    b=(src/n).read_bytes()
    if hashlib.sha256(b).hexdigest()!=h: raise ValueError("Source mismatch: "+n)
    return b.decode("utf-8-sig").replace("\r\n","\n")
def rep(s,a,b):
    if s.count(a)!=1: raise ValueError("Unexpected anchor: "+a[:120])
    return s.replace(a,b,1)
def write(p,s): Path(p).write_bytes(s.encode("utf-8-sig"))

s=read("ForgeToolkit.cs","640023b8885b605eaed667c7050755671339e5047f1c07ec0d1285c3ba8ad170")
header=s[:s.index("    public static class Fx")]
core=s[s.index("    public class Chapter"):s.index("        static readonly Regex BlackRx")]
core=rep(core,"public static bool CropDetect(Job j, out int w, out int h, out int x, out int y)","public static bool CropDetect(Job j, out int w, out int h, out int x, out int y, Func<bool> cancel = null)")
core=rep(core,"                double t = dur * (i + 0.5) / 12.0;","                CheckCancel(cancel);\n                double t = Math.Min(Math.Max(0, dur - 0.5), dur * (i + 0.5) / 12.0);")
core=rep(core,'string o = Fx.Capture("-ss " + Fx.F(t)', 'string o = Fx.Capture("-loglevel info -ss " + Fx.F(t)')
core=rep(core,"                var m = ms[ms.Count - 1];","                var m = ms[ms.Count - 1];\n                CheckCancel(cancel);")
core=rep(core,"if (cw < 16 || ch < 16) continue;","if (cw < 16 || ch < 16 || cx < 0 || cy < 0 || cx + cw > j.Width || cy + ch > j.Height) continue;")
core=rep(core,"            Fx.Scan(\"-i \" + Fx.Q(path) + \" -map 0:v:0","            if (!j.Probed || !j.HasVideo) throw new InvalidOperationException(\"No readable video stream.\");\n            CheckCancel(cancel);\n            int code = Fx.Scan(\"-loglevel info -i \" + Fx.Q(path) + \" -map 0:v:0")
core=rep(core,"            Fx.Scan(\"-i \" + Fx.Q(path) + \" -map 0:a:0","            if (!j.Probed || !j.HasAudio) throw new InvalidOperationException(\"No readable audio stream.\");\n            CheckCancel(cancel);\n            int code = Fx.Scan(\"-loglevel info -i \" + Fx.Q(path) + \" -map 0:a:0")
core=core.replace("            }, cancel, prog, j.Duration);","            }, cancel, prog, j.Duration);\n            CheckCancel(cancel);\n            if (code != 0) throw new InvalidOperationException(\"FFmpeg analysis failed (exit \" + code + \").\");")
core=rep(core,"            if (!double.IsNaN(start) && j.Duration > start)","            if (!double.IsNaN(start) && j.Duration > start)")
# chapter parser via structured JSON: preserve Unicode, embedded newlines and exact end time.
core+=r'''
        public static void CheckCancel(Func<bool> cancel)
        {
            if(cancel!=null && cancel()) throw new OperationCanceledException();
        }

        public static List<Chapter> ReadChapters(string path)
        {
            var d=MiniJson.Parse(Fx.Probe("-show_chapters -of json "+Fx.Q(path))) as Dictionary<string,object>;
            object raw;
            if(d==null || !d.TryGetValue("chapters",out raw) || !(raw is List<object>)) throw new InvalidOperationException("Chapter probe failed.");
            var r=new List<Chapter>();
            foreach(var ch in (List<object>)raw) {
                double a=MiniJson.Num(ch,"start_time",double.NaN), b=MiniJson.Num(ch,"end_time",double.NaN);
                if(!(a>=0 && b>a && !double.IsInfinity(b))) throw new InvalidOperationException("Invalid chapter time.");
                var map=ch as Dictionary<string,object>;object tags;
                r.Add(new Chapter {Start=a,End=b,Title=map!=null&&map.TryGetValue("tags",out tags)?(MiniJson.Str(tags,"title")??MiniJson.Str(tags,"TITLE")??""):""});
            }
            return r;
        }

        // Read-only technical inventory; no unsupported loudness or compliance claims.
        public static string Inventory(string path)
        {
            string json=Fx.Probe("-show_format -show_streams -show_chapters -of json "+Fx.Q(path));
            var d=MiniJson.Parse(json) as Dictionary<string,object>;
            if(d==null || !d.ContainsKey("streams") || !d.ContainsKey("format")) throw new InvalidOperationException("Invalid or oversized technical inventory.");
            return MiniJson.Write(d,true);
        }
    }
}
'''
write("src/ToolkitDiagnostics.cs",header+core)

s=read("ToolboxForm.cs","2707be283c212a84d8b918ba90fbd4c32a6b003fab7f2f5970ce71cf9e8fa024")
s=s[:s.index("    public interface IToolHost")]+s[s.index("    public class TTool"):s.index("    /// The tool catalogue")]
s=s.replace("AppInfo.Name",'"FFmpeg Forge Lite"').replace("new ComboBox {","new DarkCombo {").replace("new NumericUpDown {","new DarkNumeric {")
s=rep(s,'StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(1340), Theme.S(840)); MinimumSize = new Size(Theme.S(1000), Theme.S(640));','StartPosition = FormStartPosition.CenterParent; var area = Screen.FromPoint(Cursor.Position).WorkingArea; ClientSize = new Size(Math.Min(Theme.S(1340),area.Width-40),Math.Min(Theme.S(800),area.Height-80)); MinimumSize = new Size(Theme.S(900),Theme.S(560));')
s=rep(s,'Width = Theme.S(330), BackColor = Theme.Side','Width = Theme.S(245), BackColor = Theme.Side')
s=rep(s,'Width = Theme.S(440), BackColor = Theme.Panel','Width = Theme.S(340), BackColor = Theme.Panel')
s=rep(s,'Theme.S(250))); parms.ColumnStyles','Theme.S(175))); parms.ColumnStyles')
s=rep(s,'Height = Theme.S(54), ForeColor = Theme.Muted','Height = Theme.S(84), ForeColor = Theme.Muted')
s=rep(s,'preview = new PictureBox { Dock = DockStyle.Top, Height = Theme.S(260),','preview = new PictureBox { Dock = DockStyle.Top, Height = Theme.S(0), Visible = false,')
s=rep(s,'new Font("Segoe UI Semibold", 8.5f), new Rectangle(e.Bounds.X + Theme.S(12)','Font, new Rectangle(e.Bounds.X + Theme.S(12)')
s=rep(s,'base.OnHandleCreated(e); DarkTitle.Apply(Handle);','base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this);')
s=rep(s,'            parms.Controls.Clear(); parms.RowStyles.Clear(); inputs.Clear();','            while(parms.Controls.Count>0) parms.Controls[0].Dispose(); parms.RowStyles.Clear(); inputs.Clear();')
s=rep(s,'if (string.IsNullOrEmpty(Runner.FFmpeg))','if (!File.Exists(Runner.FFmpeg) || !File.Exists(Runner.FFprobe))')
s=rep(s,'            var sw = Stopwatch.StartNew();','            var sw = Stopwatch.StartNew();\n            bool failed = false;')
s=rep(s,'                            if (!File.Exists(f) && !Directory.Exists(f)) { Log("Missing: " + f); continue; }','                            if (!File.Exists(f)) { failed = true; Log("Missing: " + f); continue; }')
s=rep(s,'                catch (Exception ex) { Log("Error: " + ex.Message); }','                catch (OperationCanceledException) { cancel = true; }\n                catch (Exception ex) { failed = true; Log("Error: " + ex.Message); }')
s=rep(s,'bar.Value = cancel ? 0 : 1;','bar.Value = cancel || failed ? 0 : 1;')
s=rep(s,'Log(cancel ? "Cancelled." : "Finished in " + secs.ToString("0.0") + " s.");','Log(cancel ? "Cancelled." : failed ? "Failed; see log." : "Finished in " + secs.ToString("0.0") + " s.");')
s=rep(s,'ob.Controls.Add(mk2("Add to the queue", (s, e) => { if (host != null) host.AddFiles(outputs.Items.Cast<string>().Where(File.Exists)); Log("Outputs added to the conversion queue."); }));','')
s=rep(s,'            if (host != null) foreach (var f in host.QueueFiles().Take(1)) AddFile(f);','            if (host != null) foreach (var f in host.QueueFiles().Take(1)) AddFile(f);')
# expose a narrow seed method instead of changing the shared host contract
s=rep(s,'        void AddFile(string f)', '        public void AddFile(string f)')
s+=r'''
    public static partial class Toolbox
    {
        static string Save(TCtx c,string path,string tag,string ext,string content)
        {
            Toolkit.CheckCancel(c.Cancel);
            string dest=Fx.OutPath(path,tag,ext);
            // CreateNew refuses overwriting even if another process races with OutPath.
            using(var fs=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                using(var w=new StreamWriter(fs,new UTF8Encoding(false))) w.Write(content);
            }
            return dest;
        }

        static Job Video(string f)
        {
            var j=Fx.Info(f);
            if(!j.Probed || !j.HasVideo || !(j.Duration>0)) throw new InvalidOperationException("Readable video and duration required.");
            if(j.IsHdr || j.Is10Bit || j.PixFmt!="yuv420p") throw new InvalidOperationException("This visual analysis is currently calibrated for SDR 8-bit yuv420p.");
            return j;
        }
        public static List<TTool> All()
        {
            var l=new List<TTool>();
            const string C="Analyse";
            l.Add(new TTool {Cat=C,No="1",Name="Detect black bars",Desc="Samples 12 points; reports a suggested crop only. Review it before applying.",Run=(c,f)=>{
                var j=Video(f);int w,h,x,y;
                if(!Toolkit.CropDetect(j,out w,out h,out x,out y,c.Cancel)){c.Log("No crop suggested.");return null;}
                c.Log("crop="+w+":"+h+":"+x+":"+y);return null;
            }});
            l.Add(new TTool {Cat=C,No="2",Name="Detect scenes",Desc="FFmpeg scdet scene-change timestamps and scores in CSV. Threshold and minimum scene interval.",Run=(c,f)=>{
                var j=Video(f);var sc=Toolkit.Scenes(f,c.N("thr"),c.N("gap"),c.Cancel,c.Progress);
                var sb=new StringBuilder("scene,start,end,score\n");var starts=new List<double>{0};starts.AddRange(sc.Where(x=>x.Key>0&&x.Key<j.Duration).Select(x=>x.Key));
                var scores=sc.Where(x=>x.Key>0&&x.Key<j.Duration).ToList();
                for(int i=0;i<starts.Count;i++) {
                    double a=starts[i],b=i+1<starts.Count?starts[i+1]:j.Duration;
                    sb.Append((i+1)+","+Fx.Time(a)+","+Fx.Time(b)+","+(i==0?"":Fx.F(scores[i-1].Value))+"\n");
                }
                c.Log((starts.Count-1)+" scene changes");return Save(c,f,"scenes",".csv",sb.ToString());
            }}.Add(TParam.Num("thr","Sensitivity threshold",1,60,10)).Add(TParam.Num("gap","Minimum interval (s)",0.1,60,0.5,0.1,1)));
            l.Add(new TTool {Cat=C,No="4",Name="Detect silent passages",Desc="First audio stream: detect and export silence intervals. Does not modify the source.",Input="media",Run=(c,f)=>{
                var sil=Toolkit.Silences(f,c.N("db"),c.N("dur"),c.Cancel,c.Progress);
                var sb=new StringBuilder("start,end,duration\n");
                foreach(var s in sil)sb.Append(Fx.Time(s.Key)+","+Fx.Time(s.Value)+","+Fx.F(s.Value-s.Key)+"\n");
                c.Log(sil.Count+" silence intervals");return Save(c,f,"silences",".csv",sb.ToString());
            }}.Add(TParam.Num("db","Threshold (dB)",-90,-10,-40)).Add(TParam.Num("dur","Minimum duration (s)",0.1,30,0.8,0.1,1)));
            l.Add(new TTool {Cat="Metadata",No="C",Name="Export chapter list",Desc="Read chapter start, end and title without changing the source.",Input="media",Run=(c,f)=>{
                var ch=Toolkit.ReadChapters(f);
                var data=ch.Select(x=>(object)new Dictionary<string,object>{{"start",x.Start},{"end",x.End},{"title",x.Title}}).ToList();
                c.Log(ch.Count+" chapters");return Save(c,f,"chapters",".json",MiniJson.Write(data,true));
            }});
            l.Add(new TTool {Cat="Quality control",No="49",Name="Technical inventory (JSON)",Desc="Complete FFprobe stream, format and chapter metadata. No decode, loudness or compliance assessment in this tool.",Input="media",Run=(c,f)=>Save(c,f,"inventory",".json",Toolkit.Inventory(f))});
            return l;
        }
    }
}
'''
write("src/ToolboxForm.cs",s)
p=Path("src/MainForm.cs");s=p.read_text(encoding="utf-8-sig")
s=rep(s,'            m.Items.Add("Pipeline Studio…", null, (s, e) =>','''            m.Items.Add("Forge Toolbox…", null, (s, e) =>
            {
                if (!ReadyForLiteTool()) return;
                using (var f = new ToolboxForm(null, null))
                {
                    var j = SelectedJob();
                    if (j != null) f.AddFile(j.Path);
                    f.ShowDialog(this);
                }
            });
            m.Items.Add("Pipeline Studio…", null, (s, e) =>''')
write(p,s)
print("Toolbox diagnostic subset imported; no media rewriting, network or AI routes.")
