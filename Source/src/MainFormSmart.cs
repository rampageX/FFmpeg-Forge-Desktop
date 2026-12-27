using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.2 — Forge Smart Encode rows (VIDEO SETTINGS), Encoding Lab and AutoPilot 2.0 entry points.
    public partial class MainForm
    {
        ComboBox cbSmart;
        NumericUpDown nuSmartVmaf, nuSmartSize;
        CheckBox chkSmartAll;
        Label lblSmartVmaf, lblSmartSize, lblSmartInfo;

        // 4.3 — Forge HQ engine row (the encoding of Forge Downloader for the conversions)
        ComboBox cbEngine;
        Label lblEngineInfo;

        void BuildHqRow()
        {
            cbEngine = Combo("Standard", ForgeHq.Name, ForgeHq.Name4K, ForgeHq.NameXq);
            cbEngine.DropDownWidth = Theme.S(400);
            AddRow(secVideo, "Encoding engine", cbEngine);
            lblEngineInfo = new Label { Text = "", ForeColor = Theme.Muted, Font = fSmall, AutoSize = true, MaximumSize = new Size(Theme.S(380), 0), Margin = new Padding(0, 0, 0, Theme.S(4)) };
            AddRow(secVideo, null, lblEngineInfo);
            tips.SetToolTip(cbEngine, "Forge HQ: the best quality of every video codec (CRF 0), for very sharp videos.\n" +
                "x264 CRF 0 (lossless), x265 CRF 0, AV1 CRF 1 and VP9 CRF 0 in 10-bit, NVENC CQ 1, Quick Sync / AMF quality 1, MPEG q 1;\n" +
                "at least the slow preset, SVT-AV1 tuned for sharpness (tune=0). Video enlargements run on the graphics card: NVIDIA with CUDA\n" +
                "(Lanczos, no Vulkan), AMD / Intel with FSR 1 (EASU + RCAS, Vulkan); otherwise, and for the other resizes, Lanczos with\n" +
                "accurate rounding and full chroma interpolation, then contrast adaptive sharpening.\n" +
                "Forge 4KHQ adds a fine sharpening for a crisp 4K picture, without denoise: a light luma unsharp mask at the source scale\n" +
                "before the resize, then CAS 0.6 after an enlargement (FSR 1: RCAS 0.9).\n" +
                "Forge XQ Super combines Forge HQ Upscale + FSR 1 + Forge 4KHQ: 4KHQ fine sharpening, then FSR 1 (EASU + RCAS 0.9) first\n" +
                "for every enlargement, also on NVIDIA (CUDA / Lanczos only when Vulkan does not work), and the Forge HQ encoder at CRF 0.\n" +
                "Quality, Bitrate and Smart Encode are not used. Files are very large and the encode is slower.\n" +
                "H.264 at CRF 0 is lossless (High 4:4:4 Predictive profile): some TVs, phones and browsers cannot play it — choose H.265 or AV1 for them.");
            cbEngine.SelectedIndexChanged += (s2, e2) => { UpdateEngineInfo(); UpdateSmartRows(); };
            UpdateEngineInfo();
        }

        void UpdateEngineInfo()
        {
            if (cbEngine == null) return;
            bool hq = cbEngine.SelectedIndex >= 1;
            lblEngineInfo.Visible = hq;
            lblEngineInfo.Text = cbEngine.SelectedIndex == 3
                ? "Forge HQ Upscale + FSR 1 + Forge 4KHQ: fine sharpening at the source scale, FSR 1 (EASU + RCAS 0.9) first for the enlargements, CRF 0. Pictures and videos. Very large files."
                : cbEngine.SelectedIndex == 2
                ? "Fine 4K sharpness, no denoise: detail sharpening at the source scale, GPU upscaling (NVIDIA CUDA / FSR 1) + sharpening, CRF 0. Choose 3840 x 2160. Very large files."
                : "CRF 0, GPU upscaling (NVIDIA CUDA / FSR 1) + sharpening. Quality, Bitrate and Smart Encode are not used. Very large files; H.264 CRF 0 is lossless (some players cannot read it).";
            if (lblEngineInfo.Parent != null) lblEngineInfo.Parent.PerformLayout();
        }

        void BuildSmartRows()
        {
            cbSmart = Combo("Off (use Quality)", "Target VMAF score", "Target file size", "Best quality / size (VMAF 95)");
            cbSmart.DropDownWidth = Theme.S(300);
            AddRow(secVideo, "Smart Encode", cbSmart);
            nuSmartVmaf = Num(60, 99.5m, 95, 1); nuSmartVmaf.Increment = 0.5m;
            lblSmartVmaf = AddRow(secVideo, "   Target VMAF", nuSmartVmaf);
            nuSmartSize = Num(1, 10000000, 700, 0); nuSmartSize.Increment = 50;
            lblSmartSize = AddRow(secVideo, "   Target size (MB)", nuSmartSize);
            chkSmartAll = Check("Try other codecs (H.264, HEVC, AV1, VVC, NVENC)");
            AddRow(secVideo, null, chkSmartAll);
            lblSmartInfo = new Label { Text = "", ForeColor = Theme.Muted, Font = fSmall, AutoSize = true, MaximumSize = new Size(Theme.S(380), 0), Margin = new Padding(0, 0, 0, Theme.S(4)) };
            AddRow(secVideo, null, lblSmartInfo);
            tips.SetToolTip(cbSmart, "Forge Smart Encode: before the export, representative samples of the video (made with your filters and size)\n" +
                "are encoded at several quality values and scored with VMAF against a lossless copy. The encode then uses the\n" +
                "smallest setting that reaches the VMAF target, or the best quality that fits the target size.");
            tips.SetToolTip(nuSmartVmaf, "VMAF (0-100, Netflix): 95 = visually transparent for most people, 93 = excellent, 90 = very good, 80 = good.");
            tips.SetToolTip(nuSmartSize, "Size of the whole file (video + audio). The audio bitrate is subtracted from the budget.");
            tips.SetToolTip(chkSmartAll, "Unticked: only the chosen video codec is tuned. Ticked: every codec the container accepts is measured\nand the best one is used (longer analysis).");
            EventHandler u = (s2, e2) => UpdateSmartRows();
            cbSmart.SelectedIndexChanged += u; chkSmartAll.CheckedChanged += u; cbVCodec.SelectedIndexChanged += u; nuSmartVmaf.ValueChanged += u; nuSmartSize.ValueChanged += u;
            UpdateSmartRows();
        }

        void UpdateSmartRows()
        {
            if (cbSmart == null) return;
            int m = cbSmart.SelectedIndex;
            lblSmartVmaf.Visible = nuSmartVmaf.Visible = m == 1;
            lblSmartSize.Visible = nuSmartSize.Visible = m == 2;
            chkSmartAll.Visible = lblSmartInfo.Visible = m > 0;
            if (m == 0) return;
            if (cbEngine != null && cbEngine.SelectedIndex >= 1)
            {
                lblSmartInfo.Text = "Not used with the Forge HQ engine: the video is encoded at the best quality of the codec (CRF 0).";
                lblSmartInfo.ForeColor = Theme.Accent1;
                return;
            }
            string vk = cbVCodec.SelectedItem is Choice ? ((Choice)cbVCodec.SelectedItem).Key : "auto";
            if (vk == "auto" || string.IsNullOrEmpty(vk)) vk = CurrentFormat != null ? CurrentFormat.VCodec : "h264";
            string own = SmartEncode.FromVCodec(vk);
            string metric = string.IsNullOrEmpty(Runner.FFmpeg) || SmartEncode.HasVmaf ? "VMAF" : "SSIM (this FFmpeg has no libvmaf)";
            lblSmartInfo.Text = (chkSmartAll.Checked ? "Every codec the container accepts is measured; the best one is used." :
                                 own != null ? "Tunes " + SmartEncode.Find(own).Label + "." : "The chosen codec cannot be tuned: tick \"Try other codecs\" or choose H.264 / HEVC / AV1 / VVC / NVENC.") +
                                "\nScore: " + metric + ". The analysis adds about 1 to 5 minutes per codec before the export (speed setting used for the tests too)." +
                                " Quality and Bitrate are ignored while Smart Encode is on.";
            lblSmartInfo.ForeColor = own == null && !chkSmartAll.Checked ? Theme.Accent1 : Theme.Muted;
        }

        SmartSettings SmartSnapshot(MediaKind k)
        {
            if (cbSmart == null || k != MediaKind.Video || cbSmart.SelectedIndex <= 0) return null;
            if (cbEngine != null && cbEngine.SelectedIndex >= 1) return null;      // 4.3: Forge HQ encodes at CRF 0, nothing to search
            return new SmartSettings { Mode = cbSmart.SelectedIndex, Vmaf = (double)nuSmartVmaf.Value, SizeMB = (double)nuSmartSize.Value, AllCodecs = chkSmartAll.Checked,
                                       Hq = cbEngine != null && cbEngine.SelectedIndex >= 1 };
        }

        void LoadSmartSettings(Func<string, int, int> gi)
        {
            if (cbSmart == null) return;
            cbSmart.SelectedIndex = Math.Max(0, Math.Min(3, gi("smart_mode", 0)));
            string v; double d;
            if (settings.TryGetValue("smart_vmaf", out v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) nuSmartVmaf.Value = (decimal)Math.Max(60, Math.Min(99.5, d));
            nuSmartSize.Value = Math.Max(1, Math.Min(10000000, gi("smart_size", 700)));
            chkSmartAll.Checked = gi("smart_all", 0) == 1;
            if (cbEngine != null) cbEngine.SelectedIndex = Math.Max(0, Math.Min(3, gi("hq_engine", 0)));
            UpdateSmartRows();
        }

        void SaveSmartSettings()
        {
            if (cbSmart == null) return;
            settings["smart_mode"] = cbSmart.SelectedIndex.ToString();
            settings["smart_vmaf"] = nuSmartVmaf.Value.ToString(CultureInfo.InvariantCulture);
            settings["smart_size"] = ((int)nuSmartSize.Value).ToString();
            settings["smart_all"] = chkSmartAll.Checked ? "1" : "0";
            if (cbEngine != null) settings["hq_engine"] = cbEngine.SelectedIndex.ToString();
        }

        /// Runs Smart Encode for the final FFmpeg command of a conversion. Returns the new arguments, or null to keep them.
        string SmartForJob(Job rjob, ConvSettings rs, string outPath, ref double expected, out long predicted)
        {
            predicted = 0;
            if (rs.Smart == null || !rs.Smart.On) return null;
            if (rs.KeepVideo) { UI(() => Log("   Smart Encode: the video stream is copied — skipped.", Theme.Accent1)); return null; }
            string vk = rs.VCodec == "auto" || string.IsNullOrEmpty(rs.VCodec) ? rs.Format.VCodec : rs.VCodec;
            if (vk == "copy") { UI(() => Log("   Smart Encode: the video stream is copied — skipped.", Theme.Accent1)); return null; }
            UI(() => statusLbl.Text = "Smart Encode analysis…  —  " + Path.GetFileName(rjob.Path));
            string serr;
            var r = SmartEncode.ForConversion(rjob, rs, rs.Format.Ext, vk, l => UI(() => Log("   " + l, Theme.Muted)), () => cancelRequested, out serr);
            if (r == null)
            {
                if (serr != null && !cancelRequested) UI(() => Log("   Smart Encode: " + serr + " The Quality setting is used.", Theme.Accent1));
                return null;
            }
            var rs2 = rs.Clone();
            rs2.ForceVideoArgs = r.Args;
            double e2; string exe2, args2, err2; Rtx.DriverPlan plan2;
            BuildJobCommand(rjob, rs2, outPath, out exe2, out args2, out e2, out err2, out plan2);
            if (args2 == null || exe2 != Runner.FFmpeg || plan2 != null) { UI(() => Log("   Smart Encode: " + (err2 ?? "the command could not be rebuilt") + " — the Quality setting is used.", Theme.Accent1)); return null; }
            expected = e2;
            predicted = r.PredictedBytes;
            string msg = "   Smart Encode → " + r.Codec.Label + ", " + r.Codec.Param + " " + r.Q + " (" + SmartEncode.MetricName + " " + r.Score.ToString("0.0", CultureInfo.InvariantCulture) +
                         " on the samples, video about " + SmartEncode.Size(r.PredictedBytes) + ")" + (r.Reached ? "" : " — target not reached, closest setting used");
            UI(() => Log(msg, r.Reached ? Theme.Success : Theme.Accent1));
            return args2;
        }

        void OpenEncodingLab()
        {
            var job = SelectedJob();
            if (job == null || job.Kind != MediaKind.Video) job = list.Items.Cast<ListViewItem>().Select(it => (Job)it.Tag).FirstOrDefault(x => x.Kind == MediaKind.Video);
            if (job == null) { Log("Encoding Lab: add a video first.", Theme.Accent1); return; }
            if (string.IsNullOrEmpty(Runner.FFmpeg)) { Log("Encoding Lab needs FFmpeg (FFmpeg location…).", Theme.Error); return; }
            using (var f = new EncodingLabForm(job, Math.Max(0, cbPreset.SelectedIndex)))
            {
                f.ShowDialog(this);
                if (f.Chosen == null) return;
                // use the winner in the main window: its codec + Smart Encode with the same target
                if (category != MediaKind.Video) SetCategory(MediaKind.Video);
                string want = SmartEncode.ToVCodec(f.Chosen.Codec.Key);
                for (int i = 0; i < cbVCodec.Items.Count; i++) { var c = cbVCodec.Items[i] as Choice; if (c != null && c.Key == want) { cbVCodec.SelectedIndex = i; break; } }
                cbSmart.SelectedIndex = f.Target.Mode;
                if (f.Target.Mode == 1) nuSmartVmaf.Value = (decimal)Math.Max(60, Math.Min(99.5, f.Target.Vmaf));
                if (f.Target.Mode == 2) nuSmartSize.Value = (decimal)Math.Max(1, f.Target.SizeMB);
                chkSmartAll.Checked = false;
                nuVBitrate.Value = 0;
                Log("Encoding Lab: " + f.Chosen.Codec.Label + " selected, Smart Encode set to the same target (" + cbSmart.Text + ").", Theme.Success);
            }
        }

        void OpenAutoPilot2()
        {
            var job = SelectedJob();
            if (job == null || job.Kind != MediaKind.Video) job = list.Items.Cast<ListViewItem>().Select(it => (Job)it.Tag).FirstOrDefault(x => x.Kind == MediaKind.Video);
            if (job == null) { Log("Forge AutoPilot 2.0: add a video first.", Theme.Accent1); return; }
            if (string.IsNullOrEmpty(Runner.FFmpeg)) { Log("Forge AutoPilot 2.0 needs FFmpeg (FFmpeg location…).", Theme.Error); return; }
            string dir = chkSameDir.Checked || string.IsNullOrWhiteSpace(txtOutDir.Text) ? Path.GetDirectoryName(job.Path) : txtOutDir.Text;
            ConvSettings snap = null; try { snap = Snapshot(); } catch { }
            using (var f = new AutoPilot2Form(job, dir, Math.Max(0, cbPreset.SelectedIndex), (s, c) => UI(() => Log(s, c)), snap))
                f.ShowDialog(this);
        }
    }
}
