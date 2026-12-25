using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinpoint.App.Capture;
using Pinpoint.App.Interop;
using Pinpoint.App.Themes;
using Pinpoint.Core.Color;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Pinpoint.Core.Rendering;

namespace Pinpoint.App.Editor;

/// <summary>
/// Interactive annotation canvas backed by CanvasViewport from Pinpoint.Core.
/// IME is disabled here so number keys 1-4 switch tools even when a Chinese IME is active.
/// </summary>
public sealed class AnnotationCanvasControl : FrameworkElement
{
    private readonly PixelBuffer _basePixels;
    private PixelBuffer _visiblePixels;
    private BitmapSource _visibleBitmap;
    private CanvasViewport _viewport;
    private HwndSource? _hwndSource;

    public CaptureGeometry Geometry { get; }
    public PixelBuffer VisiblePixels => _visiblePixels;

    private EditorTool _activeTool = EditorTool.Pin;
    public EditorTool ActiveTool
    {
        get => _activeTool;
        set
        {
            _activeTool = value;
            if (value != EditorTool.Mosaic)
            {
                SelectedRedactionId = null;
            }
            UpdateCursorAtPointer();
        }
    }

    private BadgeColorTheme _badgeTheme = BadgeColorTheme.Vermilion;
    public BadgeColorTheme BadgeTheme
    {
        get => _badgeTheme;
        set
        {
            if (_badgeTheme == value) return;
            _badgeTheme = value;
            InvalidateVisual();
        }
    }

    private List<AnnotationItem> _annotations = [];
    public IReadOnlyList<AnnotationItem> Annotations
    {
        get => _annotations;
        set
        {
            _annotations = [.. value];
            InvalidateVisual();
        }
    }

    private List<RedactionRegion> _redactions = [];
    public IReadOnlyList<RedactionRegion> Redactions
    {
        get => _redactions;
        set
        {
            if (_redactions.SequenceEqual(value)) return;
            _redactions = [.. value];
            _visiblePixels = PixelMosaic.ApplyRedactions(_basePixels, Geometry, _redactions);
            _visibleBitmap = CapturedDisplay.CreateFrozenBitmap(_visiblePixels);
            if (SelectedRedactionId.HasValue && !_redactions.Any(r => r.Id == SelectedRedactionId.Value))
            {
                SelectedRedactionId = null;
            }
            InvalidateVisual();
        }
    }

    private Guid? _selectedAnnotationId;
    public Guid? SelectedAnnotationId
    {
        get => _selectedAnnotationId;
        set
        {
            if (_selectedAnnotationId == value) return;
            _selectedAnnotationId = value;
            InvalidateVisual();
        }
    }

    private Guid? _selectedRedactionId;
    public Guid? SelectedRedactionId
    {
        get => _selectedRedactionId;
        private set
        {
            if (_selectedRedactionId == value) return;
            _selectedRedactionId = value;
            InvalidateVisual();
            RedactionSelected?.Invoke(value);
        }
    }

    public event Action<AnnotationItem>? AnnotationCreated;
    public event Action<RedactionRegion>? RedactionCreated;
    public event Action<Guid?>? AnnotationSelected;
    public event Action<Guid?>? RedactionSelected;
    public event Action? WillChangeAnnotation;
    public event Action<AnnotationItem>? DidChangeAnnotation;
    public event Action<double>? ZoomChanged;

    private enum DragKind { None, Creating, Adjusting }
    private enum Handle { Whole, ArrowTip, ArrowTail, CornerTopLeft, CornerTopRight, CornerBottomLeft, CornerBottomRight }

    private DragKind _dragKind = DragKind.None;
    private PointD _dragStart;
    private PointD _dragCurrent;
    private AnnotationItem? _adjustOriginal;
    private Handle _adjustHandle;
    private bool _adjustChanged;
    private Point _lastPointer;

    private static readonly Typeface BadgeTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private readonly Action<bool> _onThemeChanged;

