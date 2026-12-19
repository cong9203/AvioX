# Technical Decisions (ADR Log)

## ADR-001: .NET 10 + Avalonia UI 12.2.2 (Desktop)
- **Status:** Accepted
- **Context:** AvioX targets Windows 10/11 desktops with modern GPU-composited UI overlays over 4K HDR10 video, clean C# productivity, and low startup overhead.
- **Decision:** Standardize on **.NET 10** (`net10.0`) and **Avalonia UI 12.2.2** (`Avalonia.Desktop`), leveraging native `BackdropEffect` blur and `[GeneratedStyledProperty]` source generators.
- **Consequences:** Direct GPU compositing over `OpenGlControlBase`, zero WPF airspace limitations, and modern C# 14 / .NET 10 performance.

## ADR-002: `libmpv` via Thin `[LibraryImport]` P/Invoke + `OpenGlControlBase`
- **Status:** Accepted
- **Context:** Third-party `libmpv` NuGet wrappers add maintenance lag, reflection overhead, and unsafe string-command wrappers; `NativeControlHost` breaks GPU backdrop blur over video.
- **Decision:** Integrate `libmpv-2.dll` directly inside `AvioX.Media.Mpv` using source-generated `[LibraryImport]` declarations, `argv`-only `mpv_command_async`, and Avalonia's `OpenGlControlBase`.
- **Consequences:** Full control over FBO rendering, thread safety, and security; zero third-party wrapper dependencies.

## ADR-003: WGL Default + ANGLE Fallback Rendering Strategy
- **Status:** Accepted
- **Context:** Phase 2 POC benchmarks of 4K 24fps HDR10 playback with live `BackdropEffect` blur showed `WGL` achieving 0 dropped frames with lower RAM footprint and better heavy-load headroom than `ANGLE`, while `ANGLE` remains a valuable compatibility fallback for unusual GPU drivers.
- **Decision:** Default `AppSettings.RenderingBackend` to `Wgl`, configuring `Win32PlatformOptions.RenderingMode` as `[Wgl, AngleEgl, Software]` (or `[AngleEgl, Wgl, Software]` when `Angle` is selected), overridable via `--backend=wgl|angle`. Never retry `StartWithClassicDesktopLifetime` twice in-process.
- **Consequences:** Optimal default performance with seamless driver fallback handled natively by Avalonia.

## ADR-004: Zero-Theme Base (`Monochrome Cinema`)
- **Status:** Accepted
- **Context:** Stock UI kits (`FluentTheme`, `Fluent2`, `Simple`, `FluentAvalonia`) load large unused control templates and opinionated accent colors that clash with a minimalist cinema aesthetic.
- **Decision:** Use zero Avalonia theme packages. Author lightweight, strictly monochrome `ControlTheme` definitions and tokens under `AvioX.App/DesignSystem/`.
- **Consequences:** Smaller memory footprint, complete visual control, and strict adherence to monochrome luminance hierarchy.

## ADR-005: GNU General Public License v3.0 (GPL-3.0)
- **Status:** Accepted
- **Context:** AvioX dynamically integrates with GPL-compatible `libmpv` builds and aims to remain free and open-source software (private repository until `v0.1.0`).
- **Decision:** License the entire repository under **GPL-3.0**.
- **Consequences:** Clean license compatibility with GPL `libmpv` distributions and strong copyleft protection.

## ADR-006: xUnit v3 on Microsoft.Testing.Platform
- **Status:** Accepted
- **Context:** .NET 10 natively supports `Microsoft.Testing.Platform` (MTP), removing legacy VSTest host overhead.
- **Decision:** Use `xunit.v3` with `<OutputType>Exe</OutputType>`, `<UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>`, and `global.json` `"test": { "runner": "Microsoft.Testing.Platform" }`.
- **Consequences:** Fast, standalone executable test runs via `dotnet test --solution AvioX.sln` and direct binary invocation.

## ADR-007: Timeline Thumbnail Previews Rejected
- **Status:** Rejected (Feature Excluded)
- **Context:** Hovering over the seek bar to generate video thumbnails requires a secondary decoder pipeline, extra RAM/VRAM buffers, and disk/CPU churn.
- **Decision:** Reject timeline thumbnail previews in favor of crisp `tabular-nums` timestamp + chapter title hover pills.
- **Consequences:** Keeps RAM footprint minimal, seek latency instantaneous, and codebase focused.
