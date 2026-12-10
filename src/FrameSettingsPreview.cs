using System;
using System.IO;
using System.Threading;

namespace FFmpegForge
{
    public sealed class QueuePauseSignal
    {
        volatile bool requested;
        public void Request(){requested=true;}
        public bool Requested(){return requested;}
        public static bool Wait(Func<bool> pause,Func<bool> cancelled,Action onPaused)
        {
            bool announced=false;
            while(!cancelled()&&pause()){
                if(!announced){onPaused();announced=true;}
                Thread.Sleep(100);
            }
            return !cancelled();
        }
    }

    public static class FrameSettingsPreview
    {
        static void Run(string args,double duration,Func<bool> cancel)
        {
            string error;int code=Runner.Run(Runner.FFmpeg,args,duration,x=>{},x=>{},cancel,out error);
            if(code==-1||cancel())throw new OperationCanceledException();
            if(code!=0)throw new InvalidOperationException(error);
        }
        static void Frame(string input,string output,double at,Job source,Func<bool> cancel)
        {
            string display=PreviewFrames.DisplayFilter(source,false);
            string vf=(String.IsNullOrEmpty(display)?"":display+",")+"scale='min(1280,iw)':-2:flags=bicubic";
            Run("-hide_banner -nostdin -y -loglevel error -ss "+Formats.Inv(at)+" -i "+Fx.Q(input)+" -map 0:v:0 -frames:v 1 -an -sn -vf "+Fx.Q(vf)+" -c:v mjpeg -q:v 3 -f image2 -update 1 "+Fx.Q(output),0,cancel);
            if(!File.Exists(output)||new FileInfo(output).Length==0)throw new IOException("No preview frame was rendered.");
        }
        public static void Render(Job job,ConvSettings original,string root,Func<bool> cancel)
        {
            var s=original.Clone();
            if(s.Format==null||s.Format.Kind!=MediaKind.Video||!job.Probed||!job.HasVideo||job.Kind!=MediaKind.Video)
                throw new InvalidOperationException("Select a probed video and a VIDEO output format.");
            if(s.SmartResume||s.SeqExport>0||s.SmartCrop||s.SmartDedup||s.Deint>0||s.RtxActive||s.DnEnabled||s.CaiEnabled||
               (s.Seed!=null&&s.Seed.Enabled)||(s.Vision!=null&&s.Vision.Enabled)||AudioTracks.Active(s)||
               LoudnessProduction.Active(s)||StabilizationProduction.Active(s)||HdrStudioProduction.NeedsScan(job,s)||
               s.SdrHdr==Hdr.DolbyVision81||!String.IsNullOrWhiteSpace(s.CustomArgs)||!String.IsNullOrWhiteSpace(s.FilterComplex)||s.ExtraInputs.Count>0)
                throw new InvalidOperationException("One-frame preview requires a direct FFmpeg video route without whole-source analysis or custom graphs.");
            if((s.VCodec=="auto"?s.Format.VCodec:s.VCodec)=="copy")throw new InvalidOperationException("Choose video re-encoding for a settings preview.");
            Directory.CreateDirectory(root);
            string video=Path.Combine(root,"encoded."+s.Format.Ext),error;double expected;
            string args=CommandBuilder.Build(job,s,video,out expected,out error);
            if(args==null)throw new InvalidOperationException(error);
            string suffix=Fx.Q(video);
            if(!args.EndsWith(suffix,StringComparison.Ordinal))throw new InvalidOperationException("Unexpected preview output arguments.");
            args=args.Substring(0,args.Length-suffix.Length)+"-t 0.5 "+suffix;
            Run(args,0.5,cancel);
            var rendered=Fx.Info(video);
            if(!rendered.Probed||!rendered.HasVideo)throw new InvalidOperationException("Test encode did not produce video.");
            Frame(job.Path,Path.Combine(root,"before.jpg"),Math.Max(0,s.TrimStart),job,cancel);
            Frame(video,Path.Combine(root,"after.jpg"),0,rendered,cancel);
        }
    }
}
