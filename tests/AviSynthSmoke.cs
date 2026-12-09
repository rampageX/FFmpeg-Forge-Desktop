using System;
using System.IO;
using System.Linq;
using FFmpegForge;
class AviSynthSmoke
{
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    static void Reject(Action a){try{a();}catch(InvalidOperationException){return;}throw new Exception("Invalid AviSynth route accepted");}
    static Pipeline Graph(string code,string suffix,int loader){
        var p=new Pipeline();var a=p.Add("source",0,0);
        var s=p.Add("avisynth",0,0,"code",code,"loader",loader.ToString());p.Link(a,s);
        var fmts=Formats.All.Where(f=>f.Kind==MediaKind.Video||f.Kind==MediaKind.Audio).ToList();
        var o=p.Add("output",0,0,"format",fmts.FindIndex(f=>f.Ext=="mkv"&&f.VCodec=="ffv1").ToString(),"suffix",suffix);p.Link(s,o);return p;
    }
    static string Hash(string path,string args){return Fx.Capture("-loglevel error -i "+Fx.Q(path)+" "+args+" -f hash -hash sha256 -").Trim();}
    [STAThread] static void Main(string[] args){
        Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");
        string root=args[1],src=Path.Combine(root,"Source & (avs).mkv"),err,refv=Path.Combine(root,"Reference.mkv");
        Directory.CreateDirectory(root);
        Check(Fx.Run("-f lavfi -i testsrc2=size=320x240:rate=25:duration=4 -f lavfi -i sine=frequency=1000:sample_rate=48000:duration=4 -vf setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709 -c:v ffv1 -pix_fmt yuv420p -field_order progressive -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709 -c:a pcm_s16le -ac 2 -shortest "+Fx.Q(src),4,null,null,()=>false,out err)==0,"Source: "+err);
        Check(LocalAviSynth.Prepare(src,"FlipHorizontal()",2,root).Contains("FFVideoSource(\""+src.Replace('\\','/')+"\", cache=false)"),"Explicit source loader");
        Reject(()=>LocalAviSynth.Prepare(src,"FlipHorizontal()",0,root));
        Reject(()=>LocalAviSynth.Prepare(src,"FFVideoSource(\"%SOURCE%\")",2,root));
        // Real AviSynth runtime; the test supplies a local FFMS2 DLL explicitly.
        string code="LoadPlugin(\""+args[2].Replace('\\','/')+"\")\nFFVideoSource(\"%SOURCE%\", cache=false)\nFlipHorizontal()\n";
        var p=Graph(code," (avs)",0);
        Reject(()=>PipelineExec.Plan(p,new[]{src},root,Console.WriteLine,()=>false));
        var plan=PipelineExec.Plan(p,new[]{src},root,Console.WriteLine,()=>false,null,true);
        PipelineExec.Execute(plan,null,Console.WriteLine,()=>false);
        Check(Fx.Run("-i "+Fx.Q(src)+" -vf hflip -an -c:v ffv1 -pix_fmt yuv420p "+Fx.Q(refv),4,null,null,()=>false,out err)==0,"Reference: "+err);
        string v="-map 0:v:0 -c:v rawvideo -threads 1 -pix_fmt yuv420p",a="-map 0:a:0 -c:a pcm_s16le";
        Check(Hash(refv,v).StartsWith("SHA256=")&&Hash(refv,v)==Hash(plan[0].Destination,v),"AviSynth pixels");
        Check(Hash(src,a).StartsWith("SHA256=")&&Hash(src,a)==Hash(plan[0].Destination,a),"Original audio");
        var bad=Graph(code+"Trim(0,1)\n"," (bad avs)",0);
        var bp=PipelineExec.Plan(bad,new[]{src},root,Console.WriteLine,()=>false,null,true);
        Reject(()=>PipelineExec.Execute(bp,null,Console.WriteLine,()=>false));
        Check(!File.Exists(bp[0].Destination)&&!File.Exists(bp[0].Cache.Path)&&!File.Exists(plan[0].Cache.Path)&&!Directory.GetFiles(root,"*.ffindex").Any(),"Script temporary output or source index leak");
        string script=Path.Combine(root,"Batch & (review).avs"),src2=Path.Combine(root,"Source 2.mkv");
        File.WriteAllText(script,code,new System.Text.UTF8Encoding(false));File.Copy(src,src2);
        string loaded=LocalAviSynth.ReadScript(script);Check(loaded==code,"Imported script changed");
        var batch=PipelineTemplates.AviSynthBatch(loaded,root);
        string json=batch.ToJson(),parseError;batch=Pipeline.FromJson(json,out parseError);
        Check(batch!=null&&parseError==null&&batch.Nodes.Single(n=>n.Type=="avisynth").Get("code")==code,"Batch graph snapshot");
        Reject(()=>PipelineExec.Plan(batch,new[]{src,src2},root,null,()=>false));
        var multi=PipelineExec.Plan(batch,new[]{src,src2},root,Console.WriteLine,()=>false,null,true);
        Check(multi.Count==2&&multi[0].Cache.Path!=multi[1].Cache.Path,"Batch plan must produce independent intermediate files");
        PipelineExec.Execute(multi,null,Console.WriteLine,()=>false);
        foreach(var item in multi)Check(Hash(item.Destination,v)==Hash(refv,v)&&Hash(item.Destination,a)==Hash(src,a)&&!File.Exists(item.Cache.Path),"Batch execution");
        // Actual form construction and import. No code authorization/run occurs here.
        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
        using(var form=new PipelineStudioForm(null)){
            form.LoadAviSynthBatch(script,new[]{src,src2});form.Show();System.Windows.Forms.Application.DoEvents();
            var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
            var files=(System.Windows.Forms.ListBox)form.GetType().GetField("files",flags).GetValue(form);
            var graph=(Pipeline)form.GetType().GetField("P",flags).GetValue(form);
            Check(files.Items.Count==2&&graph.Nodes.Single(n=>n.Type=="avisynth").Get("code")==code,"Actual batch form state");
            form.Close();
        }
        Check(!Directory.GetFiles(root,"*.ffindex").Any(),"Batch source index leaked");
        Console.WriteLine("PASS: actual main-entry batch form import, immutable script, two sources, independent temporary outputs and per-run trust");
        Console.WriteLine("PASS: actual AviSynth+ FFMS2 source, pixel-identical horizontal flip, original audio, trust and changed frame count refusal");
    }
}
