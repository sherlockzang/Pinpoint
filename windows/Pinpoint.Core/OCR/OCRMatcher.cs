using System.Text.RegularExpressions;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;

namespace Pinpoint.Core.OCR;

public static partial class OCRMatcher
{
    public const double PointMatchDistance = 64.0;
    public const double BoxFallbackDistance = 24.0;

    /// <summary>Longest text attached to a single point, counting a CJK character as two.</summary>
    private const int PointTextWidth = 28;
    private static readonly HashSet<char> ClauseBreaks = ['，', '。', '；', '！', '？', ',', ';', '!', '?'];
    private static readonly HashSet<char> EdgePunctuation = ['，', '、', '。', '；', '：', ',', ';', ':'];

    public static string? NearestText(
        PointD point,
        IReadOnlyList<OCRTextBlock> blocks,
        double maxDistance = PointMatchDistance)
    {
        if (blocks.Count == 0)
        {
            return null;
        }

        // First prefer direct containment (with slight 6px padding for near-edge clicks).
        var paddedHits = blocks
            .Select(b => (Block: b, Dist: Distance(point, b.BoundingBox.InsetBy(-6, -6))))
            .Where(x => x.Dist == 0)
            .OrderBy(x => x.Block.BoundingBox.Width * x.Block.BoundingBox.Height)
            .ThenByDescending(x => x.Block.Confidence)
            .ToList();

        if (paddedHits.Count > 0)
        {
            var direct = paddedHits[0].Block;
            // Re-apply Swift's area tolerance tie-break cleanly
            if (paddedHits.Count > 1)
            {
                var best = paddedHits[0];
                for (var i = 1; i < paddedHits.Count; i++)
                {
                    var cur = paddedHits[i];
                    var ba = best.Block.BoundingBox.Width * best.Block.BoundingBox.Height;
                    var ca = cur.Block.BoundingBox.Width * cur.Block.BoundingBox.Height;
                    if (Math.Abs(ba - ca) <= 1.0 && cur.Block.Confidence > best.Block.Confidence)
                    {
                        best = cur;
                    }
                }
                direct = best.Block;
            }
            return NormalizeSnippet(TextNear(direct, point), maxLength: 80);
        }

        // Otherwise pick closest block within maxDistance.
        OCRTextBlock? nearest = null;
        var bestDist = double.MaxValue;
        float bestConf = -1f;
        foreach (var block in blocks)
        {
            var d = Distance(point, block.BoundingBox);
            if (d > maxDistance)
            {
                continue;
            }
            if (nearest is null
                || (bestDist - d > 0.5)
                || (Math.Abs(bestDist - d) <= 0.5 && block.Confidence > bestConf))
            {
                nearest = block;
                bestDist = d;
                bestConf = block.Confidence;
            }
        }

        return nearest is null ? null : NormalizeSnippet(TextNear(nearest, point), maxLength: 80);
    }

    public static string? TextInBox(
        RectD rect,
        IReadOnlyList<OCRTextBlock> blocks,
        double fallbackDistance = BoxFallbackDistance)
    {
        if (blocks.Count == 0)
        {
            return null;
        }
        var target = rect.Standardized;

        var inside = new List<OCRTextBlock>();
        foreach (var block in blocks)
        {
            if (block.Segments.Count > 0)
            {
                var part = WordsInside(target, block);
                if (part is not null)
                {
                    inside.Add(part);
                }
                continue;
            }

            var b = block.BoundingBox.Standardized;
            var center = new PointD(b.MidX, b.MidY);
            if (target.Contains(center))
            {
                inside.Add(block);
                continue;
            }

            var inter = target.Intersection(b);
            if (inter is null)
            {
                continue;
            }
            var blockArea = Math.Max(1.0, b.Width * b.Height);
            if ((inter.Value.Width * inter.Value.Height) / blockArea >= 0.3)
            {
                inside.Add(block);
            }
        }

        if (inside.Count > 0)
        {
            inside.Sort((lhs, rhs) =>
            {
                var yDiff = lhs.BoundingBox.MinY - rhs.BoundingBox.MinY;
                var rowTolerance = Math.Min(lhs.BoundingBox.Height, rhs.BoundingBox.Height) * 0.5;
                if (Math.Abs(yDiff) > Math.Max(4.0, rowTolerance))
                {
                    return lhs.BoundingBox.MinY.CompareTo(rhs.BoundingBox.MinY);
                }
                return lhs.BoundingBox.MinX.CompareTo(rhs.BoundingBox.MinX);
            });

            var joined = string.Join(
                " · ",
                inside.Select(b => b.Text.Trim()).Where(t => t.Length > 0));
            return NormalizeSnippet(joined, maxLength: 120);
        }

        var boxCenter = new PointD(target.MidX, target.MidY);
        return NearestText(boxCenter, blocks, fallbackDistance);
    }

