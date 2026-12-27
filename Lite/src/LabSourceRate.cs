using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.IO;

namespace FFmpegForge
{
    public sealed class LabSourceRate
    {
        public long VideoBytes, SampleBytes;
        public int SamplePackets, SampleFrames;
        public double VideoKbps, SampleKbps;
        public string Error;
        public bool HasSampleRate { get { return SamplePackets==SampleFrames&&SampleFrames>0&&SampleBytes>0; } }
        public static LabSourceRate Read(SmartEncode.Session s,Func<bool> cancel)
        {
            var result=new LabSourceRate{SampleFrames=s.Frames};
            try {
                string source=s.Source.Path;
                string o=Runner.RunCapture(Runner.FFprobe,"-v error -show_entries format=start_time -of csv=p=0 \""+source+"\"",10000);
                double start;
                if(!double.TryParse(o.Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out start)) {result.Error="Source start time unknown; packet baseline unavailable.";return result;}
                var psi=new ProcessStartInfo(Runner.FFprobe,"-v error -select_streams V:0 -show_entries packet=pts_time,size -of csv=p=0 \""+source+"\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
                using(var p=new Process{StartInfo=psi}) {
                    bool missing=false;string errors="";
                    p.OutputDataReceived+=(sender,e)=>{
                        if(string.IsNullOrWhiteSpace(e.Data))return;
                        var parts=e.Data.Split(',');long n;double t;
                        if(parts.Length<2||!long.TryParse(parts[1],NumberStyles.Integer,CultureInfo.InvariantCulture,out n)||n<=0){missing=true;return;}
                        result.VideoBytes+=n;
                        if(!double.TryParse(parts[0],NumberStyles.Float,CultureInfo.InvariantCulture,out t)){missing=true;return;}
                        t-=start;
                        if(s.Windows.Any(w=>t>=w[0]-0.000001&&t<w[1]-0.000001)){result.SampleBytes+=n;result.SamplePackets++;}
                    };
                    p.ErrorDataReceived+=(sender,e)=>{if(e.Data!=null)errors=e.Data;};
                    p.Start();p.BeginOutputReadLine();p.BeginErrorReadLine();
                    var sw=Stopwatch.StartNew();
                    while(!p.WaitForExit(200))if(cancel()||sw.ElapsedMilliseconds>120000){try{p.Kill();p.WaitForExit(5000);}catch{}result.Error="Packet baseline cancelled or timed out.";return result;}
                    p.WaitForExit();
                    if(p.ExitCode!=0||missing){result.Error="Source packet timestamps incomplete: "+errors;return result;}
                }
                result.VideoKbps=result.VideoBytes*8.0/1000/Math.Max(0.001,s.FullSeconds);
                if(result.HasSampleRate)result.SampleKbps=result.SampleBytes*8.0/1000/Math.Max(0.001,s.RefSeconds);
                return result;
            }catch(Exception ex){result.Error=ex.Message;return result;}
        }
        public string Describe()
        {
            if(Error!=null)return Error;
            if(VideoBytes<=0)return "Source video packet baseline unavailable.";
            string whole="Source video: "+VideoKbps.ToString("0",CultureInfo.InvariantCulture)+" kb/s average ("+SmartEncode.Size(VideoBytes)+"). ";
            if(!HasSampleRate)return whole+"Sample packet count "+SamplePackets+" differs from decoded frames "+SampleFrames+"; sample bitrate comparison omitted.";
            return whole+"Same time windows (source packets): "+SampleKbps.ToString("0",CultureInfo.InvariantCulture)+" kb/s. Full size extrapolation can be biased by sample selection.";
        }
    }
}
