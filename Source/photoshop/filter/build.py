#!/usr/bin/env python3
"""Builds FFmpegForge.8bf (64-bit). Needs: pip install ziglang.   python3 build.py [output]"""
import struct, sys, subprocess, os, tempfile
here = os.path.dirname(os.path.abspath(__file__)); out = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else "FFmpegForge.8bf"); tmp = tempfile.mkdtemp()
def cc(s): return s.encode()[::-1]                                   # four-character codes are stored reversed on Windows
def prop(key, data): data += b"\0" * (-len(data) % 4); return cc("8BIM") + cc(key) + struct.pack("<ii", 0, len(data)) + data
def pstr(s): return bytes([len(s)]) + s.encode("ascii")
def pipl(name, entry):
    p = [prop("kind", cc("8BFM")), prop("catg", pstr("FFmpeg Forge")), prop("name", pstr(name)), prop("vers", struct.pack("<hh", 0, 4)), prop("prty", struct.pack("<i", 0)),
         prop("mode", bytes([0x10, 0x10, 0, 0])),                    # RGB, 8 and 16 bits
         prop("enbl", b"in (PSHOP_ImageMode, RGBMode, RGB48Mode)\0"), prop("8664", entry.encode() + b"\0"),
         prop("fici", bytes([1, 1, 0, 0]) * 7)]                      # straight pixels, copied to the result first, the selection is applied by Photoshop
    return struct.pack("<hii", 1, 0, len(p)) + b"".join(p)
F = [("Restoration Studio 3.0...", "ForgeRestoration"), ("Colorization ECCV16...", "ForgeColorization"), ("HDR and Cinema Studio...", "ForgeCinema"), ("Color Studio...", "ForgeColor"), ("AI Models...", "ForgeModels")]
rc = 'LANGUAGE 0, 0\n'
for i, (n, e) in enumerate(F): b = pipl(n, e); b += b"\0" * (len(b) % 2); rc += '%d PIPL\nBEGIN\n%s\nEND\n' % (16000 + i, ",\n".join("0x%04X" % v for v in struct.unpack("<%dH" % (len(b) // 2), b)))
rc += '''1 VERSIONINFO FILEVERSION 2,1,0,0 PRODUCTVERSION 2,1,0,0 FILETYPE 2
BEGIN BLOCK "StringFileInfo" BEGIN BLOCK "040904B0" BEGIN VALUE "CompanyName", "FFmpeg Forge contributors" VALUE "FileDescription", "FFmpeg Forge filters for Photoshop" VALUE "FileVersion", "2.1" VALUE "LegalCopyright", "GNU GPL v3" VALUE "ProductName", "FFmpeg Forge for Photoshop" VALUE "ProductVersion", "2.1" END END BLOCK "VarFileInfo" BEGIN VALUE "Translation", 0x409, 1200 END END
'''
r = os.path.join(tmp, "r.rc"); open(r, "w").write(rc)
env = dict(os.environ, ZIG_GLOBAL_CACHE_DIR=os.path.join(tempfile.gettempdir(), "zig-cache"))
z = [sys.executable, "-m", "ziglang"]
subprocess.check_call(z + ["rc", "/:auto-includes", "none", "/fo", os.path.join(tmp, "r.res"), r], env=env)
subprocess.check_call([sys.executable, "-m", "ziglang", "cc", "-target", "x86_64-windows-gnu", "-O2", "-s", "-shared", "-Wall", "-o", os.path.join(tmp, "f.dll"), os.path.join(here, "ForgeFilter.c"), os.path.join(tmp, "r.res"), "-luser32"], env=env)
open(out, "wb").write(open(os.path.join(tmp, "f.dll"), "rb").read()); print("OK:", out, os.path.getsize(out))
