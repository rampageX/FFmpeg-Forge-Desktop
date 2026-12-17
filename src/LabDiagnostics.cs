using System;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;
using System.Linq;

namespace FFmpegForge
{
    // Session-local diagnostics; never intercept production tasks or include media in exports.
    public sealed class LabDiagnostics : IDisposable
    {
        [ThreadStatic] static LabDiagnostics current;
        public static LabDiagnostics Current {get{return current;}}
        readonly object gate=new object();
        readonly Stopwatch elapsed=Stopwatch.StartNew();
        readonly ManualResetEvent stopped=new ManualResetEvent(false);
        Thread sampler;
        int serial;
        public readonly string Folder;
        public string Error {get;private set;}
        public LabDiagnostics(string mode,string root=null)
        {
            Folder=Path.Combine(root??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FFmpegForge","EncodingLab","Logs"),DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+mode+"-"+Guid.NewGuid().ToString("N").Substring(0,8));
            try{Directory.CreateDirectory(Folder);Log("Start "+mode+"; OS "+Environment.OSVersion+"; logical CPUs "+Environment.ProcessorCount+"; process "+(Environment.Is64BitProcess?"64-bit":"32-bit")+"; CPU "+Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"));
                Log("FFmpeg: "+Runner.FFmpeg+"; VMAF: "+LabVmafV1.ToolPath+"; Vulkan: "+LabVmafV1.GpuToolPath+"; model revision "+LabVmafV1.Upstream);
                foreach(string path in new[]{Runner.FFmpeg,Runner.FFprobe,LabVmafV1.ToolPath,LabVmafV1.GpuToolPath,typeof(LabDiagnostics).Assembly.Location})
                    if(File.Exists(path)){var f=new FileInfo(path);Log("Tool "+path+"; version "+FileVersionInfo.GetVersionInfo(path).FileVersion+"; bytes "+f.Length+"; modified UTC "+f.LastWriteTimeUtc.ToString("o"));}
                try{using(var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))if(key!=null)Log("CPU model: "+key.GetValue("ProcessorNameString"));}catch{}
                sampler=new Thread(Sample){IsBackground=true};sampler.Start();
            }catch(Exception ex){Error=ex.Message;}
            current=this;
        }
        static string N(double x){return x<0||double.IsNaN(x)||double.IsInfinity(x)?"":x.ToString("R",CultureInfo.InvariantCulture);}
        static string Csv(string s){return "\""+(s??"").Replace("\"","").Replace("\r"," ").Replace("\n"," ")+"\"";}
        void Sample()
        {
            try{
                using(var monitor=new LocalHardwareMonitor()){
                    Write("performance.csv","utc,elapsed_s,cpu_pct,gpu_pct,ram_used_gib,ram_total_gib,vram_used_gib,vram_total_gib,gpu_name\n");
                    while(!stopped.WaitOne(2000)){
                        var h=monitor.Current;
                        Append("performance.csv",DateTime.UtcNow.ToString("o")+","+N(elapsed.Elapsed.TotalSeconds)+","+N(h.Cpu)+","+N(h.Gpu)+","+N(h.RamUsed)+","+N(h.RamTotal)+","+N(h.VramUsed)+","+N(h.VramTotal)+","+Csv(h.GpuName)+"\n");
                    }
                }
            }catch(Exception ex){Log("Performance sampler: "+ex.Message);}
        }
        void Append(string name,string value){lock(gate)try{File.AppendAllText(Path.Combine(Folder,name),value);}catch(Exception ex){Error=ex.Message;}}
        public void Write(string name,string value){lock(gate)try{File.WriteAllText(Path.Combine(Folder,Path.GetFileName(name)),value??"");}catch(Exception ex){Error=ex.Message;}}
        public void Xml<T>(string name,T value)
        {
            lock(gate)try{using(var file=File.Create(Path.Combine(Folder,Path.GetFileName(name))))new System.Xml.Serialization.XmlSerializer(typeof(T)).Serialize(file,value);}catch(Exception ex){Error=ex.Message;}
        }
        public void Log(string value){Append("session.log",DateTime.UtcNow.ToString("o")+" +"+N(elapsed.Elapsed.TotalSeconds)+"s "+value+"\n");}
        public void Frames(string label,IList<double> values)
        {
            if(values==null||values.Count==0)return;
            int id=Interlocked.Increment(ref serial);
            Log("Frame scores "+id+": "+label);
            Write("frames-"+id.ToString("D5")+".csv","frame,vmaf\n"+string.Join("\n",values.Select((x,i)=>i+","+N(x)))+"\n");
        }
        public void Dispose(){if(current==this)current=null;stopped.Set();if(sampler!=null)sampler.Join();stopped.Dispose();Log("End session");}
        public void Export(string path)
        {
            if(!Directory.Exists(Folder))throw new IOException("Diagnostic recording unavailable: "+Error);
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var fs=File.Create(temp))
                using(var zip=new ZipArchive(fs,ZipArchiveMode.Create)){
                    foreach(string f in Directory.GetFiles(Folder)){
                        string ext=Path.GetExtension(f).ToLowerInvariant();
                        if(ext!=".log"&&ext!=".csv"&&ext!=".txt"&&ext!=".xml"&&ext!=".html")continue;
                        using(var input=File.OpenRead(f))using(var output=zip.CreateEntry(Path.GetFileName(f)).Open())input.CopyTo(output);
                    }
                }
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        internal void ExportDialog(IWin32Window owner)
        {
            using(var d=new SaveFileDialog{Filter="Diagnostic ZIP|*.zip",FileName="LAB-Diagnostic-"+Path.GetFileName(Folder)+".zip"}){
                if(d.ShowDialog(owner)==DialogResult.OK)try{Export(d.FileName);if(Error!=null)MessageBox.Show(owner,"Partial diagnostics: "+Error);}catch(Exception ex){MessageBox.Show(owner,ex.Message);}
            }
        }
    }
}
