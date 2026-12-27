# FFmpeg Forge — product identity guidelines

These rules apply to every change and every future version of FFmpeg Forge.

## Identity

- The product name is **FFmpeg Forge**, written exactly like this. Code takes it from `AppInfo.Name`; the version
  comes from `AppInfo.Version` (the assembly version in `src/Program.cs`). Never hard-code a version number in the
  interface, in logs or in generated files.
- Tagline: "Convert anything into everything" (`AppInfo.Tagline`).
- Visual identity (5.0): one interface, graphite with an orange accent `#F69F2F` (`Theme` in `src/Controls.cs`), and the
  logo of `Header.DrawLogo`: an open orange ring around a lightning bolt, the same artwork as `src/app.ico`. The window
  (title bar, five pages, panels, viewer, timeline) is built in `src/ForgeShell.cs`, `src/ForgeViewer.cs` and
  `src/MainFormForge.cs`. There is no other interface and no option to change it. New windows use the same colours,
  fonts (Segoe UI / Segoe UI Semibold), dark title bar (`DarkTitle.Apply`), buttons (`FlatBtn`), lists, boxes and
  ticks (`ForgeCombo`, `ForgeNum`, `ForgeCheck`). Section titles are written in title case (`Design41.TitleCase`).
- Window and message titles: `AppInfo.Name + " — <topic>"`.
- The interface language is English, with consistent names for features (for example "AI Denoiser").

## What the product never contains

- No badges, watermarks, signatures, footers or promotional mentions of code-generation tools or services
  ("built with …", "made with …"), in the interface, the metadata, the manifests, the documentation or the packages.
- No placeholder text, sample data, debug labels or prototype wording in the shipped interface.

## What must always be kept

- `AppInfo.Copyright` and the GNU GPL v3 licence (`LICENSE-GPL-3.0.txt`), with access to the complete source code.
- The licences and attributions of the third-party components: `THIRD-PARTY-NOTICES.txt`, `SHADER_LICENSES.txt`,
  `LICENSE-dovi_tool.txt`, `LICENSE-OptiX.txt`, `FFmpeg/LICENSE.txt` and `FFmpeg/README.txt`, and the list in
  `AppInfo.Bundled` shown in the About window. Update them whenever a component is added, removed or upgraded.
- The names of the third-party technologies and models where the user needs them to understand a feature or its
  licence (FFmpeg, NVIDIA RTX / OptiX, AMD FSR, Dolby Vision, SeedVR2, LTX 2.5, Kandinsky…), used descriptively,
  with their trademarks acknowledged in the notices.
