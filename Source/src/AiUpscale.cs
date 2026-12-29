using System;
using System.Globalization;
using System.IO;

namespace FFmpegForge
{
    /// 4.3 — AI upscalers of the Explorer menu (NomosUni DAT, Real-ESRGAN, RealPLKSR, SPAN…): run by spandrel in the Python
    /// environment of the AI Denoiser, at their real scale (×2 / ×4: restoration + upscale), then fitted into the chosen frame
    /// by the Forge HQ engine (CRF 0, Lanczos) in the same pass.
    /// Videos: decoder (FFmpeg, square pixels, RGB) -> forge_ai_denoise.py -upscale 4 -> final encoder (FFmpeg, the preset's
    /// codec, audio from the source): no huge intermediate file. Pictures: a ×4 PNG, then the normal conversion.
    public static class AiUpscale
    {
        public class Model
        {
            public string Key, File, Label, Short, Url, License, Note;
            public int Scale;
            public string[] Sha;
            public bool Dvd;                    // 4.3 Forge DVD 1080p: IVTC / deinterlacing for DVDs, the full DVD picture into the model
            public double MaxOver = 1.5;        // the x-scale result is kept at most MaxOver times the frame (input reduced above)
            public string OnlySize;             // offered only for this frame size key of the Explorer menu
            public bool FastEncode;             // visually lossless, faster presets (ForgeHq.Fast) instead of CRF 0
            public string Engine;               // 4.3: null = spandrel (forge_ai_denoise.py); "custom" = forge_custom_ai.py with an
                                                //      Explorer model of ExplorerVision (ONNX file or model script); "vosr" = VisionNext (VOSR 2.0);
                                                //      "kdsr" = Kandinsky ImageSR 2.0 (its own environment, forge_kandinsky_imagesr.py);
                                                //      "dvsr" = FlashVSR v1.1 (DiffusionVsr environment, forge_<key>.py)
            public string Pack;                 // 4.3: ExplorerVision component ("heart", "unideblur", "moge")
            public int Tile;                    // 4.3: tile size for forge_custom_ai.py (0 = automatic)
        }

