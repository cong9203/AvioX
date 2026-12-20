# AvioX — Development Progress

## Milestone 0 — Technical POC (Completed)
- [x] Validated 0-drop 4K 24fps HDR10 playback on Avalonia 12.2.2 + `libmpv` via `OpenGlControlBase`.
- [x] Validated real-time `BackdropEffect` Live Blur composited over playing video.
- [x] Benchmarked `WGL` vs `ANGLE` (locked `WGL` default + `ANGLE` fallback).
- [x] Locked product identity (**AvioX**, GPL-3.0), **Full-Bleed Canvas + Floating Islands** layout, **Monochrome Cinema** design system, and 4-tab 20-option Settings schema.

## Milestone 1 — Project Scaffold, Core Contracts, xUnit v3 & Monochrome Cinema Foundation (Brief #02)
- [x] Repository root configuration (`global.json`, `.gitignore`, `LICENSE` GPL-3.0, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `.github/workflows/ci.yml`).
- [x] Foundational documentation (`README.md`, `AGENTS.md`, `docs/ARCHITECTURE.md`, `docs/DESIGN_SYSTEM.md`, `docs/TECHNICAL_DECISIONS.md`, `docs/PROGRESS.md`, `docs/CHANGELOG.md`).
- [x] Pure `.NET 10` `AvioX.Core` domain models, 20-property `AppSettings` schema, abstractions (`IMediaSource`, `IMediaEngine`, `IPlaylistService`, `IResumeStore`, `ISettingsStore`), and atomic `JsonSettingsStore`.
- [x] `AvioX.Media.Mpv` scaffold (`IMpvRenderHost`).
- [x] Zero-Theme Base `AvioX.App` with **Monochrome Cinema** tokens, `GlassSurface` (`[GeneratedStyledProperty]` + clean `BackdropEffect` lifecycle), DI Composition Root, WGL/ANGLE bootstrapper, and frameless Full-Bleed `MainWindow`.
- [x] `AvioX.Tests` configured with **xUnit v3** + **Microsoft.Testing.Platform** passing all unit tests.

## Milestone 2 — `libmpv` GPU Rendering Engine & Monochrome Floating Islands (Brief #03)
- [x] Implemented thin `[LibraryImport]` P/Invoke bindings over `libmpv-2.dll` with `SafeHandle` lifecycle wrappers (`MpvHandle`, `MpvRenderContextHandle`), strict argv-only `mpv_command_async`, and dedicated background `mpv_wait_event` loop.
- [x] Implemented `MpvOptionBuilder` (local-first `48MiB`/`16MiB` demuxer RAM limits, `hwdec`, HDR-to-SDR tone mapping, `ASS/SSA` subtitles) and `MpvNodeParser` (`track-list` and `chapter-list`).
- [x] Built `MpvVideoView` (`OpenGlControlBase`) with DPI-aware rendering, minimized-viewport guards, synchronous `OnOpenGlDeinit` teardown, and `desktop.Exit` engine disposal (`< 1s` clean exit, `exitCode=0`).
- [x] Built Zero-Theme **Monochrome Cinema** controls (`AvioSeekSlider` with chapter markers and `JetBrains Mono` hover tooltip, `AvioVolumeSlider`), floating `AvioTitleBarIsland`, and `AvioPlaybackIsland` (play/pause, volume, speed, audio/subtitle popups, fullscreen, pin).
- [x] Wired `Ctrl+O` file open, Avalonia 12 `DataTransfer` drag-and-drop (video + external subtitles), keyboard shortcuts, `PauseOnMinimize`, `FitVideoAspectRatio`, missing-DLL inline guidance card, and 2.5s `AutoHideController` that detaches `BackdropEffect` live blur.
- [x] Expanded xUnit v3 test suite (`MpvOptionBuilderTests`, `TimeFormatterTests`, `AutoHideControllerTests`, `MediaFileFormatsTests`) running cleanly without `libmpv-2.dll`.

## Milestone 3 — Playlist Drawer, Auto-Folder Scan, Auto-Resume & Single-Instance IPC (Brief #04)
- [x] Implemented `NaturalStringComparer`, `RepeatMode`, `IMediaDirectoryScanner` (`FileSystemMediaDirectoryScanner`), and `PlaylistController` (`IPlaylistService`) in `AvioX.Core` with non-repeating Shuffle, Repeat (`Off`/`RepeatAll`/`RepeatOne`), and Prev/Next navigation.
- [x] Implemented atomic, thread-safe, 200-entry LRU `JsonPlaybackResumeStore` (`IResumeStore`) with smart `< 5s` / `>= 95%` / `<= 10s remaining` thresholds and corrupted-JSON recovery.
- [x] Added Zero-Theme monochrome `ScrollViewer`/`ScrollBar` and slide-out `AvioPlaylistDrawer` (`GlassSurface`, zero idle blur when closed), unlocked TitleBar Playlist toggle (`L`), and added Prev/Next transport buttons (`Alt+Left`/`Alt+Right`/`PageUp`/`PageDown`).
- [x] Wired race-free `eof-reached` auto-advance, periodic + lifecycle auto-resume saving, and `AutoHideController.IsDrawerOpen` hold guard.
- [x] Implemented per-user Named Pipes `SingleInstanceIpcService` (`PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous`) with CLI forwarding (`exitCode=0`), window activation, and clean `< 1s` shutdown.
- [x] Added xUnit v3 tests (`NaturalStringComparerTests`, `PlaylistControllerTests`, `JsonPlaybackResumeStoreTests`, `SingleInstanceIpcTests`).

## Milestone 4 — 4-Tab Monochrome Settings Window, Live Settings Apply & Final UI Polish (Brief #05)
- [x] Added `ResetToDefaultsAsync()` on `ISettingsStore`/`JsonSettingsStore`, `ApplySettingsAsync(AppSettings)` on `IMediaEngine`/`MpvMediaEngine`, and `MpvOptionBuilder.BuildRuntimeProperties(AppSettings)` for live runtime `libmpv` updates.
- [x] Built Zero-Theme monochrome form controls (`ToggleButton.axaml` pill switch, `TextBox.axaml` with explicit Dark/Light monochrome caret & selection contrast, and segmented/navigation/stepper button styles).
- [x] Built 4-tab `SettingsWindow` (`General`, `Video & HDR`, `Audio & Subtitles`, `Shortcuts & About`) and `SettingsViewModel` surfacing **20 / 20** locked `AppSettings` properties, inline 2-step Reset confirmation, and `OnClosing` text-edit flush.
- [x] Unlocked TitleBar Settings button (`Ctrl+,`), wired live Dark/Light/System theme switching, live `GlassSurface` blur & `AutoHideController` updates, single-instance transient `SettingsWindow` lifecycle, and Idle Cinema Canvas brand polish (`app.png`).
- [x] Added xUnit v3 tests (`SettingsViewModelTests`, `MpvOptionBuilderRuntimeTests`).
