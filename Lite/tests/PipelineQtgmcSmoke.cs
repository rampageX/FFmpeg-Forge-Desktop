using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFmpegForge;

class PipelineQtgmcSmoke
{
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    static void Reject(Action a,string why){try{a();}catch(InvalidOperationException){return;}throw new Exception("Not rejected: "+why);}
    static PNode Output(Pipeline p,PNode n,string suffix){
        var f=Formats.All.Where(x=>x.Kind==MediaKind.Video||x.Kind==MediaKind.Audio).ToList();
        var o=p.Add("output",0,0,"format",f.FindIndex(x=>x.Ext=="mkv"&&x.VCodec=="ffv1").ToString(),"suffix",suffix);p.Link(n,o);return o;
    }
    static List<PipelineOutput> Plan(Pipeline p,string file,string dir){return PipelineExec.Plan(p,new[]{file},dir,Console.WriteLine,()=>false);}
    [STAThread]static void Main(string[] args){
        Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");
        string dir=args[1],src=Path.Combine(dir,"Interlaced source & (test).mkv"),err;
        Check(Qtgmc.Ready,"Pinned QTGMC dependencies unavailable.");
        int rc=Fx.Run("-f lavfi -i "+Fx.Q("testsrc2=size=320x240:rate=50:duration=2,tinterlace=interleave_top,setfield=tff,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709")+" -f lavfi -i sine=frequency=1000:sample_rate=48000:duration=2 -c:v ffv1 -pix_fmt yuv420p -field_order tt -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709 -c:a pcm_s16le "+Fx.Q(src),2,null,Console.WriteLine,()=>false,out err);
        Check(rc==0,"Fixture failed: "+err);
        var p=new Pipeline();var a=p.Add("source",0,0);var bob=p.Add("qtgmc",0,0,"mode","0","order","0");p.Link(a,bob);
        Output(p,bob," (bob)");var flip=p.Add("ffmpeg",0,0,"chain","hflip");p.Link(bob,flip);Output(p,flip," (bob flip)");
        var same=p.Add("qtgmc",0,0,"mode","1","order","1");p.Link(a,same);Output(p,same," (same)");
        var plans=Plan(p,src,dir);
        Check(plans.Count==3&&plans[0].Cache==plans[1].Cache&&plans[0].Cache!=plans[2].Cache&&plans[0].Cache.QtgmcRate==50&&plans[2].Cache.QtgmcRate==25,"Shared QTGMC stages");
        a.P["dur"]="1";Reject(()=>Plan(p,src,dir),"trim");a.P["dur"]="0";
        var hash=Fx.Capture("-loglevel error -i "+Fx.Q(src)+" -map 0:a:0 -c:a pcm_s16le -f hash -hash sha256 -").Trim();
        Check(hash.StartsWith("SHA256="),"Source audio hash");
        var logs=new List<string>();
        PipelineExec.Execute(plans,null,x=>{lock(logs)logs.Add(x);Console.WriteLine(x);},()=>false);
        foreach(var o in plans){
            var j=Fx.Info(o.Destination);
            Check(j.Probed&&j.Width==320&&j.Height==240&&j.FieldOrder=="progressive"&&j.PixFmt=="yuv420p"&&j.FpsNum==o.Cache.QtgmcRate&&j.FpsDen==1&&Math.Abs(j.Duration-2)<0.05,"QTGMC final format");
            Check(Fx.Capture("-loglevel error -i "+Fx.Q(o.Destination)+" -map 0:a:0 -c:a pcm_s16le -f hash -hash sha256 -").Trim()==hash,"QTGMC final audio");
            Check(!File.Exists(o.Cache.Path),"Intermediate leaked");
        }
        Check(logs.Any(x=>x.Contains("Reusing cache node"))&&logs.Any(x=>x.Contains("ForgeQTGMC:")),"Engine did not execute/reuse");
        Check(!Directory.GetFiles(Path.GetDirectoryName(plans[0].Cache.Path),".forge-qtgmc-*").Any(),"QTGMC script/cache leak");
        Console.WriteLine("PASS: actual QTGMC bob and same-rate, shared intermediate, frame timestamps, audio payload and cleanup");
        var source=Fx.Info(src);var stamp=new FileInfo(src);
        var report=new AutoPilotReport{Complete=true,File=src,SourceSize=stamp.Length,SourceWrite=stamp.LastWriteTimeUtc,Interlaced=true,QtgmcRecommended=true,UseQtgmc=true};
        var common=new ConvSettings{Format=Formats.All.First(f=>f.Ext=="mkv"&&f.VCodec=="ffv1"),VCodec="ffv1",ACodec="copy"};
        var reviewed=new RestoreSettings{Enabled=true,AutoDeint=true,Denoise=true};
        var selected=AutoPilotProduction.Create(source,report,reviewed,common,out err);Check(selected!=null,err);
        source.AutoPilotRepair=AutoPilotPlan.ParseRecovery(src,selected.SerializeRecovery());
        var actual=AutoPilotProduction.ForJob(source,common,out err);Check(actual!=null&&actual.Deint==1&&common.Deint==0&&Qtgmc.Wanted(source,actual),err??"Source-bound QTGMC selection");
        var stage=Qtgmc.Build(source,actual,true,out err);Check(stage!=null,err);
        try{
            Directory.CreateDirectory(stage.TempDir);
            Check(Rtx.RunDriver(stage.Plan,pct=>{},Console.WriteLine,()=>false,out err)==0&&File.Exists(stage.Intermediate),"AutoPilot QTGMC stage: "+err);
            var progressive=Fx.Info(stage.Intermediate);var resolved=actual.Clone();AutoPilotProduction.AfterQtgmc(resolved,progressive);
            Check(resolved.Deint==0&&!resolved.Restore.AutoDeint&&actual.Restore.AutoDeint&&resolved.Fps==50&&progressive.ColorSpace=="bt709","QTGMC handoff state");
            string dest=Path.Combine(dir,"AutoPilot QTGMC repaired.mkv");double duration;
            string cmd=CommandBuilder.Build(progressive,resolved,dest,out duration,out err);
            Check(cmd!=null&&cmd.Contains("hqdn3d=")&&!cmd.Contains("bwdif="),err??"Double deinterlacing");
            Check(Runner.Run(Runner.FFmpeg,cmd,duration,pct=>{},Console.WriteLine,()=>false,out err)==0&&File.Exists(dest),err);
            Check(Fx.Probe("-count_frames -select_streams v:0 -show_entries stream=nb_read_frames -of default=nw=1 "+Fx.Q(dest)).Contains("nb_read_frames=100"),"AutoPilot QTGMC frame count");
            Check(Fx.Capture("-loglevel error -i "+Fx.Q(dest)+" -map 0:a:0 -c:a pcm_s16le -f hash -hash sha256 -").Trim()==hash,"AutoPilot QTGMC audio identity");
        }finally{if(Directory.Exists(stage.TempDir))Directory.Delete(stage.TempDir,true);}
        Console.WriteLine("PASS: AutoPilot source-bound QTGMC selection, actual local bob stage and restored final video");
    }
}
