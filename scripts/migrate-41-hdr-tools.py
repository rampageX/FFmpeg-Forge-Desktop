"""Import HDR dynamic metadata tools; container rewrites remain gated."""
from pathlib import Path
import hashlib
import sys

def replace(s,a,b):
    if s.count(a)!=1: raise ValueError("Unexpected anchor: "+a[:120])
    return s.replace(a,b,1)
def write(p,s): p.write_bytes(s.encode("utf-8-sig"))

raw=(Path(sys.argv[1])/"HdrTools.cs").read_bytes()
if hashlib.sha256(raw).hexdigest()!="80d6228ba8d58fa690563ad75ca2dc09218c09cd35de170ad9ce9e0848fad65e": raise ValueError("Source mismatch")
s=raw.decode("utf-8-sig").replace("\r\n","\n")
s=s.replace("AppInfo.Name",'"FFmpeg Forge Lite"').replace("MIT, AI Models","MIT, optional external tool")
s=s.replace("not installed (AI Models > HDR10+ tool)","not installed (optional hdr10plus_tool.exe)").replace("hdr10plus_tool is not installed: AI Models > HDR10+ tool.","hdr10plus_tool is not installed in the optional Tools directory.")
s=replace(s,'base.OnHandleCreated(e); DarkTitle.Apply(Handle);','base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this);')
s=replace(s,'        volatile bool busy, cancel;','        volatile bool busy, cancel;\n        string operationDir;')
s=replace(s,'            busy = true; cancel = false; buttons.Enabled = false;','            operationDir = Path.Combine(Path.GetTempPath(), "FFmpegForge", "hdrtools", Guid.NewGuid().ToString("N"));\n            Directory.CreateDirectory(operationDir);\n            busy = true; cancel = false; buttons.Enabled = false;')
s=replace(s,'try { a(f); } catch (Exception ex) { Log("Error: " + ex.Message); }','try { a(f); } catch (Exception ex) { Log("Error: " + ex.Message); }\n                finally { try { Directory.Delete(operationDir, true); } catch { } }')
s=replace(s,'        void Log(string s)','        protected override void OnFormClosing(FormClosingEventArgs e) { if (busy) { cancel = true; e.Cancel = true; return; } base.OnFormClosing(e); }\n        protected override void OnFormClosed(FormClosedEventArgs e) { if (plot.Image != null) { plot.Image.Dispose(); plot.Image = null; } base.OnFormClosed(e); }\n\n        void Log(string s)')
s=replace(s,'static string Q(string x) { return Installers.QuoteArg(x); }',r'''static string Q(string x)
        {
            var sb = new StringBuilder("\""); int bs = 0;
            foreach (char c in x ?? "")
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"') { sb.Append('\\', bs * 2 + 1); sb.Append(c); bs = 0; continue; }
                sb.Append('\\', bs); bs = 0; sb.Append(c);
            }
            sb.Append('\\', bs * 2); sb.Append('"'); return sb.ToString();
        }''')
s=replace(s,'static string Tmp(string ext) { string d = Path.Combine(Path.GetTempPath(), "FFmpegForge", "hdrtools"); Directory.CreateDirectory(d); return Path.Combine(d, Guid.NewGuid().ToString("N").Substring(0, 8) + ext); }','string Tmp(string ext) { return Path.Combine(operationDir, Guid.NewGuid().ToString("N") + ext); }')
s=replace(s,'if (cancel) { try { p.Kill(); } catch { } return -3; }','if (cancel) { try { p.Kill(); } catch { } p.WaitForExit(5000); return -3; }')
# Avoid reconstructing timestamps from nominal frame rate, discarding extra video tracks,
# or making unsupported assertions about VFR/A-V sync. Allow raw rewrite only.
i=s.index('        /// New HEVC stream')
j=s.index('        void ShowPlot',i)
s=s[:i]+'''        static bool RawHevc(string f)
        {
            string ext = Path.GetExtension(f);
            return string.Equals(ext, ".hevc", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(ext, ".h265", StringComparison.OrdinalIgnoreCase);
        }

        bool CanRewrite(string f)
        {
            if (RawHevc(f)) return true;
            Log("Container rewrite is not enabled yet: original packet timestamps and tracks must be preserved. Select a raw HEVC file.");
            return false;
        }

        void Remux(string orig, string hevc, string tag)
        {
            if (!CanRewrite(orig) || cancel) return;
            string o = Out(orig, tag, ".hevc");
            File.Copy(hevc, o, false);
            Log("Written: " + o);
        }

'''+s[j:]
for fn in ['DvRewrite(string f, string mode, string tag)','DvInject(string f)','HpInject(string f)','HpRemove(string f)']:
    s=replace(s,'void '+fn+'\n        {','void '+fn+'\n        {\n            if (!CanRewrite(f)) return;')
s=replace(s,'try { BeginInvoke((Action)(() => { var old = plot.Image; plot.Image = Image.FromStream(new MemoryStream(File.ReadAllBytes(png))); if (old != null) old.Dispose(); })); } catch { }','try { using (var ms = new MemoryStream(File.ReadAllBytes(png))) using (var img = Image.FromStream(ms)) { var bmp = new Bitmap(img); try { Invoke((Action)(() => { var old = plot.Image; plot.Image = bmp; if (old != null) old.Dispose(); })); } catch { bmp.Dispose(); } } } catch { }')
s=replace(s,'string f = tb.Text.Trim();','string f = tb.Text.Trim();\n            if (File.Exists(f)) f = Path.GetFullPath(f);')
s=replace(s,'Log("New files are written next to the video; the original is never changed.");','Log("New files are written next to the video; the original is never changed. Rewrite operations currently require raw HEVC; containers support analysis and extraction.");')
write(Path("src/HdrTools.cs"),s)
p=Path("src/MainForm.cs")
s=p.read_text(encoding="utf-8-sig")
s=replace(s,'            m.Items.Add("Subtitle tools…", null, (s, e) =>','''            m.Items.Add("HDR10+ / Dolby Vision tools…", null, (s, e) =>
            {
                if (!ReadyForLiteTool()) return;
                var j = SelectedJob();
                using (var f = new HdrToolsForm(j != null && j.Kind == MediaKind.Video ? j.Path : null)) f.ShowDialog(this);
            });
            m.Items.Add("Subtitle tools…", null, (s, e) =>''')
write(p,s)
print("Imported HDR metadata UI and raw HEVC tools; container rewrite gated.")
