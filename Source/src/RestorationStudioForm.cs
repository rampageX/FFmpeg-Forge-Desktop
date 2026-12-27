using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.1 Restoration Studio window: source type, strength, treatments, before / after preview of a frame
    /// (FFmpeg treatments), AutoPilot analysis; "Use these settings" applies them to the conversions.
    public class RestorationStudioForm : EditorBase
    {
        public RestoreSettings Result;
        int interpEngine;          // 4.2: the interpolation engine chosen in the main window is kept
        readonly ComboBox source, strength, faceModel, grain, compare;
        readonly Dictionary<string, CheckBox> checks = new Dictionary<string, CheckBox>();
        readonly CheckBox autoDeint;
        readonly Label notes;
        bool sync;
        Bitmap before, after;
        float split = 0.5f; bool dragSplit;

        static readonly string[][] Items = {
            new[] { "Dust", "Dust and scratches" }, new[] { "Deblock", "Compression artefacts" }, new[] { "Deflicker", "Temporal deflicker" },
            new[] { "Vhs", "VHS defects, colour bleeding" }, new[] { "Repair", "Frame repair" }, new[] { "ChromaAb", "Chromatic aberration" },
            new[] { "Moire", "Moiré" }, new[] { "Stabilize", "Smart stabilisation" }, new[] { "Deband", "Banding" }, new[] { "Denoise", "Noise" },
            new[] { "Color", "Colour correction" }, new[] { "Faces", "Faces (AI)" }, new[] { "Colorize", "Colorize B/W (AI)" }, new[] { "Interp", "Interpolation ×2 (AI)" },
            new[] { "Ivtc", "Auto IVTC" }, new[] { "ChromaShift", "Chroma shift repair" }, new[] { "FilmGate", "Film gate weave" },
            new[] { "Dupes", "Duplicate frames" }, new[] { "Deblur", "AI deblur (Restormer)" }, new[] { "Consistency", "Consistency (AI)" },
            new[] { "SceneAdapt", "Scene adaptive" }, new[] { "FaceTrack", "Face tracking" } };

        public RestorationStudioForm(string file, RestoreSettings current) : base("Restoration Studio 2.0", file)
        {
            interpEngine = current != null ? current.InterpEngine : 0;
            Head("Source");
            source = Combo("Kind of video", 0, Restoration.SourceNames);
            strength = Combo("Strength", 1, "Light", "Balanced", "Strong");
            Button("Forge AutoPilot (analyse this video)…", AutoPilot);
            Head("Treatments");
            var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, BackColor = Theme.Panel };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            int i = 0;
            foreach (var it in Items)
            {
                var cb = new ForgeCheck { Text = it[1], ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(0, Theme.S(2), Theme.S(2), Theme.S(2)) };
                checks[it[0]] = cb;
                cb.CheckedChanged += (s, e) => { if (sync) return; sync = true; if (source.SelectedIndex > 0) source.SelectedIndex = Restoration.SourceKeys.Length - 1; sync = false; UpdateNotes(); Changed(); };
                grid.Controls.Add(cb, i % 2, i / 2); i++;
            }
            AddSide(grid);
            faceModel = Combo("Face model", 0, "CodeFormer (best, NON-COMMERCIAL use only)", "GFPGAN v1.4 (free, also commercial)");
            grain = Combo("Film grain", 0, "Off", "Preserve the grain (lighter clean-up)", "Add fine grain", "Add 35 mm film grain", "Grain reconstruction (measured)");
            autoDeint = Check("Smart deinterlacing", true);
            notes = new Label { Dock = DockStyle.Top, Height = Theme.S(96), ForeColor = Theme.Muted };
            AddSide(notes);
            Head("Preview");
            compare = Combo("Show", 0, "Before | after (drag the line)", "After only", "Before only");
            // the two main buttons stay visible at the bottom right, whatever the scroll position of the options
            var acts = new Panel { Dock = DockStyle.Right, Width = Theme.S(330), BackColor = Theme.Side, Padding = new Padding(Theme.S(12), 0, 0, 0) };
            var bUse = new FlatBtn("Use these settings for the conversions") { Dock = DockStyle.Top, Height = Theme.S(40), Primary = true };
            var bCancel = new FlatBtn("Cancel") { Dock = DockStyle.Top, Height = Theme.S(34) };
            bUse.Click += (s, e) => { Result = Get(); DialogResult = DialogResult.OK; Close(); };
            bCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            acts.Controls.Add(bCancel); acts.Controls.Add(new Panel { Dock = DockStyle.Top, Height = Theme.S(8), BackColor = Theme.Side }); acts.Controls.Add(bUse);
            Foot.Controls.Add(acts);
            source.SelectedIndexChanged += (s, e) =>
            {
                if (sync) return;
                int k = source.SelectedIndex;
                if (k > 0 && Restoration.SourceKeys[k] != "custom") { var r = new RestoreSettings(); Restoration.ApplyPreset(r, Restoration.SourceKeys[k]); Set(r, false); }
                UpdateNotes();
            };
            if (current != null)
            {
                // a source preset without any treatment ticked (first opening): the preset's treatments are ticked
                if (!current.Any && current.Source != null && current.Source != "auto" && current.Source != "custom") Restoration.ApplyPreset(current, current.Source);
                Set(current, true);
            }
            View.Hint = "Choose a video (…) to preview the treatments.";
            View.Overlay += (s, e) =>
            {
                if (compare.SelectedIndex != 0 || before == null || after == null) return;
                var r = View.Fit; float x = r.X + r.Width * split;
                var g = e.Graphics;
                g.SetClip(new RectangleF(r.X, r.Y, x - r.X, r.Height));
                g.DrawImage(before, r);
                g.ResetClip();
                using (var p = new Pen(Color.White, 2)) g.DrawLine(p, x, r.Y, x, r.Bottom);
                TextRenderer.DrawText(g, "BEFORE", Font, new Point((int)r.X + 8, (int)r.Y + 8), Color.White);
                TextRenderer.DrawText(g, "AFTER", Font, new Point((int)x + 8, (int)r.Y + 8), Color.White);
            };
            View.MouseDown += (s, e) => { dragSplit = true; MoveSplit(e.X); };
            View.MouseMove += (s, e) => { if (dragSplit) MoveSplit(e.X); };
            View.MouseUp += (s, e) => dragSplit = false;
            UpdateNotes();
        }

        void MoveSplit(int x) { var r = View.Fit; if (r.Width <= 0) return; split = Math.Max(0, Math.Min(1, (x - r.X) / r.Width)); View.Invalidate(); }

        void Set(RestoreSettings r, bool all)
        {
            sync = true;
            foreach (var kv in checks) { var f = typeof(RestoreSettings).GetField(kv.Key); if (f != null) kv.Value.Checked = (bool)f.GetValue(r); }
            grain.SelectedIndex = Math.Max(0, Math.Min(4, r.Grain));
            autoDeint.Checked = r.AutoDeint;
            if (all)
            {
                int si = Array.IndexOf(Restoration.SourceKeys, r.Source ?? "auto"); source.SelectedIndex = Math.Max(0, si);
                strength.SelectedIndex = Math.Max(0, Math.Min(2, r.Strength));
                faceModel.SelectedIndex = Math.Max(0, Math.Min(1, r.FaceModel));
            }
            sync = false;
            Changed();
        }

        RestoreSettings Get()
        {
            var r = new RestoreSettings { Enabled = true, Source = Restoration.SourceKeys[Math.Max(0, source.SelectedIndex)], Strength = strength.SelectedIndex, FaceModel = faceModel.SelectedIndex, InterpEngine = interpEngine, Grain = grain.SelectedIndex, AutoDeint = autoDeint.Checked };
            foreach (var kv in checks) { var f = typeof(RestoreSettings).GetField(kv.Key); if (f != null) f.SetValue(r, kv.Value.Checked); }
            return r;
        }

        void UpdateNotes()
        {
            var n = new List<string>();
            var r = Get();
            n.Add("Treatments: " + r.Summary() + ".");
            if (source.SelectedIndex == 0) n.Add("Automatic: click Forge AutoPilot to measure the video and tick the right treatments.");
            if (r.Faces && !(r.FaceModel == 0 ? AiExtras.CodeFormer : AiExtras.Gfpgan)) n.Add((r.FaceModel == 0 ? "CodeFormer" : "GFPGAN") + " is not installed (AI Models).");
            if (r.Colorize && !AiExtras.Colorize) n.Add("Colorization is not installed (AI Models).");
            if (r.Deblur && !AiExtras.Deblur) n.Add("AI Deblur (Restormer) is not installed (AI Models).");
            if (r.Interp && !AiInterp.Ready(r.InterpEngine)) n.Add(AiInterp.Names[Math.Max(0, Math.Min(2, r.InterpEngine))] + " is not installed (AI Models).");
            n.Add("The preview shows the FFmpeg treatments; the AI ones (faces, deblur, colorization, temporal consistency, interpolation) and the measured ones (frame repair, duplicates, chroma shift, scenes, grain, deinterlacing) run during the conversion.");
            notes.Text = string.Join(" ", n.ToArray());
        }

        void AutoPilot()
        {
            if (Src == null) { Log("Choose a video first."); return; }
            using (var f = new AutoPilotForm(Src))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Report == null) return;
                var r = f.Report.Restore.Clone(); r.Source = "auto";
                Set(r, false);
                sync = true; source.SelectedIndex = 0; strength.SelectedIndex = Math.Max(0, Math.Min(2, r.Strength)); sync = false;
                UpdateNotes();
                Log("AutoPilot: " + r.Summary());
            }
        }

        protected override void Refresh2()
        {
            if (Src == null) return;
            UpdateNotes();
            double t = Seconds;
            var r = Get(); r.Stabilize = false; r.FilmGate = false; r.Dupes = false;   // one frame cannot measure the motion
            var s = new ConvSettings { Restore = r };
            string chain = Restoration.PreChain(Src, s, null), post = Restoration.PostChain(s);
            chain = string.Join(",", new[] { chain, post }.Where(x => !string.IsNullOrEmpty(x)).ToArray());
            int mode = compare.SelectedIndex;
            var job = Src;
            new Thread(() =>
            {
                // temporal filters need neighbouring frames: 1 s is decoded and its last frame kept
                double st = Math.Max(0, t - 0.5);
                var b = FrameView.Grab(job.Path, t, 1280);
                Bitmap a = null;
                if (chain.Length > 0)
                {
                    string png = Fx.Temp("restore", ".png");
                    Fx.Capture("-y -loglevel error -ss " + Fx.F(st) + " -i " + Fx.Q(job.Path) + " -map 0:v:0 -t " + Fx.F(t - st + 0.04) + " -vf \"" + chain + ",scale='min(1280,iw)':-2\" -update 1 " + Fx.Q(png), 120000);
                    if (File.Exists(png)) { try { using (var ms = new MemoryStream(File.ReadAllBytes(png))) a = new Bitmap(ms); } catch { } try { File.Delete(png); } catch { } }
                }
                if (a == null && b != null) a = new Bitmap(b);
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (before != null) before.Dispose(); if (after != null && after != View.Image) after.Dispose();
                        before = b; after = a;
                        View.Image = mode == 2 ? (b != null ? new Bitmap(b) : null) : (a != null ? new Bitmap(a) : null);
                        if (chain.Length == 0) Log("No FFmpeg treatment selected: the picture is unchanged.");
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        }
    }
}
