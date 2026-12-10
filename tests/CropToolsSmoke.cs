using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using FFmpegForge;
class CropToolsSmoke{
 sealed class Host:IToolHost{
  public List<string> Filters=new List<string>();
  public void AddFiles(IEnumerable<string> files){}
  public void AddVideoFilter(string expr){Filters.Add(expr);}
  public List<string> QueueFiles(){return new List<string>();}
 }
 static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
 static void Run(string a,double d){string e;Check(Fx.Run(a,d,null,Console.WriteLine,()=>false,out e)==0,e);}
 static TCtx C(int action){return new TCtx{Log=Console.WriteLine,V=new Dictionary<string,object>{{"action",action}}};}
 static string Hash(string p,string args){return Fx.Capture("-v error -i "+Fx.Q(p)+" "+args+" -f hash -hash sha256 -").Trim();}
 static void Main(string[] args){
  Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");string root=args[1];Directory.CreateDirectory(root);
  string src=Path.Combine(root,"Variable black bars & (source).mkv"),reference=Path.Combine(root,"Independent crop.mkv");
  string tags="setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709";
  string enc=" -c:v ffv1 -pix_fmt yuv420p -field_order progressive -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709 ";
  Run("-f lavfi -i color=white:size=160x80:rate=25:duration=1 -f lavfi -i color=gray:size=160x100:rate=25:duration=1 -f lavfi -i sine=frequency=440:sample_rate=48000:duration=2 -f lavfi -i sine=frequency=880:sample_rate=48000:duration=2 -filter_complex "+Fx.Q("[0:v]pad=160:120:0:20:black[a];[1:v]pad=160:120:0:10:black[b];[a][b]concat=n=2:v=1:a=0,"+tags+"[v]")+" -map \"[v]\" -map 2:a -map 3:a "+enc+" -c:a flac -metadata:s:a:0 language=eng -metadata:s:a:1 language=jpn -disposition:a:0 0 -disposition:a:1 default "+Fx.Q(src),2);
  var m=CropTools.Measure(src,"matroska",160,120,50,()=>false,null);
  Check(m.Expression=="crop=160:100:0:10"&&m.Frames==50,"Full-frame union crop "+m.Expression);
  Check(CropTools.Export(C(0),src)==null,"Measure-only unexpectedly exported");
  var host=new Host();var apply=C(2);apply.Host=host;apply.Files.Add(src);
  Check(CropTools.Export(apply,src)==null&&host.Filters.SequenceEqual(new[]{m.Expression}),"Crop handoff must add one measured filter, no export");
  apply.Files.Add(src);try{CropTools.Export(apply,src);throw new Exception("Multiple sources admitted for global filter");}catch(InvalidOperationException){}
  Check(host.Filters.Count==1,"Rejected handoff altered filter list");
  // P02 main route: independent per-file preparation and actual VFR encode.
  var fmt=Formats.All.First(f=>f.Ext=="mkv"&&f.VCodec=="ffv1");
  var shared=new ConvSettings{Format=fmt,VCodec="ffv1",ACodec="copy",SmartCrop=true,SmartDedup=true,KeepSubs=true};
  var job=Fx.Info(src);
  var prepared=SmartProcessing.Prepare(job,shared,()=>false);
  Check(prepared!=shared&&prepared.SmartCropExpression==m.Expression&&shared.SmartCropExpression==null&&!shared.SmartPrepared,"Per-file crop must not mutate queue settings");
  string mainOut=Path.Combine(root,"Main smart VFR.mkv"),error;double expected;
  string command=CommandBuilder.Build(job,prepared,mainOut,out expected,out error);
  Check(command!=null&&command.Contains("mpdecimate=hi=768:lo=320:frac=0.33,crop=160:100:0:10")&&command.Contains("-fps_mode vfr"),"Main smart command: "+error);
  string runError;Check(Runner.Run(Runner.FFmpeg,command,expected,p=>{},Console.WriteLine,()=>false,out runError)==0,runError);
  Check(Fx.Info(mainOut).Height==100&&Math.Abs(Fx.Info(mainOut).Duration-2)<0.01,"Main crop/VFR geometry and audio duration");
  string pts=Fx.Probe("-v error -select_streams v:0 -show_entries frame=best_effort_timestamp_time -of csv=p=0 "+Fx.Q(mainOut)).Trim();
  var timestamps=pts.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
  Check(timestamps.Length==2&&Math.Abs(double.Parse(timestamps[1],System.Globalization.CultureInfo.InvariantCulture)-1)<0.01,"Dedup must retain original timestamps: "+pts);
  for(int i=0;i<2;i++){string aa="-map 0:a:"+i+" -c:a pcm_s16le";Check(Hash(src,aa)==Hash(mainOut,aa),"Main VFR audio samples "+i);}
  var fixedRate=shared.Clone();fixedRate.Fps=25;Check(SmartProcessing.Check(job,fixedRate,false)!=null,"Fixed frame rate must not silently undo dedup");
  string output=CropTools.Export(C(1),src);
  Check(Fx.Info(output).Width==160&&Fx.Info(output).Height==100&&Math.Abs(Fx.Info(output).Duration-2)<0.002,"Crop output geometry/timing");
  Run("-i "+Fx.Q(src)+" -map 0:v:0 -an -vf crop=160:100:0:10"+enc+Fx.Q(reference),2);
  string v="-map 0:v:0 -c:v rawvideo -threads 1 -pix_fmt yuv420p";
  Check(Hash(output,v).StartsWith("SHA256=")&&Hash(output,v)==Hash(reference,v),"Independent crop pixel hash");
  for(int i=0;i<2;i++){string a="-map 0:a:"+i+" -c:a pcm_s16le";Check(Hash(src,a).StartsWith("SHA256=")&&Hash(output,a)==Hash(src,a),"Audio samples "+i);}
  string full=Path.Combine(root,"Full frame.mkv");
  Run("-f lavfi -i color=white:size=160x120:rate=25:duration=1 -vf "+Fx.Q(tags)+enc+Fx.Q(full),1);
  Check(CropTools.Export(C(1),full)==null,"No-border source should not export");
  var next=SmartProcessing.Prepare(Fx.Info(full),shared,()=>false);Check(next.SmartCropExpression==null&&prepared.SmartCropExpression==m.Expression,"Next source must not inherit previous crop");
  apply.Files.Clear();apply.Files.Add(full);Check(CropTools.Export(apply,full)==null&&host.Filters.Count==1,"No-border handoff must not add a filter");
  string black=Path.Combine(root,"All black.mkv");Run("-f lavfi -i color=black:size=160x120:rate=25:duration=1 -vf "+Fx.Q(tags)+enc+Fx.Q(black),1);
  try{CropTools.Export(C(1),black);throw new Exception("Indeterminate black source admitted");}catch(InvalidOperationException){}
  var cancel=C(1);cancel.Cancel=()=>true;try{CropTools.Export(cancel,src);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){}
  Check(!Directory.GetFiles(root,".forge-*").Any(),"Crop temporary output leaked");
  Console.WriteLine("PASS: actual full-frame union black-bar crop, independent cropped pixels, copied audio packets and track metadata, no-border/black/refusal/cancellation");
 }
}
