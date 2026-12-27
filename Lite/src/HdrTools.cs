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
    /// 4.1 HDR10+ and Dolby Vision tools on an HEVC video: dovi_tool (bundled, MIT) and hdr10plus_tool (MIT, optional external tool).
    /// Verified MKV removals preserve packet timing; other rewrites are restricted to raw HEVC.
    public class HdrToolsForm : Form
    {
        readonly TextBox tb, logBox;
        readonly PictureBox plot;
        readonly Panel buttons;
        volatile bool busy, cancel;
        string operationDir;

        public HdrToolsForm(string file)
        {
            Text = "FFmpeg Forge Lite" + " — HDR10+ / Dolby Vision tools";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(980), Theme.S(700));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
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
            btn("Remove Dolby Vision", f => {
                if(Path.GetExtension(f).Equals(".mkv",StringComparison.OrdinalIgnoreCase)){
                    string output=Out(f,"HDR10 base layer",".mkv");
                    VerifiedMkv.RemoveDolbyVision81(f,output,Log,()=>cancel);
                    Log("Verified: "+output);
                }else DvRewrite(f,"remove","no DV");
            });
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
            Log("dovi_tool: " + (Hdr.DoviTool ?? "not found (re-extract the archive)") + "\r\nhdr10plus_tool: " + (ColorTools.Hdr10Plus ?? "not installed (optional hdr10plus_tool.exe)"));
            Log("New files are written next to the video; the original is never changed. MKV Dolby Vision 8.1 and HDR10+ SEI removal use verified packet-preserving stream copy, retaining unrelated SEI messages. Unsupported or malformed layouts are refused. Other rewrites require raw HEVC; containers support analysis and extraction.");
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this); }

        protected override void OnFormClosing(FormClosingEventArgs e) { if (busy) { cancel = true; e.Cancel = true; return; } base.OnFormClosing(e); }
        protected override void OnFormClosed(FormClosedEventArgs e) { if (plot.Image != null) { plot.Image.Dispose(); plot.Image = null; } base.OnFormClosed(e); }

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
            if (File.Exists(f)) f = Path.GetFullPath(f);
            if (!File.Exists(f)) { Log("Choose a video first."); return; }
            operationDir = Path.Combine(CacheStore.TempDir("hdrtools"), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(operationDir);
            busy = true; cancel = false; buttons.Enabled = false;
            if (plot.Image != null) { plot.Image.Dispose(); plot.Image = null; }
            Log("— " + title);
            new Thread(() =>
            {
                try { a(f); } catch (OperationCanceledException) { Log("Cancelled; no incomplete output kept."); } catch (Exception ex) { Log("Error: " + ex.Message); }
                finally { try { Directory.Delete(operationDir, true); } catch { } }
                try { BeginInvoke((Action)(() => { busy = false; buttons.Enabled = true; })); } catch { }
            }) { IsBackground = true }.Start();
        }

        static string Q(string x)
        {
            var sb = new StringBuilder("\""); int bs = 0;
            foreach (char c in x ?? "")
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"') { sb.Append('\\', bs * 2 + 1); sb.Append(c); bs = 0; continue; }
                sb.Append('\\', bs); bs = 0; sb.Append(c);
            }
            sb.Append('\\', bs * 2); sb.Append('"'); return sb.ToString();
        }
        string Tmp(string ext) { return Path.Combine(operationDir, Guid.NewGuid().ToString("N") + ext); }

        int Exec(string exe, string args)
        {
            CheckCancel();
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = new Process { StartInfo = psi })
            {
                DataReceivedEventHandler h = (o, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Log("  " + e.Data.TrimEnd()); };
                p.OutputDataReceived += h; p.ErrorDataReceived += h;
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                while (!p.WaitForExit(300)) if (cancel) { try { p.Kill(); } catch { } p.WaitForExit(5000); throw new OperationCanceledException(); }
                p.WaitForExit();
                CheckCancel();
                return p.ExitCode;
            }
        }

        void CheckCancel() { if (cancel) throw new OperationCanceledException(); }
        void RequireResult(int code,string path,string operation)
        {
            CheckCancel();
            if (code != 0 || !File.Exists(path) || new FileInfo(path).Length == 0)
                throw new InvalidOperationException(operation + " failed (exit " + code + "); no output published.");
        }

        // Publish in the destination directory, never overwrite, and never expose a
        // partial copy if cancellation or storage failure interrupts the operation.
        void Publish(string source,string destination)
        {
            CheckCancel();
            string tmp=Path.Combine(Path.GetDirectoryName(destination),".forge-hdr-"+Guid.NewGuid().ToString("N")+".tmp");
            try {
                using(var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read))
                using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    if(input.Length==0)throw new InvalidOperationException("Empty HDR tool output.");
                    byte[] buffer=new byte[1024*1024];int n;
                    while((n=input.Read(buffer,0,buffer.Length))!=0){CheckCancel();output.Write(buffer,0,n);}
                    output.Flush(true);
                }
                CheckCancel();File.Move(tmp,destination);
            } finally {try{File.Delete(tmp);}catch{}}
            Log("Written: "+destination);
        }

        /// The HEVC stream as an Annex B elementary stream (temp file).
        string Hevc(string f)
        {
            string ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext == ".hevc" || ext == ".h265") return f;
            string o = Tmp(".hevc");
            Log("Copying the HEVC stream out of the file…");
            RequireResult(Exec(Runner.FFmpeg, "-hide_banner -nostdin -xerror -n -loglevel error -i " + Q(f) + " -map 0:v:0 -c:v copy -bsf:v hevc_mp4toannexb -f hevc " + Q(o)),o,"HEVC stream extraction");
            return o;
        }

        string Out(string f, string tag, string ext)
        {
            string d = Path.GetDirectoryName(f), n = Path.GetFileNameWithoutExtension(f) + " (" + tag + ")";
            string p = Path.Combine(d, n + ext);
            for (int i = 2; File.Exists(p); i++) p = Path.Combine(d, n + " " + i + ext);
            return p;
        }

        static bool RawHevc(string f)
        {
            string ext = Path.GetExtension(f);
            return string.Equals(ext, ".hevc", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(ext, ".h265", StringComparison.OrdinalIgnoreCase);
        }

        bool CanRewrite(string f)
        {
            if (RawHevc(f)) return true;
            Log("Container rewrite is not enabled yet: original packet timestamps and tracks must be preserved. Select a raw HEVC file.");
            return false;
        }

        void Remux(string orig, string hevc, string tag)
        {
            if (!CanRewrite(orig) || cancel) return;
            string o = Out(orig, tag, ".hevc");
            Publish(hevc,o);
        }

        void ShowPlot(string png)
        {
            CheckCancel();
            using (var ms = new MemoryStream(File.ReadAllBytes(png))) using (var img = Image.FromStream(ms)) { var bmp = new Bitmap(img); try { Invoke((Action)(() => { var old = plot.Image; plot.Image = bmp; if (old != null) old.Dispose(); })); } catch { bmp.Dispose(); throw; } }
        }

        bool Dv() { if (Hdr.DoviTool == null) { Log("dovi_tool.exe was not found next to FFmpegForge.exe."); return false; } return true; }
        bool Hp() { if (ColorTools.Hdr10Plus == null) { Log("hdr10plus_tool is not installed in the optional Tools directory."); return false; } return true; }

        string Rpu(string f)
        {
            string h = Hevc(f); if (h == null) return null;
            string rpu = Tmp(".bin");
            Log("Extracting the RPU…");
            int c = Exec(Hdr.DoviTool, "extract-rpu -i " + Q(h) + " -o " + Q(rpu));
            if (h != f) try { File.Delete(h); } catch { }
            RequireResult(c,rpu,"Dolby Vision RPU extraction (check source for DV)");
            return rpu;
        }

        void DvInfo(string f)
        {
            if (!Dv()) return;
            string rpu = Rpu(f); if (rpu == null) return;
            if(Exec(Hdr.DoviTool, "info -i " + Q(rpu) + " --summary")!=0)throw new InvalidOperationException("Dolby Vision summary failed.");
            string png = Tmp(".png");
            RequireResult(Exec(Hdr.DoviTool, "plot " + Q(rpu) + " -o " + Q(png)),png,"Dolby Vision plot");
            ShowPlot(png);
        }

        void DvExtract(string f)
        {
            if (!Dv()) return;
            string rpu = Rpu(f); if (rpu == null) return;
            string o = Out(f, "RPU", ".bin"); Publish(rpu,o);
        }

        void DvRewrite(string f, string mode, string tag)
        {
            if (!CanRewrite(f)) return;
            if (!Dv()) return;
            string h = Hevc(f); if (h == null) return;
            string o = Tmp(".hevc");
            string args = mode.StartsWith("-m") ? mode.Replace("convert", "convert -i " + Q(h) + " -o " + Q(o)) : mode + " -i " + Q(h) + " -o " + Q(o);
            RequireResult(Exec(Hdr.DoviTool,args),o,"Dolby Vision rewrite"); Remux(f,o,tag);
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
            if (!CanRewrite(f)) return;
            if (!Dv()) return;
            string rpu = Pick("Dolby Vision RPU (*.bin)|*.bin|All files|*.*"); if (rpu == null) return;
            DvInjectFile(f,rpu);
        }

        void DvInjectFile(string f,string rpu)
        {
            if (!CanRewrite(f) || !Dv()) return;
            string h = Hevc(f); if (h == null) return;
            string o = Tmp(".hevc");
            RequireResult(Exec(Hdr.DoviTool, "inject-rpu -i " + Q(h) + " --rpu-in " + Q(rpu) + " -o " + Q(o)),o,"Dolby Vision injection"); Remux(f,o,"DV");
            try { if (h != f) File.Delete(h); File.Delete(o); } catch { }
        }

        string Meta(string f)
        {
            string h = Hevc(f); if (h == null) return null;
            string j = Tmp(".json");
            Log("Extracting the HDR10+ metadata…");
            int c = Exec(ColorTools.Hdr10Plus, "extract " + Q(h) + " -o " + Q(j));
            if (h != f) try { File.Delete(h); } catch { }
            RequireResult(c,j,"HDR10+ metadata extraction (check source for HDR10+)");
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
            RequireResult(Exec(ColorTools.Hdr10Plus, "plot " + Q(j) + " -o " + Q(png)),png,"HDR10+ plot");
            ShowPlot(png);
        }

        void HpExtract(string f)
        {
            if (!Hp()) return;
            string j = Meta(f); if (j == null) return;
            string o = Out(f, "HDR10+", ".json"); Publish(j,o);
        }

        void HpInject(string f)
        {
            if (!CanRewrite(f)) return;
            if (!Hp()) return;
            string js = Pick("HDR10+ metadata (*.json)|*.json|All files|*.*"); if (js == null) return;
            HpInjectFile(f,js);
        }

        void HpInjectFile(string f,string js)
        {
            if (!CanRewrite(f) || !Hp()) return;
            string h = Hevc(f); if (h == null) return;
            string o = Tmp(".hevc");
            RequireResult(Exec(ColorTools.Hdr10Plus, "inject -i " + Q(h) + " -j " + Q(js) + " -o " + Q(o)),o,"HDR10+ injection"); Remux(f,o,"HDR10+");
            try { if (h != f) File.Delete(h); File.Delete(o); } catch { }
        }

        void HpRemove(string f)
        {
            if (Path.GetExtension(f).Equals(".mkv",StringComparison.OrdinalIgnoreCase)) {
                string output=Out(f,"HDR10 base layer",".mkv");
                VerifiedMkv.RemoveHdr10Plus(f,output,Log,()=>cancel);
                Log("Verified: "+output);
                return;
            }
            if (!CanRewrite(f)) return;
            if (!Hp()) return;
            string h = Hevc(f); if (h == null) return;
            string o = Tmp(".hevc");
            RequireResult(Exec(ColorTools.Hdr10Plus, "remove " + Q(h) + " -o " + Q(o)),o,"HDR10+ removal"); Remux(f,o,"no HDR10+");
            try { if (h != f) File.Delete(h); File.Delete(o); } catch { }
        }
    }
}
