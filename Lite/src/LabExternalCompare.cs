using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using System.Net;

namespace FFmpegForge
{
    public static class LabExternalCompare
    {
        public static string Evaluate(Job source, Job output, int count, Action<string> log, Func<bool> cancel, bool allowResize=false,Action<int,int> progress=null)
        {
            if (!source.Probed) Runner.Probe(source);
            if (!output.Probed) Runner.Probe(output);
            if (!source.HasVideo || !output.HasVideo || source.IsInterlaced || output.IsInterlaced || source.Duration<=0 || output.Duration<=0) throw new InvalidOperationException("Both files must contain progressive video with known duration.");
            bool resize=source.Width!=output.Width||source.Height!=output.Height;
            if (source.IsHdr!=output.IsHdr) throw new InvalidOperationException("Dynamic range differs; compare with a matching reference.");
            if(resize && (!allowResize || Math.Abs((double)source.Width/source.Height/((double)output.Width/output.Height)-1)>0.005))throw new InvalidOperationException("Different dimensions require explicit same-aspect comparison at reference resolution.");
            if (Math.Abs(source.Duration-output.Duration)>0.12) throw new InvalidOperationException("File durations differ; compare matching trims.");
            if(source.IsHdr && (source.ColorTransfer!=output.ColorTransfer || source.ColorPrimaries!=output.ColorPrimaries || source.ColorSpace!=output.ColorSpace || source.ColorRange!=output.ColorRange)) throw new InvalidOperationException("HDR signal metadata differs; compare matching colorimetry.");
            string reason=LabVmafV1.Validate(source)??LabVmafV1.Validate(output);
            if(reason!=null)throw new InvalidOperationException(reason);
            var windows=new List<double[]>();
            double duration=Math.Min(source.Duration,output.Duration);
            bool full=count<0;
            List<double> fullSource=null,fullOutput=null;
            if(full){
                log("Checking complete decoded presentation timelines…");
                fullSource=SmartEncode.ReadTimeline(source.Path);fullOutput=SmartEncode.ReadTimeline(output.Path);
                if(!SmartEncode.SameTimeline(fullSource,fullOutput))throw new InvalidOperationException("Full presentation timestamps differ; no score reported.");
                double step=source.Width* (long)source.Height>4000000?6:15;
                for(double at=0;at<duration;at+=step)windows.Add(new[]{at,Math.Min(duration,at+step)});
            }else windows=SmartEncode.PlanWindows(0,duration,count,2);
            string metric=null,model=null;
            var all=new List<double>();var per=new List<string>();
            int groupSize=full?1:windows.Count;
            if(progress!=null)progress(0,windows.Count);
            for(int w=0;w<windows.Count;w+=groupSize){
                if(cancel())throw new OperationCanceledException();
                var selected=windows.Skip(w).Take(groupSize).ToList();
                SmartEncode.Session a=null,b=null;
                try {
                    string error;
                    a=SmartEncode.SamplesFromSource(source,selected,null,log,cancel,out error);
                    if(error!=null)throw new InvalidOperationException(error);
                    b=SmartEncode.SamplesFromSource(output,selected,resize?"scale="+source.Width+":"+source.Height+":flags=lanczos":null,log,cancel,out error);
                    if(error!=null)throw new InvalidOperationException(error);
                    if (a.WindowFrames.Count!=b.WindowFrames.Count || !SmartEncode.SameTimeline(a.Timeline,b.Timeline))
                        throw new InvalidOperationException("Sample presentation timestamps or frame counts differ; no score reported.");
                    for(int i=0;i<a.PartTimelines.Count;i++)
                        if(!SmartEncode.SameTimeline(a.PartTimelines[i],b.PartTimelines[i]))throw new InvalidOperationException("Sample "+(w+i+1)+" timeline differs.");
                    if(full && (!SmartEncode.SameTimeline(fullSource.Skip(all.Count).Take(a.Frames).ToList(),a.Timeline)||!SmartEncode.SameTimeline(fullOutput.Skip(all.Count).Take(b.Frames).ToList(),b.Timeline)))
                        throw new InvalidOperationException("A full-file chunk does not match the decoded original timeline.");
                    var scores=new List<double>();
                    double mean=SmartEncode.Score(a,b.Ref,"external",scores,cancel,out error);
                    if(double.IsNaN(mean)||scores.Count!=a.Frames)throw new InvalidOperationException(error??"Incomplete frame scores.");
                    metric=a.Metric;model=a.Model;all.AddRange(scores);int offset=0;
                    if(progress!=null)progress(Math.Min(w+groupSize,windows.Count),windows.Count);
                    for(int i=0;i<a.WindowFrames.Count;i++){
                        var values=scores.Skip(offset).Take(a.WindowFrames[i]).ToList();offset+=values.Count;
                        per.Add(TimeSpan.FromSeconds(a.Windows[i][0]).ToString()+"  "+F(values.Average())+" ("+F(values.Min())+")");
                    }
                } finally {if(a!=null)a.Cleanup();if(b!=null)b.Cleanup();}
            }
            if(all.Count==0||(full&&all.Count!=fullSource.Count))throw new InvalidOperationException("Incomplete measurement; full-file frame count not covered.");
            var ordered=all.OrderBy(x=>x).ToList();
            var lines=new List<string> {
                "External output comparison — "+(full?"complete file (bounded chunks)":"decoded samples")+", no trial encoding",
                "Reference: "+Path.GetFileName(source.Path),
                "Output: "+Path.GetFileName(output.Path),
                "Actual file sizes: "+SmartEncode.Size(new FileInfo(source.Path).Length)+" → "+SmartEncode.Size(new FileInfo(output.Path).Length),
                "Resolution: "+source.Width+" x "+source.Height+(resize?" (output "+output.Width+" x "+output.Height+" Lanczos-rescaled to reference; includes resolution loss)":""),
                "Metric: "+metric+(metric.EndsWith("v1")?" / "+model:""),
                source.ColorTransfer=="arib-std-b67"?"HLG measurement: common 1000-nit PQ display reference, no SDR conversion.":"",
                (full?"Full file chunks: ":"Samples: ")+windows.Count+" / "+all.Count+" decoded frames; matching sample timestamps verified.",
                "Mean: "+F(all.Average())+"   P5: "+F(ordered[(int)Math.Floor((ordered.Count-1)*0.05)])+"   Minimum: "+F(ordered[0]),
                "", "Part averages (minimum):"
            };
            lines.AddRange(per);
            lines.Add("");lines.Add("Frame-average score is not proof of texture, grain fidelity or temporal quality. "+(full?"Every decoded frame is counted; temporal features reset at each chunk.":"Measurements cover selected samples only."));
            return string.Join("\r\n",lines);
        }
        static string F(double d){return d.ToString("0.00",CultureInfo.InvariantCulture);}
    }

