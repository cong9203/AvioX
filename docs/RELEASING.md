# Releasing AvioX (Windows x64)

This guide documents how to clean, verify, publish, and package **AvioX** for Windows x64 (`Portable ZIP` and `Inno Setup 7` installer).

---

## 1. Version Source of Truth
- The single source of truth for the release version is `<Version>` in [Directory.Build.props](../Directory.Build.props) (currently `0.1.0`).
- `scripts/publish-release.ps1` automatically reads `<Version>` from `Directory.Build.props` when `-Version` is not explicitly provided and propagates it to:
  - `dotnet publish` assembly/file version metadata
  - Portable ZIP filename: `dist/AvioX-<version>-win-x64-portable.zip`
  - Inno Setup 7 installer filename: `dist/AvioX-<version>-win-x64-setup.exe`
- Before cutting a new release, update `<Version>` in `Directory.Build.props` and add a matching release heading in [CHANGELOG.md](CHANGELOG.md).

---

## 2. Prerequisites
1. **.NET 10 SDK** (`global.json` / Windows x64).
2. **`libmpv-2.dll` (win-x64):**
   - Place `libmpv-2.dll` (and any companion runtime DLLs required by your build, if any) in `native/win-x64/libmpv-2.dll`.
   - `native/win-x64/*.dll` is gitignored so native binaries are never committed and CI remains green without `libmpv-2.dll`.
3. **Inno Setup 7** (`ISCC.exe`):
   - Install **Inno Setup 7** from [jrsoftware.org/isinfo.php](https://jrsoftware.org/isinfo.php).
   - `scripts/publish-release.ps1` automatically probes `PATH`, `%LOCALAPPDATA%\Programs\Inno Setup 7\`, `C:\Program Files (x86)\Inno Setup 7\`, `C:\Program Files\Inno Setup 7\`, and Windows Uninstall/App Paths registry keys (with Inno Setup 6 as fallback).

---

## 3. Dual Icon & User-Data Layout
- **App / Taskbar / Setup / Shortcuts (`Assets/app.ico`):** Black rounded-square icon embedded in `AvioX.App.exe`, used for `MainWindow.Icon`, Taskbar, Start Menu/Desktop shortcuts, Add/Remove Programs, and the Inno Setup wizard.
- **Explorer Video File Associations (`Assets/app-file.ico`):** 7-frame transparent PNG-compressed ICO (`16, 24, 32, 48, 64, 128, 256 px`) registered as `DefaultIcon` for `AvioX.VideoFile` (`.mp4`, `.mkv`, `.avi`, `.mov`, `.webm`, `.wmv`, `.m4v`, `.flv`, `.ts`, `.m2ts`).
- **User Data (Install-Dir Safe):**
  - Settings: `%APPDATA%\AvioX\settings.json`
  - Playback resume history: `%LOCALAPPDATA%\AvioX\resume.json`
  - AvioX never writes to `Program Files` or the portable application directory.

---

## 4. Cleaning Build & Packaging Artifacts
Use [scripts/clean.ps1](../scripts/clean.ps1) to remove `bin/`, `obj/`, `publish/`, `dist/`, `packaging/Output/`, and `TestResults/` while strictly preserving `.git/` and `src/AvioX.App/Assets/`:

```powershell
# Preview what would be deleted without removing anything
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/clean.ps1 -WhatIf -NoPause

# Clean build and packaging outputs
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/clean.ps1
```

---

## 5. Building a Release (Portable ZIP + Inno Setup 7 Installer)
Run [scripts/publish-release.ps1](../scripts/publish-release.ps1):

```powershell
# Full release build (format + Release build + xUnit v3 tests + win-x64 self-contained publish + Portable ZIP + Inno Setup 7)
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/publish-release.ps1

# Automated / CI-friendly run (no pause on error)
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/publish-release.ps1 -NoPause

# Optional parameters
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/publish-release.ps1 `
    -Version 0.1.0 `
    -SelfContained:$true `
    -LibMpvPath "D:\path\to\libmpv-2.dll" `
    -SkipTests `
    -SkipInstaller `
    -NoPause
```

### Script Behavior
- **Self-Contained Default (`-SelfContained:$true`):** Publishes a standalone `win-x64` folder (`PublishSingleFile=false` for full Avalonia SkiaSharp / HarfBuzzSharp / `libmpv-2.dll` compatibility) requiring zero pre-installed `.NET 10` runtime on end-user PCs. Pass `-SelfContained:$false` for a smaller framework-dependent package.
- **Symbol Stripping:** All `*.pdb` files are removed from `publish/win-x64/`.
- **Staging:** Copies `app.ico`, `app-file.ico`, `THIRD-PARTY-NOTICES.txt`, `LICENSE`, and `libmpv-2.dll` (plus companion DLLs if present) into `publish/win-x64/`.
- **Non-Colliding Outputs:** Both the Portable ZIP and the Inno Setup `.exe` automatically append `-2`, `-3`, etc. if an artifact with the same filename already exists in `dist/`, preventing accidental overwrites.
- **Missing `libmpv-2.dll` Guard:** Fails loudly by default so incomplete release packages are never shipped accidentally (use `-AllowMissingLibMpv` only for dry-run packaging tests).

---

## 6. Post-Build Smoke-Test Checklist
Before publishing artifacts:
1. Launch `publish/win-x64/AvioX.App.exe --new-instance --backend=wgl` and `--backend=angle`; verify clean startup, zero white border, rounded corners in `Normal` state, and `< 1s` clean exit (`exitCode=0`, `0` lingering processes).
2. Extract `dist/AvioX-<version>-win-x64-portable.zip` to a clean folder (including a path with spaces/Unicode) and verify playback of a video file with spaces and Vietnamese characters in its filename.
3. Run `dist/AvioX-<version>-win-x64-setup.exe` on a test Windows 11 machine:
   - Verify per-user install (no UAC required) and all-users install option.
   - Verify `.mp4`/`.mkv` files display the transparent `app-file.ico` glyph in Windows Explorer and open directly in AvioX on double-click.
   - Verify uninstall cleanly removes shortcuts and all registered `AvioX.VideoFile` / `Applications\AvioX.App.exe` / `RegisteredApplications` / `OpenWithProgids` entries.
