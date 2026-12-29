using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.2: what users may do with the results of each AI model / engine: free (personal and commercial use),
    /// free with conditions, or non-commercial only. Shown in the AI Model Manager (badges), in the "Model licences"
    /// window, before a non-commercial model is installed, and when a conversion or a tool uses one.
    public enum ModelUse { Free, Conditions, NonCommercial, Check }

    public class ModelLicenseInfo
    {
        public string Name, Licence, Note;
        public ModelUse Use;
        public ModelLicenseInfo(string name, ModelUse use, string licence, string note) { Name = name; Use = use; Licence = licence; Note = note; }
    }

    public static class ModelLicenses
    {
        public const string Checked = "Licences as published by the authors of each model, checked in December 2026.";

        public static readonly List<ModelLicenseInfo> All = new List<ModelLicenseInfo>
        {
            // ---- non-commercial only
            new ModelLicenseInfo("CodeFormer", ModelUse.NonCommercial, "S-Lab License 1.0",
                "Face restoration (Restoration Studio). Non-commercial use only: for commercial work choose GFPGAN v1.4 (free) in Restoration Studio > Faces."),
            new ModelLicenseInfo("ProPainter", ModelUse.NonCommercial, "S-Lab License 1.0",
                "Object removal in videos (Forge Toolbox > Object). Non-commercial use only. LaMa (pictures) is free."),
            new ModelLicenseInfo("Depth Anything V2", ModelUse.NonCommercial, "Small: Apache-2.0 · Base / Large: CC-BY-NC-4.0",
                "Depth maps (Forge Toolbox). The Base and Large models are non-commercial only; the Small model is free, also for commercial work."),
            new ModelLicenseInfo("MoGe-2 normal map", ModelUse.NonCommercial, "weights CC BY-NC-SA 4.0 · code MIT (MoGe, utils3d-moge)",
                "Normal maps in the Explorer menu (4.3). The MoGe-2 weights are non-commercial only, with attribution (Microsoft), and what you make from them must be shared under the same licence."),
            // ---- free with conditions
            new ModelLicenseInfo("LTX 2.5 Upscale (WanGP)", ModelUse.Conditions, "LTX-2 Community License · WanGP Community License 2.0",
                "LTX-2 / LTX 2.5 models (also used by the LoRAs): free, also commercially, for people and organisations with less than US$10 million annual revenue; above that Lightricks requires a paid licence. WanGP: free, its results may be sold (credit WanGP when you sell them); WanGP itself may not be resold. Each LoRA keeps the licence of its author."),
            new ModelLicenseInfo("AI Denoiser models (Nomos8k HAT-L, NomosUni DAT, PurePhoto SPAN) and Forge DVD → 1080p (NomosUni SPAN)", ModelUse.Conditions, "CC BY 4.0",
                "Free, also for commercial work, if you credit the author (Philip Hofmann) where you publish the result."),
            new ModelLicenseInfo("GFPGAN v1.4", ModelUse.Free, "Apache-2.0",
                "Free, also commercially. Its repository lists third-party parts under other licences (StyleGAN2, DFDNet) that version 1.4 does not use as such; read it for large commercial projects."),
            // ---- your own models / programs
            new ModelLicenseInfo("LTX 2.5 CQ Enhancer", ModelUse.Check, "LoRA: no licence stated · base model: LTX-2 Community License · WanGP Community License 2.0",
                "The CQ Enhancer LoRAs (huggingface.co/CQdesign/LTX-2.5-CQ-Video-and-Image-Enhancer-LoRAs) are published without a licence: their author has not said how they may be used. Use them for your own personal work only, unless the author states otherwise. The base model and WanGP have their own conditions, see \"LTX 2.5 Upscale (WanGP)\"."),
            new ModelLicenseInfo("ReCaVSR", ModelUse.Check, "weights: no licence stated · code: Apache-2.0 (ReCaVSR, USTC), GPL-3.0 (ComfyUI, ComfyUI-ReCaVSR) · base model Wan2.2 TI2V-5B: Apache-2.0",
                "The ReCaVSR weights (huggingface.co/kopper/ReCaVSR) are published without a licence: their authors have not said how they may be used. Use them for your own personal work only, unless the authors state otherwise."),
            new ModelLicenseInfo("UniMotionDeblur", ModelUse.Check, "weights: Apache-2.0 · code (DeepRFTv3): no licence file",
                "Motion-blur removal in the Explorer menu (4.3). The weights (huggingface.co/XintianMao1997/UniMotionDeblur) are Apache-2.0, but the DeepRFTv3 code that builds the network is published without a licence file: use it for your own personal work only, unless its authors state otherwise."),
            new ModelLicenseInfo("Your own models (custom AI, LoRAs)", ModelUse.Check, "the licence of each file",
                "Models and LoRAs you add yourself (Python / ONNX AI section, LoRAs section) keep the licence of their author: read it on the page you downloaded them from before commercial use."),
            new ModelLicenseInfo("ResolveNext Lite", ModelUse.Check, "model: published by Visual Enhancer (Merserk) · check its licence",
                "ResolveNext Lite runs inside your own Visual Enhancer installation, which downloads the model itself. FFmpeg Forge neither contains nor redistributes it: read the licence shown by Visual Enhancer (Models tab) before commercial use."),
            new ModelLicenseInfo("Visual Enhancer", ModelUse.Check, "its own licence",
                "VE_CLI.exe is your own installation of a separate program, under its own licence."),
            // ---- free (personal and commercial use)
            new ModelLicenseInfo("AI runtime + AI Denoiser (SCUNet)", ModelUse.Free, "Apache-2.0 (SCUNet) · BSD / MIT (runtime)", null),
            new ModelLicenseInfo("SeedVR2", ModelUse.Free, "Apache-2.0", null),
            new ModelLicenseInfo("RazorNext", ModelUse.Free, "Apache-2.0", null),
            new ModelLicenseInfo("VisionNext", ModelUse.Free, "Apache-2.0", "Also VOSR 2.0 ×2 of the Explorer menu (4.3)."),
            new ModelLicenseInfo("OpenModelDB", ModelUse.Conditions, "one licence per model", "2027.0. 664 models by many authors (openmodeldb.info). The licence of each model is shown before you choose it; about 4 out of 10 are for non-commercial use only, and a few state none."),
            new ModelLicenseInfo("Stem Studio models", ModelUse.Conditions, "MIT · not stated", "2027.0. BS-RoFormer. 53 stems: MIT (ZFTurbo / MVSep). Vocals (viperx) and male / female (aufr33): their authors state no licence, ask them before a commercial use."),
            new ModelLicenseInfo("Steppe 2.1", ModelUse.Free, "MIT", "Included (5.1). TensorForger, github.com/TensorForger/ComfyUI-Steppe; AyVAE adapted from KVAE-2D-3.0 (Kandinsky Lab, MIT)."),
            new ModelLicenseInfo("MIRNet-v2", ModelUse.NonCommercial, "Academic Public License", "Included (5.1). Syed Waqas Zamir et al., github.com/swz30/MIRNetv2. Personal, teaching and research use; for commercial use, ask the authors."),
            new ModelLicenseInfo("WinkyUpscaler 2", ModelUse.Free, "Apache-2.0", "Included (5.1). Luca Castelli (zyromay / Winky, getwinky.me). Runs on ONNX Runtime (Microsoft, MIT) and DirectML."),
            new ModelLicenseInfo("HEART ×4", ModelUse.Free, "Apache-2.0", "Explorer menu (4.3). Philip Hofmann; trained on CC0 pictures only."),
            new ModelLicenseInfo("FlashVSR v1.1", ModelUse.Free, "Apache-2.0", "Explorer menu (4.3). OpenImagingLab; Wan 2.1 1.3B streaming one-step diffusion VSR. Generated detail is invented by the model."),
            new ModelLicenseInfo("Kandinsky ImageSR 2.0", ModelUse.Free, "MIT · VAE Apache-2.0 (FLUX.1-schnell)", "Explorer menu (4.3). Kandinsky Lab; one-step diffusion super-resolution x1 / x2 / x4. Generated detail (hair, skin, text) is invented by the model: check it before professional use."),
            new ModelLicenseInfo("GPU engines (DirectML, OpenVINO, TensorRT)", ModelUse.Free, "MIT · Apache-2.0 · NVIDIA software licence", "GPU Engine 2.0 (5.0). ONNX Runtime (Microsoft, MIT); DirectML redistributable (Microsoft); OpenVINO (Intel, Apache-2.0); TensorRT for RTX (NVIDIA). Not included, installed on request."),
            new ModelLicenseInfo("SFace (identity check)", ModelUse.Free, "Apache-2.0", "Face Preserve (5.0). OpenCV Zoo; compares the restored face with the original. Not included, downloaded on first use."),
            new ModelLicenseInfo("OptiPulsar", ModelUse.Free, "Apache-2.0", null),
            new ModelLicenseInfo("Kandinsky", ModelUse.Free, "Apache-2.0", null),
            new ModelLicenseInfo("QTGMC", ModelUse.Free, "GPL / MIT", null),
            new ModelLicenseInfo("RIFE", ModelUse.Free, "MIT", null),
            new ModelLicenseInfo("Demucs", ModelUse.Free, "MIT", null),
            new ModelLicenseInfo("Whisper", ModelUse.Free, "MIT", null),
            new ModelLicenseInfo("Colorization (ECCV16)", ModelUse.Free, "BSD-2-Clause", null),
            new ModelLicenseInfo("OpenColorIO", ModelUse.Free, "BSD-3-Clause", null),
            new ModelLicenseInfo("HDR10+ tool", ModelUse.Free, "MIT", null),
            new ModelLicenseInfo("DeepFilterNet", ModelUse.Free, "MIT / Apache-2.0", null),
            new ModelLicenseInfo("RNNoise models", ModelUse.Free, "no licence (the author states they are not subject to copyright)", null),
            new ModelLicenseInfo("Dereverberation (WPE)", ModelUse.Free, "MIT", null),
            new ModelLicenseInfo("AudioSR", ModelUse.Free, "MIT", null),
            new ModelLicenseInfo("CLAP", ModelUse.Free, "Apache-2.0", null),
            new ModelLicenseInfo("Vision tools", ModelUse.Free, "Apache-2.0 · GPL-3.0 (Robust Video Matting)", "Depth Anything Base / Large: see above."),
            new ModelLicenseInfo("MediaInfo / OpenImageIO / RAW", ModelUse.Free, "BSD-2 / Apache-2.0 / MIT (LibRaw LGPL)", null),
            new ModelLicenseInfo("yt-dlp + Deno", ModelUse.Free, "Unlicense / MIT", "Free tools; the rights to the videos you download stay with their owners."),
            new ModelLicenseInfo("ExifTool", ModelUse.Free, "Perl Artistic / GPL", null),
            new ModelLicenseInfo("Real-ESRGAN", ModelUse.Free, "BSD-3-Clause", null),
            new ModelLicenseInfo("HAT", ModelUse.Free, "Apache-2.0", null),
            new ModelLicenseInfo("DAT", ModelUse.Free, "Apache-2.0", null),
            new ModelLicenseInfo("SwinIR", ModelUse.Free, "Apache-2.0", null),
            new ModelLicenseInfo("BasicVSR++", ModelUse.Free, "Apache-2.0", null),
            new ModelLicenseInfo("RealBasicVSR", ModelUse.Free, "Apache-2.0", null),
            new ModelLicenseInfo("FILM", ModelUse.Free, "Apache-2.0", null),
            new ModelLicenseInfo("GMFSS Fortuna", ModelUse.Free, "MIT", null),
            new ModelLicenseInfo("SAM 2", ModelUse.Free, "Apache-2.0", null),
            new ModelLicenseInfo("Restormer (AI Deblur)", ModelUse.Free, "MIT", null),
            new ModelLicenseInfo("LaMa", ModelUse.Free, "Apache-2.0", null),
            new ModelLicenseInfo("BiRefNet", ModelUse.Free, "MIT", null),
        };

        public static ModelLicenseInfo For(string name)
        {
            if (name == null) return null;
            return All.FirstOrDefault(m => m.Name == name) ?? All.FirstOrDefault(m => name.StartsWith(m.Name, StringComparison.OrdinalIgnoreCase));
        }

        public static string Badge(ModelUse u)
        {
            switch (u)
            {
                case ModelUse.NonCommercial: return "NON-COMMERCIAL ONLY";
                case ModelUse.Conditions: return "FREE · WITH CONDITIONS";
                case ModelUse.Check: return "CHECK ITS LICENCE";
                default: return "FREE · COMMERCIAL USE OK";
            }
        }

        public static Color BadgeColor(ModelUse u)
        {
            switch (u)
            {
                case ModelUse.NonCommercial: return Theme.Error;
                case ModelUse.Conditions: return Theme.Accent1;
                case ModelUse.Check: return Theme.Muted;
                default: return Theme.Success;
            }
        }

        public static string Sentence(ModelLicenseInfo m)
        {
            switch (m.Use)
            {
                case ModelUse.NonCommercial: return m.Name + " (" + m.Licence + "): NON-COMMERCIAL USE ONLY. Do not use its results in paid or commercial work.";
                case ModelUse.Conditions: return m.Name + " (" + m.Licence + "): free with conditions. " + (m.Note ?? "");
                case ModelUse.Check: return m.Name + ": " + (m.Note ?? "check its licence.");
                default: return m.Name + " (" + m.Licence + "): free, also for commercial work.";
            }
        }

        /// The models a conversion with these settings uses (names of this catalogue)
        public static List<ModelLicenseInfo> InUse(ConvSettings s)
        {
            var n = new List<string>();
            if (s == null) return new List<ModelLicenseInfo>();
            var r = s.Restore;
            if (r != null && r.Enabled)
            {
                if (r.Faces) n.Add(r.FaceModel == 0 ? "CodeFormer" : "GFPGAN v1.4");
                if (r.Colorize) n.Add("Colorization (ECCV16)");
                if (r.Deblur) n.Add("Restormer (AI Deblur)");
                if (r.Interp) n.Add(new[] { "RIFE", "FILM", "GMFSS Fortuna" }[Math.Max(0, Math.Min(2, r.InterpEngine))]);
            }
            if (s.LtxOn) n.Add("LTX 2.5 Upscale (WanGP)");
            if (s.Lora != null && s.Lora.Enabled) n.Add("Your own models (custom AI, LoRAs)");
            if (s.Seed != null && s.Seed.Enabled) n.Add("SeedVR2");
            if (s.Vision != null && s.Vision.Enabled)
            {
                n.Add(s.Vision.Cq ? "LTX 2.5 CQ Enhancer" : s.Vision.Steppe ? "Steppe 2.1" : s.Vision.Mirnet ? "MIRNet-v2" : s.Vision.Winky ? "WinkyUpscaler 2" : s.Vision.Razor ? "RazorNext" : s.Vision.Opti ? "OptiPulsar" : s.Vision.Resolve ? "ResolveNext Lite" : "VisionNext");
                if (s.Vision.Engine == 1 && !s.Vision.Winky && !s.Vision.Cq) n.Add("Visual Enhancer");
            }
            if (s.DeblurEnabled) n.Add("Visual Enhancer");
            if (s.KdEnabled) n.Add("Kandinsky");
            if (s.DnEnabled) n.Add(s.DnModel == null || s.DnModel == "scunet" ? "AI runtime + AI Denoiser (SCUNet)" : "AI Denoiser models (Nomos8k HAT-L, NomosUni DAT, PurePhoto SPAN)");
            if (s.CaiEnabled && !string.IsNullOrEmpty(s.CaiModel))
            {
                string m = System.IO.Path.GetFileName(s.CaiModel).ToLowerInvariant();
                string lib = m.Contains("esrgan") ? "Real-ESRGAN" : m.Contains("hat") ? "HAT" : m.Contains("dat") ? "DAT" : m.Contains("swinir") ? "SwinIR"
                           : m.Contains("realbasicvsr") ? "RealBasicVSR" : m.Contains("basicvsr") ? "BasicVSR++" : null;
                n.Add(lib ?? "Your own models (custom AI, LoRAs)");
            }
            return n.Distinct().Select(For).Where(x => x != null).ToList();
        }

        static readonly HashSet<string> confirmed = new HashSet<string>();

        /// Before a non-commercial (or conditional) model is used: a message once per session and model.
        /// Returns false when the user cancels.
        public static bool ConfirmUse(IWin32Window owner, IEnumerable<ModelLicenseInfo> models)
        {
            var todo = models.Where(m => (m.Use == ModelUse.NonCommercial || m.Use == ModelUse.Conditions) && !confirmed.Contains(m.Name)).ToList();
            if (todo.Count == 0) return true;
            bool nc = todo.Any(m => m.Use == ModelUse.NonCommercial);
            string text = (nc ? "This work uses an AI model that must NOT be used commercially:\n\n" : "This work uses an AI model with licence conditions:\n\n") +
                          string.Join("\n\n", todo.Select(m => "• " + Sentence(m)).ToArray()) +
                          "\n\nThe other AI models of FFmpeg Forge are free, also for commercial work (Tools > Model licences).\n\nContinue?";
            var r = MessageBox.Show(owner, text, AppInfo.Name + " — model licence", MessageBoxButtons.OKCancel, nc ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            if (r != DialogResult.OK) return false;
            foreach (var m in todo) confirmed.Add(m.Name);
            return true;
        }

        public static void ShowWindow(IWin32Window owner)
        {
            using (var f = new ModelLicensesForm()) f.ShowDialog(owner);
        }
    }

    /// 4.2: the licence of every AI model, grouped: non-commercial, with conditions, your own models, free.
    public class ModelLicensesForm : Form
    {
        public ModelLicensesForm()
        {
            Text = AppInfo.Name + " — Model licences";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(860), Theme.S(760));
            MinimumSize = new Size(Theme.S(620), Theme.S(420));
            AppIcon.Apply(this);
            var head = new Panel { Dock = DockStyle.Top, Height = Theme.S(136), BackColor = Theme.Panel };
            head.Paint += (s, e) =>
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                Icons.Draw(g, "cube", new RectangleF(Theme.S(20), Theme.S(20), Theme.S(30), Theme.S(30)), Theme.Cyan);
                using (var f1 = new Font("Segoe UI Semibold", 15f)) TextRenderer.DrawText(g, "Model licences — what you may do with the results", f1, new Point(Theme.S(62), Theme.S(14)), Theme.Text);
                using (var f2 = new Font("Segoe UI", 9.5f))
                    TextRenderer.DrawText(g, "FREE: personal and commercial work at no cost.   NON-COMMERCIAL ONLY: personal use, study and research — do not use the results " +
                        "in paid or commercial work (client jobs, monetised videos, products).   WITH CONDITIONS: read the note.\n" + ModelLicenses.Checked +
                        " This is information, not legal advice: the licence published by each author is what counts.",
                        f2, new Rectangle(Theme.S(64), Theme.S(46), head.Width - Theme.S(84), head.Height - Theme.S(50)), Theme.Muted, TextFormatFlags.WordBreak);
            };
            head.Resize += (s, e) => head.Invalidate();
            var list = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Bg, Padding = new Padding(Theme.S(16), Theme.S(10), Theme.S(16), Theme.S(10)) };
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(56), BackColor = Theme.Side, Padding = new Padding(Theme.S(16), Theme.S(10), Theme.S(16), Theme.S(10)) };
            var foot = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft,
                                   Text = ModelLicenses.All.Count(m => m.Use == ModelUse.NonCommercial) + " non-commercial · " + ModelLicenses.All.Count(m => m.Use == ModelUse.Free) + " free · " +
                                          ModelLicenses.All.Count(m => m.Use == ModelUse.Conditions) + " with conditions" };
            var bClose = new FlatBtn("Close") { Dock = DockStyle.Right, Width = Theme.S(110) };
            bClose.Click += (s, e) => Close();
            bottom.Controls.Add(foot); bottom.Controls.Add(bClose);
            Controls.Add(list); Controls.Add(bottom); Controls.Add(head);

            var order = new[] { ModelUse.NonCommercial, ModelUse.Conditions, ModelUse.Check, ModelUse.Free };
            var titles = new Dictionary<ModelUse, string> {
                { ModelUse.NonCommercial, "Non-commercial use only" }, { ModelUse.Conditions, "Free, with conditions" },
                { ModelUse.Check, "Your own models and programs" }, { ModelUse.Free, "Free — personal and commercial use" } };
            var rows = new List<Control>();
            foreach (var u in order)
            {
                var items = ModelLicenses.All.Where(m => m.Use == u).ToList();
                if (items.Count == 0) continue;
                rows.Add(new Label { Dock = DockStyle.Top, Height = Theme.S(36), Text = titles[u].ToUpperInvariant(), ForeColor = ModelLicenses.BadgeColor(u),
                                     Font = new Font("Segoe UI Semibold", 10.5f), TextAlign = ContentAlignment.BottomLeft });
                foreach (var m in items) rows.Add(Row(m));
            }
            list.SuspendLayout();
            for (int i = rows.Count - 1; i >= 0; i--) list.Controls.Add(rows[i]);
            list.ResumeLayout(true);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        static Control Row(ModelLicenseInfo m)
        {
            var row = new Panel { Dock = DockStyle.Top, Height = Theme.S(56), BackColor = Theme.Bg, Padding = new Padding(0, 0, 0, Theme.S(6)) };
            // the height follows the note, wrapped to the width of the window
            Action fit = () =>
            {
                int h = Theme.S(56);
                if (m.Note != null)
                    using (var f2 = new Font("Segoe UI", 9f))
                        h = Theme.S(56) + TextRenderer.MeasureText(m.Note, f2, new Size(Math.Max(Theme.S(200), row.Width - Theme.S(40)), 0), TextFormatFlags.WordBreak).Height;
                if (row.Height != h) row.Height = h;
            };
            row.Resize += (s, e) => fit();
            var card = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel };
            card.Paint += (s, e) =>
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                var c = ModelLicenses.BadgeColor(m.Use);
                using (var b = new SolidBrush(c)) g.FillRectangle(b, 0, 0, Theme.S(4), card.Height);
                using (var f1 = new Font("Segoe UI Semibold", 10.5f)) TextRenderer.DrawText(g, m.Name, f1, new Point(Theme.S(16), Theme.S(8)), Theme.Text);
                using (var f3 = new Font("Segoe UI Semibold", 8.5f))
                {
                    string badge = ModelLicenses.Badge(m.Use);
                    var sz = TextRenderer.MeasureText(badge, f3);
                    var r = new Rectangle(card.Width - sz.Width - Theme.S(30), Theme.S(8), sz.Width + Theme.S(16), Theme.S(22));
                    using (var p = Theme.Round(r, Theme.S(11))) using (var pen = new Pen(c, 1.2f)) g.DrawPath(pen, p);
                    TextRenderer.DrawText(g, badge, f3, r, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                using (var f2 = new Font("Segoe UI", 9f))
                {
                    TextRenderer.DrawText(g, "Licence: " + m.Licence, f2, new Point(Theme.S(16), Theme.S(30)), Theme.Muted);
                    if (m.Note != null)
                        TextRenderer.DrawText(g, m.Note, f2, new Rectangle(Theme.S(16), Theme.S(50), card.Width - Theme.S(40), card.Height - Theme.S(50)), Theme.Text, TextFormatFlags.WordBreak);
                }
            };
            card.Resize += (s, e) => card.Invalidate();
            row.Controls.Add(card);
            return row;
        }
    }
}
