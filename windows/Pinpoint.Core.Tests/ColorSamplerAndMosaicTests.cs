using Pinpoint.Core.Color;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Pinpoint.Core.Rendering;
using Xunit;

namespace Pinpoint.Core.Tests;

public class ColorSamplerAndMosaicTests
{
    [Fact]
    public void SamplesExactSrgbHex()
    {
        var buffer = new PixelBuffer(10, 10, PixelChannelOrder.Bgra32);
        for (var y = 0; y < 10; y++)
        {
            for (var x = 0; x < 10; x++)
            {
                buffer.WriteRaw(x, y, 59, 130, 246, 255); // #3B82F6
            }
        }
        var sampled = ColorSampler.SampleSrgb(buffer, 5, 5);
        Assert.NotNull(sampled);
        Assert.Equal("#3B82F6", sampled.Value.Hex);
    }

    [Fact]
    public void ConvertsDisplayP3ExplicitlyToSrgb()
    {
        // Saturated P3 green-ish color where Display P3 != sRGB channels.
        var converted = ColorSampler.DisplayP3ToSrgb(0.2, 0.7, 0.3, 1.0);
        // Raw unconverted P3 (0.2, 0.7, 0.3) would be #33B34D.
        Assert.NotEqual("#33B34D", converted.Hex);
        Assert.True(converted.Green > converted.Red);
        Assert.True(converted.Green > converted.Blue);
    }

    [Fact]
    public void PatchSamplingHandlesEdgesSafely()
    {
        var buffer = new PixelBuffer(4, 4, PixelChannelOrder.Bgra32);
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                buffer.WriteRaw(x, y, 255, 0, 0, 255);
            }
        }

        var result = ColorSampler.SampleSrgbPatch(buffer, 0, 0, radius: 5);
        Assert.NotNull(result);
        Assert.Equal(11, result.Value.Patch.Width);
        Assert.Equal(11, result.Value.Patch.Height);
        Assert.Equal("#FF0000", result.Value.CenterColor.Hex);
        // Out-of-bounds top-left pixel should be dark slate padding
        var pad = ColorSampler.SampleSrgb(result.Value.Patch, 0, 0);
        Assert.Equal(new SRGBColor(20, 20, 26, 255), pad);
    }

    [Fact]
    public void ForceOpaqueAlphaFixesBitBltZeroAlpha()
    {
        var buffer = new PixelBuffer(2, 2, PixelChannelOrder.Bgra32);
        buffer.WriteRaw(0, 0, 12, 34, 56, 0);
        buffer.ForceOpaqueAlpha();
        var (r, g, b, a) = buffer.ReadRaw(0, 0);
        Assert.Equal((byte)12, r);
        Assert.Equal((byte)34, g);
        Assert.Equal((byte)56, b);
        Assert.Equal((byte)255, a);
    }

    [Fact]
    public void PixelMosaicAppliesIrreversibleUniformBlocks()
    {
        var geom = new CaptureGeometry(new SizeD(200, 120), new SizeD(400, 240), 2.0);
        var source = new PixelBuffer(400, 240, PixelChannelOrder.Bgra32);
        for (var y = 0; y < 240; y++)
        {
            for (var x = 0; x < 400; x++)
            {
                var inside = x >= 40 && x < 120 && y >= 40 && y < 120;
                var v = inside && ((x / 2) % 2 == 0) ? (byte)0 : (byte)255;
                source.WriteRaw(x, y, v, v, v, 255);
            }
        }

        var redacted = PixelMosaic.ApplyRedactions(
            source,
            geom,
            [new RedactionRegion(new RectD(20, 20, 40, 40), blockSizePoints: 8)]);

        var pA = ColorSampler.SampleSrgb(redacted, 40, 45);
        var pB = ColorSampler.SampleSrgb(redacted, 42, 45);
        Assert.Equal(pA, pB);
        Assert.NotNull(pA);
        Assert.InRange(pA.Value.Red, 80, 175);

        var outside = ColorSampler.SampleSrgb(redacted, 5, 5);
        Assert.Equal("#FFFFFF", outside?.Hex);
    }
}
