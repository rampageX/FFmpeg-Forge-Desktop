# FFmpeg Forge Lite: OpenColorIO (BSD-3-Clause, Academy Software Foundation).
# Optional fixed built-in or explicitly selected self-contained local config.
import argparse
import math
import os
import sys
import PyOpenColorIO as ocio

CONFIG = "ocio://studio-config-v2.2.0_aces-v1.3_ocio-v2.4"
SIZE = 65

def main():
    ap = argparse.ArgumentParser(allow_abbrev=False)
    ap.add_argument("-config", required=True)
    ap.add_argument("-list", action="store_true")
    ap.add_argument("-in", dest="src")
    ap.add_argument("-out", dest="dst")
    ap.add_argument("-display")
    ap.add_argument("-view")
    ap.add_argument("-size", type=int, default=SIZE)
    ap.add_argument("-o")
    a = ap.parse_args()
    if ocio.GetVersion() != "2.4.2":
        raise ValueError("OpenColorIO 2.4.2 is required, found " + ocio.GetVersion())
    if a.config == CONFIG:
        cfg = ocio.Config.CreateFromBuiltinConfig(CONFIG)
    else:
        # Local, self-contained configuration only. FileTransform may reference
        # another file, including a network location; refuse that route.
        path = os.path.realpath(a.config)
        if not os.path.isabs(a.config) or path.startswith(("\\\\", "//")) or not path.lower().endswith(".ocio"):
            raise ValueError("Select a local .ocio configuration")
        with open(path, "r", encoding="utf-8-sig") as f:
            source = f.read(8*1024*1024+1)
        if len(source)>8*1024*1024 or "FileTransform" in source:
            raise ValueError("Use a self-contained local OCIO config without external FileTransform resources")
        cfg = ocio.Config.CreateFromStream(source)
    cfg.validate()
    if a.list:
        for cs in cfg.getColorSpaces():
            print("cs:" + cs.getName())
        for d in cfg.getDisplays():
            for v in cfg.getViews(d):
                print("dv:" + d + "|" + v)
        return
    if a.size != SIZE or not a.o or not a.src or bool(a.dst) == bool(a.display or a.view):
        raise ValueError("Invalid LUT bake arguments")
    if cfg.getColorSpace(a.src) is None:
        raise ValueError("Unknown source color space")
    b = ocio.Baker()
    b.setConfig(cfg)
    b.setFormat("resolve_cube")
    b.setInputSpace(a.src)
    if a.dst:
        if cfg.getColorSpace(a.dst) is None:
            raise ValueError("Unknown target color space")
        b.setTargetSpace(a.dst)
        processor = cfg.getProcessor(a.src, a.dst).getDefaultCPUProcessor()
    else:
        if not a.display or not a.view or a.display not in list(cfg.getDisplays()) or a.view not in list(cfg.getViews(a.display)):
            raise ValueError("Unknown display/view")
        b.setDisplayView(a.display, a.view)
        processor = cfg.getProcessor(a.src, a.display, a.view, ocio.TRANSFORM_DIR_FORWARD).getDefaultCPUProcessor()
    b.setCubeSize(SIZE)
    raw = b.bake()
    # The Resolve baker emits a 1D cube for separable transforms (including
    # identity). The video engine consumes a unit-domain 3D LUT. Sample the
    # same official CPU processor directly, with the same red-fast grid,
    # rather than dropping or misinterpreting the 1D table.
    is_1d = any(line.strip().startswith("LUT_1D_SIZE ") for line in raw.splitlines())
    if is_1d:
        if any(line.strip().startswith("LUT_3D_SIZE ") for line in raw.splitlines()):
            raise ValueError("Combined 1D shaper and 3D LUT not supported")
        declared = SIZE
        rows = []
        for bi in range(SIZE):
            for gi in range(SIZE):
                for ri in range(SIZE):
                    rgb = [ri/(SIZE-1), gi/(SIZE-1), bi/(SIZE-1)]
                    value = processor.applyRGB(rgb)
                    if value is None:
                        value = rgb
                    row = tuple(value)
                    if len(row) != 3 or not all(math.isfinite(x) and abs(x) <= 10000 for x in row):
                        raise ValueError("Invalid sampled OCIO RGB value")
                    rows.append(row)
        print("ok: separable OCIO transform sampled as a unit-domain 65^3 LUT")
    else:
        rows = []
        declared = None
        for line in raw.splitlines():
            line = line.strip()
            if not line or line.startswith("#") or line.startswith("TITLE"):
                continue
            v = line.split()
            if v[0] == "LUT_3D_SIZE" and len(v) == 2:
                declared = int(v[1])
            elif v[0] == "LUT_3D_INPUT_RANGE" and len(v) == 3 and list(map(float,v[1:])) == [0.0,1.0]:
                continue
            elif len(v) == 3:
                rgb = tuple(map(float, v))
                if not all(math.isfinite(x) and abs(x) <= 10000 for x in rgb):
                    raise ValueError("Non-finite or extreme OCIO LUT value")
                rows.append(rgb)
            else:
                raise ValueError("Only unit-domain 3D LUT baking is supported: " + line)
    if declared != SIZE or len(rows) != SIZE**3:
        raise ValueError("Unexpected OCIO LUT dimensions")
    for ri,gi,bi in [(0,0,0),(32,32,32),(64,64,64),(64,0,0),(0,64,0),(0,0,64),(21,38,49)]:
        rgb = [ri/64,gi/64,bi/64]
        target = processor.applyRGB(rgb)
        if target is None:
            target = rgb
        got = rows[ri+gi*SIZE+bi*SIZE*SIZE]
        if max(abs(x-y) for x,y in zip(target,got)) > 0.0003:
            raise ValueError("Baked LUT differs from OCIO CPU processor")
    # Normalized FFmpeg-compatible cube header; preserve raw official values.
    with open(a.o,"x",encoding="ascii",newline="\n") as f:
        f.write("TITLE \"OCIO colour transform\"\nLUT_3D_SIZE 65\n")
        for row in rows:
            f.write(" ".join(format(x,".9g") for x in row)+"\n")
    print("ok: OCIO 2.4.2, 65^3, CPU processor anchors verified")

if __name__=="__main__":
    main()
