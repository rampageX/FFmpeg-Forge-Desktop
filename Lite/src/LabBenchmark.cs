using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    public static class LabBenchmark
    {
        static string Q(string x){return "\""+x+"\"";}
        static string N(double x){return x.ToString("0.000",CultureInfo.InvariantCulture);}
        public static bool[] Order(){return new[]{false,true,true,false,false,true};}
        public static double MaxDelta(IList<double> a,IList<double> b)
        {
            if(a.Count==0||a.Count!=b.Count||a.Any(x=>double.IsNaN(x)||double.IsInfinity(x))||b.Any(x=>double.IsNaN(x)||double.IsInfinity(x)))throw new InvalidDataException("Invalid per-frame comparison.");
            return a.Zip(b,(x,y)=>Math.Abs(x-y)).Max();
        }
        static void Stage(Action<string> log,string name,Stopwatch watch){log(name+": "+N(watch.Elapsed.TotalSeconds)+" s");watch.Restart();}
        public static void RunCase(Job source,int w,int h,int seconds,Action<string> log,Func<bool> cancel,Action measured)
        {
            if(LabVmafV1.ToolPath==null||LabVmafV1.GpuToolPath==null)throw new InvalidOperationException("Both native VMAF helpers required.");
            if(source.Duration<=0||source.FpsNum<=0||source.FpsDen<=0)throw new InvalidDataException("Source duration or rate unavailable.");
            double duration=Math.Min(source.Duration,seconds),start=(source.Duration-duration)/2;
            string root=LabWorkspaceSettings.PrepareTempRoot(null);
            long estimate=(long)Math.Ceiling(duration*source.FpsNum/source.FpsDen*w*h*6.0);
            if(new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace<estimate*2+256L*1024*1024)throw new IOException("Insufficient LAB workspace. Approximate free space required: "+N(estimate*2/1073741824.0)+" GiB (raw pair plus intermediate headroom).");
            var watch=Stopwatch.StartNew();SmartEncode.Session s=null;string err;
            try{
                log("Case "+(source.IsHdr?"HDR10":"SDR")+" "+w+"x"+h+"; input "+source.Path+" "+source.Width+"x"+source.Height+"; window "+N(start)+" + "+N(duration)+" s");
                string filter="scale="+w+":"+h+":force_original_aspect_ratio=decrease:force_divisible_by=2:flags=lanczos,pad="+w+":"+h+":(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p10le";
                s=SmartEncode.SamplesFromSource(source,new List<double[]>{new[]{start,start+duration}},filter,log,cancel,out err);
                if(err!=null)throw new InvalidOperationException(err);
                if(s.W!=w||s.H!=h)throw new InvalidDataException("Unexpected reference dimensions.");
                Stage(log,"Reference preparation",watch);
                string dist=Path.Combine(s.Dir,"benchmark.mkv"),tail;
                if(SmartEncode.Exec(Runner.FFmpeg,"-hide_banner -nostdin -y -loglevel error -i "+Q(s.Ref)+" -map 0:v:0 -an -sn -dn -fps_mode passthrough -enc_time_base demux -c:v hevc_nvenc -preset p4 -tune hq -pix_fmt p010le -rc constqp -qp 27"+LabVmafV1.Tags(source)+" "+Q(dist),s.Dir,cancel,null,out tail)!=0)throw new InvalidOperationException("Shared HEVC NVENC encode failed: "+tail);
                Stage(log,"Shared encode (HEVC NVENC P4 QP27)",watch);
                var a=new Job{Path=s.Ref};var b=new Job{Path=dist};Runner.Probe(a);Runner.Probe(b);
                if(a.Width!=w||b.Width!=w||a.Height!=h||b.Height!=h||!SmartEncode.SameTimeline(s.Timeline,SmartEncode.ReadTimeline(dist)))throw new InvalidDataException("Shared encode dimensions/timeline mismatch.");
                if(source.IsHdr&&(LabVmafV1.Validate(a)!=null||LabVmafV1.Validate(b)!=null||a.ColorTransfer!=source.ColorTransfer||b.ColorTransfer!=a.ColorTransfer||a.ColorRange!=source.ColorRange||b.ColorRange!=a.ColorRange))throw new InvalidDataException("HDR signal metadata mismatch.");
                Stage(log,"Validation",watch);
                string rr=Path.Combine(s.Dir,"reference.yuv"),dd=Path.Combine(s.Dir,"distorted.yuv");
                long rawBytes=(long)s.W*s.H*3*s.Frames;
                if(new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace<rawBytes*2+64L*1024*1024)throw new IOException("Insufficient space for the exact raw pair.");
                if(!LabVmafV1.Raw(s,s.Ref,rr,cancel,out err))throw new InvalidOperationException(err);
                Stage(log,"Raw reference export",watch);
                if(!LabVmafV1.Raw(s,dist,dd,cancel,out err))throw new InvalidOperationException(err);
                Stage(log,"Raw distorted export",watch);
                log("Frames "+s.Frames+"; model "+s.Model+"; raw bytes per input "+rawBytes+"; both files reused for all six trials.");
                var cpu=new List<double>();var gpu=new List<double>();List<double> baseline=null;
                var scores=new List<List<double>>();var names=new List<string>();int c=0,g=0;
                foreach(bool useGpu in Order()){
                    if(cancel())throw new OperationCanceledException();
                    string name=useGpu?"Vulkan "+(++g):"CPU "+(++c);
                    log(name+" scoring…");string stat=Path.Combine(s.Dir,"benchmark-score.csv");if(File.Exists(stat))File.Delete(stat);
                    watch.Restart();
                    int rc=SmartEncode.Exec(useGpu?LabVmafV1.GpuToolPath:LabVmafV1.ToolPath,LabVmafV1.ScoreArgs(s,rr,dd,stat,useGpu),s.Dir,cancel,null,out tail);
                    double time=watch.Elapsed.TotalSeconds;
                    if(rc!=0)throw new InvalidOperationException(name+" failed: "+tail);
                    var values=SmartEncode.ReadFrameScores(stat,true);
                    if(values.Count!=s.Frames)throw new InvalidDataException(name+" frame count mismatch.");
                    if(baseline==null)baseline=values;
                    double delta=MaxDelta(baseline,values);
                    double fps=s.Frames/Math.Max(.000001,time);
                    (useGpu?gpu:cpu).Add(fps);scores.Add(values);names.Add(name);
                    if(LabDiagnostics.Current!=null)LabDiagnostics.Current.Frames(w+"x"+h+" "+(source.IsHdr?"HDR10":"SDR")+" "+name,values);
                    log(name+": "+N(time)+" s; "+N(fps)+" fps; mean "+N(values.Average())+"; max delta vs CPU 1 "+delta.ToString("R",CultureInfo.InvariantCulture));
                    measured();
                }
                double cm=cpu.OrderBy(x=>x).ElementAt(1),gm=gpu.OrderBy(x=>x).ElementAt(1);
                double cross=0;for(int i=0;i<scores.Count;i++)for(int j=i+1;j<scores.Count;j++)if(names[i].StartsWith("CPU")!=names[j].StartsWith("CPU"))cross=Math.Max(cross,MaxDelta(scores[i],scores[j]));
                log("Median CPU "+N(cm)+" fps; Vulkan "+N(gm)+" fps; Vulkan/CPU "+N(gm/cm)+"x; maximum cross-engine frame difference "+cross.ToString("R",CultureInfo.InvariantCulture));
            }finally{if(s!=null)s.Cleanup();}
        }
    }

    internal sealed class LabBenchmarkForm : Form
    {
        readonly TextBox sdr,hdr,status;
        readonly DarkNumeric duration;
        readonly CheckBox hd,uhd;
        readonly FlatBtn run,stop,zip;
        readonly LabRunProgress progress;
        readonly Panel settings;
        LabDiagnostics diag;Thread worker;volatile bool cancel;
        public LabBenchmarkForm(Job source)
        {
            Text="Encoding Lab — VMAF Benchmark";StartPosition=FormStartPosition.CenterParent;BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9.5f);
            ClientSize=new Size(Theme.S(900),Theme.S(650));MinimumSize=new Size(Theme.S(720),Theme.S(480));
            var config=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,Padding=new Padding(Theme.S(12)),BackColor=Theme.Panel};
            settings=config;config.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));config.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Theme.S(110)));
            Func<string,string,TextBox> file=(label,value)=>{
                var cap=new Label{Text=label,AutoSize=true};config.Controls.Add(cap);config.SetColumnSpan(cap,2);
                var box=new TextBox{Text=value,ReadOnly=true,Dock=DockStyle.Fill,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.FixedSingle};var browse=new FlatBtn("Browse…"){Dock=DockStyle.Fill,Height=Theme.S(30)};config.Controls.Add(box);config.Controls.Add(browse);
                browse.Click+=(o,e)=>{using(var d=new OpenFileDialog{Filter="Video|*.mkv;*.mp4;*.mov;*.webm;*.avi;*.ts;*.m2ts|All|*.*"})if(d.ShowDialog(this)==DialogResult.OK)box.Text=d.FileName;};
                var clear=new FlatBtn("Clear"){Height=Theme.S(26),Width=Theme.S(90)};config.Controls.Add(clear);config.SetColumnSpan(clear,2);clear.Click+=(o,e)=>box.Clear();return box;
            };
            sdr=file("SDR source (optional)",source.IsHdr?"":source.Path);hdr=file("HDR10 / PQ source (optional)",source.ColorTransfer=="smpte2084"?source.Path:"");
            var options=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true};
            hd=new CheckBox{Text="1080p",Checked=true,AutoSize=true};uhd=new CheckBox{Text="4K",Checked=true,AutoSize=true};
            duration=new DarkNumeric{Minimum=2,Maximum=60,Value=10,Width=Theme.S(65),BackColor=Theme.Card,ForeColor=Theme.Text};
            options.Controls.Add(hd);options.Controls.Add(uhd);options.Controls.Add(new Label{Text="Seconds per case",AutoSize=true});options.Controls.Add(duration);config.Controls.Add(options);config.SetColumnSpan(options,2);
            var note=new Label{Text="One shared HEVC NVENC encode and raw pair per case. CPU / Vulkan × 3, alternating order. LAB Temp requires substantial free space; use native-resolution sources when possible.",AutoSize=true,MaximumSize=new Size(Theme.S(660),0),ForeColor=Theme.Muted};config.Controls.Add(note);config.SetColumnSpan(note,2);
            status=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.None};
            var foot=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=Theme.S(50),Padding=new Padding(Theme.S(6)),BackColor=Theme.Side};
            run=new FlatBtn("Run benchmark"){Primary=true,Width=Theme.S(145),Height=Theme.S(34)};stop=new FlatBtn("Stop"){Enabled=false,Width=Theme.S(90),Height=Theme.S(34)};zip=new FlatBtn("Diagnostic ZIP…"){Enabled=false,Width=Theme.S(150),Height=Theme.S(34)};
            foot.Controls.Add(run);foot.Controls.Add(stop);foot.Controls.Add(zip);progress=new LabRunProgress();Controls.Add(status);Controls.Add(config);Controls.Add(progress);Controls.Add(foot);
            run.Click+=(o,e)=>Start();stop.Click+=(o,e)=>cancel=true;zip.Click+=(o,e)=>{if(diag!=null)diag.ExportDialog(this);};
            FormClosing+=(o,e)=>{if(worker!=null&&worker.IsAlive){cancel=true;e.Cancel=true;}};
        }
        void UI(Action a){try{if(!IsDisposed)BeginInvoke(a);}catch{}}
        void Start()
        {
            if(worker!=null&&worker.IsAlive)return;
            string[] paths={sdr.Text,hdr.Text};int[] heights=new[]{hd.Checked?1080:0,uhd.Checked?2160:0}.Where(x=>x!=0).ToArray();
            int total=paths.Count(x=>!string.IsNullOrWhiteSpace(x))*heights.Length*6,seconds=(int)duration.Value;
            if(total==0){status.Text="Select source(s) and resolution(s).";return;}
            cancel=false;status.Clear();settings.Enabled=run.Enabled=zip.Enabled=false;stop.Enabled=true;progress.Start(total);
            worker=new Thread(()=>{
                int done=0,failed=0;var lines=new List<string>();
                using(var d=new LabDiagnostics("benchmark")){
                    diag=d;
                    Action<string> log=x=>{d.Log(x);lines.Add(x);UI(()=>status.AppendText(x+"\r\n"));};
                    try{
                        LabVmafV1.ProbeGpu(()=>cancel,log);
                        for(int i=0;i<paths.Length&&!cancel;i++){
                            if(string.IsNullOrWhiteSpace(paths[i]))continue;
                            var job=new Job{Path=paths[i]};Runner.Probe(job);
                            if((i==0&&job.IsHdr)||(i==1&&(job.ColorTransfer!="smpte2084"||LabVmafV1.Validate(job)!=null))){log("Invalid SDR/HDR10 source: "+paths[i]);failed++;continue;}
                            foreach(int h in heights){
                                if(cancel)break;
                                try{LabBenchmark.RunCase(job,h==1080?1920:3840,h,seconds,log,()=>cancel,()=>{int n=++done;UI(()=>progress.Update(n,total));});}
                                catch(Exception ex){failed++;log("Case failed: "+ex.Message);}
                            }
                        }
                    }catch(Exception ex){failed++;log(ex.Message);}
                    log(cancel?"Stopped.":failed==0?"Benchmark complete.":"Benchmark incomplete; failed cases: "+failed);
                    d.Write("benchmark.txt",string.Join("\r\n",lines));
                    d.Write("benchmark.html","<!doctype html><meta charset=\"utf-8\"><title>VMAF Benchmark</title><pre>"+System.Net.WebUtility.HtmlEncode(string.Join("\n",lines))+"</pre>");
                }
                UI(()=>{progress.Finish(!cancel&&failed==0&&done==total);settings.Enabled=run.Enabled=zip.Enabled=true;stop.Enabled=false;});
            }){IsBackground=true};worker.Start();
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);DarkNativeScroll.Attach(this);}
    }
}
