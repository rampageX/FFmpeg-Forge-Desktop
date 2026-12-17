# Development and upstream updates

Source of truth: src/ (Lite 3.1.0, based on Lite 3.0.0 and the selective upstream 4.2 Encoding Lab port). The upstream GitHub main branch was
older than its v2.3.0 RAR Source/, so never replace src/ with upstream
GitHub main without an explicit version review.

Windows build: build.bat → dist/FFmpegForge.exe.
Release build: pinned Netflix native VMAF helper in dist/tools/vmaf (see build-portable.yml), then scripts/Build-Portable.ps1 → dist/FFMpegForgeLite.v3.1.0.zip. The release workflow gates publication on UI smoke and Encoding Lab regressions.
UI regression: scripts/Test-Ui.ps1 runs on Windows with STA.

Upstream baseline: archive/upstream/v2.3.0/README.md contains the manifest for the original RAR, which is backed up in an owner-accessible draft Release attachment. The 209 MB binary is deliberately not part of Git history; verify SHA256 against the archive manifest.

To merge upstream changes:
1. Fetch the latest official upstream release archive.
2. Compare its Source/src/ against the maintained src/ in a scratch branch.
3. Merge features selectively; retain Lite's DarkControls/DarkNumeric and
   DVD RIP layout fixes.
4. Update assembly versions and release notes, then build and test.
5. Do not force push, delete old releases, or regenerate binaries in root.

A separate workflow fetches upstream main metadata for review without
automatically restoring obsolete files.

Lite 2.3.5 uses only the Graphite Aurora palette from the upstream 3.0.1 Git tag (691adc3dc921b9765a4839ba782bc16d10f4a0f0). The portable RAR source was not compared for this palette-only change. Processing and helper baselines remain unchanged.

## Owner-mandated local-only scope (2026-12-09)

- Do not implement or ship LAN Server, REST API (including loopback), distributed encoding, remote workers, discovery, remote control, network-dependent application workflows or remote plugin/preset services. Disabled by default is not sufficient: omit these features and their UI/settings/Pipeline entry points.
- Continue all remaining conventional local desktop features, local watch folders, local presets/plugins and local Pipeline processing. Exclude AI, OFX and Photoshop additions as before.
- Preserve existing Lite download/update and dependency installation entry points unchanged, per owner clarification. Do not add new network features or alter existing ones as part of this migration. Build-time and CI source/dependency acquisition is also unaffected.
- Keep local path validation, strict argument construction, LF source files and isolated Windows CI. No merge into main or release without owner approval.

- Owner clarification (2026-12-09): GUI-only product. Do not introduce a Forge CLI, console launcher, headless mode or CLI-specific build/package/tests. Existing GUI launch with file arguments and its invocation of FFmpeg/helper executables are retained. Stages 72–73 are withdrawn, not pending work.

## Migration completion and acceptance

Owner instruction: continue all outstanding local-only migration work without per-batch confirmation; batch IDs are audit references, not acceptance gates. Do not declare parity on the basis of compilation or a partial CI matrix. Preserve actual unsupported-route failures and distinguish physical GPU/visual owner acceptance from software fixture verification. Consolidate remaining source comparison, implementation and regression work before delivering one owner acceptance package. Existing release/merge restrictions remain.

## Migration continuity (2026-12-10)

The short UPSTREAM-4.1-MIGRATION.md control sheet is the active task source; UPSTREAM-4.1-CI-HISTORY.md is historical evidence, not a work queue. On resume inspect live HEAD, active CI and relevant source before selecting work. Do not reload the full history by default. Require a named upstream gap or reproducible defect before implementation; separate supported route limits from missing features and owner acceptance. Update current status and evidence together; documentation-only commits are not migration batches. No scheduled development or branch mutations; automation is CI monitoring only. Finish with consolidated Windows regression/package and owner acceptance, not an arbitrary batch target.

## Migration is porting, not product development (owner clarification, 2026-12-10)

- Freeze the finite inventory of new non-AI local GUI features in the pinned upstream 4.1 release before resuming implementation. Give each actual missing capability one stable identifier and one completion criterion. Preserve original Lite functionality and UI; exclude AI-related upgrades, CLI, new network features, OFX and Photoshop.
- Prefer direct transplantation and minimal adaptation of upstream code, reusing existing Lite implementations, UI controls and FFmpeg routes. Equivalent behavior is sufficient. Do not redesign algorithms, invent features, expand beyond upstream behavior, or turn porting into a new R&D project.
- Fix only obvious, demonstrable bugs or defects that block correct integration, safety or build/test completion; make the smallest necessary change. Record optional improvements separately in TODO, outside the migration completion gate. Do not reopen completed items merely to expand fixture matrices, formats, bit depths, or edge cases unless a concrete upstream requirement or reproducible integration defect warrants it.
- Close each checklist item once its actual upstream behavior is implemented and proportionately verified. Use module-level regression and final consolidated CI/packaging; do not require the owner to test each feature. Keep the original final concentrated owner acceptance model.
- Stop and explicitly report scope creep, repeated work, unclear parity boundaries, stale state or loss of context. No per-batch confirmations; do not continue mechanically just because the owner says continue. The completion criterion is the frozen feature inventory, not batch count or upstream source hash equality.

### LAB native VMAF benchmark and diagnostic export

The independent VMAF Benchmark accepts an SDR and/or explicitly tagged HDR10 PQ source. Select 1080p and/or 4K; default 10 seconds from the middle of each source. Reference preparation (Lanczos fit/pad, 10-bit), one HEVC NVENC P4/QP27 encode, decoded timeline validation, and two raw exports run once per case. The same raw pair is scored in order CPU/Vulkan, Vulkan/CPU, CPU/Vulkan. Reports include all trial wall times (process startup and CSV output included), median scoring FPS, cross-engine maximum absolute per-frame difference, stage times and per-frame CSVs. Use native-resolution sources and an otherwise idle PC for meaningful results. No silent encoder/scorer fallback. Raw inputs are deleted with the benchmark workspace; disk checks include conservative intermediate headroom. Stop cancels the active subprocess and preserves diagnostics.

Each analysis, external comparison, matrix or benchmark run creates an independent local log at %LOCALAPPDATA%/FFmpegForge/EncodingLab/Logs. Diagnostic ZIP exports text/XML/CSV/HTML only, with paths, commands, process exit codes, bounded head/tail output, frame scores and sampled system-wide CPU/GPU/RAM/VRAM (blank means unavailable). Logs are not uploaded automatically. Matrix ZIP contains manifest and rows including cached results; the analysis ZIP omits embedded defect map images. Logs persist after cancellation or failure. CPU remains the default normal LAB scorer. GPU scoring requires Windows hardware acceptance.
