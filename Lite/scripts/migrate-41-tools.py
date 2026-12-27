"""Import the first non-AI 4.1 desktop tools from the byte-verified release."""
from pathlib import Path
import hashlib
import re
import sys

source = Path(sys.argv[1])
target = Path("src")
hashes = {
    "Routing.cs": "2a6b19af870ee8e02d95c462afe37d94b2ed07bd8f408c21345df86718de2171",
    "Subtitles.cs": "60bf5519916f7bf9115d89cbbcd52d9f6709ad36c6bdc07b93796214299a501e",
    "LosslessTools.cs": "6e5f1de9cd0c297cf6aaffd409a911fb18e58b7e3e723659cddbde734a09c8ce",
}

def replace(s, old, new):
    if s.count(old) != 1:
        raise ValueError("Expected exactly one anchor: " + old[:120])
    return s.replace(old, new, 1)

def write(p, s):
    # Framework csc uses the BOM for non-ASCII C# sources.
    p.write_bytes(s.encode("utf-8-sig"))

for name, expected in hashes.items():
    raw = (source / name).read_bytes()
    if hashlib.sha256(raw).hexdigest() != expected:
        raise ValueError("Unexpected release source: " + name)
    s = raw.decode("utf-8-sig").replace("\r\n", "\n")
    s = s.replace('AppInfo.Name', '"FFmpeg Forge Lite"')
    s = s.replace("new ComboBox {", "new DarkCombo {")
    s = s.replace("new NumericUpDown {", "new DarkNumeric {")
    s = s.replace("ProgressBar2", "GradientBar")
    s = s.replace("base.OnHandleCreated(e); DarkTitle.Apply(Handle);", "base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this);")
    if name == "Routing.cs":
        # Dispose old native controls before rebuilding the matrix.
        s = replace(s, "grid.Controls.Clear();", "while (grid.Controls.Count > 0) grid.Controls[0].Dispose();")
        s = replace(s, "Controls.Add(root);", "Controls.Add(root);\n            root.AutoScroll = true;\n            root.MaximumSize = new Size(Math.Max(Theme.S(480), Screen.FromControl(this).WorkingArea.Width - Theme.S(80)), Math.Max(Theme.S(300), Screen.FromControl(this).WorkingArea.Height - Theme.S(120)));")
    if name == "Subtitles.cs":
        # Burn-in integration requires changes to the conversion graph; defer that route.
        begin = s.index("        public static string BurnFilter(")
        end = s.index("        public class Track", begin)
        s = s[:begin] + s[end:]
        s = s.replace("Burning subtitles into the picture during a conversion: VIDEO SETTINGS > Burn subtitles.", "Convert, extract or add text subtitle tracks without re-encoding video.")
        s = s.replace(" It can still be burned into the picture (VIDEO SETTINGS).", "")
        s = replace(s, "readonly Label status;", "readonly Label status;\n        volatile bool busy;")
        s = replace(s, "status.ForeColor = Theme.Muted; status.Text = \"Working…\";", "if (busy) return;\n            busy = true;\n            status.ForeColor = Theme.Muted; status.Text = \"Working…\";")
        s = replace(s, "string err;\n                int code = Runner.Run(Runner.FFmpeg, args, 0, p => { }, l => { }, () => false, out err);", "string err = null; int code = -1;\n                try { code = Runner.Run(Runner.FFmpeg, args, 0, p => { }, l => { }, () => false, out err); }\n                catch (Exception ex) { err = ex.Message; }")
        s = replace(s, "bool ok = code == 0", "busy = false;\n                    bool ok = code == 0")
        s = replace(s, "        void LoadTracks()", "        protected override void OnFormClosing(FormClosingEventArgs e) { if (busy) { e.Cancel = true; return; } base.OnFormClosing(e); }\n\n        void LoadTracks()")
        # Avoid trusting unescaped metadata in output path and avoid changing existing subtitle codecs.
        s = replace(s, '(string.IsNullOrEmpty(t.Lang) ? "" : "." + t.Lang)', '(string.IsNullOrEmpty(t.Lang) ? "" : "." + new string(t.Lang.Where(c => (c >= \'a\' && c <= \'z\') || (c >= \'A\' && c <= \'Z\')).Take(12).ToArray()))')
        s = replace(s, '" -map 0 -map 1:0 -c copy -c:s " + sc', '" -map 0 -map 1:0 -c copy -c:s:" + n + " " + sc')
        # Subtitle form: remove overlap between the format dropdown and buttons / teletext field.
        s = replace(s, "cbExFmt = C(FmtNames);", "cbExFmt = C(FmtNames); cbExFmt.Width = Theme.S(260);")
    if name == "LosslessTools.cs":
        s = replace(s, "int code = Runner.Run(Runner.FFmpeg, args, expected, p => BeginInvoke((Action)(() => bar.Value = p)), l => { }, () => false, out err);", "int code = -1; err = null;\n                try { code = Runner.Run(Runner.FFmpeg, args, expected, p => BeginInvoke((Action)(() => bar.Value = p)), l => { }, () => false, out err); }\n                catch (Exception ex) { err = ex.Message; }\n                finally { if (cleanup != null) try { File.Delete(cleanup); } catch { } }")
        s = replace(s, "string output, string what)", "string output, string what, string cleanup = null)")
        s = replace(s, 'Run(args, jobs.Sum(j => j.Duration), outp, "Merge");', 'Run(args, jobs.Sum(j => j.Duration), outp, "Merge", list);')
        s = replace(s, "        void MoveMerge(int d)", "        protected override void OnFormClosing(FormClosingEventArgs e) { if (busy) { e.Cancel = true; return; } base.OnFormClosing(e); }\n\n        void MoveMerge(int d)")
        # Use the actual current source path, not a stale previously probed job.
        s = s.replace("if (job == null) { LoadInput();", "if (job == null || job.Path != tbIn.Text) { LoadInput();")
        s = replace(s, "if (files.Count < 2)", "if (busy) return;\n            if (files.Count < 2)")
        s = replace(s, "            double st, en = 0;", "            if (busy) return;\n            double st, en = 0;")
        s = replace(s, "            string vc = (job.VideoCodec", "            if (busy) return;\n            string vc = (job.VideoCodec")
    # Never request overwrite for independently generated tool outputs.
    s = s.replace("-nostdin -y -loglevel", "-nostdin -n -loglevel")
    # Do not delete a path potentially created concurrently by another process.
    s = re.sub(r"^\s*if \(!ok\) try \{ if \(File\.Exists\(output\).*?catch \{ \}\s*$", "", s, flags=re.M)
    write(target / name, s)

