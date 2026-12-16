# FFmpeg Forge Lite 3.1.1 — Encoding Lab retention

Based on Lite 3.1.0. This maintenance release completes the Encoding Lab experiment-output workflow.

- Add optional retention of encoded test clips, with an independent output directory.
- Organize retained clips by experiment, source and parameter combination to prevent filename collisions.
- Add direct links from HTML experiment reports to the corresponding retained clips.
- Preserve the only temporary encoded copy if moving/saving the retained output fails.
- Give Encoding Lab a dedicated TEMP directory, independent from Windows TEMP and all production encoding/tool TEMP paths.
- Share the LAB TEMP setting between the standalone Encoding Lab and parameter-matrix entry points; persist both TEMP and retained-output settings.
- Keep temporary outputs cleanable when retention is disabled; protect outputs on cancellation and failure paths.
- Harden retained-clip paths and fix the HTML report link regression.

Validation:
- Windows CI: [49797685492](https://github.com/rampageX/FFmpeg-Forge-Desktop/actions/runs/49797685492) passed.
- Owner's Encoding Lab experiments completed successfully; retained sample clips were generated for report review.
- No production encoding defaults were changed. SAQ/TAQ research remains observational and does not alter AV1/HEVC production settings.
- No changes to main-branch production defaults or unrelated conversion workflows.

Portable Windows x64 ZIP includes the application and pinned VMAF helper. FFmpeg/FFprobe/FFplay are not bundled.
