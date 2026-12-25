using Pinpoint.Core.Models;

namespace Pinpoint.Core.Geometry;

public readonly record struct MonitorDescriptor(uint MonitorId, RectD PhysicalBounds, double ScaleFactor)
{
    public double EffectiveScale => Math.Max(1.0, ScaleFactor);
    public SizeD LogicalSize => new(
        PhysicalBounds.Width / EffectiveScale,
        PhysicalBounds.Height / EffectiveScale);
}

public static class CoordinateMapper
{
    public static double RoundAwayFromZero(double value)
        => Math.Round(value, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Converts a rectangle from bottom-left global coordinates to top-left global coordinates.
    /// </summary>
    public static RectD BottomLeftGlobalRectToTopLeft(RectD rect, double primaryScreenHeight)
    {
        var r = rect.Standardized;
        return new RectD(r.X, primaryScreenHeight - r.Y - r.Height, r.Width, r.Height);
    }

    /// <summary>
    /// Converts a rectangle from top-left global coordinates to bottom-left global coordinates.
    /// </summary>
    public static RectD TopLeftGlobalRectToBottomLeft(RectD rect, double primaryScreenHeight)
    {
        var r = rect.Standardized;
        return new RectD(r.X, primaryScreenHeight - r.Y - r.Height, r.Width, r.Height);
    }

    /// <summary>
    /// Converts a global physical pixel point (Windows virtual screen coords, possibly negative)
    /// to monitor-local top-left logical pixels.
    /// </summary>
    public static PointD GlobalPhysicalPointToMonitorLogical(PointD physicalPoint, MonitorDescriptor monitor)
    {
        var scale = monitor.EffectiveScale;
        return new PointD(
            (physicalPoint.X - monitor.PhysicalBounds.X) / scale,
            (physicalPoint.Y - monitor.PhysicalBounds.Y) / scale);
    }

    /// <summary>
    /// Converts a global physical pixel rectangle to monitor-local top-left logical pixels.
    /// </summary>
    public static RectD GlobalPhysicalRectToMonitorLogical(RectD physicalRect, MonitorDescriptor monitor)
    {
        var r = physicalRect.Standardized;
        var scale = monitor.EffectiveScale;
        return new RectD(
            (r.X - monitor.PhysicalBounds.X) / scale,
            (r.Y - monitor.PhysicalBounds.Y) / scale,
            r.Width / scale,
            r.Height / scale);
    }

    /// <summary>
    /// Converts a monitor-local top-left logical rectangle to global physical pixel coordinates.
    /// </summary>
    public static RectD MonitorLogicalRectToGlobalPhysical(RectD logicalRect, MonitorDescriptor monitor)
    {
        var r = logicalRect.Standardized;
        var scale = monitor.EffectiveScale;
        return new RectD(
            monitor.PhysicalBounds.X + r.X * scale,
            monitor.PhysicalBounds.Y + r.Y * scale,
            r.Width * scale,
            r.Height * scale);
    }

    /// <summary>
    /// Maps a monitor-local top-left logical selection rectangle to an exact clamped physical pixel crop rect
    /// inside that monitor's captured image.
    /// </summary>
    public static RectD MonitorLogicalRectToPixelCropRect(RectD logicalRect, MonitorDescriptor monitor)
    {
        return TopLeftRectToPixelCropRect(
            logicalRect,
            monitor.LogicalSize,
            monitor.PhysicalBounds.Size);
    }

    /// <summary>
    /// Finds the monitor whose physical pixel bounds contain the given global physical point.
    /// </summary>
    public static MonitorDescriptor? FindMonitorContainingPhysicalPoint(
        PointD physicalPoint,
        IReadOnlyList<MonitorDescriptor> monitors)
    {
        foreach (var monitor in monitors)
        {
            var b = monitor.PhysicalBounds.Standardized;
            if (physicalPoint.X >= b.MinX && physicalPoint.X < b.MaxX &&
                physicalPoint.Y >= b.MinY && physicalPoint.Y < b.MaxY)
            {
                return monitor;
            }
        }
        return monitors.Count > 0 ? monitors[0] : null;
    }

    /// <summary>
    /// Maps a top-left logical selection rectangle on a display to a pixel-accurate crop rect,
    /// clamped within the image bounds.
    /// </summary>
    public static RectD TopLeftRectToPixelCropRect(
        RectD rect,
        SizeD displayLogicalSize,
        SizeD imagePixelSize)
    {
        var r = rect.Standardized;
        var sx = imagePixelSize.Width / Math.Max(1.0, displayLogicalSize.Width);
        var sy = imagePixelSize.Height / Math.Max(1.0, displayLogicalSize.Height);

        var minX = Math.Max(0, Math.Min(imagePixelSize.Width - 1, Math.Floor(r.MinX * sx)));
        var minY = Math.Max(0, Math.Min(imagePixelSize.Height - 1, Math.Floor(r.MinY * sy)));
        var maxX = Math.Max(minX + 1, Math.Min(imagePixelSize.Width, Math.Ceiling(r.MaxX * sx)));
        var maxY = Math.Max(minY + 1, Math.Min(imagePixelSize.Height, Math.Ceiling(r.MaxY * sy)));

        return new RectD(minX, minY, maxX - minX, maxY - minY);
    }

    /// <summary>
    /// Maps a top-left logical point to clamped pixel coordinates (x, y) inside geometry.PixelSize.
    /// </summary>
    public static (int X, int Y) LogicalPointToPixel(PointD point, CaptureGeometry geometry)
    {
        var maxX = Math.Max(0, (int)Math.Floor(geometry.PixelSize.Width) - 1);
        var maxY = Math.Max(0, (int)Math.Floor(geometry.PixelSize.Height) - 1);

        var rawX = (int)RoundAwayFromZero(point.X * geometry.ScaleX);
        var rawY = (int)RoundAwayFromZero(point.Y * geometry.ScaleY);

        return (
            Math.Max(0, Math.Min(maxX, rawX)),
            Math.Max(0, Math.Min(maxY, rawY)));
    }

    /// <summary>
    /// Maps a top-left logical rectangle to a top-left pixel rectangle clamped to geometry.PixelSize.
    /// </summary>
    public static RectD LogicalRectToPixelRect(RectD rect, CaptureGeometry geometry)
    {
        var r = rect.Standardized;
        var pw = Math.Max(1.0, geometry.PixelSize.Width);
        var ph = Math.Max(1.0, geometry.PixelSize.Height);

        var minX = Math.Max(0, Math.Min(pw, Math.Floor(r.MinX * geometry.ScaleX)));
        var minY = Math.Max(0, Math.Min(ph, Math.Floor(r.MinY * geometry.ScaleY)));
        var maxX = Math.Max(minX, Math.Min(pw, Math.Ceiling(r.MaxX * geometry.ScaleX)));
        var maxY = Math.Max(minY, Math.Min(ph, Math.Ceiling(r.MaxY * geometry.ScaleY)));

        return new RectD(minX, minY, maxX - minX, maxY - minY);
    }

    /// <summary>
    /// Returns clamped (x%, y%) relative percentages for a top-left logical point inside logicalSize.
    /// </summary>
    public static (double XPercent, double YPercent) RelativePercent(PointD point, SizeD logicalSize)
    {
        var w = Math.Max(1.0, logicalSize.Width);
        var h = Math.Max(1.0, logicalSize.Height);
        var xp = Math.Max(0.0, Math.Min(100.0, (point.X / w) * 100.0));
        var yp = Math.Max(0.0, Math.Min(100.0, (point.Y / h) * 100.0));
        return (xp, yp);
    }

    /// <summary>
    /// Returns clamped relative percentage box (x%, y%, w%, h%).
    /// </summary>
    public static (double X, double Y, double W, double H) RelativePercentRect(RectD rect, SizeD logicalSize)
    {
        var r = rect.Standardized;
        var w = Math.Max(1.0, logicalSize.Width);
        var h = Math.Max(1.0, logicalSize.Height);
        var xp = Math.Max(0.0, Math.Min(100.0, (r.MinX / w) * 100.0));
        var yp = Math.Max(0.0, Math.Min(100.0, (r.MinY / h) * 100.0));
        var wp = Math.Max(0.0, Math.Min(100.0, (r.Width / w) * 100.0));
        var hp = Math.Max(0.0, Math.Min(100.0, (r.Height / h) * 100.0));
        return (xp, yp, wp, hp);
    }

    /// <summary>
    /// Converts a normalized bounding box (bottom-left origin, [0,1]) to top-left logical pixels.
    /// </summary>
    public static RectD NormalizedBottomLeftRectToTopLeft(RectD rect, SizeD logicalSize)
    {
        var r = rect.Standardized;
        var w = logicalSize.Width;
        var h = logicalSize.Height;
        return new RectD(
            r.X * w,
            (1.0 - r.Y - r.Height) * h,
            r.Width * w,
            r.Height * h);
    }

    /// <summary>
    /// Converts a top-left logical rectangle to a normalized ROI (bottom-left origin, [0,1]).
    /// </summary>
    public static RectD TopLeftRectToNormalizedBottomLeft(RectD rect, SizeD logicalSize)
    {
        var r = rect.Standardized;
        var w = Math.Max(1.0, logicalSize.Width);
        var h = Math.Max(1.0, logicalSize.Height);
        var x = Math.Max(0.0, Math.Min(1.0, r.X / w));
        var yTop = Math.Max(0.0, Math.Min(1.0, r.Y / h));
        var width = Math.Max(0.0, Math.Min(1.0 - x, r.Width / w));
        var height = Math.Max(0.0, Math.Min(1.0 - yTop, r.Height / h));
        var yBottom = 1.0 - yTop - height;
        return new RectD(x, Math.Max(0.0, yBottom), width, height);
    }
}
