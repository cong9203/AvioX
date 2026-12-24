<p align="center">
  <img src="src/AvioX.App/Assets/app-glyph.png" alt="AvioX Logo" width="88" />
</p>

<h1 align="center">AvioX</h1>

<p align="center">
  A clean, quiet, distraction-free video player for Windows.
</p>

<p align="center">
  <a href="https://github.com/cong9203/AvioX/releases/latest"><img src="https://img.shields.io/github/v/release/cong9203/AvioX?style=plastic&logo=github&logoColor=white&label=Release&color=2563EB" alt="Latest Release" /></a>
  <a href="https://github.com/cong9203/AvioX/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/cong9203/AvioX/ci.yml?style=plastic&logo=githubactions&logoColor=white&label=CI" alt="CI" /></a>
  <img src="https://img.shields.io/badge/Windows-10%2F11%20x64-0078D4?style=plastic&logo=data%3Aimage%2Fsvg%2Bxml%3Bbase64%2CPHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZpZXdCb3g9IjAgMCAyNCAyNCIgZmlsbD0iI2ZmZiI%2BPHBhdGggZD0iTTIgMmg5LjV2OS41SDJ6bTEwLjUgMEgyMnY5LjVoLTkuNXpNMiAxMi41aDkuNVYyMkgyem0xMC41IDBIMjJWMjJoLTkuNXoiLz48L3N2Zz4%3D" alt="Windows 10/11 x64" />
  <img src="https://img.shields.io/badge/C%23-15-68217A?style=plastic&logo=data%3Aimage%2Fsvg%2Bxml%3Bbase64%2CPHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZpZXdCb3g9IjAgMCAyNCAyNCIgZmlsbD0iI2ZmZiI%2BPHBhdGggZD0iTTEyIDJMMyA3djEwbDkgNSA5LTVWN2wtOS01em0tMS4yIDE0LjJhNC4yIDQuMiAwIDEgMSAwLTguNGMxLjMgMCAyLjQuNiAzLjIgMS41bC0xLjUgMS4yYTIuMiAyLjIgMCAxIDAgMCAzbDEuNSAxLjJjLS44LjktMS45IDEuNS0zLjIgMS41em02LjctMy40aC0xLjJ2MS4yaC0xLjF2LTEuMkgxNHYtMWgxLjJ2LTEuMmgxLjF2MS4yaDEuMnYxeiIvPjwvc3ZnPg%3D%3D" alt="C# 15" />
  <img src="https://img.shields.io/badge/.NET-11-512BD4?style=plastic&logo=dotnet&logoColor=white" alt=".NET 11" />
  <img src="https://img.shields.io/badge/Avalonia%20UI-12.2-8B44AC?style=plastic&logo=data%3Aimage%2Fsvg%2Bxml%3Bbase64%2CPHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZpZXdCb3g9IjAgMCAyNCAyNCIgZmlsbD0iI2ZmZiI%2BPHBhdGggZD0iTTEyIDJMMi41IDIxaDQuMWwyLjEtNC41aDYuNmwyLjEgNC41aDQuMUwxMiAyem0tMS42IDExLjJMMTIgOS40bDEuNiAzLjhoLTMuMnoiLz48L3N2Zz4%3D" alt="Avalonia UI 12.2" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-GPL--3.0-16A34A?style=plastic&logo=gnu&logoColor=white" alt="GPL-3.0 License" /></a>
</p>

---

## Why AvioX?

Most media players clutter the screen with toolbars, bright colors, and confusing menus. **AvioX** stays out of the way so your video takes center stage. It pairs crisp, smooth 4K HDR playback with translucent floating controls that gently fade away the moment you stop moving the mouse.

## Features

