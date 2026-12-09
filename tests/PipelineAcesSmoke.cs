using System;
using System.IO;
using System.Linq;
using FFmpegForge;
class PipelineAcesSmoke
{
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    static void Reject(Action action,string why){try{action();}catch(InvalidOperationException){return;}throw new Exception("Not refused: "+why);}
    static string Hash(string p,string pix){return Fx.Capture("-loglevel error -i "+Fx.Q(p)+" -map 0:v:0 -c:v rawvideo -threads 1 -pix_fmt "+pix+" -f hash -hash sha256 -").Trim();}
    static string Audio(string p){return Fx.Capture("-loglevel error -i "+Fx.Q(p)+" -map 0:a:0 -c:a pcm_s16le -f hash -hash sha256 -").Trim();}
    static string Esc(string p){return p.Replace("\\","/").Replace(":","\\:");}
    static Pipeline Graph(GradeSettings g,string suffix){
        var p=new Pipeline();var a=p.Add("source",0,0);var n=p.Add("color",0,0,"src","4","grade",g.Serialize());p.Link(a,n);
        var fmts=Formats.All.Where(x=>x.Kind==MediaKind.Video||x.Kind==MediaKind.Audio).ToList();
        var o=p.Add("output",0,0,"format",fmts.FindIndex(x=>x.Ext=="mkv"&&x.VCodec=="ffv1").ToString(),"suffix",suffix,"atrack","17");p.Link(n,o);return p;
    }
    static void Main(string[] args){
        Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");
        string root=args[1],err,idt,odt;int mode=int.Parse(args[2]);
        Directory.CreateDirectory(root);
        Check(ColorGrade.AcesLuts(mode==2,out idt,out odt,out err),"ACES bake: "+err);
        foreach(string pix in new[]{"yuv420p","yuv420p10le"}){
            string src=Path.Combine(root,"ACES Pipeline source "+pix+".mkv"),reference=Path.Combine(root,"ACES independent "+pix+".mkv");
            Check(Fx.Run("-f lavfi -i testsrc2=size=160x144:rate=25:duration=2 -f lavfi -i sine=frequency=440:sample_rate=48000:duration=2 -map 0:v:0 -map 1:a:0 -vf "+Fx.Q("format="+pix+",setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709")+" -c:v ffv1 -pix_fmt "+pix+" -field_order progressive -color_primaries bt709 -color_trc bt709 -colorspace bt709 -color_range tv -c:a pcm_s16le "+Fx.Q(src),2,null,null,()=>false,out err)==0,"Source: "+err);
            var grade=new GradeSettings{Enabled=true,Aces=mode};
            var graph=Graph(grade," (ACES)");var node=graph.Nodes.Single(n=>n.Type=="color");var output=graph.Nodes.Single(n=>n.Type=="output");
            var plans=PipelineExec.Plan(graph,new[]{src},root,Console.WriteLine,()=>false);
            Check(plans.Count==1&&plans[0].DeepFrames==50&&plans[0].DeepPixel==pix&&plans[0].DeepPrimaries=="bt709"&&plans[0].Arguments.Split(new[]{"lut3d="},StringSplitOptions.None).Length==3,"ACES plan");
            PipelineExec.Execute(plans,null,Console.WriteLine,()=>false);
            string chain="scale=in_color_matrix=bt709:in_range=auto,format=gbrp16le,lut3d=file='"+Esc(idt)+"':interp=tetrahedral,lut3d=file='"+Esc(odt)+"':interp=tetrahedral,scale=out_color_matrix=bt709:out_range=tv,format=yuv444p16le,format="+pix;
            Check(Fx.Run("-i "+Fx.Q(src)+" -map 0:v:0 -an -vf "+Fx.Q(chain)+" -c:v ffv1 -pix_fmt "+pix+" "+Fx.Q(reference),2,null,null,()=>false,out err)==0,"Reference: "+err);
            string plain=Hash(plans[0].Destination,pix);
            Check(plain.StartsWith("SHA256=")&&plain==Hash(reference,pix)&&plain!=Hash(src,pix),"ACES independent reference pixel mismatch");
            Check(Audio(src).StartsWith("SHA256=")&&Audio(src)==Audio(plans[0].Destination),"Original audio");
            grade.Wheels[1][0]=0.05;grade.CurveM="0/0 0.5/0.52 1/1";node.P["grade"]=grade.Serialize();output.P["suffix"]=" (ACES grade)";
            var gp=PipelineExec.Plan(graph,new[]{src},root,Console.WriteLine,()=>false);
            string cmd=gp[0].Arguments;Check(cmd.IndexOf("lut3d=")<cmd.IndexOf("lutrgb=")&&cmd.IndexOf("curves=")<cmd.LastIndexOf("lut3d="),"ACES grading order");
            PipelineExec.Execute(gp,null,Console.WriteLine,()=>false);Check(Hash(gp[0].Destination,pix)!=plain,"Creative grade no effect");
            foreach(string codec in pix=="yuv420p"?new[]{"h264","h265","av1"}:new[]{"h265","av1"}){
                output.P["vcodec"]=Formats.VideoCodecs.FindIndex(x=>x.Key==codec).ToString();output.P["suffix"]=" (ACES "+codec+")";
                var ep=PipelineExec.Plan(graph,new[]{src},root,Console.WriteLine,()=>false);PipelineExec.Execute(ep,null,Console.WriteLine,()=>false);
                var j=Fx.Info(ep[0].Destination);Check(j.PixFmt==pix&&ColorProduction.SdrSpace(j)=="709"&&Audio(ep[0].Destination)==Audio(src),"Encoded ACES signal/audio");
            }
            output.P["vcodec"]=Formats.VideoCodecs.FindIndex(x=>x.Key=="ffv1").ToString();output.P["suffix"]=" (invalid ACES)";
            grade.Saturation=1.1;node.P["grade"]=grade.Serialize();Reject(()=>PipelineExec.Plan(graph,new[]{src},root,null,()=>false),"saturation");grade.Saturation=1;
            grade.CmOut="2020sdr";node.P["grade"]=grade.Serialize();Reject(()=>PipelineExec.Plan(graph,new[]{src},root,null,()=>false),"mixed color management");grade.CmOut="auto";
            grade.OcioOn=true;node.P["grade"]=grade.Serialize();Reject(()=>PipelineExec.Plan(graph,new[]{src},root,null,()=>false),"generic OCIO");grade.OcioOn=false;
            if(mode==1&&!ColorTools.OcioReady){grade.Aces=2;node.P["grade"]=grade.Serialize();Reject(()=>PipelineExec.Plan(graph,new[]{src},root,null,()=>false),"missing official runtime");grade.Aces=mode;}
            node.P["grade"]=grade.Serialize();graph.Nodes.Single(n=>n.Type=="source").P["start"]="1";Reject(()=>PipelineExec.Plan(graph,new[]{src},root,null,()=>false),"trim");
        }
        Console.WriteLine("PASS: Pipeline ACES mode "+mode+", native 8/10-bit independent reference hashes, ACEScct grade order, software output signal, original audio and invalid route refusal");
    }
}