        /// The AI upscalers of the Explorer menu (spandrel). Fast ones first, then the high-quality ones.
        public static readonly Model[] Models =
        {
            new Model { Key = "esranime", File = "realesr-animevideov3.pth", Scale = 4, Short = "AnimeVideo v3 x4",
                Label = "Real-ESRGAN AnimeVideo v3 ×4 — fastest, anime and cartoons", License = "BSD-3-Clause (Xintao Wang / Tencent ARC)",
                Url = "https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesr-animevideov3.pth",
                Sha = new[] { "b8a8376811077954d82ca3fcf476f1ac3da3e8a68a4f4d71363008000a18b75d" } },
            new Model { Key = "esrgen", File = "realesr-general-x4v3.pth", Scale = 4, Short = "General v3 x4",
                Label = "Real-ESRGAN General v3 ×4 — very fast, real videos and photos", License = "BSD-3-Clause (Xintao Wang / Tencent ARC)",
                Url = "https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesr-general-x4v3.pth",
                Sha = new[] { "8dc7edb9ac80ccdc30c3a5dca6616509367f05fbc184ad95b731f05bece96292" } },
            new Model { Key = "spanuni", File = "2xNomosUni_span_multijpg.pth", Scale = 2, Short = "NomosUni SPAN x2",
                Label = "NomosUni SPAN ×2 — very fast, compressed sources (web video, JPEG)", License = "CC BY 4.0 (Philip Hofmann)",
                Url = "https://github.com/Phhofm/models/releases/download/2xNomosUni_span_multijpg/2xNomosUni_span_multijpg.pth",
                Sha = new[] { "1a981d0a11e2fcbb6cda7ac635f31b97d9903492ba7e4dda09b8be0b274f1ac5" } },
            new Model { Key = "plksr", File = "4xNomos2_realplksr_dysample.pth", Scale = 4, Short = "Nomos2 RealPLKSR x4",
                Label = "Nomos2 RealPLKSR ×4 — high quality, fast for its quality", License = "CC BY 4.0 (Philip Hofmann)",
                Url = "https://github.com/Phhofm/models/releases/download/4xNomos2_realplksr_dysample/4xNomos2_realplksr_dysample.pth",
                Sha = new[] { "96c8476ed2c42107628d10562b32ae89e7be3c2f7a53d29504823e9bafe8121d" } },
            new Model { Key = "plksrphoto", File = "4xNomosWebPhoto_RealPLKSR.pth", Scale = 4, Short = "WebPhoto RealPLKSR x4",
                Label = "NomosWebPhoto RealPLKSR ×4 — high quality, photos and web pictures", License = "CC BY 4.0 (Philip Hofmann)",
                Url = "https://github.com/Phhofm/models/releases/download/4xNomosWebPhoto_RealPLKSR/4xNomosWebPhoto_RealPLKSR.pth",
                Sha = new[] { "a9db66c9b674c6a5025b6ef3bee71a57c33b8605d8a2de0980470f89002efbbe" } },
            new Model { Key = "esrx4", File = "RealESRGAN_x4plus.pth", Scale = 4, Short = "Real-ESRGAN x4plus",
                Label = "Real-ESRGAN x4plus ×4 — high quality, all-round (medium speed)", License = "BSD-3-Clause (Xintao Wang / Tencent ARC)",
                Url = "https://github.com/xinntao/Real-ESRGAN/releases/download/v0.1.0/RealESRGAN_x4plus.pth",
                Sha = new[] { "4fa0d38905f75ac06eb49a7951b426670021be3018265fd191d2125df9d682f1" } },
            new Model { Key = "dvd1080", File = "2xNomosUni_span_multijpg.pth", Scale = 2, Short = "Forge DVD 1080p", Dvd = true, MaxOver = 4, OnlySize = "1080", FastEncode = true,
                Label = "Forge DVD → 1080p — fast AI upscale of DVDs (IVTC / deinterlacing, 16:9, SPAN x2)", License = "CC BY 4.0 (Philip Hofmann)",
                Url = "https://github.com/Phhofm/models/releases/download/2xNomosUni_span_multijpg/2xNomosUni_span_multijpg.pth",
                Sha = new[] { "1a981d0a11e2fcbb6cda7ac635f31b97d9903492ba7e4dda09b8be0b274f1ac5" } },
            new Model { Key = "nomosdat", File = "4xNomosUniDAT_otf.pth", Scale = 4, Short = "NomosUni DAT x4",
                Label = "NomosUni DAT ×4 — strongest restoration, slowest (NVIDIA GPU)", License = "CC BY 4.0 (Philip Hofmann)",
                Url = "https://github.com/Phhofm/models/releases/download/4xNomosUniDAT_otf/4xNomosUniDAT_otf.pth",
                Sha = new[] { "932eac63d7ff9e2e9543aaea7d62ede6b7acfa72a658c93054b1d93e2caf7588", "ad8383661e56aec1a2d3bdcb75eaf9f76c18260b0d0432cc856bc1ad834f5ace" } },
            // 5.1: WinkyUpscaler 2, included in the program (WinkyEngine: ONNX Runtime, no Python)
            new Model { Key = "winky", Scale = 4, MaxOver = 4, Short = "WinkyUpscaler 2 Detailed", Engine = "winky",
                Label = "WinkyUpscaler 2 Detailed ×4 — sharp, natural detail (included, any DirectX 12 card)", License = WinkyEngine.License, Url = WinkyEngine.Url },
            new Model { Key = "winkyfast", Scale = 4, MaxOver = 4, Short = "WinkyUpscaler 2 Fast", Engine = "winky",
                Label = "WinkyUpscaler 2 Fast ×4 — several times faster, for videos (included, any DirectX 12 card)", License = WinkyEngine.License, Url = WinkyEngine.Url },
            // 5.1: Steppe 2.1, included (SteppeEngine)
            new Model { Key = "steppe", Scale = 4, MaxOver = 4, Short = "Steppe 2.1", Engine = "steppe",
                Label = "Steppe 2.1 — redraws natural detail, one step (included, any DirectX 12 card)", License = SteppeEngine.License, Url = SteppeEngine.Url },
            // 5.1: MIRNet-v2, included (MirnetEngine): a network that keeps the size, one set of weights per factor
            new Model { Key = "mirnet", Scale = 1, Short = "MIRNet-v2", Engine = "mirnet",
                Label = "MIRNet-v2 — enlarges and cleans, smooth and faithful (included, NON-COMMERCIAL)", License = MirnetEngine.License, Url = MirnetEngine.Url },
            new Model { Key = "mirnetdn", Scale = 1, MaxOver = 1.0, Short = "MIRNet-v2 Denoise", Engine = "mirnet",
                Label = "MIRNet-v2 Denoise — removes camera noise, then Forge HQ to the size (included, NON-COMMERCIAL)", License = MirnetEngine.License, Url = MirnetEngine.Url },
            // 5.1: LTX 2.5 CQ Enhancer (CqEnhancer, WanGP): redraws the picture at its working size (InputSize), then Forge HQ to the size
            new Model { Key = "cq", Scale = 1, MaxOver = 1.0, Short = "LTX 2.5 CQ Enhancer", Engine = "cq",
                Label = "LTX 2.5 CQ Enhancer — repairs old and damaged videos and pictures (WanGP, strong NVIDIA card, slow)", License = CqEnhancer.License, Url = CqEnhancer.Url },
            // 4.3: Explorer models of ExplorerVision (forge_custom_ai.py in the AI runtime) and VOSR 2.0 (VisionNext engine)
            new Model { Key = "heart", Scale = 4, Short = "HEART x4", Engine = "custom", Pack = "heart", Tile = 384,
                Label = "HEART ×4 — transformer super-resolution, highest quality (Phips, ONNX)", License = "Apache-2.0 (Philip Hofmann)",
                Url = "https://huggingface.co/Phips/HEART" },
            new Model { Key = "vosr", Scale = 2, MaxOver = 1.0, Short = "VOSR 2.0 x2", Engine = "vosr",
                Label = "VOSR 2.0 ×2 — one-step diffusion super-resolution (VisionNext engine, NVIDIA GPU, slow)", License = "Apache-2.0 (VOSR, PolyU / OPPO)",
                Url = "https://github.com/cswry/VOSR" },
            new Model { Key = "unideblur", Scale = 1, MaxOver = 1.0, Short = "UniMotionDeblur", Engine = "custom", Pack = "unideblur",
                Label = "UniMotionDeblur — AI motion-blur removal (DeepRFTv3), then Forge HQ to the size", License = "weights Apache-2.0 · code: no licence file (personal use)",
                Url = "https://huggingface.co/XintianMao1997/UniMotionDeblur" },
            new Model { Key = "mogenormal", Scale = 1, MaxOver = 1.0, Short = "MoGe-2 normal map", Engine = "custom", Pack = "moge",
                Label = "MoGe-2 normal map — surface normals as colours (Microsoft, NON-COMMERCIAL)", License = "CC BY-NC-SA 4.0 (non-commercial) · code MIT",
                Url = "https://huggingface.co/Ruicheng/moge-2-vitb-normal" },
            // 4.3: Kandinsky ImageSR 2.0 (Kandinsky Lab, MIT): one-step diffusion super-resolution, one model for x1 / x2 / x4
            // 4.3: free one-step diffusion video super-resolution x4 (DiffusionVsr): FlashVSR v1.1
            new Model { Key = "flashvsr", Scale = 4, MaxOver = 1.0, Short = "FlashVSR v1.1 x4", Engine = "dvsr",
                Label = "FlashVSR v1.1 ×4 — streaming one-step diffusion, restores compressed video (NVIDIA GPU)", License = "Apache-2.0 (OpenImagingLab)",
                Url = "https://github.com/OpenImagingLab/FlashVSR" },
            new Model { Key = "kdsr4", Scale = 4, MaxOver = 1.0, Short = "Kandinsky ImageSR 2.0 x4", Engine = "kdsr",
                Label = "Kandinsky ImageSR 2.0 ×4 — diffusion super-resolution, rebuilds hair, skin and text (NVIDIA GPU, slow)", License = "MIT (Kandinsky Lab) · VAE Apache-2.0 (FLUX.1-schnell)",
                Url = "https://huggingface.co/kandinskylab/Kandinsky-ImageSR-2.0" },
            new Model { Key = "kdsr2", Scale = 2, MaxOver = 1.0, Short = "Kandinsky ImageSR 2.0 x2", Engine = "kdsr",
                Label = "Kandinsky ImageSR 2.0 ×2 — diffusion super-resolution, more faithful to the source (NVIDIA GPU)", License = "MIT (Kandinsky Lab) · VAE Apache-2.0 (FLUX.1-schnell)",
                Url = "https://huggingface.co/kandinskylab/Kandinsky-ImageSR-2.0" },
            new Model { Key = "kdsr1", Scale = 1, MaxOver = 1.0, Short = "Kandinsky ImageSR 2.0 x1", Engine = "kdsr",
                Label = "Kandinsky ImageSR 2.0 ×1 — AI restoration at the same size, then Forge HQ to the size (NVIDIA GPU)", License = "MIT (Kandinsky Lab) · VAE Apache-2.0 (FLUX.1-schnell)",
                Url = "https://huggingface.co/kandinskylab/Kandinsky-ImageSR-2.0" },
        };

