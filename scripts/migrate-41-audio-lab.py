"""Import only conventional Audio Lab processing and analysis from verified 4.1."""
from pathlib import Path
import hashlib
import re
import sys

src=Path(sys.argv[1])
def read(name,sha):
    raw=(src/name).read_bytes()
    if hashlib.sha256(raw).hexdigest()!=sha: raise ValueError("Source mismatch: "+name)
    return raw.decode("utf-8-sig").replace("\r\n","\n")
def replace(s,a,b):
    if s.count(a)!=1: raise ValueError("Unexpected anchor: "+a[:120])
    return s.replace(a,b,1)
def write(name,s): Path(name).write_bytes(s.encode("utf-8-sig"))

s=read("AudioLab.cs","3dd853ac99060b8b53777a8f591a19ec6f0f7e9821f4dc35ad026d61292e0e57")
s=replace(s,"dialogue clean-up, restoration, mastering and AI audio for one export.","conventional restoration and mastering.")
s=replace(s,"// 0 off, 1 FFmpeg spectral (afftdn), 2 RNNoise, 3 DeepFilterNet (AI)","// 0 off, 1 FFmpeg spectral (afftdn)")
s=replace(s,'        public string RnnModel = "sh";\n','')
s=replace(s,"public bool Dereverb, Declip, Declick, Vinyl, AudioSr, AiUpmix;","public bool Declip, Declick, Vinyl;")
s=replace(s,"        public int AudioSrModel;     // 0 general (basic), 1 speech\n","")
s=replace(s,"        public bool NeedsPrePass { get { return Enabled && (Denoise == 3 || Dereverb || AudioSr || AiUpmix); } }\n","")
s=replace(s,' if (Denoise == 2) l.Add("RNNoise"); if (Denoise == 3) l.Add("DeepFilterNet");','')
s=replace(s,'            if (Dereverb) l.Add("dereverb (WPE)"); if (AudioSr) l.Add("AudioSR"); if (AiUpmix) l.Add("AI upmix (Demucs stems)");\n','')
a=s.index("        public static readonly string[] RnnModels")
b=s.index("        public static string PreChain",a)
s=s[:a]+s[b:]
a=s.index("            if (a.Denoise == 2)")
b=s.index("            return c.Count",a)
s=s[:a]+'''            if (a.Denoise != 0 && a.Denoise != 1) { error = "Unsupported denoising mode."; return null; }
'''+s[b:]
a=s.index("        static string Q(string x)")
b=s.index("        // ------------------------------------------------------------------ analysis",a)
s=s[:a]+'''        static string Q(string x) { return Fx.Q(x); }
        static string F(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
        public static string TempDir { get { return Fx.TempDir("audiolab"); } }

        public static string ExportArgs(string input, string output, AudioLabSettings settings)
        {
            string error;
            string pre = PreChain(settings, out error);
            if (error != null) throw new ArgumentException(error);
            string post = PostChain(settings);
            string chain = string.Join(",", new[] { pre, post }.Where(x => !string.IsNullOrEmpty(x)).ToArray());
            return "-i " + Q(input) + " -map 0:a:0 -vn -sn -dn" +
                (chain.Length > 0 ? " -af " + Q(chain) : "") +
                " -c:a pcm_f32le -rf64 auto " + Q(output);
        }

'''+s[b:]
a=s.index("        /// CLAP zero-shot")
s=s[:a]+"    }\n}\n"
s=replace(s,"            if (frames == 0) return o;","            if (frames == 0) { for (int i = 0; i < bins; i++) o[i] = -120; return o; }")
s=replace(s,"            if (a.EqOn) foreach (var b in a.Eq) { var f = b.Filter(); if (f != null) c.Add(f); }","            if (a.EqOn) foreach (var b in a.Eq) { var f = b.Filter(); if (f != null) c.Add(f); }")
# Reject malformed imported numeric EQ settings, including NaN/infinity.
s=replace(s,"                    Eq.Add(new EqBand { Type = t, F = f, G = g, Q = q });","                    if (Eq.Count < 12 && t >= 0 && t <= 4 && f >= 20 && f <= 20000 && g >= -18 && g <= 18 && q >= 0.1 && q <= 12)\n                        Eq.Add(new EqBand { Type = t, F = f, G = g, Q = q });")
s=replace(s,"            string f = F.ToString",'''            if (!(Type >= 0 && Type <= 4 && F >= 20 && F <= 20000 && G >= -18 && G <= 18 && Q >= 0.1 && Q <= 12))
                throw new ArgumentException("Invalid EQ band.");
            string f = F.ToString''')
