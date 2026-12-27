using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// What the REST API needs from the main window.
    public interface IApiHost
    {
        object ApiStatus();
        int ApiAdd(IEnumerable<string> files);
        bool ApiStart();
        void ApiCancel();
    }

    /// 4.1 HTTP server: the local REST API (127.0.0.1) and the LAN encoding node (distributed encoding).
    /// Plain TcpListener (no admin rights, no URL reservation). Every request needs the access key.
    public class ForgeServer
    {
        public static ForgeServer Api, Node;
        public static IApiHost Host;
        readonly TcpListener listener;
        public readonly int Port; public readonly bool Lan;
        volatile bool stop;
        public Action<string> Log = s => { };
        static readonly SemaphoreSlim encodeSlots = new SemaphoreSlim(1, 1);

        public static string Key
        {
            get
            {
                string k = MainForm.Setting("api_key", "");
                if (k.Length < 24) { k = NewKey(); MainForm.SetSetting("api_key", k); }
                return k;
            }
        }
        public static string NewKey()
        {
            var b = new byte[18];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return Convert.ToBase64String(b).Replace('+', 'A').Replace('/', 'B').Replace("=", "");
        }

        public ForgeServer(int port, bool lan)
        {
            Port = port; Lan = lan;
            listener = new TcpListener(lan ? IPAddress.Any : IPAddress.Loopback, port);
        }

        public void Start()
        {
            listener.Start();
            new Thread(Loop) { IsBackground = true, Name = "FFmpegForge server " + Port }.Start();
        }
        public void Stop() { stop = true; try { listener.Stop(); } catch { } }

        void Loop()
        {
            while (!stop)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); } catch { if (stop) return; continue; }
                new Thread(() => { try { Handle(c); } catch (Exception ex) { Log("request error: " + ex.Message); } finally { try { c.Close(); } catch { } } }) { IsBackground = true }.Start();
            }
        }

        static bool SameKey(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int d = 0; for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        static string ReadLine(Stream s)
        {
            var sb = new StringBuilder(); int ch;
            while ((ch = s.ReadByte()) >= 0) { if (ch == '\n') break; if (ch != '\r') sb.Append((char)ch); if (sb.Length > 16384) break; }
            return sb.ToString();
        }

        void Handle(TcpClient c)
        {
            c.ReceiveTimeout = 600000; c.SendTimeout = 600000;
            var s = c.GetStream();
            string req = ReadLine(s);
            var parts = req.Split(' ');
            if (parts.Length < 2) return;
            string method = parts[0], url = parts[1];
            var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (string l = ReadLine(s); l.Length > 0; l = ReadLine(s)) { int i = l.IndexOf(':'); if (i > 0) h[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); }
            string path = url, query = "";
            int q = url.IndexOf('?'); if (q >= 0) { path = url.Substring(0, q); query = url.Substring(q + 1); }
            var qs = query.Split('&').Where(x => x.Contains('=')).ToDictionary(x => Uri.UnescapeDataString(x.Substring(0, x.IndexOf('='))), x => Uri.UnescapeDataString(x.Substring(x.IndexOf('=') + 1)));
            long len = 0; string cl; if (h.TryGetValue("Content-Length", out cl)) long.TryParse(cl, out len);
            var remote = ((IPEndPoint)c.Client.RemoteEndPoint).Address;
            string key; if (!h.TryGetValue("X-Forge-Key", out key)) qs.TryGetValue("key", out key);
            if (method == "OPTIONS") { Reply(s, 204, "text/plain", ""); return; }
            if (!SameKey(key, Key)) { Log(remote + " " + method + " " + path + " → 401 (wrong or missing key)"); Reply(s, 401, "application/json", "{\"error\":\"missing or wrong X-Forge-Key\"}"); return; }
            Log(remote + " " + method + " " + path);
            bool local = IPAddress.IsLoopback(remote);

            if (path.StartsWith("/api/worker/"))
            {
                if (!Lan) { Reply(s, 403, "application/json", "{\"error\":\"this server is not an encoding node\"}"); return; }
                if (path == "/api/worker/info") { Reply(s, 200, "application/json", MiniJson.Write(new Dictionary<string, object> { { "name", Environment.MachineName }, { "version", AppInfo.NameAndVersion }, { "threads", Environment.ProcessorCount }, { "encoders", Worker.Encoders() } })); return; }
                if (path == "/api/worker/encode" && method == "POST") { WorkerEncode(s, qs, len); return; }
                if (path.StartsWith("/api/worker/task")) { WorkerTask(s, path, method, qs, len); return; }      // 5.0 Render Manager
                Reply(s, 404, "application/json", "{\"error\":\"unknown\"}"); return;
            }
            if (!local && MainForm.Setting("api_lan", "0") != "1") { Reply(s, 403, "application/json", "{\"error\":\"the control API answers this computer only\"}"); return; }
            string body = "";
            if (len > 0 && len < 4 * 1048576) { var buf = new byte[len]; int got = 0; while (got < len) { int n = s.Read(buf, got, (int)len - got); if (n <= 0) break; got += n; } body = Encoding.UTF8.GetString(buf, 0, got); }
            var json = MiniJson.Parse(body) as Dictionary<string, object>;
            try
            {
                switch (path)
                {
                    case "/api/version": Reply(s, 200, "application/json", MiniJson.Write(new Dictionary<string, object> { { "name", AppInfo.Name }, { "version", AppInfo.NameAndVersion }, { "ffmpeg", Runner.FFmpeg } })); return;
                    case "/api/status": Reply(s, 200, "application/json", MiniJson.Write(Host != null ? Host.ApiStatus() : new Dictionary<string, object> { { "mode", "headless" } })); return;
                    case "/api/queue":
                        if (method != "POST" || Host == null) break;
                        var files = json != null && json.ContainsKey("files") ? ((List<object>)json["files"]).Select(x => x.ToString()).Where(File.Exists).ToList() : new List<string>();
                        Reply(s, 200, "application/json", "{\"added\":" + Host.ApiAdd(files) + "}"); return;
                    case "/api/start": if (Host == null) break; Reply(s, 200, "application/json", "{\"started\":" + (Host.ApiStart() ? "true" : "false") + "}"); return;
                    case "/api/cancel": if (Host == null) break; Host.ApiCancel(); Reply(s, 200, "application/json", "{\"cancelling\":true}"); return;
                    case "/api/analyse":
                        string file = MiniJson.Str(json, "file"), tool = MiniJson.Str(json, "tool") ?? "info";
                        if (file == null || !File.Exists(file)) { Reply(s, 400, "application/json", "{\"error\":\"file not found\"}"); return; }
                        Reply(s, 200, "application/json", MiniJson.Write(ForgeCli.Analyse(tool, file, json)));
                        return;
                }
                Reply(s, 404, "application/json", "{\"error\":\"unknown endpoint\",\"endpoints\":[\"GET /api/version\",\"GET /api/status\",\"POST /api/queue {files:[...]}\",\"POST /api/start\",\"POST /api/cancel\",\"POST /api/analyse {file, tool: info|scenes|silence|crop|report|check}\"]}");
            }
            catch (Exception ex) { Reply(s, 500, "application/json", MiniJson.Write(new Dictionary<string, object> { { "error", ex.Message } })); }
        }

        static void Reply(Stream s, int code, string type, string body) { var b = Encoding.UTF8.GetBytes(body); Head(s, code, type, b.Length); s.Write(b, 0, b.Length); s.Flush(); }
        static void Head(Stream s, int code, string type, long len)
        {
            string st = code == 200 ? "OK" : code == 204 ? "No Content" : code == 401 ? "Unauthorized" : code == 403 ? "Forbidden" : code == 404 ? "Not Found" : code == 400 ? "Bad Request" : "Error";
            var h = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + " " + st + "\r\nContent-Type: " + type + "\r\nContent-Length: " + len + "\r\nConnection: close\r\n\r\n");
            s.Write(h, 0, h.Length);
        }

        /// 5.0: a whole render for another FFmpeg Forge (Render Manager). The task is a list of known settings, never a command line.
        void WorkerTask(Stream s, string path, string method, Dictionary<string, string> qs, long len)
        {
            string id; qs.TryGetValue("id", out id); var t = NodeTasks.Get(id);
            if (path == "/api/worker/task" && method == "POST")
            {
                string b, err, ext, name; qs.TryGetValue("task", out b); qs.TryGetValue("ext", out ext); qs.TryGetValue("name", out name); string js; try { js = Encoding.UTF8.GetString(Convert.FromBase64String(b ?? "")); } catch { js = ""; }
                t = RenderTask.FromRemote(js, out err); if (t == null || len <= 0 || len > 200L * 1024 * 1048576) { Reply(s, 400, "application/json", MiniJson.Write(new Dictionary<string, object> { { "error", err ?? "bad request" } })); return; }
                if (!new[] { ".mp4", ".mkv", ".mov" }.Contains(ext)) ext = ".mkv"; string ie = (Path.GetExtension(name ?? "") ?? "").ToLowerInvariant(); if (ie.Length < 2 || ie.Length > 6 || !ie.Substring(1).All(char.IsLetterOrDigit)) ie = ".mkv"; string dir = NodeTasks.Folder(t); t.Input = Path.Combine(dir, "in" + ie); t.Output = Path.Combine(dir, "out" + ext);
                using (var f = File.Create(t.Input)) { var buf = new byte[1 << 20]; long left = len; while (left > 0) { int n = s.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (n <= 0) break; f.Write(buf, 0, n); left -= n; } if (left > 0) { Reply(s, 400, "application/json", "{\"error\":\"incomplete file\"}"); return; } }
                Log("  task received: " + t.Describe()); NodeTasks.Begin(t, Log); Reply(s, 200, "application/json", "{\"id\":\"" + t.Id + "\"}"); return;
            }
            if (t == null) { Reply(s, 404, "application/json", "{\"error\":\"unknown task\"}"); return; }
            if (path == "/api/worker/task/state") { Reply(s, 200, "application/json", MiniJson.Write(new Dictionary<string, object> { { "state", t.State }, { "progress", t.Progress }, { "info", t.Info }, { "error", t.Error } })); return; }
            if (path == "/api/worker/task/stop") { t.StopNow = true; Reply(s, 200, "application/json", "{}"); return; }
            if (path == "/api/worker/task/result" && t.State == "done") { var fi = new FileInfo(t.Output); Head(s, 200, "application/octet-stream", fi.Length); using (var f = File.OpenRead(t.Output)) f.CopyTo(s, 1 << 20); s.Flush(); return; }
            Reply(s, 404, "application/json", "{\"error\":\"not ready\"}");
        }

        void WorkerEncode(Stream s, Dictionary<string, string> qs, long len)
        {
            string err;
            string args = Worker.Args(qs, out err);
            if (args == null) { Reply(s, 400, "application/json", MiniJson.Write(new Dictionary<string, object> { { "error", err } })); return; }
            if (len <= 0 || len > 8L * 1024 * 1048576) { Reply(s, 400, "application/json", "{\"error\":\"bad length\"}"); return; }
            string dir = Fx.TempDir("node"), id = Guid.NewGuid().ToString("N").Substring(0, 10);
            string inF = Path.Combine(dir, id + "_in.mkv"), outF = Path.Combine(dir, id + "_out.mkv");
            try
            {
                using (var f = File.Create(inF)) { var buf = new byte[1 << 20]; long left = len; while (left > 0) { int n = s.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (n <= 0) break; f.Write(buf, 0, n); left -= n; } }
                encodeSlots.Wait();
                int code;
                try { code = Runner.Run(Runner.FFmpeg, "-hide_banner -nostdin -y -loglevel error -i \"" + inF + "\" " + args + " \"" + outF + "\"", 0, p => { }, l => { }, () => stop, out err); }
                finally { encodeSlots.Release(); }
                if (code != 0 || !File.Exists(outF)) { Reply(s, 500, "application/json", MiniJson.Write(new Dictionary<string, object> { { "error", err } })); return; }
                var fi = new FileInfo(outF);
                Head(s, 200, "application/octet-stream", fi.Length);
                using (var f = File.OpenRead(outF)) f.CopyTo(s, 1 << 20);
                s.Flush();
                Log("  segment encoded (" + (len / 1048576.0).ToString("0.0") + " → " + (fi.Length / 1048576.0).ToString("0.0") + " MB)");
            }
            finally { try { File.Delete(inF); } catch { } try { File.Delete(outF); } catch { } }
        }
    }

    /// Encoder settings accepted from the network: a whitelist, turned into FFmpeg arguments by this program only.
    public static class Worker
    {
        public static readonly string[] Codecs = { "libx264", "libx265", "libsvtav1", "h264_nvenc", "hevc_nvenc", "av1_nvenc", "h264_qsv", "hevc_qsv", "av1_qsv", "h264_amf", "hevc_amf", "av1_amf" };
        static readonly string[] Pix = { "yuv420p", "yuv420p10le", "p010le", "nv12" };
        static List<object> enc;

        public static List<object> Encoders()
        {
            if (enc != null) return enc;
            string o = Runner.RunCapture(Runner.FFmpeg, "-hide_banner -encoders", 20000);
            enc = Codecs.Where(c => o.Contains(" " + c + " ")).Cast<object>().ToList();
            return enc;
        }

        public static string Args(Dictionary<string, string> q, out string err)
        {
            err = null;
            string codec, v; q.TryGetValue("codec", out codec);
            if (codec == null || !Codecs.Contains(codec)) { err = "codec not allowed"; return null; }
            int quality = 23; if (q.TryGetValue("q", out v) && (!int.TryParse(v, out quality) || quality < 0 || quality > 63)) { err = "bad quality"; return null; }
            string preset = "medium"; if (q.TryGetValue("preset", out v)) { if (!Regex.IsMatch(v, "^[a-z0-9]{1,10}$")) { err = "bad preset"; return null; } preset = v; }
            string pix = "yuv420p"; if (q.TryGetValue("pix", out v)) { if (!Pix.Contains(v)) { err = "bad pixel format"; return null; } pix = v; }
            int h = 0; if (q.TryGetValue("h", out v) && (!int.TryParse(v, out h) || h < 0 || h > 8640)) { err = "bad height"; return null; }
            var sb = new StringBuilder("-map 0:v:0 -an -sn ");
            if (h > 0) sb.Append("-vf scale=-2:" + h + ":flags=lanczos ");
            sb.Append("-c:v " + codec + " ");
            if (codec.StartsWith("lib")) sb.Append((codec == "libsvtav1" ? "-crf " + quality + " -preset " + (Regex.IsMatch(preset, "^[0-9]+$") ? preset : "6") : "-crf " + quality + " -preset " + preset) + " ");
            else if (codec.EndsWith("nvenc")) sb.Append("-rc vbr -cq " + quality + " -b:v 0 -preset " + (Regex.IsMatch(preset, "^p[1-7]$") ? preset : "p5") + " ");
            else if (codec.EndsWith("qsv")) sb.Append("-global_quality " + quality + " ");
            else sb.Append("-rc cqp -qp_i " + quality + " -qp_p " + quality + " ");
            sb.Append("-pix_fmt " + pix + " -f matroska");
            return sb.ToString();
        }
    }

    // ====================================================================== 43 · distributed encoding
    public class DistributedForm : ToolWindow
    {
        readonly TextBox file, workers;
        readonly ComboBox codec, pix, height;
        readonly NumericUpDown quality, segLen, localJobs;
        readonly TextBox preset;
        readonly CheckBox useLocal;
        readonly ListView table;
        volatile bool busy, cancel;

        public DistributedForm(string f) : base("Distributed encoding", 1100, 760)
        {
            var top = Bar(DockStyle.Top);
            top.Controls.Add(new Label { Text = "Video", Width = Theme.S(46), Height = Theme.S(30), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted });
            file = new TextBox { Width = Theme.S(560), Text = f ?? "", BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, Theme.S(5), Theme.S(4), 0) };
            top.Controls.Add(file);
            Btn(top, "…", () => { using (var d = new OpenFileDialog()) if (d.ShowDialog(this) == DialogResult.OK) file.Text = d.FileName; });
            Btn(top, "Encode", Run, true);
            Btn(top, "Stop", () => cancel = true);
            var enc = Bar(DockStyle.Top);
            codec = Combo(enc, 130, Worker.Codecs); codec.SelectedIndex = 1;
            enc.Controls.Add(new Label { Text = "quality (CRF / CQ)", Width = Theme.S(118), Height = Theme.S(30), TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Muted });
            quality = new ForgeNum { Width = Theme.S(56), Maximum = 63, Value = 22, Margin = new Padding(Theme.S(4), Theme.S(5), Theme.S(8), 0) }; enc.Controls.Add(quality);
            enc.Controls.Add(new Label { Text = "preset", Width = Theme.S(50), Height = Theme.S(30), TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Muted });
            preset = new TextBox { Width = Theme.S(70), Text = "medium", BackColor = Theme.Card, ForeColor = Theme.Text, Margin = new Padding(Theme.S(4), Theme.S(5), Theme.S(8), 0) }; enc.Controls.Add(preset);
            pix = Combo(enc, 110, "yuv420p", "yuv420p10le");
            height = Combo(enc, 110, "original size", "2160p", "1440p", "1080p", "720p");
            enc.Controls.Add(new Label { Text = "segment (s)", Width = Theme.S(80), Height = Theme.S(30), TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Muted });
            segLen = new ForgeNum { Width = Theme.S(56), Minimum = 5, Maximum = 600, Value = 30, Margin = new Padding(Theme.S(4), Theme.S(5), Theme.S(8), 0) }; enc.Controls.Add(segLen);
            var nodes = new Panel { Dock = DockStyle.Top, Height = Theme.S(150), BackColor = Theme.Panel, Padding = new Padding(Theme.S(10)) };
            workers = new TextBox { Dock = DockStyle.Fill, Multiline = true, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9.5f), Text = MainForm.Setting("dist_workers", "").Replace("\u001F", "\r\n") };
            var nh = new Panel { Dock = DockStyle.Top, Height = Theme.S(34), BackColor = Theme.Panel };
            useLocal = new ForgeCheck { Text = "Use this computer too, parallel jobs:", Checked = true, Dock = DockStyle.Left, Width = Theme.S(260), ForeColor = Theme.Text };
            localJobs = new ForgeNum { Dock = DockStyle.Left, Width = Theme.S(50), Minimum = 1, Maximum = 8, Value = 1 };
            var test = new FlatBtn("Test the nodes") { Dock = DockStyle.Right, Width = Theme.S(140) };
            test.Click += (s, e) => Test();
            nh.Controls.Add(test); nh.Controls.Add(localJobs); nh.Controls.Add(useLocal);
            nodes.Controls.Add(workers); nodes.Controls.Add(new Label { Text = "Encoding nodes — one per line: address:port key   (on each node: Forge Toolbox > LAN encoding server)", Dock = DockStyle.Top, Height = Theme.S(22), ForeColor = Theme.Muted }); nodes.Controls.Add(nh);
            Controls.Add(nodes); Controls.SetChildIndex(nodes, 0);
            table = Table("Segment", "Node", "State", "Time");
            Controls.Add(table); table.BringToFront();
            Log("The video stream is cut into segments on keyframes (no quality loss), encoded on every node with the same settings, joined, then muxed with the original audio and subtitles.");
        }

        List<string[]> Nodes()
        {
            MainForm.SetSetting("dist_workers", workers.Text.Replace("\r\n", "\u001F").Replace("\n", "\u001F"));
            return workers.Lines.Select(l => l.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Where(p => p.Length >= 2).ToList();
        }

        static HttpWebRequest Req(string node, string path, string key)
        {
            string host = node.Contains("://") ? node : "http://" + node;
            var r = (HttpWebRequest)WebRequest.Create(host.TrimEnd('/') + path);
            r.Headers["X-Forge-Key"] = key; r.Timeout = 30000; r.ReadWriteTimeout = 3600000; r.Proxy = null;
            return r;
        }

        void Test()
        {
            var n = Nodes();
            new Thread(() =>
            {
                foreach (var p in n)
                    try { using (var resp = Req(p[0], "/api/worker/info", p[1]).GetResponse()) using (var rd = new StreamReader(resp.GetResponseStream())) Log(p[0] + ": " + rd.ReadToEnd()); }
                    catch (Exception ex) { Log(p[0] + ": " + ex.Message); }
            }) { IsBackground = true }.Start();
        }

        void Run()
        {
            if (busy) return;
            string src = file.Text.Trim(); if (!File.Exists(src)) { Log("Choose a video."); return; }
            var q = new Dictionary<string, string> { { "codec", (string)codec.SelectedItem }, { "q", ((int)quality.Value).ToString() }, { "preset", preset.Text.Trim() }, { "pix", (string)pix.SelectedItem } };
            int[] hs = { 0, 2160, 1440, 1080, 720 }; if (hs[height.SelectedIndex] > 0) q["h"] = hs[height.SelectedIndex].ToString();
            string err; string args = Worker.Args(q, out err); if (args == null) { Log(err); return; }
            string query = string.Join("&", q.Select(kv => kv.Key + "=" + Uri.EscapeDataString(kv.Value)).ToArray());
            var nodes = Nodes(); bool local = useLocal.Checked; int lj = (int)localJobs.Value; double sl = (double)segLen.Value;
            if (nodes.Count == 0 && !local) { Log("No node and this computer is not used."); return; }
            busy = true; cancel = false; table.Items.Clear();
            new Thread(() =>
            {
                var sw = Stopwatch.StartNew();
                string dir = Fx.TempDir(Path.Combine("distributed", Guid.NewGuid().ToString("N").Substring(0, 8)));
                try
                {
                    var j = Fx.Info(src);
                    Log("Cutting the video stream into ~" + sl + " s segments…");
                    Fx.Capture("-y -loglevel error -i " + Fx.Q(src) + " -map 0:v:0 -c copy -f segment -segment_time " + Fx.F(sl) + " -reset_timestamps 1 " + Fx.Q(Path.Combine(dir, "src%05d.mkv")), 3600000);
                    var segs = Directory.GetFiles(dir, "src*.mkv").OrderBy(x => x).ToList();
                    if (segs.Count == 0) { Log("Could not cut the video."); return; }
                    Log(segs.Count + " segments.");
                    var items = new Dictionary<string, ListViewItem>();
                    BeginInvoke((Action)(() => { foreach (var s in segs) { var it = new ListViewItem(new[] { Path.GetFileName(s), "", "waiting", "" }); items[s] = it; table.Items.Add(it); } }));
                    var queue = new Queue<string>(segs); var tries = new Dictionary<string, int>(); var lockQ = new object();
                    int failed = 0;
                    Action<string, string, string> state = (s, node, st) => { try { BeginInvoke((Action)(() => { ListViewItem it; if (items.TryGetValue(s, out it)) { it.SubItems[1].Text = node; it.SubItems[2].Text = st; } })); } catch { } };
                    var threads = new List<Thread>();
                    Action<string, string> worker = (node, key) =>
                    {
                        while (!cancel)
                        {
                            string s; lock (lockQ) { if (queue.Count == 0) return; s = queue.Dequeue(); }
                            string outF = s.Replace("src", "enc");
                            var t0 = Stopwatch.StartNew();
                            state(s, node ?? "this computer", "encoding");
                            bool ok;
                            string e2 = null;
                            if (node == null) ok = Runner.Run(Runner.FFmpeg, "-hide_banner -nostdin -y -loglevel error -i \"" + s + "\" " + args + " \"" + outF + "\"", 0, p => { }, l => { }, () => cancel, out e2) == 0 && File.Exists(outF);
                            else
                            {
                                try
                                {
                                    var r = Req(node, "/api/worker/encode?" + query, key);
                                    r.Method = "POST"; r.ContentType = "application/octet-stream"; r.AllowWriteStreamBuffering = false; r.ContentLength = new FileInfo(s).Length; r.SendChunked = false;
                                    using (var up = r.GetRequestStream()) using (var f2 = File.OpenRead(s)) f2.CopyTo(up, 1 << 20);
                                    using (var resp = r.GetResponse()) using (var down = resp.GetResponseStream()) using (var f3 = File.Create(outF)) down.CopyTo(f3, 1 << 20);
                                    ok = new FileInfo(outF).Length > 0;
                                }
                                catch (Exception ex) { ok = false; e2 = ex.Message; }
                            }
                            if (ok) state(s, node ?? "this computer", "done " + t0.Elapsed.TotalSeconds.ToString("0.0") + " s");
                            else
                            {
                                int n; lock (lockQ) { tries.TryGetValue(s, out n); tries[s] = n + 1; if (n + 1 < 3) queue.Enqueue(s); else Interlocked.Increment(ref failed); }
                                state(s, node ?? "this computer", "failed: " + (e2 ?? ""));
                                Log((node ?? "this computer") + ": " + e2);
                                if (node != null && n + 1 >= 2) return;    // a failing node stops taking work
                            }
                        }
                    };
                    foreach (var n in nodes) { var nn = n; threads.Add(new Thread(() => worker(nn[0], nn[1])) { IsBackground = true }); }
                    if (local) for (int i = 0; i < lj; i++) threads.Add(new Thread(() => worker(null, null)) { IsBackground = true });
                    foreach (var t in threads) t.Start();
                    foreach (var t in threads) t.Join();
                    // leftovers (all nodes failed): this computer
                    while (!cancel) { string s; lock (lockQ) { if (queue.Count == 0) break; s = queue.Dequeue(); } worker(null, null); }
                    if (cancel) { Log("Stopped."); return; }
                    var encs = segs.Select(x => x.Replace("src", "enc")).ToList();
                    if (encs.Any(x => !File.Exists(x))) { Log("Some segments could not be encoded."); return; }
                    string list = Path.Combine(dir, "list.txt");
                    File.WriteAllText(list, string.Join("\n", encs.Select(x => "file '" + x.Replace("\\", "/") + "'").ToArray()));
                    string o = Fx.OutPath(src, "distributed", ".mkv"), e3;
                    Log("Joining and muxing the audio / subtitles…");
                    int code = Fx.Run("-f concat -safe 0 -i " + Fx.Q(list) + " -i " + Fx.Q(src) + " -map 0:v -map 1:a? -map 1:s? -map_metadata 1 -map_chapters 1 -c copy " + Fx.Q(o), j.Duration, null, l => Log("  " + l), null, out e3);
                    Log(code == 0 ? "Written: " + o + "  (" + sw.Elapsed.TotalSeconds.ToString("0") + " s)" : "Join failed: " + e3);
                }
                catch (Exception ex) { Log("Error: " + ex.Message); }
                finally { busy = false; try { Directory.Delete(dir, true); } catch { } }
            }) { IsBackground = true }.Start();
        }
    }

    // ====================================================================== 44 / 45 · server window
    public class ServerForm : ToolWindow
    {
        readonly bool lan;
        readonly NumericUpDown port;
        readonly TextBox key, doc;
        readonly FlatBtn toggle;
        readonly CheckBox auto, lanApi;

        public ServerForm(IToolHost host, bool lanMode) : base(lanMode ? "LAN encoding server" : "Local REST API", 920, 680)
        {
            lan = lanMode;
            var top = Bar(DockStyle.Top);
            top.Controls.Add(new Label { Text = "Port", Width = Theme.S(36), Height = Theme.S(30), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted });
            port = new ForgeNum { Width = Theme.S(80), Minimum = 1024, Maximum = 65535, Value = (decimal)Fx.D(MainForm.Setting(lan ? "server_port" : "api_port", lan ? "48791" : "48790")), Margin = new Padding(Theme.S(4), Theme.S(5), Theme.S(8), 0) };
            top.Controls.Add(port);
            toggle = Btn(top, Running ? "Stop" : "Start", Toggle, true);
            auto = new ForgeCheck { Text = "Start with FFmpeg Forge", Width = Theme.S(190), Height = Theme.S(30), ForeColor = Theme.Text, Checked = MainForm.Setting(lan ? "server_auto" : "api_auto", "0") == "1" };
            auto.CheckedChanged += (s, e) => MainForm.SetSetting(lan ? "server_auto" : "api_auto", auto.Checked ? "1" : "0");
            top.Controls.Add(auto);
            lanApi = new ForgeCheck { Text = "Allow control from the network", Width = Theme.S(230), Height = Theme.S(30), ForeColor = Theme.Text, Checked = MainForm.Setting("api_lan", "0") == "1", Visible = !lan };
            lanApi.CheckedChanged += (s, e) => MainForm.SetSetting("api_lan", lanApi.Checked ? "1" : "0");
            top.Controls.Add(lanApi);
            var kb = Bar(DockStyle.Top);
            kb.Controls.Add(new Label { Text = "Access key", Width = Theme.S(76), Height = Theme.S(30), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted });
            key = new TextBox { Width = Theme.S(300), ReadOnly = true, Text = ForgeServer.Key, BackColor = Theme.Card, ForeColor = Theme.Text, Font = new Font("Consolas", 10f), Margin = new Padding(0, Theme.S(5), Theme.S(6), 0) };
            kb.Controls.Add(key);
            Btn(kb, "Copy", () => Clipboard.SetText(key.Text));
            Btn(kb, "New key", () => { MainForm.SetSetting("api_key", ForgeServer.NewKey()); key.Text = ForgeServer.Key; Log("New key: the old one stops working now."); UpdateDoc(); });
            doc = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9.5f) };
            Controls.Add(doc); doc.BringToFront();
            UpdateDoc();
            var srv = lan ? ForgeServer.Node : ForgeServer.Api;
            if (srv != null) srv.Log = Log;
        }

        bool Running { get { return (lan ? ForgeServer.Node : ForgeServer.Api) != null; } }

        void UpdateDoc()
        {
            string p = port.Value.ToString(), k = ForgeServer.Key;
            string ip = "";
            try { ip = string.Join(", ", Dns.GetHostEntry(Dns.GetHostName()).AddressList.Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)).Select(a => a.ToString()).ToArray()); } catch { }
            doc.Text = lan
                ? "LAN ENCODING NODE\r\n\r\nThis computer encodes video segments for the other FFmpeg Forge computers (Forge Toolbox > Distributed encoding).\r\n" +
                  "On the main computer, add this line to the node list:\r\n\r\n    " + (ip.Split(',')[0].Trim().Length > 0 ? ip.Split(',')[0].Trim() : "<this computer's address>") + ":" + p + " " + k + "\r\n\r\n" +
                  "Addresses of this computer: " + ip + "\r\n\r\nSecurity: every request needs the key; the node accepts only a whitelist of encoder settings (codec, quality, preset, pixel format, height) and builds the FFmpeg command itself, in its temporary folder. Windows Firewall asks whether to allow FFmpeg Forge on private networks the first time.\r\n"
                : "LOCAL REST API — http://127.0.0.1:" + p + "\r\nEvery request needs the header  X-Forge-Key: " + k + "\r\n\r\n" +
                  "GET  /api/version\r\nGET  /api/status                 queue, progress, current file\r\nPOST /api/queue    {\"files\": [\"C:\\\\Videos\\\\a.mp4\"]}\r\nPOST /api/start                  converts the queue with the current settings\r\nPOST /api/cancel\r\nPOST /api/analyse  {\"file\": \"...\", \"tool\": \"info|scenes|silence|crop|report|check\", \"profile\": 0}\r\n\r\n" +
                  "Examples (Windows 10/11 curl):\r\n  curl -H \"X-Forge-Key: " + k + "\" http://127.0.0.1:" + p + "/api/status\r\n" +
                  "  curl -H \"X-Forge-Key: " + k + "\" -H \"Content-Type: application/json\" -d \"{\\\"files\\\":[\\\"C:/Videos/a.mp4\\\"]}\" http://127.0.0.1:" + p + "/api/queue\r\n" +
                  "  curl -X POST -H \"X-Forge-Key: " + k + "\" http://127.0.0.1:" + p + "/api/start\r\n\r\nPowerShell:\r\n  Invoke-RestMethod -Headers @{'X-Forge-Key'='" + k + "'} http://127.0.0.1:" + p + "/api/status\r\n\r\n" +
                  "Only this computer can call the API unless 'Allow control from the network' is ticked.\r\n";
        }

        void Toggle()
        {
            MainForm.SetSetting(lan ? "server_port" : "api_port", port.Value.ToString());
            if (Running) { (lan ? ForgeServer.Node : ForgeServer.Api).Stop(); if (lan) ForgeServer.Node = null; else ForgeServer.Api = null; toggle.Text = "Start"; Log("Stopped."); return; }
            try
            {
                var s = new ForgeServer((int)port.Value, lan) { Log = Log };
                s.Start();
                if (lan) ForgeServer.Node = s; else ForgeServer.Api = s;
                toggle.Text = "Stop"; Log((lan ? "Encoding node" : "REST API") + " listening on port " + port.Value + ".");
            }
            catch (Exception ex) { Log("Could not start: " + ex.Message); }
            UpdateDoc();
        }

        public static void AutoStart(Action<string> log)
        {
            try
            {
                if (MainForm.Setting("api_auto", "0") == "1" && ForgeServer.Api == null) { var s = new ForgeServer((int)Fx.D(MainForm.Setting("api_port", "48790")), false) { Log = log }; s.Start(); ForgeServer.Api = s; log("REST API listening on 127.0.0.1:" + s.Port); }
                if (MainForm.Setting("server_auto", "0") == "1" && ForgeServer.Node == null) { var s = new ForgeServer((int)Fx.D(MainForm.Setting("server_port", "48791")), true) { Log = log }; s.Start(); ForgeServer.Node = s; log("LAN encoding node listening on port " + s.Port); }
            }
            catch (Exception ex) { log("Server: " + ex.Message); }
        }
    }

    // ====================================================================== 46 · Forge CLI
    public static class ForgeCli
    {
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
        [DllImport("kernel32.dll")] static extern bool AllocConsole();

        public const string Usage =
            "FFmpeg Forge CLI\n\n" +
            "  forge info <file>                          technical summary (JSON)\n" +
            "  forge convert <file…> [--format mp4|mkv|mov|webm|mp3|flac…] [--vcodec <key>] [--quality 0-4] [--out <folder>]\n" +
            "                [--engine hq] [--size 1920x1080] [--show-command]   hq = Forge HQ engine (the quality of Forge Downloader)\n" +
            "  forge convert <file…> --preset <id> [--out <folder>]   with a Quick Convert preset (forge presets)\n" +
            "  forge presets                              list the preset ids\n" +
            "  forge scenes <file> [--threshold 10]       scene changes\n" +
            "  forge silence <file> [--db -40] [--min 0.8] silent passages\n" +
            "  forge crop <file>                          black bars (crop filter)\n" +
            "  forge thumbs <file> [--count 6] [--width 1280]\n" +
            "  forge sheet <file> [--cols 4] [--rows 5]   contact sheet\n" +
            "  forge gif <file> [--start 0] [--dur 5] [--width 480] [--fps 15] [--webp]\n" +
            "  forge chapters <file> [--min 3] [--write]  smart chapters\n" +
            "  forge report <file> [--json]               technical report (HTML or JSON)\n" +
            "  forge check <file> [--profile 0]           broadcast compliance (exit code 0 pass, 1 warning, 2 fail)\n" +
            "  forge bench                                quick encoder benchmark\n" +
            "  forge pipeline <file.forgepipe> <file…> [--trust]   run a Pipeline Studio workflow\n" +
            "  forge gpu                                  AI engines and graphics cards that work here (5.0)\n" +
            "  forge engines                              restoration engines and AI models (5.0)\n" +
            "  forge server [--port 48791] [--api]        encoding node (or REST API) without window, Ctrl+C to stop\n\n" +
            "forge.cmd (next to FFmpegForge.exe) starts FFmpegForge.exe --cli and waits for it.\n";

        static Dictionary<string, string> Opts(List<string> a)
        {
            var d = new Dictionary<string, string>();
            for (int i = 0; i < a.Count; i++)
                if (a[i].StartsWith("--")) { string k = a[i].Substring(2); string v = i + 1 < a.Count && !a[i + 1].StartsWith("--") ? a[++i] : "1"; d[k] = v; }
            return d;
        }
        static string O(Dictionary<string, string> d, string k, string def) { string v; return d.TryGetValue(k, out v) ? v : def; }

        public static int Execute(string[] args)
        {
            if (Environment.GetEnvironmentVariable("FORGE_TASK") == null) try { if (!AttachConsole(-1)) AllocConsole(); } catch { }   // Windows: the console of cmd.exe / PowerShell
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Console.SetOut(stdout); Console.SetError(stdout);
            Console.WriteLine();
            try { return Run(args.ToList()); }
            catch (Exception ex) { Console.WriteLine("error: " + ex.Message); return 3; }
        }

        static int Run(List<string> a)
        {
            if (a.Count == 0 || a[0] == "help" || a[0] == "--help" || a[0] == "-h") { Console.WriteLine(Usage); return 0; }
            if (!QuickConvert.InitFFmpeg()) { Console.WriteLine("FFmpeg was not found (bin\\ffmpeg.exe next to FFmpegForge.exe)."); return 3; }
            string cmd = a[0];
            var files = a.Skip(1).TakeWhile(x => !x.StartsWith("--")).ToList();
            var o = Opts(a.Skip(1).ToList());
            Func<bool> never = () => false;
            Action<double> prog = p => Console.Write("\r  " + (int)(p * 100) + " %   ");
            Action<string> log = l => Console.WriteLine("  " + l);
            if (cmd == "presets") { foreach (var p in QuickConvert.Presets) Console.WriteLine("  " + p.Id.PadRight(12) + p.Label); return 0; }
            if (cmd == "bench") return Bench();
            if (cmd == "task") return files.Count == 1 ? RenderTask.Child(files[0]) : 2;                 // 5.0: child process of the Render Manager
            if (cmd == "engines") { AiRun.Init(); foreach (var e in Restoration3.Engines) Console.WriteLine("  " + e.Key.PadRight(10) + e.Name + " - " + e.Desc); foreach (var m in AiRun.All) Console.WriteLine("  model " + m.Key.PadRight(10) + m.Name + (AiRun.Missing(m) == null ? "" : "   (not installed)")); return 0; }
            if (cmd == "gpu") { AiRun.Init(); GpuEngine.Probe(Console.WriteLine); return 0; }
            if (cmd == "server") return Serve(o);
            if (cmd == "pipeline")
            {
                if (files.Count < 2) { Console.WriteLine("forge pipeline <pipeline.forgepipe> <file…> [--trust]"); return 2; }
                string pe; var pipe = Pipeline.FromJson(File.ReadAllText(files[0]), out pe);
                if (pipe == null) { Console.WriteLine(pe); return 2; }
                if (pe != null) Console.WriteLine("! " + pe);
                bool trust = o.ContainsKey("trust");
                var runner = new PipelineRunner(pipe) { Log = l => Console.WriteLine(l), Trust = (t, c) => { if (!trust) Console.WriteLine("  the code node \"" + t + "\" needs --trust (read its code first)."); return trust; } };
                bool okp = runner.Run(files.Skip(1).Where(File.Exists));
                foreach (var x in runner.Outputs) Console.WriteLine(x);
                return okp ? 0 : 2;
            }
            if (files.Count == 0) { Console.WriteLine("missing file\n\n" + Usage); return 2; }
            int worst = 0;
            foreach (var f in files)
            {
                if (!File.Exists(f)) { Console.WriteLine("not found: " + f); worst = Math.Max(worst, 2); continue; }
                string err;
                switch (cmd)
                {
                    case "info": case "scenes": case "silence": case "crop":
                        var od = new Dictionary<string, object>(); foreach (var kv in o) od[kv.Key] = kv.Value;
                        Console.WriteLine(MiniJson.Write(Analyse(cmd, f, od), true)); break;
                    case "convert":
                        {
                            var job = Fx.Info(f);
                            ConvSettings s; QuickPreset p = null;
                            if (o.ContainsKey("preset"))
                            {
                                p = QuickConvert.Find(O(o, "preset", "mp4"));
                                if (p == null) { Console.WriteLine("unknown preset (forge presets)"); return 2; }
                                s = QuickConvert.SettingsFor(p, job, out err);
                                if (s == null) { Console.WriteLine(err); return 2; }
                            }
                            else
                            {
                                // --format <extension> [--vcodec <key>] [--quality 0-4] [--akbps N]: the main window's encoders (CPU or GPU)
                                string ext = O(o, "format", job.Kind == MediaKind.Audio ? "mp3" : job.Kind == MediaKind.Image ? "png" : "mp4").TrimStart('.').ToLowerInvariant();
                                var fmt = Formats.All.FirstOrDefault(x => x.Ext == ext && x.Kind == (job.Kind == MediaKind.Unknown ? MediaKind.Video : job.Kind)) ?? Formats.All.FirstOrDefault(x => x.Ext == ext);
                                if (fmt == null) { Console.WriteLine("unknown format: " + ext); return 2; }
                                s = new ConvSettings { Format = fmt, VCodec = O(o, "vcodec", "auto"), QualityIdx = int.Parse(O(o, "quality", "1")), AKbps = int.Parse(O(o, "akbps", "0")) };
                            }
                            // 4.3: --engine hq (Forge HQ engine, as Forge Downloader), --size WxH (output size, e.g. 1920x1080 or 1280x0)
                            { string eng = O(o, "engine", "standard").ToLowerInvariant(); if (eng == "hq" || eng == "4khq") s.HqEngine = true; if (eng == "4khq") s.Hq4K = true; }
                            string sz = O(o, "size", null);
                            if (sz != null) { var wh = sz.ToLowerInvariant().Split('x'); int ww, hh; if (wh.Length == 2 && int.TryParse(wh[0], out ww) && int.TryParse(wh[1], out hh)) { s.ResW = ww; s.ResH = hh; } }
                            string od2 = O(o, "out", null);
                            string outp = od2 != null ? Path.Combine(od2, Path.GetFileNameWithoutExtension(f) + "." + s.Format.Ext) : QuickConvert.OutputPath(f, s, p != null ? (p.Suffix ?? "") : "");
                            if (od2 != null) Directory.CreateDirectory(od2);
                            double exp; string cerr;
                            string args = CommandBuilder.Build(job, s, outp, out exp, out cerr);
                            if (args == null) { Console.WriteLine(cerr); worst = 2; break; }
                            Console.WriteLine(Path.GetFileName(f) + " → " + outp);
                            if (o.ContainsKey("show-command")) Console.WriteLine("ffmpeg " + args);
                            int code = Runner.Run(args, exp, prog, l => { }, never, out err);
                            Console.WriteLine(code == 0 ? "\r  done      " : "\r  failed: " + err);
                            if (code != 0) worst = 2;
                            break;
                        }
                    case "thumbs":
                        {
                            var r = Toolkit.Thumbnails(f, int.Parse(O(o, "count", "6")), int.Parse(O(o, "width", "1280")), O(o, "title", null), Path.Combine(Path.GetDirectoryName(Path.GetFullPath(f)), Path.GetFileNameWithoutExtension(f) + " - thumbnails"), log, never, out err);
                            foreach (var x in r) Console.WriteLine(x); break;
                        }
                    case "sheet":
                        Console.WriteLine(Toolkit.ContactSheet(f, int.Parse(O(o, "cols", "4")), int.Parse(O(o, "rows", "5")), int.Parse(O(o, "tile", "400")), true, true, Fx.OutPath(f, "contact sheet", ".jpg"), log, never, out err) ?? "failed: " + err); break;
                    case "gif":
                        {
                            bool webp = o.ContainsKey("webp");
                            string outp = Fx.OutPath(f, "animated", webp ? ".webp" : ".gif");
                            double st = Fx.D(O(o, "start", "0")), du = Fx.D(O(o, "dur", "5"));
                            int code = Fx.Run("-ss " + Fx.F(st) + " -t " + Fx.F(du) + " -i " + Fx.Q(f) + " " + Toolkit.AnimArgs(webp ? "webp" : "gif", Fx.D(O(o, "fps", "15")), int.Parse(O(o, "width", "480")), 0, 256, "sierra2_4a", 75, true, null) + " " + Fx.Q(outp), du, prog, l => { }, never, out err);
                            Console.WriteLine(code == 0 ? "\r" + outp : "\rfailed: " + err); break;
                        }
                    case "chapters":
                        {
                            var ch = Toolkit.SmartChapters(f, Fx.D(O(o, "min", "3")) * 60, true, true, never, p => { }, log);
                            foreach (var c in ch) Console.WriteLine(Fx.Time(c.Start, false) + " " + c.Title);
                            if (o.ContainsKey("write")) Console.WriteLine(Toolkit.WriteChapters(f, ch, Fx.OutPath(f, "chapters", Path.GetExtension(f).ToLowerInvariant() == ".mp4" ? ".mp4" : ".mkv"), log, out err) ?? "failed: " + err);
                            break;
                        }
                    case "report":
                        {
                            var j = Fx.Info(f); var an = Toolkit.Analyse(j, true, true, never, prog);
                            bool js = o.ContainsKey("json");
                            string outp = Fx.OutPath(f, "report", js ? ".json" : ".html");
                            File.WriteAllText(outp, js ? Toolkit.ReportJson(j, an, null, null) : Toolkit.ReportHtml(j, an, null, null), new UTF8Encoding(false));
                            Console.WriteLine("\r" + outp); break;
                        }
                    case "check":
                        {
                            var j = Fx.Info(f); var pr = Toolkit.Profiles[Math.Max(0, Math.Min(Toolkit.Profiles.Length - 1, int.Parse(O(o, "profile", "0"))))];
                            var an = Toolkit.Analyse(j, true, true, never, prog);
                            var checks = Toolkit.Compliance(j, pr, an);
                            Console.WriteLine("\r" + pr.Name);
                            foreach (var c in checks) Console.WriteLine("  " + new[] { "PASS", "WARN", "FAIL", "info" }[c.Status] + "  " + c.Group + " · " + c.Name + ": " + c.Value + (c.Expected.Length > 0 ? " (expected " + c.Expected + ")" : ""));
                            int w = checks.Where(c => c.Status < 3).Select(c => c.Status).DefaultIfEmpty(0).Max();
                            Console.WriteLine(w == 0 ? "PASS" : w == 1 ? "PASS WITH WARNINGS" : "FAIL");
                            worst = Math.Max(worst, w); break;
                        }
                    default: Console.WriteLine("unknown command: " + cmd + "\n\n" + Usage); return 2;
                }
            }
            return worst;
        }

        /// Shared by the CLI and the REST API.
        public static Dictionary<string, object> Analyse(string tool, string f, Dictionary<string, object> o)
        {
            var j = Fx.Info(f);
            var r = new Dictionary<string, object> { { "file", f }, { "tool", tool } };
            Func<bool> never = () => false;
            switch (tool)
            {
                case "scenes":
                    r["scenes"] = Toolkit.Scenes(f, MiniJson.Num(o, "threshold", 10), MiniJson.Num(o, "min", 0.5), never, p => { }).Select(x => (object)new Dictionary<string, object> { { "time", x.Key }, { "score", x.Value } }).ToList(); break;
                case "silence":
                    r["silences"] = Toolkit.Silences(f, MiniJson.Num(o, "db", -40), MiniJson.Num(o, "min", 0.8), never, p => { }).Select(x => (object)new Dictionary<string, object> { { "start", x.Key }, { "end", x.Value } }).ToList(); break;
                case "crop":
                    r["crop"] = Toolkit.CropFilter(j); break;
                case "report":
                    return MiniJson.Parse(Toolkit.ReportJson(j, Toolkit.Analyse(j, true, true, never, p => { }), null, null)) as Dictionary<string, object>;
                case "check":
                    var pr = Toolkit.Profiles[Math.Max(0, Math.Min(Toolkit.Profiles.Length - 1, (int)MiniJson.Num(o, "profile", 0)))];
                    var an = Toolkit.Analyse(j, true, true, never, p => { });
                    return MiniJson.Parse(Toolkit.ReportJson(j, an, Toolkit.Compliance(j, pr, an), pr.Name)) as Dictionary<string, object>;
                default:
                    r["duration"] = j.Duration; r["size"] = j.Size; r["kind"] = j.Kind.ToString();
                    if (j.HasVideo) r["video"] = new Dictionary<string, object> { { "codec", j.VideoCodec }, { "width", j.Width }, { "height", j.Height }, { "fps", j.FpsDen > 0 ? (double)j.FpsNum / j.FpsDen : 0 }, { "pix_fmt", j.PixFmt }, { "hdr", j.IsHdr }, { "interlaced", j.IsInterlaced } };
                    if (j.HasAudio) r["audio"] = new Dictionary<string, object> { { "codec", j.AudioCodec }, { "channels", j.AudioChannels }, { "layout", j.AudioLayout }, { "tracks", j.AudioStreams } };
                    r["subtitles"] = j.SubtitleStreams; break;
            }
            return r;
        }

        static int Bench()
        {
            foreach (var c in new[] { "libx264 -preset medium", "libx265 -preset medium -x265-params log-level=error", "libsvtav1 -preset 8", "h264_nvenc", "hevc_nvenc", "av1_nvenc", "h264_qsv", "hevc_qsv", "h264_amf", "hevc_amf" })
            {
                var sw = Stopwatch.StartNew();
                string r = Fx.Capture("-loglevel error -f lavfi -i testsrc2=s=1920x1080:r=60:d=5 -c:v " + c + " -f null -", 300000);
                bool ok = r.Trim().Length == 0 || !r.ToLowerInvariant().Contains("error");
                Console.WriteLine("  " + c.Split(' ')[0].PadRight(12) + (ok ? (300 / sw.Elapsed.TotalSeconds).ToString("0.0").PadLeft(8) + " fps (1080p)" : "  unavailable"));
            }
            return 0;
        }

        static int Serve(Dictionary<string, string> o)
        {
            bool api = o.ContainsKey("api");
            int port = int.Parse(O(o, "port", api ? "48790" : "48791"));
            var s = new ForgeServer(port, !api) { Log = l => Console.WriteLine(DateTime.Now.ToString("HH:mm:ss") + "  " + l) };
            s.Start();
            Console.WriteLine((api ? "REST API (analysis only, no window) on 127.0.0.1:" : "Encoding node on port ") + port);
            Console.WriteLine("Key: " + ForgeServer.Key + "\nCtrl+C to stop.");
            var done = new ManualResetEvent(false);
            Console.CancelKeyPress += (x, e) => { e.Cancel = true; done.Set(); };
            done.WaitOne();
            s.Stop();
            return 0;
        }

        public const string Cmd = "@echo off\r\nrem FFmpeg Forge command line: forge <command> ...   (forge help)\r\nstart \"\" /b /wait \"%~dp0FFmpegForge.exe\" --cli %*\r\n";

        public static void ShowHelp(IWin32Window w)
        {
            string cmd = Path.Combine(AppPaths.AppDir, "forge.cmd");
            var r = MessageBox.Show(w, Usage + "\n" + (File.Exists(cmd) ? "forge.cmd is in " + AppPaths.AppDir : "Write forge.cmd next to FFmpegForge.exe now?"), AppInfo.Name + " — Forge CLI", File.Exists(cmd) ? MessageBoxButtons.OK : MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (r == DialogResult.Yes) try { File.WriteAllText(cmd, Cmd); MessageBox.Show(w, "Written: " + cmd + "\n\nOpen a terminal in that folder and type: forge help", AppInfo.Name); } catch (Exception ex) { MessageBox.Show(w, ex.Message, AppInfo.Name); }
        }
    }
}
