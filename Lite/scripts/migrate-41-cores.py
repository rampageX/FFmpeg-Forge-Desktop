"""Stage the verified 4.1 restoration/color/loudness cores; no new AI runtime."""
from pathlib import Path
import hashlib
import sys

source = Path(sys.argv[1])
target = Path("src")

def read(path, expected):
    raw = path.read_bytes()
    if hashlib.sha256(raw).hexdigest() != expected:
        raise ValueError("Source mismatch: " + str(path))
    return raw.decode("utf-8-sig").replace("\r\n", "\n")

def replace(s, old, new):
    if s.count(old) != 1:
        raise ValueError("Unexpected anchor: " + old[:100])
    return s.replace(old, new, 1)

def write(p, s):
    p.write_bytes(s.encode("utf-8-sig"))

s = read(source / "Restoration.cs", "c535a19ed3fcc8e72b9e3b6a05479aab50a26065ff738e878dd64bdd4ab87ddd")
# Keep conventional filters, presets, stabilization. Do not import AI preparation,
# lossless AI intermediates or the separate RIFE engine.
s = s[:s.index("        /// Clean-up pass written to a lossless intermediate")] + "    }\n}\n"
s = replace(s, "Vhs, Faces, Colorize, Repair", "Vhs, Repair")
s = replace(s, "Denoise, Color, Interp;", "Denoise, Color;")
s = replace(s, "        public int FaceModel;               // 0 CodeFormer, 1 GFPGAN\n", "")
s = replace(s, "        public bool AnyAi { get { return Faces || Colorize; } }\n", "")
s = replace(s, "AnyFfmpeg || AnyAi || Interp", "AnyFfmpeg")
s = replace(s, ' if (Colorize) l.Add("colorization"); if (Faces) l.Add(FaceModel == 0 ? "faces (CodeFormer)" : "faces (GFPGAN)");', "")
s = replace(s, ' if (Interp) l.Add("RIFE ×2");', "")
s = replace(s, "r.Vhs = r.Faces = r.Colorize = r.Repair", "r.Vhs = r.Repair")
s = replace(s, "r.Color = r.Interp = false;", "r.Color = false;")
s = replace(s, "Clean-up chain applied before upscaling / AI", "Clean-up chain applied before upscaling")
write(target / "Restoration.cs", s)

s = read(source / "ColorStudio.cs", "5470fc5c562cefe2c923a67837423b60d606fd0dc410b76bdf2f702ce0cff38e")
s = replace(s, "static string Q(string x) { return Installers.QuoteArg(x); }", r'''static string Q(string x)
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
s = replace(s, "OpenColorIO is not installed (AI Models > OpenColorIO).", "OpenColorIO is not installed in the optional Tools environment.")
s = replace(s, 'using (var s = typeof(ColorTools).Assembly.GetManifestResourceStream("forge_ocio.py"))', 'Directory.CreateDirectory(Root);\n            using (var s = typeof(ColorTools).Assembly.GetManifestResourceStream("forge_ocio.py"))')
# Both pipe reads run concurrently, and the timeout is checked before reading exit status.
s = replace(s, "string o = p.StandardOutput.ReadToEnd();\n                p.WaitForExit(120000);", 'var outT = p.StandardOutput.ReadToEndAsync();\n                if (!p.WaitForExit(120000)) { try { p.Kill(); } catch { } error = "OpenColorIO timed out."; return null; }\n                string o = outT.Result;')
write(target / "ColorStudio.cs", s)

s = read(source / "Loudness.cs", "592bba8a2fc72f55677f9d7e619ac1ca45f4de4d5ac2b8f7f77a78138ee6b1be")
s = replace(s, "info = null;\n            double ti", "info = null;\n            if (target < 0 || target >= TargetI.Length) throw new ArgumentOutOfRangeException(\"target\");\n            double ti")
write(target / "Loudness.cs", s)

# OCIO is optional conventional color management, not an AI model installer.
p = Path("tools/forge_ocio.py")
p.parent.mkdir(exist_ok=True)
p.write_bytes(read(source.parent / "aidenoise/forge_ocio.py", "ebc3f33dd6238429346265a4117ab76eba8863b96e061ac5ba3b361a36701080").encode("utf-8"))

p = target / "Engine.cs"
s = p.read_text(encoding="utf-8-sig")
s = replace(s, "    public class ConvSettings\n    {", "    public class ConvSettings\n    {\n        public RestoreSettings Restore; // staged core; not active in production graph yet")
write(p, s)

p = Path("build.bat")
s = p.read_text(encoding="utf-8-sig")
s = replace(s, "/r:System.Windows.Forms.dll", r"/resource:tools\forge_ocio.py,forge_ocio.py /r:System.Windows.Forms.dll")
p.write_bytes(s.encode("utf-8"))
print("Staged restoration, color and loudness cores; no production filter path enabled.")
