using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 2027.0: the Python runtime shared by the AI engines, installed from any window after a question.
    public static class AiRuntimeSetup
    {
        static readonly object gate = new object();
        /// true when PyTorch and the model loader are there. ask: shows the question on the UI thread.
        public static bool Ensure(string what, Func<string, bool> ask, Action<string> say, Func<bool> cancel, out string error)
        {
            error = null;
            lock (gate)
            {
                if (AiDenoise.Ready && AiDenoise.HasSpandrel) return true; if (!AppPaths.IsWindows) { error = AiUpscale.Missing(); return false; }
                if (!ask(what + " needs the AI runtime of FFmpeg Forge (Python and PyTorch), which is not installed yet.\n\nFFmpeg Forge can install it now in:\n" + AiDenoise.Root + "\n\nDownload: about 3 GB, once, for every AI tool. A console window shows the progress; close it when it says it is finished.\n\nInstall now?")) { error = "the AI runtime is not installed (installation declined)."; return false; }
                try
                {
                    for (int i = 0; i < 2 && !(AiDenoise.Ready && AiDenoise.HasSpandrel); i++)
                    {
                        if (i == 1 && !AiDenoise.Ready) break; Directory.CreateDirectory(AiDenoise.Root); say("Installing the AI runtime (console window)…"); string bat = i == 0 && !AiDenoise.Ready ? AiDenoise.WriteInstaller(AiDenoise.Root) : AiDenoise.WriteModelSupportInstaller(AiDenoise.Root); var p = Installers.RunBatch(bat, AiDenoise.Root, null); if (p != null) while (!p.WaitForExit(400)) if (cancel()) { error = "Cancelled."; return false; }
                    }
                }
                catch (Exception ex) { error = "the installation could not start: " + ex.Message; return false; }
                if (AiDenoise.Ready && AiDenoise.HasSpandrel) return true; error = "the installation of the AI runtime did not finish: see its console window."; return false;
            }
        }
    }

    /// 2027.0: the models of the Stem Studio (BS-RoFormer). Downloaded at the first use from the releases of their authors or of
    /// python-audio-separator, and checked (SHA-256).
    public static class StemModels
    {
        public class M { public string Key, Name, Desc, File, Url, Sha, License; public long Size; public string[] Heads; }
        const string Rel = "https://github.com/nomadkaraoke/python-audio-separator/releases/download/model-configs/";
        public static readonly M[] All =
        {
            new M { Key = "vocals", Name = "Vocals and instrumental", Desc = "Karaoke, a cappella", File = "model_bs_roformer_ep_368_sdr_12.9628.ckpt", Url = Rel + "model_bs_roformer_ep_368_sdr_12.9628.ckpt", Sha = "f6c94864adfb73bbb0ca58ec14d58dd0b364549e9fb61433ae51916f3e2f8d0b", Size = 639317465, License = "no licence stated (viperx / playdasegunda)", Heads = new[] { "Vocals" } },
            new M { Key = "gender", Name = "Male and female voices", Desc = "Separates the singers of a duet", File = "bs_roformer_male_female_by_aufr33_sdr_7.2889.ckpt", Url = Rel + "bs_roformer_male_female_by_aufr33_sdr_7.2889.ckpt", Sha = "3cf11736d1b42a11ae55d8299316585921477dd2a671b24b663660846ca9861b", Size = 527119779, License = "no licence stated (aufr33)", Heads = new[] { "Male voice", "Female voice" } },
            new M { Key = "mega", Name = "Instruments (53 stems)", Desc = "Drums, bass, guitar, synth…", File = "mvsep_mega_model_bs_roformer_53_stems_v1.ckpt", Url = "https://github.com/ZFTurbo/Music-Source-Separation-Training/releases/download/v1.0.21/mvsep_mega_model_bs_roformer_53_stems_v1.ckpt", Sha = "c62820893bbf86d4e734f966bd142d9157cfc8bb8e79e9d8f9ea553f3ff3519f", Size = 1368919887, License = "MIT (ZFTurbo / MVSep)", Heads = Mega53.Select(x => x[1]).ToArray() },
        };
        /// The 53 outputs, in the order of the checkpoint: name of the model, name shown, family (outputs of the same family can hold the same sound).
        public static string[][] Mega53 { get { return mega ?? (mega = MegaList.Split(';').Select(x => x.Split('=')).ToArray()); } } static string[][] mega;
        const string MegaList = "accordion=Accordion=Wind;acoustic-guitar=Acoustic guitar=Guitars;back-vocal=Backing vocals=Voices;banjo=Banjo=Guitars;bass=Bass=Bass;bassoon=Bassoon=Wind;bells=Bells=Percussion;bowed_strings=Bowed strings=Strings;brass=Brass=Wind;cello=Cello=Strings;clarinet=Clarinet=Wind;congas=Congas=Percussion;digital-piano=Digital piano=Keys;dobro=Dobro=Guitars;double-bass=Double bass=Bass;drums=Drums=Drums;electric-guitar=Electric guitar=Guitars;flute=Flute=Wind;french-horn=French horn=Wind;glockenspiel=Glockenspiel=Percussion;guitar=Guitar=Guitars;harmonica=Harmonica=Wind;harp=Harp=Strings;harpsichord=Harpsichord=Keys;hh=Hi-hat=Drums;keys=Keys=Keys;kick=Kick=Drums;lead-vocal=Lead vocal=Voices;mandolin=Mandolin=Guitars;marimba=Marimba=Percussion;oboe=Oboe=Wind;organ=Organ=Keys;percussion=Percussion=Percussion;piano=Piano=Keys;saxophone=Saxophone=Wind;sitar=Sitar=Guitars;snare=Snare=Drums;strings=Strings=Strings;synth=Synth=Synth;tambourine=Tambourine=Percussion;timpani=Timpani=Percussion;toms=Toms=Drums;triangle=Triangle=Percussion;trombone=Trombone=Wind;trumpet=Trumpet=Wind;tuba=Tuba=Wind;ukulele=Ukulele=Guitars;viola=Viola=Strings;violin=Violin=Strings;vocal=All vocals=Voices;wind=All wind=Wind;wind-chimes=Wind chimes=Percussion;woodwind=Woodwind=Wind";
        public static int HeadOf(string id) { return Array.FindIndex(Mega53, x => x[0] == id); }
        static readonly string[][] Holds = { new[] { "vocal", "lead-vocal", "back-vocal" }, new[] { "drums", "kick", "snare", "hh", "toms" }, new[] { "guitar", "acoustic-guitar", "electric-guitar" }, new[] { "bass", "double-bass" }, new[] { "strings", "bowed_strings", "violin", "viola", "cello" }, new[] { "bowed_strings", "violin", "viola", "cello" }, new[] { "keys", "piano", "digital-piano", "organ", "harpsichord" }, new[] { "wind", "woodwind", "brass", "flute", "clarinet", "oboe", "bassoon", "saxophone", "trumpet", "trombone", "tuba", "french-horn" }, new[] { "brass", "trumpet", "trombone", "tuba", "french-horn" }, new[] { "woodwind", "flute", "clarinet", "oboe", "bassoon", "saxophone" }, new[] { "percussion", "congas", "tambourine", "triangle", "bells", "wind-chimes" } };
        /// "Guitar already holds Electric guitar", or null.
        public static string Overlap(ICollection<string> ids) { foreach (var h in Holds) if (ids.Contains(h[0])) { var b = h.Skip(1).FirstOrDefault(ids.Contains); if (b != null) return Mega53[HeadOf(h[0])][1] + " already holds " + Mega53[HeadOf(b)][1].ToLowerInvariant() + ": the same sound is in both."; } return null; }

        public static M Find(string k) { return All.First(m => m.Key == k); }
        public static string Dir { get { string d = Path.Combine(AppPaths.AppDir, "models", "stems"); try { Directory.CreateDirectory(d); string t = Path.Combine(d, ".w"); File.WriteAllText(t, ""); File.Delete(t); return d; } catch { d = Path.Combine(Path.GetDirectoryName(CustomAi.LibraryDir), "stems"); Directory.CreateDirectory(d); return d; } } }
        public static string PathOf(M m) { return Path.Combine(Dir, m.File); }
        public static bool Have(M m) { try { var f = new FileInfo(PathOf(m)); return f.Exists && f.Length == m.Size; } catch { return false; } }
        static readonly object gate = new object();
        public static string Ensure(M m, Action<string, double> progress, Func<bool> cancel, out string error)
        {
            error = null;
            lock (gate)
            {
                string p = PathOf(m), t = p + ".download"; if (Have(m)) return p;
                try
                {
                    try { var di = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(p))); if (di.AvailableFreeSpace < m.Size + (300L << 20)) { error = "there is not enough free space on " + di.Name + " for " + m.Name + " (" + MainForm.FmtSize(m.Size) + ")."; return null; } } catch { }
                    YtDlpSetup.Fetch(m.Url, t, "Downloading " + m.Name, progress, cancel, true); progress("Checking the file", 1); string h = YtDlpSetup.Sha256(t); if (h != m.Sha) { error = "the downloaded " + m.File + " does not have the expected SHA-256: deleted, not used."; return null; }
                    if (File.Exists(p)) File.Delete(p); File.Move(t, p); return p;
                }
                catch (Exception ex) { error = cancel() ? "Cancelled." : m.File + " could not be downloaded (" + ex.Message + "). You can put it by hand in " + Dir + ". Source: " + m.Url; return null; }
                finally { foreach (var x in new[] { t, t + ".part" }) try { if (File.Exists(x)) File.Delete(x); } catch { } }
            }
        }
    }

    public class Stem { public string Name, Id, File; public System.Drawing.Color Color; public double Db; public bool Mute, Solo; public float[] Peak; internal FileStream S; internal float G = 1; public float Meter; }

    /// One song being separated by forge_stems.py: the part at the playhead first. Everything is in a temporary folder.
    public class StemJob : IDisposable
    {
        public const int Rate = 44100, Buckets = 2400; public readonly string Source, Dir; public string MixFile { get { return Path.Combine(Dir, "mix.f32"); } }
        public List<Stem> Stems = new List<Stem>(); public long Frames; public float[] MixPeak; public volatile bool Done, Ready; public volatile string Error, Status = "", Device = ""; public double Speed; bool[] ok; int step = 1; int left; Process proc; volatile bool stop; FileStream mix; public event Action Changed; string outDir; Thread err;
        public double Seconds { get { return Frames / (double)Rate; } }
        public double Progress { get { var o = ok; return o == null || o.Length == 0 ? 0 : 1 - left / (double)o.Length; } }
        public StemJob(string source) { Source = source; Dir = Path.Combine(Path.GetTempPath(), "FFmpegForge-stems", Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(Dir); }
        /// Folders left by a program that was stopped.
        public static void CleanOld() { try { string d = Path.Combine(Path.GetTempPath(), "FFmpegForge-stems"); if (Directory.Exists(d)) foreach (var x in Directory.GetDirectories(d)) if ((DateTime.UtcNow - Directory.GetLastWriteTimeUtc(x)).TotalDays > 1) try { Directory.Delete(x, true); } catch { } } catch { } }
        void Tell() { var c = Changed; if (c != null) c(); }

        public bool Decode(Func<bool> cancel, out string error)
        {
            int c = Runner.Run("-hide_banner -nostdin -y -loglevel error -i " + Installers.QuoteArg(Source) + " -map 0:a:0 -vn -ac 2 -ar " + Rate + " -f f32le " + Installers.QuoteArg(MixFile), 1, p => { }, l => { }, cancel, out error);
            if (c != 0 || !File.Exists(MixFile) || new FileInfo(MixFile).Length < 8 * 2048) { error = "The sound of this file could not be read. " + error; return false; } Frames = new FileInfo(MixFile).Length / 8; mix = Open(MixFile); MixPeak = new float[Buckets]; Peaks(MixFile, MixPeak, 0, Frames); return true;
        }
        static FileStream Open(string f) { return new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 14); }

        /// steps: the "steps" of job.json. names: one per stem, "rest" last.
        public void Start(string steps, List<Stem> stems, double margin, string device)
        {
            End(); stop = false; Done = Ready = false; Error = null; ok = null; Status = "Starting…"; Speed = 0; outDir = Path.Combine(Dir, Guid.NewGuid().ToString("N").Substring(0, 6)); Directory.CreateDirectory(outDir);
            for (int i = 0; i < stems.Count; i++) { stems[i].File = Path.Combine(outDir, (i == stems.Count - 1 ? "rest" : i.ToString()) + ".f32"); stems[i].Peak = new float[Buckets]; }
            string job = Path.Combine(outDir, "job.json"); File.WriteAllText(job, "{\"steps\":" + steps + ",\"margin\":" + margin.ToString(CultureInfo.InvariantCulture) + "}", new UTF8Encoding(false)); Stems = stems;
            string script = Path.Combine(AiDenoise.Root, "forge_stems.py"); using (var r = new StreamReader(typeof(StemJob).Assembly.GetManifestResourceStream("forge_stems.py"), Encoding.UTF8)) File.WriteAllText(script, r.ReadToEnd().Replace("\r\n", "\n"), new UTF8Encoding(false));
            var psi = new ProcessStartInfo(AiDenoise.Python, "-u " + Installers.QuoteArg(script) + " -song " + Installers.QuoteArg(MixFile) + " -out " + Installers.QuoteArg(outDir) + " -job " + Installers.QuoteArg(job) + " -device " + device) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = AiDenoise.Root, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8"; var p = Process.Start(psi); proc = p; string tail = ""; err = new Thread(() => { try { string l; while ((l = p.StandardError.ReadLine()) != null) if (l.Trim().Length > 0) tail = l.Trim(); } catch { } }) { IsBackground = true }; err.Start();
            new Thread(() =>
            {
                try { string l; while ((l = p.StandardOutput.ReadLine()) != null) if (proc == p) Line(l, stems); p.WaitForExit(); } catch { }
                if (proc == p && !Done && Error == null && !stop) { Error = "The separation stopped: " + tail; Tell(); }
            }) { IsBackground = true }.Start(); Tell();
        }

        void Line(string l, List<Stem> stems)
        {
            var w = l.Trim().Split(' ');
            if (w[0] == "OK" && w.Length == 3) { long a = long.Parse(w[1]), b = long.Parse(w[2]); int k = (int)(a / step); if (k < ok.Length && !ok[k]) { ok[k] = true; left--; } foreach (var s in stems) try { Peaks(s.File, s.Peak, Math.Max(0, a - 2205), Math.Min(Frames, b + 2205)); } catch { } }
            else if (w[0] == "READY") { step = int.Parse(w[3]); left = int.Parse(w[2]); ok = new bool[left]; lock (this) foreach (var s in stems) s.S = Open(s.File); Ready = true; Status = "Separating…"; }
            else if (w[0] == "SPEED") Speed = double.Parse(w[1], CultureInfo.InvariantCulture);
            else if (w[0] == "DEVICE") Device = l.Substring(7); else if (w[0] == "LOADING") Status = "Loading the model…"; else if (w[0] == "DONE") { Done = true; Status = "Separated"; } else if (w[0] == "ERROR") Error = l.Substring(6); else return; Tell();
        }
        /// The playhead: that part is separated first.
        public void Head(long frame) { try { var p = proc; if (p != null && !Done && !p.HasExited) p.StandardInput.WriteLine("P " + frame); } catch { } }
        public bool Has(long f) { var o = ok; if (!Ready || o == null) return false; int k = (int)(f / step); return k >= o.Length || (k >= 0 && o[k]); }
        /// Separated parts for the drawing: 0..1.
        public bool HasAt(double x) { return Has((long)(x * Frames)); }

        static void Peaks(string file, float[] pk, long a, long b)
        {
            using (var s = Open(file))
            {
                long n = s.Length / 8; double per = n / (double)Buckets; int k0 = (int)(a / per), k1 = (int)Math.Min(Buckets - 1, b / per); a = (long)(k0 * per); s.Position = a * 8; var buf = new byte[1 << 16]; var f = new float[1 << 14]; long at = a, end = Math.Min(n, (long)((k1 + 1) * per) + 1); var m = new float[k1 - k0 + 1]; int got;
                while (at < end && (got = s.Read(buf, 0, buf.Length)) > 0) { Buffer.BlockCopy(buf, 0, f, 0, got); for (int i = 0; i + 1 < got / 4; i += 2, at++) { int k = (int)(at / per) - k0; if (k < 0 || k >= m.Length) continue; float v = Math.Max(Math.Abs(f[i]), Math.Abs(f[i + 1])); if (v > m[k]) m[k] = v; } }
                for (int i = 0; i < m.Length; i++) pk[k0 + i] = m[i];
            }
        }

        static bool ReadAt(FileStream s, long frame, float[] f, byte[] b, int frames) { Array.Clear(b, 0, frames * 8); if (s == null) return false; lock (s) { if (frame * 8 >= s.Length) { Array.Clear(f, 0, frames * 2); return false; } s.Position = frame * 8; int g = 0, n; while (g < frames * 8 && (n = s.Read(b, g, frames * 8 - g)) > 0) g += n; } Buffer.BlockCopy(b, 0, f, 0, frames * 8); return true; }
        /// The mix the user hears, from frame on. raw = the song as it is. The gains slide so that Solo and Mute do not click.
        public void Mix(long frame, float[] o, int frames, bool raw, float[] tmp, byte[] b, bool smooth = true)
        {
            Array.Clear(o, 0, frames * 2); var st = Stems; bool solo = st.Any(s => s.Solo); if (raw || !Ready) { ReadAt(mix, frame, tmp, b, frames); Array.Copy(tmp, o, frames * 2); return; }
            foreach (var s in st)
            {
                float g = s.Mute || (solo && !s.Solo) ? 0 : (float)Math.Pow(10, s.Db / 20), g0 = smooth ? s.G : g; s.G = g; if (g == 0 && g0 == 0) { s.Meter *= 0.7f; continue; } if (!ReadAt(s.S, frame, tmp, b, frames)) continue; float pk = 0; int r = Math.Min(frames, 700);
                for (int i = 0; i < frames; i++) { float q = i < r ? g0 + (g - g0) * i / r : g; float x = tmp[i * 2] * q, y = tmp[i * 2 + 1] * q; o[i * 2] += x; o[i * 2 + 1] += y; float a = Math.Max(Math.Abs(x), Math.Abs(y)); if (a > pk) pk = a; } s.Meter = Math.Max(pk, s.Meter * 0.8f);
            }
        }

        public void End()
        {
            stop = true; var p = proc; proc = null; if (p != null) { try { if (!p.HasExited) { p.StandardInput.WriteLine("Q"); if (!p.WaitForExit(150)) p.Kill(); p.WaitForExit(3000); } } catch { } p.Dispose(); } lock (this) foreach (var s in Stems) { var f = s.S; s.S = null; if (f != null) lock (f) f.Dispose(); } if (outDir != null) { string d = outDir; outDir = null; try { Directory.Delete(d, true); } catch { } } Ready = false; ok = null;
        }
        public void Dispose() { End(); if (mix != null) lock (mix) mix.Dispose(); mix = null; try { Directory.Delete(Dir, true); } catch { } }

        // ---- export
        public static readonly string[] Formats = { "WAV 24-bit", "WAV 32-bit float", "FLAC 24-bit", "MP3 320 kb/s", "M4A (AAC 320 kb/s)" };
        static readonly string[] ext = { ".wav", ".wav", ".flac", ".mp3", ".m4a" }, enc = { "-c:a pcm_s24le", "-c:a pcm_f32le", "-c:a flac -sample_fmt s32", "-c:a libmp3lame -b:a 320k", "-c:a aac -b:a 320k" };
        static bool Encode(string raw, int format, int rate, string dest, Func<bool> cancel, out string error) { return Runner.Run("-hide_banner -nostdin -y -loglevel error -f f32le -ar " + Rate + " -ac 2 -i " + Installers.QuoteArg(raw) + " " + (rate > 0 && rate != Rate ? "-ar " + rate + " " : "") + enc[format] + " " + Installers.QuoteArg(dest), 1, p => { }, l => { }, cancel, out error) == 0; }
        /// Writes the chosen stems in a folder, and the mix when asked. Returns the folder or null.
        public string Export(string parent, IList<Stem> which, bool levels, bool mixToo, int format, int rate, Action<string, double> say, Func<bool> cancel, out string error)
        {
            error = null; string name = Path.GetFileNameWithoutExtension(Source), dir = Path.Combine(parent, name + " (stems)"); for (int n = 2; Directory.Exists(dir); n++) dir = Path.Combine(parent, name + " (stems " + n + ")"); Directory.CreateDirectory(dir); int total = which.Count + (mixToo ? 1 : 0), at = 0; string tmp = Path.Combine(Dir, "export.f32");
            foreach (var s in which)
            {
                say(s.Name, at++ / (double)total); string raw = s.File; if (levels && Math.Abs(s.Db) > 0.01) { Gain(raw, tmp, (float)Math.Pow(10, s.Db / 20)); raw = tmp; } if (!Encode(raw, format, rate, Path.Combine(dir, name + " - " + s.Name + ext[format]), cancel, out error)) return null;
            }
            if (mixToo)
            {
                say("Mix", at / (double)total); const int N = 8192; var o = new float[N * 2]; var t = new float[N * 2]; var b = new byte[N * 8]; var keep = Stems.Select(s => s.G).ToArray(); using (var f = File.Create(tmp)) for (long p = 0; p < Frames; p += N) { if (cancel()) { error = "Cancelled."; return null; } int n = (int)Math.Min(N, Frames - p); Mix(p, o, n, false, t, b, false); Buffer.BlockCopy(o, 0, b, 0, n * 8); f.Write(b, 0, n * 8); }
                for (int i = 0; i < keep.Length; i++) Stems[i].G = keep[i]; if (!Encode(tmp, format, rate, Path.Combine(dir, name + " - My mix" + ext[format]), cancel, out error)) return null;
            }
            try { File.Delete(tmp); } catch { } say("", 1); return dir;
        }
        static void Gain(string a, string b, float g) { var q = new byte[1 << 16]; var f = new float[1 << 14]; using (var i = Open(a)) using (var o = File.Create(b)) { int n; while ((n = i.Read(q, 0, q.Length)) > 0) { Buffer.BlockCopy(q, 0, f, 0, n); for (int k = 0; k < n / 4; k++) f[k] *= g; Buffer.BlockCopy(f, 0, q, 0, n); o.Write(q, 0, n); } } }
    }

    /// Sound of the Stem Studio for LiveSound: 16-bit stereo, waits when the part at the playhead is not separated yet.
    class StemPlayer : Stream
    {
        readonly StemJob j; long pos; public volatile bool Raw, Waiting, Ended; readonly float[] o = new float[4800], t = new float[4800]; readonly byte[] b = new byte[4800 * 4]; public volatile bool Stop;
        public StemPlayer(StemJob j, long from) { this.j = j; pos = from; }
        public long Pos { get { return Interlocked.Read(ref pos); } }
        public void Seek_(long f) { Interlocked.Exchange(ref pos, Math.Max(0, Math.Min(j.Frames, f))); j.Head(Pos); }
        public override int Read(byte[] d, int off, int count)
        {
            int n = Math.Min(count / 4, 2400); long p = Pos; if (Stop || p >= j.Frames) { Ended = true; return 0; }
            if (!Raw && !(j.Has(p) && j.Has(p + n))) { Waiting = true; Array.Clear(d, off, n * 4); if (p % 7 == 0) j.Head(p); return n * 4; } Waiting = false; j.Mix(p, o, n, Raw, t, b);
            for (int i = 0; i < n * 2; i++) { float x = o[i]; if (x > 0.95f) x = 0.95f + (float)Math.Tanh((x - 0.95f) * 8) * 0.05f; else if (x < -0.95f) x = -0.95f + (float)Math.Tanh((x + 0.95f) * 8) * 0.05f; short q = (short)(x * 32767); d[off + i * 2] = (byte)q; d[off + i * 2 + 1] = (byte)(q >> 8); }
            Interlocked.CompareExchange(ref pos, p + n, p); return n * 4;
        }
        public override bool CanRead { get { return true; } } public override bool CanSeek { get { return false; } } public override bool CanWrite { get { return false; } } public override long Length { get { return 0; } } public override long Position { get { return 0; } set { } } public override void Flush() { } public override long Seek(long o, SeekOrigin s) { return 0; } public override void SetLength(long v) { } public override void Write(byte[] a, int o, int c) { }
    }
}
