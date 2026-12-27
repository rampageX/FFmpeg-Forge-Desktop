# Local trusted Pipeline scripts. This is not a sandbox.
import json
import os
import sys

def binary_output():
    sys.stdout.flush()
    fd = os.dup(sys.stdout.fileno())
    if os.name == "nt":
        import msvcrt
        msvcrt.setmode(fd, os.O_BINARY)
        msvcrt.setmode(sys.stdin.fileno(), os.O_BINARY)
    out = os.fdopen(fd, "wb", buffering=0)
    os.dup2(sys.stderr.fileno(), sys.stdout.fileno())
    sys.stdout = sys.stderr
    return out

def exact_read(stream, size):
    data = bytearray(size)
    view = memoryview(data)
    offset = 0
    while offset < size:
        count = stream.readinto(view[offset:])
        if not count:
            raise RuntimeError("Unexpected end of RGB input")
        offset += count
    return data

def run_python(job, out):
    import numpy as np
    scope = {"__name__": "__forge_script__", "np": np}
    with open(job["code"], encoding="utf-8") as f:
        exec(compile(f.read(), job["code"], "exec"), scope)
    process = scope.get("process")
    if not callable(process):
        raise RuntimeError("Define process(frame, t, index, params)")
    shape = (job["height"], job["width"], 3)
    size = job["height"] * job["width"] * 3
    for index in range(job["frames"]):
        frame = np.frombuffer(exact_read(sys.stdin.buffer, size), dtype=np.uint8).reshape(shape)
        result = process(frame, index / job["rate"], index, dict(job["params"]))
        if not isinstance(result, np.ndarray) or result.dtype != np.uint8 or result.shape != shape:
            raise RuntimeError("Python result must be an unchanged-size uint8 RGB NumPy array")
        view = memoryview(np.ascontiguousarray(result)).cast("B")
        offset = 0
        while offset < len(view):
            written = out.write(view[offset:])
            if not written:
                raise RuntimeError("Incomplete RGB output")
            offset += written
    if sys.stdin.buffer.read(1):
        raise RuntimeError("Unexpected additional input frames")

def run_vs(job, out):
    import vapoursynth as vs
    core = vs.core
    core.num_threads = 2
    src = core.bs.VideoSource(job["source"], cachemode=0)
    scope = {"__name__": "__forge_script__", "vs": vs, "core": core, "src": src}
    with open(job["code"], encoding="utf-8") as f:
        exec(compile(f.read(), job["code"], "exec"), scope)
    try:
        result = vs.get_output(0)
    except (KeyError, IndexError):
        result = scope.get("clip")
    if hasattr(result, "clip"):
        if getattr(result, "alpha", None) is not None:
            raise RuntimeError("Alpha output is not admitted")
        result = result.clip
    if not isinstance(result, vs.VideoNode):
        raise RuntimeError("Set VapourSynth output 0 or define clip")
    if (result.width != job["width"] or result.height != job["height"]
            or result.num_frames != job["frames"] or result.fps != job["rate"]
            or result.format is None or result.format.id != vs.YUV420P8):
        raise RuntimeError("VapourSynth output must retain YUV420P8, size, frame count and frame rate")
    result = core.std.SetFieldBased(result, 0)
    result.output(out, y4m=True)

def main():
    with open(sys.argv[1], encoding="utf-8") as f:
        job = json.load(f)
    with binary_output() as out:
        if job["kind"] == "python":
            run_python(job, out)
        elif job["kind"] == "vapoursynth":
            run_vs(job, out)
        else:
            raise RuntimeError("Unknown local script kind")
        out.flush()
    return 0

if __name__ == "__main__":
    sys.exit(main())
