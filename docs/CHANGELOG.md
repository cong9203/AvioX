# Changelog

All notable changes to **AvioX** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- **Native `MPV_RENDER_API_TYPE_D3D11` Rendering Backend (Default for `v0.3.0`):**
  - Added source-generated `[LibraryImport]` bindings for `mpv 0.42.0+` (Client API `2.6`) D3D11 render contexts (`MPV_RENDER_API_TYPE_D3D11`, `MPV_RENDER_PARAM_D3D11_INIT_PARAMS`, `MPV_RENDER_PARAM_D3D11_FBO`) in `AvioX.Media.Mpv`.
  - Implemented zero-airspace `MpvD3D11VideoView` using Avalonia `12.2.2` `ICompositionGpuInterop` + `CompositionDrawingSurface` + `CompositionSurfaceVisual`, zero-dependency `[LibraryImport]` D3D11/DXGI interop (`D3D11NativeInterop`), and double-buffered `IDXGIKeyedMutex` shared surfaces (`D3D11SharedSurfacePool`) with full `LiquidGlassAvaloniaUI` live backdrop refraction/blur and idle 4K VRAM release.
  - Added `RenderingBackend.D3D11` (default, migrating legacy persisted `"Wgl"`/`"Angle"` settings to `D3D11` while preserving CLI `--backend=d3d11|angle|wgl` overrides), automatic zero-restart runtime fallback to `ANGLE` (`MpvVideoView`), and live `AvioStatsOverlay` backend label updates.
- **Volume Boost (`100%–150%`):**
  - Replaced Maximum Volume with a **Volume Boost** toggle switch in Settings → Audio and in the right-pill **Playback & Audio (`Tune`)** popup (live-synced across Settings, Tune menu, and `MpvMediaEngine`, migrating legacy `MaxVolumePercent >= 125` cleanly).
  - Turning Volume Boost off immediately clamps active volume back to `100%`; turning it on highlights the `100%–150%` track & thumb zone of `AvioVolumeSlider` in semantic warning red.
- **2-Tab Subtitle Popup with Per-Video Size & Vertical Position:**
  - Split the Subtitle popup into **Tracks** and **Appearance** tabs (`AvioSegmentedPill`), adding live **Font Size** (`sub-scale`, `50%–200%`), **Vertical Position** (`sub-pos`, `0%–110%`), and **Reset to Default** controls while preserving native `.ass` styling (`sub-ass-override` untouched).
  - Persisted per-video subtitle scale and vertical position alongside playback history in `resume.json`, restoring overrides per video and resetting cleanly for videos without overrides.
- **Top-Left Liquid Glass OSD & Non-Overlapping Stats Stacking:**
  - Moved the transient OSD (Pause/Play, Seek, Volume, Mute, Speed, Chapters, A–B Loop) to a larger top-left `GlassSurface` pill with Phosphor icons, stacked directly below `AvioStatsOverlay` with an `8px` gap and zero idle blur cost when hidden.

### Changed
- **Full Migration to Phosphor Icons (`Bold` & `Fill` weights):** Replaced `Material.Icons.Avalonia` (removing the 5.45 MB `Material.Icons.dll` dependency) with a zero-dependency `AvioIcon` control (`PhosphorIconPaths`) embedding official MIT `@phosphor-icons/core` v2.1.1 `256×256` SVG paths (`Bold` default across the app, `Fill` for Play/Pause, Skip Back/Forward, and Volume, `Bold → Fill` active-state swaps for Pin, Playlist `queue`, Shuffle, and Repeat, plus `gear-six` for Settings), and updated **About → Third-Party Licenses**.
- **Settings Transparency 2-Row Layout:** Moved the 4-mode Transparency segmented pill (`Off | Transparent | Default | Frosted`) to a right-aligned second row below its title & wrapping description so text never clips.
- **Unified Borderless White Progress Bar:** Kept `AvioSeekSlider` crisp, flat, and borderless white across both Dark and Light themes.

