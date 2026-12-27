using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.2: installs the 4.2 AI models from inside FFmpeg Forge, in a window that shows every step, the download progress
    /// and the exact error, instead of a console script: each file comes from its official release / source, is checked
    /// against its SHA-256 (OpenMMLab: the SHA-256 prefix of its name) before it is used, and Python packages are added to
    /// the AI runtime with its own uv. Same sources and checks as install_ai_extras.bat, which stays for manual use.
    public static class ModelInstall
    {
        public class Step
        {
            public string Kind, Url, Dest, Sha, Label;   // Kind: file | filep | repo | pip | pipreq | check
            public static Step File(string url, string dest, string sha) { return new Step { Kind = "file", Url = url, Dest = dest, Sha = sha }; }
            public static Step FilePrefix(string url, string dest, string prefix) { return new Step { Kind = "filep", Url = url, Dest = dest, Sha = prefix }; }
            public static Step Repo(string url, string folder) { return new Step { Kind = "repo", Url = url, Dest = folder }; }
            public static Step Pip(string args) { return new Step { Kind = "pip", Url = args }; }
            public static Step PipHashed(string requirement) { return new Step { Kind = "pipreq", Url = requirement }; }
            public static Step Check(string code, string label) { return new Step { Kind = "check", Url = code, Label = label }; }
        }

        static string Lib { get { return CustomAi.LibraryDir; } }
        static string W { get { return AiExtras.WeightsDir; } }
        static string R { get { return AiDenoise.Root; } }

        /// The steps of one component (same names as install_ai_extras.bat).
        public static List<Step> Steps(string what)
        {
            var l = new List<Step>();
            switch (what)
            {
                case "srmodels":
                    l.Add(Step.File("https://github.com/JingyunLiang/SwinIR/releases/download/v0.0/003_realSR_BSRGAN_DFOWMFC_s64w8_SwinIR-L_x4_GAN.pth", Path.Combine(Lib, AiExtras.SrFiles[0]), "99adfa91350a84c99e946c1eb3d8fce34bc28f57d807b09dc8fe40a316328c0a"));
                    l.Add(Step.File("https://github.com/JingyunLiang/SwinIR/releases/download/v0.0/005_colorDN_DFWB_s128w8_SwinIR-M_noise25.pth", Path.Combine(Lib, AiExtras.SrFiles[1]), "39e264322ba762682de5acee4705aaeda7077b947204b9ce1899519ebd540724"));
                    l.Add(Step.File("https://huggingface.co/Acly/hat/resolve/8403819bcbf5959d54c72383f0725f2525472d30/Real_HAT_GAN_sharper.pth", Path.Combine(Lib, AiExtras.SrFiles[2]), "5800b67136006eb8cab3b4ed7c8d73b6a195bb18e6cc709b674f9aa069c00271"));
                    l.Add(Step.File("https://huggingface.co/licyk/sd-upscaler-models/resolve/main/DAT/DAT_x4.pth", Path.Combine(Lib, AiExtras.SrFiles[3]), "391a6ce69899dff5ea3214557e9d585608254579217169faf3d4c353caff049e"));
                    break;
                case "vsr":
                    l.Add(Step.FilePrefix("https://download.openmmlab.com/mmediting/restorers/basicvsr_plusplus/" + AiExtras.VsrWeights[0], Path.Combine(W, AiExtras.VsrWeights[0]), "db622b2f"));
                    l.Add(Step.FilePrefix("https://download.openmmlab.com/mmediting/restorers/basicvsr_plusplus/" + AiExtras.VsrWeights[1], Path.Combine(W, AiExtras.VsrWeights[1]), "7b2eba02"));
                    l.Add(Step.FilePrefix("https://download.openmmlab.com/mmediting/restorers/real_basicvsr/" + AiExtras.VsrWeights[2], Path.Combine(W, AiExtras.VsrWeights[2]), "52f77c2c"));
                    break;
                case "film":
                    l.Add(Step.File("https://github.com/dajes/frame-interpolation-pytorch/releases/download/v1.0.2/film_net_fp32.pt", AiExtras.FilmFile, "f810cada26d0c288e50a27eac43af74446eb84b857ccbc77a22bb006f4d27240"));
                    break;
                case "deblur":
                    l.Add(Step.Pip("--no-deps spandrel_extra_arches==0.2.0"));
                    l.Add(Step.File("https://github.com/swz30/Restormer/releases/download/v1.0/motion_deblurring.pth", AiExtras.RestormerFile, "194e38fb5b607c9dc5a5b3e08e65b2e79ee2bf0ef5048e0612f6b2ff2f79da31"));
                    l.Add(Step.Check("import spandrel, spandrel_extra_arches; print('Restormer ready')", "Restormer"));
                    break;
                case "lama":
                    l.Add(Step.File("https://github.com/Sanster/models/releases/download/add_big_lama/big-lama.pt", AiExtras.LamaFile, "344c77bbcb158f17dd143070d1e789f38a66c04202311ae3a258ef66667a9ea9"));
                    break;
                case "gmfss":
                    l.Add(Step.PipHashed("vsgmfss_fortuna==1.0.0 --hash=sha256:b46909bc313bf569e106c791abf040bcdd8c1a9d5127b334caf3dd6ed9e86237"));
                    l.Add(Step.Check("import importlib.util as u, os; s=u.find_spec('vsgmfss_fortuna'); assert os.path.isfile(os.path.join(s.submodule_search_locations[0],'models','flownet.pkl')); print('GMFSS ready')", "GMFSS"));
                    break;
                case "birefnet":
                    l.Add(Step.Repo("https://github.com/ZhengPeng7/BiRefNet/archive/7982911c8eaf343995f73bf7d73f48a9a0e4fef6.zip", "birefnet"));
                    l.Add(Step.Pip("--no-deps kornia==0.9.2 kornia_rs==0.2.0"));      // never lets kornia replace the CUDA PyTorch
                    l.Add(Step.File("https://github.com/ZhengPeng7/BiRefNet/releases/download/v1/BiRefNet-general-epoch_244.pth", AiExtras.BiRefNetFile, "11341a6a1c12646627e8d28da025bfec8aad027929d377cbe8fd4759636cc77c"));
                    l.Add(Step.Check("import sys; sys.path.insert(0,'birefnet'); import kornia, timm, einops; print('BiRefNet ready')", "BiRefNet"));
                    break;
                case "sam2":
                    l.Add(Step.Repo("https://github.com/facebookresearch/sam2/archive/2b90b9f5ceec907a1c18123530e92e794ad901a4.zip", "sam2"));
                    l.Add(Step.Pip("hydra-core==1.3.8 iopath==0.1.10"));
                    l.Add(Step.File("https://huggingface.co/facebook/sam2.1-hiera-base-plus/resolve/main/sam2.1_hiera_base_plus.pt", AiExtras.Sam2File, "a2345aede8715ab1d5d31b4a509fb160c5a4af1970f199d9054ccfb746c004c5"));
                    l.Add(Step.Check("import sys; sys.path.insert(0,'sam2'); from sam2.build_sam import build_sam2_video_predictor; print('SAM 2 ready')", "SAM 2"));
                    break;
                case "propainter":
                    l.Add(Step.Pip("opencv-contrib-python-headless==4.10.0.84"));
                    l.Add(Step.Repo("https://github.com/sczhou/ProPainter/archive/326782529a63d997cab80ab21439b92ed422b3d3.zip", "propainter"));
                    l.Add(Step.Pip("imageio==2.38.1 imageio-ffmpeg==0.6.0 scipy matplotlib requests tqdm"));
                    string pw = Path.Combine(AiExtras.ProPainterDir, "weights");
                    l.Add(Step.File("https://github.com/sczhou/ProPainter/releases/download/v0.1.0/ProPainter.pth", Path.Combine(pw, "ProPainter.pth"), "12c070c4b48f374c91d8a2a17851140b85c159621080989f9e191bbc18bd6591"));
                    l.Add(Step.File("https://github.com/sczhou/ProPainter/releases/download/v0.1.0/recurrent_flow_completion.pth", Path.Combine(pw, "recurrent_flow_completion.pth"), "22939a1a7900da878dbe1ccd011d646b1bfb30b8290039d8ff0e0c2fefbfd283"));
                    l.Add(Step.File("https://github.com/sczhou/ProPainter/releases/download/v0.1.0/raft-things.pth", Path.Combine(pw, "raft-things.pth"), "fcfa4125d6418f4de95d84aec20a3c5f4e205101715a79f193243c186ac9a7e1"));
                    l.Add(Step.Check("import os, sys; os.chdir('propainter'); sys.path.insert(0,'.'); import cv2, imageio, scipy; from model.propainter import InpaintGenerator; print('ProPainter ready')", "ProPainter"));
                    break;
            }
            return l;
        }

        static bool NeedsPython(List<Step> steps) { return steps.Any(s => s.Kind == "pip" || s.Kind == "pipreq" || s.Kind == "check"); }

        // ------------------------------------------------------------------ steps
        static void Download(Step s, Action<string> log, Action<string, double> prog, Func<bool> cancel)
        {
            if (File.Exists(s.Dest) && new FileInfo(s.Dest).Length > 1000)
            {
                string h0 = YtDlpSetup.Sha256(s.Dest);
                if (s.Kind == "filep" ? h0.StartsWith(s.Sha, StringComparison.OrdinalIgnoreCase) : h0.Equals(s.Sha, StringComparison.OrdinalIgnoreCase))
                { log("Already installed: " + Path.GetFileName(s.Dest)); return; }
                log("Replacing " + Path.GetFileName(s.Dest) + " (its SHA-256 does not match).");
                File.Delete(s.Dest);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(s.Dest));
            string tmp = s.Dest + ".download";
            log("Downloading " + Path.GetFileName(s.Dest) + "  (" + new Uri(s.Url).Host + ")");
            try
            {
                YtDlpSetup.Fetch(s.Url, tmp, "Downloading " + Path.GetFileName(s.Dest), prog, cancel);
                string h = YtDlpSetup.Sha256(tmp);
                bool ok = s.Kind == "filep" ? h.StartsWith(s.Sha, StringComparison.OrdinalIgnoreCase) : h.Equals(s.Sha, StringComparison.OrdinalIgnoreCase);
                if (!ok) throw new InvalidDataException("SHA-256 mismatch for " + Path.GetFileName(s.Dest) + " (" + h + "): the file was deleted and not used.");
                log("  SHA-256 verified" + (s.Kind == "filep" ? " (prefix " + s.Sha + ")" : "") + ".");
                if (File.Exists(s.Dest)) File.Delete(s.Dest);
                File.Move(tmp, s.Dest);
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } try { if (File.Exists(tmp + ".part")) File.Delete(tmp + ".part"); } catch { } }
        }

        static void Repo(Step s, Action<string> log, Action<string, double> prog, Func<bool> cancel)
        {
            string zip = Path.Combine(R, s.Dest + "-source.zip");
            log("Downloading the source code of " + s.Dest + " (commit " + Path.GetFileNameWithoutExtension(s.Url).Substring(0, 10) + ")");
            try
            {
                YtDlpSetup.Fetch(s.Url, zip, "Downloading " + s.Dest + " source", prog, cancel);
                string dest = Path.Combine(R, s.Dest), tmp = dest + ".new";
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                int n = UnzipAll(zip, tmp, true);
                if (n == 0) throw new InvalidDataException("the source archive of " + s.Dest + " is empty.");
                if (Directory.Exists(dest)) Directory.Delete(dest, true);
                Directory.Move(tmp, dest);
                log("  " + n + " files in " + dest);
            }
            finally { try { if (File.Exists(zip)) File.Delete(zip); } catch { } try { if (File.Exists(zip + ".part")) File.Delete(zip + ".part"); } catch { } }
        }

        /// Extracts a ZIP archive (stored / deflate); strip: drop the single top folder GitHub puts in its archives.
        public static int UnzipAll(string zipPath, string dest, bool strip)
        {
            int n = 0;
            byte[] d = File.ReadAllBytes(zipPath);
            int eocd = -1;
            for (int i = d.Length - 22; i >= Math.Max(0, d.Length - 65557); i--) if (BitConverter.ToUInt32(d, i) == 0x06054b50) { eocd = i; break; }
            if (eocd < 0) throw new InvalidDataException("The archive is damaged (no ZIP directory).");
            int count = BitConverter.ToUInt16(d, eocd + 10); long p = BitConverter.ToUInt32(d, eocd + 16);
            string full = Path.GetFullPath(dest) + Path.DirectorySeparatorChar;
            for (int k = 0; k < count; k++)
            {
                if (BitConverter.ToUInt32(d, (int)p) != 0x02014b50) throw new InvalidDataException("The archive is damaged (ZIP directory).");
                int method = BitConverter.ToUInt16(d, (int)p + 10);
                long csize = BitConverter.ToUInt32(d, (int)p + 20);
                int nl = BitConverter.ToUInt16(d, (int)p + 28), el = BitConverter.ToUInt16(d, (int)p + 30), cl = BitConverter.ToUInt16(d, (int)p + 32);
                long local = BitConverter.ToUInt32(d, (int)p + 42);
                string name = Encoding.UTF8.GetString(d, (int)p + 46, nl).Replace('\\', '/');
                p += 46 + nl + el + cl;
                if (strip) { int sl = name.IndexOf('/'); name = sl >= 0 ? name.Substring(sl + 1) : ""; }
                if (name.Length == 0) continue;
                string target = Path.GetFullPath(Path.Combine(dest, name.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue;       // never outside the folder
                if (name.EndsWith("/")) { Directory.CreateDirectory(target); continue; }
                if (csize == 0xFFFFFFFF || local == 0xFFFFFFFF) throw new InvalidDataException("ZIP64 archives are not supported.");
                if (BitConverter.ToUInt32(d, (int)local) != 0x04034b50) throw new InvalidDataException("The archive is damaged (local header).");
                long data = local + 30 + BitConverter.ToUInt16(d, (int)local + 26) + BitConverter.ToUInt16(d, (int)local + 28);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (var outp = File.Create(target))
                {
                    if (method == 0) outp.Write(d, (int)data, (int)csize);
                    else if (method == 8) using (var z = new DeflateStream(new MemoryStream(d, (int)data, (int)csize), CompressionMode.Decompress)) z.CopyTo(outp);
                    else throw new InvalidDataException("Unsupported ZIP compression method " + method + ".");
                }
                n++;
            }
            return n;
        }

        static int RunTool(string exe, string args, Action<string> log, Func<bool> cancel)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = R
            };
            psi.EnvironmentVariables["UV_PYTHON_INSTALL_DIR"] = Path.Combine(R, "python");
            psi.EnvironmentVariables["UV_CACHE_DIR"] = Path.Combine(R, "cache");
            psi.EnvironmentVariables["UV_LINK_MODE"] = "copy";
            psi.EnvironmentVariables["UV_HTTP_TIMEOUT"] = "600";
            psi.EnvironmentVariables["UV_HTTP_RETRIES"] = "5";
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            psi.EnvironmentVariables["NO_COLOR"] = "1";
            using (var p = new Process { StartInfo = psi })
            {
                DataReceivedEventHandler h = (s, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log("  " + e.Data); };
                p.OutputDataReceived += h; p.ErrorDataReceived += h;
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                while (!p.WaitForExit(300)) if (cancel()) { try { p.Kill(); } catch { } throw new OperationCanceledException(); }
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        static string Uv
        {
            get
            {
                string u = Path.Combine(R, "uv", AppPaths.IsWindows ? "uv.exe" : "uv");
                return File.Exists(u) ? u : null;
            }
        }

        /// Runs all the steps. null when done, else the error.
        public static string Run(string what, Action<string> log, Action<string, double> prog, Func<bool> cancel)
        {
            var steps = Steps(what);
            if (steps.Count == 0) return "Unknown component: " + what;
            try
            {
                if (NeedsPython(steps))
                {
                    if (AiDenoise.Python == null) return "The AI runtime is not installed: install it first in AI Models (AI runtime).";
                    if (Uv == null) return "uv was not found in the AI runtime folder: reinstall the AI runtime (AI Models).";
                }
                Directory.CreateDirectory(R);
                int i = 0;
                foreach (var s in steps)
                {
                    if (cancel()) return "Cancelled.";
                    i++;
                    prog("Step " + i + " / " + steps.Count, 0);
                    switch (s.Kind)
                    {
                        case "file": case "filep": Download(s, log, prog, cancel); break;
                        case "repo": Repo(s, log, prog, cancel); break;
                        case "pip":
                        case "pipreq":
                        {
                            string args;
                            string req = null;
                            if (s.Kind == "pipreq")
                            {
                                req = Path.Combine(R, "forge-req-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".txt");
                                File.WriteAllText(req, s.Url + "\n", new UTF8Encoding(false));
                                args = "pip install --python " + Installers.QuoteArg(AiDenoise.Python) + " --no-deps --require-hashes -r " + Installers.QuoteArg(req);
                                log("Installing " + s.Url.Split(' ')[0] + " (wheel checked with its SHA-256)");
                            }
                            else
                            {
                                args = "pip install --python " + Installers.QuoteArg(AiDenoise.Python) + " " + s.Url;
                                log("Installing Python packages: " + s.Url);
                            }
                            prog("Installing Python packages", 0);
                            int code;
                            try { code = RunTool(Uv, args, log, cancel); }
                            finally { if (req != null) try { File.Delete(req); } catch { } }
                            if (code != 0) return "uv could not install " + s.Url.Split(' ')[0] + " (exit code " + code + "): see the messages above.";
                            break;
                        }
                        case "check":
                        {
                            log("Checking " + s.Label + "…");
                            int code = RunTool(AiDenoise.Python, "-c " + Installers.QuoteArg(s.Url), log, cancel);
                            if (code != 0) return s.Label + " was installed but does not load: see the messages above.";
                            break;
                        }
                    }
                }
                AiExtras.SyncLibraryScripts();
                return null;
            }
            catch (OperationCanceledException) { return "Cancelled."; }
            catch (System.Net.WebException ex)
            {
                var r = ex.Response as System.Net.HttpWebResponse;
                return "Download failed: " + (r != null ? "HTTP " + (int)r.StatusCode + " " + r.StatusDescription + " (" + r.ResponseUri + ")" : ex.Message) +
                       ". Check the internet connection, or a proxy / firewall / antivirus that blocks the site.";
            }
            catch (UnauthorizedAccessException ex) { return "No write access: " + ex.Message; }
            catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
        }
    }

    /// The installation window: progress bar, every step and message, the result. One component at a time.
    public class ModelInstallForm : Form
    {
        readonly TextBox log;
        readonly ProgressBar bar;
        readonly Label status;
        readonly FlatBtn bClose;
        volatile bool cancel;
        bool running;
        public bool Succeeded;

        public ModelInstallForm(string what, string title, string licenceNote)
        {
            Text = "Install " + title + " - " + AppInfo.Name;
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            ClientSize = new Size(Theme.S(760), Theme.S(480)); StartPosition = FormStartPosition.CenterParent;
            AppIcon.Apply(this);
            var top = new Panel { Dock = DockStyle.Top, Height = Theme.S(84), Padding = new Padding(Theme.S(16), Theme.S(12), Theme.S(16), 0) };
            status = new Label { Dock = DockStyle.Top, Height = Theme.S(26), Text = "Starting…", Font = new Font("Segoe UI Semibold", 10.5f) };
            bar = new DarkProgressBar { Dock = DockStyle.Top, Height = Theme.S(16), Maximum = 1000 };
            var note = new Label { Dock = DockStyle.Top, Height = Theme.S(28), ForeColor = licenceNote != null ? Theme.Accent1 : Theme.Muted, Text = licenceNote ?? "Official sources only; every file is checked with its SHA-256 before it is used." };
            top.Controls.Add(note); top.Controls.Add(bar); top.Controls.Add(status);
            log = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Card, ForeColor = Theme.Muted, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 8.5f) };
            var mid = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(16), Theme.S(8), Theme.S(16), Theme.S(8)) };
            mid.Controls.Add(log);
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(56), FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Side, Padding = new Padding(Theme.S(12), Theme.S(10), Theme.S(12), 0) };
            bClose = new FlatBtn("Cancel") { Width = Theme.S(140), Height = Theme.S(34) };
            bClose.Click += (s, e) => { if (running) { cancel = true; status.Text = "Cancelling…"; } else Close(); };
            bottom.Controls.Add(bClose);
            Controls.Add(mid); Controls.Add(bottom); Controls.Add(top);
            Shown += (s, e) => Start(what, title);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (running) { cancel = true; e.Cancel = true; } base.OnFormClosing(e); }

        void Log(string s)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke((Action)(() => Log(s))); } catch { } return; }
            if (log.TextLength > 200000) log.Text = log.Text.Substring(100000);
            log.AppendText(s + Environment.NewLine);
        }

        void Start(string what, string title)
        {
            running = true;
            Log(title + ": " + ModelInstall.Steps(what).Count + " steps.");
            new Thread(() =>
            {
                string err = ModelInstall.Run(what, Log, (st, p) =>
                {
                    try { BeginInvoke((Action)(() => { status.Text = st + (p > 0 ? "  " + (p * 100).ToString("0") + " %" : ""); bar.Value = Math.Max(0, Math.Min(1000, (int)(p * 1000))); })); } catch { }
                }, () => cancel);
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        running = false;
                        Succeeded = err == null;
                        bar.Value = Succeeded ? 1000 : bar.Value;
                        status.Text = Succeeded ? title + " is installed." : "Installation failed";
                        status.ForeColor = Succeeded ? Theme.Success : Theme.Error;
                        Log(Succeeded ? "Done." : "ERROR: " + err);
                        bClose.Text = "Close";
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        }
    }
}
