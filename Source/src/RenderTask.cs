using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace FFmpegForge
{
    /// 5.0 — one render: what to do (Kind + P) with one file. Every studio makes tasks; the Render Manager runs them, each in its own process.
    public class RenderTask
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 12), Input = "", Output = "", Kind = "model", Title = "", State = "waiting", Error = "", Info = "", Node = "";
        public Dictionary<string, object> P = new Dictionary<string, object>(); public int Priority = 1; public double Progress, Seconds; public int Gpu = -1; public bool Local;      // Priority 0 low, 1 normal, 2 high
        public DateTime Added = DateTime.Now; [NonSerialized] public Process Proc; [NonSerialized] public DateTime Started; [NonSerialized] public string LogText = ""; [NonSerialized] public volatile bool StopNow, Paused, Discard, HadOutput; [NonSerialized] public double StartProgress;
        public string S(string k, string d) { return MiniJson.Str(P, k) ?? d; } public double N(string k, double d) { return MiniJson.Num(P, k, d); }
        public string WorkDir { get { return Path.Combine(AppPaths.DataDir, "render-work", Id); } }
        public Dictionary<string, object> Write() { return new Dictionary<string, object> { { "id", Id }, { "input", Input }, { "output", Output }, { "kind", Kind }, { "title", Title }, { "state", State }, { "error", Error }, { "info", Info }, { "p", P }, { "priority", Priority }, { "progress", Progress }, { "seconds", Seconds }, { "gpu", Gpu }, { "local", Local }, { "node", Node }, { "added", Added.ToString("s", CultureInfo.InvariantCulture) } }; }
        public static RenderTask Parse(object o)
        {
            var d = o as Dictionary<string, object>; if (d == null) return null; var t = new RenderTask { Id = MiniJson.Str(d, "id") ?? Guid.NewGuid().ToString("N").Substring(0, 12), Input = MiniJson.Str(d, "input") ?? "", Output = MiniJson.Str(d, "output") ?? "", Kind = MiniJson.Str(d, "kind") ?? "model", Title = MiniJson.Str(d, "title") ?? "", State = MiniJson.Str(d, "state") ?? "waiting", Error = MiniJson.Str(d, "error") ?? "", Info = MiniJson.Str(d, "info") ?? "", Node = MiniJson.Str(d, "node") ?? "" };
            if (t.Id.Any(c => !char.IsLetterOrDigit(c))) t.Id = Guid.NewGuid().ToString("N").Substring(0, 12); object p; if (d.TryGetValue("p", out p) && p is Dictionary<string, object>) t.P = (Dictionary<string, object>)p; t.Priority = (int)MiniJson.Num(d, "priority", 1); t.Progress = MiniJson.Num(d, "progress", 0); t.Seconds = MiniJson.Num(d, "seconds", 0); t.Gpu = (int)MiniJson.Num(d, "gpu", -1); object l; t.Local = d.TryGetValue("local", out l) && l is bool && (bool)l; DateTime a; if (DateTime.TryParse(MiniJson.Str(d, "added"), CultureInfo.InvariantCulture, DateTimeStyles.None, out a)) t.Added = a; return t;
        }
        /// What the list shows under the file name.
        public string Describe()
        {
            string sz = N("w", 0) >= 3800 ? "4K" : N("h", 0) > 0 ? N("h", 0).ToString("0") + "p" : ""; string r = Title;
            if (r.Length == 0)
                switch (Kind)
                {
                    case "restore3": { var s = R3Settings.Parse(P.ContainsKey("r3") ? P["r3"] : null); r = s.On.Count == 1 ? Restoration3.Engines.First(e => e.Key == s.On.Keys.First()).Name.Replace("Forge ", "") : "Restoration Studio 3.0" + (s.Preset.Length > 0 && s.Preset != "Custom" ? " · " + s.Preset : ""); if (s.BoxH > 0) sz = s.BoxW >= 3800 ? "4K" : s.BoxH + "p"; break; }
                    case "autopilot3": r = "AutoPilot 3.0 · " + S("mode", "balanced"); break; case "smart2": r = "Smart Encode 2.0"; break; case "model": { var m = AiRun.Find(S("model", "fhq")); r = m != null ? m.Name : "Upscale"; break; }
                    case "gpu": r = "Zero-copy GPU"; break; case "studio": r = "Forge Studio project"; break; case "cinema": r = "Cinema Studio"; break; case "dcp": r = "Digital Cinema Package"; break; case "audio": r = "Audio Restoration"; break; case "sleep": r = "Test"; break;
                }
            return r + (sz.Length > 0 ? " · " + sz : "") + (Kind != "dcp" && S("codec", "").Length > 0 ? " · " + CodecName(S("codec", "")) : "") + (Node.Length > 0 ? " · on " + Node : "");
        }
        static string CodecName(string k) { return k.Contains("av1") ? "AV1" : k.Contains("265") ? "HEVC" : k.Contains("264") ? "H.264" : k == "prores" ? "ProRes" : k == "ffv1" ? "FFV1" : k; }

        // ------------------------------------------------------------------ the work itself (inside the child process, or in a studio window)
        public int Run(Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            err = null; if (Kind == "sleep") { for (int i = 0; i < 100; i++) { if (cancel()) return -1; Thread.Sleep((int)(N("s", 10) * 10)); prog((i + 1) / 100.0); } return 0; }
            if (Kind != "studio" && !File.Exists(Input)) { err = "File not found: " + Input; return 2; } try { string d = Path.GetDirectoryName(Path.GetFullPath(Output)); if (Kind != "dcp") Directory.CreateDirectory(d); } catch (Exception ex) { err = ex.Message; return 2; } GpuEngine.Apply(); Directory.CreateDirectory(WorkDir); var j = Kind == "studio" ? null : Fx.Info(Input); int c;
            switch (Kind)
            {
                case "restore3": c = Restoration3.Run(j, R3Settings.Parse(P.ContainsKey("r3") ? P["r3"] : null), Output, WorkDir, prog, log, cancel, out err); break;
                case "model": { int w, h; AiRun.Fit(j.Width, j.Height, (int)N("w", 0), (int)N("h", 0), out w, out h); string ext = Path.GetExtension(Output).ToLowerInvariant(), v = Path.Combine(WorkDir, "video.mkv"); c = AiRun.Video(j, S("model", "fhq"), w, h, Enc5.Args(S("codec", "h265"), (int)N("q", 18)), v, false, p => prog(p * 0.98), log, cancel, out err); if (c == 0) c = Restoration3.Mux(v, j, Output, ext, cancel, out err); break; }
                case "gpu": c = GpuEngine.Convert(j, S("codec", "h265"), (int)N("q", 24), (int)N("w", 0), 0, Output, prog, log, cancel, out err); break;
                case "autopilot3": c = AutoPilot3.Run(j, Ap3Options.Parse(P), Output, WorkDir, prog, log, cancel, out err); break;
                case "smart2": c = SmartEncode2.Run(j, Se2Goal.Parse(P), Output, WorkDir, prog, log, cancel, out err); break;
                case "cinema": c = Cinema.Run(j, CinemaSettings.Parse(P), Output, WorkDir, prog, log, cancel, out err); break;
                case "dcp": c = Dcp.Make(j, DcpSettings.Parse(P), Output, WorkDir, prog, log, cancel, out err); break;
                case "studio": c = StudioProject.Render(Input, Output, S("codec", "h265"), (int)N("q", 18), prog, log, cancel, out err); break;
                case "audio": c = Fx.Run("-i " + Fx.Q(Input) + " -map 0:v? -map 0:a -c:v copy -af \"" + AudioChain((int)N("level", 1)) + "\" -c:a " + (Path.GetExtension(Output).ToLowerInvariant() == ".mkv" ? "flac" : "aac -b:a 320k") + " " + Fx.Q(Output), j.Duration, prog, l => { }, cancel, out err); break;
                default: err = "Unknown task: " + Kind; return 2;
            }
            if (c == 0) { try { Directory.Delete(WorkDir, true); } catch { } } return c;
        }
        static string AudioChain(int l) { return "highpass=f=" + (l == 0 ? 25 : 40) + ",adeclick=w=55:o=75:a=2,afftdn=nr=" + new[] { 8, 12, 18 }[Math.Max(0, Math.Min(2, l))] + ":nf=-40:tn=1,loudnorm=I=-16:TP=-1.5:LRA=14,aresample=48000"; }

        /// Child process: FFmpegForge.exe --cli task <file.json>. Talks to the Render Manager with single lines on stdout.
        public static int Child(string file)
        {
            AiRun.Init(); var t = Parse(MiniJson.Parse(File.ReadAllText(file))); if (t == null) { Console.WriteLine("@ERROR bad task file"); return 2; } double last = -1; var sw = Stopwatch.StartNew(); string err; bool over = false; new Thread(() => { string shown = null; while (!over) { Thread.Sleep(1000); string s = RunStatus.Line; if (over || s == shown) continue; shown = s; Console.WriteLine("@D " + (s ?? "")); } }) { IsBackground = true }.Start(); string stop = file + ".stop";
            int c = t.Run(p => { if (p - last > 0.002 || p >= 1) { last = p; Console.WriteLine("@P " + p.ToString("0.0000", CultureInfo.InvariantCulture)); } }, l => Console.WriteLine("@L " + l.Replace('\n', ' ').Replace('\r', ' ')), Stopper(stop), out err); over = true;
            if (c != 0) Console.WriteLine("@ERROR " + (err ?? ("code " + c)).Replace('\n', ' ').Replace('\r', ' ')); else Console.WriteLine("@DONE " + sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)); return c == 0 ? 0 : c < 0 ? 5 : 3;
        }

        /// Stop asked by the Render Manager, or the program that started this render is gone (closed, crashed).
        static Func<bool> Stopper(string stop)
        {
            int pp; Process parent = null; if (int.TryParse(Environment.GetEnvironmentVariable("FORGE_PARENT"), out pp)) try { parent = Process.GetProcessById(pp); } catch { } bool dead = false; DateTime last = DateTime.Now;
            return () => { if (File.Exists(stop) || dead) return true; if (parent != null && (DateTime.Now - last).TotalSeconds > 2) { last = DateTime.Now; try { dead = parent.HasExited; } catch { } } return dead; };
        }

        // ------------------------------------------------------------------ settings accepted from another computer
        public static readonly string[] RemoteKinds = { "restore3", "model", "gpu", "autopilot3", "smart2", "audio" };
        /// A task received from the network: only the known kinds, the values are parsed again by their own readers, paths are replaced by the node.
        public static RenderTask FromRemote(string json, out string err)
        {
            err = null; var t = Parse(MiniJson.Parse(json)); if (t == null || !RemoteKinds.Contains(t.Kind)) { err = "task not allowed"; return null; }
            t.Id = Guid.NewGuid().ToString("N").Substring(0, 12); foreach (var k in new[] { "codec", "model" }) { string v = MiniJson.Str(t.P, k); if (v != null && v.Any(c => !char.IsLetterOrDigit(c))) { err = "bad " + k; return null; } } return t;
        }
    }

    /// The queue: starts the tasks as child processes, pause / resume, order, night schedule, other computers; saved after every change so
    /// it survives a crash or a restart of the PC (the finished stages of a task are not done again).
    public static class RenderQueue
    {
        public static readonly List<RenderTask> Tasks = new List<RenderTask>(); public static event Action Changed; public static bool Running; public static int Parallel = 1; public static bool Night; public static int NightFrom = 22, NightTo = 7; public static bool UseNodes; static Thread loop; static bool loaded;
        static string FileName { get { return Path.Combine(AppPaths.DataDir, "render-queue.json"); } }
        static readonly object io = new object();

        public static void Load()
        {
            lock (Tasks)
            {
                if (loaded) return; loaded = true;
                try
                {
                    if (!File.Exists(FileName)) return; var d = MiniJson.Parse(File.ReadAllText(FileName)) as Dictionary<string, object>; if (d == null) return; Parallel = (int)Math.Max(1, MiniJson.Num(d, "parallel", 1)); Night = MiniJson.Num(d, "night", 0) == 1; NightFrom = (int)MiniJson.Num(d, "from", 22); NightTo = (int)MiniJson.Num(d, "to", 7); UseNodes = MiniJson.Num(d, "nodes", 0) == 1;
                    foreach (var o in (List<object>)d["tasks"]) { var t = RenderTask.Parse(o); if (t == null) continue; if (t.State == "running" || t.State == "paused") { t.State = "waiting"; t.Info = "interrupted at " + (t.Progress * 100).ToString("0") + " % — continues after its finished stages"; Interrupted++; } Tasks.Add(t); }
                }
                catch { }
            }
        }
        public static int Interrupted;
        public static void Save()
        {
            if (closing) return; Dictionary<string, object> d; lock (Tasks) d = new Dictionary<string, object> { { "parallel", Parallel }, { "night", Night ? 1 : 0 }, { "from", NightFrom }, { "to", NightTo }, { "nodes", UseNodes ? 1 : 0 }, { "tasks", Tasks.Select(t => (object)t.Write()).ToList() } };
            lock (io) try { Directory.CreateDirectory(AppPaths.DataDir); string tmp = FileName + ".tmp"; File.WriteAllText(tmp, MiniJson.Write(d, true)); if (File.Exists(FileName)) File.Delete(FileName); File.Move(tmp, FileName); } catch { }
        }
        static void Fire() { var h = Changed; if (h != null) try { h(); } catch { } }
        public static void Add(RenderTask t, bool start = true) { Load(); lock (Tasks) Tasks.Add(t); Save(); if (start) Start(); Fire(); }
        public static bool Active(RenderTask t) { return t.State == "running" || t.State == "paused"; }
        /// Takes a render out of the list. In progress: it is ended at once and its unfinished file is deleted.
        public static void Remove(RenderTask t)
        {
            bool on = Active(t); t.Discard = true; lock (Tasks) Tasks.Remove(t);
            if (on) { t.StopNow = true; var p = t.Proc; if (p != null) try { ProcTree.Kill(p.Id); } catch { } } else CleanWork(t);
            Save(); Fire();
        }
        /// Everything in progress or waiting is cancelled; the renders stay in the list.
        public static void CancelAll() { Running = false; List<RenderTask> l; lock (Tasks) l = Tasks.Where(t => Active(t) || t.State == "waiting").ToList(); foreach (var t in l) Cancel(t); Fire(); }
        /// Takes the finished, failed and cancelled renders out of the list (the files made stay on the disk).
        public static void ClearEnded() { List<RenderTask> l; lock (Tasks) { l = Tasks.Where(t => t.State == "done" || t.State == "failed" || t.State == "stopped").ToList(); foreach (var t in l) Tasks.Remove(t); } foreach (var t in l) CleanWork(t); Save(); Fire(); }
        static void CleanWork(RenderTask t) { string d = t.WorkDir; new Thread(() => { for (int i = 0; i < 20; i++) { try { if (Directory.Exists(d)) Directory.Delete(d, true); return; } catch { Thread.Sleep(500); } } }) { IsBackground = true }.Start(); }
        /// The unfinished file of a cancelled render. A file that was there before and was not written yet is kept.
        static void CleanOutput(RenderTask t)
        {
            for (int i = 0; i < 10; i++)
                try
                {
                    if (t.Output.Length == 0) return; if (Directory.Exists(t.Output)) { if (!t.HadOutput) Directory.Delete(t.Output, true); }
                    else foreach (var f in new[] { t.Output, t.Output + ".part" }) if (File.Exists(f) && File.GetLastWriteTime(f) >= t.Started.AddSeconds(-1)) File.Delete(f);
                    return;
                }
                catch { Thread.Sleep(300); }
        }
        public static void Move(RenderTask t, int dir) { lock (Tasks) { int i = Tasks.IndexOf(t), k = i + dir; if (i >= 0 && k >= 0 && k < Tasks.Count) { Tasks.RemoveAt(i); Tasks.Insert(k, t); } } Save(); Fire(); }
        public static bool InWindow(DateTime n) { if (!Night) return true; int h = n.Hour; return NightFrom == NightTo || (NightFrom < NightTo ? h >= NightFrom && h < NightTo : h >= NightFrom || h < NightTo); }

        public static void Start() { Running = true; if (loop == null || !loop.IsAlive) { loop = new Thread(Loop) { IsBackground = true, Name = "RenderQueue" }; loop.Start(); } Fire(); }
        /// The program closes: the renders are stopped, they stay in the queue as "interrupted".
        public static void Shutdown() { Running = false; Save(); List<RenderTask> l; lock (Tasks) l = Tasks.Where(t => t.Proc != null).ToList(); foreach (var t in l) try { if (t.Paused) ProcTree.Suspend(t.Proc.Id, false); ProcTree.Kill(t.Proc.Id); } catch { } closing = true; }
        static bool closing;
        public static void Hold() { Running = false; Fire(); }

        static void Loop()
        {
            int tick = 0;
            while (true)
            {
                Thread.Sleep(300); List<RenderTask> run, wait; lock (Tasks) { run = Tasks.Where(t => t.State == "running" || t.State == "paused").ToList(); wait = Tasks.Where(t => t.State == "waiting").OrderByDescending(t => t.Priority).ToList(); }
                foreach (var t in run) if (t.State == "running") t.Seconds += 0.3; if (run.Count > 0 && ++tick % 30 == 0) Save(); if (!Running) { if (run.Count == 0) return; continue; } if (wait.Count == 0) { if (run.Count == 0) { Running = false; Save(); Fire(); return; } continue; }
                if (!InWindow(DateTime.Now)) continue; int here = run.Count(t => t.Node.Length == 0 && t.State == "running"); var nodes = UseNodes ? Nodes() : new List<string[]>(); var freeNode = nodes.FirstOrDefault(n => !run.Any(t => t.Node == n[0]));
                if (here < Parallel) Launch(wait[0], null); else if (freeNode != null) { var r = wait.FirstOrDefault(t => RenderTask.RemoteKinds.Contains(t.Kind) && !t.Local); if (r != null) Launch(r, freeNode); }
            }
        }
        /// Computers of the network: the list of Distributed encoding (address:port key).
        public static List<string[]> Nodes() { return MainForm.Setting("dist_workers", "").Split('\u001F').Select(l => l.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Where(p => p.Length >= 2).ToList(); }

        static void Launch(RenderTask t, string[] node)
        {
            t.State = "running"; t.Error = ""; t.Info = ""; t.StopNow = false; t.Paused = false; t.Discard = false; t.Started = DateTime.Now; t.HadOutput = File.Exists(t.Output) || Directory.Exists(t.Output); t.StartProgress = 0; t.Progress = 0; t.Node = node == null ? "" : node[0]; t.LogText = "";
            // several NVIDIA cards: the least busy one gets the task
            if (node == null) { var g = GpuEngine.Gpus().Where(x => x.Nvidia).ToList(); int n; lock (Tasks) n = Tasks.Count(x => x != t && x.State == "running" && x.Node.Length == 0); t.Gpu = -1; if (g.Count > 1) { lock (Tasks) t.Gpu = g.OrderBy(x => Tasks.Count(y => y != t && y.State == "running" && y.Gpu == x.Index)).ThenByDescending(x => x.FreeGb).First().Index; } }
            Save(); Fire(); new Thread(() => { if (node == null) RunHere(t); else RunThere(t, node); Save(); Fire(); }) { IsBackground = true, Name = "Render " + t.Id }.Start();
        }

        static void Line(RenderTask t, string l)
        {
            if (l == null) return; if (l.StartsWith("@P ")) { double p = Fx.D(l.Substring(3)); if (!double.IsNaN(p)) t.Progress = p; } else if (l.StartsWith("@D ")) t.Info = l.Substring(3); else if (l.StartsWith("@L ")) { t.Info = l.Substring(3); lock (t) t.LogText += DateTime.Now.ToString("HH:mm:ss") + "  " + t.Info + "\r\n"; } else if (l.StartsWith("@ERROR ")) t.Error = l.Substring(7); Fire();
        }

        static void RunHere(RenderTask t)
        {
            string dir = Path.Combine(AppPaths.DataDir, "render-work"), f = Path.Combine(dir, t.Id + ".json"); Directory.CreateDirectory(dir); File.WriteAllText(f, MiniJson.Write(t.Write(), true)); try { File.Delete(f + ".stop"); } catch { }
            string exe = typeof(RenderTask).Assembly.Location, a = "--cli task " + Fx.Q(f); var psi = AppPaths.IsWindows ? new ProcessStartInfo(exe, a) : new ProcessStartInfo("mono", Fx.Q(exe) + " " + a); psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true; psi.RedirectStandardError = true; psi.StandardOutputEncoding = Encoding.UTF8; psi.EnvironmentVariables["FORGE_TASK"] = "1"; psi.EnvironmentVariables["FORGE_DIRS"] = AiRun.Dirs; psi.EnvironmentVariables["FORGE_PARENT"] = Process.GetCurrentProcess().Id.ToString(); if (t.Gpu >= 0) { psi.EnvironmentVariables["CUDA_DEVICE_ORDER"] = "PCI_BUS_ID"; psi.EnvironmentVariables["CUDA_VISIBLE_DEVICES"] = t.Gpu.ToString(); }
            try
            {
                using (var p = new Process { StartInfo = psi })
                {
                    p.OutputDataReceived += (s, e) => Line(t, e.Data); p.ErrorDataReceived += (s, e) => { }; p.Start(); t.Proc = p; p.BeginOutputReadLine(); p.BeginErrorReadLine(); try { p.PriorityClass = t.Priority == 2 ? ProcessPriorityClass.Normal : ProcessPriorityClass.BelowNormal; } catch { }
                    DateTime ask = DateTime.MinValue; while (!p.WaitForExit(200)) if (t.StopNow) { if (t.Discard) ProcTree.Kill(p.Id); else if (ask == DateTime.MinValue) { ask = DateTime.Now; try { File.WriteAllText(f + ".stop", ""); } catch { } } else if ((DateTime.Now - ask).TotalSeconds > 4) ProcTree.Kill(p.Id); }
                    p.WaitForExit(); int c = p.ExitCode; if (t.StopNow && c != 0) { CleanOutput(t); t.State = "stopped"; t.Info = ""; t.Error = ""; if (t.Discard) CleanWork(t); } else if (c == 0) { t.State = "done"; t.Progress = 1; t.Info = ""; } else { t.State = "failed"; if (t.Error.Length == 0) t.Error = "the render process stopped (code " + c + ")"; }
                }
            }
            catch (Exception ex) { t.State = "failed"; t.Error = ex.Message; }
            finally { t.Proc = null; try { File.Delete(f); File.Delete(f + ".stop"); } catch { } }
        }

        public static void Cancel(RenderTask t) { if (Active(t)) { t.Info = "cancelling…"; t.StopNow = true; if (t.Paused) Pause(t, false); Fire(); } else if (t.State == "waiting") { t.State = "stopped"; Save(); Fire(); } }
        public static void Retry(RenderTask t) { if (t.State == "failed" || t.State == "stopped" || t.State == "done") { t.State = "waiting"; t.Error = ""; t.Progress = 0; Save(); Start(); } }
        /// Pause: the whole process tree is suspended (the memory of the graphics card stays reserved), then goes on exactly where it was.
        public static void Pause(RenderTask t, bool on) { var p = t.Proc; if (p == null) return; try { ProcTree.Suspend(p.Id, on); t.Paused = on; t.State = on ? "paused" : "running"; } catch { } Fire(); }

        // ------------------------------------------------------------------ another computer
        static HttpWebRequest Req(string[] n, string path, string method) { var r = (HttpWebRequest)WebRequest.Create((n[0].Contains("://") ? n[0] : "http://" + n[0]).TrimEnd('/') + path); r.Method = method; r.Headers["X-Forge-Key"] = n[1]; r.Timeout = 30000; r.ReadWriteTimeout = 600000; r.Proxy = null; return r; }
        static string Text(HttpWebRequest r) { using (var a = r.GetResponse()) using (var s = new StreamReader(a.GetResponseStream())) return s.ReadToEnd(); }
        static void RunThere(RenderTask t, string[] n)
        {
            try
            {
                string q = Convert.ToBase64String(Encoding.UTF8.GetBytes(MiniJson.Write(new Dictionary<string, object> { { "kind", t.Kind }, { "p", t.P }, { "title", t.Title } }))); t.Info = "sending the file to " + n[0]; Fire();
                var r = Req(n, "/api/worker/task?name=" + Uri.EscapeDataString(Path.GetFileName(t.Input)) + "&ext=" + Uri.EscapeDataString(Path.GetExtension(t.Output)) + "&task=" + Uri.EscapeDataString(q), "POST"); r.ContentType = "application/octet-stream"; r.AllowWriteStreamBuffering = false; r.ContentLength = new FileInfo(t.Input).Length; using (var u = r.GetRequestStream()) using (var f = File.OpenRead(t.Input)) { var buf = new byte[1 << 20]; int k; while ((k = f.Read(buf, 0, buf.Length)) > 0) { if (t.StopNow) throw new Exception("cancelled"); u.Write(buf, 0, k); } }
                string id = MiniJson.Str(MiniJson.Parse(Text(r)), "id"); if (id == null) throw new Exception("the node refused the task"); int bad = 0;
                while (true)
                {
                    Thread.Sleep(1500); if (t.StopNow) { try { Text(Req(n, "/api/worker/task/stop?id=" + id, "POST")); } catch { } t.State = "stopped"; t.Info = ""; return; } object d; try { d = MiniJson.Parse(Text(Req(n, "/api/worker/task/state?id=" + id, "GET"))); bad = 0; } catch { if (++bad > 20) throw; continue; }
                    t.Progress = MiniJson.Num(d, "progress", 0) * 0.98; t.Info = MiniJson.Str(d, "info") ?? ""; string st = MiniJson.Str(d, "state"); Fire(); if (st == "failed" || st == "stopped") throw new Exception(MiniJson.Str(d, "error") ?? st);
                    if (st == "done") { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(t.Output))); using (var a = Req(n, "/api/worker/task/result?id=" + id, "GET").GetResponse()) using (var s = a.GetResponseStream()) using (var f = File.Create(t.Output + ".part")) s.CopyTo(f, 1 << 20); if (File.Exists(t.Output)) File.Delete(t.Output); File.Move(t.Output + ".part", t.Output); t.State = "done"; t.Progress = 1; t.Info = ""; return; }
                }
            }
            catch (Exception ex) { if (t.StopNow) { t.State = "stopped"; t.Info = ""; t.Node = ""; return; } string m = ex.Message; t.Node = ""; t.Local = true; t.State = "waiting"; t.Info = n[0] + " failed (" + m + "): rendered on this computer"; }
        }
    }

    /// Tasks received by this computer when it is an encoding node.
    public static class NodeTasks
    {
        static readonly Dictionary<string, RenderTask> all = new Dictionary<string, RenderTask>(); static readonly SemaphoreSlim slot = new SemaphoreSlim(1);
        public static RenderTask Get(string id) { lock (all) { RenderTask t; return id != null && all.TryGetValue(id, out t) ? t : null; } }
        public static string Folder(RenderTask t) { return Fx.TempDir(Path.Combine("node-tasks", t.Id)); }
        public static void Begin(RenderTask t, Action<string> log)
        {
            lock (all) all[t.Id] = t; t.State = "waiting"; new Thread(() =>
            {
                slot.Wait(); try { if (t.StopNow) { t.State = "stopped"; return; } t.State = "running"; string e; int c = t.Run(p => t.Progress = p, l => t.Info = l, () => t.StopNow, out e); t.State = c == 0 ? "done" : t.StopNow ? "stopped" : "failed"; t.Error = e ?? ""; log("  task " + t.Describe() + ": " + t.State); } catch (Exception ex) { t.State = "failed"; t.Error = ex.Message; } finally { slot.Release(); }
                Thread.Sleep(30 * 60000); Clean(t);
            }) { IsBackground = true }.Start();
        }
        public static void Clean(RenderTask t) { lock (all) all.Remove(t.Id); try { Directory.Delete(Folder(t), true); } catch { } }
    }

    /// Suspends, resumes or ends a process with everything it started (FFmpeg, Python).
    public static class ProcTree
    {
        [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr h); [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr h); [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint f, uint p); [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr s, ref PE e); [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr s, ref PE e); [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h); [DllImport("libc", EntryPoint = "kill")] static extern int kill_(int pid, int sig);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct PE { public uint dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID; public uint th32ModuleID, cntThreads, th32ParentProcessID; public int pcPriClassBase; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile; }
        public static List<int> Tree(int root)
        {
            var par = new Dictionary<int, int>();
            if (AppPaths.IsWindows) { IntPtr s = CreateToolhelp32Snapshot(2, 0); try { var e = new PE { dwSize = (uint)Marshal.SizeOf(typeof(PE)) }; if (Process32FirstW(s, ref e)) do par[(int)e.th32ProcessID] = (int)e.th32ParentProcessID; while (Process32NextW(s, ref e)); } finally { CloseHandle(s); } }
            else foreach (var d in Directory.GetDirectories("/proc")) { int id; if (!int.TryParse(Path.GetFileName(d), out id)) continue; try { string st = File.ReadAllText(d + "/stat"); st = st.Substring(st.LastIndexOf(')') + 2); par[id] = int.Parse(st.Split(' ')[1]); } catch { } }
            var r = new List<int> { root }; for (int i = 0; i < r.Count; i++) foreach (var kv in par) if (kv.Value == r[i] && !r.Contains(kv.Key)) r.Add(kv.Key); return r;
        }
        public static void Suspend(int root, bool on) { var l = Tree(root); if (!on) l.Reverse(); foreach (var id in l) try { if (!AppPaths.IsWindows) { kill_(id, on ? 19 : 18); continue; } using (var p = Process.GetProcessById(id)) { if (on) NtSuspendProcess(p.Handle); else NtResumeProcess(p.Handle); } } catch { } }
        public static void Kill(int root) { foreach (var id in Tree(root)) try { using (var p = Process.GetProcessById(id)) p.Kill(); } catch { } }
    }
}
