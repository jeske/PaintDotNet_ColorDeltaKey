using PaintDotNet;
using PaintDotNet.Effects;
using PaintDotNet.IndirectUI;
using PaintDotNet.Imaging;
using PaintDotNet.PropertySystem;
using PaintDotNet.Rendering;
using System;
using System.Collections.Generic;

namespace AN.ColorDeltaKeyer;

/// <summary>
/// Color Delta Key effect — a color-difference keyer for removing
/// green/blue/red screen backgrounds with proper alpha output.
/// </summary>
public sealed class ColorDeltaKeyEffect : PropertyBasedBitmapEffect
{
    // ── Mode enum ──
    private enum ModeType { FullImage, FloodFill }

    // ── Property names ──
    private enum PropertyNames
    {
        ScreenChannel,
        Mode,
        Tolerance,
        PreserveDetail,
        DetailSensitivity,
        SpillSuppression,
        SpillStrength,
        FloodThreshold,
        HighlightSpillPixels
    }

    // ── Cached property values (set in OnSetToken, read in OnRender) ──
    private DeltaKeyerMath.ScreenChannel screenChannel;
    private ModeType mode;
    private float cleanWhite;   // from Tolerance slider
    private bool preserveDetail;
    private float cleanBlack;   // from DetailSensitivity slider
    private bool spillSuppression;
    private float spillStrength;
    private float floodThreshold;
    private bool highlightSpillPixels;

    // ── Flood fill state (computed in OnSetToken) ──
    private bool[,]? floodMask;

    // ── Constructor ──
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

    // ── Declare UI properties ──
    protected override PropertyCollection OnCreatePropertyCollection()
    {
        var properties = new List<Property>
        {
            StaticListChoiceProperty.CreateForEnum(
                PropertyNames.ScreenChannel,
                DeltaKeyerMath.ScreenChannel.Green),

            StaticListChoiceProperty.CreateForEnum(
                PropertyNames.Mode,
                ModeType.FullImage),

            new Int32Property(PropertyNames.Tolerance, 30, 0, 100),

            new BooleanProperty(PropertyNames.PreserveDetail, false),
            new Int32Property(PropertyNames.DetailSensitivity, 50, 0, 100),

            new BooleanProperty(PropertyNames.SpillSuppression, false),
            new Int32Property(PropertyNames.SpillStrength, 50, 0, 100),
            new BooleanProperty(PropertyNames.HighlightSpillPixels, false),

            new Int32Property(PropertyNames.FloodThreshold, 10, 0, 100),
        };

        // Rules: DetailSensitivity only active when PreserveDetail is on
        //        SpillStrength/HighlightSpill only active when SpillSuppression is on
        //        FloodThreshold only active when Mode is FloodFill
        var rules = new List<PropertyCollectionRule>
        {
            // inverse=false: target is read-only when source bool is false
            new ReadOnlyBoundToBooleanRule(PropertyNames.DetailSensitivity, PropertyNames.PreserveDetail, false),
            new ReadOnlyBoundToBooleanRule(PropertyNames.SpillStrength, PropertyNames.SpillSuppression, false),
            new ReadOnlyBoundToBooleanRule(PropertyNames.HighlightSpillPixels, PropertyNames.SpillSuppression, false),
            // FloodThreshold is read-only when Mode == FullImage
            new ReadOnlyBoundToValueRule<object, StaticListChoiceProperty>(
                PropertyNames.FloodThreshold, PropertyNames.Mode, ModeType.FullImage, false),
        };

        return new PropertyCollection(properties, rules);
    }

