using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using FFmpegForge;

public static class BenchmarkSmoke
{
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    [STAThread] public static void Main(string[] a)
    {
        string ff=a[0],dir=a[1],fixture=Path.Combine(dir,"decode & (100%).mkv");
        Directory.CreateDirectory(dir);
        Runner.SetFFmpeg(ff);
        Check(ForgeBenchmark.Routes.Length==18,"Route count");
        Check(ForgeBenchmark.Routes.Count(x=>x.Kind=="Encode")==13,"Encode routes");
        Check(Toolbox.All().Any(t=>t.No=="39"&&t.Open!=null),"Toolbox missing");
        using(var form=new BenchmarkForm()){form.Show();Application.DoEvents();form.Close();}
        try
        {
            ForgeBenchmark.MakeFixture(ff,fixture,192,128,24,()=>false);
            var rows=new System.Collections.Generic.List<ForgeBenchmark.Result>();
            foreach(int i in new[]{0,1,2,3,13,14,15})
            {
                var x=ForgeBenchmark.Measure(ff,i,192,128,24,fixture,()=>false);
                Check(x.Success && x.Frames==24 && x.Fps>0,x.Test.Name+": "+x.Note);
                rows.Add(x);Console.WriteLine("PASS "+x.Test.Name+" "+x.Fps);
            }
            var wrong=ForgeBenchmark.Measure(ff,15,192,128,25,fixture,()=>false);
            Check(!wrong.Success&&wrong.ExitCode==0&&wrong.Frames==24&&wrong.Fps==0,"Frame mismatch accepted");
            foreach(int i in new[]{4,5,6,7,8,9,10,11,12,16,17})
            {
                var x=ForgeBenchmark.Measure(ff,i,192,128,24,fixture,()=>false);
                Check(x.Success ? x.ExitCode==0&&x.Frames==24&&x.Fps>0 : x.Fps==0&&!String.IsNullOrEmpty(x.Note),"Invalid GPU status");
                Console.WriteLine(x.Test.Name+": "+(x.Success?"hardware route completed":"unavailable: "+x.Note));
            }
            var full=ForgeBenchmark.Measure(ff,14,1920,1080,600,fixture,()=>false);
            Check(full.Success&&full.Frames==600,"Full HD production count: "+full.Note);
            rows.Add(full); rows.Add(wrong);
            string history=Path.Combine(dir,"history.txt");
            ForgeBenchmark.SaveHistory(history,"test profile",rows,false);
            ForgeBenchmark.SaveHistory(history,"cancelled profile",rows.Take(1),true);
            string data=File.ReadAllText(history);
            Check(data.Contains("FAILED:")&&data.Contains("Cancelled")&&data.Contains("600 frames"),"History");
            var watch=System.Diagnostics.Stopwatch.StartNew();
            try{
                ForgeBenchmark.Measure(ff,2,3840,2160,300,fixture,()=>watch.ElapsedMilliseconds>300);
                throw new Exception("Cancellation ignored");
            }catch(OperationCanceledException){}
            Check(watch.Elapsed.TotalSeconds<15,"Cancellation slow");
            Console.WriteLine("PASS: real CPU routes, explicit GPU success/failure, full HD, frame mismatch, history, cancellation and UI");
        } finally {File.Delete(fixture);}
    }
}
