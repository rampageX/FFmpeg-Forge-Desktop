using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using FFmpegForge;
class SmartEditingSmoke{
 static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
 static void Reject(Action a){try{a();}catch(InvalidOperationException){return;}throw new Exception("Invalid route accepted");}
 static string Hash(string p,string args){return Fx.Capture("-v error -i "+Fx.Q(p)+" "+args+" -f hash -hash sha256 -").Trim();}
 static void Run(string cmd,double d){string err;Check(Fx.Run(cmd,d,null,Console.WriteLine,()=>false,out err)==0,err);}
 static TCtx C(){return new TCtx{Log=Console.WriteLine,V=new Dictionary<string,object>{{"db",-40.0},{"dur",0.8},{"pad",0.2},{"min",1.0},{"thr",5.0},{"scenes",true},{"silence",true},{"titles",true},{"text",true}}};}
 static void Main(string[] args){
  Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");
  string root=args[1],src=Path.Combine(root,"Smart & (source).mkv");Directory.CreateDirectory(root);
  string audio="aevalsrc=if(between(t\\,2\\,4)+gte(t\\,6)\\,0\\,0.25*sin(2*PI*440*t)):s=48000:d=8";
  Run("-f lavfi -i "+Fx.Q("color=white:size=160x120:rate=25:duration=4")+" -f lavfi -i "+Fx.Q("color=black:size=160x120:rate=25:duration=4")+" -f lavfi -i "+Fx.Q(audio)+" -filter_complex "+Fx.Q("[0:v][1:v]concat=n=2:v=1:a=0,setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709[v]")+" -map \"[v]\" -map 2:a -c:v ffv1 -pix_fmt yuv420p -field_order progressive -color_primaries bt709 -color_trc bt709 -colorspace bt709 -color_range tv -c:a pcm_s16le "+Fx.Q(src),8);
  File.WriteAllText(Path.ChangeExtension(src,".srt"),"1\n00:00:00,100 --> 00:00:00,700\n<b>Opening words</b>\n\n2\n00:00:03,100 --> 00:00:03,700\nOne two three four five six seven eight nine\n\n3\n00:00:07,100 --> 00:00:07,800\nEnding words\n",new System.Text.UTF8Encoding(false));
  var chctx=C();var chapter=SmartEditing.Chapters(chctx,src);var chapters=Toolkit.ReadChapters(chapter);
  Check(chapters[0].Title=="Opening words"&&chapters.Any(ch=>ch.Title=="One two three four five six seven…")&&chapters.Any(ch=>ch.Title=="Ending words"),"Subtitle-derived chapter titles");
  Check(chctx.Outputs.Count==1&&File.ReadAllText(chctx.Outputs[0]).Contains("CHAPTER01NAME=Opening words"),"OGM title export");
  var weighted=SmartEditing.ChapterList(12,3,new[]{new KeyValuePair<double,double>(3,5),new KeyValuePair<double,double>(4,90),new KeyValuePair<double,double>(8,20)});
  Check(weighted.Count==3&&weighted[1].Start==4&&weighted[2].Start==8,"Strongest candidates first");
  Check(SmartEditing.ChapterList(10,3,new double[0]).Count==3,"Periodic fallback");
  Check(SmartEditing.SubtitleCues("1\n00:00:01,000 --> 00:00:02,000\n<i>中文标题</i>\n")[0].Title=="中文标题","Unicode subtitle cue");
  Check(chapters.Count>=3&&chapters[0].Start==0&&Math.Abs(chapters.Last().End-8)<0.002&&chapters.Zip(chapters.Skip(1),(left,right)=>Math.Abs(left.End-right.Start)<0.001).All(ok=>ok),"Smart chapter continuity");
  Check(chapters.Any(ch=>Math.Abs(ch.Start-3)<0.01)&&chapters.Any(ch=>Math.Abs(ch.Start-4)<0.01)&&chapters.Any(ch=>Math.Abs(ch.Start-7)<0.01),"Expected silence/scene boundaries");
  Check(Toolkit.ReadChapters(src).Count==0,"Original chapters modified");
  string embedded=Path.Combine(root,"Embedded.mkv");
  Run("-i "+Fx.Q(src)+" -f srt -i "+Fx.Q(Path.ChangeExtension(src,".srt"))+" -map 0 -map 1:s:0 -c copy "+Fx.Q(embedded),8);
  string embout=SmartEditing.Chapters(C(),embedded);
  Check(Toolkit.ReadChapters(embout).Select(ch=>ch.Title).SequenceEqual(chapters.Select(ch=>ch.Title)),"Embedded subtitle chapter titles");
  Check(Fx.Probe("-show_entries stream=codec_type -of csv=p=0 "+Fx.Q(embout)).Contains("subtitle"),"Original subtitle stream not preserved");
  var merged=SmartEditing.ChapterList(10,3,new[]{1.0,3.0,4.0,6.0,8.0,9.0});
  Check(merged.Count==3&&merged.Last().Start==6&&merged.Last().End==10,"Minimum length / trailing merge");
  var ctx=C();var silent=Toolkit.Silences(src,-40,0.8,()=>false,null);
  var p=SmartEditing.Select(new SmartEditing.CutPlan{Fps=25,Count=200,Channels=1},silent,0.2);
  Check(p.Keep.Count==2&&p.Keep[0].Value>=54&&p.Keep[0].Value<=56&&p.Keep[1].Key>=94&&p.Keep[1].Key<=96&&p.Keep[1].Value>=154&&p.Keep[1].Value<=156,"Expected retained boundaries");
  string cut=SmartEditing.CutSilence(ctx,src),reference=Path.Combine(root,"Independent reference.mkv");
  var x=p.Keep[0];var y=p.Keep[1];
  string select="select='between(n,"+x.Key+","+(x.Value-1)+")+between(n,"+y.Key+","+(y.Value-1)+")',setpts=N/(25*TB)";
  string agraph="[0:a]asplit=2[a][b];[a]atrim=start_sample="+x.Key*1920+":end_sample="+x.Value*1920+",asetpts=PTS-STARTPTS[aa];[b]atrim=start_sample="+y.Key*1920+":end_sample="+y.Value*1920+",asetpts=PTS-STARTPTS[bb];[aa][bb]concat=n=2:v=0:a=1[aout]";
  Run("-i "+Fx.Q(src)+" -filter_complex "+Fx.Q(agraph)+" -map 0:v:0 -vf "+Fx.Q(select)+" -map \"[aout]\" -c:v ffv1 -pix_fmt yuv420p -c:a flac "+Fx.Q(reference),p.Kept/25.0);
  string v="-map 0:v:0 -c:v rawvideo -threads 1 -pix_fmt yuv420p",a="-map 0:a:0 -c:a pcm_s16le";
  Check(Hash(cut,v).StartsWith("SHA256=")&&Hash(cut,v)==Hash(reference,v)&&Hash(cut,a)==Hash(reference,a),"Independent kept frame/sample hashes");
  string only=Path.Combine(root,"Audio only.mka");Run("-i "+Fx.Q(src)+" -map 0:a -c copy "+Fx.Q(only),8);
  string acut=SmartEditing.CutSilence(C(),only);Check(File.Exists(acut)&&!Fx.Info(acut).HasVideo&&Fx.Info(acut).Duration<8,"Audio-only cut");
  Reject(()=>SmartEditing.CutSilence(C(),chapter));
  var no=C();no.V["pad"]=5.0;Reject(()=>SmartEditing.CutSilence(no,src));
  Reject(()=>SmartEditing.Select(new SmartEditing.CutPlan{Count=48000,Channels=1},new[]{new KeyValuePair<double,double>(0,1)},0));
  var cancel=C();cancel.Cancel=()=>true;try{SmartEditing.CutSilence(cancel,src);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){}
  // Real longer-than-image-sequence fixture, mostly silent, so cut output
  // remains small. 18025 frames at 25 fps = 721 s.
  string longsrc=Path.Combine(root,"Long CFR source.mkv");
  Run("-f lavfi -i "+Fx.Q("color=gray:size=32x32:rate=25:duration=721")+" -f lavfi -i "+Fx.Q("sine=frequency=440:sample_rate=48000:duration=1")+" -f lavfi -i "+Fx.Q("anullsrc=r=48000:cl=mono:d=720")+" -filter_complex "+Fx.Q("[0:v]setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709[v];[1:a][2:a]concat=n=2:v=0:a=1[a]")+" -map \"[v]\" -map \"[a]\" -c:v ffv1 -pix_fmt yuv420p -field_order progressive -color_primaries bt709 -color_trc bt709 -colorspace bt709 -color_range tv -c:a pcm_s16le "+Fx.Q(longsrc),721);
  string longcut=SmartEditing.CutSilence(C(),longsrc);Check(Fx.Info(longcut).Duration>=1&&Fx.Info(longcut).Duration<1.3,"Long source silence cut");
  Console.WriteLine("PASS: actual 18025-frame source beyond image-sequence limit, streaming CFR validation and matched audio blocks");
  Check(!Directory.GetFiles(root,".forge-*").Any(),"Temporary output leak");
  Check(Toolbox.All().Any(t=>t.Name=="Smart chapters")&&Toolbox.All().Any(t=>t.Name=="Cut silent passages"),"Toolbox registration");
  Console.WriteLine("PASS: actual smart chapter scene/silence boundaries and verified MKV copy; silent video/audio cut independent decoded samples, refusal and cancellation");
 }
}
