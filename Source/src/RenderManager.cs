using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 5.0 — Forge Render Manager: the list of the renders of every studio.
    public class RenderManagerForm : Studio5
    {
        class List_ : Control
        {
            public RenderTask Sel; int top; public event Action Picked; int RowH { get { return Theme.S(74); } } readonly VScrollBar bar;
            public List_() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true); BackColor = Theme.Panel; Dock = DockStyle.Fill; bar = new VScrollBar { Dock = DockStyle.Right, Visible = false }; bar.ValueChanged += (s, e) => { top = bar.Value; Invalidate(); }; Controls.Add(bar); AllowDrop = true; }
            public static List<RenderTask> Items() { lock (RenderQueue.Tasks) return RenderQueue.Tasks.ToList(); }
            protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if (bar.Visible) bar.Value = Math.Max(0, Math.Min(bar.Maximum - bar.LargeChange + 1, bar.Value - e.Delta / 2)); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); var l = Items(); int i = (e.Y + top) / RowH; Sel = i >= 0 && i < l.Count ? l[i] : null; Invalidate(); if (Picked != null) Picked(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias; var l = Items(); int all = l.Count * RowH; bool vis = all > Height; if (bar.Visible != vis) { bar.Visible = vis; if (!vis) top = 0; } if (vis) { bar.Maximum = all; bar.LargeChange = Math.Max(1, Height); } int W = Width - (vis ? bar.Width : 0) - Theme.S(4);
                using (var f = new Font("Segoe UI Semibold", 11f)) using (var f2 = new Font("Segoe UI", 9f)) using (var f3 = new Font("Segoe UI Semibold", 10f))
                {
                    if (l.Count == 0) { TextRenderer.DrawText(g, "No render yet.\n\nRestoration Studio 3.0, AutoPilot 3.0, Smart Encode 2.0, Cinema Studio and Forge Studio send their renders here. You can also drop videos on this window.", f2, new Rectangle(Theme.S(40), 0, W - Theme.S(80), Height), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak); return; }
                    for (int i = 0; i < l.Count; i++)
                    {
                        var t = l[i]; int y = i * RowH - top; if (y > Height || y + RowH < 0) continue; if (t == Sel) using (var p = Theme.Round(new RectangleF(1, y + 2, W - 2, RowH - 4), Theme.S(8))) using (var b = new SolidBrush(Theme.CardHover)) g.FillPath(b, p); int x = Theme.S(12), r = W - Theme.S(12);
                        TextRenderer.DrawText(g, Path.GetFileName(t.Input), f, new Rectangle(x, y + Theme.S(8), r - x - Theme.S(230), Theme.S(22)), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix); string sub = t.Describe() + (t.Priority == 2 ? "  ·  high priority" : t.Priority == 0 ? "  ·  low priority" : "") + (t.Gpu >= 0 && t.State == "running" ? "  ·  GPU " + t.Gpu : "") + (t.State == "failed" ? "  —  " + t.Error : t.Info.Length > 0 && t.State != "done" ? "  —  " + t.Info : ""); TextRenderer.DrawText(g, sub, f2, new Rectangle(x, y + Theme.S(31), r - x, Theme.S(18)), t.State == "failed" ? Theme.Error : Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                        string st; Color c = Theme.Text; switch (t.State) { case "running": double el = (DateTime.Now - t.Started).TotalSeconds, left = t.Progress > 0.02 ? el / t.Progress - el : -1; st = (t.Progress * 100).ToString("0") + "%" + (left > 0 ? "   " + AutoPilot3.Time(left) + " left" : ""); break; case "paused": st = "Paused  " + (t.Progress * 100).ToString("0") + "%"; c = Theme.Accent1; break; case "done": st = "Finished"; c = Theme.Success; break; case "failed": st = "Failed"; c = Theme.Error; break; case "stopped": st = "Stopped"; c = Theme.Muted; break; default: st = "Waiting"; c = Theme.Muted; break; }
                        TextRenderer.DrawText(g, st, f3, new Rectangle(r - Theme.S(220), y + Theme.S(8), Theme.S(220), Theme.S(22)), c, TextFormatFlags.Right | TextFormatFlags.NoPadding); var tr = new RectangleF(x, y + Theme.S(56), r - x, Theme.S(6)); using (var p = Theme.Round(tr, tr.Height / 2)) using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p); double v = t.State == "done" ? 1 : t.Progress; if (v > 0 && t.State != "waiting") { var fr = new RectangleF(tr.X, tr.Y, (float)Math.Max(tr.Height, tr.Width * v), tr.Height); using (var p = Theme.Round(fr, tr.Height / 2)) using (var b = new SolidBrush(t.State == "done" ? Theme.Success : t.State == "failed" ? Theme.Error : t.State == "paused" ? Theme.Accent1 : t.State == "stopped" ? Theme.Muted : Theme.Cyan)) g.FillPath(b, p); }
                    }
                }
            }
        }
        static RenderManagerForm open;
        public static void Open(IWin32Window w) { if (open == null || open.IsDisposed) { open = new RenderManagerForm(); open.Show(); } else { if (open.WindowState == FormWindowState.Minimized) open.WindowState = FormWindowState.Normal; open.Activate(); } }
        readonly List_ list; readonly Tiles5 tiles; readonly FlatBtn bGo, bPause; readonly System.Windows.Forms.Timer tick; readonly ComboBox par, from, to; readonly CheckBox night, nodes; readonly Action ch; volatile bool dirty = true;
        /// Forge Studio alone: the program stays until the renders are finished or the Render Manager is closed.
        public static void WaitAll() { if (!RenderQueue.Running) return; var f = new RenderManagerForm(); Action ch = () => { if (!RenderQueue.Running) try { f.BeginInvoke((Action)f.Close); } catch { } }; RenderQueue.Changed += ch; Application.Run(f); RenderQueue.Shutdown(); }
        public RenderManagerForm() : base("Forge Render Manager", "All the renders: pause, resume, order, night", "stack", 1080, 800)
        {
            RenderQueue.Load(); HwMonitor.Start(); bGo = Act("Start", "play", () => { if (RenderQueue.Running) RenderQueue.Hold(); else RenderQueue.Start(); }, true); bGo.Width = Theme.S(150); Act("Add videos…", "plus", Add);
            var opt = new Card5 { Dock = DockStyle.Bottom, Height = Theme.S(94), Title = "", Padding = new Padding(Theme.S(14), Theme.S(8), Theme.S(14), Theme.S(4)) }; var fl = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Panel }; opt.Controls.Add(fl); fl.Controls.Add(MkLabel("At the same time")); par = MkCombo(fl, 60, RenderQueue.Parallel - 1, "1", "2", "3", "4"); night = new ForgeCheck { Text = "Only at night, from", AutoSize = true, Checked = RenderQueue.Night, Margin = new Padding(Theme.S(18), Theme.S(7), Theme.S(4), 0) }; fl.Controls.Add(night); var hrs = Enumerable.Range(0, 24).Select(h => h.ToString("00") + ":00").ToArray(); from = MkCombo(fl, 74, RenderQueue.NightFrom, hrs); fl.Controls.Add(MkLabel("to")); to = MkCombo(fl, 74, RenderQueue.NightTo, hrs); fl.SetFlowBreak(to, true);
            nodes = new ForgeCheck { Text = "Share the renders with the other computers of the network", AutoSize = true, Checked = RenderQueue.UseNodes, Margin = new Padding(0, Theme.S(8), Theme.S(8), 0) }; fl.Controls.Add(nodes); MkBtn(fl, "Computers…", null, () => new DistributedForm(null).Show()); MkBtn(fl, "This computer as a node…", null, () => new ServerForm(null, true).Show());
            EventHandler sv = (s, e) => { RenderQueue.Parallel = par.SelectedIndex + 1; RenderQueue.Night = night.Checked; RenderQueue.NightFrom = from.SelectedIndex; RenderQueue.NightTo = to.SelectedIndex; RenderQueue.UseNodes = nodes.Checked; RenderQueue.Save(); if (nodes.Checked && RenderQueue.Nodes().Count == 0) Say("Add the other computers first (Computers…): address:port and key of each node."); }; par.SelectedIndexChanged += sv; night.CheckedChanged += sv; from.SelectedIndexChanged += sv; to.SelectedIndexChanged += sv; nodes.CheckedChanged += sv;
            var ct = new Card5 { Dock = DockStyle.Bottom, Height = Theme.S(100), Padding = new Padding(Theme.S(14), Theme.S(12), Theme.S(14), Theme.S(8)) }; tiles = new Tiles5 { Dock = DockStyle.Fill }; ct.Controls.Add(tiles); var cl = new Card5 { Title = "Renders", Icon = "stack", Dock = DockStyle.Fill }; var tb = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(40), BackColor = Theme.Panel, Padding = new Padding(0, Theme.S(5), 0, 0) }; list = new List_(); Action<string, string, Action<RenderTask>> b = (t, i, a) => MkBtn(tb, t, i, () => { if (list.Sel != null) a(list.Sel); });
            bPause = MkBtn(tb, "Pause", "pause", () => { if (list.Sel != null && (list.Sel.State == "running" || list.Sel.State == "paused")) RenderQueue.Pause(list.Sel, list.Sel.State == "running"); }); b("Stop", "x", RenderQueue.Cancel); b("Again", "refresh", RenderQueue.Retry); b("▲", null, t => RenderQueue.Move(t, -1)); b("▼", null, t => RenderQueue.Move(t, 1)); b("Priority", "bolt", t => { t.Priority = (t.Priority + 1) % 3; RenderQueue.Save(); list.Invalidate(); }); b("Remove", "trash", t => { RenderQueue.Remove(t); list.Sel = null; }); b("Show the file", "folder", t => { try { string p = Path.GetFullPath(t.Output); if (AppPaths.IsWindows) System.Diagnostics.Process.Start("explorer.exe", File.Exists(p) || Directory.Exists(p) ? "/select,\"" + p + "\"" : "\"" + Path.GetDirectoryName(p) + "\""); } catch { } }); b("Log", "log", t => { string s; lock (t) s = t.LogText; new LogForm(Path.GetFileName(t.Input), s.Length > 0 ? s : t.Error).Show(this); }); cl.Controls.Add(list); cl.Controls.Add(tb); list.BringToFront(); list.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; }; list.DragDrop += (s, e) => AddFiles((string[])e.Data.GetData(DataFormats.FileDrop));
            Body.Controls.Add(cl); Body.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = Theme.S(10), BackColor = Theme.Bg }); Body.Controls.Add(ct); Body.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = Theme.S(10), BackColor = Theme.Bg }); Body.Controls.Add(opt); ch = () => dirty = true; RenderQueue.Changed += ch; int n = 0; tick = new System.Windows.Forms.Timer { Interval = 300 }; tick.Tick += (s, e) => { if (dirty || ++n % 5 == 0) { dirty = false; Upd(); } }; tick.Start(); FormClosed += (s, e) => { tick.Stop(); RenderQueue.Changed -= ch; }; Upd(); if (RenderQueue.Interrupted > 0) Say(RenderQueue.Interrupted + " render(s) interrupted by a crash or a restart: press Start to continue.");
        }
        class LogForm : ToolWindow { public LogForm(string t, string s) : base("Log — " + t, 860, 520) { LogBox.Dock = DockStyle.Fill; LogBox.Text = s; } }
        void Upd()
        {
            var l = List_.Items(); int run = l.Count(t => t.State == "running"), wait = l.Count(t => t.State == "waiting"); bGo.Text = RenderQueue.Running ? "Hold the queue" : "Start"; bGo.Icon = RenderQueue.Running ? "pause" : "play"; bPause.Text = list.Sel != null && list.Sel.State == "paused" ? "Resume" : "Pause"; var fr = l.Where(t => t.State == "running" || t.State == "done").ToList(); Bar.Value = l.Count == 0 ? 0 : (l.Sum(t => t.State == "done" ? 1 : t.State == "running" || t.State == "paused" ? t.Progress : 0)) / l.Count;
            if (RenderQueue.Interrupted == 0 || run > 0) Status.Text = run > 0 ? run + " running, " + wait + " waiting" : wait > 0 ? !RenderQueue.Running ? wait + " waiting — press Start" : RenderQueue.InWindow(DateTime.Now) ? wait + " waiting" : wait + " waiting for " + RenderQueue.NightFrom.ToString("00") + ":00" : l.Count(t => t.State == "done") + " finished"; bool nv = HwMonitor.Gpu >= 0;
            tiles.Items = new List<string[]> { new[] { "GPU", nv ? HwMonitor.Gpu.ToString("0") + " %" : "—", HwMonitor.GpuName }, new[] { "VRAM", HwMonitor.VramUsedGb >= 0 ? HwMonitor.VramUsedGb.ToString("0.0") + " GB" : "—", HwMonitor.VramTotalGb > 0 ? "of " + HwMonitor.VramTotalGb.ToString("0.0") + " GB" : "" }, new[] { "Temperature", HwMonitor.GpuTemp > 0 ? HwMonitor.GpuTemp.ToString("0") + " °C" : "—", HwMonitor.GpuPower > 0 ? HwMonitor.GpuPower.ToString("0") + " W" : "" }, new[] { "Processor", HwMonitor.Cpu >= 0 ? HwMonitor.Cpu.ToString("0") + " %" : "—", Environment.ProcessorCount + " threads" }, new[] { "Memory", HwMonitor.RamUsedGb >= 0 ? HwMonitor.RamUsedGb.ToString("0.0") + " GB" : "—", HwMonitor.RamTotalGb > 0 ? "of " + HwMonitor.RamTotalGb.ToString("0") + " GB" : "" } }; tiles.Invalidate(); list.Invalidate();
        }
        void Add() { using (var d = new OpenFileDialog { Multiselect = true, Filter = VideoFilter }) if (d.ShowDialog(this) == DialogResult.OK) AddFiles(d.FileNames); }
        void AddFiles(string[] f) { using (var a = new AddForm(f.Where(File.Exists).ToArray())) a.ShowDialog(this); }

        /// What to do with dropped videos.
        class AddForm : Form
        {
            public AddForm(string[] files)
            {
                Text = AppInfo.Name + " — New renders"; BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f); FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(520), Theme.S(250)); MaximizeBox = MinimizeBox = false; AppIcon.Apply(this); var fl = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(16)), BackColor = Theme.Bg }; Controls.Add(fl); Func<string, ComboBox, ComboBox> row = (t, c) => { var l = MkLabel(t); l.AutoSize = false; l.Width = Theme.S(110); fl.Controls.Add(l); fl.Controls.Add(c); fl.SetFlowBreak(c, true); return c; }; fl.Controls.Add(MkLabel(files.Length + " video(s)", false)); fl.SetFlowBreak(fl.Controls[0], true); var ready = AiRun.Ready.ToList();
                var what = row("Render", MkCombo(null, 340, 0, new[] { "AutoPilot 3.0 (automatic)", "Smart Encode 2.0", "Zero-copy GPU conversion", "Audio restoration" }.Concat(Restoration3.PresetNames.Take(6).Select(x => "Restoration 3.0: " + x)).Concat(ready.Select(m => "Upscale: " + m.Name)).ToArray())); var size = row("Size", MkCombo(null, 340, 0, "Original", "1080p", "1440p", "4K UHD")); var cod = row("Codec", MkCombo(null, 340, 0, Enc5.Names)); var bt = new FlowLayoutPanel { Width = Theme.S(480), Height = Theme.S(44), Margin = new Padding(0, Theme.S(14), 0, 0), FlowDirection = FlowDirection.RightToLeft }; fl.Controls.Add(bt);
                MkBtn(bt, "Add", "plus", () =>
                {
                    int w = new[] { 0, 1920, 2560, 3840 }[size.SelectedIndex], h = new[] { 0, 1080, 1440, 2160 }[size.SelectedIndex], i = what.SelectedIndex; string ck = Enc5.Keys[cod.SelectedIndex], ext = Enc5.Ext(ck);
                    foreach (var f in files)
                    {
                        var t = new RenderTask { Input = f }; string tag;
                        if (i == 0) { t.Kind = "autopilot3"; t.P = new Ap3Options { BoxW = w, BoxH = h, Codec = ck }.Write(); tag = "AutoPilot 3.0"; } else if (i == 1) { t.Kind = "smart2"; t.P = new Se2Goal { BoxH = h }.Write(); tag = "Smart 2.0"; ext = ".mp4"; } else if (i == 2) { t.Kind = "gpu"; t.P = new Dictionary<string, object> { { "codec", ck.Contains("264") ? "h264" : ck.Contains("av1") ? "av1" : "h265" }, { "w", w } }; tag = "GPU"; ext = ".mp4"; } else if (i == 3) { t.Kind = "audio"; tag = "audio restored"; ext = Path.GetExtension(f).ToLowerInvariant() == ".mp4" ? ".mp4" : ".mkv"; }
                        else if (i < 10) { var s = Restoration3.Preset(i - 4); if (w > 0) { s.BoxW = w; s.BoxH = h; } s.Codec = ck; s.Model = "auto"; t.Kind = "restore3"; t.P["r3"] = s.Write(); tag = "restored"; } else { var m = ready[i - 10]; t.Kind = "model"; t.P = new Dictionary<string, object> { { "model", m.Key }, { "w", w > 0 ? w : 3840 }, { "h", h > 0 ? h : 2160 }, { "codec", ck } }; tag = m.Name; } string nm = tag; foreach (char c in Path.GetInvalidFileNameChars()) nm = nm.Replace(c, '-'); t.Output = Unique(f, nm, ext); RenderQueue.Add(t, false);
                    }
                    DialogResult = DialogResult.OK;
                }, true); MkBtn(bt, "Cancel", null, () => DialogResult = DialogResult.Cancel);
            }
            protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        }
        public static string Unique(string f, string tag, string ext) { string o = Fx.OutPath(f, tag, ext); int n = 2; string b = Path.Combine(Path.GetDirectoryName(o), Path.GetFileNameWithoutExtension(o)); lock (RenderQueue.Tasks) while (RenderQueue.Tasks.Any(t => string.Equals(t.Output, o, StringComparison.OrdinalIgnoreCase)) || File.Exists(o)) o = b + " " + n++ + ext; return o; }
    }
}
