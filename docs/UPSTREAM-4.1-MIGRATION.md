# Forge Lite 3.0.0 — upstream 4.1 migration (preflight)
 
Status: twenty-six isolated migration batches passed Windows CI; production integration and owner acceptance remain pending.
 
- Lite base: `4a585bd2c56bbb5115373767d30a829a03cd3fa0` (v2.3.5).
- Owner-provided Source.zip SHA256: `8b3d4aa8329c7eba51f2f54477d1c4aafe481a0248586c326a1099c2b0663a1e`.
- 73 C# files, 34,017 lines. C# manifest SHA256 (ordinal filename order, UTF-8 lines filename + TAB + lowercase SHA256 of original file bytes + LF): `0f62742454ef0989886f8abe1068958e3fd504cd2833e62143ac0d5888c2e24a`.
- Official upstream portable 4.1 RAR SHA256 from release asset metadata: `dd7056813e23f0037cd8fa86d055d33677eed1f866dfbf4af75cc485cfeeaadf`.
- Git tag 4.1 does not contain the actual new studio modules. Do not merge that tag as the source of truth.

## Verified migration ledger (2026-12-08)

All runs below completed successfully on the isolated migration branch. These are internal candidates, not releases.

| Batch | Windows CI | Validated scope |
|---|---|---|
| 1 | [47845256491](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47845256491) | Subtitle tools, lossless tools, channel routing |
| 2 | [47846123267](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47846123267) | Restoration, color and loudness core compilation and filter generation |
| 3 | [47847589992](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47847589992) | Color Studio construction, A-D clone isolation; preview/LUT export entry |
| 4 | [47848395358](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47848395358) | HDR tools construction and raw HEVC rewrite guard |
| 5 | [47851419817](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47851419817) | Restoration UI and actual FFmpeg DVD/temporal spot previews |
| 6 | [47953335580](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47953335580) | Conventional Audio Lab UI, actual PCM/FFT analysis, four WAV export configurations and spectrogram |
| 7 | [47953797634](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47953797634), [47955746130](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47955746130) | AutoPilot SDR diagnostics, restoration handoff, field-order regression and cancellation |
| 8 | [47955607163](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47955607163) | Pipeline graph model/editor, strict imports, cycle guard |
| 9 | [47958451800](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47958451800) | Bounded actual SDR multi-output Pipeline encoding, conditional routing, audio/video filters, trim, deinterlace, protection and failure cleanup |
| 10 | [47959173591](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47959173591) | Toolbox UI, actual crop/scene/silence measurements, chapter list and technical inventory JSON |
| 11 | [47960930929](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47960930929) | MKV chapter and common metadata editors, multi-audio/subtitle/attachment fixture, exact packet fingerprint and timestamp validation, output protection |
| 12 | [47961622657](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47961622657) | Actual GIF/WebP/APNG, contact sheet, captioned representative thumbnails, ProRes Proxy/DNxHR LB/H.264/MJPEG exports with two audio tracks, cancellation and no-overwrite gates |
| 13 | [47964403798](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47964403798) | Actual SDR full-frame QC, black/freeze/silence, input loudness/true peak/LRA, BRNG overrange, silent/HDR incomplete guards and HTML/JSON reports |
| 14 | [47965918219](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47965918219) | CFR 24/25/30 scene split via FFV1/FLAC, CMX 3600 EDL, decoded pixel and PCM sample hashes, VFR/multitrack rejection |
| 15 | [47972153435](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47972153435) | Main conversion Restoration opt-in, FFV1 actual repair and resize, automatic same-rate bwdif, baseline equivalence, route guards; NVENC argument selection only |
| 16 | [47974076502](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47974076502) | Main Color Studio grade, LGGO/curves/HSL/LUT, Rec.709 tags and restoration composition; disabled equivalence |
| 17 | [47977269956](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47977269956) | Main Audio Lab, actual trimmed sample count, audio-only pixel identity, combined three studios, PCM/FLAC route guards |
| 18 | [47977866503](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47977866503) | Measured linear loudness, exact trim and preceding EQ/volume chain, PCM/FLAC output measurement, peak/silence rejection and cancellation |
| 19 | [47979117325](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47979117325) | Actual Pipeline DVD restoration, tagged Rec.709 Color Studio and full-strength LUT composition, independent baseline output, main grade selection and fail-closed gates |
| 20 | [47979662160](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47979662160) | Single-run shared FFV1 cache, packet-level source timeline/audio fingerprint gates, exact decoded frame/timestamp and PCM comparisons against uncached outputs, route isolation and cleanup |
| 21 | [47980707580](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47980707580) | Actual LUT 0/50/100% pixel midpoint, chained LUTs, full-frame auto crop and no-crop, previous Pipeline and cache regressions. Initial fixture tag failure fixed without relaxing gates. |
| 22 | [47981125578](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47981125578) | Actual Audio Lab native and explicit sample rates 44.1/48/88.2/96 kHz WAV/FLAC/AAC, normalization, exact sample counts and previous audio production regressions |
| 23 | [47981449036](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47981449036) | Tagged limited-range progressive Rec.709 yuv420p10le main conversion: Color Studio wheels/curves/LUT, Restoration denoise/deband, 10-bit FFV1/HEVC/AV1 selection; NVENC arguments only |
| 24 | [47987744043](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47987744043) | Actual PQ/HLG 10-bit signal-domain denoise/deband FFV1/HEVC, source and output frame scans, audio hash, rejection of mastering/CLL metadata, cancellation; nested ffprobe side-data parser fixed |
| 25 | [47988330772](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47988330772) | Actual two-pass libvidstab motion analysis and transform, tagged progressive Rec.709 8-bit native-size full-duration MKV, denoise/deband, decoded frame count, audio identity, cancellation and source isolation. ASCII format selected when available; no deshake fallback. |
| 26 | [47989218731](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/47989218731) | Actual original mixed-rate mono/stereo MKV Audio Lab tracks, independent same-timeline PCM hash and exact sample count, track metadata/dispositions, explicit sample rates and subtitle-option mapping. Previous HDR/stabilisation suite also passed 47988993386. |

