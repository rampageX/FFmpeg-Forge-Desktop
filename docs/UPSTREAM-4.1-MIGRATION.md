# Forge Lite 4.1 — active migration handoff

Branch: `test/upstream-4.1-lite`. Last verified: P13 partial at `c2a3ca3db33`; [Pipeline regression](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48499948028) and 7 related workflows passed; [AutoPilot](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48499877046) and [main restoration](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48499583662) passed. Next: finish named P13 differences.

Completed: P01–P12. Remaining: P13–P14.

## Remaining checklist

| ID | State | Upstream behavior / completion criterion |
|---|---|---|
| P13 | Partial, CI green | Remaining named differences: AutoPilot FSR/QTGMC selection and apply-and-convert; local OCIO config selection; film/Super8 restoration with stabilization and Pipeline GPU scaler connection to existing routes. Review actual upstream behavior; reuse existing implementations, no broader route expansion. |
| P14 | Open | Consolidated Windows regression, portable packaging and final concentrated owner acceptance, including physical GPU, large-resolution/32K output and Explorer appearance. No main merge or release without approval. |

## Working rules

Read [DEVELOPMENT.md](DEVELOPMENT.md) and live HEAD. Port only actual new upstream 4.1 non-AI local GUI behavior; prefer minimal adaptation/reuse. No new AI, CLI, network, OFX, Photoshop. Preserve existing Lite UI/features and old download/install entries. Fix obvious bugs only; optional enhancements are not release gates. No main merge/release before final concentrated owner acceptance. CI self-check; no scheduled development or per-batch confirmations. Warn and stop on scope creep, duplicate work or context loss.

**Handoff budget:** target <= 4 KiB UTF-8; remove completed rows, retain only completed IDs and last verified source/CI, next action and genuine blockers. No repeated detailed CI tables, code excerpts or historical status. Refer to Git commits/CI instead. Keep permanent rules in DEVELOPMENT.md, audit evidence in COVERAGE.md, previous 1–119 history in CI-HISTORY.md; read selectively. Update status on the same work cycle as implementation/CI. Do not count docs changes as batches. A running/queued CI is not acceptance.

## References (read only as needed)

- [Source coverage and pinned audit](UPSTREAM-4.1-COVERAGE.md); [CI history 1–119](UPSTREAM-4.1-CI-HISTORY.md).
- Pinned Lite base `4a585bd2c56bbb5115373767d30a829a03cd3fa0`; actual upstream 4.1 RAR, SHA256 `dd7056813e23f0037cd8fa86d055d33677eed1f866dfbf4af75cc485cfeeaadf`; 73-file manifest `0f62742454ef0989886f8abe1068958e3fd504cd2833e62143ac0d5888c2e24a`. [Three-way audit](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48455527718). Git tag is not authoritative. Full prior control sheet preserved at `61d7ab00845ab42c0abf59d96585dd4a71627a33`.
