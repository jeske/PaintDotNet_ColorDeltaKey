using PaintDotNet;
using PaintDotNet.Imaging;
using PaintDotNet.Rendering;
using System.Collections.Generic;

namespace AN.ColorDeltaKeyer;

/// <summary>
/// Flood fill traversal engine. Starts from a seed point and walks
/// outward to connected pixels whose delta exceeds the flood threshold.
/// Produces a boolean mask of the flood region.
/// </summary>
internal static class FloodFillEngine
{
    /// <summary>
    /// Compute a flood fill mask starting from the given point.
    /// A pixel is included in the mask if it's reachable from the start
    /// via 4-connected neighbors that all have delta > floodThreshold.
    /// </summary>
    public static bool[,] ComputeFloodMask(
        RegionPtr<ColorBgra32> source,
        SizeInt32 size,
        Point2Int32 startPoint,
        int domChannel,
        float gain,
        float floodThreshold)
    {
        int width = size.Width;
        int height = size.Height;
        var mask = new bool[width, height];

        // Bounds check the start point
        if (startPoint.X < 0 || startPoint.X >= width ||
            startPoint.Y < 0 || startPoint.Y >= height)
        {
            return mask;
        }

        // Check if start point itself is screen-like
        var startPixel = source[startPoint.X, startPoint.Y];
        float startDelta = DeltaKeyerMath.ComputeDeltaRgb(
            startPixel.R, startPixel.G, startPixel.B, domChannel) * gain;
        if (startDelta <= floodThreshold)
        {
            return mask;
        }

        var visited = new bool[width, height];
        var queue = new Queue<(int x, int y)>();
        queue.Enqueue((startPoint.X, startPoint.Y));
        visited[startPoint.X, startPoint.Y] = true;

        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();

            var pixel = source[x, y];
            float delta = DeltaKeyerMath.ComputeDeltaRgb(
                pixel.R, pixel.G, pixel.B, domChannel) * gain;

            if (delta > floodThreshold)
            {
                mask[x, y] = true;

                // Enqueue 4-connected neighbors
                TryEnqueue(queue, visited, x - 1, y, width, height);
                TryEnqueue(queue, visited, x + 1, y, width, height);
                TryEnqueue(queue, visited, x, y - 1, width, height);
                TryEnqueue(queue, visited, x, y + 1, width, height);
            }
        }

        return mask;
    }

    private static void TryEnqueue(
        Queue<(int x, int y)> queue,
        bool[,] visited,
        int x, int y,
        int width, int height)
    {
        if (x >= 0 && x < width && y >= 0 && y < height && !visited[x, y])
        {
            visited[x, y] = true;
            queue.Enqueue((x, y));
        }
    }
}