# A bounded PCM read, with actual timeout and exit check.
a=s.index("            var psi = new ProcessStartInfo",s.index("public static float[] Pcm"))
b=s.index("        /// Average magnitude",a)
s=s[:a]+r'''            if (!(at >= 0 && seconds > 0 && seconds <= 60 && rate == 48000 && (channels == 1 || channels == 2)))
                throw new ArgumentException("Unsupported analysis range.");
            var psi = new ProcessStartInfo(Runner.FFmpeg, "-hide_banner -nostdin -loglevel error -ss " + F(at) + " -i " + Q(path)
                + " -t " + F(seconds) + " -map 0:a:0 -vn -ac " + channels + " -ar " + rate + " -f f32le -")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            using (var ms = new MemoryStream())
            {
                var err = p.StandardError.ReadToEndAsync();
                var copy = p.StandardOutput.BaseStream.CopyToAsync(ms);
                if (!p.WaitForExit(30000))
                {
                    try { p.Kill(); } catch { }
                    p.WaitForExit(5000);
                    throw new TimeoutException("PCM analysis timed out.");
                }
                if (!copy.Wait(5000) || !err.Wait(5000)) throw new TimeoutException("PCM pipe timeout.");
                if (p.ExitCode != 0) throw new InvalidOperationException(err.Result);
                var b = ms.ToArray();
                if (b.Length == 0 || b.Length % (channels * 4) != 0) throw new InvalidOperationException("No valid PCM.");
                var f = new float[b.Length / 4]; Buffer.BlockCopy(b, 0, f, 0, b.Length); return f;
            }
        }

'''+s[b:]
# mcompand can have crossovers above the native Nyquist frequency; defer sample-rate policy
# until real fixtures have been checked. Export preserves input rate and channel layout.
write("src/AudioLab.cs",s)

