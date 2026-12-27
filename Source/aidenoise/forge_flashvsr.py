# FFmpeg Forge 4.3 - FlashVSR v1.1 (OpenImagingLab/FlashVSR, Apache-2.0; weights JunhaoZhuang/FlashVSR-v1.1, Apache-2.0)
# for the Explorer menu: one-step streaming diffusion video super-resolution x4 (Wan 2.1 1.3B, LQ projection, tiny
# conditional decoder), the "Tiny Long" pipeline of the official repository run chunk by chunk:
#   frames are read on stdin as raw RGB24 (W x H), upscaled x4 (bicubic) and padded to multiples of 128 like the official
#   prepare_input_tensor, sent through the official streaming loop of FlashVSRTinyLongPipeline.__call__ (first chunk of 6
#   latent frames, then 2 per chunk with the KV cache of the previous ones, LQ projection stream_forward, TCDecoder
#   decode_video with the LQ frames as condition, AdaIN colour fix), and every chunk is written to stdout as soon as it is
#   decoded (raw RGB24, exactly 4W x 4H, one output frame per input frame). Nothing is kept in memory but the frames the
#   next chunk needs, so long videos and 4K outputs work. Pictures: one frame (padded like the official script).
# Block-Sparse Attention (CUDA extension, no Windows build) is replaced by forge_bsa_shim (same block-sparse attention
# in PyTorch, slower), unless the real block_sparse_attn module is installed.
#   python -u forge_flashvsr.py -w W -h H -root DIR [-device cuda] [-sparse 2.0] [-local 11] [-seed 0]
#   python -u forge_flashvsr.py -root DIR -probe
import argparse, os, sys, time

try:
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass


def say(msg):
    sys.stderr.write("ForgeFlashVSR " + msg + "\n")
    sys.stderr.flush()


def read_exact(stream, n):
    buf = bytearray()
    while len(buf) < n:
        b = stream.read(n - len(buf))
        if not b:
            return bytes(buf) if buf else None
        buf += b
    return bytes(buf)


def setup_paths(root):
    repo = os.path.join(root, "FlashVSR")
    wan = os.path.join(repo, "examples", "WanVSR")
    for p in (os.path.join(root, "shim"), repo, wan):
        if p not in sys.path:
            sys.path.insert(0, p)
    return repo, wan


