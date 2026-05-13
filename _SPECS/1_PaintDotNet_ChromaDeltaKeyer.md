# SPEC-DeltaKeyPlugin: Color-Difference Keyer Plugin for Paint.NET

**Status:** In Progress
**Last Updated:** 2026-05-12

- [x] Project scaffolding and minimal "hello world" build verified
- [ ] Core delta keyer algorithm (full-image mode) with alpha output
- [ ] Flood-fill mode with delta keyer per-pixel math
- [ ] Spill suppression
- [ ] User-friendly UI with checkboxes and clear explanations
- [ ] Interactive preview via Paint.NET's live effect system
- [ ] Publish to Paint.NET forum

## Overview

A Paint.NET effect plugin that implements a proper color-difference (delta) keyer — the same algorithm family used by DaVinci Resolve's Delta Keyer, Nuke's built-in keyers, and professional broadcast VFX tools. This algorithm does not exist in any current Paint.NET plugin or any mainstream image editor (Photoshop, GIMP, Pixelmator, Affinity).

The core problem: every image editor implements green-screen removal as either flood-fill with Euclidean color similarity (Paint.NET's paint bucket), or color-range selection and deletion. Both produce binary masks and cannot preserve shadow transparency. The delta keyer computes continuous alpha from per-pixel channel ratios, which naturally maps shadows to partial transparency — the physically correct result.

The immediate use case is keying AI-generated images with colored backgrounds (AI image generators cannot produce proper alpha channels), but this is universally useful for any green/blue screen still image work.

## Project Details

| Item | Value |
|------|-------|
| Assembly Name | `ColorDeltaKeyer.dll` |
| Namespace | `AN.ColorDeltaKeyer` |
| Effect Name (menu) | "Color Delta Key" |
| Menu Location | Effects > Color |
| Paint.NET Install | `C:\Program Files\paint.net` |
| Deploy Target | `%USERPROFILE%\Documents\paint.net App Files\Effects\` |
| Project Path | `src/ColorDeltaKeyer` |

## Architecture / Design

### Plugin Type

Paint.NET 5.1 `PropertyBasedBitmapEffect` (CPU-based). The algorithm is trivially parallelizable per-pixel but does not benefit from Direct2D's effect graph model, and `PropertyBasedBitmapEffect` is simpler to implement and debug. A GPU port via `GpuEffect` + compute shader is a future optimization if needed, but the per-pixel math is so cheap that CPU is fine for still images.

The plugin uses Paint.NET's `IndirectUI` property system for sliders and checkboxes, which gives us live preview for free — Paint.NET re-renders the effect on every slider/checkbox change.

### Core Algorithm

The delta keyer evaluates every pixel independently based on its own channel ratios, not distance from a reference color. The screen channel selection (R/G/B) tells the algorithm which channel is the background.

```
// pseudocode — core per-pixel operation

ScreenChannel screenChannel = ScreenChannel.Green;  // from radio buttons

foreach (pixel in region) {
    float r = pixel.R / 255f;
    float g = pixel.G / 255f;
    float b = pixel.B / 255f;

    float delta;
    switch (screenChannel) {
        case Green: delta = g - Max(r, b); break;
        case Blue:  delta = b - Max(r, g); break;
        case Red:   delta = r - Max(g, b); break;
    }

    // Map delta to alpha via two thresholds (clean black / clean white)
    // delta <= cleanBlack  → alpha = 0  (fully transparent — pure screen)
    // delta >= cleanWhite  → alpha = 1  (fully opaque — pure foreground)  
    // between → linear ramp (shadows, edges, semi-transparency)
    float alpha = 1.0f - Smoothstep(cleanBlack, cleanWhite, delta);

    pixel.A = ClampToByte(alpha * 255);

    // Paint.NET uses straight alpha for layer compositing (don't premultiply)
}
```

Where `Smoothstep(edge0, edge1, x)` is the standard Hermite interpolation:

```
// pseudocode
float Smoothstep(float edge0, float edge1, float x) {
    float t = Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
    return t * t * (3f - 2f * t);
}
```

**Why this works on shadows:** A bright green pixel (50, 200, 50) has delta = (200 - 50) / 255 ≈ 0.59. A shadowed green pixel (30, 80, 30) has delta = (80 - 30) / 255 ≈ 0.20. Both are positive (green-dominant), but the shadow's lower delta maps to partial alpha through the smoothstep ramp. A foreground pixel like (180, 60, 40) has delta = (60 - 180) / 255 ≈ -0.47 — negative, so alpha = 1.0 (fully opaque). The algorithm naturally separates these cases without any spatial connectivity or reference-distance comparison.

### Two Modes: Full Image vs Flood Fill

The plugin offers two traversal modes that share the same per-pixel delta keyer math:

**Full Image (default):** Evaluate every pixel in the image/selection. Simple, fast, correct for most use cases. This is what video keyers do — process every pixel independently.

**Flood Fill:** Start from a user-clicked sample point in the image, walk outward to connected pixels using a connectivity flood. At each visited pixel, compute the delta. If delta > `floodThreshold` (i.e., this pixel looks like screen), mark it as "in the flood region" and continue walking its neighbors. Then apply the alpha smoothstep to all pixels in the flood region. This gives spatial containment — a green shirt on the other side of the image won't be keyed — while still computing proper continuous alpha within the flood region.

```
// pseudocode — flood fill traversal with delta keyer alpha

Queue<Point> queue = { samplePoint };
HashSet<Point> visited = {};
HashSet<Point> floodRegion = {};

while (queue.Count > 0) {
    Point p = queue.Dequeue();
    if (visited.Contains(p)) continue;
    visited.Add(p);

    float delta = ComputeDelta(GetPixel(p), screenChannel);
    if (delta > floodThreshold) {
        floodRegion.Add(p);
        // Enqueue 4-connected neighbors
        foreach (Point n in Neighbors4(p)) {
            if (InBounds(n) && !visited.Contains(n))
                queue.Enqueue(n);
        }
    }
}

// Now apply alpha to flood region only
foreach (Point p in floodRegion) {
    float delta = ComputeDelta(GetPixel(p), screenChannel);
    float alpha = 1.0f - Smoothstep(cleanBlack, cleanWhite, delta);
    SetAlpha(p, alpha);
}
```

The `floodThreshold` controls how aggressively the flood expands. It's conceptually separate from the cleanBlack/cleanWhite thresholds that control the alpha ramp. The flood threshold answers "is this pixel part of the screen region?" while cleanBlack/cleanWhite answer "how transparent should this screen pixel be?"

### Spill Suppression

Green/blue screen light reflects onto the foreground subject, tinting edges. After computing alpha, subtract the screen channel's excess contribution from the foreground color:

```
// pseudocode — simple spill suppression for green screen
float spillAmount = g - Max(r, b);
if (spillAmount > 0) {
    g = g - spillAmount * spillStrength;
    // Optionally redistribute: push toward neutral
    // r = r + spillAmount * spillStrength * 0.5f;
    // b = b + spillAmount * spillStrength * 0.5f;
}
```

`spillStrength` is a 0.0–1.0 slider. At 0.0, no spill correction. At 1.0, full removal of screen channel excess.

### UI Controls (IndirectUI Properties)

The UI should be approachable for users who don't understand color keying terminology. Use checkboxes with plain-English descriptions for optional features.

| Control | Type | Range | Default | Notes |
|---|---|---|---|---|
| Screen Color | Radio buttons (R / G / B) | Red, Green, Blue | Green | "Which background color are you removing?" |
| Mode | Dropdown | Full Image / Flood Fill | Full Image | Traversal strategy. |
| Tolerance | Slider (int) | 0 – 100 | 30 | Maps to cleanWhite internally. How aggressively to remove the background. |
| Preserve Detail | Checkbox | on/off | Off | "Try to preserve shadows and reflections in the removed area." When on, uses smoothstep alpha ramp (cleanBlack > 0). When off, hard binary cutoff. |
| Detail Sensitivity | Slider (int) | 0 – 100 | 50 | Only visible/active when Preserve Detail is checked. Controls cleanBlack threshold — how much shadow detail to keep. |
| Spill Suppression | Checkbox | on/off | Off | "Remove color bleed from foreground edges." |
| Spill Strength | Slider (int) | 0 – 100 | 50 | Only visible/active when Spill Suppression is checked. How aggressively to remove screen color from foreground. |
| Flood Threshold | Slider (int) | 0 – 100 | 10 | Only visible/active in Flood Fill mode. Controls flood expansion. |
| Highlight Spill Pixels | Checkbox | on/off | Off | Debug visualization: shows which foreground pixels would be modified by spill suppression, displayed as inverted/negative color so they stand out dramatically. |

Paint.NET's IndirectUI re-renders the effect live on every control change, so the user gets interactive visual feedback.

### Screen Channel Selection

The screen channel is selected via three radio buttons: Red, Green, Blue (default: Green). This is implemented as a `StaticListChoiceProperty` with an enum.

The algorithm only uses the channel identity, not a reference color. A color picker or eyedropper would be misleading — it implies the sampled color matters when it doesn't. The user just needs to answer "is this a green screen or a blue screen?" and radio buttons are the honest UI for that question.

### Paint.NET Plugin API Surface

```csharp
// Plugin class structure

internal sealed class ColorDeltaKeyEffect : PropertyBasedBitmapEffect
{
    public ColorDeltaKeyEffect()
        : base("Color Delta Key", SubmenuNames.Color, BitmapEffectOptions.Create() with { IsConfigurable = true })
    { }

    protected override PropertyCollection OnCreatePropertyCollection() { ... }
    protected override ControlInfo OnCreateConfigUI(PropertyCollection props) { ... }
    protected override void OnSetToken(PropertyBasedEffectConfigToken newToken) { ... }
    protected override void OnRender(IBitmapEffectOutput output) { ... }
}
```

### File Organization

The code is split into separate files/classes to keep each file focused:

| File | Responsibility |
|------|---------------|
| `ColorDeltaKeyEffect.cs` | Main effect class: constructor, property declarations, UI config, token reading |
| `DeltaKeyerMath.cs` | Pure static math: ComputeDelta, Smoothstep, SpillSuppress — no Paint.NET dependencies |
| `FloodFillEngine.cs` | Flood fill traversal logic, produces a boolean mask |
| `RenderEngine.cs` | The OnRender implementation: per-pixel loop applying the algorithm |

### External Dependencies & References

- [Paint.NET Plugin API Docs](https://paintdotnet.github.io/apidocs/) — official API reference
- [PdnV5EffectSamples](https://github.com/paintdotnet/PdnV5EffectSamples) — official sample plugins showing `BitmapEffect` and `GpuEffect` patterns, .csproj setup
- [CodeLab](https://boltbait.com/pdn/codelab/) — rapid prototyping environment for Paint.NET effects
- [Paint.NET Forum — Plugin Developer's Central](https://forums.getpaint.net/forum/17-plugin-developers-central/) — publishing and discussion
- [Paint.NET Forum — Plugins](https://forums.getpaint.net/forum/7-plugins-publishing-only/) — release thread goes here

### Implementation Notes

**PropertyBasedBitmapEffect vs BitmapEffect:** `PropertyBasedBitmapEffect` is the correct base class. It handles IndirectUI generation automatically from declared properties. No custom dialog needed.

**Flood fill mode and Paint.NET's tile renderer:** The full-image mode maps perfectly to Paint.NET's parallel tile rendering — each tile is independent. Flood fill is trickier because the flood must complete globally before per-pixel alpha can be applied. The flood pass runs once in `OnSetToken` (pre-render phase), storing the flood region in a boolean mask array. Then `OnRender` checks membership per-pixel. This is a standard two-pass pattern.

**Alpha output:** Paint.NET layers support per-pixel alpha natively. The effect modifies the alpha channel of the source layer in-place. The user should work on a flattened copy of their image on its own layer so the alpha result is immediately visible against the checkerboard or a background layer.

**Thread safety:** `OnRender` is called on multiple threads for different tiles. All mutable state (flood mask, parameters) must be computed in `OnSetToken` and stored as immutable fields before rendering begins.

## Open Questions

- Does Paint.NET's `IndirectUI` support conditional visibility of controls (hiding Detail Sensitivity when Preserve Detail is unchecked)? If not, the slider can be present but documented as "only used when Preserve Detail is on."
- Linear vs sRGB: should the delta computation happen in linear light or sRGB gamma space? sRGB (raw byte values) is simpler and matches what traditional broadcast keyers expect. Linear would be more physically correct for the shadow luminance mapping but requires gamma decode/encode per pixel.
- Can we get click-in-image for flood fill sample point? Paint.NET's IndirectUI may not support mouse interaction on the canvas. Alternative: use the current primary color's position or center of selection.

## Alternatives Considered

**GpuEffect with HLSL compute shader:** More complex to implement, requires Direct2D shader compilation, no perceptible benefit for still images. Could be a v2 optimization if anyone wants to use this on video frame sequences.

**Standalone application instead of plugin:** Would avoid Paint.NET API constraints but loses the interactive preview, layer compositing, and the existing user base. Plugin is the right form factor — this belongs inside an image editor.

**Port the tarheit plugin:** The existing 2008 plugin references an academic paper and may already implement color-difference keying. However, it targets the legacy `Effect` API (now deprecated in Paint.NET 5.1), is 18 years old, and its source availability is unclear. Clean-room implementation on the modern `PropertyBasedBitmapEffect` API is faster than archaeology.