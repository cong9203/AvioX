# Changelog

All notable changes to **AvioX** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- **Stable Volume:** Added an optional audio normalization toggle (`dynaudnorm` via `libmpv`) in Settings → Audio with live toggling and backward-compatible persistence.
- **Chapter Navigation & A–B Loop:** Added `PgUp` / `PgDn` chapter jumping and `B` A–B loop cycling (`Off → A → B → Off`) with visual range/endpoint markers on the seekbar, brief status feedback pills, and updated Shortcuts documentation.
- **Rendering Backend Restart Prompt:** Added an unobtrusive inline prompt in Settings when changing between `WGL` and `ANGLE`, with `Restart Now` and `Later` actions.

### Changed
- Standardized application typography on the official **`Avalonia.Fonts.Inter`** NuGet package (`12.2.2`, with `+tnum` tabular numerals), removing all manually bundled font files and `Plus Jakarta Sans`.
- Polished Settings appearance controls (including reordered theme selector with icons: `System` – `Light` – `Dark`) and minor tooltip/shortcut refinements.

### Fixed
- Eliminated the brief white startup flash and close-button UI vanish beat using DWM cloaking and immediate atomic teardown while preserving Windows 11 native frame behavior and fast `< 1s` clean exit.

## [0.1.0] - Unreleased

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

### Changed
- Redesigned `AvioPlaybackIsland` into a 2-tier floating pill layout with a detached `AvioSeekSlider`, unclipped `JetBrains Mono` hover timestamp pill, and modular `GlassSurface` pills (circular Play/Pause, `[Prev | Next]`, `[Volume + Fixed Slider]`, `[Timestamp]`, and `[1x | Audio | Sub | Fullscreen]`).
- Migrated all UI icons in `Icons.axaml` from Material Symbols to **Phosphor Icons** (`256×256` viewBox) rendered via a new `AvioIcon` control for exact horizontal/vertical centering and inherited foreground updates.
- Replaced native Win32 `<Popup>` Speed, Audio, and Subtitle menus with in-window `GlassSurface` overlay menus with live `BackdropEffect` blur, clean rounded corners, and `Esc` / outside-click dismissal.
- Reduced `AvioTitleBarIsland` corner radius to `12px` and upgraded TitleBar, Settings About, and Idle Canvas `app.png` rendering to `HighQuality` `ImageBrush` borders with zero corner-border gaps.

