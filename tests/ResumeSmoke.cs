using System;
using System.IO;
using System.Linq;
using FFmpegForge;
public static class ResumeSmoke
{
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static void Reject(Action a){try{a();throw new Exception("Unexpected success");}catch(InvalidOperationException){}}
    static TCtx C(){return new TCtx{Log=Console.WriteLine};}
    static string Hash(string f){return Fx.Capture("-v error -i "+Fx.Q(f)+" -map 0:v:0 -c:v rawvideo -f hash -hash sha256 -").Trim();}
    [STAThread] public static void Main(string[] a){
        Runner.SetFFmpeg(a[0]);string dir=a[1];Directory.CreateDirectory(dir);
        string src=Path.Combine(dir,"source.mkv"),output=Path.Combine(dir,"output.mkv"),root=Path.Combine(dir,"resume");
        Fx.Capture("-f lavfi -i testsrc2=s=160x96:r=25:d=3.4 -vf setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709 -c:v ffv1 -pix_fmt yuv420p "+Fx.Q(src));
        Check(Toolbox.All().Any(t=>t.No=="40"&&t.Run!=null),"Toolbox entry");
        bool cancel=false;var c=C();c.Cancel=()=>cancel;c.Progress=p=>{if(p>0)cancel=true;};
        try{ResumeEncoding.Encode(c,src,output,root,0,1);throw new Exception("Cancel ignored");}catch(OperationCanceledException){}
        Check(!File.Exists(output),"Partial output published");
        var saved=ResumeEncoding.States(root).Single();Check(saved.Source==src&&saved.Output==output&&saved.Segments==1&&!saved.Active,"Saved state listing");
        using(var form=new ResumeStateForm(root)){form.Show();System.Windows.Forms.Application.DoEvents();form.Close();}
        Check(Toolbox.All().Any(t=>t.No=="40b"&&t.Open!=null),"State manager entry");
        var mark=Directory.GetFiles(root,"*.sha256",SearchOption.AllDirectories).Single();
        var seg=mark.Substring(0,mark.Length-7);var stamp=File.GetLastWriteTimeUtc(seg);
        var resumed=C();bool reused=false;resumed.Log=s=>{Console.WriteLine(s);if(s.Contains("Reused verified segment")){reused=true;Check(File.GetLastWriteTimeUtc(seg)==stamp,"Checkpoint rewritten");Check(ResumeEncoding.States(root).Single().Active,"Active state not reported");try{ResumeEncoding.DeleteState(root,saved.Key);throw new Exception("Active delete allowed");}catch(IOException){}Check(File.Exists(seg),"Active segment deleted");}};
        ResumeEncoding.Encode(resumed,src,output,root,0,1);
        Check(reused&&Hash(src)==Hash(output),"Lossless resume pixels or reuse failed");
        Check(!Directory.GetFiles(root,"*.mkv",SearchOption.AllDirectories).Any(),"Checkpoint media leaked");
        Reject(()=>ResumeEncoding.Encode(C(),src,output,root,0,1));
        string lossy=Path.Combine(dir,"lossy.mkv");ResumeEncoding.Encode(C(),src,lossy,root,1,1);Check(File.Exists(lossy),"x264 output");
        string bad=Path.Combine(dir,"bad.mkv");cancel=false;
        try{ResumeEncoding.Encode(c,src,bad,root,0,1);throw new Exception("Cancel ignored");}catch(OperationCanceledException){}
        mark=Directory.GetFiles(root,"*.sha256",SearchOption.AllDirectories).Single();
        File.WriteAllText(mark,new string('0',64)+"\n");
        Reject(()=>ResumeEncoding.Encode(C(),src,bad,root,0,1));Check(!File.Exists(bad),"Corrupt checkpoint published");
        var badState=ResumeEncoding.States(root).Single();string stateDir=Path.Combine(root,badState.Key);
        string unexpected=Path.Combine(stateDir,"unrelated.txt");File.WriteAllText(unexpected,"keep");Reject(()=>ResumeEncoding.DeleteState(root,badState.Key));Check(File.Exists(unexpected)&&File.Exists(mark),"Unsafe delete was partial");File.Delete(unexpected);
        Reject(()=>ResumeEncoding.DeleteState(root,".."));ResumeEncoding.DeleteState(root,badState.Key);Check(!Directory.Exists(stateDir)&&File.Exists(src)&&File.Exists(output),"State deletion damaged source/output");
        Check(!ResumeEncoding.States(root).Any(),"Deleted state still listed");
        string audio=Path.Combine(dir,"audio.mkv");
        Fx.Capture("-i "+Fx.Q(src)+" -f lavfi -i sine=frequency=440:duration=3.4 -map 0:v -map 1:a -c:v copy -c:a pcm_s16le "+Fx.Q(audio));
        Reject(()=>ResumeEncoding.Encode(C(),audio,Path.Combine(dir,"audio-out.mkv"),root,0,1));
        var job=Fx.Info(src);
        var cfg=new ConvSettings{SmartResume=true,Format=Formats.All.First(f=>f.Kind==MediaKind.Video&&f.Ext=="mkv"&&f.VCodec=="h264"),VCodec="h264",QualityIdx=0,PresetIdx=0};
        Check(ResumeEncoding.QueueVideoArgs(job,cfg).Contains("-preset ultrafast -crf 17"),"Queue preset/CRF not retained");
        cfg.VBitrate=500;Check(ResumeEncoding.QueueVideoArgs(job,cfg).Contains("-b:v 500k -maxrate 750k -bufsize 1000k"),"Queue bitrate not retained");
        cfg.VBitrate=0;
        string queue=Path.Combine(dir,"queue.mkv");cancel=false;
        try{ResumeEncoding.EncodeQueue(c,job,cfg,queue,root,1);throw new Exception("Cancel ignored");}catch(OperationCanceledException){}
        var oldState=ResumeEncoding.States(root).Single();
        cfg.QualityIdx=2;cancel=false;
        try{ResumeEncoding.EncodeQueue(c,job,cfg,queue,root,1);throw new Exception("Cancel ignored");}catch(OperationCanceledException){}
        Check(ResumeEncoding.States(root).Count==2,"Changed quality reused old checkpoint");
        cfg.QualityIdx=0;bool queueReuse=false;var qc=C();qc.Log=s=>{if(s.Contains("Reused verified segment"))queueReuse=true;};
        ResumeEncoding.EncodeQueue(qc,job,cfg,queue,root,1);Check(queueReuse&&File.Exists(queue),"Queue resume failed");
        var refusal=cfg.Clone();refusal.VCodec="nvh264";Reject(()=>ResumeEncoding.QueueVideoArgs(job,refusal));
        refusal=cfg.Clone();refusal.CustomArgs="-vf null";Reject(()=>ResumeEncoding.QueueVideoArgs(job,refusal));
        refusal=cfg.Clone();refusal.Overwrite=true;Reject(()=>ResumeEncoding.QueueVideoArgs(job,refusal));
        refusal=cfg.Clone();refusal.SeqExport=1;Reject(()=>ResumeEncoding.QueueVideoArgs(job,refusal));
        refusal=cfg.Clone();refusal.ResW=192;Reject(()=>ResumeEncoding.QueueVideoArgs(job,refusal));
        var big=Path.Combine(dir,"120s.mkv");
        Fx.Capture("-f lavfi -i testsrc2=s=64x64:r=25:d=121 -vf setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709 -c:v ffv1 "+Fx.Q(big));
        cfg.VCodec="ffv1";var longJob=Fx.Info(big);string full=Path.Combine(dir,"120s-out.mkv");
        ResumeEncoding.EncodeQueue(C(),longJob,cfg,full,root);
        Check(Hash(big)==Hash(full),"Production 60-second segments not lossless");
        using(var form=new MainForm()){
            form.Show();System.Windows.Forms.Application.DoEvents();
            var check=(System.Windows.Forms.CheckBox)typeof(MainForm).GetField("chkResumable",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(form);
            Check(!check.Checked,"Resume must default off on clean profile");check.Checked=true;
            var snap=(ConvSettings)typeof(MainForm).GetMethod("Snapshot",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(form,null);
            if(snap.Format.Kind==MediaKind.Video)Check(snap.SmartResume,"Main queue snapshot lost checkbox");
            check.Checked=false;form.Close();
        }
        Console.WriteLine("PASS: checkpoint recovery, state safety, queue parameters and refusal, distinct settings fingerprint, real 60-second segment production and main UI");
    }
}