    public AnnotationCanvasControl(PixelBuffer basePixels, CaptureGeometry geometry, BadgeColorTheme badgeTheme)
    {
        _basePixels = basePixels;
        _visiblePixels = basePixels;
        _visibleBitmap = CapturedDisplay.CreateFrozenBitmap(basePixels);
        Geometry = geometry;
        _badgeTheme = badgeTheme;
        _viewport = new CanvasViewport(geometry.LogicalSize);
        _onThemeChanged = _ => InvalidateVisual();

        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        InputMethod.SetIsInputMethodEnabled(this, false);
        InputMethod.SetPreferredImeState(this, InputMethodState.Off);

        Loaded += (_, _) =>
        {
            AttachHwndHook();
            ThemeManager.ThemeChanged += _onThemeChanged;
        };
        Unloaded += (_, _) =>
        {
            DetachHwndHook();
            ThemeManager.ThemeChanged -= _onThemeChanged;
        };
    }

    private void AttachHwndHook()
    {
        var source = PresentationSource.FromVisual(this) as HwndSource;
        if (source is not null && source != _hwndSource)
        {
            DetachHwndHook();
            _hwndSource = source;
            _hwndSource.AddHook(WndProc);
        }
    }

    private void DetachHwndHook()
    {
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_MOUSEHWHEEL && _viewport.IsZoomed && IsMouseOver)
        {
            var delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
            if (delta != 0)
            {
                _viewport.Pan(new VectorD(-delta * 0.5, 0), BoundsRect);
                InvalidateVisual();
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private RectD BoundsRect => new(0, 0, Math.Max(0, ActualWidth), Math.Max(0, ActualHeight));
    private RectD DisplayedImageRect => _viewport.ImageRect(BoundsRect);

    public void ZoomIn() => ApplyZoom(1.25, new PointD(ActualWidth * 0.5, ActualHeight * 0.5));
    public void ZoomOut() => ApplyZoom(0.8, new PointD(ActualWidth * 0.5, ActualHeight * 0.5));

    public void ZoomToFit()
    {
        _viewport.Reset();
        InvalidateVisual();
        ZoomChanged?.Invoke(_viewport.ZoomFactor);
    }

    private void ApplyZoom(double factor, PointD anchor)
    {
        _viewport.Zoom(factor, anchor, BoundsRect);
        InvalidateVisual();
        ZoomChanged?.Invoke(_viewport.ZoomFactor);
    }

    public bool CancelActiveDrag()
    {
        if (_dragKind == DragKind.Creating)
        {
            _dragKind = DragKind.None;
            ReleaseMouseCapture();
            InvalidateVisual();
            return true;
        }
        return false;
    }

    // Coordinate conversions (top-left origin in WPF AND Pinpoint.Core!)
    private PointD ViewToLogical(Point p)
    {
        var img = DisplayedImageRect;
        if (img.Width <= 0 || img.Height <= 0) return PointD.Zero;
        var nx = (p.X - img.MinX) / img.Width;
        var ny = (p.Y - img.MinY) / img.Height;
        return ClampLogical(new PointD(nx * Geometry.LogicalSize.Width, ny * Geometry.LogicalSize.Height));
    }

    private Point LogicalToView(PointD logical)
    {
        var img = DisplayedImageRect;
        return new Point(
            img.MinX + logical.X / Math.Max(1.0, Geometry.LogicalSize.Width) * img.Width,
            img.MinY + logical.Y / Math.Max(1.0, Geometry.LogicalSize.Height) * img.Height);
    }

    private Rect LogicalToViewRect(RectD logicalRect)
    {
        var r = logicalRect.Standardized;
        var tl = LogicalToView(r.Origin);
        var br = LogicalToView(new PointD(r.MaxX, r.MaxY));
        return new Rect(tl, br);
    }

    private PointD ClampLogical(PointD p) => new(
        Math.Max(0, Math.Min(Geometry.LogicalSize.Width, p.X)),
        Math.Max(0, Math.Min(Geometry.LogicalSize.Height, p.Y)));

    private Point BadgeCenter(AnnotationItem item)
    {
        var anchor = LogicalToView(item.AnchorPoint);
        var img = DisplayedImageRect;
        const double pad = 13.0;
        if (img.Width <= pad * 2 || img.Height <= pad * 2) return anchor;
        return new Point(
            Math.Max(img.MinX + pad, Math.Min(img.MaxX - pad, anchor.X)),
            Math.Max(img.MinY + pad, Math.Min(img.MaxY - pad, anchor.Y)));
    }

    // Mouse input
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        var pos = e.GetPosition(this);
        var mods = Keyboard.Modifiers;
        if ((mods & ModifierKeys.Control) != 0)
        {
            var factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
            ApplyZoom(factor, new PointD(pos.X, pos.Y));
            e.Handled = true;
        }
        else if (_viewport.IsZoomed)
        {
            var step = e.Delta * 0.6;
            if ((mods & ModifierKeys.Shift) != 0)
            {
                _viewport.Pan(new VectorD(step, 0), BoundsRect);
            }
            else
            {
                _viewport.Pan(new VectorD(0, step), BoundsRect);
            }
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        var viewPt = e.GetPosition(this);
        _lastPointer = viewPt;

        if (e.ClickCount == 2 && DisplayedImageRect.Contains(new PointD(viewPt.X, viewPt.Y)) && HitTestAnnotation(viewPt) is null)
        {
            if (_viewport.IsZoomed) ZoomToFit();
            else ApplyZoom(2.5, new PointD(viewPt.X, viewPt.Y));
            e.Handled = true;
            return;
        }

        if (!DisplayedImageRect.Contains(new PointD(viewPt.X, viewPt.Y)))
        {
            SelectedRedactionId = null;
            AnnotationSelected?.Invoke(null);
            return;
        }

        var logicalPt = ViewToLogical(viewPt);
        var hit = HitTestAnnotation(viewPt);
        if (hit is not null)
        {
            SelectedRedactionId = null;
            AnnotationSelected?.Invoke(hit.Value.Item.Id);
            _dragKind = DragKind.Adjusting;
            _adjustOriginal = hit.Value.Item;
            _adjustHandle = hit.Value.Handle;
            _dragStart = logicalPt;
            _dragCurrent = logicalPt;
            _adjustChanged = false;
            CaptureMouse();
            e.Handled = true;
            return;
        }

        if (ActiveTool == EditorTool.Pin)
        {
            _dragKind = DragKind.None;
            AnnotationCreated?.Invoke(new AnnotationItem { Kind = AnnotationKind.Pin, Point = logicalPt });
            e.Handled = true;
        }
        else
        {
            _dragKind = DragKind.Creating;
            _dragStart = logicalPt;
            _dragCurrent = logicalPt;
            CaptureMouse();
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var viewPt = e.GetPosition(this);
        _lastPointer = viewPt;

        if (_dragKind == DragKind.None)
        {
            UpdateCursorAt(viewPt);
            return;
        }

        var logicalPt = ViewToLogical(viewPt);
        if (_dragKind == DragKind.Creating)
        {
            _dragCurrent = logicalPt;
            InvalidateVisual();
            return;
        }

        if (_dragKind == DragKind.Adjusting && _adjustOriginal is { } orig)
        {
            var idx = _annotations.FindIndex(a => a.Id == orig.Id);
            if (idx < 0) return;

            var delta = new VectorD(logicalPt.X - _dragStart.X, logicalPt.Y - _dragStart.Y);
            if (!_adjustChanged)
            {
                if (delta == VectorD.Zero) return;
                WillChangeAnnotation?.Invoke();
                _adjustChanged = true;
            }

            AnnotationItem updated = orig;
            switch (_adjustHandle)
            {
                case Handle.Whole:
                    updated = orig.Moved(delta, Geometry.LogicalSize);
                    Cursor = Cursors.SizeAll;
                    break;
                case Handle.ArrowTip:
                    updated = orig with { Point = ClampLogical(new PointD(orig.Point.X + delta.Dx, orig.Point.Y + delta.Dy)) };
                    break;
                case Handle.ArrowTail:
                    var tail = orig.TailPoint ?? orig.Point;
                    updated = orig with { TailPoint = ClampLogical(new PointD(tail.X + delta.Dx, tail.Y + delta.Dy)) };
                    break;
                case Handle.CornerTopLeft:
                    updated = orig.Resized(BoxCorner.TopLeft, logicalPt, Geometry.LogicalSize);
                    break;
                case Handle.CornerTopRight:
                    updated = orig.Resized(BoxCorner.TopRight, logicalPt, Geometry.LogicalSize);
                    break;
                case Handle.CornerBottomLeft:
                    updated = orig.Resized(BoxCorner.BottomLeft, logicalPt, Geometry.LogicalSize);
                    break;
                case Handle.CornerBottomRight:
                    updated = orig.Resized(BoxCorner.BottomRight, logicalPt, Geometry.LogicalSize);
                    break;
            }

            updated = updated with { Comment = _annotations[idx].Comment };
            _annotations[idx] = updated;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragKind == DragKind.None) return;

        var kind = _dragKind;
        var start = _dragStart;
        var end = ViewToLogical(e.GetPosition(this));
        var orig = _adjustOriginal;
        var changed = _adjustChanged;

        _dragKind = DragKind.None;
        _adjustOriginal = null;
        _adjustChanged = false;
        ReleaseMouseCapture();
        InvalidateVisual();

        if (kind == DragKind.Creating)
        {
            FinishCreating(start, end);
        }
        else if (kind == DragKind.Adjusting && changed && orig is not null)
        {
            var finalItem = _annotations.FirstOrDefault(a => a.Id == orig.Id);
            if (finalItem is not null)
            {
                DidChangeAnnotation?.Invoke(finalItem);
            }
        }
        UpdateCursorAtPointer();
    }

    private void FinishCreating(PointD start, PointD end)
    {
        var rect = new RectD(
            Math.Min(start.X, end.X),
            Math.Min(start.Y, end.Y),
            Math.Abs(end.X - start.X),
            Math.Abs(end.Y - start.Y));
        var largeEnough = rect.Width >= AnnotationItem.MinimumBoxSide && rect.Height >= AnnotationItem.MinimumBoxSide;

        switch (ActiveTool)
        {
            case EditorTool.Box:
                if (largeEnough)
                {
                    AnnotationCreated?.Invoke(new AnnotationItem { Kind = AnnotationKind.Box, Point = rect.Origin, Size = rect.Size });
                }
                else
                {
                    AnnotationSelected?.Invoke(null);
                }
                break;
            case EditorTool.Arrow:
                if (Math.Sqrt(rect.Width * rect.Width + rect.Height * rect.Height) >= 12)
                {
                    AnnotationCreated?.Invoke(new AnnotationItem { Kind = AnnotationKind.Arrow, Point = end, TailPoint = start });
                }
                else
                {
                    AnnotationSelected?.Invoke(null);
                }
                break;
            case EditorTool.Mosaic:
                if (largeEnough)
                {
                    RedactionCreated?.Invoke(new RedactionRegion(rect));
                }
                else
                {
                    AnnotationSelected?.Invoke(null);
                    SelectedRedactionId = _redactions.LastOrDefault(r => r.Rect.Contains(end))?.Id;
                }
                break;
        }
    }

    private void UpdateCursorAtPointer() => UpdateCursorAt(_lastPointer);

    private void UpdateCursorAt(Point viewPt)
    {
        if (!DisplayedImageRect.Contains(new PointD(viewPt.X, viewPt.Y)))
        {
            Cursor = Cursors.Arrow;
            return;
        }
        var hit = HitTestAnnotation(viewPt);
        if (hit is null)
        {
            Cursor = ActiveTool == EditorTool.Pin ? Cursors.Hand : Cursors.Cross;
            return;
        }
        Cursor = hit.Value.Handle switch
        {
            Handle.CornerTopLeft or Handle.CornerBottomRight => Cursors.SizeNWSE,
            Handle.CornerTopRight or Handle.CornerBottomLeft => Cursors.SizeNESW,
            _ => Cursors.SizeAll
        };
    }

    private (AnnotationItem Item, Handle Handle)? HitTestAnnotation(Point pt)
    {
        var selected = _annotations.FirstOrDefault(a => a.Id == SelectedAnnotationId);
        if (selected is { Kind: AnnotationKind.Box })
        {
            var vr = LogicalToViewRect(selected.Rect);
            var corners = new (Handle Handle, Point Pt)[]
            {
                (Handle.CornerTopRight, vr.TopRight),
                (Handle.CornerBottomLeft, vr.BottomLeft),
                (Handle.CornerBottomRight, vr.BottomRight)
            };
            foreach (var c in corners)
            {
                if (Dist(pt, c.Pt) <= 9) return (selected, c.Handle);
            }
        }

        for (var i = _annotations.Count - 1; i >= 0; i--)
        {
            var item = _annotations[i];
            var badge = BadgeCenter(item);
            var onBadge = Dist(pt, badge) <= 15;
            switch (item.Kind)
            {
                case AnnotationKind.Pin:
                    if (onBadge) return (item, Handle.Whole);
                    break;
                case AnnotationKind.Box:
                    var vr = LogicalToViewRect(item.Rect);
                    var outer = Rect.Inflate(vr, 5, 5);
                    var inner = vr.Width > 12 && vr.Height > 12 ? Rect.Inflate(vr, -6, -6) : Rect.Empty;
                    var onOutline = outer.Contains(pt) && (inner.IsEmpty || !inner.Contains(pt));
                    if (onBadge || onOutline) return (item, Handle.Whole);
                    break;
                case AnnotationKind.Arrow:
                    if (onBadge) return (item, Handle.ArrowTail);
                    var tip = LogicalToView(item.Point);
                    if (Dist(pt, tip) <= 12) return (item, Handle.ArrowTip);
                    if (DistanceToSegment(pt, badge, tip) <= 8) return (item, Handle.Whole);
                    break;
            }
        }
        return null;
    }

    private static double Dist(Point a, Point b)
        => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var lenSq = dx * dx + dy * dy;
        if (lenSq <= 0.001) return Dist(p, a);
        var t = Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq));
        return Dist(p, new Point(a.X + t * dx, a.Y + t * dy));
    }

