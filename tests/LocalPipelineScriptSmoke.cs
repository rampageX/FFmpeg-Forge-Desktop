using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using FFmpegForge;
class LocalPipelineScriptSmoke
{
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    static void Reject(Action action,string why){try{action();}catch(InvalidOperationException){return;}throw new Exception("Not rejected: "+why);}
    static Pipeline Graph(string kind,string code,string runtime,string suffix){
        var p=new Pipeline();var a=p.Add("source",0,0);var n=p.Add(kind,0,0,"code",code,"runtime",runtime);p.Link(a,n);
        var formats=Formats.All.Where(x=>x.Kind==MediaKind.Video||x.Kind==MediaKind.Audio).ToList();
        var o=p.Add("output",0,0,"format",formats.FindIndex(x=>x.Ext=="mkv"&&x.VCodec=="ffv1").ToString(),"suffix",suffix);p.Link(n,o);return p;
    }
    static List<PipelineOutput> Plan(Pipeline p,string src,string dir,bool trusted){return PipelineExec.Plan(p,new[]{src},dir,Console.WriteLine,()=>false,null,trusted);}
    static string Hash(string path,string arg){return Fx.Capture("-loglevel error -i "+Fx.Q(path)+" "+arg+" -f hash -hash sha256 -").Trim();}
    [STAThread]static void Main(string[] args){
        Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");
        string dir=args[1],python=args[2],src=Path.Combine(dir,"Script source.mkv"),err;
        Check(Fx.Run("-f lavfi -i testsrc2=size=320x240:rate=25:duration=4 -f lavfi -i sine=frequency=1000:sample_rate=48000:duration=4 -vf setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709 -c:v ffv1 -pix_fmt yuv420p -field_order progressive -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709 -c:a pcm_s16le -ac 2 -shortest "+Fx.Q(src),4,null,null,()=>false,out err)==0,"Script fixture: "+err);
        var vs=Graph("vapoursynth","clip=core.std.FlipHorizontal(src)\nclip.set_output(0)\n",Qtgmc.Python," (vs)");
        Reject(()=>Plan(vs,src,dir,false),"script without explicit trust");
        var vp=Plan(vs,src,dir,true);PipelineExec.Execute(vp,null,Console.WriteLine,()=>false);
        string reference=Path.Combine(dir,"Script reference.mkv");
        Check(Fx.Run("-i "+Fx.Q(src)+" -vf hflip -an -c:v ffv1 -pix_fmt yuv420p "+Fx.Q(reference),4,null,null,()=>false,out err)==0,"VS reference: "+err);
        string video="-map 0:v:0 -c:v rawvideo -threads 1 -pix_fmt yuv420p";
        Check(Hash(reference,video).StartsWith("SHA256=")&&Hash(reference,video)==Hash(vp[0].Destination,video),"VapourSynth pixel mismatch");
        var py=Graph("python","def process(frame,t,index,params):\n    return np.full_like(frame, int(params['level']))\n",python," (py)");
        py.Nodes.Single(n=>n.Type=="python").P["params"]="level=128";
        var pp=Plan(py,src,dir,true);PipelineExec.Execute(pp,null,Console.WriteLine,()=>false);
        string rgb=Path.Combine(dir,"Script RGB reference.mkv");
        Check(Fx.Run("-f lavfi -i "+Fx.Q("color=gray:size=320x240:rate=25:duration=4,format=rgb24,lutrgb=r=128:g=128:b=128")+" -vf "+Fx.Q("scale=in_range=pc:out_color_matrix=bt709:out_range=tv,format=yuv420p")+" -an -c:v ffv1 -pix_fmt yuv420p "+Fx.Q(rgb),4,null,null,()=>false,out err)==0,"Python RGB reference: "+err);
        Check(Hash(rgb,video)==Hash(pp[0].Destination,video)&&Hash(src,video)!=Hash(pp[0].Destination,video),"Python RGB reference mismatch");
        foreach(var plan in new[]{vp[0],pp[0]}){
            string audio="-map 0:a:0 -c:a pcm_s16le";
            Check(Hash(src,audio).StartsWith("SHA256=")&&Hash(src,audio)==Hash(plan.Destination,audio),"Script audio samples changed");
            Check(!File.Exists(plan.Cache.Path),"Script intermediate leaked");
        }
        var bad=Graph("python","def process(frame,t,index,params):\n    return frame[:2]\n",python," (bad)");
        var bp=Plan(bad,src,dir,true);Reject(()=>PipelineExec.Execute(bp,null,Console.WriteLine,()=>false),"Bad shape");
        Check(!File.Exists(bp[0].Destination)&&!File.Exists(bp[0].Cache.Path),"Invalid script published/leaked output");
        bad.Nodes.Single(n=>n.Type=="python").P["runtime"]="";
        Reject(()=>Plan(bad,src,dir,true),"Missing independent Python runtime");
        Console.WriteLine("PASS: trusted ordinary local VapourSynth and independent NumPy Python, reference pixels, exact frame timeline, original audio and failure cleanup");
    }
}
