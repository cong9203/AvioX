# AvioX Architecture (`v0.4.2`)

This document describes the architecture of **AvioX**, a minimalist Windows x64 video player built on **.NET 11 (C# 15)**, **Avalonia 12.2.2 (Zero-Theme Base)**, **libmpv**, and **Velopack**.

---

## 1. Overview & Module Dependency Diagram

AvioX is designed around three core engineering principles:

1. **Strict Layer Isolation:** Pure `.NET 11` domain logic (`AvioX.Core`) has zero UI, Win32, Velopack, or `libmpv` dependencies.
2. **CI Purity:** The entire xUnit v3 test suite (**429 tests**) runs cleanly on Windows CI without `libmpv-2.dll`, network access, or live Windows Registry writes.
3. **Deterministic `< 1s` Lifecycle:** Startup avoids single-frame white flashes via DWM cloaking, and close/restart paths deterministically flush settings, tear down `libmpv`, and release single-instance IPC before exit.

```mermaid
flowchart TD
    App["AvioX.App<br/>(Avalonia 12.2.2 UI, DI Root, Win32/DWM, Velopack)"]
    Mpv["AvioX.Media.Mpv<br/>(libmpv P/Invoke, D3D11/OpenGL Host & SW Thumbnail Worker)"]
    Core["AvioX.Core<br/>(Pure .NET 11 Domain, State Machines, Storage)"]
    Tests["AvioX.Tests<br/>(xUnit v3 on Microsoft.Testing.Platform)"]

    App --> Mpv
    App --> Core
    Mpv --> Core
    Tests --> App
    Tests --> Mpv
    Tests --> Core
```

> **Boundary rule:** `AvioX.Core` MUST remain 100% pure `.NET 11` (no Avalonia, Win32, `libmpv`, or Velopack references). `AvioX.Media.Mpv` never references `AvioX.App`.

---

## 2. Project Breakdown

| Project | Path | Responsibilities |
| :--- | :--- | :--- |
| **AvioX.Core** | `src/AvioX.Core` | Pure `.NET 11` abstractions (`IMediaEngine`, `IMediaSource`, `IPlaylistService`, `IResumeStore`, `ISettingsStore`, `IUpdateService`, `IFileAssociationService`), models (`AppSettings`, `RenderingBackend`, `RenderingBackendResolver`, `StartupRequirements`, `ChapterInfo`, `MediaTrack`, `PlaybackState`, `PlaybackStatsSnapshot`, `PlaylistItem`, `ResumeEntry`, `TrackType`), state machines/controllers (`AutoHideController`, `ChapterNavigator`, `AbLoopStateMachine`, `PlaylistController`), formatters (`TimeFormatter`, `VideoBadgeFormatter`, `MediaFileFormats`, `MpvVersionFormatter`), `FileAssociationSpec`, and atomic JSON stores (`JsonSettingsStore`, `JsonPlaybackResumeStore`). |
| **AvioX.Media.Mpv** | `src/AvioX.Media.Mpv` | Source-generated `[LibraryImport]` P/Invoke bindings to `libmpv-2.dll` (`LibMpvNative`, `LibMpvTypes`, `MpvHandle`, `MpvRenderContextHandle`) covering both native `MPV_RENDER_API_TYPE_D3D11` (`mpv 0.42.0+` / Client API `2.6`) and OpenGL render contexts, `MpvMediaEngine`, `MpvOptionBuilder`, `MpvNodeParser`, `IMpvRenderHost`, and graceful `MpvLibraryNotFoundException` handling. |
| **AvioX.App** | `src/AvioX.App` | Avalonia `12.2.2` Zero-Theme Base desktop shell (`MainWindow`, floating islands, `AvioStatsOverlay`, `AvioSettingsOverlay`), Monochrome Cinema design system (`src/AvioX.App/DesignSystem/`), `MpvD3D11VideoView` (`ICompositionGpuInterop` + `CompositionDrawingSurface` + `D3D11SharedSurfacePool` + zero-dependency `D3D11NativeInterop`), intact `MpvVideoView` OpenGL/ANGLE fallback control, DI composition root (`Microsoft.Extensions.DependencyInjection 10.0.0`), `Win32WindowHelper`, `SingleInstanceIpcService`, `AppUpdateService` (`Velopack 1.2.161`), and `FileAssociationService`. |
| **AvioX.Tests** | `tests/AvioX.Tests` | xUnit v3 (`3.2.2`) test suite on `Microsoft.Testing.Platform` covering settings normalization/backward compatibility, `RenderingBackendResolverTests`, `MpvD3D11InteropTests`, `MpvOptionBuilder` initial/runtime options and audio filters, shutdown safety, `GlRenderPipelineTests`, `AutoHideController`, `ChapterNavigator`, `AbLoopStateMachine`, `PlaylistController`, `SingleInstanceIpcService`, `FileAssociationSpec`, `SettingsViewModel` update states, and app/icon/font asset integrity. |

---

## 3. Application Lifecycle (Startup, Single-Instance IPC & Atomic Close)

### Startup Sequence (`src/AvioX.App/Program.cs`)
1. **AVX2 CPU Guard First:** On Windows 10 2004+ / Windows 11, `Program.cs` queries `IsProcessorFeaturePresent(PF_AVX2_INSTRUCTIONS_AVAILABLE)` (checking both CPUID and OS `XCR0` YMM state, avoiding Native AOT constant-folding of `Avx2.IsSupported` at baseline `IlcInstructionSet`), falling back to `StartupRequirements.CheckHostCpu()` (`Avx2.IsSupported || X86Base.CpuId`) on older builds. On unsupported CPUs, AvioX displays a native Win32 `MessageBoxW` error and exits cleanly with a non-zero exit code (`1`) instead of crashing with `STATUS_ILLEGAL_INSTRUCTION`.
2. **Velopack Lifecycle Hooks:** `VelopackApp.Build()` runs before IPC, Avalonia, or `libmpv` initialization. On Windows, it wires `try/catch`-guarded `OnAfterUpdateFastCallback` (`FileAssociationService.RefreshIfRegisteredSafe`) and `OnBeforeUninstallFastCallback` (`FileAssociationService.UnregisterSafe`).
3. **Single-Instance Named Pipe IPC (`SingleInstanceIpcService`):** Unless `--new-instance` is passed, AvioX performs a fast `< 0.1ms` per-user named `Mutex` check (`TryAcquirePrimaryInstanceLock`) before attempting pipe forwarding, avoiding a 250ms connect timeout on every cold start. Secondary instances forward CLI file paths (UTF-8 JSON over a `PipeOptions.CurrentUserOnly` Named Pipe) to the primary instance and exit with `0`.
4. **Settings & Rendering Backend Resolution:** `JsonSettingsStore.LoadSync()` reads `%APPDATA%\AvioX\settings.json` synchronously (migrating legacy `"Wgl"` / `0` and `"Angle"` / `1` persisted values to `D3D11` so upgraded users are never trapped on `ANGLE`) and resolves `RenderingBackend` via `RenderingBackendResolver.Resolve(...)` (`D3D11` default, overridable via `--backend=d3d11|angle|wgl`).
5. **Avalonia Bootstrap:** Configures `AppBuilder` with `.UsePlatformDetect()` and ordered `Win32PlatformOptions.RenderingMode`:
   - `D3D11` (default) & `ANGLE`: `[AngleEgl, Wgl, Software]` (ANGLE enables Avalonia `12.2.2` `ICompositionGpuInterop` D3D11 shared-texture import and allows zero-restart runtime fallback to `MpvVideoView`)
   - `WGL`: `[Wgl, AngleEgl, Software]`

### Anti-Flash Startup & Atomic Close (`src/AvioX.App/Views/MainWindow.axaml.cs`)
- **Startup:** `Win32WindowHelper.ApplyInitialThemeBackground`, `ApplyImmersiveDarkMode` (`DWMWA_USE_IMMERSIVE_DARK_MODE`), and `SetCloaked(this, true)` (`DWMWA_CLOAK`) run as soon as the native handle is available (guarded by `!_initialUncloakCompleted && !_shutdownPrepared`). `AvioSettingsOverlay` is instantiated lazily on first open, `AppBrandAssets` caches a single shared `app-glyph.png` bitmap, `AngleShaderBlobCache` preloads persisted ANGLE EGL shader blobs off the UI thread and hooks `eglSetBlobCacheFuncsANDROID` on Frame 1 (`av_libglesv2.dll`) to eliminate repeat ~2.5s FXC (`D3DCompile`) stalls on `LiquidGlassSingle.sksl`, and both `GlassSurface` and `MpvD3D11VideoView` (`ID3D11Device` + `libmpv-2.dll` background initialization) defer until right after `MainWindow` paints Frame 1 and uncloaks (`UncloakWindowOnce`). On direct video launch, `MpvD3D11VideoView` allocates shared textures directly at target pixel size, renders `libmpv` off the UI thread, and queues Video Frame 1 before releasing `GlassSurface` deferral.
- **Atomic Close:** `OnClosing` immediately cloaks `MainWindow` via `SetCloaked(this, true)` before calling `PrepareShutdownOnce()`, making the window vanish as one unit with zero empty-canvas beat.
- **Deterministic Teardown:** `PrepareShutdownOnce()` stops UI timers, closes overlays, captures an immutable `ResumeEntry` snapshot on the UI thread, calls `IMpvRenderHost.BeginShutdown()` (sending async `stop`/`quit` + `mpv_wakeup`), and saves resume state off the UI `SynchronizationContext` with a bounded timeout. `App.OnDesktopExit` disposes the DI `ServiceProvider` off-context within a bounded `900ms` window after `MpvVideoView.OnOpenGlDeinit` releases `mpv_render_context` synchronously on the GL thread.
- **Backend & Update Restarts:** Both `MainWindow.RestartApplication()` (WGL ↔ ANGLE switch) and `MainWindow.PrepareForUpdateRestart()` (Velopack update apply) synchronously flush pending Settings text edits, cloak `MainWindow`, run `PrepareShutdownOnce()`, and dispose `SingleInstanceIpcService` before relaunching (`ProcessStartInfo.ArgumentList` for backend restart; `UpdateManager.ApplyUpdatesAndRestart` for updates).

---

## 4. Media Playback & Rendering Pipeline

- **Native D3D11 Compositor Bridge (Default — `src/AvioX.App/Controls/MpvD3D11VideoView.cs`):**
  - Renders `libmpv` directly via **`MPV_RENDER_API_TYPE_D3D11`** (`mpv 0.42.0+` / Client API `2.6`) on an adapter-LUID-matched `ID3D11Device` (`D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_VIDEO_SUPPORT`, zero external DirectX NuGet packages via `[LibraryImport]` + `unsafe` COM vtable calls in `D3D11NativeInterop.cs`) with zero-copy `d3d11va` (`hwdec=auto-safe`).
  - Double-buffers shared `DXGI_FORMAT_R8G8B8A8_UNORM` textures (`D3D11SharedSurfacePool.cs`) synchronized with `IDXGIKeyedMutex` (NT handle preferred via `D3D11TextureNtHandle`, falling back to `D3D11TextureGlobalSharedHandle`), imported into Avalonia `12.2.2` via `ICompositionGpuInterop` and presented into `CompositionDrawingSurface` + `CompositionSurfaceVisual` (`ElementComposition.SetElementChildVisual`).
  - **Zero Airspace + Liquid Glass:** `CompositionSurfaceVisual` draws directly into Avalonia's Skia `SKCanvas` (identical compositor path to `OpenGlControlBase`), invalidating dirty rects on every `UpdateWithKeyedMutexAsync` so `LiquidGlassAvaloniaUI` (`BackdropEffect`) blurs and refracts live video.
  - **Idle RAM Release & Atomic Teardown:** Releases shared 4K textures when returning to the idle canvas (`SetMediaActive(false)` / `ReleaseIdleSurfaces()`) and tears down in strict reverse order (visual -> surface -> bounded drain of imported images -> `mpv_render_context_free` -> D3D11 context/device).
  - **Automatic In-Process Fallback to `ANGLE`:** Any D3D11 device, interop, shared-texture, keyed-mutex (`WAIT_ABANDONED` / repeated `WAIT_TIMEOUT`), or `UpdateWithKeyedMutexAsync` failure cleanly detaches `MpvD3D11VideoView`, notifies `IMpvRenderHost.NotifyBackendFallback(RenderingBackend.Angle)` and `MainWindowViewModel.UpdateActiveRenderingBackend(RenderingBackend.Angle)` (updating `AvioStatsOverlay` to `ANGLE`), and mounts `MpvVideoView` on Avalonia's already-running `AngleEgl` session with zero restart and zero black screen.
- **OpenGL/ANGLE Compositor Bridge (`src/AvioX.App/Controls/MpvVideoView.cs`):** Preserved completely intact for `--backend=angle|wgl` and automatic D3D11 fallback. Inherits from Avalonia's `OpenGlControlBase` (no `NativeControlHost`) so `GlassSurface` `BackdropEffect` blur composites cleanly over playing video. `OnOpenGlRender` synchronizes `gl.Viewport(0, 0, pixelWidth, pixelHeight)` using cached `RenderScaling` and isolates `libmpv` from Avalonia's shared swapchain framebuffer:
  - **`GlRenderStateHelper`:** Resets dirty Skia GL/GLES state (raster, mask, blend, and pixel-unpack state) before `libmpv` renders and before blitting.
  - **`OffscreenVideoFbo`:** Isolates `libmpv` into a physical-viewport offscreen FBO and blits 1:1 to Avalonia's framebuffer (`glBlitFramebuffer` or textured quad fallback).
  - **`IMpvRenderHost.ShouldRenderFrame()`:** Triggers `mpv_render_context_render` only on `MPV_RENDER_UPDATE_FRAME`, FBO create/resize, or explicit redraw (`Initialize`/`FileLoaded`/`PlaybackRestart`).
  - **Hardware Decoding Mapping:** `D3D11` and `ANGLE` use zero-copy `auto-safe` (`d3d11va`); `WGL` uses copy-back `d3d11va-copy` to avoid `WGL_NV_DX_interop2` stalls.
- **Decoupled `libmpv` Engine (`src/AvioX.Media.Mpv/MpvMediaEngine.cs`):**
  - Strictly invokes `libmpv` commands via structured `argv` arrays (`mpv_command_async`) — never command strings.
  - Runs a dedicated background `mpv_wait_event` thread (`AvioX.MpvEvents`) observing playback state, `time-pos` (throttled/coalesced), `duration`, `volume`, `mute`, `speed`, `track-list`, `chapter-list`, `video-params/*` (resolution & HDR metadata), `media-title`, and `hwdec-current`.
- **Startup vs. Runtime Options (`src/AvioX.Media.Mpv/MpvOptionBuilder.cs`):**
  - Startup options configure `vo=libmpv`, `ao=wasapi`, local-first demuxer memory limits (`48MiB`/`16MiB`), `hwdec`, HDR-to-SDR tone mapping, subtitles, `volume-max`, and initial `af` when `EnableStableVolume` is enabled.
  - Runtime updates apply non-destructive properties via `BuildRuntimeProperties(...)` and toggle **Stable Volume** live using labeled filter commands: `["af", "add", "@stablevol:lavfi=[dynaudnorm=f=150:g=15]"]` and `["af", "remove", "@stablevol"]`.
- **Chapters & A–B Loop:**
  - `MpvNodeParser.ParseChapters` maps `chapter-list` into `IReadOnlyList<ChapterInfo>`. `ChapterNavigator` handles `PgUp`/`PgDn` chapter jumping (with a `1.5s` restart tolerance).
  - `AbLoopStateMachine` manages the `Off → PointASet → Active → Off` cycle (with `B <= A` swap/guard) wired to `IMediaEngine.SetAbLoopAsync` (`ab-loop-a` / `ab-loop-b`), resetting automatically on media load or stop.

---

## 5. UI Architecture & Windows 11 Framing

- **Zero-Theme Base & Monochrome Cinema (`src/AvioX.App/DesignSystem/`):** No Avalonia `Fluent`, `Fluent2`, `Simple`, or third-party theme kits. All tokens (`Colors.axaml`, `Typography.axaml`, `Spacing.axaml`) and control themes live in `DesignSystem/`. Typography uses bundled external static **Inter v4.1** TrueType (`.ttf`) fonts (`avares://AvioX/Assets/Fonts#Inter`) with `UseLayoutRounding="True"`, `TextHintingMode="None"`, `TextRenderingMode="SubpixelAntialias"` on opaque surfaces (`Antialias` on translucent `GlassSurface` pills over video), and `FontFeatures="+tnum"` on timestamps, badges, and progress readouts. Icons use AvioX's zero-dependency **`AvioIcon`** control backed by official **Phosphor Icons (`@phosphor-icons/core` v2.1.1, Bold & Fill weights, MIT)** `256×256` SVG path geometries (`PhosphorIconPaths`) with lazy `StreamGeometry` caching (always-`Fill` transport & volume icons, `Bold` default UI icons, and `Bold → Fill` active-state swaps on Pin, Playlist `queue`, Shuffle, and Repeat). Semantic color exceptions are strictly limited to Windows close-button hover (`#FFE81123`), the About version pill (`#286DEC`), and the **Volume Boost (`100%–150%`)** warning red slider zone (`VolumeBoostTrackBrush` / `VolumeBoostFillBrush`).
- **Liquid Glass Pipeline (`GlassSurface` & Shared `LiquidGlassContainer`):** `Program.cs` configures `.UseLiquidGlassDefaults(256 MiB)` to eliminate Skia Ganesh GPU texture eviction thrashing over `MpvD3D11VideoView`. `AvioPlaybackIsland` consolidates its 4–5 Row 1 pills into a single detachable `LiquidGlassContainer` (`MergeRadius = 0`, `CustomShapes`, `UseExternalBackdrop = true`) so the entire bottom bar executes 1 backdrop snapshot and 1 blur chain per frame instead of 4–5, while `TitleBarIsland`, `AvioStatsOverlay`, and transient overlays use compact-halo `LiquidGlassSurface` (`RefractionDistance = 0.050`, `CornerSmoothing = 0.0`, single-pass `GlassShadow`, island-scoped `RequiresFullOpacityHandling`).
- **Floating Islands & Controls (`src/AvioX.App/Views/Controls/`):**
  - `AvioTitleBarIsland`: App glyph, title, live `HW`/`SW`, speed, resolution, and `HDR` badges (hidden when idle), window chrome, and a subtle monochrome update-available dot on the Settings button.
  - `AvioPlaybackIsland` & `AvioSeekSlider`: Full-width detached, clean borderless unified-white seekbar (across Dark & Light modes) rendering chapter tick markers, hover timestamp + chapter tooltips, and A–B loop range/endpoint highlights, above modular `GlassSurface` transport, volume (with red `100%–150%` Volume Boost zone when enabled), Tune (`Stable Volume`, `Volume Boost`, `Playback Speed`, `Audio Track`), and 2-tab Subtitle (`Tracks` | `Appearance` with per-video `sub-scale` & `sub-pos` preserving native `.ass` styling) popups.
  - `TopLeftOverlayStack`: Stacks `AvioStatsOverlay` and the transient top-left Liquid Glass OSD (`GlassSurface`, zero idle blur when hidden) with an `8px` gap and zero overlap.
  - `AvioPlaylistDrawer`: Slide-out playlist panel docked strictly between the title bar and playback island.
  - `AvioSettingsOverlay`: Centered in-app two-column modal (`MaxWidth="780"`, `MaxHeight="560"`, responsive down to `640×480`, lazily instantiated on first open) with `"Settings"` top-left, 4 primary sidebar tabs + bottom-pinned **About**, right-side active tab header + close button, section headers above rounded grouped cards with 1px hairline row dividers across all 5 tabs, inline single-row **Transparency** (`Off` | `Clear` | `Default` | `Frosted`), Volume Boost toggle switch, VSync-animated `AvioSegmentedPill` selectors, transition-suppressed `.switch` toggles on open/tab-switch, **Auto-check for updates** toggle, and the **Updates** card with conditional `.spinning` `AvioIcon` (`Kind="SpinnerGap"`) and monochrome determinate/indeterminate progress bar.
  - **Blur-Preserving Auto-Hide:** `AutoHideController` drives idle and pointer-exit auto-hide; `GlassSurface` retains live `BackdropEffect` during fade-out and detaches blur (`BackdropEffect = null`) once `Opacity == 0` (via `MainWindowViewModel.IsControlsBlurActive` + `230ms` detach timer) or when `EnableLiveBlur` is disabled.
- **Windows 11 Framing (`src/AvioX.App/Services/Win32WindowHelper.cs`):** Uses `WindowDecorations="Full"`, `ExtendClientAreaToDecorationsHint="True"`, and `ExtendClientAreaTitleBarHeightHint="-1"` with `OffScreenMargin` applied to `RootGrid.Margin` when `Maximized`. Explicitly manages `DWMWA_WINDOW_CORNER_PREFERENCE` (`Round` in `Normal`, `DoNotRound` in `Maximized`/`FullScreen`), native `WM_SYSCOMMAND` zoom animations, and temporary `DWMWA_TRANSITIONS_FORCEDISABLED` during fullscreen transitions (`110ms` settle timer) to eliminate intermediate frame flicker.
- **Dual Icon Mapping (`src/AvioX.App/Assets/`):**
  - `app.ico`: Executable icon, `MainWindow.Icon`, Taskbar, Start Menu shortcuts, and Velopack Setup.
  - `app-glyph.png`: Transparent in-app glyph (TitleBar, Idle Canvas, Settings → About).
  - `app-file.ico`: 7-frame transparent PNG-encoded ICO (`16–256 px`) staged next to `AvioX.exe` for Explorer video file associations.

---

## 6. Storage, Auto-Updates & Explorer Integration

- **Isolated User Data:**
  - `%APPDATA%\AvioX\settings.json`: Atomic temp-file-and-replace persistence via `JsonSettingsStore` with corrupted-file recovery and backward-compatible schema deserialization (in `0.3.1`, mapping legacy `"Transparent"` / `1` to `GlassTransparencyMode.Clear`, defaulting missing `AutoCheckForUpdates` to `true`, and safely ignoring unknown/legacy properties such as `MaxVolumePercent`).
  - `%LOCALAPPDATA%\AvioX\resume.json`: Atomic 200-entry LRU persistence via `JsonPlaybackResumeStore` (`< 5s` and `>= 95%` smart playback thresholds, plus per-video `SubtitleScalePercent` and `SubtitlePosition` overrides preserved independently of position completion).
  - `%LOCALAPPDATA%\AvioX\angle-shader-cache\`: Bounded persistent `EGL_ANDROID_blob_cache` shader binary store (`AngleShaderBlobCache`) populated via `eglSetBlobCacheFuncsANDROID` on Avalonia's loaded `av_libglesv2.dll`.
- **Velopack Auto-Updates (`src/AvioX.App/Services/AppUpdateService.cs`):**
  - Queries public GitHub Releases (`https://github.com/cong9203/AvioX`) via `GithubSource` with zero embedded tokens.
  - Runs one silent, non-blocking background check after `MainWindow` uncloaks when `AppSettings.AutoCheckForUpdates` is enabled (silently staying `Idle` on network/HTTP errors; surfacing a subtle dot badge only when a newer version is available).
  - Manual checks in Settings → About promote any in-flight background check to interactive immediately (guaranteeing the spinner always shows) and drive a clean state machine (`Idle`, `Checking`, `UpToDate`, `UpdateAvailable`, `Downloading` `0–69%`, `Preparing` `70%+` verification/staging with indeterminate monochrome progress, `ReadyToRestart`, `NotInstalled`, `Error`) marshaled onto `Dispatcher.UIThread` when a UI dispatcher is active.
- **Explorer Video File Associations (`src/AvioX.App/Services/FileAssociationService.cs` & `FileAssociationSpec.cs`):**
  - Manages `HKCU` registration (zero UAC required) for 10 video extensions (`.mp4`, `.mkv`, `.avi`, `.mov`, `.webm`, `.wmv`, `.m4v`, `.flv`, `.ts`, `.m2ts`) using `AvioX.VideoFile` ProgID, `app-file.ico,0`, `Applications\AvioX.exe`, `Software\AvioX\Capabilities`, `RegisteredApplications\AvioX`, and `OpenWithProgids`, followed by `SHChangeNotify(SHCNE_ASSOCCHANGED)`.
  - Toggled anytime in **Settings → General → Video File Associations**, refreshed on Velopack updates if registered, and removed cleanly on uninstall.

---

## 7. Build, Packaging & CI/CD

- **Continuous Integration (`.github/workflows/ci.yml`):** Runs on `push` and `pull_request` to `main` (`windows-latest`, `.NET 11`): `dotnet restore`, `dotnet format AvioX.sln --verify-no-changes`, `dotnet build AvioX.sln -c Release`, and `dotnet test --solution AvioX.sln -c Release` — zero `libmpv-2.dll` required.
- **Tag Release Pipeline (`.github/workflows/release.yml`):** Triggered on `v*.*.*` tags (or manual `workflow_dispatch`):
  1. Validates tag version matches `<Version>` in `Directory.Build.props`.
  2. Runs format, Release build, and full xUnit v3 test suite.
  3. Downloads the pinned `shinchiro/mpv-winbuild-cmake` `x86_64-v3` (AVX2) archive, verifies its exact **SHA-256** checksum, and extracts `libmpv-2.dll`.
  4. Publishes `win-x64` self-contained with **.NET 11 Native AOT** (`-p:PublishAot=true`, default baseline `IlcInstructionSet`), strips `*.pdb` files, and stages `app.ico`, `app-file.ico`, `THIRD-PARTY-NOTICES.txt`, `LICENSE`, and `libmpv-2.dll`.
  5. Installs `vpk` (`1.2.161`), fetches prior release assets for delta generation (best-effort), runs `vpk pack`, and generates `dist/SHA256SUMS.txt` (excluding itself).
  6. Extracts the matching `## [<version>]` section from `docs/CHANGELOG.md` into `dist/release-notes.md` and publishes Velopack assets (`*Setup.exe`, `*.nupkg`, `releases.win.json`, `RELEASES`, `SHA256SUMS.txt`) to GitHub Releases.
- **Local Release Script (`scripts/publish-release.ps1`):** Mirrors the same Native AOT publish, `.pdb` strip, staging, `vpk pack`, and `SHA256SUMS.txt` pipeline locally.
