using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    // Conventional keying from the pinned 4.1 ChromaKeyForm, without VisionAi.
    public sealed class ChromaKeySettings
    {
        public Color Key=Color.FromArgb(0,177,64);
        public int Method,Spill=1,Shrink=1,Background,Format;
        public double Similarity=0.14,Softness=0.06,SpillMix=0.5;
        public string BackgroundFile="";
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        public string Chain(){
            Need(Method>=0&&Method<=2&&Spill>=0&&Spill<=2&&Shrink>=0&&Shrink<=6&&Similarity>=0.01&&Similarity<=0.6&&Softness>=0&&Softness<=0.5&&SpillMix>=0&&SpillMix<=1,"Invalid chroma key settings.");
            string hex="0x"+Key.R.ToString("X2")+Key.G.ToString("X2")+Key.B.ToString("X2");
            string chain;
            if(Method==0)chain="format=yuva444p,chromakey=color="+hex+":similarity="+Fx.F(Similarity)+":blend="+Fx.F(Softness);
            else if(Method==1)chain="format=rgba,colorkey=color="+hex+":similarity="+Fx.F(Similarity*1.6)+":blend="+Fx.F(Softness);
            else{
                // hsvkey measures polar YUV chroma and luma, not System.Drawing HSL/HSV.
                // Use the SDR BT.601 limited-range reference (same RGB-to-YUV convention as chromakey).
                // vf_hsvkey.c applies its own hue rotation: (526 - hue_opt) modulo 360.
                double y=16+0.257*Key.R+0.504*Key.G+0.098*Key.B;
                double u=-0.148*Key.R-0.291*Key.G+0.439*Key.B;
                double v=0.439*Key.R-0.368*Key.G-0.071*Key.B;
                double hue=(526-(Math.Atan2(u,v)+Math.PI)*180/Math.PI)%360;
                double sat=Math.Sqrt(u*u+v*v)/(127.5*Math.Sqrt(2));
                chain="format=yuva444p,hsvkey=hue="+Fx.F(hue)+":sat="+Fx.F(sat)+":val="+Fx.F(y/255)+":similarity="+Fx.F(Similarity)+":blend="+Fx.F(Softness);
            }
            if(Spill>0)chain+=",format=gbrap,despill=type="+(Spill==1?"green":"blue")+":mix="+Fx.F(SpillMix)+":expand="+Fx.F(SpillMix*0.5);
            // Same upstream alpha-only erosion/softening, expressed as a simple filter chain.
            // It is also usable by -vf and the main conversion filter list.
            if(Shrink>0)chain+=",format=yuva444p"+String.Concat(Enumerable.Repeat(",erosion=threshold0=0:threshold1=0:threshold2=0",Shrink))+",gblur=sigma=0.8:planes=8";
            return chain;
        }
        // Restrict the internal GUI handoff to this exact grammar; plugin validation stays unchanged.
        public static bool IsHandoff(string s){
            const string n=@"[0-9]{1,3}(?:\.[0-9]{1,6})?";
            const string color=@"0x[0-9A-F]{6}";
            string tail=":similarity="+n+":blend="+n;
            return s!=null&&s.Length<1024&&Regex.IsMatch(s,@"\A(?:format=yuva444p,chromakey=color="+color+tail+"|format=rgba,colorkey=color="+color+tail+"|format=yuva444p,hsvkey=hue="+n+":sat="+n+":val="+n+tail+@")(?:,format=gbrap,despill=type=(?:green|blue):mix="+n+":expand="+n+@")?(?:,format=yuva444p(?:,erosion=threshold0=0:threshold1=0:threshold2=0){1,6},gblur=sigma=0\.8:planes=8)?\z");
        }
        public static bool IsPicture(string path){return new[]{".png",".jpg",".jpeg",".bmp",".webp",".tif",".tiff"}.Contains(Path.GetExtension(path).ToLowerInvariant());}
        public string BackgroundPath(){
            if(Background!=3)return null;
            string p=AdvancedRecovery.RequireLocalResource(BackgroundFile);
            Need(File.Exists(p)&&new[]{".png",".jpg",".jpeg",".bmp",".webp",".tif",".tiff",".mp4",".mov",".mkv",".webm"}.Contains(Path.GetExtension(p).ToLowerInvariant()),"Choose an existing local background picture or video.");
            return p;
        }
        public static Bitmap Grab(TCtx c,string path,double seconds,string chain,bool alpha){
            path=AdvancedRecovery.RequireLocalResource(path);
            string png=Fx.Temp("toolbox",".png");
            try{
                string vf=(String.IsNullOrEmpty(chain)?"":chain+",")+"scale='min(1280,iw)':-2"+(alpha?",format=rgba":"");
                ToolkitMedia.Run(c,"-xerror -ss "+Fx.F(Math.Max(0,seconds))+" -protocol_whitelist file -i "+Fx.Q(path)+" -map 0:v:0 -an -sn -vf "+Fx.Q(vf)+" -frames:v 1 -update 1 "+Fx.Q(png),0);
                using(var b=new Bitmap(png))return new Bitmap(b);
            }finally{try{File.Delete(png);}catch{}}
        }
        public string Export(TCtx c,string path){
            path=AdvancedRecovery.RequireLocalResource(path);var j=ToolkitMedia.Input(path);
            string chain=Chain();Need(Format>=0&&Format<=3&&Background>=0&&Background<=3,"Invalid export settings.");
            string input="-xerror -protocol_whitelist file -i "+Fx.Q(path);
            if(Format==2){
                string dir=Fx.OutPath(path,"keyed PNG",""),tmp=Path.Combine(Path.GetDirectoryName(dir),".forge-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmp);
                try{
                    ToolkitMedia.Run(c,input+" -map 0:v:0 -an -sn -vf "+Fx.Q(chain+",format=rgba")+" -c:v png "+Fx.Q(Path.Combine(tmp.Replace("%","%%"),"%06d.png")),j.Duration);
                    Toolkit.CheckCancel(c.Cancel);Need(Directory.GetFiles(tmp,"*.png").Length>0,"No alpha frames produced.");
                    Directory.Move(tmp,dir);return dir;
                }finally{try{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}catch{}}
            }
            string ext=Format==0?".mov":Format==1?".webm":".mp4";
            return ToolkitMedia.Output(c,Fx.OutPath(path,"keyed",ext),tmp=>{
                string args;
                if(Format==3){
                    string bg=BackgroundPath();
                    string bgIn=bg!=null?(IsPicture(bg)?" -loop 1":" -stream_loop -1")+" -protocol_whitelist file -i "+Fx.Q(bg):" -f lavfi -i color=c="+(Background==2?"white":"black")+":s="+j.Width+"x"+j.Height;
                    string graph="[1:v:0]scale="+j.Width+":"+j.Height+":force_original_aspect_ratio=increase,crop="+j.Width+":"+j.Height+",setsar=1[bg];[0:v:0]"+chain+"[fg];[bg][fg]overlay=shortest=1,format=yuv420p[v]";
                    args=input+bgIn+" -filter_complex "+Fx.Q(graph)+" -map \"[v]\" -map 0:a? -c:v libx264 -crf 17 -preset medium -c:a aac -b:a 256k -shortest";
                }else args=input+" -map 0:v:0 -map 0:a? -vf "+Fx.Q(chain)+(Format==0?" -c:v prores_ks -profile:v 4 -pix_fmt yuva444p10le -c:a pcm_s16le":" -c:v libvpx-vp9 -pix_fmt yuva420p -b:v 0 -crf 22 -row-mt 1 -c:a libopus");
                ToolkitMedia.Run(c,args+" "+Fx.Q(tmp),j.Duration);
            });
        }
    }

    public sealed class ChromaKeyForm : EditorBase
    {
        readonly IToolHost host;
        Color key=Color.FromArgb(0,177,64);
        readonly Panel swatch;
        readonly ComboBox mode,spill,bg,outFmt;
        readonly DarkNumeric sim,blend,spillMix,shrink;
        readonly TextBox bgFile;
        Bitmap original;
        bool picking,previewBusy,refreshPending;
        int revision;
        public ChromaKeyForm(string file,IToolHost host):base("Chroma key",file){
            this.host=host;
            Head("Key colour");swatch=new Panel{Dock=DockStyle.Top,Height=Theme.S(30),BackColor=key};AddSide(swatch);
            Button("Pick the colour on the picture",()=>{if(original==null)return;picking=true;View.Image=new Bitmap(original);View.Cursor=Cursors.Cross;Log("Click the screen colour on the original picture.");});
            Button("Choose a colour…",()=>{using(var dialog=new ColorDialog{Color=key,FullOpen=true})if(dialog.ShowDialog(this)==DialogResult.OK){key=dialog.Color;swatch.BackColor=key;Changed();}});
            Head("Keying");
            mode=Combo("Method",0,"chromakey (YUV, soft edges)","colorkey (RGB)","hsvkey (hue based)");
            sim=Number("Similarity",0.01m,0.6m,0.14m,2);
            blend=Number("Softness (blend)",0,0.5m,0.06m,2);
            shrink=Number("Shrink the edges (px)",0,6,1,0);
            spill=Combo("Spill suppression",1,"Off","Green screen","Blue screen");
            spillMix=Number("Spill amount",0,1,0.5m,2);
            Head("Background");
            bg=Combo("Show / export over",0,"Transparent (checkerboard)","Black","White","Picture or video (below)");
            bgFile=new TextBox{Dock=DockStyle.Top,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.FixedSingle,ReadOnly=true};AddSide(bgFile);
            Button("Choose the background…",()=>{using(var dialog=new OpenFileDialog{Filter="Pictures and videos|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.mp4;*.mov;*.mkv;*.webm"})if(dialog.ShowDialog(this)==DialogResult.OK){bgFile.Text=dialog.FileName;bg.SelectedIndex=3;Changed();}});
            Head("Export");
            outFmt=Combo("Format",0,"ProRes 4444 with alpha (MOV)","WebM VP9 with alpha","PNG sequence with alpha","H.264 MP4 over the background");
            Button("Export",Export,true);Button("Cancel export",()=>Cancel=true);
            if(host!=null)Button("Add to the conversion filters",()=>{
                if(Busy)return;
                try{string chain=Snapshot().Chain();host.AddVideoFilter(chain);Log("Added key-only filter. Use an alpha-capable output format; background compositing is available through Export.");}catch(Exception ex){Log(ex.Message);}
            });
            View.MouseDown+=(s,e)=>{
                if(!picking||original==null||!View.Fit.Contains(e.Location))return;
                picking=false;View.Cursor=Cursors.Default;
                var p=View.ToImage(e.Location);int x=(int)p.X,y=(int)p.Y,r=0,g=0,b=0,n=0;
                for(int dy=-3;dy<=3;dy++)for(int dx=-3;dx<=3;dx++){
                    int xx=x+dx,yy=y+dy;if(xx<0||yy<0||xx>=original.Width||yy>=original.Height)continue;
                    var col=original.GetPixel(xx,yy);r+=col.R;g+=col.G;b+=col.B;n++;
                }
                if(n==0)return;key=Color.FromArgb(r/n,g/n,b/n);swatch.BackColor=key;spill.SelectedIndex=key.G>=key.B?1:2;Changed();
            };
        }
        DarkNumeric Number(string label,decimal min,decimal max,decimal value,int decimals){
            AddSide(new Label{Text=label,Dock=DockStyle.Top,Height=Theme.S(22),ForeColor=Theme.Muted,TextAlign=ContentAlignment.BottomLeft});
            var n=new DarkNumeric{Dock=DockStyle.Top,Minimum=min,Maximum=max,DecimalPlaces=decimals,Increment=decimals==0?1:0.01m,Value=value,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.FixedSingle};
            n.ValueChanged+=(s,e)=>Changed();AddSide(n);return n;
        }
        ChromaKeySettings Snapshot(){return new ChromaKeySettings{Key=key,Method=mode.SelectedIndex,Similarity=(double)sim.Value,Softness=(double)blend.Value,Shrink=(int)shrink.Value,Spill=spill.SelectedIndex,SpillMix=(double)spillMix.Value,Background=bg.SelectedIndex,BackgroundFile=bgFile.Text,Format=outFmt.SelectedIndex};}
        protected override void LoadFile(string f){
            if(Busy)return;
            try{f=AdvancedRecovery.RequireLocalResource(f);ToolkitMedia.Input(f);base.LoadFile(f);}catch(Exception ex){Log(ex.Message);}
        }
        protected override void Refresh2(){
            if(Src==null||IsDisposed)return;
            if(previewBusy||Busy){refreshPending=true;return;}
            var path=Src.Path;var settings=Snapshot();double t=Math.Min(Seconds,Math.Max(0,Src.Duration-0.1));int seq=++revision;
            previewBusy=true;refreshPending=false;
            new Thread(()=>{
                Bitmap orig=null,keyed=null,under=null;string error=null;
                try{
                    var c=new TCtx();orig=ChromaKeySettings.Grab(c,path,t,null,false);
                    keyed=ChromaKeySettings.Grab(c,path,t,settings.Chain(),true);
                    if(settings.Background==3){
                        string p=settings.BackgroundPath();var j=Fx.Info(p);
                        double bt=ChromaKeySettings.IsPicture(p)||j.Duration<=0?0:t%j.Duration;
                        using(var u=ChromaKeySettings.Grab(c,p,bt,null,false)){
                            under=new Bitmap(keyed.Width,keyed.Height);
                            using(var g=Graphics.FromImage(under)){float k=Math.Max(under.Width/(float)u.Width,under.Height/(float)u.Height);g.DrawImage(u,(under.Width-u.Width*k)/2,(under.Height-u.Height*k)/2,u.Width*k,u.Height*k);}
                        }
                    }else if(settings.Background==1||settings.Background==2){
                        under=new Bitmap(keyed.Width,keyed.Height);using(var g=Graphics.FromImage(under))g.Clear(settings.Background==1?Color.Black:Color.White);
                    }
                }catch(Exception ex){error=ex.Message;}
                try{
                    BeginInvoke((Action)(()=>{
                        previewBusy=false;
                        if(!IsDisposed&&Src!=null&&Src.Path==path&&seq==revision&&error==null&&!refreshPending&&!picking){
                            if(original!=null)original.Dispose();original=orig;orig=null;
                            var old=View.Under;View.Under=under;under=null;if(old!=null)old.Dispose();
                            View.Checker=settings.Background==0;View.Image=keyed;keyed=null;
                        }else if(error!=null)Log("Preview: "+error);
                        if(orig!=null)orig.Dispose();if(keyed!=null)keyed.Dispose();if(under!=null)under.Dispose();
                        if(refreshPending&&!IsDisposed&&!Busy)Changed();
                    }));
                }catch{if(orig!=null)orig.Dispose();if(keyed!=null)keyed.Dispose();if(under!=null)under.Dispose();}
            }){IsBackground=true}.Start();
        }
        void Export(){
            if(Src==null||Busy)return;
            var path=Src.Path;var settings=Snapshot();
            if(settings.Format==3&&settings.Background==0){Log("Choose a background for opaque MP4 output.");return;}
            Work("Chroma key export",()=>{try{string output=settings.Export(new TCtx{Cancel=()=>Cancel,Log=Log},path);Log("Written: "+output);}finally{try{BeginInvoke((Action)(()=>{if(refreshPending)Changed();}));}catch{}}});
        }
        protected override void Dispose(bool disposing){if(disposing){if(original!=null){original.Dispose();original=null;}if(View!=null&&View.Under!=null){View.Under.Dispose();View.Under=null;}}base.Dispose(disposing);}
    }
}
