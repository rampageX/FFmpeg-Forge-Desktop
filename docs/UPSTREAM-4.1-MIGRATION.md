# Forge Lite 4.1 — active migration handoff

Branch: `test/upstream-4.1-lite`. Last verified: P09, [8b868b0f795d](https://github.com/rampageX/FFmpeg-Forge-Desktop/commit/8b868b0f795de0aaf1619c6966a6361abcbaca84), [specialized CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48475402347) plus 16 linked regression workflows on the identical application code. Next: P10.

Completed: P01–P09. Remaining: P10–P14 (5 groups). Groups include review items, not necessarily new implementations.

## Remaining checklist

| ID | State | Upstream behavior / completion criterion |
|---|---|---|
| P10 | Partial | [GUI delta CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48476955417) passed at `796a3367f7e6`; 21/21 push workflows passed at checkpoint. #47 implemented at `bac35a4a3856`, [specialized CI passed](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48479864340); 12/12 associated push regressions passed. Pinned multitrack source [audit passed](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48480122020); ported four exact delivery presets, queue handoff and remaining transition/keyframe/audio fade combinations; pending Windows CI. Physical NVENC acceptance P14. No repeat of closed GUI work. |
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
