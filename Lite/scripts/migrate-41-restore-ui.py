"""Import the conventional restoration preview UI and reusable editor foundation."""
from pathlib import Path
import hashlib
import sys

src=Path(sys.argv[1])
def read(name,expected):
    raw=(src/name).read_bytes()
    if hashlib.sha256(raw).hexdigest()!=expected: raise ValueError("Source mismatch: "+name)
    return raw.decode("utf-8-sig").replace("\r\n","\n")
def replace(s,a,b):
    if s.count(a)!=1: raise ValueError("Unexpected anchor: "+a[:120])
    return s.replace(a,b,1)
def write(name,s): Path(name).write_bytes(s.encode("utf-8-sig"))

# Import only the general FFmpeg helpers, not the rest of the mixed toolbox.
s=read("ForgeToolkit.cs","640023b8885b605eaed667c7050755671339e5047f1c07ec0d1285c3ba8ad170")
s=s[:s.index("    public class Chapter")]+"}\n"
s=replace(s,"public static string Q(string s) { return Installers.QuoteArg(s); }",r'''public static string Q(string s)
        {
            var sb = new StringBuilder("\""); int bs = 0;
            foreach (char c in s ?? "")
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"') { sb.Append('\\', bs * 2 + 1); sb.Append(c); bs = 0; continue; }
                sb.Append('\\', bs); bs = 0; sb.Append(c);
            }
            sb.Append('\\', bs * 2); sb.Append('"'); return sb.ToString();
        }''')
s=replace(s,'Guid.NewGuid().ToString("N").Substring(0, 10)','Guid.NewGuid().ToString("N")')
s=replace(s,'-hide_banner -nostdin -y -loglevel warning','-hide_banner -nostdin -n -loglevel warning')
s=replace(s,'return Runner.RunCapture(Runner.FFmpeg, "-hide_banner -nostdin " + args, timeoutMs);','return CaptureProcess(Runner.FFmpeg, "-hide_banner -nostdin " + args, timeoutMs);')
s=replace(s,'return Runner.RunCapture(Runner.FFprobe, "-v error " + args, timeoutMs);','return CaptureProcess(Runner.FFprobe, "-v error " + args, timeoutMs);')
s=replace(s,'Runner.RunCapture(Runner.FFmpeg, "-hide_banner -h long", 20000)','CaptureProcess(Runner.FFmpeg, "-hide_banner -h long", 20000)')
s=replace(s,'        static int scriptStyle = -1;', '''        static string CaptureProcess(string exe, string args, int timeoutMs)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardError = true, RedirectStandardOutput = true,
                StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8 };
            using (var p = Process.Start(psi))
            {
                var so = p.StandardOutput.ReadToEndAsync(); var se = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    p.WaitForExit(5000);
                    throw new TimeoutException("FFmpeg tool timed out.");
                }
                p.WaitForExit();
                string log = so.Result + "\\n" + se.Result;
                if (p.ExitCode != 0) throw new InvalidOperationException(log);
                return log;
            }
        }

        static int scriptStyle = -1;''')
write("src/ForgeToolkit.Helpers.cs",s)

s=read("EditorForms.cs","2fb5fad8acdb18210a3014e0779729fe5ebd6571ae4f7feb5f7b3ff8b457a924")
s=s[:s.index("    // ====================================================================== object tracking")]+"}\n"
s=s.replace("AppInfo.Name",'"FFmpeg Forge Lite"').replace("new ComboBox {","new DarkCombo {")
a=s.index("        protected MiniSlider Slider(")
b=s.index("        protected ComboBox Combo(",a)
s=s[:a]+s[b:]
s=replace(s,'base.OnHandleCreated(e); DarkTitle.Apply(Handle);','base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this);')
s=replace(s,'        protected virtual void LoadFile(string f)','        protected override void OnFormClosed(FormClosedEventArgs e) { deb.Stop(); deb.Dispose(); base.OnFormClosed(e); }\n\n        protected virtual void LoadFile(string f)')
s=replace(s,'Time.Maximum = Math.Max(1, (int)(Src.Duration * 10));','Time.Maximum = Math.Max(1, (int)Math.Min(int.MaxValue, Math.Max(0, Src.Duration * 10)));')
s=replace(s,'            Fx.Capture("-y -loglevel error -ss " + Fx.F(Math.Max(0, t)) + " -i " + Fx.Q(file) + " -map 0:v:0 -frames:v 1 -vf \\"" + chain + "\\" " + Fx.Q(png), 60000);\n            if (!File.Exists(png)) return null;\n            try { using (var ms = new MemoryStream(File.ReadAllBytes(png))) return new Bitmap(ms); }','            try { Fx.Capture("-n -loglevel error -ss " + Fx.F(Math.Max(0, t)) + " -i " + Fx.Q(file) + " -map 0:v:0 -frames:v 1 -vf " + Fx.Q(chain) + " " + Fx.Q(png), 60000); if (!File.Exists(png)) return null; using (var ms = new MemoryStream(File.ReadAllBytes(png))) using (var img = new Bitmap(ms)) return new Bitmap(img); }')
write("src/EditorBase.cs",s)

