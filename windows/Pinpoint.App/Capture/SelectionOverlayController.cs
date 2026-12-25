using System.Runtime.InteropServices;
using Pinpoint.App.Interop;
using Pinpoint.Core.Capture;
using Pinpoint.Core.Color;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;

namespace Pinpoint.App.Capture;

public sealed class SelectionResult
{
    public required PixelBuffer CroppedPixels { get; init; }
    public required CaptureGeometry Geometry { get; init; }
    public SourceWindowContext? SourceContext { get; init; }
}

public sealed class SelectionOverlayController
{
    private readonly List<SelectionOverlayWindow> _windows = [];
    private List<CapturedDisplay> _displays = [];
    private Action<SelectionResult>? _onComplete;
    private Action? _onCancel;
    private bool _finished;
    private IntPtr _keyboardHook;
    private NativeMethods.LowLevelKeyboardProc? _keyboardHookProc;

    public bool IsActive => _windows.Count > 0;
    internal SelectionOverlayWindow? ActiveOverlay { get; private set; }

    public void Present(
        List<CapturedDisplay> displays,
        IReadOnlyList<WindowInfoSnapshot> windowsInfo,
        Action<SelectionResult> onComplete,
        Action onCancel)
    {
        _displays = displays;
        _onComplete = onComplete;
        _onCancel = onCancel;
        _finished = false;
        InstallEscapeHook();

        foreach (var display in displays)
        {
            var window = new SelectionOverlayWindow(display, windowsInfo);
            window.SelectionFinished += (rect, picked) => CompleteSelection(display, rect, picked, windowsInfo);
            window.Cancelled += Cancel;
            window.ActivatedByMouse += activated => ActiveOverlay = activated;
            window.Show();
            _windows.Add(window);
        }

        NativeMethods.GetCursorPos(out var cursor);
        var cursorPhys = new PointD(cursor.X, cursor.Y);
        var active = _windows.FirstOrDefault(w =>
            cursorPhys.X >= w.Display.PhysicalBounds.MinX && cursorPhys.X < w.Display.PhysicalBounds.MaxX &&
            cursorPhys.Y >= w.Display.PhysicalBounds.MinY && cursorPhys.Y < w.Display.PhysicalBounds.MaxY)
            ?? _windows.FirstOrDefault();

        if (active is not null)
        {
            ActiveOverlay = active;
            active.ForceFocus();
            var local = CoordinateMapper.GlobalPhysicalPointToMonitorLogical(cursorPhys, active.Display.Monitor);
            active.UpdateCursorAt(new System.Windows.Point(local.X, local.Y));
        }
    }

    public void FocusActive()
    {
        (ActiveOverlay ?? _windows.FirstOrDefault())?.ForceFocus();
    }

    public void Dismiss()
    {
        UninstallEscapeHook();
        foreach (var window in _windows)
        {
            try { window.Close(); } catch { }
        }
        _windows.Clear();
        ActiveOverlay = null;

        foreach (var display in _displays)
        {
            display.Dispose();
        }
        _displays.Clear();
    }

    private void CompleteSelection(
        CapturedDisplay display,
        RectD localLogicalRect,
        WindowInfoSnapshot? pickedWindow,
        IReadOnlyList<WindowInfoSnapshot> windowsInfo)
    {
        if (_finished)
        {
            return;
        }
        _finished = true;

        var cropRect = CoordinateMapper.MonitorLogicalRectToPixelCropRect(localLogicalRect, display.Monitor);
        var cropped = display.CropPhysical(cropRect);

        var geometry = new CaptureGeometry(
            new SizeD(cropped.Width / display.ScaleFactor, cropped.Height / display.ScaleFactor),
            new SizeD(cropped.Width, cropped.Height),
            display.ScaleFactor);

        SourceWindowContext? sourceContext;
        if (pickedWindow is not null)
        {
            sourceContext = WindowSelectionLogic.ToSourceContext(
                pickedWindow,
                display.DisplayId,
                display.ScaleFactor,
                WindowContextInspector.ResolveExecutableName);
        }
        else
        {
            var globalPhys = CoordinateMapper.MonitorLogicalRectToGlobalPhysical(localLogicalRect, display.Monitor);
            sourceContext = WindowSelectionLogic.DetectSourceWindow(
                globalPhys,
                display.DisplayId,
                display.ScaleFactor,
                windowsInfo,
                WindowContextInspector.ResolveExecutableName);
        }

        var callback = _onComplete;
        _onComplete = null;
        _onCancel = null;
        // Release all full-screen buffers before opening the editor window!
        Dismiss();

        callback?.Invoke(new SelectionResult
        {
            CroppedPixels = cropped,
            Geometry = geometry,
            SourceContext = sourceContext
        });
    }

    private void Cancel()
    {
        if (_finished)
        {
            return;
        }
        _finished = true;
        var callback = _onCancel;
        _onComplete = null;
        _onCancel = null;
        Dismiss();
        callback?.Invoke();
    }

    private void InstallEscapeHook()
    {
        UninstallEscapeHook();
        _keyboardHookProc = KeyboardHookCallback;
        var module = NativeMethods.GetModuleHandleW(null);
        _keyboardHook = NativeMethods.SetWindowsHookExW(NativeMethods.WH_KEYBOARD_LL, _keyboardHookProc, module, 0);
    }

    private void UninstallEscapeHook()
    {
        if (_keyboardHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }
        _keyboardHookProc = null;
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == (IntPtr)NativeMethods.WM_KEYDOWN || wParam == (IntPtr)NativeMethods.WM_SYSKEYDOWN))
        {
            var info = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            if (info.vkCode == NativeMethods.VK_ESCAPE && !_finished)
            {
                var dispatcher = (ActiveOverlay ?? _windows.FirstOrDefault())?.Dispatcher
                                 ?? System.Windows.Application.Current?.Dispatcher;
                if (dispatcher is not null)
                {
                    dispatcher.BeginInvoke(Cancel);
                }
                else
                {
                    Cancel();
                }
                return (IntPtr)1;
            }
        }
        return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }
}
