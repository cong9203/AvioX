# AvioX — Development Progress

## Milestone 0 — Technical POC (Completed)
- [x] Validated 0-drop 4K 24fps HDR10 playback on Avalonia 12.2.2 + `libmpv` via `OpenGlControlBase`.
- [x] Validated real-time `BackdropEffect` Live Blur composited over playing video.
- [x] Benchmarked `WGL` vs `ANGLE` (locked `WGL` default + `ANGLE` fallback).
- [x] Locked product identity (**AvioX**, GPL-3.0), **Full-Bleed Canvas + Floating Islands** layout, **Monochrome Cinema** design system, and 4-tab 20-option Settings schema.

## Milestone 1 — Project Scaffold, Core Contracts, xUnit v3 & Monochrome Cinema Foundation (Brief #02)
- [x] Repository root configuration (`global.json`, `.gitignore`, `LICENSE` GPL-3.0, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `.github/workflows/ci.yml`).
- [x] Foundational documentation (`README.md`, `AGENTS.md`, `ARCHITECTURE.md`, `DESIGN_SYSTEM.md`, `TECHNICAL_DECISIONS.md`, `PROGRESS.md`, `CHANGELOG.md`).
- [x] Pure `.NET 10` `AvioX.Core` domain models, 20-property `AppSettings` schema, abstractions (`IMediaSource`, `IMediaEngine`, `IPlaylistService`, `IResumeStore`, `ISettingsStore`), and atomic `JsonSettingsStore`.
- [x] `AvioX.Media.Mpv` scaffold (`IMpvRenderHost`).
- [x] Zero-Theme Base `AvioX.App` with **Monochrome Cinema** tokens, `GlassSurface` (`[GeneratedStyledProperty]` + clean `BackdropEffect` lifecycle), DI Composition Root, WGL/ANGLE bootstrapper, and frameless Full-Bleed `MainWindow`.
- [x] `AvioX.Tests` configured with **xUnit v3** + **Microsoft.Testing.Platform** passing all unit tests.

## Milestone 2 — `libmpv` GPU Rendering Engine Migration (Brief #03 — Upcoming)
- [ ] Migrate verified `[LibraryImport]` P/Invoke bindings and `OpenGlControlBase` render host into `AvioX.Media.Mpv`.
- [ ] Wire `IMediaEngine` implementation and basic file playback in `AvioX.App`.