All twenty-six batches also passed existing STA regressions and committed validated sources. This does not establish full functional or hardware acceptance of every imported tool.

### Batch 27 candidate (CI pending)

Optional NARA-WPE (MIT, NumPy implementation) CPU first-track float WAV export in Audio Lab. Explicit local Python interpreter with numpy/soundfile/nara_wpe, no auto-install or model runtime; 1–30 seconds native 48 kHz single mono/stereo track only. WPE precedes conventional selected treatments, preserves decoded sample count/rate/channels, rejects invalid output and missing dependencies, no overwrite. Main conversion and long/block-online WPE remain gated. Synthetic echo fixture verifies output changes, not real speech quality.

### Outstanding gates

- Color Studio: tagged limited-range Rec.709 SDR 8-bit main conversion (LGGO, curves, HSL, compatible LUTs) verified, combined Restoration/Audio Lab path tested. Tagged limited-range progressive Rec.709 10-bit wheels/curves/LUT now verified. Colour-space conversions, ACES/OCIO, HDR, 10-bit HSL/saturation and HDR metadata writing remain gated.
- Restoration: bounded ordinary SDR 8-bit main conversion now active on explicit opt-in, with same-rate bwdif, traditional linear repair filters before resize and grain after resize. Actual FFV1 fixture tests passed; hardware command selection checked but physical GPU acceptance remains pending. Two-pass libvidstab is now verified on the tagged progressive Rec.709 8-bit full-duration native-size MKV route, with denoise/deband, motion-file cleanup and output decoded frame count checks. Still-frame preview excludes stabilisation. Temporal spot repair, chromatic aberration, automatic color repair, other stabilization combinations and incompatible multi-stage routes remain gated. Actual stabilization quality and physical GPU acceptance still require owner validation. PQ/HLG tagged 10-bit denoise/deband without HDR side data verified for full-duration native-size MKV; HDR mastering/dynamic metadata, other HDR routes and preview remain gated. Tagged limited-range progressive Rec.709 10-bit denoise/deband now verified; other 10-bit filters and Restoration preview remain gated. Full comparison UI acceptance pending.
- HDR tools: actual metadata operations require external utilities and functional fixtures; container rewriting remains disabled pending packet timestamp and track preservation.
- Loudness: optional measured strict-linear gain path, separate from existing single-pass normalization. FFmpeg loudnorm measures the exact trim and audio prefix, constant gain is applied instead of risking loudnorm dynamic fallback, and output is independently measured before the temporary file is promoted. Infeasible peaks and silence rejected; lossless FLAC/PCM and one 48 kHz mono/stereo track only. Actual core tests passed; full owner queue/UI acceptance remains pending.
- Audio Lab: independent first-track float WAV export and ordinary main conversion verified, including trimmed sample counts and three-studio composition. Production supports one 44.1/48/88.2/96 kHz mono/stereo track, native or explicit rate and compatible codec/container. MBC requires source >=48 kHz. Native-rate independent processing of 2–16 qualifying original mono/stereo MKV tracks is verified for MKV FLAC/PCM output (actual two-track FLAC fixture, 48 kHz stereo + 44.1 kHz mono). Explicit added/removed/copied tracks, multichannel, measured multi-track loudness, WPE, audition and other sample rates remain pending. Initial CI failed on a PowerShell reflection parameter type; corrected test passed on run 47953335580, source commit 4ab6ade41696a556a5d350963a076630f95fad7c.
- AutoPilot: SDR diagnostics and repair preview only; automatic conversion integration, HDR/high-bit-depth and stabilization remain gated. Field-order regression fixed multiple idet summaries (47955746130).
- Pipeline: local SDR 8-bit yuv420p, single video plus optional mono/stereo audio, MP4/MKV outputs. Each output is separately decoded/encoded. DVD/anime/compressed single-pass restoration, tagged Rec.709 Color Studio node/main grades and 0–100% LUT execution (YUV-domain blend) are now available. One explicit cache point per route now supports same-run FFV1 reuse for full-duration tagged limited-range progressive Rec.709 MKV at 25/50 fps with millisecond video/audio time bases, no preceding timing changes or audio filters. Source video packet timing, copied audio packet data/timestamps and color metadata are checked before reuse; temp cache is removed after completion/failure/cancellation. Other shared-decode routes, persistent cross-run cache, QTGMC, complex restoration, script nodes, advanced formats, HDR, multitrack preservation and CLI remain pending. FLAC block sizing after loudnorm fixed in successful run 47958451800; hardware encode still requires owner validation.
- Toolbox: read-only crop suggestions, scene/silence CSV, chapter JSON, technical inventory JSON; MKV chapter and common global/track title/language editing via verified stream-copy output. Per-stream packet data hashes, PTS/DTS/duration/flags, attachment extradata hash, selected stream properties, dispositions and tags are checked before output is retained. The initial chapter-title escaping failure was fixed by passing titles via -metadata:c. MP4/MOV, advanced chapter editions/EBML properties, disposition editing, arbitrary tags, ExifTool, Scene splitting and CMX 3600 EDL are now verified for integer 24/25/30 CFR, video-only EDL relative to first frame, FFV1 split and optional single 48 kHz mono/stereo PCM16 to FLAC. Advanced tools, network/CLI and remaining workflow/UI are pending. Measured QC and delivery preset screening now pass actual fixtures; full-resolution SDR 8-bit progressive yuv420p only for video, limited-range tagging required for legal-level screening, first audio track only, missing values explicitly not assessed. Tail freeze end is estimated from decoded timestamps. Screening is not formal standards certification; full multi-track, HDR/high-bit-depth and complete broadcaster delivery requirements remain pending. SDR 8-bit animation, contact sheets, representative JPEG thumbnails and four editing proxy presets now pass actual exports; HDR, interlaced sources, source timecode, proxy subtitles, animated stickers and advanced formats remain pending. GDI+ title rendering avoids interpolating user text into FFmpeg filters. No blanket bit-identical container guarantee.
- No owner acceptance or release yet.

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
