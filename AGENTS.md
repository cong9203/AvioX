# AGENTS.md — Engineering Rules for AvioX

This document defines mandatory architectural, visual, security, and testing rules for every coding session in the **AvioX** repository.

## 1. Zero-Theme Base (Strictly Enforced)

- **FORBIDDEN packages:**
  - `Avalonia.Themes.Fluent`
  - `Avalonia.Themes.Fluent2`
  - `Avalonia.Themes.Simple`
  - `FluentAvalonia` (and any third-party Avalonia theme kit)
- All control templates and visual tokens MUST live under `src/AvioX.App/DesignSystem/`.
- Use Avalonia 12.2.2 `[GeneratedStyledProperty]` for custom control styled properties where appropriate.

## 2. Monochrome Cinema Visual Discipline

- **Zero saturated brand/accent colors** (no blue, purple, green, orange, or neon accents) in `Colors.axaml` or any XAML/code-behind.
- Communicate hierarchy strictly through neutral grayscale, white, and black luminance contrast, hairline borders, and subtle elevation.
- Keep `GlassSurface` blur (`BackdropEffect` with `BlurEffect`, `r=24–28`) disabled (`BackdropEffect = null`) whenever the surface is hidden, collapsed, or `EnableLiveBlur` is `false`.
- Never use `WindowDecorations="None"` / `SystemDecorations="None"` on `MainWindow`. Preserve Windows 11 native rounded corners, Aero Snap, and edge resizing via `WindowDecorations="BorderOnly"`, `ExtendClientAreaToDecorationsHint="True"`, and `ExtendClientAreaTitleBarHeightHint="-1"`.

## 3. Media Engine & Rendering Rules

- **NO `NativeControlHost`** for video rendering — video MUST render into Avalonia's GPU compositor via `OpenGlControlBase` so `BackdropEffect` live blur composites cleanly over playing video.
- **NO third-party `libmpv` NuGet wrappers** — use thin, source-generated `[LibraryImport]` P/Invoke bindings exclusively inside `src/AvioX.Media.Mpv`.
- **Rendering backend ordering:** Default to `WGL` (`[Wgl, AngleEgl, Software]`), with `ANGLE` (`[AngleEgl, Wgl, Software]`) configurable via `AppSettings.RenderingBackend` and `--backend=wgl|angle`. Never retry `StartWithClassicDesktopLifetime` twice in-process.
- **Security:**
  - Always invoke `libmpv` commands via argv-array APIs (`mpv_command_async`) — NEVER build shell/command strings (`mpv_command_string`).
  - Single-instance Named Pipes IPC MUST enforce `PipeOptions.CurrentUserOnly`.

## 4. Layer Boundaries

- `src/AvioX.Core` MUST remain 100% pure `.NET 10`: zero Avalonia, Windows-specific, or `libmpv` references.
- `src/AvioX.Media.Mpv` may reference `AvioX.Core` (and Avalonia OpenGL APIs when `OpenGlControlBase` is introduced in Brief #03), never `AvioX.App`.
- `src/AvioX.App` is the Composition Root and UI layer.

## 5. Testing & Build Hygiene

- **Testing framework:** **xUnit v3** (`xunit.v3`) running on **Microsoft.Testing.Platform** (`global.json` `"runner": "Microsoft.Testing.Platform"`). **FORBIDDEN:** legacy `xunit` v2 packages or `xunit.runner.visualstudio` VSTest fallbacks.
- **Zero-warning standard:** Every change must pass with 0 errors and 0 warnings:
  1. `dotnet format AvioX.sln --verify-no-changes`
  2. `dotnet build AvioX.sln -c Release`
  3. `dotnet test --solution AvioX.sln -c Release`
- Always manage NuGet package versions centrally in `Directory.Packages.props`.

## 6. Progress Tracking

- Always update `docs/PROGRESS.md` (and `docs/CHANGELOG.md` for notable changes) when completing a milestone or implementation brief.
