using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Xunit;

namespace Pinpoint.Core.Tests;

public class CoordinateMapperTests
{
    [Fact]
    public void ScaleMapping1x2x3x()
    {
        var logical = new SizeD(400, 300);

        foreach (var scale in new[] { 1.0, 2.0, 3.0 })
        {
            var geom = new CaptureGeometry(logical, new SizeD(logical.Width * scale, logical.Height * scale), scale);

            var px = CoordinateMapper.LogicalPointToPixel(new PointD(120.5, 80.25), geom);
            Assert.Equal((int)Math.Round(120.5 * scale, MidpointRounding.AwayFromZero), px.X);
            Assert.Equal((int)Math.Round(80.25 * scale, MidpointRounding.AwayFromZero), px.Y);

            var neg = CoordinateMapper.LogicalPointToPixel(new PointD(-50, -10), geom);
            Assert.Equal(0, neg.X);
            Assert.Equal(0, neg.Y);

            var over = CoordinateMapper.LogicalPointToPixel(new PointD(9999, 9999), geom);
            Assert.Equal((int)(logical.Width * scale) - 1, over.X);
            Assert.Equal((int)(logical.Height * scale) - 1, over.Y);
        }
    }

    [Fact]
    public void TopLeftCropRectRetina()
    {
        var displayLogical = new SizeD(1512, 982);
        var imagePixels = new SizeD(3024, 1964);
        var selection = new RectD(100, 50, 200, 120);

        var crop = CoordinateMapper.TopLeftRectToPixelCropRect(selection, displayLogical, imagePixels);
        Assert.Equal(new RectD(200, 100, 400, 240), crop);

        var overflow = new RectD(1450, 950, 200, 100);
        var clamped = CoordinateMapper.TopLeftRectToPixelCropRect(overflow, displayLogical, imagePixels);
        Assert.Equal(imagePixels.Width, clamped.MaxX);
        Assert.Equal(imagePixels.Height, clamped.MaxY);
        Assert.True(clamped.Width >= 1 && clamped.Height >= 1);
    }

    [Fact]
    public void MultiDisplayBottomLeftTopLeftRoundTrip()
    {
        const double primaryHeight = 1080;
        var rects = new[]
        {
            new RectD(0, 0, 1920, 1080),
            new RectD(1920, 100, 1440, 900),
            new RectD(-1440, 0, 1440, 900),
            new RectD(200, 1080, 1280, 720)
        };

        foreach (var rect in rects)
        {
            var topLeft = CoordinateMapper.BottomLeftGlobalRectToTopLeft(rect, primaryHeight);
            var restored = CoordinateMapper.TopLeftGlobalRectToBottomLeft(topLeft, primaryHeight);
            Assert.True(Math.Abs(restored.MinX - rect.MinX) < 0.001);
            Assert.True(Math.Abs(restored.MinY - rect.MinY) < 0.001);
            Assert.True(Math.Abs(restored.Width - rect.Width) < 0.001);
            Assert.True(Math.Abs(restored.Height - rect.Height) < 0.001);
        }
    }

    [Fact]
    public void RelativePercentAndNormalizedRoundTrip()
    {
        var size = new SizeD(800, 400);
        var pct = CoordinateMapper.RelativePercent(new PointD(200, 300), size);
        Assert.True(Math.Abs(pct.XPercent - 25.0) < 0.001);
        Assert.True(Math.Abs(pct.YPercent - 75.0) < 0.001);

        var topLeftBox = new RectD(160, 80, 240, 120);
        var normalized = CoordinateMapper.TopLeftRectToNormalizedBottomLeft(topLeftBox, size);
        Assert.True(Math.Abs(normalized.MinX - 0.2) < 0.001);
        Assert.True(Math.Abs(normalized.MinY - 0.5) < 0.001);
        Assert.True(Math.Abs(normalized.Width - 0.3) < 0.001);
        Assert.True(Math.Abs(normalized.Height - 0.3) < 0.001);

        var back = CoordinateMapper.NormalizedBottomLeftRectToTopLeft(normalized, size);
        Assert.True(Math.Abs(back.MinX - topLeftBox.MinX) < 0.001);
        Assert.True(Math.Abs(back.MinY - topLeftBox.MinY) < 0.001);
        Assert.True(Math.Abs(back.Width - topLeftBox.Width) < 0.001);
        Assert.True(Math.Abs(back.Height - topLeftBox.Height) < 0.001);
    }

    [Theory]
    [InlineData(1.0, "1x")]
    [InlineData(1.25, "1.25x")]
    [InlineData(1.5, "1.5x")]
    [InlineData(1.75, "1.75x")]
    [InlineData(2.0, "2x")]
    [InlineData(2.25, "2.25x")]
    public void ScaleLabelSupportsUpToTwoDecimals(double scale, string expected)
    {
        var geom = new CaptureGeometry(new SizeD(1000, 500), new SizeD(1000 * scale, 500 * scale), scale);
        Assert.Equal(expected, geom.ScaleLabel);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2.0)]
    public void WindowsDpiScalesMapPhysicalAndLogicalAccurately(double scale)
    {
        var monitor = new MonitorDescriptor(1, new RectD(0, 0, 1920 * scale, 1080 * scale), scale);
        var logical = new RectD(100, 80, 400, 240);
        var globalPhys = CoordinateMapper.MonitorLogicalRectToGlobalPhysical(logical, monitor);
        var backLogical = CoordinateMapper.GlobalPhysicalRectToMonitorLogical(globalPhys, monitor);
        var crop = CoordinateMapper.MonitorLogicalRectToPixelCropRect(logical, monitor);

        Assert.True(Math.Abs(backLogical.X - logical.X) < 0.001);
        Assert.True(Math.Abs(backLogical.Y - logical.Y) < 0.001);
        Assert.Equal(new RectD(100 * scale, 80 * scale, 400 * scale, 240 * scale), crop);
    }

    [Fact]
    public void MixedDpiMultiMonitorWithNegativeCoordinates()
    {
        var primary = new MonitorDescriptor(1, new RectD(0, 0, 2560, 1440), 1.25);
        var left = new MonitorDescriptor(2, new RectD(-1920, 0, 1920, 1080), 1.0);
        var above = new MonitorDescriptor(3, new RectD(0, -1600, 3840, 1600), 1.5);
        var monitors = new[] { primary, left, above };

        var ptLeft = new PointD(-1420, 300);
        var foundLeft = CoordinateMapper.FindMonitorContainingPhysicalPoint(ptLeft, monitors);
        Assert.Equal((uint)2, foundLeft?.MonitorId);
        Assert.Equal(new PointD(500, 300), CoordinateMapper.GlobalPhysicalPointToMonitorLogical(ptLeft, left));

        var ptAbove = new PointD(1500, -1000);
        var foundAbove = CoordinateMapper.FindMonitorContainingPhysicalPoint(ptAbove, monitors);
        Assert.Equal((uint)3, foundAbove?.MonitorId);
        var localAbove = CoordinateMapper.GlobalPhysicalPointToMonitorLogical(ptAbove, above);
        Assert.True(Math.Abs(localAbove.X - 1000.0) < 0.001);
        Assert.True(Math.Abs(localAbove.Y - 400.0) < 0.001);

        var cropAbove = CoordinateMapper.MonitorLogicalRectToPixelCropRect(new RectD(200, 100, 600, 300), above);
        Assert.Equal(new RectD(300, 150, 900, 450), cropAbove);
    }
}
