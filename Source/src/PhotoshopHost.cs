using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FFmpegForge
{
    /// The conversion of the Explorer menu, without its window (AI Models).
    public class PsHost
    {
        readonly QuickForm quick; public PsHost() { quick = new QuickForm { ShowInTaskbar = false, TopMost = true }; GC.KeepAlive(quick.Handle); Touch(quick); }
        static void Touch(Control p) { foreach (Control c in p.Controls) { GC.KeepAlive(c.Handle); Touch(c); } }
        public string Convert(string id, string path, string dir, Action<string, double> say, Func<bool> stop, out string err) { return quick.One(id, path, dir, say, stop, out err); }
    }

    /// The layer given by the Photoshop filter (folder with in.raw, icc.bin and job.txt) and where its result goes.
    public class PsJob
    {
        public string Dir, Studio, Host; public int W, H, Planes, Depth, Res; public bool Ui, Selection; public long Owner; public PsImage Src;
        public static PsJob Load(string dir)
        {
            var d = new Dictionary<string, string>(); foreach (var l in File.ReadAllLines(Path.Combine(dir, "job.txt"), Encoding.UTF8)) { int k = l.IndexOf('='); if (k > 0) d[l.Substring(0, k)] = l.Substring(k + 1).Trim(); }
            Func<string, long> n = k => { string v; long x; return d.TryGetValue(k, out v) && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out x) ? x : 0; };
            var j = new PsJob { Dir = dir, Studio = d["studio"], Host = d.ContainsKey("host") ? d["host"] : "", W = (int)n("w"), H = (int)n("h"), Planes = (int)n("planes"), Depth = (int)n("depth"), Ui = n("ui") == 1, Owner = n("owner"), Selection = n("selection") == 1, Res = (int)n("res") };
            if (j.W < 1 || j.H < 1 || (j.Planes != 3 && j.Planes != 4) || (j.Depth != 8 && j.Depth != 16)) throw new Exception("The filter gave no picture."); if ((long)j.W * j.H > 150000000) throw new Exception("Pictures up to 150 megapixels are accepted."); int bp = j.Depth / 8; j.Src = new PsImage(j.W, j.H, j.Planes == 4);
            using (var f = File.OpenRead(Path.Combine(dir, "in.raw"))) for (int y = 0; y < j.H; y += 256) { int r = Math.Min(256, j.H - y); var b = new byte[(long)j.W * r * j.Planes * bp]; int g = 0, k; while (g < b.Length && (k = f.Read(b, g, b.Length - g)) > 0) g += k; if (g < b.Length) throw new Exception("The picture is incomplete."); if (bp == 2) Wide(b); j.Src.Put(b, 0, y, j.W, r, j.Planes, j.Depth); }
            return j;
        }
        /// Photoshop counts 16-bit values from 0 to 32768.
        static void Wide(byte[] b) { FrameLab.Rows(b.Length / 2, (a, z) => { for (int i = a; i < z; i++) { int v = b[i * 2] | b[i * 2 + 1] << 8; v = Math.Min(65535, (int)(((long)v * 65535 + 16384) >> 15)); b[i * 2] = (byte)v; b[i * 2 + 1] = (byte)(v >> 8); } }); }
        static void Narrow(byte[] b) { FrameLab.Rows(b.Length / 2, (a, z) => { for (int i = a; i < z; i++) { int v = b[i * 2] | b[i * 2 + 1] << 8; v = (int)(((long)v * 32768 + 32767) / 65535); b[i * 2] = (byte)v; b[i * 2 + 1] = (byte)(v >> 8); } }); }
        public void Write(PsImage o)
        {
            if (o.W != W || o.H != H) throw new Exception("The result has another size."); string t = Path.Combine(Dir, "out.tmp"); using (var f = File.Create(t)) for (int y = 0; y < H; y += 256) { var b = o.Get(y, Math.Min(256, H - y), Depth, false); if (Depth == 16) Narrow(b); f.Write(b, 0, b.Length); } string x = Path.Combine(Dir, "out.raw"); if (File.Exists(x)) File.Delete(x); File.Move(t, x);
        }

        // ------------------------------------------------------------------ results of another size: a new picture in Photoshop, not saved anywhere
        public static string OpenDir { get { string d = Path.Combine(Path.GetTempPath(), "FFmpegForge-open"); Directory.CreateDirectory(d); foreach (var o in Directory.GetDirectories(d)) try { if ((DateTime.Now - Directory.GetCreationTime(o)).TotalHours > 20) Directory.Delete(o, true); } catch { } return d; } }
        public string Export(PsImage o, string name)
        {
string d = Path.Combine(OpenDir, Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(d); string f = Path.Combine(d, name + ".png");      // only the way to Photoshop: taken away as soon as it is open
            int c = o.A != null ? 4 : 3, bp = Depth / 8; byte[] icc = null; string ip = Path.Combine(Dir, "icc.bin"); if (File.Exists(ip)) icc = File.ReadAllBytes(ip);
            using (var s = File.Create(f))
            {
                s.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8); var h = new byte[13]; Be(h, 0, o.W); Be(h, 4, o.H); h[8] = (byte)Depth; h[9] = (byte)(c == 4 ? 6 : 2); Chunk(s, "IHDR", h, 13);
                if (icc != null) { var m = new MemoryStream(); var nm = Encoding.ASCII.GetBytes("ICC profile\0\0"); m.Write(nm, 0, nm.Length); var z = Zlib(icc); m.Write(z, 0, z.Length); Chunk(s, "iCCP", m.ToArray(), (int)m.Length); } if (Res > 0) { var p = new byte[9]; Be(p, 0, (int)Math.Round(Res / 0.0254)); Be(p, 4, (int)Math.Round(Res / 0.0254)); p[8] = 1; Chunk(s, "pHYs", p, 9); }
                uint a1 = 1, a2 = 0; using (var part = new IdatStream(s)) { part.Write(new byte[] { 0x78, 0x01 }, 0, 2); using (var df = new DeflateStream(part, CompressionLevel.Fastest, true)) for (int y = 0; y < o.H; y += 64) { int r = Math.Min(64, o.H - y), rb = o.W * c * bp; var b = o.Get(y, r, Depth); if (bp == 2) for (int i = 0; i < b.Length; i += 2) { byte q = b[i]; b[i] = b[i + 1]; b[i + 1] = q; } var line = new byte[(rb + 1) * r]; FrameLab.Rows(r, (u, v) => { for (int yy = u; yy < v; yy++) { int si = yy * rb, di = yy * (rb + 1); line[di++] = 1; int px = c * bp; for (int i = 0; i < rb; i++) line[di + i] = (byte)(b[si + i] - (i >= px ? b[si + i - px] : 0)); } }); df.Write(line, 0, line.Length); Adler(line, ref a1, ref a2); } var ad = new byte[4]; Be(ad, 0, (int)(a2 << 16 | a1)); part.Write(ad, 0, 4); }
                Chunk(s, "IEND", new byte[0], 0);
            }
            return f;
        }
        static void Adler(byte[] b, ref uint a, ref uint c) { int i = 0; while (i < b.Length) { int e = Math.Min(b.Length, i + 5552); for (; i < e; i++) { a += b[i]; c += a; } a %= 65521; c %= 65521; } }
        static byte[] Zlib(byte[] d) { var m = new MemoryStream(); m.WriteByte(0x78); m.WriteByte(0x9C); using (var z = new DeflateStream(m, CompressionMode.Compress, true)) z.Write(d, 0, d.Length); uint a = 1, b = 0; Adler(d, ref a, ref b); var t = new byte[4]; Be(t, 0, (int)(b << 16 | a)); m.Write(t, 0, 4); return m.ToArray(); }
        static void Be(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
        static readonly uint[] crc = Enumerable.Range(0, 256).Select(n => { uint c = (uint)n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; return c; }).ToArray();
        static void Chunk(Stream s, string type, byte[] d, int n) { var h = new byte[4]; Be(h, 0, n); s.Write(h, 0, 4); var t = Encoding.ASCII.GetBytes(type); uint c = 0xFFFFFFFF; foreach (var b in t) c = crc[(c ^ b) & 255] ^ (c >> 8); for (int i = 0; i < n; i++) c = crc[(c ^ d[i]) & 255] ^ (c >> 8); s.Write(t, 0, 4); s.Write(d, 0, n); Be(h, 0, (int)(c ^ 0xFFFFFFFF)); s.Write(h, 0, 4); }
        class IdatStream : Stream
        {
            readonly Stream s; readonly byte[] b = new byte[1 << 20]; int n; public IdatStream(Stream t) { s = t; } void Out() { if (n > 0) Chunk(s, "IDAT", b, n); n = 0; }
            public override void Write(byte[] d, int o, int c) { while (c > 0) { int k = Math.Min(c, b.Length - n); Buffer.BlockCopy(d, o, b, n, k); n += k; o += k; c -= k; if (n == b.Length) Out(); } }
            protected override void Dispose(bool x) { if (x) Out(); base.Dispose(x); }
            public override void Flush() { } public override bool CanRead { get { return false; } } public override bool CanSeek { get { return false; } } public override bool CanWrite { get { return true; } } public override long Length { get { return 0; } } public override long Position { get { return 0; } set { } }
            public override int Read(byte[] d, int o, int c) { throw new NotSupportedException(); } public override long Seek(long o, SeekOrigin r) { throw new NotSupportedException(); } public override void SetLength(long v) { }
        }

        // ------------------------------------------------------------------ settings kept between two uses
        static string File_ { get { Directory.CreateDirectory(AppPaths.DataDir); return Path.Combine(AppPaths.DataDir, "photoshop.json"); } }
        public static Dictionary<string, object> Saved(string studio) { try { var d = MiniJson.Parse(File.ReadAllText(File_)) as Dictionary<string, object>; object o; if (d != null && d.TryGetValue(studio, out o)) return o as Dictionary<string, object>; } catch { } return null; }
        public static void Save(string studio, Dictionary<string, object> s) { try { Dictionary<string, object> d = null; try { d = MiniJson.Parse(File.ReadAllText(File_)) as Dictionary<string, object>; } catch { } d = d ?? new Dictionary<string, object>(); d[studio] = s; d["last"] = studio; File.WriteAllText(File_, MiniJson.Write(d)); } catch { } }
    }

    /// ForgePhotoshop.exe: the window of the filter (--filter folder), and the setup (double-click).
    public static class PsSetup
    {
        public const string Version = "2.1"; public static string Exe { get { return typeof(PsSetup).Assembly.Location; } }
        public static bool Mine(string[] a) { if (a.Length > 0 && (a[0] == "--filter" || a[0] == "--ps-copy" || a[0] == "--ps-remove" || a[0] == "--ps-open")) return true; try { return a.Length == 0 && Path.GetFileName(Exe).StartsWith("ForgePhotoshop", StringComparison.OrdinalIgnoreCase); } catch { return false; } }
        public static void Main_(string[] a)
        {
            if (a.Length > 0 && a[0] == "--ps-copy") { Environment.ExitCode = CopyAll(a.Skip(1).ToArray()); return; } if (a.Length > 0 && a[0] == "--ps-remove") { Environment.ExitCode = RemoveAll(); return; } if (a.Length > 2 && a[0] == "--ps-open") { Environment.ExitCode = Hand(a[1], a[2]); return; }
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); Application.ThreadException += (s, e) => Log(e.Exception); AppDomain.CurrentDomain.UnhandledException += (s, e) => Log(e.ExceptionObject as Exception); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            if (a.Length < 2) { Application.Run(new PsSetupForm()); return; }
            try
            {
                AiRun.Init(); QuickConvert.InitFFmpeg(); var j = PsJob.Load(a[1]);
                if (j.Ui) { using (var f = new PsFilterForm(j)) { if (j.Owner != 0) f.ShowDialog(new Win(j.Owner)); else f.ShowDialog(); Environment.ExitCode = f.Code; } }
                else Environment.ExitCode = Quiet(j);
            }
            catch (Exception e) { Log(e); try { File.WriteAllText(Path.Combine(a[1], "error.txt"), "FFmpeg Forge: " + e.Message, new UTF8Encoding(false)); } catch { } Environment.ExitCode = 2; } Environment.Exit(Environment.ExitCode);
        }
        class Win : IWin32Window { readonly IntPtr h; public Win(long v) { h = new IntPtr(v); } public IntPtr Handle { get { return h; } } }
        /// "Last filter" and actions: the settings of the last time, without the window.
        static int Quiet(PsJob j)
        {
            var s = PsJob.Saved(j.Studio); if (s == null) throw new Exception("this studio has no settings yet. Open it from Filter > FFmpeg Forge first."); string stop = Path.Combine(j.Dir, "stop"), pr = Path.Combine(j.Dir, "progress.txt"); if (j.Studio == "ai") { PsStudio.Host = new PsHost(); Fill(s, j); }
            var r = new PsStudio.Req { Studio = j.Studio, S = s, FullW = j.W, Dir = Path.Combine(j.Dir, "work"), Cancel = () => File.Exists(stop), Whole = j.Src, Part = new Rectangle(0, 0, j.W, j.H), Say = (t, p) => { if (p > 0) try { File.WriteAllText(pr, ((int)(5 + 90 * p)).ToString()); } catch { } } }; Directory.CreateDirectory(r.Dir); PsImage o = null; Exception ex = null;
            // the AI models need a message loop for their questions
            var w = new Thread(() => { try { o = PsStudio.Run(j.Src, r); } catch (Exception e) { ex = e; } }) { IsBackground = true }; w.Start(); while (!w.Join(30)) Application.DoEvents(); try { Directory.Delete(r.Dir, true); } catch { }
            if (ex is OperationCanceledException) return 1; if (ex != null) throw ex; if (o.W != j.W || o.H != j.H) { Open(j, j.Export(o, "FFmpeg Forge " + o.W + "x" + o.H)); return 1; } j.Write(o); return 0;
        }
        public static void Fill(Dictionary<string, object> s, PsJob j) { s["fullw"] = j.W; s["fullh"] = j.H; s["depth"] = j.Depth; s["install"] = 1; }
/// Photoshop is still busy with the filter: a second copy of this program waits for it, then hands the picture over.
        public static void Open(PsJob j, string file) { try { Process.Start(new ProcessStartInfo(Exe, "--ps-open \"" + file + "\" \"" + j.Host + "\"") { UseShellExecute = false, CreateNoWindow = true }); } catch (Exception e) { Log(e); } }
        static string Js(string s) { return "\"" + string.Concat(s.Select(c => c < 32 || c > 126 || c == '"' || c == '\\' ? "\\u" + ((int)c).ToString("x4") : c.ToString()).ToArray()) + "\""; }
        /// Opened, duplicated (the copy has no file: Photoshop asks where to save it, or not), and the temporary file is removed.
        public static string Script(string file) { string p = file.Replace('\\', '/'); return "(function(){var m=app.displayDialogs;app.displayDialogs=DialogModes.NO;try{var f=new File(" + Js(p) + ");var d=app.open(f);var n=d.duplicate(" + Js(Path.GetFileNameWithoutExtension(file)) + ");d.close(SaveOptions.DONOTSAVECHANGES);app.activeDocument=n;f.remove();}finally{app.displayDialogs=m;}return 'ok';})()"; }
        /// The automation name of the very Photoshop that called the filter, when several versions are installed.
        static string Prog(string host)
        {
            try { using (var r = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64)) foreach (var n in r.GetSubKeyNames().Where(x => x.StartsWith("Photoshop.Application", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Length)) using (var c = r.OpenSubKey(n + @"\CLSID")) { string id = c == null ? null : c.GetValue("") as string; if (id == null) continue; using (var l = r.OpenSubKey(@"CLSID\" + id + @"\LocalServer32")) { string v = l == null ? null : l.GetValue("") as string; if (v != null && v.IndexOf(host, StringComparison.OrdinalIgnoreCase) >= 0) return n; } } } catch (Exception e) { Log(e); }
            return "Photoshop.Application";
        }
        static int Hand(string file, string host)
        {
            string js = Script(file), prog = Prog(host); var end = DateTime.UtcNow.AddMinutes(3); Exception last = null; object app = null; Thread.Sleep(700);
            while (DateTime.UtcNow < end && File.Exists(file))
            {
                try { if (app == null) { var t = Type.GetTypeFromProgID(prog); if (t == null) { last = new Exception(prog + " is not registered"); break; } app = Activator.CreateInstance(t); } app.GetType().InvokeMember("DoJavaScript", System.Reflection.BindingFlags.InvokeMethod, null, app, new object[] { js }); try { Directory.Delete(Path.GetDirectoryName(file), true); } catch { } return 0; }
                catch (Exception e) { last = e.InnerException ?? e; int hr = System.Runtime.InteropServices.Marshal.GetHRForException(last); if (hr != unchecked((int)0x80010001) && hr != unchecked((int)0x8001010A) && hr != unchecked((int)0x80080005)) break; app = null; Thread.Sleep(500); }      // busy: again
            }
            if (!File.Exists(file)) return 0; Log(last ?? new Exception("Photoshop stayed busy")); if (!File.Exists(host)) return 1;
            // without automation: Photoshop runs the same script from a file (it may ask first)
            string sc = Path.Combine(Path.GetDirectoryName(file), "Open the result.jsx"); File.WriteAllText(sc, js + ";", new UTF8Encoding(true)); Process.Start(new ProcessStartInfo(host, "\"" + sc + "\"") { UseShellExecute = false }); return 0;
        }
        public static void Log(Exception e) { try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "FFmpegForge-Photoshop.log"), DateTime.Now.ToString("s") + " " + e + "\r\n"); } catch { } }

        // ------------------------------------------------------------------ setup: plain copies, no Creative Cloud
        public static bool IsForge(string d) { try { return !string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, AppPaths.ExeName("FFmpegForge"))) && (File.Exists(Path.Combine(d, "bin", AppPaths.ExeName("ffmpeg"))) || File.Exists(Path.Combine(d, AppPaths.ExeName("ffmpeg")))); } catch { return false; } }
        public static string FindForge()
        {
            var l = new List<string> { AppDomain.CurrentDomain.BaseDirectory, Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/')) };
            if (AppPaths.IsWindows) foreach (var k in new[] { @"Software\Classes\FFmpegForge.Image\shell\1\command", @"Software\Classes\ffmpegforge\shell\open\command" }) try { using (var r = Registry.CurrentUser.OpenSubKey(k)) { var m = Regex.Match(r == null ? "" : r.GetValue("") as string ?? "", "\"([^\"]+\\.exe)\"", RegexOptions.IgnoreCase); if (m.Success) l.Add(Path.GetDirectoryName(m.Groups[1].Value)); } } catch { }
            l.Add(@"C:\FFmpeg"); return l.FirstOrDefault(IsForge);
        }
        /// Plug-ins folders of every Photoshop of this computer (64-bit).
        public static List<string> Photoshops()
        {
            var l = new List<string>(); Action<string> add = p => { try { if (string.IsNullOrEmpty(p)) return; p = p.TrimEnd('\\'); if (Directory.Exists(p) && !l.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase))) l.Add(p); } catch { } }; string pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            try { foreach (var d in Directory.GetDirectories(Path.Combine(pf, "Adobe"), "Adobe Photoshop*")) if (File.Exists(Path.Combine(d, "Photoshop.exe"))) add(Path.Combine(d, "Plug-ins")); } catch { }
            if (AppPaths.IsWindows) try { using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = b.OpenSubKey(@"SOFTWARE\Adobe\Photoshop")) if (k != null) foreach (var n in k.GetSubKeyNames()) using (var v = k.OpenSubKey(n)) { string app = v.GetValue("ApplicationPath") as string; if (!string.IsNullOrEmpty(app) && File.Exists(Path.Combine(app, "Photoshop.exe"))) add(Path.Combine(app, "Plug-ins")); } } catch { }
            return l;
        }
        const string Sub = "FFmpeg Forge";
        /// Elevated copy: --ps-copy <filter> <engine> <plug-ins folder…>
        static int CopyAll(string[] a) { try { for (int i = 2; i < a.Length; i++) { string d = Path.Combine(a[i], Sub); Directory.CreateDirectory(d); File.Copy(a[0], Path.Combine(d, "FFmpegForge.8bf"), true); File.WriteAllText(Path.Combine(d, "FFmpegForge.txt"), a[1] + "\r\n", new UTF8Encoding(false)); } return 0; } catch (IOException e) { Log(e); return 32; } catch (Exception e) { Log(e); return 5; } }
        static int RemoveAll() { int c = 0; foreach (var p in Photoshops()) try { string d = Path.Combine(p, Sub); foreach (var f in new[] { "FFmpegForge.8bf", "FFmpegForge.txt" }) if (File.Exists(Path.Combine(d, f))) File.Delete(Path.Combine(d, f)); if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch (Exception e) { Log(e); c = 32; } return c; }
        public static bool Installed { get { return Photoshops().Any(p => File.Exists(Path.Combine(p, Sub, "FFmpegForge.8bf"))); } }
        public static bool PhotoshopRuns { get { return Process.GetProcessesByName("Photoshop").Length > 0; } }
        static string Q(string s) { return "\"" + s.TrimEnd('\\') + "\""; }
        static int Admin(string args) { using (var p = Process.Start(new ProcessStartInfo(Exe, args) { UseShellExecute = true, Verb = "runas" })) { p.WaitForExit(); return p.ExitCode; } }

        public static bool Install(string forge, List<string> to, Action<string> say, out string err)
        {
            err = null; string dst = Path.Combine(forge, "ForgePhotoshop.exe"), flt = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FFmpegForge.8bf"); if (!File.Exists(flt)) { err = "FFmpegForge.8bf is missing: extract the whole archive first."; return false; }
            try { foreach (var p in Process.GetProcessesByName("ForgePhotoshop")) if (p.Id != Process.GetCurrentProcess().Id) try { p.Kill(); p.WaitForExit(3000); } catch { } if (!string.Equals(Path.GetFullPath(Exe), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) File.Copy(Exe, dst, true); string nets = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "photoshop"), nd = Path.Combine(forge, "photoshop"); if (!Directory.Exists(nets)) { err = "The folder photoshop is missing: extract the whole archive first."; return false; } say("Copying the networks (about 290 MB)…"); foreach (var p in Process.GetProcessesByName("ForgeNet")) try { p.Kill(); p.WaitForExit(3000); } catch { } if (!string.Equals(Path.GetFullPath(nets), Path.GetFullPath(nd), StringComparison.OrdinalIgnoreCase)) { Directory.CreateDirectory(nd); foreach (var f in Directory.GetFiles(nets)) File.Copy(f, Path.Combine(nd, Path.GetFileName(f)), true); } say("Engine copied to " + forge); } catch (Exception e) { err = "The engine could not be copied to " + forge + ".\n" + e.Message; return false; }
            string args = "--ps-copy " + Q(flt) + " " + Q(dst) + " " + string.Join(" ", to.Select(Q).ToArray()); int c;
            try { c = CanWrite(to) ? CopyAll(new[] { flt, dst }.Concat(to).ToArray()) : Admin(args); } catch (Exception e) { err = "Windows did not allow the copy into the Photoshop folder (" + e.Message + "). Start again and answer Yes."; return false; }
            if (c != 0) { err = c == 32 ? "The filter is in use: close Photoshop, then start again." : "The filter could not be copied into the Photoshop folder."; return false; } foreach (var p in to) say("Filter copied to " + Path.Combine(p, Sub)); Forget(say); return true;
        }
        public static bool Remove(out string err) { err = null; int c; try { c = CanWrite(Photoshops()) ? RemoveAll() : Admin("--ps-remove"); } catch (Exception e) { err = e.Message; return false; } if (c != 0) err = "The filter is in use: close Photoshop, then start again."; return c == 0; }
        static bool CanWrite(List<string> l) { foreach (var d in l) try { string t = Path.Combine(d, "forge-" + Guid.NewGuid().ToString("N").Substring(0, 6)); File.WriteAllText(t, ""); File.Delete(t); } catch { return false; } return true; }
        /// Version 1.0 was a panel of the menu Plugins: taken away with the link it used, so that it is not there twice.
        static void Forget(Action<string> say)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\ffmpegforge", false); } catch { }
            try { string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Adobe\UXP\Plugins\External"), u = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles), @"Adobe\Adobe Desktop Common\RemoteComponents\UPI\UnifiedPluginInstallerAgent\UnifiedPluginInstallerAgent.exe"); if (!Directory.Exists(d) || Directory.GetDirectories(d, "com.ffmpegforge.photoshop*").Length == 0 || !File.Exists(u)) return; using (var p = Process.Start(new ProcessStartInfo(u, "/remove \"FFmpeg Forge\"") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(60000); say("The old panel (version 1.0) was removed"); } catch (Exception e) { Log(e); }
        }
    }

    class PsSetupForm : Form
    {
        readonly Label where, where2, log; readonly FlatBtn go, rem; string forge; readonly List<string> ps;
        public PsSetupForm()
        {
            Text = "FFmpeg Forge for Photoshop " + PsSetup.Version; BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(Theme.S(660), Theme.S(450)); AppIcon.Apply(this); int x = Theme.S(28), w = ClientSize.Width - 2 * x, bw = Theme.S(116);
            Controls.Add(new Label { Text = "FFmpeg Forge for Photoshop", Font = new Font("Segoe UI Semibold", 17f), Location = new Point(x, Theme.S(22)), Size = new Size(w, Theme.S(38)) }); Controls.Add(new Label { Text = "Restoration Studio 3.0, Colorization ECCV16, HDR & Cinema Studio, Color Studio and the AI models of FFmpeg Forge, in the Filter menu of Photoshop.", UseMnemonic = false, ForeColor = Theme.Muted, Location = new Point(x, Theme.S(62)), Size = new Size(w, Theme.S(42)) });
            where = new Label { Location = new Point(x, Theme.S(114)), Size = new Size(w - bw - Theme.S(12), Theme.S(44)) }; where2 = new Label { Location = new Point(x, Theme.S(166)), Size = new Size(w - bw - Theme.S(12), Theme.S(60)) }; Controls.Add(where); Controls.Add(where2); ps = PsSetup.Photoshops();
            Button_("Change…", 116, () => Pick("Choose the folder of FFmpeg Forge (the one with FFmpegForge.exe)", d => { if (!PsSetup.IsForge(d)) return "FFmpegForge.exe and its bin folder are not in this folder."; forge = d; return null; })); Button_("Add…", 168, () => Pick("Choose the folder of Photoshop (the one with Photoshop.exe)", d => { if (!File.Exists(Path.Combine(d, "Photoshop.exe"))) return "Photoshop.exe is not in this folder."; string p = Path.Combine(d, "Plug-ins"); if (!Directory.Exists(p)) return "This Photoshop has no Plug-ins folder."; if (!ps.Contains(p)) ps.Add(p); return null; }));
            log = new Label { Location = new Point(x, Theme.S(236)), Size = new Size(w, Theme.S(140)), ForeColor = Theme.Muted, UseMnemonic = false }; Controls.Add(log); go = new FlatBtn("Install the filter") { Primary = true, Size = new Size(Theme.S(180), Theme.S(42)), Location = new Point(ClientSize.Width - x - Theme.S(180), Theme.S(386)) }; go.Click += (s, e) => Go(); Controls.Add(go);
            rem = new FlatBtn("Remove") { Size = new Size(Theme.S(110), Theme.S(42)), Location = new Point(ClientSize.Width - x - Theme.S(300), Theme.S(386)) }; rem.Click += (s, e) => { string er; log.Text = PsSetup.Remove(out er) ? "The filter was removed from Photoshop." : er; Show_(); }; Controls.Add(rem); forge = PsSetup.FindForge(); Show_(); if (go.Enabled) log.Text = "Close Photoshop before the installation. Windows asks once for the permission to copy the filter into the Photoshop folder.";
        }
        void Button_(string t, int y, Action a) { var b = new FlatBtn(t) { Location = new Point(ClientSize.Width - Theme.S(28 + 116), Theme.S(y)), Size = new Size(Theme.S(116), Theme.S(34)) }; b.Click += (s, e) => a(); Controls.Add(b); }
        void Pick(string t, Func<string, string> f) { using (var d = new FolderBrowserDialog { Description = t }) if (d.ShowDialog(this) == DialogResult.OK) { string e = f(d.SelectedPath); if (e != null) MessageBox.Show(this, e, Text, MessageBoxButtons.OK, MessageBoxIcon.Information); Show_(); } }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        void Show_() { where.Text = forge != null ? "FFmpeg Forge found in:\n" + forge : "FFmpeg Forge was not found.\nChoose its folder."; where2.Text = ps.Count > 0 ? "Photoshop:\n" + string.Join("\n", ps.Select(p => Path.GetFileName(Path.GetDirectoryName(p))).ToArray()) : "Photoshop was not found.\nChoose its folder."; go.Enabled = forge != null && ps.Count > 0; rem.Visible = PsSetup.Installed; }
        void Go()
        {
            if (PsSetup.PhotoshopRuns) { log.Text = "Photoshop is open. Save your work, close Photoshop, then press Install the filter again."; return; } go.Enabled = false; log.Text = ""; string f = forge; var l = ps.ToList(); Action<string> say = t => BeginInvoke((Action)(() => log.Text += t + "\n"));
            new Thread(() => { string err = null; bool ok = false; try { ok = PsSetup.Install(f, l, say, out err); } catch (Exception e) { err = e.Message; } BeginInvoke((Action)(() => { log.Text += ok ? "\nDone. Start Photoshop, then open Filter > FFmpeg Forge." : "\n" + err; Show_(); })); }) { IsBackground = true }.Start();
        }
    }
}
