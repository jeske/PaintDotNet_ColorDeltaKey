# Project Structure — Color Delta Keyer

**Purpose:** A Paint.NET 5.1 plugin that implements professional color-difference keying (chroma key / green screen removal) with continuous alpha output, spill suppression, and both RGB channel-difference and HSV hue-based computation modes.

**Primary consumers of this document:** AI coding assistants and human developers working on this codebase.

## Directory Layout

```
PaintDotNet_ColorDeltaKey/
├── ColorDeltaKeyer.slnx              # Solution file (for Roslyn / IDE)
├── nuget.config                       # NuGet config: project-local .packages/ cache
├── .gitignore
├── README.md                          # End-user documentation
├── _PROJECT_STRUCTURE.md              # This file
│
├── _SPECS/                            # Design specs and reference docs
│   ├── 1_PaintDotNet_ChromaDeltaKeyer.md   # Main algorithm & plugin spec
│   ├── 5_PaintDotNet_PluginDev.md          # Paint.NET plugin dev guide (API patterns)
│   └── 10_ChromaDeltaKeyer_UI2.md          # UI v2 spec (crosshair, auto-calibrate)
│
├── _EXTERNAL_APIS/                    # Generated API dumps (gitignored, regenerable)
│   └── ClassLibInfo/                  # Paint.NET assembly API surfaces (.api.txt)
│
├── cmd/                               # Developer scripts
│   └── dump-classlibinfo.bat          # Regenerate API dumps from Paint.NET DLLs
│
├── src/                               # Source code
│   └── ColorDeltaKeyer/               # The plugin project
│       ├── ColorDeltaKeyer.csproj     # Project file (refs Paint.NET DLLs directly)
│       ├── ColorDeltaKeyEffect.cs     # Main effect class (UI, properties, render orchestration)
│       ├── DeltaKeyerMath.cs          # Pure math: delta computation, alpha, spill suppression
│       └── FloodFillEngine.cs         # BFS flood fill traversal (produces boolean mask)
│
└── .packages/                         # Project-local NuGet package cache (gitignored)
```

## Source Files

### `ColorDeltaKeyEffect.cs` — Main Effect Class
- Inherits `PropertyBasedBitmapEffect` (Paint.NET's IndirectUI system)
- Declares all UI properties (sliders, checkboxes, crosshairs)
- `OnCreatePropertyCollection()` — property declarations + enable/disable rules
- `OnCreateConfigUI()` — labels, descriptions, control types
- `OnSetToken()` — reads property values, samples the image, computes gain, runs flood fill
- `OnRender()` — per-tile pixel loop dispatching to the math functions
- `RunAutoCalibrate()` — histogram-based threshold auto-detection

### `DeltaKeyerMath.cs` — Pure Algorithm Math
- Zero Paint.NET dependencies — just `System` and `System.Runtime.CompilerServices`
- `ComputeDeltaRgb()` — channel-difference delta (screen channel - avg of other two)
- `ComputeDeltaHsv()` — hue-distance delta with saturation gate
- `ComputeAlpha()` — maps normalized delta to alpha via cleanBlack/cleanWhite thresholds
- `SuppressSpill()` — removes screen channel excess from foreground pixels
- `HasSpill()` — quick check if a pixel has screen-channel excess
- Helper: `DetectDominantChannel()`, `RgbToHue()`, `RgbToSaturation()`

### `FloodFillEngine.cs` — Flood Fill Traversal
- 4-connected BFS starting from a seed point
- Only floods into pixels whose normalized delta exceeds the flood threshold
- Produces a `bool[,]` mask consumed by the render loop

## Key Architecture Decisions

### Plugin Base Class
`PropertyBasedBitmapEffect` — Paint.NET auto-generates the UI from declared properties. No custom dialog code needed. Live preview on every change for free.

### Delta Computation Modes
- **RGB mode:** `screenChannel - average(otherTwo)` × gain. Gain normalizes so the sampled pixel = 1.0.
- **HSV mode:** `1.0 - (hueDelta / maxHueRange)`. Hue distance from sample, with saturation gate for achromatic pixels.

Both produce a normalized delta in [0, 1+] where high = screen-like, fed into the same `ComputeAlpha()`.

### Alpha Computation
Simple linear ramp between two thresholds:
- `normalizedDelta >= cleanWhite` → alpha = 0 (transparent, screen removed)
- `normalizedDelta <= cleanBlack` → alpha = 1 (opaque, foreground kept)
- Between → linear interpolation

### Thread Safety
`OnRender` is called on multiple threads for different tiles. All mutable state is computed in `OnSetToken` (single-threaded) and stored as fields before rendering begins. The render loop only reads.

### Flood Fill Two-Pass Pattern
1. `OnSetToken` runs the BFS flood fill (single-threaded, full image) → stores `bool[,]` mask
2. `OnRender` checks `mask[x, y]` per pixel — only processes pixels in the flood region

## Build & Deploy

```bash
# Build (from repo root or src/ColorDeltaKeyer)
dotnet build

# Deploy (requires admin — Paint.NET is in Program Files)
copy /Y src\ColorDeltaKeyer\bin\Debug\net9.0-windows\ColorDeltaKeyer.dll "C:\Program Files\paint.net\Effects\"

# Then restart Paint.NET — effect appears under Effects > Color > Color Delta Key
```

The csproj has a post-build copy target that auto-deploys to `$(PdnRoot)\Effects\` — but this requires running the build from an admin terminal (or Paint.NET being closed so the DLL isn't locked).

## Dependencies

- **Paint.NET 5.1+** (classic install at `C:\Program Files\paint.net`)
- **.NET 9.0** (`net9.0-windows` target framework)
- **ArtificialNecessity.CodeAnalyzers** (dev-only, for API dump generation + Roslyn analyzers)
- No NuGet packages for runtime — Paint.NET assemblies are referenced directly from the install directory

## Regenerating API Dumps

```bash
cmd\dump-classlibinfo.bat
```

Requires `dotnet restore` to have been run (so the ClassLibInfo tool is in `.packages/`). Dumps public+protected API surfaces of Paint.NET assemblies to `_EXTERNAL_APIS/ClassLibInfo/` for reference during development.