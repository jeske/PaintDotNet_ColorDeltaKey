# GUIDE-PaintDotNetPluginDev: Paint.NET 5.1 Plugin Development with dotnet CLI

**Last Updated:** 2026-05-12

## Overview

Paint.NET plugins are .NET 9.0 class library DLLs that reference Paint.NET's own assemblies directly from the install directory. There are no NuGet packages for the Paint.NET plugin SDK — you point your csproj at the DLLs in `C:\Program Files\paint.net\` (or wherever Paint.NET is installed). The output DLL gets dropped into Paint.NET's `Effects` folder and is loaded on startup.

This guide covers the `BitmapEffect` (CPU, per-pixel) plugin type, which is what you need for a delta keyer. There are also `GpuEffect` / `GpuImageEffect` / `GpuDrawingEffect` types that use Direct2D — overkill for this use case.

## Project Setup

### 1. Create the project

```bash
dotnet new classlib -f net9.0-windows
```

### 2. Replace the csproj

The entire csproj needs specific settings. Replace the generated one with:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <!-- Point this at your Paint.NET install directory -->
    <!-- Classic install: -->
    <PdnRoot>C:\Program Files\paint.net</PdnRoot>
    <!-- Microsoft Store version: use the portable download instead -->
  </PropertyGroup>

  <PropertyGroup>
    <TargetFramework>net9.0-windows</TargetFramework>
    <Nullable>enable</Nullable>
    <ImportWindowsDesktopTargets>true</ImportWindowsDesktopTargets>
    <UseWindowsForms>true</UseWindowsForms>
    <UseWPF>true</UseWPF>
    <AllowUnsafeBlocks>True</AllowUnsafeBlocks>
    <ProduceReferenceAssembly>False</ProduceReferenceAssembly>
  </PropertyGroup>

  <ItemGroup>
    <!-- Reference Paint.NET assemblies directly from install dir.
         Private=False (CopyLocal=false) is critical — do NOT copy these
         to output, Paint.NET already has them loaded at runtime. -->
    <Reference Include="PaintDotNet.Base">
      <HintPath>$(PdnRoot)\PaintDotNet.Base.dll</HintPath>
      <Private>False</Private>
    </Reference>
    <Reference Include="PaintDotNet.ComponentModel">
      <HintPath>$(PdnRoot)\PaintDotNet.ComponentModel.dll</HintPath>
      <Private>False</Private>
    </Reference>
    <Reference Include="PaintDotNet.Core">
      <HintPath>$(PdnRoot)\PaintDotNet.Core.dll</HintPath>
      <Private>False</Private>
    </Reference>
    <Reference Include="PaintDotNet.Effects.Core">
      <HintPath>$(PdnRoot)\PaintDotNet.Effects.Core.dll</HintPath>
      <Private>False</Private>
    </Reference>
    <Reference Include="PaintDotNet.Fundamentals">
      <HintPath>$(PdnRoot)\PaintDotNet.Fundamentals.dll</HintPath>
      <Private>False</Private>
    </Reference>
    <Reference Include="PaintDotNet.Framework">
      <HintPath>$(PdnRoot)\PaintDotNet.Framework.dll</HintPath>
      <Private>False</Private>
    </Reference>
    <Reference Include="PaintDotNet.Primitives">
      <HintPath>$(PdnRoot)\PaintDotNet.Primitives.dll</HintPath>
      <Private>False</Private>
    </Reference>
    <Reference Include="PaintDotNet.PropertySystem">
      <HintPath>$(PdnRoot)\PaintDotNet.PropertySystem.dll</HintPath>
      <Private>False</Private>
    </Reference>
    <Reference Include="PaintDotNet.Windows">
      <HintPath>$(PdnRoot)\PaintDotNet.Windows.dll</HintPath>
      <Private>False</Private>
    </Reference>
    <Reference Include="PaintDotNet.Windows.Core">
      <HintPath>$(PdnRoot)\PaintDotNet.Windows.Core.dll</HintPath>
      <Private>False</Private>
    </Reference>
    <Reference Include="PaintDotNet.Windows.Framework">
      <HintPath>$(PdnRoot)\PaintDotNet.Windows.Framework.dll</HintPath>
      <Private>False</Private>
    </Reference>
  </ItemGroup>

  <!-- If you need GPU effects, also add: PaintDotNet.Effects.Gpu -->
</Project>
```

### 3. Build and deploy

```bash
dotnet build

