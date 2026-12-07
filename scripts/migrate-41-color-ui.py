"""Stage original non-AI Color Studio UI with Lite controls; preview and LUT export only."""
from pathlib import Path
import hashlib
import sys

def replace(s, a, b):
    if s.count(a) != 1: raise ValueError("Unexpected anchor: "+a[:100])
    return s.replace(a,b,1)
def write(p,s):
    p.write_bytes(s.encode("utf-8-sig"))

p=Path(sys.argv[1])/"ColorStudioForm.cs"
raw=p.read_bytes()
if hashlib.sha256(raw).hexdigest()!="3e564f8b8df0d96d11437b86de9f90d85161530cb6f4ab0c53365865dd23df5e": raise ValueError("Source mismatch")
s=raw.decode("utf-8-sig").replace("\r\n","\n")
s=s.replace("AppInfo.Name",'"FFmpeg Forge Lite"').replace("new ComboBox {","new DarkCombo {")
s=s.replace("OpenColorIO is not installed: AI Models > OpenColorIO.","OpenColorIO is not installed in the optional Tools environment.")
s=replace(s,'new FlatBtn("Use this grade")','new FlatBtn("Keep grade")')
s=replace(s,'new CheckBox { Text = "Write MaxCLL / MaxFALL into H.265 encodes"','new CheckBox { Enabled = false, Text = "MaxCLL / MaxFALL (measurement only in this build)"')
s=replace(s,'Dynamic metadata tools (hdr10plus_tool, dovi_tool): Tools > HDR10+ / Dolby Vision tools in the main window.','Dynamic metadata tools will be integrated separately.')
s=replace(s,'base.OnHandleCreated(e); DarkTitle.Apply(Handle);','base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this);')
s=replace(s,'FormClosed += (s, e) => debounce.Stop();','FormClosed += (s, e) => { debounce.Stop(); debounce.Dispose(); foreach (var img in preview.Images.Distinct()) if (img != null) img.Dispose(); };')
s=replace(s,'if (gs != null && chain == null && e2 != null) err = e2;','if (gs != null && chain == null && e2 != null) { err = e2; return null; }')
s=replace(s,'catch { busy = false; }','catch { foreach (var img in imgs.Distinct()) if (img != null) img.Dispose(); busy = false; }')
# A grade's measurement must not land on another A-D version if selection changes.
s=replace(s,'hdrLbl.Text = "Measuring…";','var measuredGrade = G; hdrLbl.Text = "Measuring…";')
s=replace(s,'G.HdrMaxCll = cll; G.HdrMaxFall = fall;','measuredGrade.HdrMaxCll = cll; measuredGrade.HdrMaxFall = fall;')
write(Path("src/ColorStudioForm.cs"),s)
p=Path("src/MainForm.cs")
s=p.read_text(encoding="utf-8-sig")
s=replace(s,'            m.Items.Add("Subtitle tools…", null, (s, e) =>','            m.Items.Add("Color Studio (preview / LUT export)…", null, (s, e) => OpenLiteColorStudio());\n            m.Items.Add("Subtitle tools…", null, (s, e) =>')
s=replace(s,'        bool ReadyForLiteTool()', '''        GradeSettings[] liteGrades = { new GradeSettings { Name = "A" }, new GradeSettings { Name = "B" }, new GradeSettings { Name = "C" }, new GradeSettings { Name = "D" } };
        int liteGradeCurrent;
        void OpenLiteColorStudio()
        {
            if (!ReadyForLiteTool()) return;
            var j = SelectedJob();
            if (j == null || j.Kind != MediaKind.Video) { Log("Color Studio: select a video first.", Theme.Accent1); return; }
            if (!j.Probed) Runner.Probe(j);
            using (var f = new ColorStudioForm(j, liteGrades, liteGradeCurrent))
                if (f.ShowDialog(this) == DialogResult.OK) { liteGrades = f.Versions; liteGradeCurrent = f.Current; }
        }

        bool ReadyForLiteTool()''')
write(p,s)
print("Color Studio preview and LUT export staged; production grade intentionally not enabled.")
