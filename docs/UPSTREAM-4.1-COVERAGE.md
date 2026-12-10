# Forge Lite 4.1 — source coverage reconciliation

2026-12-10. Historical baseline audit: 44e267af2a8f05d947540d86d8376f38a0c68480. P01–P06 closure status reconciled at ee26713b699e85e9d2c4dce6a889c0e616dd2dd0; only the active MIGRATION checklist controls remaining work.

Evidence: [pinned source audit](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48313657778/job/148337165088) verified all 73 C# hashes. Retrieved log contains 73 MODULE, 895 ENTRY, 980 SOURCE and 619 INTEGRATION lines. Compared current Git tree, archived CI records and targeted current source. This is a 73/73 file inventory and preliminary mapping, not exhaustive method-by-method parity. No functional completion percentage is justified.

## Concrete gaps and review candidates

| ID | Upstream evidence | Current status / requirement |
|---|---|---|
| G1 | MainFormTools.cs:97–144, Smart Crop checkbox and per-file worker filter | P02 closed: per-source Smart Crop integrated, reusing existing detector. |
| G2 | MainFormTools.cs:104,121,145–153, Smart Dedup checkbox and mpdecimate/VFR worker | P02 closed: per-source VFR Smart Dedup retains original timestamps and audio sync. [CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48462267303). |
| G3 | QualityCheck.cs:48–50,55,68,117, output/reference VMAF, PSNR, SSIM | P03 closed: optional post-encode reference metrics, default OFF, explicit unavailable/incompatible routes; successful output retained. [CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48463243400). |
| G4 | Integrations.cs:87,94,108,118,163,203 (MediaInfo, OIIO, RAW, MKVToolNix, ExifTool, VapourSynth) | P07 closed: all six local Toolbox entries, original options and helper scripts, optional local dependencies only; [pinned source](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48471401596), [live Windows smoke](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48472205576). |
| G5 | QuickConvert.cs and batches 117–118 | P11 closed: exact mastering families, codec-specific sizes and streaming PNG writer ported; physical GPU/large-size validation in P14. |

## 2026-12-10 — second reconciliation pass

Reviewed runtime HEAD unchanged since 119. Actual Git tree comparison at 5ea0e1e057273fd8feb50b1e3d6af7f9e8463ec5: Lite v2.3.5 has 29 src C# files; current has 95; 22 original files have identical Git blob SHA, seven changed (Compression, Engine, Formats, MainForm, Preview, Program, Rtx), zero removed. This proves file retention, not behavioral parity. All 16 push workflows on implementation 1f252988f29a352d5b643e73d7c525f31cab72a0 were independently queried and confirmed completed/success. It is not the full owner acceptance matrix.

Found newer [pinned feature audit](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48447265730/job/148814090154), source 2c1bed7799838996c7943bddbe801f7c0cb90bed, with 296 LOCAL_AUDIT, 121 LITE_AUDIT, 366 QUICK_AUDIT lines. Use this instead of the older audit for detailed Toolbox/QuickConvert entries; compare against current source, not its older Lite snapshot.

### Toolbox registration reconciliation (upstream ToolboxForm.cs)