        /// 4.3 Forge DVD 1080p: inverse telecine of NTSC film DVDs (3:2 pull-down -> the 23.976 film frames).
        public const string Ivtc = "fieldmatch=order=auto:combmatch=full,bwdif=mode=send_frame:deint=interlaced,decimate";

        public static Model Find(string key) { if (OpenModelDb.Is(key)) return OpenModelDb.ToModel(key); foreach (var m in Models) if (m.Key == key) return m; return null; }

        static string Q(string p) { return "\"" + p + "\""; }

        public static string ModelPath(Model m) { if (OpenModelDb.Is(m.Key)) return OpenModelDb.Installed(OpenModelDb.Get(m.Key)); return m.Engine != null ? null : AiDenoise.ModelPath(m.File); }

        /// 4.3: null when this model can run, else what is missing (Explorer models: their own installation).
        public static string Missing(Model m)
        {
            if (m != null && m.Engine == "vosr")
            {
                ExplorerVision.LoadVisionDir();
                return VisionBuiltin.Ready ? null : "VOSR 2.0 runs on the VisionNext engine, which is not installed: open FFmpeg Forge > AI Models (AI Model Manager) > VisionNext > Install (about 10 GB, NVIDIA GPU).";
            }
            if (m != null && m.Engine == "cq") return CqEnhancer.Missing();
            if (m != null && m.Engine == "steppe") return SteppeEngine.Missing();
            if (m != null && m.Engine == "mirnet") return MirnetEngine.Missing();
            if (m != null && m.Engine == "winky") return WinkyEngine.Missing(m.Key);     // 5.1: included in the program
            if (m != null && m.Engine == "kdsr") return KandinskyImageSR.Missing();     // 4.3: its own environment
            if (m != null && m.Engine == "dvsr") return DiffusionVsr.Missing(m.Key);    // 4.3: shared DiffusionVSR environment
            if (m != null && m.Engine == "omdbx") return !AiDenoise.Ready ? Missing() : CustomAi.HasOnnx ? null : "ONNX Runtime is missing: install the AI runtime again in AI Models.";
            if (m != null && m.Engine == "custom")
            {
                if (!AiDenoise.Ready) return "the AI runtime (Python + PyTorch) is not installed: open FFmpeg Forge > AI Models > \"AI runtime + AI Denoiser (SCUNet)\" > Install, then " + m.Short + ".";
                return ExplorerVision.Missing(m.Pack, m.Short);
            }
            return Missing();
        }

