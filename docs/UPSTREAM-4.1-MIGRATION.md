# Forge Lite 3.0.0 — 4.1 migration control sheet

Updated 2026-12-10. Reconciliation is sufficient to resume the bounded porting queue; final feature coverage is not certified. Active work: P01 Toolbox crop filter handoff, implementation submitted; CI pending.
117 retained batches (1–71, 74–119) have recorded passing Windows CI; 72–73 withdrawn. Batch 120 candidate P01 is active, not yet verified. Last verified implementation: 1f252988f29a352d5b643e73d7c525f31cab72a0. Last pre-reconciliation HEAD: 7e550df43b75daeb4834ce11c54e1116b2020ba7.

**Read this short control sheet first.** Detailed evidence: [CI history 1–119](UPSTREAM-4.1-CI-HISTORY.md). Historical outstanding-gate prose is superseded; preserved in Git at the pre-reconciliation HEAD. This sheet reconciles recorded evidence, not a fresh exhaustive upstream-source audit. Do not infer feature parity from a passing test or missing filename.

## Pinned baseline

- Lite base: `4a585bd2c56bbb5115373767d30a829a03cd3fa0` (v2.3.5).
- Owner-provided Source.zip SHA256: `8b3d4aa8329c7eba51f2f54477d1c4aafe481a0248586c326a1099c2b0663a1e`.
- 73 C# files, 34,017 lines. C# manifest SHA256 (ordinal filename order, UTF-8 lines filename + TAB + lowercase SHA256 of original file bytes + LF): `0f62742454ef0989886f8abe1068958e3fd504cd2833e62143ac0d5888c2e24a`.
- Official upstream portable 4.1 RAR SHA256 from release asset metadata: `dd7056813e23f0037cd8fa86d055d33677eed1f866dfbf4af75cc485cfeeaadf`.
- Git tag 4.1 does not contain the actual new studio modules. Do not merge that tag as the source of truth.

## Current functional inventory

Status: V = implemented and fixture-verified for the documented route; P = implemented but specific coverage/feature gaps remain; U = identified unimplemented integration; A = owner acceptance pending; X = excluded by owner. A is independent of V/P. Each listed batch refers to the archived CI evidence. No broad "pending Pipeline/HDR/cache" item is actionable.

