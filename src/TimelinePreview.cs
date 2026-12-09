using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    public static class TimelinePreview
    {
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        public static double Rate(Job j){return j.FpsNum>0&&j.FpsDen>0?(double)j.FpsNum/j.FpsDen:25;}
        public static double Position(Job j,double t){
            double fps=Rate(j);
            Need(!Double.IsNaN(t)&&!Double.IsInfinity(t)&&j.Duration>0&&j.Duration<TimeSpan.MaxValue.TotalSeconds,"Invalid timeline position.");
            long last=Math.Max(0,(long)Math.Ceiling(j.Duration*fps-1e-7)-1);
            return Math.Min(last,Math.Max(0,Math.Round(Math.Min(j.Duration,Math.Max(0,t))*fps)))/fps;
        }
        public static string Timecode(string tc,int num,int den,long offset){
            if(String.IsNullOrEmpty(tc)||num<=0||den<=0||offset<0)return null;
            var m=Regex.Match(tc,@"^(\d{2}):(\d{2}):(\d{2})([:;])(\d{2})$");
            if(!m.Success)return null;
            int h=Int32.Parse(m.Groups[1].Value),min=Int32.Parse(m.Groups[2].Value),sec=Int32.Parse(m.Groups[3].Value),f=Int32.Parse(m.Groups[5].Value);
            int nom=(int)Math.Round((double)num/den);
            if(nom<1||nom>99||h>23||min>59||sec>59||f>=nom)return null;
            bool drop=m.Groups[4].Value==";";int d=0;
            if(drop){
                if((long)num*1001==30000L*den)d=2;
                else if((long)num*1001==60000L*den)d=4;
                else return null;
                if(min%10!=0&&sec==0&&f<d)return null;
            }
            long minutes=h*60L+min;
            long frames=((h*3600L+min*60L+sec)*nom+f)-d*(minutes-minutes/10);
            long day=nom*86400L-d*(1440-144);
            frames=(frames+offset%day)%day;
            if(drop){
                long ten=nom*600L-d*9,one=nom*60L-d;
                long blocks=frames/ten,rest=frames%ten;
                frames+=d*9*blocks+(rest>=d?d*((rest-d)/one):0);
            }
            long seconds=frames/nom;
            return String.Format(CultureInfo.InvariantCulture,"{0:00}:{1:00}:{2:00}{3}{4:00}",seconds/3600%24,seconds/60%60,seconds%60,drop?";":":",frames%nom);
        }
        static string Run(string exe,string args,int timeout,Func<bool> cancel){
            Need(!String.IsNullOrEmpty(exe)&&File.Exists(exe),"FFmpeg/ffprobe not available.");
            if(cancel())throw new OperationCanceledException();
            using(var p=Process.Start(new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true})){
                var output=p.StandardOutput.ReadToEndAsync();var error=p.StandardError.ReadToEndAsync();
                var watch=Stopwatch.StartNew();
                try{
                    while(!p.WaitForExit(100)){
                        if(cancel())throw new OperationCanceledException();
                        if(watch.ElapsedMilliseconds>timeout)throw new TimeoutException("Timeline preview timed out.");
                    }
                    if(cancel())throw new OperationCanceledException();
                    Need(output.Wait(5000)&&error.Wait(5000),"Timeline process pipe timeout.");
                    Need(p.ExitCode==0,"Timeline process failed: "+error.Result);
                    return output.Result;
                }finally{try{if(!p.HasExited){p.Kill();p.WaitForExit(5000);}}catch{}}
            }
        }
        static string Local(Job j){return AdvancedRecovery.RequireLocalResource(Path.GetFullPath(j.Path));}
        public static string ReadTimecode(Job j,Func<bool> cancel){
            if(String.IsNullOrEmpty(Runner.FFprobe))return null;
            string output=Run(Runner.FFprobe,"-v error -show_entries format_tags=timecode:stream_tags=timecode -of default=nw=1:nk=1 "+Fx.Q(Local(j)),10000,cancel);
            var tags=output.Split('\n').Select(x=>x.Trim()).Where(x=>Timecode(x,j.FpsNum,j.FpsDen,0)!=null).Distinct().ToArray();
            return tags.Length==1?tags[0]:null;
        }
        static Bitmap ReadBitmap(string file){
            Need(File.Exists(file),"No preview frame produced.");
            using(var img=Image.FromFile(file))return new Bitmap(img);
        }
        static string Temp(){
            string dir=Path.Combine(Path.GetTempPath(),"FFmpegForge-timeline-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);return dir;
        }
        static void Clean(string dir){try{Directory.Delete(dir,true);}catch{}}
        static Bitmap Decode(string file,double at,string dir,Func<bool> cancel){
            string png=Path.Combine(dir,"frame.png");
            Run(Runner.FFmpeg,"-hide_banner -nostdin -n -loglevel error -ss "+Formats.Inv6(at)+" -i "+Fx.Q(file)+" -map 0:v:0 -frames:v 1 -vf "+Fx.Q("scale='min(1600,iw)':-2:flags=bicubic")+" -an -sn -update 1 "+Fx.Q(png),30000,cancel);
            return ReadBitmap(png);
        }
        public static Bitmap SourceFrame(Job j,double at,Func<bool> cancel){
            string source=Local(j),dir=Temp();
            try{return Decode(source,Position(j,at),dir,cancel);}finally{Clean(dir);}
        }
        public static Bitmap ProcessedFrame(Job j,ConvSettings current,double at,Func<bool> cancel){
            Need(current!=null&&current.Format!=null&&current.Format.Kind==MediaKind.Video&&!current.Format.Dynamic,"Frame test requires a curated video output.");
            Need(!current.SmartResume&&current.SeqExport==0&&!current.KeepVideo&&current.VCodec!="copy"&&current.Format.VCodec!="copy"&&!AudioTracks.Active(current),"Frame test requires normal video re-encoding.");
            Need(!current.RtxActive&&!current.DnEnabled&&!current.CaiEnabled&&(current.Seed==null||!current.Seed.Enabled)&&(current.Vision==null||!current.Vision.Enabled)&&current.Deint==0&&!current.OptiEnabled,"Separate processing stages are not supported by the frame test.");
            Need(!j.IsHdr&&!j.Is10Bit&&current.SdrHdr==0,"HDR/10-bit comparison is not color-managed in this timeline; use the studio preview.");
            Need(String.IsNullOrWhiteSpace(current.CustomArgs)&&String.IsNullOrWhiteSpace(current.FilterComplex)&&current.ExtraInputs.Count==0,"Raw commands, complex graphs and extra inputs are not supported in frame test.");
            // Raw filter expressions can have file/network side effects. Admit
            // only simple known pixel filters here; production remains unchanged.
            foreach(var f in current.Filters.Where(x=>x.Enabled&&x.Kind=='V'))
                Need(Regex.IsMatch(f.Expr??"",@"^(hflip|vflip|negate|eq=[0-9a-zA-Z_.:=+\-]+|hue=[0-9a-zA-Z_.:=+\-]+|transpose=[0-9a-zA-Z_]+)$"),"This filter expression is not admitted in timeline preview: "+f.Expr);
            Need(!AudioLabProduction.Active(current)&&!LoudnessProduction.Active(current),"Audio processing requires full-source analysis and is not part of the frame test.");
            string error;var s=AutoPilotProduction.ForJob(j,current,out error);Need(s!=null,error);
            Need(!StabilizationProduction.Active(s)&&!HdrStudioProduction.NeedsScan(j,s),"This repair requires a full-source first pass.");
            Need(!ColorProduction.Active(s)||String.IsNullOrEmpty(s.Grade.OcioConfig)||!s.Grade.OcioOn,"OCIO rendering is not validated for this frame test.");
            string source=Local(j);
            var fingerprint=SourceTrim.Create(j,0,-1);
            double start=Position(j,at),end=Math.Min(j.Duration,start+3/Rate(j));
            s.TrimStart=start;s.TrimEnd=end;s.ACodec="none";s.KeepSubs=false;s.CoverMode=0;s.Normalize=false;s.Overwrite=false;
            s.Filters=s.Filters.Where(x=>x.Kind=='V').ToList();
            string dir=Temp();
            try{
                string video=Path.Combine(dir,"sample."+s.Format.Ext);
                Need(Regex.IsMatch(s.Format.Ext??"",@"^[a-zA-Z0-9]+$"),"Invalid preview container.");
                double expected;
                string args=CommandBuilder.Build(j,s,video,out expected,out error);
                Need(args!=null,error??"No production command for frame test.");
                Run(Runner.FFmpeg,args,120000,cancel);
                Need(fingerprint.Matches(j),"Source changed during frame test.");
                return Decode(video,0,dir,cancel);
            }finally{Clean(dir);}
        }
    }
}
