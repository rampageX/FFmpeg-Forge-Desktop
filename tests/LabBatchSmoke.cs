using System;
using System.IO;
using System.Linq;
using FFmpegForge;
class LabBatchSmoke {
 static void Check(bool b,string why){if(!b)throw new Exception(why);}
 static string Q(string s){return "\""+s+"\"";}
 static void Run(string args){string e;Check(SmartEncode.Exec(Runner.FFmpeg,"-hide_banner -loglevel error -y "+args,null,()=>false,null,out e)==0,e);}
 static void Main(string[] a) {
  Runner.FFmpeg=a[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(a[0]),"ffprobe.exe");
  Directory.CreateDirectory(a[1]);string one=Path.Combine(a[1],"Original & highlights.mkv"),two=Path.Combine(a[1],"Other.mkv");
  Run("-f lavfi -i testsrc2=size=320x240:rate=25:duration=2 -vf drawbox=x=100:y=80:w=15:h=15:color=white:t=fill -c:v ffv1 "+Q(one));
  Run("-f lavfi -i testsrc2=size=320x240:rate=25:duration=2 -vf hflip -c:v ffv1 "+Q(two));
  var j=new Job{Path=one};Runner.Probe(j);string err;
  var s=SmartEncode.SamplesFromSource(j,SmartEncode.PlanWindows(0,j.Duration,3,2),null,Console.WriteLine,()=>false,out err);
  try {
   Check(err==null,"sample: "+err);
   var same=LabDetail.Measure(s,s.Ref,()=>false);
   Check(same.TexturePixels>0&&same.HighlightPixels>0&&Math.Abs(same.TextureRatio-100)<0.001&&Math.Abs(same.HighlightRatio-100)<0.001&&same.TextureError==0,"Identical detail proxies");
   string smooth=Path.Combine(s.Dir,"smooth.mkv");Run("-i "+Q(s.Ref)+" -vf gblur=sigma=2 -c:v ffv1 "+Q(smooth));
   var blur=LabDetail.Measure(s,smooth,()=>false);
   Check(blur.TextureRatio<same.TextureRatio&&blur.TextureError>0,"Blurred local texture proxy");
   var nv=new LabTrial{CodecKey="nvav1",Mode="BPP",Value=.04,Tune="uhq",Spatial=1,Temporal=1,AqStrength=8,Lookahead=16,BFrames=2};
   string args=nv.Args(s);
   Check(args.Contains("-tune uhq")&&args.Contains("-spatial-aq 1")&&args.Contains("-rc-lookahead 16")&&args.Contains("-bf 2")&&args.Contains("-b:v 77k"),"NVENC BPP parameter plan: "+args);
   nv.Mode="CBR";nv.Value=300;Check(nv.Args(s).Contains("-rc cbr -b:v 300k -maxrate 300k"),"CBR plan");
   nv.Mode="VBR";Check(nv.Args(s).Contains("-rc vbr -b:v 300k -maxrate 600k"),"VBR plan");
   nv.Mode="QP";nv.Value=28;Check(nv.Args(s).Contains("-rc constqp -qp 28"),"QP plan");
   Console.WriteLine("PASS: local texture identity, blur response, bright peak identity and NVENC argument plans (no GPU execution)");
  }finally{s.Cleanup();}
  Check(LabBenchmark.Order().SequenceEqual(new[]{false,true,true,false,false,true}),"Balanced benchmark order");
  Check(Math.Abs(LabBenchmark.MaxDelta(new[]{10.0,20.0},new[]{10.0,21.0})-1)<1e-9,"Frame delta");
  bool badDelta=false;try{LabBenchmark.MaxDelta(new[]{1.0},new[]{double.NaN});}catch(InvalidDataException){badDelta=true;}Check(badDelta,"Nonfinite benchmark score rejected");
  var diagnostic=new LabDiagnostics("smoke",Path.Combine(a[1],"diagnostics"));
  using(diagnostic){
   Run("-f lavfi -i color=size=16x16:duration=0.1 -f null -");
   diagnostic.Frames("smoke CPU",new[]{10.0,20.0});
   diagnostic.Write("report.html","<html>test</html>");
   File.WriteAllText(Path.Combine(diagnostic.Folder,"not-exported.yuv"),"private media");
  }
  string diagnosticZip=Path.Combine(a[1],"diagnostics.zip");diagnostic.Export(diagnosticZip);
  Check(File.Exists(diagnosticZip)&&File.ReadAllBytes(diagnosticZip).Take(2).SequenceEqual(new byte[]{80,75}),"Diagnostic ZIP signature");
  Check(File.ReadAllText(Path.Combine(diagnostic.Folder,"session.log")).Contains("Exit 0"),"Subprocess exit recorded");
  Check(Directory.GetFiles(diagnostic.Folder,"frames-*.csv").Length==1,"Per-frame diagnostics");
  Check(LabDiagnostics.Current==null,"LAB diagnostic scope ended");
  Console.WriteLine("PASS: benchmark order, score delta and diagnostic ZIP");
  var request=new LabMatrixRequest{Codecs=new[]{"nvh265"},Mode="BPP",Values=new[]{.04,.05},Presets=new[]{3,6},Tunes=new[]{"hq"},Spatial=new[]{0,1},Temporal=new[]{0,1},Aq=new[]{8},Lookahead=new[]{16},BFrames=new[]{2},Grain=new[]{-1},Denoise=new[]{-1}};
  var matrix=LabMatrixPlanner.Build(request,c=>true);
  Check(matrix.Raw==16&&matrix.Invalid==8&&matrix.Trials.Count==8&&matrix.Trials.All(t=>t.Spatial==1&&t.AqStrength==8),"Locked AQ and matrix accounting");
  request.Values=new[]{.04,.04};matrix=LabMatrixPlanner.Build(request,c=>true);
  Check(matrix.Trials.Count==4&&matrix.Duplicates==4,"Exact duplicate elimination");
  matrix=LabMatrixPlanner.Build(request,c=>false);Check(matrix.Invalid==matrix.Raw&&matrix.Trials.Count==0,"Unavailable codec");
  var limits=new LabNvencCapabilities();limits.Observe("Max B-frames 4 exceed 0 / Temporal AQ not supported");
  Check(limits.MaxBFrames==0&&limits.NoTemporalAQ,"Explicit NVENC capability diagnostics");
  Check(!LabNvencCapabilities.IsConfirmedFailure(new LabTrial{BFrames=2,Temporal=1},"Error while opening encoder"),"Generic error must not become hardware rejection");
  request.Values=new[]{.04};request.Presets=new[]{3};request.Spatial=new[]{1};request.Temporal=new[]{0,1};request.Lookahead=new[]{-1,0,16,32};request.BFrames=new[]{-1,0,2,3,4};
  matrix=LabMatrixPlanner.Build(request,c=>true,c=>limits);
  Check(matrix.Raw==40&&matrix.HardwareExcluded==32&&matrix.Invalid==32&&matrix.Duplicates==5&&matrix.Trials.Count==3&&matrix.Trials.All(x=>x.BFrames==0&&x.Temporal==0),"T600-like synthetic capability planning and equivalent defaults");
  request.BFrames=new[]{2};matrix=LabMatrixPlanner.Build(request,c=>true,c=>limits);
  Check(matrix.Trials.Count==0&&matrix.HardwareExcluded==matrix.Raw,"Unsupported locked value is rejected, not rewritten");
  var ambiguous=new LabNvencCapabilities();ambiguous.Observe("Error while opening encoder");
  Check(ambiguous.MaxBFrames<0&&!ambiguous.NoTemporalAQ,"Unknown capability stays unknown");
  Console.WriteLine("PASS: matrix constraints, lock preservation, capability filtering, equivalent defaults and unknown errors");
  var trials=new[]{new LabTrial{CodecKey="h264",Mode="CRF",Value=18,Preset=0},new LabTrial{CodecKey="h264",Mode="CRF",Value=36,Preset=0}};
  var rows=LabBatch.Run(new[]{one,two},trials,3,true,Console.WriteLine,()=>false);
  Check(rows.Count==4&&rows.All(r=>r.Error==null&&r.FrameCount>0&&r.Detail!=null&&r.Estimate>0),"Batch rows: "+string.Join("; ",rows.Select(x=>x.Error??"OK")));
  Check(rows.All(r=>r.Timing!=null&&r.Timing.Encode>0&&r.Timing.Timeline>0&&r.Timing.ScoreTotal>0&&r.Timing.CpuScore>0&&r.Timing.RawDistorted>0&&r.Timing.Detail>0&&r.Timing.TrialTotal>=r.Timing.Encode+r.Timing.ScoreTotal),"Stage timing");
  Check(rows[0].Timing.RawReference>0&&rows[1].Timing.RawReference==0,"Reference raw cache timing");
  Check(rows[0].Score>rows[1].Score&&rows[0].Kbps>rows[1].Kbps,"Quality and bitrate discriminate");
  string customTemp=Path.Combine(a[1],"LAB Temp & custom"),keepRoot=Path.Combine(a[1],"Kept test clips");
  var kept=LabBatch.Run(new[]{one},new[]{trials[0]},3,false,Console.WriteLine,()=>false,new LabBatchRow[0],null,customTemp,true,keepRoot,"smoke-keep");
  Check(kept.Count==1&&kept[0].Error==null&&!string.IsNullOrEmpty(kept[0].OutputPath)&&File.Exists(kept[0].OutputPath),"Retained encoded clip exists: "+kept[0].OutputPath);
  Check(kept[0].OutputPath.StartsWith(keepRoot,StringComparison.OrdinalIgnoreCase),"Retained clip stored outside temporary workspace");
  Check(Directory.Exists(customTemp)&&Directory.GetDirectories(customTemp).Length==0,"Custom LAB temp session cleaned after preserving output");
  Check(LabBatch.Report(kept,1,1).Contains("Open clip")&&LabBatch.Report(kept,1,1).Contains(System.Net.WebUtility.HtmlEncode(new Uri(kept[0].OutputPath).AbsoluteUri)),"HTML report links to retained clip");
  Console.WriteLine("PASS: selectable LAB workspace, retained test clip, workspace cleanup and HTML file link");
  var report=LabBatch.Report(rows,2,2);Check(report.Contains("Pareto")&&report.Contains("Pooled P5")&&report.Contains("Texture energy")&&report.Contains("Performance breakdown")&&report.Contains("CPU helper"),"Batch report");
  var candidates=Enumerable.Range(18,20).Select(q=>new LabTrial{CodecKey="h264",Mode="CRF",Value=q,Preset=0}).ToList();
  var first=LabSearch.Next(candidates,new LabTrial[0],new LabBatchRow[0],8);
  var again=LabSearch.Next(candidates,new LabTrial[0],new LabBatchRow[0],8);
  Check(first.Count==8&&first.Select(t=>t.Identity).Distinct().Count()==8&&first.Select(t=>t.Identity).SequenceEqual(again.Select(t=>t.Identity)),"Deterministic initial search");
  var next=LabSearch.Next(candidates,first,rows,6);
  Check(next.Count==6&&!next.Any(t=>first.Any(x=>x.Identity==t.Identity)),"No repeated search candidates");
  string session=Path.Combine(a[1],"matrix.lab.xml");
  if(File.Exists(session))File.Delete(session);if(Directory.Exists(session+".rows"))Directory.Delete(session+".rows",true);
  var manifest=new LabExperimentManifest{Paths=new[]{one,two}.ToList(),Trials=trials.ToList(),Samples=3,Detail=true,Smart=true,Budget=2};
  var state=LabExperimentState.Open(manifest,session);state.Select(trials);state.Record(rows[0]);
  var reopened=LabExperimentState.Open(manifest,session);
  Check(reopened.Rows.Count==1&&reopened.Manifest.Selected.Count==2&&reopened.Rows[0].Trial.Identity==trials[0].Identity,"Checkpoint round trip");
  var completed=reopened.Run(Console.WriteLine,()=>false);
  Check(completed.Count==4&&completed.All(x=>x.Error==null)&&completed.Select(x=>x.Source+"|"+x.Trial.Identity).Distinct().Count()==4,"Resume skipped cached measurement");
  Check(LabBatch.Report(completed,2,2,20,true).Contains("nondominated among measured candidates only"),"Smart report scope");
  manifest.Budget=1;bool rejected=false;try{LabExperimentState.Open(manifest,session);}catch(InvalidOperationException){rejected=true;}Check(rejected,"Changed settings rejected");
  Console.WriteLine("PASS: deterministic search, no repeated candidates, disk checkpoint/resume and changed-settings guard");
  var grains=new[]{new LabTrial{CodecKey="av1",Mode="CRF",Value=32,Preset=0,Grain=0},new LabTrial{CodecKey="av1",Mode="CRF",Value=32,Preset=0,Grain=8,GrainDenoise=0}};
  var grainRows=LabBatch.Run(new[]{one},grains,3,false,Console.WriteLine,()=>false);
  Check(grainRows.Count==2&&grainRows.All(x=>x.Error==null&&x.FrameCount>0),"SVT grain tests: "+string.Join("; ",grainRows.Select(x=>x.Error??"OK")));
  Console.WriteLine("PASS: real two-source batch, per-frame quality, actual bitrate, Pareto HTML and SVT grain synthesis");
 }
}
