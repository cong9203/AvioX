# AvioX — Minimalist Video Player

**AvioX** is a modern, minimalist desktop video player for Windows built with **.NET 10**, **Avalonia UI 12.2.2 (Zero-Theme Base)**, and **libmpv**. Designed around a **Full-Bleed Canvas + Floating Islands** layout and the **Monochrome Cinema** design system, AvioX delivers 0-drop 4K HDR10 playback with GPU-composited live backdrop blur (`BackdropEffect`) and zero visual clutter.

## Highlights

- **Full-Bleed Monochrome Cinema UI:** Pure neutral luminance hierarchy (Dark default + Light theme) with zero saturated brand accents and zero third-party UI theme packages.
- **GPU-Composited Live Blur:** Native Avalonia 12.2.2 `BackdropEffect` floating glass islands that bypass blur passes completely when hidden or disabled.
- **WGL Default + ANGLE Fallback:** Empirically tuned OpenGL rendering backend ordering (`WGL` -> `ANGLE` -> `Software`), overridable via settings or CLI (`--backend=wgl|angle`).
- **Clean 3-Layer Architecture:** Pure `.NET 10` core (`AvioX.Core`), dedicated `libmpv` integration layer (`AvioX.Media.Mpv`), and Zero-Theme Base desktop shell (`AvioX.App`).

## Solution Structure

| Project | Purpose |
| :--- | :--- |
| `src/AvioX.Core` | Pure `.NET 10` domain models, playback/playlist/settings contracts, and atomic JSON settings store. Zero UI or OS dependencies. |
| `src/AvioX.Media.Mpv` | Thin `[LibraryImport]` `libmpv` interop and OpenGL render host (`win-x64`). |
| `src/AvioX.App` | Avalonia 12.2.2 Zero-Theme Base desktop application, DI composition root, and Monochrome Cinema design system (`win-x64`). |
| `tests/AvioX.Tests` | xUnit v3 unit test suite running natively on `Microsoft.Testing.Platform`. |

## Prerequisites

- Windows 10 / 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`10.0.x`)

## Build, Format & Test

```powershell
# Restore packages
dotnet restore AvioX.sln

# Verify formatting
dotnet format AvioX.sln --verify-no-changes

# Build Release (0 errors, 0 warnings)
dotnet build AvioX.sln -c Release

# Run xUnit v3 tests (Microsoft.Testing.Platform)
dotnet test --solution AvioX.sln -c Release
```

## Running AvioX

```powershell
# Launch with persisted backend (WGL default)
dotnet run --project src/AvioX.App/AvioX.App.csproj

# Override rendering backend via CLI
dotnet run --project src/AvioX.App/AvioX.App.csproj -- --backend=wgl
dotnet run --project src/AvioX.App/AvioX.App.csproj -- --backend=angle
```

## Documentation

- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) — 3-layer architecture, rendering strategy, and security model
- [docs/DESIGN_SYSTEM.md](docs/DESIGN_SYSTEM.md) — Monochrome Cinema tokens, typography, and `GlassSurface` rules
- [docs/TECHNICAL_DECISIONS.md](docs/TECHNICAL_DECISIONS.md) — Architecture Decision Records (ADRs)
- [AGENTS.md](AGENTS.md) — Coding standards and strict engineering guardrails
- [docs/PROGRESS.md](docs/PROGRESS.md) — Milestone tracking
- [docs/CHANGELOG.md](docs/CHANGELOG.md) — Release history

## License

AvioX is licensed under the **GNU General Public License v3.0** (`GPL-3.0`). See [LICENSE](LICENSE) for details.
