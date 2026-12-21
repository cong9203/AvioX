# Changelog

All notable changes to **AvioX** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.2.0] - 2026-12-22

### Added
- **Velopack Installer & Automatic Updates:** Switched Windows packaging to **Velopack** with ReadyToRun (`win-x64`) startup optimization, silent background update checks, a manual **Check for Updates** UI with spinner and download progress in Settings → About, and automated `v*.*.*` GitHub Actions release publishing.
- **Stable Volume:** Optional audio normalization toggle (`dynaudnorm` via `libmpv`) in Settings → Audio to keep dialogue clear and tame loud spikes.
- **Chapter Navigation & A–B Loop:** Added `PgUp` / `PgDn` chapter jumping, `B` A–B loop cycling (`Off → A → B → Off`) with visual seekbar markers, and brief status feedback pills.
- **Rendering Backend Restart Prompt:** Inline prompt in Settings when switching between `WGL` and `ANGLE`, with `Restart Now` and `Later` actions.
- **Video File Associations Toggle:** Opt-in Explorer file association management (`HKCU`) in Settings → General, refreshed automatically on update and cleanly removed on uninstall.

### Changed
- Standardized typography on the official **`Avalonia.Fonts.Inter`** package (`+tnum` tabular numerals), removing all manually bundled font files and `Plus Jakarta Sans`.
- Polished Settings appearance controls (reordered theme selector with icons: `System` – `Light` – `Dark`), tooltip labels, and Shortcuts documentation.
- Rewrote `README.md` with viewer-focused highlights, branding, shortcuts table, and screenshot slots.

### Fixed
- Eliminated the brief white startup flash and close-button UI vanish beat using DWM cloaking and immediate atomic teardown while preserving Windows 11 native frame behavior and fast `< 1s` clean exit.

## [0.1.0] - 2026-12-21

### Added
- Initial Windows x64 release of **AvioX** featuring a distraction-free **Monochrome Cinema** UI, GPU-composited live blur (`GlassSurface`), `libmpv` 4K HDR playback, playlists with natural sorting/shuffle/repeat, playback resume history, single-instance IPC, in-app Settings overlay, dual app/file icons, and WGL/ANGLE rendering backends.

### Fixed
- Resolved shutdown deadlocks, active-playback stutter, fullscreen transition flicker, window border/corner artifacts, auto-hide blur snapping, and text sharpness issues.
