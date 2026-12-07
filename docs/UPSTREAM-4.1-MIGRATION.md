# Forge Lite 3.0.0 — upstream 4.1 migration (preflight)
 
Status: scope and source audit only; no processing code merged or validated yet.
 
- Lite base: `4a585bd2c56bbb5115373767d30a829a03cd3fa0` (v2.3.5).
- Owner-provided Source.zip SHA256: `8b3d4aa8329c7eba51f2f54477d1c4aafe481a0248586c326a1099c2b0663a1e`.
- 73 C# files, 34,017 lines. C# manifest SHA256 (ordinal filename order, UTF-8 lines filename + TAB + lowercase SHA256 of original file bytes + LF): `0f62742454ef0989886f8abe1068958e3fd504cd2833e62143ac0d5888c2e24a`.
- Official upstream portable 4.1 RAR SHA256 from release asset metadata: `dd7056813e23f0037cd8fa86d055d33677eed1f866dfbf4af75cc485cfeeaadf`.
- Git tag 4.1 does not contain the actual new studio modules. Do not merge that tag as the source of truth.

## Scope

All new non-AI desktop functions. No OFX or Photoshop plugins. Do not introduce new AI engines, model installers, AI runtime, model downloads or AI-only UI, settings, CLI/API operations or pipeline node types. Existing Lite features are not to be removed without owner approval.

- Restoration: retain conventional FFmpeg filters, presets, split preview, vidstab; remove AI face/colorization and RIFE paths.
- AutoPilot: retain statistical source analysis, conventional restoration, deinterlacing, scaling and encoding; remove AI recommendations and execution.
- Color Studio, HDR tools, scopes, ACES/OCIO: retain. Auto Color Match is conventional numerical colour matching, not model inference.
- Audio Lab: retain EQ, spectrum/phase/spectrogram, afftdn, declip/declick, vinyl and compression. WPE is statistical dereverberation (nara_wpe), not a neural model; isolate its optional dependency from the AI runtime if feasible. Exclude RNNoise, DeepFilterNet, AudioSR, CLAP, Demucs and AI upmix.
- Pipeline: retain conventional FFmpeg, restoration, colour, audio, QTGMC, VapourSynth, Python nodes, branching/cache/conditions and CLI. Python is not inherently AI; decouple optional ordinary Python integration. Remove AI node types, dispatch, templates and serialized AI settings.
- Toolbox: retain non-AI tools, including scene/silence, metadata, chapters, formats, editors, compliance, benchmark, resumable/distributed encoding and local REST/CLI. Review network exposure, authentication, path handling, process invocation and command injection before enabling distributed/API tools; local API disabled by default.
- Modern UI, timeline, routing, subtitles, professional formats, loudness, shell integration, non-AI bug fixes.

## Integration order

1. Establish byte-verified actual release source reference, outside canonical src/ and never included in portable release.
2. Audit conventional standalone modules and shared settings/build dependencies; retain Lite DarkControls/DarkNumeric, responsive RIP, scaling, window placement, filmstrip, HDR and external FFmpeg behavior.
3. Integrate engines and UI by functional dependency, not wholesale upstream MainForm/Engine replacement.
4. Remove new AI-only routes at code, UI, settings, serialization, packaging, CLI and installer levels. Test rejection of unsupported imported AI nodes.
5. Windows build and existing STA UI regression plus new studio/preview/encoding/CLI/packaging tests. Concentrated owner hardware acceptance only after CI passes; no release before acceptance.
 
Text files use LF in Git. The upstream reference is temporary and must not enter main or portable builds.
