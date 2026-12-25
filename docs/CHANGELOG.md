# Changelog

All notable changes to **AvioX** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.4.2] - 2026-12-25

### Changed
- Switched Windows x64 release packaging from ReadyToRun to .NET 11 Native AOT (`PublishAot=true`), reducing install footprint from ~250 MB (235 files) to ~164 MB (6 files) and shortening cold startup time.
- Migrated settings, resume history, and single-instance IPC JSON serialization to source-generated `System.Text.Json` contexts (`JsonSerializerContext`) with zero trim/AOT warnings.
- Updated startup AVX2 detection to query `IsProcessorFeaturePresent(PF_AVX2_INSTRUCTIONS_AVAILABLE)` on Windows 10 2004+ / Windows 11 (with an `X86Base.CpuId` fallback) while keeping `IlcInstructionSet` at default baseline so unsupported CPUs still display the startup warning dialog cleanly.

## [0.4.1] - 2026-12-25

### Added
- Folder icon on the idle screen **Open Video** button, matching the title bar icon and inheriting button foreground colors across Dark and Light themes.
- Open animation for monochrome `ComboBox` dropdowns (150ms cubic ease-out opacity, subtle scale, and directional slide anchored to the opening edge, with instant synchronous close).

## [0.4.0] - 2026-12-24

### Added
- Windows media keys & flyout (SMTC), Taskbar playback controls, and auto-pause on screen lock (`Win+L`) or audio device disconnect.
- Seekbar thumbnail previews with chapter titles (toggleable in Settings).
- Hold-to-2x speed, `0`–`9` jump shortcuts, `.`/`,` frame stepping, persistent volume/mute/boost, and Smart Resume.
- Video rotation, horizontal flip, aspect ratio, and zoom.
- Drag-and-drop external subtitles, dual subtitles, audio/subtitle delay controls, `V` to toggle subtitles, and auto-lifting subtitles when the HUD is visible.

### Changed
- Switched bundled `libmpv` to `x86_64-v3` (requires a 64-bit CPU with AVX2).
- Reworked Tune and Subtitle popovers into 3-tab layouts, refined pill styles, and added a matching monochrome dropdown.

### Fixed
- Frame drops on 30fps and 60fps HDR playback (Direct3D 11).
- High GPU usage from the Liquid Glass HUD at 60fps, and out-of-sync fade-outs on the HUD and menus.

## [0.3.2] - 2026-12-24

### Changed
- Restricted single-click-to-pause on the video canvas to the middle horizontal band (excluding the top title bar/badge zone and bottom seekbar/controls zone) to prevent accidental pauses near HUD controls, even while controls are auto-hidden.
- Polished Settings visual hierarchy by removing the horizontal divider under the right-pane header, removing redundant group titles on the **About** tab, and increasing section header legibility across tabs.

### Fixed
- Fixed click-to-seek stuttering and brief Play/Pause icon flicker when clicking points on the seekbar during playback, while preserving smooth drag-scrubbing, chapter markers, and hover previews.
- Fixed toggle switches in Settings so the thumb smoothly slides between off and on positions in both Dark and Light modes.

## [0.3.1] - 2026-12-23

### Added
- **Auto-check for updates** toggle in **Settings → About** (enabled by default; skips automatic startup update checks when turned off while keeping manual checks working).
- Persistent ANGLE GPU shader blob cache (`%LOCALAPPDATA%\AvioX\angle-shader-cache\`) to eliminate repeat cold-start Liquid Glass shader compilation stalls.

### Changed
- Redesigned **Settings** into a cleaner two-column grouped-card layout with `"Settings"` at top-left, **About** pinned to the bottom of the sidebar, active tab headers on the right, section headers above rounded cards with 1px hairline row dividers, and streamlined descriptions across all five tabs.
- Moved **Transparency** to a single horizontal row and renamed the **`Transparent`** option label to **`Clear`** (`Off` | `Clear` | `Default` | `Frosted`), preserving full backward compatibility with existing `settings.json` files.

### Fixed
- Fixed the ~2-second startup and video-open freeze by persisting ANGLE shader binaries, offloading `MpvD3D11VideoView` rendering off the UI thread, skipping the throwaway `64×64` probe when media is queued, and letting the first video frame present before activating Liquid Glass.
- Fixed the missing update spinner when an update is available (promoting an in-flight startup check to interactive when the user clicks **Check for Updates** and yielding cleanly for UI paint).
- Replaced the apparent 70% download stall during Velopack verification and extraction with a live `"Verifying & preparing update…"` status, `"Preparing…"` label, and smooth monochrome indeterminate progress bar until ready to restart.

## [0.3.0] - 2026-12-23

### Added
- Native Direct3D 11 rendering backend (now the default), with automatic fallback to ANGLE and an optional `--backend` launch flag (`d3d11`, `angle`, `wgl`).
- Minimal playback stats overlay (`I` or `Tab`) showing backend, video codec and resolution, hardware decoding, HDR status, FPS, and dropped frames.
- **Volume Boost** toggle (replacing the old maximum volume setting) to allow up to 150% volume with a red boost zone on the slider, available in both Settings and the Playback & Audio menu.
- Two-tab **Subtitle** popup (`Tracks` / `Appearance`) with per-video font size and vertical position controls that preserve styled `.ass` subtitles.
- **HDR Peak Detection** toggle in Settings, applied live without reloading playback.

### Changed
- Overhauled the Liquid Glass UI with richer translucency, crisp refraction, with four transparency modes. (Thank to LiquidGlassAvaloniaUI by KaranocaVe)
- Refreshed app icons, redesigned playback OSD, and general UI polish.
- Removed the rendering backend selector from Settings.

### Performance
- Significantly faster app startup from window appearance to usable UI.
- Enabled persistent GPU shader caching to improve playback responsiveness on repeat runs.
- Lowered memory usage for local playback caching and idle screens, and reduced background UI updates when controls are hidden.

### Fixed
- Seeking in fullscreen no longer reveals hidden playback controls.
- Toggle switches in the Playback & Audio menu now respond reliably to direct clicks.
- Fixed bottom clipping in the Subtitle `Appearance` tab on videos without subtitle tracks.
- Fixed an error that could occur while closing the app.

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
