using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    /// 4.1 Forge Toolbox back end: FFmpeg / ffprobe measurements and the commands of the toolbox tools
    /// (scenes, silences, crop, chapters, metadata, GIF / WebP / stickers, contact sheets, thumbnails,
    /// proxies, audio sync, VR / 3D, EXR / DPX, reports, broadcast compliance). Everything runs FFmpeg.
    public class Chapter { public double Start, End; public string Title = ""; }

    public static class Toolkit
    {
        static readonly Regex CropRx = new Regex(@"crop=(\d+):(\d+):(\d+):(\d+)");

        // ------------------------------------------------------------------ black bars
        /// Black bars: cropdetect on 12 points of the video; the union of the detected pictures (never cuts the image).
        public static bool CropDetect(Job j, out int w, out int h, out int x, out int y, Func<bool> cancel = null)
        {
            w = h = x = y = 0;
            if (j.Width <= 0 || j.Height <= 0) return false;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = 0, y1 = 0, found = 0;
            double dur = j.Duration > 1 ? j.Duration : 1;
            for (int i = 0; i < 12; i++)
            {
                CheckCancel(cancel);
                double t = Math.Min(Math.Max(0, dur - 0.5), dur * (i + 0.5) / 12.0);
                string o = Fx.Capture("-loglevel info -ss " + Fx.F(t) + " -i " + Fx.Q(j.Path) + " -map 0:v:0 -frames:v 12 -vf cropdetect=limit=24:round=2:reset=0 -an -f null -", 60000);
                var ms = CropRx.Matches(o);
                if (ms.Count == 0) continue;
                var m = ms[ms.Count - 1];
                CheckCancel(cancel);
                int cw = int.Parse(m.Groups[1].Value), ch = int.Parse(m.Groups[2].Value), cx = int.Parse(m.Groups[3].Value), cy = int.Parse(m.Groups[4].Value);
                if (cw < 16 || ch < 16 || cx < 0 || cy < 0 || cx + cw > j.Width || cy + ch > j.Height) continue;   // black frame
                x0 = Math.Min(x0, cx); y0 = Math.Min(y0, cy); x1 = Math.Max(x1, cx + cw); y1 = Math.Max(y1, cy + ch); found++;
            }
            if (found == 0) return false;
            x = x0 & ~1; y = y0 & ~1; w = Math.Min(j.Width - x, (x1 - x + 1) & ~1); h = Math.Min(j.Height - y, (y1 - y + 1) & ~1);
            return w > 0 && h > 0 && (w < j.Width - 3 || h < j.Height - 3);
        }

        public static string CropFilter(Job j)
        {
            int w, h, x, y;
            return CropDetect(j, out w, out h, out x, out y) ? "crop=" + w + ":" + h + ":" + x + ":" + y : null;
        }

        // ------------------------------------------------------------------ scenes / silences / black / freeze
        static readonly Regex ScdRx = new Regex(@"lavfi\.scd\.score:\s*([\d.]+),\s*lavfi\.scd\.time:\s*([\d.]+)");

        /// Scene changes (FFmpeg scdet on a 320 px copy). threshold: 0..100 (10 = default, lower = more cuts).
        public static List<KeyValuePair<double, double>> Scenes(string path, double threshold, double minGap, Func<bool> cancel, Action<double> prog)
        {
            var j = Fx.Info(path);
            var r = new List<KeyValuePair<double, double>>();
            if (!j.Probed || !j.HasVideo) throw new InvalidOperationException("No readable video stream.");
            CheckCancel(cancel);
            int code = Fx.Scan("-loglevel info -i " + Fx.Q(path) + " -map 0:v:0 -an -sn -vf \"scale=320:-2,scdet=t=" + Fx.F(threshold) + "\" -f null -", l =>
            {
                var m = ScdRx.Match(l);
                if (!m.Success) return;
                double t = Fx.D(m.Groups[2].Value), sc = Fx.D(m.Groups[1].Value);
                lock (r) { if (r.Count == 0 || t - r[r.Count - 1].Key >= minGap) r.Add(new KeyValuePair<double, double>(t, sc)); }
            }, cancel, prog, j.Duration);
            CheckCancel(cancel);
            if (code != 0) throw new InvalidOperationException("FFmpeg analysis failed (exit " + code + ").");
            return r;
        }

        static readonly Regex SilStart = new Regex(@"silence_start:\s*(-?[\d.]+)"), SilEnd = new Regex(@"silence_end:\s*([\d.]+)");

        public static List<KeyValuePair<double, double>> Silences(string path, double noiseDb, double minDur, Func<bool> cancel, Action<double> prog)
        {
            var j = Fx.Info(path);
            var r = new List<KeyValuePair<double, double>>();
            double start = double.NaN;
            if (!j.Probed || !j.HasAudio) throw new InvalidOperationException("No readable audio stream.");
            CheckCancel(cancel);
            int code = Fx.Scan("-loglevel info -i " + Fx.Q(path) + " -map 0:a:0 -vn -sn -af silencedetect=n=" + Fx.F(noiseDb) + "dB:d=" + Fx.F(minDur) + " -f null -", l =>
            {
                var a = SilStart.Match(l); if (a.Success) { start = Math.Max(0, Fx.D(a.Groups[1].Value)); return; }
                var b = SilEnd.Match(l); if (b.Success && !double.IsNaN(start)) { lock (r) r.Add(new KeyValuePair<double, double>(start, Fx.D(b.Groups[1].Value))); start = double.NaN; }
            }, cancel, prog, j.Duration);
            CheckCancel(cancel);
            if (code != 0) throw new InvalidOperationException("FFmpeg analysis failed (exit " + code + ").");
            if (!double.IsNaN(start) && j.Duration > start) r.Add(new KeyValuePair<double, double>(start, j.Duration));
            return r;
        }


        public static void CheckCancel(Func<bool> cancel)
        {
            if(cancel!=null && cancel()) throw new OperationCanceledException();
        }

        public static List<Chapter> ReadChapters(string path)
        {
            var d=MiniJson.Parse(Fx.Probe("-show_chapters -of json "+Fx.Q(path))) as Dictionary<string,object>;
            object raw;
            if(d==null || !d.TryGetValue("chapters",out raw) || !(raw is List<object>)) throw new InvalidOperationException("Chapter probe failed.");
            var r=new List<Chapter>();
            foreach(var ch in (List<object>)raw) {
                double a=MiniJson.Num(ch,"start_time",double.NaN), b=MiniJson.Num(ch,"end_time",double.NaN);
                if(!(a>=0 && b>a && !double.IsInfinity(b))) throw new InvalidOperationException("Invalid chapter time.");
                var map=ch as Dictionary<string,object>;object tags;
                r.Add(new Chapter {Start=a,End=b,Title=map!=null&&map.TryGetValue("tags",out tags)?(MiniJson.Str(tags,"title")??MiniJson.Str(tags,"TITLE")??""):""});
            }
            return r;
        }

        // Read-only technical inventory; no unsupported loudness or compliance claims.
        public static string Inventory(string path)
        {
            string json=Fx.Probe("-show_format -show_streams -show_chapters -of json "+Fx.Q(path));
            var d=MiniJson.Parse(json) as Dictionary<string,object>;
            if(d==null || !d.ContainsKey("streams") || !d.ContainsKey("format")) throw new InvalidOperationException("Invalid or oversized technical inventory.");
            return MiniJson.Write(d,true);
        }
    }
}
