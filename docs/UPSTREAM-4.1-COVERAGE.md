# Forge Lite 4.1 — source coverage reconciliation

2026-12-10. Reviewed HEAD 44e267af2a8f05d947540d86d8376f38a0c68480. Runtime unchanged since batch 119. Functional development remains frozen.

Evidence: [pinned source audit](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48313657778/job/148337165088) verified all 73 C# hashes. Retrieved log contains 73 MODULE, 895 ENTRY, 980 SOURCE and 619 INTEGRATION lines. Compared current Git tree, archived CI records and targeted current source. This is a 73/73 file inventory and preliminary mapping, not exhaustive method-by-method parity. No functional completion percentage is justified.

## Concrete gaps and review candidates

| ID | Upstream evidence | Current status / requirement |
|---|---|---|
| G1 | MainFormTools.cs:97–144, Smart Crop checkbox and per-file worker filter | MainForm/Engine lack SmartCrop hook; Toolbox/Pipeline already verified (119). Reuse CropTools for main per-file integration. |
| G2 | MainFormTools.cs:104,121,145–153, Smart Dedup checkbox and mpdecimate/VFR worker | MainForm/Engine lack SmartDedup hook; standalone tool verified (113). Main per-file VFR dedup and sound sync missing. |
| G3 | QualityCheck.cs:48–50,55,68,117, output/reference VMAF, PSNR, SSIM | No metric hook found in targeted current MainForm/Engine/ToolkitQc source. Existing technical QC is distinct. Owner 2026-12-10: post-encode quality check must be optional. Default OFF (conservative design choice); no extra decode/metric pass when OFF. When ON report supported comparable metrics, explicit unavailable/incompatible routes, no silent re-encode or removal of successful output. |
| G4 | Integrations.cs:87,94,108,118,163,203 (MediaInfo, OIIO, RAW, MKVToolNix, ExifTool, VapourSynth) | Audit actual equivalent functionality before opening implementation tasks. Named entries absent in targeted current files do not prove absence of functionality. Locally installed helpers only; no new network install workflow. |
| G5 | QuickConvert.cs and batches 117–118 | Compare exact remaining resolution/codec variants, not a blanket expansion. |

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
| Engine.cs | G | Main worker gaps G1–G3; other deltas open |
| Filters.cs | R | Existing modules/Engine/PipelineExec; 80–92 do not prove main-route parity |
| ForgeServer.cs | X | New AI/network excluded; inspect mixed conventional features |
| ForgeToolkit.cs | E | Toolkit*/SmartEditing/CropTools/DuplicateFrames/metadata; 10–14,39–50,111–113,116,119; G4 |
| Formats.cs | R | Existing modules/Engine/PipelineExec; 80–92 do not prove main-route parity |
| GpuEncoders.cs | R | Engine/Catalog/Formats/ForgeBenchmark; compare families/probe semantics |
| Hdr.cs | B | Existing counterparts; compare actual baseline-to-upstream deltas |
| HdrTools.cs | E | HdrTools/LosslessTools/VerifiedMkv; 1,35–39,99,110,116 |
| Heif.cs | E | LocalHeif/LocalHardwareMonitor; 101–102 |
| Huge32K.cs | R | Inspect algorithms and dependencies before scope classification |
| HwMonitor.cs | E | LocalHeif/LocalHardwareMonitor; 101–102 |
| Installers.cs | R | Preserve baseline; audit conventional deltas; no new AI/network |
| Integrations.cs | R | Local script and metadata routes; G4 |
| Kandinsky.cs | X | New AI/network excluded; inspect mixed conventional features |
| LosslessTools.cs | E | HdrTools/LosslessTools/VerifiedMkv; 1,35–39,99,110,116 |
| Loudness.cs | E | Loudness/LoudnessProduction; 18 |
| Ltx.cs | X | New AI/network excluded; inspect mixed conventional features |
| MainForm.cs | G | Main worker gaps G1–G3; other deltas open |
| MainFormTools.cs | G | Main worker gaps G1–G3; other deltas open |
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
| QualityCheck.cs | G | G3; no metric hook found in targeted main source |
| QuickConvert.cs | E | LocalWatchFolders/LocalQuickShell; 94–96,98,114–115,117–118 |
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

## Review gate

Next: exact local entry and behavior diff for R/B/E items, particularly Toolbox registrations, UI and main queue, then consolidate actionable gaps. Do not turn fixture admission limits into new features unless a named upstream requirement warrants it. No batch 120 until the remaining work inventory is reviewed. Keep owner hardware/UI acceptance separate. Document-only changes are not implementation batches. If context pressure, missing evidence, duplication, unexpected scope growth or repeated CI failures threaten correctness, explicitly warn owner and stop advancing batch numbers. Do not silently replay the queue. Automated tasks remain CI-only, no branch mutation.
