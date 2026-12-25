using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;

namespace Pinpoint.Core.Color;

public enum PixelChannelOrder
{
    Bgra32,
    Rgba32
}

/// <summary>
/// Pure-CPU top-down 32-bit pixel buffer shared between Pinpoint.Core and WPF/Win32 capture code.
/// </summary>
public sealed class PixelBuffer
{
    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public PixelChannelOrder ChannelOrder { get; }
    public byte[] Pixels { get; }

    public PixelBuffer(int width, int height, PixelChannelOrder channelOrder, byte[]? pixels = null, int? stride = null)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        Width = width;
        Height = height;
        ChannelOrder = channelOrder;
        Stride = stride ?? width * 4;
        if (pixels is not null)
        {
            if (pixels.Length < Stride * Height)
            {
                throw new ArgumentException("Pixel buffer is smaller than Height * Stride.", nameof(pixels));
            }
            Pixels = pixels;
        }
        else
        {
            Pixels = new byte[Stride * Height];
        }
    }

    public PixelBuffer Clone()
    {
        var copy = new byte[Pixels.Length];
        Buffer.BlockCopy(Pixels, 0, copy, 0, Pixels.Length);
        return new PixelBuffer(Width, Height, ChannelOrder, copy, Stride);
    }

    public PixelBuffer Crop(int x, int y, int width, int height)
    {
        var sx = Math.Max(0, Math.Min(Width - 1, x));
        var sy = Math.Max(0, Math.Min(Height - 1, y));
        var cw = Math.Max(1, Math.Min(Width - sx, width));
        var ch = Math.Max(1, Math.Min(Height - sy, height));

        var dstStride = cw * 4;
        var dst = new byte[dstStride * ch];
        for (var row = 0; row < ch; row++)
        {
            Buffer.BlockCopy(
                Pixels,
                (sy + row) * Stride + sx * 4,
                dst,
                row * dstStride,
                dstStride);
        }
        return new PixelBuffer(cw, ch, ChannelOrder, dst, dstStride);
    }

    /// <summary>
    /// Forces every pixel's alpha channel to 255 (opaque). Necessary after Win32 BitBlt, which leaves alpha = 0.
    /// </summary>
    public void ForceOpaqueAlpha()
    {
        for (var y = 0; y < Height; y++)
        {
            var rowOffset = y * Stride;
            for (var x = 0; x < Width; x++)
            {
                Pixels[rowOffset + x * 4 + 3] = 255;
            }
        }
    }

    public (byte R, byte G, byte B, byte A) ReadRaw(int x, int y)
    {
        var idx = y * Stride + x * 4;
        if (ChannelOrder == PixelChannelOrder.Bgra32)
        {
            return (Pixels[idx + 2], Pixels[idx + 1], Pixels[idx], Pixels[idx + 3]);
        }
        return (Pixels[idx], Pixels[idx + 1], Pixels[idx + 2], Pixels[idx + 3]);
    }

    public void WriteRaw(int x, int y, byte r, byte g, byte b, byte a)
    {
        var idx = y * Stride + x * 4;
        if (ChannelOrder == PixelChannelOrder.Bgra32)
        {
            Pixels[idx] = b;
            Pixels[idx + 1] = g;
            Pixels[idx + 2] = r;
            Pixels[idx + 3] = a;
        }
        else
        {
            Pixels[idx] = r;
            Pixels[idx + 1] = g;
            Pixels[idx + 2] = b;
            Pixels[idx + 3] = a;
        }
    }
}

public static class ColorSampler
{
    public static SRGBColor? SampleSrgb(PixelBuffer buffer, int pixelX, int pixelY)
    {
        if (buffer.Width <= 0 || buffer.Height <= 0)
        {
            return null;
        }
        var x = Math.Max(0, Math.Min(buffer.Width - 1, pixelX));
        var y = Math.Max(0, Math.Min(buffer.Height - 1, pixelY));
        var (r, g, b, a) = buffer.ReadRaw(x, y);
        return UnpremultipliedColor(r, g, b, a);
    }

