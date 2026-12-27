using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Net;
using System.Security.Cryptography;
using System.Diagnostics;

namespace FFmpegForge
{
    public sealed class LabTrial
    {
        public string CodecKey="nvav1", Mode="BPP", Tune="hq";
        public double Value=0.04;
        public int Preset=3, Spatial=-1, Temporal=-1, AqStrength=-1, Lookahead=-1, BFrames=-1, Grain=-1, GrainDenoise=-1;
        public string Label { get { return CodecKey+" "+Mode+"="+N(Value)+" preset="+Preset+" "+(CodecKey.StartsWith("nv")?Tune+" SAQ="+Spatial+" TAQ="+Temporal+" AQ="+AqStrength+" LA="+Lookahead+" BF="+BFrames:"grain="+Grain+" denoise="+GrainDenoise); } }
        public string Identity { get { return string.Join("|",new[]{CodecKey,Mode,Value.ToString("R",CultureInfo.InvariantCulture),Preset.ToString(),Tune,Spatial.ToString(),Temporal.ToString(),AqStrength.ToString(),Lookahead.ToString(),BFrames.ToString(),Grain.ToString(),GrainDenoise.ToString()}); } }
        static string N(double d){return d.ToString("0.###############",CultureInfo.InvariantCulture);}
        public string Args(SmartEncode.Session s)
        {
            var c=SmartEncode.Find(CodecKey);
            if(c==null||Preset<0||Preset>(c.Gpu?6:5)||double.IsNaN(Value)||double.IsInfinity(Value)||Value<=0)throw new InvalidOperationException("Invalid codec, preset or rate.");
            if(s.Source.IsHdr && (CodecKey=="h264"||CodecKey=="nvh264"))throw new InvalidOperationException("This H.264 route is 8-bit; no HDR downgrade.");
            if(!c.Gpu)
            {
                if(Mode!=c.Param||Value!=(int)Value||Value<c.QMin||Value>c.QMax)throw new InvalidOperationException("CPU route supports its native "+c.Param+" range only.");
                if(Tune!="hq"||Spatial!=-1||Temporal!=-1||AqStrength!=-1||Lookahead!=-1||BFrames!=-1)throw new InvalidOperationException("NVENC settings cannot be applied to a CPU route.");
                if(Grain < -1 || Grain>50 || GrainDenoise < -1 || GrainDenoise>1 || (GrainDenoise!=-1&&Grain<0) || (Grain!=-1&&CodecKey!="av1"))throw new InvalidOperationException("Grain synthesis settings require SVT-AV1.");
                return c.Args((int)Value,Preset,"mkv")+(Grain>=0?" -svtav1-params film-grain="+Grain+(GrainDenoise>=0?":film-grain-denoise="+GrainDenoise:""):"");
            }
            if(Grain!=-1||GrainDenoise!=-1)throw new InvalidOperationException("SVT grain settings cannot be applied to NVENC.");
            if(Tune!="hq"&&Tune!="uhq")throw new InvalidOperationException("Unknown tuning.");
            if(Tune=="uhq"&&CodecKey=="nvh264")throw new InvalidOperationException("H.264 NVENC has no UHQ route.");
            if(Spatial < -1 || Spatial>1||Temporal < -1||Temporal>1||AqStrength < -1||AqStrength>15||AqStrength==0||(AqStrength>0&&Spatial!=1)||Lookahead < -1||Lookahead>32||BFrames < -1||BFrames>4)throw new InvalidOperationException("Invalid AQ, lookahead or B-frame value.");
            string p=new[]{"p1","p2","p4","p5","p6","p7","p3"}[Preset];
            string args="-c:v "+c.Encoder+" -preset "+p+" -tune "+Tune+" -pix_fmt "+(CodecKey=="nvh264"?"yuv420p":"p010le");
            if(Mode=="CQ"||Mode=="QP")
            {
                if(Value!=(int)Value||Value>51)throw new InvalidOperationException("Quality control requires an integer 1–51.");
                args+=Mode=="CQ"?" -rc vbr -cq "+N(Value)+" -b:v 0":" -rc constqp -qp "+N(Value);
            }
            else if(Mode=="VBR"||Mode=="CBR"||Mode=="BPP")
            {
                if(Mode=="BPP"&&Value>1)throw new InvalidOperationException("BPP must be <=1.");
                // Real sampled average rate (including VFR), rather than nominal r_frame_rate.
                double rate=Mode=="BPP"?Value*s.W*s.H*s.Frames/s.RefSeconds/1000.0:Value;
                if(rate<1||rate>1000000)throw new InvalidOperationException("Target video bitrate out of supported range.");
                long k=(long)Math.Round(rate);
                args+=" -rc "+(Mode=="CBR"?"cbr":"vbr")+" -b:v "+k+"k -maxrate "+(Mode=="CBR"?k:2*k)+"k -bufsize "+2*k+"k";
                if(Mode=="CBR")args+=" -cbr_padding 1";
            }
            else throw new InvalidOperationException("Unsupported rate control.");
            if(Spatial>=0)args+=" -spatial-aq "+Spatial;
            if(Temporal>=0)args+=" -temporal-aq "+Temporal;
            if(AqStrength>0)args+=" -aq-strength "+AqStrength;
            if(Lookahead>=0)args+=" -rc-lookahead "+Lookahead;
            if(BFrames>=0)args+=" -bf "+BFrames;
            return args;
        }
    }

