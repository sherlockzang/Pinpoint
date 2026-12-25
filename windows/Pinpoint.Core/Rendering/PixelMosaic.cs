using Pinpoint.Core.Color;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;

namespace Pinpoint.Core.Rendering;

/// <summary>
/// Irreversible pure-CPU block mosaic applied directly to RGBA/BGRA pixel bytes.
/// </summary>
public static class PixelMosaic
{
    public static PixelBuffer ApplyRedactions(
        PixelBuffer source,
        CaptureGeometry geometry,
        IReadOnlyList<RedactionRegion> redactions)
    {
        if (redactions.Count == 0)
        {
            return source;
        }
        var copy = source.Clone();
        foreach (var region in redactions)
        {
            ApplyInPlace(copy, region, geometry);
        }
        return copy;
    }

    public static void ApplyInPlace(PixelBuffer buffer, RedactionRegion region, CaptureGeometry geometry)
    {
        var pxRect = CoordinateMapper.LogicalRectToPixelRect(region.Rect, geometry);
        var startX = Math.Max(0, Math.Min(buffer.Width, (int)Math.Floor(pxRect.MinX)));
        var startY = Math.Max(0, Math.Min(buffer.Height, (int)Math.Floor(pxRect.MinY)));
        var endX = Math.Max(startX, Math.Min(buffer.Width, (int)Math.Ceiling(pxRect.MaxX)));
        var endY = Math.Max(startY, Math.Min(buffer.Height, (int)Math.Ceiling(pxRect.MaxY)));
        if (endX <= startX || endY <= startY)
        {
            return;
        }

        var avgScale = Math.Max(1.0, (geometry.ScaleX + geometry.ScaleY) * 0.5);
        var blockSize = Math.Max(8, (int)CoordinateMapper.RoundAwayFromZero(region.BlockSizePoints * avgScale));
        var pixels = buffer.Pixels;
        var stride = buffer.Stride;

        for (var by = startY; by < endY; by += blockSize)
        {
            var blockEndY = Math.Min(endY, by + blockSize);
            for (var bx = startX; bx < endX; bx += blockSize)
            {
                var blockEndX = Math.Min(endX, bx + blockSize);

                ulong sum0 = 0, sum1 = 0, sum2 = 0, sum3 = 0, count = 0;
                for (var y = by; y < blockEndY; y++)
                {
                    var rowOffset = y * stride;
                    for (var x = bx; x < blockEndX; x++)
                    {
                        var idx = rowOffset + x * 4;
                        sum0 += pixels[idx];
                        sum1 += pixels[idx + 1];
                        sum2 += pixels[idx + 2];
                        sum3 += pixels[idx + 3];
                        count++;
                    }
                }

                if (count == 0)
                {
                    continue;
                }

                var avg0 = (byte)(sum0 / count);
                var avg1 = (byte)(sum1 / count);
                var avg2 = (byte)(sum2 / count);
                var avg3 = (byte)(sum3 / count);

                for (var y = by; y < blockEndY; y++)
                {
                    var rowOffset = y * stride;
                    for (var x = bx; x < blockEndX; x++)
                    {
                        var idx = rowOffset + x * 4;
                        pixels[idx] = avg0;
                        pixels[idx + 1] = avg1;
                        pixels[idx + 2] = avg2;
                        pixels[idx + 3] = avg3;
                    }
                }
            }
        }
    }
}
