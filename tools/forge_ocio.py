# FFmpeg Forge 4.1 - OpenColorIO helper (PyOpenColorIO, BSD-3-Clause, Academy Software Foundation).
#   python forge_ocio.py -config CONFIG -list
#   python forge_ocio.py -config CONFIG -in SPACE (-out SPACE | -display D -view V) [-size 65] -o file.cube
# CONFIG: a .ocio file or a built-in config such as ocio://studio-config-latest (ACES).
import argparse, sys
import PyOpenColorIO as ocio

ap = argparse.ArgumentParser()
ap.add_argument("-config", required=True); ap.add_argument("-list", action="store_true")
ap.add_argument("-in", dest="src"); ap.add_argument("-out", dest="dst"); ap.add_argument("-display"); ap.add_argument("-view")
ap.add_argument("-size", type=int, default=65); ap.add_argument("-o")
a = ap.parse_args()
cfg = ocio.Config.CreateFromFile(a.config) if not a.config.startswith("ocio://") else ocio.Config.CreateFromBuiltinConfig(a.config)
if a.list:
    for cs in cfg.getColorSpaces():
        print("cs:" + cs.getName())
    for d in cfg.getDisplays():
        for v in cfg.getViews(d):
            print("dv:" + d + "|" + v)
    sys.exit(0)
b = ocio.Baker()
b.setConfig(cfg)
b.setFormat("resolve_cube")
b.setInputSpace(a.src)
if a.dst:
    b.setTargetSpace(a.dst)
else:
    b.setDisplayView(a.display, a.view)
b.setCubeSize(a.size)
with open(a.o, "w") as f:
    f.write(b.bake())
print("ok")
