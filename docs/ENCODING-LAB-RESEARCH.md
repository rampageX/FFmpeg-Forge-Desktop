# Encoding Lab research — frozen scope
Base: accepted selective 4.2 port 3a38350f9e989648650b28e7ea9cdbd7fa5bb940. Branch test/encoding-lab-research; never merge or release without owner acceptance.
- P01 Native SDR/HDR VMAF v1: pinned Netflix source 300d98af79af906813bb8edc048fea704251cd50, zimg-enabled Windows helper; explicit PQ colorimetry; HLG converted to PQ under a fixed 1000-nit HDR display assumption (no SDR conversion); no SDR conversion or silent fallback; native model and frame-mean reporting. Synthetic PQ and HLG, SDR native and VFR fixture CI passed at d14b5a1e5929bada32c6f52f951305d2414d22b5 (49591543901).
- P02 VFR: preserve decoded frame timestamps in samples and encoded output; verify timeline and frame count, score by presentation index, actual sample durations. Report temporal metric limitations. No CFR fallback.
- P03 External source/encoded comparison: matched dimensions/range, local files, sampled presentation timestamp validation and mean/P5/minimum + HTML; different resolution, HDR display heatmap and full-file comparison remain separate pending work.
- P04 rate controls VBR/CBR/BPP, parameter matrix AQ/Lookahead/HQ/UHQ/B frames, no silent route changes.
- P05 grain synthesis and local specular/high-frequency detail metrics; visual confirmation, not a single VMAF score.
- P06 batch sample library, low-percentile scores, speed/bitrate/size Pareto curve, report for FGS and dotOrcA; no automatic project code change.
- P07 consolidated RTX 4080/T600 acceptance. No network workflows, AI, user-facing CLI or production integration. Optional local helper under tools/vmaf. HDR grain analysis/map presentation explicitly pending.

## Accepted automated foundation (physical GPU acceptance pending)
- Candidate `7767363b735afbd4435112eb8c82a40b273816b6`; [Windows CI 49592574741](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/49592574741) passed all steps; artifact `16903844262` contains EXE and required `tools/vmaf` directory.
- P01: SDR v1, PQ, HLG 1000-nit PQ conversion fixture passed. Native HDR model identical signal scored 100 for both PQ and HLG. P02: VFR timestamp/counted-frame fixture passed with x264; physical NVENC, longer/mixed VFR and HDR display remain acceptance items. P03: VFR external output matched samples scored, mismatched timing rejected. Same geometry/range only. No production changes.
- Next: P04 rate controls / matrix, then P05 local detail and grain, P06 batch experiments. Complete P03 resolution/whole-file comparison and HDR visual maps as separate scoped work before P07. Preserve the accepted basic 4.2 branch; no main merge or release yet.

## P04–P06 implementation
- Batch / parameter experiments: multiple local sample files and explicit configuration combinations, native quality controls, NVENC VBR/CBR/BPP, HQ/UHQ/AQ/lookahead/B frames, SVT film grain/denoise. Unsupported options fail, no codec fallback. Rate BPP is calculated from the measured sample average frame rate; actual bitrate/BPP independently reported.
- Local detail proxies: reference-masked native-size luma Laplacian retention/error and bright local peak retention, up to 16 sampled frames per configuration; report N/A when no mask, not a perceptual measure or physical specular detector. Grain synthesis requires visual validation.
- Batch HTML: per-source measurements, pooled P5/minimum, mean of source means, estimated video bytes, weighted encoding fps, nondominated configurations by model/signal. No pooling incompatible models, no ranking incomplete routes.

P03 remaining implementation: explicit reference-resolution Lanczos comparison of same-aspect files, optional full-file chunked scoring with global and local timeline/frame coverage verification, HDR weakest-frame PNG (display preview tone-mapped only, native luma code-value difference).

## Consolidated implementation candidate — P01–P06
- Code HEAD `3ff8a7676e7f51e952ac61edad87569c80ba8412`; [Windows CI 49597168576](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/49597168576) all steps green; artifact `16908680443` (EXE and `tools/vmaf`). Ten PASS lines: SDR v1, PTS jitter, PQ/HLG maps, VFR, sampled/full resized external comparisons, mismatch rejection, local texture/bright peak metrics and native NVENC argument construction, real multi-source CPU/SVT grain batch tests.
- P07 owner acceptance: RTX 4080 NVENC BPP sweep and HQ/UHQ/AQ/lookahead/B routes; T600 available HEVC/H264 only (AV1 unavailable should fail/disable, no CPU fallback); HDR10/HLG visual previews and full output comparison; UI readability. Current tests use short synthetic fixtures and CPU, not physical GPU and not a claim that every hardware-specific setting is supported.
- Use research candidate as a whole, do not overwrite production or merge until owner authorizes. No FGS or dotOrcA modifications. Report experimental results separately; perceptual highlight/grain quality still requires human review.

## HLG owner feedback follow-up
- Owner sample: source 140.7 MB, HEVC CQ14 missed 95, AV1 CQ21 reached at estimated 228.7 MB. Existing compressed reference is not a raw source; a quality score target does not guarantee savings. Do not alter the metric or relax target to manufacture an improvement.
- Add source video packet average and bitrate across measured time windows (only compare sample rate if packet and decoded frame counts match), report estimate bias; expand NVENC CQ search 1–51; choose feasible measured minimum bitrate/best score instead of Q rank alone; explicitly flag target missed/no estimated savings and keep source advice. No encoding production changes.

