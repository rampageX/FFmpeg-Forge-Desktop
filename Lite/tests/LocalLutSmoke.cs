using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Globalization;
using FFmpegForge;
class LocalLutSmoke
{
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    static void Reject(Action a){try{a();}catch(InvalidOperationException){return;}throw new Exception("Unsupported LUT route accepted");}
    static string D(double n){return n.ToString("0.000000",CultureInfo.InvariantCulture);}
    static string Triple(int r,int g,int b,int max){return D(r*0.75/max)+" "+D(g*0.5/max)+" "+D(b*0.25/max);}
    static string Hash(string path,string pix){return Fx.Capture("-loglevel error -i "+Fx.Q(path)+" -map 0:v:0 -c:v rawvideo -threads 1 -pix_fmt "+pix+" -f hash -hash sha256 -").Trim();}
    static string Grade(string src,string root,string lut,string suffix){
        var s=new ConvSettings{Format=Formats.All.First(f=>f.Ext=="mkv"&&f.VCodec=="ffv1"),VCodec="ffv1",Grade=new GradeSettings{Enabled=true,Lut=lut}};
        string o=Path.Combine(root,Path.GetFileNameWithoutExtension(src)+" "+suffix+".mkv"),err;double dur;
        string args=CommandBuilder.Build(Fx.Info(src),s,o,out dur,out err);Check(args!=null,err);
        Check(Runner.Run(Runner.FFmpeg,args,dur,p=>{},Console.WriteLine,()=>false,out err)==0&&File.Exists(o),"Main grade: "+err);return o;
    }
    static string PipelineGrade(string src,string root,string lut,string suffix){
        var graph=new Pipeline();var a=graph.Add("source",0,0);var n=graph.Add("lut",0,0,"file",lut,"mix","100");graph.Link(a,n);
        var f=Formats.All.Where(x=>x.Kind==MediaKind.Video||x.Kind==MediaKind.Audio).ToList();
        var o=graph.Add("output",0,0,"format",f.FindIndex(x=>x.Ext=="mkv"&&x.VCodec=="ffv1").ToString(),"suffix",suffix);graph.Link(n,o);
        var plans=PipelineExec.Plan(graph,new[]{src},root,Console.WriteLine,()=>false);PipelineExec.Execute(plans,null,Console.WriteLine,()=>false);return plans[0].Destination;
    }
    static void Main(string[] args){
        Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");
        string root=args[1];Directory.CreateDirectory(root);
        string cube=Path.Combine(root,"reference.cube"),cube17=Path.Combine(root,"reference17.cube");
        Func<double,double,double,double[]> map=(r,g,b)=>new[]{r*0.75,g*0.5,b*0.25};
        ColorGrade.WriteCube(cube,2,map,"Reference");ColorGrade.WriteCube(cube17,17,map,"Reference 17");
        var dat=new StringBuilder("3DLUTSIZE 2\n");var m3d=new StringBuilder("in 8\nout 1025\nvalues r g b\n");var csp=new StringBuilder("CSPLUTV100\n3D\n2\n0 1\n0 1\n2\n0 1\n0 1\n2\n0 1\n0 1\n2 2 2\n");
        for(int r=0;r<2;r++)for(int g=0;g<2;g++)for(int b=0;b<2;b++){
            dat.Append(Triple(r,g,b,1)).Append('\n');m3d.Append(r*768).Append(' ').Append(g*512).Append(' ').Append(b*256).Append('\n');
        }
        for(int b=0;b<2;b++)for(int g=0;g<2;g++)for(int r=0;r<2;r++)csp.Append(Triple(r,g,b,1)).Append('\n');
        var dl=new StringBuilder("0 256 512 768 1024 1280 1536 1792 2048 2304 2560 2816 3072 3328 3584 3840 4095\n");
        for(int r=0;r<17;r++)for(int g=0;g<17;g++)for(int b=0;b<17;b++)dl.Append(r*192).Append(' ').Append(g*128).Append(' ').Append(b*64).Append('\n');
        string[] exts={"dat","m3d","csp","3dl"},data={dat.ToString(),m3d.ToString(),csp.ToString(),dl.ToString()};
        for(int k=0;k<exts.Length;k++){
            string path=Path.Combine(root,"LUT & (test)."+exts[k]);File.WriteAllText(path,data[k],new UTF8Encoding(false));
            var saved=StudioRecovery.SaveGrade(new GradeSettings{Enabled=true,Lut=path});
            Check(StudioRecovery.LoadGrade(saved).Lut==path,"Grade recovery "+exts[k]);
            File.AppendAllText(path,"\n# changed\n");Reject(()=>StudioRecovery.LoadGrade(saved));File.WriteAllText(path,data[k],new UTF8Encoding(false));
        }
        foreach(string pix in new[]{"yuv420p","yuv420p10le"}){
            string src=Path.Combine(root,"Source "+pix+".mkv"),err;
            Check(Fx.Run("-f lavfi -i testsrc2=size=160x144:rate=25:duration=1 -vf "+Fx.Q("format="+pix+",setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709")+" -c:v ffv1 -pix_fmt "+pix+" -color_primaries bt709 -color_trc bt709 -colorspace bt709 -color_range tv -field_order progressive "+Fx.Q(src),1,null,null,()=>false,out err)==0,"LUT fixture "+err);
            string h=Hash(Grade(src,root,cube,"reference"),pix),h17=Hash(Grade(src,root,cube17,"reference17"),pix);
            Check(h.StartsWith("SHA256=")&&h!=Hash(src,pix)&&h17.StartsWith("SHA256="),"Reference grade did not alter image");
            foreach(string ext in exts){
                string p=Path.Combine(root,"LUT & (test)."+ext),expected=ext=="3dl"?h17:h;
                var a=Grade(src,root,p,ext);var b=PipelineGrade(src,root,p," (pipeline "+ext+")");
                Check(Hash(a,pix)==expected&&Hash(b,pix)==expected,"LUT reference mismatch: "+ext+" "+pix);
                Check(Fx.Info(a).PixFmt==pix&&Fx.Info(b).PixFmt==pix,"LUT depth changed");
            }
        }
        Console.WriteLine("PASS: DAT/Pandora M3D/CineSpace CSP/3DL native 8/10-bit main and Pipeline actual LUT samples match independent cube representations; content-bound recovery and changed-file refusal");
    }
}
