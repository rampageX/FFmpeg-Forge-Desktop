using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using FFmpegForge;
class LabResearchSmoke {
 static void Check(bool b,string why){if(!b)throw new Exception(why);}
 static void Run(string args){string e;Check(SmartEncode.Exec(Runner.FFmpeg,"-hide_banner -y -loglevel error "+args,null,()=>false,null,out e)==0,e);}
 static string Q(string s){return "\""+s+"\"";}
 static void Main(string[] a) {
  Runner.FFmpeg=a[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(a[0]),"ffprobe.exe");
  Directory.CreateDirectory(a[1]); Check(LabVmafV1.ToolPath!=null,"Missing native v1 tool");
  foreach(string trc in new[]{"smpte2084","arib-std-b67"}) {
   string f=Path.Combine(a[1],trc+".mkv"),err;
   Run("-f lavfi -i testsrc2=size=320x240:rate=25:duration=2 -vf format=yuv420p10le,setparams=range=limited:color_primaries=bt2020:color_trc="+trc+":colorspace=bt2020nc -c:v ffv1 -color_primaries bt2020 -color_trc "+trc+" -colorspace bt2020nc -color_range tv "+Q(f));
   var job=new Job{Path=f}; Runner.Probe(job);
   Check(job.IsHdr&&LabVmafV1.Validate(job)==null,"HDR metadata "+trc+": "+job.ColorTransfer+" "+job.ColorPrimaries+" "+job.ColorSpace+" "+job.ColorRange+" "+job.PixFmt);
   var s=SmartEncode.SamplesFromSource(job,SmartEncode.PlanWindows(0,job.Duration,3,2),null,Console.WriteLine,()=>false,out err);
   try {
    Check(err==null&&s.Model.StartsWith("hdr_vmaf"),"HDR samples: "+err);
    var pts=new List<double>(); double same=SmartEncode.Score(s,Path.GetFileName(s.Ref),"same",pts,()=>false,out err);
    Check(!Double.IsNaN(same)&&pts.Count==s.Frames,"HDR identical score: "+err);
    var enc=SmartEncode.Measure(s,SmartEncode.Find("h265"),35,0,"mkv",()=>false,out err);
    Check(enc!=null&&enc.Score<same,"HDR encoded score: "+err);
    string map=Path.Combine(s.Dir,"map.png");
    Check(LabDefectMap.Build(s,enc.File,1,map,()=>false,out err)&&new FileInfo(map).Length>100,"HDR map: "+err);
    Console.WriteLine("PASS: "+trc+" native "+s.Model+" identical="+same+" x265="+enc.Score+" HDR defect map");
   } finally {s.Cleanup();}
  }
  string v=Path.Combine(a[1],"vfr.mkv");
  Run("-f lavfi -i testsrc2=size=320x240:rate=25:duration=3 -vf \"settb=1/1000,setpts=N*40+10*(N-2*floor(N/2))\" -fps_mode passthrough -enc_time_base 1/1000 -c:v ffv1 "+Q(v));
  var j=new Job{Path=v};Runner.Probe(j);string error;
  var ss=SmartEncode.SamplesFromSource(j,SmartEncode.PlanWindows(0,j.Duration,3,2),null,Console.WriteLine,()=>false,out error);
  try {
   Check(error==null&&ss.Timeline.Count==ss.Frames,"VFR sample: "+error);
   var original=SmartEncode.ReadTimeline(v);
   Check(SmartEncode.SameTimeline(original,ss.Timeline),"VFR reference PTS differs from original");
   var p=SmartEncode.Measure(ss,SmartEncode.Find("h264"),23,0,"mkv",()=>false,out error);
   Check(p!=null,"VFR encode: "+error);
   Check(SmartEncode.SameTimeline(ss.Timeline,SmartEncode.ReadTimeline(p.File)),"VFR output PTS differs");
   Console.WriteLine("PASS: VFR presentation frames and timestamps preserved");
   var output=new Job{Path=p.File};Runner.Probe(output);
   string report=LabExternalCompare.Evaluate(j,output,0,Console.WriteLine,()=>false);
   Check(report.Contains("matching sample timestamps verified")&&report.Contains("P5:"),"External comparison report");
   Console.WriteLine("PASS: external encoded VFR output measured against original");
   string resized=Path.Combine(a[1],"resized.mkv");Run("-i "+Q(v)+" -vf scale=160:120 -fps_mode passthrough -enc_time_base demux -c:v ffv1 "+Q(resized));
   var smaller=new Job{Path=resized};
   string full=LabExternalCompare.Evaluate(j,smaller,-1,Console.WriteLine,()=>false,true);
   Check(full.Contains("Full file chunks")&&full.Contains("includes resolution loss"),"Full resized external report");
   Console.WriteLine("PASS: full-file external comparison and same-aspect resize");
   bool rejected=false;
   var bad=Path.Combine(a[1],"bad-timing.mkv");
   Run("-i "+Q(v)+" -vf \"settb=1/1000,setpts=N*40\" -fps_mode passthrough -enc_time_base 1/1000 -c:v ffv1 "+Q(bad));
   try {LabExternalCompare.Evaluate(j,new Job{Path=bad},0,Console.WriteLine,()=>false);}
   catch(InvalidOperationException ex){rejected=ex.Message.Contains("timeline")||ex.Message.Contains("timestamps");}
   Check(rejected,"External comparison must reject different timing");
   Console.WriteLine("PASS: external mismatched presentation timeline rejected");
  } finally {ss.Cleanup();}
 }
}