- VMAF v1 models contain a CAMBI banding feature. Measure exact reference against itself for every analysis; expose the actual self-score without rescaling or relaxing the target. If self-score is below the selected target, identify possible intrinsic/reference defects. Native self-test reuses identical raw bytes.

- Latest candidate after HLG feedback: `a54c66c7b3de8ad58863394217cebcc30d1cff5c`, [Windows CI 49598990121](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/49598990121) all green; artifact `16907118732`. Supersedes prior candidate. Baseline packet-rate and no-saving guard tests passed along with all previous research tests. Owner retest the same HLG sample and inspect reference-self score, average/sample original packet rates, qualified output and size; no claim that the earlier larger output was caused by an error until actual sample retest.

## Automatic matrix follow-up (scope frozen)
- M01–M02: independent parameter locks, explicit numeric candidate lists, codec-family/rate compatibility, theoretical/excluded/duplicate/valid counts, full traversal. Existing preset IDs preserved; ID 6 adds NVENC P3. Static planning checks the available encoder; specific GPU feature combinations still require actual encoding and may fail explicitly.
- M03: bounded intelligent search, not a new research framework. M04: durable checkpoint/cache and report. M05: consolidated CI and owner hardware acceptance. No main merge or release.

- M03–M04 candidate: deterministic stratified start + measured Pareto neighbourhood search with at least 25% global exploration on refinement batches (seed 4217); budget is configuration count, default 48; all configurations within a smaller budget are traversed. Same fixed sample windows for every candidate. Search front is model/signal separated; objectives mean, P5, estimated bytes, speed and texture error when present for all candidates. This is a bounded heuristic, not Bayesian optimisation or proof of global optimality. Full traversal remains available.
- Session file is optional, local XML manifest plus one atomic row file per completed measurement, saved candidate batches, explicit input/tool/settings fingerprint (paths, file size and modification times, machine, Forge build; not a content hash or GPU driver fingerprint). Reopen loads source library and queued configurations. Pause resumes from completed measurements; no production encodes or appdata changes. Keep machine, GPU and driver unchanged during an experiment. In-memory resume is the default when no session file is selected.
- CI includes matrix accounting, real two-source batch, deterministic no-repeat search and disk checkpoint resume. Physical GPU / visual acceptance remains owner-only. No release before acceptance.

- Search reference: Paquete, Chiarandini & Stützle (2004), Pareto Local Optimum Sets, https://dblp.org/rec/books/sp/04/PaqueteCS04.html ; stochastic neighborhood perturbation, https://doi.org/10.1007/s10732-012-9205-7 . This implementation uses the principles with a fixed experimental budget, not an exact implementation of either paper.
- Original upstream 4.2 Windows x64 release archive was replaced 2026-12-15 (GitHub asset 886262674, digest ccf6d81b45fa8e5c8b87b0e7eef8660cd3a5a5819a38c927b7b88cf4ad260a91); CI rejected the changed archive. For test fixtures only, use rampageX/FFmpeg nightly-20261215 Stable, official unpatched FFmpeg release/9.1 and stock SVT-AV1, pinned asset SHA-256 0cca8f34a900a1b08047cd16929c9b460100ac34ba3533a626c71edb2fc3c19e. No production dependency change.

## T600 owner feedback — bounded correction
- Owner report: 24 attempted, 8 measured, 16 encoder-open failures. All attempted Temporal AQ=1 and explicit positive HEVC B-frame routes failed; the report lost earlier warning lines. Added independent short NVENC probes, explicit FFmpeg capability diagnostic parsing (no GPU-model table), pre-plan exclusions/counts and conservative default deduplication. Generic encoder-open failures are not classified as hardware limits. B-frame default is only deduplicated against zero if an explicit zero hardware maximum was reported; prefer an existing explicit zero candidate, never rewrite a locked value.
- Only confirmed hardware failures replenish the smart configuration budget; remaining candidates contradicted by explicit runtime diagnostics are filtered; total attempts capped at twice requested budget and valid matrix size. Other failures are charged and remain in report. Preserve initial matrix encoder warning lines plus tail; CPU and production paths unchanged. Actual multi-device selection and physical GPU capability verification remain owner acceptance, probes use FFmpeg's default device selection.
- Windows regression covers a synthetic 40-combination matrix collapsing to three measured candidates, unsupported locked value and ambiguous error handling. No new feature scope.

## v3.1.0 freeze
- Owner authorized release after the 30/30 successful T600 H.264 NVENC matrix. Research code `cd25e269c2206d6436c7424b6e9e459951bc747b`, Windows CI 49705697197 passed. Publish with bundled native helper and release UI/Encoding Lab gates. Remaining physical GPU routes and optional search improvements are not release acceptance claims. No new research changes in the release commit.

## Retained test clips and LAB workspace
- Matrix experiments can optionally preserve each successful encoded sample in a durable output folder; report links use absolute local file URLs. The checkbox is off by default.
- All Encoding Lab workflows use a dedicated configurable LAB workspace, default `%LOCALAPPDATA%/FFmpegForge/EncodingLab/Temp`; this does not redirect unrelated production or other tool temporary files. Settings are persisted separately from experiment data.
- Regression verifies custom workspace use, output preservation, temp-session cleanup and report links. Copy failures preserve the temporary session and are reported.