| Upstream tool number / entry | Current evidence and remaining gap |
|---|---|
| 1, lines 340–349 | P01 closed: measured crop handoff to existing main conversion filters. [CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48458322192). |
| 2, 351–381 | P04 closed: scene CSV/EDL plus timecoded JPEG scene contact sheet (upstream first 100 scenes). |
| 3, 383–392 | P04 closed: keyframe stream-copy and H.264 segment routes added; existing frame-exact FFV1 retained. [CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48464397059). |
| 4–5, 394–409 | Existing silence editing and duplicate removal verified (111–113); P02 closed main-queue Smart Dedup. Do not treat this historical row as an open implementation task. |
| 6–11, 434–475 | P05 pinned source audit: #7 blurred background is an independent FFmpeg graph, ported. #6, #8–11 excluded: even the classical Haar/CSRT branches require upstream `VisionAi.Missing`, `AiDenoise.Python`, `AiExtras.Vision` and `forge_vision.py` in the AI runtime. No new standalone OpenCV runtime or algorithm rewrite. [Exact source evidence](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48465161893). |
| 12, 476 | P05 visual chroma key port reuses existing EditorBase/FrameView and FFmpeg key/despill filters; preview, alpha/opaque export and safe key-only main filter handoff. |
| 13–14, 477–490 | Depth Anything and depth-driven 2D→3D excluded. |
| 15–20, 506–568 | P06: existing VR, 11 stereo modes, GIF/WebP/APNG, stickers, JPEG/PNG sheets, representative thumbnails retained; upstream `thumbnail` contains no distinct black/blur detector. Added missing SBS row-interleaved layout and VR/stereo filter handoff. [Pinned preset list](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48466633038). |
| 21–23, 575–589 | P06: smart chapter text-only option, MP4/MOV chapter and metadata verified copy, FFmetadata import/export, editable MKV text tags and MP4 supported text/track-name fields. Retain playback metadata and packet/timestamp verification, reject independent data tracks and unrepresentable metadata rather than silent loss. Picture ExifTool actions remain P07. [Exact upstream editor audit](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48466337824). |
| 24–29, 596–629 | P07: MediaInfo text/JSON; MKVToolNix identify/remux/extract/title; ExifTool report/copy operations; VapourSynth template/FFmpeg output; OIIO info/conversion and RAW development. Existing Toolbox controls and binary Y4M driver reused; in-place edit and script execution require confirmation. [CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48472205576) exercised all six, including synthetic DNG→PNG/EXR; full real-media format matrix and owner GUI acceptance remain P14. No new installer. |
| 30, 641–654 | P08 closed: six sequence formats, trim, first-frame numbering and original timestamp manifest; existing linear DPX10 and EXR float32 retained. New EXR half, DPX16, TIFF16 and PNG16 use existing tagged Rec.709 SDR admission. [CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48474459972). |
| 31, 655–666 | P08 closed: all four existing proxy codecs, optional zero-based burn-in, source timecode metadata and explicit confirmed atomic overwrite. Existing SDR admission retained. [CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48474459972). |
| 32–36, 673–740 | P10 closed: audio sync equivalent; aligned timeline now opens directly (retained copies required), #34–36 initial file and contextual help added, five-second-or-shorter audible preview uses existing renderer (actual pixels/audio compared). Pinned Multitrack.cs:98–193,639–680 audited; added exact delivery presets and queue handoff, underlying-layer transitions, visual keyframe combinations and incoming/outgoing audio fades, retaining prior xfade and FFV1 paths and SDR/CFR bounds. [Windows specialized CI passed](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48480979163) with all three CPU delivery codecs, cross-layer transitions, keyframes and sample-level audio fade verification (one PCM16 LSB rounding tolerance); [core](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48480736210), [transition](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48480735641) and [keyframe](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48480735681) regressions passed on identical application code. Physical NVENC acceptance P14. [CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48476955417). |
| 37, 741 | P09 closed: Add to conversion filters through IToolHost; persistent local lossless mask asset reuses verified native-plane raster, unique graph labels and strict internal handoff validation. Main lossless conversion matches standalone export sample-for-sample; neighboring filters verified. Source-coordinate SDR CFR and relative conversion-input frame range retained. [CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48475402347). |
| P, 748 | P10 GUI delta: Toolbox launch, local library save/open/list, clipboard JSON import/copy, Python template reset and cache manager shortcut added; preserve protected cache leases, no network downloads. Node registrations reviewed in P13. [CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48476955417). |
| 38, 749 | AI model comparison excluded; do not introduce AI engines. |
| 39–42, 750–753 | P10 reviewed equivalent benchmark, resume/state management, projects/autosave and cache; added missing #41/#42 Toolbox entry points reusing existing dialogs. Physical owner acceptance P14. |
| 43–46, 754–757 | Distributed/server/REST/CLI excluded. |
| 47–48, 758–759 | P10 closed #47/#48: existing local filter/preset, preset import/export/apply, Toolbox entries retained. Local tool plugin port `bac35a4a3856` supports ffmpeg/ffprobe or contained local EXE, parameterized arguments, explicit executable SHA256 and manifest trust stored outside plugin folders. ZIP stays data-only; reviewed EXE folders are installed manually; no online catalog/CLI. [Actual Windows tool execution and trust regression passed](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48479864340); 12/12 linked push regressions passed. [Pinned source](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48476435597). |
| 49–50, 761–771 | P10 reviewed equivalent measured report (#51), complete inventory (#49), and broadcast screening (#50), HTML/JSON, explicit not-assessed metrics. Retain existing identifiers, no formal compliance claim. |

### QuickConvert delta (G5)

P11 closed at `158e4adbe9bc`: [pinned source audit](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48483756180), [exact GPU family audit](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48484775887), final [QuickConvert/watch CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48485250322) and [HEIC CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48485250230) passed. Manual mastering chooser adds 19 video/6 image presets, codec-specific size tiers, conventional scalers, fitted/padded geometry, PNG16 and PNG/JPEG sequences; original watch rules and profiles unchanged. Nine upstream GPU-only families use the imported shared selector with no CPU fallback. Actual CI encoded SVT-AV1 10-bit, lossless HEVC 422/444, HuffYUV, MagicYUV, DNxHR HQX/444, H.263 QCIF, 720p HEVC, DNxHD 1080, VVC QP0, PNG16 alpha and image sequences; unavailable H.264 10-bit GPU explicitly refused. Source fixture corrected to tagged Rec.709; existing source/format guardrails retained. Upstream Huge32K row-streaming PNG writer verified on a small fixture only; physical GPU, actual large/32K output and Explorer appearance remain P14 acceptance. No new AI or watch configuration. P12 must reuse the shared GPU selector, not port it again.

### Still open before resuming

Exact source-level deltas of inherited modules, remaining Pipeline node/UI registrations, local integrations, and classification of mixed/ambiguous modules. The new audit is evidence only; no new feature batch, no runtime changes, no release. Do not claim a functional completion percentage.

## All 73 upstream modules

E = evidenced equivalent exists for some routes; B = baseline counterpart; G = concrete gap; R = more source review needed; X = excluded new function category, not deletion of existing Lite code. E/B do not imply parity. Mixed modules need feature-level review.

| Upstream file | State | Current mapping / review |
|---|---|---|
| AboutForm.cs | R | Program/MainForm/Controls/Design216/DarkControls; review local UI delta |
| AiDenoise.cs | R | Preserve baseline; audit conventional deltas; no new AI/network |
| AiExtras.cs | X | New AI/network excluded; inspect mixed conventional features |
| Ape.cs | R | Inspect algorithms and dependencies before scope classification |
| AppInfo.cs | R | Program/MainForm/Controls/Design216/DarkControls; review local UI delta |
| AudioLab.cs | E | AudioLab/AudioLabProduction/WpeAudio; 6,17,22,26–27 |
| AudioLabForm.cs | E | AudioLab/AudioLabProduction/WpeAudio; 6,17,22,26–27 |
| AudioTracks.cs | B | Existing counterparts; compare actual baseline-to-upstream deltas |
| AutoPilot.cs | E | AutoPilot; 7,32–34 |
| AviSynth.cs | E | LocalAviSynth/PipelineExec/main queue; 103,108 |
| Catalog.cs | B | Existing counterparts; compare actual baseline-to-upstream deltas |
| ColorStudio.cs | E | ColorStudio/ColorProduction; 3,16,23,28–31,104,106,109; five scopes in ColorStudioForm.cs:277–280,426 |
| ColorStudioForm.cs | E | ColorStudio/ColorProduction; 3,16,23,28–31,104,106,109; five scopes in ColorStudioForm.cs:277–280,426 |
| Compression.cs | B | Existing counterparts; compare actual baseline-to-upstream deltas |
| Controls.cs | R | Program/MainForm/Controls/Design216/DarkControls; review local UI delta |
| CustomAi.cs | R | Preserve baseline; audit conventional deltas; no new AI/network |
| DemucsRemix.cs | X | New AI/network excluded; inspect mixed conventional features |
| Denoise.cs | B | Existing counterparts; compare actual baseline-to-upstream deltas |
| Design216.cs | R | Program/MainForm/Controls/Design216/DarkControls; review local UI delta |
| Design41.cs | R | Program/MainForm/Controls/Design216/DarkControls; review local UI delta |
| DiscRip.cs | B | Existing counterparts; compare actual baseline-to-upstream deltas |
| Dsd.cs | B | Existing counterparts; compare actual baseline-to-upstream deltas |
| EditorForms.cs | E | MetadataEditors/MaskEditorForm/Multitrack*/EditorBase; 11,39,43–50,116 |
| Engine.cs | G | G1–G3 closed (P02–P03); remaining GUI review P12 |
| Filters.cs | R | Existing modules/Engine/PipelineExec; 80–92 do not prove main-route parity |
| ForgeServer.cs | X | New AI/network excluded; inspect mixed conventional features |
| ForgeToolkit.cs | E | Toolkit*/SmartEditing/CropTools/DuplicateFrames/metadata; 10–14,39–50,111–113,116,119; G4 |
| Formats.cs | R | Existing modules/Engine/PipelineExec; 80–92 do not prove main-route parity |
| GpuEncoders.cs | E | P11 direct shared selector port; P12 reuse for remaining main GUI integration only |
| Hdr.cs | B | Existing counterparts; compare actual baseline-to-upstream deltas |
| HdrTools.cs | E | HdrTools/LosslessTools/VerifiedMkv; 1,35–39,99,110,116 |
| Heif.cs | E | LocalHeif/LocalHardwareMonitor; 101–102 |
| Huge32K.cs | E | P11 pinned row-streaming PNG writer; small fixture passed, full-size acceptance P14 |
| HwMonitor.cs | E | LocalHeif/LocalHardwareMonitor; 101–102 |
| Installers.cs | R | Preserve baseline; audit conventional deltas; no new AI/network |
| Integrations.cs | E | P07 closed; local helper actions and standalone VapourSynth |
| Kandinsky.cs | X | New AI/network excluded; inspect mixed conventional features |
| LosslessTools.cs | E | HdrTools/LosslessTools/VerifiedMkv; 1,35–39,99,110,116 |
| Loudness.cs | E | Loudness/LoudnessProduction; 18 |
| Ltx.cs | X | New AI/network excluded; inspect mixed conventional features |
| MainForm.cs | G | G1–G3 closed (P02–P03); remaining GUI review P12 |
| MainFormTools.cs | G | G1–G3 closed (P02–P03); remaining GUI review P12 |
| ModelManager.cs | X | New AI/network excluded; inspect mixed conventional features |
| Multitrack.cs | E | MetadataEditors/MaskEditorForm/Multitrack*/EditorBase; 11,39,43–50,116 |
| NodeEditor.cs | E | PipelineModel/PipelineExec/PipelineStudio/LocalPipelineScript; 8–9,19–21,77–93,95,97,103,105–109,119 |
| OptiPulsar.cs | R | Inspect algorithms and dependencies before scope classification |
| Optix.cs | R | Inspect algorithms and dependencies before scope classification |
| PipelineEngine.cs | E | PipelineModel/PipelineExec/PipelineStudio/LocalPipelineScript; 8–9,19–21,77–93,95,97,103,105–109,119 |
| PipelineStudio.cs | E | PipelineModel/PipelineExec/PipelineStudio/LocalPipelineScript; 8–9,19–21,77–93,95,97,103,105–109,119 |
| Preview.cs | R | Preview/Program/TimelinePreview/LocalQuickShell; audit new local behavior |
| Program.cs | R | Preview/Program/TimelinePreview/LocalQuickShell; audit new local behavior |
| ProTools.cs | E | Benchmark/resume/cache/recovery/presets/plugins/timeline; 51–76,93,95 |
| Qtgmc.cs | B | Existing counterparts; compare actual baseline-to-upstream deltas |
| QualityCheck.cs | G | G3 closed (P03); QualityCheck integrated |
| QuickConvert.cs | E | LocalWatchFolders/LocalQuickShell; 94–96,98,114–115,117–118; P11 mastering chooser |
| RazorNext.cs | R | Preserve baseline; audit conventional deltas; no new AI/network |
| Restoration.cs | E | Restoration/RestorationProduction; 2,5,15,24–25 |
| RestorationStudioForm.cs | E | Restoration/RestorationProduction; 2,5,15,24–25 |
| RipForm.cs | B | Existing counterparts; compare actual baseline-to-upstream deltas |
| Routing.cs | E | Routing/Subtitles/AudioTracks; 1 |
| Rtx.cs | R | Preserve baseline; audit conventional deltas; no new AI/network |
| Scaling.cs | B | Existing counterparts; compare actual baseline-to-upstream deltas |
| Scopes.cs | E | ColorStudio/ColorProduction; 3,16,23,28–31,104,106,109; five scopes in ColorStudioForm.cs:277–280,426 |
| SearchBox.cs | R | Program/MainForm/Controls/Design216/DarkControls; review local UI delta |
| SeedVR2.cs | R | Preserve baseline; audit conventional deltas; no new AI/network |
| Spatial.cs | B | Existing counterparts; compare actual baseline-to-upstream deltas |
| Subtitles.cs | E | Routing/Subtitles/AudioTracks; 1 |
| Timeline.cs | E | Benchmark/resume/cache/recovery/presets/plugins/timeline; 51–76,93,95 |
| ToolboxForm.cs | E | Toolkit*/SmartEditing/CropTools/DuplicateFrames/metadata; 10–14,39–50,111–113,116,119; G4 |
| VeFx.cs | R | Inspect algorithms and dependencies before scope classification |
| VisionAi.cs | X | New AI/network excluded; inspect mixed conventional features |
| VisionNext.cs | R | Preserve baseline; audit conventional deltas; no new AI/network |
| WatchFolders.cs | E | LocalWatchFolders/LocalQuickShell; 94–96,98,114–115,117–118 |

## Three-way audit result (2026-12-10)

[Run 48455527718](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48455527718), job 148842493718, audit commit 5e1fe3fa9d251510dd6fa8fee0abc18a12d35d81: completed/success. All seven substantive steps passed. Artifact [forge41-reconciliation-evidence](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48455527718/artifacts/16357314892), expires 2026-12-24. Log RECONCILE contains 73 rows (normalized text hashes).

| Relation to original Lite / current branch | Count |
|---|---:|
| Upstream equals baseline; current equals upstream | 7 |
| Upstream equals baseline; current diverged | 1 |
| Upstream changed; current equals baseline | 11 |
| Upstream changed; current diverged | 6 |
| No same-name baseline; current same-name file diverges from upstream | 14 |
| No same-name baseline or current file | 34 |

The 11 inherited files with unapplied upstream text changes are AiDenoise, AudioTracks, Controls, Design216, DiscRip, Filters, Qtgmc, RazorNext, RipForm, SeedVR2, VisionNext. Review actual deltas, separating conventional behavior from excluded AI features and intentional Lite UI differences. Six changed inherited files with independently modified current implementations: Engine, Formats, MainForm, Preview, Program, Rtx. Compression diverges locally even though upstream matches baseline. Neither a changed hash nor an absent same-name file proves a missing feature. The 34 absent same-name files include excluded modules and split/renamed implementations.

Artifact publication and log inventory verified; individual diff contents not yet reviewed in full. Review gate remains open; no runtime implementation or batch 120.

## P12 closure

Pinned source audits [main/inherited](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48486924219), [remaining engine](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48489989372) and [final GUI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48494372035). Closed at `1314f275e785`: disc paths, Ctrl+F, queue report/reorder/locked settings, conventional formats, preview scopes/FPS, metadata/timecode/text subtitle burn, MLP/MKA cover and local APE verified in prior CI. APE [official MAC.exe CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48491809683). Final queue pause/resume/cancel, typed file additions, target codec/size and result size, resume FPS, multitrack queue entry, shared filter-chain node view, still image preview and local About dialog. Reuse existing Timeline production-frame test rather than duplicate it. [First GUI closure CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48494270247) + 22 related workflows; [final GUI CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48494851078) + 9 related workflows all successful. Retain prior explicit route constraints (per-file locks and external subtitle session-only; unsupported trim/multi-stage burn combinations rejected; timeline test curated routes). No upstream redesign, new installers/network or AI. About uses actual local licence files; security document button disabled when absent. Physical visual/GPU acceptance remains P14.

## P13 progress

[Pinned 12-module audit](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48498488196): all conventional Pipeline node types registered; SeedVR2, AI denoise, custom AI, RIFE, vision excluded. Audio Lab conventional features, nine HDR operations, local Python/VapourSynth/AviSynth routes and existing Color Studio functionality covered by prior CI. At `45d3d1c228e9` and `72e55983c8d9`, connect MaxCLL/MaxFALL to existing x265 HDR route; remove conflicting original light metadata before encoding and retain original mastering display. Verified actual PQ 10-bit software HEVC MKV, 850/320 light values, frame count and invalid-route refusal in [HDR CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48499583554). Measurement is sampled; HLG measurement only. At `f59616b15ba1`, enable conventional Repair, Dust, ChromaAb and Color in production and fix padded temporal filter tail; [main CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48499583662) verifies frame count and audio hash. Correct stale AutoPilot refusal assertions with actual temporal export, [native diagnostics](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48499877046) and [source-bound production](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48499877061) both pass. Restrict temporal restoration to verified progressive original-rate full-source routes. At `c2a3ca3db33`, [Pipeline regression](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48499948028) verifies actual progressive full-source VHS preset; all 8 workflows for this HEAD passed. Earlier stale professional-format fixture counts corrected to select original verified profiles; no new format routes claimed.

## P13 implementation closure

[Exact pinned AutoPilot recommendation](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48502101282): SD ≤600 lines → 1920×1080; ≤1100 lines → 3840×2160; installed QTGMC double rate. Source-bound opt-in FSR and QTGMC retain recovery identity and isolate other queue entries; apply-and-convert starts only the reviewed source. [AutoPilot production](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48503063916), [field order](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48502867285). Actual local QTGMC bob then repair/encode, 100 frames at 50 fps and audio sample identity passed [final CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48503202897) after reusing existing BOM-free Y4M pipe in `1f5e467897f0`. [Main film and Super8 two-pass stabilization](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48501853410) passes matching cleanup prefix, Rec.709 output, frame count and audio hash. [OCIO](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48501707728) passes local self-contained config enumeration and 65³ LUT bake; external FileTransform resources rejected, preview/LUT export only for arbitrary external configs, session-only; retain existing pinned production signal gate. [Pipeline Vulkan](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48501996376) reuses Scaling.Filter/device setup; FSR3 reuses exact timeline interpolation; CI validates planning and explicit no-device failure/cleanup (Vulkan runtime unavailable on runner), not physical GPU output. All 8 related workflows green. Final main change `ed006da1e910` 10/10 green, field-order follow-up and final QTGMC/local scripts green. Known limits for owner review: main multi-pass film route only, Pipeline multi-pass presets still refused; arbitrary external OCIO production/resource-linked configs not admitted; existing format/signal/timing gates retained. No claim of unrestricted upstream route equivalence.

## Review gate

P01–P13 named implementation stages closed with documented route constraints. P14: consolidated Windows regression, portable package and concentrated owner acceptance, including physical GPU, 32K, Explorer appearance and acceptance of the explicit remaining route restrictions. No repeated P13 work unless a concrete acceptance defect is found; no merge/release without owner approval. The active control sheet is UPSTREAM-4.1-MIGRATION.md.
