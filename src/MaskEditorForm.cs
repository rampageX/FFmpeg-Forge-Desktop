using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    public sealed class MaskCanvas : Control
    {
        public Bitmap Image;
        public GraphicMask Mask;
        public int Tool;
        public bool Locked;
        public event Action Edited;
        MaskShape draft;
        public MaskCanvas(){DoubleBuffered=true;BackColor=Color.Black;Cursor=Cursors.Cross;SetStyle(ControlStyles.ResizeRedraw,true);}
        public RectangleF ImageRect{
            get{
                if(Image==null||Width<=0||Height<=0)return RectangleF.Empty;
                float scale=Math.Min(Width/(float)Image.Width,Height/(float)Image.Height);
                return new RectangleF((Width-Image.Width*scale)/2,(Height-Image.Height*scale)/2,Image.Width*scale,Image.Height*scale);
            }
        }
        public PointF ImagePoint(Point p){
            var r=ImageRect;
            if(r.Width<=0||r.Height<=0)return PointF.Empty;
            return new PointF(Math.Max(0,Math.Min(1,(p.X-r.X)/r.Width)),Math.Max(0,Math.Min(1,(p.Y-r.Y)/r.Height)));
        }
        PointF ScreenPoint(PointF p){var r=ImageRect;return new PointF(r.X+p.X*r.Width,r.Y+p.Y*r.Height);}
        public void Abandon(){draft=null;Invalidate();}
        void Finish(){
            if(draft==null)return;
            if(Mask!=null&&Image!=null&&Mask.Shapes.Count<32){
                var copy=Mask.Copy();copy.Shapes.Add(draft);
                try{copy.Validate(Image.Width,Image.Height,18000);Mask.Shapes.Add(draft);if(Edited!=null)Edited();}catch(InvalidOperationException){}
            }
            draft=null;Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);
            if(Locked||Image==null||Mask==null||e.Button!=MouseButtons.Left||!ImageRect.Contains(e.Location)||Mask.Shapes.Count>=32)return;
            var p=ImagePoint(e.Location);
            if(Tool==2){
                if(draft==null||draft.Kind!=2)draft=new MaskShape{Kind=2};
                if(draft.Points.Count<64&&(draft.Points.Count==0||draft.Points.Last()!=p))draft.Points.Add(p);
                if(e.Clicks>=2&&draft.Points.Count>=3)Finish();
            }else{draft=new MaskShape{Kind=Tool,Points=new List<PointF>{p,p}};Capture=true;}
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);if(!Locked&&draft!=null&&draft.Kind!=2&&e.Button==MouseButtons.Left){draft.Points[1]=ImagePoint(e.Location);Invalidate();}
        }
        protected override void OnMouseUp(MouseEventArgs e){
            base.OnMouseUp(e);if(!Locked&&draft!=null&&draft.Kind!=2){draft.Points[1]=ImagePoint(e.Location);Finish();Capture=false;}
        }
        protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture&&draft!=null&&draft.Kind!=2)Abandon();}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);if(Image==null)return;
            e.Graphics.DrawImage(Image,ImageRect);if(Mask==null)return;
            var state=e.Graphics.Save();e.Graphics.SetClip(ImageRect);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            foreach(var s in Mask.Shapes.Concat(draft==null?new MaskShape[0]:new[]{draft})){
                var points=s.Points.Select(ScreenPoint).ToArray();
                using(var pen=new Pen(Theme.Cyan,2))using(var fill=new SolidBrush(Color.FromArgb(38,Theme.Cyan))){
                    if(s==draft)pen.DashStyle=DashStyle.Dash;
                    if(s.Kind==2){if(points.Length>=3&&s!=draft){e.Graphics.FillPolygon(fill,points);e.Graphics.DrawPolygon(pen,points);}else if(points.Length>=2)e.Graphics.DrawLines(pen,points);foreach(var p in points)e.Graphics.FillEllipse(Brushes.White,p.X-3,p.Y-3,6,6);}
                    else if(points.Length==2){var r=RectangleF.FromLTRB(Math.Min(points[0].X,points[1].X),Math.Min(points[0].Y,points[1].Y),Math.Max(points[0].X,points[1].X),Math.Max(points[0].Y,points[1].Y));
                        if(s.Kind==0){e.Graphics.FillRectangle(fill,r);e.Graphics.DrawRectangle(pen,r.X,r.Y,r.Width,r.Height);}
                        else{e.Graphics.FillEllipse(fill,r);e.Graphics.DrawEllipse(pen,r);}
                    }
                }
            }
            e.Graphics.Restore(state);
        }
    }
    public sealed class MaskEditorForm : Form
    {
        readonly MaskCanvas canvas;
        readonly PictureBox result;
        readonly TextBox file,log;
        readonly DarkNumeric frame,first,last,strength,feather;
        readonly DarkCombo shape,effect,encoder;
        readonly CheckBox invert;
        readonly Panel settings;
        readonly FlatBtn browse,stop;
        GraphicMask mask=new GraphicMask();
        GraphicMask.Source source;
        string path;
        bool busy;
        volatile bool cancel;
        public GraphicMask Mask {get{return mask.Copy();}}
        public MaskEditorForm(string initial,IToolHost host){
            Text="FFmpeg Forge Lite — Graphic mask editor";BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9.5f);
            StartPosition=FormStartPosition.CenterParent;var area=Screen.FromPoint(Cursor.Position).WorkingArea;ClientSize=new Size(Math.Min(Theme.S(1320),area.Width-40),Math.Min(Theme.S(780),area.Height-80));MinimumSize=new Size(Theme.S(860),Theme.S(570));
            var top=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,Padding=new Padding(8),BackColor=Theme.Side};
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Theme.S(100)));
            file=new TextBox{Dock=DockStyle.Fill,ReadOnly=true,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.FixedSingle};
            browse=new FlatBtn("Browse…"){Dock=DockStyle.Fill};browse.Click+=(s,e)=>{using(var d=new OpenFileDialog{Filter="Matroska video|*.mkv"})if(d.ShowDialog(this)==DialogResult.OK)OpenAsync(d.FileName);};
            top.Controls.Add(file,0,0);top.Controls.Add(browse,1,0);
            var images=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4};
            images.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(24)));images.RowStyles.Add(new RowStyle(SizeType.Percent,50));images.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(24)));images.RowStyles.Add(new RowStyle(SizeType.Percent,50));
            images.Controls.Add(new Label{Text="Source — draw on the picture",Dock=DockStyle.Fill,ForeColor=Theme.Muted},0,0);
            canvas=new MaskCanvas{Dock=DockStyle.Fill,Mask=mask};images.Controls.Add(canvas,0,1);
            images.Controls.Add(new Label{Text="Actual effect preview",Dock=DockStyle.Fill,ForeColor=Theme.Muted},0,2);
            result=new PictureBox{Dock=DockStyle.Fill,BackColor=Color.Black,SizeMode=PictureBoxSizeMode.Zoom};images.Controls.Add(result,0,3);
            settings=new Panel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Theme.Panel,Padding=new Padding(10)};
            var table=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2};table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,52));table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,48));
            Action<string,Control> field=(title,c)=>{int row=table.RowCount++;table.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(30)));table.Controls.Add(new Label{Text=title,Dock=DockStyle.Fill,ForeColor=Theme.Muted,TextAlign=ContentAlignment.MiddleLeft},0,row);c.Dock=DockStyle.Fill;table.Controls.Add(c,1,row);};
            Action<string,Action> button=(title,a)=>{int row=table.RowCount++;table.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(35)));var b=new FlatBtn(title){Dock=DockStyle.Fill};b.Click+=(s,e)=>Guard(a);table.Controls.Add(b,0,row);table.SetColumnSpan(b,2);};
            shape=Combo(new[]{"Rectangle","Ellipse","Polygon"});field("Draw shape",shape);
            shape.SelectedIndexChanged+=(s,e)=>{canvas.Tool=shape.SelectedIndex;canvas.Abandon();};
            button("Undo last shape",()=>{if(mask.Shapes.Count>0)mask.Shapes.RemoveAt(mask.Shapes.Count-1);canvas.Abandon();ClearResult();});
            button("Clear all shapes",()=>{mask.Shapes.Clear();canvas.Abandon();ClearResult();});
            effect=Combo(GraphicMask.Effects);field("Effect",effect);
            strength=Num(0,100,60);feather=Num(0,80,12);field("Strength (%)",strength);field("Feather (px)",feather);
            invert=new CheckBox{Text="Outside shapes",ForeColor=Theme.Text};field("Invert",invert);
            frame=Num(0,17999,0);first=Num(0,17999,0);last=Num(-1,18000,-1);
            field("Preview frame",frame);field("First frame",first);field("End (exclusive; -1 = all)",last);
            button("Load source frame",()=>RequestPreview(false));
            button("Preview effect",()=>RequestPreview(true));
            encoder=Combo(new[]{"H.264 CRF17 (CPU)","FFV1 lossless (CPU)"});encoder.SelectedIndex=1;field("Output codec",encoder);
            button("Export masked video",ExportAsync);
            if(host!=null)button("Add to the conversion filters",()=>AddToFilters(host));
            var hint=new Label{Text="Polygon: click vertices, double-click to finish. Static source-coordinate mask. Output MKV, copied audio. Add to filters uses source coordinates and conversion-input frame numbers; review the queue and filter order.",Dock=DockStyle.Fill,ForeColor=Theme.Muted};
            int hr=table.RowCount++;table.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(85)));table.Controls.Add(hint,0,hr);table.SetColumnSpan(hint,2);
            settings.Controls.Add(table);
            var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2};body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Theme.S(330)));body.Controls.Add(images,0,0);body.Controls.Add(settings,1,0);
            log=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.None,Font=new Font("Consolas",9f)};
            stop=new FlatBtn("Cancel"){Dock=DockStyle.Right,Width=Theme.S(110),Enabled=false};stop.Click+=(s,e)=>cancel=true;
            var bottom=new Panel{Dock=DockStyle.Fill};bottom.Controls.Add(log);bottom.Controls.Add(stop);
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3};layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(48)));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(80)));layout.Controls.Add(top,0,0);layout.Controls.Add(body,0,1);layout.Controls.Add(bottom,0,2);Controls.Add(layout);
            canvas.Edited+=ClearResult;
            foreach(var n in new[]{strength,feather,first,last,frame})n.ValueChanged+=(s,e)=>ClearResult();
            effect.SelectedIndexChanged+=(s,e)=>ClearResult();invert.CheckedChanged+=(s,e)=>ClearResult();
            settings.Enabled=false;
            if(!string.IsNullOrWhiteSpace(initial))Shown+=(s,e)=>OpenAsync(initial);
        }
        static DarkNumeric Num(int min,int max,int value){return new DarkNumeric{Minimum=min,Maximum=max,Value=value,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.FixedSingle};}
        static DarkCombo Combo(string[] names){var c=new DarkCombo{DropDownStyle=ComboBoxStyle.DropDownList,BackColor=Theme.Card,ForeColor=Theme.Text};c.Items.AddRange(names);c.SelectedIndex=0;return c;}
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);DarkNativeScroll.Attach(this);}
        protected override void OnFormClosing(FormClosingEventArgs e){if(busy){cancel=true;e.Cancel=true;}base.OnFormClosing(e);}
        protected override void Dispose(bool disposing){if(disposing){if(canvas!=null&&canvas.Image!=null){canvas.Image.Dispose();canvas.Image=null;}if(result!=null&&result.Image!=null){result.Image.Dispose();result.Image=null;}}base.Dispose(disposing);}
        void Guard(Action a){if(busy)return;try{a();}catch(Exception e){Log(e.Message);}}
        void Log(string s){if(IsDisposed)return;if(InvokeRequired){try{BeginInvoke((Action)(()=>Log(s)));}catch{}return;}log.AppendText(s+Environment.NewLine);}
        void ClearResult(){var old=result.Image;result.Image=null;if(old!=null)old.Dispose();}
        void SetSourceImage(Bitmap b){var old=canvas.Image;canvas.Image=b;if(old!=null)old.Dispose();canvas.Abandon();}
        TCtx Context(){return new TCtx{Cancel=()=>cancel,Log=Log};}
        void Work(Func<Action> task){
            if(busy)return;busy=true;cancel=false;settings.Enabled=false;browse.Enabled=false;canvas.Locked=true;stop.Enabled=true;
            new Thread(()=>{Action done=null;string error=null;try{done=task();}catch(OperationCanceledException){error="Cancelled.";}catch(Exception ex){error=ex.Message;}
                try{BeginInvoke((Action)(()=>{busy=false;browse.Enabled=true;canvas.Locked=false;stop.Enabled=false;if(error!=null)Log(error);else if(done!=null)Guard(done);settings.Enabled=source!=null;}));}catch{}
            }){IsBackground=true}.Start();
        }
        void OpenAsync(string p){Work(()=>{var s=GraphicMask.Inspect(p,()=>cancel);var image=GraphicMask.Preview(p,s,null,0,Context());return ()=>ApplySource(p,s,image);});}
        void ApplySource(string p,GraphicMask.Source s,Bitmap image){
            path=p;source=s;mask.Shapes.Clear();canvas.Mask=mask;file.Text=p;frame.Maximum=s.Frames-1;first.Maximum=s.Frames-1;last.Maximum=s.Frames;frame.Value=0;first.Value=0;last.Value=-1;SetSourceImage(image);ClearResult();settings.Enabled=true;
        }
        public void LoadSource(string p){
            if(busy)throw new InvalidOperationException("Editor busy.");var s=GraphicMask.Inspect(p,()=>false);ApplySource(p,s,GraphicMask.Preview(p,s,null,0,new TCtx()));
        }
        GraphicMask Snapshot(){
            var m=mask.Copy();m.Effect=effect.SelectedIndex;m.Encoder=encoder.SelectedIndex;m.Strength=(int)strength.Value;m.Feather=(int)feather.Value;m.First=(int)first.Value;m.Last=(int)last.Value;m.Invert=invert.Checked;m.Validate(source.W,source.H,source.Frames);return m;
        }
        void RequestPreview(bool filtered){
            if(source==null)return;var p=path;var s=source;int f=(int)frame.Value;var m=filtered?Snapshot():null;
            Work(()=>{var b=GraphicMask.Preview(p,s,m,f,Context());return ()=>{if(filtered){ClearResult();result.Image=b;}else{SetSourceImage(b);ClearResult();}};});
        }
        void AddToFilters(IToolHost host){if(source==null)return;var m=Snapshot();var p=path;var s=source;Work(()=>{GraphicMask.AddToFilters(p,s,m,host,Context());return null;});}
        void ExportAsync(){if(source==null)return;var m=Snapshot();var p=path;Work(()=>{string o=GraphicMask.Export(p,m,Context());return ()=>Log("Exported: "+o);});}
    }
}