        /// null when the AI runtime can run the models, else what is missing.
        public static string Missing()
        {
            if (!AiDenoise.Ready) return "the AI Denoiser (Python + PyTorch) is not installed: open FFmpeg Forge > AI Models > \"AI runtime + AI Denoiser (SCUNet)\" > Install.";
            if (!AiDenoise.HasSpandrel) return "the model loader (spandrel) is missing: open FFmpeg Forge > AI Models and install \"model support\" for the AI Denoiser.";
            return null;
        }

        /// The model file: found in AI-Denoiser\models or models\, else downloaded once from its GitHub release into
        /// AI-Denoiser\models (SHA-256 checked). null + error when it cannot be had.
        public static string EnsureModel(Model m, Action<string, double> progress, Func<bool> cancel, out string error, bool picture = false)
        {
            error = null;
            if (OpenModelDb.Is(m.Key)) { string op = OpenModelDb.Ensure(OpenModelDb.Get(m.Key), progress, cancel, out error); if (op != null) m.Engine = op.EndsWith(".onnx") ? "omdbx" : null; return op; }      // 2027.0
            if (m.Engine == "cq") return CqEnhancer.Ensure(picture, progress, cancel, out error);
            if (m.Engine == "steppe") { error = SteppeEngine.Missing(); return error == null ? SteppeEngine.Dir : null; }
            if (m.Engine == "mirnet") { error = MirnetEngine.Missing(); return error == null ? MirnetEngine.Dir : null; }
            if (m.Engine == "winky") { error = WinkyEngine.Missing(m.Key); return error == null ? WinkyEngine.ModelFile(m.Key) : null; }
            if (m.Engine == "vosr")
            {
                // 4.3: VOSR 2.0 of the VisionNext installation (its checkpoints are checked by VisionBuiltin.Ready)
                ExplorerVision.LoadVisionDir();
                if (VisionBuiltin.Ready) return VisionBuiltin.AppDir;
                error = Missing(m); return null;
            }
            if (m.Engine == "dvsr")
            {
                // 4.3: FlashVSR v1.1: installed by install_diffusion_vsr.bat (AI Model Manager), never downloaded here
                DiffusionVsr.SyncHelpers();
                error = DiffusionVsr.Missing(m.Key);
                return error == null ? DiffusionVsr.Root : null;
            }
            if (m.Engine == "kdsr")
            {
                // 4.3: Kandinsky ImageSR 2.0: installed by install_kandinsky_imagesr.bat (AI Model Manager), never downloaded here
                KandinskyImageSR.SyncHelper();
                error = KandinskyImageSR.Missing();
                return error == null ? KandinskyImageSR.Root : null;
            }
            if (m.Engine == "custom")
            {
                // 4.3: Explorer models: installed by install_explorer_vision.bat (AI Model Manager), never downloaded here
                ExplorerVision.SyncScripts();
                string f = ExplorerVision.ModelFile(m.Pack);
                if (f == null || ExplorerVision.Missing(m.Pack, m.Short) != null) { error = Missing(m); return null; }
                return f;
            }
            string p = ModelPath(m);
            if (p != null) return p;
            string dest = Path.Combine(AiDenoise.ModelDirs[0], m.File), tmp = dest + ".download";
            try
            {
                Directory.CreateDirectory(AiDenoise.ModelDirs[0]);
                YtDlpSetup.Fetch(m.Url, tmp, "Downloading " + m.Short, progress, cancel, true);
                string h = YtDlpSetup.Sha256(tmp);
                bool ok = false; foreach (var sha in m.Sha) if (h.Equals(sha, StringComparison.OrdinalIgnoreCase)) ok = true;
                if (!ok) { error = "the downloaded " + m.File + " does not have the expected SHA-256 (" + h + "): deleted, not used."; return null; }
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(tmp, dest);
                return dest;
            }
            catch (Exception ex)
            {
                error = cancel() ? "Cancelled." : "the model " + m.File + " could not be downloaded (" + ex.Message + "): put it by hand in " + AiDenoise.ModelDirs[0] + ". Source: " + m.Url;
                return null;
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } try { if (File.Exists(tmp + ".part")) File.Delete(tmp + ".part"); } catch { } }
        }

