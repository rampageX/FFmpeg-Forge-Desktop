using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using FFmpegForge;
class MetadataPortSmoke{
 static void Need(bool ok,string why){if(!ok)throw new Exception(why);}
 static void Run(string args){string error;Need(Fx.Run(args,2,null,Console.WriteLine,()=>false,out error)==0,error);}
 static string Hash(string p,string vf=null){return Fx.Capture("-v error -i "+Fx.Q(p)+" -map 0:v:0 "+(vf==null?"":"-vf "+Fx.Q(vf))+" -c:v rawvideo -pix_fmt yuv420p -f hash -hash sha256 -").Trim();}
 [STAThread] static void Main(string[] args){
  Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");Directory.CreateDirectory(args[1]);
  var c=new TCtx{Log=Console.WriteLine};string root=args[1];
  string src=Path.Combine(root,"Source & chapters.mp4");
  Run("-f lavfi -i testsrc2=s=160x96:r=25:d=2 -f lavfi -i sine=sample_rate=48000:d=2 -c:v libx264 -c:a aac -metadata title=Original -metadata:s:a:0 language=eng "+Fx.Q(src));
  var ch=new List<Chapter>{new Chapter{Start=0,End=1,Title="One = # ; \\"},new Chapter{Start=1,End=2,Title="Two"}};
  var parsed=VerifiedMkv.ParseText(VerifiedMkv.ChaptersToFfmetadata(ch,2),2);
  Need(parsed.Count==2&&parsed[0].Title==ch[0].Title&&parsed[1].End==2,"FFmetadata roundtrip");
  string outp=VerifiedMkv.WriteEditorChapters(src,ch,Path.Combine(root,"chapters.mp4"),Console.WriteLine,()=>false);
  Need(Toolkit.ReadChapters(outp).Count==2,"MP4 chapters");
  string tagged=VerifiedMkv.WriteEditorTags(outp,new List<VerifiedMkv.Tag>{new VerifiedMkv.Tag{Key="custom_label",Value="Local test"},new VerifiedMkv.Tag{Stream=1,Key="handler_name",Value="English audio"}},Path.Combine(root,"tags.mp4"),Console.WriteLine,()=>false);
  List<string> streams;var tags=VerifiedMkv.ReadEditorTags(tagged,out streams);
  Need(tags.Any(x=>x.Key=="custom_label"&&x.Value=="Local test")&&tags.Any(x=>x.Key=="handler_name"&&x.Value=="English audio")&&Toolkit.ReadChapters(tagged).Count==2,"MP4 custom/track tags and chapters");
  string removed=VerifiedMkv.WriteEditorChapters(tagged,new List<Chapter>(),Path.Combine(root,"nochapters.mp4"),Console.WriteLine,()=>false);
  Need(Toolkit.ReadChapters(removed).Count==0,"MP4 chapter removal");
  string mkv=Path.Combine(root,"stereo.mkv");
  Run("-f lavfi -i testsrc2=s=320x96:r=25:d=2 -f lavfi -i sine=sample_rate=48000:d=2 -vf setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709 -c:v ffv1 -pix_fmt yuv420p -field_order progressive -color_range tv -colorspace bt709 -color_primaries bt709 -color_trc bt709 -c:a flac "+Fx.Q(mkv));
  c.V["mode"]=11;c.V["enc"]=1;
  string stereo=SpatialVideo.Stereo(c,mkv);var j=Fx.Info(stereo);
  Need(j.Width==160&&j.Height==192&&Hash(mkv,"stereo3d=sbsl:irl,setsar=1")==Hash(stereo),"Interleaved pixels and geometry");
  Need(Fx.Probe("-show_streams "+Fx.Q(stereo)).Contains("stereo_mode=row_interleaved_lr"),"Stereo mode");
  Need(SpatialVideo.IsHandoff("stereo3d=sbsl:irl")&&!SpatialVideo.IsHandoff("stereo3d=sbsl:irl,movie=x"),"Spatial handoff grammar");
  string custom=VerifiedMkv.WriteEditorTags(mkv,new List<VerifiedMkv.Tag>{new VerifiedMkv.Tag{Key="custom_label",Value="Test"}},Path.Combine(root,"custom.mkv"),Console.WriteLine,()=>false);
  Need(VerifiedMkv.ReadEditorTags(custom,out streams).Any(x=>x.Key=="custom_label"&&x.Value=="Test"),"Custom MKV tag");
  var chCtx=new TCtx{Log=Console.WriteLine};chCtx.V["min"]=1.0;chCtx.V["thr"]=10.0;chCtx.V["db"]=-40.0;chCtx.V["dur"]=0.8;chCtx.V["scenes"]=true;chCtx.V["silence"]=false;chCtx.V["titles"]=false;chCtx.V["text"]=true;chCtx.V["write"]=false;
  Need(SmartEditing.Chapters(chCtx,src).EndsWith(".txt"),"Text-only MP4 smart chapters");
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  using(var f=new ChapterEditorForm(outp)){f.Show();Application.DoEvents();f.Close();}
  using(var f=new MetadataEditorForm(tagged)){f.Show();Application.DoEvents();f.Close();}
  Need(!Directory.GetFileSystemEntries(root,".forge-*").Any(),"Temporary outputs leaked");
  Console.WriteLine("PASS: MP4 chapter add/remove and verified packet copy, FFmetadata roundtrip, MKV/MP4 custom metadata, track name, text-only smart chapters, row-interleaved stereo pixels and flag, GUI");
 }
}
