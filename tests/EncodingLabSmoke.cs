using System;
using System.IO;
using System.Linq;
using FFmpegForge;
class EncodingLabSmoke {
 static void Check(bool b,string why){if(!b)throw new Exception(why);}
 static void Main(string[] a){
  Runner.FFmpeg=a[0]; Runner.FFprobe=Path.Combine(Path.GetDirectoryName(a[0]),"ffprobe.exe");
  Directory.CreateDirectory(a[1]); string src=Path.Combine(a[1],"Lab & (source).mkv"),err;
  Check(SmartEncode.Exec(Runner.FFmpeg,"-hide_banner -y -f lavfi -i testsrc2=size=320x240:rate=25:duration=12 -c:v ffv1 -pix_fmt yuv420p \""+src+"\"",null,()=>false,null,out err)==0,err);
  var job=new Job{Path=src}; Runner.Probe(job);
  var windows=SmartEncode.PlanWindows(0,job.Duration,3,2);
  Check(windows.Count==3,"sample windows");
  var s=SmartEncode.SamplesFromSource(job,windows,null,Console.WriteLine,()=>false,out err);
  try {
   Check(err==null&&s.Frames>0&&s.W==320&&s.H==240,"sample: "+err);
   string jitter=Path.Combine(s.Dir,"jitter.mkv");
   // Same decoded images, alternating PTS offsets (no insertion/deletion).
   Check(SmartEncode.Exec(Runner.FFmpeg,"-hide_banner -y -i \""+s.Ref+"\" -vf \"settb=1/1000,setpts=N*40+10*(N-2*floor(N/2))\" -fps_mode passthrough -enc_time_base 1/1000 -c:v ffv1 \""+jitter+"\"",null,()=>false,null,out err)==0,err);
   var exactScores=new System.Collections.Generic.List<double>();
   var jitterScores=new System.Collections.Generic.List<double>();
   double exact=SmartEncode.Score(s,Path.GetFileName(s.Ref),"identical",exactScores,()=>false,out err);
   Check(!Double.IsNaN(exact),"identical score: "+err);
   double shifted=SmartEncode.Score(s,"jitter.mkv","jitter",jitterScores,()=>false,out err);
   Check(!Double.IsNaN(shifted)&&exactScores.Count==s.Frames&&jitterScores.Count==s.Frames,"jitter score: "+err);
   Check(Math.Abs(exact-shifted)<0.001&&exactScores.Zip(jitterScores,(x,y)=>Math.Abs(x-y)).Max()<0.001,"Same-frame score changed with PTS offsets");
   Console.WriteLine("PASS: identical images with alternating PTS offsets compare frame by frame");
   var codec=SmartEncode.Find("h264"); Check(SmartEncode.Usable(codec),"x264 missing");
   var low=SmartEncode.Measure(s,codec,12,0,"mkv",()=>false,out err); Check(low!=null,"low CRF: "+err);
   var high=SmartEncode.Measure(s,codec,40,0,"mkv",()=>false,out err); Check(high!=null,"high CRF: "+err);
   Check(low.Score>high.Score&&low.Kbps>high.Kbps,"quality / size discrimination");
   var result=SmartEncode.Search(s,codec,new SmartSettings{Mode=1,Vmaf=90},0,0,"mkv",Console.WriteLine,()=>false);
   Check(result.Best!=null&&result.Points.Count>=2&&result.PredictedBytes>0,"search: "+result.Error);
   Check(SmartEncode.Pick(new[]{result},new SmartSettings{Mode=1,Vmaf=90})==result,"winner");
   Console.WriteLine("PASS: "+s.Metric+" samples, actual encoding, frame scores, quality search, bitrate prediction");
  } finally {s.Cleanup();}
  var cancelled=SmartEncode.SamplesFromSource(job,windows,null,Console.WriteLine,()=>true,out err);
  try {Check(err!=null&&File.Exists(src),"cancelled analysis");} finally {cancelled.Cleanup();}
 }
}
