using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    public sealed class TimelineRangeBar : Control
    {
        public double Duration,Position,In=-1,Out=-1;
        public event Action<double> Seek;
        public TimelineRangeBar(){
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            BackColor=Theme.Side;Cursor=Cursors.Hand;Height=Theme.S(48);
        }
        Rectangle Track{get{return new Rectangle(Theme.S(8),Theme.S(8),Math.Max(1,Width-Theme.S(16)),Theme.S(16));}}
        int X(double t){var r=Track;return r.X+(int)Math.Round(r.Width*Math.Max(0,Math.Min(1,Duration>0?t/Duration:0)));}
        void At(int x){var r=Track;if(Seek!=null&&Duration>0)Seek(Math.Max(0,Math.Min(1,(double)(x-r.X)/r.Width))*Duration);}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){Capture=true;At(e.X);}}
        protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(Capture)At(e.X);}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(e.Button==MouseButtons.Left)Capture=false;}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);var g=e.Graphics;g.Clear(BackColor);var r=Track;
            using(var brush=new SolidBrush(Theme.Card))g.FillRectangle(brush,r);
            if(In>=0||Out>0){
                int a=X(In>=0?In:0),b=X(Out>0?Out:Duration);
                using(var brush=new SolidBrush(Color.FromArgb(100,Theme.Accent1)))g.FillRectangle(brush,a,r.Y,Math.Max(1,b-a),r.Height);
                using(var pen=new Pen(Theme.Accent1,2)){
                    if(In>=0)g.DrawLine(pen,a,r.Y-3,a,r.Bottom+3);
                    if(Out>0)g.DrawLine(pen,b,r.Y-3,b,r.Bottom+3);
                }
            }
            using(var pen=new Pen(Theme.Text,2))g.DrawLine(pen,X(Position),r.Y-4,X(Position),r.Bottom+4);
            for(int i=0;i<=4;i++){
                string t=SourceTrim.Hms(Duration*i/4);var sz=TextRenderer.MeasureText(t,Font);
                int x=Math.Max(0,Math.Min(Width-sz.Width,X(Duration*i/4)-sz.Width/2));
                TextRenderer.DrawText(g,t,Font,new Point(x,r.Bottom+Theme.S(3)),Theme.Muted);
            }
        }
    }

    public sealed class TimelineForm : Form
    {
        readonly Job job;
        readonly ConvSettings settings;
        readonly SourceTrim identity;
        readonly FilmStripView view;
        readonly TimelineRangeBar bar;
        readonly TextBox start,end,seek;
        readonly Label info,status;
        readonly FlatBtn test,apply,compare;
        readonly System.Windows.Forms.Timer debounce;
        volatile bool closed;
        volatile int generation;
        bool busy,queuedTest,loadedCode;
        double pos;
        string tc;
        public SourceTrim Result{get;private set;}
        public TimelineForm(Job j,ConvSettings current){
            job=j;settings=current;identity=SourceTrim.Create(j,0,-1);Result=j.TimelineTrim;
            Text="Timeline · "+Path.GetFileName(j.Path);StartPosition=FormStartPosition.CenterParent;
            BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9f);
            MinimumSize=new Size(Theme.S(800),Theme.S(500));ClientSize=new Size(Theme.S(1080),Theme.S(680));
            KeyPreview=true;ShowInTaskbar=false;
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new Padding(Theme.S(12)),BackColor=Theme.Bg};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            for(int i=1;i<6;i++)layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            view=new FilmStripView{Dock=DockStyle.Fill,SideBySide=true,Margin=new Padding(0,0,0,Theme.S(4))};
            layout.Controls.Add(view,0,0);
            bar=new TimelineRangeBar{Dock=DockStyle.Top,Duration=j.Duration,Margin=new Padding(0)};
            bar.Seek+=t=>Seek(t);layout.Controls.Add(bar,0,1);
            info=new Label{AutoSize=true,ForeColor=Theme.Text,Margin=new Padding(0,Theme.S(3),0,Theme.S(3))};
            layout.Controls.Add(info,0,2);
            var nav=Row();
            seek=Entry("0",120);nav.Controls.Add(seek);
            Add(nav,"Go",55,()=>{try{Seek(Parse(seek.Text,false));}catch(Exception ex){Error(ex.Message);}});
            Add(nav,"−1 s",60,()=>Seek(pos-1));Add(nav,"◀ frame",83,()=>Seek(pos-1/TimelinePreview.Rate(job)));
            Add(nav,"frame ▶",83,()=>Seek(pos+1/TimelinePreview.Rate(job)));Add(nav,"+1 s",60,()=>Seek(pos+1));
            Add(nav,"Set In [I]",90,SetIn);Add(nav,"Set Out [O]",96,SetOut);
            Add(nav,"Clear",60,()=>{start.Text=end.Text="";UpdateRange();});
            layout.Controls.Add(nav,0,3);
            var actions=Row();
            actions.Controls.Add(LabelFor("In"));start=Entry(Result!=null&&Result.In>=0?Exact(Result.In):"",112);actions.Controls.Add(start);
            actions.Controls.Add(LabelFor("Out"));end=Entry(Result!=null&&Result.Out>0?Exact(Result.Out):"",112);actions.Controls.Add(end);
            start.TextChanged+=(s,e)=>UpdateRange();end.TextChanged+=(s,e)=>UpdateRange();
            test=Add(actions,"Test settings",126,()=>RequestTest());compare=Add(actions,"Curtain",78,()=>{view.SideBySide=!view.SideBySide;compare.Text=view.SideBySide?"Curtain":"Side by side";view.Invalidate();});
            apply=Add(actions,"Apply to file",118,Apply);apply.Primary=true;
            Add(actions,"Close",65,Close);
            layout.Controls.Add(actions,0,4);
            status=new Label{AutoSize=true,MaximumSize=new Size(Theme.S(1000),0),ForeColor=Theme.Muted,Text="Blank boundary inherits global trim. Out is exclusive. Arrow keys step nominal frames; Shift steps 1 s.",Margin=new Padding(0,Theme.S(4),0,0)};
            layout.Controls.Add(status,0,5);Controls.Add(layout);
            debounce=new System.Windows.Forms.Timer{Interval=100};
            debounce.Tick+=(s,e)=>{debounce.Stop();StartRequest();};
            Shown+=(s,e)=>{UpdateRange();Seek(Result!=null&&Result.In>=0?Result.In:0);};
            KeyDown+=(s,e)=>{
                if(ActiveControl is TextBox)return;
                if(e.KeyCode==Keys.Left){Seek(pos-(e.Shift?1:1/TimelinePreview.Rate(job)));e.Handled=true;}
                else if(e.KeyCode==Keys.Right){Seek(pos+(e.Shift?1:1/TimelinePreview.Rate(job)));e.Handled=true;}
                else if(e.KeyCode==Keys.Home){Seek(0);e.Handled=true;}
                else if(e.KeyCode==Keys.End){Seek(job.Duration);e.Handled=true;}
                else if(e.KeyCode==Keys.I){SetIn();e.Handled=true;}
                else if(e.KeyCode==Keys.O){SetOut();e.Handled=true;}
            };
            FormClosed+=(s,e)=>{closed=true;generation++;debounce.Stop();view.Clear();};
            Disposed+=(s,e)=>{closed=true;generation++;debounce.Dispose();};
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);}
        static FlowLayoutPanel Row(){return new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,WrapContents=true,Margin=new Padding(0,Theme.S(2),0,0)};}
        static Label LabelFor(string t){return new Label{Text=t,AutoSize=true,ForeColor=Theme.Muted,Margin=new Padding(0,Theme.S(8),Theme.S(4),0)};}
        static TextBox Entry(string t,int width){return new TextBox{Text=t,Width=Theme.S(width),BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.FixedSingle,Margin=new Padding(0,Theme.S(5),Theme.S(6),0)};}
        static FlatBtn Add(FlowLayoutPanel row,string title,int width,Action action){var b=new FlatBtn(title){Width=Theme.S(width),Height=Theme.S(32),Margin=new Padding(0,0,Theme.S(5),0)};b.Click+=(s,e)=>action();row.Controls.Add(b);return b;}
        static string Exact(double t){return t.ToString("R",CultureInfo.InvariantCulture);}
        static double Parse(string text,bool blank){
            text=(text??"").Trim().Replace(',','.');
            if(text.Length==0&&blank)return -1;
            double value=0;
            foreach(string part in text.Split(':')){
                double n;
                if(!Double.TryParse(part,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out n)||n<0||Double.IsNaN(n)||Double.IsInfinity(n))throw new InvalidOperationException("Invalid time.");
                value=value*60+n;
            }
            if(text.Length==0||Double.IsInfinity(value))throw new InvalidOperationException("Invalid time.");
            return value;
        }
        void Error(string s){status.ForeColor=Theme.Error;status.Text=s;}
        void UpdateRange(){
            if(start==null||end==null)return;
            try{bar.In=Parse(start.Text,true);bar.Out=Parse(end.Text,true);}catch{bar.In=bar.Out=-1;}
            bar.Invalidate();
        }
        void SetIn(){start.Text=Exact(pos);try{if(Parse(end.Text,true)>0&&Parse(end.Text,true)<=pos)end.Text="";}catch{}}
        void SetOut(){double t=Math.Min(job.Duration,pos+1/TimelinePreview.Rate(job));end.Text=Exact(t);try{if(Parse(start.Text,true)>=t)start.Text="";}catch{}}
        void Apply(){
            try{
                if(!identity.Matches(job))throw new InvalidOperationException("Source changed while the timeline was open.");
                Result=SourceTrim.Create(job,Parse(start.Text,true),Parse(end.Text,true));DialogResult=DialogResult.OK;Close();
            }catch(Exception ex){Error(ex.Message);}
        }
        void UpdateInfo(){
            long frame=(long)Math.Round(pos*TimelinePreview.Rate(job));
            string code=TimelinePreview.Timecode(tc,job.FpsNum,job.FpsDen,frame);
            info.Text=SourceTrim.Hms(pos)+" / "+SourceTrim.Hms(job.Duration)+"  ·  nominal frame "+frame+"  ·  "+TimelinePreview.Rate(job).ToString("0.###",CultureInfo.InvariantCulture)+" fps"+(code!=null?"  ·  TC "+code:"  ·  no valid source TC");
        }
        void Seek(double t){
            pos=TimelinePreview.Position(job,t);seek.Text=Exact(pos);bar.Position=pos;bar.Invalidate();UpdateInfo();
            generation++;queuedTest=false;view.Clear();test.Enabled=false;
            status.ForeColor=Theme.Muted;status.Text="Reading source frame…";debounce.Stop();debounce.Start();
        }
        void RequestTest(){generation++;queuedTest=true;test.Enabled=false;status.ForeColor=Theme.Muted;status.Text="Testing current video settings…";debounce.Stop();debounce.Start();}
        void StartRequest(){
            if(closed||busy)return;
            busy=true;int id=generation;double at=pos;bool processing=queuedTest,readCode=!loadedCode;queuedTest=false;
            new Thread(()=>{
                Bitmap original=null,processed=null;string error=null,code=null;
                Func<bool> cancel=()=>closed||id!=generation;
                try{
                    if(!identity.Matches(job))throw new InvalidOperationException("Source changed while the timeline was open.");
                    if(readCode){try{code=TimelinePreview.ReadTimecode(job,cancel);}catch(OperationCanceledException){throw;}catch{}}
                    original=TimelinePreview.SourceFrame(job,at,cancel);
                    if(processing)processed=TimelinePreview.ProcessedFrame(job,settings,at,cancel);
                    if(!identity.Matches(job))throw new InvalidOperationException("Source changed during preview.");
                }catch(Exception ex){error=ex.Message;}
                // Synchronous Invoke transfers bitmap ownership only when the UI
                // accepted this generation; cancelled/closed results are disposed.
                try{Invoke((Action)(()=>{
                    busy=false;
                    if(closed)return;
                    if(id!=generation){debounce.Stop();debounce.Start();return;}
                    if(readCode){tc=code;loadedCode=true;UpdateInfo();}
                    if(original!=null){view.SetImages(original,processed,false);original=null;processed=null;}
                    test.Enabled=view.CurrentBefore!=null;
                    if(error!=null)Error(error);
                    else{status.ForeColor=Theme.Muted;status.Text=processing?"Original / encoded sample. Temporal context is limited to this short sample.":job.IsHdr||job.Is10Bit?"Source display is an unmanaged 8-bit preview; HDR/10-bit test is not admitted.":"Ready · click/drag timeline; arrows step nominal frames, I/O mark boundaries.";}
                }));}catch{}
                finally{if(original!=null)original.Dispose();if(processed!=null)processed.Dispose();}
            }){IsBackground=true}.Start();
        }
    }
}
