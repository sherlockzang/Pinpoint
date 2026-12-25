using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Pinpoint.App.Interop;
using Pinpoint.Core.Capture;
using Pinpoint.Core.Geometry;

namespace Pinpoint.App.Capture;

public static class WindowContextInspector
{
    private static readonly HashSet<string> ExcludedClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "Windows.UI.Core.CoreWindow",
        "ApplicationManager_ImmersiveShellWindow",
        "EdgeUiInputTopWndClass",
        "EdgeUiInputWndClass"
    };

    public static List<WindowInfoSnapshot> CaptureWindowSnapshots(uint excludingPid)
    {
        var snapshots = new List<WindowInfoSnapshot>();
        var appNameCache = new Dictionary<uint, string>();

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsIconic(hWnd))
            {
                return true;
            }

            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            if (pid == 0 || pid == excludingPid)
            {
                return true;
            }

            // Skip DWM-cloaked windows (hidden UWP apps, windows on other virtual desktops).
            if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0
                && cloaked != 0)
            {
                return true;
            }

            var className = GetClassName(hWnd);
            if (ExcludedClasses.Contains(className))
            {
                return true;
            }

            var exStyle = NativeMethods.GetWindowLongPtrW(hWnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            double alpha = 1.0;
            if ((exStyle & NativeMethods.WS_EX_LAYERED) != 0)
            {
                if (NativeMethods.GetLayeredWindowAttributes(hWnd, out uint crKey, out byte bAlpha, out uint flags)
                    && (flags & NativeMethods.LWA_ALPHA) != 0)
                {
                    if (bAlpha <= 2)
                    {
                        return true;
                    }
                    alpha = bAlpha / 255.0;
                }
            }

            // Skip click-through transparent overlays.
            if ((exStyle & NativeMethods.WS_EX_TRANSPARENT) != 0 && (exStyle & NativeMethods.WS_EX_LAYERED) != 0)
            {
                return true;
            }

            var bounds = GetExtendedBounds(hWnd);
            if (bounds.Width < 8 || bounds.Height < 8)
            {
                return true;
            }

            var effectivePid = ResolveEffectivePid(hWnd, pid);
            if (!appNameCache.TryGetValue(effectivePid, out var appName))
            {
                appName = ResolveAppName(effectivePid);
                appNameCache[effectivePid] = appName;
            }

            if (string.IsNullOrWhiteSpace(appName))
            {
                return true;
            }

            var title = GetWindowTitle(hWnd);
            var layer = (exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0 ? 3 : 0;

            snapshots.Add(new WindowInfoSnapshot
            {
                WindowId = (uint)(hWnd.ToInt64() & 0xFFFFFFFF),
                OwnerPid = effectivePid,
                OwnerName = appName,
                WindowTitle = string.IsNullOrWhiteSpace(title) ? null : title,
                Bounds = bounds,
                Layer = layer,
                Alpha = alpha
            });
            return true;
        }, IntPtr.Zero);

        return snapshots;
    }

    public static string? ResolveExecutableName(uint pid)
    {
        var path = GetProcessImagePath(pid);
        return string.IsNullOrEmpty(path) ? null : Path.GetFileName(path);
    }

    private static RectD GetExtendedBounds(IntPtr hWnd)
    {
        if (NativeMethods.DwmGetWindowAttribute(
                hWnd,
                NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS,
                out NativeMethods.RECT dwmRect,
                Marshal.SizeOf<NativeMethods.RECT>()) == 0
            && dwmRect.Width > 0 && dwmRect.Height > 0)
        {
            return new RectD(dwmRect.Left, dwmRect.Top, dwmRect.Width, dwmRect.Height);
        }

        if (NativeMethods.GetWindowRect(hWnd, out var winRect))
        {
            return new RectD(winRect.Left, winRect.Top, winRect.Width, winRect.Height);
        }
        return RectD.Zero;
    }

    /// <summary>
    /// For Microsoft Store (UWP) apps hosted inside ApplicationFrameHost.exe,
    /// inspects child windows to locate the real app process PID.
    /// </summary>
    private static uint ResolveEffectivePid(IntPtr hWnd, uint hostPid)
    {
        var hostPath = GetProcessImagePath(hostPid);
        if (hostPath is null || !hostPath.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            return hostPid;
        }

        uint childAppPid = hostPid;
        NativeMethods.EnumChildWindows(hWnd, (child, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(child, out var childPid);
            if (childPid != 0 && childPid != hostPid)
            {
                childAppPid = childPid;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return childAppPid;
    }

    private static string ResolveAppName(uint pid)
    {
        var path = GetProcessImagePath(pid);
        if (!string.IsNullOrEmpty(path))
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                var desc = info.FileDescription?.Trim();
                if (!string.IsNullOrEmpty(desc))
                {
                    return desc;
                }
            }
            catch { }

            return Path.GetFileNameWithoutExtension(path);
        }

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return "";
        }
    }

    private static string? GetProcessImagePath(uint pid)
    {
        var handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            return NativeMethods.QueryFullProcessImageNameW(handle, 0, sb, ref size)
                ? sb.ToString(0, size)
                : null;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static string GetClassName(IntPtr hWnd)
    {
        var sb = new StringBuilder(256);
        var len = NativeMethods.GetClassNameW(hWnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : "";
    }

    private static string GetWindowTitle(IntPtr hWnd)
    {
        var len = NativeMethods.GetWindowTextLengthW(hWnd);
        if (len <= 0)
        {
            return "";
        }
        var sb = new StringBuilder(len + 1);
        NativeMethods.GetWindowTextW(hWnd, sb, sb.Capacity);
        return sb.ToString().Trim();
    }
}
