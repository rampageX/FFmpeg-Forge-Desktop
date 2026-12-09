using System;
using System.IO;
using System.Linq;
using FFmpegForge;
class GenericOcioSmoke
{
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    static void Reject(Action a,string why){try{a();}catch(InvalidOperationException){return;}throw new Exception("Not refused: "+why);}
    static string Esc(string p){return p.Replace("\\","/").Replace(":","\\:");}
    static string Hash(string p,string args){return Fx.Capture("-loglevel error -i "+Fx.Q(p)+" "+args+" -f hash -hash sha256 -").Trim();}
    static Pipeline Graph(GradeSettings g,string suffix){
        var p=new Pipeline();var a=p.Add("source",0,0);var n=p.Add("color",0,0,"src","4","grade",g.Serialize());p.Link(a,n);
        var formats=Formats.All.Where(x=>x.Kind==MediaKind.Video||x.Kind==MediaKind.Audio).ToList();
        var o=p.Add("output",0,0,"format",formats.FindIndex(x=>x.Ext=="mkv"&&x.VCodec=="ffv1").ToString(),"suffix",suffix,"atrack","17");p.Link(n,o);return p;
    }
    static ConvSettings Settings(GradeSettings g){return new ConvSettings{Grade=g,VCodec="ffv1",ACodec="flac",Format=Formats.All.First(f=>f.Ext=="mkv"&&f.VCodec=="ffv1")};}
    static string Encode(Job job,GradeSettings g,string dest){
        string err;double dur;var cmd=CommandBuilder.Build(job,Settings(g),dest,out dur,out err);
        Check(cmd!=null,err);Check(Runner.Run(Runner.FFmpeg,cmd,dur,x=>{},Console.WriteLine,()=>false,out err)==0&&File.Exists(dest),err);return dest;
    }
    static void Main(string[] args){
        Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");
        string root=args[1],err,space=ColorProduction.OcioRec709;Directory.CreateDirectory(root);
        var names=ColorTools.List(ColorTools.StudioConfig,out err);Check(names!=null,err);
        foreach(string view in new[]{"ACES 1.0 - SDR Video","Un-tone-mapped"})Check(names.Contains("dv:"+space+"|"+view),"Pinned display view missing: "+view);
        foreach(string pix in new[]{"yuv420p","yuv420p10le"}){
            string src=Path.Combine(root,"OCIO input "+pix+".mkv");
            Check(Fx.Run("-f lavfi -i testsrc2=size=160x144:rate=25:duration=2 -f lavfi -i sine=frequency=440:sample_rate=48000:duration=2 -vf "+Fx.Q("format="+pix+",setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709")+" -c:v ffv1 -pix_fmt "+pix+" -field_order progressive -color_primaries bt709 -color_trc bt709 -colorspace bt709 -color_range tv -c:a pcm_s16le "+Fx.Q(src),2,null,null,()=>false,out err)==0,"Source: "+err);
            var job=Fx.Info(src);string v="-map 0:v:0 -c:v rawvideo -threads 1 -pix_fmt "+pix,a="-map 0:a:0 -c:a pcm_s16le";
            foreach(string view in new[]{"ACES 1.0 - SDR Video","Un-tone-mapped","same-space"}){
                var g=new GradeSettings{Enabled=true,OcioOn=true,OcioConfig=ColorTools.StudioConfig,OcioIn=space};
                if(view=="same-space")g.OcioOut=space;else{g.OcioDisplay=space;g.OcioView=view;}
                string lut=ColorTools.BakeOcio(g.OcioConfig,g.OcioIn,g.OcioOut,g.OcioDisplay,g.OcioView,out err);Check(lut!=null,err);
                string reference=Path.Combine(root,pix+" "+view+" reference.mkv");
                string chain="scale=in_color_matrix=bt709:in_range=auto,format=gbrp16le,lut3d=file='"+Esc(lut)+"':interp=tetrahedral,scale=out_color_matrix=bt709:out_range=tv,format=yuv444p16le,format="+pix;
                Check(Fx.Run("-i "+Fx.Q(src)+" -map 0:v:0 -an -vf "+Fx.Q(chain)+" -c:v ffv1 -pix_fmt "+pix+" "+Fx.Q(reference),2,null,null,()=>false,out err)==0,"Reference: "+err);
                string main=Encode(job,g,Path.Combine(root,pix+" "+view+" main.mkv"));
                var graph=Graph(g," ("+view+")");var plans=PipelineExec.Plan(graph,new[]{src},root,Console.WriteLine,()=>false);
                Check(plans[0].DeepFrames==50&&plans[0].DeepPixel==pix&&plans[0].DeepPrimaries=="bt709","OCIO verified plan");
                PipelineExec.Execute(plans,null,Console.WriteLine,()=>false);
                string h=Hash(reference,v);Check(h.StartsWith("SHA256=")&&Hash(main,v)==h&&Hash(plans[0].Destination,v)==h,"OCIO reference mismatch "+view+" "+pix);
                foreach(string file in new[]{main,plans[0].Destination})Check(Fx.Info(file).PixFmt==pix&&ColorProduction.SdrSpace(Fx.Info(file))=="709"&&Hash(src,a).StartsWith("SHA256=")&&Hash(file,a)==Hash(src,a),"OCIO signal/audio");
                g.Wheels[1][0]=0.05;g.CurveM="0/0 0.5/0.52 1/1";
                string graded=Encode(job,g,Path.Combine(root,pix+" "+view+" graded.mkv"));
                Check(Hash(graded,v)!=h,"OCIO grade no effect");
                var invalid=g.Clone();invalid.OcioConfig=Path.Combine(root,"external.ocio");
                Check(ColorProduction.Check(job,Settings(invalid))!=null,"External config accepted");
                Reject(()=>PipelineExec.Plan(Graph(invalid," (invalid)"),new[]{src},root,null,()=>false),"external config");
                invalid=g.Clone();invalid.OcioIn="ACEScct";Check(ColorProduction.Check(job,Settings(invalid))!=null,"Wrong input accepted");
                invalid=g.Clone();invalid.OcioOut="ACEScg";invalid.OcioDisplay=invalid.OcioView=null;
                Check(ColorProduction.Check(job,Settings(invalid))!=null,"Scene-linear output admitted as Rec.709");
                Reject(()=>PipelineExec.Plan(Graph(invalid," (invalid)"),new[]{src},root,null,()=>false),"scene-linear output");
                invalid=g.Clone();invalid.Aces=2;Check(ColorProduction.Check(job,Settings(invalid))!=null,"Mixed ACES accepted");
            }
        }
        Console.WriteLine("PASS: pinned generic OCIO Rec.709 display/space transforms, native 8/10-bit main/Pipeline reference samples, grade, audio and unsafe signal/config refusal");
    }
}
