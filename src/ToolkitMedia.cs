using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace FFmpegForge
{
    public static class ToolkitMedia
    {
        public static string AnimArgs(string fmt, double fps, int width, int height, int colors, string dither, int quality, bool loop, string extraVf)
        {
            string sc = (width > 0 || height > 0) ? "scale=" + (width > 0 ? width.ToString() : "-2") + ":" + (height > 0 ? height.ToString() : "-2") + ":flags=lanczos," : "";
            string pre = (string.IsNullOrEmpty(extraVf) ? "" : extraVf + ",") + (fps > 0 ? "fps=" + Fx.F(fps) + "," : "") + sc;
            if (fmt == "gif")
                return "-filter_complex \"[0:v:0]" + pre + "split[a][b];[a]palettegen=max_colors=" + colors + ":stats_mode=diff:reserve_transparent=1[p];[b][p]paletteuse=dither=" + dither + (dither == "bayer" ? ":bayer_scale=3" : "") + ":diff_mode=rectangle\" -an -loop " + (loop ? "0" : "-1");
            if (fmt == "webp")
                return "-vf \"" + pre.TrimEnd(',') + (pre.Length > 0 ? "," : "") + "format=yuva420p\" -an -c:v libwebp_anim -lossless 0 -q:v " + quality + " -compression_level 6 -loop " + (loop ? "0" : "1");
            return "-vf \"" + pre.TrimEnd(',') + (pre.Length > 0 ? "," : "") + "format=rgba\" -an -c:v apng -plays " + (loop ? "0" : "1") + " -f apng";
        }

        public static readonly string[] ProxyKinds = { "ProRes 422 Proxy (MOV)", "DNxHR LB (MOV)", "H.264 low bitrate (MP4)", "MJPEG intra (MOV)" };

        static void Need(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        internal static Job Input(string path)
        {
            var j=Fx.Info(path);
            Need(j.Probed&&j.HasVideo&&j.Duration>0&&j.Width>0&&j.Height>0,"Readable video with known duration required.");
            Need(!j.IsHdr&&!j.Is10Bit&&j.PixFmt=="yuv420p"&&(j.ColorPrimaries??"")!="bt2020","This route supports SDR 8-bit yuv420p only.");
            Need(!j.IsInterlaced,"Deinterlace the input before using these tools.");
            return j;
        }
        internal static void Run(TCtx c,string args,double duration)
        {
            Toolkit.CheckCancel(c.Cancel);string error;
            int code=c.Ff(args,duration,out error);
            Toolkit.CheckCancel(c.Cancel);Need(code==0,"FFmpeg failed: "+error);
        }
        internal static string Output(TCtx c,string output,Action<string> action,bool overwrite=false)
        {
            Need(!Directory.Exists(output)&&(overwrite||!File.Exists(output)),"Output exists: "+output);
            string tmp=Path.Combine(Path.GetDirectoryName(output),".forge-"+Guid.NewGuid().ToString("N")+Path.GetExtension(output));
            try{
                Toolkit.CheckCancel(c.Cancel);action(tmp);
                Toolkit.CheckCancel(c.Cancel);Need(File.Exists(tmp)&&new FileInfo(tmp).Length>0,"No output produced.");
                if(overwrite&&File.Exists(output)){AdvancedRecovery.RequireLocalResource(output);File.Replace(tmp,output,null);}else File.Move(tmp,output);return output;
            }finally{try{File.Delete(tmp);}catch{}}
        }
        // Independent FFmpeg-only branch of upstream VisionAi.Reframe (4.1).
        public static string VerticalBlur(TCtx c,string path)
        {
            path=AdvancedRecovery.RequireLocalResource(path);var j=Input(path);
            const string graph="[0:v:0]split[a][b];[a]scale=1080:1920:force_original_aspect_ratio=increase,crop=1080:1920,boxblur=24:4,eq=brightness=-0.08[bg];[b]scale=1080:1920:force_original_aspect_ratio=decrease:force_divisible_by=2[fg];[bg][fg]overlay=(W-w)/2:(H-h)/2,setsar=1[v]";
            return Output(c,Fx.OutPath(path,"vertical",".mp4"),tmp=>Run(c,"-xerror -protocol_whitelist file -i "+Fx.Q(path)+" -filter_complex "+Fx.Q(graph)+" -map \"[v]\" -map 0:a? -c:v libx264 -crf 18 -preset medium -pix_fmt yuv420p -c:a aac -b:a 192k -movflags +faststart "+Fx.Q(tmp),j.Duration));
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

        public static readonly string[] StickerKinds={
            "Telegram VP9 WebM (512px / 3s / 256 KiB)",
            "WhatsApp animated WebP (512px / 10s / 500 KiB)",
            "Discord APNG (320px / 5s / 512 KiB)",
            "Signal / generic WebP (512px / 3s / 300 KiB)"
        };
        static int U24(byte[] d,int i){return d[i]|d[i+1]<<8|d[i+2]<<16;}
        static int BE32(byte[] d,int i){return (d[i]<<24)|(d[i+1]<<16)|(d[i+2]<<8)|d[i+3];}
        static string Four(byte[] d,int i){return System.Text.Encoding.ASCII.GetString(d,i,4);}
        static void VerifySticker(string p,int k,int side,double cap,int fps,Func<bool> cancel)
        {
            Toolkit.CheckCancel(cancel);
            if(k==1||k==3){
                byte[] b=File.ReadAllBytes(p);
                Need(b.Length>=30&&Four(b,0)=="RIFF"&&Four(b,8)=="WEBP"&&BitConverter.ToUInt32(b,4)==b.Length-8,"Invalid animated WebP container.");
                int frames=0;long ms=0;bool canvas=false,animation=false;
                for(int i=12;i+8<=b.Length;){
                    string tag=Four(b,i);int n=BitConverter.ToInt32(b,i+4);int q=i+8;
                    Need(n>=0&&(long)q+n+(n&1)<=b.Length,"Invalid WebP chunk.");
                    if(tag=="VP8X"){
                        Need(n==10&&(b[q]&2)!=0&&U24(b,q+4)+1==side&&U24(b,q+7)+1==side,"Wrong WebP animation canvas.");canvas=true;
                    }
                    if(tag=="ANIM"){Need(n==6&&b[q+4]==0&&b[q+5]==0,"Wrong WebP loop setting.");animation=true;}
                    if(tag=="ANMF"){
                        Need(n>=16,"Invalid WebP frame.");int d=U24(b,q+12);
                        Need(d>0,"Missing WebP frame duration.");ms+=d;frames++;
                    }
                    i=q+n+(n&1);
                }
                Need(canvas&&animation&&frames>=2&&ms<=cap*1000+1&&frames<=Math.Ceiling(cap*fps)+1,"WebP animation duration or frame count invalid.");
            }else{
                string probe=Fx.Probe("-protocol_whitelist file -count_frames -select_streams v:0 -show_entries stream=codec_name,width,height,nb_read_frames:stream_tags=alpha_mode -of default=nw=1 "+Fx.Q(p));
                Need(probe.Contains("width="+side+"\n")||probe.Contains("width="+side+"\r\n"),"Sticker width mismatch.");
                Need(probe.Contains("height="+side+"\n")||probe.Contains("height="+side+"\r\n"),"Sticker height mismatch.");
                var m=System.Text.RegularExpressions.Regex.Match(probe,@"nb_read_frames=(\d+)");
                int count=0;Need(m.Success&&int.TryParse(m.Groups[1].Value,out count)&&count>=2&&count<=Math.Ceiling(cap*fps)+1,"Sticker decoded frame count invalid.");
                if(k==0){
                    Need(probe.Contains("codec_name=vp9"),"Not VP9.");
                    Need(probe.IndexOf("alpha_mode=1",StringComparison.OrdinalIgnoreCase)>=0,"VP9 alpha track missing.");
                    double duration=Fx.D(Fx.Probe("-protocol_whitelist file -show_entries format=duration -of csv=p=0 "+Fx.Q(p)));
                    Need(duration>0&&duration<=cap+0.002,"WebM duration exceeds preset.");
                    Need(string.IsNullOrWhiteSpace(Fx.Probe("-protocol_whitelist file -select_streams a -show_entries stream=index -of csv=p=0 "+Fx.Q(p))),"Sticker contains audio.");
                }else{
                    Need(probe.Contains("codec_name=apng"),"Not APNG.");
                    byte[] b=File.ReadAllBytes(p);bool control=false;int frames=0;double duration=0;
                    for(int i=8;i+12<=b.Length;){
                        int n=BE32(b,i);string tag=Four(b,i+4);int q=i+8;
                        Need(n>=0&&(long)q+n+4<=b.Length,"Invalid PNG chunk.");
                        if(tag=="acTL"){Need(n==8&&BE32(b,q)==count&&BE32(b,q+4)==0,"Invalid APNG animation control.");control=true;}
                        if(tag=="fcTL"){Need(n==26,"Invalid APNG frame control.");int a=b[q+20]*256+b[q+21],d=b[q+22]*256+b[q+23];duration+=a/(double)(d==0?100:d);frames++;}
                        i=q+n+4;
                    }
                    Need(control&&frames==count&&duration>0&&duration<=cap+0.002,"Invalid APNG duration or loop.");
                }
            }
            Toolkit.CheckCancel(cancel);
        }

        public static string Sticker(TCtx c,string path)
        {
            Toolkit.CheckCancel(c.Cancel);var j=Input(path);int k=c.I("kind");
            Need(k>=0&&k<StickerKinds.Length,"Invalid sticker preset.");
            double start=c.N("start");Need(start>=0&&start<j.Duration,"Invalid sticker start.");
            int side=k==2?320:512,limit=new[]{256,500,512,300}[k]*1024,maxFps=new[]{30,30,20,25}[k];
            double cap=new[]{3.0,10.0,5.0,3.0}[k],dur=Math.Min(cap,j.Duration-start);
            string ext=new[]{".webm",".webp",".png",".webp"}[k],key="";
            if(c.B("key")){
                string hex=c.S("keycol").Trim().TrimStart('#');
                Need(System.Text.RegularExpressions.Regex.IsMatch(hex,@"\A[0-9A-Fa-f]{6}\z"),"Colour key must be six hexadecimal RGB digits.");
                key="colorkey=0x"+hex+":0.25:0.08,";
            }
            int native=j.FpsDen>0?(int)Math.Floor((double)j.FpsNum/j.FpsDen):0;
            Need(native>=2,"Known source frame rate of at least 2 fps required.");
            int fps=Math.Min(maxFps,native);
            Need(dur*fps>=2,"Sticker requires at least two frames.");
            int[] qs=k==0?new[]{30,36,42,48,54,60}:k==2?new[]{256,128,64,32,16,8}:new[]{80,65,50,38,26,15};
            string dest=Fx.OutPath(path,"sticker",ext);
            return Output(c,dest,tmp=>{
                for(int i=0;i<qs.Length;i++){
                    Toolkit.CheckCancel(c.Cancel);int rate=i>=3?Math.Min(fps,15):fps;
                    int frames=(int)Math.Floor(dur*rate+0.000001);
                    Need(frames>=2,"Insufficient frames for reduced-rate sticker.");
                    string vf="fps="+rate+",scale="+side+":"+side+":force_original_aspect_ratio=decrease:force_divisible_by=2:flags=lanczos,setsar=1,format=rgba,"+key+"pad="+side+":"+side+":(ow-iw)/2:(oh-ih)/2:color=0x00000000";
                    string enc=k==0?"-map 0:v:0 -vf "+Fx.Q(vf+",format=yuva420p")+" -c:v libvpx-vp9 -b:v 0 -crf "+qs[i]+" -deadline good -row-mt 1 -auto-alt-ref 0":
                        k==2?"-filter_complex "+Fx.Q("[0:v:0]"+vf+",split[a][b];[a]palettegen=max_colors="+qs[i]+":reserve_transparent=1[p];[b][p]paletteuse=dither=bayer:alpha_threshold=128,format=rgba[out]")+" -map \"[out]\" -c:v apng -plays 0 -f apng":
                        "-map 0:v:0 -vf "+Fx.Q(vf+",format=yuva420p")+" -c:v libwebp_anim -q:v "+qs[i]+" -compression_level 6 -loop 0";
                    c.Log("Sticker attempt "+(i+1)+": "+rate+" fps, quality parameter "+qs[i]+", maximum "+limit+" bytes.");
                    Run(c,"-xerror -protocol_whitelist file -ss "+Fx.F(start)+" -t "+Fx.F(dur)+" -i "+Fx.Q(path)+" "+enc+" -an -sn -dn -frames:v "+frames+" "+Fx.Q(tmp),dur);
                    Need(File.Exists(tmp)&&new FileInfo(tmp).Length>0,"Empty sticker.");
                    long bytes=new FileInfo(tmp).Length;
                    if(bytes<=limit){
                        VerifySticker(tmp,k,side,cap,rate,c.Cancel);
                        c.Log("Verified sticker: "+bytes+" bytes; preset limit "+limit+".");return;
                    }
                    c.Log("Over size limit: "+bytes+" bytes; discarding attempt.");File.Delete(tmp);
                }
                throw new InvalidOperationException("Sticker exceeds the preset size limit at every permitted quality setting. No output retained.");
            });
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
        // Same contact-sheet renderer as the existing evenly spaced tool,
        // with detected scene starts instead of evenly spaced timestamps.
        public static string SceneSheet(TCtx c,string path,List<double> starts)
        {
            path=AdvancedRecovery.RequireLocalResource(path);
            var j=Input(path);int n=Math.Min(starts.Count,100),cols=6,w=320;
            Need(n>0,"No scene starts.");
            int rows=(n+cols-1)/cols,h=Math.Max(2,(int)Math.Round(w*(double)j.Height/j.Width/2)*2);
            long totalW=cols*(w+6L)+6,totalH=rows*(h+6L)+6;
            Need(totalW<=16000&&totalH<=16000&&totalW*totalH<=32000000,"Scene sheet exceeds 32 megapixels.");
            if(starts.Count>n)c.Log("Scene sheet limited to the first 100 scenes.");
            string result=Output(c,Fx.OutPath(path,"scenes",".jpg"),tmp=>{
                using(var b=new Bitmap((int)totalW,(int)totalH,PixelFormat.Format24bppRgb))
                using(var g=Graphics.FromImage(b)){
                    g.Clear(Color.FromArgb(21,22,26));
                    for(int i=0;i<n;i++){
                        Toolkit.CheckCancel(c.Cancel);double time=starts[i];
                        int x=6+i%cols*(w+6),y=6+i/cols*(h+6);
                        using(var f=Frame(c,path,time,0,w))g.DrawImage(f,new Rectangle(x,y,w,h));
                        Caption(g,(i+1).ToString("000")+"  "+Fx.Time(time),new Rectangle(x,y+h-Math.Min(h,24),w,Math.Min(h,24)),16,false);
                        c.Progress((i+1.0)/n);
                    }
                    b.Save(tmp,ImageFormat.Jpeg);
                }
            });
            c.Image(result);return result;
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
        static string Timecode(string path)
        {
            var root=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -select_streams v:0 -show_entries stream_tags=timecode:format_tags=timecode -of json "+Fx.Q(path))) as Dictionary<string,object>;
            if(root==null)return null;
            var containers=new List<object>();
            object value;if(root.TryGetValue("streams",out value)&&value is List<object>)containers.AddRange((List<object>)value);
            if(root.TryGetValue("format",out value))containers.Add(value);
            foreach(var item in containers){
                var d=item as Dictionary<string,object>;
                if(d!=null&&d.TryGetValue("tags",out value)){
                    string tc=MiniJson.Str(value,"timecode");
                    if(!String.IsNullOrEmpty(tc)){
                        Need(System.Text.RegularExpressions.Regex.IsMatch(tc,@"\A[0-9]{2}:[0-9]{2}:[0-9]{2}[:;][0-9]{2}\z"),"Unsupported source timecode.");
                        return tc;
                    }
                }
            }
            return null;
        }
        public static string Proxy(TCtx c,string path)
        {
            path=AdvancedRecovery.RequireLocalResource(Path.GetFullPath(path));
            var j=Input(path);int kind=c.I("kind"),hi=c.I("h");
            Need(kind>=0&&kind<4&&hi>=0&&hi<4,"Invalid proxy preset.");
            int h=new[]{360,540,720,1080}[hi];
            string dir=Path.Combine(Path.GetDirectoryName(path),"Proxy");Directory.CreateDirectory(dir);
            string output=Path.Combine(dir,Path.GetFileNameWithoutExtension(path)+(kind==2?".mp4":".mov"));
            string vf="scale=-2:"+h+":flags=bicubic,setsar=1";
            string tc=Timecode(path);
            if(c.B("tc")){
                Need(j.FpsNum>0&&j.FpsDen>0,"Known frame rate required for timecode.");
                string font=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts),"arial.ttf");
                Need(File.Exists(font),"Arial font not found for timecode.");
                vf+=",drawtext=fontfile='"+Fx.FilterPath(font)+"':timecode='00\\:00\\:00\\:00':rate="+j.FpsNum+"/"+j.FpsDen+":x=(w-tw)/2:y=h-th-10:fontsize=h/22:fontcolor=white:box=1:boxcolor=black@0.5";
            }
            // Existing codec presets, upstream zero-based burn-in and source timecode metadata.
            string enc=new[]{
                "-c:v prores_ks -profile:v 0 -pix_fmt yuv422p10le -c:a pcm_s16le",
                "-c:v dnxhd -profile:v dnxhr_lb -pix_fmt yuv422p -c:a pcm_s16le",
                "-c:v libx264 -preset veryfast -crf 26 -g 12 -pix_fmt yuv420p -c:a aac -b:a 128k -movflags +faststart",
                "-c:v mjpeg -q:v 5 -pix_fmt yuvj422p -c:a pcm_s16le"
            }[kind];
            return Output(c,output,tmp=>{
                Run(c,"-protocol_whitelist file -i "+Fx.Q(path)+" -map 0:v:0 -map 0:a? -sn -dn -vf "+Fx.Q(vf)+" "+enc+" -map_metadata 0 -map_chapters -1 "+(tc==null?"":"-timecode "+Fx.Q(tc)+" ")+Fx.Q(tmp),j.Duration);
                var o=Fx.Info(tmp);Need(o.Probed&&o.HasVideo&&o.Height==h&&o.AudioStreams==j.AudioStreams,"Proxy stream or size mismatch.");
                if(tc!=null)Need(Timecode(tmp)==tc,"Proxy timecode metadata mismatch.");
            },c.B("over"));
        }
    }
}