def load(root, device):
    import torch
    from safetensors.torch import load_file
    repo, wan = setup_paths(root)
    try:
        import block_sparse_attn  # noqa: F401  (the CUDA extension, or the shim in <root>\shim)
    except ImportError:
        raise RuntimeError("block_sparse_attn is missing (reinstall FlashVSR from the AI Model Manager)")
    from diffsynth.models.wan_video_dit import WanModel
    from diffsynth.pipelines.flashvsr_tiny_long import FlashVSRTinyLongPipeline
    from utils.utils import Causal_LQ4x_Proj
    from utils.TCDecoder import build_tcdecoder

    wdir = os.path.join(root, "models", "FlashVSR-v1.1")
    dtype = torch.bfloat16
    t0 = time.time()
    sd = load_file(os.path.join(wdir, "diffusion_pytorch_model_streaming_dmd.safetensors"))
    # the official 1.3B configuration (Wan 2.1 T2V 1.3B), sizes read from the checkpoint itself
    dim = sd["patch_embedding.weight"].shape[0]
    layers = 1 + max(int(k.split(".")[1]) for k in sd if k.startswith("blocks."))
    cfg = {"has_image_input": False, "patch_size": [1, 2, 2], "in_dim": sd["patch_embedding.weight"].shape[1], "dim": dim,
           "ffn_dim": sd["blocks.0.ffn.0.weight"].shape[0], "freq_dim": 256, "text_dim": 4096, "out_dim": 16,
           "num_heads": dim // 128, "num_layers": layers, "eps": 1e-6}
    dit = WanModel(**cfg)
    missing, unexpected = dit.load_state_dict(sd, strict=False)
    if unexpected or [m for m in missing if "cross_kv" not in m and "cache" not in m]:
        say("checkpoint keys: %d missing, %d unexpected" % (len(missing), len(unexpected)))
    del sd
    dit = dit.to(dtype=dtype).eval()

    pipe = FlashVSRTinyLongPipeline(device=device, torch_dtype=dtype)
    pipe.dit, pipe.vae = dit, None
    pipe.denoising_model().LQ_proj_in = Causal_LQ4x_Proj(in_dim=3, out_dim=dim, layer_num=1).to(device, dtype=dtype)
    pipe.denoising_model().LQ_proj_in.load_state_dict(torch.load(os.path.join(wdir, "LQ_proj_in.ckpt"), map_location="cpu"), strict=True)
    pipe.denoising_model().LQ_proj_in.to(device)
    pipe.TCDecoder = build_tcdecoder(new_channels=[512, 256, 128, 128], device=device, dtype=dtype, new_latent_channels=16 + 768)
    pipe.TCDecoder.load_state_dict(torch.load(os.path.join(wdir, "TCDecoder.ckpt"), map_location="cpu"), strict=False)
    pipe.to(device)
    pipe.enable_vram_management(num_persistent_param_in_dit=None)
    ctx = torch.load(os.path.join(wan, "prompt_tensor", "posi_prompt.pth"), map_location=device)
    pipe.init_cross_kv(context_tensor=ctx)
    pipe.load_models_to_device(["dit", "vae"])
    say("FlashVSR v1.1 loaded in %.0f s (%s, %d layers%s)" % (
        time.time() - t0, torch.cuda.get_device_name(0) if str(device).startswith("cuda") else device, layers,
        "" if getattr(sys.modules.get("block_sparse_attn"), "BLOCK", None) is None else ", PyTorch block-sparse attention"))
    return pipe


class Stream:
    """Input frames (x4 bicubic, padded to multiples of 128, [-1, 1] bf16 on the CPU), indexed like LQ_video[:, :, a:b]."""

    def __init__(self, src, w, h):
        self.src, self.w, self.h = src, w, h
        self.ow, self.oh = 4 * w, 4 * h
        self.tw, self.th = (self.ow + 127) // 128 * 128, (self.oh + 127) // 128 * 128
        self.frames = {}          # index -> tensor (3, th, tw)
        self.count = 0            # frames read (real)
        self.eof = False
        self.last = None

    def _prep(self, rgb):
        import numpy as np
        import torch
        from PIL import Image
        img = Image.frombuffer("RGB", (self.w, self.h), rgb, "raw", "RGB", 0, 1)
        up = np.asarray(img.resize((self.ow, self.oh), Image.BICUBIC), np.uint8)
        if self.tw != self.ow or self.th != self.oh:
            up = np.pad(up, ((0, self.th - self.oh), (0, self.tw - self.ow), (0, 0)), mode="edge")
        t = torch.from_numpy(up).permute(2, 0, 1).float().div_(127.5).sub_(1.0)
        return t.to(torch.bfloat16)

    def fill(self, need):
        """Makes frames [0, need) available: reads stdin, then repeats the last frame after the end (official padding)."""
        n = self.w * self.h * 3
        while self.count < need and not self.eof:
            rgb = read_exact(self.src, n)
            if rgb is None or len(rgb) < n:
                self.eof = True
                break
            t = self._prep(rgb)
            self.frames[self.count] = t
            self.last = t
            self.count += 1
        if self.eof and self.last is not None:
            for i in range(self.count, need):
                if i not in self.frames:
                    self.frames[i] = self.last

    def get(self, a, b):
        import torch
        a = max(0, a)
        return torch.stack([self.frames[i] for i in range(a, b)], dim=1).unsqueeze(0)     # 1 C T H W

    def drop_before(self, i):
        for k in [k for k in self.frames if k < i]:
            del self.frames[k]


def run(pipe, src, out, w, h, sparse_ratio, local_range, seed, device):
    import numpy as np
    import torch
    from diffsynth.pipelines.flashvsr_tiny_long import model_fn_wan_video
    st = Stream(src, w, h)
    th, tw = st.th, st.tw
    topk_ratio = sparse_ratio * 768 * 1280 / (th * tw)
    kv_ratio = 3.0
    dev = pipe.device
    lat_h, lat_w = th // 8, tw // 8

    def noise(a, b):
        # latent frames a..b-1 of the official noise tensor (1, 16, T, H/8, W/8), one seeded generator per latent frame
        parts = []
        for j in range(a, b):
            g = torch.Generator("cpu").manual_seed(seed * 1000003 + j)
            parts.append(torch.randn((1, 16, 1, lat_h, lat_w), generator=g, dtype=torch.float32))
        return torch.cat(parts, dim=2).to(dev, dtype=pipe.torch_dtype)

    if hasattr(pipe.dit, "LQ_proj_in"):
        pipe.dit.LQ_proj_in.clear_cache()
    pipe.TCDecoder.clean_mem()
    pre_cache_k = [None] * len(pipe.dit.blocks)
    pre_cache_v = [None] * len(pipe.dit.blocks)
    lq_pre = 0
    written = 0
    k = 0
    t0 = time.time()
    with torch.no_grad():
        while True:
            need = 25 if k == 0 else k * 8 + 25
            st.fill(need)
            total = st.count if st.eof else None
            if st.count == 0:
                break
            if total is not None and lq_pre >= total:
                break
            if k == 0:
                LQ_latents = None
                for inner in range(7):
                    cur = pipe.denoising_model().LQ_proj_in.stream_forward(st.get(max(0, inner * 4 - 3), (inner + 1) * 4 - 3).to(dev))
                    if cur is None:
                        continue
                    if LQ_latents is None:
                        LQ_latents = cur
                    else:
                        for li in range(len(LQ_latents)):
                            LQ_latents[li] = torch.cat([LQ_latents[li], cur[li]], dim=1)
                lq_cur = 6 * 4 - 3
                cur_latents = noise(0, 6)
            else:
                LQ_latents = None
                for inner in range(2):
                    cur = pipe.denoising_model().LQ_proj_in.stream_forward(
                        st.get(k * 8 + 17 + inner * 4, k * 8 + 21 + inner * 4).to(dev))
                    if cur is None:
                        continue
                    if LQ_latents is None:
                        LQ_latents = cur
                    else:
                        for li in range(len(LQ_latents)):
                            LQ_latents[li] = torch.cat([LQ_latents[li], cur[li]], dim=1)
                lq_cur = k * 8 + 21
                cur_latents = noise(4 + k * 2, 6 + k * 2)

            noise_pred, pre_cache_k, pre_cache_v = model_fn_wan_video(
                pipe.dit, x=cur_latents, timestep=pipe.timestep, context=None, tea_cache=None,
                use_unified_sequence_parallel=False, LQ_latents=LQ_latents, is_full_block=False, is_stream=True,
                pre_cache_k=pre_cache_k, pre_cache_v=pre_cache_v, topk_ratio=topk_ratio, kv_ratio=kv_ratio,
                cur_process_idx=k, t_mod=pipe.t_mod, t=pipe.t, local_range=local_range)
            cur_latents = cur_latents - noise_pred
            cond = st.get(lq_pre, lq_cur).to(dev)
            frames = pipe.TCDecoder.decode_video(cur_latents.transpose(1, 2), parallel=False, show_progress_bar=False,
                                                 cond=cond).transpose(1, 2).mul_(2).sub_(1)
            try:
                frames = pipe.ColorCorrector(frames.to(device=dev), cond, clip_range=(-1, 1), chunk_size=None, method="adain")
            except Exception:
                pass
            # frames: (1, 3, T, th, tw) in [-1, 1] -> exactly 4W x 4H, only the real frames
            stop = lq_cur if total is None else min(lq_cur, total)
            n_out = max(0, stop - lq_pre)
            if n_out:
                f = frames[0, :, :n_out, :st.oh, :st.ow].float().add_(1.0).mul_(127.5).clamp_(0, 255).round_()
                f = f.to(torch.uint8).permute(1, 2, 3, 0).contiguous().cpu().numpy()
                for i in range(n_out):
                    out.write(f[i].tobytes())
                out.flush()
                written += n_out
            say("frame %d (%.2f s per frame)" % (written, (time.time() - t0) / max(1, written)))
            lq_pre = lq_cur
            st.drop_before(lq_cur)
            k += 1
            if total is not None and lq_pre >= total:
                break
    say("done: %d frame(s) in %.0f s" % (written, time.time() - t0))
    return written


def main():
    ap = argparse.ArgumentParser(add_help=False)
    ap.add_argument("-w", type=int, default=0)
    ap.add_argument("-h", type=int, default=0)
    ap.add_argument("-root", default=os.path.dirname(os.path.abspath(__file__)))
    ap.add_argument("-device", default="cuda")
    ap.add_argument("-sparse", type=float, default=2.0)     # official recommendation: 1.5 (faster) or 2.0 (more stable)
    ap.add_argument("-local", type=int, default=11)         # official recommendation: 9 (sharper) or 11 (more stable)
    ap.add_argument("-seed", type=int, default=0)
    ap.add_argument("-probe", action="store_true")
    a = ap.parse_args()
    # stdout carries the frames only: every print() of the libraries (diffsynth prints a banner) goes to stderr
    frames_out = sys.stdout.buffer
    real_stdout = sys.stdout
    sys.stdout = sys.stderr
    import torch
    if a.device.startswith("cuda") and not torch.cuda.is_available():
        raise RuntimeError("no NVIDIA GPU with CUDA was found: FlashVSR needs an NVIDIA GPU")
    pipe = load(a.root, a.device)
    if a.probe:
        import io
        import numpy as np
        w, h = 64, 48
        yy, xx = np.mgrid[0:h, 0:w]
        img = np.stack([xx * 4, yy * 5, (xx + yy) * 2], -1).clip(0, 255).astype(np.uint8).tobytes()
        buf = io.BytesIO()
        t = time.time()
        n = run(pipe, io.BytesIO(img * 3), buf, w, h, a.sparse, a.local, a.seed, a.device)
        ok = n == 3 and len(buf.getvalue()) == 3 * (4 * w) * (4 * h) * 3
        real_stdout.write(("FORGE_FLASHVSR_OK" if ok else "FORGE_FLASHVSR_BAD") + " %dx%d -> %dx%d, %d frames in %.1f s\n" % (w, h, 4 * w, 4 * h, n, time.time() - t))
        real_stdout.flush()
        return 0 if ok else 3
    if a.w < 8 or a.h < 8:
        raise RuntimeError("-w and -h are required")
    say("x4 %dx%d -> %dx%d" % (a.w, a.h, 4 * a.w, 4 * a.h))
    run(pipe, sys.stdin.buffer, frames_out, a.w, a.h, a.sparse, a.local, a.seed, a.device)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except BrokenPipeError:
        sys.exit(0)
    except Exception as e:
        import traceback
        traceback.print_exc()
        msg = str(e)
        if "out of memory" in msg.lower():
            msg = "the graphics card ran out of video memory: choose a smaller size (" + msg.splitlines()[0] + ")"
        say("ERROR " + msg)
        sys.exit(2)
