#!/usr/bin/env python3
# FFmpeg Forge - SeedVR2 1.4B direct export (3.0.1.5).
#
# Runs the official SeedVR2 command line (ComfyUI-SeedVR2_VideoUpscaler, inference_cli.py, Apache-2.0)
# with two additions, made here without modifying any of its files:
#   1. SeedVR2 1.4B (lvladikov/SeedVR2-1.4B, Apache-2.0, a 6-block distillation of SeedVR2 7B Sharp) is
#      added to its model list, so it is downloaded from Hugging Face on first use like the official
#      models, and it is built with the 7B architecture at 6 blocks (the command line would otherwise
#      pick the 3B architecture from the file name).
#   2. Videos: the restored frames are not written to an intermediate video file; they are piped as raw
#      RGB straight into FFmpeg Forge's final encode (fitting into the frame, lossless GPU encoder,
#      audio from the source). The picture is encoded once.
#
# Usage:
#   python forge_seedvr2_stream.py <folder of inference_cli.py> <encode.json | -> <inference_cli arguments...>
# encode.json: {"ffmpeg": "<path>", "pre": [args before the raw input], "post": [args after it], "log": "<file>"}
import json
import os
import re
import subprocess
import sys

MODEL_14B = "seedvr2_distill_6L_1.4B_sharp_fp16.safetensors"
REPO_14B = "lvladikov/SeedVR2-1.4B"


def main():
    if len(sys.argv) < 4:
        print("usage: forge_seedvr2_stream.py <script_dir> <encode.json|-> <inference_cli args>", file=sys.stderr)
        return 2
    here = os.path.dirname(os.path.abspath(__file__))
    script_dir = os.path.abspath(sys.argv[1])
    enc = None
    if sys.argv[2] != "-":
        with open(sys.argv[2], "r", encoding="utf-8") as f:
            enc = json.load(f)
    cli_args = sys.argv[3:]

    # inference_cli parses sys.argv when it is imported (CUDA device selection): set it first
    sys.argv = [os.path.join(script_dir, "inference_cli.py")] + cli_args
    if script_dir not in sys.path:
        sys.path.insert(0, script_dir)
    os.chdir(script_dir)

    # import first: inference_cli sets up the environment (CUDA, multiprocessing) before torch is loaded
    import inference_cli as cli

    # 1. SeedVR2 1.4B: model list entry (download source) + 7B architecture with 6 blocks
    import src.utils.model_registry as reg
    if MODEL_14B not in reg.MODEL_REGISTRY:
        reg.MODEL_REGISTRY[MODEL_14B] = reg.ModelInfo(repo=REPO_14B, size="7B", precision="fp16", variant="sharp")
    import src.core.model_configuration as mc
    with open(os.path.join(script_dir, "configs_7b", "main.yaml"), "r", encoding="utf-8") as f:
        cfg7 = f.read()
    cfg14, n = re.subn(r"num_layers:\s*36", "num_layers: 6", cfg7)
    if n != 1:
        print("FFmpeg Forge: unexpected SeedVR2 7B configuration (num_layers not found)", file=sys.stderr)
        return 3
    cfg14_path = os.path.join(here, "seedvr2_1.4b.yaml")
    with open(cfg14_path, "w", encoding="utf-8") as f:
        f.write(cfg14)
    want14 = MODEL_14B in cli_args
    original_load = mc.load_config

    def load_config(path, *a, **k):
        p = str(path).replace("\\", "/")
        if want14 and p.endswith("configs_3b/main.yaml"):
            path = cfg14_path
        return original_load(path, *a, **k)

    mc.load_config = load_config

    # 2. videos: frames straight into the final encode
    if enc is not None:
        base = cli.FFMPEGVideoWriter

        class ForgeWriter(base):
            """Same interface as SeedVR2's writer; feeds FFmpeg Forge's final encode."""

            def __init__(self, path, width, height, fps, use_10bit=False):
                args = [enc["ffmpeg"]] + list(enc.get("pre", [])) + [
                    "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", "%dx%d" % (width, height),
                    "-r", str(fps), "-i", "-"] + list(enc.get("post", []))
                self._log = open(enc["log"], "w", encoding="utf-8", errors="replace") if enc.get("log") else subprocess.DEVNULL
                print("FFmpeg Forge: direct encode %dx%d @ %s fps" % (width, height, fps), flush=True)
                self.proc = subprocess.Popen(args, stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, stderr=self._log)

            def release(self):
                proc = self.proc
                base.release(self)
                try:     # exit code of the final encode, read by FFmpeg Forge
                    with open(enc["log"] + ".rc", "w") as f:
                        f.write(str(proc.returncode if proc is not None else -1))
                except Exception:
                    pass
                try:
                    if self._log is not subprocess.DEVNULL:
                        self._log.close()
                except Exception:
                    pass

        cli.FFMPEGVideoWriter = ForgeWriter

    cli.main()
    return 0


if __name__ == "__main__":
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
        sys.stderr.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass
    sys.exit(main())
