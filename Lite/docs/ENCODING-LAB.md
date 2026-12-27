# Encoding Lab (4.2 selective port)

Source: official upstream 4.2 Windows x64 portable archive, SHA256 10a468469d31c0d304d8d4bcb9395f2ae4d0c2f2e46b112edca1bdfdac651ff8; Source/src/EncodingLab.cs, SmartEncode.cs and the conventional grain measurement from AutoPilot2.cs.

Local standalone lab only. Sample-based quality/size search, codec and speed comparison, rate-quality plots, per-sample/frame quality, grain estimate, weakest-frame heat maps and self-contained HTML. No automatic production encoder tuning, new AI/network/CLI/OFX/Photoshop or AutoPilot 2.0. The lab is intended as an auxiliary measurement tool for FilmGrain Studio (FGS) experiments; share the HTML report with the FGS maintainer when requested. Standard VMAF/SSIM are not proof of grain fidelity; synthesized grain requires visual evaluation. Native SDR/HDR VMAF v1, HDR10 and HLG are implemented in the research extension; interlaced sources remain excluded. See ENCODING-LAB-RESEARCH.md for model limitations and evidence. GPU test failures do not trigger software fallback. Size is an estimate, not a guarantee.


## Workspace and retained test clips
- All Encoding Lab sessions use a dedicated configurable workspace, defaulting to `%LOCALAPPDATA%\\FFmpegForge\\EncodingLab\\Temp`; it does not change production pipeline temp paths. The workspace can be selected from either Encoding Lab window and is shared by the standalone and batch Lab tools.
- Batch / parameter experiments provide **Keep encoded test clips** (off by default) and a separate retained-output folder, defaulting to the user's Videos folder under `FFmpeg Forge\\Encoding Lab Results`. Each experiment gets its own run folder, then source and parameter subfolders. The HTML report links directly to each preserved MKV. These are video-only test outputs containing the sampled windows, without audio or subtitles.
- Successful measurement clips are copied out before the per-session workspace is removed. If preservation fails, the session workspace is intentionally retained and its path/error is reported rather than silently deleting the only encoded copy.
