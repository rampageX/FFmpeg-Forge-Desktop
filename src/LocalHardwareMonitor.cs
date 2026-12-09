using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace FFmpegForge
{
    // Local, read-only status sampling. Unknown data is never displayed as zero.
    public sealed class LocalHardwareSnapshot
    {
        public readonly double Cpu,Gpu,RamUsed,RamTotal,VramUsed,VramTotal;
        public readonly string GpuName;
        public LocalHardwareSnapshot(double cpu,double gpu,double ramUsed,double ramTotal,double vramUsed,double vramTotal,string name)
        {Cpu=cpu;Gpu=gpu;RamUsed=ramUsed;RamTotal=ramTotal;VramUsed=vramUsed;VramTotal=vramTotal;GpuName=name??"";}
        static string F(double n){return n.ToString("0.0",CultureInfo.InvariantCulture);}
        public string Text{
            get{
                var items=new List<string>();
                if(Cpu>=0)items.Add("CPU "+Math.Round(Cpu)+"%");
                if(Gpu>=0)items.Add("GPU "+Math.Round(Gpu)+"%");
                if(VramUsed>=0)items.Add("VRAM "+F(VramUsed)+(VramTotal>0?"/"+F(VramTotal):"")+"G");
                if(RamUsed>=0&&RamTotal>0)items.Add("RAM "+F(RamUsed)+"/"+F(RamTotal)+"G");
                return items.Count==0?"Hardware readings unavailable":String.Join("  |  ",items.ToArray());
            }
        }
        public string Details{get{return Text+(String.IsNullOrEmpty(GpuName)?"":"\n"+GpuName)+"\nLocal readings; unavailable counters are omitted.";} }
    }
    public sealed class LocalHardwareMonitor:IDisposable
    {
        const double GiB=1073741824.0;
        [StructLayout(LayoutKind.Sequential)]
        struct MemoryInfo{public uint Length,Load;public ulong Total,Available,PageTotal,PageAvailable,VirtualTotal,VirtualAvailable,ExtendedAvailable;}
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool GlobalMemoryStatusEx(ref MemoryInfo memory);
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
        readonly ManualResetEvent stop=new ManualResetEvent(false);
        readonly Thread thread;
        volatile LocalHardwareSnapshot snapshot=new LocalHardwareSnapshot(-1,-1,-1,-1,-1,-1,"");
        int disposed;
        public LocalHardwareSnapshot Current{get{return snapshot;}}
        public LocalHardwareMonitor(){thread=new Thread(Loop){IsBackground=true,Name="Forge local hardware monitor",Priority=ThreadPriority.BelowNormal};thread.Start();}
        public static bool ParseNvidia(string text,out double gpu,out double used,out double total,out string name)
        {
            gpu=used=total=-1;name="";
            foreach(string line in (text??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
                var a=line.Split(new[]{','},4);double g,u,t;
                if(a.Length!=4||!Double.TryParse(a[0].Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out g)
                    ||!Double.TryParse(a[1].Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out u)
                    ||!Double.TryParse(a[2].Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out t)
                    ||!(g>=0&&g<=100&&u>=0&&t>0&&u<=t)||String.IsNullOrWhiteSpace(a[3])||a[3].Trim().Any(Char.IsControl))continue;
                if(g>gpu){gpu=g;used=u/1024;total=t/1024;name=a[3].Trim();}
            }
            return gpu>=0;
        }
        static string NvidiaPath(){
            foreach(string p in new[]{Path.Combine(Environment.SystemDirectory,"nvidia-smi.exe"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"NVIDIA Corporation","NVSMI","nvidia-smi.exe")}){
                try{if(File.Exists(p))return AdvancedRecovery.RequireLocalResource(p);}catch{}
            }
            return null;
        }
        bool Nvidia(string path,out double gpu,out double used,out double total,out string name){
            gpu=used=total=-1;name="";
            if(path==null)return false;
            try{
                using(var p=new Process{StartInfo=new ProcessStartInfo(path,"--query-gpu=utilization.gpu,memory.used,memory.total,name --format=csv,noheader,nounits"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}}){
                    p.Start();var output=p.StandardOutput.ReadToEndAsync();var error=p.StandardError.ReadToEndAsync();
                    try{
                        var sw=Stopwatch.StartNew();
                        while(!p.WaitForExit(100)){if(stop.WaitOne(0)||sw.ElapsedMilliseconds>=2500)return false;}
                        p.WaitForExit();
                        return p.ExitCode==0&&String.IsNullOrWhiteSpace(error.Result)&&ParseNvidia(output.Result,out gpu,out used,out total,out name);
                    }finally{if(!p.HasExited)try{p.Kill();p.WaitForExit(500);}catch{}}
                }
            }catch{return false;}
        }
        sealed class WindowsGpu:IDisposable
        {
            readonly List<PerformanceCounter> engines=new List<PerformanceCounter>(),memory=new List<PerformanceCounter>();
            DateTime next=DateTime.MinValue;
            static void Clear(List<PerformanceCounter> counters){foreach(var c in counters)c.Dispose();counters.Clear();}
            static void Fill(List<PerformanceCounter> counters,string category,string name){
                string[] instances=new PerformanceCounterCategory(category).GetInstanceNames();
                if(instances.Length>4096)throw new InvalidOperationException("Too many GPU counter instances.");
                foreach(string instance in instances){
                    PerformanceCounter c=null;
                    try{c=new PerformanceCounter(category,name,instance,true);c.NextValue();counters.Add(c);}
                    catch{if(c!=null)c.Dispose();}
                }
            }
            public void Read(out double gpu,out double vram){
                gpu=vram=-1;
                if(DateTime.UtcNow>=next){
                    next=DateTime.UtcNow.AddSeconds(15);
                    Clear(engines);Clear(memory);
                    try{Fill(engines,"GPU Engine","Utilization Percentage");}catch{}
                    try{Fill(memory,"GPU Adapter Memory","Dedicated Usage");}catch{}
                    return; // first delta sample is not a measurement
                }
                var groups=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
                foreach(var c in engines){
                    try{
                        string key=c.InstanceName;int i=key.IndexOf("luid_",StringComparison.OrdinalIgnoreCase);if(i<0)continue;key=key.Substring(i);
                        double n=c.NextValue();if(!(n>=0&&n<=100))continue;
                        double old;groups.TryGetValue(key,out old);groups[key]=old+n;
                    }catch{}
                }
                if(groups.Count>0)gpu=Math.Min(100,groups.Values.Max());
                foreach(var c in memory)try{double n=c.NextValue();if(n>=0&&!Double.IsInfinity(n))vram=Math.Max(vram,n/GiB);}catch{}
            }
            public void Dispose(){Clear(engines);Clear(memory);}
        }
        void Loop(){
            ulong oldIdle=0,oldKernel=0,oldUser=0;bool haveCpu=false;
            string nvidia=NvidiaPath();int nvidiaFailures=0;
            try{
                using(var fallback=new WindowsGpu()){
                    while(!stop.WaitOne(0)){
                        double cpu=-1,ramUsed=-1,ramTotal=-1,gpu=-1,vram=-1,vramTotal=-1;string name="";
                        try{
                            ulong idle,kernel,user;
                            if(GetSystemTimes(out idle,out kernel,out user)){
                                if(haveCpu&&idle>=oldIdle&&kernel>=oldKernel&&user>=oldUser){
                                    double total=(double)(kernel-oldKernel)+(user-oldUser),idleDelta=idle-oldIdle;
                                    if(total>0&&idleDelta<=total)cpu=100*(total-idleDelta)/total;
                                }
                                oldIdle=idle;oldKernel=kernel;oldUser=user;haveCpu=true;
                            }else haveCpu=false;
                            var m=new MemoryInfo{Length=(uint)Marshal.SizeOf(typeof(MemoryInfo))};
                            if(GlobalMemoryStatusEx(ref m)&&m.Total>0&&m.Available<=m.Total){ramTotal=m.Total/GiB;ramUsed=(m.Total-m.Available)/GiB;}
                        }catch{}
                        if(!Nvidia(nvidia,out gpu,out vram,out vramTotal,out name)){
                            if(nvidia!=null&&++nvidiaFailures>=3)nvidia=null;
                            try{fallback.Read(out gpu,out vram);}catch{}
                            if(gpu>=0||vram>=0)name="Windows counters: busiest physical GPU engine; peak adapter dedicated usage (may be different adapters).";
                        }else nvidiaFailures=0;
                        snapshot=new LocalHardwareSnapshot(cpu,gpu,ramUsed,ramTotal,vram,vramTotal,name);
                        if(stop.WaitOne(1500))break;
                    }
                }
            }finally{stop.Dispose();}
        }
        public void Dispose(){if(Interlocked.Exchange(ref disposed,1)==0){try{stop.Set();}catch(ObjectDisposedException){}}}
    }
}