# Deploy: copy your DLL to the Effects folder
# Classic install:
copy bin\Debug\net9.0-windows\DeltaKeyPlugin.dll "C:\Program Files\paint.net\Effects\"

# Store version:
copy bin\Debug\net9.0-windows\DeltaKeyPlugin.dll "%USERPROFILE%\Documents\Paint.NET App Files\Effects\"
```

Restart Paint.NET after copying. Your effect appears in the menu location you specify in the constructor.

If something goes wrong loading, check Paint.NET's `...` menu → Plugin Errors tab.

### 4. Dev cycle optimization

To avoid manual copy on every build, add a post-build step to the csproj:

```xml
<Target Name="DeployPlugin" AfterTargets="Build">
  <Copy SourceFiles="$(TargetPath)"
        DestinationFolder="$(PdnRoot)\Effects\"
        SkipUnchangedFiles="true" />
</Target>
```

Then your cycle is: edit → `dotnet build` → restart Paint.NET. Paint.NET locks the DLL at runtime, so you must close Paint.NET before building, or build to a staging folder and copy when Paint.NET is closed.

## Plugin API

### Assembly Map

The assemblies you reference and what they contain:

| Assembly | Contains |
|---|---|
| `PaintDotNet.Effects.Core` | `BitmapEffect`, `PropertyBasedBitmapEffect`, `GpuEffect`, effect base classes |
| `PaintDotNet.PropertySystem` | `PropertyCollection`, `Int32Property`, `DoubleProperty`, `BooleanProperty`, `StaticListChoiceProperty`, property types for UI |
| `PaintDotNet.Primitives` | `ColorBgra32`, `RectInt32`, `SizeInt32`, `Point2Int32`, pixel format types |
| `PaintDotNet.Core` | `IBitmapSource`, `IBitmap`, `IBitmapLock`, `RegionPtr<T>`, bitmap access |
| `PaintDotNet.Base` | Base interfaces, `IEffectEnvironment` |
| `PaintDotNet.Fundamentals` | Low-level types, math helpers |
| `PaintDotNet.Framework` | UI framework types |
| `PaintDotNet.Windows*` | Windows-specific UI, IndirectUI controls |
| `PaintDotNet.ComponentModel` | Component model infrastructure |

### The Two Effect Base Classes

**`PropertyBasedBitmapEffect`** — What you want for the delta keyer. You declare properties (sliders, dropdowns, checkboxes, color wheels) and Paint.NET auto-generates the UI using IndirectUI. You get live preview for free — every slider change re-invokes your render.

**`BitmapEffect`** — Lower level, you manage your own UI. Rarely needed.

### PropertyBasedBitmapEffect Anatomy

```csharp
using PaintDotNet;
using PaintDotNet.Effects;
using PaintDotNet.Imaging;
using PaintDotNet.PropertySystem;
using PaintDotNet.Rendering;
using System;
using System.Collections.Generic;

namespace DeltaKeyPlugin;

internal sealed class DeltaKeyEffect : PropertyBasedBitmapEffect
{
    // ── Fields set from UI properties ──
    private int cleanBlack;
    private int cleanWhite;

    // ── Constructor ──
    // Args: display name, menu icon, submenu name, options
    public DeltaKeyEffect()
        : base(
            "Delta Key",                    // Effect name in menu
            null,                           // Icon (null = default)
            "Photo",                        // Submenu under Effects
            BitmapEffectOptions.Create() with
            {
                IsConfigurable = true       // Has a UI dialog
            })
    {
    }

    // ── Property names enum ──
    // Each UI control maps to one of these
    private enum PropertyNames
    {
        CleanBlack,
        CleanWhite,
        SpillSuppression
    }

    // ── Declare UI properties ──
    // Paint.NET auto-generates sliders/controls from these
    protected override PropertyCollection OnCreatePropertyCollection()
    {
        List<Property> properties = new List<Property>()
        {
            // Int32Property(name, default, min, max)
            new Int32Property(PropertyNames.CleanBlack, 5, 0, 100),
            new Int32Property(PropertyNames.CleanWhite, 30, 0, 100),
            new Int32Property(PropertyNames.SpillSuppression, 50, 0, 100),
        };
        return new PropertyCollection(properties);
    }