s=read("RestorationStudioForm.cs","7094d7c2c4f0338a2e81896f58ad78d622080b05daf472ea880266fc5746ed29")
s=replace(s,"source, strength, faceModel, grain, compare","source, strength, grain, compare")
s=replace(s,', new[] { "Faces", "Faces (AI)" }, new[] { "Colorize", "Colorize B/W (AI)" }, new[] { "Interp", "Interpolation ×2 (RIFE)" }','')
s=replace(s,'            Button("Forge AutoPilot (analyse this video)…", AutoPilot);','')
s=replace(s,'            faceModel = Combo("Face model", 0, "CodeFormer (best, non-commercial licence)", "GFPGAN v1.4 (Apache-2.0)");','')
s=replace(s,'            source = Combo("Kind of video", 0, Restoration.SourceNames);','            var names = (string[])Restoration.SourceNames.Clone(); names[0] = "Manual selection";\n            source = Combo("Kind of video", 0, names);')
s=replace(s,'new FlatBtn("Use these settings for the conversions")','new FlatBtn("Keep preview settings")')
s=replace(s,'Restoration.ApplyPreset(current, current.Source);','Restoration.ApplyPreset(current = current.Clone(), current.Source);')
s=replace(s,'                faceModel.SelectedIndex = Math.Max(0, Math.Min(1, r.FaceModel));','')
s=replace(s,', FaceModel = faceModel.SelectedIndex','')
a=s.index('            if (source.SelectedIndex == 0) n.Add(')
b=s.index('            notes.Text =',a)
s=s[:a]+'''            n.Add("Preview only. Stabilisation is not shown; production two-pass stabilization is not integrated yet.");
'''+s[b:]
a=s.index('        void AutoPilot()')
s=s[:a]+r'''        bool rendering, pending, closed;
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closed = true;
            if (before != null) before.Dispose(); before = null;
            if (after != null) after.Dispose(); after = null;
            base.OnFormClosed(e);
        }

        public static string PreviewGraph(Job job, RestoreSettings settings)
        {
            var r = settings.Clone();
            r.Stabilize = false;
            var s = new ConvSettings { Restore = r };
            string pre = Restoration.PreChain(job, s, null), post = Restoration.PostChain(s);
            string deint = r.AutoDeint && job.IsInterlaced ? "bwdif=mode=send_frame:parity=auto:deint=all" : null;
            return "[0:v:0]" + string.Join(",", new[] { deint, pre, post, "scale='min(1280,iw)':-2" }.Where(x => !string.IsNullOrEmpty(x)).ToArray()) + "[restored]";
        }

        public static Bitmap RenderFrame(Job job, RestoreSettings settings, double t)
        {
            if (job.IsHdr || job.Is10Bit) throw new InvalidOperationException("HDR / high-bit-depth restoration preview is not enabled yet.");
            double st = Math.Max(0, t - 0.5);
            string png = Fx.Temp("restore", ".png");
            try
            {
                Fx.Capture("-n -loglevel error -ss " + Fx.F(st) + " -i " + Fx.Q(job.Path)
                    + " -filter_complex " + Fx.Q(PreviewGraph(job, settings)) + " -map \"[restored]\" -t "
                    + Fx.F(Math.Max(0.04, t-st+0.04)) + " -an -sn -update 1 " + Fx.Q(png), 120000);
                if (!File.Exists(png)) throw new InvalidOperationException("FFmpeg produced no preview frame.");
                using (var ms = new MemoryStream(File.ReadAllBytes(png))) using (var img = new Bitmap(ms)) return new Bitmap(img);
            }
            finally { try { File.Delete(png); } catch { } }
        }

        protected override void Refresh2()
        {
            if (closed || Src == null) return;
            if (rendering) { pending = true; return; }
            UpdateNotes();
            if (Src.IsHdr || Src.Is10Bit)
            {
                View.Image = null; View.Hint = "HDR / high-bit-depth restoration preview is not enabled yet.";
                Log(View.Hint); return;
            }
            var job = Src;
            var r = Get();
            double t = Math.Min(Seconds, Math.Max(0, job.Duration - 0.05));
            int mode = compare.SelectedIndex;
            rendering = true; pending = false;
            new Thread(() =>
            {
                Bitmap b = null, a = null; string error = null;
                try
                {
                    b = FrameView.Grab(job.Path, t, 1280);
                    if (b == null) throw new InvalidOperationException("Could not read source frame.");
                    a = RenderFrame(job, r, t);
                }
                catch (Exception ex) { error = ex.Message; }
                try
                {
                    Invoke((Action)(() =>
                    {
                        rendering = false;
                        if (closed) return;
                        if (!pending && Src == job)
                        {
                            if (before != null) before.Dispose(); if (after != null) after.Dispose();
                            before = b; after = a; b = null; a = null;
                            View.Image = error != null ? null : mode == 2 ? new Bitmap(before) : new Bitmap(after);
                            if (error != null) { View.Hint = "Restoration preview failed; see log."; Log(error); }
                        }
                        if (pending) { pending = false; Changed(); }
                    }));
                }
                catch (InvalidOperationException) { }
                finally { if (b != null) b.Dispose(); if (a != null) a.Dispose(); }
            }) { IsBackground = true }.Start();
        }
    }
}
'''
write("src/RestorationStudioForm.cs",s)
p=Path("src/MainForm.cs"); s=p.read_text(encoding="utf-8-sig")
s=replace(s,'            m.Items.Add("Color Studio (preview / LUT export)…", null, (s, e) => OpenLiteColorStudio());','''            m.Items.Add("Restoration Studio (preview)…", null, (s, e) =>
            {
                if (!ReadyForLiteTool()) return;
                var j = SelectedJob();
                using (var f = new RestorationStudioForm(j != null && j.Kind == MediaKind.Video ? j.Path : null, liteRestore.Clone()))
                    if (f.ShowDialog(this) == DialogResult.OK) liteRestore = f.Result.Clone();
            });
            m.Items.Add("Color Studio (preview / LUT export)…", null, (s, e) => OpenLiteColorStudio());''')
s=replace(s,"        GradeSettings[] liteGrades", "        RestoreSettings liteRestore = new RestoreSettings();\n        GradeSettings[] liteGrades")
write(p,s)
print("Imported conventional restoration preview; actual production route remains gated.")
