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
        readonly ComboBox source, strength, grain, compare;
        readonly Dictionary<string, CheckBox> checks = new Dictionary<string, CheckBox>();
        readonly CheckBox autoDeint;
        readonly Label notes;
        bool sync;
        Bitmap before, after;
        float split = 0.5f; bool dragSplit;

        static readonly string[][] Items = {
            new[] { "Dust", "Dust and scratches" }, new[] { "Deblock", "Compression artefacts" }, new[] { "Deflicker", "Flicker" },
            new[] { "Vhs", "VHS defects, colour bleeding" }, new[] { "Repair", "Damaged frames" }, new[] { "ChromaAb", "Chromatic aberration" },
            new[] { "Moire", "Moiré" }, new[] { "Stabilize", "Smart stabilisation" }, new[] { "Deband", "Banding" }, new[] { "Denoise", "Noise" },
            new[] { "Color", "Colour correction" } };

        public RestorationStudioForm(string file, RestoreSettings current) : base("Restoration Studio", file)
        {
            Head("Source");
            var names = (string[])Restoration.SourceNames.Clone(); names[0] = "Manual selection";
            source = Combo("Kind of video", 0, names);
            strength = Combo("Strength", 1, "Light", "Balanced", "Strong");

            Head("Treatments");
            var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, BackColor = Theme.Panel };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            int i = 0;
            foreach (var it in Items)
            {
                var cb = new CheckBox { Text = it[1], ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(0, Theme.S(2), Theme.S(2), Theme.S(2)) };
                checks[it[0]] = cb;
                cb.CheckedChanged += (s, e) => { if (sync) return; sync = true; if (source.SelectedIndex > 0) source.SelectedIndex = Restoration.SourceKeys.Length - 1; sync = false; UpdateNotes(); Changed(); };
                grid.Controls.Add(cb, i % 2, i / 2); i++;
            }
            AddSide(grid);

            grain = Combo("Film grain", 0, "Off", "Preserve the grain (lighter clean-up)", "Add fine grain", "Add 35 mm film grain");
            autoDeint = Check("Deinterlace interlaced sources automatically", true);
            notes = new Label { Dock = DockStyle.Top, Height = Theme.S(96), ForeColor = Theme.Muted };
            AddSide(notes);
            Head("Preview");
            compare = Combo("Show", 0, "Before | after (drag the line)", "After only", "Before only");
            // the two main buttons stay visible at the bottom right, whatever the scroll position of the options
            var acts = new Panel { Dock = DockStyle.Right, Width = Theme.S(330), BackColor = Theme.Side, Padding = new Padding(Theme.S(12), 0, 0, 0) };
            var bUse = new FlatBtn("Apply to conversion") { Dock = DockStyle.Top, Height = Theme.S(40), Primary = true };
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
                if (!current.Any && current.Source != null && current.Source != "auto" && current.Source != "custom") Restoration.ApplyPreset(current = current.Clone(), current.Source);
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
            grain.SelectedIndex = Math.Max(0, Math.Min(3, r.Grain));
            autoDeint.Checked = r.AutoDeint;
            if (all)
            {
                int si = Array.IndexOf(Restoration.SourceKeys, r.Source ?? "auto"); source.SelectedIndex = Math.Max(0, si);
                strength.SelectedIndex = Math.Max(0, Math.Min(2, r.Strength));

            }
            sync = false;
            Changed();
        }

        RestoreSettings Get()
        {
            var r = new RestoreSettings { Enabled = true, Source = Restoration.SourceKeys[Math.Max(0, source.SelectedIndex)], Strength = strength.SelectedIndex, Grain = grain.SelectedIndex, AutoDeint = autoDeint.Checked };
            foreach (var kv in checks) { var f = typeof(RestoreSettings).GetField(kv.Key); if (f != null) f.SetValue(r, kv.Value.Checked); }
            return r;
        }

        void UpdateNotes()
        {
            var n = new List<string>();
            var r = Get();
            n.Add("Treatments: " + r.Summary() + ".");
            if(r.Stabilize)n.Add("Smart stabilisation: two-pass libvidstab at conversion, tagged progressive Rec.709 8-bit MKV, full source only. Film spot/dust repair, deflicker and colour correction can be combined. Still-frame preview excludes stabilisation.");
            n.Add("Conversion: SDR 8-bit; VHS, spot repair, dust, chromatic aberration, colour correction, deblock, deflicker, denoise, moire, deband, grain and same-rate bwdif. Temporal spot repair requires progressive full-source original-rate input. Tagged progressive Rec.709 10-bit: denoise/deband only with HEVC/AV1/FFV1. PQ/HLG: denoise/deband only, new MKV, full source without HDR mastering/dynamic metadata; source and output scanned. Tagged 10-bit denoise/deband preview uses the native signal, then converts for display (Hable for PQ/HLG). Unsupported combinations block conversion.");
            notes.Text = string.Join(" ", n.ToArray());
        }

        bool rendering, pending, closed;
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closed = true;
            if (before != null) before.Dispose(); before = null;
            if (after != null) after.Dispose(); after = null;
            base.OnFormClosed(e);
        }

        public static bool Native10RepairOnly(RestoreSettings r){return r!=null&&!r.AutoDeint&&!r.Dust&&!r.Deblock&&!r.Deflicker&&!r.Vhs&&!r.Repair&&!r.ChromaAb&&!r.Moire&&!r.Stabilize&&!r.Color&&r.Grain==0&&r.Strength>=0&&r.Strength<=2;}
        public static string PreviewGraph(Job job, RestoreSettings settings)
        {
            bool high=job.IsHdr||job.Is10Bit;
            if(high&&(!AutoPilot.Native10Supported(job)||!Native10RepairOnly(settings)))throw new InvalidOperationException("Tagged progressive 10-bit denoise/deband preview only.");
            var r = settings.Clone();
            r.Stabilize = false;
            var s = new ConvSettings { Restore = r };
            string pre = Restoration.PreChain(job, s, null), post = Restoration.PostChain(s);
            string deint = r.AutoDeint && job.IsInterlaced ? "bwdif=mode=send_frame:parity=auto:deint=all" : null;
            string display=high?(job.IsHdr?ColorProduction.HdrManagedChain(job):"format=yuv420p10le"):null;
            return "[0:v:0]" + string.Join(",", new[] { deint, pre, post, display, "scale='min(1280,iw)':-2",high?"format=rgb24":null }.Where(x => !string.IsNullOrEmpty(x)).ToArray()) + "[restored]";
        }

        public static Bitmap RenderFrame(Job job, RestoreSettings settings, double t)
        {
            if((job.IsHdr||job.Is10Bit)&&(!AutoPilot.Native10Supported(job)||!Native10RepairOnly(settings)))throw new InvalidOperationException("Tagged progressive 10-bit denoise/deband preview only.");
            double st = Math.Max(0, t - 0.5);
            string png = Fx.Temp("restore", ".png");
            try
            {
                Fx.Capture("-n -loglevel error -ss " + Fx.F(st) + " -i " + Fx.Q(job.Path)
                    + " -filter_complex " + Fx.Q(PreviewGraph(job, settings)) + " -map \"[restored]\" -t "
                    + Fx.F(Math.Max(0.04, t-st+0.04)) + " -an -sn -update 1 " + Fx.Q(png), 120000);
                if (!File.Exists(png)) throw new InvalidOperationException("FFmpeg produced no preview frame.");
                using (var ms = new MemoryStream(File.ReadAllBytes(png))) using (var img = new Bitmap(ms)) return new Bitmap(img);
            }
            finally { try { File.Delete(png); } catch { } }
        }

        protected override void Refresh2()
        {
            if (closed || Src == null) return;
            if (rendering) { pending = true; return; }
            UpdateNotes();
            var job = Src;
            var r = Get();
            if((job.IsHdr||job.Is10Bit)&&(!AutoPilot.Native10Supported(job)||!Native10RepairOnly(r))){
                View.Image=null;View.Hint="Tagged progressive 10-bit denoise/deband preview only.";Log(View.Hint);return;
            }
            double t = Math.Min(Seconds, Math.Max(0, job.Duration - 0.05));
            int mode = compare.SelectedIndex;
            rendering = true; pending = false;
            new Thread(() =>
            {
                Bitmap b = null, a = null; string error = null;
                try
                {
                    b = (job.IsHdr||job.Is10Bit)?RenderFrame(job,new RestoreSettings{Enabled=false,AutoDeint=false},t):FrameView.Grab(job.Path,t,1280);
                    if (b == null) throw new InvalidOperationException("Could not read source frame.");
                    a = RenderFrame(job, r, t);
                }
                catch (Exception ex) { error = ex.Message; }
                try
                {
                    Invoke((Action)(() =>
                    {
                        rendering = false;
                        if (closed) return;
                        if (!pending && Src == job)
                        {
                            if (before != null) before.Dispose(); if (after != null) after.Dispose();
                            before = b; after = a; b = null; a = null;
                            View.Image = error != null ? null : mode == 2 ? new Bitmap(before) : new Bitmap(after);
                            if (error != null) { View.Hint = "Restoration preview failed; see log."; Log(error); }
                        }
                        if (pending) { pending = false; Changed(); }
                    }));
                }
                catch (InvalidOperationException) { }
                finally { if (b != null) b.Dispose(); if (a != null) a.Dispose(); }
            }) { IsBackground = true }.Start();
        }
    }
}
