using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FFmpegForge
{
    public sealed class LabMatrixRequest
    {
        public string[] Codecs;
        public string Mode;
        public double[] Values;
        public int[] Presets, Spatial, Temporal, Aq, Lookahead, BFrames, Grain, Denoise;
        public string[] Tunes;
    }
    public sealed class LabMatrixPlan
    {
        public long Raw, Invalid, Duplicates, HardwareExcluded;
        public List<string> CapabilityNotes=new List<string>();
        public List<LabTrial> Trials = new List<LabTrial>();
        public string Summary { get { return "Theoretical: "+Raw+" | excluded: "+Invalid+" (hardware: "+HardwareExcluded+") | duplicates: "+Duplicates+" | valid: "+Trials.Count; } }
    }
    public static class LabMatrixPlanner
    {
        public const int MaxRaw = 250000, MaxTrials = 50000;
        public static LabMatrixPlan Build(LabMatrixRequest r, Func<SmartEncode.Codec,bool> available, Func<SmartEncode.Codec,LabNvencCapabilities> probe=null)
        {
            var result=new LabMatrixPlan();
            var keys=new HashSet<string>(StringComparer.Ordinal);
            var sample=new SmartEncode.Session{Source=new Job(),W=1920,H=1080,Frames=300,RefSeconds=10};
            foreach(string codec in r.Codecs)
            {
                var c=SmartEncode.Find(codec);
                if(c==null)throw new InvalidOperationException("Unknown codec: "+codec);
                bool usable=available==null||available(c);
                var tunes=c.Gpu?r.Tunes:new[]{"hq"};
                var spatial=c.Gpu?r.Spatial:new[]{-1};var temporal=c.Gpu?r.Temporal:new[]{-1};
                var aq=c.Gpu?r.Aq:new[]{-1};var look=c.Gpu?r.Lookahead:new[]{-1};var bf=c.Gpu?r.BFrames:new[]{-1};
                var grain=c.Key=="av1"?r.Grain:new[]{-1};var denoise=c.Key=="av1"?r.Denoise:new[]{-1};
                long count=checked((long)r.Values.Length*r.Presets.Length*tunes.Length*spatial.Length*temporal.Length*aq.Length*look.Length*bf.Length*grain.Length*denoise.Length);
                result.Raw+=count;
                if(result.Raw>MaxRaw)throw new InvalidOperationException("Matrix exceeds "+MaxRaw+" theoretical combinations. Narrow candidate ranges or lock more parameters.");
                if(!usable){result.Invalid+=count;continue;}
                var caps=c.Gpu&&probe!=null?probe(c):null;
                if(caps!=null){
                    result.CapabilityNotes.Add(c.Key+": "+caps.Summary);
                    if(caps.MaxBFrames==0&&bf.Contains(0))bf=bf.OrderBy(x=>x==0?0:1).ToArray();
                }
                foreach(double v in r.Values)foreach(int p in r.Presets)foreach(string t in tunes)
                foreach(int sp in spatial)foreach(int te in temporal)foreach(int a in aq)
                foreach(int l in look)foreach(int b in bf)foreach(int g in grain)foreach(int d in denoise)
                {
                    var trial=new LabTrial{CodecKey=c.Key,Mode=r.Mode,Value=v,Preset=p,Tune=t,Spatial=sp,Temporal=te,AqStrength=a,Lookahead=l,BFrames=b,Grain=g,GrainDenoise=d};
                    string args;
                    try{args=trial.Args(sample);}
                    catch(InvalidOperationException){result.Invalid++;continue;}
                    if(caps!=null&&caps.Reject(trial)!=null){result.Invalid++;result.HardwareExcluded++;continue;}
                    string key=caps!=null?caps.Key(trial,args):trial.Mode+"|"+v.ToString("R",CultureInfo.InvariantCulture)+"|"+args;
                    if(!keys.Add(key)){result.Duplicates++;continue;}
                    result.Trials.Add(trial);
                }
            }
            return result;
        }
    }
}