    // Rendering
    protected override void OnRender(DrawingContext dc)
    {
        var isDark = ThemeManager.IsDark;
        var bg = isDark ? Color.FromRgb(22, 23, 27) : Color.FromRgb(236, 237, 241);
        dc.DrawRectangle(new SolidColorBrush(bg), null, new Rect(0, 0, ActualWidth, ActualHeight));

        var imgRectD = DisplayedImageRect;
        if (imgRectD.IsEmpty) return;
        var imgRect = new Rect(imgRectD.X, imgRectD.Y, imgRectD.Width, imgRectD.Height);

        // Soft drop shadow beneath screenshot frame
        var shadowBrush = new SolidColorBrush(Color.FromArgb(isDark ? (byte)110 : (byte)36, 0, 0, 0));
        dc.DrawRoundedRectangle(shadowBrush, null, new Rect(imgRect.X, imgRect.Y + 3, imgRect.Width, imgRect.Height), 6, 6);

        // Rounded screenshot image
        dc.PushClip(new RectangleGeometry(imgRect, 6, 6));
        RenderOptions.SetBitmapScalingMode(this, _viewport.IsZoomed ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        dc.DrawImage(_visibleBitmap, imgRect);
        dc.Pop();

        // Subtle border around screenshot
        var framePen = new Pen(new SolidColorBrush(isDark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(30, 0, 0, 0)), 1);
        dc.DrawRoundedRectangle(null, framePen, imgRect, 6, 6);

        var (tr, tg, tb) = _badgeTheme.RgbBytes();
        var themeColor = Color.FromRgb(tr, tg, tb);
        var accentColor = isDark ? Color.FromRgb(59, 130, 246) : Color.FromRgb(0, 103, 192);

        // Selected redaction highlight
        var selRedaction = _redactions.FirstOrDefault(r => r.Id == SelectedRedactionId);
        if (selRedaction is not null)
        {
            var rr = Rect.Inflate(LogicalToViewRect(selRedaction.Rect), 2, 2);
            dc.DrawRectangle(null, new Pen(Brushes.White, 2), rr);
            var dash = new Pen(new SolidColorBrush(accentColor), 1.5) { DashStyle = new DashStyle([5, 3], 0) };
            dc.DrawRectangle(null, dash, rr);
        }

        // Boxes
        foreach (var item in _annotations.Where(a => a.Kind == AnnotationKind.Box))
        {
            DrawBox(dc, LogicalToViewRect(item.Rect), themeColor, accentColor, item.Id == SelectedAnnotationId);
        }

        // Arrows
        foreach (var item in _annotations.Where(a => a.Kind == AnnotationKind.Arrow))
        {
            DrawArrow(dc, BadgeCenter(item), LogicalToView(item.Point), themeColor, item.Id == SelectedAnnotationId);
        }

        // Badges on top
        for (var i = 0; i < _annotations.Count; i++)
        {
            var item = _annotations[i];
            var center = BadgeCenter(item);
            var anchor = LogicalToView(item.AnchorPoint);
            if (item.Kind == AnnotationKind.Pin && Dist(center, anchor) > 4)
            {
                dc.DrawEllipse(new SolidColorBrush(themeColor), new Pen(Brushes.White, 1), anchor, 3, 3);
            }
            DrawBadge(dc, center, i + 1, themeColor, accentColor, item.Id == SelectedAnnotationId);
        }

        // Creation drag preview
        if (_dragKind == DragKind.Creating)
        {
            DrawCreationPreview(dc, _dragStart, _dragCurrent, themeColor);
        }
    }

    private static void DrawBox(DrawingContext dc, Rect vr, Color theme, Color accent, bool selected)
    {
        var fill = new SolidColorBrush(Color.FromArgb(selected ? (byte)31 : (byte)20, theme.R, theme.G, theme.B));
        var halo = new Pen(new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)), selected ? 5.0 : 4.0);
        var stroke = new Pen(new SolidColorBrush(theme), selected ? 3.0 : 2.2);
        dc.DrawRoundedRectangle(fill, halo, vr, 4, 4);
        dc.DrawRoundedRectangle(null, stroke, vr, 4, 4);

