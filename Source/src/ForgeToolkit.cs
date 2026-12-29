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
    public static class Fx
    {
        public static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        public static string F(double v) { return v.ToString("0.######", IC); }
        public static string Q(string s) { return Installers.QuoteArg(s); }
        public static double D(string s) { double v; return double.TryParse((s ?? "").Trim(), NumberStyles.Float, IC, out v) ? v : double.NaN; }

        public static string TempDir(string sub)
        {
            string d = Path.Combine(Path.GetTempPath(), "FFmpegForge", sub);
            Directory.CreateDirectory(d);
            return d;
        }
        /// Seek option before "-i". 5.1: nothing at 0: with "-ss 0" FFmpeg gives no picture at all for a JPEG file.
        public static string At(double t) { return t > 0.0005 ? "-ss " + Formats.Inv6(t) + " " : ""; }
        public static string Temp(string sub, string ext) { return Path.Combine(TempDir(sub), Guid.NewGuid().ToString("N").Substring(0, 10) + ext); }

        /// A new file next to the source: "name (tag).ext", "name (tag) 2.ext"…
        public static string OutPath(string src, string tag, string ext, string dir = null)
        {
            string d = dir ?? Path.GetDirectoryName(Path.GetFullPath(src));
            string n = Path.GetFileNameWithoutExtension(src) + (string.IsNullOrEmpty(tag) ? "" : " (" + tag + ")");
            string p = Path.Combine(d, n + ext);
            for (int i = 2; File.Exists(p) || Directory.Exists(p); i++) p = Path.Combine(d, n + " " + i + ext);
            return p;
        }

        /// A path written inside a filter argument (movie=, subtitles=, lut3d=…): forward slashes, escaped colon / quote.
        public static string FilterPath(string p) { return p.Replace("\\", "/").Replace(":", "\\:").Replace("'", "\\'"); }

        public static string Capture(string args, int timeoutMs = 600000) { return Runner.RunCapture(Runner.FFmpeg, "-hide_banner -nostdin " + args, timeoutMs); }
        public static string Probe(string args, int timeoutMs = 60000) { return Runner.RunCapture(Runner.FFprobe, "-v error " + args, timeoutMs); }

        /// FFmpeg with progress (expected = seconds of output), log lines and cancellation. Returns the exit code.
        public static int Run(string args, double expected, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            return Runner.Run(Runner.FFmpeg, "-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats " + args, expected,
                prog ?? (p => { }), log ?? (l => { }), cancel ?? (() => false), out err);
        }

        /// FFmpeg with every stderr line given to a parser (analysis filters print at info level).
        public static int Scan(string args, Action<string> line, Func<bool> cancel, Action<double> prog = null, double expected = 0)
        {
            var psi = new ProcessStartInfo(Runner.FFmpeg, "-hide_banner -nostdin -nostats -progress pipe:1 " + args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, StandardErrorEncoding = Encoding.UTF8 };
            using (var p = new Process { StartInfo = psi })
            {
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) line(e.Data); };
                p.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null || prog == null || expected <= 0) return;
                    if (e.Data.StartsWith("out_time_us=")) { long us; if (long.TryParse(e.Data.Substring(12), out us) && us > 0) prog(Math.Min(1, us / 1e6 / expected)); }
                };
                p.Start(); p.BeginErrorReadLine(); p.BeginOutputReadLine();
                while (!p.WaitForExit(250)) if (cancel != null && cancel()) { try { p.Kill(); } catch { } return -1; }
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        static int scriptStyle = -1;
        /// The filter graph read from a file: "-/filter_complex file" (FFmpeg 7.1+) or "-filter_complex_script file" (older builds).
        public static string GraphFile(string path)
        {
            if (scriptStyle < 0) scriptStyle = Runner.RunCapture(Runner.FFmpeg, "-hide_banner -h long", 20000).Contains("filter_complex_script") ? 0 : 1;
            return (scriptStyle == 0 ? "-filter_complex_script " : "-/filter_complex ") + Q(path);
        }

        public static Job Info(string path) { var j = new Job { Path = path }; Runner.Probe(j); return j; }

        public static string Time(double s, bool ms = true)
        {
            if (double.IsNaN(s) || s < 0) s = 0;
            var t = TimeSpan.FromSeconds(s);
            return ((int)t.TotalHours).ToString("00") + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") + (ms ? "." + t.Milliseconds.ToString("000") : "");
        }

        public static double ParseTime(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return double.NaN;
            var parts = s.Split(':');
            double t = 0;
            foreach (var p in parts) { double v = D(p); if (double.IsNaN(v)) return double.NaN; t = t * 60 + v; }
            return t;
        }

        public static string Esc(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("'", "\\'").Replace(":", "\\:").Replace("%", "\\%"); }
        public static string Html(string s) { return System.Security.SecurityElement.Escape(s ?? ""); }
    }

    public class Chapter { public double Start, End; public string Title = ""; }

    public static class Toolkit
    {
        static readonly Regex CropRx = new Regex(@"crop=(\d+):(\d+):(\d+):(\d+)");

        // ------------------------------------------------------------------ black bars
        /// Black bars: cropdetect on 12 points of the video; the union of the detected pictures (never cuts the image).
        public static bool CropDetect(Job j, out int w, out int h, out int x, out int y)
        {
            w = h = x = y = 0;
            if (j.Width <= 0 || j.Height <= 0) return false;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = 0, y1 = 0, found = 0;
            double dur = j.Duration > 1 ? j.Duration : 1;
            for (int i = 0; i < 12; i++)
            {
                double t = dur * (i + 0.5) / 12.0;
                string o = Fx.Capture("" + Fx.At(t) + "-i " + Fx.Q(j.Path) + " -map 0:v:0 -frames:v 12 -vf cropdetect=limit=24:round=2:reset=0 -an -f null -", 60000);
                var ms = CropRx.Matches(o);
                if (ms.Count == 0) continue;
                var m = ms[ms.Count - 1];
                int cw = int.Parse(m.Groups[1].Value), ch = int.Parse(m.Groups[2].Value), cx = int.Parse(m.Groups[3].Value), cy = int.Parse(m.Groups[4].Value);
                if (cw < 16 || ch < 16) continue;   // black frame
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
            Fx.Scan("-i " + Fx.Q(path) + " -map 0:v:0 -an -sn -vf \"scale=320:-2,scdet=t=" + Fx.F(threshold) + "\" -f null -", l =>
            {
                var m = ScdRx.Match(l);
                if (!m.Success) return;
                double t = Fx.D(m.Groups[2].Value), sc = Fx.D(m.Groups[1].Value);
                lock (r) { if (r.Count == 0 || t - r[r.Count - 1].Key >= minGap) r.Add(new KeyValuePair<double, double>(t, sc)); }
            }, cancel, prog, j.Duration);
            return r;
        }

        static readonly Regex SilStart = new Regex(@"silence_start:\s*(-?[\d.]+)"), SilEnd = new Regex(@"silence_end:\s*([\d.]+)");

        public static List<KeyValuePair<double, double>> Silences(string path, double noiseDb, double minDur, Func<bool> cancel, Action<double> prog)
        {
            var j = Fx.Info(path);
            var r = new List<KeyValuePair<double, double>>();
            double start = double.NaN;
            Fx.Scan("-i " + Fx.Q(path) + " -map 0:a:0 -vn -sn -af silencedetect=n=" + Fx.F(noiseDb) + "dB:d=" + Fx.F(minDur) + " -f null -", l =>
            {
                var a = SilStart.Match(l); if (a.Success) { start = Math.Max(0, Fx.D(a.Groups[1].Value)); return; }
                var b = SilEnd.Match(l); if (b.Success && !double.IsNaN(start)) { lock (r) r.Add(new KeyValuePair<double, double>(start, Fx.D(b.Groups[1].Value))); start = double.NaN; }
            }, cancel, prog, j.Duration);
            if (!double.IsNaN(start) && j.Duration > start) r.Add(new KeyValuePair<double, double>(start, j.Duration));
            return r;
        }

        static readonly Regex BlackRx = new Regex(@"black_start:([\d.]+)\s+black_end:([\d.]+)");
        static readonly Regex FreezeS = new Regex(@"freeze_start:\s*([\d.]+)"), FreezeE = new Regex(@"freeze_end:\s*([\d.]+)");

        public class Analysis
        {
            public List<KeyValuePair<double, double>> Black = new List<KeyValuePair<double, double>>(), Freeze = new List<KeyValuePair<double, double>>(), Silence = new List<KeyValuePair<double, double>>();
            public double YMin = 255, YMax = 0, YAvg, SatMax, BrngPct; public int Frames;
            public double Lufs = double.NaN, Lra = double.NaN, TruePeak = double.NaN;
            public int SceneCount;
        }

        static readonly Regex StatsRx = new Regex(@"lavfi\.signalstats\.(YMIN|YMAX|YAVG|SATMAX|BRNG)=([\d.]+)");

        /// One decoding pass: black / freeze frames, signal levels (signalstats on a 640 px copy), loudness (EBU R128), silences.
        public static Analysis Analyse(Job j, bool video, bool audio, Func<bool> cancel, Action<double> prog)
        {
            var a = new Analysis();
            var sb = new StringBuilder("-i " + Fx.Q(j.Path));
            string fc = "";
            if (video && j.HasVideo) fc += "[0:v:0]scale=640:-2:flags=fast_bilinear,blackdetect=d=0.4:pix_th=0.10,freezedetect=n=-60dB:d=2,signalstats,metadata=mode=print[vo]";
            if (audio && j.HasAudio) fc += (fc.Length > 0 ? ";" : "") + "[0:a:0]ebur128=peak=true:framelog=quiet,silencedetect=n=-50dB:d=2[ao]";
            if (fc.Length == 0) return a;
            sb.Append(" -filter_complex \"" + fc + "\"");
            if (fc.Contains("[vo]")) sb.Append(" -map \"[vo]\" -f null -");
            if (fc.Contains("[ao]")) sb.Append(" -map \"[ao]\" -f null -");
            double fs = double.NaN, ss = double.NaN; double ySum = 0; long brngN = 0;
            bool summary = false;
            Fx.Scan(sb.ToString(), l =>
            {
                var m = BlackRx.Match(l); if (m.Success) { a.Black.Add(new KeyValuePair<double, double>(Fx.D(m.Groups[1].Value), Fx.D(m.Groups[2].Value))); return; }
                m = FreezeS.Match(l); if (m.Success) { fs = Fx.D(m.Groups[1].Value); return; }
                m = FreezeE.Match(l); if (m.Success) { if (!double.IsNaN(fs)) a.Freeze.Add(new KeyValuePair<double, double>(fs, Fx.D(m.Groups[1].Value))); fs = double.NaN; return; }
                m = SilStart.Match(l); if (m.Success) { ss = Fx.D(m.Groups[1].Value); return; }
                m = SilEnd.Match(l); if (m.Success) { if (!double.IsNaN(ss)) a.Silence.Add(new KeyValuePair<double, double>(Math.Max(0, ss), Fx.D(m.Groups[1].Value))); ss = double.NaN; return; }
                m = StatsRx.Match(l);
                if (m.Success)
                {
                    double v = Fx.D(m.Groups[2].Value);
                    switch (m.Groups[1].Value)
                    {
                        case "YMIN": a.YMin = Math.Min(a.YMin, v); a.Frames++; break;
                        case "YMAX": a.YMax = Math.Max(a.YMax, v); break;
                        case "YAVG": ySum += v; break;
                        case "SATMAX": a.SatMax = Math.Max(a.SatMax, v); break;
                        case "BRNG": if (v > 0.01) brngN++; break;
                    }
                    return;
                }
                if (l.Contains("Summary:")) summary = true;
                if (summary)
                {
                    string t = l.Trim();
                    if (t.StartsWith("I:")) a.Lufs = Fx.D(t.Substring(2).Replace("LUFS", ""));
                    else if (t.StartsWith("LRA:")) a.Lra = Fx.D(t.Substring(4).Replace("LU", ""));
                    else if (t.StartsWith("Peak:")) a.TruePeak = Fx.D(t.Substring(5).Replace("dBFS", ""));
                }
            }, cancel, prog, j.Duration);
            if (a.Frames > 0) { a.YAvg = ySum / a.Frames; a.BrngPct = 100.0 * brngN / a.Frames; }
            if (a.Frames == 0) a.YMin = 0;
            return a;
        }

        // ------------------------------------------------------------------ cutting
        /// Splits a video at the given times. copy = stream copy (cuts on the nearest keyframe); otherwise re-encoded with keyframes on the cuts.
        public static string Split(string path, List<double> cuts, bool copy, string outDir, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            var j = Fx.Info(path);
            Directory.CreateDirectory(outDir);
            string ext = Path.GetExtension(path); if (string.IsNullOrEmpty(ext) || copy == false) ext = copy ? ".mkv" : ".mp4";
            string pattern = Path.Combine(outDir, Path.GetFileNameWithoutExtension(path) + " - %03d" + ext);
            string times = string.Join(",", cuts.Where(c => c > 0.05 && c < j.Duration - 0.05).Select(c => Fx.F(c)).ToArray());
            if (times.Length == 0) { err = "No cut inside the video."; return null; }
            string enc = copy ? "-c copy -map 0 -map -0:d?" : "-map 0:v:0 -map 0:a? -c:v libx264 -crf 18 -preset medium -pix_fmt yuv420p -c:a aac -b:a 192k -force_key_frames " + times;
            int code = Fx.Run("-i " + Fx.Q(path) + " " + enc + " -f segment -segment_times " + times + " -reset_timestamps 1 " + Fx.Q(pattern), j.Duration, prog, log, cancel, out err);
            return code == 0 ? outDir : null;
        }

        /// Removes the silent passages (keeps 'pad' seconds around the sound).
        public static string CutSilences(string path, List<KeyValuePair<double, double>> sil, double pad, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            var j = Fx.Info(path);
            var keep = new List<KeyValuePair<double, double>>();
            double t = 0;
            foreach (var s in sil.OrderBy(x => x.Key))
            {
                double a = s.Key + pad, b = s.Value - pad;
                if (b - a < 0.2) continue;
                if (a > t) keep.Add(new KeyValuePair<double, double>(t, a));
                t = b;
            }
            if (j.Duration > t) keep.Add(new KeyValuePair<double, double>(t, j.Duration));
            if (keep.Count == 0) { err = "Nothing would be left."; return null; }
            string sel = string.Join("+", keep.Select(k => "between(t," + Fx.F(k.Key) + "," + Fx.F(k.Value) + ")").ToArray());
            string scr = Fx.Temp("toolbox", ".txt");
            bool v = j.HasVideo && j.Kind == MediaKind.Video;
            string fc = (v ? "[0:v:0]select='" + sel + "',setpts=N/FRAME_RATE/TB[v];" : "") + "[0:a:0]aselect='" + sel + "',asetpts=N/SR/TB[a]";
            File.WriteAllText(scr, fc);
            string o = Fx.OutPath(path, "no silences", v ? ".mp4" : ".m4a");
            double total = keep.Sum(k => k.Value - k.Key);
            int code = Fx.Run("-i " + Fx.Q(path) + " " + Fx.GraphFile(scr) + (v ? " -map \"[v]\" -c:v libx264 -crf 18 -preset medium -pix_fmt yuv420p" : "") + " -map \"[a]\" -c:a aac -b:a 192k " + Fx.Q(o), total, prog, log, cancel, out err);
            try { File.Delete(scr); } catch { }
            return code == 0 ? o : null;
        }

        // ------------------------------------------------------------------ chapters
        public static List<Chapter> ReadChapters(string path)
        {
            var r = new List<Chapter>();
            string o = Fx.Probe("-show_chapters -of default=nw=1 " + Fx.Q(path));
            Chapter c = null;
            foreach (var raw in o.Split('\n'))
            {
                string l = raw.Trim();
                if (l.StartsWith("start_time=")) { c = new Chapter { Start = Fx.D(l.Substring(11)) }; r.Add(c); }
                else if (c != null && l.StartsWith("end_time=")) c.End = Fx.D(l.Substring(9));
                else if (c != null && l.StartsWith("TAG:title=")) c.Title = l.Substring(10);
            }
            return r;
        }

        public static string FfMetadata(List<Chapter> ch, double duration)
        {
            var sb = new StringBuilder(";FFMETADATA1\n");
            var list = ch.OrderBy(c => c.Start).ToList();
            for (int i = 0; i < list.Count; i++)
            {
                double end = i + 1 < list.Count ? list[i + 1].Start : (duration > list[i].Start ? duration : list[i].Start + 1);
                sb.Append("[CHAPTER]\nTIMEBASE=1/1000\nSTART=" + (long)Math.Round(list[i].Start * 1000) + "\nEND=" + (long)Math.Round(end * 1000) + "\ntitle=" +
                          (list[i].Title ?? "").Replace("\\", "\\\\").Replace("=", "\\=").Replace(";", "\\;").Replace("#", "\\#").Replace("\n", " ") + "\n");
            }
            return sb.ToString();
        }

        /// Writes the chapters into a copy of the file (stream copy, every track kept).
        public static string WriteChapters(string path, List<Chapter> ch, string outPath, Action<string> log, out string err)
        {
            var j = Fx.Info(path);
            string meta = Fx.Temp("toolbox", ".txt");
            File.WriteAllText(meta, FfMetadata(ch, j.Duration), new UTF8Encoding(false));
            int code = Fx.Run("-i " + Fx.Q(path) + " -f ffmetadata -i " + Fx.Q(meta) + " -map 0 -map_metadata 0 -map_chapters 1 -c copy " + Fx.Q(outPath), j.Duration, null, log, null, out err);
            try { File.Delete(meta); } catch { }
            return code == 0 ? outPath : null;
        }

        public static string ChaptersToText(List<Chapter> ch)
        {
            var sb = new StringBuilder();
            int i = 1;
            foreach (var c in ch.OrderBy(x => x.Start)) { sb.Append("CHAPTER" + i.ToString("00") + "=" + Fx.Time(c.Start) + "\nCHAPTER" + i.ToString("00") + "NAME=" + c.Title + "\n"); i++; }
            return sb.ToString();
        }

        /// Chapters from OGM text (CHAPTERxx=), YouTube-style lines ("0:00 Intro") or an FFmpeg metadata file.
        public static List<Chapter> ParseChapterText(string text)
        {
            var r = new List<Chapter>();
            var lines = text.Replace("\r", "").Split('\n');
            if (text.StartsWith(";FFMETADATA"))
            {
                Chapter c = null; double tb = 0.001;
                foreach (var l in lines)
                {
                    if (l == "[CHAPTER]") { c = new Chapter(); r.Add(c); tb = 0.001; }
                    else if (c != null && l.StartsWith("TIMEBASE=")) { var p = l.Substring(9).Split('/'); if (p.Length == 2) tb = Fx.D(p[0]) / Fx.D(p[1]); }
                    else if (c != null && l.StartsWith("START=")) c.Start = Fx.D(l.Substring(6)) * tb;
                    else if (c != null && l.StartsWith("title=")) c.Title = l.Substring(6);
                }
                return r;
            }
            var ogm = new Regex(@"^CHAPTER(\d+)=(.+)$"); var ogn = new Regex(@"^CHAPTER(\d+)NAME=(.*)$");
            var yt = new Regex(@"^\s*((?:\d+:)?\d{1,2}:\d{2}(?:\.\d+)?)\s*[-–]?\s*(.*)$");
            var byNum = new Dictionary<string, Chapter>();
            foreach (var l in lines)
            {
                var m = ogm.Match(l);
                if (m.Success) { var c = new Chapter { Start = Fx.ParseTime(m.Groups[2].Value) }; byNum[m.Groups[1].Value] = c; r.Add(c); continue; }
                m = ogn.Match(l);
                if (m.Success) { Chapter c; if (byNum.TryGetValue(m.Groups[1].Value, out c)) c.Title = m.Groups[2].Value; continue; }
                m = yt.Match(l);
                if (m.Success) { double t = Fx.ParseTime(m.Groups[1].Value); if (!double.IsNaN(t)) r.Add(new Chapter { Start = t, Title = m.Groups[2].Value.Trim() }); }
            }
            return r.Where(c => !double.IsNaN(c.Start)).ToList();
        }

        /// Smart chapters: scene changes and long pauses, at least minLen seconds apart; titled from subtitles when the file
        /// (or a .srt next to it) has some, otherwise "Chapter N".
        public static List<Chapter> SmartChapters(string path, double minLen, bool useScenes, bool useSilence, Func<bool> cancel, Action<double> prog, Action<string> log)
        {
            var j = Fx.Info(path);
            var cand = new List<KeyValuePair<double, double>>();   // time, weight
            if (useScenes && j.HasVideo) { log("Scene changes…"); foreach (var s in Scenes(path, 12, 1, cancel, p => prog(p * 0.6))) cand.Add(new KeyValuePair<double, double>(s.Key, s.Value)); }
            if (useSilence && j.HasAudio) { log("Pauses…"); foreach (var s in Silences(path, -38, 0.8, cancel, p => prog(0.6 + p * 0.3))) cand.Add(new KeyValuePair<double, double>((s.Key + s.Value) / 2, 40 + 20 * Math.Min(3, s.Value - s.Key))); }
            var subs = LoadSubs(path);
            var ch = new List<Chapter> { new Chapter { Start = 0 } };
            // greedy: strongest candidates first, keep those far enough from the chosen ones
            foreach (var c in cand.OrderByDescending(x => x.Value))
            {
                if (c.Key < minLen * 0.5 || c.Key > j.Duration - minLen * 0.5) continue;
                if (ch.Any(x => Math.Abs(x.Start - c.Key) < minLen)) continue;
                ch.Add(new Chapter { Start = c.Key });
            }
            if (ch.Count == 1 && j.Duration > minLen * 2) for (double t = minLen; t < j.Duration - minLen / 2; t += minLen) ch.Add(new Chapter { Start = t });
            ch = ch.OrderBy(c => c.Start).ToList();
            for (int i = 0; i < ch.Count; i++)
            {
                string title = null;
                if (subs.Count > 0)
                {
                    var s = subs.FirstOrDefault(x => x.Start >= ch[i].Start - 0.5);
                    if (s != null && s.Start < (i + 1 < ch.Count ? ch[i + 1].Start : j.Duration))
                    {
                        string t = Regex.Replace(s.Title, "<[^>]+>|\\{[^}]+\\}", "").Replace("\n", " ").Trim();
                        var words = t.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Take(7).ToArray();
                        if (words.Length > 0) title = string.Join(" ", words) + (t.Split(' ').Length > 7 ? "…" : "");
                    }
                }
                ch[i].Title = title ?? "Chapter " + (i + 1);
            }
            prog(1);
            return ch;
        }

        /// Subtitle cues of the file (first subtitle track) or of a .srt with the same name.
        public static List<Chapter> LoadSubs(string path)
        {
            var r = new List<Chapter>();
            try
            {
                string srt = Path.ChangeExtension(path, ".srt");
                string text = null;
                if (File.Exists(srt)) text = File.ReadAllText(srt);
                else
                {
                    string tmp = Fx.Temp("toolbox", ".srt");
                    Fx.Capture("-y -loglevel error -i " + Fx.Q(path) + " -map 0:s:0 -c:s srt " + Fx.Q(tmp), 120000);
                    if (File.Exists(tmp)) { text = File.ReadAllText(tmp); File.Delete(tmp); }
                }
                if (string.IsNullOrEmpty(text)) return r;
                var rx = new Regex(@"(\d+:\d+:\d+[,.]\d+)\s*-->\s*(\d+:\d+:\d+[,.]\d+)\s*\n([\s\S]*?)(?:\n\s*\n|$)");
                foreach (Match m in rx.Matches(text.Replace("\r", "")))
                    r.Add(new Chapter { Start = Fx.ParseTime(m.Groups[1].Value.Replace(',', '.')), End = Fx.ParseTime(m.Groups[2].Value.Replace(',', '.')), Title = m.Groups[3].Value.Trim() });
            }
            catch { }
            return r;
        }

        // ------------------------------------------------------------------ metadata
        public class MetaTag { public int Stream = -1; public string Type = "", Key = "", Value = ""; }

        /// Global tags (Stream = -1) and per-stream tags + language / title + dispositions.
        public static List<MetaTag> ReadMetadata(string path, out List<string> streams)
        {
            var r = new List<MetaTag>(); streams = new List<string>();
            // streams (index, type, codec, tags, dispositions) and file tags in two calls: ffprobe prints them without separators
            string o = Fx.Probe("-show_entries stream=index,codec_type,codec_name:stream_tags:stream_disposition=default,forced -of default=nw=1 " + Fx.Q(path));
            int cur = -1; string type = "", codec = "";
            foreach (var raw in o.Split('\n'))
            {
                string l = raw.TrimEnd('\r');
                if (l.StartsWith("index=")) { cur = int.Parse(l.Substring(6)); type = ""; codec = ""; streams.Add("#" + cur); continue; }
                if (l.StartsWith("codec_type=")) { type = l.Substring(11); streams[streams.Count - 1] = "#" + cur + " " + type + (codec.Length > 0 ? " (" + codec + ")" : ""); foreach (var t in r.Where(x => x.Stream == cur && x.Type == "")) t.Type = type; continue; }
                if (l.StartsWith("codec_name=")) { codec = l.Substring(11); if (streams.Count > 0) streams[streams.Count - 1] = "#" + cur + (type.Length > 0 ? " " + type : "") + " (" + codec + ")"; continue; }
                if (l.StartsWith("DISPOSITION:")) { int e = l.IndexOf('='); r.Add(new MetaTag { Stream = cur, Type = "disposition", Key = l.Substring(12, e - 12), Value = l.Substring(e + 1) }); continue; }
                if (l.StartsWith("TAG:")) { int e = l.IndexOf('='); if (e > 0) r.Add(new MetaTag { Stream = cur, Type = type, Key = l.Substring(4, e - 4), Value = l.Substring(e + 1) }); }
            }
            string fo = Fx.Probe("-show_entries format_tags -of default=nw=1 " + Fx.Q(path));
            foreach (var raw in fo.Split('\n'))
            {
                string l = raw.TrimEnd('\r'); if (!l.StartsWith("TAG:")) continue;
                int e = l.IndexOf('='); if (e < 0) continue;
                r.Insert(0, new MetaTag { Stream = -1, Type = "file", Key = l.Substring(4, e - 4), Value = l.Substring(e + 1) });
            }
            return r;
        }

        /// Writes the tags into a copy of the file (stream copy). Removed keys are written empty (FFmpeg deletes them).
        public static string WriteMetadata(string path, List<MetaTag> tags, List<MetaTag> removed, string outPath, bool stripAll, Action<string> log, out string err)
        {
            var sb = new StringBuilder("-i " + Fx.Q(path) + " -map 0 -c copy " + (stripAll ? "-map_metadata -1 " : "-map_metadata 0 "));
            Func<string, string> qv = v => "\"" + (v ?? "").Replace("\"", "\\\"") + "\"";
            foreach (var t in tags)
            {
                if (t.Type == "disposition") continue;
                sb.Append(t.Stream < 0 ? "-metadata " : "-metadata:s:" + t.Stream + " ");
                sb.Append(qv(t.Key + "=" + t.Value) + " ");
            }
            if (removed != null) foreach (var t in removed) if (t.Type != "disposition") sb.Append((t.Stream < 0 ? "-metadata " : "-metadata:s:" + t.Stream + " ") + qv(t.Key + "=") + " ");
            foreach (var g in tags.Where(t => t.Type == "disposition").GroupBy(t => t.Stream))
            {
                var on = g.Where(t => t.Value == "1").Select(t => t.Key).ToArray();
                sb.Append("-disposition:" + g.Key + " " + (on.Length == 0 ? "0" : string.Join("+", on)) + " ");
            }
            sb.Append(Fx.Q(outPath));
            var j = Fx.Info(path);
            int code = Fx.Run(sb.ToString(), j.Duration, null, log, null, out err);
            return code == 0 ? outPath : null;
        }

        // ------------------------------------------------------------------ GIF / WebP / stickers
        /// Optimised animated GIF: per-clip palette (stats_mode=diff), chosen dithering; or animated WebP / APNG.
        public static string AnimArgs(string fmt, double fps, int width, int height, int colors, string dither, int quality, bool loop, string extraVf)
        {
            string sc = (width > 0 || height > 0) ? "scale=" + (width > 0 ? width.ToString() : "-2") + ":" + (height > 0 ? height.ToString() : "-2") + ":flags=lanczos," : "";
            string pre = (string.IsNullOrEmpty(extraVf) ? "" : extraVf + ",") + (fps > 0 ? "fps=" + Fx.F(fps) + "," : "") + sc;
            if (fmt == "gif")
                return "-filter_complex \"[0:v:0]" + pre + "split[a][b];[a]palettegen=max_colors=" + colors + ":stats_mode=diff:reserve_transparent=1[p];[b][p]paletteuse=dither=" + dither + (dither == "bayer" ? ":bayer_scale=3" : "") + ":diff_mode=rectangle\" -an -loop " + (loop ? "0" : "-1");
            if (fmt == "webp")
                return "-vf \"" + pre.TrimEnd(',') + (pre.Length > 0 ? "," : "") + "format=yuva420p\" -an -c:v libwebp_anim -lossless 0 -q:v " + quality + " -compression_level 6 -loop " + (loop ? "0" : "1");
            return "-vf \"" + pre.TrimEnd(',') + (pre.Length > 0 ? "," : "") + "format=rgba\" -an -c:v apng -plays " + (loop ? "0" : "1") + " -f apng";
        }

        public class StickerSpec { public string Name, Ext, Codec; public int Size; public double MaxSec, MaxFps; public long MaxBytes; }
        public static readonly StickerSpec[] Stickers =
        {
            new StickerSpec { Name = "Telegram video sticker (WEBM VP9, 512 px, 3 s, 256 KB)", Ext = ".webm", Codec = "vp9", Size = 512, MaxSec = 3, MaxFps = 30, MaxBytes = 256 * 1024 },
            new StickerSpec { Name = "WhatsApp animated sticker (WebP, 512×512, 500 KB)", Ext = ".webp", Codec = "webp", Size = 512, MaxSec = 10, MaxFps = 30, MaxBytes = 500 * 1024 },
            new StickerSpec { Name = "Discord sticker (APNG, 320×320, 512 KB)", Ext = ".png", Codec = "apng", Size = 320, MaxSec = 5, MaxFps = 20, MaxBytes = 512 * 1024 },
            new StickerSpec { Name = "Signal / generic animated WebP (512 px, 300 KB)", Ext = ".webp", Codec = "webp", Size = 512, MaxSec = 3, MaxFps = 25, MaxBytes = 300 * 1024 },
        };

        /// Sticker: square canvas (transparent padding), trimmed, then quality lowered until the file fits the platform limit.
        public static string MakeSticker(string path, StickerSpec sp, double start, string bgKey, Action<string> log, Func<bool> cancel, out string err)
        {
            err = null;
            var j = Fx.Info(path);
            double dur = Math.Min(sp.MaxSec, Math.Max(0.5, j.Duration - start));
            string key = string.IsNullOrEmpty(bgKey) ? "" : "colorkey=0x" + bgKey + ":0.25:0.08,";
            string o = Fx.OutPath(path, "sticker", sp.Ext);
            int[] qs = sp.Codec == "vp9" ? new[] { 30, 36, 42, 48, 54, 60 } : sp.Codec == "webp" ? new[] { 80, 65, 50, 38, 26, 15 } : new[] { 256, 128, 64, 32, 16, 8 };
            double fps = Math.Min(sp.MaxFps, j.Fps > 0 ? j.Fps : (j.FpsDen > 0 ? (double)j.FpsNum / j.FpsDen : 30));
            for (int qi = 0; qi < qs.Length; qi++)
            {
                double f = qi >= 3 ? Math.Min(fps, 15) : fps;
                string vf = key + "fps=" + Fx.F(f) + ",scale=" + sp.Size + ":" + sp.Size + ":force_original_aspect_ratio=decrease:flags=lanczos,format=rgba,pad=" + sp.Size + ":" + sp.Size + ":(ow-iw)/2:(oh-ih)/2:color=0x00000000";
                string enc;
                if (sp.Codec == "vp9") enc = "-vf \"" + vf + ",format=yuva420p\" -c:v libvpx-vp9 -b:v 0 -crf " + qs[qi] + " -deadline good -row-mt 1 -an";
                else if (sp.Codec == "webp") enc = "-vf \"" + vf + "\" -c:v libwebp_anim -q:v " + qs[qi] + " -compression_level 6 -loop 0 -an";
                else enc = "-filter_complex \"[0:v:0]" + vf + ",split[a][b];[a]palettegen=max_colors=" + qs[qi] + ":reserve_transparent=1[p];[b][p]paletteuse=dither=bayer:alpha_threshold=128,format=rgba\" -c:v apng -plays 0 -an -f apng";
                string e2;
                int code = Fx.Run("-ss " + Fx.F(start) + " -t " + Fx.F(dur) + " -i " + Fx.Q(path) + " " + enc + " " + Fx.Q(o), dur, null, log, cancel, out e2);
                if (code != 0) { err = e2; return null; }
                long size = new FileInfo(o).Length;
                log("  quality step " + (qi + 1) + ": " + (size / 1024) + " KB");
                if (size <= sp.MaxBytes) return o;
            }
            err = "Could not fit under " + (sp.MaxBytes / 1024) + " KB: shorten the clip. (The last try is kept: " + Path.GetFileName(o) + ")";
            return o;
        }

        // ------------------------------------------------------------------ contact sheet / thumbnails
        public static string ContactSheet(string path, int cols, int rows, int tileW, bool stamps, bool header, string outPath, Action<string> log, Func<bool> cancel, out string err)
        {
            var j = Fx.Info(path);
            int n = cols * rows;
            if (j.Duration <= 0) { err = "Unknown duration."; return null; }
            string dir = Fx.TempDir(Path.Combine("toolbox", "sheet_" + Guid.NewGuid().ToString("N").Substring(0, 6)));
            int th = (int)Math.Round(tileW * (j.Height > 0 ? (double)j.Height / Math.Max(1, j.Width) : 0.5625)) & ~1;
            string font = FontArg();
            for (int i = 0; i < n; i++)
            {
                if (cancel()) { err = "Cancelled"; return null; }
                double t = j.Duration * (i + 0.5) / n;
                string vf = "scale=" + tileW + ":" + th + (stamps ? ",drawtext=" + font + "text='" + Fx.Esc(Fx.Time(t, false)) + "':x=w-tw-8:y=h-th-8:fontsize=" + Math.Max(12, tileW / 14) + ":fontcolor=white:box=1:boxcolor=black@0.55:boxborderw=4" : "");
                Fx.Capture("-y -loglevel error " + Fx.At(t) + "-i " + Fx.Q(path) + " -map 0:v:0 -frames:v 1 -vf \"" + vf + "\" " + Fx.Q(Path.Combine(dir, i.ToString("0000") + ".png")), 60000);
            }
            int hh = header ? Math.Max(60, tileW / 4) : 0;
            string info = Path.GetFileName(path) + "   " + j.Width + "x" + j.Height + "   " + Fx.Time(j.Duration, false) + "   " + (j.Size / 1048576.0).ToString("0.0", Fx.IC) + " MB   " + (j.VideoCodec ?? "") + (j.AudioCodec != null ? " / " + j.AudioCodec : "");
            string vf2 = "tile=" + cols + "x" + rows + ":margin=6:padding=6:color=0x15161a" + (header ? ",pad=iw:ih+" + hh + ":0:" + hh + ":color=0x15161a,drawtext=" + font + "text='" + Fx.Esc(info) + "':x=12:y=(" + hh + "-th)/2:fontsize=" + Math.Max(14, hh / 3) + ":fontcolor=white" : "");
            int code = Fx.Run("-framerate 1 -i " + Fx.Q(Path.Combine(dir, "%04d.png")) + " -vf \"" + vf2 + "\" -frames:v 1 -update 1 " + Fx.Q(outPath), 0, null, log, cancel, out err);
            try { Directory.Delete(dir, true); } catch { }
            return code == 0 ? outPath : null;
        }

        public static string FontArg()
        {
            foreach (var f in new[] { @"C:\Windows\Fonts\segoeui.ttf", @"C:\Windows\Fonts\arial.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf" })
                if (File.Exists(f)) return "fontfile='" + Fx.FilterPath(f) + "':";
            return "";
        }

        /// Representative thumbnails: FFmpeg 'thumbnail' picks the most typical frame of each part; black / blurry parts are avoided.
        public static List<string> Thumbnails(string path, int count, int width, string title, string outDir, Action<string> log, Func<bool> cancel, out string err)
        {
            err = null;
            var j = Fx.Info(path);
            var r = new List<string>();
            Directory.CreateDirectory(outDir);
            string font = FontArg();
            for (int i = 0; i < count; i++)
            {
                if (cancel()) { err = "Cancelled"; break; }
                double seg = j.Duration / count, t = seg * i + seg * 0.1;
                string o = Path.Combine(outDir, Path.GetFileNameWithoutExtension(path) + " - thumb " + (i + 1).ToString("00") + ".jpg");
                string vf = "thumbnail=n=" + Math.Max(10, (int)Math.Min(300, seg * 0.8 * Math.Max(1, j.Fps > 0 ? j.Fps : 25) / 4)) + ",scale=" + width + ":-2:flags=lanczos" +
                            (string.IsNullOrEmpty(title) ? "" : ",drawtext=" + font + "text='" + Fx.Esc(title) + "':x=(w-tw)/2:y=h-th-h/12:fontsize=h/9:fontcolor=white:borderw=4:bordercolor=black@0.8");
                string e2;
                if (Fx.Run("-ss " + Fx.F(t) + " -t " + Fx.F(seg * 0.8) + " -i " + Fx.Q(path) + " -map 0:v:0 -vf \"select='not(mod(n\\,4))'," + vf + "\" -frames:v 1 -q:v 2 -update 1 " + Fx.Q(o), 0, null, log, cancel, out e2) == 0 && File.Exists(o)) r.Add(o);
                else err = e2;
            }
            return r;
        }

        // ------------------------------------------------------------------ proxies
        public static readonly string[] ProxyKinds = { "ProRes 422 Proxy (MOV)", "DNxHR LB (MOV)", "H.264 low bitrate (MP4)", "MJPEG intra (MOV)" };
        public static string ProxyArgs(int kind, int height, bool timecode, string rate)
        {
            string tc = timecode ? ",drawtext=" + FontArg() + "timecode='00\\:00\\:00\\:00':rate=" + (string.IsNullOrEmpty(rate) ? "25" : rate) + ":x=(w-tw)/2:y=h-th-10:fontsize=h/22:fontcolor=white:box=1:boxcolor=black@0.5" : "";
            string vf = "scale=-2:" + height + ":flags=bicubic" + tc;
            switch (kind)
            {
                case 0: return "-vf \"" + vf + "\" -c:v prores_ks -profile:v 0 -pix_fmt yuv422p10le -c:a pcm_s16le";
                case 1: return "-vf \"" + vf + ",format=yuv422p\" -c:v dnxhd -profile:v dnxhr_lb -c:a pcm_s16le";
                case 2: return "-vf \"" + vf + "\" -c:v libx264 -preset veryfast -crf 26 -g 12 -pix_fmt yuv420p -c:a aac -b:a 128k -movflags +faststart";
                default: return "-vf \"" + vf + "\" -c:v mjpeg -q:v 5 -pix_fmt yuvj422p -c:a pcm_s16le";
            }
        }

        // ------------------------------------------------------------------ audio / multicam sync
        /// Mono 8 kHz float samples of the first 'seconds' of the sound (onset envelope for robust correlation).
        public static float[] Envelope(string path, double start, double seconds, int rate)
        {
            string tmp = Fx.Temp("toolbox", ".f32");
            Fx.Capture("-y -loglevel error -ss " + Fx.F(start) + " -t " + Fx.F(seconds) + " -i " + Fx.Q(path) + " -map 0:a:0 -ac 1 -ar " + rate + " -af highpass=f=120 -f f32le -c:a pcm_f32le " + Fx.Q(tmp), 300000);
            if (!File.Exists(tmp)) return null;
            var b = File.ReadAllBytes(tmp); File.Delete(tmp);
            var x = new float[b.Length / 4];
            Buffer.BlockCopy(b, 0, x, 0, x.Length * 4);
            // rectified, smoothed onset strength: robust to different microphones
            var e = new float[x.Length];
            double acc = 0, prev = 0;
            for (int i = 0; i < x.Length; i++) { acc = 0.92 * acc + 0.08 * Math.Abs(x[i]); e[i] = (float)Math.Max(0, acc - prev); prev = acc * 0.999; }
            double mean = e.Average(v => (double)v), sd = Math.Sqrt(e.Average(v => (v - mean) * (v - mean))) + 1e-9;
            for (int i = 0; i < e.Length; i++) e[i] = (float)((e[i] - mean) / sd);
            return e;
        }

        static void Fft(double[] re, double[] im, bool inv)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = 2 * Math.PI / len * (inv ? 1 : -1), wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = a + len / 2;
                        double xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - xr; im[b] = im[a] - xi; re[a] += xr; im[a] += xi;
                        double nr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = nr;
                    }
                }
            }
            if (inv) for (int i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
        }

        /// Offset (seconds) to add to 'other' so that it lines up with 'reference' (positive: other starts later in time),
        /// found by FFT cross-correlation of the onset envelopes. confidence: peak / mean ratio.
        public static double SyncOffset(string reference, string other, double seconds, double maxLag, out double confidence)
        {
            const int rate = 2000;
            confidence = 0;
            var a = Envelope(reference, 0, seconds, rate); var b = Envelope(other, 0, seconds, rate);
            if (a == null || b == null || a.Length < rate || b.Length < rate) return double.NaN;
            int n = 1; while (n < a.Length + b.Length) n <<= 1;
            var ar = new double[n]; var ai = new double[n]; var br = new double[n]; var bi = new double[n];
            for (int i = 0; i < a.Length; i++) ar[i] = a[i];
            for (int i = 0; i < b.Length; i++) br[i] = b[i];
            Fft(ar, ai, false); Fft(br, bi, false);
            for (int i = 0; i < n; i++) { double r = ar[i] * br[i] + ai[i] * bi[i], im = ai[i] * br[i] - ar[i] * bi[i]; ar[i] = r; ai[i] = im; }
            Fft(ar, ai, true);
            int ml = Math.Min((int)(maxLag * rate), n / 2 - 1); double best = double.MinValue; int lag = 0; double sum = 0; int cnt = 0;
            for (int k = -ml; k <= ml; k++)
            {
                double v = ar[(k + n) % n];
                sum += Math.Abs(v); cnt++;
                if (v > best) { best = v; lag = k; }
            }
            confidence = cnt > 0 ? best / (sum / cnt + 1e-9) : 0;
            // lag > 0: the event appears 'lag' samples later in the reference than in the other file
            return lag / (double)rate;
        }

        // ------------------------------------------------------------------ VR / 3D
        public static readonly string[][] VrModes =
        {
            new[] { "Equirectangular 360 → cubemap 3×2", "v360=e:c3x2" },
            new[] { "Cubemap 3×2 → equirectangular 360", "v360=c3x2:e" },
            new[] { "Dual fisheye (360 camera) → equirectangular", "v360=dfisheye:e:ih_fov=195:iv_fov=195" },
            new[] { "Single fisheye 180° → equirectangular 180 (VR180)", "v360=fisheye:hequirect:ih_fov=180:iv_fov=180" },
            new[] { "VR180 side-by-side fisheye → VR180 equirect SBS", "v360=fisheye:hequirect:in_stereo=sbs:out_stereo=sbs:ih_fov=190:iv_fov=190" },
            new[] { "Equirectangular 360 → flat view (yaw / pitch / FOV)", "v360=e:flat:yaw={yaw}:pitch={pitch}:h_fov={fov}:v_fov={vfov}" },
            new[] { "Flat video → 360 sphere (placed in front)", "v360=flat:e:ih_fov={fov}:iv_fov={vfov}" },
            new[] { "Equirectangular 360 → little planet (stereographic)", "v360=e:sg:pitch=-90:h_fov=290:v_fov=290" },
            new[] { "Equirectangular 360 → equi-angular cubemap (YouTube EAC)", "v360=e:eac" },
            new[] { "Rotate a 360 video (yaw / pitch)", "v360=e:e:yaw={yaw}:pitch={pitch}" },
        };

        public static readonly string[][] Stereo3d =
        {
            new[] { "SBS (left first) → Top/Bottom", "stereo3d=sbsl:abl" },
            new[] { "Top/Bottom → SBS (left first)", "stereo3d=abl:sbsl" },
            new[] { "Half SBS → full SBS", "stereo3d=sbs2l:sbsl" },
            new[] { "Full SBS → half SBS", "stereo3d=sbsl:sbs2l" },
            new[] { "Half Top/Bottom → full Top/Bottom", "stereo3d=ab2l:abl" },
            new[] { "Full Top/Bottom → half Top/Bottom", "stereo3d=abl:ab2l" },
            new[] { "SBS → anaglyph red / cyan (Dubois)", "stereo3d=sbsl:arcd" },
            new[] { "Top/Bottom → anaglyph red / cyan (Dubois)", "stereo3d=abl:arcd" },
            new[] { "SBS → left eye only (2D)", "stereo3d=sbsl:ml" },
            new[] { "Top/Bottom → left eye only (2D)", "stereo3d=abl:ml" },
            new[] { "SBS → row interleaved (passive 3D TV)", "stereo3d=sbsl:irl" },
            new[] { "Swap eyes (SBS)", "stereo3d=sbsl:sbsr" },
        };

        /// Matroska stereo mode tag for the 3D layouts (players switch to 3D automatically).
        public static string StereoTag(string chain)
        {
            if (chain.EndsWith(":abl") || chain.EndsWith(":ab2l")) return "top_bottom";
            if (chain.EndsWith(":sbsl") || chain.EndsWith(":sbs2l")) return "left_right";
            if (chain.EndsWith(":sbsr")) return "right_left";
            if (chain.EndsWith(":irl")) return "row_interleaved_lr";
            if (chain.EndsWith(":arcd")) return "anaglyph_cyan_red";
            return "mono";
        }

        // ------------------------------------------------------------------ pro image export
        public static readonly string[] ExrKinds = { "OpenEXR 16-bit half, ZIP (scene-referred)", "OpenEXR 32-bit float, PIZ", "DPX 10-bit (film / grading)", "DPX 16-bit", "TIFF 16-bit", "PNG 16-bit" };
        /// Linear light for OpenEXR; untagged files are read as Rec.709 (HDR files keep their PQ / HLG tags).
        static string Linear(Job j)
        {
            bool tagged = j != null && !string.IsNullOrEmpty(j.ColorTransfer) && j.ColorTransfer != "unknown" && j.ColorTransfer != "unspecified";
            return "zscale=" + (tagged ? "" : "tin=709:min=709:pin=709:rin=limited:") + "t=linear:npl=" + (j != null && j.IsHdr ? "1000:p=2020:m=2020_ncl" : "100:p=709:m=709") + ":r=full";
        }

        public static string SeqArgs(int kind, Job j, out string ext)
        {
            switch (kind)
            {
                case 0: ext = ".exr"; return "-vf \"" + Linear(j) + ",format=gbrpf32le\" -c:v exr -compression zip1 -format half";
                case 1: ext = ".exr"; return "-vf \"" + Linear(j) + ",format=gbrpf32le\" -c:v exr -compression piz -format float";
                case 2: ext = ".dpx"; return "-vf \"scale=out_range=pc:flags=accurate_rnd,format=gbrp10le\" -c:v dpx -bits_per_raw_sample 10";
                case 3: ext = ".dpx"; return "-vf \"scale=out_range=pc:flags=accurate_rnd,format=rgb48le\" -c:v dpx";
                case 4: ext = ".tif"; return "-vf \"scale=out_range=pc:flags=accurate_rnd,format=rgb48le\" -c:v tiff -compression_algo deflate";
                default: ext = ".png"; return "-vf \"scale=out_range=pc:flags=accurate_rnd,format=rgb48be\" -c:v png";
            }
        }

        // ------------------------------------------------------------------ reports / compliance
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
            new ComplianceProfile { Name = "Streaming platform delivery (-14 to -16 LUFS, levels only)", W = 0, H = 0, Fps = null, Lufs = -15, LufsTol = 1.5, TruePeak = -1, LegalRange = false },
            new ComplianceProfile { Name = "Cinema DCP-style audio (-27 to -31 LKFS dialogue range, info)", W = 0, H = 0, Fps = new[] { 24.0, 25.0, 48.0 }, Lufs = -27, LufsTol = 4, TruePeak = -1, LegalRange = false },
        };

        public static List<Check> Compliance(Job j, ComplianceProfile p, Analysis a)
        {
            var r = new List<Check>();
            Action<string, string, string, string, int> add = (g, n, v, e, s) => r.Add(new Check { Group = g, Name = n, Value = v, Expected = e, Status = s });
            double fps = j.FpsDen > 0 ? (double)j.FpsNum / j.FpsDen : 0;
            if (j.HasVideo)
            {
                if (p.W > 0) add("Video", "Frame size", j.Width + "×" + j.Height, p.W + "×" + p.H, j.Width == p.W && j.Height == p.H ? 0 : 2);
                if (p.Fps != null) add("Video", "Frame rate", fps.ToString("0.###", Fx.IC), string.Join(" / ", p.Fps.Select(x => x.ToString("0.###", Fx.IC)).ToArray()), p.Fps.Any(x => Math.Abs(x - fps) < 0.02) ? 0 : 2);
                add("Video", "Scan", j.IsInterlaced ? "interlaced (" + j.FieldOrder + ")" : "progressive", "", 3);
                add("Video", "Codec / pixel format", (j.VideoCodec ?? "?") + " / " + (j.PixFmt ?? "?"), "", 3);
                if (a != null && a.Frames > 0)
                {
                    bool legal = a.YMin >= 16 - 4 && a.YMax <= 235 + 4;
                    add("Video", "Luma range (Y min / max)", a.YMin.ToString("0") + " / " + a.YMax.ToString("0"), p.LegalRange ? "16 – 235 (±4)" : "info", p.LegalRange ? (legal ? 0 : a.YMin >= 4 && a.YMax <= 250 ? 1 : 2) : 3);
                    add("Video", "Out-of-range pixels (frames with BRNG > 1%)", a.BrngPct.ToString("0.0", Fx.IC) + " %", "< 1 %", a.BrngPct < 1 ? 0 : a.BrngPct < 5 ? 1 : 2);
                    add("Video", "Black segments", a.Black.Count.ToString(), "info", a.Black.Count == 0 ? 0 : 3);
                    add("Video", "Frozen picture (> 2 s)", a.Freeze.Count.ToString(), "0", a.Freeze.Count == 0 ? 0 : 1);
                }
            }
            else add("Video", "Video stream", "none", "", 1);
            if (j.HasAudio)
            {
                add("Audio", "Channels", j.AudioChannels + (j.AudioLayout != null ? " (" + j.AudioLayout + ")" : ""), "≥ " + p.MinChannels, j.AudioChannels >= p.MinChannels ? 0 : 2);
                if (a != null && !double.IsNaN(a.Lufs))
                {
                    add("Audio", "Integrated loudness", a.Lufs.ToString("0.0", Fx.IC) + " LUFS", p.Lufs.ToString("0.0", Fx.IC) + " ± " + p.LufsTol.ToString("0.0", Fx.IC), Math.Abs(a.Lufs - p.Lufs) <= p.LufsTol ? 0 : Math.Abs(a.Lufs - p.Lufs) <= p.LufsTol * 2 ? 1 : 2);
                    if (!double.IsNaN(a.TruePeak)) add("Audio", "True peak", a.TruePeak.ToString("0.0", Fx.IC) + " dBTP", "≤ " + p.TruePeak.ToString("0.0", Fx.IC), a.TruePeak <= p.TruePeak ? 0 : 2);
                    if (!double.IsNaN(a.Lra)) add("Audio", "Loudness range", a.Lra.ToString("0.0", Fx.IC) + " LU", "info (< 20 LU)", a.Lra < 20 ? 3 : 1);
                    add("Audio", "Silences (> 2 s)", a.Silence.Count.ToString(), "info", 3);
                }
            }
            else add("Audio", "Audio stream", "none", "", 2);
            add("File", "Duration", Fx.Time(j.Duration), "", 3);
            add("File", "Timecode", j.Timecode ?? "none", "", 3);
            return r;
        }

        public static string ReportJson(Job j, Analysis a, List<Check> checks, string profile)
        {
            var root = new Dictionary<string, object>();
            root["file"] = j.Path; root["generator"] = AppInfo.NameAndVersion; root["date"] = DateTime.Now.ToString("s", Fx.IC);
            root["format"] = new Dictionary<string, object> { { "duration", j.Duration }, { "size", j.Size }, { "bitrate", j.TotalBitrate } };
            if (j.HasVideo) root["video"] = new Dictionary<string, object> { { "codec", j.VideoCodec }, { "profile", j.VideoProfile }, { "width", j.Width }, { "height", j.Height }, { "fps", j.FpsDen > 0 ? (double)j.FpsNum / j.FpsDen : 0 }, { "pix_fmt", j.PixFmt }, { "transfer", j.ColorTransfer }, { "field_order", j.FieldOrder }, { "bitrate", j.VideoBitrate } };
            if (j.HasAudio) root["audio"] = new Dictionary<string, object> { { "codec", j.AudioCodec }, { "channels", j.AudioChannels }, { "layout", j.AudioLayout }, { "bitrate", j.AudioBitrate } };
            if (a != null)
                root["measurements"] = new Dictionary<string, object> {
                    { "integrated_lufs", a.Lufs }, { "loudness_range_lu", a.Lra }, { "true_peak_dbtp", a.TruePeak }, { "y_min", a.YMin }, { "y_max", a.YMax }, { "y_avg", a.YAvg },
                    { "brng_frames_pct", a.BrngPct }, { "black", a.Black.Select(x => new object[] { x.Key, x.Value }).ToList<object>() },
                    { "freeze", a.Freeze.Select(x => new object[] { x.Key, x.Value }).ToList<object>() }, { "silence", a.Silence.Select(x => new object[] { x.Key, x.Value }).ToList<object>() } };
            if (checks != null)
            {
                root["profile"] = profile;
                root["checks"] = checks.Select(c => (object)new Dictionary<string, object> { { "group", c.Group }, { "name", c.Name }, { "value", c.Value }, { "expected", c.Expected }, { "status", new[] { "pass", "warning", "fail", "info" }[c.Status] } }).ToList();
                root["result"] = checks.Any(c => c.Status == 2) ? "fail" : checks.Any(c => c.Status == 1) ? "warning" : "pass";
            }
            root["ffprobe"] = MiniJson.Parse(Fx.Probe("-show_format -show_streams -show_chapters -of json " + Fx.Q(j.Path)));
            return MiniJson.Write(root, true);
        }

        public static string ReportHtml(Job j, Analysis a, List<Check> checks, string profile)
        {
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>" + Fx.Html(Path.GetFileName(j.Path)) + " - technical report</title><style>" +
                      "body{font-family:Segoe UI,Arial,sans-serif;background:#111318;color:#e8ebf0;margin:32px}h1{font-size:22px}h2{font-size:16px;color:#22d3ee;margin-top:28px}" +
                      "table{border-collapse:collapse;width:100%;max-width:1000px}td,th{border-bottom:1px solid #2a2d35;padding:6px 10px;text-align:left;font-size:13px}th{color:#9ea4af}" +
                      ".p{color:#34d399}.w{color:#fbbf24}.f{color:#f86070}.i{color:#9ea4af}.badge{display:inline-block;padding:4px 12px;border-radius:12px;font-weight:600}</style></head><body>");
            sb.Append("<h1>" + Fx.Html(Path.GetFileName(j.Path)) + "</h1><div class=\"i\">" + Fx.Html(j.Path) + "<br>" + Fx.Html(AppInfo.NameAndVersion) + " - " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "</div>");
            if (checks != null)
            {
                int worst = checks.Count == 0 ? 0 : checks.Where(c => c.Status < 3).Select(c => c.Status).DefaultIfEmpty(0).Max();
                sb.Append("<h2>Compliance - " + Fx.Html(profile) + "</h2><p><span class=\"badge " + (worst == 0 ? "p" : worst == 1 ? "w" : "f") + "\">" + (worst == 0 ? "PASS" : worst == 1 ? "PASS WITH WARNINGS" : "FAIL") + "</span></p>");
                sb.Append("<table><tr><th>Group</th><th>Check</th><th>Measured</th><th>Expected</th><th>Result</th></tr>");
                foreach (var c in checks) sb.Append("<tr><td>" + Fx.Html(c.Group) + "</td><td>" + Fx.Html(c.Name) + "</td><td>" + Fx.Html(c.Value) + "</td><td>" + Fx.Html(c.Expected) + "</td><td class=\"" + "pwfi"[c.Status] + "\">" + new[] { "pass", "warning", "fail", "info" }[c.Status] + "</td></tr>");
                sb.Append("</table>");
            }
            sb.Append("<h2>File</h2><table>");
            Action<string, string> row = (k, v) => sb.Append("<tr><th>" + Fx.Html(k) + "</th><td>" + Fx.Html(v) + "</td></tr>");
            row("Duration", Fx.Time(j.Duration)); row("Size", (j.Size / 1048576.0).ToString("0.00", Fx.IC) + " MB"); row("Overall bitrate", (j.TotalBitrate / 1000) + " kb/s");
            if (j.HasVideo) { row("Video", (j.VideoCodec ?? "") + " " + (j.VideoProfile ?? "") + "  " + j.Width + "×" + j.Height + "  " + (j.FpsDen > 0 ? ((double)j.FpsNum / j.FpsDen).ToString("0.###", Fx.IC) : "?") + " fps  " + (j.PixFmt ?? "")); row("Transfer / HDR", (j.ColorTransfer ?? "unspecified") + (j.IsHdr ? " (HDR)" : "")); row("Scan", j.IsInterlaced ? "interlaced " + j.FieldOrder : "progressive"); }
            if (j.HasAudio) row("Audio", (j.AudioCodec ?? "") + "  " + j.AudioChannels + " ch " + (j.AudioLayout ?? ""));
            row("Tracks", "audio " + j.AudioStreams + ", subtitles " + j.SubtitleStreams);
            sb.Append("</table>");
            if (a != null)
            {
                sb.Append("<h2>Measurements</h2><table>");
                if (!double.IsNaN(a.Lufs)) { row("Integrated loudness", a.Lufs.ToString("0.0", Fx.IC) + " LUFS"); row("Loudness range", a.Lra.ToString("0.0", Fx.IC) + " LU"); row("True peak", a.TruePeak.ToString("0.0", Fx.IC) + " dBTP"); }
                if (a.Frames > 0) { row("Luma min / avg / max", a.YMin.ToString("0") + " / " + a.YAvg.ToString("0") + " / " + a.YMax.ToString("0")); row("Saturation max", a.SatMax.ToString("0")); }
                Func<List<KeyValuePair<double, double>>, string> list = l => l.Count == 0 ? "none" : string.Join(", ", l.Take(30).Select(x => Fx.Time(x.Key, false) + "–" + Fx.Time(x.Value, false)).ToArray()) + (l.Count > 30 ? " …" : "");
                row("Black segments", list(a.Black)); row("Frozen picture", list(a.Freeze)); row("Silences", list(a.Silence));
                sb.Append("</table>");
            }
            sb.Append("<h2>Streams (ffprobe)</h2><pre style=\"font-size:12px;color:#c8ccd4;white-space:pre-wrap\">" + Fx.Html(Fx.Probe("-show_streams -show_format -pretty " + Fx.Q(j.Path))) + "</pre></body></html>");
            return sb.ToString();
        }
    }

    /// Minimal JSON reader / writer (the toolbox, the REST API and the plugins exchange small documents).
    public static class MiniJson
    {
        public static object Parse(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            int i = 0;
            try { return Val(s, ref i); } catch { return null; }
        }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Val(string s, ref int i)
        {
            Ws(s, ref i);
            char c = s[i];
            if (c == '{')
            {
                var d = new Dictionary<string, object>(); i++;
                Ws(s, ref i); if (s[i] == '}') { i++; return d; }
                while (true)
                {
                    Ws(s, ref i); string k = (string)Val(s, ref i); Ws(s, ref i); i++; // :
                    d[k] = Val(s, ref i); Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    i++; return d;
                }
            }
            if (c == '[')
            {
                var l = new List<object>(); i++;
                Ws(s, ref i); if (s[i] == ']') { i++; return l; }
                while (true) { l.Add(Val(s, ref i)); Ws(s, ref i); if (s[i] == ',') { i++; continue; } i++; return l; }
            }
            if (c == '"')
            {
                var sb = new StringBuilder(); i++;
                while (s[i] != '"')
                {
                    if (s[i] == '\\')
                    {
                        i++;
                        switch (s[i])
                        {
                            case 'n': sb.Append('\n'); break; case 't': sb.Append('\t'); break; case 'r': sb.Append('\r'); break;
                            case 'b': sb.Append('\b'); break; case 'f': sb.Append('\f'); break;
                            case 'u': sb.Append((char)Convert.ToInt32(s.Substring(i + 1, 4), 16)); i += 4; break;
                            default: sb.Append(s[i]); break;
                        }
                        i++;
                    }
                    else sb.Append(s[i++]);
                }
                i++; return sb.ToString();
            }
            if (s.Substring(i).StartsWith("true")) { i += 4; return true; }
            if (s.Substring(i).StartsWith("false")) { i += 5; return false; }
            if (s.Substring(i).StartsWith("null")) { i += 4; return null; }
            int st = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            return double.Parse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        public static string Write(object o, bool pretty = false) { var sb = new StringBuilder(); W(sb, o, pretty, 0); return sb.ToString(); }

        static void W(StringBuilder sb, object o, bool pretty, int lv)
        {
            string nl = pretty ? "\n" + new string(' ', (lv + 1) * 2) : "", end = pretty ? "\n" + new string(' ', lv * 2) : "";
            if (o == null) { sb.Append("null"); return; }
            if (o is string) { Str(sb, (string)o); return; }
            if (o is bool) { sb.Append((bool)o ? "true" : "false"); return; }
            if (o is double || o is float) { double d = Convert.ToDouble(o); sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("R", CultureInfo.InvariantCulture)); return; }
            if (o is int || o is long || o is short || o is uint || o is ulong) { sb.Append(Convert.ToString(o, CultureInfo.InvariantCulture)); return; }
            var d2 = o as System.Collections.IDictionary;
            if (d2 != null)
            {
                sb.Append('{'); bool first = true;
                foreach (System.Collections.DictionaryEntry kv in d2) { if (!first) sb.Append(','); first = false; sb.Append(nl); Str(sb, kv.Key.ToString()); sb.Append(pretty ? ": " : ":"); W(sb, kv.Value, pretty, lv + 1); }
                if (!first) sb.Append(end); sb.Append('}'); return;
            }
            var en = o as System.Collections.IEnumerable;
            if (en != null)
            {
                sb.Append('['); bool first = true;
                foreach (var x in en) { if (!first) sb.Append(','); first = false; sb.Append(nl); W(sb, x, pretty, lv + 1); }
                if (!first) sb.Append(end); sb.Append(']'); return;
            }
            Str(sb, o.ToString());
        }

        static void Str(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break; case '\\': sb.Append("\\\\"); break; case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break; case '\t': sb.Append("\\t"); break;
                    default: if (c < 32) sb.Append("\\u" + ((int)c).ToString("x4")); else sb.Append(c); break;
                }
            }
            sb.Append('"');
        }

        public static string Str(object d, string key) { var m = d as Dictionary<string, object>; object v; return m != null && m.TryGetValue(key, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null; }
        public static double Num(object d, string key, double def) { var m = d as Dictionary<string, object>; object v; if (m != null && m.TryGetValue(key, out v) && v != null) { try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { } } return def; }
    }
}