### Fixed
- **~3s Taskbar-to-UI Startup Delay:** Deferred `LiquidGlassSurface` SkSL shader attachment and `MpvD3D11VideoView` background D3D11 + `libmpv-2.dll` initialization until immediately after Frame 1 paints and uncloaks (`UncloakWindowOnce`), cutting the taskbar-to-painted-UI gap from ~2.8s to ~0.43s while keeping `DeferredMediaOpener` working for direct video launches, lazily instantiating `AvioSettingsOverlay` on first open, deduplicating `app-glyph.png` decodes via `AppBrandAssets`, and adding a `< 0.1ms` primary-instance `Mutex` check before named-pipe forwarding.
- **Subtitle Popup `Appearance` Tab Bottom Clipping:** Replaced manual child `Measure()` with full parent-chain layout invalidation (`OverlayMenuItemsPanel` → `OverlayMenuScrollViewer` → `OverlayMenuSurface` → `OverlayMenuLayer`), dynamic `MaxHeight` clamping, and scroll-offset reset on tab switch so switching from an empty `Tracks` list to `Appearance` resizes smoothly and displays all controls unclipped.
- **Fullscreen Seek Waking Hidden HUD:** Fixed `AutoHideController` so transient `PlaybackState.Buffering` triggered by `libmpv` `core-idle` during keyboard seeks no longer wakes a hidden HUD or resets idle timers, while center-click Pause/Play continues to wake the HUD.
- **Stable Volume Switch Unclickable in Tune Menu:** Stopped `ToggleButton`'s bubbling `Button.ClickEvent` from propagating to the parent menu row button so clicking either the switch or its row toggles cleanly once.

## [0.2.7] - 2026-12-22

### Fixed
- Fixed 1-frame subtitle flicker on the ANGLE rendering backend by sanitizing shared Skia OpenGL/GLES state before `libmpv` renders and isolating `libmpv` into a dedicated offscreen FBO blitted to Avalonia on UI repaints.

## [0.2.6] - 2026-12-22

### Changed
- **Executable Renamed to `AvioX.exe`:** Updated the desktop assembly output name from `AvioX.App.exe` to `AvioX.exe` (updating all `avares://AvioX/...` asset URIs, Velopack `--mainExe AvioX.exe`, and Explorer file-association refresh/cleanup on upgrade).

### Fixed
- **4K Playback & Subtitle Stability on WGL:** Switched WGL hardware decoding to copy-back (`d3d11va-copy`) to avoid `WGL_NV_DX_interop2` stalls/CPU fallbacks while preserving zero-copy `auto-safe` on ANGLE, removed unconditional `mpv_render_context_report_swap` calls that broke libmpv frame/subtitle pacing, and coalesced OpenGL redraw requests cleanly at render priority.
- **Explorer Cold-Start Black Screen:** Deferred startup and early single-instance IPC `OpenPathsAsync` dispatch until `MpvVideoView.OnOpenGlInit` finishes creating the `libmpv` OpenGL render context, with explicit redraw triggers on initialization, `FileLoaded`, and `PlaybackRestart`.

## [0.2.5] - 2026-12-22

### Added
- **Liquid Glass Floating Pills:** Upgraded floating playback, title bar, and drawer pills to a layered Liquid Glass pipeline with translucent tint, Skia backdrop vibrancy/brightness lift, and a cached SkSL `SKRuntimeEffect` optical edge-refraction shader (with automatic fallback on WGL and ANGLE).
- **Standalone Auto-Hiding `Prev / Next` Pill:** Extracted `Previous` / `Next` track controls into their own `GlassSurface` pill beside the circular `Play/Pause` pill, automatically hiding the entire pill when no multi-item playlist is active.
- **About Runtime Stack Badges, Links & In-App Licenses Viewer:** Added `.NET 11`, `C# 15`, and `Avalonia 12.2` pill badges alongside `libmpv: <version>`, a brand-matched blue version pill, **GitHub Repo** / **Release Notes** links, and a scrollable in-app **Third-Party Licenses** viewer in Settings → About.

### Changed & Fixed
- **Upgrade to `.NET 11` & `C# 15`:** Migrated all projects, CI/release workflows, and ReadyToRun publishing to `net11.0` and `C# 15`.
- **Crisp Inter v4.1 Static TrueType (`.ttf`) Typography:** Replaced `Avalonia.Fonts.Inter` with official bundled static **Inter v4.1 `.ttf`** weights, enabled `UseLayoutRounding="True"`, and set `TextHintingMode="None"` with `SubpixelAntialias` on opaque surfaces (`Antialias` on translucent glass pills over video) for natural proportions at 96 DPI, crisp Vietnamese diacritics, and aligned tabular timestamps.
- **Light Mode Idle Canvas & Settings Polish:** Fixed Light mode Idle canvas to `#F4F4F6` (switching to `#000000` only during active playback) and streamlined the Settings sidebar and About layout.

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
