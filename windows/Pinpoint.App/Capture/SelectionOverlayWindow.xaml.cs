using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Pinpoint.App.Export;
using Pinpoint.App.Interop;
using Pinpoint.Core.Capture;
using Pinpoint.Core.Color;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;

namespace Pinpoint.App.Capture;

public partial class SelectionOverlayWindow : Window
{
    private const double DragThreshold = 4.0;
    private const int LoupeRadius = 5;
    private const double LoupeWidth = 132.0;
    private const double LoupeHeight = 166.0;

    private readonly CapturedDisplay _display;
    private readonly IReadOnlyList<WindowInfoSnapshot> _windowsInfo;
    private readonly CaptureGeometry _captureGeometry;

    private Point? _cursorPoint;
    private Point? _dragStart;
    private Point? _dragCurrent;
    private (WindowInfoSnapshot Window, Rect Rect)? _hovered;
    private SRGBColor _sampledColor = new(0, 0, 0);
    private (int X, int Y)? _lastSampledPixel;
    private Rect? _lastScrimHighlight;
    private bool _isClosing;

    public event Action<RectD, WindowInfoSnapshot?>? SelectionFinished;
    public event Action? Cancelled;
    public event Action<SelectionOverlayWindow>? ActivatedByMouse;

    public CapturedDisplay Display => _display;
    internal bool IsCrosshairVisible => VerticalLine.Visibility == Visibility.Visible || HorizontalLine.Visibility == Visibility.Visible;
    internal bool IsLoupeVisible => LoupeCard.Visibility == Visibility.Visible;
    internal SRGBColor CurrentSampledColor => _sampledColor;
    internal void BeginDragForTest(Point point)
    {
        var p = ClampPoint(point);
        _dragStart = p;
        _dragCurrent = p;
        UpdateCursorAt(p);
    }

    public SelectionOverlayWindow(CapturedDisplay display, IReadOnlyList<WindowInfoSnapshot> windowsInfo)
    {
        _display = display;
        _windowsInfo = windowsInfo;
        _captureGeometry = new CaptureGeometry(
            display.LogicalSize,
            display.Pixels is not null
                ? new SizeD(display.Pixels.Width, display.Pixels.Height)
                : display.PhysicalBounds.Size,
            display.ScaleFactor);

        InitializeComponent();

        BackgroundImage.Source = display.FrozenBitmap;
        HintPillText.Text = L.Tr(
            "拖动框选  ·  单击截取窗口  ·  Enter 整个屏幕  ·  C 复制色值  ·  Esc 取消",
            "Drag to select  ·  Click a window  ·  Enter Full screen  ·  C Copy color  ·  Esc Cancel");

        SourceInitialized += (_, _) => PositionPhysically();
        Loaded += (_, _) =>
        {
            PositionPhysically();
            RefreshOverlay();
        };
        SizeChanged += (_, _) =>
        {
            _lastScrimHighlight = null;
            RefreshOverlay();
        };

        InputMethod.SetIsInputMethodEnabled(this, false);
        InputMethod.SetPreferredImeState(this, InputMethodState.Off);

        LoupeCard.Clip = new RectangleGeometry(new Rect(0, 0, LoupeWidth, LoupeHeight), 11, 11);
    }