    // ── Customize UI labels ──
    protected override ControlInfo OnCreateConfigUI(PropertyCollection props)
    {
        ControlInfo info = CreateDefaultConfigUI(props);

        info.SetPropertyControlValue(
            PropertyNames.ScreenChannel,
            ControlInfoPropertyNames.DisplayName,
            "Background Color");
        info.SetPropertyControlValue(
            PropertyNames.ScreenChannel,
            ControlInfoPropertyNames.Description,
            "Which color is your background? (Green for green screen, etc.)");

        info.SetPropertyControlValue(
            PropertyNames.Mode,
            ControlInfoPropertyNames.DisplayName,
            "Mode");

        info.SetPropertyControlValue(
            PropertyNames.Tolerance,
            ControlInfoPropertyNames.DisplayName,
            "Tolerance");
        info.SetPropertyControlValue(
            PropertyNames.Tolerance,
            ControlInfoPropertyNames.Description,
            "How aggressively to remove the background. Higher = removes more.");

        info.SetPropertyControlValue(
            PropertyNames.PreserveDetail,
            ControlInfoPropertyNames.DisplayName, "");
        info.SetPropertyControlValue(
            PropertyNames.PreserveDetail,
            ControlInfoPropertyNames.Description,
            "Preserve Detail — try to keep shadows and reflections in the removed area");

        info.SetPropertyControlValue(
            PropertyNames.DetailSensitivity,
            ControlInfoPropertyNames.DisplayName,
            "Detail Sensitivity");
        info.SetPropertyControlValue(
            PropertyNames.DetailSensitivity,
            ControlInfoPropertyNames.Description,
            "How much shadow/reflection detail to preserve. Higher = more detail.");

        info.SetPropertyControlValue(
            PropertyNames.SpillSuppression,
            ControlInfoPropertyNames.DisplayName, "");
        info.SetPropertyControlValue(
            PropertyNames.SpillSuppression,
            ControlInfoPropertyNames.Description,
            "Spill Suppression — remove background color bleed from foreground edges");

        info.SetPropertyControlValue(
            PropertyNames.SpillStrength,
            ControlInfoPropertyNames.DisplayName,
            "Spill Removal Strength");

        info.SetPropertyControlValue(
            PropertyNames.HighlightSpillPixels,
            ControlInfoPropertyNames.DisplayName, "");
        info.SetPropertyControlValue(
            PropertyNames.HighlightSpillPixels,
            ControlInfoPropertyNames.Description,
            "Highlight Affected Pixels — show which pixels are being corrected (debug view)");

        info.SetPropertyControlValue(
            PropertyNames.FloodThreshold,
            ControlInfoPropertyNames.DisplayName,
            "Flood Fill Threshold");
        info.SetPropertyControlValue(
            PropertyNames.FloodThreshold,
            ControlInfoPropertyNames.Description,
            "Controls how far the fill spreads. Only used in Flood Fill mode.");

        return info;
    }

    // ── Read property values when user changes them ──
    protected override void OnSetToken(PropertyBasedEffectConfigToken? newToken)
    {
        this.screenChannel = (DeltaKeyerMath.ScreenChannel)(int)
            newToken!.GetProperty<StaticListChoiceProperty>(PropertyNames.ScreenChannel)!.Value;
        this.mode = (ModeType)(int)
            newToken!.GetProperty<StaticListChoiceProperty>(PropertyNames.Mode)!.Value;

        // Tolerance maps to cleanWhite: 0..100 -> 0.0..1.0
        this.cleanWhite = newToken!.GetProperty<Int32Property>(PropertyNames.Tolerance)!.Value / 100f;

        this.preserveDetail = newToken!.GetProperty<BooleanProperty>(PropertyNames.PreserveDetail)!.Value;

        // DetailSensitivity maps to cleanBlack: 0..100 -> 0.0..cleanWhite
        // Higher sensitivity = lower cleanBlack = more detail preserved
        float detailRaw = newToken!.GetProperty<Int32Property>(PropertyNames.DetailSensitivity)!.Value / 100f;
        this.cleanBlack = this.cleanWhite * (1f - detailRaw);

        this.spillSuppression = newToken!.GetProperty<BooleanProperty>(PropertyNames.SpillSuppression)!.Value;
        this.spillStrength = newToken!.GetProperty<Int32Property>(PropertyNames.SpillStrength)!.Value / 100f;
        this.highlightSpillPixels = newToken!.GetProperty<BooleanProperty>(PropertyNames.HighlightSpillPixels)!.Value;

        this.floodThreshold = newToken!.GetProperty<Int32Property>(PropertyNames.FloodThreshold)!.Value / 100f;

        // Compute flood mask if in flood fill mode
        if (this.mode == ModeType.FloodFill)
        {
            using var srcBitmap = Environment.GetSourceBitmapBgra32();
            using var srcLock = srcBitmap.Lock(new RectInt32(0, 0, srcBitmap.Size));
            var src = srcLock.AsRegionPtr();

            // Use center of selection as flood start point
            var selBounds = Environment.Selection.RenderBounds;
            var startPoint = new Point2Int32(
                selBounds.Left + selBounds.Width / 2,
                selBounds.Top + selBounds.Height / 2);

            this.floodMask = FloodFillEngine.ComputeFloodMask(
                src, srcBitmap.Size, startPoint, this.screenChannel, this.floodThreshold);
        }
        else
        {
            this.floodMask = null;
        }

        base.OnSetToken(newToken);
    }