    public sealed class LabDetail
    {
        public double TextureRatio=double.NaN, HighlightRatio=double.NaN, TextureError=double.NaN;
        public long TexturePixels, HighlightPixels;
        public int Frames;
        static string Q(string s){return "\""+s+"\"";}
        // Reference-masked, native-resolution luma-domain proxies. No claim of material recognition or subjective quality.
        public static LabDetail Measure(SmartEncode.Session s,string distorted,Func<bool> cancel)
        {
            string a=Path.Combine(s.Dir,"detail-ref.y"),b=Path.Combine(s.Dir,"detail-dist.y");
            int step=Math.Max(1,(int)Math.Ceiling(s.Frames/16.0));
            string filter="select=not(mod(n\\,"+step+")),extractplanes=y,format=gray16le";
            long expected=((s.Frames+step-1)/step)*(long)s.W*s.H*2;
            if(new DriveInfo(Path.GetPathRoot(s.Dir)).AvailableFreeSpace<expected*2+32*1024*1024)throw new InvalidOperationException("Insufficient temporary space for detail analysis.");
            string tail;
            try {
                foreach(var pair in new[]{new[]{s.Ref,a},new[]{distorted,b}}) {
                    int rc=SmartEncode.Exec(Runner.FFmpeg,"-hide_banner -nostdin -y -loglevel error -i "+Q(pair[0])+" -map 0:v:0 -vf "+Q(filter)+" -fps_mode passthrough -pix_fmt gray16le -f rawvideo "+Q(pair[1]),s.Dir,cancel,null,out tail);
                    if(rc!=0||!File.Exists(pair[1])||new FileInfo(pair[1]).Length!=expected)throw new InvalidOperationException("Detail frame extraction: "+tail);
                }
                var result=new LabDetail();double ra=0,rb=0,err=0,ha=0,hb=0;
                int stride=s.W*2;
                var x=new byte[stride*s.H];var y=new byte[x.Length];
                using(var fa=File.OpenRead(a))using(var fb=File.OpenRead(b)) {
                    while(fa.Position<fa.Length) {
                        if(cancel())throw new OperationCanceledException();
                        Read(fa,x);Read(fb,y);result.Frames++;
                        // Full resolution, same pixel coordinates. Source bright local peaks only.
                        for(int row=1;row<s.H-1;row++)for(int col=1;col<s.W-1;col++) {
                            int i=row*stride+col*2;
                            int center=U(x,i);
                            int gx=4*center-U(x,i-2)-U(x,i+2)-U(x,i-stride)-U(x,i+stride);
                            int gy=4*U(y,i)-U(y,i-2)-U(y,i+2)-U(y,i-stride)-U(y,i+stride);
                            if(Math.Abs(gx)>=256){ra+=Math.Abs(gx);rb+=Math.Abs(gy);err+=Math.Abs(gx-gy);result.TexturePixels++;}
                            if(center>=49152&&gx>=256){ha+=gx;hb+=Math.Max(0,gy);result.HighlightPixels++;}
                        }
                    }
                }
                if(ra>0){result.TextureRatio=100*rb/ra;result.TextureError=100*err/ra;}
                if(ha>0)result.HighlightRatio=100*hb/ha;
                return result;
            } finally {try{File.Delete(a);File.Delete(b);}catch{}}
        }
        static int U(byte[] b,int i){return b[i]|b[i+1]<<8;}
        static void Read(Stream s,byte[] b){int n=0;while(n<b.Length){int k=s.Read(b,n,b.Length-n);if(k<=0)throw new EndOfStreamException();n+=k;}}
    }

