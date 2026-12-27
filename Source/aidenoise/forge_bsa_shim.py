# FFmpeg Forge 4.3 - pure-PyTorch stand-in for block_sparse_attn.block_sparse_attn_func (mit-han-lab/Block-Sparse-Attention),
# as called by FlashVSR (OpenImagingLab/FlashVSR, Apache-2.0): block-sparse attention with 128x128 blocks, one boolean
# block mask per head (base_blockmask: batch x heads x ceil(Sq/128) x ceil(Sk/128)), no dropout, not causal.
# The CUDA extension has to be compiled (no official Windows build); this computes the same thing with PyTorch matmuls:
# for every query block only the key blocks of its mask row are gathered, so the result is the block-sparse attention
# of FlashVSR's Locality-Constrained Sparse Attention (LCSA), not a dense fallback. Slower than the CUDA kernel, same output.
# Installed as the module "block_sparse_attn" (block_sparse_attn/__init__.py) in the FlashVSR environment.
import math
import torch

BLOCK = 128
_BUDGET = int(float(__import__("os").environ.get("FORGE_BSA_BUDGET_MB", "768")) * 2 ** 20)   # bytes per chunk of scores


def block_sparse_attn_func(q, k, v, cu_seqlens_q, cu_seqlens_k, head_mask_type, streaming_info, base_blockmask,
                           max_seqlen_q_, max_seqlen_k_, p_dropout=0.0, deterministic=False, softmax_scale=None,
                           is_causal=False, exact_streaming=False, return_attn_probs=False):
    """q: (Sq, H, D), k / v: (Sk, H, D) for one sequence (cu_seqlens = [0, S]); returns (Sq, H, D)."""
    if is_causal or exact_streaming or return_attn_probs:
        raise NotImplementedError("forge_bsa_shim: only the non-causal block-sparse mode used by FlashVSR")
    if cu_seqlens_q is not None and cu_seqlens_q.numel() != 2:
        raise NotImplementedError("forge_bsa_shim: one sequence per call (batch 1)")
    Sq, H, D = q.shape
    Sk = k.shape[0]
    scale = softmax_scale if softmax_scale is not None else 1.0 / math.sqrt(D)
    nq, nk = (Sq + BLOCK - 1) // BLOCK, (Sk + BLOCK - 1) // BLOCK
    mask = base_blockmask[0] if base_blockmask.dim() == 4 else base_blockmask      # (H, >=nq, >=nk)
    mask = mask[:, :nq, :nk].to(torch.bool)

    def pad(x, n):
        extra = n * BLOCK - x.shape[0]
        return torch.cat([x, x.new_zeros((extra,) + x.shape[1:])], 0) if extra else x

    # (H, nblocks, 128, D)
    qb = pad(q, nq).view(nq, BLOCK, H, D).permute(2, 0, 1, 3)
    kb = pad(k, nk).view(nk, BLOCK, H, D).permute(2, 0, 1, 3)
    vb = pad(v, nk).view(nk, BLOCK, H, D).permute(2, 0, 1, 3)
    key_valid = torch.zeros(nk * BLOCK, dtype=torch.bool, device=q.device)
    key_valid[:Sk] = True
    key_valid = key_valid.view(nk, BLOCK)

    counts = mask.sum(-1)                                            # (H, nq) key blocks per query block
    kmax = max(1, int(counts.max().item()))
    # indices of the selected key blocks first (stable), padded with block 0 (masked out below)
    order = torch.sort(mask.to(torch.int8), dim=-1, descending=True, stable=True).indices[..., :kmax]   # (H, nq, kmax)
    sel_ok = torch.arange(kmax, device=q.device).view(1, 1, kmax) < counts.unsqueeze(-1)              # (H, nq, kmax)

    out = torch.zeros((H, nq, BLOCK, D), dtype=q.dtype, device=q.device)
    per_qblock = H * BLOCK * kmax * BLOCK * 4 * 3                    # scores (fp32) + gathered K and V
    step = max(1, min(nq, _BUDGET // max(1, per_qblock)))
    hidx = torch.arange(H, device=q.device).view(H, 1, 1)
    for s in range(0, nq, step):
        e = min(nq, s + step)
        idx = order[:, s:e]                                          # (H, c, kmax)
        kg = kb[hidx, idx]                                           # (H, c, kmax, 128, D)
        vg = vb[hidx, idx]
        c = e - s
        kg = kg.reshape(H, c, kmax * BLOCK, D)
        vg = vg.reshape(H, c, kmax * BLOCK, D)
        scores = torch.matmul(qb[:, s:e].float(), kg.float().transpose(-1, -2)) * scale      # (H, c, 128, kmax*128)
        allowed = (sel_ok[:, s:e].unsqueeze(-1) & key_valid[idx]).reshape(H, c, 1, kmax * BLOCK)
        scores = scores.masked_fill(~allowed, float("-inf"))
        empty = ~allowed.any(-1, keepdim=True)                       # query blocks with no key block: output 0
        scores = scores.masked_fill(empty, 0.0)
        p = torch.softmax(scores, dim=-1).masked_fill(empty, 0.0)
        out[:, s:e] = torch.matmul(p.to(vg.dtype), vg)
        del kg, vg, scores, p
    return out.permute(1, 2, 0, 3).reshape(nq * BLOCK, H, D)[:Sq]
