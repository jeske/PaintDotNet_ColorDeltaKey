using PaintDotNet;
using PaintDotNet.Effects;
using PaintDotNet.IndirectUI;
using PaintDotNet.Imaging;
using PaintDotNet.PropertySystem;
using PaintDotNet.Rendering;
using System.Collections.Generic;

namespace AN.ColorDeltaKeyer;

/// <summary>
/// Minimal "hello world" effect to verify build + plugin loading.
/// Will be replaced with the full delta keyer implementation.
/// </summary>
public sealed class ColorDeltaKeyEffect : PropertyBasedBitmapEffect
{
    public ColorDeltaKeyEffect()
        : base(
            "Color Delta Key",
            SubmenuNames.Color,
            BitmapEffectOptions.Create() with
            {
                IsConfigurable = true
            })
    {
    }

    private enum PropertyNames
    {
        Placeholder
    }

    protected override PropertyCollection OnCreatePropertyCollection()
    {
        var properties = new List<Property>
        {
            new Int32Property(PropertyNames.Placeholder, 50, 0, 100)
        };
        return new PropertyCollection(properties);
    }

    protected override ControlInfo OnCreateConfigUI(PropertyCollection props)
    {
        ControlInfo info = CreateDefaultConfigUI(props);
        info.SetPropertyControlValue(
            PropertyNames.Placeholder,
            ControlInfoPropertyNames.DisplayName,
            "Hello Color Keyer!");
        return info;
    }

    protected override void OnRender(IBitmapEffectOutput output)
    {
        // Minimal: just copy source to output unchanged
        using IEffectInputBitmap<ColorBgra32> sourceBitmap =
            Environment.GetSourceBitmapBgra32();
        using IBitmapLock<ColorBgra32> sourceLock =
            sourceBitmap.Lock(new RectInt32(0, 0, sourceBitmap.Size));
        RegionPtr<ColorBgra32> sourceRegion = sourceLock.AsRegionPtr();

        RectInt32 outputBounds = output.Bounds;
        using IBitmapLock<ColorBgra32> outputLock = output.LockBgra32();
        RegionPtr<ColorBgra32> outputSubRegion = outputLock.AsRegionPtr();
        var outputRegion = outputSubRegion.OffsetView(-outputBounds.Location);

        for (int y = outputBounds.Top; y < outputBounds.Bottom; ++y)
        {
            if (IsCancelRequested) return;
            for (int x = outputBounds.Left; x < outputBounds.Right; ++x)
            {
                outputRegion[x, y] = sourceRegion[x, y];
            }
        }
    }
}