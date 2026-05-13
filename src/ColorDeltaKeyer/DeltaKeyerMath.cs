using System;
using System.Runtime.CompilerServices;

namespace AN.ColorDeltaKeyer;

/// <summary>
/// Pure math functions for the delta keyer algorithm.
/// </summary>
internal static class DeltaKeyerMath
{
    /// <summary>
    /// Delta computation mode.
    /// </summary>
    public enum DeltaMode { RGB, HSV }

    /// <summary>
    /// Detect dominant channel from RGB. Returns 0=Red, 1=Green, 2=Blue.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int DetectDominantChannel(byte r, byte g, byte b)
    {
        if (g >= r && g >= b) return 1;
        if (b >= r && b >= g) return 2;
        return 0;
    }

    // ── RGB Delta ──

    /// <summary>
    /// RGB delta: how much the screen channel exceeds the average of the other two.
    /// High positive value = screen-like. Low/negative = foreground.
    /// After gain normalization, pure screen sample = 1.0.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ComputeDeltaRgb(byte r, byte g, byte b, int domChannel)
    {
        const float inv255 = 1f / 255f;
        float fr = r * inv255, fg = g * inv255, fb = b * inv255;
        return domChannel switch
        {
            0 => fr - (fg + fb) * 0.5f,
            1 => fg - (fr + fb) * 0.5f,
            2 => fb - (fr + fg) * 0.5f,
            _ => 0f
        };
    }

    // ── HSV Delta ──

    /// <summary>
    /// Compute hue (0-360) from RGB.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float RgbToHue(byte r, byte g, byte b)
    {
        float fr = r / 255f, fg = g / 255f, fb = b / 255f;
        float max = Math.Max(fr, Math.Max(fg, fb));
        float min = Math.Min(fr, Math.Min(fg, fb));
        float chroma = max - min;

        if (chroma < 0.001f) return 0f; // achromatic

        float hue;
        if (max == fr)
            hue = 60f * (((fg - fb) / chroma) % 6f);
        else if (max == fg)
            hue = 60f * (((fb - fr) / chroma) + 2f);
        else
            hue = 60f * (((fr - fg) / chroma) + 4f);

        if (hue < 0f) hue += 360f;
        return hue;
    }

    /// <summary>
    /// Compute saturation (0-1) from RGB.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float RgbToSaturation(byte r, byte g, byte b)
    {
        float max = Math.Max(r, Math.Max(g, b));
        float min = Math.Min(r, Math.Min(g, b));
        if (max < 1f) return 0f;
        return (max - min) / max;
    }

    /// <summary>
    /// HSV delta: based on hue distance from the sample.
    /// Returns a value where high = close to sample hue (screen-like),
    /// low = far from sample hue (foreground).
    /// Pixels with low saturation are treated as foreground (return 0).
    /// After gain normalization, exact hue match = 1.0.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ComputeDeltaHsv(byte r, byte g, byte b, float sampleHue, float saturationFloor, float maxHueRange)
    {
        float sat = RgbToSaturation(r, g, b);
        if (sat < saturationFloor)
            return 0f; // low saturation = unreliable hue = treat as foreground

        float pixelHue = RgbToHue(r, g, b);
        float hueDelta = MathF.Abs(sampleHue - pixelHue);
        if (hueDelta > 180f) hueDelta = 360f - hueDelta;

        // Normalize to 0-1 using maxHueRange as the effective max distance.
        // Beyond maxHueRange = clearly foreground = return 0.
        // Small hueDelta = screen-like = return close to 1.0.
        if (hueDelta >= maxHueRange) return 0f;
        return 1f - (hueDelta / maxHueRange);
    }

    // ── Alpha computation ──

    /// <summary>
    /// Compute alpha from gain-normalized delta.
    ///
    /// normalizedDelta is high for screen pixels (~1.0) and low/negative for foreground.
    ///
    /// cleanWhite: threshold above which pixels become fully TRANSPARENT (removed).
    ///   cleanWhite=1.0 → only exact screen match removed (do nothing).
    ///   cleanWhite=0.0 → everything with any positive delta removed (max aggressive).
    ///
    /// cleanBlack: threshold below which pixels are fully OPAQUE (kept).
    ///
    /// Between cleanBlack and cleanWhite: linear ramp (partial transparency).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ComputeAlpha(float normalizedDelta, float cleanBlack, float cleanWhite)
    {
        if (normalizedDelta >= cleanWhite)
            return 0f;

        if (normalizedDelta <= cleanBlack)
            return 1f;

        return 1f - (normalizedDelta - cleanBlack) / (cleanWhite - cleanBlack);
    }

    // ── Spill suppression ──

    /// <summary>
    /// Spill suppression: remove excess screen channel from foreground pixels.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static (byte R, byte G, byte B) SuppressSpill(
        byte r, byte g, byte b, int domChannel, float strength)
    {
        if (strength <= 0f) return (r, g, b);

        float fr = r, fg = g, fb = b;
        float spillAmount;

        switch (domChannel)
        {
            case 1:
                spillAmount = fg - (fr + fb) * 0.5f;
                if (spillAmount > 0)
                {
                    fg -= spillAmount * strength;
                    fr += spillAmount * strength * 0.5f;
                    fb += spillAmount * strength * 0.5f;
                }
                break;
            case 2:
                spillAmount = fb - (fr + fg) * 0.5f;
                if (spillAmount > 0)
                {
                    fb -= spillAmount * strength;
                    fr += spillAmount * strength * 0.5f;
                    fg += spillAmount * strength * 0.5f;
                }
                break;
            case 0:
                spillAmount = fr - (fg + fb) * 0.5f;
                if (spillAmount > 0)
                {
                    fr -= spillAmount * strength;
                    fg += spillAmount * strength * 0.5f;
                    fb += spillAmount * strength * 0.5f;
                }
                break;
        }

        return (
            (byte)Math.Clamp((int)(fr + 0.5f), 0, 255),
            (byte)Math.Clamp((int)(fg + 0.5f), 0, 255),
            (byte)Math.Clamp((int)(fb + 0.5f), 0, 255)
        );
    }

    /// <summary>
    /// Check if a pixel has spill (screen channel exceeds average of other two).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool HasSpill(byte r, byte g, byte b, int domChannel)
    {
        return domChannel switch
        {
            0 => r > (g + b) * 0.5f,
            1 => g > (r + b) * 0.5f,
            2 => b > (r + g) * 0.5f,
            _ => false
        };
    }
}