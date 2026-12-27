using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Diagnostics;

namespace FFmpegForge
{
    // Research-only native VMAF v1 tool. No production encoding dependency.
    public static class LabVmafV1
    {
        public const string Upstream = "300d98af79af906813bb8edc048fea704251cd50";
        public static string ToolPath
        {
            get
            {
                string p = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "vmaf", "vmaf.exe");
                return File.Exists(p) ? p : null;
            }
        }
        public static string GpuToolPath
        {
            get { string p=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tools","vmaf-fast","forge-vmaf-fast.exe");return File.Exists(p)?p:null; }
        }
        public static void ProbeGpu(Func<bool> cancel,Action<string> log)
        {
            if(GpuToolPath==null)throw new InvalidOperationException("Vulkan VMAF helper missing.");
            log("Vulkan VMAF driver self-test…");string tail;
            int rc=SmartEncode.Exec(GpuToolPath,"--probe",null,cancel,log,out tail);
            if(rc!=0)throw new InvalidOperationException("Vulkan VMAF self-test failed: "+tail);
        }
        public static string Model(Job j, int height)
        {
            bool hfr = j.FpsDen > 0 && (double)j.FpsNum / j.FpsDen >= 48;
            return (j.IsHdr ? "hdr_vmaf_v1.1.8" : "vmaf_v1.0.16") + (hfr ? "_hfr" : "") + "_3d0h" + (height > 1080 ? "_2160" : "");
        }
        public static string Metric(Job j)
        {
            if (j.IsHdr) return "HDR VMAF v1";
            return ToolPath != null ? "VMAF v1" : SmartEncode.MetricName;
        }
        public static string Validate(Job j)
        {
            if (!j.IsHdr) return null;
            if (ToolPath == null) return "HDR requires the native VMAF v1 helper in tools\\vmaf.";
            if (j.ColorPrimaries != "bt2020" || j.ColorSpace != "bt2020nc" || (j.ColorRange != "tv" && j.ColorRange != "pc") || !j.Is10Bit)
                return "HDR measurements require explicit BT.2020 non-constant-luminance, PQ or HLG, range and >=10-bit input.";
            return null;
        }
        public static string Tags(Job j)
        {
            return j.IsHdr ? " -color_primaries bt2020 -color_trc " + j.ColorTransfer + " -colorspace bt2020nc -color_range " + j.ColorRange : "";
        }
        static string Q(string x) { return "\"" + x + "\""; }
        static string Flags(Job j, string side)
        {
            return " --color_range_" + side + " " + (j.ColorRange == "pc" ? "full" : "limited") +
                " --color_primaries_" + side + " bt2020 --color_trc_" + side + " " + "pq" +
                " --color_matrix_" + side + " bt2020nc";
        }
        public static bool Raw(SmartEncode.Session s,string input,string file,Func<bool> cancel,out string error)
        {
            error = null;
            string msg;
            // Pinned native HDR model accepts PQ only. HLG is converted to a
            // common 1000-nit display-referred PQ signal, not tonemapped to SDR.
            string filters = s.Source.ColorTransfer=="arib-std-b67"
                ? " -vf zscale=transferin=arib-std-b67:transfer=smpte2084:primariesin=bt2020:primaries=bt2020:matrixin=bt2020nc:matrix=bt2020nc:rangein="+(s.Source.ColorRange=="pc"?"full":"limited")+":range="+(s.Source.ColorRange=="pc"?"full":"limited")+":npl=1000,format=yuv420p10le" : "";
            int rc=SmartEncode.Exec(Runner.FFmpeg,"-hide_banner -nostdin -y -loglevel error -i "+Q(input)+" -map 0:v:0 -an -sn -dn -fps_mode passthrough"+filters+" -pix_fmt yuv420p10le -f rawvideo "+Q(file),s.Dir,cancel,null,out msg);
            long bytes=(long)s.W*s.H*3*s.Frames;
            if (rc!=0 || !File.Exists(file) || new FileInfo(file).Length!=bytes) {error="Raw decoded frame export failed or size mismatch: "+msg; return false;}
            return true;
        }
        public static string ScoreArgs(SmartEncode.Session s,string rr,string dd,string stat,bool gpu)
        {
            if(gpu)return "--reference "+Q(rr)+" --distorted "+Q(dd)+" --width "+s.W+" --height "+s.H+" --frames "+s.Frames+" --model "+s.Model+" --output "+Q(stat)+(s.Source.ColorRange=="pc"?" --full-range":"");
            string args="--reference "+Q(rr)+" --distorted "+Q(dd)+" --width "+s.W+" --height "+s.H+" --pixel_format 420 --bitdepth 10 --model version="+s.Model+":name=vmaf --threads "+Math.Max(1,Math.Min(16,Environment.ProcessorCount))+" --csv --output "+Q(stat);
            if(s.Source.IsHdr)args+=Flags(s.Source,"ref")+Flags(s.Source,"dist");
            return args;
        }
        public static double Score(SmartEncode.Session s,string distorted,string name,List<double> frames,Func<bool> cancel,out string error)
        {
            error=null;
            string tool=s.GpuScore?GpuToolPath:ToolPath;
            if (tool==null) {error="Native VMAF v1 helper missing.";return double.NaN;}
            if ((s.W&1)!=0 || (s.H&1)!=0) {error="Native VMAF requires even sample dimensions.";return double.NaN;}
            string dist=Path.IsPathRooted(distorted)?distorted:Path.Combine(s.Dir,distorted);
            var a=new Job{Path=s.Ref};var b=new Job{Path=dist};
            var stage=Stopwatch.StartNew();
            Runner.Probe(a);Runner.Probe(b);
            if(s.Timing!=null)s.Timing.Probe=stage.Elapsed.TotalSeconds;
            if (a.Width!=s.W||b.Width!=s.W||a.Height!=s.H||b.Height!=s.H) {error="Reference and encoded dimensions differ.";return double.NaN;}
            if (s.Source.IsHdr && (Validate(a)!=null||Validate(b)!=null||a.ColorTransfer!=s.Source.ColorTransfer||b.ColorTransfer!=a.ColorTransfer||a.ColorRange!=s.Source.ColorRange||b.ColorRange!=a.ColorRange)) {error="HDR reference or encoded signal metadata differs from source.";return double.NaN;}
            string rr=Path.Combine(s.Dir,"reference-v1.yuv"), dd=Path.Combine(s.Dir,"distorted-v1.yuv"), stat=Path.Combine(s.Dir,name+"-v1.csv");
            try
            {
                long bytes=(long)s.W*s.H*3*s.Frames;
                bool self=string.Equals(Path.GetFullPath(dist),Path.GetFullPath(s.Ref),StringComparison.OrdinalIgnoreCase);
                long required=bytes*((File.Exists(rr)?0:1)+(self?0:1));
                if (new DriveInfo(Path.GetPathRoot(s.Dir)).AvailableFreeSpace<required+64*1024*1024) {error="Insufficient temporary disk space for native VMAF raw frames.";return double.NaN;}
                if(s.Progress!=null)s.Progress("Exporting metric input frames…");
                if (!File.Exists(rr)){
                    stage.Restart();bool ok=Raw(s,s.Ref,rr,cancel,out error);
                    if(s.Timing!=null)s.Timing.RawReference=stage.Elapsed.TotalSeconds;
                    if(!ok){try{File.Delete(rr);}catch{} return double.NaN;}
                }
                if(!self){
                    stage.Restart();bool ok=Raw(s,dist,dd,cancel,out error);
                    if(s.Timing!=null)s.Timing.RawDistorted=stage.Elapsed.TotalSeconds;
                    if(!ok)return double.NaN;
                }
                string args=ScoreArgs(s,rr,self?rr:dd,stat,false);
                List<double> cpuValues=null;
                if(s.GpuScore&&s.CompareScore){
                    if(ToolPath==null){error="CPU helper missing for A/B.";return double.NaN;}
                    if(s.Progress!=null)s.Progress("A/B: CPU VMAF on identical raw inputs…");
                    if(File.Exists(stat))File.Delete(stat);
                    stage.Restart();string cpuTail;
                    int cpuRc=SmartEncode.Exec(ToolPath,args,s.Dir,cancel,null,out cpuTail);
                    if(s.Timing!=null)s.Timing.CpuScore=stage.Elapsed.TotalSeconds;
                    if(cpuRc!=0){error="A/B CPU scoring failed: "+cpuTail;return double.NaN;}
                    cpuValues=SmartEncode.ReadFrameScores(stat,true);
                    if(cpuValues.Count!=s.Frames||cpuValues.Any(x=>double.IsNaN(x)||double.IsInfinity(x))){error="A/B CPU frame score count mismatch.";return double.NaN;}
                }
                if(s.GpuScore)args=ScoreArgs(s,rr,self?rr:dd,stat,true);
                string tail;
                if(s.Progress!=null)s.Progress(s.GpuScore?"Scoring with Vulkan VMAF…":"Scoring with CPU VMAF…");
                var watch=System.Diagnostics.Stopwatch.StartNew();
                if(File.Exists(stat))File.Delete(stat);
                Action<string> onLine=s.GpuScore?(Action<string>)(line=>{
                    if(s.Progress!=null)s.Progress(line);
                    if(s.Timing!=null&&line.StartsWith("LAB_TIMING ",StringComparison.Ordinal)){
                        var f=line.Substring(11).Split(' ');var v=new double[5];
                        if(f.Length==5&&Enumerable.Range(0,5).All(i=>double.TryParse(f[i],NumberStyles.Float,CultureInfo.InvariantCulture,out v[i])&&v[i]>=0&&!double.IsInfinity(v[i]))){
                            s.Timing.GpuInit=v[0];s.Timing.GpuRead=v[1];s.Timing.GpuConvert=v[2];s.Timing.GpuSubmit=v[3];s.Timing.GpuFinish=v[4];s.Timing.GpuBreakdown=true;
                        }
                    }
                }):null;
                int rc=SmartEncode.Exec(tool,args,s.Dir,cancel,onLine,out tail);
                if(s.Timing!=null){if(s.GpuScore)s.Timing.VulkanScore=watch.Elapsed.TotalSeconds;else s.Timing.CpuScore=watch.Elapsed.TotalSeconds;}
                if(s.Progress!=null&&rc==0)s.Progress("Metric evaluation: "+(s.Frames/Math.Max(0.001,watch.Elapsed.TotalSeconds)).ToString("0.0",CultureInfo.InvariantCulture)+" fps, "+watch.Elapsed.TotalSeconds.ToString("0.0",CultureInfo.InvariantCulture)+" s");
                if(rc!=0){error="Native VMAF v1 failed: "+tail;return double.NaN;}
                var values=SmartEncode.ReadFrameScores(stat,true);
                if(values.Count!=s.Frames||values.Any(x=>double.IsNaN(x)||double.IsInfinity(x))) {error="Native VMAF frame score count mismatch.";return double.NaN;}
                if(LabDiagnostics.Current!=null){LabDiagnostics.Current.Frames(s.Dir+"/"+name+(s.GpuScore?"/Vulkan":"/CPU"),values);if(cpuValues!=null)LabDiagnostics.Current.Frames(s.Dir+"/"+name+"/CPU A/B",cpuValues);}
                if(cpuValues!=null){
                    double delta=values.Zip(cpuValues,(gpu,cpu)=>Math.Abs(gpu-cpu)).Max();
                    if(s.Timing!=null){s.Timing.Compared=true;s.Timing.GpuMaxDelta=delta;}
                    if(s.Progress!=null)s.Progress("A/B maximum per-frame score difference: "+delta.ToString("0.########",CultureInfo.InvariantCulture));
                }
                if(frames!=null){frames.Clear();frames.AddRange(values);}
                return values.Average();
            }
            catch(Exception ex){error=ex.Message;return double.NaN;}
            finally{try{File.Delete(dd);}catch{}}
        }
    }
}