        if (selected)
        {
            var handlePen = new Pen(new SolidColorBrush(accent), 2);
            foreach (var p in new[] { vr.TopRight, vr.BottomLeft, vr.BottomRight })
            {
                dc.DrawEllipse(Brushes.White, handlePen, p, 5, 5);
            }
        }
    }

    private static void DrawArrow(DrawingContext dc, Point tail, Point tip, Color theme, bool highlighted)
    {
        var dx = tip.X - tail.X;
        var dy = tip.Y - tail.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len <= 4) return;

        var ux = dx / len;
        var uy = dy / len;
        var px = -uy;
        var py = ux;

        var headLen = Math.Min(17.0, len * 0.45);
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

        var whiteHalo = new Pen(new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)), highlighted ? 6.5 : 5.5)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        var headHalo = new Pen(Brushes.White, 2.6) { LineJoin = PenLineJoin.Round };
        dc.DrawLine(whiteHalo, tail, shaftEnd);
        dc.DrawGeometry(null, headHalo, headGeo);

        var themePen = new Pen(new SolidColorBrush(theme), highlighted ? 3.5 : 2.8)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        dc.DrawLine(themePen, tail, shaftEnd);
        dc.DrawGeometry(new SolidColorBrush(theme), null, headGeo);
    }

    private void DrawBadge(DrawingContext dc, Point center, int number, Color theme, Color accent, bool selected)
    {
        var radius = selected ? 13.0 : 11.5;
        if (selected)
        {
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(accent), 2.0), center, radius + 3.5, radius + 3.5);
        }

        // Subtle drop shadow
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), null, new Point(center.X, center.Y + 1.5), radius, radius);
        dc.DrawEllipse(new SolidColorBrush(theme), new Pen(Brushes.White, 2.0), center, radius, radius);

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(
            number.ToString(CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            BadgeTypeface,
            number >= 10 ? 11.0 : 12.5,
            Brushes.White,
            dpi);
        dc.DrawText(ft, new Point(center.X - ft.Width / 2.0, center.Y - ft.Height / 2.0));
    }

    private void DrawCreationPreview(DrawingContext dc, PointD start, PointD current, Color theme)
    {
        var logical = new RectD(
            Math.Min(start.X, current.X),
            Math.Min(start.Y, current.Y),
            Math.Abs(current.X - start.X),
            Math.Abs(current.Y - start.Y));
        var vr = LogicalToViewRect(logical);

        switch (ActiveTool)
        {
            case EditorTool.Box:
                var pen = new Pen(new SolidColorBrush(theme), 2.0) { DashStyle = new DashStyle([5, 3], 0) };
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(26, theme.R, theme.G, theme.B)), pen, vr, 4, 4);
                break;
            case EditorTool.Arrow:
                DrawArrow(dc, LogicalToView(start), LogicalToView(current), theme, highlighted: false);
                break;
            case EditorTool.Mosaic:
                var mpen = new Pen(new SolidColorBrush(Color.FromArgb(242, 255, 255, 255)), 1.5) { DashStyle = new DashStyle([4, 3], 0) };
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), mpen, vr);
                break;
        }
    }
}