    public sealed class LabTiming
    {
        public double Preparation,Encode,Timeline,PacketBytes,ScoreTotal,Probe,RawReference,RawDistorted,CpuScore,VulkanScore,Detail,Retain,TrialTotal;
        public double GpuInit,GpuRead,GpuConvert,GpuSubmit,GpuFinish,GpuMaxDelta;
        public bool Compared,GpuBreakdown;
    }

    public sealed class LabBatchRow
    {
        public string Source, Metric, Signal, Args, Error, OutputPath, OutputError;
        public LabTrial Trial;
        public double Score, P5, Min, Kbps, Fps, Estimate, EncSeconds;
        public int FrameCount;
        public double ActualBpp;
        public LabDetail Detail;
        public LabTiming Timing;
        public List<double> Frames = new List<double>();
    }

    public static class LabBatch
    {
        public static List<LabBatchRow> Run(IEnumerable<string> files,IList<LabTrial> trials,int sampleCount,bool detail,Action<string> log,Func<bool> cancel)
        {
            return Run(files,trials,sampleCount,detail,log,cancel,new List<LabBatchRow>(),null);
        }
        public static List<LabBatchRow> Run(IEnumerable<string> files,IList<LabTrial> trials,int sampleCount,bool detail,Action<string> log,Func<bool> cancel,IEnumerable<LabBatchRow> cached,Action<LabBatchRow> onRow,string tempRoot=null,bool keepEncodedFiles=false,string outputDirectory=null,string outputRunId=null,bool gpuScore=false,bool compareScore=false)
        {
            var paths=files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var ids=new HashSet<string>(trials.Select(t=>t.Identity),StringComparer.Ordinal);
            var rows=cached.Where(r=>ids.Contains(r.Trial.Identity)&&paths.Contains(r.Source,StringComparer.OrdinalIgnoreCase)).ToList();
            var completed=new HashSet<string>(rows.Select(r=>r.Source.ToUpperInvariant()+"|"+r.Trial.Identity),StringComparer.Ordinal);
            if(paths.Count==0||trials.Count==0||trials.Count>LabMatrixPlanner.MaxTrials)throw new InvalidOperationException("Choose files and 1–"+LabMatrixPlanner.MaxTrials+" configurations.");
            tempRoot=LabWorkspaceSettings.PrepareTempRoot(tempRoot);
            if(keepEncodedFiles)outputDirectory=LabWorkspaceSettings.PrepareOutputRoot(outputDirectory);
            if(string.IsNullOrWhiteSpace(outputRunId))outputRunId=Guid.NewGuid().ToString("N");
            long done=rows.Count;
            foreach(string path in paths)
            {
                if(cancel())break;
                if(trials.All(t=>completed.Contains(path.ToUpperInvariant()+"|"+t.Identity)))continue;
                var prep=Stopwatch.StartNew();
                var j=new Job{Path=path};Runner.Probe(j);
                SmartEncode.Session s=null;
                try {
                    string error=LabVmafV1.Validate(j);
                    if(!j.HasVideo||j.IsInterlaced||j.Duration<=0||!Path.IsPathRooted(path)||!File.Exists(path))error="Progressive local video with known duration required.";
                    if(error==null)s=SmartEncode.SamplesFromSource(j,SmartEncode.PlanWindows(0,j.Duration,sampleCount,2),null,log,cancel,out error,tempRoot);
                    double preparation=prep.Elapsed.TotalSeconds;
                    if(s!=null){s.GpuScore=gpuScore;s.CompareScore=compareScore;s.Progress=log;}
                    for(int n=0;n<trials.Count&&!cancel();n++) {
                        var t=trials[n];if(completed.Contains(path.ToUpperInvariant()+"|"+t.Identity))continue;
                        var row=new LabBatchRow{Source=path,Trial=t,Metric=s==null?LabVmafV1.Metric(j):s.Metric+(s.Metric.EndsWith("v1")?" / "+s.Model:""),Signal=j.IsHdr?j.ColorTransfer:"SDR"};
                        if(gpuScore)row.Metric+=" / Vulkan";
                        row.Timing=new LabTiming{Preparation=preparation};preparation=0;
                        if(s!=null)s.Timing=row.Timing;
                        var trialClock=Stopwatch.StartNew();
                        rows.Add(row);log((++done)+"/"+((long)paths.Count*trials.Count)+" "+Path.GetFileName(path)+" — "+t.Label);
                        try {
                        if(error!=null){row.Error=error;continue;}
                        try {
                            row.Args=t.Args(s);
                            var original=SmartEncode.Find(t.CodecKey);
                            if(!SmartEncode.Usable(original))throw new InvalidOperationException("Encoder unavailable; no fallback.");
                            var c=new SmartEncode.Codec{Key="matrix"+n,Label=t.Label,Encoder=original.Encoder,Gpu=original.Gpu,Make=(q,p,e)=>row.Args};
                            string failure;
                            var point=SmartEncode.Measure(s,c,1,t.Preset,"mkv",cancel,out failure);
                            if(point==null){row.Error=failure??"Encode failed";continue;}
                            row.Frames.AddRange(point.Frames);
                            row.FrameCount=point.Frames.Count;row.Score=point.Score;var sorted=row.Frames.OrderBy(x=>x).ToList();
                            row.P5=sorted[(int)Math.Floor((sorted.Count-1)*0.05)];row.Min=sorted[0];
                            row.Kbps=point.Kbps;row.Fps=point.Fps;row.EncSeconds=point.Seconds;
                            row.Estimate=row.Kbps*1000/8*j.Duration;
                            row.ActualBpp=point.Bytes*8.0/(s.W*(double)s.H*s.Frames);
                            if(detail){var stage=Stopwatch.StartNew();try{log("Local texture / bright peak measurement…");row.Detail=LabDetail.Measure(s,point.File,cancel);}catch(Exception ex){row.Error="Detail measurement failed: "+ex.Message;}finally{row.Timing.Detail=stage.Elapsed.TotalSeconds;}}
                            var retainClock=Stopwatch.StartNew();
                            if(keepEncodedFiles){
                                try{
                                    string retained=RetainedPath(outputDirectory,outputRunId,path,t);
                                    Directory.CreateDirectory(Path.GetDirectoryName(retained));
                                    File.Copy(point.File,retained,true);row.OutputPath=retained;
                                }catch(Exception ex){
                                    s.PreserveOnCleanup=true;row.OutputPath=point.File;row.OutputError=ex.Message+"; temporary workspace retained at "+s.Dir;
                                    log("WARNING: could not copy retained clip; working session preserved at "+s.Dir);
                                }
                            }
                            if(string.IsNullOrEmpty(row.OutputError))try{File.Delete(point.File);}catch{}
                            row.Timing.Retain=retainClock.Elapsed.TotalSeconds;
                        } catch(Exception ex){row.Error=ex.Message;}
                        } finally {
                            row.Timing.TrialTotal=trialClock.Elapsed.TotalSeconds;
                            if(cancel())rows.Remove(row);
                            else if(onRow!=null)onRow(row);
                        }
                    }
                } finally {if(s!=null)s.Cleanup();}
            }
            return rows;
        }
        static string SafeFilePart(string value,int max)
        {
            if(string.IsNullOrWhiteSpace(value))value="clip";
            var invalid=Path.GetInvalidFileNameChars();
            var chars=value.Trim().Select(c=>invalid.Contains(c)||c=='|'||c=='/'||c=='\\'?'_':c).ToArray();
            string result=new string(chars).Trim().Trim('.');
            if(result.Length>max)result=result.Substring(0,max).Trim();
            return string.IsNullOrEmpty(result)?"clip":result;
        }
        static string ShortHash(string value)
        {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value??""))).Replace("-","").Substring(0,8);
        }
        static string RetainedPath(string root,string runId,string source,LabTrial trial)
        {
            string sourceName=SafeFilePart(Path.GetFileNameWithoutExtension(source),48)+"-"+ShortHash(Path.GetFullPath(source).ToUpperInvariant());
            string config=SafeFilePart(trial.Label,56)+"-"+ShortHash(trial.Identity);
            return Path.Combine(root,"Experiment-"+SafeFilePart(runId,32),sourceName,config+".mkv");
        }
        static string TimingCells(LabTiming t){return string.Concat(new[]{t.Preparation,t.Encode,t.Timeline,t.PacketBytes,t.ScoreTotal,t.Probe,t.RawReference,t.RawDistorted,t.CpuScore,t.VulkanScore,t.GpuInit,t.GpuRead,t.GpuConvert,t.GpuSubmit,t.GpuFinish,t.Detail,t.Retain,t.TrialTotal}.Select((v,i)=>"<td>"+(i>=10&&i<=14&&!t.GpuBreakdown?"—":F(v))+"</td>"))+"<td>"+(t.Compared?t.GpuMaxDelta.ToString("0.########",CultureInfo.InvariantCulture):"—")+"</td>";}
        static string F(double v){return double.IsNaN(v)||double.IsInfinity(v)?"N/A":v.ToString("0.####",CultureInfo.InvariantCulture);}
        static string H(string t){return WebUtility.HtmlEncode(t??"");}
        public static string Report(IList<LabBatchRow> rows,int fileCount,int trialCount)
        {
            return Report(rows,fileCount,trialCount,trialCount,false,trialCount);
        }
        public static string Report(IList<LabBatchRow> rows,int fileCount,int trialCount,int space,bool smart,int budget=-1,double runSeconds=-1,double gpuProbeSeconds=0)
        {
            if(budget<0)budget=trialCount;
            int rejected=rows.Where(r=>LabNvencCapabilities.IsConfirmedFailure(r.Trial,r.Error)).Select(r=>r.Trial.Identity).Distinct().Count();
            var b=new StringBuilder("<!doctype html><meta charset=\"utf-8\"><title>Encoding Lab batch research</title><style>body{background:#16171a;color:#eee;font:14px Segoe UI,Arial;margin:24px}table{border-collapse:collapse}a{color:#7dd3fc}.warn{color:#fbbf24}small{color:#9ca3af}td,th{padding:6px;border-bottom:1px solid #444;text-align:left}.good{color:#34d399}svg{background:#1e1f24}</style><h1>Encoding Lab — parameter / batch experiments</h1>");
            b.Append("<p>"+(smart&&budget<space?"Smart search: budgeted Pareto local search; nondominated among measured candidates only.":"Full matrix traversal.")+" Candidate budget: "+budget+" / "+space+". Selected: "+trialCount+"; confirmed hardware-rejected configurations: "+rejected+".</p>");
            b.Append("<p>Completed rows "+rows.Count+" / "+(long)fileCount*trialCount+". Retained test clips: "+rows.Count(x=>!string.IsNullOrEmpty(x.OutputPath))+". Retained MKVs contain sampled video only (no audio/subtitles). Video size is an estimate from selected samples; audio and container overhead excluded. No production encoding. A failed/incomplete configuration cannot win within its signal/model group.</p>");
            foreach(var group in rows.GroupBy(x=>x.Signal+" | "+x.Metric)) {
                int nFiles=group.Select(x=>x.Source).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                var agg=LabPareto.Aggregate(group);
                if(rows.Count!=(long)fileCount*trialCount)foreach(var x in agg)x.Pareto=false;
                b.Append("<h2>"+H(group.Key)+" ("+nFiles+" sources)</h2><table><tr><th>Configuration</th><th>Mean of source means</th><th>Pooled P5</th><th>Min</th><th>Estimated total video</th><th>fps</th><th>Pareto</th></tr>");
                foreach(var x in agg.OrderBy(x=>x.Bytes))b.Append("<tr><td>"+H(x.Trial.Label)+"</td><td>"+F(x.Mean)+"</td><td>"+F(x.P5)+"</td><td>"+F(x.Min)+"</td><td>"+H(SmartEncode.Size((long)x.Bytes))+"</td><td>"+F(x.Fps)+"</td><td class=\"good\">"+(x.Pareto?"Yes":"")+"</td></tr>");
                b.Append("</table>");
                if(agg.Count>0){
                    double max=agg.Max(x=>x.Bytes),min=agg.Min(x=>x.Mean),span=Math.Max(1,agg.Max(x=>x.Mean)-min);
                    b.Append("<p>Estimated total video size (horizontal) vs mean score (vertical); green = nondominated on mean, P5, estimated size, speed and texture error (when available for all candidates).</p><svg width=\"760\" height=\"250\" viewBox=\"0 0 760 250\">");
                    foreach(var x in agg){double px=35+690*x.Bytes/Math.Max(1,max),py=220-190*(x.Mean-min)/span;b.Append("<circle cx=\""+F(px)+"\" cy=\""+F(py)+"\" r=\"5\" fill=\""+(x.Pareto?"#34d399":"#6699ee")+"\"><title>"+H(x.Trial.Label)+" | "+F(x.Mean)+" | "+H(SmartEncode.Size((long)x.Bytes))+"</title></circle>");}
                    b.Append("</svg>");
                }
            }
            b.Append("<h2>Per-source measurements</h2><table><tr><th>Source</th><th>Metric</th><th>Configuration</th><th>Mean/P5/min</th><th>kb/s</th><th>BPP actual</th><th>fps</th><th>Estimated video</th><th>Test clip</th><th>Texture energy %</th><th>Texture error %</th><th>Bright peak energy %</th><th>Measured args / failure</th></tr>");
            foreach(var x in rows){
                string clip="—";
                if(!string.IsNullOrEmpty(x.OutputPath)){
                    try{clip="<a href=\""+H(new Uri(Path.GetFullPath(x.OutputPath)).AbsoluteUri)+"\">Open clip</a><br><small>"+H(x.OutputPath)+"</small>"+(string.IsNullOrEmpty(x.OutputError)?"":"<br><span class=\"warn\">"+H(x.OutputError)+"</span>");}
                    catch{clip=H(x.OutputPath);}
                }else if(!string.IsNullOrEmpty(x.OutputError))clip="<span class=\"warn\">"+H(x.OutputError)+"</span>";
                b.Append("<tr><td>"+H(Path.GetFileName(x.Source))+"</td><td>"+H(x.Metric)+"</td><td>"+H(x.Trial.Label)+"</td><td>"+(x.FrameCount>0?F(x.Score)+"/"+F(x.P5)+"/"+F(x.Min):"N/A")+"</td><td>"+F(x.Kbps)+"</td><td>"+F(x.ActualBpp)+"</td><td>"+F(x.Fps)+"</td><td>"+H(SmartEncode.Size((long)x.Estimate))+"</td><td>"+clip+"</td><td>"+(x.Detail==null?"N/A":F(x.Detail.TextureRatio))+"</td><td>"+(x.Detail==null?"N/A":F(x.Detail.TextureError))+"</td><td>"+(x.Detail==null?"N/A":F(x.Detail.HighlightRatio))+"</td><td>"+H(x.Args)+" "+H(x.Error)+"</td></tr>");
            }
            b.Append("</table>");
            if(runSeconds>=0)b.Append("<p>Current run wall time (seconds): "+F(runSeconds)+"; Vulkan self-test: "+F(gpuProbeSeconds)+". Stage totals below include previously cached rows if resumed.</p>");
            var timed=rows.Where(x=>x.Timing!=null).ToList();
            if(timed.Count>0){
                b.Append("<h2>Performance breakdown (seconds)</h2><p>Reference preparation charged once per source session. Score total includes metadata, raw exports, helper startup, scoring, CSV and cleanup. GPU submission includes host transfer, queue backpressure and overlapping compute; finish includes synchronization and prediction. A/B uses the same raw frames, CPU first; disk cache/order and process startup can affect timings.</p>");
                b.Append("<table><tr><th>Source</th><th>Configuration</th><th>Prep</th><th>Encode</th><th>PTS</th><th>Packets</th><th>Score total</th><th>Metadata</th><th>Raw ref</th><th>Raw dist</th><th>CPU helper</th><th>Vulkan helper</th><th>GPU init</th><th>Read</th><th>HDR convert</th><th>Submit</th><th>Finish</th><th>Detail</th><th>Retain/cleanup</th><th>Trial total</th><th>A/B max frame delta</th></tr>");
                foreach(var x in timed){
                    var t=x.Timing;
                    b.Append("<tr><td>"+H(Path.GetFileName(x.Source))+"</td><td>"+H(x.Trial.Label)+"</td>"+TimingCells(t)+"</tr>");
                }
                var sum=new LabTiming{Preparation=timed.Sum(x=>x.Timing.Preparation),Encode=timed.Sum(x=>x.Timing.Encode),Timeline=timed.Sum(x=>x.Timing.Timeline),PacketBytes=timed.Sum(x=>x.Timing.PacketBytes),ScoreTotal=timed.Sum(x=>x.Timing.ScoreTotal),Probe=timed.Sum(x=>x.Timing.Probe),RawReference=timed.Sum(x=>x.Timing.RawReference),RawDistorted=timed.Sum(x=>x.Timing.RawDistorted),CpuScore=timed.Sum(x=>x.Timing.CpuScore),VulkanScore=timed.Sum(x=>x.Timing.VulkanScore),GpuInit=timed.Sum(x=>x.Timing.GpuInit),GpuRead=timed.Sum(x=>x.Timing.GpuRead),GpuConvert=timed.Sum(x=>x.Timing.GpuConvert),GpuSubmit=timed.Sum(x=>x.Timing.GpuSubmit),GpuFinish=timed.Sum(x=>x.Timing.GpuFinish),Detail=timed.Sum(x=>x.Timing.Detail),Retain=timed.Sum(x=>x.Timing.Retain),TrialTotal=timed.Sum(x=>x.Timing.TrialTotal),GpuBreakdown=timed.Any(x=>x.Timing.GpuBreakdown),Compared=timed.Any(x=>x.Timing.Compared),GpuMaxDelta=timed.Max(x=>x.Timing.GpuMaxDelta)};
                b.Append("<tr><th>Total</th><td></td>"+TimingCells(sum)+"</tr></table>");
            }
            b.Append("<p>Detail metrics: native-size luma Laplacian on source-selected active pixels (|response| >=256 on 16-bit scaled code values); bright peak mask requires source code value >=49152 and positive response >=256. 100% energy retention is not proof of fidelity; excess can be added noise or ringing. Error is normalized absolute Laplacian difference. HDR signal-domain proxies are not display luminance. No bright pixels = N/A. AV1 synthetic grain must also be judged visually. Scores of different models/ranges are not pooled.</p>");
            return b.ToString();
        }
    }
}