        /// Sample aspect ratio of the first video stream (1 when unknown).
        public static double Sar(Job job)
        {
            try
            {
                string o = Runner.RunCapture(Runner.FFprobe, "-v error -select_streams v:0 -show_entries stream=sample_aspect_ratio -of csv=p=0 " + Q(job.Path), 20000) ?? "";
                var p = o.Trim().Split(new[] { ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim().Split(':');     // "40:33," (csv may add an empty field)
                double a, b;
                if (p.Length == 2 && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out a) &&
                    double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out b) && a > 0 && b > 0)
                {
                    double r = a / b;
                    if (r > 0.25 && r < 4) return r;
                }
            }
            catch { }
            return 1;
        }

        /// Size the picture enters the model at: square pixels; reduced when the ×4 result would be far larger than the
        /// frame (more than 1.5 times): same final picture, much less GPU work.
        public static void InputSize(Model m, Job job, double sar, int boxW, int boxH, out int iw, out int ih)
        {
            double dw = job.Width * sar, dh = job.Height;
            double fit = boxW > 0 && boxH > 0 ? Math.Min(boxW / dw, boxH / dh) : m.Scale;
            if (m.Engine == "cq") { CqEnhancer.WorkSize(dw, dh, job.Kind == MediaKind.Image, out iw, out ih); return; }      // 5.1: 720 lines for videos, 1920 pixels wide for pictures
            double k = Math.Min(1.0, m.MaxOver * fit / m.Scale);
            if (m.Key == "mirnet") k = Math.Min(4.0, fit);      // 5.1: the picture is enlarged to the frame before the network (up to ×4)
            iw = (int)Math.Round(dw * k); ih = (int)Math.Round(dh * k);
            iw += iw % 2; ih += ih % 2;
            iw = Math.Max(16, iw); ih = Math.Max(16, ih);
        }

