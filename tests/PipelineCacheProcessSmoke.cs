using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using FFmpegForge;
class PipelineCacheProcessSmoke
{
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    static void Main(string[] args){
        Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");
        string dir=args[1],mode=args[2],source=Path.Combine(dir,"Persistent source.mkv"),error;
        if(mode=="first")
            Check(Fx.Run("-f lavfi -i testsrc2=size=160x144:rate=25:duration=1 -c:v ffv1 -pix_fmt yuv420p -field_order progressive -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709 "+Fx.Q(source),1,null,null,()=>false,out error)==0,"Persistent fixture: "+error);
        var graph=new Pipeline();var src=graph.Add("source",0,0);var flip=graph.Add("ffmpeg",0,0,"chain","hflip");graph.Link(src,flip);
        var cache=graph.Add("cache",0,0,"reuse","1");graph.Link(flip,cache);
        var formats=Formats.All.Where(f=>f.Kind==MediaKind.Video||f.Kind==MediaKind.Audio).ToList();
        var output=graph.Add("output",0,0,"format",formats.FindIndex(f=>f.Ext=="mkv"&&f.VCodec=="ffv1").ToString(),"suffix"," ("+mode+")");graph.Link(cache,output);
        var logs=new List<string>();var plans=PipelineExec.Plan(graph,new[]{source},dir,Console.WriteLine,()=>false);
        PipelineExec.Execute(plans,null,x=>{lock(logs)logs.Add(x);Console.WriteLine(x);},()=>false);
        if(mode=="first")Check(logs.Any(x=>x.Contains("cache miss"))&&logs.Any(x=>x.Contains("cache saved")),"Initial cache miss/save");
        else {
            Check(logs.Any(x=>x.Contains("cache hit")),"Cache was not reused after process exit");
            string h="-map 0:v:0 -c:v rawvideo -threads 1 -f hash -hash sha256 -";
            string first=Fx.Capture("-loglevel error -i "+Fx.Q(Path.Combine(dir,"Persistent source (first).mkv"))+" "+h).Trim();
            Check(first.StartsWith("SHA256=")&&first==Fx.Capture("-loglevel error -i "+Fx.Q(plans[0].Destination)+" "+h).Trim(),"Cross-process decoded pixels");
            Console.WriteLine("PASS: independent process persistent cache lease restore and decoded pixel equality");
        }
    }
}