    public void PositionPhysically()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }
        var b = _display.PhysicalBounds;
        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            (int)Math.Round(b.X, MidpointRounding.AwayFromZero),
            (int)Math.Round(b.Y, MidpointRounding.AwayFromZero),
            Math.Max(1, (int)Math.Round(b.Width, MidpointRounding.AwayFromZero)),
            Math.Max(1, (int)Math.Round(b.Height, MidpointRounding.AwayFromZero)),
            NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOACTIVATE);
    }

    public void ForceFocus()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.SetForegroundWindow(hwnd);
        }
        Activate();
        Focus();
        Keyboard.Focus(this);
    }

    /// <summary>Updates cursor position (in window logical coordinates) programmatically or from mouse events.</summary>
    public void UpdateCursorAt(Point point)
    {
        if (_isClosing)
        {
            return;
        }
        var clamped = ClampPoint(point);
        _cursorPoint = clamped;
        if (_dragStart is null)
        {
            _hovered = FindSelectableWindow(new PointD(clamped.X, clamped.Y));
        }
        SampleColorAt(new PointD(clamped.X, clamped.Y));
        RefreshOverlay();
    }

    /// <summary>Helper for deterministic screenshot generation in CI gallery.</summary>
    public void SetPreviewHover(WindowInfoSnapshot window, Point cursorLogical)
    {
        var rect = ProjectWindowRectToLocal(window.Bounds);
        if (rect.HasValue)
        {
            _hovered = (window, rect.Value);
        }
        _cursorPoint = ClampPoint(cursorLogical);
        SampleColorAt(new PointD(_cursorPoint.Value.X, _cursorPoint.Value.Y));
        RefreshOverlay();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_isClosing)
        {
            return;
        }
        // Ignore IME composition keys.
        if (e.Key == Key.ImeProcessed)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        // Unwrap Key.System so Esc / Enter / C still work immediately even if Alt from Alt+Q is still held.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            e.Handled = true;
            Cancelled?.Invoke();
            return;
        }
        if (key == Key.Enter)
        {
            e.Handled = true;
            SelectionFinished?.Invoke(new RectD(0, 0, _display.LogicalSize.Width, _display.LogicalSize.Height), null);
            return;
        }
        if (key == Key.C && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Windows)) == ModifierKeys.None)
        {
            e.Handled = true;
            CopyColorAndClose();
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        if (!_isClosing)
        {
            e.Handled = true;
            Cancelled?.Invoke();
        }
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (_isClosing)
        {
            return;
        }
        ForceFocus();
        ActivatedByMouse?.Invoke(this);
        var p = ClampPoint(e.GetPosition(RootGrid));
        UpdateCursorAt(p);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_isClosing || _dragStart is not null)
        {
            return;
        }
        _cursorPoint = null;
        _hovered = null;
        RefreshOverlay();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_isClosing)
        {
            return;
        }
        var p = ClampPoint(e.GetPosition(RootGrid));
        if (_dragStart is not null)
        {
            _dragCurrent = p;
        }
        UpdateCursorAt(p);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_isClosing)
        {
            return;
        }
        var p = ClampPoint(e.GetPosition(RootGrid));
        UpdateCursorAt(p);
        _dragStart = p;
        _dragCurrent = p;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragStart is null)
        {
            return;
        }
        ReleaseMouseCapture();
        var start = _dragStart.Value;
        var end = ClampPoint(e.GetPosition(RootGrid));
        _dragCurrent = end;
        var selection = GetActiveSelectionRect();
        var travelled = Math.Sqrt(Math.Pow(end.X - start.X, 2) + Math.Pow(end.Y - start.Y, 2));
        _dragStart = null;
        _dragCurrent = null;

        if (selection is { Width: >= DragThreshold, Height: >= DragThreshold } sel)
        {
            SelectionFinished?.Invoke(new RectD(sel.X, sel.Y, sel.Width, sel.Height), null);
        }
        else if (travelled < DragThreshold && _hovered is { } h)
        {
            SelectionFinished?.Invoke(new RectD(h.Rect.X, h.Rect.Y, h.Rect.Width, h.Rect.Height), h.Window);
        }
        else
        {
            RefreshOverlay();
        }
    }

    private void SampleColorAt(PointD localLogical)
    {
        if (_display.Pixels is null)
        {
            return;
        }
        var px = CoordinateMapper.LogicalPointToPixel(localLogical, _captureGeometry);
        if (_lastSampledPixel == px)
        {
            return;
        }
        _lastSampledPixel = px;
        var sampled = ColorSampler.SampleSrgbPatch(_display.Pixels, px.X, px.Y, LoupeRadius);
        if (sampled is null)
        {
            return;
        }

        LoupeImage.Source = CapturedDisplay.CreateFrozenBitmap(sampled.Value.Patch);
        if (sampled.Value.CenterColor != _sampledColor || string.IsNullOrEmpty(LoupeHexText.Text))
        {
            _sampledColor = sampled.Value.CenterColor;
            LoupeSwatch.Background = new SolidColorBrush(Color.FromRgb(_sampledColor.Red, _sampledColor.Green, _sampledColor.Blue));
            LoupeHexText.Text = _sampledColor.Hex;
        }
    }

    private (WindowInfoSnapshot Window, Rect Rect)? FindSelectableWindow(PointD localLogical)
    {
        var globalPhys = new PointD(
            _display.PhysicalBounds.X + localLogical.X * _display.ScaleFactor,
            _display.PhysicalBounds.Y + localLogical.Y * _display.ScaleFactor);
        var hit = WindowSelectionLogic.SelectableWindow(globalPhys, _windowsInfo);
        if (hit is null)
        {
            return null;
        }
        var localRect = ProjectWindowRectToLocal(hit.Bounds);
        return localRect.HasValue ? (hit, localRect.Value) : null;
    }

    private Rect? ProjectWindowRectToLocal(RectD physicalRect)
    {
        var logical = CoordinateMapper.GlobalPhysicalRectToMonitorLogical(physicalRect, _display.Monitor);
        var boundsW = ActualWidth > 1 ? ActualWidth : _display.LogicalSize.Width;
        var boundsH = ActualHeight > 1 ? ActualHeight : _display.LogicalSize.Height;
        var clipped = logical.Intersection(new RectD(0, 0, boundsW, boundsH));
        if (clipped is null || clipped.Value.Width < DragThreshold || clipped.Value.Height < DragThreshold)
        {
            return null;
        }
        return new Rect(clipped.Value.X, clipped.Value.Y, clipped.Value.Width, clipped.Value.Height);
    }

    private void CopyColorAndClose()
    {
        if (_cursorPoint is null)
        {
            return;
        }
        _isClosing = true;
        ClipboardService.TrySetText(_sampledColor.Hex, out _);
        HintPillText.Text = L.Tr($"已复制色值 {_sampledColor.Hex}", $"Copied {_sampledColor.Hex}");
        PositionHintPill();
        HintPill.Visibility = Visibility.Visible;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Cancelled?.Invoke();
        };
        timer.Start();
    }

    private Rect? GetActiveSelectionRect()
    {
        if (_dragStart is null || _dragCurrent is null)
        {
            return null;
        }
        var s = _dragStart.Value;
        var c = _dragCurrent.Value;
        if (Math.Sqrt(Math.Pow(c.X - s.X, 2) + Math.Pow(c.Y - s.Y, 2)) < DragThreshold)
        {
            return null;
        }
        return new Rect(
            Math.Min(s.X, c.X),
            Math.Min(s.Y, c.Y),
            Math.Abs(c.X - s.X),
            Math.Abs(c.Y - s.Y));
    }

    private Point ClampPoint(Point p)
    {
        var w = ActualWidth > 1 ? ActualWidth : _display.LogicalSize.Width;
        var h = ActualHeight > 1 ? ActualHeight : _display.LogicalSize.Height;
        return new Point(Math.Max(0, Math.Min(w, p.X)), Math.Max(0, Math.Min(h, p.Y)));
    }

    private void RefreshOverlay()
    {
        var boundsW = ActualWidth > 1 ? ActualWidth : _display.LogicalSize.Width;
        var boundsH = ActualHeight > 1 ? ActualHeight : _display.LogicalSize.Height;
        var selection = GetActiveSelectionRect();
        var highlight = selection ?? _hovered?.Rect;

        // Scrim even-odd cutout
        if (_lastScrimHighlight != highlight || ScrimPath.Data is null)
        {
            _lastScrimHighlight = highlight;
            var group = new GeometryGroup { FillRule = FillRule.EvenOdd };
            group.Children.Add(new RectangleGeometry(new Rect(0, 0, boundsW, boundsH)));
            if (highlight.HasValue)
            {
                group.Children.Add(new RectangleGeometry(highlight.Value));
            }
            group.Freeze();
            ScrimPath.Data = group;
        }

        // Highlight outline
        if (highlight.HasValue)
        {
            var r = highlight.Value;
            var isSelection = selection.HasValue;
            SelectionRect.Width = r.Width;
            SelectionRect.Height = r.Height;
            SelectionRect.Stroke = isSelection
                ? new SolidColorBrush(Color.FromArgb(242, 255, 255, 255))
                : new SolidColorBrush(Color.FromRgb(0, 122, 255));
            SelectionRect.StrokeThickness = isSelection ? 1.5 : 3.0;
            Canvas.SetLeft(SelectionRect, r.X);
            Canvas.SetTop(SelectionRect, r.Y);
            SelectionRect.Visibility = Visibility.Visible;

            if (isSelection)
            {
                SelectionDashRect.Width = r.Width + 3;
                SelectionDashRect.Height = r.Height + 3;
                Canvas.SetLeft(SelectionDashRect, r.X - 1.5);
                Canvas.SetTop(SelectionDashRect, r.Y - 1.5);
                SelectionDashRect.Visibility = Visibility.Visible;

                var handles = new GeometryGroup();
                foreach (var x in new[] { r.Left, r.Right })
                {
                    foreach (var y in new[] { r.Top, r.Bottom })
                    {
                        handles.Children.Add(new RectangleGeometry(new Rect(x - 3, y - 3, 6, 6)));
                    }
                }
                handles.Freeze();
                HandlesPath.Data = handles;
                HandlesPath.Visibility = Visibility.Visible;
            }
            else
            {
                SelectionDashRect.Visibility = Visibility.Collapsed;
                HandlesPath.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            SelectionRect.Visibility = Visibility.Collapsed;
            SelectionDashRect.Visibility = Visibility.Collapsed;
            HandlesPath.Visibility = Visibility.Collapsed;
        }

        // Crosshair
        if (_cursorPoint is { } cur)
        {
            var opacity = selection.HasValue ? 0.55 : 1.0;
            VerticalLine.X1 = VerticalLine.X2 = cur.X;
            VerticalLine.Y1 = 0;
            VerticalLine.Y2 = boundsH;
            VerticalLine.Opacity = opacity;
            VerticalLine.Visibility = Visibility.Visible;

            HorizontalLine.X1 = 0;
            HorizontalLine.X2 = boundsW;
            HorizontalLine.Y1 = HorizontalLine.Y2 = cur.Y;
            HorizontalLine.Opacity = opacity;
            HorizontalLine.Visibility = Visibility.Visible;
        }
        else
        {
            VerticalLine.Visibility = Visibility.Collapsed;
            HorizontalLine.Visibility = Visibility.Collapsed;
        }

        // Size pill
        if (highlight is { } pillRect)
        {
            var wLog = (int)CoordinateMapper.RoundAwayFromZero(pillRect.Width);
            var hLog = (int)CoordinateMapper.RoundAwayFromZero(pillRect.Height);
            var scale = _display.ScaleFactor;
            string text;
            if (!selection.HasValue && _hovered is { } h)
            {
                text = $"{h.Window.OwnerName}  ·  {wLog} × {hLog}";
            }
            else if (scale > 1.05)
            {
                var wp = (int)CoordinateMapper.RoundAwayFromZero(pillRect.Width * scale);
                var hp = (int)CoordinateMapper.RoundAwayFromZero(pillRect.Height * scale);
                text = $"{wLog} × {hLog} px  ({wp}×{hp})";
            }
            else
            {
                text = $"{wLog} × {hLog} px";
            }

            SizePillText.Text = text;
            SizePill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            SizePill.UpdateLayout();
            var pillSize = SizePill.DesiredSize;
            var y = pillRect.Top - pillSize.Height - 10;
            if (y < 8)
            {
                y = Math.Min(boundsH - pillSize.Height - 8, pillRect.Bottom + 10);
            }
            var x = Math.Max(8, Math.Min(boundsW - pillSize.Width - 8, pillRect.Left));
            Canvas.SetLeft(SizePill, x);
            Canvas.SetTop(SizePill, y);
            SizePill.Visibility = Visibility.Visible;
        }
        else
        {
            SizePill.Visibility = Visibility.Collapsed;
        }

        // Loupe
        if (_cursorPoint is { } lcur && LoupeImage.Source is not null)
        {
            const double gap = 20;
            var x = lcur.X + gap;
            var y = lcur.Y + gap;
            if (x + LoupeWidth > boundsW - 10)
            {
                x = lcur.X - LoupeWidth - gap;
            }
            if (y + LoupeHeight > boundsH - 10)
            {
                y = lcur.Y - LoupeHeight - gap;
            }
            Canvas.SetLeft(LoupeCard, Math.Round(Math.Max(10, Math.Min(boundsW - LoupeWidth - 10, x))));
            Canvas.SetTop(LoupeCard, Math.Round(Math.Max(10, Math.Min(boundsH - LoupeHeight - 10, y))));
            LoupeCard.Visibility = Visibility.Visible;
        }
        else
        {
            LoupeCard.Visibility = Visibility.Collapsed;
        }

        // Hint pill
        PositionHintPill();
        if (selection.HasValue)
        {
            HintPill.Visibility = Visibility.Collapsed;
        }
        else if (_cursorPoint is { } hcur)
        {
            var hx = Canvas.GetLeft(HintPill);
            var hy = Canvas.GetTop(HintPill);
            var hintRect = new Rect(hx, hy, HintPill.DesiredSize.Width, HintPill.DesiredSize.Height);
            hintRect.Inflate(40, 40);
            HintPill.Visibility = hintRect.Contains(hcur) ? Visibility.Collapsed : Visibility.Visible;
        }
        else
        {
            HintPill.Visibility = Visibility.Visible;
        }
    }

    private void PositionHintPill()
    {
        var boundsW = ActualWidth > 1 ? ActualWidth : _display.LogicalSize.Width;
        var boundsH = ActualHeight > 1 ? ActualHeight : _display.LogicalSize.Height;
        HintPill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var s = HintPill.DesiredSize;
        Canvas.SetLeft(HintPill, Math.Round((boundsW - s.Width) / 2.0));
        Canvas.SetTop(HintPill, Math.Round(boundsH - s.Height - 40));
    }
}
