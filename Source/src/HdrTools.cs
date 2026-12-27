using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.1 HDR10+ and Dolby Vision tools on an HEVC video: dovi_tool (bundled, MIT) and hdr10plus_tool (MIT, AI Models).
    /// The HEVC stream is copied out of the file, processed, then muxed back with the other tracks into a new MKV.
    public class HdrToolsForm : Form
    {
        readonly TextBox tb, logBox;
        readonly PictureBox plot;
        readonly Panel buttons;
        volatile bool busy, cancel;

        public HdrToolsForm(string file)
        {
            Text = AppInfo.Name + " — HDR10+ / Dolby Vision tools";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(980), Theme.S(700));
            AppIcon.Apply(this);
            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(52), ColumnCount = 3, Padding = new Padding(Theme.S(14), Theme.S(10), Theme.S(14), Theme.S(6)), BackColor = Theme.Bg };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(80))); top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(50)));
            tb = new TextBox { Dock = DockStyle.Fill, Text = file ?? "", BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            var bB = new FlatBtn("…") { Dock = DockStyle.Fill };
            bB.Click += (s, e) => { using (var d = new OpenFileDialog { Filter = "HEVC videos (*.mkv;*.mp4;*.mov;*.ts;*.m2ts;*.hevc;*.h265)|*.mkv;*.mp4;*.mov;*.ts;*.m2ts;*.hevc;*.h265|All files|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) tb.Text = d.FileName; };
            top.Controls.Add(new Label { Text = "Video", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted }, 0, 0);
            top.Controls.Add(tb, 1, 0); top.Controls.Add(bB, 2, 0);
            buttons = new Panel { Dock = DockStyle.Left, Width = Theme.S(300), BackColor = Theme.Panel, Padding = new Padding(Theme.S(12)), AutoScroll = true };
            Action<string> head = t => { var l = new Label { Text = t, Dock = DockStyle.Top, Height = Theme.S(30), Font = new Font("Segoe UI Semibold", 10.5f), ForeColor = Theme.Cyan, TextAlign = ContentAlignment.BottomLeft }; buttons.Controls.Add(l); l.BringToFront(); };
            Action<string, Action<string>> btn = (t, a) => { var b = new FlatBtn(t) { Dock = DockStyle.Top, Height = Theme.S(34), Margin = new Padding(0, 0, 0, Theme.S(4)) }; b.Click += (s, e) => Run(t, a); buttons.Controls.Add(b); b.BringToFront(); var g = new Panel { Dock = DockStyle.Top, Height = Theme.S(5), BackColor = Theme.Panel }; buttons.Controls.Add(g); g.BringToFront(); };
            head("Dolby Vision (dovi_tool)");
            btn("Analyse the RPU (summary + plot)", DvInfo);
            btn("Extract the RPU (.bin)", DvExtract);
            btn("Convert profile 7 → 8.1", f => DvRewrite(f, "-m 2 convert --discard", "DV 8.1"));
            btn("Inject an RPU (.bin)…", DvInject);
            btn("Remove Dolby Vision", f => DvRewrite(f, "remove", "no DV"));
            head("HDR10+ (hdr10plus_tool)");
            btn("Analyse HDR10+ (summary + plot)", HpInfo);
            btn("Extract the metadata (.json)", HpExtract);
            btn("Inject metadata (.json)…", HpInject);
            btn("Remove HDR10+", HpRemove);
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(12)), BackColor = Theme.Bg };
            plot = new PictureBox { Dock = DockStyle.Top, Height = Theme.S(300), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
            logBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            right.Controls.Add(logBox); right.Controls.Add(plot);
            var foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(54), BackColor = Theme.Side, Padding = new Padding(Theme.S(12), Theme.S(10), Theme.S(12), Theme.S(10)) };
            var bClose = new FlatBtn("Close") { Dock = DockStyle.Right, Width = Theme.S(110) };
            bClose.Click += (s, e) => { if (busy) { cancel = true; Log("Cancelling…"); } else Close(); };
            foot.Controls.Add(bClose);
            Controls.Add(right); Controls.Add(buttons); Controls.Add(foot); Controls.Add(top);
            Log("dovi_tool: " + (Hdr.DoviTool ?? "not found (re-extract the archive)") + "\r\nhdr10plus_tool: " + (ColorTools.Hdr10Plus ?? "not installed (AI Models > HDR10+ tool)"));
            Log("New files are written next to the video; the original is never changed.");
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        void Log(string s)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke((Action)(() => Log(s))); } catch { } return; }
            if (logBox.TextLength > 80000) logBox.Text = logBox.Text.Substring(40000);
            logBox.AppendText(s + Environment.NewLine);
        }

        void Run(string title, Action<string> a)
        {
            if (busy) return;
            string f = tb.Text.Trim();
            if (!File.Exists(f)) { Log("Choose a video first."); return; }
            busy = true; cancel = false; buttons.Enabled = false;
            Log("— " + title);
            new Thread(() =>
            {
                try { a(f); } catch (Exception ex) { Log("Error: " + ex.Message); }
                try { BeginInvoke((Action)(() => { busy = false; buttons.Enabled = true; })); } catch { }
            }) { IsBackground = true }.Start();
        }

        static string Q(string x) { return Installers.QuoteArg(x); }
        static string Tmp(string ext) { string d = Path.Combine(Path.GetTempPath(), "FFmpegForge", "hdrtools"); Directory.CreateDirectory(d); return Path.Combine(d, Guid.NewGuid().ToString("N").Substring(0, 8) + ext); }

        int Exec(string exe, string args)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = new Process { StartInfo = psi })
            {
                DataReceivedEventHandler h = (o, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Log("  " + e.Data.TrimEnd()); };
                p.OutputDataReceived += h; p.ErrorDataReceived += h;
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                while (!p.WaitForExit(300)) if (cancel) { try { p.Kill(); } catch { } return -3; }
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        /// The HEVC stream as an Annex B elementary stream (temp file).
        string Hevc(string f)
        {
            string ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext == ".hevc" || ext == ".h265") return f;
            string o = Tmp(".hevc");
            Log("Copying the HEVC stream out of the file…");
            if (Exec(Runner.FFmpeg, "-hide_banner -nostdin -y -loglevel error -i " + Q(f) + " -map 0:v:0 -c:v copy -bsf:v hevc_mp4toannexb -f hevc " + Q(o)) != 0 || !File.Exists(o)) { Log("The video stream could not be copied (is it HEVC / H.265?)."); return null; }
            return o;
        }

        string Out(string f, string tag, string ext)
        {
            string d = Path.GetDirectoryName(f), n = Path.GetFileNameWithoutExtension(f) + " (" + tag + ")";
            string p = Path.Combine(d, n + ext);
            for (int i = 2; File.Exists(p); i++) p = Path.Combine(d, n + " " + i + ext);
            return p;
        }

        /// New HEVC stream + every other track of the original → MKV next to the video.
        void Remux(string orig, string hevc, string tag)
        {
            var j = new Job { Path = orig }; Runner.Probe(j);
            string rate = j.FpsNum > 0 && j.FpsDen > 0 ? j.FpsNum + "/" + j.FpsDen : "25";
            string o = Out(orig, tag, ".mkv");
            Log("Muxing " + Path.GetFileName(o) + "…");
            bool raw = Path.GetExtension(orig).ToLowerInvariant() == ".hevc" || Path.GetExtension(orig).ToLowerInvariant() == ".h265";
            string args = "-hide_banner -nostdin -y -loglevel error -r " + rate + " -i " + Q(hevc) + (raw ? "" : " -i " + Q(orig) + " -map 0:v:0 -map 1 -map -1:v -map_metadata 1 -map_chapters 1") + " -c copy " + Q(o);
            Log(Exec(Runner.FFmpeg, args) == 0 && File.Exists(o) ? "Written: " + o : "Muxing failed.");
        }

        void ShowPlot(string png)
        {
            if (png == null || !File.Exists(png)) return;
            try { BeginInvoke((Action)(() => { var old = plot.Image; plot.Image = Image.FromStream(new MemoryStream(File.ReadAllBytes(png))); if (old != null) old.Dispose(); })); } catch { }
        }

        bool Dv() { if (Hdr.DoviTool == null) { Log("dovi_tool.exe was not found next to FFmpegForge.exe."); return false; } return true; }
        bool Hp() { if (ColorTools.Hdr10Plus == null) { Log("hdr10plus_tool is not installed: AI Models > HDR10+ tool."); return false; } return true; }

        string Rpu(string f)
        {
            string h = Hevc(f); if (h == null) return null;
            string rpu = Tmp(".bin");
            Log("Extracting the RPU…");
            int c = Exec(Hdr.DoviTool, "extract-rpu -i " + Q(h) + " -o " + Q(rpu));
            if (h != f) try { File.Delete(h); } catch { }
            if (c != 0 || !File.Exists(rpu) || new FileInfo(rpu).Length == 0) { Log("No Dolby Vision RPU in this video."); return null; }
            return rpu;
        }

        void DvInfo(string f)
        {
            if (!Dv()) return;
            string rpu = Rpu(f); if (rpu == null) return;
            Exec(Hdr.DoviTool, "info -i " + Q(rpu) + " --summary");
            string png = Tmp(".png");
            if (Exec(Hdr.DoviTool, "plot " + Q(rpu) + " -o " + Q(png)) == 0) ShowPlot(png);
        }

        void DvExtract(string f)
        {
            if (!Dv()) return;
            string rpu = Rpu(f); if (rpu == null) return;
            string o = Out(f, "RPU", ".bin"); File.Copy(rpu, o); Log("Written: " + o);
        }

        void DvRewrite(string f, string mode, string tag)
        {
            if (!Dv()) return;
            string h = Hevc(f); if (h == null) return;
            string o = Tmp(".hevc");
            string args = mode.StartsWith("-m") ? mode.Replace("convert", "convert -i " + Q(h) + " -o " + Q(o)) : mode + " -i " + Q(h) + " -o " + Q(o);
            if (Exec(Hdr.DoviTool, args) == 0 && File.Exists(o)) Remux(f, o, tag); else Log("dovi_tool failed.");
            try { if (h != f) File.Delete(h); File.Delete(o); } catch { }
        }

        string Pick(string filter)
        {
            string r = null;
            Invoke((Action)(() => { using (var d = new OpenFileDialog { Filter = filter }) if (d.ShowDialog(this) == DialogResult.OK) r = d.FileName; }));
            return r;
        }

        void DvInject(string f)
        {
            if (!Dv()) return;
            string rpu = Pick("Dolby Vision RPU (*.bin)|*.bin|All files|*.*"); if (rpu == null) return;
            string h = Hevc(f); if (h == null) return;
            string o = Tmp(".hevc");
            if (Exec(Hdr.DoviTool, "inject-rpu -i " + Q(h) + " --rpu-in " + Q(rpu) + " -o " + Q(o)) == 0 && File.Exists(o)) Remux(f, o, "DV"); else Log("dovi_tool failed.");
            try { if (h != f) File.Delete(h); File.Delete(o); } catch { }
        }

        string Meta(string f)
        {
            string h = Hevc(f); if (h == null) return null;
            string j = Tmp(".json");
            Log("Extracting the HDR10+ metadata…");
            int c = Exec(ColorTools.Hdr10Plus, "extract " + Q(h) + " -o " + Q(j));
            if (h != f) try { File.Delete(h); } catch { }
            if (c != 0 || !File.Exists(j)) { Log("No HDR10+ metadata in this video."); return null; }
            return j;
        }

        void HpInfo(string f)
        {
            if (!Hp()) return;
            string j = Meta(f); if (j == null) return;
            string t = File.ReadAllText(j);
            int frames = System.Text.RegularExpressions.Regex.Matches(t, "\"TargetedSystemDisplayMaximumLuminance\"").Count;
            var mx = System.Text.RegularExpressions.Regex.Matches(t, "\"MaxScl\"\\s*:\\s*\\[\\s*(\\d+)\\s*,\\s*(\\d+)\\s*,\\s*(\\d+)").Cast<System.Text.RegularExpressions.Match>()
                     .Select(m => Math.Max(int.Parse(m.Groups[1].Value), Math.Max(int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)))).ToList();
            Log("HDR10+ metadata: " + frames + " frames" + (mx.Count > 0 ? ", MaxSCL up to " + (mx.Max() / 10.0).ToString("0", CultureInfo.InvariantCulture) + " nits, average " + (mx.Average() / 10.0).ToString("0", CultureInfo.InvariantCulture) + " nits" : ""));
            string png = Tmp(".png");
            if (Exec(ColorTools.Hdr10Plus, "plot " + Q(j) + " -o " + Q(png)) == 0) ShowPlot(png);
        }

        void HpExtract(string f)
        {
            if (!Hp()) return;
            string j = Meta(f); if (j == null) return;
            string o = Out(f, "HDR10+", ".json"); File.Copy(j, o); Log("Written: " + o);
        }

        void HpInject(string f)
        {
            if (!Hp()) return;
            string js = Pick("HDR10+ metadata (*.json)|*.json|All files|*.*"); if (js == null) return;
            string h = Hevc(f); if (h == null) return;
            string o = Tmp(".hevc");
            if (Exec(ColorTools.Hdr10Plus, "inject -i " + Q(h) + " -j " + Q(js) + " -o " + Q(o)) == 0 && File.Exists(o)) Remux(f, o, "HDR10+"); else Log("hdr10plus_tool failed.");
            try { if (h != f) File.Delete(h); File.Delete(o); } catch { }
        }

        void HpRemove(string f)
        {
            if (!Hp()) return;
            string h = Hevc(f); if (h == null) return;
            string o = Tmp(".hevc");
            if (Exec(ColorTools.Hdr10Plus, "remove " + Q(h) + " -o " + Q(o)) == 0 && File.Exists(o)) Remux(f, o, "no HDR10+"); else Log("hdr10plus_tool failed.");
            try { if (h != f) File.Delete(h); File.Delete(o); } catch { }
        }
    }
}
