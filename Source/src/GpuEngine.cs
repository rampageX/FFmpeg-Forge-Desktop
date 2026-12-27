using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 5.0 — Forge GPU Engine 2.0: finds the graphics cards and tests what they can really do (small real renders, not a table of names), chooses the
    /// engine of the AI models (CUDA, TensorRT, DirectML, OpenVINO, ROCm), manages the video memory and builds conversions that stay on the GPU.
    public static class GpuEngine
    {
        public class Gpu { public int Index; public string Name = "", Vendor = ""; public double TotalGb, FreeGb, Util = -1, Temp = -1, Power = -1; public bool Nvidia { get { return Vendor == "NVIDIA"; } } }
        public class Backend { public string Key, Name, Goal, Detail = "", Install; public int State; }      // State: 0 not tested, 1 works, 2 not available, 3 can be installed

        static double N(string s) { double v; return double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : -1; }

        public static string Smi(string query)
        {
            string smi = AppPaths.IsWindows ? HwMonitor.NvidiaSmi() : "nvidia-smi"; if (smi == null) return "";
            try { return Runner.RunCapture(smi, "--query-gpu=" + query + " --format=csv,noheader,nounits", 6000); } catch { return ""; }
        }

        static List<Gpu> gpus; static DateTime gpuTime;
        public static List<Gpu> Gpus(bool refresh = false)
        {
            if (gpus != null && !refresh && (DateTime.Now - gpuTime).TotalSeconds < 20) return gpus;
            var l = new List<Gpu>();
            foreach (var line in Smi("index,name,memory.total,memory.free,utilization.gpu,temperature.gpu,power.draw").Split('\n'))
            {
                var f = line.Split(','); if (f.Length < 7 || N(f[2]) <= 0) continue;
                l.Add(new Gpu { Index = (int)N(f[0]), Name = f[1].Trim(), Vendor = "NVIDIA", TotalGb = N(f[2]) / 1024, FreeGb = N(f[3]) / 1024, Util = N(f[4]), Temp = N(f[5]), Power = N(f[6]) });
            }
            // the other cards: the display adapters registered in Windows
            if (AppPaths.IsWindows)
                try
                {
                    using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                        foreach (var n in k.GetSubKeyNames().Where(x => x.Length == 4 && x.All(char.IsDigit)))
                            using (var a = k.OpenSubKey(n))
                            {
                                string name = a.GetValue("DriverDesc") as string; if (name == null || l.Any(g => g.Name == name || name.EndsWith(g.Name))) continue;
                                string v = name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0 ? "NVIDIA" : name.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0 ? "AMD" : name.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0 ? "Intel" : name.IndexOf("Qualcomm", StringComparison.OrdinalIgnoreCase) >= 0 ? "Qualcomm" : "";
                                if (v == "") continue; object m = a.GetValue("HardwareInformation.qwMemorySize"); double gb = m is long ? (long)m / 1073741824.0 : 0; l.Add(new Gpu { Index = l.Count, Name = name, Vendor = v, TotalGb = gb, FreeGb = gb });
                            }
                }
                catch { }
            gpus = l; gpuTime = DateTime.Now; return l;
        }
        public static Gpu Best { get { return Gpus().OrderByDescending(g => g.Nvidia ? 1 : 0).ThenByDescending(g => g.TotalGb).FirstOrDefault(); } }

        // ------------------------------------------------------------------ settings
        public static readonly string[] Engines = { "auto", "tensorrt", "cuda", "directml", "openvino", "rocm", "cpu" };
        public static readonly string[] EngineNames = { "Automatic (best available)", "NVIDIA TensorRT", "NVIDIA CUDA", "DirectML (AMD, Intel, NVIDIA)", "Intel OpenVINO (CPU, GPU, NPU)", "AMD ROCm (Linux)", "Processor only" };
        public static string EngineDir(string n) { return Path.Combine(AiDenoise.Root, "gpu-engine", n); }
        public static bool Installed(string n) { return File.Exists(Path.Combine(AiDenoise.Root, "gpu-engine", "ok-" + n + ".txt")); }

        /// The settings of the engine, given to every AI program started from here (environment variables).
        public static void Apply()
        {
            string e = MainForm.Setting("gpu_engine", "auto"); var g = Best; bool nv = g != null && g.Nvidia;
            // without an NVIDIA card the PyTorch models run through ONNX on DirectML / OpenVINO when they are installed
            bool all = e == "tensorrt" || e == "directml" || e == "openvino" || e == "rocm" ? MainForm.Setting("gpu_all", "1") == "1" : false; string use = e;
            if (e == "auto" && !nv) { if (Installed("directml")) { use = "directml"; all = true; } else if (Installed("openvino")) { use = "openvino"; all = true; } }
            Set("FORGE_ORT", use); Set("FORGE_ORT_ALL", all ? "1" : null); Set("FORGE_VRAM_KEEP", MainForm.Setting("gpu_keep", "0.6")); Set("FORGE_COMPILE", MainForm.Setting("gpu_compile", "0") == "1" ? "1" : null);
            Set("FORGE_CACHE", Path.Combine(AiDenoise.Root, "gpu-engine", "cache")); if (Environment.GetEnvironmentVariable("PYTORCH_CUDA_ALLOC_CONF") == null) Set("PYTORCH_CUDA_ALLOC_CONF", "expandable_segments:False,max_split_size_mb:512");
        }
        static void Set(string k, string v) { try { Environment.SetEnvironmentVariable(k, v); } catch { } }

        public static Process Install(string what) { string bat = Installers.Prepare("install_gpu_engine.bat", AiDenoise.Root); return Installers.RunBatch(bat, AiDenoise.Root, what); }

        // ------------------------------------------------------------------ memory
        /// Free video memory now (GB), 0 when unknown.
        public static double FreeVram(int gpu = 0) { var g = Gpus(true).FirstOrDefault(x => x.Nvidia && x.Index == gpu) ?? Gpus().FirstOrDefault(); return g == null ? 0 : g.FreeGb; }
        /// Largest square tile (input pixels) that fits: gbPerMpx = memory of the model for one million input pixels.
        public static int TileFor(double gbPerMpx, double freeGb, double keepGb) { double mpx = Math.Max(0.016, (freeGb - keepGb - 0.8) / Math.Max(0.05, gbPerMpx)); int t = (int)Math.Sqrt(mpx * 1e6); return Math.Max(128, Math.Min(4096, t - t % 32)); }

        // ------------------------------------------------------------------ tests
        static bool Try(string args, out string why)
        {
            string e; int c = SmartEncode.Exec(Runner.FFmpeg, "-hide_banner -nostdin -y -loglevel error " + args, null, () => false, null, out e);
            why = (e ?? "").Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0) ?? ""; if (why.Length > 110) why = why.Substring(0, 110) + "…"; return c == 0;
        }
        const string Src = "-f lavfi -i testsrc2=s=640x360:r=25:d=0.4 ";

        public static List<Backend> Probe(Action<string> log)
        {
            var l = new List<Backend>(); string why; bool ok; var best = Best;
            Func<string, string, string, bool, string, Backend> add = (k, n, goal, s, d) => { var b = new Backend { Key = k, Name = n, Goal = goal, State = s ? 1 : 2, Detail = d }; l.Add(b); log(n + ": " + (s ? "works" : "not available") + (d.Length > 0 ? " — " + d : "")); return b; };
            Dictionary<string, object> py = null;
            if (AiDenoise.Ready)
            {
                try { AiDenoise.SyncScripts(); var o = Runner.RunCapture(AiDenoise.Python, "-u " + Fx.Q(Path.Combine(AiDenoise.Root, "forge_gpu_engine.py")) + " -probe", 180000); foreach (var x in o.Split('\n')) if (x.StartsWith("{")) py = MiniJson.Parse(x) as Dictionary<string, object>; } catch { }
            }
            Func<string, string, bool> ort = (pk, name) => { object d; if (py == null || !py.TryGetValue("ort", out d)) return false; var m = d as Dictionary<string, object>; object v; return m != null && m.TryGetValue(pk, out v) && v is List<object> && ((List<object>)v).Any(x => (x ?? "").ToString().IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0); };
            bool torch = py != null && py.ContainsKey("cuda") && py["cuda"] is bool && (bool)py["cuda"]; string ver = py != null ? MiniJson.Str(py, "torch") : null, hip = py != null ? MiniJson.Str(py, "hip") : null; string rt = AiDenoise.Ready ? "" : "AI runtime not installed";
            ok = Try(Src + "-vf format=nv12,hwupload_cuda,scale_cuda=1280:720,hwdownload,format=nv12 -frames:v 3 -f null -", out why);
            add("cuda", "NVIDIA CUDA", "AI models and picture scaling", ok || torch, ok && torch ? "video filters and PyTorch " + ver : ok ? "video filters; " + (rt.Length > 0 ? rt : "PyTorch runs without CUDA") : torch ? "PyTorch " + ver : best != null && best.Nvidia ? why : "no NVIDIA card");
            Action<Backend, string, bool> inst = (b, k, can) => { if (b.State != 1 && can && AiDenoise.Ready && AppPaths.IsWindows) { b.State = 3; b.Install = k; b.Detail = "can be installed (AI runtime found)"; } };
            { bool t = ort("tensorrt", "Tensorrt") || ort("tensorrt", "NvTensorRT"); var b = add("tensorrt", "NVIDIA TensorRT", "Compiled AI models, RTX cards", t, t ? "ONNX Runtime " + "TensorRT RTX" : rt); inst(b, "tensorrt", best != null && best.Nvidia); }
            add("rocm", "AMD ROCm / HIP", "AI models on AMD (Linux)", !string.IsNullOrEmpty(hip) || ort("auto", "ROCM") || ort("auto", "MIGraphX"), !string.IsNullOrEmpty(hip) ? "PyTorch HIP " + hip : AppPaths.IsWindows ? "Linux only: use DirectML on Windows" : rt);
            { bool t = ort("directml", "Dml") || ort("auto", "Dml"); var b = add("directml", "DirectML", "AI models on every DirectX 12 card", t, t ? "ONNX Runtime DirectML" : AppPaths.IsWindows ? rt : "Windows only"); inst(b, "directml", true); }
            { bool t = ort("openvino", "OpenVINO"); var b = add("openvino", "Intel OpenVINO", "AI models on Intel CPU, GPU, NPU", t, t ? "ONNX Runtime OpenVINO" : rt); inst(b, "openvino", true); }
            ok = Scaling.HasLibplacebo && Try(Scaling.VulkanArgs + Src + "-vf hwupload,libplacebo=1280:720,hwdownload,format=yuv420p -frames:v 3 -f null -", out why); add("vulkan", "Vulkan Compute", "FSR, NIS, Anime4K shaders on every card", ok, ok ? "libplacebo" : "no working Vulkan device");
            { bool t = ort("auto", "Execution"); add("onnx", "ONNX Runtime", "Optimised execution of the models", t, t ? MiniJson.Write(((List<object>)((Dictionary<string, object>)py["ort"])["auto"])[0]).Trim('"') : rt); }
            int nn = Gpus(true).Count(g => g.Nvidia); add("multi", "Multi-GPU", "One task per card (Render Manager)", nn > 1, nn > 1 ? nn + " NVIDIA cards" : nn == 1 ? "one card found" : "no NVIDIA card found");
            string zc = ZeroCopyKind(true); add("zero", "Zero-copy GPU", "Decode, scale and encode without leaving the card", zc != null, zc == "cuda" ? "NVDEC → CUDA → NVENC" : zc == "qsv" ? "Intel Quick Sync" : zc == "d3d11" ? "Direct3D 11 → AMD AMF" : "no complete GPU path on this computer");
            return l;
        }

        // ------------------------------------------------------------------ zero-copy conversions
        static string zeroKind; static bool zeroDone;
        /// "cuda", "qsv", "d3d11" or null: tested once with a real decode → scale → encode on the card.
        public static string ZeroCopyKind(bool again = false)
        {
            if (zeroDone && !again) return zeroKind; zeroDone = true; zeroKind = null; string why, f = Fx.Temp("gpu", ".mp4");
            if (!Try(Src + "-c:v libx264 -preset ultrafast -pix_fmt yuv420p " + Fx.Q(f), out why)) return null;
            foreach (var k in new[] { "cuda", "qsv", "d3d11" }) if (Try(ZeroPre(k) + "-i " + Fx.Q(f) + " " + ZeroPost(k, "h265", 26, 1280, 720, false) + " -f null -", out why)) { zeroKind = k; break; }
            try { File.Delete(f); } catch { } return zeroKind;
        }
        static string ZeroPre(string k) { return k == "cuda" ? "-hwaccel cuda -hwaccel_output_format cuda " : k == "qsv" ? "-hwaccel qsv -hwaccel_output_format qsv " : "-hwaccel d3d11va -hwaccel_output_format d3d11 "; }
        static string ZeroPost(string k, string codec, int q, int w, int h, bool ten)
        {
            string c = codec == "av1" ? "av1" : codec == "h264" ? "h264" : "hevc", tag = c == "hevc" ? " -tag:v hvc1" : ""; bool t10 = ten && c != "h264";
            if (k == "cuda") return "-map 0:v:0 -vf scale_cuda=" + (w > 0 ? "w=" + w + ":h=" + h + ":interp_algo=lanczos:" : "") + "format=" + (t10 ? "p010le" : "nv12") + " -c:v " + c + "_nvenc -preset p6 -tune hq -rc vbr -cq " + q + " -b:v 0 -spatial-aq 1 -temporal-aq 1" + tag;
            if (k == "qsv") return "-map 0:v:0 -vf vpp_qsv=" + (w > 0 ? "w=" + w + ":h=" + h + ":" : "") + "format=" + (t10 ? "p010le" : "nv12") + " -c:v " + c + "_qsv -preset slower -global_quality " + q + tag;
            return "-map 0:v:0 -vf vpp_amf=" + (w > 0 ? "w=" + w + ":h=" + h + ":" : "") + "format=" + (t10 ? "p010" : "nv12") + " -c:v " + c + "_amf -quality quality -rc cqp -qp_i " + q + " -qp_p " + q + tag;
        }
        /// Conversion that never leaves the graphics card; if the card refuses this file, the same conversion with the frames decoded by the processor.
        public static int Convert(Job j, string codec, int q, int w, int h, string outPath, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            string k = ZeroCopyKind(), tail = " -map 0:a? -c:a copy -map_metadata 0 " + (outPath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ? "-movflags +faststart " : ""); if (w > 0 && h <= 0) h = -2; err = null;
            if (k != null)
            {
                log("Zero-copy GPU conversion (" + (k == "cuda" ? "NVDEC → CUDA → NVENC" : k == "qsv" ? "Quick Sync" : "Direct3D 11 → AMF") + ")");
                int c = Fx.Run(ZeroPre(k) + "-i " + Fx.Q(j.Path) + " " + ZeroPost(k, codec, q, w, h, j.Is10Bit) + tail + Fx.Q(outPath), j.Duration, prog, l => { }, cancel, out err); if (c == 0 || cancel()) return c;
                log("This file cannot stay on the graphics card (" + (err ?? "").Split('\n')[0].Trim() + "): decoded by the processor.");
            }
            else log("No complete GPU path: processor conversion.");
            string key = codec == "av1" ? "av1" : codec == "h264" ? "h264" : "h265"; var enc = SmartEncode.Find("nv" + key); if (enc == null || !SmartEncode.Usable(enc)) enc = SmartEncode.Find(key);
            return Fx.Run("-i " + Fx.Q(j.Path) + " -map 0:v:0 " + (w > 0 ? "-vf scale=" + w + ":" + h + ":flags=" + ForgeHq.ScaleFlags + " " : "") + enc.Args(q, 3, Path.GetExtension(outPath).TrimStart('.')) + tail + Fx.Q(outPath), j.Duration, prog, l => { }, cancel, out err);
        }
    }

    // ====================================================================== shared 5.0 look
    /// Rounded card with a title, used by the 5.0 windows.
    public class Card5 : Panel
    {
        public string Title = "", Icon;
        public Card5() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; Padding = new Padding(Theme.S(14), Theme.S(42), Theme.S(14), Theme.S(12)); }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Bg); g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Theme.S(10))) { using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, p); using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p); }
            if (Title.Length == 0) return; int x = Theme.S(14); if (Icon != null) { Icons.Draw(g, Icon, new RectangleF(x, Theme.S(13), Theme.S(17), Theme.S(17)), Theme.Cyan); x += Theme.S(26); }
            using (var f = new Font("Segoe UI Semibold", 10.5f)) TextRenderer.DrawText(g, Title, f, new Point(x, Theme.S(11)), Theme.Text, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }

    /// Row of figures: label above, value below.
    public class Tiles5 : Control
    {
        public List<string[]> Items = new List<string[]>();      // label, value, note
        public Tiles5() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; Height = Theme.S(76); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); if (Items.Count == 0) return; int w = Width / Items.Count;
            using (var f1 = new Font("Segoe UI", 9f)) using (var f2 = new Font("Segoe UI Semibold", 16f)) using (var f3 = new Font("Segoe UI", 8.25f))
                for (int i = 0; i < Items.Count; i++)
                {
                    var r = new Rectangle(i * w + Theme.S(4), 0, w - Theme.S(8), Height); TextRenderer.DrawText(g, Items[i][0], f1, new Rectangle(r.X, Theme.S(4), r.Width, Theme.S(18)), Theme.Muted, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                    TextRenderer.DrawText(g, Items[i][1], f2, new Rectangle(r.X, Theme.S(22), r.Width, Theme.S(32)), Theme.Text, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis); if (Items[i].Length > 2) TextRenderer.DrawText(g, Items[i][2], f3, new Rectangle(r.X, Theme.S(55), r.Width, Theme.S(18)), Theme.Muted, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                }
        }
    }

    /// Base window of the 5.0 studios: header with title, sub-title and buttons; content; status line with progress.
    public class Studio5 : Form
    {
        protected readonly FlowLayoutPanel Actions; protected readonly Panel Body; protected readonly GradientBar Bar; protected readonly Label Status; readonly string sub, icon, head; protected volatile bool Busy, Stop;
        public Studio5(string title, string subtitle, string ic, int w, int h)
        {
            head = title; sub = subtitle; icon = ic; Text = AppInfo.Name + " — " + title; BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f); StartPosition = FormStartPosition.CenterScreen;
            var wa = Screen.PrimaryScreen.WorkingArea; ClientSize = new Size(Math.Min(Theme.S(w), wa.Width - Theme.S(20)), Math.Min(Theme.S(h), wa.Height - Theme.S(50))); MinimumSize = new Size(Theme.S(900), Theme.S(560)); AppIcon.Apply(this); KeyPreview = true;
            var top = new DoublePanel { Dock = DockStyle.Top, Height = Theme.S(66), BackColor = Theme.Side }; top.Paint += Head_;
            Actions = new FlowLayoutPanel { Dock = DockStyle.Right, Width = Theme.S(620), FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Side, Padding = new Padding(Theme.S(10), Theme.S(16), Theme.S(12), 0), WrapContents = false }; top.Controls.Add(Actions);
            var foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(38), BackColor = Theme.Side, Padding = new Padding(Theme.S(16), Theme.S(8), Theme.S(16), Theme.S(8)) };
            Bar = new GradientBar { Dock = DockStyle.Right, Width = Theme.S(360) }; var bw = new Panel { Dock = DockStyle.Right, Width = Theme.S(360), BackColor = Theme.Side, Padding = new Padding(0, Theme.S(7), 0, Theme.S(7)) }; Bar.Dock = DockStyle.Fill; bw.Controls.Add(Bar);
            Status = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft, Text = "Ready.", AutoEllipsis = true }; foot.Controls.Add(Status); foot.Controls.Add(bw);
            Body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(Theme.S(14)) }; Controls.Add(Body); Controls.Add(foot); Controls.Add(top);
        }
        void Head_(object s, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; var r = new RectangleF(Theme.S(16), Theme.S(13), Theme.S(40), Theme.S(40)); using (var p = Theme.Round(r, Theme.S(10))) using (var b = new LinearGradientBrush(r, Theme.Cyan, Theme.Indigo, 45f)) g.FillPath(b, p);
            Icons.Draw(g, icon, new RectangleF(r.X + Theme.S(10), r.Y + Theme.S(10), Theme.S(20), Theme.S(20)), Color.White);
            using (var f = new Font("Segoe UI Semibold", 14f)) using (var f2 = new Font("Segoe UI", 9f)) { TextRenderer.DrawText(g, head, f, new Point(Theme.S(68), Theme.S(9)), Theme.Text, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix); TextRenderer.DrawText(g, sub, f2, new Rectangle(Theme.S(69), Theme.S(38), ((Control)s).Width - Actions.Width - Theme.S(72), Theme.S(20)), Theme.Muted, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis); }
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (Busy) { Stop = true; e.Cancel = true; Say("Stopping… close the window again when it has stopped."); } base.OnFormClosing(e); }
        protected FlatBtn Act(string t, string ic, Action a, bool primary = false) { var b = new FlatBtn(t) { Height = Theme.S(34), Width = TextRenderer.MeasureText(t, Font).Width + Theme.S(ic != null ? 58 : 30), Primary = primary, Icon = ic, Margin = new Padding(Theme.S(6), 0, 0, 0) }; b.Click += (s, e) => a(); Actions.Controls.Add(b); return b; }
        public static FlatBtn MkBtn(Control p, string t, string ic, Action a, bool primary = false) { var b = new FlatBtn(t) { Height = Theme.S(32), Width = TextRenderer.MeasureText(t, new Font("Segoe UI Semibold", 9.5f)).Width + Theme.S(ic != null ? 52 : 26), Primary = primary, Icon = ic, Margin = new Padding(0, 0, Theme.S(6), Theme.S(4)) }; b.Click += (s, e) => a(); p.Controls.Add(b); return b; }
        public static ComboBox MkCombo(Control p, int w, int sel, params string[] items) { var c = new ForgeCombo { BackColor = Theme.Card, ForeColor = Theme.Text, Width = Theme.S(w), Margin = new Padding(0, Theme.S(3), Theme.S(8), 0) }; c.Items.AddRange(items); if (items.Length > 0) c.SelectedIndex = Math.Max(0, Math.Min(items.Length - 1, sel)); if (p != null) p.Controls.Add(c); return c; }
        public static Label MkLabel(string t, bool muted = true) { return new Label { Text = t, AutoSize = true, ForeColor = muted ? Theme.Muted : Theme.Text, Margin = new Padding(0, Theme.S(8), Theme.S(6), 0) }; }
        protected void Say(string s) { UI(() => Status.Text = s); }
        protected void Prog(double p) { UI(() => Bar.Value = p); }
        protected void UI(Action a) { if (IsDisposed) return; if (InvokeRequired) { try { BeginInvoke(a); } catch { } } else a(); }
        protected void Work(Action a, Action done = null)
        {
            if (Busy) return; Busy = true; Stop = false; new Thread(() => { try { a(); } catch (Exception ex) { Say("Error: " + ex.Message); } Busy = false; if (done != null) UI(done); }) { IsBackground = true }.Start();
        }
        /// Dark header and selection for the lists of the studios.
        public static void DarkList(ListView l)
        {
            l.OwnerDraw = true; DarkNative.Header(l); l.DrawColumnHeader += (s, e) => { using (var b = new SolidBrush(Theme.Card)) e.Graphics.FillRectangle(b, e.Bounds); using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, e.Bounds.X, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1); TextRenderer.DrawText(e.Graphics, e.Header.Text, l.Font, new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis); };
            l.DrawItem += (s, e) => { }; l.DrawSubItem += (s, e) => { using (var b = new SolidBrush(e.Item.Selected ? Theme.Selection : l.BackColor)) e.Graphics.FillRectangle(b, e.Bounds); TextRenderer.DrawText(e.Graphics, e.SubItem.Text, l.Font, new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 6, e.Bounds.Height), l.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix); };
            Action fit = () => { if (l.Columns.Count == 0) return; int w = 0; for (int i = 0; i < l.Columns.Count - 1; i++) w += l.Columns[i].Width; int r = l.ClientSize.Width - w - 2; if (r > Theme.S(50)) l.Columns[l.Columns.Count - 1].Width = r; }; l.Resize += (s, e) => fit();
        }
        protected string Pick(string filter) { using (var d = new OpenFileDialog { Filter = filter }) return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null; }
        public const string VideoFilter = "Videos|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m2ts;*.mts;*.ts;*.mxf;*.vob;*.mpg;*.mpeg;*.wmv;*.m4v|All files|*.*";
    }
    public class DoublePanel : Panel { public DoublePanel() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); } }

    /// Forge GPU Engine 2.0 window.
    public class GpuEngineForm : Studio5
    {
        class List_ : Control
        {
            public List<GpuEngine.Backend> L = new List<GpuEngine.Backend>(); public Action<GpuEngine.Backend> Install; int RowH { get { return Math.Max(Theme.S(34), Math.Min(Theme.S(56), L.Count == 0 ? 40 : Height / L.Count)); } }
            public List_() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Panel; Dock = DockStyle.Fill; }
            protected override void OnMouseClick(MouseEventArgs e) { base.OnMouseClick(e); int i = e.Y / RowH; if (i < L.Count && L[i].Install != null && e.X > Width - Theme.S(110) && Install != null) Install(L[i]); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var f = new Font("Segoe UI Semibold", 10f)) using (var f2 = new Font("Segoe UI", 9f))
                    for (int i = 0; i < L.Count; i++)
                    {
                        var b = L[i]; int y = i * RowH, m = y + RowH / 2; if (i > 0) using (var p = new Pen(Theme.Border)) g.DrawLine(p, 0, y, Width, y); var col = b.State == 1 ? Theme.Success : b.State == 3 ? Theme.Accent1 : Color.FromArgb(90, 98, 115);
                        using (var q = new SolidBrush(col)) g.FillEllipse(q, Theme.S(6), m - Theme.S(5), Theme.S(10), Theme.S(10)); int c1 = Theme.S(28), c2 = Theme.S(190), c3 = (int)(Width * 0.6);
                        TextRenderer.DrawText(g, b.Name, f, new Rectangle(c1, y, c2 - c1, RowH), b.State == 2 ? Theme.Muted : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                        TextRenderer.DrawText(g, b.Goal, f2, new Rectangle(c2, y, c3 - c2, RowH), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                        TextRenderer.DrawText(g, b.State == 1 ? (b.Detail.Length > 0 ? b.Detail : "works") : b.Detail.Length > 0 ? b.Detail : "not available", f2, new Rectangle(c3, y, Width - c3 - (b.Install != null ? Theme.S(110) : 0), RowH), col, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                        if (b.Install != null) { var r = new RectangleF(Width - Theme.S(96), m - Theme.S(13), Theme.S(90), Theme.S(26)); using (var p = Theme.Round(r, Theme.S(6))) using (var br = Theme.AccentBrush(r)) g.FillPath(br, p); TextRenderer.DrawText(g, "Install", f2, Rectangle.Round(r), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); }
                    }
            }
        }
        readonly List_ list; readonly Tiles5 tiles; readonly ComboBox engine, keep, codec, size; readonly CheckBox all, compile; readonly NumericUpDown q; readonly string file;
        public GpuEngineForm(string f) : base("Forge GPU Engine 2.0", "What your graphics cards can really do, tested on this computer", "chip", 1180, 800)
        {
            file = f; Act("Test again", "refresh", Test, true);
            var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(220), ColumnCount = 2, BackColor = Theme.Bg, Padding = new Padding(0, Theme.S(12), 0, 0) }; bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            var c1 = new Card5 { Title = "AI model engine", Icon = "ai", Dock = DockStyle.Fill, Margin = new Padding(0, 0, Theme.S(6), 0) }; var c2 = new Card5 { Title = "Zero-copy conversion (everything stays on the card)", Icon = "bolt", Dock = DockStyle.Fill, Margin = new Padding(Theme.S(6), 0, 0, 0) };
            var p1 = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Panel }; c1.Controls.Add(p1); p1.Controls.Add(MkLabel("Engine")); engine = MkCombo(p1, 270, Array.IndexOf(GpuEngine.Engines, MainForm.Setting("gpu_engine", "auto")), GpuEngine.EngineNames); p1.SetFlowBreak(engine, true);
            p1.Controls.Add(MkLabel("Video memory left to the other programs")); keep = MkCombo(p1, 90, Array.IndexOf(Keeps, MainForm.Setting("gpu_keep", "0.6")), "0 GB", "0.6 GB", "1 GB", "2 GB", "3 GB"); p1.SetFlowBreak(keep, true);
            all = new ForgeCheck { Text = "Use this engine for the PyTorch upscalers too (converted once to ONNX)", AutoSize = true, ForeColor = Theme.Text, Checked = MainForm.Setting("gpu_all", "1") == "1" }; compile = new ForgeCheck { Text = "Compile the compatible models (NVIDIA, slower start, faster frames)", AutoSize = true, ForeColor = Theme.Text, Checked = MainForm.Setting("gpu_compile", "0") == "1" }; p1.Controls.Add(all); p1.SetFlowBreak(all, true); p1.Controls.Add(compile);
            EventHandler sv = (s, e) => { MainForm.SetSetting("gpu_engine", GpuEngine.Engines[engine.SelectedIndex]); MainForm.SetSetting("gpu_keep", Keeps[keep.SelectedIndex]); MainForm.SetSetting("gpu_all", all.Checked ? "1" : "0"); MainForm.SetSetting("gpu_compile", compile.Checked ? "1" : "0"); GpuEngine.Apply(); Say("Saved: the next AI task uses these settings."); }; engine.SelectedIndexChanged += sv; keep.SelectedIndexChanged += sv; all.CheckedChanged += sv; compile.CheckedChanged += sv;
            var p2 = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Panel }; c2.Controls.Add(p2); p2.Controls.Add(MkLabel("Codec")); codec = MkCombo(p2, 100, 0, "HEVC", "AV1", "H.264"); p2.Controls.Add(MkLabel("Size")); size = MkCombo(p2, 120, 0, "Original", "3840 wide", "2560 wide", "1920 wide", "1280 wide"); p2.Controls.Add(MkLabel("Quality")); q = new ForgeNum { Minimum = 10, Maximum = 45, Value = 24, Width = Theme.S(56), Margin = new Padding(0, Theme.S(3), 0, 0) }; p2.Controls.Add(q); p2.SetFlowBreak(q, true);
            var bz = MkBtn(p2, "Convert a video…", "play", Zero, true); p2.SetFlowBreak(bz, true); p2.Controls.Add(new Label { Text = "NVDEC / Quick Sync / Direct3D decode, scale and encode in video memory: no copy through the main memory. If the card refuses a file, the processor decodes it.", ForeColor = Theme.Muted, AutoSize = true, MaximumSize = new Size(Theme.S(500), 0) });
            bottom.Controls.Add(c1, 0, 0); bottom.Controls.Add(c2, 1, 0);
            var ct = new Card5 { Dock = DockStyle.Top, Height = Theme.S(100), Padding = new Padding(Theme.S(14), Theme.S(12), Theme.S(14), Theme.S(8)) }; tiles = new Tiles5 { Dock = DockStyle.Fill }; ct.Controls.Add(tiles);
            var cl = new Card5 { Title = "Technologies", Icon = "cube", Dock = DockStyle.Fill }; list = new List_(); cl.Controls.Add(list); list.Install = b => { try { GpuEngine.Install(b.Install); Say("Installation started in its own window. Click Test again when it is finished."); } catch (Exception ex) { Say(ex.Message); } };
            Body.Controls.Add(cl); Body.Controls.Add(new Panel { Dock = DockStyle.Top, Height = Theme.S(12), BackColor = Theme.Bg }); Body.Controls.Add(ct); Body.Controls.Add(bottom); Shown += (s, e) => Test();
        }
        static readonly string[] Keeps = { "0", "0.6", "1", "2", "3" };
        void Test()
        {
            Say("Testing the graphics cards…"); Work(() =>
            {
                var g = GpuEngine.Gpus(true); UI(() => { tiles.Items = g.Count == 0 ? new List<string[]> { new[] { "Graphics card", "none detected", "the processor does the work" } } : g.Take(4).Select(x => new[] { x.Vendor + (x.Util >= 0 ? " · " + x.Util.ToString("0") + " % load" + (x.Temp > 0 ? " · " + x.Temp.ToString("0") + " °C" : "") : ""), x.Name.Replace("NVIDIA GeForce ", "").Replace("NVIDIA ", ""), x.TotalGb > 0 ? x.FreeGb.ToString("0.0") + " GB free of " + x.TotalGb.ToString("0.0") + " GB" : "" }).ToList(); tiles.Items.Add(new[] { "Processor", Environment.ProcessorCount + " threads", "used by Restoration Studio 3.0" }); tiles.Invalidate(); });
                var l = GpuEngine.Probe(Say); UI(() => { list.L = l; list.Invalidate(); }); Say(l.Count(b => b.State == 1) + " of " + l.Count + " technologies work on this computer.");
            });
        }
        void Zero()
        {
            string f = Pick(VideoFilter); if (f == null) return; string cd = new[] { "h265", "av1", "h264" }[codec.SelectedIndex]; int w = new[] { 0, 3840, 2560, 1920, 1280 }[size.SelectedIndex], qq = (int)q.Value;
            Work(() => { var j = Fx.Info(f); string o = Fx.OutPath(f, "GPU", ".mp4"), err; var sw = Stopwatch.StartNew(); int c = GpuEngine.Convert(j, cd, qq, w, 0, o, Prog, Say, () => Stop, out err); Say(c == 0 ? "Written: " + o + "  (" + sw.Elapsed.TotalSeconds.ToString("0.0") + " s, " + (j.Duration / sw.Elapsed.TotalSeconds).ToString("0.0") + "× real time)" : "Failed: " + err); });
        }
    }
}
