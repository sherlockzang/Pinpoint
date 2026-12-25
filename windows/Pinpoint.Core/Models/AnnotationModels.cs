using System.Text.Json.Serialization;
using Pinpoint.Core.Geometry;

namespace Pinpoint.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter<AnnotationKind>))]
public enum AnnotationKind
{
    [JsonStringEnumMemberName("pin")] Pin,
    [JsonStringEnumMemberName("box")] Box,
    [JsonStringEnumMemberName("arrow")] Arrow
}

public static class AnnotationKindExtensions
{
    public static string DisplayName(this AnnotationKind kind) => kind switch
    {
        AnnotationKind.Pin => L.Tr("单点", "Pin"),
        AnnotationKind.Box => L.Tr("区域", "Area"),
        AnnotationKind.Arrow => L.Tr("箭头", "Arrow"),
        _ => kind.ToString()
    };
}

public enum BoxCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

public sealed record AnnotationItem
{
    /// <summary>Smallest side a box can be drawn or resized to (logical pixels).</summary>
    public const double MinimumBoxSide = 6.0;

    public Guid Id { get; init; } = Guid.NewGuid();
    public AnnotationKind Kind { get; init; }
    /// <summary>
    /// Top-left logical pixels within capture.
    /// - Pin: pin badge position
    /// - Box: top-left corner of rectangle
    /// - Arrow: arrow tip (pointing to target UI element)
    /// </summary>
    public PointD Point { get; init; }
    /// <summary>Only used by Box (logical pixels).</summary>
    public SizeD Size { get; init; } = SizeD.Zero;
    /// <summary>Only used by Arrow: arrow start/tail position where numbered badge sits.</summary>
    public PointD? TailPoint { get; init; }
    public string Comment { get; init; } = "";
    public SRGBColor? SrgbColor { get; init; }
    public string? OcrText { get; init; }

    [JsonIgnore]
    public RectD Rect => new RectD(Point.X, Point.Y, Size.Width, Size.Height).Standardized;

    [JsonIgnore]
    public PointD AnchorPoint => Kind switch
    {
        AnnotationKind.Pin => Point,
        AnnotationKind.Box => Rect.Origin,
        AnnotationKind.Arrow => TailPoint ?? Point,
        _ => Point
    };

    [JsonIgnore]
    public PointD SamplePoint => Kind switch
    {
        AnnotationKind.Pin or AnnotationKind.Arrow => Point,
        AnnotationKind.Box => new PointD(Rect.MidX, Rect.MidY),
        _ => Point
    };

    /// <summary>Moves the whole annotation, stopping at the canvas edge without changing its shape.</summary>
    public AnnotationItem Moved(VectorD delta, SizeD canvas)
    {
        RectD extent;
        switch (Kind)
        {
            case AnnotationKind.Pin:
                extent = new RectD(Point.X, Point.Y, 0, 0);
                break;
            case AnnotationKind.Box:
                extent = Rect;
                break;
            case AnnotationKind.Arrow:
                var tail = TailPoint ?? Point;
                extent = new RectD(
                    Math.Min(Point.X, tail.X),
                    Math.Min(Point.Y, tail.Y),
                    Math.Abs(Point.X - tail.X),
                    Math.Abs(Point.Y - tail.Y));
                break;
            default:
                extent = new RectD(Point.X, Point.Y, 0, 0);
                break;
        }

        var dx = Math.Max(-extent.MinX, Math.Min(canvas.Width - extent.MaxX, delta.Dx));
        var dy = Math.Max(-extent.MinY, Math.Min(canvas.Height - extent.MaxY, delta.Dy));

        return this with
        {
            Point = new PointD(Point.X + dx, Point.Y + dy),
            TailPoint = TailPoint.HasValue ? new PointD(TailPoint.Value.X + dx, TailPoint.Value.Y + dy) : null
        };
    }

    /// <summary>Drags one corner of a box while the opposite corner stays put.</summary>
    public AnnotationItem Resized(BoxCorner corner, PointD location, SizeD canvas)
    {
        if (Kind != AnnotationKind.Box)
        {
            return this;
        }

        var r = Rect;
        var @fixed = corner switch
        {
            BoxCorner.TopLeft => new PointD(r.MaxX, r.MaxY),
            BoxCorner.TopRight => new PointD(r.MinX, r.MaxY),
            BoxCorner.BottomLeft => new PointD(r.MaxX, r.MinY),
            BoxCorner.BottomRight => new PointD(r.MinX, r.MinY),
            _ => new PointD(r.MinX, r.MinY)
        };

        static (double Origin, double Length) Span(double anchor, double value, double limit)
        {
            var end = Math.Max(0, Math.Min(limit, value));
            var length = Math.Max(MinimumBoxSide, Math.Abs(end - anchor));
            var growsForward = end >= anchor ? anchor + length <= limit : anchor - length < 0;
            return (growsForward ? anchor : anchor - length, length);
        }

        var x = Span(@fixed.X, location.X, canvas.Width);
        var y = Span(@fixed.Y, location.Y, canvas.Height);

        return this with
        {
            Point = new PointD(x.Origin, y.Origin),
            Size = new SizeD(x.Length, y.Length)
        };
    }
}

