namespace Pinpoint.Core.Geometry;

public readonly record struct PointD(double X, double Y)
{
    public static readonly PointD Zero = new(0, 0);
}

public readonly record struct VectorD(double Dx, double Dy)
{
    public static readonly VectorD Zero = new(0, 0);
}

public readonly record struct SizeD(double Width, double Height)
{
    public static readonly SizeD Zero = new(0, 0);
    public bool IsEmpty => Width <= 0 || Height <= 0;
}

public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public static readonly RectD Zero = new(0, 0, 0, 0);

    public PointD Origin => new(X, Y);
    public SizeD Size => new(Width, Height);

    public RectD Standardized
    {
        get
        {
            var x = Width < 0 ? X + Width : X;
            var y = Height < 0 ? Y + Height : Y;
            return new RectD(x, y, Math.Abs(Width), Math.Abs(Height));
        }
    }

    public double MinX => Width < 0 ? X + Width : X;
    public double MinY => Height < 0 ? Y + Height : Y;
    public double MaxX => Width < 0 ? X : X + Width;
    public double MaxY => Height < 0 ? Y : Y + Height;
    public double MidX => (MinX + MaxX) * 0.5;
    public double MidY => (MinY + MaxY) * 0.5;
    public bool IsEmpty => Math.Abs(Width) <= 0 || Math.Abs(Height) <= 0;

    public bool Contains(PointD p)
    {
        var r = Standardized;
        return p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height;
    }

    public bool Intersects(RectD other)
    {
        var a = Standardized;
        var b = other.Standardized;
        return a.MinX < b.MaxX && a.MaxX > b.MinX && a.MinY < b.MaxY && a.MaxY > b.MinY;
    }

    public RectD? Intersection(RectD other)
    {
        var a = Standardized;
        var b = other.Standardized;
        var minX = Math.Max(a.MinX, b.MinX);
        var minY = Math.Max(a.MinY, b.MinY);
        var maxX = Math.Min(a.MaxX, b.MaxX);
        var maxY = Math.Min(a.MaxY, b.MaxY);
        if (maxX < minX || maxY < minY)
        {
            return null;
        }
        return new RectD(minX, minY, maxX - minX, maxY - minY);
    }

    public RectD Union(RectD other)
    {
        var a = Standardized;
        var b = other.Standardized;
        var minX = Math.Min(a.MinX, b.MinX);
        var minY = Math.Min(a.MinY, b.MinY);
        var maxX = Math.Max(a.MaxX, b.MaxX);
        var maxY = Math.Max(a.MaxY, b.MaxY);
        return new RectD(minX, minY, maxX - minX, maxY - minY);
    }

    public RectD InsetBy(double dx, double dy)
    {
        var r = Standardized;
        return new RectD(r.X + dx, r.Y + dy, r.Width - dx * 2, r.Height - dy * 2);
    }

    public static RectD FromLTRB(double left, double top, double right, double bottom)
        => new(left, top, right - left, bottom - top);
}
