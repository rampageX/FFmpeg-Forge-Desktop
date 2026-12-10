# FFmpeg Forge 4.1 - Forge Toolbox media helper, run in the Tools Python environment.
#   mediainfo <file> [json]                 MediaInfo report (MediaInfoLib through pymediainfo, BSD-2-Clause)
#   oiioinfo <file>                         OpenImageIO picture information (Apache-2.0)
#   oiioconv <in> <out> [uint8|uint16|half|float]
#   raw <in> <out> <wb> <ev> <hl> <demosaic> <half>   camera RAW development (rawpy / LibRaw)
import json, sys


def mediainfo(path, as_json):
    from pymediainfo import MediaInfo
    if as_json:
        print(MediaInfo.parse(path, output="JSON"))
    else:
        print(MediaInfo.parse(path, output="text", full=False))


def oiioinfo(path):
    import OpenImageIO as oiio
    inp = oiio.ImageInput.open(path)
    if inp is None:
        print("ERROR " + oiio.geterror()); sys.exit(2)
    sub = 0
    while inp.seek_subimage(sub, 0):
        s = inp.spec()
        print("subimage %d: %dx%d, %d channels (%s), %s" % (sub, s.width, s.height, s.nchannels, ",".join(s.channelnames), s.format))
        for a in s.extra_attribs:
            v = a.value
            if isinstance(v, (bytes, bytearray)) or (hasattr(v, "__len__") and not isinstance(v, str) and len(v) > 16):
                continue
            print("  %s: %s" % (a.name, v))
        sub += 1
    inp.close()


def oiioconv(src, dst, bits):
    import OpenImageIO as oiio
    buf = oiio.ImageBuf(src)
    if buf.has_error:
        print("ERROR " + buf.geterror()); sys.exit(2)
    if bits:
        buf.set_write_format({"uint8": oiio.UINT8, "uint16": oiio.UINT16, "half": oiio.HALF, "float": oiio.FLOAT}[bits])
    if dst.lower().endswith((".jpg", ".jpeg")) and buf.nchannels > 3:
        buf = oiio.ImageBufAlgo.channels(buf, (0, 1, 2))
    if not buf.write(dst):
        print("ERROR " + buf.geterror()); sys.exit(2)
    print("OK")


def raw(src, dst, wb, ev, hl, demosaic, half):
    import numpy as np
    import rawpy
    algos = [rawpy.DemosaicAlgorithm.AHD, rawpy.DemosaicAlgorithm.DCB, rawpy.DemosaicAlgorithm.VNG, rawpy.DemosaicAlgorithm.PPG, rawpy.DemosaicAlgorithm.LINEAR]
    modes = [rawpy.HighlightMode.Clip, rawpy.HighlightMode.Ignore, rawpy.HighlightMode.Blend, rawpy.HighlightMode.ReconstructDefault]
    linear = dst.lower().endswith(".exr")
    with rawpy.imread(src) as r:
        rgb = r.postprocess(use_camera_wb=(wb == 0), use_auto_wb=(wb == 1), exp_shift=2.0 ** float(ev), exp_preserve_highlights=0.8,
                            highlight_mode=modes[int(hl)], demosaic_algorithm=algos[int(demosaic)], half_size=bool(int(half)),
                            output_bps=16, no_auto_bright=linear, gamma=(1, 1) if linear else (2.222, 4.5),
                            output_color=rawpy.ColorSpace.sRGB)
    try:
        import OpenImageIO as oiio
        spec = oiio.ImageSpec(rgb.shape[1], rgb.shape[0], 3, oiio.HALF if linear else (oiio.UINT8 if dst.lower().endswith(".jpg") else oiio.UINT16))
        out = oiio.ImageOutput.create(dst)
        if out is None or not out.open(dst, spec):
            raise RuntimeError(oiio.geterror() if out is None else out.geterror())
        data = rgb.astype(np.float32) / 65535.0 if linear else (rgb >> 8).astype(np.uint8) if dst.lower().endswith(".jpg") else rgb
        if not out.write_image(data):
            raise RuntimeError(out.geterror())
        if not out.close():
            raise RuntimeError(out.geterror())
    except ImportError:
        raise RuntimeError("OpenImageIO is required for RAW output")
    print("OK %dx%d" % (rgb.shape[1], rgb.shape[0]))


if __name__ == "__main__":
    a = sys.argv[1:]
    if a[0] == "mediainfo":
        mediainfo(a[1], len(a) > 2 and a[2] == "json")
    elif a[0] == "oiioinfo":
        oiioinfo(a[1])
    elif a[0] == "oiioconv":
        oiioconv(a[1], a[2], a[3] if len(a) > 3 else "")
    elif a[0] == "raw":
        raw(a[1], a[2], int(a[3]), float(a[4]), a[5], a[6], a[7])