    internal sealed class LabExternalForm : Form
    {
        readonly Job source;
        readonly TextBox output, result;
        readonly FlatBtn run, stop, save, diagnosticZip;LabDiagnostics diagnostics;
        readonly LabRunProgress progress;
        Thread worker;
        volatile bool cancel;
        public LabExternalForm(Job j)
        {
            source=j;
            Text="Encoding Lab — External output comparison"; BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9.5f);
            ClientSize=new Size(Theme.S(850),Theme.S(620));MinimumSize=new Size(Theme.S(650),Theme.S(420));StartPosition=FormStartPosition.CenterParent;
            var top=new TableLayoutPanel{Dock=DockStyle.Top,ColumnCount=2,AutoSize=true,Padding=new Padding(Theme.S(12)),BackColor=Theme.Panel};
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Theme.S(125)));
            var caption=new Label{Text="Reference: "+Path.GetFileName(source.Path),AutoSize=true,ForeColor=Theme.Text,MaximumSize=new Size(Theme.S(640),0)};top.Controls.Add(caption);top.SetColumnSpan(caption,2);
            output=new TextBox{Dock=DockStyle.Fill,ReadOnly=true,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.FixedSingle};
            var browse=new FlatBtn("Browse…"){Dock=DockStyle.Fill,Height=Theme.S(32)};
            top.Controls.Add(output);top.Controls.Add(browse);
            var full=new CheckBox{Text="Compare full file (slower, bounded temporary chunks)",AutoSize=true,ForeColor=Theme.Text};top.Controls.Add(full);top.SetColumnSpan(full,2);
            var resize=new CheckBox{Text="Allow same-aspect resize to reference resolution (Lanczos)",AutoSize=true,ForeColor=Theme.Text};top.Controls.Add(resize);top.SetColumnSpan(resize,2);
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=Theme.S(55),Padding=new Padding(Theme.S(8)),BackColor=Theme.Side};
            run=new FlatBtn("Compare"){Width=Theme.S(120),Height=Theme.S(34),Primary=true,Enabled=false};
            stop=new FlatBtn("Stop"){Width=Theme.S(90),Height=Theme.S(34),Enabled=false};
            save=new FlatBtn("Save HTML…"){Width=Theme.S(130),Height=Theme.S(34),Enabled=false};
            footer.Controls.Add(run);footer.Controls.Add(stop);footer.Controls.Add(save);diagnosticZip=new FlatBtn("Diagnostic ZIP…"){Width=Theme.S(146),Height=Theme.S(34),Enabled=false};footer.Controls.Add(diagnosticZip);diagnosticZip.Click+=(o,e)=>{if(diagnostics!=null)diagnostics.ExportDialog(this);};
            result=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.None};
            progress=new LabRunProgress();Controls.Add(result);Controls.Add(top);Controls.Add(progress);Controls.Add(footer);
            browse.Click+=(s,e)=>{using(var d=new OpenFileDialog{Filter="Video files|*.mkv;*.mp4;*.mov;*.webm;*.avi;*.ts;*.m2ts|All files|*.*"}){if(d.ShowDialog(this)==DialogResult.OK){output.Text=d.FileName;run.Enabled=true;save.Enabled=false;result.Clear();}}};
            run.Click+=(s,e)=>{
                if(worker!=null&&worker.IsAlive)return;
                var candidate=new Job{Path=output.Text};int count=full.Checked?-1:0;bool allowResize=resize.Checked;cancel=false;run.Enabled=browse.Enabled=save.Enabled=diagnosticZip.Enabled=false;stop.Enabled=true;result.Text="Analysing matched samples…";progress.Start(0);
                worker=new Thread(()=>{
                    string report;bool ok=false;
                    using(var diag=new LabDiagnostics("external")){diagnostics=diag;diag.Log("Reference "+source.Path+"; output "+candidate.Path+"; count "+count+"; resize "+allowResize);
                    try {report=LabExternalCompare.Evaluate(source,candidate,count,msg=>{diag.Log(msg);UI(()=>result.Text=msg);},()=>cancel,allowResize,(done,total)=>UI(()=>progress.Update(done,total)));ok=true;}
                    catch(Exception ex){report=ex.Message;}diag.Write("comparison.txt",report);diag.Log(cancel?"Stopped.":ok?"Completed.":"Failed.");}
                    UI(()=>{result.Text=report;diagnosticZip.Enabled=true;save.Enabled=ok;run.Enabled=browse.Enabled=true;stop.Enabled=false;progress.Finish(ok);});
                }){IsBackground=true};worker.Start();
            };
            stop.Click+=(s,e)=>{cancel=true;result.Text="Stopping…";};
            save.Click+=(s,e)=>{using(var d=new SaveFileDialog{Filter="HTML report|*.html",FileName="Encoding Lab comparison.html"}){if(d.ShowDialog(this)==DialogResult.OK)try{File.WriteAllText(d.FileName,"<!doctype html><meta charset=\"utf-8\"><title>Encoding Lab comparison</title><body style=\"background:#16171a;color:#eee;font-family:Segoe UI\"><pre style=\"white-space:pre-wrap\">"+WebUtility.HtmlEncode(result.Text)+"</pre></body>");}catch(Exception ex){MessageBox.Show(this,ex.Message);}}};
            FormClosing+=(s,e)=>{if(worker!=null&&worker.IsAlive){cancel=true;e.Cancel=true;result.Text="Stopping… close again when finished.";}};
        }
        void UI(Action a){try{if(!IsDisposed)BeginInvoke(a);}catch{}}
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);DarkNativeScroll.Attach(this);}
    }
}