- **Distraction-Free Viewing:** Edge-to-edge video canvas with floating frosted-glass controls that auto-hide while watching.
- **Themes That Match Your Setup:** Switch between **System**, **Light**, and **Dark** themes at any time.
- **Smooth Playback & HDR:** Native Direct3D 11 rendering (with automatic ANGLE fallback and optional `--backend=d3d11|angle|wgl` launch override) plays `.mp4`, `.mkv`, `.avi`, `.mov`, `.webm`, and more with hardware acceleration, natural HDR-to-SDR tone mapping, and a live **HDR Peak Detection** toggle.
- **Audio Controls:** Optional **Stable Volume** balancing keeps quiet dialogue clear without sudden loud spikes, and **Volume Boost** unlocks up to 150% volume with a clear red boost zone.
- **Chapters, Stats & A–B Loop:** Subtle chapter markers appear right on the timeline with quick jumping (`PgUp` / `PgDn`), plus an easy A–B loop (`B`) and a minimal playback stats overlay (`I` or `Tab`).
- **Subtitles & Playlists:** Drag and drop video or subtitle files, customize per-video subtitle size and vertical position without breaking styled `.ass` subtitles, auto-load matching folder episodes, remember where you left off, and toggle shuffle or repeat.
- **Clean Windows Integration:** Optional Explorer video file associations with a crisp transparent file icon, and built-in automatic updates.

## Screenshots

| Idle View | Playback (Dark) |
| :---: | :---: |
| ![AvioX Idle](docs/screenshots/idle.png) | ![AvioX Dark Playback](docs/screenshots/playback-dark.png) |

| Playback (Light) | Settings |
| :---: | :---: |
| ![AvioX Light Playback](docs/screenshots/playback-light.png) | ![AvioX Settings](docs/screenshots/settings.png) |

## System Requirements

- **OS:** Windows 10 or Windows 11 (64-bit `x64`)
- **CPU:** 64-bit x86-64 processor with **AVX2** support (Intel 4th Gen Haswell / AMD Excavator & Ryzen, or newer) — required by the bundled `libmpv` `x86_64-v3` media engine
- **GPU:** Direct3D 11–capable graphics adapter (hardware decoding via `d3d11va`)

## Install & Updates

1. Download the latest Windows x64 installer (`AvioX-win-Setup.exe`) from the [Releases](https://github.com/cong9203/AvioX/releases/latest) page.
2. Run the installer — AvioX installs cleanly for your user account with no admin prompt required.
3. Want AvioX to open `.mp4` / `.mkv` files when double-clicked? Toggle **Video File Associations** anytime in **Settings → General**.
4. **Automatic Updates:** AvioX quietly checks for updates in the background and shows a subtle dot on the Settings button when a new version is ready. You can also check manually in **Settings → About**.

> [!WARNING]
> **Windows SmartScreen notice:** Because AvioX is an independent open-source app without a paid code-signing certificate, Windows may show a **"Windows protected your PC"** prompt the first time you run the installer.
> 1. Click **More info**.
> 2. Click **Run anyway**.
>
> You can also verify the installer checksum against `SHA256SUMS.txt` on the [Releases](https://github.com/cong9203/AvioX/releases/latest) page.

## Keyboard Shortcuts

| Shortcut | Action |
| :--- | :--- |
| `Space` | Play / Pause |
| `Left` / `Right` | Seek backward / forward |
| `Up` / `Down` | Volume +5% / −5% |
| `M` | Toggle mute |
| `F` / Double-click | Toggle fullscreen |
| `I` / `Tab` | Toggle playback stats overlay |
| `PgUp` / `PgDn` | Previous / next chapter |
| `B` | Cycle A–B loop (`A → B → Off`) |
| `L` | Toggle playlist drawer |
| `Alt + Left` / `Alt + Right` | Previous / next video in playlist |
| `Ctrl + O` | Open video file |
| `Ctrl + ,` | Open / close Settings |
| `Esc` | Close popup, drawer, or exit fullscreen |

---

<details>
<summary><strong>Build from Source (Developers)</strong></summary>

Requirements: Windows 10/11 (x64, AVX2-capable CPU) and the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).

```powershell
dotnet restore AvioX.sln
dotnet format AvioX.sln --verify-no-changes
dotnet build AvioX.sln -c Release
dotnet test --solution AvioX.sln -c Release
dotnet run --project src/AvioX.App/AvioX.App.csproj
```

For release packaging (`ReadyToRun` + Velopack), see [docs/RELEASING.md](docs/RELEASING.md).
</details>

## License

AvioX is licensed under the **GNU General Public License v3.0** (`GPL-3.0`). See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) for details.