s=read("AudioLabForm.cs","09421e5736b2983f3151f1b4f3887f338f318b537d4fb136226d22fee90797be")
s=replace(s,"phase analysis and CLAP classification.","phase analysis and conventional processing.")
s=replace(s,"        readonly TextBox clapBox;","        readonly AudioLabSettings treatment = new AudioLabSettings { Enabled = true, EqOn = true };\n        bool specLoading, phaseLoading, exporting;\n        volatile bool cancelExport;\n        public AudioLabSettings Result { get { var a = treatment.Clone(); a.Eq = Bands.Select(b => b.Clone()).ToList(); return a; } }")
s=replace(s,'AppInfo.Name + " — Audio Lab"','"FFmpeg Forge Lite — Audio Lab"')
s=replace(s,'StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(1240), Theme.S(880));','StartPosition = FormStartPosition.CenterParent; var area = Screen.FromPoint(Cursor.Position).WorkingArea;\n            ClientSize = new Size(Math.Min(Theme.S(1240), area.Width - 40), Math.Min(Theme.S(780), area.Height - 80));\n            MinimumSize = new Size(Theme.S(760), Theme.S(460));')
s=replace(s,'"Phase", "Content (CLAP)"','"Phase", "Restoration"')
a=s.index("            // CLAP\n")
b=s.index("            var foot",a)
s=s[:a]+'''            // Reuse Lite dark controls; all switches are ordinary FFmpeg filters.
            var treatments = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            Action<string, Action<bool>> check = (name, apply) =>
            {
                var c = new CheckBox { Text = name, AutoSize = true, ForeColor = Theme.Text, BackColor = Theme.Bg, Margin = new Padding(Theme.S(8)) };
                c.CheckedChanged += (sender, e) => apply(c.Checked);
                treatments.Controls.Add(c);
            };
            Action<string, string[], int, Action<int>> choose = (name, names, initial, apply) =>
            {
                treatments.Controls.Add(new Label { Text = name, AutoSize = true, ForeColor = Theme.Muted });
                var c = new DarkCombo { DropDownStyle = ComboBoxStyle.DropDownList, Width = Theme.S(260), BackColor = Theme.Card, ForeColor = Theme.Text };
                c.Items.AddRange(names); c.SelectedIndex = initial;
                c.SelectedIndexChanged += (sender, e) => apply(c.SelectedIndex);
                treatments.Controls.Add(c);
            };
            check("Spectral denoise (afftdn)", v => treatment.Denoise = v ? 1 : 0);
            check("Declip", v => treatment.Declip = v);
            check("Declick / crackle", v => treatment.Declick = v);
            check("Vinyl restoration", v => treatment.Vinyl = v);
            choose("Restoration strength", new[] { "Light", "Balanced", "Strong" }, 1, v => treatment.Strength = v);
            choose("Multiband compressor", new[] { "Off", "Gentle", "Broadcast", "Loud" }, 0, v => treatment.Mbc = v);
            pages[3].Controls.Add(treatments);
'''+s[b:]
s=replace(s,'new FlatBtn("Use this EQ")','new FlatBtn("Export WAV")')
s=replace(s,'bOk.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };','bOk.Click += (s, e) => Export(bOk, bCancel);')
s=replace(s,'bCancel.Click += (s, e) => Close();','bCancel.Click += (s, e) => { if (exporting) cancelExport = true; else Close(); };')
s=replace(s,'            new Thread(() =>\n            {\n                try { var pcm = AudioLab.Pcm(job.Path, 0, 60, 48000, 1); var sp = AudioLab.Spectrum(pcm, 48000, 120); BeginInvoke((Action)(() => { eq.Spectrum = sp; eq.Invalidate(); })); } catch { }\n            }) { IsBackground = true }.Start();','''            Shown += (sender, e) =>
            {
                if (!File.Exists(job.Path)) return;
                new Thread(() =>
                {
                    try { var pcm = AudioLab.Pcm(job.Path, 0, 60, 48000, 1); var sp = AudioLab.Spectrum(pcm, 48000, 120); Post(() => { eq.Spectrum = sp; eq.Invalidate(); }); }
                    catch (Exception ex) { Post(() => status.Text = "Spectrum: " + ex.Message); }
                }) { IsBackground = true }.Start();
            };''')