| Area | Status / evidence | Remaining specific work or limit |
|---|---|---|
| Subtitle / lossless / channel routing | V 1 | Compare exact upstream entries and existing Lite equivalents; owner UI A |
| Restoration / AutoPilot | P 2,5,7,15,24–25,32–34 | Broader native-depth repair and temporal filters, stabilization combinations, queue/preview acceptance A; check existing equivalents |
| Color Studio / LUT / ACES | P 3,16,23,28–31,104,106,109 | Native 10-bit HSL and combined grading routes, other OCIO output signals/external configs, HDR metadata authoring; static PQ Hable already verified; A |
| Audio Lab / loudness | P 6,17–18,22,26–27 | Multichannel and explicit external-track combinations, WPE production/long audio, measured multitrack loudness; listening and queue A |
| HDR tools | P 4,35–38,99,110 | DV profile 7 and DV VFR/B-frame qualification, other containers/profiles; mixed HDR10+ SEI and VFR/B-frame already verified; real media A |
| Pipeline core / cache / scripts | P 8–9,19–21,70–71,77–79,93,95,97,103,108,119 | Persistent cross-process cache already verified; broaden admitted deterministic routes only where upstream requires; trusted local scripts/QTGMC already exist; Vulkan/physical GPU A |
| Pipeline formats / audio | P 80–85 | Professional and ordinary video/audio formats, per-output track selection, all-track copy/re-encode and surround already verified; CAF/ALAC/DSD and unsupported combinations require upstream comparison; A |
| Pipeline HDR / color | P 86–92,100,105–107,109 | Native 10-bit, static HDR10 FFV1/HEVC/AV1, native filters, SDR transforms and ACES/OCIO verified; dynamic HDR, remaining OCIO spaces and combinations not qualified; A |
| Toolbox chapters / tags / analysis | P 10–11,13–14,39,111–112,116 | Smart chapters, embedded subtitle titles, silence cut, MKV tag removal already verified; MP4/MOV chapter/tag writing, advanced metadata and ExifTool need source comparison; QC HDR/multitrack limits; A |
| Toolbox media output / VR | P 12,40–42 | Animation, proxy, stickers, DPX/EXR and VR/stereo already verified; remaining source formats/metadata and spherical playback authoring need comparison; A |
| Timeline / multicamera / masks | P 43–50 | Multitrack editor, keyframes/transitions, camera sync/program cuts and standalone masks verified; live preview, cross-track/effect combinations and main mask integration need comparison; A |
| Benchmark / resumable encoding | P 51–60 | CPU and software resume, static HDR x265, hardware command admission verified; physical GPU, wider audio/metadata paths and throughput A |
| Project / recovery / source timeline | P 61–69 | Core/studio/filter/dynamic codec state, per-source In/Out and interactive SDR preview verified; schema interchange, exact VFR indexing and crash/restore A; review upstream parity |
| Cache management | V 70–71,93,95 | Persistent cache and cross-launch hit verified; protected resource policy remains; broader producer inventory A |
| Local presets / plugins | P 74–76 | Local INI/ZIP/data-only plugin routes and main filter handoff verified; audit remaining upstream preset mappings and trusted external tool semantics; A |
| Watch folders / QuickConvert / Explorer | P 94–96,98,114–115,117–118 | Timer dispatch, rule editing, local shell registration and grouped menus verified; remaining resolution/codec variants need exact upstream inventory; physical Explorer A |
| Hardware monitor / HEIC | P 101–102 | Local status footer and 8-bit HEIC route verified; physical GPU accuracy, main image queue and broader HEIC input A |
| Duplicate-frame removal | P 113 | Toolbox compact/VFR modes verified; main filter integration U if required by pinned source |
| Full-frame black-bar crop | P 119 | Toolbox and Pipeline verified; main filter-list insertion U if required by pinned source; wider sources and visual A |
| AI, network, CLI, OFX, Photoshop | X | Do not implement; historical 72–73 withdrawn; grandfathered existing Lite entry points unchanged |

## Mandatory porting boundary (owner clarification, 2026-12-10)

Port existing upstream 4.1 non-AI local GUI features, not new product development. Prefer direct transplantation with minimal adaptations and existing Lite equivalents; fix only obvious demonstrable bugs or integration blockers. No new AI upgrades, CLI, network features, OFX or Photoshop. Preserve Lite UI and existing functionality. Scope expansion, algorithm redesign, extra formats or edge-case matrices beyond actual upstream behavior belong in a separate optional TODO, not the release gate. Freeze a finite, uniquely numbered feature checklist and completion criteria before restarting implementation. Close items on proportionate CI evidence and retain consolidated final owner acceptance, not per-feature manual tests. Proactively stop and report scope creep or lost context.

## Active bounded porting checklist

Audit: [source coverage](UPSTREAM-4.1-COVERAGE.md), [three-way CI 48455527718](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48455527718), last verified implementation 119 (16/16 push workflows success). Preserve existing Lite and excluded AI-related baseline files; unchanged or differently named source is not an implementation task. The broad inventory above is historical route evidence only, not a work queue.

The following fixed feature groups are the remaining review/porting boundary. Subitems may be marked equivalent or excluded on source evidence, not reopened for extra optimization. New items require a concrete pinned upstream entry and a documented correction to this inventory, not scope expansion.

| ID | State | Specific upstream behavior / completion criterion |
|---|---|---|
| P01 | Active / CI pending | Toolbox #1 add measured crop to main filters; one source, no export, review global filter; reuse existing measurement and host. |
| P02 | Open | Main Smart Crop + Smart Dedup (MainFormTools.cs:97–154); per-file options, default off, existing routes and VFR sound sync. |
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

