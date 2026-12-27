using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 5.0 — what the user wants from Smart Encode 2.0: a size, a time, a quality, a device. 0 = no limit.
    public class Se2Goal
    {
        public double MaxMB, MaxMinutes, Score = 95; public string Device = "any", Codec = "auto"; public bool Regions = true, Gpu = true; public int BoxH;
        public Dictionary<string, object> Write() { return new Dictionary<string, object> { { "mb", MaxMB }, { "minutes", MaxMinutes }, { "score", Score }, { "device", Device }, { "codec", Codec }, { "regions", Regions ? 1 : 0 }, { "gpu", Gpu ? 1 : 0 }, { "boxh", BoxH } }; }
        public static Se2Goal Parse(Dictionary<string, object> d) { return new Se2Goal { MaxMB = Math.Max(0, MiniJson.Num(d, "mb", 0)), MaxMinutes = Math.Max(0, MiniJson.Num(d, "minutes", 0)), Score = Math.Max(60, Math.Min(99.5, MiniJson.Num(d, "score", 95))), Device = MiniJson.Str(d, "device") ?? "any", Codec = MiniJson.Str(d, "codec") ?? "auto", Regions = MiniJson.Num(d, "regions", 1) == 1, Gpu = MiniJson.Num(d, "gpu", 1) == 1, BoxH = (int)MiniJson.Num(d, "boxh", 0) }; }
    }

    /// 5.0 — Forge Smart Encode 2.0: every scene gets its own quality value. Software and hardware encoders are measured on samples, the size budget is
    /// shared between the scenes at equal perceived quality, faces and texts get more bits, the speed follows the time limit, the final file is checked.
    public static class SmartEncode2
    {
        public class Device { public string Key, Name; public string[] Codecs; public int MaxH = 4320, MaxFps = 120; public double MaxMbps; public bool Eight; public string Ext = ".mp4"; }
        public static readonly Device[] Devices =
        {
            new Device { Key = "any", Name = "Any recent device", Codecs = new[] { "h265", "av1", "h264", "nvh265", "nvav1", "nvh264" } },
            new Device { Key = "tv", Name = "4K TV (USB, media player)", Codecs = new[] { "h265", "nvh265" }, MaxH = 2160, MaxFps = 60, MaxMbps = 80 },
            new Device { Key = "oldtv", Name = "Full HD TV, older player", Codecs = new[] { "h264", "nvh264" }, MaxH = 1080, MaxFps = 60, MaxMbps = 20, Eight = true },
            new Device { Key = "apple", Name = "iPhone, iPad, Apple TV, Mac", Codecs = new[] { "h265", "nvh265", "h264" }, MaxH = 2160, MaxFps = 60, MaxMbps = 60 },
            new Device { Key = "android", Name = "Android phone or tablet", Codecs = new[] { "h265", "av1", "h264", "nvh265" }, MaxH = 2160, MaxFps = 60, MaxMbps = 50 },
            new Device { Key = "console", Name = "PlayStation 5 / Xbox Series", Codecs = new[] { "h265", "nvh265", "h264" }, MaxH = 2160, MaxFps = 60, MaxMbps = 80 },
            new Device { Key = "web", Name = "Web page, messaging", Codecs = new[] { "h264", "nvh264" }, MaxH = 1080, MaxFps = 60, MaxMbps = 12, Eight = true },
            new Device { Key = "archive", Name = "Archive (best compression)", Codecs = new[] { "av1", "h265" }, Ext = ".mkv" },
        };
        public class Scene { public int F0, F1; public double S, D; public int Q; public double Q1, Q2, Sc1, Sc2, K1, K2, Bonus; public List<RectangleF> Roi = new List<RectangleF>(); public bool Faces, Text, Full; public long Bytes; public int Frames { get { return F1 - F0 + 1; } } }
        public class Report_ { public string Codec = ""; public double Score, Seconds, Mb, SpreadQ; public int Scenes; public List<Scene> List = new List<Scene>(); public List<string> Notes = new List<string>(); }
        public static Report_ Last;

        static string Inv(double d) { return d.ToString("0.######", CultureInfo.InvariantCulture); }

        public static int Run(Job j, Se2Goal g, string outPath, string work, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            err = null; var clock = Stopwatch.StartNew(); string dir = work ?? Fx.TempDir(Path.Combine("smart2", Guid.NewGuid().ToString("N").Substring(0, 8))); Directory.CreateDirectory(dir); var rep = new Report_(); Last = rep; SmartEncode.Session ses = null;
            try
            {
                var dev = Devices.FirstOrDefault(d => d.Key == g.Device) ?? Devices[0]; int fn = j.FpsNum > 0 ? j.FpsNum : 25, fd = j.FpsDen > 0 ? j.FpsDen : 1; double fps = (double)fn / fd; string rate = fn + "/" + fd; string ext = Path.GetExtension(outPath).ToLowerInvariant();
                int h = j.Height, limit = Math.Min(dev.MaxH, g.BoxH > 0 ? g.BoxH : 100000); if (h > limit) h = limit; string sc = h != j.Height ? "scale=-2:" + h + ":flags=" + ForgeHq.ScaleFlags : null; if (sc != null) log("Size limited to " + h + " lines" + (g.BoxH > 0 && g.BoxH <= dev.MaxH ? "" : " for " + dev.Name)); if (fps > dev.MaxFps + 0.5) { while (fps > dev.MaxFps + 0.5) { fd *= 2; fps /= 2; } rate = fn + "/" + fd; }
                // 1. scenes
                log("Finding the scenes…"); int total = (int)Math.Round(j.Duration * fps); if (total < 2) { err = "The video is too short."; return 2; }
                string sf = Path.Combine(dir, "scenes.txt"); List<double> cuts; if (File.Exists(sf)) cuts = File.ReadAllLines(sf).Select(Fx.D).Where(x => !double.IsNaN(x)).ToList(); else { cuts = Restoration3.Cuts(j.Path, 0, 0, null, cancel); File.WriteAllLines(sf, cuts.Select(Inv).ToArray()); } if (cancel()) { err = "Cancelled."; return -1; }
                double minLen = Math.Max(2.0, j.Duration / 160); var st = new List<int> { 0 }; foreach (var c in cuts.OrderBy(x => x)) { int f = (int)Math.Round(c * fps); if (f - st[st.Count - 1] >= minLen * fps && total - f >= fps) st.Add(f); }
                // one long shot is cut in parts of 60 s at most, so the settings can still follow the content
                var s2 = new List<int>(); for (int i = 0; i < st.Count; i++) { int a = st[i], b = i + 1 < st.Count ? st[i + 1] : total, n = Math.Max(1, (int)Math.Ceiling((b - a) / fps / 60)); for (int k = 0; k < n; k++) s2.Add(a + (int)((long)(b - a) * k / n)); }
                var sl = new List<Scene>(); for (int i = 0; i < s2.Count; i++) { int b = i + 1 < s2.Count ? s2[i + 1] : total; sl.Add(new Scene { F0 = s2[i], F1 = b - 1, S = s2[i] / fps, D = (b - s2[i]) / fps }); } rep.List = sl; rep.Scenes = sl.Count; log(sl.Count + " scenes"); prog(0.03);
                // 2. encoder choice, on samples of the whole video
                var cand = (g.Codec == "auto" ? dev.Codecs : new[] { g.Codec }).Select(SmartEncode.Find).Where(c => c != null && (g.Gpu || !c.Gpu) && SmartEncode.Usable(c)).ToList(); if (cand.Count == 0) cand.Add(SmartEncode.Find("h264"));
                string e2; ses = SmartEncode.SamplesFromSource(j, SmartEncode.PlanWindows(0, j.Duration, Math.Min(6, Math.Max(2, (int)(j.Duration / 20))), 1.6), string.Join(",", new[] { sc, "fps=" + rate }.Where(x => x != null).ToArray()), l => { }, cancel, out e2); if (e2 != null) { err = e2; return cancel() ? -1 : 3; } ses.FullSeconds = j.Duration;
                double audioK = !j.HasAudio ? 0 : dev.Eight || g.MaxMB > 0 && g.MaxMB / j.Duration < 0.12 ? 128 : 192; if (audioK > 0 && g.MaxMB > 0) audioK = Math.Min(audioK, Math.Max(40, Math.Round(g.MaxMB * 8000 / j.Duration * 0.3))); double budgetK = g.MaxMB > 0 ? Math.Max(40, g.MaxMB * 8000 * 0.985 / j.Duration - audioK) : 0; if (dev.MaxMbps > 0) budgetK = budgetK > 0 ? Math.Min(budgetK, dev.MaxMbps * 700) : 0;
                double left = g.MaxMinutes > 0 ? g.MaxMinutes * 60 * 0.9 - clock.Elapsed.TotalSeconds : 0; SmartEncode.Codec best = null; double bestVal = double.NegativeInfinity; int preset = 3, q0 = 0, ci = 0; double bestFps = 0;
                foreach (var c in cand)
                {
                    int pr = c.Gpu ? 4 : 3; SmartEncode.Point a = null, b = null;
                    while (true) { a = SmartEncode.Measure(ses, c, c.QDef - 3, pr, "mkv", cancel, out e2); if (cancel()) { err = "Cancelled."; return -1; } if (a == null || g.MaxMinutes <= 0) break; double need = total / Math.Max(0.1, a.Fps); if (need <= left * 0.72 || pr == 0) break; int np = Math.Max(0, pr - (need > left * 3 ? 2 : 1)); log(c.Label + ": " + a.Fps.ToString("0.0") + " fps, too slow for the time limit — faster preset"); pr = np; }
                    if (a == null) { log(c.Label + ": " + e2); continue; } b = SmartEncode.Measure(ses, c, c.QDef + 5, pr, "mkv", cancel, out e2); if (b == null) continue; double need2 = total / Math.Max(0.1, a.Fps); if (g.MaxMinutes > 0 && need2 > left && c != cand[cand.Count - 1]) { log(c.Label + ": does not fit in the time limit"); continue; }
                    // value: the score at the budget, or the size at the wanted score
                    double sl1 = (b.Score - a.Score) / (b.Q - a.Q), lk = (Math.Log(b.Kbps) - Math.Log(a.Kbps)) / (b.Q - a.Q), val; int q;
                    if (budgetK > 0) { q = (int)Math.Round(a.Q + (Math.Log(budgetK) - Math.Log(a.Kbps)) / Math.Min(-0.02, lk)); double qs = a.Q + (g.Score - a.Score) / Math.Min(-0.05, sl1); if (qs > q) { q = (int)Math.Round(qs); val = 1000 - Math.Exp(Math.Log(a.Kbps) + lk * (q - a.Q)) / 1000; } else val = a.Score + sl1 * (q - a.Q); }
                    else { q = (int)Math.Round(a.Q + (g.Score - a.Score) / Math.Min(-0.05, sl1)); val = -Math.Exp(Math.Log(a.Kbps) + lk * (q - a.Q)) / 1000; }
                    if (c.Gpu) val -= budgetK > 0 ? 0.6 : 0; log(c.Label + ": " + a.Score.ToString("0.0") + " / " + b.Score.ToString("0.0") + " at " + a.Kbps.ToString("0") + " / " + b.Kbps.ToString("0") + " kbit/s, " + a.Fps.ToString("0") + " fps"); if (val > bestVal) { bestVal = val; best = c; preset = pr; q0 = Math.Max(c.QMin, Math.Min(c.QMax, q)); bestFps = a.Fps; } ci++; prog(0.03 + 0.09 * ci / cand.Count);
                }
                if (best == null) { err = "No encoder could be measured. " + e2; return 3; } rep.Codec = best.Label; log("Encoder: " + best.Label + ", around " + best.Param + " " + q0); ses.Cleanup(); ses = null;
                // 3. each scene: faces / text, then two measures around the expected quality
                string mf = Path.Combine(dir, "measure-" + best.Key + "-" + preset + "-" + q0 + ".txt"); var known = new Dictionary<int, string[]>(); if (File.Exists(mf)) foreach (var l in File.ReadAllLines(mf)) { var f = l.Split(';'); if (f.Length >= 8) known[int.Parse(f[0])] = f; }
                int si = 0, ql = Math.Max(best.QMin, q0 - 4), qh = Math.Min(best.QMax, q0 + 5); bool measure = g.MaxMinutes <= 0 || total / Math.Max(1, bestFps) + sl.Count * 1.5 * fps * 2.4 / Math.Max(1, bestFps) < left;
                foreach (var s in sl)
                {
                    if (cancel()) { err = "Cancelled."; return -1; } si++; prog(0.12 + 0.18 * si / sl.Count); string[] kn;
                    if (g.Regions) { try { foreach (var t in s.D > 4 ? new[] { 0.25, 0.75 } : new[] { 0.5 }) { var r = RegionAi.Analyse(j.Path, s.S + s.D * t, j.Width, j.Height, null); if (r == null) continue; foreach (var f in r.Faces) { s.Faces = true; s.Roi.Add(RectangleF.Inflate(f.Box, f.Box.Width * 0.12f, f.Box.Height * 0.12f)); } foreach (var x in r.Text) { s.Text = true; s.Roi.Add(x); } } } catch { } if (s.Roi.Sum(r => r.Width * r.Height) > 0.45) s.Roi.Clear(); s.Roi = s.Roi.OrderByDescending(r => r.Width * r.Height).Take(6).ToList(); if (s.Faces || s.Text) s.Bonus = 0.8; }
                    if (known.TryGetValue(s.F0, out kn)) { s.Q1 = Fx.D(kn[1]); s.Q2 = Fx.D(kn[2]); s.Sc1 = Fx.D(kn[3]); s.Sc2 = Fx.D(kn[4]); s.K1 = Fx.D(kn[5]); s.K2 = Fx.D(kn[6]); continue; }
                    if (!measure) continue; log("Measuring scene " + si + " / " + sl.Count); double len = Math.Min(1.4, s.D); var one = SmartEncode.SamplesFromSource(j, new List<double[]> { new[] { s.S + (s.D - len) / 2, s.S + (s.D + len) / 2 } }, string.Join(",", new[] { sc, "fps=" + rate }.Where(x => x != null).ToArray()), l => { }, cancel, out e2);
                    try { if (e2 != null) continue; var a = SmartEncode.Measure(one, best, ql, Math.Max(0, preset), "mkv", cancel, out e2); var b = a == null ? null : SmartEncode.Measure(one, best, qh, preset, "mkv", cancel, out e2); if (b == null) continue; s.Q1 = a.Q; s.Q2 = b.Q; s.Sc1 = a.Score; s.Sc2 = Math.Min(b.Score, a.Score - 0.05); s.K1 = a.Kbps; s.K2 = Math.Min(b.Kbps, a.Kbps * 0.98); File.AppendAllText(mf, string.Join(";", new[] { s.F0.ToString(), Inv(s.Q1), Inv(s.Q2), Inv(s.Sc1), Inv(s.Sc2), Inv(s.K1), Inv(s.K2), "1" }) + "\n"); } finally { one.Cleanup(); }
                }
                var ok = sl.Where(s => s.Q2 > s.Q1).ToList(); if (ok.Count > 0) { double as1 = ok.Average(s => s.Sc1), as2 = ok.Average(s => s.Sc2), ak1 = ok.Average(s => s.K1), ak2 = ok.Average(s => s.K2); foreach (var s in sl.Where(x => x.Q2 <= x.Q1)) { s.Q1 = ql; s.Q2 = qh; s.Sc1 = as1; s.Sc2 = as2; s.K1 = ak1; s.K2 = ak2; } }
                Action<double, IEnumerable<Scene>> solve = (kbits, which) =>
                {
                    var l = which.ToList(); if (ok.Count == 0) { foreach (var s in l) s.Q = q0; return; } double lo = 40, hi = budgetK > 0 ? Math.Min(99, g.Score) : g.Score;
                    if (budgetK > 0) for (int k = 0; k < 40; k++) { double m = (lo + hi) / 2, sum = l.Sum(s => Kb(s, Qof(s, m, best)) * s.D); if (sum > kbits) hi = m; else lo = m; if (hi - lo < 0.02) break; } else lo = hi; foreach (var s in l) s.Q = Qof(s, lo, best);
                };
                solve(budgetK * j.Duration, sl); if (sl.Count > 1) log("Quality values: " + best.Param + " " + sl.Min(s => s.Q) + " to " + sl.Max(s => s.Q) + (sl.Any(s => s.Bonus > 0) ? ", " + sl.Count(s => s.Faces) + " scenes with faces, " + sl.Count(s => s.Text) + " with text favoured" : ""));
                // 4. scene by scene (finished scenes are kept: a stopped task continues)
                double used = 0; var enc = Stopwatch.StartNew(); int doneF = 0, freshF = 0; si = 0;
                foreach (var s in sl)
                {
                    si++; if (cancel()) { err = "Cancelled."; return -1; } string seg = Path.Combine(dir, "seg" + s.F0.ToString("0000000") + ".mkv"), tag = seg + "." + best.Key + "." + preset + ".ok";
                    if (!(File.Exists(tag) && File.Exists(seg)))
                    {
                        if (g.MaxMinutes > 0 && freshF > fps * 2) { double rem = g.MaxMinutes * 60 * 0.93 - clock.Elapsed.TotalSeconds, need = (total - doneF) / Math.Max(0.1, freshF / enc.Elapsed.TotalSeconds); if (need > rem && preset > 0) { preset--; tag = seg + "." + best.Key + "." + preset + ".ok"; log("Behind schedule: faster preset for the next scenes"); freshF = 0; enc.Restart(); } }
                        int code = EncodeScene(j, s, best, preset, dev, sc, rate, fps, seg, cancel, p => prog(0.3 + 0.62 * (doneF + p * s.Frames) / total), out err); if (code != 0) return code; File.WriteAllText(tag, s.Q.ToString()); freshF += s.Frames;
                    }
                    else { int q; if (int.TryParse(File.ReadAllText(tag), out q)) s.Q = q; } s.Bytes = SmartEncode.VideoStreamBytes(seg); used += s.Bytes * 8 / 1000.0; doneF += s.Frames; log("Scene " + si + " / " + sl.Count + ": " + best.Param + " " + s.Q + ", " + (s.Bytes * 8 / 1000.0 / s.D).ToString("0") + " kbit/s" + (s.Faces ? ", faces" : "") + (s.Text ? ", text" : ""));
                    // the rest of the budget follows what was really used
                    if (budgetK > 0 && si < sl.Count) { double corr = sl.Take(si).Sum(x => Kb(x, x.Q) * x.D); corr = corr > 0 ? Math.Max(0.5, Math.Min(2, used / corr)) : 1; solve((budgetK * j.Duration - used) / corr, sl.Skip(si)); }
                }
                // over the size limit: the scenes that cost most are encoded again a little lower
                for (int round = 0; round < 6 && budgetK > 0 && g.MaxMB > 0 && sl.Sum(s => s.Bytes) * 8 / 1000.0 > (g.MaxMB * 8000 * 0.995 - audioK * j.Duration); round++)
                    foreach (var s in sl.OrderByDescending(x => x.Bytes).Take(Math.Max(1, sl.Count / 3)).ToList()) { if (cancel()) { err = "Cancelled."; return -1; } double over = sl.Sum(x => x.Bytes) * 8 / 1000.0 / (g.MaxMB * 8000 * 0.985 - audioK * j.Duration); if (over <= 1) break; if (s.Q >= best.QMax) continue; s.Q = Math.Min(best.QMax, s.Q + Math.Max(1, (int)Math.Ceiling(Math.Log(over) / 0.12))); log("Over the size limit: a scene is encoded again at " + best.Param + " " + s.Q); string seg = Path.Combine(dir, "seg" + s.F0.ToString("0000000") + ".mkv"); int code = EncodeScene(j, s, best, preset, dev, sc, rate, fps, seg, cancel, null, out err); if (code != 0) return code; s.Bytes = SmartEncode.VideoStreamBytes(seg); }
                // room left and quality below the wish: the scenes squeezed most are encoded again a little higher
                Func<double> usedK = () => sl.Sum(x => x.Bytes) * 8 / 1000.0; double room = g.MaxMB * 8000 * 0.985 - audioK * j.Duration;
                for (int round = 0; round < sl.Count * 2 && budgetK > 0 && g.MaxMB > 0 && usedK() < room * 0.93; round++)
                {
                    if (g.MaxMinutes > 0 && clock.Elapsed.TotalSeconds > g.MaxMinutes * 60 * 0.75) break; var s = sl.Where(x => x.Q > best.QMin && !x.Full && x.Q > Qof(x, g.Score, best)).OrderByDescending(x => x.Q).FirstOrDefault(); if (s == null) break; if (cancel()) { err = "Cancelled."; return -1; }
                    double mine = s.Bytes * 8 / 1000.0, gain = Math.Log((mine + (room - usedK()) * 0.8) / Math.Max(1, mine)) / 0.12; int old = s.Q; long ob = s.Bytes; s.Q = Math.Max(Math.Max(best.QMin, Qof(s, g.Score, best)), old - Math.Max(1, Math.Min(8, (int)gain))); log("Room left: a scene is encoded again at " + best.Param + " " + s.Q); string seg = Path.Combine(dir, "seg" + s.F0.ToString("0000000") + ".mkv"), keep = seg + ".keep"; if (File.Exists(keep)) File.Delete(keep); File.Move(seg, keep);
                    int code = EncodeScene(j, s, best, preset, dev, sc, rate, fps, seg, cancel, null, out err); if (code != 0) return code; s.Bytes = SmartEncode.VideoStreamBytes(seg); if (usedK() > room) { File.Delete(seg); File.Move(keep, seg); s.Q = old; s.Bytes = ob; s.Full = true; } else File.Delete(keep);
                }
                // 5. joined without re-encoding, then checked
                prog(0.93); string list = Path.Combine(dir, "list.txt"); File.WriteAllText(list, string.Join("\n", sl.Select(s => "file 'seg" + s.F0.ToString("0000000") + ".mkv'").ToArray()) + "\n"); string au = !j.HasAudio ? "-an" : "-map 1:a? -c:a aac -b:a " + audioK.ToString("0") + "k";
                int c5 = Fx.Run("-f concat -safe 0 -i " + Fx.Q(list) + " -i " + Fx.Q(j.Path) + " -map 0:v:0 " + au + (ext == ".mkv" ? " -map 1:s? -c:s copy" : "") + " -c:v copy -map_metadata 1 -map_chapters 1" + (ext == ".mp4" ? " -movflags +faststart" + (best.Key.EndsWith("265") ? " -tag:v hvc1" : "") : "") + " " + Fx.Q(outPath), j.Duration, null, null, cancel, out err); if (c5 != 0) return c5;
                Check(j, outPath, g, sc, rate, total, rep, log, cancel); rep.Seconds = clock.Elapsed.TotalSeconds; prog(1); return 0;
            }
            catch (Exception ex) { err = ex.Message; return -2; }
            finally { if (ses != null) ses.Cleanup(); if (work == null) try { Directory.Delete(dir, true); } catch { } }
        }
        static double Kb(Scene s, double q) { double lk = (Math.Log(s.K2) - Math.Log(s.K1)) / Math.Max(1, s.Q2 - s.Q1); return Math.Exp(Math.Log(s.K1) + lk * (q - s.Q1)); }
        static int Qof(Scene s, double score, SmartEncode.Codec c) { double sl = (s.Sc2 - s.Sc1) / Math.Max(1, s.Q2 - s.Q1); double q = s.Q1 + (Math.Min(99.3, score + s.Bonus) - s.Sc1) / Math.Min(-0.04, sl); q = Math.Max(s.Q1 - 6, Math.Min(s.Q2 + 9, q)); return (int)Math.Max(c.QMin, Math.Min(c.QMax, Math.Round(q))); }

        static int EncodeScene(Job j, Scene s, SmartEncode.Codec c, int preset, Device dev, string sc, string rate, double fps, string seg, Func<bool> cancel, Action<double> prog, out string err)
        {
            var vf = new List<string>(); if (sc != null) vf.Add(sc); vf.Add("fps=" + rate);
            // faces and texts: x264 / x265 receive the regions and give them more bits
            if (!c.Gpu && (c.Key == "h264" || c.Key == "h265")) foreach (var r in s.Roi) { float x = Math.Max(0, r.X), y = Math.Max(0, r.Y), w = Math.Min(1 - x, r.Width), h = Math.Min(1 - y, r.Height); if (w <= 0.01 || h <= 0.01) continue; vf.Add("addroi=x=iw*" + Inv(x) + ":y=ih*" + Inv(y) + ":w=iw*" + Inv(w) + ":h=ih*" + Inv(h) + ":qoffset=-0.08"); }
            string a = c.Args(s.Q, preset, "mkv"); if (dev.MaxMbps > 0 && !c.Gpu && c.Key != "av1") a += " -maxrate " + (dev.MaxMbps * 1000).ToString("0") + "k -bufsize " + (dev.MaxMbps * 1500).ToString("0") + "k"; if (dev.Eight) a = a.Replace("yuv420p10le", "yuv420p").Replace("p010le", "yuv420p"); int gop = (int)Math.Round(fps * 4); a += " -g " + gop;
            string part = seg + ".part.mkv"; int code = Fx.Run("-ss " + Inv(Math.Max(0, (s.F0 - 0.4) / fps)) + " -i " + Fx.Q(j.Path) + " -map 0:v:0 -an -sn -dn -vf \"" + string.Join(",", vf.ToArray()) + "\" -frames:v " + s.Frames + " " + a + " " + Fx.Q(part), s.D, prog, l => { }, cancel, out err); if (code != 0) { try { File.Delete(part); } catch { } return code; } if (File.Exists(seg)) File.Delete(seg); File.Move(part, seg); return 0;
        }

        /// The file is really read again: errors, length, size, score on samples.
        static void Check(Job j, string outPath, Se2Goal g, string sc, string rate, int frames, Report_ rep, Action<string> log, Func<bool> cancel)
        {
            var o = Fx.Info(outPath); rep.Mb = new FileInfo(outPath).Length / 1048576.0; int bad = 0; Fx.Scan("-v error -i " + Fx.Q(outPath) + " -map 0:v:0 -f null -", l => { if (l.Trim().Length > 0) bad++; }, cancel); if (cancel()) return; int n = SmartEncode.CountFrames(outPath); var ns = rep.Notes;
            ns.Add(bad == 0 ? "OK  the whole file can be decoded" : "!!  " + bad + " decoding messages"); ns.Add(Math.Abs(n - frames) <= 2 ? "OK  " + n + " frames" : "!!  " + n + " frames instead of " + frames); ns.Add(Math.Abs(o.Duration - j.Duration) < 0.5 ? "OK  length " + Fx.Time(o.Duration, false) : "!!  length " + Fx.Time(o.Duration) + " instead of " + Fx.Time(j.Duration)); if (g.MaxMB > 0) ns.Add((rep.Mb * 1.048576 <= g.MaxMB * 1.0005 ? "OK  " : "!!  ") + (rep.Mb * 1.048576).ToString(g.MaxMB < 10 ? "0.00" : "0.0") + " MB for a limit of " + g.MaxMB.ToString("0.##") + " MB");
            string e; var ses = SmartEncode.SamplesFromSource(j, SmartEncode.PlanWindows(0, j.Duration, 4, 1.5), string.Join(",", new[] { sc, "fps=" + rate }.Where(x => x != null).ToArray()), l => { }, cancel, out e);
            try { if (e == null) { var s2 = SmartEncode.SamplesFromSource(o, SmartEncode.PlanWindows(0, j.Duration, 4, 1.5), null, l => { }, cancel, out e); try { if (e == null) { rep.Score = SmartEncode.Score(ses, s2.Ref, "check", null, cancel, out e); if (!double.IsNaN(rep.Score)) ns.Add("OK  " + SmartEncode.MetricName + " " + rep.Score.ToString("0.0") + " on samples of the final file"); } } finally { s2.Cleanup(); } } } finally { ses.Cleanup(); } foreach (var l in ns) log(l);
        }
    }

    /// Smart Encode 2.0 window.
    public class SmartEncode2Form : Studio5
    {
        class Chart : Control
        {
            public List<SmartEncode2.Scene> L = new List<SmartEncode2.Scene>(); public Chart() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; Dock = DockStyle.Fill; }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(BackColor); var l = L; if (l.Count == 0) { TextRenderer.DrawText(g, "The bit rate of every scene appears here during the encode.", Font, ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
                double tot = l.Sum(s => s.D), mx = Math.Max(1, l.Max(s => s.Bytes / Math.Max(0.1, s.D))), x = 0; int b = Height - Theme.S(20), W = Width; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var f = new Font("Segoe UI", 8f)) foreach (var s in l) { float w = (float)(s.D / tot * W), hh = (float)(s.Bytes / Math.Max(0.1, s.D) / mx * (b - Theme.S(18))); var r = new RectangleF((float)(x / tot * W) + 1, b - hh, Math.Max(1, w - 2), hh); if (hh > 0) using (var br = new SolidBrush(s.Faces ? Theme.Success : s.Text ? Theme.Accent1 : Theme.Cyan)) using (var p = Theme.Round(r, 3)) g.FillPath(br, p); if (w > Theme.S(26) && s.Bytes > 0) { TextRenderer.DrawText(g, s.Q.ToString(), f, new Rectangle((int)r.X, (int)r.Y - Theme.S(16), (int)w, Theme.S(16)), Theme.Muted, TextFormatFlags.HorizontalCenter); TextRenderer.DrawText(g, Fx.Time(s.S, false).Substring(3), f, new Rectangle((int)r.X, b + 2, (int)w, Theme.S(16)), Theme.Muted, TextFormatFlags.HorizontalCenter); } x += s.D; }
            }
        }
        readonly TextBox file; readonly NumericUpDown mb, min, score; readonly ComboBox dev, codec, size; readonly CheckBox reg, gpu, cM, cT; readonly Chart chart; readonly Tiles5 tiles; readonly TextBox logBox;
        public SmartEncode2Form(string f) : base("Forge Smart Encode 2.0", "Each scene at its own quality, inside your size and your time", "chart", 1180, 780)
        {
            Act("Encode", "play", () => Go(false), true); Act("Add to the Render Manager", "clock", () => Go(true));
            var top = new Card5 { Title = "What you want", Icon = "sliders", Dock = DockStyle.Top, Height = Theme.S(214) }; var fl = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Panel }; top.Controls.Add(fl);
            fl.Controls.Add(MkLabel("Video")); file = new TextBox { Width = Theme.S(720), Text = f ?? "", BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, Theme.S(4), Theme.S(6), 0) }; fl.Controls.Add(file); var b = MkBtn(fl, "Browse…", "folder", () => { var x = Pick(VideoFilter); if (x != null) file.Text = x; }); fl.SetFlowBreak(b, true);
            cM = new ForgeCheck { Text = "File of at most", AutoSize = true, Checked = true, Margin = new Padding(0, Theme.S(7), Theme.S(4), 0) }; fl.Controls.Add(cM); mb = Num(1, 1000000, 2000, 90); fl.Controls.Add(mb); fl.Controls.Add(MkLabel("MB")); cT = new ForgeCheck { Text = "encoded in less than", AutoSize = true, Checked = true, Margin = new Padding(Theme.S(16), Theme.S(7), Theme.S(4), 0) }; fl.Controls.Add(cT); min = Num(1, 100000, 30, 70); fl.Controls.Add(min); fl.Controls.Add(MkLabel("minutes")); fl.Controls.Add(MkLabel("     wanted " + SmartEncode.MetricName)); score = Num(60, 99.5m, 95, 70); score.DecimalPlaces = 1; fl.Controls.Add(score); fl.SetFlowBreak(score, true);
            fl.Controls.Add(MkLabel("Played on")); dev = MkCombo(fl, 230, 0, SmartEncode2.Devices.Select(d => d.Name).ToArray()); fl.Controls.Add(MkLabel("Codec")); codec = MkCombo(fl, 230, 0, new[] { "Automatic (compared)" }.Concat(SmartEncode.All.Select(c => c.Label)).ToArray()); fl.Controls.Add(MkLabel("Height")); size = MkCombo(fl, 110, 0, "Original", "2160", "1440", "1080", "720"); fl.SetFlowBreak(size, true);
            reg = new ForgeCheck { Text = "Faces and texts first", AutoSize = true, Checked = true, Margin = new Padding(0, Theme.S(8), Theme.S(18), 0) }; gpu = new ForgeCheck { Text = "Compare the graphics card encoders too", AutoSize = true, Checked = true, Margin = new Padding(0, Theme.S(8), 0, 0) }; fl.Controls.Add(reg); fl.Controls.Add(gpu);
            var ct = new Card5 { Dock = DockStyle.Bottom, Height = Theme.S(96), Padding = new Padding(Theme.S(14), Theme.S(10), Theme.S(14), Theme.S(6)) }; tiles = new Tiles5 { Dock = DockStyle.Fill, Items = new List<string[]> { new[] { "Encoder", "—" }, new[] { "Size", "—" }, new[] { SmartEncode.MetricName, "—" }, new[] { "Time", "—" }, new[] { "Scenes", "—" } } }; ct.Controls.Add(tiles);
            var mid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Theme.Bg, Padding = new Padding(0, Theme.S(12), 0, Theme.S(12)) }; mid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58)); mid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            var cc = new Card5 { Title = "Bits per scene   (green: faces, amber: text)", Icon = "chart", Dock = DockStyle.Fill, Margin = new Padding(0, 0, Theme.S(6), 0) }; chart = new Chart(); cc.Controls.Add(chart); var cl = new Card5 { Title = "Decisions", Icon = "log", Dock = DockStyle.Fill, Margin = new Padding(Theme.S(6), 0, 0, 0) }; logBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical, Font = new Font("Segoe UI", 9f) }; cl.Controls.Add(logBox); mid.Controls.Add(cc, 0, 0); mid.Controls.Add(cl, 1, 0);
            Body.Controls.Add(mid); Body.Controls.Add(ct); Body.Controls.Add(top);
        }
        static NumericUpDown Num(decimal lo, decimal hi, decimal v, int w) { return new ForgeNum { Minimum = lo, Maximum = hi, Value = v, Width = Theme.S(w), BackColor = Theme.Card, ForeColor = Theme.Text, Margin = new Padding(0, Theme.S(4), Theme.S(2), 0) }; }
        public Se2Goal Goal() { return new Se2Goal { MaxMB = cM.Checked ? (double)mb.Value : 0, MaxMinutes = cT.Checked ? (double)min.Value : 0, Score = (double)score.Value, Device = SmartEncode2.Devices[dev.SelectedIndex].Key, Codec = codec.SelectedIndex == 0 ? "auto" : SmartEncode.All[codec.SelectedIndex - 1].Key, Regions = reg.Checked, Gpu = gpu.Checked, BoxH = new[] { 0, 2160, 1440, 1080, 720 }[size.SelectedIndex] }; }
        public void SetLimits(double m, double t) { mb.Value = (decimal)m; min.Value = (decimal)t; }
        public void Go(bool queue)
        {
            string f = file.Text.Trim(); if (!File.Exists(f)) { Say("Choose a video."); return; } var g = Goal(); string o = Fx.OutPath(f, "Smart 2.0", SmartEncode2.Devices[dev.SelectedIndex].Ext); if (queue) { RenderQueue.Add(new RenderTask { Kind = "smart2", Input = f, Output = o, P = g.Write() }); RenderManagerForm.Open(this); return; }
            if (Busy) return; logBox.Clear(); chart.L = new List<SmartEncode2.Scene>(); var sw = Stopwatch.StartNew(); Work(() =>
            {
                string e; int c = SmartEncode2.Run(Fx.Info(f), g, o, null, Prog, l => { Say(l); UI(() => { logBox.AppendText(l + "\r\n"); if (SmartEncode2.Last != null) { chart.L = SmartEncode2.Last.List; chart.Invalidate(); } }); }, () => Stop, out e); var r = SmartEncode2.Last; Say(c == 0 ? "Written: " + o : "Failed: " + e);
                if (c == 0) UI(() => { chart.Invalidate(); tiles.Items = new List<string[]> { new[] { "Encoder", r.Codec }, new[] { "Size", (r.Mb * 1.048576).ToString("0.0") + " MB", g.MaxMB > 0 ? "limit " + g.MaxMB.ToString("0") + " MB" : "" }, new[] { SmartEncode.MetricName, r.Score.ToString("0.0"), "on the final file" }, new[] { "Time", TimeSpan.FromSeconds(sw.Elapsed.TotalSeconds).ToString(@"h\:mm\:ss"), g.MaxMinutes > 0 ? "limit " + g.MaxMinutes.ToString("0") + " min" : "" }, new[] { "Scenes", r.Scenes.ToString(), "quality " + r.List.Min(s => s.Q) + " – " + r.List.Max(s => s.Q) } }; tiles.Invalidate(); });
            });
        }
    }
}
