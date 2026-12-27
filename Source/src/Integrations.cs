using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace FFmpegForge
{
    /// 4.1 Forge Toolbox integrations: MediaInfo, OpenImageIO and RAW (rawpy) in the Tools Python environment,
    /// ExifTool (Tools folder), MKVToolNix (your installation) and VapourSynth (installed with QTGMC).
    public static class Integrations
    {
        static bool Site(string pkg)
        {
            string root = Path.Combine(ColorTools.Root, "venv");
            foreach (var sp in new[] { Path.Combine(root, "Lib", "site-packages") }.Concat(Directory.Exists(Path.Combine(root, "lib")) ? Directory.GetDirectories(Path.Combine(root, "lib")).Select(d => Path.Combine(d, "site-packages")) : new string[0]))
                if (Directory.Exists(Path.Combine(sp, pkg))) return true;
            return false;
        }

        public static bool MediaInfoReady { get { return ColorTools.Python != null && Site("pymediainfo"); } }
        public static bool MediaToolsReady { get { return ColorTools.Python != null && Site("OpenImageIO") && Site("rawpy"); } }

        public static string ExifTool
        {
            get
            {
                foreach (var p in new[] { Path.Combine(ColorTools.Root, "exiftool", "exiftool.exe"), Path.Combine(AppPaths.AppDir, "exiftool.exe"), Path.Combine(ColorTools.Root, "exiftool", "exiftool") })
                    if (File.Exists(p)) return p;
                return Which(AppPaths.IsWindows ? "exiftool.exe" : "exiftool");
            }
        }

        static string MkvDir
        {
            get
            {
                var c = new List<string> { Path.Combine(ColorTools.Root, "mkvtoolnix"), Path.Combine(AppPaths.AppDir, "mkvtoolnix") };
                foreach (var pf in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)") })
                    if (!string.IsNullOrEmpty(pf)) c.Add(Path.Combine(pf, "MKVToolNix"));
                foreach (var d in c) if (File.Exists(Path.Combine(d, AppPaths.IsWindows ? "mkvmerge.exe" : "mkvmerge"))) return d;
                string w = Which(AppPaths.IsWindows ? "mkvmerge.exe" : "mkvmerge");
                return w != null ? Path.GetDirectoryName(w) : null;
            }
        }
        public static string MkvMerge { get { string d = MkvDir; return d == null ? null : Path.Combine(d, AppPaths.IsWindows ? "mkvmerge.exe" : "mkvmerge"); } }
        static string MkvTool(string n) { string d = MkvDir; return d == null ? null : Path.Combine(d, AppPaths.IsWindows ? n + ".exe" : n); }

        static string Which(string exe)
        {
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
                try { string p = Path.Combine(d.Trim(), exe); if (File.Exists(p)) return p; } catch { }
            return null;
        }

        static string Script(string root, string name)
        {
            Directory.CreateDirectory(root);
            string p = Path.Combine(root, name);
            using (var s = typeof(Integrations).Assembly.GetManifestResourceStream(name))
            using (var r = new StreamReader(s, Encoding.UTF8)) File.WriteAllText(p, r.ReadToEnd().Replace("\r\n", "\n"), new UTF8Encoding(false));
            return p;
        }

        /// Runs a program, returns stdout (stderr in err).
        public static int Exec(string exe, string args, out string output, out string err, int timeoutMs = 600000)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            using (var p = Process.Start(psi))
            {
                var e = p.StandardError.ReadToEndAsync();
                output = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                err = e.Result;
                return p.HasExited ? p.ExitCode : -1;
            }
        }

        static int Media(string args, out string output, out string err)
        {
            return Exec(ColorTools.Python, "-I " + Fx.Q(Script(ColorTools.Root, "forge_media.py")) + " " + args, out output, out err);
        }

        public static string MediaInfo(string f, bool json, out string err)
        {
            string o;
            if (Media("mediainfo " + Fx.Q(f) + (json ? " json" : ""), out o, out err) != 0) return null;
            return o;
        }

        public static string Oiio(string f, string ext, string bits, Action<string> log, out string err)
        {
            string o;
            if (string.IsNullOrEmpty(ext))
            {
                if (Media("oiioinfo " + Fx.Q(f), out o, out err) != 0) return null;
                foreach (var l in o.Split('\n').Take(60)) log("  " + l.TrimEnd());
                string r = Fx.OutPath(f, "OpenImageIO", ".txt"); File.WriteAllText(r, o); return r;
            }
            string dst = Fx.OutPath(f, null, ext);
            if (Media("oiioconv " + Fx.Q(f) + " " + Fx.Q(dst) + " " + bits, out o, out err) != 0 || !File.Exists(dst)) { if (string.IsNullOrEmpty(err)) err = o; return null; }
            return dst;
        }

        public static string Raw(string f, int wb, double ev, int hl, int demosaic, int outKind, bool half, Action<string> log, out string err)
        {
            string ext = new[] { ".tif", ".png", ".exr", ".jpg" }[outKind];
            string dst = Fx.OutPath(f, "developed", ext), o;
            int code = Media("raw " + Fx.Q(f) + " " + Fx.Q(dst) + " " + wb + " " + Fx.F(ev) + " " + hl + " " + demosaic + " " + (half ? 1 : 0), out o, out err);
            if (code != 0 || !File.Exists(dst)) { if (string.IsNullOrEmpty(err)) err = o; return null; }
            log("  " + o.Trim());
            return dst;
        }

        public static string Mkv(string f, int op, string title, Action<string> log, Func<bool> cancel, out string err)
        {
            string o, e; err = null;
            switch (op)
            {
                case 0:
                    if (Exec(MkvMerge, "-J " + Fx.Q(f), out o, out e) > 1) { err = e + o; return null; }
                    var d = MiniJson.Parse(o) as Dictionary<string, object>;
                    var tracks = d != null && d.ContainsKey("tracks") ? d["tracks"] as List<object> : null;
                    if (tracks != null) foreach (Dictionary<string, object> t in tracks) { var pr = t.ContainsKey("properties") ? t["properties"] as Dictionary<string, object> : null; log("  #" + MiniJson.Str(t, "id") + " " + MiniJson.Str(t, "type") + " " + MiniJson.Str(t, "codec") + (pr != null ? "  " + MiniJson.Str(pr, "language") + " " + MiniJson.Str(pr, "track_name") : "")); }
                    string r = Fx.OutPath(f, "mkvmerge", ".json"); File.WriteAllText(r, o); return r;
                case 1:
                    string dst = Fx.OutPath(f, "remux", ".mkv");
                    int c1 = Exec(MkvMerge, "-o " + Fx.Q(dst) + " " + Fx.Q(f), out o, out e);
                    if (c1 > 1) { err = o + e; return null; }   // 1 = warnings
                    if (c1 == 1) log("  mkvmerge warnings: " + o.Split('\n').FirstOrDefault(x => x.Contains("Warning")));
                    return dst;
                case 2:
                    {
                        if (Exec(MkvMerge, "-J " + Fx.Q(f), out o, out e) > 1) { err = e + o; return null; }
                        var dj = MiniJson.Parse(o) as Dictionary<string, object>;
                        string dir = Path.Combine(Path.GetDirectoryName(f), Path.GetFileNameWithoutExtension(f) + " - tracks"); Directory.CreateDirectory(dir);
                        var ts = new StringBuilder("tracks");
                        var tl = dj != null && dj.ContainsKey("tracks") ? dj["tracks"] as List<object> : new List<object>();
                        foreach (Dictionary<string, object> t in tl)
                        {
                            string codec = (MiniJson.Str(t, "codec") ?? "").ToLowerInvariant();
                            string ext = codec.Contains("avc") ? ".h264" : codec.Contains("hevc") ? ".h265" : codec.Contains("av1") ? ".obu" : codec.Contains("aac") ? ".aac" : codec.Contains("ac-3") || codec.Contains("e-ac-3") ? ".ac3" : codec.Contains("dts") ? ".dts" : codec.Contains("truehd") ? ".thd" : codec.Contains("flac") ? ".flac" : codec.Contains("opus") ? ".opus" : codec.Contains("subrip") ? ".srt" : codec.Contains("ssa") ? ".ass" : codec.Contains("pgs") ? ".sup" : ".bin";
                            ts.Append(" " + MiniJson.Str(t, "id") + ":" + Fx.Q(Path.Combine(dir, "track" + MiniJson.Str(t, "id") + "_" + MiniJson.Str(t, "type") + ext)));
                        }
                        if (Exec(MkvTool("mkvextract"), Fx.Q(f) + " " + ts + " chapters " + Fx.Q(Path.Combine(dir, "chapters.xml")), out o, out e) > 1) { err = o + e; return null; }
                        var att = dj != null && dj.ContainsKey("attachments") ? dj["attachments"] as List<object> : null;
                        if (att != null && att.Count > 0)
                            Exec(MkvTool("mkvextract"), Fx.Q(f) + " attachments " + string.Join(" ", att.Cast<Dictionary<string, object>>().Select(a => MiniJson.Str(a, "id") + ":" + Fx.Q(Path.Combine(dir, MiniJson.Str(a, "file_name") ?? ("attachment" + MiniJson.Str(a, "id"))))).ToArray()), out o, out e);
                        log("  " + Directory.GetFiles(dir).Length + " files extracted");
                        return dir;
                    }
                default:
                    if (Path.GetExtension(f).ToLowerInvariant() != ".mkv") { err = "mkvpropedit edits Matroska files (.mkv) only."; return null; }
                    if (Exec(MkvTool("mkvpropedit"), Fx.Q(f) + " --edit info --set " + Fx.Q("title=" + title), out o, out e) > 1) { err = o + e; return null; }
                    log("  title set in place: " + title);
                    return f;
            }
        }

        public static string Exif(string f, int op, string src, Action<string> log, out string err)
        {
            string o, e; err = null;
            string et = ExifTool;
            switch (op)
            {
                case 0:
                    if (Exec(et, "-a -G1 -s -charset filename=utf8 " + Fx.Q(f), out o, out e) != 0) { err = e; return null; }
                    foreach (var l in o.Split('\n').Take(70)) log("  " + l.TrimEnd());
                    string r = Fx.OutPath(f, "ExifTool", ".txt"); File.WriteAllText(r, o); return r;
                case 1:
                case 2:
                    {
                        string dst = Fx.OutPath(f, op == 1 ? "no GPS" : "no metadata", Path.GetExtension(f));
                        string args = (op == 1 ? "-gps:all= -xmp:geotag= -keys:gps*= -location*= " : "-all= -tagsfromfile @ -colorspacetags -orientation ") + "-charset filename=utf8 -o " + Fx.Q(dst) + " " + Fx.Q(f);
                        if (Exec(et, args, out o, out e) != 0 || !File.Exists(dst)) { err = e + o; return null; }
                        return dst;
                    }
                default:
                    {
                        if (!File.Exists(src)) { err = "Choose the metadata source file."; return null; }
                        string dst = Fx.OutPath(f, "metadata copied", Path.GetExtension(f));
                        File.Copy(f, dst);
                        if (Exec(et, "-overwrite_original -charset filename=utf8 -tagsfromfile " + Fx.Q(src) + " -all:all " + Fx.Q(dst), out o, out e) != 0) { err = e + o; return null; }
                        return dst;
                    }
            }
        }

        public const string VpyTemplate =
            "# FFmpeg Forge - VapourSynth script. 'src' is the path of the selected video; 'core' and 'vs' are ready.\n" +
            "# BestSource (bs), znedi3, zsmooth, mvtools, resize2, akarin and vszip are installed with QTGMC.\n" +
            "clip = core.bs.VideoSource(src)\n" +
            "# examples:\n" +
            "# clip = core.zsmooth.TemporalSoften(clip, radius=2, threshold=[4, 6])   # light temporal denoise\n" +
            "# clip = core.resize2.Spline36(clip, 1920, 1080)\n" +
            "# from vsdeinterlace import QTempGaussMC; clip = QTempGaussMC(clip).bob()   # QTGMC\n" +
            "clip.set_output()\n";

        /// VapourSynth script → FFmpeg (y4m pipe between the two processes).
        public static string VapourSynth(string f, string script, int enc, Action<string> log, Action<double> prog, Func<bool> cancel, out string err)
        {
            err = null;
            if (string.IsNullOrEmpty(script) || !File.Exists(script))
            {
                string t = Path.Combine(Path.GetDirectoryName(f), Path.GetFileNameWithoutExtension(f) + ".vpy");
                if (!File.Exists(t)) File.WriteAllText(t, VpyTemplate);
                try { Process.Start("notepad.exe", Fx.Q(t)); } catch { }
                err = "A template script was written: " + t + " — edit it, choose it as the script and run again.";
                return null;
            }
            string[] encs = { "-c:v libx264 -crf 16 -preset slow -pix_fmt yuv420p -c:a aac -b:a 256k", "-c:v libx265 -crf 18 -preset slow -pix_fmt yuv420p10le -c:a copy", "-c:v ffv1 -level 3 -c:a copy", "-c:v prores_ks -profile:v 3 -pix_fmt yuv422p10le -c:a pcm_s24le" };
            string[] exts = { ".mp4", ".mkv", ".mkv", ".mov" };
            string dst = Fx.OutPath(f, "VapourSynth", exts[enc]);
            var py = new ProcessStartInfo(Qtgmc.Python, "-I " + Fx.Q(Script(Qtgmc.Root, "forge_vpy.py")) + " " + Fx.Q(script) + " " + Fx.Q(f))
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(script) };
            var ff = new ProcessStartInfo(Runner.FFmpeg, "-hide_banner -nostdin -y -loglevel error -f yuv4mpegpipe -i - -i " + Fx.Q(f) + " -map 0:v -map 1:a? " + encs[enc] + " -shortest " + Fx.Q(dst))
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true };
            var tail = new List<string>();
            using (var p1 = new Process { StartInfo = py })
            using (var p2 = new Process { StartInfo = ff })
            {
                p1.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    if (e.Data.StartsWith("FORGE_VPY_PROGRESS ")) { var a = e.Data.Split(' '); double d = Fx.D(a[1]), t = Fx.D(a[2]); if (t > 0) prog(d / t); }
                    else if (e.Data.StartsWith("FORGE_VPY ")) log("  " + e.Data.Substring(10));
                    else lock (tail) { tail.Add(e.Data); if (tail.Count > 15) tail.RemoveAt(0); }
                };
                p2.ErrorDataReceived += (s, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) lock (tail) tail.Add("ffmpeg: " + e.Data); };
                p1.Start(); p2.Start(); p1.BeginErrorReadLine(); p2.BeginErrorReadLine();
                var pump = new Thread(() => { try { p1.StandardOutput.BaseStream.CopyTo(p2.StandardInput.BaseStream, 1 << 20); } catch { } try { p2.StandardInput.Close(); } catch { } }) { IsBackground = true };
                pump.Start();
                while (!p2.WaitForExit(300)) if (cancel()) { try { p1.Kill(); } catch { } try { p2.Kill(); } catch { } err = "Cancelled"; return null; }
                p1.WaitForExit(5000);
                if (p2.ExitCode != 0 || !File.Exists(dst)) { lock (tail) err = string.Join("\n", tail.ToArray()); return null; }
            }
            return dst;
        }
    }
}
