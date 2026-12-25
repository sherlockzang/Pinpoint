using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinpoint.App.Capture;
using Pinpoint.Core.Color;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Pinpoint.Core.Rendering;

namespace Pinpoint.App.Rendering;

public static class AnnotationRenderer
{
    private static readonly Typeface BadgeTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    /// <summary>
    /// Renders the final annotated image at full native pixel resolution:
    /// 1) Applies irreversible pure-CPU pixel mosaic redactions directly on pixel bytes.
    /// 2) Draws boxes, arrows (starting at clamped badge center), and numbered badges with zero scaling.
    /// </summary>
    public static PixelBuffer Render(PixelBuffer basePixels, AnnotationDocument document)
        => Render(basePixels, document.Geometry, document.Annotations, document.Redactions, document.BadgeTheme);

    public static PixelBuffer Render(
        PixelBuffer basePixels,
        CaptureGeometry geometry,
        IReadOnlyList<AnnotationItem> annotations,
        IReadOnlyList<RedactionRegion> redactions,
        BadgeColorTheme badgeTheme)
    {
        var width = basePixels.Width;
        var height = basePixels.Height;

        // Step A: Irreversible CPU block mosaic
        var redacted = PixelMosaic.ApplyRedactions(basePixels, geometry, redactions);
        var baseBitmap = CapturedDisplay.CreateFrozenBitmap(redacted);

        // If no annotations, return redacted opaque buffer directly
        if (annotations.Count == 0)
        {
            var clone = redacted.Clone();
            clone.ForceOpaqueAlpha();
            return clone;
        }

        // Step B: Render boxes, arrows, badges on top at exact native pixel size (96 DPI -> 1 DIP == 1 px)
        var sx = width / Math.Max(1.0, geometry.LogicalSize.Width);
        var sy = height / Math.Max(1.0, geometry.LogicalSize.Height);
        var scale = Math.Max(1.0, (sx + sy) * 0.5);

        var (tr, tg, tb) = badgeTheme.RgbBytes();
        var themeColor = Color.FromRgb(tr, tg, tb);
        var themeBrush = new SolidColorBrush(themeColor);
        var softFillBrush = new SolidColorBrush(Color.FromArgb(20, tr, tg, tb)); // ~8% alpha
        var whiteHaloBrush = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255));
        var arrowHaloBrush = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255));
        var shadowBrush = new SolidColorBrush(Color.FromArgb(96, 0, 0, 0));

        Point ToPixel(PointD p) => new(p.X * sx, p.Y * sy);
        Rect ToPixelRect(RectD r)
        {
            var std = r.Standardized;
            return new Rect(std.X * sx, std.Y * sy, std.Width * sx, std.Height * sy);
        }

        var badgeRadius = 12.0 * scale;
        Point ClampBadgeCenter(Point pt)
        {
            var pad = badgeRadius + 2.0 * scale;
            var cx = Math.Max(pad, Math.Min(width - pad, pt.X));
            var cy = Math.Max(pad, Math.Min(height - pad, pt.Y));
            return new Point(cx, cy);
        }

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(baseBitmap, new Rect(0, 0, width, height));

            // Boxes underneath arrows and badges
            foreach (var item in annotations)
            {
                if (item.Kind != AnnotationKind.Box) continue;
                var br = ToPixelRect(item.Rect);
                var corner = Math.Min(6.0 * scale, Math.Min(br.Width, br.Height) * 0.25);
                var haloPen = new Pen(whiteHaloBrush, 4.5 * scale);
                var strokePen = new Pen(themeBrush, 2.5 * scale);
                dc.DrawRoundedRectangle(softFillBrush, haloPen, br, corner, corner);
                dc.DrawRoundedRectangle(null, strokePen, br, corner, corner);
            }

            // Arrows underneath badges, starting at clamped badge center
            foreach (var item in annotations)
            {
                if (item.Kind != AnnotationKind.Arrow) continue;
                var tip = ToPixel(item.Point);
                var tail = ClampBadgeCenter(ToPixel(item.TailPoint ?? item.Point));
                DrawArrow(dc, tail, tip, scale, themeBrush, arrowHaloBrush);
            }

            // Numbered badges on top
            for (var i = 0; i < annotations.Count; i++)
            {
                var item = annotations[i];
                var rawAnchor = item.Kind switch
                {
                    AnnotationKind.Pin => ToPixel(item.Point),
                    AnnotationKind.Box => new Point(ToPixelRect(item.Rect).Left, ToPixelRect(item.Rect).Top),
                    AnnotationKind.Arrow => ToPixel(item.TailPoint ?? item.Point),
                    _ => ToPixel(item.Point)
                };

                var center = ClampBadgeCenter(rawAnchor);

                // Tiny exact anchor dot if a pin badge had to be clamped away from edge
                var dist = Math.Sqrt(Math.Pow(center.X - rawAnchor.X, 2) + Math.Pow(center.Y - rawAnchor.Y, 2));
                if (item.Kind == AnnotationKind.Pin && dist > 4.0 * scale)
                {
                    dc.DrawEllipse(themeBrush, new Pen(Brushes.White, 1.2 * scale), rawAnchor, 3.0 * scale, 3.0 * scale);
                }

                // Drop shadow + badge circle + border
                dc.DrawEllipse(shadowBrush, null, new Point(center.X, center.Y + 1.5 * scale), badgeRadius, badgeRadius);
                dc.DrawEllipse(themeBrush, new Pen(Brushes.White, 2.0 * scale), center, badgeRadius, badgeRadius);

                var number = i + 1;
                var fontSize = number >= 10 ? 11.5 * scale : 13.0 * scale;
                var ft = new FormattedText(
                    number.ToString(CultureInfo.InvariantCulture),
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    BadgeTypeface,
                    fontSize,
                    Brushes.White,
                    1.0);
                dc.DrawText(ft, new Point(center.X - ft.Width / 2.0, center.Y - ft.Height / 2.0));
            }
        }

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        var stride = width * 4;
        var outBytes = new byte[stride * height];
        rtb.CopyPixels(outBytes, stride, 0);
        var result = new PixelBuffer(width, height, PixelChannelOrder.Bgra32, outBytes, stride);
        result.ForceOpaqueAlpha();
        return result;
    }

    private static void DrawArrow(DrawingContext dc, Point tail, Point tip, double scale, Brush themeBrush, Brush whiteHaloBrush)
    {
        var dx = tip.X - tail.X;
        var dy = tip.Y - tail.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length <= 4.0 * scale) return;

        var ux = dx / length;
        var uy = dy / length;
        var px = -uy;
        var py = ux;

        var headLen = Math.Min(18.0 * scale, length * 0.45);
        var headHalfW = headLen * 0.48;
        var shaftEnd = new Point(tip.X - ux * headLen * 0.72, tip.Y - uy * headLen * 0.72);

        var headGeo = new StreamGeometry();
        using (var ctx = headGeo.Open())
        {
            ctx.BeginFigure(tip, true, true);
            ctx.LineTo(new Point(tip.X - ux * headLen + px * headHalfW, tip.Y - uy * headLen + py * headHalfW), true, false);
            ctx.LineTo(new Point(tip.X - ux * headLen - px * headHalfW, tip.Y - uy * headLen - py * headHalfW), true, false);
        }
        headGeo.Freeze();

        var haloPen = new Pen(whiteHaloBrush, 6.0 * scale) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var headHaloPen = new Pen(Brushes.White, 3.0 * scale) { LineJoin = PenLineJoin.Round };
        dc.DrawLine(haloPen, tail, shaftEnd);
        dc.DrawGeometry(null, headHaloPen, headGeo);

        var shaftPen = new Pen(themeBrush, 3.2 * scale) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawLine(shaftPen, tail, shaftEnd);
        dc.DrawGeometry(themeBrush, null, headGeo);
    }

    public static byte[] EncodePng(PixelBuffer buffer)
        => EncodePng(CapturedDisplay.CreateFrozenBitmap(buffer));

    public static byte[] EncodePng(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    public static PixelBuffer DecodePng(byte[] pngBytes)
    {
        using var ms = new MemoryStream(pngBytes, writable: false);
        var decoder = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        var converted = frame.Format == PixelFormats.Bgra32 || frame.Format == PixelFormats.Pbgra32
            ? (BitmapSource)frame
            : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var w = converted.PixelWidth;
        var h = converted.PixelHeight;
        var stride = w * 4;
        var bytes = new byte[stride * h];
        converted.CopyPixels(bytes, stride, 0);
        var buf = new PixelBuffer(w, h, PixelChannelOrder.Bgra32, bytes, stride);
        buf.ForceOpaqueAlpha();
        return buf;
    }

    public static BitmapSource ConvertToSrgbBitmap(BitmapSource source, ColorContext sourceColorContext)
    {
        var target = new ColorContext(PixelFormats.Bgra32);
        var converted = new ColorConvertedBitmap(source, sourceColorContext, target, PixelFormats.Bgra32);
        converted.Freeze();
        return converted;
    }
}
