using System.Text;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;

namespace Pinpoint.Core.OCR;

public readonly record struct OcrWordToken(string Text, RectD PixelBounds);

/// <summary>
/// Assembles word tokens returned by Windows.Media.Ocr into OCRTextBlock + OCRTextSegment items.
/// Windows.Media.Ocr inserts spaces between individual CJK characters; this removes spaces between CJK
/// tokens while preserving spaces between Latin/numeric words and keeping segment bounding boxes aligned.
/// </summary>
public static class OcrLineAssembler
{
    public static OCRTextBlock? AssembleLine(
        IReadOnlyList<OcrWordToken> tokens,
        SizeD ocrImagePixelSize,
        SizeD logicalSize,
        float confidence = 1.0f)
    {
        if (tokens.Count == 0)
        {
            return null;
        }

        var sx = logicalSize.Width / Math.Max(1.0, ocrImagePixelSize.Width);
        var sy = logicalSize.Height / Math.Max(1.0, ocrImagePixelSize.Height);

        var segments = new List<OCRTextSegment>(tokens.Count * 2);
        var builder = new StringBuilder();
        RectD? lineBounds = null;

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            var text = token.Text.Trim();
            if (text.Length == 0)
            {
                continue;
            }

            var logicalBox = new RectD(
                token.PixelBounds.X * sx,
                token.PixelBounds.Y * sy,
                token.PixelBounds.Width * sx,
                token.PixelBounds.Height * sy);

            if (segments.Count > 0)
            {
                var prev = segments[^1];
                var gap = logicalBox.MinX - prev.BoundingBox.MaxX;
                var wideGap = gap > Math.Max(logicalBox.Height, prev.BoundingBox.Height) * 0.5;
                var shouldInsertSpace = ShouldInsertSpace(prev.Text, text, wideGap);
                if (shouldInsertSpace)
                {
                    var spaceBox = new RectD(
                        prev.BoundingBox.MaxX,
                        Math.Min(prev.BoundingBox.MinY, logicalBox.MinY),
                        Math.Max(0, gap),
                        Math.Max(prev.BoundingBox.Height, logicalBox.Height));
                    segments.Add(new OCRTextSegment(" ", spaceBox));
                    builder.Append(' ');
                }
            }

            segments.Add(new OCRTextSegment(text, logicalBox));
            builder.Append(text);
            lineBounds = lineBounds.HasValue ? lineBounds.Value.Union(logicalBox) : logicalBox;
        }

        if (!lineBounds.HasValue || builder.Length == 0)
        {
            return null;
        }

        return new OCRTextBlock
        {
            Text = builder.ToString(),
            BoundingBox = lineBounds.Value,
            Confidence = confidence,
            Segments = segments
        };
    }

    private static bool ShouldInsertSpace(string previous, string current, bool wideGap)
    {
        if (wideGap)
        {
            return true;
        }
        if (previous.Length == 0 || current.Length == 0)
        {
            return false;
        }
        var lastChar = previous[^1];
        var firstChar = current[0];
        if (IsCjkOrFullWidth(lastChar) && IsCjkOrFullWidth(firstChar))
        {
            return false;
        }
        if (IsCjkOrFullWidth(lastChar) && !IsAsciiWordChar(firstChar))
        {
            return false;
        }
        if (!IsAsciiWordChar(lastChar) && IsCjkOrFullWidth(firstChar))
        {
            return false;
        }
        if (IsCjkOrFullWidth(lastChar) || IsCjkOrFullWidth(firstChar))
        {
            // Keep tight CJK+English combinations compact unless there was a real visual gap.
            return false;
        }
        return true;
    }

    private static bool IsAsciiWordChar(char c)
        => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');

    private static bool IsCjkOrFullWidth(char c)
    {
        return (c >= '\u2E80' && c <= '\u9FFF')
               || (c >= '\u3000' && c <= '\u303F')
               || (c >= '\uFF00' && c <= '\uFFEF')
               || (c >= '\uF900' && c <= '\uFAFF');
    }
}
