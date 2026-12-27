using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using FFmpegForge;
class ConventionalReframeSmoke{
 static void Need(bool ok,string why){if(!ok)throw new Exception(why);}
 static void Run(string a){string error;Need(Fx.Run(a,1,null,Console.WriteLine,()=>false,out error)==0,error);}
 [STAThread] static void Main(string[] args){
  Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");Directory.CreateDirectory(args[1]);
  string p=Path.Combine(args[1],"Green & red.mkv");
  Run("-f lavfi -i \"color=green:s=160x90:r=10:d=1,drawbox=x=48:y=24:w=64:h=42:c=red:t=fill\" -f lavfi -i sine=frequency=440:sample_rate=48000:duration=1 -c:v ffv1 -pix_fmt yuv420p -field_order progressive -c:a pcm_s16le "+Fx.Q(p));
  var c=new TCtx{Log=Console.WriteLine};
  var vertical=Toolbox.All().Single(x=>x.No=="7").Run(c,p);var v=Fx.Info(vertical);
  Need(v.Width==1080&&v.Height==1920&&v.HasAudio&&v.VideoCodec=="h264","Blur background export dimensions/audio");
  var s=new ChromaKeySettings{Key=Color.FromArgb(0,128,0),Format=2};
  Need(ChromaKeySettings.IsHandoff(s.Chain())&&!ChromaKeySettings.IsHandoff(s.Chain()+",movie=bad"),"Key-only handoff validation");
  foreach(int method in new[]{0,1,2}){
   s.Method=method;using(var b=ChromaKeySettings.Grab(c,p,0,s.Chain(),true)){
    Need(b.GetPixel(8,8).A<32&&b.GetPixel(80,45).A>220,"Alpha pixels, method "+method);
   }
  }
  s.Method=0;string seq=s.Export(c,p);var images=Directory.GetFiles(seq,"*.png").OrderBy(x=>x).ToArray();
  Need(images.Length==10,"PNG sequence count");using(var b=new Bitmap(images[0]))Need(b.GetPixel(8,8).A<32&&b.GetPixel(80,45).A>220,"Export alpha pixels");
  s.Format=0;var mov=s.Export(c,p);Need(Fx.Info(mov).VideoCodec=="prores"&&Fx.Info(mov).PixFmt.StartsWith("yuva"),"ProRes alpha");
  s.Format=1;var webm=s.Export(c,p);Need(Fx.Info(webm).VideoCodec=="vp9"&&Fx.Probe("-show_streams "+Fx.Q(webm)).Contains("alpha_mode=1"),"VP9 alpha");
  s.Format=3;s.Background=2;var mp4=s.Export(c,p);using(var b=ChromaKeySettings.Grab(c,mp4,0,null,false))Need(b.GetPixel(8,8).R>220&&b.GetPixel(8,8).G>220&&b.GetPixel(80,45).R>180,"White background composite");
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  using(var form=new ChromaKeyForm(null,null)){form.Show();Application.DoEvents();form.Close();}
  c.Cancel=()=>true;try{s.Export(c,p);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){}
  Need(!Directory.GetFileSystemEntries(args[1],".forge-*").Any(),"Temporary output leaked");
  Console.WriteLine("PASS: FFmpeg vertical blur, three key methods, PNG/ProRes/VP9 alpha, MP4 background, GUI and cancellation");
 }
}
