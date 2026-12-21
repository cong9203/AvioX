# Changelog

All notable changes to **AvioX** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.2.0] - 2026-12-22

### Added
- **Velopack Installer & Automatic Updates:** Switched Windows packaging to **Velopack** with ReadyToRun (`win-x64`) startup optimization, silent background update checks, in-app update progress in Settings → About, and automated tag-based GitHub Releases.
- **Stable Volume:** Optional audio normalization toggle (`dynaudnorm` via `libmpv`) in Settings → Audio to keep dialogue clear and reduce sudden loud spikes.
- **Chapters & A–B Loop:** Added `PgUp` / `PgDn` chapter jumping and `B` A–B loop cycling (`Off → A → B → Off`) with timeline markers.
- **Video File Associations in Settings:** Opt-in Explorer file association toggle (`HKCU`) in Settings → General, refreshed automatically on updates and cleaned up on uninstall.

### Changed & Fixed
- **Cleaner Startup & Close:** Eliminated the brief white startup flash and close-button UI vanish beat while preserving native Windows 11 frame behavior and fast `< 1s` clean exit.
- **UI, Typography & Settings Polish:** Standardized on `Inter` (`Avalonia.Fonts.Inter`), refreshed Settings controls (including theme icons/order and backend restart prompt), updated `README.md`, and applied minor stability fixes.

## [0.1.0] - 2026-12-21

### Added
- Initial Windows x64 release of **AvioX** featuring a distraction-free **Monochrome Cinema** UI, GPU-composited live blur (`GlassSurface`), `libmpv` 4K HDR playback, playlists with natural sorting/shuffle/repeat, playback resume history, single-instance IPC, in-app Settings overlay, dual app/file icons, and WGL/ANGLE rendering backends.

### Fixed
- Resolved shutdown deadlocks, active-playback stutter, fullscreen transition flicker, window border/corner artifacts, auto-hide blur snapping, and text sharpness issues.