p = target / "MainForm.cs"
s = p.read_text(encoding="utf-8-sig")
s = replace(s, '            m.Items.Add("Remove from list", null, (s, e) => RemoveSelected());', '''            m.Items.Add("Subtitle tools…", null, (s, e) =>
            {
                if (!ReadyForLiteTool()) return;
                var j = SelectedJob();
                using (var f = new SubtitleToolsForm(j != null && j.Kind == MediaKind.Video ? j.Path : null)) f.ShowDialog(this);
            });
            m.Items.Add("Lossless cut / merge / crop…", null, (s, e) =>
            {
                if (!ReadyForLiteTool()) return;
                var paths = list.SelectedItems.Cast<ListViewItem>().Select(x => x.Tag as Job).Where(j => j != null).Select(j => j.Path).ToArray();
                using (var f = new LosslessForm(paths)) f.ShowDialog(this);
            });
            m.Items.Add("Audio channel routing…", null, (s, e) =>
            {
                if (running) return;
                var j = SelectedJob();
                using (var f = new RoutingForm(j != null ? j.AudioChannels : 2))
                    if (f.ShowDialog(this) == DialogResult.OK && !string.IsNullOrEmpty(f.Expr))
                    {
                        filters.Add(new FilterEntry { Kind = 'A', Expr = f.Expr });
                        RefreshFilterList(filters.Count - 1);
                    }
            });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Remove from list", null, (s, e) => RemoveSelected());''')
s = replace(s, "        class DarkColors : ProfessionalColorTable", '''        bool ReadyForLiteTool()
        {
            if (running) return false;
            if (File.Exists(Runner.FFmpeg) && File.Exists(Runner.FFprobe)) return true;
            MessageBox.Show(this, "Choose a working FFmpeg and FFprobe location first.", "FFmpeg Forge Lite", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        class DarkColors : ProfessionalColorTable''')
write(p, s)
print("Imported three reviewed desktop modules; no new AI files or runtime dependencies.")
