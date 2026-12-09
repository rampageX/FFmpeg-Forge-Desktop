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
        Console.WriteLine("PASS: checkpoint cancel/reuse, exact FFV1 pixels, x264 join, corrupt state, overwrite and audio refusal");
    }
}