    // ── Per-tile render ──
    protected override void OnRender(IBitmapEffectOutput output)
    {
        using IEffectInputBitmap<ColorBgra32> sourceBitmap =
            Environment.GetSourceBitmapBgra32();
        using IBitmapLock<ColorBgra32> sourceLock =
            sourceBitmap.Lock(new RectInt32(0, 0, sourceBitmap.Size));
        RegionPtr<ColorBgra32> sourceRegion = sourceLock.AsRegionPtr();

        RectInt32 outputBounds = output.Bounds;
        using IBitmapLock<ColorBgra32> outputLock = output.LockBgra32();
        RegionPtr<ColorBgra32> outputSubRegion = outputLock.AsRegionPtr();
        var outputRegion = outputSubRegion.OffsetView(-outputBounds.Location);

        // Capture fields locally for the hot loop
        var channel = this.screenChannel;
        float cBlack = this.cleanBlack;
        float cWhite = this.cleanWhite;
        bool detail = this.preserveDetail;
        bool doSpill = this.spillSuppression;
        float spill = this.spillStrength;
        bool highlightSpill = this.highlightSpillPixels;
        bool isFloodFill = this.mode == ModeType.FloodFill;
        var mask = this.floodMask;

        for (int y = outputBounds.Top; y < outputBounds.Bottom; ++y)
        {
            if (IsCancelRequested) return;

            for (int x = outputBounds.Left; x < outputBounds.Right; ++x)
            {
                ColorBgra32 src = sourceRegion[x, y];
                byte r = src.R, g = src.G, b = src.B, a = src.A;

                // If flood fill mode, only process pixels in the mask
                if (isFloodFill)
                {
                    if (mask == null || !mask[x, y])
                    {
                        outputRegion[x, y] = src;
                        continue;
                    }
                }

                // Compute delta and alpha
                float delta = DeltaKeyerMath.ComputeDelta(r, g, b, channel);
                float newAlpha = DeltaKeyerMath.ComputeAlpha(delta, cBlack, cWhite, detail);

                // Apply alpha (combine with existing alpha)
                byte finalAlpha = (byte)Math.Clamp((int)(newAlpha * a + 0.5f), 0, 255);

                // Spill suppression on foreground pixels (alpha > 0)
                byte finalR = r, finalG = g, finalB = b;
                if (doSpill && finalAlpha > 0)
                {
                    if (highlightSpill && DeltaKeyerMath.HasSpill(r, g, b, channel))
                    {
                        // Debug view: invert color of affected pixels
                        finalR = (byte)(255 - r);
                        finalG = (byte)(255 - g);
                        finalB = (byte)(255 - b);
                        finalAlpha = 255; // Force opaque so highlight is visible
                    }
                    else
                    {
                        (finalR, finalG, finalB) = DeltaKeyerMath.SuppressSpill(
                            r, g, b, channel, spill);
                    }
                }

                outputRegion[x, y] = new ColorBgra32()
                {
                    B = finalB,
                    G = finalG,
                    R = finalR,
                    A = finalAlpha
                };
            }
        }
    }
}