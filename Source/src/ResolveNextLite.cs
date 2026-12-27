using System;
using System.Globalization;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.3 — ResolveNext Lite (Visual Enhancer, Merserk): single-step AI restoration + upscale (x1 / x2 / x4) of videos and
    /// pictures, with the "imagination" detail-generation setting (0..8). FFmpeg Forge does not contain, copy or redistribute
    /// any Visual Enhancer file or model: it calls VE_CLI.exe of the user's own Visual Enhancer installation
    ///   VE_CLI.exe upscale INPUT -o OUTPUT --engine resolvenextlite --model resolvenextlite --scale 1|2|4 --imagination 0..8 --format png
    /// and Visual Enhancer downloads the model itself (Models tab, or automatically at the first use).
    /// Used by the AI Upscale section of the Video / Image categories (VisionEngine, model key "resolvenextlite") and by the
    /// Explorer menu (model "ResolveNext Lite", this class).
    public static class ResolveNextLite
    {
        public const string Key = "resolvenextlite";
        public const string Label = "ResolveNext Lite — AI restoration + upscale (Visual Enhancer)";
        public const string Short = "ResolveNext Lite";

        /// null when Visual Enhancer (VE_CLI.exe) can be found, otherwise the message to show.
        public static string Missing()
        {
            if (VisionEngine.Root == null)
            {
                string v;
                if (QuickConvert.Settings.TryGetValue("vn_dir", out v) && VisionEngine.Resolve(v) != null) VisionEngine.Dir = v;
            }
            if (VisionEngine.Root == null)
            {
                foreach (var cand in new[] { Path.Combine(AppPaths.AppDir, "Visual Enhancer") })
                    if (VisionEngine.Resolve(cand) != null) { VisionEngine.Dir = cand; break; }
            }
            if (VisionEngine.Root == null)
                foreach (var cand in VisionEngine.DefaultDirs)
                    if (VisionEngine.Resolve(cand) != null) { VisionEngine.Dir = cand; break; }
            if (VisionEngine.Root == null)
                return "ResolveNext Lite runs through your Visual Enhancer installation: open FFmpeg Forge, tick AI Upscale and choose \"Visual Enhancer folder…\" (the folder that contains VE_CLI.exe).";
            return null;
        }

        /// Native factor to use for a target box: x1 (AI clean-up only) when no enlargement is needed, x2 up to twice the
        /// size, x4 above; the Forge HQ engine then fits the result into the frame.
        public static int ScaleFor(int w, int h, int boxW, int boxH)
        {
            if (w <= 0 || h <= 0 || boxW <= 0 || boxH <= 0) return 2;
            double r = Math.Min(boxW / (double)w, boxH / (double)h);
            if (r <= 1.05) return 1;
            if (r <= 2.1) return 2;
            return 4;
        }


        /// Plain-language explanation of what VE_CLI said (null when the message is not a known licence / download problem).
        public static string Explain(string veText)
        {
            string t = veText ?? "";
            Func<string, bool> has = k => t.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0;
            if (has("license") || has("licence") || has("sign in") || has("subscription"))
                return "ResolveNext Lite needs an active Visual Enhancer licence / subscription.\n\n1. Open the Visual Enhancer app.\n2. Sign in with the account that holds the licence (the sign-in is shared with VE_CLI.exe).\n3. Convert again.";
            if (has("NeuroFrame Runtime") || has("Models tab") || has("not installed") || has("download"))
                return "Visual Enhancer is licensed, but a component is not downloaded yet.\n\nOpen Visual Enhancer > Models tab and download:\n  • NeuroFrame Runtime (CUDA)\n  • ResolveNext Lite\nthen convert again.";
            return null;
        }

        public static bool OpenVisualEnhancer()
        {
            try
            {
                string app = VisionEngine.AppPath;
                if (app == null) return false;
                Process.Start(new ProcessStartInfo(app) { WorkingDirectory = Path.GetDirectoryName(app), UseShellExecute = true });
                return true;
            }
            catch { return false; }
        }

        /// Shown when the user clicks "Install" in the AI Model Manager: ResolveNext Lite is not installed by FFmpeg Forge,
        /// it works through the user's own, licensed Visual Enhancer.
        public static void ShowInstallInfo(IWin32Window owner, Action chooseFolder)
        {
            Missing();
            using (var f = new Form())
            {
                f.Text = AppInfo.Name + " — ResolveNext Lite";
                f.BackColor = Theme.Bg; f.ForeColor = Theme.Text; f.Font = new Font("Segoe UI", 9.5f);
                f.StartPosition = FormStartPosition.CenterParent; f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false; f.MinimizeBox = false; f.ShowInTaskbar = false;
                f.ClientSize = new Size(Theme.S(560), Theme.S(330));
                var title = new Label { Left = Theme.S(20), Top = Theme.S(16), Width = Theme.S(520), Height = Theme.S(28), Font = new Font("Segoe UI Semibold", 13f),
                                        Text = "ResolveNext Lite works with a Visual Enhancer subscription", ForeColor = Theme.Text };
                bool found = VisionEngine.Root != null;
                var body = new Label { Left = Theme.S(20), Top = Theme.S(52), Width = Theme.S(520), Height = Theme.S(190), ForeColor = Theme.Text,
                    Text = "The ResolveNext Lite model only works if you have paid a Visual Enhancer subscription (active licence). " +
                           "FFmpeg Forge does not contain or install the model: it uses your own Visual Enhancer installation (VE_CLI.exe).\n\n" +
                           "To use it:\n  1. Sign in to Visual Enhancer with the account that holds your licence.\n" +
                           "  2. In Visual Enhancer > Models, download \"NeuroFrame Runtime (CUDA)\" and \"ResolveNext Lite\".\n" +
                           "  3. Pick the Visual Enhancer folder here (the one containing VE_CLI.exe)." };
                var status = new Label { Left = Theme.S(20), Top = Theme.S(246), Width = Theme.S(520), Height = Theme.S(24),
                    Text = found ? "✔ Visual Enhancer found: " + VisionEngine.ExePath : "✖ Visual Enhancer not found yet: choose its folder.",
                    ForeColor = found ? Theme.Success : Theme.Error };
                var bOpen = new FlatBtn("Open Visual Enhancer") { Left = Theme.S(20), Top = Theme.S(280), Width = Theme.S(190), Height = Theme.S(36), Enabled = VisionEngine.AppPath != null };
                bOpen.Click += (s, e) => { if (!OpenVisualEnhancer()) MessageBox.Show(f, "Visual Enhancer.exe was not found in the chosen folder.", f.Text); };
                var bDir = new FlatBtn("Visual Enhancer folder…") { Left = Theme.S(220), Top = Theme.S(280), Width = Theme.S(190), Height = Theme.S(36) };
                bDir.Click += (s, e) => { if (chooseFolder != null) chooseFolder(); Missing(); bool ok = VisionEngine.Root != null;
                    status.Text = ok ? "✔ Visual Enhancer found: " + VisionEngine.ExePath : "✖ Visual Enhancer not found yet: choose its folder.";
                    status.ForeColor = ok ? Theme.Success : Theme.Error; bOpen.Enabled = VisionEngine.AppPath != null; };
                var bClose = new FlatBtn("Close") { Left = Theme.S(430), Top = Theme.S(280), Width = Theme.S(110), Height = Theme.S(36) };
                bClose.Click += (s, e) => f.Close();
                f.Controls.AddRange(new Control[] { title, body, status, bOpen, bDir, bClose });
                f.ShowDialog(owner);
            }
        }

        static string Q(string x) { return "\"" + x.Replace("\"", "\\\"") + "\""; }

        /// source -> VE_CLI (ResolveNext Lite, batches of frames) -> lossless intermediate (audio copied); pictures: PNG.
        public static VeFx.Stage Build(Job job, int scale, int imagination, bool picture, out string error)
        {
            error = null;
            string exe = VisionEngine.ExePath;
            if (exe == null) { error = Missing() ?? "VE_CLI.exe not found."; return null; }
            int w = job.Width, h = job.Height;
            if (w < 16 || h < 16) { error = "Could not read the picture size (ffprobe)."; return null; }
            if (scale != 1 && scale != 2 && scale != 4) scale = 2;
            if (w * scale > 16384 || h * scale > 16384) { error = "The ResolveNext Lite output would be larger than 16384 pixels: use a smaller size."; return null; }
            bool srcVideo = job.Kind == MediaKind.Video || CommandBuilder.IsAnimatedImageSource(job);
            picture = picture || !srcVideo;
            int imag = imagination >= 0 && imagination <= 8 ? imagination : (picture ? 4 : 2);
            var st = new VeFx.Stage { Picture = picture, Key = Key, Name = Short };
            st.TempDir = Path.Combine(Path.GetTempPath(), "FFmpegForge-ResolveNextLite-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            st.Intermediate = Path.Combine(st.TempDir, picture ? "resolvenextlite.png" : "resolvenextlite.mkv");

            int fn = job.FpsNum > 0 ? job.FpsNum : 30, fd = job.FpsDen > 0 ? job.FpsDen : 1;
            string rate = fn + "/" + fd;
            double dur = Math.Max(0, job.Duration);
            st.Seconds = picture ? 0 : dur;
            int ow = w * scale, oh = h * scale;
            string m709 = oh >= 720 ? "bt709" : "smpte170m";
            string veArgs = "--engine resolvenextlite --model resolvenextlite --scale " + scale + " --imagination " + imag.ToString(CultureInfo.InvariantCulture) + " --format png";

            var p = new VisionEngine.Plan { Exe = exe, Builtin = false, Name = Short, WorkDir = Path.GetDirectoryName(exe), Output = st.Intermediate, InW = w, InH = h, OutW = ow, OutH = oh, Video = !picture, TempDir = Path.Combine(st.TempDir, "work"), Expected = st.Seconds };
            if (picture)
            {
                p.VeIn = Path.Combine(p.TempDir, "input.png");
                p.VeOut = Path.Combine(p.TempDir, "resolvenextlite_ve.png");
                p.PreArgs = "-hide_banner -nostdin -y -loglevel error -i " + Q(job.Path) + " -map 0:v:0 -frames:v 1 -vf format=rgb24 " + Q(p.VeIn);
                p.VeArgs = "upscale " + Q(p.VeIn) + " -o " + Q(p.VeOut) + " " + veArgs;
                p.EncArgs = "-hide_banner -nostdin -y -loglevel warning -i " + Q(p.VeOut) + " -frames:v 1 -update 1 " + Q(st.Intermediate);
            }
            else
            {
                p.Streamed = true;
                p.Batch = (int)Math.Max(8, Math.Min(96, 450e6 / ((double)ow * oh * 3)));
                p.VeTemplate = "upscale \"%IN%\" -o \"%OUT%\" " + veArgs;
                p.PreArgs = "-hide_banner -nostdin -loglevel error -i " + Q(job.Path) + " -map 0:v:0 -an -sn -dn -vf format=rgb24 -r " + rate + " -f image2pipe -c:v png -compression_level 1 -";
                p.EncArgs = "-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats " +
                            "-f image2pipe -framerate " + rate + " -c:v png -i - -i " + Q(job.Path) +
                            " -map 0:v:0 -map 1:a? -vf " + Q("scale=" + ow + ":" + oh + ":out_color_matrix=" + m709 + ":out_range=tv,format=yuv444p") +
                            " -c:v libx264 -qp 0 -preset ultrafast -color_primaries " + m709 + " -color_trc " + m709 + " -colorspace " + m709 +
                            (job.IsDsdAudio ? " -af " + Q("aresample=176400,lowpass=f=40000,volume=2.0") + " -c:a flac" : " -c:a copy") + " -sn -shortest " + Q(st.Intermediate);
            }
            st.Plan = p;
            return st;
        }
    }
}