    public static string? MatchText(AnnotationItem annotation, IReadOnlyList<OCRTextBlock> blocks)
        => annotation.Kind switch
        {
            AnnotationKind.Pin or AnnotationKind.Arrow => NearestText(annotation.Point, blocks),
            AnnotationKind.Box => TextInBox(annotation.Rect, blocks),
            _ => null
        };

    /// <summary>
    /// Re-derives the text next to every annotation, leaving out anything covered by a redaction.
    /// </summary>
    public static List<AnnotationItem> RefreshText(
        IReadOnlyList<AnnotationItem> annotations,
        IReadOnlyList<OCRTextBlock>? blocks,
        IReadOnlyList<RedactionRegion> redactions)
    {
        if (blocks is { Count: > 0 })
        {
            var visible = blocks
                .Where(block => !redactions.Any(r => r.Rect.Intersects(block.BoundingBox)))
                .ToList();
            return annotations
                .Select(item => item with { OcrText = MatchText(item, visible) })
                .ToList();
        }

        var result = new List<AnnotationItem>(annotations.Count);
        foreach (var item in annotations)
        {
            if (item.OcrText is null)
            {
                result.Add(item);
                continue;
            }
            var reach = item.Kind == AnnotationKind.Box
                ? item.Rect.InsetBy(-BoxFallbackDistance, -BoxFallbackDistance)
                : new RectD(item.Point.X, item.Point.Y, 0, 0).InsetBy(-PointMatchDistance, -PointMatchDistance);
            if (redactions.Any(r => r.Rect.Intersects(reach)))
            {
                result.Add(item with { OcrText = null });
            }
            else
            {
                result.Add(item);
            }
        }
        return result;
    }

    private static OCRTextBlock? WordsInside(RectD target, OCRTextBlock block)
    {
        var line = block.BoundingBox.Standardized;
        var coveredHeight = Math.Min(target.MaxY, line.MaxY) - Math.Max(target.MinY, line.MinY);
        if (coveredHeight < line.Height * 0.5)
        {
            return null;
        }

        var first = -1;
        var last = -1;
        for (var i = 0; i < block.Segments.Count; i++)
        {
            var box = block.Segments[i].BoundingBox;
            if (box.MidX >= target.MinX && box.MidX < target.MaxX)
            {
                if (first == -1) first = i;
                last = i;
            }
        }

        if (first == -1)
        {
            return null;
        }

        var words = block.Segments.GetRange(first, last - first + 1);
        var text = TrimEdgePunctuation(string.Concat(words.Select(w => w.Text)));
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var union = words[0].BoundingBox;
        for (var i = 1; i < words.Count; i++)
        {
            union = union.Union(words[i].BoundingBox);
        }

        return block with
        {
            Text = text,
            BoundingBox = union,
            Segments = []
        };
    }

