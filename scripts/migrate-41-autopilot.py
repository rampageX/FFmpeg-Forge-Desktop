"""Port verified 4.1 AutoPilot conventional diagnostics, without AI or auto-encode."""
from pathlib import Path
import hashlib
import sys

def replace(s,a,b):
    if s.count(a)!=1: raise ValueError("Unexpected anchor: "+a[:120])
    return s.replace(a,b,1)
def write(p,s): Path(p).write_bytes(s.encode("utf-8-sig"))

raw=(Path(sys.argv[1])/"AutoPilot.cs").read_bytes()
if hashlib.sha256(raw).hexdigest()!="c74e8fd39ca4b0ee0478958aad34ecca1630dc5467e4d39b8ff83cfe5cec09b7":
    raise ValueError("Unexpected AutoPilot source")
s=raw.decode("utf-8-sig").replace("\r\n","\n")
s=replace(s,"        public string Thumb;","        public byte[] Thumb;")
s=replace(s,"        public bool UseSeed, UseScale, UseQtgmc, UseRife, UseQc = true;","")
s=replace(s,'static string Q(string x) { return "\\"" + x + "\\""; }','static string Q(string x) { return Fx.Q(x); }')
a=s.index("        static string Esc(")
b=s.index("        /// Immerkær",a)
s=s[:a]+r'''        static byte[] RunBytes(string args, int timeout, Func<bool> cancel, out string error)
        {
            if (cancel()) throw new OperationCanceledException();
            var psi = new System.Diagnostics.ProcessStartInfo(Runner.FFmpeg, "-hide_banner -nostdin " + args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8 };
            using (var p = System.Diagnostics.Process.Start(psi))
            using (var mem = new MemoryStream())
            {
                var err = p.StandardError.ReadToEndAsync(); var output = p.StandardOutput.BaseStream.CopyToAsync(mem);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    while (!p.WaitForExit(100))
                    {
                        if (cancel()) throw new OperationCanceledException();
                        if (clock.ElapsedMilliseconds >= timeout) throw new TimeoutException("AutoPilot analysis timed out.");
                    }
                    if (cancel()) throw new OperationCanceledException();
                    if (!output.Wait(5000) || !err.Wait(5000)) throw new TimeoutException("AutoPilot pipe timeout.");
                    error = err.Result;
                    if (p.ExitCode != 0) throw new InvalidOperationException(error);
                    return mem.ToArray();
                }
                finally
                {
                    if (!p.HasExited) { try { p.Kill(); p.WaitForExit(5000); } catch { } }
                }
            }
        }
        static string Capture(string args, int timeout, Func<bool> cancel)
        {
            string err; return Encoding.UTF8.GetString(RunBytes(args, timeout, cancel, out err)) + "\n" + err;
        }

        /// Bounded 12 fps grayscale samples, at most 48 frames per sample.
        static List<byte[]> Gray(string path, double at, double seconds, int w, int h, Func<bool> cancel)
        {
            string err;
            var data = RunBytes("-loglevel error -ss " + Fx.F(at) + " -i " + Q(path) + " -t " + Fx.F(seconds)
                + " -map 0:v:0 -an -sn -vf " + Q("fps=12,scale=" + w + ":" + h + ":flags=area,format=gray")
                + " -frames:v 48 -f rawvideo pipe:1", 60000, cancel, out err);
            var frames = new List<byte[]>(); int n = checked(w * h);
            if (data.Length % n != 0) throw new InvalidOperationException("Invalid grayscale sample.");
            for (int pos = 0; pos < data.Length; pos += n) { var frame = new byte[n]; Buffer.BlockCopy(data, pos, frame, 0, n); frames.Add(frame); }
            return frames;
        }

'''+s[b:]
s=replace(s,"if (sad < best) { best = sad; bx = dx; by = dy; }","if (sad < best || (sad == best && dx * dx + dy * dy < bx * bx + by * by)) { best = sad; bx = dx; by = dy; }")
s=replace(s,'if (!job.HasVideo || job.Width <= 0) { r.Error = "This file has no video picture."; return r; }','''if (!job.HasVideo || job.Width <= 0 || job.Height <= 0) { r.Error = "This file has no video picture."; return r; }
                if (job.IsHdr || job.Is10Bit) { r.Error = "Current diagnostic thresholds are calibrated for 8-bit SDR. HDR / high bit depth not enabled."; return r; }
                if (cancel()) return null;''')
