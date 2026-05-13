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
/// The user places a crosshair on the background color; the algorithm
/// auto-detects the channel and uses gain normalization from the sample.
/// </summary>
public sealed class ColorDeltaKeyEffect : PropertyBasedBitmapEffect
{
    // ── Mode enum ──
    private enum ModeType { FullImage, FloodFill }

    // ── Property names ──
    private enum PropertyNames
    {
        SamplePoint,
        Mode,
        Tolerance,
        CleanBlack,
        SpillSuppression,
        SpillStrength,
        HighlightSpillPixels,
        FloodSeedPoint,
        FloodThreshold,
        AutoCalibrate
    }

    // ── Cached state (set in OnSetToken, read in OnRender) ──
    private int domChannel;         // 0=R, 1=G, 2=B (auto-detected from sample)
    private float gain;             // normalization gain from sample pixel
    private ModeType mode;
    private float cleanWhite;       // from Tolerance slider
    private float cleanBlack;       // from CleanBlack slider
    private bool spillSuppression;
    private float spillStrength;
    private bool highlightSpillPixels;
    private float floodThreshold;
    private bool[,]? floodMask;

    // ── Auto-calibration state ──
    private float autoCleanBlack;
    private float autoCleanWhite;
    private int lastAutoCalibrateValue;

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
            // Crosshair sample point on the thumbnail
            new DoubleVectorProperty(
                PropertyNames.SamplePoint,
                new Vector2Double(-1, -1),
                new Vector2Double(-1, -1),
                new Vector2Double(+1, +1)),

            StaticListChoiceProperty.CreateForEnum(
                PropertyNames.Mode,
                ModeType.FullImage),

            new DoubleProperty(PropertyNames.Tolerance, 0.60, 0.0, 1.0),

            new DoubleProperty(PropertyNames.CleanBlack, 0.50, 0.0, 1.0),

            new BooleanProperty(PropertyNames.SpillSuppression, true),
            new Int32Property(PropertyNames.SpillStrength, 80, 0, 100),
            new BooleanProperty(PropertyNames.HighlightSpillPixels, false),

            // Flood fill seed point (second crosshair)
            new DoubleVectorProperty(
                PropertyNames.FloodSeedPoint,
                new Vector2Double(0, 0),
                new Vector2Double(-1, -1),
                new Vector2Double(+1, +1)),

            new Int32Property(PropertyNames.FloodThreshold, 10, 0, 100),

