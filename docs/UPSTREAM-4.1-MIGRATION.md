# Forge Lite 4.1 — active migration handoff

Branch: `test/upstream-4.1-lite`. Last verified: P14 candidate `9e467629574a`; [consolidated Windows CI](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48508188726) 8/8 success. [Portable candidate artifact](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48508188726/artifacts/16384397541). Next: owner acceptance only.

Completed: P01–P13 implementation and P14 automated regression/packaging. Remaining: P14 owner acceptance.

## Remaining checklist

| ID | State | Upstream behavior / completion criterion |
|---|---|---|
| P14 | Owner acceptance pending | Candidate packaging and automated regression passed; manually verify physical GPU (Pipeline Vulkan/AutoPilot FSR), large-resolution/32K output, Explorer appearance and review of documented route restrictions (external OCIO self-contained preview/LUT export only; arbitrary configs and resource-linked configs are not enabled in production; multi-pass film restoration main GUI only). No main merge or release without approval. |

## Working rules

Read [DEVELOPMENT.md](DEVELOPMENT.md) and live HEAD. Port only actual new upstream 4.1 non-AI local GUI behavior; prefer minimal adaptation/reuse. No new AI, CLI, network, OFX, Photoshop. Preserve existing Lite UI/features and old download/install entries. Fix obvious bugs only; optional enhancements are not release gates. No main merge/release before final concentrated owner acceptance. CI self-check; no scheduled development or per-batch confirmations. Warn and stop on scope creep, duplicate work or context loss.

**Handoff budget:** target <= 4 KiB UTF-8; remove completed rows, retain only completed IDs and last verified source/CI, next action and genuine blockers. No repeated detailed CI tables, code excerpts or historical status. Refer to Git commits/CI instead. Keep permanent rules in DEVELOPMENT.md, audit evidence in COVERAGE.md, previous 1–119 history in CI-HISTORY.md; read selectively. Update status on the same work cycle as implementation/CI. Do not count docs changes as batches. A running/queued CI is not acceptance.

## References (read only as needed)

- [Source coverage and pinned audit](UPSTREAM-4.1-COVERAGE.md); [CI history 1–119](UPSTREAM-4.1-CI-HISTORY.md).
- Pinned Lite base `4a585bd2c56bbb5115373767d30a829a03cd3fa0`; actual upstream 4.1 RAR, SHA256 `dd7056813e23f0037cd8fa86d055d33677eed1f866dfbf4af75cc485cfeeaadf`; 73-file manifest `0f62742454ef0989886f8abe1068958e3fd504cd2833e62143ac0d5888c2e24a`. [Three-way audit](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48455527718). Git tag is not authoritative. Full prior control sheet preserved at `61d7ab00845ab42c0abf59d96585dd4a71627a33`.
