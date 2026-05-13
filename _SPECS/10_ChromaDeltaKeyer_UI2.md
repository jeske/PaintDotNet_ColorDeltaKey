# SPEC-DeltaKeyUI: UI Plan & Algorithm Improvements

**Status:** Draft
**Last Updated:** 2026-05-12
**Parent:** SPEC-DeltaKeyPlugin

## Overview

Improvements to the Color Delta Key plugin based on initial testing: the default thresholds are too tweaky compared to DaVinci Resolve's Delta Keyer which "just works" on first click. This spec covers two changes: an interactive sample-point UI that auto-calibrates the algorithm, and algorithm improvements that use the actual sampled color (not just the channel) for better default results.

## UI Plan

### Crosshair Sample Point

Use a `DoubleVectorProperty` to place a draggable crosshair on the thumbnail preview. This is the primary interaction — the user drags the crosshair onto the background color they want to remove.

- Default position: (0, 0) — upper-left corner, which is almost always background in green screen images
- On every crosshair move, read the pixel at those canvas coordinates from the source bitmap
- Display the sampled color as a label: `"Sampled: #48C034"` (web hex format)
- Auto-detect the dominant channel (R, G, or B) from the sampled pixel
- Auto-calibrate thresholds from the image histogram (see Algorithm section below)

The R/G/B radio buttons from the original spec are removed. The crosshair sample determines the channel automatically.

### Flood Fill Seed Point

A second `DoubleVectorProperty` crosshair, only relevant in Flood Fill mode. This sets the seed point for the flood traversal.

- Default position: same as sample point initially
- Label: "Fill start point"
- Only active/meaningful when Mode is set to Flood Fill

### Control Layout

```
┌─────────────────────────────────────────────┐
│  [Thumbnail Preview with crosshair(s)]      │
│                                             │
│  Sampled: #48C034  (detected: Green)        │
│                                             │
│  Mode:         [Full Image ▼]               │
│  Tolerance:    ──────●────── 30             │
│                                             │
│  ☐ Preserve Detail                          │
│     Sensitivity: ──────●────── 50           │
│                                             │
│  ☐ Spill Suppression                        │
│     Strength:    ──────●────── 50           │
│                                             │
│  ☐ Highlight Spill Pixels                   │
│                                             │
│  Flood Threshold: ──────●────── 10          │
│     (only when Mode = Flood Fill)           │
│                                             │
│              [OK]  [Cancel]                 │
└─────────────────────────────────────────────┘
```

The "Sampled" label updates live as the crosshair moves. The hex color and detected channel give the user immediate feedback that they've picked the right area.

### Property Declarations

```csharp
// pseudocode — property list

enum PropertyNames {
    SamplePoint,        // DoubleVectorProperty — crosshair on thumbnail
    FloodSeedPoint,     // DoubleVectorProperty — second crosshair, flood mode only
    Mode,               // StaticListChoiceProperty — Full Image / Flood Fill
    Tolerance,          // Int32Property 0-100, default 30
    PreserveDetail,     // BooleanProperty, default false
    DetailSensitivity,  // Int32Property 0-100, default 50
    SpillSuppression,   // BooleanProperty, default false
    SpillStrength,      // Int32Property 0-100, default 50
    HighlightSpill,     // BooleanProperty, default false
    FloodThreshold,     // Int32Property 0-100, default 10
}
```

## Algorithm Improvements

### Use Actual Sampled Color, Not Just Channel

The original spec uses only the dominant channel: `delta = green - max(red, blue)`. This ignores the actual intensity of the sampled screen color, forcing the user to manually tune thresholds for every image.

The improved algorithm uses the sampled pixel to calibrate:

```
// pseudocode — improved delta computation

ColorBgra32 sampleColor = ReadPixel(samplePoint);

// Determine dominant channel from sample
int domChannel = IndexOfMax(sampleColor.R, sampleColor.G, sampleColor.B);

// Compute balance: weighted blend of the two non-dominant channels
// instead of harsh max(other1, other2)
float ComputeDelta(ColorBgra32 pixel, int domChannel, float balance) {
    float channels[3] = { pixel.R / 255f, pixel.G / 255f, pixel.B / 255f };
    float dom = channels[domChannel];
    float other1 = channels[(domChannel + 1) % 3];
    float other2 = channels[(domChannel + 2) % 3];

    float reference = other1 * balance + other2 * (1f - balance);
    return dom - reference;
}
```

Default `balance` is 0.5 (equal weight to both non-dominant channels). This produces smoother alpha gradients than `max()` because it doesn't jump between whichever non-dominant channel happens to be larger at each pixel.

### Auto-Calibrate Thresholds from Image Histogram

On every crosshair move (in `OnSetToken`), scan the image and build a histogram of delta values for the detected channel:

```
// pseudocode — auto-calibration

ColorBgra32 sample = ReadPixel(samplePoint);
int domChannel = IndexOfMax(sample.R, sample.G, sample.B);

// Compute deltas for all pixels
List<float> positiveDeltas = new();
foreach (pixel in sourceImage) {
    float delta = ComputeDelta(pixel, domChannel, 0.5f);
    if (delta > 0) positiveDeltas.Add(delta);
}

// Sort and pick percentile-based thresholds
positiveDeltas.Sort();

// cleanBlack: low percentile — shadows live here
float autoCleanBlack = positiveDeltas[positiveDeltas.Count * 5 / 100];

// cleanWhite: high percentile — pure screen lives above here
float autoCleanWhite = positiveDeltas[positiveDeltas.Count * 85 / 100];
```

The Tolerance slider then acts as a single multiplier that scales both thresholds together, so the user has one knob to turn instead of two. At the default value, the auto-calibrated thresholds are used directly.

### Gain from Sample Color

The sampled pixel's actual delta value tells us the expected maximum delta for "pure screen" in this image. Use it to normalize:

```
// pseudocode — gain normalization

float sampleDelta = ComputeDelta(sampleColor, domChannel, 0.5f);
float gain = 1.0f / Max(sampleDelta, 0.01f);

// Per-pixel: normalize delta to 0-1 range relative to the sample
float normalizedDelta = ComputeDelta(pixel, domChannel, 0.5f) * gain;
float alpha = 1.0f - Smoothstep(cleanBlack, cleanWhite, normalizedDelta);
```

This means a dim green screen and a bright green screen both produce normalized deltas in the same range, so the same threshold defaults work for both. This is what makes Resolve's Delta Keyer "just work" — the eyedropper sample implicitly calibrates the gain.

### Performance Note

The histogram scan runs in `OnSetToken`, which is called on every slider/crosshair change. For a 4K image (~8M pixels), a single-pass delta histogram is a few milliseconds on modern hardware. No optimization needed for v1. If it becomes noticeable, subsample (every 4th pixel) — the histogram shape won't change meaningfully.

## Implementation Notes

- The "Sampled: #48C034 (detected: Green)" label is a read-only `StringProperty` or a label control. Need to verify if IndirectUI supports updating a label's text from `OnSetToken`. If not, fall back to showing the sampled color as a disabled color wheel property.
- `DoubleVectorProperty` coordinates are in canvas space (0.0–1.0 normalized or pixel coordinates — need to verify from API docs).
- The balance parameter (0.5 default) could be exposed as an advanced slider later but should not be in v1 UI. Keep it simple.