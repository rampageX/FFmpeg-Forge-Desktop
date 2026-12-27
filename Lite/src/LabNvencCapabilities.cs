using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    // Hardware capability failures are learned ONLY from the NVENC capability
    // diagnostics, not from a generic encoder-open failure or GPU model name.
    public sealed class LabNvencCapabilities
    {
        public int MaxBFrames=-1;
        public bool NoTemporalAQ,NoLookahead;
        static readonly Regex MaxB=new Regex(@"Max B-frames\s+\d+\s+exceed\s+(\d+)",RegexOptions.IgnoreCase);
        public void Observe(string diagnostic)
        {
            if(string.IsNullOrEmpty(diagnostic))return;
            foreach(Match m in MaxB.Matches(diagnostic)){
                int n;if(int.TryParse(m.Groups[1].Value,out n))MaxBFrames=Math.Max(MaxBFrames,n);
            }
            if(diagnostic.IndexOf("Temporal AQ not supported",StringComparison.OrdinalIgnoreCase)>=0)NoTemporalAQ=true;
            if(diagnostic.IndexOf("RC lookahead not supported",StringComparison.OrdinalIgnoreCase)>=0)NoLookahead=true;
        }
        public string Reject(LabTrial t)
        {
            if(t.BFrames>0&&MaxBFrames>=0&&t.BFrames>MaxBFrames)return "B-frames exceed device maximum "+MaxBFrames;
            if(t.Temporal>0&&NoTemporalAQ)return "Temporal AQ not supported by device";
            if(t.Lookahead>0&&NoLookahead)return "RC lookahead not supported by device";
            return null;
        }
        public static bool IsConfirmedFailure(LabTrial t,string error)
        {
            var c=new LabNvencCapabilities();c.Observe(error);return c.Reject(t)!=null;
        }
        public string Summary {get{return "max B-frames="+(MaxBFrames<0?"unknown":MaxBFrames.ToString())+", temporal AQ="+(NoTemporalAQ?"unsupported":"not excluded")+", lookahead="+(NoLookahead?"unsupported":"not excluded");}}
        // FFmpeg private AVOptions default to 0 for spatial/temporal AQ and
        // rc-lookahead. For B-frames the preset can decide: only collapse
        // auto/0 when hardware has explicitly reported a maximum of zero.
        public string Key(LabTrial t,string args)
        {
            string k=args;
            if(t.Spatial==0)k=k.Replace(" -spatial-aq 0","");
            if(t.Temporal==0)k=k.Replace(" -temporal-aq 0","");
            if(t.Lookahead==0)k=k.Replace(" -rc-lookahead 0","");
            if(t.BFrames==0&&MaxBFrames==0)k=k.Replace(" -bf 0","");
            return t.Mode+"|"+t.Value.ToString("R",CultureInfo.InvariantCulture)+"|"+k;
        }
        public static LabNvencCapabilities Probe(SmartEncode.Codec codec)
        {
            var caps=new LabNvencCapabilities();
            if(codec==null||!codec.Gpu)return caps;
            // Independent short probes isolate the features. No production files
            // are used. Unknown errors do not exclude candidates.
            string common="-hide_banner -nostdin -loglevel warning -f lavfi -i testsrc2=size=256x256:rate=25 -frames:v 48 -an -c:v "+codec.Encoder+" -preset p5 -tune hq -pix_fmt "+(codec.Key=="nvh264"?"yuv420p":"p010le")+" -rc vbr -b:v 500k -spatial-aq 0";
            foreach(string feature in new[]{" -bf 4 -temporal-aq 0 -rc-lookahead 0"," -bf 0 -temporal-aq 1 -rc-lookahead 0"," -bf 0 -temporal-aq 0 -rc-lookahead 32"}){
                var lines=new List<string>();string tail;var timer=Stopwatch.StartNew();
                int code=SmartEncode.Exec(Runner.FFmpeg,common+feature+" -f null -",null,()=>timer.Elapsed.TotalSeconds>8,l=>{lock(lines)if(lines.Count<128)lines.Add(l);},out tail);
                if(code>0){
                    string diagnostic;lock(lines)diagnostic=string.Join("\n",lines);
                    // A failure may contain diagnostics for several attempted
                    // devices. Only use a capability error matching this probe.
                    var observed=new LabNvencCapabilities();observed.Observe(diagnostic);
                    if(feature.Contains("-bf 4")&&observed.MaxBFrames>=0)caps.MaxBFrames=observed.MaxBFrames;
                    if(feature.Contains("-temporal-aq 1")&&observed.NoTemporalAQ)caps.NoTemporalAQ=true;
                    if(feature.Contains("-rc-lookahead 32")&&observed.NoLookahead)caps.NoLookahead=true;
                }
                else if(code==0&&feature.Contains("-bf 4"))caps.MaxBFrames=4;
            }
            return caps;
        }
    }
}
