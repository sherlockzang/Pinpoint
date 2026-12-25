using System.Globalization;
using Pinpoint.Core.Geometry;

namespace Pinpoint.Core.Models;

public readonly record struct CaptureGeometry
{
    public SizeD LogicalSize { get; init; }
    public SizeD PixelSize { get; init; }
    public double ScaleFactor { get; init; }

    public CaptureGeometry(SizeD logicalSize, SizeD pixelSize, double scaleFactor)
    {
        LogicalSize = logicalSize;
        PixelSize = pixelSize;
        ScaleFactor = Math.Max(1.0, scaleFactor);
    }

    public double ScaleX => PixelSize.Width / Math.Max(1.0, LogicalSize.Width);
    public double ScaleY => PixelSize.Height / Math.Max(1.0, LogicalSize.Height);

    /// <summary>
    /// Windows scale label keeps up to 2 decimal places so 125% displays as "1.25x", 150% as "1.5x", 200% as "2x".
    /// </summary>
    public string ScaleLabel
    {
        get
        {
            var rounded = Math.Round(ScaleFactor, 2, MidpointRounding.AwayFromZero);
            return rounded.ToString("0.##", CultureInfo.InvariantCulture) + "x";
        }
    }
}

public sealed record SourceWindowContext
{
    public string AppName { get; init; } = "";
    public string? WindowTitle { get; init; }
    public string? BundleIdentifier { get; init; }
    public SizeD? WindowLogicalSize { get; init; }
    public uint DisplayID { get; init; }
    public double ScaleFactor { get; init; } = 1.0;

    public string ShortSummary
    {
        get
        {
            var parts = new List<string> { AppName };
            var title = WindowTitle?.Trim();
            if (!string.IsNullOrEmpty(title))
            {
                parts.Add(title);
            }
            return string.Join(" · ", parts);
        }
    }
}

public readonly record struct SRGBColor(byte Red, byte Green, byte Blue, byte Alpha = 255)
{
    public string Hex => string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", Red, Green, Blue);

    public (double R, double G, double B) NormalizedComponents => (Red / 255.0, Green / 255.0, Blue / 255.0);
}

/// <summary>One word, or the punctuation / space between two words, inside a recognized line.</summary>
public sealed record OCRTextSegment(string Text, RectD BoundingBox);

public sealed record OCRTextBlock
{
    public string Text { get; init; } = "";
    /// <summary>Top-left origin in logical pixels within the captured image.</summary>
    public RectD BoundingBox { get; init; }
    public float Confidence { get; init; }
    /// <summary>The line split into words, left to right. Empty when only the whole line is known.</summary>
    public List<OCRTextSegment> Segments { get; init; } = [];
}
