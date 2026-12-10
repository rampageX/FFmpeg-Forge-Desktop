using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    // Draw only the domain-specific timeline; use Lite's native dark controls
    // for every standard widget. All edit positions are integer frames.
    public sealed class MtTimeline : Control
    {
        public MtProject Project;
        public MtClip Selected;
        public int Track, Playhead, FirstFrame;
        public double PixelsPerFrame=6;
        public bool Snap=true, Locked;
        public event Action Changed;
        public event Action<int,int,int> DragEdit; // clip index, frame delta, target track
        public event Action<int,int> TrimEdit; // edge (-1 left, +1 right), frame delta
        public event Action<string[],int,int> FilesDropped;
        const int Header=106,Ruler=28,Row=30;
        int dragIndex=-1,dragX,edge;
        public MtTimeline(){
            DoubleBuffered=true;SetStyle(ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
            BackColor=Theme.Card;ForeColor=Theme.Text;TabStop=true;AllowDrop=true;
        }
        int X(int frame){return Header+(int)Math.Round((frame-FirstFrame)*PixelsPerFrame);}
        int Frame(int x){return Math.Max(0,Math.Min(18000,FirstFrame+(int)Math.Round((x-Header)/PixelsPerFrame,MidpointRounding.AwayFromZero)));}
        int RowAt(int y){return y<Ruler?-1:(y-Ruler)/Row;}
        Rectangle Rect(MtClip c){int x=X(c.Start);return new Rectangle(x,Ruler+c.Track*Row+3,Math.Max(1,X(c.End)-x),Row-6);}
        public void RefreshSize(){Height=Ruler+Math.Max(1,Project==null?1:Project.Tracks.Count)*Row;Invalidate();}
        void Notify(){Invalidate();if(Changed!=null)Changed();}
        public void Seek(int f){Playhead=Math.Max(0,Math.Min(18000,f));Notify();}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);if(Project==null)return;
            var g=e.Graphics;g.Clear(Theme.Card);
            using(var bg=new SolidBrush(Theme.Side))g.FillRectangle(bg,0,0,Width,Ruler);
            using(var p=new Pen(Theme.Border))using(var muted=new SolidBrush(Theme.Muted))using(var txt=new SolidBrush(Theme.Text)){
                int step=Math.Max(1,(int)Math.Ceiling(75/PixelsPerFrame));if(step>Project.Fps)step=((step+Project.Fps-1)/Project.Fps)*Project.Fps;
                for(int f=FirstFrame/step*step;f<=18000&&X(f)<Width;f+=step){
                    int x=X(f);if(x<Header)continue;g.DrawLine(p,x,Ruler-4,x,Height);g.DrawString((f/(double)Project.Fps).ToString("0.##",Fx.IC)+"s",Font,muted,x+2,3);
                }
                for(int i=0;i<Project.Tracks.Count;i++){
                    int y=Ruler+i*Row;var t=Project.Tracks[i];
                    using(var b=new SolidBrush(i==Track?Theme.Panel:Theme.Side))g.FillRectangle(b,0,y,Header,Row);
                    TextRenderer.DrawText(g,t.Name+(t.Mute?" [M]":""),Font,new Rectangle(6,y,Header-10,Row),t.Mute?Theme.Muted:Theme.Text,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
                    g.DrawLine(p,0,y+Row-1,Width,y+Row-1);
                }
                var saved=g.Save();g.SetClip(new Rectangle(Header,Ruler,Math.Max(0,Width-Header),Math.Max(0,Height-Ruler)));
                foreach(var c in Project.Clips){
                    Rectangle r=Rect(c);if(r.Right<=Header||r.Left>=Width)continue;
                    Color colour=Project.Tracks[c.Track].Mute?Theme.Muted:Project.Tracks[c.Track].Video?Theme.Accent1:Theme.Cyan;
                    using(var fill=new SolidBrush(Color.FromArgb(c==Selected?190:95,colour)))g.FillRectangle(fill,r);
                    using(var outline=new Pen(c==Selected?Theme.Text:colour))g.DrawRectangle(outline,r.X,r.Y,Math.Max(0,r.Width-1),r.Height-1);
                    if(r.Width>12)TextRenderer.DrawText(g,Path.GetFileName(c.Path),Font,new Rectangle(r.X+4,r.Y,Math.Max(0,r.Width-8),r.Height),Theme.Text,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
                }
                g.Restore(saved);int px=X(Playhead);
                if(px>=Header&&px<Width)using(var play=new Pen(Theme.Error,2))g.DrawLine(play,px,0,px,Height);
            }
        }
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);if(Locked||Project==null||e.Button!=MouseButtons.Left)return;Focus();
            int row=RowAt(e.Y);if(row>=0&&row<Project.Tracks.Count)Track=row;
            if(e.X<Header){Selected=null;Notify();return;}
            if(e.Y<Ruler){Seek(Frame(e.X));return;}
            Selected=Project.Clips.LastOrDefault(c=>Rect(c).Contains(e.Location));
            if(Selected!=null){dragIndex=Project.Clips.IndexOf(Selected);dragX=e.X;var r=Rect(Selected);edge=r.Width>=16&&e.X-r.Left<=5?-1:r.Width>=16&&r.Right-e.X<=5?1:0;Capture=true;}
            else Playhead=Frame(e.X);
            Notify();
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);if(Locked||Project==null)return;
            var c=Project.Clips.LastOrDefault(x=>Rect(x).Contains(e.Location));
            Cursor=c!=null&&Rect(c).Width>=16&&(e.X-Rect(c).Left<=5||Rect(c).Right-e.X<=5)?Cursors.SizeWE:c!=null?Cursors.SizeAll:Cursors.Default;
        }
        protected override void OnMouseUp(MouseEventArgs e){
            base.OnMouseUp(e);int index=dragIndex;dragIndex=-1;Capture=false;
            if(Locked||Project==null||index<0||index>=Project.Clips.Count)return;
            int delta=Frame(e.X)-Frame(dragX),row=RowAt(e.Y);
            if(edge!=0){if(delta!=0&&TrimEdit!=null)TrimEdit(edge,delta);}
            else{
                var c=Project.Clips[index];if(row<0||row>=Project.Tracks.Count)row=c.Track;
                if(Snap&&delta!=0){
                    int start=c.Start+delta,end=c.End+delta,dist=Math.Max(1,(int)Math.Round(8/PixelsPerFrame)),best=dist+1,adjust=0;
                    foreach(int point in Project.Clips.Where(x=>x!=c).SelectMany(x=>new[]{x.Start,x.End}).Concat(new[]{0,Playhead})){
                        foreach(int v in new[]{start,end})if(Math.Abs(point-v)<best){best=Math.Abs(point-v);adjust=point-v;}
                    }
                    if(best<=dist)delta+=adjust;
                }
                if((delta!=0||row!=c.Track)&&DragEdit!=null)DragEdit(index,delta,row);
            }
        }
        protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture)dragIndex=-1;}
        protected override void OnDragEnter(DragEventArgs e){base.OnDragEnter(e);e.Effect=!Locked&&e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;}
        protected override void OnDragDrop(DragEventArgs e){
            base.OnDragDrop(e);if(Locked||FilesDropped==null||!e.Data.GetDataPresent(DataFormats.FileDrop))return;
            var p=PointToClient(new Point(e.X,e.Y));int row=RowAt(p.Y);
            if(Project!=null&&row>=0&&row<Project.Tracks.Count)FilesDropped((string[])e.Data.GetData(DataFormats.FileDrop),Frame(p.X),row);
        }
    }

    public sealed class MultitrackForm : Form
    {
        readonly IToolHost host;
        MtProject project=new MtProject();
        readonly Stack<string> undo=new Stack<string>();
        readonly MtTimeline timeline;
        readonly Panel editPanel;
        readonly FlowLayoutPanel toolbar;
        readonly DarkNumeric start,sourceIn,length,clipGain,trackGain,playhead,width,height;
        readonly DarkCombo trackList,fps;
        readonly CheckBox muteAudio,muteTrack,snap;
        readonly Label selected,time;
        readonly PictureBox preview;
        readonly TextBox log;
        readonly HScrollBar scroll;
        readonly FlatBtn cancelButton;
        bool syncing,busy;
        volatile bool cancel;
        int selectedIndex=-1;
        public MtProject Project {get{return MtProject.Load(project.Save());}}
        public int Playhead {get{return timeline.Playhead;}}
        public MultitrackForm(IToolHost host){
            this.host=host;
            Text="FFmpeg Forge Lite — Multitrack editor";
            BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9.5f);StartPosition=FormStartPosition.CenterParent;
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize=new Size(Math.Min(Theme.S(1320),area.Width-40),Math.Min(Theme.S(820),area.Height-80));
            MinimumSize=new Size(Theme.S(860),Theme.S(570));KeyPreview=true;
            project.Tracks.Add(new MtTrack{Name="V2"});project.Tracks.Add(new MtTrack{Name="V1"});project.Tracks.Add(new MtTrack{Name="A1",Video=false});project.Tracks.Add(new MtTrack{Name="A2",Video=false});
            toolbar=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Theme.Side,Padding=new Padding(6),WrapContents=true};
            AddButton("Add media…",()=>ChooseMedia());
            AddButton("Sync cameras…",()=>Safe(ChooseCameras));AddButton("Switch camera…",()=>Safe(ChooseCameraCut));
            AddButton("+ Video",()=>Safe(()=>AddTrack(true)));AddButton("+ Audio",()=>Safe(()=>AddTrack(false)));
            AddButton("Split",()=>Safe(()=>SplitAt(timeline.Playhead)));AddButton("Delete",()=>Safe(DeleteSelected));AddButton("Undo",()=>Safe(Undo));
            AddButton("Zoom −",()=>Zoom(0.7));AddButton("Zoom +",()=>Zoom(1.4));
            AddButton("Open…",()=>Safe(OpenProject));AddButton("Save…",()=>Safe(SaveProject));
            AddButton("Transition / fade…",()=>Safe(EditTransition));
            AddButton("Keyframes…",()=>Safe(EditKeyframes));
            AddButton("Preview frame",()=>PreviewFrame());AddButton("Preview 5 s",()=>PreviewClip());AddButton("Render…",()=>ChooseRender());AddButton("Help",()=>ShowHelp(null));
            var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,BackColor=Theme.Bg};
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Theme.S(315)));
            preview=new PictureBox{Dock=DockStyle.Fill,BackColor=Color.Black,SizeMode=PictureBoxSizeMode.Zoom};
            body.Controls.Add(preview,0,0);
            editPanel=new Panel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Theme.Panel,Padding=new Padding(8)};
            var fields=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,BackColor=Theme.Panel};
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,52));fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,48));
            Action<string,Control> field=(label,control)=>{
                int row=fields.RowCount++;fields.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(30)));
                fields.Controls.Add(new Label{Text=label,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Theme.Muted},0,row);
                control.Dock=DockStyle.Fill;fields.Controls.Add(control,1,row);
            };
            selected=new Label{Text="No clip selected",Dock=DockStyle.Fill,ForeColor=Theme.Text,AutoEllipsis=true};
            field("Selected clip",selected);
            trackList=new DarkCombo{DropDownStyle=ComboBoxStyle.DropDownList,BackColor=Theme.Card,ForeColor=Theme.Text};field("Track",trackList);
            start=Numeric(0,17999,0);sourceIn=Numeric(0,17999,0);length=Numeric(1,18000,1);
            clipGain=Numeric(0,1,1,2,0.05m);trackGain=Numeric(0,1,1,2,0.05m);
            field("Start (frame)",start);field("Source in (frame)",sourceIn);field("Length (frames)",length);field("Clip audio gain",clipGain);
            muteAudio=new CheckBox{Text="Mute",ForeColor=Theme.Text};field("Clip audio",muteAudio);
            trackGain.Value=1;field("Track gain",trackGain);muteTrack=new CheckBox{Text="Mute",ForeColor=Theme.Text};field("Track",muteTrack);
            width=Numeric(16,4096,1920,0,2);height=Numeric(16,4096,1080,0,2);fps=new DarkCombo{DropDownStyle=ComboBoxStyle.DropDownList,BackColor=Theme.Card,ForeColor=Theme.Text};fps.Items.AddRange(new object[]{"24","25","30","50","60"});fps.SelectedIndex=1;
            field("Canvas width",width);field("Canvas height",height);field("Project fps",fps);
            playhead=Numeric(0,18000,0);field("Playhead (frame)",playhead);
            snap=new CheckBox{Text="Enabled",Checked=true,ForeColor=Theme.Text};field("Snap to edges",snap);
            editPanel.Controls.Add(fields);body.Controls.Add(editPanel,1,0);
            timeline=new MtTimeline{Dock=DockStyle.Top,Project=project,Track=1};
            var timelineScroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Theme.Card};timelineScroll.Controls.Add(timeline);
            scroll=new HScrollBar{Dock=DockStyle.Bottom,Minimum=0,Maximum=18000,LargeChange=100,SmallChange=10};
            scroll.ValueChanged+=(s,e)=>{timeline.FirstFrame=scroll.Value;timeline.Invalidate();};
            var lower=new Panel{Dock=DockStyle.Fill,BackColor=Theme.Bg};lower.Controls.Add(timelineScroll);lower.Controls.Add(scroll);
            log=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.None,Font=new Font("Consolas",9f)};
            var status=new Panel{Dock=DockStyle.Fill,BackColor=Theme.Side};time=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Theme.Text};
            cancelButton=new FlatBtn("Cancel"){Dock=DockStyle.Right,Width=Theme.S(110),Enabled=false};cancelButton.Click+=(s,e)=>{cancel=true;Log("Cancelling…");};
            status.Controls.Add(time);status.Controls.Add(cancelButton);
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,BackColor=Theme.Bg};
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(82)));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(182)));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(64)));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(32)));
            layout.Controls.Add(toolbar,0,0);layout.Controls.Add(body,0,1);layout.Controls.Add(lower,0,2);layout.Controls.Add(log,0,3);layout.Controls.Add(status,0,4);Controls.Add(layout);
            timeline.Changed+=()=>{selectedIndex=project.Clips.IndexOf(timeline.Selected);ClearPreview();RefreshFields();};
            timeline.DragEdit+=(i,d,t)=>Safe(()=>{SelectClip(i);MoveSelected(project.Clips[i].Start+d,t);});
            timeline.TrimEdit+=(edge,d)=>Safe(()=>TrimSelected(edge,d));
            timeline.FilesDropped+=(paths,at,t)=>ImportAsync(paths,t,at);
            foreach(var n in new[]{start,sourceIn,length,clipGain})n.ValueChanged+=(s,e)=>ApplyClip();
            muteAudio.CheckedChanged+=(s,e)=>ApplyClip();
            trackList.SelectedIndexChanged+=(s,e)=>{if(!syncing&&!busy&&trackList.SelectedIndex>=0){timeline.Track=trackList.SelectedIndex;selectedIndex=-1;RefreshFields();}};
            trackGain.ValueChanged+=(s,e)=>ApplyTrack();muteTrack.CheckedChanged+=(s,e)=>ApplyTrack();
            width.ValueChanged+=(s,e)=>ApplyCanvas();height.ValueChanged+=(s,e)=>ApplyCanvas();fps.SelectedIndexChanged+=(s,e)=>ApplyCanvas();
            playhead.ValueChanged+=(s,e)=>{if(!syncing&&!busy)timeline.Seek((int)playhead.Value);};
            snap.CheckedChanged+=(s,e)=>timeline.Snap=snap.Checked;
            RefreshFields();
        }
        static DarkNumeric Numeric(decimal min,decimal max,decimal val,int dec=0,decimal inc=1){
            return new DarkNumeric{Minimum=min,Maximum=max,Value=val,DecimalPlaces=dec,Increment=inc,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.FixedSingle};
        }
        void AddButton(string title,Action action){var b=new FlatBtn(title){Width=TextRenderer.MeasureText(title,Font).Width+Theme.S(24),Height=Theme.S(30),Margin=new Padding(3)};b.Click+=(s,e)=>{if(!busy)action();};toolbar.Controls.Add(b);}
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);DarkNativeScroll.Attach(this);}
        protected override void OnFormClosing(FormClosingEventArgs e){if(busy){cancel=true;e.Cancel=true;}base.OnFormClosing(e);}
        protected override void Dispose(bool disposing){if(disposing&&preview!=null&&preview.Image!=null){var image=preview.Image;preview.Image=null;image.Dispose();}base.Dispose(disposing);}
        void Log(string text){if(IsDisposed)return;if(InvokeRequired){try{BeginInvoke((Action)(()=>Log(text)));}catch{}return;}log.AppendText(text+Environment.NewLine);}
        void Safe(Action a){try{a();}catch(Exception e){Log(e.Message);RefreshFields();}}
        void NeedIdle(){if(busy)throw new InvalidOperationException("Editor is busy.");}
        void Commit(MtProject p,int index,int t){
            NeedIdle();p.Validate();string old=project.Save(),next=p.Save();
            if(old!=next){undo.Push(old);if(undo.Count>60){var a=undo.Take(60).Reverse().ToArray();undo.Clear();foreach(var x in a)undo.Push(x);}project=p;ClearPreview();}
            selectedIndex=index;timeline.Track=Math.Max(0,Math.Min(t,project.Tracks.Count-1));RefreshFields();
        }
        void ClearPreview(){if(preview.Image!=null){var old=preview.Image;preview.Image=null;old.Dispose();}}
        void RefreshFields(){
            syncing=true;
            try{
                timeline.Project=project;timeline.Selected=selectedIndex>=0&&selectedIndex<project.Clips.Count?project.Clips[selectedIndex]:null;
                if(timeline.Selected!=null)timeline.Track=timeline.Selected.Track;
                timeline.Track=Math.Max(0,Math.Min(timeline.Track,project.Tracks.Count-1));
                trackList.Items.Clear();foreach(var t in project.Tracks)trackList.Items.Add(t.Name);trackList.SelectedIndex=timeline.Track;
                var c=timeline.Selected;selected.Text=c==null?"No clip selected":Path.GetFileName(c.Path);
                foreach(Control n in new Control[]{start,sourceIn,length,clipGain,muteAudio})n.Enabled=c!=null;
                if(c!=null){start.Value=c.Start;sourceIn.Value=c.In;length.Value=c.Length;clipGain.Value=(decimal)c.Gain;muteAudio.Checked=c.MuteAudio;}
                var tr=project.Tracks[timeline.Track];trackGain.Value=(decimal)tr.Gain;muteTrack.Checked=tr.Mute;
                width.Value=project.W;height.Value=project.H;fps.SelectedItem=project.Fps.ToString(Fx.IC);fps.Enabled=project.Clips.Count==0;
                playhead.Value=timeline.Playhead;time.Text="Frame "+timeline.Playhead+" / "+project.Frames+"  |  "+(timeline.Playhead/(double)project.Fps).ToString("0.000",Fx.IC)+" s";
                timeline.RefreshSize();
            }finally{syncing=false;}
        }
        public void SelectClip(int i){NeedIdle();if(i<0||i>=project.Clips.Count)throw new InvalidOperationException("Select a clip.");selectedIndex=i;RefreshFields();}
        public void SelectTrack(int i){NeedIdle();if(i<0||i>=project.Tracks.Count)throw new InvalidOperationException("Select a track.");selectedIndex=-1;timeline.Track=i;RefreshFields();}
        public void Seek(int f){NeedIdle();timeline.Seek(f);ClearPreview();}
        public void AddTrack(bool video){
            var p=Project;int t=video?0:p.Tracks.Count;
            p.Tracks.Insert(t,new MtTrack{Video=video,Name=(video?"V":"A")+(p.Tracks.Count(x=>x.Video==video)+1)});
            if(video)foreach(var c in p.Clips)c.Track++;
            Commit(p,-1,t);
        }
        public static void OpenFromToolbox(IToolHost host,string path,string topic){
            var ed=new MultitrackForm(host);ed.Show();
            if(!String.IsNullOrEmpty(path))ed.ImportInitial(path);
            if(topic!=null)ed.ShowHelp(topic);
        }
        public static void OpenAligned(string path,IToolHost host){
            var ed=new MultitrackForm(host);
            try{ed.LoadFrom(path);ed.Show();ed.Seek(0);}catch{ed.Dispose();throw;}
        }
        public void ImportQueue(string[] paths){
            if(paths.Length==1){ImportInitial(paths[0]);return;}
            var p=Project;
            Work(()=>{
                int last=-1,track=1;
                foreach(var path in paths){
                    var j=Fx.Info(path);if(!j.Probed||(!j.HasVideo&&!j.HasAudio))throw new InvalidOperationException("Unsupported queue media: "+path);
                    track=j.HasVideo?1:2;last=Append(p,new[]{path},track,-1,()=>cancel);
                }
                return ()=>Commit(p,last,track);
            });
        }
        public void ImportInitial(string path){
            var p=Project;
            Work(()=>{
                var j=Fx.Info(path);
                if(!j.Probed||(!j.HasVideo&&!j.HasAudio))throw new InvalidOperationException("Readable timeline media required.");
                int track=j.HasVideo?1:2;
                if(j.HasVideo&&j.FpsDen>0&&j.FpsNum%j.FpsDen==0&&new[]{24,25,30,50,60}.Contains(j.FpsNum/j.FpsDen))p.Fps=j.FpsNum/j.FpsDen;
                if(j.HasVideo&&j.Width>=16&&j.Height>=16&&j.Width<=4096&&j.Height<=4096&&j.Width%2==0&&j.Height%2==0&&(long)j.Width*j.Height<=16777216){p.W=j.Width;p.H=j.Height;}
                int index=Append(p,new[]{path},track,0,()=>cancel);
                return ()=>Commit(p,index,track);
            });
        }
        public void ShowHelp(string topic){
            string help=topic=="transitions"?"Overlap two clips on the same video track or a lower track; select the incoming clip and use Transition / fade. Incoming audio fades in.":topic=="keyframes"?"Select a clip, open Keyframes, then set clip-local frame, property and value. Choose linear or smooth interpolation. Visual keyframes can be combined with transitions.":"Add media, drag clips to move or trim, S to split, Del to delete, Ctrl+Z to undo. Use Transition / fade and Keyframes for clip effects. Preview frame or render a five-second clip with sound. Save a local timeline or render lossless MKV, H.264, H.265, ProRes or NVIDIA H.264.";
            MessageBox.Show(this,help,"Multitrack editor",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        static int Append(MtProject p,string[] paths,int track,int at,Func<bool> cancel){
            if(track<0||track>=p.Tracks.Count)throw new InvalidOperationException("Select a compatible track.");
            if(paths.Length==0||paths.Length+p.Clips.Count>32)throw new InvalidOperationException("Select 1-32 clips within the project limit.");
            int pos=at>=0?at:p.Clips.Where(x=>x.Track==track).Select(x=>x.End).DefaultIfEmpty(0).Max();
            foreach(string path in paths){
                int frames=MultitrackRender.SourceLength(path,p.Fps,p.Tracks[track].Video,cancel);
                p.Clips.Add(new MtClip{Path=Path.GetFullPath(path),Track=track,Start=pos,Length=frames});pos+=frames;
            }
            p.Validate();return p.Clips.Count-1;
        }
        public void AddMedia(string[] paths,int track,int at=-1){
            NeedIdle();var p=Project;int idx=Append(p,paths,track,at,()=>false);Commit(p,idx,track);
        }
        void ImportAsync(string[] paths,int track,int at){
            var p=Project;
            Work(()=>{int index=Append(p,paths,track,at,()=>cancel);return ()=>Commit(p,index,track);});
        }
        void ChooseMedia(){using(var d=new OpenFileDialog{Multiselect=true,Filter="Matroska media|*.mkv|All files|*.*"})if(d.ShowDialog(this)==DialogResult.OK)ImportAsync(d.FileNames,timeline.Track,-1);}
        public void CutCamera(int camera,int frame){
            var p=Project;MulticamTimeline.Cut(p,camera,frame);
            int index=p.Clips.FindIndex(x=>x.Track==0&&x.Start<=frame&&x.End>frame);
            Commit(p,index,0);
        }
        void ChooseCameraCut(){
            var names=MulticamTimeline.CameraNames(Project);
            int at=timeline.Playhead;
            if(at>=project.Frames)throw new InvalidOperationException("Place the playhead inside the aligned interval.");
            using(var d=new Form{Text="Switch camera at frame "+at,BackColor=Theme.Bg,ForeColor=Theme.Text,Font=Font,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false,ClientSize=new Size(Theme.S(430),Theme.S(140))}){
                var table=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(Theme.S(12)),ColumnCount=2,RowCount=3};
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
                table.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(38)));table.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(35)));table.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                var combo=new DarkCombo{DropDownStyle=ComboBoxStyle.DropDownList,BackColor=Theme.Card,ForeColor=Theme.Text,Dock=DockStyle.Fill};combo.Items.AddRange(names);combo.SelectedIndex=0;
                table.Controls.Add(combo,0,0);table.SetColumnSpan(combo,2);
                var hint=new Label{Text="Replace picture until the next existing cut. Reference audio is unchanged.",Dock=DockStyle.Fill,ForeColor=Theme.Muted};table.Controls.Add(hint,0,1);table.SetColumnSpan(hint,2);
                var ok=new FlatBtn("Cut"){Dock=DockStyle.Fill};var close=new FlatBtn("Cancel"){Dock=DockStyle.Fill};table.Controls.Add(ok,0,2);table.Controls.Add(close,1,2);
                ok.Click+=(x,e)=>{try{CutCamera(combo.SelectedIndex,at);d.DialogResult=DialogResult.OK;d.Close();}catch(Exception ex){MessageBox.Show(d,ex.Message,"Camera cut",MessageBoxButtons.OK,MessageBoxIcon.Warning);}};
                close.Click+=(x,e)=>d.Close();d.Controls.Add(table);d.Shown+=(x,e)=>DarkTitle.Apply(d.Handle);DarkNativeScroll.Attach(d);d.ShowDialog(this);
            }
        }
        void ChooseCameras(){
            if(project.Clips.Count!=0)throw new InvalidOperationException("Open a new empty editor before synchronizing cameras.");
            string[] paths;
            using(var d=new OpenFileDialog{Multiselect=true,Filter="Matroska camera media|*.mkv",Title="Choose 2–9 cameras"}){if(d.ShowDialog(this)!=DialogResult.OK)return;paths=d.FileNames;}
            if(paths.Length<2||paths.Length>9)throw new InvalidOperationException("Choose 2–9 cameras.");
            double window=120,lag=30;int reference=0;
            using(var d=new Form{Text="Synchronize cameras",BackColor=Theme.Bg,ForeColor=Theme.Text,Font=Font,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false,ClientSize=new Size(Theme.S(480),Theme.S(200))}){
                var table=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(Theme.S(12)),ColumnCount=2,RowCount=5};
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
                var combo=new DarkCombo{DropDownStyle=ComboBoxStyle.DropDownList,BackColor=Theme.Card,ForeColor=Theme.Text};combo.Items.AddRange(paths.Select(Path.GetFileName).ToArray());combo.SelectedIndex=0;
                DarkNumeric win=Numeric(5,300,120),max=Numeric(0.1m,120,30,1,0.1m);
                var labels=new[]{"Reference camera (master audio)","Analysis window (s)","Maximum offset (s)"};var fields=new Control[]{combo,win,max};
                for(int i=0;i<3;i++){table.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(30)));table.Controls.Add(new Label{Text=labels[i],Dock=DockStyle.Fill,ForeColor=Theme.Muted,TextAlign=ContentAlignment.MiddleLeft},0,i);fields[i].Dock=DockStyle.Fill;table.Controls.Add(fields[i],1,i);}
                var hint=new Label{Text="Create retained FFV1/FLAC aligned copies beside the reference camera.",Dock=DockStyle.Fill,ForeColor=Theme.Muted};table.Controls.Add(hint,0,3);table.SetColumnSpan(hint,2);
                var ok=new FlatBtn("Synchronize"){Dock=DockStyle.Fill};var close=new FlatBtn("Cancel"){Dock=DockStyle.Fill};table.Controls.Add(ok,0,4);table.Controls.Add(close,1,4);
                ok.Click+=(x,e)=>{reference=combo.SelectedIndex;window=(double)win.Value;lag=(double)max.Value;d.DialogResult=DialogResult.OK;d.Close();};close.Click+=(x,e)=>d.Close();d.Controls.Add(table);d.Shown+=(x,e)=>DarkTitle.Apply(d.Handle);DarkNativeScroll.Attach(d);if(d.ShowDialog(this)!=DialogResult.OK)return;
            }
            var ordered=new[]{paths[reference]}.Concat(paths.Where((x,i)=>i!=reference)).ToArray();
            Work(()=>{var c=new TCtx{Log=Log,Cancel=()=>cancel};c.Files.AddRange(ordered);c.V["win"]=window;c.V["lag"]=lag;c.V["copies"]=true;c.V["mosaic"]=false;c.V["timeline"]=true;
                string report=AudioSync.Multicam(c),file=Path.Combine(Path.GetDirectoryName(report),"aligned.forgetimeline");
                return ()=>{LoadFrom(file);timeline.Seek(0);Log("Aligned timeline: "+file);};
            });
        }
        public void MoveSelected(int frame,int track){
            var p=Project;var c=GetSelected(p);if(track<0||track>=p.Tracks.Count||p.Tracks[c.Track].Video!=p.Tracks[track].Video)throw new InvalidOperationException("Move within compatible track types.");
            c.Start=Math.Max(0,frame);c.Track=track;Commit(p,selectedIndex,track);
        }
        MtClip GetSelected(MtProject p){if(selectedIndex<0||selectedIndex>=p.Clips.Count)throw new InvalidOperationException("Select a clip first.");return p.Clips[selectedIndex];}
        public void TrimSelected(int edge,int delta){
            var p=Project;var c=GetSelected(p);
            if(c.Keys.Count!=0&&delta!=0)throw new InvalidOperationException("Clear keyframes before trimming this clip.");
            if(edge==-1){delta=Math.Max(-Math.Min(c.In,c.Start),Math.Min(c.Length-1,delta));c.Start+=delta;c.In+=delta;c.Length-=delta;}
            else if(edge==1){
                if(delta>0){int available=MultitrackRender.SourceLength(c.Path,p.Fps,p.Tracks[c.Track].Video,()=>false);delta=Math.Min(delta,available-c.In-c.Length);}
                c.Length=Math.Max(1,c.Length+delta);
            }
            else throw new InvalidOperationException("Unknown trim edge.");
            Commit(p,selectedIndex,c.Track);
        }
        public void SetClip(int timelineStart,int inFrame,int frames,double gain,bool mute){
            var p=Project;var c=GetSelected(p);
            if(c.Keys.Count!=0&&(inFrame!=c.In||frames!=c.Length))throw new InvalidOperationException("Clear keyframes before changing the source interval.");
            if(inFrame<0||frames<1)throw new InvalidOperationException("Invalid clip range.");
            if((long)inFrame+frames>c.In+c.Length){
                int available=MultitrackRender.SourceLength(c.Path,p.Fps,p.Tracks[c.Track].Video,()=>false);
                if((long)inFrame+frames>available)throw new InvalidOperationException("Clip exceeds source frames.");
            }
            c.Start=timelineStart;c.In=inFrame;c.Length=frames;c.Gain=gain;c.MuteAudio=mute;Commit(p,selectedIndex,c.Track);
        }
        void ApplyClip(){if(!syncing&&!busy&&selectedIndex>=0)Safe(()=>SetClip((int)start.Value,(int)sourceIn.Value,(int)length.Value,(double)clipGain.Value,muteAudio.Checked));}
        public void SetTrack(bool mute,double gain){var p=Project;var t=p.Tracks[timeline.Track];t.Mute=mute;t.Gain=gain;Commit(p,selectedIndex,timeline.Track);}
        void ApplyTrack(){if(!syncing&&!busy)Safe(()=>SetTrack(muteTrack.Checked,(double)trackGain.Value));}
        public void SetCanvas(int w,int h,int rate){
            var p=Project;if(p.Clips.Count>0&&rate!=p.Fps)throw new InvalidOperationException("Set frame rate before importing media.");
            p.W=w;p.H=h;p.Fps=rate;Commit(p,selectedIndex,timeline.Track);
        }
        void ApplyCanvas(){if(!syncing&&!busy&&fps.SelectedItem!=null)Safe(()=>SetCanvas((int)width.Value,(int)height.Value,int.Parse((string)fps.SelectedItem,Fx.IC)));}
        public void SetEffects(int transition,int overlap,int fadeIn,int fadeOut){
            var p=Project;var c=GetSelected(p);
            if(!p.Tracks[c.Track].Video)throw new InvalidOperationException("Select a video clip.");
            var prev=p.Clips.Where(x=>x.Track==c.Track&&x.Start<c.Start&&x!=c).OrderBy(x=>x.Start).LastOrDefault();
            if(transition!=0){
                bool lower=p.Clips.Any(x=>x.Track>c.Track&&p.Tracks[x.Track].Video&&!p.Tracks[x.Track].Mute&&x.Start<=c.Start&&x.End>c.Start);
                if(prev!=null&&(c.Start<prev.End||!lower))c.Start=prev.End-overlap;
            }else{
                if(c.Transition!=0&&prev!=null&&c.Start<prev.End)c.Start=prev.End;
                overlap=0;
            }
            c.Transition=transition;c.Overlap=overlap;c.FadeIn=fadeIn;c.FadeOut=fadeOut;Commit(p,selectedIndex,c.Track);
        }
        void EditTransition(){
            var c=GetSelected(project);
            if(!project.Tracks[c.Track].Video)throw new InvalidOperationException("Select a video clip.");
            using(var d=new Form{Text="Transition / fade",BackColor=Theme.Bg,ForeColor=Theme.Text,Font=Font,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false,ClientSize=new Size(Theme.S(420),Theme.S(235))}){
                var table=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(Theme.S(12)),ColumnCount=2,RowCount=6};
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
                var kind=new DarkCombo{DropDownStyle=ComboBoxStyle.DropDownList,BackColor=Theme.Card,ForeColor=Theme.Text,Dock=DockStyle.Fill};kind.Items.AddRange(MtProject.TransitionNames);kind.SelectedIndex=c.Transition;
                DarkNumeric overlap=Numeric(0,project.Fps*10,c.Overlap),fi=Numeric(0,c.Length,c.FadeIn),fo=Numeric(0,c.Length,c.FadeOut);
                var controls=new Control[]{kind,overlap,fi,fo};var names=new[]{"Transition from preceding clip","Overlap (frames)","Fade in from black (frames)","Fade out to black (frames)"};
                for(int i=0;i<4;i++){table.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(30)));table.Controls.Add(new Label{Text=names[i],Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Theme.Muted},0,i);controls[i].Dock=DockStyle.Fill;table.Controls.Add(controls[i],1,i);}
                var hint=new Label{Text="Overlap a preceding clip or a lower video track. Incoming audio fades in; explicit gains still apply.",Dock=DockStyle.Fill,ForeColor=Theme.Muted};table.Controls.Add(hint,0,4);table.SetColumnSpan(hint,2);
                var ok=new FlatBtn("Apply"){Dock=DockStyle.Fill};var close=new FlatBtn("Cancel"){Dock=DockStyle.Fill};table.Controls.Add(ok,0,5);table.Controls.Add(close,1,5);
                ok.Click+=(s,e)=>{try{SetEffects(kind.SelectedIndex,(int)overlap.Value,(int)fi.Value,(int)fo.Value);d.DialogResult=DialogResult.OK;d.Close();}catch(Exception ex){MessageBox.Show(d,ex.Message,"Transition",MessageBoxButtons.OK,MessageBoxIcon.Warning);}};
                close.Click+=(s,e)=>{d.DialogResult=DialogResult.Cancel;d.Close();};d.Controls.Add(table);DarkNativeScroll.Attach(d);d.Shown+=(s,e)=>DarkTitle.Apply(d.Handle);d.ShowDialog(this);
            }
        }
        public void SetKeys(IEnumerable<MtKey> keys,bool smooth){
            var p=Project;var c=GetSelected(p);c.Keys=keys.Select(k=>k.Copy()).ToList();c.SmoothKeys=smooth;Commit(p,selectedIndex,c.Track);
        }
        void EditKeyframes(){
            var c=GetSelected(project);var working=c.Copy();
            using(var d=new Form{Text="Clip keyframes",BackColor=Theme.Bg,ForeColor=Theme.Text,Font=Font,StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(Theme.S(510),Theme.S(400)),MinimumSize=new Size(Theme.S(450),Theme.S(360))}){
                var table=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(Theme.S(12)),ColumnCount=2,RowCount=8};
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
                for(int i=0;i<3;i++)table.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(30)));
                table.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(30)));table.RowStyles.Add(new RowStyle(SizeType.Percent,100));table.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(32)));table.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(45)));table.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(32)));
                var prop=new DarkCombo{DropDownStyle=ComboBoxStyle.DropDownList,BackColor=Theme.Card,ForeColor=Theme.Text,Dock=DockStyle.Fill};
                bool video=project.Tracks[c.Track].Video;
                var properties=video?new[]{0,1,2,3,4}:new[]{4};foreach(int p in properties)prop.Items.Add(MtAnimation.Names[p]);prop.SelectedIndex=0;
                var frame=Numeric(0,c.Length-1,Math.Max(0,Math.Min(c.Length-1,timeline.Playhead-c.Start)));
                var value=Numeric(0,1,1,3,0.01m);
                var controls=new Control[]{prop,frame,value};var names=new[]{"Property","Clip-local frame","Value"};
                for(int i=0;i<3;i++){table.Controls.Add(new Label{Text=names[i],Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Theme.Muted},0,i);controls[i].Dock=DockStyle.Fill;table.Controls.Add(controls[i],1,i);}
                var smooth=new CheckBox{Text="Smooth cubic interpolation",Checked=c.SmoothKeys,Dock=DockStyle.Fill,ForeColor=Theme.Text};table.Controls.Add(smooth,0,3);table.SetColumnSpan(smooth,2);
                var list=new ListBox{Dock=DockStyle.Fill,BackColor=Theme.Card,ForeColor=Theme.Text};table.Controls.Add(list,0,4);table.SetColumnSpan(list,2);
                List<MtKey> sorted=null;
                Action refresh=()=>{sorted=working.Keys.OrderBy(k=>k.Property).ThenBy(k=>k.Frame).ToList();list.Items.Clear();foreach(var k in sorted)list.Items.Add(MtAnimation.Names[k.Property]+"  @ "+k.Frame+" = "+k.Value.ToString("0.###",Fx.IC));};
                Action setValue=()=>{int p=properties[prop.SelectedIndex];value.Minimum=-4096;value.Maximum=4096;value.Value=(decimal)MtAnimation.At(working,p,(int)frame.Value);value.Minimum=(decimal)MtAnimation.Minimum[p];value.Maximum=(decimal)MtAnimation.Maximum[p];};
                prop.SelectedIndexChanged+=(s,e)=>setValue();frame.ValueChanged+=(s,e)=>setValue();smooth.CheckedChanged+=(s,e)=>{working.SmoothKeys=smooth.Checked;setValue();};
                list.SelectedIndexChanged+=(s,e)=>{if(list.SelectedIndex>=0){var k=sorted[list.SelectedIndex];prop.SelectedIndex=Array.IndexOf(properties,k.Property);frame.Value=k.Frame;value.Value=(decimal)k.Value;}};
                var add=new FlatBtn("Set key"){Dock=DockStyle.Fill};var remove=new FlatBtn("Delete key"){Dock=DockStyle.Fill};table.Controls.Add(add,0,5);table.Controls.Add(remove,1,5);
                add.Click+=(s,e)=>{var before=working.Keys.Select(k=>k.Copy()).ToList();try{int p=properties[prop.SelectedIndex],f=(int)frame.Value;working.Keys.RemoveAll(k=>k.Property==p&&k.Frame==f);working.Keys.Add(new MtKey{Property=p,Frame=f,Value=(double)value.Value});MtAnimation.Validate(working,video);refresh();}catch(Exception ex){working.Keys=before;MessageBox.Show(d,ex.Message,"Keyframes",MessageBoxButtons.OK,MessageBoxIcon.Warning);}};
                remove.Click+=(s,e)=>{if(list.SelectedIndex>=0){working.Keys.Remove(sorted[list.SelectedIndex]);refresh();setValue();}};
                var hint=new Label{Text="Scale is relative to fit; XY offsets from center. Volume multiplies clip gain. Visual keys can be combined with transitions.",Dock=DockStyle.Fill,ForeColor=Theme.Muted};table.Controls.Add(hint,0,6);table.SetColumnSpan(hint,2);
                var ok=new FlatBtn("Apply"){Dock=DockStyle.Fill};var close=new FlatBtn("Cancel"){Dock=DockStyle.Fill};table.Controls.Add(ok,0,7);table.Controls.Add(close,1,7);
                ok.Click+=(s,e)=>{try{SetKeys(working.Keys,smooth.Checked);d.DialogResult=DialogResult.OK;d.Close();}catch(Exception ex){MessageBox.Show(d,ex.Message,"Keyframes",MessageBoxButtons.OK,MessageBoxIcon.Warning);}};
                close.Click+=(s,e)=>{d.DialogResult=DialogResult.Cancel;d.Close();};d.Controls.Add(table);DarkNativeScroll.Attach(d);d.Shown+=(s,e)=>DarkTitle.Apply(d.Handle);refresh();setValue();d.ShowDialog(this);
            }
        }
        public void SplitAt(int f){var p=Project;var c=GetSelected(p);p.Split(c,f);Commit(p,p.Clips.Count-1,c.Track);}
        public void DeleteSelected(){var p=Project;var c=GetSelected(p);int t=c.Track;p.Clips.Remove(c);Commit(p,-1,t);}
        public void Undo(){NeedIdle();if(undo.Count==0)return;var p=MtProject.Load(undo.Peek());undo.Pop();project=p;selectedIndex=-1;ClearPreview();RefreshFields();}
        void Zoom(double factor){timeline.PixelsPerFrame=Math.Max(0.05,Math.Min(50,timeline.PixelsPerFrame*factor));timeline.Invalidate();}
        public void SaveTo(string path){
            NeedIdle();string s=project.Save();string p=Path.GetFullPath(path);if(!Path.GetExtension(p).Equals(".forgetimeline",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Use a .forgetimeline project file.");string tmp=Path.Combine(Path.GetDirectoryName(p),".forge-project-"+Guid.NewGuid().ToString("N")+".tmp");
            try{File.WriteAllText(tmp,s,new UTF8Encoding(false));if(File.Exists(p))File.Replace(tmp,p,null);else File.Move(tmp,p);}finally{try{File.Delete(tmp);}catch{}}
        }
        public void LoadFrom(string path){NeedIdle();if(!Path.GetExtension(path).Equals(".forgetimeline",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Use a .forgetimeline project file.");if(new FileInfo(path).Length>262144)throw new InvalidOperationException("Project exceeds size limit.");var p=MtProject.Load(File.ReadAllText(path));Commit(p,-1,0);}
        void OpenProject(){using(var d=new OpenFileDialog{Filter="Forge timeline|*.forgetimeline"})if(d.ShowDialog(this)==DialogResult.OK)LoadFrom(d.FileName);}
        void SaveProject(){using(var d=new SaveFileDialog{Filter="Forge timeline|*.forgetimeline",DefaultExt="forgetimeline",AddExtension=true,OverwritePrompt=true})if(d.ShowDialog(this)==DialogResult.OK)SaveTo(d.FileName);}
        public string RenderTo(string path,TCtx c){NeedIdle();return MultitrackRender.Render(Project,path,c);}
        void ChooseRender(){
            string filter="Lossless Matroska|*.mkv|"+String.Join("|",MultitrackRender.DeliveryEncoders.Select(e=>e[0]+"|*"+e[1]).ToArray());
            using(var d=new SaveFileDialog{Filter=filter,FileName="Edit.mkv",AddExtension=true,OverwritePrompt=true})if(d.ShowDialog(this)==DialogResult.OK){
                var p=Project;int delivery=d.FilterIndex-2;
                string dest=Path.ChangeExtension(d.FileName,delivery<0?".mkv":MultitrackRender.DeliveryEncoders[delivery][1]);
                Work(()=>{var context=new TCtx{Cancel=()=>cancel,Log=Log};var output=delivery<0?MultitrackRender.Render(p,dest,context):MultitrackRender.RenderDelivery(p,dest,context,delivery);
                    return ()=>{Log("Rendered: "+output);if(host!=null&&MessageBox.Show(this,"Rendered: "+output+"\n\nAdd it to the conversion queue?","Multitrack editor",MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes)host.AddFiles(new[]{output});};});
            }
        }
        public static Bitmap RenderPreview(MtProject p,int frame,TCtx c){
            p.Validate();Toolkit.CheckCancel(c.Cancel);
            if(frame<0||frame>=p.Frames){var b=new Bitmap(p.W,p.H);using(var g=Graphics.FromImage(b))g.Clear(Color.Black);return b;}
            var sub=MtProject.Load(p.Save());foreach(var clip in sub.Clips)clip.MuteAudio=true;
            string tmp=Fx.Temp("mtpreview",".mkv"),png=Fx.Temp("mtpreview",".png");
            try{
                MultitrackRender.RenderRange(sub,tmp,c,frame,1);string err;
                int rc=Fx.Run("-xerror -protocol_whitelist file -i "+Fx.Q(tmp)+" -map 0:v:0 -frames:v 1 -c:v png -f image2 "+Fx.Q(png),0,null,c.Log,c.Cancel,out err);
                Toolkit.CheckCancel(c.Cancel);if(rc!=0||!File.Exists(png))throw new InvalidOperationException("Preview decode failed: "+err);
                using(var b=new Bitmap(png))return new Bitmap(b);
            }finally{try{File.Delete(tmp);}catch{}try{File.Delete(png);}catch{}}
        }
        public static string RenderPreviewClip(MtProject p,int frame,string output,TCtx c){
            if(frame<0||frame>=p.Frames)throw new InvalidOperationException("Playhead outside the timeline.");
            return MultitrackRender.RenderRange(p,output,c,frame,Math.Min(5*p.Fps,p.Frames-frame));
        }
        void PreviewClip(){
            var p=Project;int frame=timeline.Playhead;
            Work(()=>{
                string output=Path.Combine(CacheStore.TempDir("mtpreview"),Guid.NewGuid().ToString("N")+".mkv");
                RenderPreviewClip(p,frame,output,new TCtx{Cancel=()=>cancel,Log=Log});
                return ()=>{Log("Preview clip: "+output);System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(output){UseShellExecute=true});};
            });
        }
        void PreviewFrame(){var p=Project;int frame=timeline.Playhead;Work(()=>{
            var image=RenderPreview(p,frame,new TCtx{Cancel=()=>cancel,Log=Log});
            return ()=>{ClearPreview();preview.Image=image;Log("Preview frame "+frame);};
        });}
        void Work(Func<Action> work){
            NeedIdle();busy=true;cancel=false;toolbar.Enabled=false;editPanel.Enabled=false;timeline.Locked=true;cancelButton.Enabled=true;
            new Thread(()=>{
                Action done=null;string error=null;
                try{done=work();}catch(OperationCanceledException){error="Cancelled.";}catch(Exception e){error=e.Message;}
                try{BeginInvoke((Action)(()=>{
                    busy=false;toolbar.Enabled=true;editPanel.Enabled=true;timeline.Locked=false;cancelButton.Enabled=false;
                    if(error!=null)Log(error);else if(done!=null)Safe(done);RefreshFields();
                }));}catch{}
            }){IsBackground=true}.Start();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            if(!busy&&timeline.Focused){
                if(key==Keys.Delete){Safe(DeleteSelected);return true;}
                if(key==Keys.S){Safe(()=>SplitAt(timeline.Playhead));return true;}
                if(key==(Keys.Control|Keys.Z)){Safe(Undo);return true;}
                if(key==Keys.Left||key==Keys.Right){Seek(timeline.Playhead+(key==Keys.Left?-1:1));return true;}
            }
            return base.ProcessCmdKey(ref msg,key);
        }
    }
}
