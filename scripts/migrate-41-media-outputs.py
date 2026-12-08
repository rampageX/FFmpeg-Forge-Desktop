"""Port upstream animation and proxy presets; safe representative stills and contact sheets."""
from pathlib import Path
import hashlib,sys
src=Path(sys.argv[1])
def read(n,h):
    b=(src/n).read_bytes()
    if hashlib.sha256(b).hexdigest()!=h:raise ValueError("Source mismatch: "+n)
    return b.decode("utf-8-sig").replace("\r\n","\n")
def write(p,s):Path(p).write_bytes(s.encode("utf-8-sig"))
u=read("ForgeToolkit.cs","640023b8885b605eaed667c7050755671339e5047f1c07ec0d1285c3ba8ad170")
anim=u[u.index("        public static string AnimArgs("):u.index("        public class StickerSpec")]
proxy=u[u.index("        public static readonly string[] ProxyKinds"):u.index("        public static string ProxyArgs(")]
# Keep the pinned upstream animation encoder presets and proxy codec names.
write("src/ToolkitMedia.cs",r'''using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace FFmpegForge
{
    public static class ToolkitMedia
    {
'''+anim+proxy+r'''
        static void Need(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        static Job Input(string path)
        {
            var j=Fx.Info(path);
            Need(j.Probed&&j.HasVideo&&j.Duration>0&&j.Width>0&&j.Height>0,"Readable video with known duration required.");
            Need(!j.IsHdr&&!j.Is10Bit&&j.PixFmt=="yuv420p"&&(j.ColorPrimaries??"")!="bt2020","This route supports SDR 8-bit yuv420p only.");
            Need(!j.IsInterlaced,"Deinterlace the input before using these tools.");
            return j;
        }
        static void Run(TCtx c,string args,double duration)
        {
            Toolkit.CheckCancel(c.Cancel);string error;
            int code=c.Ff(args,duration,out error);
            Toolkit.CheckCancel(c.Cancel);Need(code==0,"FFmpeg failed: "+error);
        }
        static string Output(TCtx c,string output,Action<string> action)
        {
            Need(!File.Exists(output)&&!Directory.Exists(output),"Output exists: "+output);
            string tmp=Path.Combine(Path.GetDirectoryName(output),".forge-"+Guid.NewGuid().ToString("N")+Path.GetExtension(output));
            try{
                Toolkit.CheckCancel(c.Cancel);action(tmp);
                Toolkit.CheckCancel(c.Cancel);Need(File.Exists(tmp)&&new FileInfo(tmp).Length>0,"No output produced.");
                File.Move(tmp,output);return output;
            }finally{try{File.Delete(tmp);}catch{}}
        }
        public static string Animate(TCtx c,string path)
        {
            var j=Input(path);
            int k=c.I("fmt"),fps=(int)c.N("fps"),w=(int)c.N("w"),colors=(int)c.N("colors"),q=(int)c.N("q"),d=c.I("dither");
            double start=c.N("start"),dur=c.N("dur");
            Need(k>=0&&k<3&&fps>=1&&fps<=60&&w>=0&&w<=3840&&colors>=8&&colors<=256&&q>=1&&q<=100&&d>=0&&d<4,"Invalid animation parameters.");
            Need(start>=0&&start<j.Duration&&dur>=0,"Invalid clip range.");
            dur=dur==0?j.Duration-start:Math.Min(dur,j.Duration-start);
            Need(dur>0&&dur*fps<=18000,"Animation is limited to 18000 frames; trim the clip.");
            string fmt=new[]{"gif","webp","apng"}[k],ext=new[]{".gif",".webp",".png"}[k];
            string args=AnimArgs(fmt,fps,w,0,colors,new[]{"sierra2_4a","floyd_steinberg","bayer","none"}[d],q,c.B("loop"),"");
            // Map the first video explicitly. GIF uses the single unlabelled palette output.
            if(k!=0)args="-map 0:v:0 "+args;
            string output=Fx.OutPath(path,"animation",ext);
            return Output(c,output,tmp=>Run(c,"-ss "+Fx.F(start)+" -t "+Fx.F(dur)+" -i "+Fx.Q(path)+" "+args+" -sn -dn "+Fx.Q(tmp),dur));
        }

        static Bitmap Frame(TCtx c,string path,double start,double segment,int w)
        {
            string tmp=Fx.Temp("toolbox",".png");
            try{
                string vf="scale="+w+":-2:flags=lanczos,setsar=1";
                if(segment>0)vf="thumbnail=n=60,"+vf;
                Run(c,"-ss "+Fx.F(start)+(segment>0?" -t "+Fx.F(segment):"")+" -i "+Fx.Q(path)+" -map 0:v:0 -an -sn -dn -vf "+Fx.Q(vf)+" -frames:v 1 -update 1 "+Fx.Q(tmp),0);
                using(var img=Image.FromFile(tmp))return new Bitmap(img);
            }finally{try{File.Delete(tmp);}catch{}}
        }
        static void Caption(Graphics g,string s,Rectangle r,int px,bool right)
        {
            using(var font=new Font("Segoe UI",Math.Max(10,px),GraphicsUnit.Pixel))
            using(var brush=new SolidBrush(Color.FromArgb(180,0,0,0)))
            using(var fmt=new StringFormat{Alignment=right?StringAlignment.Far:StringAlignment.Near,LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap}){
                g.FillRectangle(brush,r);g.DrawString(s??"",font,Brushes.White,r,fmt);
            }
        }
        public static string Sheet(TCtx c,string path)
        {
            var j=Input(path);int cols=(int)c.N("cols"),rows=(int)c.N("rows"),w=(int)c.N("tw");
            Need(cols>=1&&cols<=12&&rows>=1&&rows<=20&&w>=120&&w<=1280,"Invalid grid dimensions.");
            int h=Math.Max(2,(int)Math.Round(w*(double)j.Height/j.Width/2)*2),hh=c.B("header")?Math.Max(60,w/4):0;
            long totalW=cols*(w+6L)+6,totalH=rows*(h+6L)+6+hh;
            Need(totalW<=16000&&totalH<=16000&&totalW*totalH<=32000000,"Contact sheet exceeds 32 megapixels.");
            int n=cols*rows;string ext=c.I("fmt")==0?".jpg":".png";
            return Output(c,Fx.OutPath(path,"contact sheet",ext),tmp=>{
                using(var b=new Bitmap((int)totalW,(int)totalH,PixelFormat.Format24bppRgb))
                using(var g=Graphics.FromImage(b)){
                    g.Clear(Color.FromArgb(21,22,26));
                    if(hh>0)Caption(g,Path.GetFileName(path)+" | "+j.Width+"x"+j.Height+" | "+Fx.Time(j.Duration,false)+" | "+j.VideoCodec,new Rectangle(6,0,b.Width-12,hh),Math.Min(32,hh/3),false);
                    for(int i=0;i<n;i++){
                        Toolkit.CheckCancel(c.Cancel);double t=j.Duration*(i+0.5)/n;
                        int x=6+(i%cols)*(w+6),y=hh+6+(i/cols)*(h+6);
                        using(var f=Frame(c,path,t,0,w))g.DrawImage(f,new Rectangle(x,y,w,h));
                        if(c.B("stamps"))Caption(g,Fx.Time(t,false),new Rectangle(x,y+h-Math.Min(h,24),w,Math.Min(h,24)),Math.Min(16,w/10),true);
                        c.Progress((i+1.0)/n);
                    }
                    b.Save(tmp,ext==".png"?ImageFormat.Png:ImageFormat.Jpeg);
                }
            });
        }
        public static string Thumbnails(TCtx c,string path)
        {
            var j=Input(path);int n=(int)c.N("n"),w=(int)c.N("w");string title=c.S("title");
            Need(n>=1&&n<=50&&w>=160&&w<=3840&&title.Length<=512,"Invalid thumbnail parameters.");
            Need(w*(double)w*j.Height/j.Width<=16000000,"Thumbnail dimensions exceed limit.");
            string dir=Fx.OutPath(path,"thumbnails",""),tmp=Path.Combine(Path.GetDirectoryName(dir),".forge-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try{
                for(int i=0;i<n;i++){
                    Toolkit.CheckCancel(c.Cancel);double seg=j.Duration/n,t=seg*i+seg*0.1;
                    using(var f=Frame(c,path,t,seg*0.8,w)){
                        if(title.Length>0)using(var g=Graphics.FromImage(f))Caption(g,title,new Rectangle(0,f.Height-Math.Min(60,f.Height),f.Width,Math.Min(60,f.Height)),Math.Min(32,Math.Max(12,f.Height/10)),false);
                        f.Save(Path.Combine(tmp,"thumb-"+(i+1).ToString("00")+".jpg"),ImageFormat.Jpeg);
                    }
                    c.Progress((i+1.0)/n);
                }
                Toolkit.CheckCancel(c.Cancel);Directory.Move(tmp,dir);
                foreach(var f in Directory.GetFiles(dir,"*.jpg").OrderBy(x=>x))c.Outputs.Add(f);
                return c.Outputs.Last();
            }finally{try{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}catch{}}
        }
        public static string Proxy(TCtx c,string path)
        {
            var j=Input(path);int kind=c.I("kind"),hi=c.I("h");
            Need(kind>=0&&kind<4&&hi>=0&&hi<4,"Invalid proxy preset.");
            int h=new[]{360,540,720,1080}[hi];
            string dir=Path.Combine(Path.GetDirectoryName(path),"Proxy");Directory.CreateDirectory(dir);
            string output=Path.Combine(dir,Path.GetFileNameWithoutExtension(path)+(kind==2?".mp4":".mov"));
            string vf="scale=-2:"+h+":flags=bicubic,setsar=1";
            // Preserve upstream codec presets; burn-in and source timecode are deferred.
            string enc=new[]{
                "-c:v prores_ks -profile:v 0 -pix_fmt yuv422p10le -c:a pcm_s16le",
                "-c:v dnxhd -profile:v dnxhr_lb -pix_fmt yuv422p -c:a pcm_s16le",
                "-c:v libx264 -preset veryfast -crf 26 -g 12 -pix_fmt yuv420p -c:a aac -b:a 128k -movflags +faststart",
                "-c:v mjpeg -q:v 5 -pix_fmt yuvj422p -c:a pcm_s16le"
            }[kind];
            return Output(c,output,tmp=>{
                Run(c,"-i "+Fx.Q(path)+" -map 0:v:0 -map 0:a? -sn -dn -vf "+Fx.Q(vf)+" "+enc+" -map_metadata 0 -map_chapters -1 "+Fx.Q(tmp),j.Duration);
                var o=Fx.Info(tmp);Need(o.Probed&&o.HasVideo&&o.Height==h&&o.AudioStreams==j.AudioStreams,"Proxy stream or size mismatch.");
            });
        }
    }
}
''')
p=Path("src/ToolboxForm.cs");s=p.read_text(encoding="utf-8-sig")
anchor='            l.Add(new TTool {Cat="Quality control",No="49"'
if s.count(anchor)!=1:raise ValueError("Toolbox anchor")
s=s.replace(anchor,r'''            const string M="Media outputs";
            l.Add(new TTool {Cat=M,No="17",Name="Optimised GIF / animated WebP",Desc="SDR video to GIF, animated WebP or APNG; palette/dither, clip, frame rate and size.",Run=ToolkitMedia.Animate}
                .Add(TParam.Pick("fmt","Format",0,"GIF","Animated WebP","APNG")).Add(TParam.Num("start","Start (s)",0,86400,0,0.5,1)).Add(TParam.Num("dur","Duration (s, 0 = all)",0,3600,5,0.5,1)).Add(TParam.Num("fps","Frame rate",1,60,15)).Add(TParam.Num("w","Width (0 = original)",0,3840,480,16)).Add(TParam.Num("colors","GIF colours",8,256,256)).Add(TParam.Pick("dither","GIF dithering",0,"Sierra 2-4A","Floyd-Steinberg","Bayer","None")).Add(TParam.Num("q","WebP quality",1,100,75)).Add(TParam.Bool("loop","Loop forever",true)));
            l.Add(new TTool {Cat=M,No="19",Name="Video contact sheet",Desc="Evenly spaced SDR frames with optional time codes and file information.",Run=ToolkitMedia.Sheet}
                .Add(TParam.Num("cols","Columns",1,12,4)).Add(TParam.Num("rows","Rows",1,20,5)).Add(TParam.Num("tw","Thumbnail width",120,1280,400,20)).Add(TParam.Bool("stamps","Time codes",true)).Add(TParam.Bool("header","File information",true)).Add(TParam.Pick("fmt","Format",0,"JPEG","PNG")));
            l.Add(new TTool {Cat=M,No="20",Name="Automatic thumbnails",Desc="Representative frames from equal sections, JPEG with optional title. Does not guarantee avoidance of black or blurred frames.",Run=ToolkitMedia.Thumbnails}
                .Add(TParam.Num("n","Number of thumbnails",1,50,6)).Add(TParam.Num("w","Width (px)",160,3840,1280,16)).Add(TParam.Text("title","Optional title")));
            l.Add(new TTool {Cat=M,No="31",Name="Editing proxies",Desc="SDR editing copies in a Proxy folder; video and all audio tracks. No overwrite. Source timecode and subtitle preservation are not enabled.",Run=ToolkitMedia.Proxy}
                .Add(TParam.Pick("kind","Codec",0,ToolkitMedia.ProxyKinds)).Add(TParam.Pick("h","Height",1,"360p","540p","720p","1080p")));
'''+anchor)
# Show image previews only when requested; avoid keeping a locked file/stream.
s=s.replace('try { preview.Image = Image.FromStream(new MemoryStream(File.ReadAllBytes(png))); } catch { } if (old != null) old.Dispose();','try { using(var im=Image.FromFile(png)) preview.Image=new Bitmap(im); preview.Height=Theme.S(220); preview.Visible=true; if(old!=null)old.Dispose(); } catch { }')
write(p,s)
print("Stage 12: animation, proxy, contact sheet and thumbnail routes staged; SDR only.")
