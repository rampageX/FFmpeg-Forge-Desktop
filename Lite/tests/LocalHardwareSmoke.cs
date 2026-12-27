using System;
using System.Diagnostics;
using System.Threading;
using FFmpegForge;
class LocalHardwareSmoke
{
    static void Check(bool yes,string msg){if(!yes)throw new Exception(msg);}
    static void Main(){
        double g,u,t;string n;
        Check(LocalHardwareMonitor.ParseNvidia("8, 512, 4096, T600\r\n95, 8192, 16384, RTX 4080\r\nN/A, 0, 0, Other",out g,out u,out t,out n)&&g==95&&u==8&&t==16&&n=="RTX 4080","Multi-GPU sampling");
        Check(!LocalHardwareMonitor.ParseNvidia("NaN, 0, 4096, Invalid\n101, 1, 4, Invalid\n1, 5, 4, Invalid",out g,out u,out t,out n),"Invalid GPU readings accepted");
        var none=new LocalHardwareSnapshot(-1,-1,-1,-1,-1,-1,"");
        Check(!none.Text.Contains("0%")&&none.Text.Contains("unavailable"),"Missing metrics shown as zero");
        using(var monitor=new LocalHardwareMonitor()){
            var sw=Stopwatch.StartNew();
            while(sw.ElapsedMilliseconds<15000){
                var v=monitor.Current;
                if(v.Cpu>=0&&v.RamTotal>0)break;
                Thread.Sleep(100);
            }
            var sample=monitor.Current;
            Check(sample.Cpu>=0&&sample.Cpu<=100&&sample.RamUsed>=0&&sample.RamUsed<=sample.RamTotal&&sample.RamTotal>0,"Live Windows CPU/RAM sampling");
            Console.WriteLine(sample.Details);
            if(sample.Gpu<0)Console.WriteLine("GPU unavailable on this runner; physical GPU acceptance pending.");
        }
        Console.WriteLine("PASS: real Windows CPU/RAM, multi-GPU NVIDIA CSV, unavailable metric handling and monitor lifecycle");
    }
}
