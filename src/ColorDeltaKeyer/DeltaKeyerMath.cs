using System;
using System.Runtime.CompilerServices;

namespace AN.ColorDeltaKeyer;

/// <summary>
/// Pure math functions for the delta keyer algorithm.
/// </summary>
internal static class DeltaKeyerMath
{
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

    /// <summary>
    /// Compute delta: how much the screen channel exceeds the average of the other two.
    /// High positive value = screen-like pixel.
    /// Low/negative value = foreground pixel.
    /// After gain normalization, pure screen sample = 1.0.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ComputeDelta(byte r, byte g, byte b, int domChannel)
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

    /// <summary>
    /// Compute alpha from gain-normalized delta.
    ///
    /// normalizedDelta is high for screen pixels (~1.0) and low/negative for foreground.
    ///
    /// cleanWhite: the threshold above which pixels become fully TRANSPARENT (removed).
    ///   cleanWhite=1.0 means only exact screen match is removed (do nothing).
    ///   cleanWhite=0.0 means everything with any positive delta is removed (max aggressive).
    ///
    /// cleanBlack: the threshold below which pixels are fully OPAQUE (kept).
    ///   Foreground pixels have low/negative delta, so cleanBlack protects them.
    ///
    /// Between cleanBlack and cleanWhite: linear ramp (partial transparency).
    ///
    /// NOTE: cleanBlack must be LESS than cleanWhite for a ramp to exist.
    ///   If cleanBlack >= cleanWhite, it's a hard cut at cleanWhite.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ComputeAlpha(float normalizedDelta, float cleanBlack, float cleanWhite)
    {
        // Above cleanWhite = fully transparent (screen)
        if (normalizedDelta >= cleanWhite)
            return 0f;

        // Below cleanBlack = fully opaque (foreground)
        if (normalizedDelta <= cleanBlack)
            return 1f;

        // Between: linear ramp from opaque (at cleanBlack) to transparent (at cleanWhite)
        // As normalizedDelta goes from cleanBlack to cleanWhite, alpha goes from 1 to 0
        return 1f - (normalizedDelta - cleanBlack) / (cleanWhite - cleanBlack);
    }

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