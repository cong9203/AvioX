# Releasing AvioX (Windows x64 — Velopack & Native AOT)

This guide documents how to clean, verify, publish (`win-x64` self-contained **.NET 11 Native AOT**), and package **AvioX** with **Velopack** (`vpk`), both locally and via GitHub Actions.

---

## 1. Version Source of Truth
- The single source of truth for the release version is `<Version>` in [Directory.Build.props](../Directory.Build.props) (currently `0.4.2`).
- Tag pushes matching `v*.*.*` trigger [.github/workflows/release.yml](../.github/workflows/release.yml), which verifies the tag matches `<Version>`.
- Before cutting a new release, update `<Version>` in `Directory.Build.props` and finalize the matching entry in [CHANGELOG.md](CHANGELOG.md).

---

## 2. Prerequisites (Local Packaging)
1. **.NET 11 SDK** (`global.json` / Windows x64).
2. **Velopack CLI (`vpk`):**
   ```powershell
   dotnet tool install -g vpk --version 1.2.161
   ```
3. **`libmpv-2.dll` (`win-x64` / `x86_64-v3` AVX2):**
   - Place the `shinchiro/mpv-winbuild-cmake` **`x86_64-v3`** `libmpv-2.dll` (minimum CPU: AVX2) and any companion runtime DLLs in `native/win-x64/libmpv-2.dll` (gitignored).

---

## 3. Dual Icon & User-Data Layout
- **App / Taskbar / Velopack Setup (`Assets/app.ico`):** Embedded in `AvioX.exe` and passed to `vpk pack --icon`.
- **Explorer Video File Associations (`Assets/app-file.ico`):** Staged next to `AvioX.exe` in `publish/win-x64/` and registered via `HKCU` (`AvioX.VideoFile`) by `FileAssociationService`. Refreshed automatically on Velopack updates if enabled, and cleanly removed on uninstall.
- **User Data (Isolated from Velopack Updates):**
  - Settings: `%APPDATA%\AvioX\settings.json`
  - Playback resume history: `%LOCALAPPDATA%\AvioX\resume.json`

---

## 4. Local Publish & Velopack Pack
```powershell
# Clean build/packaging folders (preserves .git/ and src/AvioX.App/Assets/)
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/clean.ps1 -NoPause

# Full local release build (format + Release build + tests + Native AOT publish + vpk pack + SHA256SUMS.txt)
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/publish-release.ps1 -NoPause

# Dry-run Native AOT publish without libmpv-2.dll or vpk
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/publish-release.ps1 -SkipTests -SkipPack -AllowMissingLibMpv -NoPause
```

`scripts/publish-release.ps1` publishes with:
- `-r win-x64 --self-contained true`
- `-p:PublishAot=true` (default baseline `IlcInstructionSet` so the startup AVX2 `MessageBoxW` guard runs on non-AVX2 CPUs)
- Strips all `*.pdb` files from `publish/win-x64/`
- Stages `app.ico`, `app-file.ico`, `THIRD-PARTY-NOTICES.txt`, `LICENSE`, and `libmpv-2.dll`
- Runs `vpk pack --packId AvioX --packTitle AvioX --packVersion <version> --mainExe AvioX.exe ...`
- Writes `dist/SHA256SUMS.txt` hashing only release artifacts (never itself)

---

## 5. Automated GitHub Actions Tag Release
Push a matching version tag (e.g., `v0.4.2`) to trigger `.github/workflows/release.yml`:
1. Validates tag matches `Directory.Build.props` `<Version>`.
2. Runs `dotnet format --verify-no-changes`, `dotnet build -c Release`, and `dotnet test -c Release`.
3. Downloads pinned `shinchiro/mpv-winbuild-cmake` `mpv-dev-x86_64-v3-*.7z` (AVX2 minimum), verifies its SHA-256 digest, and extracts `libmpv-2.dll`.
4. Publishes `win-x64` self-contained Native AOT and strips `.pdb` files.
5. Installs `vpk` (`1.2.161`), fetches previous Velopack release for deltas (best-effort; skipped gracefully on first release), packs release assets, writes `SHA256SUMS.txt`, and publishes to GitHub Releases.
