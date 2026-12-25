namespace Pinpoint.Core.Geometry;

/// <summary>
/// Zoom / pan state of the annotation canvas. Pure geometry in view coordinates.
/// </summary>
public struct CanvasViewport : IEquatable<CanvasViewport>
{
    public const double MaximumZoom = 8.0;

    public SizeD LogicalSize { get; }
    public double Padding { get; set; } = 14.0;
    public double MaximumFitScale { get; set; } = 1.5;

    /// <summary>1 means "fit to window".</summary>
    public double ZoomFactor { get; private set; } = 1.0;
    private VectorD _offset = VectorD.Zero;

    public CanvasViewport(SizeD logicalSize)
    {
        LogicalSize = logicalSize;
    }

    public readonly bool IsZoomed => ZoomFactor > 1.0;

    /// <summary>Where the whole image sits inside bounds, after zoom and pan.</summary>
    public readonly RectD ImageRect(RectD bounds)
    {
        var fit = FitRect(bounds);
        if (!IsZoomed || fit.IsEmpty)
        {
            return fit;
        }
        return ZoomedRect(fit, ZoomFactor, Clamped(_offset, ZoomFactor, bounds));
    }

    /// <summary>Zooms while keeping the image point under anchor in place.</summary>
    public void Zoom(double factor, PointD anchor, RectD bounds)
    {
        var current = ImageRect(bounds);
        if (current.IsEmpty || factor <= 0)
        {
            return;
        }

        var target = Math.Max(1.0, Math.Min(MaximumZoom, ZoomFactor * factor));
        if (target <= 1.0)
        {
            Reset();
            return;
        }

        var fit = FitRect(bounds);
        var size = new SizeD(fit.Width * target, fit.Height * target);
        var nx = (anchor.X - current.MinX) / current.Width;
        var ny = (anchor.Y - current.MinY) / current.Height;
        var origin = new PointD(anchor.X - nx * size.Width, anchor.Y - ny * size.Height);
        ZoomFactor = target;
        _offset = Clamped(
            new VectorD(
                origin.X + size.Width / 2.0 - fit.MidX,
                origin.Y + size.Height / 2.0 - fit.MidY),
            target,
            bounds);
    }

    public void Pan(VectorD delta, RectD bounds)
    {
        if (!IsZoomed)
        {
            return;
        }
        _offset = Clamped(new VectorD(_offset.Dx + delta.Dx, _offset.Dy + delta.Dy), ZoomFactor, bounds);
    }

    public void Reset()
    {
        ZoomFactor = 1.0;
        _offset = VectorD.Zero;
    }

    private readonly RectD FitRect(RectD bounds)
    {
        var available = bounds.InsetBy(Padding, Padding);
        if (available.Width <= 10 || available.Height <= 10)
        {
            return RectD.Zero;
        }

        var width = Math.Max(1.0, LogicalSize.Width);
        var height = Math.Max(1.0, LogicalSize.Height);
        var scale = Math.Min(Math.Min(available.Width / width, available.Height / height), MaximumFitScale);
        var size = new SizeD(width * scale, height * scale);
        return new RectD(
            available.MidX - size.Width / 2.0,
            available.MidY - size.Height / 2.0,
            size.Width,
            size.Height);
    }

    private static RectD ZoomedRect(RectD fit, double zoom, VectorD offset)
    {
        var size = new SizeD(fit.Width * zoom, fit.Height * zoom);
        return new RectD(
            fit.MidX + offset.Dx - size.Width / 2.0,
            fit.MidY + offset.Dy - size.Height / 2.0,
            size.Width,
            size.Height);
    }

    private readonly VectorD Clamped(VectorD offset, double zoom, RectD bounds)
    {
        var available = bounds.InsetBy(Padding, Padding);
        var fit = FitRect(bounds);
        var slackX = Math.Max(0.0, (fit.Width * zoom - available.Width) / 2.0);
        var slackY = Math.Max(0.0, (fit.Height * zoom - available.Height) / 2.0);
        return new VectorD(
            Math.Max(-slackX, Math.Min(slackX, offset.Dx)),
            Math.Max(-slackY, Math.Min(slackY, offset.Dy)));
    }

    public readonly bool Equals(CanvasViewport other)
        => LogicalSize == other.LogicalSize
           && Padding.Equals(other.Padding)
           && MaximumFitScale.Equals(other.MaximumFitScale)
           && ZoomFactor.Equals(other.ZoomFactor)
           && _offset == other._offset;

    public override readonly bool Equals(object? obj) => obj is CanvasViewport other && Equals(other);
    public override readonly int GetHashCode() => HashCode.Combine(LogicalSize, Padding, MaximumFitScale, ZoomFactor, _offset);
    public static bool operator ==(CanvasViewport left, CanvasViewport right) => left.Equals(right);
    public static bool operator !=(CanvasViewport left, CanvasViewport right) => !left.Equals(right);
}
