# Changelog

All notable changes to **AvioX** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.0-alpha.1] - Unreleased

### Added
- Initialized 4-project `.NET 10` solution (`AvioX.Core`, `AvioX.Media.Mpv`, `AvioX.App`, `AvioX.Tests`) with Central Package Management (`Directory.Packages.props`).
- Added GPL-3.0 `LICENSE`, foundational documentation (`README.md`, `AGENTS.md`, `ARCHITECTURE.md`, `DESIGN_SYSTEM.md`, `TECHNICAL_DECISIONS.md`, `PROGRESS.md`, `CHANGELOG.md`), `.editorconfig`, `global.json`, and Windows GitHub Actions CI workflow.
- Implemented pure `.NET 10` domain contracts in `AvioX.Core`, full 20-option `AppSettings` schema with normalization, `LocalFileSource` / `StreamUrlSource` validation, and atomic `JsonSettingsStore` with corrupted-file recovery.
- Added `AvioX.Media.Mpv` project scaffold with `IMpvRenderHost` contract.
- Built Zero-Theme Base **Monochrome Cinema** design system (`Colors.axaml`, `Typography.axaml`, `Spacing.axaml`, `Icons.axaml`, `GlassSurface` with `BackdropEffect` blur lifecycle, and custom `Window`/`Button` control themes).
- Built bootable frameless Full-Bleed `MainWindow` with native Windows 11 snap/resize support, floating glass title bar island, DI composition root, and `WGL`/`ANGLE` startup backend selection (`--backend=wgl|angle`).
- Added `AvioX.Tests` xUnit v3 test suite running on `Microsoft.Testing.Platform`.