public sealed record RedactionRegion
{
    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary>Top-left logical pixels within capture.</summary>
    public RectD Rect { get; init; }
    /// <summary>Mosaic block size in logical pixels.</summary>
    public double BlockSizePoints { get; init; } = 8.0;

    [JsonConstructor]
    public RedactionRegion(Guid id, RectD rect, double blockSizePoints = 8.0)
    {
        Id = id == Guid.Empty ? Guid.NewGuid() : id;
        Rect = rect.Standardized;
        BlockSizePoints = Math.Max(3.0, blockSizePoints);
    }

    public RedactionRegion(RectD rect, double blockSizePoints = 8.0)
        : this(Guid.NewGuid(), rect, blockSizePoints)
    {
    }
}

public sealed record AnnotationDocument
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public string ImagePath { get; init; } = "";
    public string? RawImagePath { get; init; }
    public CaptureGeometry Geometry { get; init; }
    public SourceWindowContext? SourceContext { get; init; }
    public List<AnnotationItem> Annotations { get; init; } = [];
    public List<RedactionRegion> Redactions { get; init; } = [];
    public string GlobalNote { get; init; } = "";
    public BadgeColorTheme BadgeTheme { get; init; } = BadgeColorTheme.Vermilion;

    public AnnotationDocument CloneDeep() => this with
    {
        Annotations = [.. Annotations],
        Redactions = [.. Redactions]
    };
}

public sealed record AnnotationSnapshot
{
    public List<AnnotationItem> Annotations { get; init; } = [];
    public List<RedactionRegion> Redactions { get; init; } = [];

    public AnnotationSnapshot(IEnumerable<AnnotationItem> annotations, IEnumerable<RedactionRegion> redactions)
    {
        Annotations = [.. annotations];
        Redactions = [.. redactions];
    }

    /// <summary>
    /// Undo and redo only cover shapes. Text typed since the snapshot was taken is carried over
    /// so stepping back through the canvas never discards a comment.
    /// </summary>
    public AnnotationSnapshot KeepingComments(IReadOnlyList<AnnotationItem> live)
    {
        var comments = new Dictionary<Guid, string>(live.Count);
        foreach (var item in live)
        {
            comments[item.Id] = item.Comment;
        }

        var restored = new List<AnnotationItem>(Annotations.Count);
        foreach (var item in Annotations)
        {
            restored.Add(comments.TryGetValue(item.Id, out var comment)
                ? item with { Comment = comment }
                : item);
        }
        return new AnnotationSnapshot(restored, Redactions);
    }

    public bool Equals(AnnotationSnapshot? other)
    {
        if (other is null)
        {
            return false;
        }
        return Annotations.SequenceEqual(other.Annotations)
               && Redactions.SequenceEqual(other.Redactions);
    }

    public override int GetHashCode()
    {
        var hc = new HashCode();
        foreach (var a in Annotations) hc.Add(a);
        foreach (var r in Redactions) hc.Add(r);
        return hc.ToHashCode();
    }
}

public sealed class UndoRedoStack<TState> where TState : IEquatable<TState>
{
    private readonly List<TState> _undoHistory = [];
    private readonly List<TState> _redoHistory = [];

    public int Capacity { get; }

    public UndoRedoStack(int capacity = 50)
    {
        Capacity = Math.Max(1, capacity);
    }

    public bool CanUndo => _undoHistory.Count > 0;
    public bool CanRedo => _redoHistory.Count > 0;

    public void RecordBeforeMutation(TState previousState)
    {
        if (_undoHistory.Count > 0 && _undoHistory[^1].Equals(previousState))
        {
            return;
        }
        _undoHistory.Add(previousState);
        if (_undoHistory.Count > Capacity)
        {
            _undoHistory.RemoveRange(0, _undoHistory.Count - Capacity);
        }
        _redoHistory.Clear();
    }

    public bool TryUndo(TState currentState, out TState previousState)
    {
        if (_undoHistory.Count == 0)
        {
            previousState = default!;
            return false;
        }
        previousState = _undoHistory[^1];
        _undoHistory.RemoveAt(_undoHistory.Count - 1);
        _redoHistory.Add(currentState);
        return true;
    }

    public bool TryRedo(TState currentState, out TState nextState)
    {
        if (_redoHistory.Count == 0)
        {
            nextState = default!;
            return false;
        }
        nextState = _redoHistory[^1];
        _redoHistory.RemoveAt(_redoHistory.Count - 1);
        _undoHistory.Add(currentState);
        return true;
    }

    public void Reset()
    {
        _undoHistory.Clear();
        _redoHistory.Clear();
    }
}
