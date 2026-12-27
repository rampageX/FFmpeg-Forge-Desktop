using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.1 Forge AutoPilot: measures a video (noise, blur, compression artefacts, camera shake, colour, interlacing,
    /// flicker, black & white) and proposes the restoration pipeline, the resolution and the encoding.
    public class AutoPilotReport
    {
        public string File, Specs, Error;
        public long SourceSize;
        public DateTime SourceWrite;
        public bool Complete, Native10, StabilizationAvailable;
        public string AnalysisDomain;
        public int Noise, Blur, Compression, Instability, Color, Flicker;
        public bool Interlaced, Mono;
        public string SourceGuess = "custom", Notes = "", Raw = "";
        public int TargetW, TargetH;
        public bool ScaleRecommended,QtgmcRecommended,UseScale,UseQtgmc;
        public double Fps;
        public byte[] Thumb;
        public List<AutoPilotStep> Steps = new List<AutoPilotStep>();
        public RestoreSettings Restore = new RestoreSettings { Enabled = true };

    }

    public class AutoPilotStep
    {
        public string Key, Title, Detail;
        public bool On = true, Optional;
        public AutoPilotStep(string k, string t, string d, bool optional = false) { Key = k; Title = t; Detail = d; Optional = optional; On = !optional; }
    }

    public static class AutoPilot
    {
        static double Num(string s) { double v; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0; }
        static string Q(string x) { return Fx.Q(x); }
        static int Clamp(double v) { return (int)Math.Round(Math.Max(0, Math.Min(100, v))); }

        // Mixed TFF/BFF votes are often false positives on progressive fine detail.
        // Require a stable dominant field order before suggesting deinterlacing.
        internal static bool LikelyInterlaced(double tff, double bff, double progressive)
        {
            double interlaced = tff + bff, dominant = Math.Max(tff, bff);
            return dominant > 10 && dominant >= 0.60 * (interlaced + progressive) && dominant >= 0.80 * interlaced;
        }
        static byte[] RunBytes(string args, int timeout, Func<bool> cancel, out string error)
        {
            if (cancel()) throw new OperationCanceledException();
            var psi = new System.Diagnostics.ProcessStartInfo(Runner.FFmpeg, "-hide_banner -nostdin " + args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8 };
            using (var p = System.Diagnostics.Process.Start(psi))
            using (var mem = new MemoryStream())
            {
                var err = p.StandardError.ReadToEndAsync(); var output = p.StandardOutput.BaseStream.CopyToAsync(mem);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    while (!p.WaitForExit(100))
                    {
                        if (cancel()) throw new OperationCanceledException();
                        if (clock.ElapsedMilliseconds >= timeout) throw new TimeoutException("AutoPilot analysis timed out.");
                    }
                    if (cancel()) throw new OperationCanceledException();
                    if (!output.Wait(5000) || !err.Wait(5000)) throw new TimeoutException("AutoPilot pipe timeout.");
                    error = err.Result;
                    if (p.ExitCode != 0) throw new InvalidOperationException(error);
                    return mem.ToArray();
                }
                finally
                {
                    if (!p.HasExited) { try { p.Kill(); p.WaitForExit(5000); } catch { } }
                }
            }
        }
        static string Capture(string args, int timeout, Func<bool> cancel)
        {
            string err; return Encoding.UTF8.GetString(RunBytes(args, timeout, cancel, out err)) + "\n" + err;
        }

        /// Bounded 12 fps grayscale samples, at most 48 frames per sample.
        static List<byte[]> Gray(string path, double at, double seconds, int w, int h, Func<bool> cancel)
        {
            string err;
            var data = RunBytes("-loglevel error -ss " + Fx.F(at) + " -i " + Q(path) + " -t " + Fx.F(seconds)
                + " -map 0:v:0 -an -sn -vf " + Q("fps=12,scale=" + w + ":" + h + ":flags=area,format=gray")
                + " -frames:v 48 -f rawvideo pipe:1", 60000, cancel, out err);
            var frames = new List<byte[]>(); int n = checked(w * h);
            if (data.Length % n != 0) throw new InvalidOperationException("Invalid grayscale sample.");
            for (int pos = 0; pos < data.Length; pos += n) { var frame = new byte[n]; Buffer.BlockCopy(data, pos, frame, 0, n); frames.Add(frame); }
            return frames;
        }

        /// Immerkær noise estimate on the flattest 85 % of the picture (edges excluded), in 8-bit levels.
        internal static double NoiseSigma(byte[] f, int w, int h){return NoiseSigma(f.Select(v=>(int)v).ToArray(),w,h);}
        static double NoiseSigma(int[] f, int w, int h)
        {
            var vals = new List<double>(); var grads = new List<int>();
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int i = y * w + x;
                    int lap = f[i - w - 1] - 2 * f[i - w] + f[i - w + 1] - 2 * f[i - 1] + 4 * f[i] - 2 * f[i + 1] + f[i + w - 1] - 2 * f[i + w] + f[i + w + 1];
                    int gx = f[i + 1] - f[i - 1], gy = f[i + w] - f[i - w];
                    vals.Add(Math.Abs(lap)); grads.Add(Math.Abs(gx) + Math.Abs(gy));
                }
            if (vals.Count == 0) return 0;
            var sorted = grads.ToArray(); Array.Sort(sorted);
            int lim = sorted[(int)(sorted.Length * 0.85)];
            double sum = 0; int cnt = 0;
            for (int k = 0; k < vals.Count; k++) if (grads[k] <= lim) { sum += vals[k]; cnt++; }
            return cnt == 0 ? 0 : Math.Sqrt(Math.PI / 2) * sum / (6.0 * cnt);
        }

        /// Global shift between two frames (SAD search ±r px on a 160-px wide copy).
        static PointF Shift(byte[] a, byte[] b, int w, int h, int r)
        {
            long best = long.MaxValue; int bx = 0, by = 0;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    long sad = 0;
                    for (int y = r; y < h - r; y += 2)
                    {
                        int ia = y * w, ib = (y + dy) * w + dx;
                        for (int x = r; x < w - r; x += 2) sad += Math.Abs(a[ia + x] - b[ib + x]);
                    }
                    if (sad < best || (sad == best && dx * dx + dy * dy < bx * bx + by * by)) { best = sad; bx = dx; by = dy; }
                }
            return new PointF(bx, by);
        }

        static byte[] Down(byte[] f, int w, int h, int w2, int h2)
        {
            var o = new byte[w2 * h2];
            for (int y = 0; y < h2; y++) for (int x = 0; x < w2; x++) o[y * w2 + x] = f[(y * h / h2) * w + x * w / w2];
            return o;
        }

        public static bool Native10Supported(Job j){return j!=null&&(ColorProduction.Tagged10(j)||HdrStudioProduction.Tagged(j));}
        static string Input10(Job j){
            return "-protocol_whitelist file -f "+(Formats.ExtOf(j.Path)=="mkv"?"matroska":"mov")+" -i "+Q(j.Path);
        }
        static void Analyze10(Job job,AutoPilotReport r,Action<string> status,Func<bool> cancel)
        {
            r.Native10=true;
            r.AnalysisDomain=job.IsHdr?(job.ColorTransfer=="smpte2084"?"PQ":"HLG")+" native 10-bit code values":"Rec.709 native 10-bit code values";
            status("Checking source signal and frame metadata…");
            long count=HdrStudioProduction.Inspect10(job,cancel);
            r.Fps=job.FpsDen>0?(double)job.FpsNum/job.FpsDen:0;
            r.Specs=job.Width+" × "+job.Height+" · "+r.AnalysisDomain;
            r.TargetW=job.Width;r.TargetH=job.Height;r.Interlaced=false;
            if(job.Duration<=0||job.Width<2||job.Height<2||job.Width%2!=0||job.Height%2!=0)
                throw new InvalidOperationException("Native 10-bit analysis requires known duration and even dimensions.");
            double dur=job.Duration,at=Math.Max(0,(dur-Math.Min(4,dur))/2),len=Math.Min(4,dur);
            status("Measuring native 10-bit signal levels…");
            string input=Input10(job);
            string meta=Capture("-xerror -loglevel error -ss "+Fx.F(at)+" "+input+" -t "+Fx.F(len)+" -map 0:v:0 -an -sn -vf "+Q("fps=5,signalstats,metadata=print:file=-")+" -frames:v 20 -f null -",120000,cancel);
            Func<string,double[]> values=k=>Regex.Matches(meta,Regex.Escape("lavfi.signalstats."+k)+@"=([-0-9.]+)").Cast<Match>().Select(m=>Num(m.Groups[1].Value)).ToArray();
            var lo=values("YMIN");var hi=values("YMAX");var mean=values("YAVG");
            if(lo.Length==0||hi.Length!=lo.Length||mean.Length!=lo.Length||lo.Concat(hi).Concat(mean).Any(v=>double.IsNaN(v)||double.IsInfinity(v)||v<0||v>1023))
                throw new InvalidOperationException("Native 10-bit signal levels unavailable.");
            int w=Math.Max(32,Math.Min(320,(int)Math.Round(320.0*job.Width/Math.Max(job.Width,job.Height)/2)*2)),
                h=Math.Max(32,Math.Min(320,(int)Math.Round(320.0*job.Height/Math.Max(job.Width,job.Height)/2)*2));
            int n=w*h,frameBytes=3*n;
            var sig=new List<double>();var flick=new List<double>();
            status("Measuring native 10-bit luma samples…");
            foreach(double pos in new[]{0.2,0.5,0.8}){
                double seek=Math.Max(0,Math.Min(dur-2,dur*pos));string err;
                byte[] bytes=RunBytes("-xerror -loglevel error -ss "+Fx.F(seek)+" "+input+" -t "+Fx.F(Math.Min(2,dur))+
                    " -map 0:v:0 -an -sn -vf "+Q("fps=12,scale="+w+":"+h+":flags=area,format=yuv420p10le")+" -frames:v 24 -pix_fmt yuv420p10le -f rawvideo pipe:1",60000,cancel,out err);
                if(bytes.Length==0||bytes.Length%frameBytes!=0)throw new InvalidOperationException("Invalid native 10-bit frame sample.");
                var levels=new List<double>();
                for(int off=0;off<bytes.Length;off+=frameBytes){
                    var y=new int[n];long sum=0;
                    for(int i=0;i<n;i++){int v=bytes[off+2*i]|bytes[off+2*i+1]<<8;if(v>1023)throw new InvalidOperationException("Invalid 10-bit luma code.");y[i]=v;sum+=v;}
                    levels.Add(sum/(double)n);
                    if((off/frameBytes)%4==0)sig.Add(NoiseSigma(y,w,h));
                }
                for(int i=1;i+1<levels.Count;i++)flick.Add(Math.Abs(levels[i]-(levels[i-1]+levels[i+1])/2));
            }
            if(sig.Count==0||flick.Count==0)throw new InvalidOperationException("Insufficient native 10-bit temporal samples.");
            sig.Sort();
            r.Raw=string.Format(CultureInfo.InvariantCulture,"YMIN={0:0.##} YMAX={1:0.##} YAVG={2:0.###} sigma={3:0.###} flick={4:0.###} frames={5}",lo.Min(),hi.Max(),mean.Average(),sig[sig.Count/2],flick.Average(),count);
            string thumbError;
            string display=(job.IsHdr?ColorProduction.HdrManagedChain(job)+",":"")+"scale=320:-2,format=yuvj420p";
            r.Thumb=RunBytes("-xerror -loglevel error -ss "+Fx.F(at+len/2)+" "+input+" -map 0:v:0 -frames:v 1 -vf "+Q(display)+" -c:v mjpeg -q:v 3 -f image2pipe pipe:1",30000,cancel,out thumbError);
            if(r.Thumb.Length==0)throw new InvalidOperationException("Native 10-bit display thumbnail unavailable.");
            r.Restore=new RestoreSettings{Enabled=true,Source="custom",AutoDeint=false,Strength=0};
            r.Steps.Add(new AutoPilotStep("denoise10","Review denoise","Optional native 10-bit signal-domain denoise; not an automatic recommendation.",true));
            r.Steps.Add(new AutoPilotStep("deband10","Review deband","Optional native 10-bit signal-domain deband; not an automatic recommendation.",true));
            r.Notes="Progressive 10-bit; sampled raw code-domain measurements, not SDR defect scores. "+(job.IsHdr?"Display is Hable tone mapped; output stays HDR.":"Output stays 10-bit SDR.");
        }

        public static AutoPilotReport Analyze(Job job, Action<string> status, Func<bool> cancel)
        {
            var r = new AutoPilotReport { File = job.Path };
            try
            {
                if (!File.Exists(job.Path)||!Path.IsPathRooted(job.Path)) { r.Error="AutoPilot requires a local source file.";return r; }
                var source=new FileInfo(job.Path);r.SourceSize=source.Length;r.SourceWrite=source.LastWriteTimeUtc;
                if (!job.Probed) Runner.Probe(job);
                if (!job.HasVideo || job.Width <= 0 || job.Height <= 0) { r.Error = "This file has no video picture."; return r; }
                if (cancel()) return null;
                if(job.IsHdr||job.Is10Bit){
                    if(!Native10Supported(job)){r.Error="Only explicitly tagged progressive limited-range Rec.709/PQ/HLG 10-bit 4:2:0 is supported.";return r;}
                    Analyze10(job,r,status,cancel);
                    source.Refresh();if(!source.Exists||source.Length!=r.SourceSize||source.LastWriteTimeUtc!=r.SourceWrite)throw new InvalidOperationException("Source changed during diagnostics.");
                    r.Complete=true;return r;
                }
                r.AnalysisDomain="SDR 8-bit";
                r.Fps = job.FpsNum > 0 && job.FpsDen > 0 ? (double)job.FpsNum / job.FpsDen : 0;
                r.Specs = job.Width + " × " + job.Height + (r.Fps > 0 ? " · " + r.Fps.ToString("0.###", CultureInfo.InvariantCulture) + " FPS" : "") + " · " + (job.VideoCodec ?? "?").ToUpperInvariant();
                double dur = job.Duration > 0 ? job.Duration : 10;
                double t0 = dur > 30 ? dur * 0.15 : 0, len = Math.Min(20, Math.Max(1, dur - t0));
                string ss = "-ss " + t0.ToString("0.###", CultureInfo.InvariantCulture) + " -t " + len.ToString("0.###", CultureInfo.InvariantCulture) + " ";
                // Keep thumbnail in memory, no persistent temp file.
                try {
                    string err;
                    r.Thumb = RunBytes("-loglevel error -ss " + Fx.F(t0 + len / 2) + " -i " + Q(job.Path)
                        + " -map 0:v:0 -frames:v 1 -vf \"scale=320:-2\" -c:v mjpeg -q:v 3 -f image2pipe pipe:1", 30000, cancel, out err);
                } catch (OperationCanceledException) { return null; } catch { }
                // 1. interlacing
                status("Interlacing (idet)…");
                string o = Capture("-loglevel info " + ss + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -vf idet -frames:v 600 -f null -", 120000, cancel);
                var m = Regex.Matches(o, @"Multi frame detection:\s*TFF:\s*(\d+)\s*BFF:\s*(\d+)\s*Progressive:\s*(\d+)").Cast<Match>()
                    .OrderByDescending(x => Num(x.Groups[1].Value) + Num(x.Groups[2].Value) + Num(x.Groups[3].Value)).FirstOrDefault();
                if (m != null && Num(m.Groups[1].Value) + Num(m.Groups[2].Value) + Num(m.Groups[3].Value) > 0)
                {
                    double tff = Num(m.Groups[1].Value), bff = Num(m.Groups[2].Value), pr = Num(m.Groups[3].Value);
                    r.Interlaced = LikelyInterlaced(tff, bff, pr);
                    status("idet votes: " + m.Value);
                }
                else status("idet: no classified frames in multi-frame summaries; field-order metadata only.");
                string fo = job.FieldOrder ?? "";
                if (fo == "tt" || fo == "bb" || fo == "tb" || fo == "bt") r.Interlaced = true;
                if (cancel()) return null;

                // 2. blur, blocks, colour (FFmpeg blurdetect / blockdetect / signalstats on 5 frames per second)
                status("Sharpness, compression and colour…");
                string mt = Capture("-loglevel error " + ss + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -vf " +
                    Q((r.Interlaced ? "bwdif," : "") + "fps=5,scale=640:-2,format=yuv420p,signalstats,blurdetect,blockdetect,metadata=print:file=-") + " -f null -", 120000, cancel);
                Func<string, double> avg = k => { var v = Regex.Matches(mt, Regex.Escape(k) + @"=([-0-9.]+)").Cast<Match>().Select(x => Num(x.Groups[1].Value)).ToList(); return v.Count == 0 ? double.NaN : v.Average(); };
                double blur = avg("lavfi.blur"), block = avg("lavfi.block"), sat = avg("lavfi.signalstats.SATAVG"), satMax = avg("lavfi.signalstats.SATMAX"),
                       u = avg("lavfi.signalstats.UAVG"), v2 = avg("lavfi.signalstats.VAVG"), ymin = avg("lavfi.signalstats.YLOW"), ymax = avg("lavfi.signalstats.YHIGH");
                if (new[] { blur, block, sat, satMax, u, v2, ymin, ymax }.Any(x => double.IsNaN(x) || double.IsInfinity(x)))
                    throw new InvalidOperationException("One or more diagnostic measurements are unavailable.");
                if (!double.IsNaN(blur)) r.Blur = Clamp((blur - 6.2) * 25);
                if (!double.IsNaN(block)) r.Compression = Clamp((block - 1.15) * 65);
                if (!double.IsNaN(satMax)) r.Mono = satMax < 8;
                if (!double.IsNaN(u) && !double.IsNaN(v2))
                {
                    double cast = Math.Sqrt((u - 128) * (u - 128) + (v2 - 128) * (v2 - 128));
                    double range = !double.IsNaN(ymax) && !double.IsNaN(ymin) ? ymax - ymin : 200;
                    r.Color = r.Mono ? Clamp(Math.Max(0, 120 - range) * 0.8) : Clamp(Math.Max(0, cast - 4) * 4 + Math.Max(0, 22 - sat) * 2 + Math.Max(0, 120 - range) * 0.5);
                }
                if (cancel()) return null;

                // 3. noise, flicker, shake (gray frames analysed here)
                status("Noise, flicker and camera shake…");
                int gw = Math.Max(32, Math.Min(480, (int)Math.Round(480.0 * job.Width / Math.Max(job.Width, job.Height) / 2) * 2)), gh = Math.Max(32, Math.Min(480, (int)Math.Round(480.0 * job.Height / Math.Max(job.Width, job.Height) / 2) * 2));
                var sig = new List<double>(); var fl = new List<double>(); var jit = new List<double>();
                foreach (var pos in new[] { 0.2, 0.5, 0.8 })
                {
                    double at = Math.Max(0, Math.Min(dur - 2.2, dur * pos));
                    var fr = Gray(job.Path, at, Math.Min(2.0, dur), gw, gh, cancel);
                    if (fr.Count < 3) continue;
                    for (int i = 0; i < fr.Count; i += Math.Max(1, fr.Count / 6)) sig.Add(NoiseSigma(fr[i], gw, gh));
                    var means = fr.Select(f => f.Average(b => (double)b)).ToList();
                    for (int i = 1; i + 1 < means.Count; i++) fl.Add(Math.Abs(means[i] - (means[i - 1] + means[i + 1]) / 2));
                    int dw = Math.Max(20, gw / 3), dh = Math.Max(20, gh / 3);
                    var small = fr.Select(f => Down(f, gw, gh, dw, dh)).ToList();
                    var path = new List<PointF> { new PointF(0, 0) };
                    for (int i = 1; i < small.Count; i++) { if (cancel()) return null; var s = Shift(small[i - 1], small[i], dw, dh, 6); var last = path[path.Count - 1]; path.Add(new PointF(last.X + s.X, last.Y + s.Y)); }
                    var dev = new List<double>();
                    for (int i = 0; i < path.Count; i++)
                    {
                        int a = Math.Max(0, i - 7), b = Math.Min(path.Count - 1, i + 7);
                        double mx = 0, my = 0; for (int k = a; k <= b; k++) { mx += path[k].X; my += path[k].Y; }
                        mx /= b - a + 1; my /= b - a + 1;
                        dev.Add(Math.Sqrt((path[i].X - mx) * (path[i].X - mx) + (path[i].Y - my) * (path[i].Y - my)));
                    }
                    jit.Add(dev.Average());
                    if (cancel()) return null;
                }
                if (sig.Count == 0 || fl.Count == 0 || jit.Count == 0) throw new InvalidOperationException("Insufficient frames for temporal analysis.");
                r.Raw = string.Format(CultureInfo.InvariantCulture, "blur={0:0.00} block={1:0.000} sat={2:0.0} satmax={3:0.0} u={4:0.0} v={5:0.0} range={6:0.0} sigma={7:0.00} flick={8:0.000} jit={9:0.000}",
                    blur, block, sat, satMax, u, v2, ymax - ymin, sig.Count > 0 ? sig.OrderBy(x => x).ElementAt(sig.Count / 2) : -1, fl.Count > 0 ? fl.Average() : -1, jit.Count > 0 ? jit.Average() : -1);
                if (sig.Count > 0) { sig.Sort(); r.Noise = Clamp((sig[sig.Count / 2] - 0.7) * 30); }
                if (fl.Count > 0) r.Flicker = Clamp((fl.Average() - 0.3) * 12);
                if (jit.Count > 0) r.Instability = Clamp(jit.Average() * 25);

                Recommend(job, r);
                source.Refresh();if(!source.Exists||source.Length!=r.SourceSize||source.LastWriteTimeUtc!=r.SourceWrite)throw new InvalidOperationException("Source changed during diagnostics.");
                r.Complete=true;
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception ex) { r.Error = ex.Message; }
            return r;
        }

        static void Recommend(Job job, AutoPilotReport r)
        {
            var re = r.Restore;
            int sd = Math.Max(r.Noise, Math.Max(r.Compression, r.Blur));
            re.Strength = sd >= 70 ? 2 : sd >= 40 ? 1 : 0;
            // source type
            bool sdRes = job.Height <= 600;
            if (r.Mono && (r.Instability > 30 || r.Flicker > 25)) r.SourceGuess = "film";
            else if (sdRes && r.Interlaced && r.Noise >= 35) r.SourceGuess = "vhs";
            else if (sdRes && (job.VideoCodec ?? "").Contains("mpeg2")) r.SourceGuess = "dvd";
            else if (r.Compression >= 55) r.SourceGuess = "compressed";
            else if (!sdRes && r.Instability >= 35) r.SourceGuess = "phone";
            Restoration.ApplyPreset(re, r.SourceGuess == "custom" ? "custom" : r.SourceGuess);
            re.Source = "auto";
            // measured needs on top of the source type
            if (r.Compression >= 40) { re.Deblock = true; re.Deband = true; }
            if (r.Noise >= 35) re.Denoise = true;
            if (r.Flicker >= 30) re.Deflicker = true;
            if (r.Instability >= 40) re.Stabilize = true;
            if (r.Color >= 35 && !r.Mono) re.Color = true;
            if (r.Mono) re.Color = false; // do not alter monochrome colour balance automatically
            re.AutoDeint = true;

            re.AutoDeint = r.Interlaced;
            r.QtgmcRecommended=r.Interlaced&&Qtgmc.Ready;
            if(r.Interlaced)r.Steps.Add(new AutoPilotStep("deint",r.QtgmcRecommended?"QTGMC — Deinterlacing":"Deinterlacing (bwdif)",r.QtgmcRecommended?"Installed QTGMC, double rate at conversion; still repair preview uses bwdif.":"QTGMC not installed: use existing same-rate bwdif repair."));
            var clean = new List<string>();
            if (re.Deblock) clean.Add("compression artefacts"); if (re.Denoise) clean.Add("noise"); if (re.Repair) clean.Add("damaged frames"); if (re.Dust) clean.Add("dust / scratches");
            if (re.Vhs) clean.Add("VHS defects"); if (re.Deflicker) clean.Add("flicker"); if (re.Deband) clean.Add("banding"); if (re.Moire) clean.Add("moire"); if (re.ChromaAb) clean.Add("chromatic aberration");
            if (clean.Count > 0) r.Steps.Add(new AutoPilotStep("clean", "Correction of " + (re.Deblock ? "compression artefacts" : clean[0]), "Restoration Studio: " + string.Join(", ", clean.ToArray()) + "."));
            r.TargetW=job.Height<=600?1920:job.Height<=1100?3840:job.Width;
            r.TargetH=job.Height<=600?1080:job.Height<=1100?2160:job.Height;
            r.ScaleRecommended=r.TargetH>job.Height&&Scaling.HasLibplacebo;
            if(r.TargetH>job.Height)r.Steps.Add(new AutoPilotStep("scale","FSR — GPU upscale",r.ScaleRecommended?"AMD FSR 1 to "+r.TargetW+" × "+r.TargetH+" (fit); select to apply to this file only.":"FFmpeg libplacebo is unavailable; no CPU fallback.",true));
            if (re.Color) r.Steps.Add(new AutoPilotStep("color", "Colour correction", "Review white balance and levels in the repair preview."));
            r.StabilizationAvailable=!r.Interlaced&&StabilizationProduction.SourceCheck(job)==null;
            if(re.Stabilize||r.StabilizationAvailable)
                r.Steps.Add(new AutoPilotStep("stab","Two-pass stabilisation",
                    r.StabilizationAvailable?"Optional libvidstab; full source/native size and rate/new MKV. Compatible progressive film repair may accompany it. Still preview excludes motion correction.":"Source is outside the supported progressive Rec.709 8-bit route.",true));
            re.Stabilize=false;
            r.Notes = (r.Interlaced ? "Interlaced source" : "Progressive source") + (r.Mono ? ", black & white" : "") +
                      (r.Noise >= 60 ? ", heavy noise" : r.Noise >= 35 ? ", noticeable noise" : "") + (r.Compression >= 60 ? ", strong compression" : "") +
                      (r.Instability >= 50 ? ", shaky" : "") + (r.Flicker >= 40 ? ", flicker" : "");
        }
    }

    // A confirmed plan applies to one source only; ordinary global restoration
    // settings remain unchanged for every other queue entry.
    public sealed class AutoPilotPlan
    {
        readonly string path;readonly long size;readonly DateTime write;
        readonly RestoreSettings restore;
        readonly int targetW,targetH;readonly bool qtgmc;
        internal AutoPilotPlan(AutoPilotReport r,RestoreSettings settings){path=r.File;size=r.SourceSize;write=r.SourceWrite;restore=settings.Clone();targetW=r.UseScale?r.TargetW:0;targetH=r.UseScale?r.TargetH:0;qtgmc=r.UseQtgmc;}
        public string Summary {get{return (qtgmc?"QTGMC double rate; ":restore.AutoDeint?"deinterlace; ":"")+(targetH>0?"FSR "+targetW+"×"+targetH+"; ":"")+(restore.Stabilize?"two-pass libvidstab; ":"")+restore.Summary();}}
        internal void Apply(ConvSettings s){
            s.Restore=Settings();s.AutoPilotQtgmc=qtgmc;s.AutoPilotScale=targetH>0;
            if(qtgmc){s.Deint=1;s.DeintOrder=0;}
            if(targetH>0){s.ScaleEnabled=true;s.ScaleType="fsr";s.ScaleFactor=0;s.ScaleSharpness=100;s.ScaleOptimized=false;s.ScaleFidelity=false;s.ScaleFullChroma=false;s.ResW=targetW;s.ResH=targetH;s.ScaleMode=1;}
        }
        internal bool Matches(Job j){
            if(j==null||!string.Equals(path,j.Path,StringComparison.OrdinalIgnoreCase))return false;
            try{var f=new FileInfo(j.Path);return f.Exists&&f.Length==size&&f.LastWriteTimeUtc==write;}catch{return false;}
        }
        internal RestoreSettings Settings(){return restore.Clone();}
        // Preserve the reviewed fingerprint, never restamp a changed source.
        public string SerializeRecovery()
        {
            var fields=new List<string>{Path.GetFullPath(path),size.ToString(CultureInfo.InvariantCulture),write.Ticks.ToString(CultureInfo.InvariantCulture),StudioRecovery.SaveRestore(restore)};
            if(qtgmc||targetH>0)fields.AddRange(new[]{targetW.ToString(CultureInfo.InvariantCulture),targetH.ToString(CultureInfo.InvariantCulture),qtgmc?"1":"0"});
            return MiniJson.Write(fields);
        }
        public static AutoPilotPlan ParseRecovery(string source,string json)
        {
            var fields=MiniJson.Parse(json) as List<object>;
            if(fields==null||(fields.Count!=4&&fields.Count!=7)||fields.Any(x=>!(x is string)))throw new InvalidOperationException("Invalid AutoPilot recovery plan.");
            var a=fields.Cast<string>().ToArray();
            long length,ticks;
            if(!String.Equals(source,a[0],StringComparison.OrdinalIgnoreCase)||
                !Int64.TryParse(a[1],NumberStyles.None,CultureInfo.InvariantCulture,out length)||length<=0||
                !Int64.TryParse(a[2],NumberStyles.None,CultureInfo.InvariantCulture,out ticks)||ticks<=0||ticks>DateTime.MaxValue.Ticks)
                throw new InvalidOperationException("AutoPilot recovery source identity is invalid.");
            AdvancedRecovery.RequireLocalResource(source);
            var settings=StudioRecovery.LoadRestore(a[3]);
            int tw=0,th=0;bool q=false;
            if(a.Length==7){
                if(!Int32.TryParse(a[4],NumberStyles.None,CultureInfo.InvariantCulture,out tw)||!Int32.TryParse(a[5],NumberStyles.None,CultureInfo.InvariantCulture,out th)||
                   !((tw==0&&th==0)||(tw==1920&&th==1080)||(tw==3840&&th==2160))||(a[6]!="0"&&a[6]!="1")||(th==0&&a[6]=="0"))throw new InvalidOperationException("Invalid AutoPilot engine selection.");
                q=a[6]=="1";
            }
            if(!settings.Enabled||(!settings.AnyFfmpeg&&!settings.AutoDeint&&th==0)||q&&!settings.AutoDeint||StudioRecovery.SaveRestore(settings)!=a[3])
                throw new InvalidOperationException("Invalid AutoPilot recovery repair settings.");
            var report=new AutoPilotReport{File=source,SourceSize=length,SourceWrite=new DateTime(ticks,DateTimeKind.Utc),UseScale=th>0,TargetW=tw,TargetH=th,UseQtgmc=q};
            var plan=new AutoPilotPlan(report,settings);
            if(!plan.Matches(new Job{Path=source}))throw new InvalidOperationException("AutoPilot source changed; clear the repair or analyse again: "+source);
            return plan;
        }

    }
    public static class AutoPilotProduction
    {
        static string Validate(Job j,ConvSettings s)
        {
            if(j==null||!j.Probed||j.Kind!=MediaKind.Video||!j.HasVideo||(!AutoPilot.Native10Supported(j)&&(j.IsHdr||j.PixFmt!="yuv420p"||!(j.FieldOrder=="progressive"||j.IsInterlaced))))
                return "AutoPilot production requires known SDR 8-bit or tagged progressive Rec.709/PQ/HLG 10-bit 4:2:0.";
            if(s.Format==null||s.SeqExport!=0||s.KeepVideo||s.Restore==null||!s.Restore.Enabled)
                return "AutoPilot requires a real video encode with enabled restoration.";
            if(s.Restore.AutoDeint!=j.IsInterlaced)
                return "Selected deinterlace must agree with source field-order metadata; resolve ambiguous field order manually.";
            if(!s.Restore.AnyFfmpeg&&!s.Restore.AutoDeint&&!s.AutoPilotScale)return "No production repair is selected.";
            if(s.AutoPilotScale&&(j.IsHdr||j.Is10Bit||j.Height>1100||s.ResH!=(j.Height<=600?1080:2160)||s.ResW!=(j.Height<=600?1920:3840)||!Scaling.HasLibplacebo))return "AutoPilot FSR requires the recommended SDR target and FFmpeg libplacebo; no fallback.";
            if(s.AutoPilotQtgmc&&(!j.IsInterlaced||!Qtgmc.Ready))return "The selected AutoPilot QTGMC engine is unavailable or source is not interlaced; no fallback.";
            if((s.AutoPilotScale||s.AutoPilotQtgmc)&&(s.SmartResume||s.SmartCrop||s.SmartDedup||s.Fps>0||s.TrimStart>0||s.TrimEnd>0||s.Grade!=null&&s.Grade.Enabled&&!s.Grade.IsNeutral))return "AutoPilot engine selection requires the full source, original timing controls and no separate grade.";
            if(s.Restore.Stabilize){string stab=StabilizationProduction.Check(j,s);if(stab!=null)return stab;}
            if(AutoPilot.Native10Supported(j)&&!RestorationStudioForm.Native10RepairOnly(s.Restore))return "Native 10-bit AutoPilot supports reviewed denoise/deband only.";
            return RestorationProduction.Check(j,s)??ColorProduction.Check(j,s)??AudioLabProduction.Check(j,s)??LoudnessProduction.Check(j,s);
        }
        public static AutoPilotPlan Create(Job j,AutoPilotReport report,RestoreSettings reviewed,ConvSettings current,out string error){
            error=null;
            if(report==null||!report.Complete||!string.IsNullOrEmpty(report.Error)||reviewed==null||current==null){error="A complete source diagnosis and reviewed repair selection are required.";return null;}
            var plan=new AutoPilotPlan(report,reviewed);
            if(!plan.Matches(j)){error="The diagnosed source changed; analyse it again.";return null;}
            if(report.Interlaced!=j.IsInterlaced||report.Native10!=AutoPilot.Native10Supported(j)){error="Source signal or field-order metadata disagree with the diagnosis; analyse again.";return null;}
            if(reviewed.Stabilize&&!report.StabilizationAvailable){error="This diagnostic report does not permit two-pass stabilisation.";return null;}
            if(report.UseScale&&(!report.ScaleRecommended||report.TargetH<=j.Height)||report.UseQtgmc&&(!report.QtgmcRecommended||!reviewed.AutoDeint)){error="Selected AutoPilot engine does not match the reviewed recommendation.";return null;}
            var candidate=current.Clone();plan.Apply(candidate);
            error=Validate(j,candidate);
            return error==null?plan:null;
        }
        public static void AfterQtgmc(ConvSettings s,Job intermediate){
            if(!s.AutoPilotQtgmc)return;
            if(intermediate==null||!intermediate.Probed||!intermediate.HasVideo||intermediate.IsInterlaced)throw new InvalidOperationException("QTGMC intermediate did not contain progressive video.");
            s.AutoPilotQtgmc=false;s.Deint=0;s.Restore=s.Restore.Clone();s.Restore.AutoDeint=false;
            s.TrimStart=s.TrimEnd=-1;if(s.Fps<=0)s.Fps=Qtgmc.ExactRate(intermediate);
        }
        public static ConvSettings ForJob(Job j,ConvSettings current,out string error){
            error=null;var s=current.Clone();
            var plan=j.AutoPilotRepair;
            if(plan==null)return s;
            if(!plan.Matches(j)){error="AutoPilot source changed; clear the plan or analyse again.";return null;}
            plan.Apply(s);
            error=Validate(j,s);
            return error==null?s:null;
        }
    }

    /// Score bar (0-100): green, amber, red.
    class ScoreBar : Control
    {
        public string Label; public int Value;
        public ScoreBar(string label, int v) { Label = label; Value = v; Height = Theme.S(46); SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
            using (var f = new Font("Segoe UI", 10f))
            {
                TextRenderer.DrawText(g, Label, f, new Rectangle(0, 0, Width, Theme.S(22)), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, Value + "/100", f, new Rectangle(0, 0, Width, Theme.S(22)), Theme.Text, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
            var r = new RectangleF(0, Theme.S(28), Width - 1, Theme.S(9));
            using (var p = Theme.Round(r, r.Height / 2)) using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
            Color c = Value >= 70 ? Color.FromArgb(226, 118, 96) : Value >= 40 ? Color.FromArgb(214, 166, 74) : Color.FromArgb(94, 168, 140);
            var fr = new RectangleF(0, r.Y, Math.Max(r.Height, r.Width * Value / 100f), r.Height);
            using (var p = Theme.Round(fr, r.Height / 2)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }
    }

    /// The AutoPilot window: source card, diagnosis, recommended pipeline (each step can be unticked), target result.
    public class AutoPilotForm : Form
    {
        public AutoPilotReport Report;
        readonly Job job;
        readonly Panel body;
        readonly Label status;
        readonly FlatBtn bApply,bConvert;
        public bool ConvertNow;
        readonly List<CheckBox> stepChecks = new List<CheckBox>();
        Image thumbImage;
        protected override void OnFormClosed(FormClosedEventArgs e) { cancel = true; if (thumbImage != null) thumbImage.Dispose(); base.OnFormClosed(e); }
        volatile bool cancel;

        public AutoPilotForm(Job job)
        {
            this.job = job;
            Text = "FFmpeg Forge Lite — Forge AutoPilot";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; var area = Screen.FromPoint(Cursor.Position).WorkingArea; ClientSize = new Size(Math.Min(Theme.S(660), area.Width - 40), Math.Min(Theme.S(820), area.Height - 80));
            MinimumSize = new Size(Theme.S(520), Theme.S(520));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            var foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(64), BackColor = Theme.Side, Padding = new Padding(Theme.S(18), Theme.S(12), Theme.S(18), Theme.S(12)) };
            bApply = new FlatBtn("Review repair preview") { Dock = DockStyle.Right, Width = Theme.S(210), Enabled = false, Primary = true };
            var bClose = new FlatBtn("Close") { Dock = DockStyle.Left, Width = Theme.S(110) };
            bConvert = new FlatBtn("Apply and convert") { Dock = DockStyle.Right, Width = Theme.S(150), Enabled=false };
            foot.Controls.Add(bConvert); foot.Controls.Add(bApply); foot.Controls.Add(bClose);
            bClose.Click += (s, e) => Close();
            bApply.Click += (s, e) => { Collect(); DialogResult = DialogResult.OK; Close(); };
            bConvert.Click += (s,e)=>{Collect();ConvertNow=true;DialogResult=DialogResult.OK;Close();};
            body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Bg, Padding = new Padding(Theme.S(18)) };
            status = new Label { Dock = DockStyle.Top, Height = Theme.S(30), ForeColor = Theme.Muted, Text = "Analysing " + Path.GetFileName(job.Path) + "…", TextAlign = ContentAlignment.MiddleLeft };
            Controls.Add(body); Controls.Add(foot);
            body.Controls.Add(status);
            FormClosed += (s, e) => cancel = true;
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this); }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!File.Exists(job.Path)) { status.Text="Source file is missing.";return; }
            new Thread(() =>
            {
                var r = AutoPilot.Analyze(job, t => { try { BeginInvoke((Action)(() => status.Text = t)); } catch { } }, () => cancel);
                try { BeginInvoke((Action)(() => Show(r))); } catch { }
            }) { IsBackground = true }.Start();
        }

        Panel Card(string title)
        {
            var c = new CardTable { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, BackColor = Theme.Panel, Padding = new Padding(Theme.S(18), Theme.S(14), Theme.S(18), Theme.S(16)), Margin = new Padding(0, 0, 0, Theme.S(14)) };
            c.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            if (title != null) c.Controls.Add(new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI Semibold", 13f), ForeColor = Theme.Text, Margin = new Padding(0, 0, 0, Theme.S(10)) });
            var host = new Panel { Dock = DockStyle.Top, Height = Theme.S(14), BackColor = Theme.Bg };
            return c;
        }

        void Show(AutoPilotReport r)
        {
            if (IsDisposed || r == null) return;
            Report = r;
            body.SuspendLayout();
            body.Controls.Clear();
            var stack = new List<Control>();
            if (r.Error != null) { status.Text = "AutoPilot: " + r.Error; body.Controls.Add(status); body.ResumeLayout(); return; }
            // header + source card
            var head = Card(null);
            head.Controls.Add(new Label { Text = "Forge AutoPilot", AutoSize = true, Font = new Font("Segoe UI Semibold", 17f), ForeColor = Theme.Text });
            head.Controls.Add(new Label { Text = r.Native10?"Native 10-bit code-domain measurements; no calibrated defect scores":"Sample-based SDR diagnostics; review proposed repairs visually", MaximumSize = new Size(Theme.S(520), 0), AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, Theme.S(2), 0, Theme.S(12)) });
            var src = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top, BackColor = Theme.Panel };
            var pic = new PictureBox { Width = Theme.S(170), Height = Theme.S(110), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Card, Margin = new Padding(0, 0, Theme.S(14), 0) };
            try { if (r.Thumb != null) using (var ms = new MemoryStream(r.Thumb)) using (var im = Image.FromStream(ms)) pic.Image = thumbImage = new Bitmap(im); } catch { }
            var info = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, BackColor = Theme.Panel, WrapContents = false };
            info.Controls.Add(new Label { Text = Path.GetFileName(r.File), AutoSize = true, MaximumSize = new Size(Theme.S(360), 0), Font = new Font("Segoe UI Semibold", 12f), ForeColor = Theme.Text });
            info.Controls.Add(new Label { Text = r.Specs, AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, Theme.S(6), 0, 0) });
            info.Controls.Add(new Label { Text = r.Notes, AutoSize = true, MaximumSize = new Size(Theme.S(360), 0), ForeColor = Theme.Muted, Margin = new Padding(0, Theme.S(4), 0, 0) });
            info.Controls.Add(new Label { Text = "Source type: " + Restoration.SourceNames[Array.IndexOf(Restoration.SourceKeys, r.SourceGuess == "custom" ? "custom" : r.SourceGuess)].Replace("Custom", "general"), AutoSize = true, ForeColor = Theme.Cyan, Margin = new Padding(0, Theme.S(4), 0, 0) });
            src.Controls.Add(pic, 0, 0); src.Controls.Add(info, 1, 0);
            head.Controls.Add(src);
            stack.Add(head);
            // diagnosis
            var diag = Card("Source diagnosis");
            if(r.Native10){
                diag.Controls.Add(new Label{Text=r.AnalysisDomain+"\n"+r.Raw+"\nSigma and flicker are sampled luma-code estimates, not quality scores.",MaximumSize=new Size(Theme.S(520),0),AutoSize=true,ForeColor=Theme.Text});
            }else foreach (var kv in new[] { new KeyValuePair<string, int>("Digital noise", r.Noise), new KeyValuePair<string, int>("Blur", r.Blur), new KeyValuePair<string, int>("Compression artefacts", r.Compression),
                                       new KeyValuePair<string, int>("Instability", r.Instability), new KeyValuePair<string, int>("Colour defects", r.Color), new KeyValuePair<string, int>("Flicker", r.Flicker) })
                diag.Controls.Add(new ScoreBar(kv.Key, kv.Value) { Dock = DockStyle.Top, Width = Theme.S(540), Margin = new Padding(0, 0, 0, Theme.S(6)) });
            stack.Add(diag);
            // pipeline
            var pipe = Card("Recommended pipeline");
            int n = 1;
            foreach (var st in r.Steps)
            {
                var cb = new CheckBox { Text = n++ + "   " + st.Title, Checked = st.On, AutoSize = true, Font = new Font("Segoe UI", 11.5f), ForeColor = Theme.Text, Tag = st, Margin = new Padding(0, Theme.S(4), 0, 0) };
                if (st.Key == "stab") { cb.Checked = false; cb.Enabled = r.StabilizationAvailable; }
                if(st.Key=="scale")cb.Enabled=r.ScaleRecommended;
                stepChecks.Add(cb);
                pipe.Controls.Add(cb);
                pipe.Controls.Add(new Label { Text = st.Detail, AutoSize = true, MaximumSize = new Size(Theme.S(520), 0), ForeColor = Theme.Muted, Margin = new Padding(Theme.S(30), 0, 0, Theme.S(2)) });
            }
            stack.Add(pipe);
            // target
            var tgt = Card(null);
            tgt.Controls.Add(new Label { Text = r.TargetH>job.Height?"Recommended target (optional FSR)":"Source resolution (unchanged)", AutoSize = true, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 10.5f) });
            tgt.Controls.Add(new Label { Text = r.TargetW + " × " + r.TargetH, AutoSize = true, Font = new Font("Segoe UI Semibold", 26f), ForeColor = Theme.Text, Margin = new Padding(0, Theme.S(4), 0, Theme.S(4)) });
            tgt.Controls.Add(new Label { Text = new[] { "Light restoration", "Balanced restoration", "Strong restoration" }[r.Restore.Strength] + " · preview only" + (r.Restore.Grain == 1 ? " · grain kept" : ""), AutoSize = true, ForeColor = Theme.Text, Font = new Font("Segoe UI", 11f) });
            stack.Add(tgt);
            for (int i = stack.Count - 1; i >= 0; i--) body.Controls.Add(stack[i]);
            body.ResumeLayout(true);
            bApply.Enabled = true; bConvert.Enabled=true;
        }

        static byte[] ReadAll(Stream s) { using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); } }

        void Collect()
        {
            if (Report == null) return;
            foreach (var cb in stepChecks) ((AutoPilotStep)cb.Tag).On = cb.Checked;
            Func<string, bool> on = k => Report.Steps.Any(s => s.Key == k && s.On);
            var re = Report.Restore;
            if(Report.Native10){re.Denoise=on("denoise10");re.Deband=on("deband10");re.AutoDeint=false;re.Source="custom";return;}
            if (!on("clean")) { re.Deblock = re.Denoise = re.Repair = re.Dust = re.Vhs = re.Deflicker = re.Deband = re.Moire = re.ChromaAb = false; }
            re.Color = on("color") && re.Color;
            re.Stabilize = Report.StabilizationAvailable&&on("stab");
            re.AutoDeint = on("deint");
            Report.UseQtgmc=re.AutoDeint&&Report.QtgmcRecommended;Report.UseScale=Report.ScaleRecommended&&on("scale");
            re.Source = "custom"; // preserve the measured choices in the repair preview
        }
    }
}
