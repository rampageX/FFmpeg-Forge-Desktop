using System;
using System.IO;
using System.Linq;
using FFmpegForge;
class IntegrationsSmoke {
    static void Check(bool b,string msg){if(!b)throw new Exception(msg);}
    static string Run(string no,string f,params object[] kv){
        var t=Toolbox.All().Single(x=>x.No==no);
        var c=new TCtx{Log=Console.WriteLine};
        foreach(var p in t.P){ if(p.Kind=="choice")c.V[p.Key]=p.DefI;else if(p.Kind=="bool")c.V[p.Key]=p.DefB;else if(p.Kind=="text"||p.Kind=="file")c.V[p.Key]=p.DefS;else c.V[p.Key]=p.Def; }
        for(int i=0;i<kv.Length;i+=2)c.V[(string)kv[i]]=kv[i+1];
        var result=t.Run(c,f);Check(File.Exists(result)||Directory.Exists(result),no+" missing output");return result;
    }
    static void Ff(string a){string e;Check(Fx.Run(a,2,null,Console.WriteLine,()=>false,out e)==0,e);}
    [STAThread] static void Main(string[] a){
        Runner.FFmpeg=a[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(a[0]),"ffprobe.exe");
        string d=a[1],v=Path.Combine(d,"source & video.mkv"),im=Path.Combine(d,"source.jpg");
        Ff("-f lavfi -i testsrc2=size=128x96:rate=25:duration=2 -c:v libx264 -pix_fmt yuv420p "+Fx.Q(v));
        Ff("-f lavfi -i testsrc2=size=128x96:rate=1 -frames:v 1 "+Fx.Q(im));
        Check(Integrations.MediaInfoReady&&Integrations.OiioReady&&Integrations.RawReady,"Media tools missing");
        Check(File.ReadAllText(Run("24",v,"fmt",1)).Contains("track"),"MediaInfo report");
        Run("24",v);
        Check(File.ReadAllText(Run("25",v)).Contains("tracks"),"mkvmerge JSON");
        Run("25",v,"op",1);Run("25",v,"op",2);Run("25",v,"op",3,"title","P07 fixture");
        Check(File.ReadAllText(Run("26",im)).Contains("ImageWidth"),"ExifTool report");
        Run("26",im,"op",1);Run("26",im,"op",2);Run("26",im,"op",3,"src",im);
        Check(File.ReadAllText(Run("28",im)).Contains("128x96"),"OIIO information");
        Run("28",im,"to",2,"bits",2);
        string vpy=Run("27",v);
        File.WriteAllText(vpy,"clip=core.std.BlankClip(width=128,height=96,format=vs.YUV420P8,length=50,fpsnum=25,fpsden=1)\nclip.set_output()\n");
        Run("27",v,"script",vpy,"enc",2);
        Check(Toolbox.All().Single(t=>t.No=="29").P.Count==6,"RAW options");
        Run("29",Path.Combine(d,"fixture.dng"),"wb",1,"out",1);
        Run("29",Path.Combine(d,"fixture.dng"),"wb",1,"out",2);
        Console.WriteLine("PASS: six P07 registrations; MediaInfo, MKVToolNix, ExifTool, OIIO, RAW and VapourSynth live smoke");
    }
}
