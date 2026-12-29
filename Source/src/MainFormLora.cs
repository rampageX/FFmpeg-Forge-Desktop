using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.2 — LoRAs section (VIDEO SETTINGS, and IMAGE SETTINGS for pictures): the user's LTX-2 LoRA files, applied during the encode
    /// by the LTX-2 video model through WanGP (see Lora.cs / Ltx.cs).
    public partial class MainForm
    {
        TableLayoutPanel secLora;
        CheckBox chkLora;
        ListView lvLora;
        NumericUpDown nuLoraWeight, nuLoraStrength, nuLoraSeed;
        ComboBox cbLoraBase, cbLoraScale, cbLoraPasses, cbLoraWindow, cbLoraProfile, cbLoraAttn;
        TextBox txtLoraPrompt;
        Label lblLoraStatus, lblLoraInfo;
        FlatBtn loraInstallBtn;
        bool loraSync;
        readonly List<Control> loraRows = new List<Control>();
        readonly Dictionary<TableLayoutPanel, int> loraSlot = new Dictionary<TableLayoutPanel, int>();

        void BuildLoraSection()
        {
            secLora = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, BackColor = Theme.Panel, Margin = new Padding(0, Theme.S(10), 0, 0), Padding = new Padding(0) };
            secLora.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
            secLora.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
            AddRow(secLora, null, new Panel { Height = 1, Dock = DockStyle.Top, BackColor = Theme.Border, Margin = new Padding(0, 0, 0, Theme.S(6)) });
            AddRow(secLora, null, new SectionHeader("LORAS  (LTX-2 VIDEO MODEL)", "sliders") { BackColor = Theme.Panel, Height = Theme.S(30), Font = new Font("Segoe UI Semibold", 9.5f), Margin = new Padding(0, 0, 0, Theme.S(2)) });
            chkLora = Check("Apply LoRAs during the encode (LTX-2 video model, WanGP)");
            AddRow(secLora, null, chkLora);

            // WanGP (shared with LTX 2.5 Upscale)
            lblLoraStatus = new Label { Text = "", ForeColor = Theme.Muted, Font = fSmall, AutoSize = true, MaximumSize = new Size(Theme.S(380), 0), Margin = new Padding(0, Theme.S(2), 0, Theme.S(4)) };
            var bInst = Btn("Install WanGP (LTX 2.5)…", 0); bInst.Dock = DockStyle.Fill; bInst.Height = Theme.S(30); bInst.Font = fSmall;
            bInst.Click += (s2, e2) => InstallLtx();
            loraInstallBtn = bInst;
            var bDir = Btn("WanGP folder…", 0); bDir.Dock = DockStyle.Fill; bDir.Height = Theme.S(30); bDir.Font = fSmall;
            bDir.Click += (s2, e2) => ChooseLtxDir();
            var bar = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0) };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55)); bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
            bar.Controls.Add(bInst, 0, 0); bar.Controls.Add(bDir, 1, 0);
            AddRow(secLora, null, bar); loraRows.Add(bar);
            AddRow(secLora, null, lblLoraStatus); loraRows.Add(lblLoraStatus);

            // LoRA list
            lvLora = new ListView
            {
                View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, MultiSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable,
                BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = fSmall, Dock = DockStyle.Fill,
                Height = Theme.S(112), Margin = new Padding(0, Theme.S(4), 0, Theme.S(2)), ShowItemToolTips = true, AllowDrop = true
            };
            lvLora.Columns.Add("LoRA file (.safetensors)", Theme.S(300));
            lvLora.Columns.Add("Weight", Theme.S(64), HorizontalAlignment.Right);
            lvLora.Resize += (s2, e2) => { try { int w = lvLora.ClientSize.Width - lvLora.Columns[1].Width - 2; if (w > 60) lvLora.Columns[0].Width = w; } catch { } };
            AddRow(secLora, null, lvLora); loraRows.Add(lvLora);

            var bAdd = Btn("Add LoRA…", 0); bAdd.Dock = DockStyle.Fill; bAdd.Height = Theme.S(30); bAdd.Font = fSmall;
            var bRem = Btn("Remove", 0); bRem.Dock = DockStyle.Fill; bRem.Height = Theme.S(30); bRem.Font = fSmall;
            var bar2 = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0) };
            bar2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55)); bar2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
            bar2.Controls.Add(bAdd, 0, 0); bar2.Controls.Add(bRem, 1, 0);
            AddRow(secLora, null, bar2); loraRows.Add(bar2);
            nuLoraWeight = Num(-4, 4, 1, 2); nuLoraWeight.Increment = 0.05m;
            loraRows.Add(AddRow(secLora, "   Weight (selected LoRA)", nuLoraWeight)); loraRows.Add(nuLoraWeight);

            cbLoraBase = Combo(LoraTools.BaseLabels.Cast<object>().ToArray());
            cbLoraBase.DropDownWidth = Theme.S(300);
            loraRows.Add(AddRow(secLora, "   Base model", cbLoraBase)); loraRows.Add(cbLoraBase);
            txtLoraPrompt = Txt("");
            txtLoraPrompt.Multiline = true; txtLoraPrompt.Height = Theme.S(46); txtLoraPrompt.ScrollBars = ScrollBars.Vertical;
            loraRows.Add(AddRow(secLora, "   Prompt / trigger words", txtLoraPrompt)); loraRows.Add(txtLoraPrompt);
            nuLoraStrength = Num(0.05m, 1m, 1m, 2); nuLoraStrength.Increment = 0.05m;
            loraRows.Add(AddRow(secLora, "   Source video strength", nuLoraStrength)); loraRows.Add(nuLoraStrength);
            cbLoraScale = Combo(LoraTools.ScaleLabels.Cast<object>().ToArray());
            loraRows.Add(AddRow(secLora, "   Output size", cbLoraScale)); loraRows.Add(cbLoraScale);
            cbLoraPasses = Combo(LoraTools.PassLabels.Cast<object>().ToArray());
            cbLoraPasses.DropDownWidth = Theme.S(360);
            loraRows.Add(AddRow(secLora, "   Passes", cbLoraPasses)); loraRows.Add(cbLoraPasses);
            cbLoraWindow = Combo(LoraTools.WindowLabels.Cast<object>().ToArray());
            loraRows.Add(AddRow(secLora, "   Window (long videos)", cbLoraWindow)); loraRows.Add(cbLoraWindow);
            cbLoraProfile = Combo(LtxEngine.ProfileLabels.Cast<object>().ToArray());
            cbLoraProfile.DropDownWidth = Theme.S(380);
            loraRows.Add(AddRow(secLora, "   Memory profile", cbLoraProfile)); loraRows.Add(cbLoraProfile);
            cbLoraAttn = Combo(LtxEngine.AttentionLabels.Cast<object>().ToArray());
            cbLoraAttn.DropDownWidth = Theme.S(320);
            loraRows.Add(AddRow(secLora, "   Attention", cbLoraAttn)); loraRows.Add(cbLoraAttn);
            nuLoraSeed = Num(-1, 999999999, -1, 0);
            loraRows.Add(AddRow(secLora, "   Seed (-1 = random)", nuLoraSeed)); loraRows.Add(nuLoraSeed);
            lblLoraInfo = new Label { Text = "", ForeColor = Theme.Muted, Font = fSmall, AutoSize = true, MaximumSize = new Size(Theme.S(380), 0), Margin = new Padding(0, Theme.S(4), 0, 0) };
            AddRow(secLora, null, lblLoraInfo); loraRows.Add(lblLoraInfo);
            // 4.2: licence reminder (LTX-2 model and each LoRA's own licence)
            var lblLoraLicence = new Label { Text = "Licence: LTX-2 is free, also commercially, below US$10 million annual revenue; each LoRA keeps its author's licence (some are non-commercial). Tools > Model licences.",
                                             ForeColor = Theme.Accent1, Font = fSmall, AutoSize = true, MaximumSize = new Size(Theme.S(380), 0), Margin = new Padding(0, Theme.S(4), 0, 0) };
            AddRow(secLora, null, lblLoraLicence); loraRows.Add(lblLoraLicence);

            tips.SetToolTip(chkLora, "LoRAs: your LoRA files for Lightricks' LTX-2 video model (LTX-2, LTX-2.3, LTX-2.5) are applied while the video is encoded.\n" +
                "The source video guides an LTX-2 video-to-video generation run by WanGP with the LoRAs loaded at their weights;\n" +
                "long videos are processed in overlapping windows. Your format, codec, audio, trim, Denoiser and filters are kept.");
            tips.SetToolTip(lvLora, "Tick the LoRAs to apply. Several LoRAs can be combined (each with its own weight).\nDrop .safetensors files here or use Add LoRA. The files stay where they are.");
            tips.SetToolTip(nuLoraWeight, "Weight (multiplier) of the selected LoRA: 1 = as trained, 0.5 = half the effect, 0 = off. Negative values invert it.");
            tips.SetToolTip(cbLoraBase, "The LTX-2 version the LoRAs were trained for. Auto reads it from the file name (\"ltx2.5-…\", \"ltx-2.3-…\", \"ltx-2-19b-…\")\nand uses LTX-2.5 when the name does not say. A LoRA only works on the version it was made for.");
            tips.SetToolTip(txtLoraPrompt, "Text prompt of the generation. Put the LoRA's trigger words here if it has any.\nEmpty = a neutral prompt that asks for the same video (enhancer LoRAs such as the CQ enhancer need no prompt).");
            tips.SetToolTip(nuLoraStrength, "How strongly the source video guides the result (WanGP \"Control Video Strength\").\n1 = closest to the source (recommended for enhancement / restoration LoRAs); lower values give the LoRA more freedom.");
            tips.SetToolTip(cbLoraScale, "Size of the output compared to the source. The generation runs at that size within LTX-2's limit\n(about 2 megapixels, 4K with the tiled passes); FFmpeg scales the result to the exact size.");
            tips.SetToolTip(cbLoraPasses, "1 pass: the whole generation at full resolution, guided by the source (most faithful).\n2 passes: half resolution then a refine pass (faster). Tiled: refine pass in tiles, up to 4K (slow).");
            tips.SetToolTip(cbLoraWindow, "Long videos are generated in windows of this many frames that overlap by 17 frames.\nSmaller windows need less VRAM.");
            tips.SetToolTip(cbLoraProfile, "WanGP memory profile. 4 runs the 22B model on cards with less VRAM by sending it to the GPU part by part\n(needs plenty of system RAM, 32 GB+ recommended). 5 is the fail-safe mode for PCs short of RAM and VRAM.");
            tips.SetToolTip(cbLoraAttn, "Attention backend. SDPA always works; Sage / Flash are faster but must be installed in the WanGP environment.");

            bAdd.Click += (s2, e2) => AddLoraDialog();
            Action remove = () => { foreach (ListViewItem it in lvLora.SelectedItems.Cast<ListViewItem>().ToList()) lvLora.Items.Remove(it); UpdateLoraRows(); };
            bRem.Click += (s2, e2) => remove();
            lvLora.KeyDown += (s2, e2) => { if (e2.KeyCode == Keys.Delete) remove(); };
            lvLora.DragEnter += (s2, e2) => { e2.Effect = e2.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; };
            lvLora.DragDrop += (s2, e2) => { var f = e2.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null) AddLoraFiles(f); };
            lvLora.SelectedIndexChanged += (s2, e2) =>
            {
                var it = lvLora.SelectedItems.Count > 0 ? lvLora.SelectedItems[0].Tag as LoraItem : null;
                nuLoraWeight.Enabled = it != null;
                if (it != null) { loraSync = true; nuLoraWeight.Value = (decimal)Math.Max(-4, Math.Min(4, it.Weight)); loraSync = false; }
            };
            nuLoraWeight.ValueChanged += (s2, e2) =>
            {
                if (loraSync) return;
                foreach (ListViewItem lv in lvLora.SelectedItems)
                {
                    var it = lv.Tag as LoraItem; if (it == null) continue;
                    it.Weight = (double)nuLoraWeight.Value;
                    lv.SubItems[1].Text = it.Weight.ToString("0.00", CultureInfo.InvariantCulture);
                }
                UpdateLoraRows();
            };
            lvLora.ItemChecked += (s2, e2) => { var it = e2.Item.Tag as LoraItem; if (it != null) it.On = e2.Item.Checked; if (!loraSync) UpdateLoraRows(); };
            EventHandler upd = (s2, e2) => UpdateLoraRows();
            chkLora.CheckedChanged += upd; cbLoraBase.SelectedIndexChanged += upd; cbLoraScale.SelectedIndexChanged += upd; cbLoraPasses.SelectedIndexChanged += upd;
            cbLoraWindow.SelectedIndexChanged += upd; cbLoraProfile.SelectedIndexChanged += upd; nuLoraStrength.ValueChanged += upd;
            nuLoraWeight.Enabled = false;
            PlaceLora(category);
            UpdateLoraRows();
        }

        void AddLoraDialog()
        {
            using (var d = new OpenFileDialog { Title = "Add LTX-2 LoRA files", Filter = "LoRA (*.safetensors;*.sft)|*.safetensors;*.sft|All files (*.*)|*.*", Multiselect = true })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                AddLoraFiles(d.FileNames);
            }
        }

        /// Adds LoRA files after reading their header: files that are not LoRAs, or LoRAs for another model, are refused with the reason.
        void AddLoraFiles(IEnumerable<string> files)
        {
            var refused = new List<string>();
            foreach (var f0 in files)
            {
                string f;
                try { f = Path.GetFullPath(f0); } catch { continue; }
                if (Directory.Exists(f)) continue;
                if (lvLora.Items.Cast<ListViewItem>().Any(x => x.Tag is LoraItem && string.Equals(((LoraItem)x.Tag).Path, f, StringComparison.OrdinalIgnoreCase))) continue;
                if (lvLora.Items.Count >= LoraTools.MaxItems) { refused.Add(Path.GetFileName(f) + ": at most " + LoraTools.MaxItems + " LoRAs."); continue; }
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext != ".safetensors" && ext != ".sft") { refused.Add(Path.GetFileName(f) + ": not a .safetensors file."); continue; }
                string err;
                var inf = LoraTools.Inspect(f, out err);
                if (inf == null) { refused.Add(err); continue; }
                if (!inf.IsLora) { refused.Add(Path.GetFileName(f) + ": not a LoRA (no LoRA tensors)."); continue; }
                if (inf.Family.Length > 0) { refused.Add(Path.GetFileName(f) + ": LoRA for " + inf.Family + ", not for LTX-2."); continue; }
                if (!inf.LtxFamily) { refused.Add(Path.GetFileName(f) + ": does not target the LTX-2 video transformer."); continue; }
                AddLoraItem(new LoraItem { Path = f, Weight = 1.0, On = true });
                Log("LoRA added: " + Path.GetFileName(f) + (inf.Rank > 0 ? "  ·  rank " + inf.Rank : "") + "  ·  " + (inf.Bytes / 1048576.0).ToString("0", CultureInfo.InvariantCulture) + " MB" +
                    (inf.BaseHint != null ? "  ·  made for " + LoraTools.BaseName(inf.BaseHint) : ""), Theme.Success);
            }
            if (refused.Count > 0)
            {
                foreach (var r in refused) Log("LoRA refused: " + r, Theme.Error);
                MessageBox.Show(this, string.Join("\n", refused.ToArray()), AppInfo.Name + " — LoRAs", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (lvLora.Items.Count > 0 && !chkLora.Checked && refused.Count == 0) chkLora.Checked = true;
            UpdateLoraRows();
        }

        void AddLoraItem(LoraItem it)
        {
            var lv = new ListViewItem(Path.GetFileName(it.Path)) { Tag = it, ToolTipText = it.Path };
            lv.SubItems.Add(it.Weight.ToString("0.00", CultureInfo.InvariantCulture));
            loraSync = true;
            lv.Checked = it.On;
            lvLora.Items.Add(lv);
            loraSync = false;
        }

        List<LoraItem> LoraItems()
        {
            return lvLora == null ? new List<LoraItem>() : lvLora.Items.Cast<ListViewItem>().Select(x => x.Tag as LoraItem).Where(x => x != null).ToList();
        }

        /// The LoRAs block sits at the end of VIDEO SETTINGS (video output) or IMAGE SETTINGS (image output), after LTX 2.5 Upscale.
        void PlaceLora(MediaKind k)
        {
            if (secLora == null) return;
            TableLayoutPanel target = k == MediaKind.Image && secImage != null ? secImage : secVideo;
            if (target != null && secLora.Parent != target)
            {
                if (secLora.Parent != null) secLora.Parent.Controls.Remove(secLora);
                int row;
                if (loraSlot.TryGetValue(target, out row)) { target.Controls.Add(secLora, 0, row); target.SetColumnSpan(secLora, 2); }
                else { AddRow(target, null, secLora); loraSlot[target] = target.GetRow(secLora); }
            }
            secLora.Visible = k == MediaKind.Video || k == MediaKind.Image;
        }

        void UpdateLoraRows()
        {
            if (Later(UpdateLoraRows)) return;
            if (secLora == null || lblLoraInfo == null) return;
            bool on = chkLora.Checked;
            foreach (var c in loraRows) if (c != null) c.Visible = on;
            bool ready = LtxEngine.Ready;
            lblLoraStatus.Text = LtxEngine.Status();
            lblLoraStatus.ForeColor = ready ? Theme.Success : Theme.Accent1;
            ((Control)loraInstallBtn).Text = ready ? "Reinstall / repair WanGP…" : "Install WanGP (LTX 2.5)…";
            var items = LoraItems();
            int act = items.Count(i => i.On);
            string b = LoraTools.Bases[Math.Max(0, cbLoraBase.SelectedIndex)];
            string guess = null;
            if (b == "auto")
            {
                var g = items.Where(i => i.On).Select(i => LoraTools.GuessBase(Path.GetFileName(i.Path))).Where(x => x != null).Distinct().ToList();
                guess = g.Count == 1 ? g[0] : g.Count > 1 ? "mixed" : null;
            }
            bool img = category == MediaKind.Image;
            string model = b != "auto" ? LoraTools.BaseName(b) : guess == "mixed" ? "LoRAs of different LTX-2 versions: choose the base model" : LoraTools.BaseName(guess ?? "ltx2_25_22B_distilled") + (guess == null ? " (default)" : " (from the file name)");
            lblLoraInfo.Text = (act == 0 ? "No LoRA ticked: add a .safetensors LoRA for LTX-2." : act + " LoRA" + (act > 1 ? "s" : "") + " ticked  ·  " + model) +
                               "  ·  strength " + nuLoraStrength.Value.ToString("0.00", CultureInfo.InvariantCulture) + "  ·  output " + LoraTools.ScaleLabels[Math.Max(0, cbLoraScale.SelectedIndex)] +
                               (img ? "\nPictures are turned into a short still clip, processed with the LoRAs, and the middle frame is kept." : "\nRuns after the Denoiser and filters, before the final encode (audio is taken from the source).") +
                               "\nLTX 2.5 Upscale, Scale / OptiScaler, SeedVR2, AI Upscale and RTX options must be off. NVIDIA GPU (CUDA) required, 16 GB VRAM and 32 GB RAM or more recommended;" +
                               " the first conversion downloads the LTX-2 model files (tens of GB). Slow: minutes per few seconds of video." +
                               "\nLTX-2 models: LTX-2 Community License (Lightricks); each LoRA keeps its own licence.";
            lblLoraInfo.ForeColor = act == 0 || guess == "mixed" ? Theme.Accent1 : Theme.Muted;
        }

        LoraSettings LoraSnapshot(MediaKind k)
        {
            var v = new LoraSettings();
            if (chkLora == null) return v;
            v.Enabled = chkLora.Checked && (k == MediaKind.Video || k == MediaKind.Image);
            v.Items = LoraItems().Select(i => new LoraItem { Path = i.Path, Weight = i.Weight, On = i.On }).ToList();
            v.Base = LoraTools.Bases[Math.Max(0, cbLoraBase.SelectedIndex)];
            v.Prompt = txtLoraPrompt.Text.Trim();
            v.Strength = (double)nuLoraStrength.Value;
            v.Scale = LoraTools.Scales[Math.Max(0, cbLoraScale.SelectedIndex)];
            v.Passes = Math.Max(0, cbLoraPasses.SelectedIndex) + 1;
            v.Window = LoraTools.Windows[Math.Max(0, cbLoraWindow.SelectedIndex)];
            v.Profile = LtxEngine.Profiles[Math.Max(0, cbLoraProfile.SelectedIndex)];
            v.Attention = LtxEngine.Attentions[Math.Max(0, cbLoraAttn.SelectedIndex)];
            v.Seed = (int)nuLoraSeed.Value;
            return v;
        }

        void LoadLoraSettings(Func<string, int, int> gi)
        {
            if (secLora == null) return;
            string v;
            Func<ComboBox, string, int, int> sel = (c, key, def) => c.SelectedIndex = Math.Max(0, Math.Min(c.Items.Count - 1, gi(key, def)));
            lvLora.Items.Clear();
            if (settings.TryGetValue("lora_items", out v) && v.Length > 0)
                foreach (var part in v.Split('\u001F'))
                {
                    var f = part.Split('\u001E');
                    if (f.Length < 3 || f[0].Trim().Length == 0) continue;
                    double w;
                    if (!double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out w)) w = 1;
                    AddLoraItem(new LoraItem { Path = f[0], Weight = Math.Max(-4, Math.Min(4, w)), On = f[2] == "1" });
                }
            chkLora.Checked = gi("lora_on", 0) == 1;
            sel(cbLoraBase, "lora_base", 0);
            sel(cbLoraScale, "lora_scale", 0);
            sel(cbLoraPasses, "lora_passes", 0);
            sel(cbLoraWindow, "lora_window", 0);
            sel(cbLoraProfile, "lora_profile", 0);
            sel(cbLoraAttn, "lora_attn", 0);
            nuLoraSeed.Value = Math.Max(-1, Math.Min(999999999, gi("lora_seed", -1)));
            double st;
            if (settings.TryGetValue("lora_strength", out v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out st))
                nuLoraStrength.Value = (decimal)Math.Max(0.05, Math.Min(1.0, st));
            if (settings.TryGetValue("lora_prompt", out v)) txtLoraPrompt.Text = v;
            UpdateLoraRows();
        }

        void SaveLoraSettings()
        {
            if (secLora == null) return;
            settings["lora_on"] = chkLora.Checked ? "1" : "0";
            settings["lora_items"] = string.Join("\u001F", LoraItems().Select(i => i.Path + "\u001E" + i.Weight.ToString("0.####", CultureInfo.InvariantCulture) + "\u001E" + (i.On ? "1" : "0")).ToArray());
            settings["lora_base"] = Math.Max(0, cbLoraBase.SelectedIndex).ToString();
            settings["lora_scale"] = Math.Max(0, cbLoraScale.SelectedIndex).ToString();
            settings["lora_passes"] = Math.Max(0, cbLoraPasses.SelectedIndex).ToString();
            settings["lora_window"] = Math.Max(0, cbLoraWindow.SelectedIndex).ToString();
            settings["lora_profile"] = Math.Max(0, cbLoraProfile.SelectedIndex).ToString();
            settings["lora_attn"] = Math.Max(0, cbLoraAttn.SelectedIndex).ToString();
            settings["lora_seed"] = nuLoraSeed.Value.ToString(CultureInfo.InvariantCulture);
            settings["lora_strength"] = nuLoraStrength.Value.ToString(CultureInfo.InvariantCulture);
            settings["lora_prompt"] = txtLoraPrompt.Text.Replace("\r", " ").Replace("\n", " ").Trim();
        }
    }
}