            // Auto-calibrate: IncrementButton, each click triggers histogram scan
            new Int32Property(PropertyNames.AutoCalibrate, 0, 0, 100),
        };

        var rules = new List<PropertyCollectionRule>
        {
            // SpillStrength/Highlight read-only when SpillSuppression is unchecked
            new ReadOnlyBoundToBooleanRule(PropertyNames.SpillStrength, PropertyNames.SpillSuppression, true),
            new ReadOnlyBoundToBooleanRule(PropertyNames.HighlightSpillPixels, PropertyNames.SpillSuppression, true),
            // FloodSeedPoint and FloodThreshold read-only when Mode is FullImage
            new ReadOnlyBoundToValueRule<object, StaticListChoiceProperty>(
                PropertyNames.FloodThreshold, PropertyNames.Mode, ModeType.FullImage, false),
            new ReadOnlyBoundToValueRule<object, StaticListChoiceProperty>(
                PropertyNames.FloodSeedPoint, PropertyNames.Mode, ModeType.FullImage, false),
        };

        return new PropertyCollection(properties, rules);
    }

    // ── Customize UI labels and control types ──
    protected override ControlInfo OnCreateConfigUI(PropertyCollection props)
    {
        ControlInfo info = CreateDefaultConfigUI(props);

        // Sample point crosshair
        info.SetPropertyControlValue(
            PropertyNames.SamplePoint,
            ControlInfoPropertyNames.DisplayName,
            "Sample Point (drag onto background color)");
        info.SetPropertyControlType(
            PropertyNames.SamplePoint,
            PropertyControlType.PanAndSlider);

        info.SetPropertyControlValue(
            PropertyNames.Mode,
            ControlInfoPropertyNames.DisplayName,
            "Mode");

        info.SetPropertyControlValue(
            PropertyNames.Tolerance,
            ControlInfoPropertyNames.DisplayName,
            "Clean Background");
        info.SetPropertyControlValue(
            PropertyNames.Tolerance,
            ControlInfoPropertyNames.Description,
            "Delta above this = fully transparent (removed). Lower = more aggressive keying.");

        info.SetPropertyControlValue(
            PropertyNames.CleanBlack,
            ControlInfoPropertyNames.DisplayName,
            "Clean Foreground");
        info.SetPropertyControlValue(
            PropertyNames.CleanBlack,
            ControlInfoPropertyNames.Description,
            "Delta below this = fully opaque (kept). Raise to protect more foreground.");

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
            "Highlight Affected Pixels — show which pixels would be corrected (debug view)");

        // Flood fill seed point
        info.SetPropertyControlValue(
            PropertyNames.FloodSeedPoint,
            ControlInfoPropertyNames.DisplayName,
            "Flood Fill Start Point");
        info.SetPropertyControlType(
            PropertyNames.FloodSeedPoint,
            PropertyControlType.PanAndSlider);

        info.SetPropertyControlValue(
            PropertyNames.FloodThreshold,
            ControlInfoPropertyNames.DisplayName,
            "Flood Fill Threshold");
        info.SetPropertyControlValue(
            PropertyNames.FloodThreshold,
            ControlInfoPropertyNames.Description,
            "Controls how far the fill spreads from the start point.");

        // Auto-calibrate button
        info.SetPropertyControlValue(
            PropertyNames.AutoCalibrate,
            ControlInfoPropertyNames.DisplayName,
            "Auto Calibrate");
        info.SetPropertyControlValue(
            PropertyNames.AutoCalibrate,
            ControlInfoPropertyNames.Description,
            "Analyze the image to find optimal tolerance settings.");
        info.SetPropertyControlType(
            PropertyNames.AutoCalibrate,
            PropertyControlType.IncrementButton);

        return info;
    }

    // ── Read property values when user changes them ──
    protected override void OnSetToken(PropertyBasedEffectConfigToken? newToken)
    {
        // Read sample point (normalized -1..+1 from PanAndSlider)
        var sampleVec = newToken!.GetProperty<DoubleVectorProperty>(PropertyNames.SamplePoint)!.Value;

        // Read mode
        this.mode = (ModeType)(int)
            newToken.GetProperty<StaticListChoiceProperty>(PropertyNames.Mode)!.Value;

        // Read tolerance (cleanWhite): 0.0..1.0 directly
        this.cleanWhite = (float)newToken.GetProperty<DoubleProperty>(PropertyNames.Tolerance)!.Value;

        // Clean Black: delta below this = fully opaque. 0.0..1.0 directly
        this.cleanBlack = (float)newToken.GetProperty<DoubleProperty>(PropertyNames.CleanBlack)!.Value;

        this.spillSuppression = newToken.GetProperty<BooleanProperty>(PropertyNames.SpillSuppression)!.Value;
        this.spillStrength = newToken.GetProperty<Int32Property>(PropertyNames.SpillStrength)!.Value / 100f;
        this.highlightSpillPixels = newToken.GetProperty<BooleanProperty>(PropertyNames.HighlightSpillPixels)!.Value;

        this.floodThreshold = newToken.GetProperty<Int32Property>(PropertyNames.FloodThreshold)!.Value / 100f;

        // Get source bitmap for sampling
        using var srcBitmap = Environment.GetSourceBitmapBgra32();
        using var srcLock = srcBitmap.Lock(new RectInt32(0, 0, srcBitmap.Size));
        var src = srcLock.AsRegionPtr();
        int width = srcBitmap.Size.Width;
        int height = srcBitmap.Size.Height;

        // Convert normalized sample point (-1..+1) to pixel coordinates
        int sampleX = (int)Math.Clamp((sampleVec.X + 1.0) * 0.5 * width, 0, width - 1);
        int sampleY = (int)Math.Clamp((sampleVec.Y + 1.0) * 0.5 * height, 0, height - 1);

        // Sample the pixel and detect dominant channel
        var samplePixel = src[sampleX, sampleY];
        this.domChannel = DeltaKeyerMath.DetectDominantChannel(
            samplePixel.R, samplePixel.G, samplePixel.B);

        // Compute gain from sample pixel's delta
        float sampleDelta = DeltaKeyerMath.ComputeDelta(
            samplePixel.R, samplePixel.G, samplePixel.B, this.domChannel);
        this.gain = sampleDelta > 0.01f ? 1f / sampleDelta : 1f;

        // Auto-calibrate: check if button was clicked (value incremented)
        int autoCalibrateValue = newToken.GetProperty<Int32Property>(PropertyNames.AutoCalibrate)!.Value;
        if (autoCalibrateValue != this.lastAutoCalibrateValue)
        {
            this.lastAutoCalibrateValue = autoCalibrateValue;
            RunAutoCalibrate(src, width, height);
            // Override cleanBlack/cleanWhite with auto-calibrated values
            this.cleanWhite = this.autoCleanWhite;
            this.cleanBlack = this.autoCleanBlack;
        }

        // Flood fill mask
        if (this.mode == ModeType.FloodFill)
        {
            var seedVec = newToken.GetProperty<DoubleVectorProperty>(PropertyNames.FloodSeedPoint)!.Value;
            int seedX = (int)Math.Clamp((seedVec.X + 1.0) * 0.5 * width, 0, width - 1);
            int seedY = (int)Math.Clamp((seedVec.Y + 1.0) * 0.5 * height, 0, height - 1);

            this.floodMask = FloodFillEngine.ComputeFloodMask(
                src, srcBitmap.Size,
                new Point2Int32(seedX, seedY),
                this.domChannel, this.gain, this.floodThreshold);
        }
        else
        {
            this.floodMask = null;
        }

        base.OnSetToken(newToken);
    }

    /// <summary>
    /// Scan the image to auto-calibrate cleanBlack/cleanWhite from the
    /// histogram of positive (normalized) delta values.
    /// </summary>
    private void RunAutoCalibrate(RegionPtr<ColorBgra32> src, int width, int height)
    {
        var positiveDeltas = new List<float>(width * height / 4);

        // Subsample every 2nd pixel for speed on large images
        for (int y = 0; y < height; y += 2)
        {
            for (int x = 0; x < width; x += 2)
            {
                var pixel = src[x, y];
                float delta = DeltaKeyerMath.ComputeDelta(
                    pixel.R, pixel.G, pixel.B, this.domChannel) * this.gain;
                if (delta > 0f)
                    positiveDeltas.Add(delta);
            }
        }

        if (positiveDeltas.Count < 10)
        {
            this.autoCleanBlack = 0.05f;
            this.autoCleanWhite = 0.30f;
            return;
        }

        positiveDeltas.Sort();

        // cleanBlack: 5th percentile (shadows live here)
        this.autoCleanBlack = positiveDeltas[positiveDeltas.Count * 5 / 100];
        // cleanWhite: 85th percentile (pure screen above here)
        this.autoCleanWhite = positiveDeltas[positiveDeltas.Count * 85 / 100];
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

        // Capture fields for the hot loop
        int channel = this.domChannel;
        float g = this.gain;
        float cBlack = this.cleanBlack;
        float cWhite = this.cleanWhite;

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
                byte r = src.R, gb = src.G, b = src.B, a = src.A;

                // Flood fill: skip pixels not in mask
                if (isFloodFill && (mask == null || !mask[x, y]))
                {
                    outputRegion[x, y] = src;
                    continue;
                }

                // Compute normalized delta and alpha
                float delta = DeltaKeyerMath.ComputeDelta(r, gb, b, channel) * g;
                float newAlpha = DeltaKeyerMath.ComputeAlpha(delta, cBlack, cWhite);

                // Combine with existing alpha
                byte finalAlpha = (byte)Math.Clamp((int)(newAlpha * a + 0.5f), 0, 255);

                // Spill suppression on foreground pixels
                byte finalR = r, finalG = gb, finalB = b;
                if (doSpill && finalAlpha > 0)
                {
                    if (highlightSpill && DeltaKeyerMath.HasSpill(r, gb, b, channel))
                    {
                        // Debug: invert color of affected pixels
                        finalR = (byte)(255 - r);
                        finalG = (byte)(255 - gb);
                        finalB = (byte)(255 - b);
                        finalAlpha = 255;
                    }
                    else
                    {
                        (finalR, finalG, finalB) = DeltaKeyerMath.SuppressSpill(
                            r, gb, b, channel, spill);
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