using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    /// 4.1 Audio Lab: dialogue clean-up, restoration, mastering and AI audio for one export.
    public class AudioLabSettings
    {
        public bool Enabled;
        public int Denoise;          // 0 off, 1 FFmpeg spectral (afftdn), 2 RNNoise, 3 DeepFilterNet (AI)
        public string RnnModel = "sh";
        public int Strength = 1;     // 0 light, 1 balanced, 2 strong
        public bool Dereverb, Declip, Declick, Vinyl, AudioSr, AiUpmix;
        public int AudioSrModel;     // 0 general (basic), 1 speech
        public int Mbc;              // multiband compressor: 0 off, 1 gentle, 2 broadcast, 3 loud
        public List<EqBand> Eq = new List<EqBand>();
        public bool EqOn;

        public AudioLabSettings Clone() { var c = (AudioLabSettings)MemberwiseClone(); c.Eq = Eq.Select(b => b.Clone()).ToList(); return c; }
        public bool NeedsPrePass { get { return Enabled && (Denoise == 3 || Dereverb || AudioSr || AiUpmix); } }

        public string Summary()
        {
            var l = new List<string>();
            if (Declip) l.Add("declip"); if (Declick) l.Add("declick / crackle"); if (Vinyl) l.Add("vinyl restoration");
            if (Denoise == 1) l.Add("spectral denoise"); if (Denoise == 2) l.Add("RNNoise"); if (Denoise == 3) l.Add("DeepFilterNet");
            if (Dereverb) l.Add("dereverb (WPE)"); if (AudioSr) l.Add("AudioSR"); if (AiUpmix) l.Add("AI upmix (Demucs stems)");
            if (EqOn && Eq.Count > 0) l.Add("EQ " + Eq.Count + " bands"); if (Mbc > 0) l.Add("multiband compressor");
            return l.Count == 0 ? "nothing selected" : string.Join(", ", l.ToArray());
        }

        public string SerializeEq() { return string.Join(";", Eq.Select(b => b.Type + "," + b.F.ToString(CultureInfo.InvariantCulture) + "," + b.G.ToString(CultureInfo.InvariantCulture) + "," + b.Q.ToString(CultureInfo.InvariantCulture)).ToArray()); }
        public void ParseEq(string s)
        {
            Eq.Clear();
            foreach (var p in (s ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var v = p.Split(','); if (v.Length < 4) continue;
                double f, g, q; int t;
                if (int.TryParse(v[0], out t) && double.TryParse(v[1], NumberStyles.Float, CultureInfo.InvariantCulture, out f) && double.TryParse(v[2], NumberStyles.Float, CultureInfo.InvariantCulture, out g) && double.TryParse(v[3], NumberStyles.Float, CultureInfo.InvariantCulture, out q))
                    Eq.Add(new EqBand { Type = t, F = f, G = g, Q = q });
            }
        }
    }

    public class EqBand
    {
        public int Type;             // 0 peak, 1 low shelf, 2 high shelf, 3 high-pass, 4 low-pass
        public double F = 1000, G, Q = 1;
        public EqBand Clone() { return (EqBand)MemberwiseClone(); }
        public static readonly string[] Names = { "Peak", "Low shelf", "High shelf", "High-pass", "Low-pass" };

        public string Filter()
        {
            string f = F.ToString("0.#", CultureInfo.InvariantCulture), g = G.ToString("0.##", CultureInfo.InvariantCulture), q = Q.ToString("0.###", CultureInfo.InvariantCulture);
            switch (Type)
            {
                case 1: return "lowshelf=f=" + f + ":g=" + g + ":t=q:w=" + q;
                case 2: return "highshelf=f=" + f + ":g=" + g + ":t=q:w=" + q;
                case 3: return "highpass=f=" + f + ":t=q:w=" + q;
                case 4: return "lowpass=f=" + f + ":t=q:w=" + q;
                default: return Math.Abs(G) < 0.05 ? null : "equalizer=f=" + f + ":t=q:w=" + q + ":g=" + g;
            }
        }

        /// Magnitude (dB) at frequency fr (RBJ cookbook biquads, 48 kHz) — for the EQ display.
        public double Response(double fr)
        {
            double fs = 48000, w0 = 2 * Math.PI * F / fs, A = Math.Pow(10, G / 40), al = Math.Sin(w0) / (2 * Q), cs = Math.Cos(w0);
            double b0, b1, b2, a0, a1, a2;
            switch (Type)
            {
                case 1: { double sq = 2 * Math.Sqrt(A) * al; b0 = A * ((A + 1) - (A - 1) * cs + sq); b1 = 2 * A * ((A - 1) - (A + 1) * cs); b2 = A * ((A + 1) - (A - 1) * cs - sq); a0 = (A + 1) + (A - 1) * cs + sq; a1 = -2 * ((A - 1) + (A + 1) * cs); a2 = (A + 1) + (A - 1) * cs - sq; break; }
                case 2: { double sq = 2 * Math.Sqrt(A) * al; b0 = A * ((A + 1) + (A - 1) * cs + sq); b1 = -2 * A * ((A - 1) + (A + 1) * cs); b2 = A * ((A + 1) + (A - 1) * cs - sq); a0 = (A + 1) - (A - 1) * cs + sq; a1 = 2 * ((A - 1) - (A + 1) * cs); a2 = (A + 1) - (A - 1) * cs - sq; break; }
                case 3: b0 = (1 + cs) / 2; b1 = -(1 + cs); b2 = (1 + cs) / 2; a0 = 1 + al; a1 = -2 * cs; a2 = 1 - al; break;
                case 4: b0 = (1 - cs) / 2; b1 = 1 - cs; b2 = (1 - cs) / 2; a0 = 1 + al; a1 = -2 * cs; a2 = 1 - al; break;
                default: b0 = 1 + al * A; b1 = -2 * cs; b2 = 1 - al * A; a0 = 1 + al / A; a1 = -2 * cs; a2 = 1 - al / A; break;
            }
            double w = 2 * Math.PI * fr / fs;
            double cr = Math.Cos(w), ci = -Math.Sin(w), c2r = Math.Cos(2 * w), c2i = -Math.Sin(2 * w);
            double nr = b0 + b1 * cr + b2 * c2r, ni = b1 * ci + b2 * c2i, dr = a0 + a1 * cr + a2 * c2r, di = a1 * ci + a2 * c2i;
            return 10 * Math.Log10((nr * nr + ni * ni) / Math.Max(1e-20, dr * dr + di * di));
        }
    }

    public static class AudioLab
    {
        public static readonly string[] RnnModels = { "sh", "bd", "cb" };
        public static readonly string[] RnnNames = { "General (somnolent-hogwash)", "Voice / speech (beguiling-drafter)", "Noisy rooms (conjoined-burgers)" };

        static string Esc(string p) { return p.Replace("\\", "/").Replace(":", "\\:").Replace("'", "\\'"); }

        /// Restoration filters (before the AI steps): declip, declick / crackle, vinyl, spectral denoise / RNNoise.
        public static string PreChain(AudioLabSettings a, out string error)
        {
            error = null;
            if (a == null || !a.Enabled) return null;
            int k = Math.Max(0, Math.Min(2, a.Strength));
            var c = new List<string>();
            if (a.Vinyl) c.Add("highpass=f=18:poles=2");                                            // rumble
            if (a.Declip) c.Add("adeclip=t=" + new[] { 15, 10, 6 }[k]);
            if (a.Declick || a.Vinyl) { c.Add("adeclick=t=" + new[] { 4, 2.5, 1.5 }[k].ToString(CultureInfo.InvariantCulture)); c.Add("adeclick=w=" + new[] { 30, 55, 80 }[k] + ":o=75:t=" + new[] { 6, 4, 3 }[k]); }   // clicks, then crackle
            if (a.Denoise == 1 || (a.Vinyl && a.Denoise == 0)) c.Add("afftdn=nr=" + new[] { 8, 14, 22 }[k] + ":nf=-" + new[] { 50, 45, 40 }[k] + ":tn=1");
            if (a.Denoise == 2)
            {
                string m = AudioTools.RnnModel(a.RnnModel);
                if (m == null) error = "RNNoise models are not installed (AI Models > RNNoise).";
                else c.Add("arnndn=m='" + Esc(m) + "':mix=" + new[] { 0.7, 0.9, 1.0 }[k].ToString(CultureInfo.InvariantCulture));
            }
            return c.Count == 0 ? null : string.Join(",", c.ToArray());
        }

        static readonly string[] Mbc =
        {
            null,
            "0.005,0.1 6 -47/-47,-30/-30,-20/-24,0/-12 160 | 0.003,0.05 6 -47/-47,-30/-30,-20/-23,0/-12 1200 | 0.001,0.025 6 -47/-47,-30/-30,-20/-23,0/-12 6000 | 0,0.025 6 -47/-47,-30/-30,-20/-24,0/-12 22000",
            "0.005,0.1 6 -47/-40,-34/-34,-17/-33 100 | 0.003,0.05 6 -47/-40,-34/-34,-17/-33 400 | 0.000625,0.0125 6 -47/-40,-34/-34,-15/-33 1600 | 0.0001,0.025 6 -47/-40,-34/-34,-31/-31,-0/-30 6400 | 0,0.025 6 -38/-31,-28/-28,-0/-25 22000",
            "0.003,0.08 6 -60/-45,-40/-30,-20/-18,0/-9 120 | 0.002,0.05 6 -60/-45,-40/-30,-20/-17,0/-9 1000 | 0.001,0.03 6 -60/-45,-40/-30,-20/-17,0/-9 5000 | 0,0.02 6 -60/-45,-40/-30,-20/-18,0/-10 22000",
        };

        /// Mastering (after everything): parametric EQ and multiband compressor (+ limiter).
        public static string PostChain(AudioLabSettings a)
        {
            if (a == null || !a.Enabled) return null;
            var c = new List<string>();
            if (a.EqOn) foreach (var b in a.Eq) { var f = b.Filter(); if (f != null) c.Add(f); }
            if (a.Mbc > 0 && a.Mbc < Mbc.Length) { c.Add("mcompand=args='" + Mbc[a.Mbc] + "'"); c.Add("alimiter=limit=0.95:level=disabled"); }
            return c.Count == 0 ? null : string.Join(",", c.ToArray());
        }

        static string Q(string x) { return Installers.QuoteArg(x); }
        static string F(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
        public static string TempDir { get { string d = Path.Combine(Path.GetTempPath(), "FFmpegForge", "audiolab"); Directory.CreateDirectory(d); return d; } }
        static string Tmp(string ext) { return Path.Combine(TempDir, Guid.NewGuid().ToString("N").Substring(0, 8) + ext); }

        static int Exec(string exe, string args, string work, Action<string> log, Func<bool> cancel)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = work ?? Path.GetTempPath() };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            try { string ff = Path.GetDirectoryName(Runner.FFmpeg); if (!string.IsNullOrEmpty(ff)) psi.EnvironmentVariables["PATH"] = ff + Path.PathSeparator + (psi.EnvironmentVariables["PATH"] ?? ""); } catch { }
            using (var p = new Process { StartInfo = psi })
            {
                var last = new StringBuilder();
                DataReceivedEventHandler h = (o, e) => { if (string.IsNullOrWhiteSpace(e.Data) || RunStatus.Feed(e.Data)) return; lock (last) { last.Clear(); last.Append(e.Data.Trim()); } if (log != null && !e.Data.Contains("%|")) log(e.Data.Trim()); };
                p.OutputDataReceived += h; p.ErrorDataReceived += h;
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                while (!p.WaitForExit(400)) if (cancel()) { try { p.Kill(); } catch { } return -3; }
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        static string Res(string name)
        {
            using (var s = typeof(AudioLab).Assembly.GetManifestResourceStream(name))
            using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
        }

        static string Helper(string root, string name)
        {
            string p = Path.Combine(root, name);
            File.WriteAllText(p, Res(name).Replace("\r\n", "\n"), new UTF8Encoding(false));
            return p;
        }

        static string TrimArgs(ConvSettings s)
        {
            string t = "";
            if (s.TrimStart > 0) t += "-ss " + F(s.TrimStart) + " ";
            if (s.TrimEnd > 0 && s.TrimEnd > s.TrimStart) t += "-to " + F(s.TrimEnd) + " ";
            return t;
        }

        /// AI audio pass (DeepFilterNet, WPE dereverb, AudioSR, AI upmix) → a WAV used as the sound of the export.
        /// Returns null when nothing had to be done or on error (error set).
        public static string Process(Job job, ConvSettings s, Func<bool> cancel, Action<double> progress, Action<string> log, out int channels, out string error)
        {
            error = null; channels = 0;
            var a = s.Lab;
            if (a == null || !a.NeedsPrePass || !job.HasAudio) return null;
            var temps = new List<string>();
            try
            {
                string pre; string perr;
                pre = PreChain(a, out perr);
                if (perr != null && log != null) log(perr);
                string cur = Tmp(".wav"); temps.Add(cur);
                double dur = job.Duration > 0 ? job.Duration : 1;
                string ferr;
                int code = Runner.Run("-hide_banner -nostdin -y -loglevel error -progress pipe:1 -nostats " + TrimArgs(s) + "-i " + Q(job.Path) + " -map 0:a:0 -vn -sn" +
                                      (pre != null ? " -af " + Q(pre) : "") + " -ar 48000 -c:a pcm_s24le " + Q(cur), dur, p => progress(0.1 * p), l => { }, cancel, out ferr);
                if (code != 0 || !File.Exists(cur)) { error = "Audio Lab: the sound could not be read. " + ferr; return null; }
                if (a.Denoise == 3)
                {
                    if (AudioTools.DeepFilter == null) { if (log != null) log("DeepFilterNet is not installed (AI Models): skipped."); }
                    else
                    {
                        if (log != null) log("DeepFilterNet: dialogue clean-up…");
                        string in16 = Tmp(".wav"); temps.Add(in16);
                        Runner.Run("-hide_banner -nostdin -y -loglevel error -i " + Q(cur) + " -c:a pcm_s16le " + Q(in16), dur, p => { }, l => { }, cancel, out ferr);
                        string od = Path.Combine(TempDir, "dfn_" + Guid.NewGuid().ToString("N").Substring(0, 6)); Directory.CreateDirectory(od); temps.Add(od);
                        code = Exec(AudioTools.DeepFilter, "-o " + Q(od) + " " + Q(in16), od, null, cancel);
                        var outF = Directory.GetFiles(od, "*.wav").FirstOrDefault();
                        if (code != 0 || outF == null) { error = "DeepFilterNet failed (code " + code + ")."; return null; }
                        cur = outF;
                    }
                    progress(0.3);
                }
                if (a.Dereverb)
                {
                    if (!AiExtras.Wpe) { if (log != null) log("Dereverberation (WPE) is not installed (AI Models): skipped."); }
                    else
                    {
                        if (log != null) log("Dereverberation (WPE, nara_wpe)…");
                        string o = Tmp(".wav"); temps.Add(o);
                        code = Exec(AiDenoise.Python, "-u " + Q(Helper(AiDenoise.Root, "forge_wpe.py")) + " -i " + Q(cur) + " -o " + Q(o) + " -taps " + new[] { 6, 10, 14 }[Math.Max(0, Math.Min(2, a.Strength))], AiDenoise.Root, log, cancel);
                        if (code != 0 || !File.Exists(o)) { error = "Dereverberation failed (code " + code + ")."; return null; }
                        cur = o;
                    }
                    progress(0.45);
                }
                if (a.AudioSr)
                {
                    if (!AudioTools.AudioSrReady) { if (log != null) log("AudioSR is not installed (AI Models): skipped."); }
                    else
                    {
                        if (log != null) log("AudioSR " + (a.AudioSrModel == 1 ? "speech" : "general") + ": audio super-resolution to 48 kHz (slow, GPU recommended)…");
                        string o = Tmp(".wav"); temps.Add(o);
                        code = Exec(AudioTools.AudioSrPython, "-u " + Q(Helper(AudioTools.AudioSrRoot, "forge_audiosr.py")) + " -i " + Q(cur) + " -o " + Q(o) + " -model " + (a.AudioSrModel == 1 ? "speech" : "basic"), AudioTools.AudioSrRoot, log, cancel);
                        if (code != 0 || !File.Exists(o)) { error = "AudioSR failed (code " + code + ")."; return null; }
                        cur = o;
                    }
                    progress(0.7);
                }
                if (a.AiUpmix)
                {
                    var lay = ChannelLayouts.Get(s.ChLayout);
                    string pan = lay != null ? UpmixPan(lay.Key) : null;
                    if (pan == null) { if (log != null) log("AI upmix: choose a 5.1, 7.1, 5.1.4 or 7.1.4 layout in Audio settings — skipped."); }
                    else if (job.AudioChannels > 2) { if (log != null) log("AI upmix: the source already has " + job.AudioChannels + " channels — skipped."); }
                    else if (!AiExtras.Demucs) { if (log != null) log("AI upmix needs Demucs (AI Models): skipped."); }
                    else
                    {
                        if (log != null) log("AI upmix: separating vocals, drums, bass and other instruments (Demucs)…");
                        string od = Path.Combine(TempDir, "stems_" + Guid.NewGuid().ToString("N").Substring(0, 6)); temps.Add(od);
                        string w16 = Tmp(".wav"); temps.Add(w16);
                        Runner.Run("-hide_banner -nostdin -y -loglevel error -i " + Q(cur) + " -ac 2 -ar 44100 -c:a pcm_s16le " + Q(w16), dur, p => { }, l => { }, cancel, out ferr);
                        code = Exec(AiDenoise.Python, "-u " + Q(Helper(AiDenoise.Root, "forge_demucs.py")) + " -i " + Q(w16) + " -o " + Q(od) + " -stems 4", AiDenoise.Root, log, cancel);
                        string[] st = { "vocals", "drums", "bass", "other" };
                        if (code != 0 || st.Any(n => !File.Exists(Path.Combine(od, n + ".wav")))) { error = "AI upmix: Demucs failed (code " + code + ")."; return null; }
                        string o = Tmp(".wav"); temps.Add(o);
                        string graph = "[3:a]asplit=3[o1][o2][o3];[o2]adelay=15|15[od];[o3]adelay=28|28,aecho=0.8:0.5:40|65:0.25|0.18[ot];[0:a][1:a][2:a][o1][od][ot]amerge=inputs=6," + pan + ",aresample=48000";
                        code = Runner.Run("-hide_banner -nostdin -y -loglevel error -progress pipe:1 -nostats " + string.Join(" ", st.Select(n => "-i " + Q(Path.Combine(od, n + ".wav"))).ToArray()) +
                                          " -filter_complex " + Q(graph) + " -c:a pcm_s24le " + Q(o), dur, p => { }, l => { }, cancel, out ferr);
                        if (code != 0 || !File.Exists(o)) { error = "AI upmix: the multichannel mix could not be written. " + ferr; return null; }
                        cur = o; channels = lay.Count;
                        if (log != null) log("AI upmix: " + lay.Label + " built from the stems (vocals → centre, drums / instruments → front and surrounds, bass → LFE).");
                    }
                }
                progress(1);
                string final = Path.Combine(TempDir, "lab_" + Guid.NewGuid().ToString("N").Substring(0, 8) + Path.GetExtension(cur));
                File.Copy(cur, final, true);
                return final;
            }
            catch (Exception ex) { error = "Audio Lab: " + ex.Message; return null; }
            finally
            {
                foreach (var t in temps) try { if (Directory.Exists(t)) Directory.Delete(t, true); else if (File.Exists(t)) File.Delete(t); } catch { }
            }
        }

        /// Placement of the Demucs stems (c0/c1 vocals, c2/c3 drums, c4/c5 bass, c6/c7 other, c8/c9 other delayed,
        /// c10/c11 other diffuse) for each immersive layout.
        public static string UpmixPan(string key)
        {
            const string FL = "0.25*c0+0.75*c2+0.55*c4+0.85*c6", FR = "0.25*c1+0.75*c3+0.55*c5+0.85*c7", FC = "0.7*c0+0.7*c1", LFE = "0.6*c4+0.6*c5";
            switch (key)
            {
                case "5.1": return "pan=5.1|FL=" + FL + "|FR=" + FR + "|FC=" + FC + "|LFE=" + LFE + "|BL=0.35*c2+0.6*c8+0.3*c10|BR=0.35*c3+0.6*c9+0.3*c11";
                case "7.1": return "pan=7.1|FL=" + FL + "|FR=" + FR + "|FC=" + FC + "|LFE=" + LFE + "|BL=0.25*c2+0.45*c10|BR=0.25*c3+0.45*c11|SL=0.35*c2+0.6*c8|SR=0.35*c3+0.6*c9";
                case "5.1.4": return "pan=5.1.4|FL=" + FL + "|FR=" + FR + "|FC=" + FC + "|LFE=" + LFE + "|SL=0.35*c2+0.6*c8|SR=0.35*c3+0.6*c9|TFL=0.2*c0+0.45*c10|TFR=0.2*c1+0.45*c11|TBL=0.4*c10|TBR=0.4*c11";
                case "7.1.4": return "pan=7.1.4|FL=" + FL + "|FR=" + FR + "|FC=" + FC + "|LFE=" + LFE + "|BL=0.25*c2+0.45*c10|BR=0.25*c3+0.45*c11|SL=0.35*c2+0.6*c8|SR=0.35*c3+0.6*c9|TFL=0.2*c0+0.45*c10|TFR=0.2*c1+0.45*c11|TBL=0.4*c10|TBR=0.4*c11";
            }
            return null;
        }

        // ------------------------------------------------------------------ analysis
        /// Stereo PCM (float, interleaved) of `seconds` from `at`, at `rate` Hz.
        public static float[] Pcm(string path, double at, double seconds, int rate, int channels)
        {
            var psi = new ProcessStartInfo(Runner.FFmpeg, "-hide_banner -nostdin -loglevel error -ss " + F(at) + " -t " + F(seconds) + " -i " + Q(path) + " -map 0:a:0 -vn -ac " + channels + " -ar " + rate + " -f f32le -")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                p.ErrorDataReceived += (s, e) => { }; p.BeginErrorReadLine();
                using (var ms = new MemoryStream()) { p.StandardOutput.BaseStream.CopyTo(ms); p.WaitForExit(30000); var b = ms.ToArray(); var f = new float[b.Length / 4]; Buffer.BlockCopy(b, 0, f, 0, f.Length * 4); return f; }
            }
        }

        /// Average magnitude spectrum (dB) on `bins` log-spaced bands 20 Hz - 20 kHz.
        public static double[] Spectrum(float[] mono, int rate, int bins)
        {
            int n = 8192; var acc = new double[n / 2]; int frames = 0;
            var re = new double[n]; var im = new double[n];
            for (int start = 0; start + n <= mono.Length; start += n / 2)
            {
                for (int i = 0; i < n; i++) { double w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1)); re[i] = mono[start + i] * w; im[i] = 0; }
                Fft(re, im);
                for (int i = 0; i < n / 2; i++) acc[i] += re[i] * re[i] + im[i] * im[i];
                frames++;
            }
            var o = new double[bins];
            if (frames == 0) return o;
            for (int b = 0; b < bins; b++)
            {
                double f0 = 20 * Math.Pow(1000, b / (double)bins), f1 = 20 * Math.Pow(1000, (b + 1) / (double)bins);
                int i0 = Math.Max(1, (int)(f0 * n / rate)), i1 = Math.Max(i0 + 1, (int)(f1 * n / rate));
                double s = 0; for (int i = i0; i < i1 && i < n / 2; i++) s += acc[i];
                o[b] = 10 * Math.Log10(s / Math.Max(1, i1 - i0) / frames / (n * n / 4.0) + 1e-12);
            }
            return o;
        }

        static void Fft(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++) { int bit = n >> 1; for (; (j & bit) != 0; bit >>= 1) j ^= bit; j ^= bit; if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; } }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = i + k + len / 2;
                        double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti; re[a] += tr; im[a] += ti;
                        double nr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = nr;
                    }
                }
            }
        }

        /// CLAP zero-shot classification of the content (AI runtime + transformers): "label score" lines per segment.
        public static string Classify(string path, Action<string> log, Func<bool> cancel, out string error)
        {
            error = null;
            if (!AiExtras.Clap) { error = "CLAP is not installed (AI Models > CLAP)."; return null; }
            string w = Tmp(".wav");
            try
            {
                string ferr;
                if (Runner.Run("-hide_banner -nostdin -y -loglevel error -i " + Q(path) + " -map 0:a:0 -vn -ac 1 -ar 48000 -t 600 -c:a pcm_s16le " + Q(w), 1, p => { }, l => { }, cancel, out ferr) != 0) { error = "The sound could not be read. " + ferr; return null; }
                var sb = new StringBuilder();
                int code = Exec(AiDenoise.Python, "-u " + Q(Helper(AiDenoise.Root, "forge_clap.py")) + " -i " + Q(w), AiDenoise.Root, l => { if (l.StartsWith("SEG ") || l.StartsWith("ALL ")) lock (sb) sb.AppendLine(l); else if (log != null) log(l); }, cancel);
                if (code != 0) { error = "CLAP stopped with code " + code + "."; return null; }
                return sb.ToString();
            }
            finally { try { File.Delete(w); } catch { } }
        }
    }

    /// 4.1 audio tools installed on request (Tools folder): DeepFilterNet, RNNoise models; AudioSR has its own environment.
    public static class AudioTools
    {
        public static string Root { get { return ColorTools.Root; } }
        public static string DeepFilter
        {
            get
            {
                try { if (Directory.Exists(Root)) foreach (var f in Directory.GetFiles(Root, AppPaths.IsWindows ? "deep-filter*.exe" : "deep-filter*")) return f; } catch { }
                return null;
            }
        }
        public static string RnnModel(string key)
        {
            string p = Path.Combine(Root, "rnnoise", (key ?? "sh") + ".rnnn");
            return File.Exists(p) ? p : null;
        }
        public static bool Rnnoise { get { return RnnModel("sh") != null; } }

        public static string AudioSrRoot
        {
            get
            {
                if (AppPaths.Portable) return Path.Combine(AppPaths.AppDir, "AudioSR");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FFmpegForge", "AudioSR");
            }
        }
        public static string AudioSrPython
        {
            get
            {
                foreach (var p in new[] { Path.Combine(AudioSrRoot, "venv", "Scripts", "python.exe"), Path.Combine(AudioSrRoot, "venv", "bin", "python") }) if (File.Exists(p)) return p;
                return null;
            }
        }
        public static bool AudioSrReady { get { return AudioSrPython != null && File.Exists(Path.Combine(AudioSrRoot, "audiosr_ok.txt")); } }
    }
}