    // ── Customize UI control labels and behavior ──
    // Optional: override to set labels, control types, etc.
    protected override ControlInfo OnCreateConfigUI(PropertyCollection props)
    {
        ControlInfo info = CreateDefaultConfigUI(props);

        // Set display names for each property
        info.SetPropertyControlValue(
            PropertyNames.CleanBlack,
            ControlInfoPropertyNames.DisplayName,
            "Clean Black (shadow threshold)");

        info.SetPropertyControlValue(
            PropertyNames.CleanWhite,
            ControlInfoPropertyNames.DisplayName,
            "Clean White (foreground threshold)");

        info.SetPropertyControlValue(
            PropertyNames.SpillSuppression,
            ControlInfoPropertyNames.DisplayName,
            "Spill Suppression");

        return info;
    }

    // ── Read property values when they change ──
    // Called every time the user moves a slider
    protected override void OnSetToken(PropertyBasedEffectConfigToken? newToken)
    {
        this.cleanBlack = newToken!.GetProperty<Int32Property>(
            PropertyNames.CleanBlack)!.Value;
        this.cleanWhite = newToken!.GetProperty<Int32Property>(
            PropertyNames.CleanWhite)!.Value;
        base.OnSetToken(newToken);
    }

    // ── Pre-render setup ──
    // Called once before rendering begins. Good place for global state.
    protected override void OnInitializeRenderInfo(IBitmapEffectRenderInfo renderInfo)
    {
        // Default output format is Bgra32 (sRGB, straight alpha, 8-bit)
        // For linear-light processing, use Prgba128Float instead
        base.OnInitializeRenderInfo(renderInfo);
    }

    // ── Per-tile render ──
    // Called on MULTIPLE THREADS for different tiles of the image.
    // Must be thread-safe. Read from source, write to output.
    protected override void OnRender(IBitmapEffectOutput output)
    {
        // --- Get source bitmap (the image before this effect) ---
        using IEffectInputBitmap<ColorBgra32> sourceBitmap =
            Environment.GetSourceBitmapBgra32();
        using IBitmapLock<ColorBgra32> sourceLock =
            sourceBitmap.Lock(new RectInt32(0, 0, sourceBitmap.Size));
        RegionPtr<ColorBgra32> sourceRegion = sourceLock.AsRegionPtr();

        // --- Get output tile ---
        RectInt32 outputBounds = output.Bounds;
        using IBitmapLock<ColorBgra32> outputLock = output.LockBgra32();
        RegionPtr<ColorBgra32> outputSubRegion = outputLock.AsRegionPtr();
        // OffsetView so we can use absolute x,y coordinates
        var outputRegion = outputSubRegion.OffsetView(-outputBounds.Location);

        // --- Read environment ---
        // The user's current primary color (set via color picker tool)
        ColorBgra32 primaryColor = Environment.PrimaryColor;

        // --- Per-pixel loop ---
        for (int y = outputBounds.Top; y < outputBounds.Bottom; ++y)
        {
            if (IsCancelRequested) return;

            for (int x = outputBounds.Left; x < outputBounds.Right; ++x)
            {
                ColorBgra32 src = sourceRegion[x, y];

                // YOUR ALGORITHM HERE
                // src.B, src.G, src.R, src.A are byte fields (0-255)
                // Write modified pixel to output:
                outputRegion[x, y] = src;
            }
        }
    }
}
```

### Key Types Reference

**`ColorBgra32`** — 32-bit pixel, fields: `.B`, `.G`, `.R`, `.A` (all `byte`). Note BGRA order, not RGBA. This is the standard 8-bit sRGB format.

**`ColorPrgba128Float`** — 128-bit premultiplied linear float pixel. Use if you want linear-light math (more physically correct for blending). Fields: `.R`, `.G`, `.B`, `.A` (all `float`, 0.0–1.0+).

**`RegionPtr<T>`** — 2D pixel accessor. Index with `region[x, y]` for read/write. Think of it as a 2D span.

**`RectInt32`** — Rectangle with `.Top`, `.Bottom`, `.Left`, `.Right`, `.Width`, `.Height`, `.Location` (`Point2Int32`).

**`IBitmapEffectOutput`** — The output tile you write to. `.Bounds` gives the tile rectangle. `.LockBgra32()` or `.Lock<T>()` to get write access.

**`IEffectInputBitmap<T>`** — The source image. `.Lock()` to get read access. `.Size` gives dimensions.

**`Environment`** — The effect's execution environment. Key properties:
- `.PrimaryColor` — user's current primary color (`ColorBgra32`)
- `.SecondaryColor` — user's current secondary color
- `.GetSourceBitmapBgra32()` — get the source image in Bgra32 format
- `.GetSourceBitmap<T>()` — get source in any supported pixel format
- `.Document.Size` — canvas dimensions
- `.Selection.RenderBounds` — current selection rectangle
- `.IsCancelRequested` — check in your loop, return early if true

### Property Types for UI Controls

These go in `OnCreatePropertyCollection()`:

| Property Type | UI Control | Constructor |
|---|---|---|
| `Int32Property` | Integer slider | `new Int32Property(name, default, min, max)` |
| `DoubleProperty` | Float slider | `new DoubleProperty(name, default, min, max)` |
| `BooleanProperty` | Checkbox | `new BooleanProperty(name, default)` |
| `StaticListChoiceProperty` | Dropdown | `new StaticListChoiceProperty(name, enumValues, defaultIndex)` |

For dropdowns with an enum:

```csharp
private enum ModeType { FullImage, FloodFill }