    public static SRGBColor? SampleSrgb(PixelBuffer buffer, PointD logicalPoint, CaptureGeometry geometry)
    {
        var (x, y) = CoordinateMapper.LogicalPointToPixel(logicalPoint, geometry);
        return SampleSrgb(buffer, x, y);
    }

    /// <summary>
    /// Extracts a (2*radius+1) x (2*radius+1) sRGB pixel patch centered on (pixelX, pixelY)
    /// for the live selection magnifier loupe. Pads out-of-bounds pixels with dark slate (20, 20, 26, 255).
    /// </summary>
    public static (PixelBuffer Patch, SRGBColor CenterColor)? SampleSrgbPatch(
        PixelBuffer buffer,
        int centerPixelX,
        int centerPixelY,
        int radius = 5)
    {
        if (buffer.Width <= 0 || buffer.Height <= 0 || radius < 0)
        {
            return null;
        }
        var side = radius * 2 + 1;
        var clampedCenterX = Math.Max(0, Math.Min(buffer.Width - 1, centerPixelX));
        var clampedCenterY = Math.Max(0, Math.Min(buffer.Height - 1, centerPixelY));
        var desiredX = clampedCenterX - radius;
        var desiredY = clampedCenterY - radius;

        var patch = new PixelBuffer(side, side, PixelChannelOrder.Bgra32);
        for (var py = 0; py < side; py++)
        {
            var srcY = desiredY + py;
            for (var px = 0; px < side; px++)
            {
                var srcX = desiredX + px;
                if (srcX >= 0 && srcX < buffer.Width && srcY >= 0 && srcY < buffer.Height)
                {
                    var (r, g, b, a) = buffer.ReadRaw(srcX, srcY);
                    var c = UnpremultipliedColor(r, g, b, a);
                    patch.WriteRaw(px, py, c.Red, c.Green, c.Blue, c.Alpha);
                }
                else
                {
                    // Dark slate padding around screen edges: (0.08, 0.08, 0.10, 1.0)
                    patch.WriteRaw(px, py, 20, 20, 26, 255);
                }
            }
        }

        var (cr, cg, cb, ca) = patch.ReadRaw(radius, radius);
        return (patch, new SRGBColor(cr, cg, cb, ca));
    }

    /// <summary>
    /// Converts a Display P3 color (normalized 0..1 components) to clamped sRGB bytes.
    /// </summary>
    public static SRGBColor DisplayP3ToSrgb(double rP3, double gP3, double bP3, double alpha = 1.0)
    {
        static double SrgbToLinear(double c)
            => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

        static double LinearToSrgb(double c)
        {
            if (c <= 0.0) return 0.0;
            if (c >= 1.0) return 1.0;
            return c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1.0 / 2.4) - 0.055;
        }

        var r = SrgbToLinear(rP3);
        var g = SrgbToLinear(gP3);
        var b = SrgbToLinear(bP3);

        // Standard Display P3 (D65) linear -> sRGB (D65) linear matrix
        var sr = 1.2249401 * r - 0.2249402 * g + 0.0000000 * b;
        var sg = -0.0420569 * r + 1.0420571 * g + 0.0000000 * b;
        var sb = -0.0196376 * r - 0.0786361 * g + 1.0982735 * b;

        static byte ToByte(double v)
            => (byte)Math.Max(0, Math.Min(255, CoordinateMapper.RoundAwayFromZero(v * 255.0)));

        return new SRGBColor(
            ToByte(LinearToSrgb(sr)),
            ToByte(LinearToSrgb(sg)),
            ToByte(LinearToSrgb(sb)),
            ToByte(alpha));
    }

    public static SRGBColor UnpremultipliedColor(byte r, byte g, byte b, byte a)
    {
        if (a == 255 || a == 0)
        {
            return new SRGBColor(r, g, b, a);
        }
        var af = a / 255.0;
        static byte Unpremul(byte c, double alphaFactor)
            => (byte)Math.Max(0, Math.Min(255, CoordinateMapper.RoundAwayFromZero(c / alphaFactor)));
        return new SRGBColor(Unpremul(r, af), Unpremul(g, af), Unpremul(b, af), a);
    }
}
