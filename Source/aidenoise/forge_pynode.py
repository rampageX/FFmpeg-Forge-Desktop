# FFmpeg Forge 4.1 - Forge Pipeline Studio: custom Python node.
# One JSON job file as argument. Frames are read from FFmpeg (rgb24 pipe), given to the user's code, and written to a
# second FFmpeg process (lossless intermediate). The user's code defines:
#     def process(frame, t, index, params):   # frame: numpy uint8 array HxWx3 (RGB); returns an HxWx3 uint8 array
# and optionally   def setup(params, width, height, fps)   and   def finish(params)
import json, subprocess, sys
import numpy as np

JOB = json.load(open(sys.argv[1], encoding="utf-8"))
W, H = int(JOB["w"]), int(JOB["h"])
FPS = JOB["fps"]
num, den = (FPS.split("/") + ["1"])[:2]
RATE = float(num) / float(den or 1)
FRAMES = max(1, int(JOB.get("frames", 1)))
params = JOB.get("params", {})

ns = {"np": np, "__name__": "forge_node"}
exec(compile(open(JOB["code"], encoding="utf-8").read(), "node.py", "exec"), ns)
if "process" not in ns:
    print("ERROR the node code has no process(frame, t, index, params) function", flush=True)
    sys.exit(2)
if "setup" in ns:
    ns["setup"](params, W, H, RATE)

dec = subprocess.Popen([JOB["ffmpeg"], "-hide_banner", "-loglevel", "error", "-nostdin", "-i", JOB["input"], "-map", "0:v:0",
                        "-f", "rawvideo", "-pix_fmt", "rgb24", "-"], stdout=subprocess.PIPE, bufsize=W * H * 3 * 2)
enc = None
n = W * H * 3
i = 0
while True:
    b = dec.stdout.read(n)
    if len(b) < n:
        break
    f = np.frombuffer(b, np.uint8).reshape(H, W, 3).copy()
    o = ns["process"](f, i / RATE, i, params)
    o = np.ascontiguousarray(np.clip(o, 0, 255).astype(np.uint8))
    if o.ndim == 2:
        o = np.dstack([o, o, o])
    if enc is None:   # the first result decides the output size
        oh, ow = o.shape[:2]
        enc = subprocess.Popen([JOB["ffmpeg"], "-hide_banner", "-loglevel", "error", "-y", "-f", "rawvideo", "-pix_fmt", "rgb24",
                                "-s", "%dx%d" % (ow, oh), "-r", FPS, "-i", "-", "-i", JOB["input"], "-map", "0:v:0", "-map", "1:a?",
                                "-c:v", "ffv1", "-level", "3", "-g", "1", "-slices", "16", "-pix_fmt", "yuv444p", "-c:a", "flac",
                                "-shortest", JOB["output"]], stdin=subprocess.PIPE)
    enc.stdin.write(o[:, :, :3].tobytes())
    i += 1
    if i % 10 == 0:
        print("PROGRESS %.4f" % min(1.0, i / FRAMES), flush=True)
dec.wait()
if enc is not None:
    enc.stdin.close()
    enc.wait()
if "finish" in ns:
    ns["finish"](params)
print("DONE %d" % i, flush=True)
