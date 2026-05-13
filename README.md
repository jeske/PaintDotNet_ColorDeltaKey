# Color Delta Key — Paint.NET Plugin

(C)opyright 2026 by David Jeske
Released under the Apache 2.0 License for all to share.

https://github.com/jeske/PaintDotNet_ColorDeltaKey

A cinema style chroma keyer (green screen / blue screen removal) for [Paint.NET](https://getpaint.net). Unlike simple "magic wand" or flood-fill deletion tools, this plugin produces **continuous alpha** — shadows become semi-transparent, edges stay clean, and you get results comparable to DaVinci Resolve's Delta Keyer or Nuke's keying nodes.

![Color Delta Key Screenshot](Assets/Screenshots/ColorDeltaKeyer_Screencap.jpg)

## What It Does

- **Removes colored backgrounds** (green screen, blue screen, or any solid color) while preserving edge detail and shadow transparency
- **Two computation modes:**
  - **RGB** — channel-difference keying (fast, great for pure green/blue screens)
  - **HSV** — hue-based keying (better for non-standard background colors)
- **Spill suppression** — removes green/blue color bleed from foreground edges
- **Flood fill mode** — only key connected background pixels (won't accidentally remove a green shirt across the image)
- **Live preview** — all adjustments update in real-time as you drag sliders

## Installation

1. Download `ColorDeltaKeyer.dll` from the [Releases page](#)
2. Copy it to your Paint.NET Effects folder:
   - **Classic install:** `C:\Program Files\paint.net\Effects\`
   - **Store version:** `Documents\paint.net App Files\Effects\`
3. Restart Paint.NET
4. Find it under **Effects > Color > Color Delta Key**

## How To Use

### Basic Green Screen Removal

1. Open your image in Paint.NET
2. Go to **Effects > Color > Color Delta Key**
3. **Drag the crosshair** onto a solid area of your green (or blue) background
4. The background disappears! Adjust **Clean Background** slider if needed:
   - Lower = more aggressive (removes more)
   - Higher = more conservative (removes less)
5. Click **OK** to apply

### Controls

| Control | What It Does |
|---------|-------------|
| **Sample Point** | Crosshair — drag onto your background color. The algorithm auto-detects the screen channel. |
| **Delta Computation** | RGB (channel difference) or HSV (hue-based). Try HSV if RGB doesn't work well. |
| **Clean Background** | Threshold above which pixels are fully transparent (removed). Lower = more aggressive. |
| **Clean Foreground** | Threshold below which pixels are fully opaque (kept). Raise to protect foreground. |
| **Hue Tolerance** | HSV mode only — how many degrees of hue difference to consider "background". |
| **Spill Suppression** | Removes background color bleed from foreground edges. |
| **Spill Removal Strength** | How aggressively to remove spill. |
| **Highlight Affected Pixels** | Debug view — shows which pixels spill suppression would modify. |
| **Flood Fill From Target** | Only key pixels connected to the fill start point. |
| **Flood Fill Start Point** | Where the flood fill begins (only when flood fill is enabled). |
| **Flood Fill Threshold** | How screen-like a pixel must be to flood into. Higher = more selective. |
| **Auto Calibrate** | Analyzes the image histogram and sets optimal thresholds automatically. |

### Tips

- **For AI-generated images** with solid colored backgrounds: RGB mode with default settings usually works immediately. Just drag the crosshair onto the background.
- **For real green screen photos**: Start with RGB mode. If you see edge artifacts, try lowering Clean Background or raising Clean Foreground.
- **For non-green backgrounds** (e.g., solid red or unusual colors): Try HSV mode and adjust Hue Tolerance.
- **To preserve shadows**: Make sure Clean Background and Clean Foreground have a gap between them — that gap is where shadows get partial transparency.
- **Spill on skin tones**: Enable Spill Suppression at 60–80% strength to remove the green/blue tint from edges near the background.

## Requirements

- Paint.NET 5.1 or later (classic installer, not Microsoft Store version)
- Windows 10/11

## Building From Source

```bash
# Clone the repo
git clone https://github.com/ArtificialNecessity/PaintDotNet_ColorDeltaKey.git
cd PaintDotNet_ColorDeltaKey

# Restore and build
dotnet restore
dotnet build

# Deploy (admin terminal required)
copy /Y src\ColorDeltaKeyer\bin\Debug\net9.0-windows\ColorDeltaKeyer.dll "C:\Program Files\paint.net\Effects\"
```

Requires .NET 9.0 SDK and Paint.NET installed at `C:\Program Files\paint.net`.

## How It Works

The plugin implements a **color-difference (delta) keyer** — the same algorithm family used by professional video tools. Instead of comparing pixels to a reference color by Euclidean distance (which produces binary masks), it evaluates how much the screen channel dominates each pixel independently:

1. **Sample** a background pixel to determine the screen channel and calibration gain
2. **Compute delta** for every pixel: how "screen-like" is this pixel? (0 = not at all, 1 = pure screen)
3. **Map delta to alpha** via two thresholds (Clean Background / Clean Foreground) with a linear ramp between them
4. **Suppress spill** — remove excess screen color from foreground edges

This naturally maps shadows to partial transparency (the physically correct result) without any spatial analysis or edge detection.

## License

MIT

## Credits

Developed by [Artificial Necessity](https://artificialnecessity.com). Inspired by DaVinci Resolve's Delta Keyer and professional broadcast VFX keying algorithms.