        /// Factor of the picture that comes out of the model. 5.1: WinkyUpscaler 2 gives its ×4 result already averaged to ×2 or ×3 when that
        /// is enough for the frame (boxW x boxH): the whole source enters the model and the encoder does not get four times too many pixels.
        public static int OutScale(Model m, int iw, int ih, int boxW, int boxH)
        {
            if ((m.Engine != "winky" && m.Engine != "steppe") || boxW <= 0 || boxH <= 0) return m.Scale;
            double f = Math.Min(boxW / (double)iw, boxH / (double)ih); return f <= 2.01 ? 2 : f <= 3.01 ? 3 : 4;
        }

        /// The model pass: decoder -> AI ×4 -> encoder. encArgsAfterInput: what follows "-i -" in the encoder (for videos the
        /// final conversion, for pictures "-frames:v 1 -update 1 out.png"); extraInputs: e.g. the source for the audio.
        public static Rtx.DriverPlan Plan(Model m, string modelPath, Job src, int iw, int ih, bool picture, string encPre, string encAfterInput, string preVf = null, int rateNum = 0, int rateDen = 0, int outScale = 0)
        {
            if (m.Engine != "winky" && m.Engine != "mirnet" && m.Engine != "steppe" && m.Engine != "cq") AiDenoise.SyncScripts();
            if (outScale <= 0 || (m.Engine != "winky" && m.Engine != "steppe")) outScale = m.Scale;
            int ow = iw * outScale, oh = ih * outScale;
            int fn = rateNum > 0 ? rateNum : src.FpsNum > 0 ? src.FpsNum : 25, fd = rateNum > 0 ? Math.Max(1, rateDen) : src.FpsDen > 0 ? src.FpsDen : 1;
            string rate = fn + "/" + fd;
            var p = new Rtx.DriverPlan { W = iw, H = ih, OW = ow, OH = oh, Expected = picture ? 0 : src.Duration, Helper = AiDenoise.Python, HelperName = "ForgeAI" };
            p.DecArgs = "-hide_banner -nostdin -loglevel error -i " + Q(src.Path) + " -map 0:v:0 -an -sn -dn" + (picture ? " -frames:v 1" : " -r " + rate) +
                        " -vf " + Q((string.IsNullOrEmpty(preVf) ? "" : preVf + ",") + "scale=" + iw + ":" + ih + ":flags=lanczos+accurate_rnd+full_chroma_int+full_chroma_inp,setsar=1,format=rgb24") + " -f rawvideo -";
            if (m.Engine == "mirnet")
            {
                p.Helper = WinkyEngine.Exe; p.HelperName = "ForgeWinky"; p.HelperArgs = MirnetEngine.Args(m.Key == "mirnetdn" ? 1 : MirnetEngine.Factor(ih / (double)Math.Max(1, src.Height)), iw, ih, true);
                p.DecArgs = p.DecArgs.Replace(":flags=lanczos+", ":flags=bicubic+");
            }
            else if (m.Engine == "cq") CqEnhancer.Fill(p, modelPath, iw, ih, ow, oh, picture, null, null);
            else if (m.Engine == "steppe") { p.Helper = WinkyEngine.Exe; p.HelperName = "ForgeWinky"; p.HelperArgs = SteppeEngine.Args(iw, ih, outScale, true); }
            else if (m.Engine == "winky") { p.Helper = WinkyEngine.Exe; p.HelperName = "ForgeWinky"; p.HelperArgs = WinkyEngine.Args(m.Key, iw, ih, outScale, true); }     // 5.1
            else if (m.Engine == "vosr")
            {
                // 4.3: VOSR 2.0 (VisionNext engine): forge_visionnext.py streams the frames like the AI upscalers
                VisionBuiltin.SyncHelper();
                p.Helper = VisionBuiltin.Python; p.HelperName = "ForgeVN";
                p.HelperArgs = "-u " + Q(Path.Combine(VisionBuiltin.AppDir, "forge_visionnext.py")) + " -w " + iw + " -h " + ih + " -u " + m.Scale + " -tile 512 -device cuda";
            }
            else if (m.Engine == "dvsr")
            {
                // 4.3: FlashVSR v1.1: forge_<key>.py in the DiffusionVSR environment, exactly 4iw x 4ih
                DiffusionVsr.SyncHelpers();
                p.Helper = DiffusionVsr.Python; p.HelperName = "ForgeDVSR";
                p.HelperArgs = DiffusionVsr.HelperArgs(m.Key, iw, ih);
            }
            else if (m.Engine == "kdsr")
            {
                // 4.3: Kandinsky ImageSR 2.0: forge_kandinsky_imagesr.py in its own Python environment, exactly iw*Scale x ih*Scale
                KandinskyImageSR.SyncHelper();
                p.Helper = KandinskyImageSR.Python; p.HelperName = "ForgeKDSR";
                p.HelperArgs = KandinskyImageSR.HelperArgs(iw, ih, m.Scale);
            }
            else if (m.Engine == "custom" || m.Engine == "omdbx")
            {
                // 4.3: Explorer models (HEART ONNX, UniMotionDeblur / MoGe-2 model scripts): forge_custom_ai.py, exact output size
                ExplorerVision.SyncScripts();
                p.HelperArgs = "-u " + Q(Path.Combine(AiDenoise.Root, "forge_custom_ai.py")) + " -w " + iw + " -h " + ih + " -model " + Q(modelPath) +
                               " -device cuda -precision fp32 -tile " + Math.Max(0, m.Tile) + " -ow " + ow + " -oh " + oh;
            }
            else
                p.HelperArgs = "-u " + Q(AiDenoise.Script) + " -w " + iw + " -h " + ih + " -tile 0 -temporal " + (picture ? 0 : 1) + " -upscale " + m.Scale + " -model " + Q(modelPath);
            p.EncArgs = (encPre ?? "-hide_banner -nostdin -y -loglevel warning ") + "-f rawvideo -pix_fmt rgb24 -s " + ow + "x" + oh +
                        (picture ? "" : " -framerate " + rate) + " -i - " + encAfterInput;
            return p;
        }
    }
}
