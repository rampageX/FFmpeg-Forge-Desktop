using System;
using System.Collections.Generic;
using System.Linq;
namespace FFmpegForge { internal static class LabGrain {
        static List<KeyValuePair<double, Dictionary<string, double>>> NoiseTrack(string path, Job plan, Func<bool> cancel)
        {
            var r = new List<KeyValuePair<double, Dictionary<string, double>>>();
            int w = 480, h = Math.Max(16, (int)Math.Round(480.0 * plan.Height / Math.Max(1, plan.Width) / 2) * 2);
            var psi = new System.Diagnostics.ProcessStartInfo(Runner.FFmpeg, "-hide_banner -nostdin -loglevel error -i " + ("\""+path+"\"") + " -map 0:v:0 -an -sn -dn -vf \"setpts=N/(" + plan.FpsNum + "/" + plan.FpsDen +
                                                                ")/TB,fps=2,scale=" + w + ":" + h + ",format=gray\" -f rawvideo -") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                p.ErrorDataReceived += (o, e) => { };
                p.BeginErrorReadLine();
                var st = p.StandardOutput.BaseStream;
                var buf = new byte[w * h];
                int k = 0;
                while (true)
                {
                    if (cancel()) { try { p.Kill(); } catch { } break; }
                    int got = 0;
                    while (got < buf.Length) { int n = st.Read(buf, got, buf.Length - got); if (n <= 0) break; got += n; }
                    if (got < buf.Length) break;
                    var d = new Dictionary<string, double>();
                    d["noise"] = AutoPilot.NoiseSigma(buf, w, h);
                    r.Add(new KeyValuePair<double, Dictionary<string, double>>(k / 2.0, d));
                    k++;
                }
                try { p.WaitForExit(5000); } catch { }
            }
            return r;
        }

        /// Median Immerkaer noise sigma of a file (2 grey frames per second, 480 px wide).
        public static double NoiseOf(string path, int srcW, int srcH, Func<bool> cancel) { double mx; return NoiseOf(path, srcW, srcH, cancel, out mx); }

        public static double NoiseOf(string path, int srcW, int srcH, Func<bool> cancel, out double max)
        {
            var p = new Job { Width = srcW, Height = srcH, FpsNum = 25, FpsDen = 1 };
            var j = new Job { Path = path }; Runner.Probe(j);
            if (j.FpsNum > 0 && j.FpsDen > 0) { p.FpsNum = j.FpsNum; p.FpsDen = j.FpsDen; }
            var t = NoiseTrack(path, p, cancel).Select(x => x.Value["noise"]).ToList();
            max = t.Count > 0 ? t.Max() : double.NaN;
            return Median(t);
        }

        static double Median(List<double> v) { if (v.Count == 0) return double.NaN; v.Sort(); return v[v.Count / 2]; }

}
}
