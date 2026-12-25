using System.Windows.Interop;
using Pinpoint.App.Interop;
using Pinpoint.Core.Models;

namespace Pinpoint.App.Shell;

public sealed class GlobalHotKeyManager : IDisposable
{
    private const int CaptureHotKeyId = 1;
    private readonly HwndSource _messageWindow;
    private bool _registered;
    private Action? _callback;

    public bool IsRegistered => _registered;

    public GlobalHotKeyManager()
    {
        var parameters = new HwndSourceParameters("PinpointHotKeySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);
    }

    public bool Register(HotKeyShortcut shortcut, Action onPressed)
    {
        Unregister();
        _callback = onPressed;
        if (!shortcut.IsValid)
        {
            return false;
        }

        _registered = NativeMethods.RegisterHotKey(
            _messageWindow.Handle,
            CaptureHotKeyId,
            shortcut.Modifiers | NativeMethods.MOD_NOREPEAT,
            shortcut.KeyCode);
        return _registered;
    }

    public void Unregister()
    {
        if (_registered)
        {
            NativeMethods.UnregisterHotKey(_messageWindow.Handle, CaptureHotKeyId);
            _registered = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == CaptureHotKeyId)
        {
            handled = true;
            _callback?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _messageWindow.RemoveHook(WndProc);
        _messageWindow.Dispose();
        _callback = null;
    }
}
