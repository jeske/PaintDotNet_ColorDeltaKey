using System;
using System.Runtime.CompilerServices;

namespace AN.ColorDeltaKeyer;

/// <summary>
/// Pure math functions for the delta keyer algorithm.
/// No Paint.NET dependencies — just pixel math.
/// </summary>
internal static class DeltaKeyerMath
{
    /// <summary>
    /// Screen channel identity.
    /// </summary>
    public enum ScreenChannel { Red, Green, Blue }

    /// <summary>
    /// Compute the "delta" for a pixel — how much the screen channel
    /// dominates over the other two channels.
    /// Positive delta = pixel looks like screen color.
    /// Negative or zero = pixel is foreground.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ComputeDelta(byte r, byte g, byte b, ScreenChannel channel)
    {
        const float inv255 = 1f / 255f;
        return channel switch
        {
            ScreenChannel.Green => (g - Math.Max(r, b)) * inv255,
            ScreenChannel.Blue => (b - Math.Max(r, g)) * inv255,
            ScreenChannel.Red => (r - Math.Max(g, b)) * inv255,
            _ => 0f
        };
    }

    /// <summary>
    /// Standard Hermite smoothstep interpolation.
    /// Returns 0 when x &lt;= edge0, 1 when x &gt;= edge1,
    /// smooth ramp between.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Smoothstep(float edge0, float edge1, float x)
    {
        if (edge1 <= edge0) return x <= edge0 ? 0f : 1f;
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>
    /// Compute alpha for a pixel given its delta and threshold parameters.
    /// cleanBlack: delta at or below this = fully transparent (pure screen).
    /// cleanWhite: delta at or above this = fully opaque (pure foreground).
    /// preserveDetail: if false, uses hard cutoff (binary alpha).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ComputeAlpha(float delta, float cleanBlack, float cleanWhite, bool preserveDetail)
    {
        if (!preserveDetail)
        {
            // Hard binary cutoff: anything with positive delta above cleanBlack is transparent
            return delta > cleanBlack ? 0f : 1f;
        }

        // Smooth ramp: delta in [cleanBlack..cleanWhite] maps to alpha in [1..0]
        return 1f - Smoothstep(cleanBlack, cleanWhite, delta);
    }

    /// <summary>
    /// Apply spill suppression — remove excess screen channel color from foreground pixels.
    /// Returns corrected RGB values.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static (byte R, byte G, byte B) SuppressSpill(
        byte r, byte g, byte b,
        ScreenChannel channel, float strength)
    {
        if (strength <= 0f) return (r, g, b);

        float fr = r, fg = g, fb = b;
        float spillAmount;

        switch (channel)
        {
            case ScreenChannel.Green:
                spillAmount = fg - Math.Max(fr, fb);
                if (spillAmount > 0)
                {
                    fg -= spillAmount * strength;
                    // Redistribute toward neutral
                    fr += spillAmount * strength * 0.5f;
                    fb += spillAmount * strength * 0.5f;
                }
                break;

            case ScreenChannel.Blue:
                spillAmount = fb - Math.Max(fr, fg);
                if (spillAmount > 0)
                {
                    fb -= spillAmount * strength;
                    fr += spillAmount * strength * 0.5f;
                    fg += spillAmount * strength * 0.5f;
                }
                break;

            case ScreenChannel.Red:
                spillAmount = fr - Math.Max(fg, fb);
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
    /// Check if a pixel would be affected by spill suppression
    /// (i.e., has positive spill amount).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool HasSpill(byte r, byte g, byte b, ScreenChannel channel)
    {
        return channel switch
        {
            ScreenChannel.Green => g > Math.Max(r, b),
            ScreenChannel.Blue => b > Math.Max(r, g),
            ScreenChannel.Red => r > Math.Max(g, b),
            _ => false
        };
    }
}