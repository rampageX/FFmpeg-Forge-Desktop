using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using FFmpegForge;
class ScenePortSmoke {
 static void Need(bool ok,string why){if(!ok)throw new Exception(why);}
 static TCtx C(int mode){var c=new TCtx{Log=Console.WriteLine};c.V["thr"]=10.0;c.V["gap"]=0.5;c.V["mode"]=mode;c.V["sheet"]=true;return c;}
 static string[] Packets(string p,string sel){return Fx.Probe("-select_streams "+sel+" -show_packets -show_entries packet=data_hash -show_data_hash sha256 -of default=nw=1:nk=1 "+Fx.Q(p)).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Where(x=>x.StartsWith("SHA256:")).ToArray();}
 static void Run(string args){string err;Need(Fx.Run(args,4,null,Console.WriteLine,()=>false,out err)==0,err);}
 static void Main(string[] args){
  Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");Directory.CreateDirectory(args[1]);
  string input=Path.Combine(args[1],"Source & (scenes).mkv");
  Run("-f lavfi -i color=white:size=160x120:rate=25:duration=2 -f lavfi -i color=gray:size=160x120:rate=25:duration=2 -f lavfi -i sine=frequency=440:sample_rate=48000:duration=4 -filter_complex \"[0:v][1:v]concat=n=2:v=1:a=0[v]\" -map \"[v]\" -map 2:a -c:v libx264 -pix_fmt yuv420p -g 75 -keyint_min 75 -sc_threshold 0 -bf 0 -field_order progressive -c:a pcm_s16le "+Fx.Q(input));
  var c=C(0);var csv=Toolbox.All().Single(x=>x.No=="2").Run(c,input);
  Need(File.Exists(csv)&&File.ReadAllLines(csv).Length==3,"Scene CSV");
  var jpg=c.Outputs.Single(x=>x.EndsWith(".jpg"));Need(c.Outputs.Any(x=>x.EndsWith(".edl")&&File.Exists(x)),"Verified EDL output");
  using(var b=new Bitmap(jpg)){Need(b.Width==1962&&b.Height==252,"Scene contact sheet size");Need(b.GetPixel(100,100).R>b.GetPixel(430,100).R+30,"Distinct first frames");}
  c=C(0);SceneDelivery.SplitByMode(c,input);Need(c.Outputs.Count==2,"Copy segment count");
  foreach(var sel in new[]{"v:0","a:0"}){
   var original=Packets(input,sel);var split=c.Outputs.SelectMany(x=>Packets(x,sel)).ToArray();
   Need(original.Length>0&&original.SequenceEqual(split),"Copied packet payloads/order: "+sel);
  }
  Need(Math.Abs(Fx.Info(c.Outputs[0]).Duration-3)<0.07,"Copy split should land at next keyframe (3 s)");
  c=C(1);SceneDelivery.SplitByMode(c,input);Need(c.Outputs.Count==2,"H.264 segment count");
  Need(c.Outputs.All(x=>Fx.Info(x).VideoCodec=="h264"&&Math.Abs(Fx.Info(x).Duration-2)<0.12),"H.264 scene boundary");
  c=C(2);SceneDelivery.SplitByMode(c,input);Need(c.Outputs.Count==2&&c.Outputs.All(x=>Fx.Info(x).VideoCodec=="ffv1"),"Existing FFV1 route");
  c=C(0);c.Cancel=()=>true;try{SceneDelivery.SplitByMode(c,input);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){}
  Need(!Directory.GetFileSystemEntries(args[1],".forge-*").Any(),"Temporary output leaked");
  Console.WriteLine("PASS: scene CSV/EDL/contact sheet, keyframe stream-copy packet equality, H.264 scene boundaries, retained FFV1 route and cancellation");
 }
}
