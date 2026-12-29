using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    /// 4.1: extra AI engines installed into the AI runtime (the AI Denoiser's Python environment):
    /// Demucs (audio separation), Whisper (transcription), CodeFormer / GFPGAN (faces), colorization (ECCV16)
    /// and the Real-ESRGAN models. Nothing is bundled: install_ai_extras.bat downloads them on request.
    public static class AiExtras
    {
        public const string CodeFormerUrl = "https://github.com/sczhou/CodeFormer/releases/download/v0.1.0/codeformer.pth";
        public const string GfpganUrl = "https://github.com/TencentARC/GFPGAN/releases/download/v1.3.0/GFPGANv1.4.pth";
        public const string ColorUrl = "https://colorizers.s3.us-east-2.amazonaws.com/colorization_release_v2-9b330a0b.pth";
        public static readonly string[] EsrganFiles = { "RealESRGAN_x4plus.pth", "RealESRGAN_x4plus_anime_6B.pth" };

        public static string WeightsDir { get { return Path.Combine(CustomAi.LibraryDir, "restore-weights"); } }

        static bool Pkg(string name)
        {
            try
            {
                string root = AiDenoise.Root;
                foreach (var sp in new[] { Path.Combine(root, "venv", "Lib", "site-packages") }
                         .Concat(Directory.Exists(Path.Combine(root, "venv", "lib")) ? Directory.GetDirectories(Path.Combine(root, "venv", "lib")).Select(d => Path.Combine(d, "site-packages")) : new string[0]))
                    if (Directory.Exists(Path.Combine(sp, name)) || File.Exists(Path.Combine(sp, name))) return true;
            }
            catch { }
            return false;
        }

        static bool Big(string f, long min) { try { var i = new FileInfo(f); return i.Exists && i.Length > min; } catch { return false; } }

        public static bool Runtime { get { return AiDenoise.Python != null; } }
        public static bool Demucs { get { return Runtime && Pkg("demucs"); } }
        public static bool Whisper { get { return Runtime && Pkg("whisper"); } }
        public static bool FaceLibs { get { return Runtime && Pkg("facexlib") && Pkg("cv2") && AiDenoise.HasSpandrel; } }
        public static bool CodeFormer { get { return FaceLibs && Pkg("spandrel_extra_arches") && Big(Path.Combine(WeightsDir, "codeformer.pth"), 100000000); } }
        public static bool Gfpgan { get { return FaceLibs && Big(Path.Combine(WeightsDir, "GFPGANv1.4.pth"), 100000000); } }
        public static bool Colorize { get { return Runtime && Pkg("cv2") && Big(Path.Combine(WeightsDir, "colorization_release_v2-9b330a0b.pth"), 50000000); } }
        public static bool Wpe { get { return Runtime && Pkg("nara_wpe") && Pkg("soundfile.py"); } }
        public static bool Clap { get { return Runtime && Pkg("transformers"); } }
        public static bool Vision { get { return Runtime && Pkg("cv2") && ContribCv(); } }
        static bool ContribCv()
        {
            try
            {
                string root = Path.Combine(AiDenoise.Root, "venv");
                foreach (var sp in new[] { Path.Combine(root, "Lib", "site-packages") }.Concat(Directory.Exists(Path.Combine(root, "lib")) ? Directory.GetDirectories(Path.Combine(root, "lib")).Select(d => Path.Combine(d, "site-packages")) : new string[0]))
                    if (Directory.Exists(sp) && Directory.GetDirectories(sp, "opencv_contrib_python*").Length > 0) return true;
            }
            catch { }
            return false;
        }
        public static bool Esrgan { get { return EsrganFiles.Any(f => Big(Path.Combine(CustomAi.LibraryDir, f), 10000000)); } }

        // ---- 4.2 models ----
        public static readonly string[] SrFiles = {
            "SwinIR-L x4 - real-world photos and video (003_realSR_GAN).pth", "SwinIR-M x1 - colour denoising (noise 25).pth",
            "HAT x4 - real-world GAN, sharper (Real_HAT_GAN_sharper).pth", "DAT x4 - super-resolution (DAT_x4).pth" };
        public static readonly string[] VsrWeights = {
            "basicvsr_plusplus_c64n7_8x1_600k_reds4_20210217-db622b2f.pth", "basicvsr_plusplus_c128n25_ntire_decompress_track1_20210223-7b2eba02.pth",
            "realbasicvsr_c64b20_1x30x8_lr5e-5_150k_reds_20211104-52f77c2c.pth" };
        /// library scripts of the temporal models: (script name, weights it needs)
        public static readonly string[][] VsrScripts = {
            new[] { "BasicVSR++ x4 - temporal video upscale (REDS).py", VsrWeights[0] },
            new[] { "BasicVSR++ x1 - compressed video restoration (NTIRE 2021).py", VsrWeights[1] },
            new[] { "RealBasicVSR x4 - degraded video restoration and upscale.py", VsrWeights[2] } };
        static bool HasSr(string f) { return Big(Path.Combine(CustomAi.LibraryDir, f), 10000000); }
        public static bool SwinIR { get { return HasSr(SrFiles[0]) || HasSr(SrFiles[1]); } }
        public static bool Hat { get { return HasSr(SrFiles[2]); } }
        public static bool Dat { get { return HasSr(SrFiles[3]); } }
        public static bool BasicVsrPP { get { return Big(Path.Combine(WeightsDir, VsrWeights[0]), 10000000) || Big(Path.Combine(WeightsDir, VsrWeights[1]), 10000000); } }
        public static bool RealBasicVsr { get { return Big(Path.Combine(WeightsDir, VsrWeights[2]), 10000000); } }
        public static string FilmFile { get { return Path.Combine(WeightsDir, "film_net_fp32.pt"); } }
        public static string LamaFile { get { return Path.Combine(WeightsDir, "big-lama.pt"); } }
        public static string BiRefNetFile { get { return Path.Combine(WeightsDir, "BiRefNet-general-epoch_244.pth"); } }
        public static string Sam2File { get { return Path.Combine(WeightsDir, "sam2.1_hiera_base_plus.pt"); } }
        public static string BiRefNetDir { get { return Path.Combine(AiDenoise.Root, "birefnet"); } }
        public static string Sam2Dir { get { return Path.Combine(AiDenoise.Root, "sam2"); } }
        public static string ProPainterDir { get { return Path.Combine(AiDenoise.Root, "propainter"); } }
        public static bool Film { get { return Big(FilmFile, 100000000); } }
        public static bool Lama { get { return Big(LamaFile, 100000000); } }
        public static bool Gmfss { get { return Runtime && Pkg("vsgmfss_fortuna"); } }
        public static bool BiRefNet { get { return Runtime && Pkg("kornia") && File.Exists(Path.Combine(BiRefNetDir, "models", "birefnet.py")) && Big(BiRefNetFile, 100000000); } }
        public static bool Sam2 { get { return Runtime && Pkg("hydra") && File.Exists(Path.Combine(Sam2Dir, "sam2", "build_sam.py")) && Big(Sam2File, 100000000); } }
        public static bool ProPainter { get { return Runtime && Pkg("cv2") && Pkg("imageio") && File.Exists(Path.Combine(ProPainterDir, "inference_propainter.py")) && Big(Path.Combine(ProPainterDir, "weights", "ProPainter.pth"), 100000000); } }

        /// 4.2: the library scripts of BasicVSR++ / RealBasicVSR are written next to their weights' folder once the weights
        /// are installed (and rewritten if an older version is there).
        public static void SyncLibraryScripts()
        {
            foreach (var sc in VsrScripts)
            {
                try
                {
                    if (!Big(Path.Combine(WeightsDir, sc[1]), 10000000)) continue;
                    string path = Path.Combine(CustomAi.LibraryDir, sc[0]);
                    string want = Res("lib:" + sc[0]).Replace("\r\n", "\n");
                    if (!File.Exists(path) || File.ReadAllText(path) != want) File.WriteAllText(path, want, new UTF8Encoding(false));
                }
                catch { }
            }
        }

        /// install_ai_extras.bat <what> "<models\custom>": what = demucs | whisper | faces | colorize | realesrgan | wpe | clap
        public static Process Install(string what)
        {
            string root = AiDenoise.Root;
            string bat = Installers.Prepare("install_ai_extras.bat", root);
            return Installers.RunBatch(bat, root, what + " " + Installers.QuoteArg(CustomAi.LibraryDir));
        }

        /// Removes the packages / model files of one extra (the AI runtime itself stays).
        public static string Uninstall(string what)
        {
            try
            {
                Func<string, string> del = f => { try { if (File.Exists(f)) File.Delete(f); } catch (Exception ex) { return ex.Message; } return null; };
                string[] pkgs = null;
                switch (what)
                {
                    case "demucs": pkgs = new[] { "demucs" }; break;
                    case "whisper": pkgs = new[] { "openai-whisper" }; break;
                    case "wpe": pkgs = new[] { "nara_wpe" }; break;
                    case "clap": pkgs = new[] { "transformers" }; break;
                    case "vision": pkgs = new[] { "opencv-contrib-python-headless" }; del(VisionAi.RvmFile); break;
                    case "codeformer": del(Path.Combine(WeightsDir, "codeformer.pth")); break;
                    case "gfpgan": del(Path.Combine(WeightsDir, "GFPGANv1.4.pth")); break;
                    case "colorize": del(Path.Combine(WeightsDir, "colorization_release_v2-9b330a0b.pth")); break;
                    case "realesrgan": foreach (var f in EsrganFiles) del(Path.Combine(CustomAi.LibraryDir, f)); break;
                    case "swinir": del(Path.Combine(CustomAi.LibraryDir, SrFiles[0])); del(Path.Combine(CustomAi.LibraryDir, SrFiles[1])); break;
                    case "hat": del(Path.Combine(CustomAi.LibraryDir, SrFiles[2])); break;
                    case "dat": del(Path.Combine(CustomAi.LibraryDir, SrFiles[3])); break;
                    case "basicvsrpp": for (int i = 0; i < 2; i++) { del(Path.Combine(WeightsDir, VsrWeights[i])); del(Path.Combine(CustomAi.LibraryDir, VsrScripts[i][0])); } break;
                    case "realbasicvsr": del(Path.Combine(WeightsDir, VsrWeights[2])); del(Path.Combine(CustomAi.LibraryDir, VsrScripts[2][0])); break;
                    case "film": del(FilmFile); break;
                    case "lama": del(LamaFile); break;
                    case "deblur": del(RestormerFile); break;
                    case "gmfss": pkgs = new[] { "vsgmfss_fortuna" }; break;
                    case "birefnet": del(BiRefNetFile); try { if (Directory.Exists(BiRefNetDir)) Directory.Delete(BiRefNetDir, true); } catch (Exception ex) { return ex.Message; } break;
                    case "sam2": del(Sam2File); try { if (Directory.Exists(Sam2Dir)) Directory.Delete(Sam2Dir, true); } catch (Exception ex) { return ex.Message; } break;
                    case "propainter": try { if (Directory.Exists(ProPainterDir)) Directory.Delete(ProPainterDir, true); } catch (Exception ex) { return ex.Message; } break;
                }
                if (pkgs != null)
                {
                    string uv = Path.Combine(AiDenoise.Root, "uv", AppPaths.IsWindows ? "uv.exe" : "uv");
                    if (!File.Exists(uv) || AiDenoise.Python == null) return "uv / the AI runtime was not found.";
                    var psi = new ProcessStartInfo(uv, "pip uninstall --python " + Installers.QuoteArg(AiDenoise.Python) + " " + string.Join(" ", pkgs))
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = AiDenoise.Root };
                    using (var p = Process.Start(psi)) { string e = p.StandardError.ReadToEnd(); p.WaitForExit(120000); if (p.ExitCode != 0) return e.Trim(); }
                }
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        static string Res(string name)
        {
            using (var s = typeof(AiExtras).Assembly.GetManifestResourceStream(name))
            using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
        }

        /// Writes the restoration script (colorization and / or face restoration) into the Python / ONNX AI library
        /// and returns its library name.
        public static string WriteRestoreScript(bool colorize, string faces, out string error)
        {
            return WriteRestoreScript(colorize, faces, false, false, 0, out error);
        }

        public static string RestormerFile { get { return Path.Combine(WeightsDir, "restormer_motion_deblurring.pth"); } }
        public static bool Deblur { get { return Runtime && Pkg("spandrel_extra_arches") && Big(RestormerFile, 50000000); } }

        /// 4.2 Restoration Studio 2.0: deblur (Restormer), face tracking and temporal consistency added.
        public static string WriteRestoreScript(bool colorize, string faces, bool deblur, bool faceTrack, double consistency, out string error) { return WriteRestoreScript(colorize, faces, deblur, faceTrack, consistency, 0, out error); }

        /// 5.0: identity = Forge Face Preserve (0 = off, 1 = strictest).
        public static string WriteRestoreScript(bool colorize, string faces, bool deblur, bool faceTrack, double consistency, double identity, out string error)
        {
            error = null;
            if (!Runtime) { error = "the AI runtime is not installed (AI Models > AI runtime)."; return null; }
            if (colorize && !Colorize) { error = "colorization is not installed (AI Models > Colorization)."; colorize = false; }
            if (faces == "codeformer" && !CodeFormer) { error = "CodeFormer is not installed (AI Models > CodeFormer)."; faces = null; }
            if (faces == "gfpgan" && !Gfpgan) { error = "GFPGAN is not installed (AI Models > GFPGAN)."; faces = null; }
            if (deblur && !Deblur) { error = "AI Deblur (Restormer) is not installed (AI Models > Restormer)."; deblur = false; }
            if (consistency > 0 && !Pkg("cv2")) { error = "temporal consistency needs OpenCV (AI Models > Vision tools)."; consistency = 0; }
            if (faces == null) faceTrack = false;
            if (!colorize && faces == null && !deblur && consistency <= 0) return null;
            string name = "forge_restore" + (colorize ? "_colorize" : "") + (deblur ? "_deblur" : "") + (faces != null ? "_" + faces : "") + (faceTrack ? "_tracked" : "") +
                          (consistency > 0 ? "_tc" + ((int)Math.Round(consistency * 10)).ToString(System.Globalization.CultureInfo.InvariantCulture) : "") + (faces != null && identity > 0 ? "_id" + (int)Math.Round(identity * 10) : "") + ".py";
            string text = Res("forge_restore.py").Replace("COLORIZE = False", "COLORIZE = " + (colorize ? "True" : "False"))
                                                  .Replace("FACES = None", "FACES = " + (faces == null ? "None" : "'" + faces + "'"))
                                                  .Replace("DEBLUR = False", "DEBLUR = " + (deblur ? "True" : "False"))
                                                  .Replace("FACE_TRACK = False", "FACE_TRACK = " + (faceTrack ? "True" : "False"))
                                                  .Replace("IDENTITY = 0.0", "IDENTITY = " + (faces != null ? identity : 0).ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture))
                                                  .Replace("CONSISTENCY = 0.0", "CONSISTENCY = " + consistency.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture));
            try
            {
                File.WriteAllText(Path.Combine(CustomAi.LibraryDir, name), text.Replace("\r\n", "\n"), new UTF8Encoding(false));
                return name;
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        static string Q(string x) { return "\"" + x + "\""; }

        static ProcessStartInfo Py(string args, string work)
        {
            var psi = new ProcessStartInfo(AiDenoise.Python, args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = work
            };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            try
            {
                string ffdir = Path.GetDirectoryName(Runner.FFmpeg);
                if (!string.IsNullOrEmpty(ffdir)) psi.EnvironmentVariables["PATH"] = ffdir + Path.PathSeparator + (psi.EnvironmentVariables["PATH"] ?? "");
            }
            catch { }
            return psi;
        }

        static int RunLogged(ProcessStartInfo psi, Action<string> log, Func<bool> cancel)
        {
            using (var p = new Process { StartInfo = psi })
            {
                DataReceivedEventHandler h = (o, e) => { if (!string.IsNullOrWhiteSpace(e.Data) && !RunStatus.Feed(e.Data)) log(e.Data.Trim()); };
                p.OutputDataReceived += h; p.ErrorDataReceived += h;
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                while (!p.WaitForExit(500)) if (cancel()) { try { p.Kill(); } catch { } return -3; }
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        /// Audio to a 44.1 kHz stereo WAV in the temp folder (Demucs / Whisper read it without any codec issue).
        static string ToWav(string src, int rate, int ch, out string err)
        {
            string w = Path.Combine(Path.GetTempPath(), "FFmpegForge-ai-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".wav");
            int code = Runner.Run("-hide_banner -nostdin -y -loglevel error -i " + Q(src) + " -map 0:a:0 -vn -ac " + ch + " -ar " + rate + " -c:a pcm_s16le " + Q(w), 1, p => { }, l => { }, () => false, out err);
            return code == 0 && File.Exists(w) ? w : null;
        }

        /// Demucs: two stems (vocals / accompaniment), four (vocals, drums, bass, other) or six (+ guitar, piano, htdemucs_6s),
        /// as WAV files in a folder next to the source — or (mode 3 / 4) the stems remixed in 7.1 / 7.1.6.
        /// mode: 0 two stems, 1 four, 2 six, 3 remix 7.1, 4 remix 7.1.6 (vocals first). remixFormat: see DemucsRemix.Mix.
        public static string Separate(string src, int mode, int remixFormat, bool keepStems, Action<string> log, Func<bool> cancel, out string error)
        {
            error = null;
            string wav = ToWav(src, 44100, 2, out error);
            if (wav == null) { error = "The audio could not be read. " + error; return null; }
            string outRoot = Path.Combine(Path.GetTempPath(), "FFmpegForge-demucs-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                string helper = Path.Combine(AiDenoise.Root, "forge_demucs.py");
                File.WriteAllText(helper, Res("forge_demucs.py").Replace("\r\n", "\n"), new UTF8Encoding(false));
                int stems = mode == 0 ? 2 : mode == 1 ? 4 : 6;
                string model = stems == 6 ? "htdemucs_6s" : "htdemucs";
                int code = RunLogged(Py("-u " + Q(helper) + " -i " + Q(wav) + " -o " + Q(outRoot) + " -stems " + stems + " -model " + model, AiDenoise.Root), log, cancel);
                if (code != 0 && stems == 6 && code != -3)
                {
                    log("htdemucs_6s could not run — using the 4-stem model (guitar and piano stay in 'other').");
                    code = RunLogged(Py("-u " + Q(helper) + " -i " + Q(wav) + " -o " + Q(outRoot) + " -stems 4 -model htdemucs", AiDenoise.Root), log, cancel);
                }
                if (code != 0) { error = code == -3 ? "Cancelled." : "Demucs stopped with code " + code + "."; return null; }
                var files = Directory.GetFiles(outRoot, "*.wav", SearchOption.AllDirectories);
                string result = null;
                if (mode >= 3)
                {
                    var map = files.ToDictionary(f => Path.GetFileNameWithoutExtension(f).ToLowerInvariant(), f => f);
                    if (mode == 4 && map.ContainsKey("other")) SplitOther(map, outRoot, log, cancel);      // 2027.0: synth and strings on their own
                    result = DemucsRemix.Mix(map, src, mode == 4 ? DemucsRemix.Bed716 : DemucsRemix.Bed71, remixFormat, log, cancel, out error);
                    if (result == null) return null;
                    if (!keepStems) return result;
                }
                string dest = Path.Combine(Path.GetDirectoryName(src), Path.GetFileNameWithoutExtension(src) + " (stems)");
                for (int n = 2; Directory.Exists(dest); n++) dest = Path.Combine(Path.GetDirectoryName(src), Path.GetFileNameWithoutExtension(src) + " (stems " + n + ")");
                Directory.CreateDirectory(dest);
                foreach (var f in files)
                    File.Move(f, Path.Combine(dest, Path.GetFileNameWithoutExtension(src) + " - " + Path.GetFileName(f)));
                return result != null ? result + "  (stems: " + dest + ")" : dest;
            }
            finally { try { File.Delete(wav); } catch { } try { Directory.Delete(outRoot, true); } catch { } }
        }

        /// 2027.0: Demucs has no synth and no strings: they are taken out of its "other" stem with the 53-stem model of the Stem Studio
        /// (downloaded at the first use). When that is not possible they stay in the other instruments and the remix goes on.
        static void SplitOther(Dictionary<string, string> map, string dir, Action<string> log, Func<bool> cancel)
        {
            string err; double last = -1; var m = StemModels.Find("mega"); if (!StemModels.Have(m)) log("Synth and strings: the 53-stem model is downloaded first, once (" + MainForm.FmtSize(m.Size) + ").");
            string model = StemModels.Ensure(m, (t, p) => { if (p - last >= 0.1 || p >= 1) { last = p; log(t + "  " + (int)(p * 100) + " %"); } }, cancel, out err); if (model == null) { if (!cancel()) log("Synth and strings stay with the other instruments: " + err); return; }
            string raw = Path.Combine(dir, "other.f32"), o = Path.Combine(dir, "split"), job = Path.Combine(dir, "split.json"), script = Path.Combine(AiDenoise.Root, "forge_stems.py"); log("Taking the synth and the strings out of the other instruments…");
            if (Runner.Run("-hide_banner -nostdin -y -loglevel error -i " + Q(map["other"]) + " -ac 2 -ar 44100 -f f32le " + Q(raw), 1, p => { }, l => { }, cancel, out err) != 0) { log("Synth and strings stay with the other instruments. " + err); return; }
            File.WriteAllText(script, Res("forge_stems.py").Replace("\r\n", "\n"), new UTF8Encoding(false)); File.WriteAllText(job, "{\"steps\":[{\"model\":\"" + model.Replace("\\", "\\\\") + "\",\"kind\":\"mega\",\"heads\":[" + StemModels.HeadOf("synth") + "," + StemModels.HeadOf("strings") + "]}],\"margin\":2.0}", new UTF8Encoding(false));
            int code = RunLogged(Py("-u " + Q(script) + " -song " + Q(raw) + " -out " + Q(o) + " -job " + Q(job) + " -wait 0", AiDenoise.Root), l => { if (!l.StartsWith("OK ") && !l.StartsWith("SPEED ") && !l.StartsWith("READY ")) log("  " + l); }, cancel); if (code != 0) { if (code != -3) log("Synth and strings stay with the other instruments."); return; }
            var w = new[] { "synth", "strings", "other" }; var f = new[] { "0", "1", "rest" }; var got = new string[3]; for (int i = 0; i < 3; i++) { got[i] = Path.Combine(dir, "split " + w[i] + ".wav"); if (Runner.Run("-hide_banner -nostdin -y -loglevel error -f f32le -ar 44100 -ac 2 -i " + Q(Path.Combine(o, f[i] + ".f32")) + " -c:a pcm_f32le " + Q(got[i]), 1, p => { }, l => { }, cancel, out err) != 0) return; }
            for (int i = 0; i < 3; i++) map[w[i]] = got[i];
        }

        public static string Separate(string src, bool four, Action<string> log, Func<bool> cancel, out string error) { return Separate(src, four ? 1 : 0, 0, false, log, cancel, out error); }

        /// Whisper: subtitles (.srt) next to the source. model: tiny, base, small, medium, large-v3, turbo.
        public static string Transcribe(string src, string model, string language, bool translate, Action<string> log, Func<bool> cancel, out string error)
        {
            error = null;
            string wav = ToWav(src, 16000, 1, out error);
            if (wav == null) { error = "The audio could not be read. " + error; return null; }
            string outDir = Path.Combine(Path.GetTempPath(), "FFmpegForge-whisper-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(outDir);
            try
            {
                string args = "-m whisper " + Q(wav) + " --model " + model + " --output_format srt --output_dir " + Q(outDir) + " --verbose False" +
                              (string.IsNullOrEmpty(language) ? "" : " --language " + language) + (translate ? " --task translate" : "");
                int code = RunLogged(Py(args, AiDenoise.Root), log, cancel);
                var srt = Directory.GetFiles(outDir, "*.srt").FirstOrDefault();
                if (code != 0 || srt == null) { error = code == -3 ? "Cancelled." : "Whisper stopped with code " + code + "."; return null; }
                string dest = Path.Combine(Path.GetDirectoryName(src), Path.GetFileNameWithoutExtension(src) + (translate ? ".en" : "") + ".srt");
                for (int n = 2; File.Exists(dest); n++) dest = Path.Combine(Path.GetDirectoryName(src), Path.GetFileNameWithoutExtension(src) + " (" + n + ").srt");
                File.Move(srt, dest);
                return dest;
            }
            finally { try { File.Delete(wav); } catch { } try { Directory.Delete(outDir, true); } catch { } }
        }
    }
}
