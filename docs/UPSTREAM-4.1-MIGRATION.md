# Forge Lite 4.1 — active migration handoff

Branch: `test/upstream-4.1-lite`. Last verified: P12 partial, `3c97a7c2c2ad`, [main GUI/MKA CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48491671464), 11 related regressions, and [official MAC.exe CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48491809683) passed. Next: remaining local P12 GUI review/port.

Completed: P01–P11. Remaining: P12–P14 (3 groups). Groups include review items, not necessarily new implementations.

## Remaining checklist

| ID | State | Upstream behavior / completion criterion |
|---|---|---|
| P12 | Partial | [Pinned inherited/main GUI audit](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48486924219). Verified at `339932ac1395`: disc case handling, Ctrl+F search, queue ordering/report, mastering HEVC/MLP/MXF formats ([CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48488048512)). QTGMC installer relocation and upstream cosmetic redesign excluded under standing rules. Preview four display-RGB scopes and direct encoding FPS verified at `b154ba1588e4`. Per-file session settings verified at `a26f69bd2d41`. [Pinned remaining source bodies](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48489989372), job `148958241972` (read this evidence, not another broad audit). Metadata/timecode/text subtitle burn verified at `a9f07a2c4a87` ([CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48490893014); direct route, external subtitle session-only). MLP/MKA source cover and APE local MAC.exe verified at `f144fd9ee9e3` (cover bytes, decoded PCM, APE tags, missing helper refusal); signed helper tested in CI only. Remaining: queue pause between files, typed Add Files, one-frame settings preview and other named local GUI entries, plus FPS on remaining conventional routes. Use existing pinned audit; compare equivalents, no cosmetic redesign or repeated audit. Preserve Lite layout, existing installers and AI files. |
| P13 | Review/port | Restoration, AutoPilot, Color Studio, Audio Lab, HDR, local scripts and remaining Pipeline node registrations: verify named local upstream feature parity, use existing CI evidence, no invented processing routes. |
| P14 | Open | Consolidated Windows regression, portable packaging and final concentrated owner acceptance, including physical GPU, large-resolution/32K output and Explorer appearance. No main merge or release without approval. |

## Working rules

Read [DEVELOPMENT.md](DEVELOPMENT.md) and live HEAD. Port only actual new upstream 4.1 non-AI local GUI behavior; prefer minimal adaptation/reuse. No new AI, CLI, network, OFX, Photoshop. Preserve existing Lite UI/features and old download/install entries. Fix obvious bugs only; optional enhancements are not release gates. No main merge/release before final concentrated owner acceptance. CI self-check; no scheduled development or per-batch confirmations. Warn and stop on scope creep, duplicate work or context loss.

**Handoff budget:** target <= 4 KiB UTF-8; remove completed rows, retain only completed IDs and last verified source/CI, next action and genuine blockers. No repeated detailed CI tables, code excerpts or historical status. Refer to Git commits/CI instead. Keep permanent rules in DEVELOPMENT.md, audit evidence in COVERAGE.md, previous 1–119 history in CI-HISTORY.md; read selectively. Update status on the same work cycle as implementation/CI. Do not count docs changes as batches. A running/queued CI is not acceptance.

## References (read only as needed)

- [Source coverage and pinned audit](UPSTREAM-4.1-COVERAGE.md); [CI history 1–119](UPSTREAM-4.1-CI-HISTORY.md).
- Pinned Lite base `4a585bd2c56bbb5115373767d30a829a03cd3fa0`; actual upstream 4.1 RAR, SHA256 `dd7056813e23f0037cd8fa86d055d33677eed1f866dfbf4af75cc485cfeeaadf`; 73-file manifest `0f62742454ef0989886f8abe1068958e3fd504cd2833e62143ac0d5888c2e24a`. [Three-way audit](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48455527718). Git tag is not authoritative. Full prior control sheet preserved at `61d7ab00845ab42c0abf59d96585dd4a71627a33`.
