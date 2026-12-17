using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    internal sealed class LabMatrixForm : Form
    {
        readonly ListBox files, plans;
        readonly ComboBox codec,mode,preset,tune,spatial,temporal,denoise;
        readonly TextBox values,aq,look,bframes,grain,status;
        readonly DarkNumeric samples;
        readonly CheckBox detail,smart,keepClips,gpuScore,compareScore;
        readonly LabRunProgress progress;
        readonly TextBox tempRootBox,outputRootBox;
        readonly FlatBtn tempBrowseBtn,outputBrowseBtn;
        readonly DarkNumeric budget;
        readonly FlatBtn sessionBtn,newSessionBtn;
        readonly Panel parameterPanel;
        string sessionPath;LabExperimentState memoryState;
        readonly Dictionary<Control,CheckBox> locks=new Dictionary<Control,CheckBox>();
        readonly FlatBtn previewPlan;
        bool initializing=true;
        readonly Dictionary<string,LabNvencCapabilities> capabilities=new Dictionary<string,LabNvencCapabilities>();
        string capabilityExe;
        LabNvencCapabilities Capabilities(SmartEncode.Codec c){
            if(capabilityExe!=Runner.FFmpeg){capabilities.Clear();capabilityExe=Runner.FFmpeg;}
            LabNvencCapabilities cap;
            if(!capabilities.TryGetValue(c.Key,out cap)){cap=LabNvencCapabilities.Probe(c);capabilities[c.Key]=cap;}
            return cap;
        }
        readonly FlatBtn run,stop,save,addPlan,removePlan,addFiles,removeFiles;
        List<LabTrial> trials=new List<LabTrial>();
        volatile bool cancel;Thread worker;string html;LabDiagnostics diagnostics;readonly FlatBtn diagnosticZip;
        public LabMatrixForm(Job j)
        {
            Text="Encoding Lab — Batch / parameter experiments";StartPosition=FormStartPosition.CenterParent;
            BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9.5f);ClientSize=new Size(Theme.S(1120),Theme.S(780));MinimumSize=new Size(Theme.S(820),Theme.S(620));
            var left=parameterPanel=new Panel{Dock=DockStyle.Left,Width=Theme.S(390),AutoScroll=true,Padding=new Padding(Theme.S(12)),BackColor=Theme.Panel};
            var fields=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,BackColor=Theme.Panel};fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));left.Controls.Add(fields);
            Action<string,Control> field=(name,c)=>{
                var header=new FlowLayoutPanel{AutoSize=true,WrapContents=true,Dock=DockStyle.Top,Margin=new Padding(0,Theme.S(9),0,0)};
                header.Controls.Add(new Label{Text=name,AutoSize=true,ForeColor=Theme.Muted,Margin=new Padding(0,3,4,0)});
                if(name!="Samples per file (0 automatic)"&&name!="Rate control (VBR / CBR values in kb/s)"&&name!="Smart configuration budget"){
                    var fixedValue=new CheckBox{Text="Lock",AutoSize=true,Checked=name!="Values (comma separated)",ForeColor=Theme.Text};
                    locks.Add(c,fixedValue);header.Controls.Add(fixedValue);
                    fixedValue.CheckedChanged+=(sender,e)=>{if(!initializing)ChangeLock(c);};
                }
                fields.Controls.Add(header);c.Dock=DockStyle.Top;fields.Controls.Add(c);
            };
            codec=Combo(SmartEncode.All.Select(x=>x.Key).ToArray());codec.SelectedItem="nvav1";field("Codec",codec);
            mode=Combo(new[]{"CQ","QP","CRF","VBR","CBR","BPP"});mode.SelectedItem="BPP";field("Rate control (VBR / CBR values in kb/s)",mode);
            values=Box("0.025,0.03,0.035,0.04,0.05,0.06");field("Values (comma separated)",values);
            preset=Combo(new[]{"0","1","2","3","4","5","6"});preset.SelectedIndex=3;field("Preset (0–5; 6=NV P3)",preset);
            tune=Combo(new[]{"hq","uhq"});field("NVENC tuning",tune);
            spatial=Combo(new[]{"-1","0","1"});field("Spatial AQ (-1 default)",spatial);
            temporal=Combo(new[]{"-1","0","1"});field("Temporal AQ (-1 default)",temporal);
            aq=Box("-1");field("AQ strength (-1 default, 1–15; spatial on)",aq);
            look=Box("-1");field("Lookahead (-1 default, 0–32)",look);
            bframes=Box("-1");field("B frames (-1 default, 0–4)",bframes);
            grain=Box("-1");field("SVT film grain (-1 unchanged, 0–50)",grain);
            denoise=Combo(new[]{"-1","0","1"});field("SVT film-grain denoise (-1 default)",denoise);
            previewPlan=new FlatBtn("Preview matrix"){Height=Theme.S(34),Dock=DockStyle.Top};fields.Controls.Add(previewPlan);
            addPlan=new FlatBtn("Add configurations"){Height=Theme.S(34),Dock=DockStyle.Top};fields.Controls.Add(addPlan);
            samples=new DarkNumeric{Minimum=0,Maximum=16,Value=0,BackColor=Theme.Card,ForeColor=Theme.Text};field("Samples per file (0 automatic)",samples);
            detail=new CheckBox{Text="Measure local texture / bright peaks",Checked=true,AutoSize=true,ForeColor=Theme.Text};fields.Controls.Add(detail);
            gpuScore=new CheckBox{Text="Vulkan VMAF v1 (experimental; no fallback)",AutoSize=true,ForeColor=Theme.Text};fields.Controls.Add(gpuScore);
            compareScore=new CheckBox{Text="CPU / Vulkan A/B on same frames (diagnostic)",AutoSize=true,ForeColor=Theme.Text,Enabled=false};fields.Controls.Add(compareScore);
            gpuScore.CheckedChanged+=(s,e)=>{compareScore.Enabled=gpuScore.Checked;if(!gpuScore.Checked)compareScore.Checked=false;};
            smart=new CheckBox{Text="Smart search (uncheck for full matrix)",Checked=true,AutoSize=true,ForeColor=Theme.Text};fields.Controls.Add(smart);
            budget=new DarkNumeric{Minimum=1,Maximum=LabMatrixPlanner.MaxTrials,Value=48,BackColor=Theme.Card,ForeColor=Theme.Text};field("Smart configuration budget",budget);
            smart.CheckedChanged+=(s,e)=>budget.Enabled=smart.Checked;
            tempRootBox=Box(LabWorkspaceSettings.TempRoot);tempRootBox.ReadOnly=true;
            outputRootBox=Box(LabWorkspaceSettings.OutputRoot);outputRootBox.ReadOnly=true;
            fields.Controls.Add(new Label{Text="LAB working folder (samples and temporary encodes)",AutoSize=true,ForeColor=Theme.Muted,Margin=new Padding(0,Theme.S(9),0,Theme.S(2))});
            var tempRow=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Dock=DockStyle.Top,Margin=new Padding(0)};
            tempRootBox.Width=Theme.S(260);tempBrowseBtn=new FlatBtn("Browse…"){Width=Theme.S(82),Height=Theme.S(28)};tempRow.Controls.Add(tempRootBox);tempRow.Controls.Add(tempBrowseBtn);fields.Controls.Add(tempRow);
            keepClips=new CheckBox{Text="Keep encoded test clips",Checked=false,AutoSize=true,ForeColor=Theme.Text,Margin=new Padding(0,Theme.S(9),0,Theme.S(2))};fields.Controls.Add(keepClips);
            fields.Controls.Add(new Label{Text="Saved files are short video-only MKVs (no audio/subtitles).",AutoSize=true,ForeColor=Theme.Muted,Margin=new Padding(Theme.S(20),0,0,Theme.S(2))});
            fields.Controls.Add(new Label{Text="Retained clips folder",AutoSize=true,ForeColor=Theme.Muted,Margin=new Padding(0,Theme.S(3),0,Theme.S(2))});
            var outputRow=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Dock=DockStyle.Top,Margin=new Padding(0)};
            outputRootBox.Width=Theme.S(260);outputBrowseBtn=new FlatBtn("Browse…"){Width=Theme.S(82),Height=Theme.S(28)};outputRow.Controls.Add(outputRootBox);outputRow.Controls.Add(outputBrowseBtn);fields.Controls.Add(outputRow);
            outputRow.Enabled=keepClips.Checked;
            keepClips.CheckedChanged+=(s,e)=>outputRow.Enabled=keepClips.Checked;
            tempBrowseBtn.Click+=(s,e)=>{try{if(LabWorkspaceSettings.BrowseTempRoot(this))tempRootBox.Text=LabWorkspaceSettings.TempRoot;}catch(Exception ex){status.Text=ex.Message;}};
            outputBrowseBtn.Click+=(s,e)=>{try{if(LabWorkspaceSettings.BrowseOutputRoot(this))outputRootBox.Text=LabWorkspaceSettings.OutputRoot;}catch(Exception ex){status.Text=ex.Message;}};
            sessionBtn=new FlatBtn("Session file (optional)…"){Height=Theme.S(34),Dock=DockStyle.Top};fields.Controls.Add(sessionBtn);
            newSessionBtn=new FlatBtn("New session / clear cache selection"){Height=Theme.S(34),Dock=DockStyle.Top};fields.Controls.Add(newSessionBtn);
            var right=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new Padding(Theme.S(12)),BackColor=Theme.Bg};
            right.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(26)));right.RowStyles.Add(new RowStyle(SizeType.Percent,28));right.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(38)));right.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(26)));right.RowStyles.Add(new RowStyle(SizeType.Percent,36));right.RowStyles.Add(new RowStyle(SizeType.Percent,36));
            right.Controls.Add(new Label{Text="Sample library",ForeColor=Theme.Text,AutoSize=true});
            files=List();files.Items.Add(j.Path);right.Controls.Add(files);
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,BackColor=Theme.Bg};
            addFiles=new FlatBtn("Add files…"){Width=Theme.S(120),Height=Theme.S(30)};removeFiles=new FlatBtn("Remove selected"){Width=Theme.S(135),Height=Theme.S(30)};buttons.Controls.Add(addFiles);buttons.Controls.Add(removeFiles);right.Controls.Add(buttons);
            right.Controls.Add(new Label{Text="Configurations (select to remove)",ForeColor=Theme.Text,AutoSize=true});
            plans=List();right.Controls.Add(plans);
            status=Box("");status.Multiline=true;status.ReadOnly=true;status.ScrollBars=ScrollBars.Vertical;status.Dock=DockStyle.Fill;right.Controls.Add(status);
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=Theme.S(50),Padding=new Padding(Theme.S(6)),BackColor=Theme.Side};
            run=new FlatBtn("Run experiments"){Width=Theme.S(150),Height=Theme.S(34),Primary=true};stop=new FlatBtn("Stop"){Width=Theme.S(90),Height=Theme.S(34),Enabled=false};save=new FlatBtn("Save HTML…"){Width=Theme.S(130),Height=Theme.S(34),Enabled=false};removePlan=new FlatBtn("Remove configuration"){Width=Theme.S(175),Height=Theme.S(34)};footer.Controls.Add(run);footer.Controls.Add(stop);footer.Controls.Add(save);footer.Controls.Add(removePlan);diagnosticZip=new FlatBtn("Diagnostic ZIP…"){Width=Theme.S(146),Height=Theme.S(34),Enabled=false};footer.Controls.Add(diagnosticZip);diagnosticZip.Click+=(o,e)=>{if(diagnostics!=null)diagnostics.ExportDialog(this);};
            progress=new LabRunProgress();Controls.Add(right);Controls.Add(left);Controls.Add(progress);Controls.Add(footer);
            codec.SelectedIndexChanged+=(s,e)=>SyncCodec();SyncCodec();initializing=false;
            previewPlan.Click+=(s,e)=>{try{var p=BuildPlan();status.Text=PlanText(p);}catch(Exception ex){status.Text=ex.Message;}};
            mode.SelectedIndexChanged+=(s,e)=>{if(mode.Text=="BPP")values.Text="0.025,0.03,0.035,0.04,0.05,0.06";else if(mode.Text=="CBR"||mode.Text=="VBR")values.Text="1500,2500,3500";else values.Text="20,24,28,32";if(Locked(values))values.Text=values.Text.Split(',')[0];};
            addFiles.Click+=(s,e)=>{using(var d=new OpenFileDialog{Multiselect=true,Filter="Video|*.mkv;*.mp4;*.mov;*.webm;*.avi;*.ts;*.m2ts|All|*.*"}){if(d.ShowDialog(this)==DialogResult.OK)foreach(var p in d.FileNames)if(!files.Items.Contains(p))files.Items.Add(p);}};
            removeFiles.Click+=(s,e)=>{foreach(var item in files.SelectedItems.Cast<object>().ToArray())files.Items.Remove(item);};
            addPlan.Click+=(s,e)=>{try{AddPlans();}catch(Exception ex){status.Text=ex.Message;}};
            removePlan.Click+=(s,e)=>{var indices=plans.SelectedIndices.Cast<int>().OrderByDescending(i=>i).ToArray();foreach(int i in indices){trials.RemoveAt(i);plans.Items.RemoveAt(i);}};
            sessionBtn.Click+=(s,e)=>{
                using(var d=new SaveFileDialog{Filter="Encoding Lab session|*.lab.xml",FileName="Encoding Lab.lab.xml",OverwritePrompt=false}){
                    if(d.ShowDialog(this)!=DialogResult.OK)return;
                    try{
                        if(File.Exists(d.FileName)){
                            var m=LabExperimentState.ReadManifest(d.FileName);
                            if(m.Trials.Count==0||m.Trials.Count>LabMatrixPlanner.MaxTrials||m.Paths.Count==0||m.Samples<0||m.Samples>16||m.Budget<1||m.Budget>LabMatrixPlanner.MaxTrials)throw new InvalidDataException("Invalid session settings.");
                            files.Items.Clear();foreach(string p in m.Paths)files.Items.Add(p);
                            trials=m.Trials;plans.Items.Clear();foreach(var t in trials)plans.Items.Add(t.Label);
                            samples.Value=m.Samples;detail.Checked=m.Detail;smart.Checked=m.Smart;budget.Value=m.Budget;
                            if(!string.IsNullOrWhiteSpace(m.TempRoot))LabWorkspaceSettings.SetTempRoot(m.TempRoot);
                            if(!string.IsNullOrWhiteSpace(m.OutputDirectory))LabWorkspaceSettings.SetOutputRoot(m.OutputDirectory);
                            tempRootBox.Text=LabWorkspaceSettings.TempRoot;outputRootBox.Text=LabWorkspaceSettings.OutputRoot;keepClips.Checked=m.KeepEncodedFiles;gpuScore.Checked=m.GpuScore;compareScore.Checked=m.CompareScore;
                        }
                        sessionPath=d.FileName;memoryState=null;status.Text="Session: "+sessionPath+"\r\nRun to start or resume with matching inputs and tools.";
                    }catch(Exception ex){status.Text=ex.Message;}
                }
            };
            newSessionBtn.Click+=(s,e)=>{sessionPath=null;memoryState=null;status.Text="New in-memory session. Existing disk checkpoints are retained.";};
            run.Click+=(s,e)=>{
                if(worker!=null&&worker.IsAlive)return;
                var paths=files.Items.Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();var settings=trials.ToList();int n=(int)samples.Value;bool d=detail.Checked,sm=smart.Checked;int limit=(int)budget.Value;
                if(paths.Count==0||settings.Count==0){status.Text="Add files and configurations first.";return;}
                int target=LabSearch.Budget(settings.Count,sm,limit);
                string temp,output;
                bool keep=keepClips.Checked,gpu=gpuScore.Checked;
                if(gpu&&LabVmafV1.GpuToolPath==null){status.Text="Vulkan VMAF helper missing (tools/vmaf-fast).";return;}
                try{
                    temp=LabWorkspaceSettings.PrepareTempRoot(tempRootBox.Text);
                    output=keep?LabWorkspaceSettings.PrepareOutputRoot(outputRootBox.Text):outputRootBox.Text;
                }catch(Exception ex){status.Text=ex.Message;return;}
                string confirm="Valid configurations: "+settings.Count+"\r\nBudget: "+target+"\r\nMaximum source/configuration measurements: "+(long)(sm?Math.Min(settings.Count,2*target):target)*paths.Count+" (includes bounded replacements for confirmed hardware failures)"+"\r\nLAB work folder: "+temp+"\r\n"+(keep?"Retained clips: "+output+"\r\n":"Encoded clips will be deleted after measurement.\r\n")+(sessionPath==null?"In-memory resume only.":"Disk checkpoint: "+sessionPath);
                if(MessageBox.Show(this,confirm,"Experiment plan",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return;
                var m=new LabExperimentManifest{Paths=paths,Trials=settings,Samples=n,Detail=d,Smart=sm,Budget=limit,
                    TempRoot=temp,KeepEncodedFiles=keep,OutputDirectory=output,GpuScore=gpu,CompareScore=gpu&&compareScore.Checked,
                    OutputRunId=memoryState==null?Guid.NewGuid().ToString("N"):memoryState.Manifest.OutputRunId};string cp=sessionPath;
                cancel=false;html=null;status.Clear();SetBusy(true);progress.Start(target*paths.Count,sm);
                worker=new Thread(()=>{bool finished=false;using(var diag=new LabDiagnostics("matrix")){diagnostics=diag;diag.Xml("manifest.xml",m);try{
                    if(cp!=null||memoryState==null||memoryState.Manifest.Fingerprint!=LabExperimentState.Fingerprint(m))memoryState=LabExperimentState.Open(m,cp);
                    var elapsed=System.Diagnostics.Stopwatch.StartNew();
                    var rows=memoryState.Run(msg=>{diag.Log(msg);UI(()=>status.AppendText(msg+"\r\n"));},()=>cancel,(done,total,cached)=>UI(()=>progress.Update(done,total,cached)));
                    html=LabBatch.Report(rows,paths.Count,memoryState.Manifest.Selected.Count,settings.Count,sm,target,elapsed.Elapsed.TotalSeconds,memoryState.LastGpuProbeSeconds);
                    diag.Write("report.html",html);diag.Xml("rows.xml",rows);
                    finished=!cancel;
                    int ok=rows.Count(x=>x.Error==null);
                    UI(()=>status.AppendText((cancel?"Paused: ":"Done: ")+ok+" successful / "+rows.Count+" attempted; confirmed hardware rejects do not consume the smart budget. "+(keep?"Retained clips: "+output:"Temporary encodes cleaned after measurement")+". Save the HTML report or Run to resume.\r\n"));
                }catch(Exception ex){diag.Log(ex.ToString());UI(()=>status.AppendText(ex.Message+"\r\n"));}finally{diag.Log(cancel?"Stopped.":finished?"Completed.":"Failed.");}}UI(()=>{progress.Finish(finished);SetBusy(false);});}){IsBackground=true};worker.Start();
            };
            stop.Click+=(s,e)=>cancel=true;
            save.Click+=(s,e)=>{using(var d=new SaveFileDialog{Filter="HTML report|*.html",FileName="Encoding Lab experiments.html"})if(d.ShowDialog(this)==DialogResult.OK)try{File.WriteAllText(d.FileName,html);}catch(Exception ex){status.Text=ex.Message;}};
            FormClosing+=(s,e)=>{if(worker!=null&&worker.IsAlive){cancel=true;e.Cancel=true;status.AppendText("Stopping… close again after completion.\r\n");}};
        }
        bool Locked(Control c){return locks[c].Checked;}
        void ChangeLock(Control c)
        {
            var box=c as TextBox;
            if(box==null)return;
            if(Locked(c)){box.Text=box.Text.Split(',')[0].Trim();return;}
            if(c==values)box.Text=mode.Text=="BPP"?"0.025,0.03,0.035,0.04,0.05,0.06":mode.Text=="CBR"||mode.Text=="VBR"?"1500,2500,3500":"20,24,28,32";
            else if(c==aq)box.Text="-1,4,8,12,15";
            else if(c==look)box.Text="-1,0,16,32";
            else if(c==bframes)box.Text="-1,0,2,3,4";
            else if(c==grain)box.Text="-1,0,8,16,24";
        }
        void SyncCodec(){
            var c=SmartEncode.Find(codec.Text);if(c==null)return;
            mode.Items.Clear();mode.Items.AddRange(c.Gpu?new object[]{"CQ","QP","VBR","CBR","BPP"}:new object[]{c.Param});mode.SelectedItem=c.Gpu?"BPP":c.Param;
            values.Text=c.Gpu?"0.025,0.03,0.035,0.04,0.05,0.06":"20,24,28,32";
            if(Locked(values))values.Text=values.Text.Split(',')[0];
            foreach(var ctl in new Control[]{tune,spatial,temporal,aq,look,bframes}){ctl.Enabled=c.Gpu;locks[ctl].Enabled=c.Gpu;}
            foreach(var ctl in new Control[]{grain,denoise}){ctl.Enabled=c.Key=="av1";locks[ctl].Enabled=ctl.Enabled;}
        }
        int[] IntDomain(Control c,string text,int[] domain){
            var vals=Locked(c)||c is TextBox?Ints(text):domain;
            if(Locked(c)&&vals.Length!=1)throw new InvalidOperationException("A locked parameter requires exactly one value: "+text);
            return vals;
        }
        LabMatrixPlan BuildPlan(){
            var selected=SmartEncode.Find(codec.Text);if(selected==null)throw new InvalidOperationException("Choose a codec.");
            var rates=Parse(values.Text);if(Locked(values)&&rates.Length!=1)throw new InvalidOperationException("Locked rate requires one value.");
            var codecs=Locked(codec)?new[]{selected.Key}:SmartEncode.All.Where(c=>c.Gpu==selected.Gpu&&(c.Gpu||c.Param==mode.Text)).Select(c=>c.Key).ToArray();
            var r=new LabMatrixRequest{Codecs=codecs,Mode=mode.Text,Values=rates,
                Presets=Locked(preset)?new[]{preset.SelectedIndex}:Enumerable.Range(0,selected.Gpu?7:6).ToArray(),
                Tunes=Locked(tune)?new[]{tune.Text}:new[]{"hq","uhq"},
                Spatial=IntDomain(spatial,spatial.Text,new[]{0,1}),Temporal=IntDomain(temporal,temporal.Text,new[]{0,1}),
                Aq=IntDomain(aq,aq.Text,new[]{-1}),Lookahead=IntDomain(look,look.Text,new[]{-1}),BFrames=IntDomain(bframes,bframes.Text,new[]{-1}),
                Grain=IntDomain(grain,grain.Text,new[]{-1}),Denoise=IntDomain(denoise,denoise.Text,new[]{0,1})};
            return LabMatrixPlanner.Build(r,SmartEncode.Usable,Capabilities);
        }
        string PlanText(LabMatrixPlan p){return p.Summary+"\r\n"+"Full traversal: "+((long)p.Trials.Count*files.Items.Count)+" source/configuration measurements. Smart budget: "+LabSearch.Budget(p.Trials.Count,smart.Checked,(int)budget.Value)+" configurations / "+((long)LabSearch.Budget(p.Trials.Count,smart.Checked,(int)budget.Value)*files.Items.Count)+" measurements. Encoder availability and confirmed device limits checked; other combinations verified during encoding."+(p.CapabilityNotes.Count==0?"":"\r\n"+string.Join("\r\n",p.CapabilityNotes));}
        string PlanKey(LabTrial t){
            var c=SmartEncode.Find(t.CodecKey);
            if(c==null||!c.Gpu)return t.Identity;
            var sample=new SmartEncode.Session{Source=new Job(),W=1920,H=1080,Frames=300,RefSeconds=10};
            return Capabilities(c).Key(t,t.Args(sample));
        }
        void AddPlans(){
            var p=BuildPlan();var known=new HashSet<string>(trials.Select(PlanKey),StringComparer.Ordinal);
            var added=p.Trials.Where(t=>known.Add(PlanKey(t))).ToList();
            if(trials.Count+added.Count>LabMatrixPlanner.MaxTrials)throw new InvalidOperationException("Too many configurations. Narrow the matrix.");
            plans.BeginUpdate();try{foreach(var t in added){trials.Add(t);plans.Items.Add(t.Label);}}finally{plans.EndUpdate();}
            status.Text=PlanText(p)+"\r\n"+"Added "+added.Count+"; queued "+trials.Count+".";
        }
        static double[] Parse(string v){return v.Split(',').Select(x=>double.Parse(x.Trim(),CultureInfo.InvariantCulture)).ToArray();}
        static int[] Ints(string v){return v.Split(',').Select(x=>int.Parse(x.Trim(),CultureInfo.InvariantCulture)).ToArray();}
        void SetBusy(bool b){parameterPanel.Enabled=!b;run.Enabled=previewPlan.Enabled=addPlan.Enabled=removePlan.Enabled=addFiles.Enabled=removeFiles.Enabled=!b;stop.Enabled=b;save.Enabled=!b&&html!=null;diagnosticZip.Enabled=!b&&diagnostics!=null;}
        void UI(Action a){try{if(!IsDisposed)BeginInvoke(a);}catch{}}
        static DarkCombo Combo(string[] items){var c=new DarkCombo{DropDownStyle=ComboBoxStyle.DropDownList,BackColor=Theme.Card,ForeColor=Theme.Text};c.Items.AddRange(items);c.SelectedIndex=0;return c;}
        static TextBox Box(string value){return new TextBox{Text=value,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.FixedSingle};}
        static ListBox List(){return new ListBox{Dock=DockStyle.Fill,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.None,HorizontalScrollbar=true,SelectionMode=SelectionMode.MultiExtended};}
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);DarkNativeScroll.Attach(this);}
    }
}
