using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    public static class ToolkitQc
    {
        public class Analysis
        {
            public List<KeyValuePair<double, double>> Black = new List<KeyValuePair<double, double>>(), Freeze = new List<KeyValuePair<double, double>>(), Silence = new List<KeyValuePair<double, double>>();
            public double YMin = 255, YMax = 0, YAvg, SatMax, BrngPct; public int Frames;
            public double Lufs = double.NaN, Lra = double.NaN, TruePeak = double.NaN;
            public int SceneCount;
            public bool VideoMeasured, AudioMeasured, RangeMeasured, FreezeEndEstimated;
            public string VideoNote="Not requested", AudioNote="Not requested";
            public int AudioRate;
        }

        public class Check { public string Group, Name, Value, Expected; public int Status; }   // 0 pass, 1 warning, 2 fail, 3 info

        public class ComplianceProfile
        {
            public string Name; public int W, H; public double[] Fps; public bool? Interlaced; public string[] VCodecs; public int AudioRate = 48000;
            public double Lufs = -23, LufsTol = 0.5, TruePeak = -1; public bool LegalRange = true; public int MinChannels = 2; public string[] Containers;
        }

        public static readonly ComplianceProfile[] Profiles =
        {
            new ComplianceProfile { Name = "EBU R128 broadcast HD (1920×1080, 25 fps, -23 LUFS)", W = 1920, H = 1080, Fps = new[] { 25.0, 50.0 }, Lufs = -23, LufsTol = 1, TruePeak = -1 },
            new ComplianceProfile { Name = "EBU R128 broadcast UHD (3840×2160, 50 fps, -23 LUFS)", W = 3840, H = 2160, Fps = new[] { 50.0, 25.0 }, Lufs = -23, LufsTol = 1, TruePeak = -1 },
            new ComplianceProfile { Name = "ATSC A/85 (US, 1920×1080, 29.97 / 59.94, -24 LKFS)", W = 1920, H = 1080, Fps = new[] { 29.97, 59.94, 23.976 }, Lufs = -24, LufsTol = 2, TruePeak = -2 },
            new ComplianceProfile { Name = "ARIB TR-B32 (Japan, -24 LKFS)", W = 1920, H = 1080, Fps = new[] { 29.97, 59.94 }, Lufs = -24, LufsTol = 1, TruePeak = -1 },
            new ComplianceProfile { Name = "OP-59 / Free TV Australia (-24 LKFS, 25 fps)", W = 1920, H = 1080, Fps = new[] { 25.0, 50.0 }, Lufs = -24, LufsTol = 1, TruePeak = -2 },
            new ComplianceProfile { Name = "Streaming screening (approx. -15 LUFS)", W = 0, H = 0, Fps = null, Lufs = -15, LufsTol = 1.5, TruePeak = -1, LegalRange = false },
            new ComplianceProfile { Name = "Cinema-style whole-program screening (not dialogue measurement)", W = 0, H = 0, Fps = new[] { 24.0, 25.0, 48.0 }, Lufs = -27, LufsTol = 4, TruePeak = -1, LegalRange = false },
        };


        const string Disclaimer="Screening against application presets only; not a certification of any broadcast or cinema standard. First video and first audio stream only. Frame rate is the probed nominal rate, not a CFR verification.";
        static readonly Regex BlackRx=new Regex(@"black_start:([-\d.eE+]+)\s+black_end:([-\d.eE+]+)");
        static readonly Regex FreezeS=new Regex(@"lavfi\.freezedetect\.freeze_start:\s*([-\d.eE+]+)");
        static readonly Regex FreezeE=new Regex(@"lavfi\.freezedetect\.freeze_end:\s*([-\d.eE+]+)");
        static readonly Regex FrameRx=new Regex(@"\bframe:\s*\d+\s+pts:\s*[-\d]+\s+pts_time:\s*([-\d.eE+]+)");
        static readonly Regex StatsRx=new Regex(@"lavfi\.signalstats\.(YMIN|YMAX|YAVG|SATMAX|BRNG)=([-\d.eE+]+)");
        static readonly Regex SilS=new Regex(@"silence_start:\s*([-\d.eE+]+)"),SilE=new Regex(@"silence_end:\s*([-\d.eE+]+)");
        static readonly Regex LoudRx=new Regex("\"(input_i|input_tp|input_lra)\"\\s*:\\s*\"([^\"]+)\"");
        static bool Fin(double d){return !double.IsNaN(d)&&!double.IsInfinity(d);}
        static void Need(bool b,string s){if(!b)throw new InvalidOperationException(s);}
        static void Add(List<KeyValuePair<double,double>> l,double start,double end)
        {
            if(Fin(start)&&Fin(end)&&end>Math.Max(0,start))l.Add(new KeyValuePair<double,double>(Math.Max(0,start),end));
        }
        static string F(double d){return Fin(d)?d.ToString("0.##",Fx.IC):"Not measured";}
        static void Scan(Job j,string map,string filters,Action<string> line,Func<bool> cancel,Action<double> progress)
        {
            Toolkit.CheckCancel(cancel);
            int code=Fx.Scan("-xerror -loglevel info -i "+Fx.Q(j.Path)+" -map "+map+" "+filters+" -f null -",line,cancel,progress,j.Duration);
            Toolkit.CheckCancel(cancel);Need(code==0,"QC decode failed (exit "+code+"); no report generated.");
        }
        public static Analysis Analyse(Job j,bool video,bool audio,Func<bool> cancel,Action<double> prog)
        {
            Need(j!=null&&j.Probed&&(j.HasVideo||j.HasAudio),"No readable media.");
            Toolkit.CheckCancel(cancel);
            var a=new Analysis();
            bool doVideo=video&&j.HasVideo&&!j.IsHdr&&!j.Is10Bit&&j.PixFmt=="yuv420p"&&!j.IsInterlaced;
            bool doAudio=audio&&j.HasAudio;
            if(video)a.VideoNote=!j.HasVideo?"No video":doVideo?"SDR progressive 8-bit, full decoded resolution":"Unsupported video format; not assessed";
            if(audio)a.AudioNote=!j.HasAudio?"No audio":"First audio track only";
            int parts=(doVideo?1:0)+(doAudio?1:0),part=0;
            if(doVideo){
                double fs=double.NaN,last=double.NaN,step=double.NaN,sum=0;
                int frames=0,minN=0,maxN=0,avgN=0,satN=0,brngN=0,badN=0;
                bool invalid=false;
                int index=part++;
                Scan(j,"0:v:0","-an -sn -dn -vf "+Fx.Q("blackdetect=d=0.4:pix_th=0.10,freezedetect=n=-60dB:d=2,signalstats=stat=brng,metadata=mode=print"),l=>{
                    var m=BlackRx.Match(l);
                    if(m.Success){Add(a.Black,Fx.D(m.Groups[1].Value),Fx.D(m.Groups[2].Value));return;}
                    m=FreezeS.Match(l);if(m.Success){fs=Fx.D(m.Groups[1].Value);return;}
                    m=FreezeE.Match(l);if(m.Success){Add(a.Freeze,fs,Fx.D(m.Groups[1].Value));fs=double.NaN;return;}
                    m=FrameRx.Match(l);if(m.Success){double t=Fx.D(m.Groups[1].Value);if(Fin(t)){if(Fin(last)&&t>last)step=t-last;last=t;}else invalid=true;frames++;return;}
                    m=StatsRx.Match(l);if(!m.Success)return;
                    double v=Fx.D(m.Groups[2].Value);
                    if(!Fin(v)){invalid=true;return;}
                    switch(m.Groups[1].Value){
                        case "YMIN":a.YMin=Math.Min(a.YMin,v);minN++;break;
                        case "YMAX":a.YMax=Math.Max(a.YMax,v);maxN++;break;
                        case "YAVG":sum+=v;avgN++;break;
                        case "SATMAX":a.SatMax=Math.Max(a.SatMax,v);satN++;break;
                        case "BRNG":if(v<0||v>1)invalid=true;brngN++;if(v>0.01)badN++;break;
                    }
                },cancel,p=>{if(prog!=null)prog((index+p)/parts);});
                Need(!invalid&&frames>0&&frames==minN&&frames==maxN&&frames==avgN&&frames==satN&&frames==brngN,"Missing or inconsistent frame measurements; no report generated.");
                a.Frames=frames;a.VideoMeasured=true;a.YAvg=sum/frames;
                a.RangeMeasured=j.ColorRange=="tv"||j.ColorRange=="mpeg";
                a.BrngPct=a.RangeMeasured?100.0*badN/frames:double.NaN;
                if(!a.RangeMeasured)a.VideoNote+="; limited-range tagging absent, BRNG delivery check not assessed";
                if(Fin(fs)&&Fin(last)&&last>=fs){
                    double tail=Fin(step)&&step>0?step:j.FpsNum>0&&j.FpsDen>0?(double)j.FpsDen/j.FpsNum:0;
                    Add(a.Freeze,fs,last+tail);a.FreezeEndEstimated=true;
                }
            }else{a.YMin=a.YMax=a.YAvg=a.SatMax=a.BrngPct=double.NaN;}
            if(doAudio){
                var d=MiniJson.Parse(Fx.Probe("-select_streams a:0 -show_entries stream=sample_rate -of json "+Fx.Q(j.Path))) as Dictionary<string,object>;
                object o;
                if(d!=null&&d.TryGetValue("streams",out o)&&o is List<object>){
                    var s=((List<object>)o).FirstOrDefault();a.AudioRate=(int)MiniJson.Num(s,"sample_rate",0);
                }
                double ss=double.NaN;var values=new Dictionary<string,string>();
                int index=part++;
                Scan(j,"0:a:0","-vn -sn -dn -af "+Fx.Q("silencedetect=n=-50dB:d=2,loudnorm=I=-23:TP=-1:LRA=20:print_format=json"),l=>{
                    var m=SilS.Match(l);if(m.Success){ss=Fx.D(m.Groups[1].Value);return;}
                    m=SilE.Match(l);if(m.Success){Add(a.Silence,ss,Fx.D(m.Groups[1].Value));ss=double.NaN;return;}
                    m=LoudRx.Match(l);if(m.Success)values[m.Groups[1].Value]=m.Groups[2].Value;
                },cancel,p=>{if(prog!=null)prog((index+p)/parts);});
                Need(values.ContainsKey("input_i")&&values.ContainsKey("input_tp")&&values.ContainsKey("input_lra"),"Incomplete loudness measurement; no report generated.");
                a.Lufs=Fx.D(values["input_i"]);a.TruePeak=Fx.D(values["input_tp"]);a.Lra=Fx.D(values["input_lra"]);
                if(!Fin(a.Lufs))a.Lufs=double.NaN;
                if(!Fin(a.TruePeak))a.TruePeak=double.NaN;
                if(!Fin(a.Lra))a.Lra=double.NaN;
                a.AudioMeasured=true;
                if(!Fin(a.Lufs)||!Fin(a.TruePeak))a.AudioNote+="; silence or non-finite loudness, no numeric pass";
                if(Fin(ss))a.AudioNote+="; trailing silence end not reported by FFmpeg";
            }
            Toolkit.CheckCancel(cancel);if(prog!=null)prog(1);return a;
        }
        // Status: 0 within preset, 1 review, 2 outside preset, 3 info, 4 not assessed.
        public static List<Check> Compliance(Job j,ComplianceProfile p,Analysis a)
        {
            var r=new List<Check>();
            Action<string,string,string,string,int> add=(g,n,v,e,s)=>r.Add(new Check{Group=g,Name=n,Value=v,Expected=e,Status=s});
            double fps=j.FpsDen>0?(double)j.FpsNum/j.FpsDen:0;
            if(p.W>0)add("Video","Frame size",j.HasVideo?j.Width+"x"+j.Height:"No video",p.W+"x"+p.H,!j.HasVideo||j.Width<=0||j.Height<=0?4:j.Width==p.W&&j.Height==p.H?0:2);
            if(p.Fps!=null)add("Video","Nominal frame rate",fps>0?F(fps):"Unknown",string.Join(" / ",p.Fps.Select(F).ToArray()),fps<=0?4:p.Fps.Any(x=>Math.Abs(x-fps)<0.02)?0:2);
            add("Video","Scan",j.FieldOrder??"Unknown","",3);
            if(p.LegalRange){
                bool range=a!=null&&a.VideoMeasured&&a.RangeMeasured;
                add("Video","Luma min/max",range?F(a.YMin)+" / "+F(a.YMax):"Not assessed","16–235 (8-bit limited)",!range?4:a.YMin>=16&&a.YMax<=235?0:2);
                add("Video","Frames with BRNG > 1%",range?F(a.BrngPct)+" %":"Not assessed","< 1% of frames (preset)",!range?4:a.BrngPct<1?0:2);
            }
            bool vm=a!=null&&a.VideoMeasured;
            add("Video","Black segments",vm?a.Black.Count.ToString():"Not assessed","Review intentional black",vm?3:4);
            add("Video","Frozen picture (≥2 s)",vm?a.Freeze.Count.ToString():"Not assessed","Review intentional stills",!vm?4:a.Freeze.Count==0?0:1);
            bool am=a!=null&&a.AudioMeasured;
            add("Audio","First track channels",j.HasAudio?j.AudioChannels.ToString():"No audio","≥ "+p.MinChannels,!j.HasAudio||j.AudioChannels<=0?4:j.AudioChannels>=p.MinChannels?0:2);
            add("Audio","First track sample rate",am&&a.AudioRate>0?a.AudioRate+" Hz":"Not assessed",p.AudioRate+" Hz",!am||a.AudioRate<=0?4:a.AudioRate==p.AudioRate?0:2);
            add("Audio","Integrated loudness",am?F(a.Lufs)+" LUFS":"Not assessed",F(p.Lufs)+" ± "+F(p.LufsTol)+" LU",!am||!Fin(a.Lufs)?4:Math.Abs(a.Lufs-p.Lufs)<=p.LufsTol?0:2);
            add("Audio","True peak",am?F(a.TruePeak)+" dBTP":"Not assessed","≤ "+F(p.TruePeak)+" dBTP",!am||!Fin(a.TruePeak)?4:a.TruePeak<=p.TruePeak?0:2);
            add("Audio","Loudness range",am?F(a.Lra)+" LU":"Not assessed","Informational",am&&Fin(a.Lra)?3:4);
            add("Audio","Silences (≥2 s)",am?a.Silence.Count.ToString():"Not assessed","Review intentional silence",am?3:4);
            if(j.AudioStreams>1)add("Audio","Additional audio tracks","Not assessed","First track only",4);
            return r;
        }
        public static string Result(List<Check> c)
        {
            return c.Any(x=>x.Status==2)?"outside_preset":c.Any(x=>x.Status==4)?"incomplete":c.Any(x=>x.Status==1)?"review":"within_measured_preset";
        }
        static object Pairs(List<KeyValuePair<double,double>> l){return l.Select(x=>(object)new[]{x.Key,x.Value}).ToList();}
        public static string ReportJson(Job j,Analysis a,List<Check> checks,string profile)
        {
            var root=new Dictionary<string,object>{{"file",j.Path},{"scope",Disclaimer},{"ffprobe",MiniJson.Parse(Toolkit.Inventory(j.Path))}};
            if(a!=null)root["measurements"]=new Dictionary<string,object>{
                {"video_measured",a.VideoMeasured},{"video_note",a.VideoNote},{"frames",a.Frames},{"range_measured",a.RangeMeasured},
                {"y_min",a.YMin},{"y_max",a.YMax},{"y_avg",a.YAvg},{"sat_max",a.SatMax},{"brng_frames_pct",a.BrngPct},
                {"black",a.VideoMeasured?Pairs(a.Black):null},{"freeze",a.VideoMeasured?Pairs(a.Freeze):null},{"freeze_end_estimated",a.FreezeEndEstimated},
                {"audio_measured",a.AudioMeasured},{"audio_note",a.AudioNote},{"integrated_lufs",a.Lufs},{"true_peak_dbtp",a.TruePeak},{"loudness_range_lu",a.Lra},
                {"silence",a.AudioMeasured?Pairs(a.Silence):null},{"sample_rate",a.AudioRate>0?(object)a.AudioRate:null}};
            if(checks!=null){root["profile"]=profile;root["result"]=Result(checks);root["checks"]=checks.Select(x=>(object)new Dictionary<string,object>{{"group",x.Group},{"name",x.Name},{"value",x.Value},{"expected",x.Expected},{"status",new[]{"within_preset","review","outside_preset","info","not_assessed"}[x.Status]}}).ToList();}
            return MiniJson.Write(root,true);
        }
        static string H(string s){return System.Net.WebUtility.HtmlEncode(s??"");}
        public static string ReportHtml(Job j,Analysis a,List<Check> checks,string profile,string json)
        {
            var b=new StringBuilder("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Forge Lite QC</title><style>body{font:15px Segoe UI,Arial,sans-serif;background:#15171c;color:#e8ebf0;margin:32px}h1,h2{color:#22d3ee}table{border-collapse:collapse}td,th{padding:8px;border-bottom:1px solid #444;text-align:left}pre{white-space:pre-wrap;overflow-wrap:anywhere}</style></head><body><h1>"+H(Path.GetFileName(j.Path))+"</h1><p>"+H(Disclaimer)+"</p>");
            if(checks!=null){
                b.Append("<h2>"+H(profile)+"</h2><p>"+H(Result(checks))+"</p><table><tr><th>Group</th><th>Check</th><th>Measured</th><th>Expected</th><th>Result</th></tr>");
                foreach(var c in checks)b.Append("<tr><td>"+H(c.Group)+"</td><td>"+H(c.Name)+"</td><td>"+H(c.Value)+"</td><td>"+H(c.Expected)+"</td><td>"+H(new[]{"Within preset","Review","Outside preset","Info","Not assessed"}[c.Status])+"</td></tr>");
                b.Append("</table>");
            }
            b.Append("<h2>Technical measurements and stream inventory</h2><pre>"+H(json)+"</pre></body></html>");return b.ToString();
        }
        public static string Report(TCtx c,string f,bool screening)
        {
            var j=Fx.Info(f);Need(j.Probed&&(j.HasVideo||j.HasAudio),"No readable media.");
            int idx=c.I("profile"),fmt=c.I("fmt");
            Need(!screening||idx>=0&&idx<Profiles.Length,"Invalid screening profile.");
            Need(screening||fmt>=0&&fmt<=2,"Invalid report format.");
            var a=screening||c.B("measure")?Analyse(j,true,true,c.Cancel,c.Progress):null;
            var p=screening?Profiles[idx]:null;
            var checks=screening?Compliance(j,p,a):null;
            var json=ReportJson(j,a,checks,p==null?null:p.Name);
            var html=screening||fmt!=1?ReportHtml(j,a,checks,p==null?null:p.Name,json):null;
            if(checks!=null)c.Log("Screening: "+Result(checks)+" (not certification)");
            var outputs=new List<KeyValuePair<string,string>>();
            if(html!=null)outputs.Add(new KeyValuePair<string,string>(Fx.OutPath(f,screening?"screening":"report",".html"),html));
            if(screening||fmt!=0)outputs.Add(new KeyValuePair<string,string>(Fx.OutPath(f,screening?"screening":"report",".json"),json));
            var created=new List<string>();
            try{
                foreach(var o in outputs){
                    Toolkit.CheckCancel(c.Cancel);
                    using(var fs=new FileStream(o.Key,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        created.Add(o.Key);using(var w=new StreamWriter(fs,new UTF8Encoding(false)))w.Write(o.Value);
                    }
                }
                Toolkit.CheckCancel(c.Cancel);
            }catch{foreach(var x in created)try{File.Delete(x);}catch{}throw;}
            foreach(var o in created.Skip(1))c.Outputs.Add(o);
            return created[0];
        }
    }
}