### Fixed
- **CRITICAL:** Fixed the active-playback shutdown deadlock when closing `MainWindow` by adding `.ConfigureAwait(false)` across `JsonPlaybackResumeStore` (including async `FileStream` disposal), snapshotting plain resume values before offloading persistence to `Task.Run`, adding `IMpvRenderHost.BeginShutdown()` for early async `libmpv` `stop`/`quit`/`mpv_wakeup`, and bounding `MpvHandle` and `ServiceProvider` disposal off the UI `SynchronizationContext`.
- Fixed invisible text on active segmented pills and primary action buttons in both Dark and Light modes by removing the global `TextBlock.Foreground` override and introducing `InvertedTextBrush`.
- Fixed clipped hover timestamp tooltips on `AvioSeekSlider`.
- Added xUnit v3 regression tests (`MpvMediaEngineShutdownTests`) bringing the suite to 83 passing tests.
- Fixed rectangular blur/shadow bleed around rounded `GlassSurface` pills by clipping an inner `PART_BackdropLayer` dynamically to `CornerRadius` on resize while keeping `PART_ChromeBorder` shadows unclipped.
- Replaced native Win32 `ToolTip` popups on `MainWindow` with an in-window clamped monochrome tooltip overlay (`AvioTooltip.Text`) eliminating OpenGL flicker, white corners, and window overflow.
- Stretched `AvioPlaybackIsland` to full width (`8px` outer margins), enlarged pills to `44px` and Phosphor icons across TitleBar/Playback/Drawer/Settings, merged left transport into `[Play/Pause | Prev | Next]` (auto-hiding `Prev`/`Next` for single files), and added hover-expand/collapse animation to the Volume pill.
- Docked `AvioPlaylistDrawer` and `OverlayMenuSurface` strictly above `AvioPlaybackIsland` with zero overlap.
- Replaced TitleBar backend badge with live `HW ON` / `HW OFF` hardware decoding badge observing `libmpv`'s `hwdec-current`.
- Fixed empty `Keyboard Shortcuts` card in Settings Tab 4 by adding a Zero-Theme `ItemsControl` `ControlTheme`, added Phosphor icons to all 4 Settings sidebar tabs, and added smooth micro-animations across menus, drawer, windows, segments, switches, and volume slider.
- Added an isolated, runtime-only Temporary Live Glass & Blur Tuner (`Ctrl+Shift+G` + temporary TitleBar icon, to be removed in Brief #08) with Reset and Copy Values.
- Expanded xUnit v3 tests to 95 passing tests (`IsHardwareDecodingActiveValue`, `ShowPrevNextControls`, `HardwareDecodingLabel`, `SettingsViewModel.Shortcuts`).
- **CRITICAL:** Fixed active-playback UI/animation stutter (present even with Live Blur OFF) by correcting `MpvRenderParamType.BlockForTargetTime` from `11` to `12` (`SkipRendering` to `13`) in `LibMpvTypes.cs`, calling `mpv_render_context_report_swap`, coalescing `MainWindowViewModel` position/timestamp updates, and moving `MpvVideoView` frame dispatch to `DispatcherPriority.Normal` with cached `RenderScaling`.
- Locked finalized Light/Dark `GlassSurface` blur and opacity tokens (Blur ON & OFF) in `Colors.axaml` and `GlassSurfaceTokens.cs`, and removed the temporary Glass Tuner (`TempGlassTunerPanel`, `TempGlassTunerState`, TitleBar button, `Ctrl+Shift+G`).
- Eliminated the remaining rectangular bottom-corner bleed on `AvioTitleBarIsland` and `AvioPlaylistDrawer` by wrapping `PART_BackdropLayer` in a parent `Border` with `CornerRadius` and `ClipToBounds="True"` (also removing per-frame `RectangleGeometry` allocations on pill resize).
- Migrated all UI icons to `Material.Icons.Avalonia` (`3.0.3-nightly.3`) while keeping our Zero-Theme Base, removed `AvioIcon.cs` and `Icons.axaml`, and added high-contrast `GlassForegroundBrush` + subtle `:blur-enabled` contrast halos.
- Fixed overlay menu alignment (`1x` centered over the `1x` button; `Audio` and `Sub` docked flush to the right window edge at `8px`).
- Replaced `HW ON`/`HW OFF` with compact green `HW` and neutral gray `SW` decoding status badges.
- Fixed `SettingsWindow` Dark-mode white flash via `DWMWA_USE_IMMERSIVE_DARK_MODE` + constructor theme background initialization (keeping `Window.Opacity = 1.0`), switched Settings to pure fade-in/fade-out, made `MainWindow` open/close fade clearly visible, and fixed `.switch` toggle thumb sliding in `ToggleButton.axaml`.
- Expanded xUnit v3 test suite to 100 passing tests (`MpvRenderParamType` header values, `GlassSurfaceTokens` locked presets, `HW`/`SW` badge labels).
- Eliminated the 1-frame hollow Win32 frame flash on `SettingsWindow` open in Dark mode via `DWMWA_CLOAK` (`Win32WindowHelper.SetCloaked` with guaranteed uncloak on open/error/close) and pre-Show `DWMWA_USE_IMMERSIVE_DARK_MODE`, keeping pure `140ms` fade-in / `90ms` fade-out.
- Restored Windows 11 native DWM minimize/maximize/restore zoom animations on `MainWindow` via 64-bit safe `Win32WindowHelper.EnableNativeWindowAnimations` (`WS_CAPTION | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_SYSMENU` + `DWMWA_TRANSITIONS_FORCEDISABLED = 0`) while keeping the native titlebar hidden and maximized bounds intact.
- Fixed the `Space` key re-opening `SettingsWindow` after closing Settings by setting `Focusable="False"` on floating island/drawer/overlay buttons, clearing focus on Settings close, and handling global playback hotkeys in `RoutingStrategies.Tunnel` (`OnPreviewKeyDown`).
- Replaced native Win32 `ToolTip.Tip` on `SettingsWindow` with a shared `InWindowTooltipController` overlay (zero corner artifacts).
- Updated Dark mode Live Glass Blur preset to `BlurRadius = 35` and `SurfaceOpacity = 0.40` (`#66161618`, `BorderOpacity = 0.17`).
- Replaced the green `HW` / gray `SW` TitleBar badge with a neutral monochrome `Decoder: HW` / `Decoder: SW` pill aligned cleanly with the filename, removing unused `BadgeHw*` / `BadgeSw*` brushes.
- Split Settings Tab 4 into separate `Shortcuts` and `About` tabs (5 sidebar tabs total) and added a reusable sliding `AvioSegmentedPill` indicator (`180ms CubicEaseOut`, `TranslateTransform.X` + `Width`) for all 10 segmented selectors.
- Enlarged `AvioPlaybackIsland` pill icons (`24×24` Play/Pause, `22×22` Prev/Next/Fullscreen, `21×21` Volume/Audio/Subtitles, `13.5px SemiBold` Speed) and switched Audio Track to `MaterialIconKind.Speaker`.
- Expanded xUnit v3 test suite to 105 passing tests (`Decoder: HW`/`SW` labels, Dark Live Blur `35px`/`0.40` tokens, and 5-tab `SettingsViewModel` navigation).
- Restored Windows 11 rounded corners (`DWMWA_WINDOW_CORNER_PREFERENCE`: `DWMWCP_ROUND` in Normal, `DWMWCP_DONOTROUND` in Maximized/FullScreen) and native DWM minimize/maximize/restore zoom animations via `WM_SYSCOMMAND` (`SC_MINIMIZE`/`SC_MAXIMIZE`/`SC_RESTORE`) with zero native titlebar.
- Upgraded `SettingsWindow` open/close transitions to smooth full-window Win32 layered alpha fades (`190ms CubicEaseOut` / `140ms CubicEaseIn`) with bounded fallback timers and native rest state (`ClearLayeredWindow`).
- Rebuilt `AvioSegmentedPill` indicator sliding on VSync `RequestAnimationFrame` (`180ms CubicEaseOut`, guarded by `_rafPending`/`_animationGeneration`) so all segmented pills—including Theme switching—glide smoothly without snapping or washed-out text.
- Fixed concentric `44×44` / `36×36` Volume button geometry and switched muted glyph to centered `MaterialIconKind.VolumeOff`; updated Audio Track to `MaterialIconKind.VolumeSource` and Speed button to `MaterialIconKind.PlaySpeed` with dynamic `"Speed (Xx)"` tooltip.
- Added 3 live-toggleable monochrome TitleBar badges (`Video Speed: Xx`, `SD`/`HD`/`FHD`/`2K`/`4K`, and HDR-only `HDR`), expanding `AppSettings` from 20 to 23 backward-compatible properties with a new `"Title Bar Badges"` card in Settings → General and orientation-normalized `VideoBadgeFormatter` in `AvioX.Core`.
- Expanded xUnit v3 test suite to 142 passing tests (including portrait/ultrawide resolution tiers, HDR detection, and legacy 20-property JSON backward compatibility).
- **CRITICAL Visual Fix:** Eliminated the ~7–8px white outer non-client border on `MainWindow` by switching to Avalonia 12.2.2's native `WindowDecorations="Full"` + `ExtendClientAreaToDecorationsHint="True"` + `ExtendClientAreaTitleBarHeightHint="-1"`, removing manual `GWL_STYLE` mutation from `Win32WindowHelper.EnableNativeWindowAnimations`, and applying `OffScreenMargin` to `RootGrid.Margin` when `Maximized` — preserving Windows 11 rounded corners, flush maximized edges, zero native titlebar, and native DWM zoom animations.
- Sharpened UI text rendering across `MainWindow` and `SettingsWindow` by removing offscreen-bitmap `DropShadowEffect` from `TextBlock.glass-legible`, enabling `UseLayoutRounding="True"` and `TextOptions.TextHintingMode="Strong"`, using `SubpixelAntialias` on opaque surfaces (`SettingsWindow`, Idle Canvas), and using `Antialias` on translucent `GlassSurface` pills and tooltips.
- Enlarged the TitleBar app icon to `28×28` (`CornerRadius="7"`) with a subtle monochrome drop shadow (`BoxShadow="0 2 6 0 #45000000"`).
- Compacted TitleBar badges to `HW`/`SW` and `1x`/`1.25x` (removing `"Decoder: "` and `"Video Speed: "` prefixes) and hid all TitleBar badges when idle (`HasActiveMedia == false`).
- Added pointer-exit auto-hide (`150ms` debounce) to `AutoHideController` and `MainWindow` so floating islands fade out cleanly when the cursor leaves `MainWindow` during active media (dismissing tooltips and disabling hidden blur, respecting popups/drawer/slider drag) and restore immediately upon pointer re-entry.
- Sped up `SettingsWindow` open/close fades to `110ms` (`CubicEaseOut`) / `85ms` (`CubicEaseIn`) with `180ms` / `140ms` fallback timers while preserving zero-flicker cloaked first-frame reveal.
- Expanded xUnit v3 test suite to 146 passing tests (`AutoHideController` pointer-exit debounce/re-entry/hold tests, compact `"HW"`/`"SW"` and `"1x"`/`"1.25x"` badges, and idle-hidden badge visibility).
- Converted `SettingsWindow` into an in-app `AvioSettingsOverlay` modal hosted directly inside `MainWindow` (`120ms CubicEaseOut` open / `90ms CubicEaseIn` close, zero secondary Win32 HWND, responsive down to `640×480`, full input/hotkey isolation, clean `SettingsViewModel` commit/detach), and removed obsolete `SettingsWindow` files and unused Win32 cloak/layered-alpha helpers.
- Fixed the auto-hide blur-snap glitch by deferring `GlassSurface` `BackdropEffect` detachment via a `230ms` post-fade timer (`IsControlsBlurActive`) so floating islands fade out smoothly over live blur and only detach once `Opacity == 0`.
- Updated TitleBar Playlist icon to `MaterialIconKind.FormatListBulletedSquare`, synced TitleBar icon sizes (`21×21` actions, `19×19` window chrome in `34×34` hit targets), and added Windows-style red hover (`#FFE81123`) and pressed (`#FFB80D1B`) highlights with white icon foreground on the Close (`X`) button in both Dark and Light modes.
- Overhauled all Settings UI English copy (section headers, titles, concise descriptions, removed redundant descriptions, option labels `Similar`/`Auto`/`Off`, and verified `alang`/`slang` priority-order descriptions) without altering `AppSettings` schema or bindings.
- Expanded xUnit v3 test suite to 147 passing tests (adding deferred blur-detach and `IsSettingsOpen` auto-hide hold coverage).
- **CRITICAL Visual Fix:** Eliminated Fullscreen enter/exit white-bordered `(0,0)` flicker and 1–2 frame cropped/misaligned video flashes by temporarily setting `DWMWA_TRANSITIONS_FORCEDISABLED = 1` across `WindowState` transitions with a generation-guarded `110ms` settle timer (guaranteed restore to `0` on settle/error/close), pre-clearing `OffScreenMargin` when entering Fullscreen, calling `MpvVideoView.RequestImmediateRedraw()`, and syncing `gl.Viewport(0, 0, pixelWidth, pixelHeight)` inside `MpvVideoView.OnOpenGlRender`.
- Fixed the Settings toggle switch initial-off slide glitch by gating `.switch` track/thumb transitions behind `:not(.no-transitions)` in `ToggleButton.axaml` and suppressing transitions in `AvioSettingsOverlay` during `Open()`, tab switches, and `DetachViewModel()` until `DispatcherPriority.Background`.
- Upgraded typography to bundled **Plus Jakarta Sans** (`SemiBold`, `Bold`) + **Inter** (`Regular`, `Medium`, `SemiBold`, `Bold`, with `FontFeatures="+tnum"` tabular numerals on timestamps, hover tooltips, badges, and numeric readouts), verified full Vietnamese diacritics, and removed all unused `JetBrains Mono` / `FontUi` / `FontMono` references.
- Split dual app icon assets: preserved `Assets/app.png` and `Assets/app.ico` for `.exe`/Taskbar/`MainWindow.Icon`, switched TitleBar (`28×28`), Settings → About (`44×44`), and Idle Canvas (`56×56`) to transparent `Assets/app-glyph.png`, and generated multi-size transparent `Assets/app-file.ico` (`16, 24, 32, 48, 64, 128, 256 px` PNG frames) for Windows Explorer file associations.
- Expanded xUnit v3 test suite to 151 passing tests (`AppAssetsTests`).
- Promoted release version to `0.1.0` in `Directory.Build.props` (dropping `-alpha.1`) and added `.gitignore` entries for `publish/`, `dist/`, `packaging/Output/`, `native/win-x64/*.dll`, and `.vscode/`.
- Added standalone release scripts: `scripts/clean.ps1` (preserves `src/AvioX.App/Assets/`, supports `-WhatIf`/`-NoPause`) and `scripts/publish-release.ps1` (quality gates, self-contained `win-x64` publish, `.pdb` stripping, asset/`libmpv-2.dll` staging, non-colliding `ZipFile` Portable ZIP, and Inno Setup 7 `ISCC.exe` compilation).
- Added Inno Setup 7 installer script (`packaging/AvioX.iss`) with per-user/all-users support, `app.ico` Setup/shortcut icons, and opt-in Windows Explorer video file associations (`.mp4`, `.mkv`, `.avi`, `.mov`, `.webm`, `.wmv`, `.m4v`, `.flv`, `.ts`, `.m2ts`) using transparent `app-file.ico` with clean uninstall registry removal.
- Added `THIRD-PARTY-NOTICES.txt` and `docs/RELEASING.md`.
