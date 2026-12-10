# Forge Lite 4.1 — active migration handoff

Branch: `test/upstream-4.1-lite`. Last verified: P01 / batch 120, source [61d7ab00845a](https://github.com/rampageX/FFmpeg-Forge-Desktop/commit/61d7ab00845ab42c0abf59d96585dd4a71627a33), all 15 push CI passed. [Crop CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48458322192). P01 added measured crop to the existing global conversion filters; no new algorithm. Active: P02 implementation submitted; Windows CI pending. Not yet closed.

Completed: P01. Remaining: P02–P14 (13 groups). Groups include review items, not necessarily new implementations.

## Remaining checklist

| ID | State | Upstream behavior / completion criterion |
|---|---|---|
| P02 | CI pending | Main Smart Crop + Smart Dedup (MainFormTools.cs:97–154); per-file options, default off, existing routes and VFR sound sync. |
| P03 | Open | QualityCheck.cs: optional post-encode VMAF/PSNR/SSIM, default off, no hidden retry. |
| P04 | Open | Toolbox #2–3 scene pictures and keyframe stream-copy split; reuse existing scene detection. |
| P05 | Review/port | Toolbox #6–12 conventional reframing/tracking only where independent of excluded AI; visual chroma key; no AI dependencies. |
| P06 | Review/port | Toolbox #15–23 specific missing stereo, sheet, thumbnail, MP4 chapter and metadata actions; keep existing equivalent tools. |
| P07 | Review/port | Toolbox #24–29 local MediaInfo/MKVToolNix/ExifTool/OIIO/RAW and standalone VapourSynth actions; existing local helpers, no new installers. |
| P08 | Open | Toolbox #30–31 missing upstream image sequence choices and proxy timecode; reuse current output paths. |
| P09 | Open | Toolbox #37 mask-to-main-filter handoff; reuse existing mask implementation. |
| P10 | Review/port | Toolbox P and #32–36,39–42,47–50: compare exact missing local editor/Pipeline/benchmark/recovery/plugin/preset/QC actions, close equivalent entries; no network/CLI/AI. |
| P11 | Review/port | QuickConvert codec/resolution chooser from pinned QuickConvert.cs; reuse existing format/engine support, no new AI. |
| P12 | Review/port | Remaining conventional upstream main GUI, inherited AudioTracks/DiscRip/Filters/Qtgmc/RipForm, formats/GPU selector and local UI deltas; preserve Lite look and existing AI-related files. Check actual missing behaviors once; no hash parity target. |
| P13 | Review/port | Restoration, AutoPilot, Color Studio, Audio Lab, HDR, local scripts and remaining Pipeline node registrations: verify named local upstream feature parity, use existing CI evidence, no invented processing routes. |
| P14 | Open | Consolidated Windows regression, portable packaging and final concentrated owner acceptance. No main merge or release without approval. |

## Working rules

Read [DEVELOPMENT.md](DEVELOPMENT.md) and live HEAD. Port only actual new upstream 4.1 non-AI local GUI behavior; prefer minimal adaptation/reuse. No new AI, CLI, network, OFX, Photoshop. Preserve existing Lite UI/features and old download/install entries. Fix obvious bugs only; optional enhancements are not release gates. No main merge/release before final concentrated owner acceptance. CI self-check; no scheduled development or per-batch confirmations. Warn and stop on scope creep, duplicate work or context loss.

**Handoff budget:** target <= 4 KiB UTF-8; remove completed rows, retain only completed IDs and last verified source/CI, next action and genuine blockers. No repeated detailed CI tables, code excerpts or historical status. Refer to Git commits/CI instead. Keep permanent rules in DEVELOPMENT.md, audit evidence in COVERAGE.md, previous 1–119 history in CI-HISTORY.md; read selectively. Update status on the same work cycle as implementation/CI. Do not count docs changes as batches. A running/queued CI is not acceptance.

## References (read only as needed)

- [Source coverage and pinned audit](UPSTREAM-4.1-COVERAGE.md); [CI history 1–119](UPSTREAM-4.1-CI-HISTORY.md).
- Pinned Lite base `4a585bd2c56bbb5115373767d30a829a03cd3fa0`; actual upstream 4.1 RAR, SHA256 `dd7056813e23f0037cd8fa86d055d33677eed1f866dfbf4af75cc485cfeeaadf`; 73-file manifest `0f62742454ef0989886f8abe1068958e3fd504cd2833e62143ac0d5888c2e24a`. [Three-way audit](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48455527718). Git tag is not authoritative. Full prior control sheet preserved at `61d7ab00845ab42c0abf59d96585dd4a71627a33`.
