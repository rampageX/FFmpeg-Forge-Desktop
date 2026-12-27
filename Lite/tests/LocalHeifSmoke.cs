using System;
using System.IO;
using System.Linq;
using FFmpegForge;
class LocalHeifSmoke {
 static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
 static void Reject(Action a){try{a();}catch(InvalidOperationException){return;}throw new Exception("Invalid HEIC route accepted");}
 static void Main(string[] args){
  Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");
  string root=args[1],source=Path.Combine(root,"HEIC & (input).png"),error;Directory.CreateDirectory(root);
  Check(Fx.Run("-f lavfi -i testsrc2=size=160x144:rate=1 -frames:v 1 -c:v png -pix_fmt rgb24 -f image2 -update 1 "+Fx.Q(source),1,null,null,()=>false,out error)==0,"Source: "+error);
  string quick=LocalQuickConvert.ConvertFile(source,root,"heic",Console.WriteLine,()=>false),resized=Path.Combine(root,"resized.heic");
  LocalHeif.Encode(source,resized,92,96,64,0,1,Console.WriteLine,()=>false);
  Check(File.Exists(quick)&&File.Exists(resized),"HEIC missing");Reject(()=>LocalHeif.Encode(source,resized,92,96,64,0,1,null,()=>false));
  string alpha=Path.Combine(root,"alpha.png");
  Check(Fx.Run("-f lavfi -i "+Fx.Q("color=red@0.5:size=160x144:rate=1,format=rgba")+" -frames:v 1 -c:v png -pix_fmt rgba -f image2 -update 1 "+Fx.Q(alpha),1,null,null,()=>false,out error)==0,"Alpha fixture: "+error);
  Reject(()=>LocalQuickConvert.ConvertFile(alpha,root,"heic",null,()=>false));
  string cancelled=Path.Combine(root,"cancelled.heic");try{LocalHeif.Encode(source,cancelled,90,0,0,0,0,null,()=>true);throw new Exception("Cancellation accepted");}catch(OperationCanceledException){}
  Check(!File.Exists(cancelled)&&!Directory.GetFiles(root,".forge-*").Any(),"temporary leak");
  var job=Fx.Info(source);var settings=new ConvSettings{Format=Formats.All.Single(f=>f.VCodec=="heic")};Check(LocalHeif.Check(job,settings)==null,"Main format preflight");
  settings.Overwrite=true;Check(LocalHeif.Check(job,settings)!=null,"Overwrite accepted");
  Console.WriteLine("PASS: HEIC packaging, resize/rotate, main format preflight and alpha/overwrite/cancel refusal");
 }
}