No arbitrary batch target. Existing supported routes and prior regression evidence are not reopened unless a specific upstream omission or reproducible defect requires it. Optional enhancements remain outside the release gate. Remaining review groups do not block work on an independently established gap.

## Continuity / anti-loop protocol

- On every resumed chat, read this control sheet, DEVELOPMENT.md and live branch HEAD. Inspect only relevant archived batch rows and source files; never load the full history by default.
- One active task per feature; check latest implementation and CI before edits. Record exact gap, implementation commit, CI run and resulting status. Update this sheet in the same work cycle as the evidence; never count documentation changes as implementation batches.
- A failed or queued CI run is not a completed batch. Do not repeat a completed route; only extend it against a named upstream requirement or reproduce a real defect.
- Stop on context pressure with a compact handoff: branch, live HEAD, last verified batch, active commit/CI, next exact gap and blockers. Do not paste the full ledger into chat. Proactively warn the owner when context pressure, duplicated work, scope growth, missing evidence or repeated CI failures compromise confidence; stop batch advancement rather than interpreting continued user approval as evidence of success.
- Automated jobs may monitor CI and report changes only; do not let scheduled tasks implement features, mutate the branch, or repeatedly replay a work queue. Owner requested no per-batch confirmation; normal development remains interactive.
- Keep evidence and owner acceptance distinct. P01 implementation is not verified until CI succeeds; retain batch 119 as last accepted batch.

## Scope

Owner scope revision (2026-12-09): migrate all new non-AI **local-only** desktop functions. Network functionality is excluded, not merely disabled by default: no LAN Server, REST/control API (including loopback), distributed encoding, remote workers, discovery, remote queue/control, network sharing or other network-dependent application features. No new network-dependent download/update workflows, remote preset/plugin repositories or remote Pipeline nodes. Keep local presets/plugins, local watch folders and local GUI processing. No Forge CLI or headless mode. No OFX or Photoshop plugins; no new AI engines, model installers, AI runtime, model downloads or AI-only UI, settings or Pipeline nodes. Existing Lite online download/update and dependency installation entry points are explicitly grandfathered by the owner and must remain unchanged. The restriction applies to new network features; build/CI acquisition is unaffected.

- Restoration: retain conventional FFmpeg filters, presets, split preview, vidstab; remove AI face/colorization and RIFE paths.
- AutoPilot: retain statistical source analysis, conventional restoration, deinterlacing, scaling and encoding; remove AI recommendations and execution.
- Color Studio, HDR tools, scopes, ACES/OCIO: retain. Auto Color Match is conventional numerical colour matching, not model inference.
- Audio Lab: retain EQ, spectrum/phase/spectrogram, afftdn, declip/declick, vinyl and compression. WPE is statistical dereverberation (nara_wpe), not a neural model; isolate its optional dependency from the AI runtime if feasible. Exclude RNNoise, DeepFilterNet, AudioSR, CLAP, Demucs and AI upmix.
- Pipeline: retain conventional FFmpeg, restoration, colour, audio, QTGMC, VapourSynth, Python nodes, branching/cache/conditions. Python is not inherently AI; decouple optional ordinary Python integration. Remove AI node types, dispatch, templates and serialized AI settings.
- Toolbox: retain non-AI local tools, including scene/silence, metadata, chapters, formats, editors, compliance, benchmark, resumable encoding. Exclude LAN Server, REST API (even loopback), distributed encoding, all new network features and Forge CLI. Preserve strict local path and process invocation checks.
- Modern UI, timeline, routing, subtitles, professional formats, loudness, shell integration, non-AI bug fixes.

## Integration rules

Retain Lite controls, DVD/BD RIP layout, scaling, window placement, filmstrip, HDR and external FFmpeg behavior. Use actual release source, not upstream Git tag, as reference. No wholesale source replacement. Strict local path/argument validation, no silent fallback, LF text. Keep upstream reference outside canonical src/ and portable release. No VS Build Tools dependency, no merge main or release without owner approval.
