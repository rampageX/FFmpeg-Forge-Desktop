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
        readonly CheckBox detail;
        readonly FlatBtn run,stop,save,addPlan,removePlan,addFiles,removeFiles;
        List<LabTrial> trials=new List<LabTrial>();
        volatile bool cancel;Thread worker;string html;
        public LabMatrixForm(Job j)
        {
            Text="Encoding Lab — Batch / parameter experiments";StartPosition=FormStartPosition.CenterParent;
            BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9.5f);ClientSize=new Size(Theme.S(1120),Theme.S(780));MinimumSize=new Size(Theme.S(820),Theme.S(620));
            var left=new Panel{Dock=DockStyle.Left,Width=Theme.S(350),AutoScroll=true,Padding=new Padding(Theme.S(12)),BackColor=Theme.Panel};
            var fields=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,BackColor=Theme.Panel};fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));left.Controls.Add(fields);
            Action<string,Control> field=(name,c)=>{fields.Controls.Add(new Label{Text=name,AutoSize=true,ForeColor=Theme.Muted,Margin=new Padding(0,Theme.S(9),0,0)});c.Dock=DockStyle.Top;fields.Controls.Add(c);};
            codec=Combo(SmartEncode.All.Select(x=>x.Key).ToArray());codec.SelectedItem="nvav1";field("Codec",codec);
            mode=Combo(new[]{"CQ","QP","CRF","VBR","CBR","BPP"});mode.SelectedItem="BPP";field("Rate control (VBR / CBR values in kb/s)",mode);
            values=Box("0.025,0.03,0.035,0.04,0.05,0.06");field("Values (comma separated)",values);
            preset=Combo(new[]{"0","1","2","3","4","5"});preset.SelectedIndex=3;field("Speed preset (0 fast → 5 slow)",preset);
            tune=Combo(new[]{"hq","uhq","hq,uhq"});field("NVENC tuning",tune);
            spatial=Combo(new[]{"-1","0","1","0,1"});field("Spatial AQ (-1 default)",spatial);
            temporal=Combo(new[]{"-1","0","1","0,1"});field("Temporal AQ (-1 default)",temporal);
            aq=Box("-1");field("AQ strength (-1 default, 1–15; spatial on)",aq);
            look=Box("-1");field("Lookahead (-1 default, 0–32)",look);
            bframes=Box("-1");field("B frames (-1 default, 0–4)",bframes);
            grain=Box("-1");field("SVT film grain (-1 unchanged, 0–50)",grain);
            denoise=Combo(new[]{"-1","0","1","0,1"});field("SVT film-grain denoise (-1 default)",denoise);
            addPlan=new FlatBtn("Add configurations"){Height=Theme.S(34),Dock=DockStyle.Top};fields.Controls.Add(addPlan);
            samples=new DarkNumeric{Minimum=0,Maximum=16,Value=0,BackColor=Theme.Card,ForeColor=Theme.Text};field("Samples per file (0 automatic)",samples);
            detail=new CheckBox{Text="Measure local texture / bright peaks",Checked=true,AutoSize=true,ForeColor=Theme.Text};fields.Controls.Add(detail);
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
            run=new FlatBtn("Run experiments"){Width=Theme.S(150),Height=Theme.S(34),Primary=true};stop=new FlatBtn("Stop"){Width=Theme.S(90),Height=Theme.S(34),Enabled=false};save=new FlatBtn("Save HTML…"){Width=Theme.S(130),Height=Theme.S(34),Enabled=false};removePlan=new FlatBtn("Remove configuration"){Width=Theme.S(175),Height=Theme.S(34)};footer.Controls.Add(run);footer.Controls.Add(stop);footer.Controls.Add(save);footer.Controls.Add(removePlan);
            Controls.Add(right);Controls.Add(left);Controls.Add(footer);
            codec.SelectedIndexChanged+=(s,e)=>SyncCodec();SyncCodec();
            mode.SelectedIndexChanged+=(s,e)=>{if(mode.Text=="BPP")values.Text="0.025,0.03,0.035,0.04,0.05,0.06";else if(mode.Text=="CBR"||mode.Text=="VBR")values.Text="1500,2500,3500";else values.Text="20,24,28,32";};
            addFiles.Click+=(s,e)=>{using(var d=new OpenFileDialog{Multiselect=true,Filter="Video|*.mkv;*.mp4;*.mov;*.webm;*.avi;*.ts;*.m2ts|All|*.*"}){if(d.ShowDialog(this)==DialogResult.OK)foreach(var p in d.FileNames)if(!files.Items.Contains(p))files.Items.Add(p);}};
            removeFiles.Click+=(s,e)=>{foreach(var item in files.SelectedItems.Cast<object>().ToArray())files.Items.Remove(item);};
            addPlan.Click+=(s,e)=>{try{AddPlans();}catch(Exception ex){status.Text=ex.Message;}};
            removePlan.Click+=(s,e)=>{var indices=plans.SelectedIndices.Cast<int>().OrderByDescending(i=>i).ToArray();foreach(int i in indices){trials.RemoveAt(i);plans.Items.RemoveAt(i);}};
            run.Click+=(s,e)=>{
                if(worker!=null&&worker.IsAlive)return;
                var paths=files.Items.Cast<string>().ToList();var settings=trials.ToList();int n=(int)samples.Value;bool d=detail.Checked;
                if(paths.Count==0||settings.Count==0){status.Text="Add files and configurations first.";return;}
                cancel=false;html=null;status.Clear();SetBusy(true);
                worker=new Thread(()=>{try{var rows=LabBatch.Run(paths,settings,n,d,m=>UI(()=>status.AppendText(m+"\r\n")),()=>cancel);html=LabBatch.Report(rows,paths.Count,settings.Count);int ok=rows.Count(x=>x.Error==null);UI(()=>status.AppendText("Done: "+ok+" successful / "+rows.Count+" attempted. Save the HTML report.\r\n"));}catch(Exception ex){UI(()=>status.AppendText(ex.Message+"\r\n"));}finally{UI(()=>SetBusy(false));}}){IsBackground=true};worker.Start();
            };
            stop.Click+=(s,e)=>cancel=true;
            save.Click+=(s,e)=>{using(var d=new SaveFileDialog{Filter="HTML report|*.html",FileName="Encoding Lab experiments.html"})if(d.ShowDialog(this)==DialogResult.OK)try{File.WriteAllText(d.FileName,html);}catch(Exception ex){status.Text=ex.Message;}};
            FormClosing+=(s,e)=>{if(worker!=null&&worker.IsAlive){cancel=true;e.Cancel=true;status.AppendText("Stopping… close again after completion.\r\n");}};
        }
        void SyncCodec(){var c=SmartEncode.Find(codec.Text);if(c==null)return;mode.Items.Clear();mode.Items.AddRange(c.Gpu?new object[]{"CQ","QP","VBR","CBR","BPP"}:new object[]{c.Param});mode.SelectedItem=c.Gpu?"BPP":c.Param;values.Text=c.Gpu?"0.025,0.03,0.035,0.04,0.05,0.06":"20,24,28,32";tune.Enabled=spatial.Enabled=temporal.Enabled=aq.Enabled=look.Enabled=bframes.Enabled=c.Gpu;grain.Enabled=denoise.Enabled=c.Key=="av1";}
        void AddPlans(){
            var c=SmartEncode.Find(codec.Text);
            var built=new List<LabTrial>();
            foreach(double value in Parse(values.Text))foreach(string t in c.Gpu?tune.Text.Split(','):new[]{"hq"})
            foreach(int sp in c.Gpu?Ints(spatial.Text):new[]{-1})foreach(int te in c.Gpu?Ints(temporal.Text):new[]{-1})foreach(int a in c.Gpu?Ints(aq.Text):new[]{-1})
            foreach(int l in c.Gpu?Ints(look.Text):new[]{-1})foreach(int bf in c.Gpu?Ints(bframes.Text):new[]{-1})
            foreach(int g in c.Key=="av1"?Ints(grain.Text):new[]{-1})foreach(int gd in c.Key=="av1"?Ints(denoise.Text):new[]{-1}){
                var trial=new LabTrial{CodecKey=c.Key,Mode=mode.Text,Value=value,Preset=preset.SelectedIndex,Tune=t,Spatial=sp,Temporal=te,AqStrength=a,Lookahead=l,BFrames=bf,Grain=g,GrainDenoise=gd};
                trial.Args(new SmartEncode.Session{Source=new Job(),W=1920,H=1080,Frames=300,RefSeconds=10});built.Add(trial);if(trials.Count+built.Count>128)throw new InvalidOperationException("Maximum 128 configurations per run.");
            }
            foreach(var t in built){trials.Add(t);plans.Items.Add(t.Label);}status.Text="Configurations: "+trials.Count;
        }
        static double[] Parse(string v){return v.Split(',').Select(x=>double.Parse(x.Trim(),CultureInfo.InvariantCulture)).ToArray();}
        static int[] Ints(string v){return v.Split(',').Select(x=>int.Parse(x.Trim(),CultureInfo.InvariantCulture)).ToArray();}
        void SetBusy(bool b){run.Enabled=addPlan.Enabled=removePlan.Enabled=addFiles.Enabled=removeFiles.Enabled=!b;stop.Enabled=b;save.Enabled=!b&&html!=null;}
        void UI(Action a){try{if(!IsDisposed)BeginInvoke(a);}catch{}}
        static DarkCombo Combo(string[] items){var c=new DarkCombo{DropDownStyle=ComboBoxStyle.DropDownList,BackColor=Theme.Card,ForeColor=Theme.Text};c.Items.AddRange(items);c.SelectedIndex=0;return c;}
        static TextBox Box(string value){return new TextBox{Text=value,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.FixedSingle};}
        static ListBox List(){return new ListBox{Dock=DockStyle.Fill,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.None,HorizontalScrollbar=true,SelectionMode=SelectionMode.MultiExtended};}
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);DarkNativeScroll.Attach(this);}
    }
}