    private static string TextNear(OCRTextBlock block, PointD point)
    {
        var run = NearestRun(point, block);
        if (run is null)
        {
            return block.Text;
        }

        var (runStart, runEnd) = run.Value;

        bool IsBlank(int index) => block.Segments[index].Text.All(char.IsWhiteSpace);
        bool IsBreak(int index) => block.Segments[index].Text.Any(c => ClauseBreaks.Contains(c));

        string Slice(int from, int to)
        {
            var parts = new string[to - from + 1];
            for (var i = from; i <= to; i++) parts[i - from] = block.Segments[i].Text;
            return TrimEdgePunctuation(string.Concat(parts));
        }

        var whole = Slice(runStart, runEnd);
        if (DisplayWidth(whole) <= PointTextWidth)
        {
            return whole;
        }

        var words = new List<int>();
        for (var i = runStart; i <= runEnd; i++)
        {
            if (!IsBlank(i) && !IsBreak(i))
            {
                words.Add(i);
            }
        }
        if (words.Count == 0)
        {
            return whole;
        }

        var center = words[0];
        var centerDist = HorizontalDistance(point.X, block.Segments[center].BoundingBox);
        for (var i = 1; i < words.Count; i++)
        {
            var idx = words[i];
            var d = HorizontalDistance(point.X, block.Segments[idx].BoundingBox);
            if (d < centerDist)
            {
                center = idx;
                centerDist = d;
            }
        }

        var lower = center;
        var upper = center;
        var width = DisplayWidth(block.Segments[center].Text);
        var cutLeft = false;
        var cutRight = false;
        var canGrowLeft = true;
        var canGrowRight = true;

        while (canGrowLeft || canGrowRight)
        {
            var growLeft = canGrowLeft && (!canGrowRight || center - lower <= upper - center);
            var next = growLeft ? lower - 1 : upper + 1;
            var reachedEnd = next < runStart || next > runEnd || IsBreak(next);
            var nextWidth = reachedEnd ? 0 : DisplayWidth(block.Segments[next].Text);
            if (reachedEnd || width + nextWidth > PointTextWidth)
            {
                if (growLeft)
                {
                    canGrowLeft = false;
                    cutLeft = !reachedEnd;
                }
                else
                {
                    canGrowRight = false;
                    cutRight = !reachedEnd;
                }
                continue;
            }

            width += nextWidth;
            if (growLeft) lower = next;
            else upper = next;
        }

        return (cutLeft ? "…" : "") + Slice(lower, upper) + (cutRight ? "…" : "");
    }

    private static (int Start, int End)? NearestRun(PointD point, OCRTextBlock block)
    {
        if (block.Segments.Count == 0)
        {
            return null;
        }

        var runs = new List<(int Start, int End)>();
        var start = -1;
        var previous = -1;
        for (var i = 0; i < block.Segments.Count; i++)
        {
            var seg = block.Segments[i];
            if (seg.Text.All(char.IsWhiteSpace))
            {
                continue;
            }
            if (start != -1 && previous != -1 &&
                seg.BoundingBox.MinX - block.Segments[previous].BoundingBox.MaxX > block.BoundingBox.Height * 0.5)
            {
                runs.Add((start, previous));
                start = i;
            }
            else if (start == -1)
            {
                start = i;
            }
            previous = i;
        }
        if (start != -1 && previous != -1)
        {
            runs.Add((start, previous));
        }

        if (runs.Count == 0)
        {
            return null;
        }

        double Gap((int Start, int End) run)
        {
            var left = block.Segments[run.Start].BoundingBox.MinX;
            var right = block.Segments[run.End].BoundingBox.MaxX;
            return Math.Max(0, Math.Max(left - point.X, point.X - right));
        }

        var best = runs[0];
        var bestGap = Gap(best);
        for (var i = 1; i < runs.Count; i++)
        {
            var g = Gap(runs[i]);
            if (g < bestGap)
            {
                best = runs[i];
                bestGap = g;
            }
        }
        return best;
    }

    private static double HorizontalDistance(double x, RectD box)
        => Math.Max(0, Math.Max(box.MinX - x, x - box.MaxX));

    private static int DisplayWidth(string text)
    {
        var width = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            width += rune.Value > 0x2E7F ? 2 : 1;
        }
        return width;
    }

    private static double Distance(PointD point, RectD rect)
    {
        var r = rect.Standardized;
        double dx;
        if (point.X < r.MinX) dx = r.MinX - point.X;
        else if (point.X > r.MaxX) dx = point.X - r.MaxX;
        else dx = 0;

        double dy;
        if (point.Y < r.MinY) dy = r.MinY - point.Y;
        else if (point.Y > r.MaxY) dy = point.Y - r.MaxY;
        else dy = 0;

        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static string TrimEdgePunctuation(string text)
    {
        var start = 0;
        var end = text.Length - 1;
        while (start <= end && (char.IsWhiteSpace(text[start]) || EdgePunctuation.Contains(text[start])))
        {
            start++;
        }
        while (end >= start && (char.IsWhiteSpace(text[end]) || EdgePunctuation.Contains(text[end])))
        {
            end--;
        }
        return start > end ? "" : text.Substring(start, end - start + 1);
    }

    private static string? NormalizeSnippet(string text, int maxLength)
    {
        var cleaned = WhitespaceRegex().Replace(text.Replace('\n', ' '), " ").Trim();
        if (cleaned.Length == 0)
        {
            return null;
        }
        if (cleaned.Length <= maxLength)
        {
            return cleaned;
        }
        return cleaned[..(maxLength - 1)] + "…";
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