s=replace(s,'base.OnHandleCreated(e); DarkTitle.Apply(Handle);','base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this);')
a=s.index("        void LoadSpectrogram()")
s=s[:a]+r'''        void Post(Action a)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)(() => { if (!IsDisposed) a(); })); } catch (InvalidOperationException) { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (exporting) { cancelExport = true; e.Cancel = true; return; }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (spec.Image != null) { spec.Image.Dispose(); spec.Image = null; }
            base.OnFormClosed(e);
        }

        void Export(FlatBtn ok, FlatBtn close)
        {
            if (exporting || !File.Exists(job.Path)) return;
            var settings = Result;
            string output;
            using (var d = new SaveFileDialog { Filter = "WAV audio (*.wav)|*.wav", DefaultExt = "wav",
                FileName = Path.GetFileNameWithoutExtension(job.Path) + " (Audio Lab).wav", OverwritePrompt = false })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                output = Path.GetFullPath(d.FileName);
            }
            if (File.Exists(output) || Directory.Exists(output)) { status.Text = "Choose a new output file; existing files are not overwritten."; return; }
            exporting = true; cancelExport = false; ok.Enabled = false; close.Text = "Cancel";
            status.Text = "Exporting first audio track as 32-bit float WAV…";
            new Thread(() =>
            {
                string error = null; bool success = false;
                string temp = Path.Combine(Path.GetDirectoryName(output), "." + Guid.NewGuid().ToString("N") + ".wav");
                try
                {
                    int code = Fx.Run(AudioLab.ExportArgs(job.Path, temp, settings), job.Duration,
                        p => Post(() => status.Text = "Exporting… " + (p * 100).ToString("0") + "%"), null, () => cancelExport, out error);
                    if (code == 0 && !cancelExport && File.Exists(temp)) { File.Move(temp, output); success = true; }
                }
                catch (Exception ex) { error = ex.Message; }
                finally { try { File.Delete(temp); } catch { } }
                Post(() => { exporting = false; ok.Enabled = true; close.Text = "Close"; status.Text = success ? "Written: " + output : (cancelExport ? "Cancelled." : "Export failed: " + error); });
            }) { IsBackground = true }.Start();
        }

        void LoadSpectrogram()
        {
            if (specLoading || !File.Exists(job.Path)) return;
            specLoading = true; status.Text = "Drawing spectrogram…";
            new Thread(() =>
            {
                string png = Fx.Temp("audiolab", ".png");
                double dur = Math.Min(600, job.Duration > 0 ? job.Duration : 600);
                Bitmap img = null;
                try
                {
                    Fx.Capture("-n -loglevel error -t " + Fx.F(dur) + " -i " + Fx.Q(job.Path)
                        + " -filter_complex \"[0:a:0]showspectrumpic=s=4096x720:legend=0:mode=combined:color=intensity:scale=log:fscale=log:start=20:stop=20000:gain=2[sp]\" -map \"[sp]\" -frames:v 1 " + Fx.Q(png), 300000);
                    using (var stream = new MemoryStream(File.ReadAllBytes(png))) using (var b = new Bitmap(stream)) img = new Bitmap(b);
                    Invoke((Action)(() => { if (spec.Image != null) spec.Image.Dispose(); spec.Image = img; img = null; spec.Duration = dur; spec.Invalidate(); status.Text = "Spectrogram ready."; specLoading = false; }));
                }
                catch (Exception ex) { Post(() => { status.Text = "Spectrogram: " + ex.Message; specLoading = false; }); }
                finally { if (img != null) img.Dispose(); try { File.Delete(png); } catch { } }
            }) { IsBackground = true }.Start();
        }

        void LoadPhase()
        {
            if (phaseLoading || !File.Exists(job.Path)) return;
            if (job.AudioChannels != 2) { status.Text = "Phase display requires a stereo source (first track)."; return; }
            phaseLoading = true;
            new Thread(() =>
            {
                try { var pcm = AudioLab.Pcm(job.Path, 0, 60, 48000, 2); Post(() => { phase.Pcm = pcm; phase.Invalidate(); phaseLoading = false; }); }
                catch (Exception ex) { Post(() => { status.Text = "Phase: " + ex.Message; phaseLoading = false; }); }
            }) { IsBackground = true }.Start();
        }
    }
}
'''
# Prevent stale selected index after preset clears bands; avoid zero-size plot math.
s=replace(s,'if (!drag || sel < 0) return;','if (!drag || sel < 0 || sel >= Bands.Count) return;')
s=replace(s,'                m.Show(this, e.Location); return;','                m.Closed += (sender, ev) => m.Dispose(); m.Show(this, e.Location); return;')
write("src/AudioLabForm.cs",s)

p=Path("src/MainForm.cs"); s=p.read_text(encoding="utf-8-sig")
s=replace(s,'            m.Items.Add("Subtitle tools…", null, (s, e) =>','''            m.Items.Add("Audio Lab (analysis / WAV export)…", null, (s, e) =>
            {
                if (!ReadyForLiteTool()) return;
                var j = SelectedJob();
                if (j == null || !File.Exists(j.Path)) return;
                if (!j.Probed) Runner.Probe(j);
                if (!j.HasAudio) { Log("Audio Lab: select a source with audio.", Theme.Accent1); return; }
                using (var f = new AudioLabForm(j, new List<EqBand>())) f.ShowDialog(this);
            });
            m.Items.Add("Subtitle tools…", null, (s, e) =>''')
write(p,s)
print("Conventional Audio Lab imported; independent first-track float WAV export. WPE and main conversion integration deferred.")
