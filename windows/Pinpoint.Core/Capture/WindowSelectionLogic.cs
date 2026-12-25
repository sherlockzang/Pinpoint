using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;

namespace Pinpoint.Core.Capture;

public sealed record WindowInfoSnapshot
{
    public uint WindowId { get; init; }
    public uint OwnerPid { get; init; }
    public string OwnerName { get; init; } = "";
    public string? WindowTitle { get; init; }
    /// <summary>Global top-left coordinates (physical pixels on Windows).</summary>
    public RectD Bounds { get; init; }
    public int Layer { get; init; }
    public double Alpha { get; init; } = 1.0;
}

public static class WindowSelectionLogic
{
    private const int PopUpMenuLayer = 101;
    private static readonly HashSet<string> SystemOwners = new(StringComparer.OrdinalIgnoreCase)
    {
        "Window Server",
        "Dock",
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow"
    };

    /// <summary>
    /// Front-most window under a global point that a user would expect to capture with one click.
    /// </summary>
    public static WindowInfoSnapshot? SelectableWindow(PointD point, IReadOnlyList<WindowInfoSnapshot> windows)
    {
        foreach (var window in windows)
        {
            var isOrdinary = (window.Layer >= 0 && window.Layer < 20) || window.Layer == PopUpMenuLayer;
            if (isOrdinary
                && !string.IsNullOrEmpty(window.OwnerName)
                && !SystemOwners.Contains(window.OwnerName)
                && window.Bounds.Width >= 40
                && window.Bounds.Height >= 40
                && window.Bounds.Contains(point))
            {
                return window;
            }
        }
        return null;
    }

    public static SourceWindowContext ToSourceContext(
        WindowInfoSnapshot window,
        uint displayId,
        double scaleFactor,
        Func<uint, string?>? identifierResolver = null)
    {
        var scale = Math.Max(1.0, scaleFactor);
        return new SourceWindowContext
        {
            AppName = window.OwnerName,
            WindowTitle = window.WindowTitle,
            BundleIdentifier = identifierResolver?.Invoke(window.OwnerPid),
            WindowLogicalSize = new SizeD(window.Bounds.Width / scale, window.Bounds.Height / scale),
            DisplayID = displayId,
            ScaleFactor = scale
        };
    }

    public static SourceWindowContext? DetectSourceWindow(
        RectD selectionRect,
        uint displayId,
        double scaleFactor,
        IReadOnlyList<WindowInfoSnapshot> windows,
        Func<uint, string?>? identifierResolver = null)
    {
        var sel = selectionRect.Standardized;
        var selArea = Math.Max(1.0, sel.Width * sel.Height);
        var center = new PointD(sel.MidX, sel.MidY);

        var normalCandidates = windows
            .Where(w => w.Layer == 0
                        && !string.IsNullOrEmpty(w.OwnerName)
                        && !SystemOwners.Contains(w.OwnerName)
                        && w.Alpha > 0.01
                        && w.Bounds.Intersects(sel))
            .ToList();

        var centerHit = normalCandidates.FirstOrDefault(w => w.Bounds.Contains(center));
        if (centerHit is not null)
        {
            return ToSourceContext(centerHit, displayId, scaleFactor, identifierResolver);
        }

        WindowInfoSnapshot? bestByOverlap = null;
        var bestRatio = -1.0;
        foreach (var candidate in normalCandidates)
        {
            var inter = candidate.Bounds.Intersection(sel);
            if (inter is null) continue;
            var ratio = (inter.Value.Width * inter.Value.Height) / selArea;
            if (ratio > bestRatio)
            {
                bestRatio = ratio;
                bestByOverlap = candidate;
            }
        }
        if (bestByOverlap is not null)
        {
            return ToSourceContext(bestByOverlap, displayId, scaleFactor, identifierResolver);
        }

        var fallback = windows.FirstOrDefault(w =>
            !string.IsNullOrEmpty(w.OwnerName)
            && !SystemOwners.Contains(w.OwnerName)
            && w.Bounds.Contains(center));
        return fallback is null ? null : ToSourceContext(fallback, displayId, scaleFactor, identifierResolver);
    }
}
