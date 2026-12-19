# Monochrome Cinema — Design System

**Monochrome Cinema** is AvioX's bespoke, Zero-Theme Base visual system. It removes all saturated brand accents so the cinema frame itself is the only source of color on screen.

## 1. Core Principles

1. **Full-Bleed Canvas + Floating Islands:** The video frame occupies 100% of the window bounds. Chrome floats in translucent monochrome islands that auto-hide during playback.
2. **Strictly Monochrome Luminance:** Zero blue, purple, green, or neon accents. Interactive hierarchy is conveyed purely through neutral grayscale contrast, hairline borders, and subtle elevation.
3. **Zero-Theme Base:** Built directly on Avalonia 12.2.2 primitives and custom `ControlTheme` definitions under `src/AvioX.App/DesignSystem/` — no Fluent, Fluent2, or Simple theme dictionaries.

## 2. Color Tokens (`DesignSystem/Tokens/Colors.axaml`)

### Dark Theme (Default)
| Token | Value | Usage |
| :--- | :--- | :--- |
| `CanvasBackgroundBrush` | `#0B0B0C` | Full-bleed idle canvas background |
| `GlassSurfaceBrush` | `#B8161618` | Translucent floating island fill (when live blur is enabled) |
| `GlassSurfaceSolidBrush` | `#F0161618` | Opaque fallback fill (when live blur is disabled) |
| `SurfaceElevatedBrush` | `#1C1C1F` | Menus, popovers, dialogs |
| `BorderHairlineBrush` | `#1FFFFFFF` | 1px subtle floating island hairline border |
| `BorderSubtleBrush` | `#14FFFFFF` | Dividers and muted outlines |
| `TextPrimaryBrush` | `#F4F4F5` | Primary titles, active icons, key labels |
| `TextSecondaryBrush` | `#A1A1AA` | Secondary captions, inactive controls |
| `TextMutedBrush` | `#71717A` | Idle prompts, metadata, disabled states |
| `ControlHoverBrush` | `#1AFFFFFF` | Hover fill on chrome buttons |
| `ControlPressedBrush` | `#2EFFFFFF` | Pressed fill on chrome buttons |
| `CloseHoverBrush` | `#33FFFFFF` | Monochrome emphasized hover for window close |

### Light Theme
| Token | Value | Usage |
| :--- | :--- | :--- |
| `CanvasBackgroundBrush` | `#F4F4F5` | Idle canvas background in Light mode |
| `GlassSurfaceBrush` | `#CCF8F8FA` | Translucent light floating island fill |
| `GlassSurfaceSolidBrush` | `#F5F8F8FA` | Opaque fallback fill when blur is off |
| `SurfaceElevatedBrush` | `#FFFFFF` | Elevated cards and popovers |
| `BorderHairlineBrush` | `#1F000000` | 1px dark hairline border |
| `BorderSubtleBrush` | `#12000000` | Subtle dividers |
| `TextPrimaryBrush` | `#111113` | Primary text and icons |
| `TextSecondaryBrush` | `#52525B` | Secondary text |
| `TextMutedBrush` | `#71717A` | Muted cues |
| `ControlHoverBrush` | `#12000000` | Hover fill |
| `ControlPressedBrush` | `#22000000` | Pressed fill |
| `CloseHoverBrush` | `#26000000` | Monochrome close button hover |

## 3. Typography (`DesignSystem/Tokens/Typography.axaml`)

- **UI Font Stack (`FontUi`):** `Inter, Segoe UI, Arial` (graceful system fallback until embedded `.ttf` assets are bundled).
- **Monospace Font Stack (`FontMono`):** `JetBrains Mono, Cascadia Mono, Consolas` with OpenType `tnum` (`tabular-nums`) for jitter-free playback timestamps and seek indicators.
- **Type Scale:**
  - `FontSizeXs`: `11` (badges, micro-metadata)
  - `FontSizeSm`: `12` (secondary labels, timestamps)
  - `FontSizeMd`: `13` (default UI body, title bar)
  - `FontSizeLg`: `16` (section headers)
  - `FontSizeXl`: `24` (idle AvioX wordmark)

## 4. Spacing, Radii & Elevation (`DesignSystem/Tokens/Spacing.axaml`)

- **4px Grid:** `Space1 = 4`, `Space2 = 8`, `Space3 = 12`, `Space4 = 16`, `Space5 = 20`, `Space6 = 24`, `Space8 = 32`.
- **Corner Radii:**
  - `RadiusIsland`: `16` (floating title bar, transport bar, drawers)
  - `RadiusControl`: `10` (buttons, inputs, menu rows)
  - `RadiusPill`: `999` (chips, badges, pill buttons)
- **Elevation:** Soft neutral ambient shadow (`0 8 24 0 #48000000`) on floating islands.

## 5. Icons (`DesignSystem/Tokens/Icons.axaml`)

- Single-path `StreamGeometry` vector icons styled after **Material Symbols Rounded** on a `24x24` coordinate box (`IconPlay`, `IconPause`, `IconPlaylist`, `IconPin`, `IconSettings`, `IconMinimize`, `IconMaximize`, `IconRestore`, `IconClose`).

## 6. `GlassSurface` Blur Lifecycle (`DesignSystem/Controls/GlassSurface.cs`)

- Uses Avalonia 12.2.2 `[GeneratedStyledProperty]` for `IsBlurEnabled` (`bool`, default `true`) and `BlurRadius` (`double`, default `26.0`, target range `24–28`).
- Attaches `BlurEffect` to `BackdropEffect` **only** when `IsBlurEnabled && IsVisible && Opacity > 0`.
- When hidden (`IsVisible == false` or `Opacity <= 0`) or disabled (`IsBlurEnabled == false`), sets `BackdropEffect = null` immediately so zero GPU blur passes execute during full-bleed playback.
