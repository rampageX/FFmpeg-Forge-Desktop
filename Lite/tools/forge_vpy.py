# FFmpeg Forge 4.1 - runs a VapourSynth script and writes its output as YUV4MPEG2 to stdout (piped into FFmpeg).
#   python forge_vpy.py <script.vpy> <source video>
# The script finds the source path in the variable 'src' and must call set_output() on its result.
import runpy, sys
import vapoursynth as vs

script, src = sys.argv[1], sys.argv[2]
import contextlib
with contextlib.redirect_stdout(sys.stderr):
    runpy.run_path(script, init_globals={"src": src, "vs": vs, "core": vs.core}, run_name="__vapoursynth__")
out = vs.get_output(0)
clip = out.clip if hasattr(out, "clip") else out
if clip.format.color_family == vs.RGB:
    clip = vs.core.resize.Bicubic(clip, format=vs.YUV444P16, matrix_s="709")
elif clip.format.color_family == vs.GRAY:
    clip = vs.core.resize.Point(clip, format=vs.YUV444P8 if clip.format.bits_per_sample == 8 else vs.YUV444P16)
sys.stderr.write("FORGE_VPY %dx%d %d frames %s/%s fps\n" % (clip.width, clip.height, clip.num_frames, clip.fps.numerator, clip.fps.denominator))
sys.stderr.flush()
clip.output(sys.stdout.buffer, y4m=True, progress_update=lambda d, t: (sys.stderr.write("FORGE_VPY_PROGRESS %d %d\n" % (d, t)), sys.stderr.flush()) if d % 25 == 0 else None)