a=s.index("                // thumbnail")
b=s.index("                // 1. interlacing",a)
s=s[:a]+r'''                // Keep thumbnail in memory, no persistent temp file.
                try {
                    string err;
                    r.Thumb = RunBytes("-loglevel error -ss " + Fx.F(t0 + len / 2) + " -i " + Q(job.Path)
                        + " -map 0:v:0 -frames:v 1 -vf \"scale=320:-2\" -c:v mjpeg -q:v 3 -f image2pipe pipe:1", 30000, cancel, out err);
                } catch (OperationCanceledException) { return null; } catch { }
'''+s[b:]
s=replace(s,'Runner.RunCapture(Runner.FFmpeg, "-hide_banner -nostdin " + ss + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -vf idet -frames:v 600 -f null -", 120000)','Capture(ss + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -vf idet -frames:v 600 -f null -", 120000, cancel)')
a=s.index("                string mf = ")
b=s.index("                Func<string, double> avg",a)
s=s[:a]+r'''                string mt = Capture("-loglevel error " + ss + "-i " + Q(job.Path) + " -map 0:v:0 -an -sn -vf " +
                    Q((r.Interlaced ? "bwdif," : "") + "fps=5,scale=640:-2,format=yuv420p,signalstats,blurdetect,blockdetect,metadata=print:file=-") + " -f null -", 120000, cancel);
'''+s[b:]
s=replace(s,'                if (!double.IsNaN(blur)) r.Blur', '''                if (new[] { blur, block, sat, satMax, u, v2, ymin, ymax }.Any(x => double.IsNaN(x) || double.IsInfinity(x)))
                    throw new InvalidOperationException("One or more diagnostic measurements are unavailable.");
                if (!double.IsNaN(blur)) r.Blur''')
