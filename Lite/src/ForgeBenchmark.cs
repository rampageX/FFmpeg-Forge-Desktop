using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    public static class ForgeBenchmark
    {
        public sealed class Route
        {
            public readonly string Kind, Name, Args;
            internal Route(string kind, string name, string args) { Kind=kind; Name=name; Args=args; }
        }
        public sealed class Result
        {
            public Route Test;
            public int Frames, ExitCode;
            public double Seconds;
            public string Note;
            public bool Success;
            public double Fps { get { return Success ? Frames / Seconds : 0; } }
        }
        static readonly Route[] routes = {
            new Route("Encode","x264 CPU medium","-c:v libx264 -preset medium -crf 23"),
            new Route("Encode","x264 CPU veryfast","-c:v libx264 -preset veryfast -crf 23"),
            new Route("Encode","x265 CPU medium","-c:v libx265 -preset medium -crf 26 -x265-params log-level=error"),
            new Route("Encode","SVT-AV1 CPU preset 8","-c:v libsvtav1 -preset 8 -crf 35"),
            new Route("Encode","NVIDIA NVENC H.264","-c:v h264_nvenc -preset p4"),
            new Route("Encode","NVIDIA NVENC HEVC","-c:v hevc_nvenc -preset p4"),
            new Route("Encode","NVIDIA NVENC AV1","-c:v av1_nvenc -preset p4"),
            new Route("Encode","Intel Quick Sync H.264","-c:v h264_qsv"),
            new Route("Encode","Intel Quick Sync HEVC","-c:v hevc_qsv"),
            new Route("Encode","Intel Quick Sync AV1","-c:v av1_qsv"),
            new Route("Encode","AMD AMF H.264","-c:v h264_amf"),
            new Route("Encode","AMD AMF HEVC","-c:v hevc_amf"),
            new Route("Encode","AMD AMF AV1","-c:v av1_amf"),
            new Route("Scale","zscale Lanczos x2 CPU","-vf zscale=w=iw*2:h=ih*2:filter=lanczos"),
            new Route("Scale","swscale Lanczos x2 CPU","-vf scale=iw*2:ih*2:flags=lanczos"),
            new Route("Decode","H.264 CPU","-hwaccel none"),
            new Route("Decode","H.264 NVIDIA CUDA","-hwaccel cuda -hwaccel_output_format cuda"),
            new Route("Decode","H.264 D3D11VA","-hwaccel d3d11va -hwaccel_output_format d3d11")
        };
        public static Route[] Routes { get { return (Route[])routes.Clone(); } }
        public static string HistoryFile { get { return Path.Combine(AppPaths.DataDir,"benchmark.txt"); } }
        public static string Cpu()
        {
            try { return Convert.ToString(Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString","")).Trim(); }
            catch { return "Unknown CPU"; }
        }
        static void Validate(int w,int h,int frames)
        {
            if(w<64 || h<64 || w>3840 || h>2160 || (w%2)!=0 || (h%2)!=0 || frames<1 || frames>600)
                throw new ArgumentOutOfRangeException("frames","Invalid benchmark fixture dimensions or count.");
        }
        static string Source(int w,int h)
        {
            return "-f lavfi -i testsrc2=s="+w.ToString(Fx.IC)+"x"+h.ToString(Fx.IC)+":r=60";
        }
        static Result Execute(string exe,Route route,string args,int expected,Func<bool> cancel,int timeout)
        {
            if(cancel()) throw new OperationCanceledException();
            var result=new Result {Test=route,ExitCode=-1,Note=""};
            var info=new ProcessStartInfo(exe,"-hide_banner -nostdin -n -loglevel error -xerror -nostats -progress pipe:1 "+args) {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true };
            var watch=Stopwatch.StartNew();
            using(var p=new Process { StartInfo=info })
            {
                try { p.Start(); }
                catch(Exception ex) { result.Note=ex.Message; return result; }
                var stdout=p.StandardOutput.ReadToEndAsync();
                var stderr=p.StandardError.ReadToEndAsync();
                try
                {
                    while(!p.WaitForExit(100))
                    {
                        if(cancel()) throw new OperationCanceledException();
                        if(watch.ElapsedMilliseconds>=timeout) throw new TimeoutException("Benchmark process timed out.");
                    }
                    if(cancel()) throw new OperationCanceledException();
                    p.WaitForExit();
                    watch.Stop();
                    result.ExitCode=p.ExitCode;
                    result.Seconds=watch.Elapsed.TotalSeconds;
                    string[] progress=stdout.Result.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
                    int count=0;
                    bool ended=false;
                    foreach(string line in progress)
                    {
                        if(line.StartsWith("frame=",StringComparison.Ordinal)) {
                            int n; if(int.TryParse(line.Substring(6).Trim(),NumberStyles.Integer,Fx.IC,out n)) count=n;
                        }
                        if(line=="progress=end") ended=true;
                    }
                    result.Frames=count;
                    result.Success=result.ExitCode==0 && ended && count==expected && result.Seconds>0;
                    if(!result.Success)
                    {
                        string err=stderr.Result.Trim();
                        result.Note="Exit "+result.ExitCode+", frames "+count+"/"+expected+
                            (ended?"":"; missing final progress")+(err.Length==0?"":"; "+err);
                    }
                }
                catch(TimeoutException ex) { result.Note=ex.Message; }
                finally
                {
                    if(!p.HasExited) { p.Kill(); p.WaitForExit(); }
                }
            }
            return result;
        }
        public static void MakeFixture(string exe,string path,int w,int h,int frames,Func<bool> cancel)
        {
            Validate(w,h,frames);
            if(File.Exists(path)) throw new IOException("Benchmark fixture already exists.");
            var t=Execute(exe,new Route("Fixture","H.264 fixture",""),Source(w,h)+
                " -map 0:v:0 -an -frames:v "+frames.ToString(Fx.IC)+" -pix_fmt yuv420p -c:v libx264 -preset ultrafast -crf 18 -f matroska "+Fx.Q(path),frames,cancel,300000);
            if(!t.Success || !File.Exists(path) || new FileInfo(path).Length==0)
                throw new InvalidOperationException("Decode fixture failed: "+t.Note);
        }
        public static Result Measure(string exe,int index,int w,int h,int frames,string fixture,Func<bool> cancel)
        {
            Validate(w,h,frames);
            if(index<0 || index>=routes.Length) throw new ArgumentOutOfRangeException("index");
            Route t=routes[index];
            string args;
            if(index<15)
                args=Source(w,h)+" -map 0:v:0 -an -frames:v "+frames.ToString(Fx.IC)+" "+t.Args;
            else
            {
                if(!File.Exists(fixture)) throw new FileNotFoundException("Decode fixture missing.",fixture);
                args=t.Args+" -i "+Fx.Q(fixture)+" -map 0:v:0 -an";
                // A software frame cannot enter hwdownload: hardware decode must really work.
                if(index>=16) args+=" -vf hwdownload,format=nv12";
            }
            return Execute(exe,t,args+" -fps_mode passthrough -f null -",frames,cancel,600000);
        }
        public static void SaveHistory(string path,string header,IEnumerable<Result> rows,bool cancelled)
        {
            var b=new StringBuilder(header.Replace("\r"," ").Replace("\n"," ")+"\n");
            foreach(var x in rows)
                b.Append(x.Test.Kind).Append('\t').Append(x.Test.Name).Append('\t')
                    .Append(x.Success?x.Fps.ToString("0.0",Fx.IC)+" fps":"FAILED: "+(x.Note??"").Replace("\r"," ").Replace("\n"," "))
                    .Append('\t').Append(x.Frames).Append(" frames\n");
            b.Append(cancelled?"Cancelled\n\n":"Finished\n\n");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.AppendAllText(path,b.ToString(),new UTF8Encoding(false));
        }
        public static void Run(string exe,bool uhd,Func<bool> cancel,Action<Result> report,Action<string> status,string history)
        {
            int w=uhd?3840:1920,h=uhd?2160:1080,frames=uhd?300:600;
            string dir=Fx.Temp("benchmark",""),fixture=Path.Combine(dir,"decode.mkv");
            var rows=new List<Result>();
            bool cancelled=false,finished=false;
            string header=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",Fx.IC)+" "+w+"x"+h+" "+frames+" frames; "+Cpu()+"; "+Environment.ProcessorCount+" threads; FFmpeg: "+exe;
            Directory.CreateDirectory(dir);
            try
            {
                string fixtureError=null;
                status("Generating H.264 decode fixture...");
                try { MakeFixture(exe,fixture,w,h,frames,cancel); }
                catch(OperationCanceledException) { throw; }
                catch(Exception ex) { fixtureError=ex.Message; status(fixtureError); }
                for(int i=0;i<routes.Length;i++)
                {
                    if(cancel()) throw new OperationCanceledException();
                    status("Testing "+routes[i].Name+" ("+(i+1)+"/"+routes.Length+")...");
                    var x=i>=15 && fixtureError!=null ? new Result {Test=routes[i],ExitCode=-1,Note=fixtureError} :
                        Measure(exe,i,w,h,frames,fixture,cancel);
                    rows.Add(x); report(x);
                }
                finished=true;
            }
            catch(OperationCanceledException) { cancelled=true; }
            finally
            {
                try { Directory.Delete(dir,true); }
                finally
                {
                    if(finished || cancelled) SaveHistory(history,header,rows,cancelled);
                }
            }
            status(cancelled?"Cancelled; partial results saved.":"Finished; results saved.");
        }
    }

    public sealed class BenchmarkForm : Form
    {
        readonly DarkCombo size;
        readonly FlatBtn run,stop,history;
        readonly DarkList table;
        readonly Label status;
        volatile bool busy,cancel;
        public BenchmarkForm()
        {
            Text="FFmpeg Forge Lite — CPU / GPU benchmark";
            BackColor=Theme.Bg; ForeColor=Theme.Text; Font=new Font("Segoe UI",9.5f);
            StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(Theme.S(980),Theme.S(700)); MinimumSize=new Size(Theme.S(730),Theme.S(420));
            var top=new FlowLayoutPanel {Dock=DockStyle.Top,Height=Theme.S(50),Padding=new Padding(Theme.S(8)),WrapContents=false,BackColor=Theme.Bg};
            size=new DarkCombo {DropDownStyle=ComboBoxStyle.DropDownList,Width=Theme.S(235),BackColor=Theme.Card,ForeColor=Theme.Text};
            size.Items.AddRange(new object[]{"1080p (10 s, 600 frames)","4K UHD (5 s, 300 frames)"}); size.SelectedIndex=0;
            run=new FlatBtn("Run benchmark"){Width=Theme.S(150),Height=Theme.S(30),Primary=true};
            stop=new FlatBtn("Stop"){Width=Theme.S(90),Height=Theme.S(30),Enabled=false};
            history=new FlatBtn("History"){Width=Theme.S(100),Height=Theme.S(30)};
            top.Controls.AddRange(new Control[]{size,run,stop,history});
            status=new Label {Dock=DockStyle.Bottom,Height=Theme.S(52),Padding=new Padding(Theme.S(8)),ForeColor=Theme.Muted,
                Text=ForgeBenchmark.Cpu()+" — "+Environment.ProcessorCount+" threads. End-to-end FPS; GPU decode includes download."};
            table=new DarkList {Dock=DockStyle.Fill,OwnerDraw=false};
            foreach(var c in new[]{"Test","Engine","FPS","x real time","Note"}) table.Columns.Add(c);
            int[] widths={80,245,90,100,350}; for(int i=0;i<widths.Length;i++) table.Columns[i].Width=Theme.S(widths[i]);
            var tips=new ToolTip(); tips.SetToolTip(history,"Open the saved benchmark history."); table.ShowItemToolTips=true;
            Controls.Add(table); Controls.Add(status); Controls.Add(top);
            run.Click+=(s,e)=>Start(); stop.Click+=(s,e)=>{cancel=true;status.Text="Cancelling...";};
            history.Click+=(s,e)=>{try { if(File.Exists(ForgeBenchmark.HistoryFile)) Process.Start("notepad.exe",Fx.Q(ForgeBenchmark.HistoryFile)); else status.Text="No benchmark history yet."; }catch(Exception ex){status.Text=ex.Message;}};
            FormClosed+=(s,e)=>tips.Dispose();
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this); }
        protected override void OnFormClosing(FormClosingEventArgs e) { if(busy){cancel=true;e.Cancel=true;status.Text="Cancelling; close again when finished.";} base.OnFormClosing(e); }
        void Ui(Action a) { if(!IsDisposed && IsHandleCreated) BeginInvoke(a); }
        void Start()
        {
            if(busy) return;
            string exe=Runner.FFmpeg;
            if(!File.Exists(exe)){status.Text="Configure FFmpeg first.";return;}
            bool uhd=size.SelectedIndex==1;
            busy=true;cancel=false;run.Enabled=false;size.Enabled=false;history.Enabled=false;stop.Enabled=true;table.Items.Clear();
            new Thread(()=>{
                try
                {
                    ForgeBenchmark.Run(exe,uhd,()=>cancel,x=>Ui(()=>{
                        var item=new ListViewItem(new[]{x.Test.Kind,x.Test.Name,x.Success?x.Fps.ToString("0.0",Fx.IC):"—",
                            x.Success?(x.Fps/60).ToString("0.00",Fx.IC):"",x.Success?"":x.Note.Replace("\r"," ").Replace("\n"," ")});
                        item.ToolTipText=x.Note; if(!x.Success)item.ForeColor=Theme.Muted;table.Items.Add(item);
                    }),s=>Ui(()=>status.Text=s),ForgeBenchmark.HistoryFile);
                }
                catch(Exception ex){Ui(()=>status.Text="Error: "+ex.Message);}
                finally {Ui(()=>{busy=false;run.Enabled=true;size.Enabled=true;history.Enabled=true;stop.Enabled=false;});}
            }){IsBackground=true}.Start();
        }
    }
}
