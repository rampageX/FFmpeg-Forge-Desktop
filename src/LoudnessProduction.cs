using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    public static class LoudnessProduction
    {
        public static readonly string[] Names={"Streaming -16 LUFS / -1.5 dBTP","EBU -23 LUFS / -1 dBTP","ATSC-style -24 LUFS / -2 dBTP"};
        public sealed class Reading
        {
            public double I, Peak, Range;
            public override string ToString(){return Fx.F(I)+" LUFS, "+Fx.F(Peak)+" dBTP, "+Fx.F(Range)+" LU";}
        }
        static bool Fin(double v){return !double.IsNaN(v)&&!double.IsInfinity(v);}
        static void Need(bool b,string why){if(!b)throw new InvalidOperationException(why);}
        public static bool Active(ConvSettings s){return s.LoudnessTarget>=0;}
        public static string Check(Job j,ConvSettings s)
        {
            if(!Active(s))return null;
            if(s.LoudnessTarget>=Names.Length)return "Invalid loudness target.";
            if(s.Normalize)return "Disable single-pass normalization while measured linear loudness is enabled.";
            if(j.AudioRate!=48000||(s.SampleRate!=0&&s.SampleRate!=48000))return "Measured linear loudness remains limited to 48 kHz source and output.";
            if(s.Overwrite||s.CoverMode!=0)return "Measured loudness requires a new output file and no cover/thumbnail postprocessing.";
            if(s.TrimEnd>0&&s.TrimEnd<=Math.Max(0,s.TrimStart)||!Fin(s.TrimStart)||!Fin(s.TrimEnd)||j.Duration<=Math.Max(0,s.TrimStart))
                return "Invalid measured loudness trim range.";
            // Share the validated audio routing restrictions, even when Audio Lab is disabled.
            var probe=s.Clone();if(!AudioLabProduction.Active(probe))probe.AudioLab=new AudioLabSettings{Enabled=true};
            string error=AudioLabProduction.Check(j,probe);
            if(error!=null)return error.Replace("Audio Lab","Measured loudness");
            string codec=s.ACodec=="auto"||(s.Format.Kind==MediaKind.Audio&&s.ACodec=="none")?s.Format.ACodec:s.ACodec;
            if(!new[]{"flac","pcm16","pcm24"}.Contains(codec))
                return "Measured linear loudness currently requires lossless FLAC or PCM output; lossy output peak verification is not enabled.";
            return null;
        }
        static readonly Regex MeasureRx=new Regex("\"(input_i|input_tp|input_lra)\"\\s*:\\s*\"([^\"]+)\"");
        static Reading Read(string path,string trim,string prefix,double duration,int target,Func<bool> cancel,Action<double> progress)
        {
            Toolkit.CheckCancel(cancel);
            var values=new Dictionary<string,double>();
            string measure="loudnorm=I="+Fx.F(Loudness.TargetI[target])+":TP="+Fx.F(Loudness.TargetTp[target])+":LRA=20:print_format=json";
            string chain=string.IsNullOrEmpty(prefix)?measure:prefix+","+measure;
            int ec=Fx.Scan("-xerror -loglevel info "+trim+"-i "+Fx.Q(path)+" -map 0:a:0 -vn -sn -dn -af "+Fx.Q(chain)+" -f null -",line=>{
                var m=MeasureRx.Match(line);
                if(m.Success)values[m.Groups[1].Value]=Fx.D(m.Groups[2].Value);
            },cancel,progress,duration);
            Toolkit.CheckCancel(cancel);
            Need(ec==0,"Loudness measurement failed.");
            Need(new[]{"input_i","input_tp","input_lra"}.All(k=>values.ContainsKey(k)&&Fin(values[k])),"Silent or unmeasurable audio; no linear gain calculated.");
            return new Reading{I=values["input_i"],Peak=values["input_tp"],Range=values["input_lra"]};
        }
        public static Reading Prepare(Job j,ConvSettings s,Func<bool> cancel,Action<double> progress)
        {
            s.LoudnessGain=double.NaN;
            string error=Check(j,s);Need(error==null&&Active(s),error??"Measured loudness not enabled.");
            double start=Math.Max(0,s.TrimStart),end=s.TrimEnd>0?Math.Min(j.Duration,s.TrimEnd):j.Duration;
            Need(end-start>=0.4,"Measured clip is too short.");
            // Exactly the same trim arguments and audio prefix as CommandBuilder.Build.
            string trim=(start>0?"-ss "+Formats.Inv(start)+" ":"")+(s.TrimEnd>0?"-to "+Formats.Inv(s.TrimEnd)+" ":"");
            var r=Read(j.Path,trim,CommandBuilder.AudioPrefix(s,s.UserAudioChain()),end-start,s.LoudnessTarget,cancel,progress);
            double gain=Loudness.TargetI[s.LoudnessTarget]-r.I;
            Need(Fin(gain)&&Math.Abs(gain)<=60,"Required gain is outside the supported range.");
            Need(r.Peak+gain<=Loudness.TargetTp[s.LoudnessTarget]-0.1,"Target cannot be reached with linear gain without exceeding the true-peak ceiling. Choose a lower target or reduce peaks first.");
            s.LoudnessGain=gain;return r;
        }
        public static string Filter(ConvSettings s)
        {
            return "volume="+Fx.F(s.LoudnessGain)+"dB:precision=double";
        }
        public static Reading Verify(string path,int target,Func<bool> cancel,Action<double> progress)
        {
            var j=Fx.Info(path);
            Need(j.Probed&&j.HasAudio&&j.AudioStreams==1&&j.AudioRate==48000,"Output audio inventory mismatch.");
            var r=Read(path,"",null,j.Duration,target,cancel,progress);
            Need(Math.Abs(r.I-Loudness.TargetI[target])<=0.5&&r.Peak<=Loudness.TargetTp[target]+0.01,
                "Output loudness outside measured tolerance: "+r.ToString());
            return r;
        }
    }
}
