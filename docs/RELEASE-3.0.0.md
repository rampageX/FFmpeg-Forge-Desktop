# Lite 3.0.0 — Local desktop toolkit

Conventional local GUI migration from pinned upstream 4.1 onto Lite 2.3.5. The new compact main workspace has fixed navigation, four settings tabs, separate advanced settings and square Graphite Aurora controls.

- Retains existing Lite conversion, previews, DVD/Blu-ray RIP and helper baseline.
- Adds conventional local AutoPilot, Restoration, Color Studio, Audio Lab, Toolbox, Pipeline, Multitrack and batch workflows; see the migration coverage ledger for specifics.
- No new AI, CLI, network, OFX or Photoshop features.
- FFmpeg/FFprobe/FFplay are not bundled; optional engines and external tools require appropriate local configuration.

Accepted UI candidate: `a6482057a6a0e01e10917ac4144394a3083d8803`; [Windows CI 8/8](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/48534445365). Owner accepted the UI and authorized publication. Individual specialist workflows and physical GPU behavior were not exhaustively owner-tested.

Known limits: external OCIO self-contained preview/LUT export only; arbitrary/resource-linked configs not enabled in production. Multi-pass film restoration is main GUI only. Hardware-specific routes require actual support.
