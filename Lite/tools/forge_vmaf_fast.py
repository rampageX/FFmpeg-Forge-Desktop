"""LAB-only Vulkan worker; uses pinned libvmaf-fast bindings and Netflix models."""
import argparse
import ctypes as C
import csv
import json
import math
import os
from pathlib import Path
import sys
import time

ROOT = Path(sys.executable if getattr(sys, "frozen", False) else __file__).resolve().parent
os.environ["VMAF_FAST_DIST"] = str(ROOT)
os.environ["VMAF_FAST_MODELS"] = str(ROOT / "model")

from vmaf_fast import v1, vulkan, libvmaf

def note(message):
    print(message, file=sys.stderr, flush=True)

class Target(C.Structure):
    _fields_ = [("pix_fmt", C.c_int), ("bpc", C.c_uint), ("w", C.c_uint), ("h", C.c_uint),
                ("color", C.c_int * 4), ("resample_filter", C.c_int)]

class HdrConverter:
    """Same native zimg conversion policy as libvmaf's model-driven CPU path."""
    def __init__(self, width, height, full, target):
        if (target["pixel_format"], target["bit_depth"], target["colorspace"]) != (
            "420", 16, {"range": "limited", "primaries": "bt2020", "trc": "smpte2084", "matrix": "ictcp"}):
            raise ValueError("Unsupported HDR model conversion target")
        display = target["resolution"]["display"]
        short, long = sorted((width, height))
        scaled = ((long * display + short) // (2 * short)) * 2
        if scaled > display * 4:
            raise ValueError("HDR model aspect ratio exceeds limit")
        self.width, self.height = (width, height) if short == display else (
            (display, scaled) if height > width else (scaled, display))
        filt = 0 if (width, height) == (self.width, self.height) else (2 if short < display else 3)
        self.lib = lib = v1._libvmaf()
        pic = libvmaf._Picture
        for name, args in (
            ("vmaf_picture_convert_context_init", [C.POINTER(C.c_void_p), C.POINTER(pic), C.POINTER(Target)]),
            ("vmaf_picture_convert", [C.c_void_p, C.POINTER(pic), C.POINTER(pic)]),
            ("vmaf_picture_convert_context_close", [C.c_void_p])):
            func = getattr(lib, name)
            func.argtypes, func.restype = args, C.c_int
        self.source = pic()
        self.context = C.c_void_p()
        libvmaf._check(lib.vmaf_picture_alloc(C.byref(self.source), 1, 10, width, height), "Allocate HDR input")
        try:
            self.source.color[:] = (2 if full else 1, 2, 2, 2)
            dest = Target(1, 16, self.width, self.height, (C.c_int * 4)(1, 2, 2, 3), filt)
            libvmaf._check(lib.vmaf_picture_convert_context_init(C.byref(self.context), C.byref(self.source), C.byref(dest)), "HDR conversion init")
        except BaseException:
            self.close()
            raise

    def convert(self, frame):
        src = self.source
        buf = (C.c_char * len(frame)).from_buffer(frame)
        offset = 0
        for plane in range(3):
            row_bytes = src.w[plane] * 2
            for y in range(src.h[plane]):
                C.memmove(src.data[plane] + y * src.stride[plane], C.addressof(buf) + offset, row_bytes)
                offset += row_bytes
        dest = libvmaf._Picture()
        libvmaf._check(self.lib.vmaf_picture_convert(self.context, C.byref(dest), C.byref(src)), "HDR conversion")
        try:
            result = bytearray(self.width * self.height * 3)
            out = (C.c_char * len(result)).from_buffer(result)
            offset = 0
            for plane in range(3):
                row_bytes = dest.w[plane] * 2
                for y in range(dest.h[plane]):
                    C.memmove(C.addressof(out) + offset, dest.data[plane] + y * dest.stride[plane], row_bytes)
                    offset += row_bytes
            return result
        finally:
            self.lib.vmaf_picture_unref(C.byref(dest))

    def close(self):
        if self.context:
            self.lib.vmaf_picture_convert_context_close(self.context)
        if self.source.ref:
            self.lib.vmaf_picture_unref(C.byref(self.source))

def main():
    p = argparse.ArgumentParser()
    p.add_argument("--probe", action="store_true")
    p.add_argument("--reference", type=Path)
    p.add_argument("--distorted", type=Path)
    p.add_argument("--output", type=Path)
    p.add_argument("--model")
    p.add_argument("--width", type=int)
    p.add_argument("--height", type=int)
    p.add_argument("--frames", type=int)
    p.add_argument("--full-range", action="store_true")
    a = p.parse_args()
    if a.probe:
        ok, message = v1.probe()
        note(message)
        return 0 if ok else 1
    if min(a.width, a.height, a.frames) <= 0 or a.width % 2 or a.height % 2:
        raise ValueError("Invalid frame geometry/count")
    model = next((ROOT / "model").glob("*/" + a.model + ".json"))
    data = json.loads(model.read_text(encoding="utf-8"))
    conversion = data["model_dict"].pop("conversion_target", None)
    converter = scorer = None
    init_start = time.monotonic()
    try:
        width, height, bits = a.width, a.height, 10
        size = width * height * 3
        if conversion:
            converter = HdrConverter(width, height, a.full_range, conversion)
            width, height, bits = converter.width, converter.height, 16
            model = a.output.with_suffix(".model.json")
            model.write_text(json.dumps(data), encoding="utf-8")
        device = vulkan.best_device()
        if device is None:
            raise RuntimeError("No Vulkan GPU")
        note("Vulkan device: " + device.name)
        scorer = v1.V1Scorer(width, height, bits, model, device=device.index)
        if not all(feature in scorer._on_gpu for feature in (v1._CAMBI, v1._SPEED)):
            raise RuntimeError("Selected model's CAMBI / SpEED GPU path unavailable")
        started = time.monotonic()
        last = started
        init_seconds = started - init_start
        read_seconds = convert_seconds = submit_seconds = 0.0
        with a.reference.open("rb") as ref, a.distorted.open("rb") as dist:
            for i in range(a.frames):
                part = time.monotonic()
                r, d = bytearray(ref.read(size)), bytearray(dist.read(size))
                read_seconds += time.monotonic() - part
                if len(r) != size or len(d) != size:
                    raise ValueError("Incomplete raw frame pair")
                if converter:
                    part = time.monotonic()
                    r, d = converter.convert(r), converter.convert(d)
                    convert_seconds += time.monotonic() - part
                part = time.monotonic()
                scorer.add(r, d)
                submit_seconds += time.monotonic() - part
                now = time.monotonic()
                if now - last >= 1:
                    note(f"Vulkan frames submitted: {i+1}/{a.frames} ({(i+1)/(now-started):.1f} fps)")
                    last = now
            if ref.read(1) or dist.read(1):
                raise ValueError("Unexpected additional frames")
        note("Finishing Vulkan features and prediction…")
        part = time.monotonic()
        indices, scores = scorer.finish()
        finish_seconds = time.monotonic() - part
        values = scores["vmaf_v1"]
        if list(indices) != list(range(a.frames)) or not all(math.isfinite(v) for v in values):
            raise ValueError("Invalid frame scores")
        with a.output.open("w", newline="", encoding="ascii") as f:
            writer = csv.writer(f)
            writer.writerow(["Frame", "vmaf"])
            writer.writerows(zip(indices, values))
        note("LAB_TIMING " + " ".join(f"{x:.6f}" for x in (init_seconds, read_seconds, convert_seconds, submit_seconds, finish_seconds)))
        note(f"Vulkan score: {a.frames/(time.monotonic()-started):.1f} fps")
        return 0
    finally:
        if scorer:
            scorer.close()
        if converter:
            converter.close()

if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as exc:
        note(str(exc))
        sys.exit(1)
