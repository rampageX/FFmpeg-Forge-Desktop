using System;
using System.IO;
using System.Linq;
using FFmpegForge;
class QualityCheckSmoke{
 static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
 static void Run(string args){string err;Check(Fx.Run(args,2,null,Console.WriteLine,()=>false,out err)==0,err);}
 static QualityCheck.Result Measure(string p,Job j,ConvSettings s){
  string err;var result=QualityCheck.Run(p,j,s,()=>false,out err);
  Check(result!=null,"Quality check: "+err);Console.WriteLine(result.Summary);return result;
 }
 static void Main(string[] args){
  Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");Directory.CreateDirectory(args[1]);
  string source=Path.Combine(args[1],"Reference & original.mkv"),same=Path.Combine(args[1],"Lossless copy.mkv"),lossy=Path.Combine(args[1],"Lossy.mp4");
  Run("-f lavfi -i testsrc2=size=320x240:rate=25:duration=2 -c:v ffv1 -pix_fmt yuv420p "+Fx.Q(source));
  Run("-i "+Fx.Q(source)+" -c copy "+Fx.Q(same));
  Run("-i "+Fx.Q(source)+" -c:v libx264 -crf 40 -pix_fmt yuv420p "+Fx.Q(lossy));
  var j=Fx.Info(source);var s=new ConvSettings{Format=Formats.All.First(f=>f.Kind==MediaKind.Video&&f.Ext=="mkv"&&f.VCodec=="ffv1")};
  Check(!s.CheckQuality,"Quality check must default OFF");
  var sameMetrics=Measure(same,j,s);var lossyMetrics=Measure(lossy,j,s);
  Check(sameMetrics.PsnrInf&&Math.Abs(sameMetrics.Ssim-1)<0.0001,"Identical normalized source");
  Check(!lossyMetrics.PsnrInf&&lossyMetrics.Psnr>0&&lossyMetrics.Ssim<1,"Lossy reference scores");
  if(FilterCatalog.Has("libvmaf"))Check(!Double.IsNaN(sameMetrics.Vmaf)&&!Double.IsNaN(lossyMetrics.Vmaf)&&sameMetrics.Vmaf>lossyMetrics.Vmaf,"VMAF reference scores");
  else Check(sameMetrics.Summary.Contains("VMAF unavailable"),"Unavailable VMAF must be explicit");
  var changed=s.Clone();changed.SmartDedup=true;Check(QualityCheck.Skip(j,changed,same)!=null,"VFR dedup comparison must skip");
  changed=s.Clone();changed.Fps=30;Check(QualityCheck.Skip(j,changed,same)!=null,"Changed rate comparison must skip");
  string error;Check(QualityCheck.Run(same,j,s,()=>true,out error)==null&&error=="cancelled"&&File.Exists(same),"Cancelled check must retain output");
  Console.WriteLine("PASS: reference metrics, identical/lossy discrimination, default OFF, incompatible and cancelled check handling");
 }
}