s=replace(s,'int gw = 480, gh = Math.Max(2, (int)Math.Round(480.0 * job.Height / job.Width / 2) * 2);','int gw = Math.Max(32, Math.Min(480, (int)Math.Round(480.0 * job.Width / Math.Max(job.Width, job.Height) / 2) * 2)), gh = Math.Max(32, Math.Min(480, (int)Math.Round(480.0 * job.Height / Math.Max(job.Width, job.Height) / 2) * 2));')
s=replace(s,'Gray(job.Path, at, Math.Min(2.0, dur), gw, gh)','Gray(job.Path, at, Math.Min(2.0, dur), gw, gh, cancel)')
s=replace(s,'int dw = 160, dh = Math.Max(2, gh * 160 / gw);','int dw = Math.Max(20, gw / 3), dh = Math.Max(20, gh / 3);')
s=replace(s,'for (int i = 1; i < small.Count; i++) { var s = Shift','for (int i = 1; i < small.Count; i++) { if (cancel()) return null; var s = Shift')
s=replace(s,'                r.Raw = string.Format','                if (sig.Count == 0 || fl.Count == 0 || jit.Count == 0) throw new InvalidOperationException("Insufficient frames for temporal analysis.");\n                r.Raw = string.Format')
s=replace(s,'            catch (Exception ex) { r.Error = ex.Message; }','            catch (OperationCanceledException) { return null; }\n            catch (Exception ex) { r.Error = ex.Message; }')
s=replace(s,'            if (r.Mono && AiExtras.Colorize) re.Colorize = false;     // offered as an optional step below\n','            if (r.Mono) re.Color = false; // do not alter monochrome colour balance automatically\n')
a=s.index("            r.UseQtgmc =")
b=s.index("            var clean =",a)
s=s[:a]+'''            re.AutoDeint = r.Interlaced;
            if (r.Interlaced) r.Steps.Add(new AutoPilotStep("deint", "Deinterlacing (bwdif)", "FFmpeg motion-adaptive deinterlacing in the repair preview."));
'''+s[b:]
s=replace(s,'if (re.Vhs) clean.Add("VHS defects"); if (re.Deflicker) clean.Add("flicker"); if (re.Stabilize) clean.Add("camera shake"); if (re.Deband) clean.Add("banding");','if (re.Vhs) clean.Add("VHS defects"); if (re.Deflicker) clean.Add("flicker"); if (re.Deband) clean.Add("banding"); if (re.Moire) clean.Add("moire"); if (re.ChromaAb) clean.Add("chromatic aberration");')
a=s.index("            // target resolution")
b=s.index("            r.Notes =",a)
s=s[:a]+'''            // Recommendations are not automatic encoding actions in this slice.
            r.TargetW = job.Width; r.TargetH = job.Height;
            if (re.Color) r.Steps.Add(new AutoPilotStep("color", "Colour correction", "Review white balance and levels in the repair preview."));
            if (re.Stabilize) r.Steps.Add(new AutoPilotStep("stab", "Stabilisation (not applied yet)", "Review motion and select a two-pass stabilisation workflow separately.", true));
'''+s[b:]
s=replace(s,'        public bool ConvertNow;\n','')
s=replace(s,'readonly FlatBtn bApply, bConvert;','readonly FlatBtn bApply;')
s=replace(s,'Text = AppInfo.Name + " — Forge AutoPilot";','Text = "FFmpeg Forge Lite — Forge AutoPilot";')
s=replace(s,'StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(620), Theme.S(820));','StartPosition = FormStartPosition.CenterParent; var area = Screen.FromPoint(Cursor.Position).WorkingArea; ClientSize = new Size(Math.Min(Theme.S(660), area.Width - 40), Math.Min(Theme.S(820), area.Height - 80));')
a=s.index("            bConvert = ")
b=s.index("            body = new Panel",a)
s=s[:a]+'''            bApply = new FlatBtn("Review repair preview") { Dock = DockStyle.Right, Width = Theme.S(210), Enabled = false, Primary = true };
            var bClose = new FlatBtn("Close") { Dock = DockStyle.Left, Width = Theme.S(110) };
            foot.Controls.Add(bApply); foot.Controls.Add(bClose);
            bClose.Click += (s, e) => Close();
            bApply.Click += (s, e) => { Collect(); DialogResult = DialogResult.OK; Close(); };
'''+s[b:]
s=replace(s,'base.OnHandleCreated(e); DarkTitle.Apply(Handle);','base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this);')
s=replace(s,'            new Thread(() =>\n            {\n                var r = AutoPilot.Analyze(job,','            if (!File.Exists(job.Path)) return;\n            new Thread(() =>\n            {\n                var r = AutoPilot.Analyze(job,')
s=replace(s,'        readonly List<CheckBox> stepChecks = new List<CheckBox>();','        readonly List<CheckBox> stepChecks = new List<CheckBox>();\n        Image thumbImage;\n        protected override void OnFormClosed(FormClosedEventArgs e) { cancel = true; if (thumbImage != null) thumbImage.Dispose(); base.OnFormClosed(e); }')
s=replace(s,'Text = "Automatic analysis of the video and the best treatments for it"','Text = "Sample-based SDR diagnostics; review proposed repairs visually", MaximumSize = new Size(Theme.S(520), 0)')
s=replace(s,'try { if (r.Thumb != null && File.Exists(r.Thumb)) using (var fs = new FileStream(r.Thumb, FileMode.Open, FileAccess.Read)) pic.Image = Image.FromStream(new MemoryStream(ReadAll(fs))); } catch { }','try { if (r.Thumb != null) using (var ms = new MemoryStream(r.Thumb)) using (var im = Image.FromStream(ms)) pic.Image = thumbImage = new Bitmap(im); } catch { }')
s=replace(s,'new KeyValuePair<string, int>("Colour defects", r.Color) })','new KeyValuePair<string, int>("Colour defects", r.Color), new KeyValuePair<string, int>("Flicker", r.Flicker) })')
a=s.index('                if (st.Key == "encode"')
b=s.index('                stepChecks.Add(cb);',a)
s=s[:a]+'''                if (st.Key == "stab") { cb.Checked = false; cb.Enabled = false; }
'''+s[b:]
s=replace(s,'Text = "Target result"','Text = "Source resolution (unchanged)"')
s=replace(s,' + " · detail preserved" +',' + " · preview only" +')
s=replace(s,'bApply.Enabled = bConvert.Enabled = true;','bApply.Enabled = true;')
a=s.index("            if (!on(\"clean\"))")
s=s[:a]+'''            if (!on("clean")) { re.Deblock = re.Denoise = re.Repair = re.Dust = re.Vhs = re.Deflicker = re.Deband = re.Moire = re.ChromaAb = false; }
            re.Color = on("color") && re.Color;
            re.Stabilize = false;
            re.AutoDeint = on("deint");
            re.Source = "custom"; // preserve the measured choices in the repair preview
        }
    }
}
'''
write("src/AutoPilot.cs",s)
p=Path("src/MainForm.cs"); s=p.read_text(encoding="utf-8-sig")
s=replace(s,'            m.Items.Add("Restoration Studio (preview)…", null, (s, e) =>','''            m.Items.Add("Forge AutoPilot (diagnostics)…", null, (s, e) =>
            {
                if (!ReadyForLiteTool()) return;
                var j = SelectedJob();
                if (j == null || j.Kind != MediaKind.Video || !File.Exists(j.Path)) return;
                using (var f = new AutoPilotForm(j))
                {
                    if (f.ShowDialog(this) != DialogResult.OK || f.Report == null || f.Report.Error != null) return;
                    using (var preview = new RestorationStudioForm(j.Path, f.Report.Restore.Clone()))
                        if (preview.ShowDialog(this) == DialogResult.OK) liteRestore = preview.Result.Clone();
                }
            });
            m.Items.Add("Restoration Studio (preview)…", null, (s, e) =>''')
write(p,s)
print("AutoPilot imported: conventional bounded diagnostics and explicit repair preview handoff; no AI, no encoding side effects.")