// In OnCreatePropertyCollection:
new StaticListChoiceProperty(
    PropertyNames.Mode,
    Enum.GetValues<ModeType>(),  // array of enum values
    0)                           // default index
```

Reading the dropdown value:

```csharp
// In OnSetToken:
this.mode = (ModeType)newToken!.GetProperty<StaticListChoiceProperty>(
    PropertyNames.Mode)!.Value;
```

### Accessing Primary Color

`Environment.PrimaryColor` gives you the user's currently selected primary color as a `ColorBgra32`. This is the key to the delta keyer workflow: the user selects the color picker tool, clicks the green screen to sample it, then runs your effect. The primary color tells you which channel is the screen channel.

```csharp
ColorBgra32 sample = Environment.PrimaryColor;
// Determine dominant channel
int screenChannel; // 0=B, 1=G, 2=R
if (sample.G >= sample.R && sample.G >= sample.B)
    screenChannel = 1; // Green
else if (sample.B >= sample.R && sample.B >= sample.G)
    screenChannel = 0; // Blue
else
    screenChannel = 2; // Red
```

### Thread Safety

`OnRender` is called on multiple threads concurrently for different tiles. Rules:
- Don't write to shared mutable state from `OnRender`
- Read-only access to fields set in `OnSetToken` is fine (it's called before render starts)
- Use `OnInitializeRenderInfo` or `OnSetToken` for one-time setup
- If you need global state (like a flood fill mask), compute it in `OnSetToken` and store as an immutable field

### Pre-Render Pass (for Flood Fill)

For flood fill mode, you need a global pass before tile rendering. Do this in `OnSetToken`:

```csharp
private bool[,]? floodMask;

protected override void OnSetToken(PropertyBasedEffectConfigToken? newToken)
{
    // ... read properties ...

    if (this.mode == ModeType.FloodFill)
    {
        // Compute flood mask here — runs once on UI thread
        // before OnRender is called on worker threads
        using var srcBitmap = Environment.GetSourceBitmapBgra32();
        using var srcLock = srcBitmap.Lock(
            new RectInt32(0, 0, srcBitmap.Size));
        var src = srcLock.AsRegionPtr();
        this.floodMask = ComputeFloodMask(src, srcBitmap.Size);
    }

    base.OnSetToken(newToken);
}
```

Then in `OnRender`, check `floodMask[x, y]` to decide whether to apply alpha.

## Debugging

No debugger attach needed for most work — the live preview IS your debugger. Change a slider, see the result. If pixels are wrong, the feedback is immediate.

For actual breakpoint debugging: `dotnet build`, deploy DLL, then attach a debugger to the `paintdotnet.exe` process after it loads your plugin.

## External References

- [Paint.NET Plugin API Docs](https://paintdotnet.github.io/apidocs/) — official API reference (sparse but has class listings)
- [PdnV5EffectSamples source](https://github.com/paintdotnet/PdnV5EffectSamples) — Rick Brewster's official samples, the canonical csproj reference
- [CodeLab tutorials](https://boltbait.com/pdn/CodeLab/help/tutorial/) — best narrative walkthrough of the API, even if you're not using CodeLab itself
- [CodeLab bitmap tutorial](https://boltbait.com/pdn/CodeLab/help/tutorial/bitmap/) — shows the Bgra32 per-pixel loop pattern
- [CodeLab bitmap UI tutorial](https://boltbait.com/pdn/CodeLab/help/tutorial/bitmap/ui/) — shows adding sliders, checkboxes, color wheels
- [Plugin Developer's Central forum](https://forums.getpaint.net/forum/17-plugin-developers-central/) — ask questions here
- [Plugin install docs](https://www.getpaint.net/doc/latest/InstallPlugins.html) — where DLLs go for classic vs Store installs