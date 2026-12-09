using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using FFmpegForge;
class DuplicateFramesSmoke{
 static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
 static void Run(string a,double d){string e;Check(Fx.Run(a,d,null,Console.WriteLine,()=>false,out e)==0,e);}
 static TCtx C(int mode){return new TCtx{Log=Console.WriteLine,V=new Dictionary<string,object>{{"mode",mode},{"hi",12.0},{"lo",5.0}}};}
 static string Hash(string path,string args){return Fx.Capture("-v error -i "+Fx.Q(path)+" "+args+" -f hash -hash sha256 -").Trim();}
 static void Main(string[] args){
  Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");string root=args[1];Directory.CreateDirectory(root);
  string src=Path.Combine(root,"Duplicates & (source).mkv"),reference=Path.Combine(root,"Reference.mkv");
  string tags="setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709";
  string enc=" -c:v ffv1 -pix_fmt yuv420p -field_order progressive -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709 ";
  Run("-f lavfi -i color=white:size=160x120:rate=25:duration=1 -f lavfi -i color=gray:size=160x120:rate=25:duration=1 -f lavfi -i color=black:size=160x120:rate=25:duration=1 -f lavfi -i sine=frequency=440:sample_rate=48000:duration=3 -filter_complex "+Fx.Q("[0:v][1:v][2:v]concat=n=3:v=1:a=0,"+tags+"[v]")+" -map \"[v]\" -map 3:a "+enc+" -c:a pcm_s16le "+Fx.Q(src),3);
  string vfr=DuplicateFrames.Export(C(0),src),compact=DuplicateFrames.Export(C(1),src);
  Check(Math.Abs(Fx.Info(vfr).Duration-3)<0.002&&Fx.Info(vfr).HasAudio,"VFR duration/audio");
  Check(Math.Abs(Fx.Info(compact).Duration-0.12)<0.002&&!Fx.Info(compact).HasAudio,"Compact duration/no audio");
  string v="-map 0:v:0 -c:v rawvideo -threads 1 -pix_fmt yuv420p",a="-map 0:a:0 -c:a pcm_s16le";
  Run("-i "+Fx.Q(src)+" -map 0:v:0 -an -vf "+Fx.Q("select='eq(n,0)+eq(n,25)+eq(n,50)',setpts=N/(25*TB)") +enc+Fx.Q(reference),0.12);
  Check(Hash(compact,v).StartsWith("SHA256=")&&Hash(compact,v)==Hash(reference,v),"Compact kept-frame hash");
  Check(Hash(src,a).StartsWith("SHA256=")&&Hash(src,a)==Hash(vfr,a),"VFR original audio");
  string vref=Path.Combine(root,"VFR reference.mkv");
  Run("-i "+Fx.Q(src)+" -map 0:v:0 -an -vf "+Fx.Q("select='eq(n,0)+eq(n,25)+eq(n,50)+eq(n,74)'")+" -fps_mode passthrough "+enc+Fx.Q(vref),3);
  Check(Hash(vfr,v)==Hash(vref,v),"VFR retained pixels and final hold");
  var invalid=C(0);invalid.V["lo"]=99.0;try{DuplicateFrames.Export(invalid,src);throw new Exception("Invalid threshold admitted");}catch(InvalidOperationException){}
  var cancel=C(0);cancel.Cancel=()=>true;try{DuplicateFrames.Export(cancel,src);throw new Exception("Cancel ignored");}catch(OperationCanceledException){}
  Check(!Directory.GetFiles(root,".forge-*").Any(),"Temporary output leaked");
  Console.WriteLine("PASS: actual mpdecimate VFR with original audio packets and final hold, compact without audio, independent retained frame hashes, timeline and refusal");
 }
}
