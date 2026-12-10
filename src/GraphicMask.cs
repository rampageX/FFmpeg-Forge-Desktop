using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    public sealed class MaskShape
    {
        public int Kind; // rectangle, ellipse, polygon
        public List<PointF> Points=new List<PointF>(); // normalized source coordinates
        public MaskShape Copy(){return new MaskShape{Kind=Kind,Points=new List<PointF>(Points)};}
    }
    public sealed class GraphicMask
    {
        public static readonly string[] Effects={"Blur","Pixelate","Darken","Brighten","Black & white","Solid black","Keep only mask","Warm colour","Cool colour"};
        public List<MaskShape> Shapes=new List<MaskShape>();
        public int Effect,Strength=60,Feather=12,First=0,Last=-1,Encoder=1;
        public bool Invert;
        public GraphicMask Copy(){var m=(GraphicMask)MemberwiseClone();m.Shapes=Shapes.Select(x=>x.Copy()).ToList();return m;}
        static void Need(bool b,string m){if(!b)throw new InvalidOperationException(m);}
        public void Validate(int w,int h,int frames){
            Need(w>=16&&h>=16&&w%2==0&&h%2==0&&w<=7680&&h<=7680&&(long)w*h<=16777216,"Unsupported mask geometry.");
            Need(Shapes!=null&&Shapes.Count>=1&&Shapes.Count<=32,"Draw 1-32 shapes.");
            Need(Effect>=0&&Effect<Effects.Length&&Strength>=0&&Strength<=100&&Feather>=0&&Feather<=80&&Encoder>=0&&Encoder<=1,"Invalid mask effect setting.");
            Need(First>=0&&First<frames&&(Last==-1||Last>First&&Last<=frames),"Invalid half-open frame range.");
            foreach(var s in Shapes){
                Need(s!=null&&s.Kind>=0&&s.Kind<=2&&s.Points!=null&&(s.Kind==2?s.Points.Count>=3&&s.Points.Count<=64:s.Points.Count==2),"Invalid shape.");
                Need(s.Points.All(p=>p.X>=0&&p.X<=1&&p.Y>=0&&p.Y<=1),"Mask points must lie within the image.");
                Need((s.Points.Max(p=>p.X)-s.Points.Min(p=>p.X))*w>=2&&(s.Points.Max(p=>p.Y)-s.Points.Min(p=>p.Y))*h>=2,"Shape is too small.");
                if(s.Kind==2)Need(s.Points.Distinct().Count()>=3,"Polygon needs three distinct points.");
            }
        }
        // The same source-coordinate raster is used by preview and export.
        // One full-range mask per YUV plane, no RGB-to-limited-range conversion.
        public byte[] Raster(int w,int h,Func<bool> cancel){
            Validate(w,h,18000);
            byte[] y=new byte[w*h];
            using(var b=new Bitmap(w,h,PixelFormat.Format24bppRgb)){
                using(var g=Graphics.FromImage(b)){
                    g.Clear(Color.Black);g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.Half;
                    foreach(var s in Shapes){
                        Toolkit.CheckCancel(cancel);
                        var p=s.Points.Select(x=>new PointF(x.X*w,x.Y*h)).ToArray();
                        if(s.Kind==2)g.FillPolygon(Brushes.White,p,FillMode.Winding);
                        else{
                            var r=RectangleF.FromLTRB(Math.Min(p[0].X,p[1].X),Math.Min(p[0].Y,p[1].Y),Math.Max(p[0].X,p[1].X),Math.Max(p[0].Y,p[1].Y));
                            if(s.Kind==0)g.FillRectangle(Brushes.White,r);else g.FillEllipse(Brushes.White,r);
                        }
                    }
                }
                var d=b.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
                try{var row=new byte[w*3];for(int j=0;j<h;j++){Toolkit.CheckCancel(cancel);Marshal.Copy(IntPtr.Add(d.Scan0,j*d.Stride),row,0,row.Length);for(int i=0;i<w;i++)y[j*w+i]=row[i*3];}}
                finally{b.UnlockBits(d);}
            }
            // Three separable box passes approximate Gaussian softness; radius
            // is chosen from upstream feather/2.5 sigma, without temporal work.
            if(Feather>0){
                int radius=Math.Max(1,(int)Math.Round(Feather/2.5));byte[] tmp=new byte[y.Length];
                for(int pass=0;pass<3;pass++){Blur(y,tmp,w,h,radius,true,cancel);Blur(tmp,y,w,h,radius,false,cancel);}
            }
            if(Invert^(Effect==6))for(int i=0;i<y.Length;i++)y[i]=(byte)(255-y[i]);
            byte[] result=new byte[y.Length+y.Length/2];Buffer.BlockCopy(y,0,result,0,y.Length);
            int plane=y.Length/4;
            for(int j=0;j<h/2;j++){
                Toolkit.CheckCancel(cancel);
                for(int i=0;i<w/2;i++){
                    int q=j*2*w+i*2,k=j*(w/2)+i;byte v=(byte)((y[q]+y[q+1]+y[q+w]+y[q+w+1]+2)/4);
                    result[y.Length+k]=v;result[y.Length+plane+k]=v;
                }
            }
            return result;
        }
        static void Blur(byte[] src,byte[] dst,int w,int h,int r,bool horizontal,Func<bool> cancel){
            int lines=horizontal?h:w,n=horizontal?w:h,step=horizontal?1:w,span=r*2+1;
            for(int line=0;line<lines;line++){
                Toolkit.CheckCancel(cancel);int start=horizontal?line*w:line,sum=0;
                for(int k=-r;k<=r;k++)sum+=src[start+Math.Max(0,Math.Min(n-1,k))*step];
                for(int x=0;x<n;x++){
                    dst[start+x*step]=(byte)((sum+span/2)/span);
                    sum+=src[start+Math.Min(n-1,x+r+1)*step]-src[start+Math.Max(0,x-r)*step];
                }
            }
        }
        public string EffectFilter(){
            double a=Strength/100.0;
            if(Effect==0)return "gblur=sigma="+Fx.F(4+a*40);
            if(Effect==1){int p=(int)(6+a*40);return "pixelize=w="+p+":h="+p;}
            if(Effect==2)return "eq=brightness="+Fx.F(-0.6*a);
            if(Effect==3)return "eq=brightness="+Fx.F(0.4*a);
            if(Effect==4)return "hue=s="+Fx.F(1-a);
            if(Effect==5||Effect==6)return "drawbox=c=black:t=fill";
            double sign=Effect==7?1:-1;
            return "colorbalance=rs="+Fx.F(sign*0.3*a)+":bs="+Fx.F(-sign*0.3*a)+":rm="+Fx.F(sign*0.2*a)+":bm="+Fx.F(-sign*0.2*a);
        }
        public sealed class Source {public int W,H,Fps,Frames,Audio;public long Size;public DateTime Stamp;public List<string> Times;}
        static string S(object o,string key){return MiniJson.Str(o,key)??"";}
        static int N(object o,string key){return (int)MiniJson.Num(o,key,0);}
        static List<object> Items(object o,string key){var d=o as Dictionary<string,object>;object v;return d!=null&&d.TryGetValue(key,out v)?v as List<object>??new List<object>():new List<object>();}
        static object Probe(string path){return MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f matroska -show_streams -show_chapters -show_data_hash sha256 -of json "+Fx.Q(path)));}
        const string Tags="setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709";
        public static Source Inspect(string path,Func<bool> cancel){
            Toolkit.CheckCancel(cancel);VerifiedMkv.CheckPath(path);var f=new FileInfo(path);long size=f.Length;var stamp=f.LastWriteTimeUtc;
            var inv=Probe(path);var st=Items(inv,"streams");
            Need(st.Count>=1&&st.Count<=17&&S(st[0],"codec_type")=="video"&&st.Skip(1).All(x=>S(x,"codec_type")=="audio")&&Items(inv,"chapters").Count==0,"One video and up to 16 audio tracks, without chapters or additional streams.");
            var v=st[0];int w=N(v,"width"),h=N(v,"height");
            Need(w>=16&&h>=16&&w%2==0&&h%2==0&&w<=7680&&h<=7680&&(long)w*h<=16777216&&S(v,"pix_fmt")=="yuv420p"&&S(v,"field_order")=="progressive"&&S(v,"sample_aspect_ratio")=="1:1"&&Items(v,"side_data_list").Count==0,"Tagged progressive square-pixel SDR 8-bit MKV only.");
            Need(S(v,"color_range")=="tv"&&S(v,"color_space")=="bt709"&&S(v,"color_primaries")=="bt709"&&S(v,"color_transfer")=="bt709","Explicit limited-range Rec.709 required.");
            var j=Fx.Info(path);Need(j.Probed&&j.FpsDen>0&&j.FpsNum%j.FpsDen==0,"Integer CFR required.");int fps=j.FpsNum/j.FpsDen;
            Need(new[]{24,25,30,50,60}.Contains(fps),"Use 24/25/30/50/60 fps.");
            var times=ProfessionalSequence.Scan("-f matroska -i "+Fx.Q(path),w,h,"yuv420p",true,cancel);
            for(int i=0;i<times.Count;i++)Need(Math.Abs(Fx.D(times[i])-i/(double)fps)<=0.0015,"Zero-based CFR video required.");
            f.Refresh();Need(f.Length==size&&f.LastWriteTimeUtc==stamp,"Source changed during inspection.");
            return new Source{W=w,H=h,Fps=fps,Frames=times.Count,Audio=st.Count-1,Size=size,Stamp=stamp,Times=times};
        }
        static void Run(TCtx c,string args,double duration){string err;int rc=c.Ff("-xerror -protocol_whitelist file "+args,duration,out err);Toolkit.CheckCancel(c.Cancel);Need(rc==0,"Mask processing failed: "+err);}
        static string Graph(GraphicMask m,Source s,int frame){
            int last=m.Last<0?s.Frames:m.Last;
            string trim=frame<0?"":",trim=start_frame="+frame+":end_frame="+(frame+1);
            string on="gte(n,"+m.First+")*lt(n,"+last+")";
            // maskedmerge uses the full-range native planes. Timeline enable
            // bypasses the effect entirely outside the selected frame interval.
            // Maskedmerge operates on sample codes, not colour appearance. Give
            // all three inputs identical full-range negotiation tags without
            // rescaling their samples; restore the original limited tag after.
            string codes="setparams=range=full:color_primaries=bt709:color_trc=bt709:colorspace=bt709";
            return "[0:v:0]split[orig0][fx];[orig0]"+codes+"[orig];[fx]"+m.EffectFilter()+",format=yuv420p,"+Tags+","+codes+"[processed];[1:v:0]"+codes+"[mask];[orig][processed][mask]maskedmerge=enable='"+on+"'"+trim+",setsar=1,"+Tags+"[out]";
        }
        // Upstream hands a persistent local mask and a single-input/output
        // filter chain to the conversion window. Reuse the exact native-plane
        // raster rather than recomputing it as an RGB overlay.
        static string HandoffPath(string id){
            return Path.Combine(AppPaths.DataDir,"masks","mask_"+id+".mkv");
        }
        const string FullCodes="setparams=range=full:color_primaries=bt709:color_trc=bt709:colorspace=bt709";
        static string HandoffChain(string id,string effect,int first,int last){
            string p=HandoffPath(id),l="gm"+id;
            Need(p.IndexOfAny(new[]{'\'','"','\r','\n'})<0,"Mask asset directory contains an unsupported quote or newline.");
            return "split["+l+"o]["+l+"f];["+l+"o]"+FullCodes+"["+l+"a];["+l+"f]"+effect+",format=yuv420p,"+Tags+","+FullCodes+"["+l+"b];movie=filename='"+Fx.FilterPath(p)+"':format_name=matroska:dec_threads=1,"+FullCodes+"["+l+"m];["+l+"a]["+l+"b]["+l+"m]maskedmerge=enable='gte(n,"+first+")*lt(n,"+last+")',setsar=1,"+Tags;
        }
        public static bool IsHandoff(string expression){
            if(String.IsNullOrEmpty(expression)||expression.Length>4096)return false;
            var id=Regex.Match(expression,@"\Asplit\[gm([a-f0-9]{32})o\]");
            var range=Regex.Match(expression,@"maskedmerge=enable='gte\(n,([0-9]{1,5})\)\*lt\(n,([0-9]{1,5})\)'");
            if(!id.Success||!range.Success)return false;
            int first=int.Parse(range.Groups[1].Value,Fx.IC),last=int.Parse(range.Groups[2].Value,Fx.IC);
            if(first<0||last<=first||last>18000)return false;
            string key=id.Groups[1].Value;
            try{
                if(!File.Exists(AdvancedRecovery.RequireLocalResource(HandoffPath(key))))return false;
                for(int mode=0;mode<Effects.Length;mode++)for(int strength=0;strength<=100;strength++){
                    var m=new GraphicMask{Effect=mode,Strength=strength};
                    if(expression==HandoffChain(key,m.EffectFilter(),first,last))return true;
                }
            }catch(InvalidOperationException){}
            return false;
        }
        public static void AddToFilters(string path,Source s,GraphicMask m,IToolHost host,TCtx c){
            Need(host!=null,"Main conversion window is required.");
            Toolkit.CheckCancel(c.Cancel);m.Validate(s.W,s.H,s.Frames);
            var f=new FileInfo(path);Need(f.Exists&&f.Length==s.Size&&f.LastWriteTimeUtc==s.Stamp,"Source changed since loading the mask.");
            string id=Guid.NewGuid().ToString("N"),asset=HandoffPath(id);
            string chain=HandoffChain(id,m.EffectFilter(),m.First,m.Last<0?s.Frames:m.Last);
            string raw=Fx.Temp("mask-alpha",".yuv");
            bool accepted=false;
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(asset));
                File.WriteAllBytes(raw,m.Raster(s.W,s.H,c.Cancel));
                Run(c,"-f rawvideo -pixel_format yuv420p -video_size "+s.W+"x"+s.H+" -framerate "+s.Fps+" -i "+Fx.Q(raw)+" -frames:v 1 -an -c:v ffv1 -pix_fmt yuv420p "+Fx.Q(asset),0);
                Toolkit.CheckCancel(c.Cancel);Need(File.Exists(asset)&&new FileInfo(asset).Length>0,"Mask asset missing.");
                host.AddVideoFilter(chain);accepted=true;
                c.Log("Added to the conversion filters. Static source-coordinate mask; frame range is relative to the conversion input. Keep the mask asset: "+asset);
            }finally{try{File.Delete(raw);}catch{}if(!accepted)try{File.Delete(asset);}catch{}}
        }
        static string Inputs(string path,string mask,Source s){
            return "-copyts -f matroska -noautorotate -i "+Fx.Q(path)+" -f rawvideo -pixel_format yuv420p -video_size "+s.W+"x"+s.H+" -framerate "+s.Fps+" -i "+Fx.Q(mask);
        }
        public static Bitmap Preview(string path,Source s,GraphicMask m,int frame,TCtx c){
            Toolkit.CheckCancel(c.Cancel);Need(frame>=0&&frame<s.Frames,"Preview frame outside source.");
            string png=Fx.Temp("mask-preview",".png"),raw=Fx.Temp("mask-alpha",".yuv");
            try{
                string args;
                if(m==null||m.Shapes.Count==0)args="-f matroska -i "+Fx.Q(path)+" -map 0:v:0 -vf "+Fx.Q("select='eq(n,"+frame+")'")+" -frames:v 1 -c:v png -f image2 "+Fx.Q(png);
                else{m.Validate(s.W,s.H,s.Frames);File.WriteAllBytes(raw,m.Raster(s.W,s.H,c.Cancel));args=Inputs(path,raw,s)+" -filter_complex_threads 1 -filter_complex "+Fx.Q(Graph(m,s,frame))+" -map \"[out]\" -frames:v 1 -c:v png -f image2 "+Fx.Q(png);}
                Run(c,args,0);Need(File.Exists(png),"Preview image missing.");
                var f=new FileInfo(path);Need(f.Length==s.Size&&f.LastWriteTimeUtc==s.Stamp,"Source changed during preview.");
                using(var b=new Bitmap(png))return new Bitmap(b);
            }finally{try{File.Delete(png);}catch{}try{File.Delete(raw);}catch{}}
        }
        sealed class AudioTail {public string Prefix,Last;public int Duration,Count;}
        static AudioTail FingerprintTail(string path,int track,Func<bool> cancel){
            var psi=new ProcessStartInfo(Runner.FFprobe,"-v error -protocol_whitelist file -f matroska -select_streams a:"+track+" -show_packets -show_data_hash sha256 -show_entries packet=stream_index,pts,dts,duration,size,flags,data_hash -of compact=p=0:nk=0 "+Fx.Q(path)){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var sha=SHA256.Create())using(var p=Process.Start(psi)){
                var err=p.StandardError.ReadToEndAsync();string prev=null;int count=0;
                try{
                    for(;;){
                        var task=p.StandardOutput.ReadLineAsync();while(!task.Wait(200))Toolkit.CheckCancel(cancel);
                        Toolkit.CheckCancel(cancel);string line=task.Result;if(line==null)break;
                        Need(line.Contains("data_hash=SHA256:")&&line.Contains("pts=")&&line.Contains("dts="),"Audio fingerprint incomplete.");
                        if(prev!=null){byte[] bytes=Encoding.UTF8.GetBytes(prev+"\n");sha.TransformBlock(bytes,0,bytes.Length,bytes,0);}
                        prev=line;count++;
                    }
                    while(!p.WaitForExit(200))Toolkit.CheckCancel(cancel);
                    Need(p.ExitCode==0&&string.IsNullOrWhiteSpace(err.Result)&&count>0,"Audio packet scan failed.");
                    var m=Regex.Match(prev,@"(?:^|\|)duration=(\d+)(?:\||$)");int duration=0;
                    Need(m.Success&&int.TryParse(m.Groups[1].Value,out duration)&&duration>0,"Final FLAC duration unavailable.");
                    sha.TransformFinalBlock(new byte[0],0,0);
                    return new AudioTail{Prefix=Convert.ToBase64String(sha.Hash),Last=prev.Remove(m.Groups[1].Index,m.Groups[1].Length),Duration=duration,Count=count};
                }finally{if(!p.HasExited)try{p.Kill();p.WaitForExit(5000);}catch{}}
            }
        }
        static void VerifyAudio(string input,string output,List<object> inv,TCtx c){
            var a=VerifiedMkv.PacketHashes(input,c.Cancel);var b=VerifiedMkv.PacketHashes(output,c.Cancel);
            Need(a.Count==inv.Count&&b.Count==a.Count,"Audio packet inventory changed.");
            for(int i=1;i<inv.Count;i++){
                Need(a.ContainsKey(i)&&b.ContainsKey(i),"Audio packet track missing.");
                if(a[i]==b[i])continue;
                // A Matroska remux may round only the final short FLAC block
                // duration differently. No PTS/DTS, payload, flag, preceding
                // duration or decoded sample discrepancy is accepted.
                var st=inv[i];int ch=N(st,"channels");
                Need(S(st,"codec_name")=="flac"&&S(st,"sample_rate")=="48000"&&S(st,"sample_fmt")=="s16"&&S(st,"time_base")=="1/1000"&&(ch==1||ch==2),"Audio packet data or timing changed for track "+i);
                var x=FingerprintTail(input,i-1,c.Cancel);var y=FingerprintTail(output,i-1,c.Cancel);
                Need(x.Count==y.Count&&x.Prefix==y.Prefix&&x.Last==y.Last&&Math.Abs(x.Duration-y.Duration)==1,"Audio packet data or timing changed for track "+i);
                Need(MulticamDelivery.AudioSamples(input,ch,c.Cancel,i-1)==MulticamDelivery.AudioSamples(output,ch,c.Cancel,i-1),"Decoded FLAC sample count changed.");
                c.Log("Track "+i+": final Matroska FLAC duration rounded by 1 ms; all compressed data, timestamps, preceding durations and decoded sample count verified.");
            }
        }
        public static string Export(string path,GraphicMask m,TCtx c){
            var s=Inspect(path,c.Cancel);m.Validate(s.W,s.H,s.Frames);
            var inv=Items(Probe(path),"streams");
            string dest=Fx.OutPath(path,"masked",".mkv"),tmp=Path.Combine(Path.GetDirectoryName(dest),".forge-mask-"+Guid.NewGuid().ToString("N")+".mkv"),raw=Path.ChangeExtension(tmp,".yuv");
            try{
                File.WriteAllBytes(raw,m.Raster(s.W,s.H,c.Cancel));
                Run(c,Inputs(path,raw,s)+" -filter_complex_threads 1 -filter_complex "+Fx.Q(Graph(m,s,-1))+" -map \"[out]\" -map 0:a? -c:a copy "+(m.Encoder==0?"-c:v libx264 -crf 17 -preset medium":"-c:v ffv1")+" -pix_fmt yuv420p -fps_mode passthrough -map_metadata 0 -map_chapters -1 -avoid_negative_ts disabled "+Fx.Q(tmp),s.Frames/(double)s.Fps);
                var o=Inspect(tmp,c.Cancel);Need(o.W==s.W&&o.H==s.H&&o.Fps==s.Fps&&o.Audio==s.Audio&&o.Times.SequenceEqual(s.Times),"Masked output geometry or frame timestamps changed.");
                var st=Items(Probe(tmp),"streams");Need(S(st[0],"codec_name")== (m.Encoder==0?"h264":"ffv1"),"Unexpected output codec.");
                for(int i=1;i<inv.Count;i++)foreach(string key in new[]{"codec_type","codec_name","sample_rate","channels","channel_layout","extradata_hash","time_base"})Need(S(inv[i],key)==S(st[i],key),"Copied audio property changed: "+key);
                VerifyAudio(path,tmp,inv,c);
                var f=new FileInfo(path);Need(f.Length==s.Size&&f.LastWriteTimeUtc==s.Stamp,"Source changed during export.");
                Toolkit.CheckCancel(c.Cancel);File.Move(tmp,dest);c.Progress(1);return dest;
            }finally{try{File.Delete(raw);}catch{}try{File.Delete(tmp);}catch{}}
        }
    }
}
