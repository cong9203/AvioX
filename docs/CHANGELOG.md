# Changelog

All notable changes to **AvioX** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.0-alpha.1] - Unreleased

### Added
- Initialized 4-project `.NET 10` solution (`AvioX.Core`, `AvioX.Media.Mpv`, `AvioX.App`, `AvioX.Tests`) with Central Package Management (`Directory.Packages.props`).
- Added GPL-3.0 `LICENSE`, foundational documentation (`README.md`, `AGENTS.md`, `docs/ARCHITECTURE.md`, `docs/DESIGN_SYSTEM.md`, `docs/TECHNICAL_DECISIONS.md`, `docs/PROGRESS.md`, `docs/CHANGELOG.md`), `.editorconfig`, `global.json`, and Windows GitHub Actions CI workflow.
- Implemented pure `.NET 10` domain contracts in `AvioX.Core`, full 20-option `AppSettings` schema with normalization, `LocalFileSource` / `StreamUrlSource` validation, and atomic `JsonSettingsStore` with corrupted-file recovery.
- Added `AvioX.Media.Mpv` project scaffold with `IMpvRenderHost` contract.
- Built Zero-Theme Base **Monochrome Cinema** design system (`Colors.axaml`, `Typography.axaml`, `Spacing.axaml`, `Icons.axaml`, `GlassSurface` with `BackdropEffect` blur lifecycle, and custom `Window`/`Button` control themes).
- Built bootable frameless Full-Bleed `MainWindow` with native Windows 11 snap/resize support, floating glass title bar island, DI composition root, and `WGL`/`ANGLE` startup backend selection (`--backend=wgl|angle`).
- Added `AvioX.Tests` xUnit v3 test suite running on `Microsoft.Testing.Platform`.
- Implemented production `libmpv` GPU engine in `AvioX.Media.Mpv` (`[LibraryImport]` P/Invoke, `SafeHandle` lifecycle, argv-only `mpv_command_async`, background `mpv_wait_event` loop, `MpvOptionBuilder`, `MpvNodeParser`, and `MpvLibraryNotFoundException` graceful fallback).
- Added `MpvVideoView` (`OpenGlControlBase`) with DPI-aware rendering, synchronous GL-thread `OnOpenGlDeinit` teardown, and `desktop.Exit` engine disposal.
- Added custom Zero-Theme **Monochrome Cinema** controls (`AvioSeekSlider` with chapter ticks and hover timestamp tooltip, `AvioVolumeSlider`) and floating glass islands (`AvioTitleBarIsland`, `AvioPlaybackIsland` with speed/audio/subtitle popups).
- Added `Ctrl+O` open file dialog, Avalonia 12 drag-and-drop for videos and external subtitles, essential keyboard shortcuts, `PauseOnMinimize`, `FitVideoAspectRatio`, missing `libmpv-2.dll` inline guidance card, and 2.5s idle auto-hide that disables `GlassSurface` `BackdropEffect` live blur.
- Added xUnit v3 unit tests for `MpvOptionBuilder`, `TimeFormatter`, `AutoHideController`, and `MediaFileFormats`.
- Implemented playlist engine (`NaturalStringComparer`, `IMediaDirectoryScanner`, `PlaylistController` with non-repeating Shuffle, Repeat `Off`/`All`/`One`, and Prev/Next) and atomic 200-entry LRU `JsonPlaybackResumeStore` with smart `< 5s` / `>= 95%` thresholds in `AvioX.Core`.
- Added Zero-Theme monochrome `ScrollViewer`/`ScrollBar`, slide-out `AvioPlaylistDrawer` (`L` shortcut, zero blur when closed), unlocked TitleBar Playlist toggle, Prev/Next transport controls, race-free `eof-reached` auto-advance, and `AutoHideController.IsDrawerOpen` hold guard.
- Added per-user Named Pipes `SingleInstanceIpcService` forwarding secondary-instance CLI paths to the running instance (`exitCode=0`) and activating `MainWindow`.
- Added xUnit v3 tests for `NaturalStringComparer`, `PlaylistController`, `JsonPlaybackResumeStore`, and `SingleInstanceIpcService`.
- Added `ISettingsStore.ResetToDefaultsAsync`, `IMediaEngine.ApplySettingsAsync`, and `MpvOptionBuilder.BuildRuntimeProperties` for live runtime `libmpv` property updates.
- Added Zero-Theme monochrome `ToggleButton` (`.switch`), `TextBox` (explicit Dark/Light monochrome caret & selection), and segmented/nav/stepper button styles.
- Built 4-tab Monochrome Cinema `SettingsWindow` (`Ctrl+,`) and `SettingsViewModel` surfacing all 20 locked `AppSettings` properties with live theme switching, live engine/UI updates, inline Reset confirmation, and Idle Cinema Canvas polish.
- Added xUnit v3 tests for `SettingsViewModel` and `MpvOptionBuilder.BuildRuntimeProperties`.
