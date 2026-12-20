# AvioX Architecture

## 1. Three-Layer Separation

AvioX enforces a strict dependency direction across three production projects and one test project:

```
AvioX.App  ──▶  AvioX.Media.Mpv  ──▶  AvioX.Core
    │                                      ▲
    └──────────────────────────────────────┘
                                           │
                                     AvioX.Tests
```

| Layer | Project | Responsibilities | Forbidden Dependencies |
| :--- | :--- | :--- | :--- |
| **Core Domain** | `src/AvioX.Core` | Domain models (`PlaybackState`, `MediaTrack`, `ChapterInfo`, `PlaylistItem`, `ResumeEntry`, `AppSettings`), abstractions (`IMediaSource`, `IMediaEngine`, `IPlaylistService`, `IResumeStore`, `ISettingsStore`), atomic `JsonSettingsStore`. | Avalonia, Win32 APIs, `libmpv`, third-party packages. |
| **Media Engine** | `src/AvioX.Media.Mpv` | Thin `[LibraryImport]` P/Invoke bindings to `libmpv-2.dll`, OpenGL FBO interop (`IMpvRenderHost` -> `OpenGlControlBase` in Brief #03), track/chapter/property observation. | `AvioX.App`, third-party `libmpv` wrappers, `NativeControlHost`. |
| **Desktop Shell** | `src/AvioX.App` | Avalonia 12.2.2 Zero-Theme Base UI, DI Composition Root (`Microsoft.Extensions.DependencyInjection`), `Monochrome Cinema` design system, `MainWindow` full-bleed canvas and floating islands. | `Avalonia.Themes.Fluent`, `Fluent2`, `Simple`, `FluentAvalonia`. |
| **Verification** | `tests/AvioX.Tests` | xUnit v3 unit tests on Microsoft.Testing.Platform validating core contracts, settings schema, JSON recovery, and media source rules. | Legacy xUnit v2 packages. |

## 2. Rendering Strategy (WGL Default + ANGLE Fallback)

Phase 2 POC benchmarks on 4K 24fps HDR10 media with real-time `BackdropEffect` blur demonstrated lower RAM usage and superior stability under heavy load with **WGL** compared to **ANGLE**.

- **Startup configuration (`Program.cs`):**
  1. Loads `AppSettings` synchronously from `%AppData%\AvioX\settings.json` before Avalonia initializes.
  2. Applies optional CLI override `--backend=wgl|angle` for testing and diagnostics.
  3. Configures `Win32PlatformOptions.RenderingMode`:
     - `RenderingBackend.Wgl` (default): `[Win32RenderingMode.Wgl, Win32RenderingMode.AngleEgl, Win32RenderingMode.Software]`
     - `RenderingBackend.Angle`: `[Win32RenderingMode.AngleEgl, Win32RenderingMode.Wgl, Win32RenderingMode.Software]`
- Avalonia's platform bootstrapper handles automatic fallback down the ordered `RenderingMode` list cleanly within a single `StartWithClassicDesktopLifetime` call.

## 3. GPU-Composited Glass & Memory Optimization

- **Full-Bleed Canvas:** `MainWindow` keeps native Windows 11 window chrome behavior (rounded corners, Aero Snap, edge resizing) via `WindowDecorations="BorderOnly"`, `ExtendClientAreaToDecorationsHint="True"`, and `ExtendClientAreaTitleBarHeightHint="-1"`.
- **Zero-Cost Hidden Blur:** `GlassSurface` attaches `BlurEffect` to `Visual.BackdropEffect` only when `IsBlurEnabled && IsVisible && Opacity > 0`. When controls auto-hide during playback or live blur is disabled in settings, `BackdropEffect` is cleared to `null`, eliminating offscreen blur passes.
- **Lean Memory Targets:**
  - Zero Avalonia Fluent/Simple theme resource dictionaries loaded into memory.
  - Timeline thumbnail preview decoding is intentionally excluded (ADR-007) to avoid secondary decoder RAM/CPU spikes.

## 4. Security & Persistence Rules

- **Atomic Settings Persistence:** `JsonSettingsStore` writes `%AppData%\AvioX\settings.json` to a sibling temp file, flushes, and atomically replaces the target via `File.Move(..., overwrite: true)`. Corrupted JSON files are recovered cleanly to normalized defaults.
- **Safe `libmpv` Invocation (Brief #03+):** All commands MUST pass structured `argv` arrays via `mpv_command_async` — never string-concatenated commands (`mpv_command_string`).
- **Single-Instance IPC (Future Brief):** Named Pipes MUST use `PipeOptions.CurrentUserOnly` to prevent cross-session/cross-user injection on Windows.
