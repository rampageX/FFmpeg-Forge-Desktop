# Lite 3.1.0 — Encoding Lab

Based on Lite 3.0.0 with the selective upstream 4.2 Encoding Lab port and local research extensions.

- Standalone Encoding Lab in Compact navigation and Classic context menu. No automatic production tuning.
- Native SDR/HDR VMAF v1 with bundled pinned Netflix helper; HDR10/PQ and HLG (fixed 1000-nit PQ conversion for HLG), VFR presentation-frame validation, external source/output comparison and weakest-frame inspection.
- Local batch experiments: independent parameter locks, explicit candidate ranges, matrix counts, full traversal, budgeted Pareto neighbourhood search, optional local checkpoint/resume, HTML reports and texture/highlight proxies.
- NVENC capability probes, confirmed unsupported-route exclusion, conservative default deduplication, bounded budget replacement and first-error/tail diagnostics. No software fallback.
- Source bitrate baseline and reference self-score; quality/size recommendations do not promise savings.
- Existing Lite conversion and verified 2.3.0 helper baseline retained. FFmpeg/FFprobe/FFplay are not bundled. No new AI, CLI, network, OFX or Photoshop features.

Evidence: research code `cd25e269c2206d6436c7424b6e9e459951bc747b`, [Windows research CI 49705697197](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/49705697197) passed. Owner T600 H.264 NVENC full-matrix report: 30/30 completed, zero failures. Earlier T600 HEVC report exposed unsupported B-frame/Temporal AQ routes; new filtering has automated regression coverage, but repeat physical HEVC and RTX 4080 acceptance are not claimed. Smart search is a bounded heuristic, not a guarantee of a global optimum or measured superiority over exhaustive search. Some equivalent preset-dependent defaults remain separate candidates. HDR and detail metrics have model/signal limitations and visual review remains necessary. No FGS/dotOrcA defaults changed.
