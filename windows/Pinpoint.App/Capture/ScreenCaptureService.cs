using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinpoint.App.Interop;
using Pinpoint.Core.Color;
using Pinpoint.Core.Geometry;

namespace Pinpoint.App.Capture;

public sealed class CapturedDisplay : IDisposable
{
    public MonitorDescriptor Monitor { get; }
    public PixelBuffer? Pixels { get; private set; }
    public BitmapSource? FrozenBitmap { get; private set; }

    public uint DisplayId => Monitor.MonitorId;
    public RectD PhysicalBounds => Monitor.PhysicalBounds;
    public SizeD LogicalSize => Monitor.LogicalSize;
    public double ScaleFactor => Monitor.EffectiveScale;

    public CapturedDisplay(MonitorDescriptor monitor, PixelBuffer pixels, BitmapSource? bitmap = null)
    {
        Monitor = monitor;
        Pixels = pixels;
        FrozenBitmap = bitmap ?? CreateFrozenBitmap(pixels);
    }

    public PixelBuffer CropPhysical(RectD pixelCropRect)
    {
        ObjectDisposedException.ThrowIf(Pixels is null, this);
        var x = Math.Max(0, (int)Math.Floor(pixelCropRect.MinX));
        var y = Math.Max(0, (int)Math.Floor(pixelCropRect.MinY));
        var w = Math.Max(1, (int)Math.Ceiling(pixelCropRect.MaxX) - x);
        var h = Math.Max(1, (int)Math.Ceiling(pixelCropRect.MaxY) - y);
        return Pixels.Crop(x, y, w, h);
    }

    public static BitmapSource CreateFrozenBitmap(PixelBuffer buffer)
    {
        var fmt = buffer.ChannelOrder == PixelChannelOrder.Bgra32
            ? PixelFormats.Bgra32
            : PixelFormats.Pbgra32;
        var bitmap = BitmapSource.Create(
            buffer.Width,
            buffer.Height,
            96,
            96,
            fmt,
            null,
            buffer.Pixels,
            buffer.Stride);
        bitmap.Freeze();
        return bitmap;
    }

    public void Dispose()
    {
        Pixels = null;
        FrozenBitmap = null;
    }
}

public static class ScreenCaptureService
{
    internal static Func<IntPtr, int, int, int, int, IntPtr, int, int, int, bool> BitBltFunc = NativeMethods.BitBlt;
    public static List<MonitorDescriptor> EnumerateMonitors()
    {
        var list = new List<MonitorDescriptor>();
        uint nextId = 1;

        NativeMethods.EnumDisplayMonitors(
            IntPtr.Zero,
            IntPtr.Zero,
            (IntPtr hMonitor, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
            {
                var info = new NativeMethods.MONITORINFOEX
                {
                    cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>()
                };
                if (!NativeMethods.GetMonitorInfoW(hMonitor, ref info))
                {
                    return true;
                }

                double scale = 1.0;
                try
                {
                    if (NativeMethods.GetDpiForMonitor(hMonitor, NativeMethods.MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX >= 72)
                    {
                        scale = dpiX / 96.0;
                    }
                }
                catch
                {
                    scale = 1.0;
                }

                var rc = info.rcMonitor;
                var bounds = new RectD(rc.Left, rc.Top, rc.Width, rc.Height);
                list.Add(new MonitorDescriptor(nextId++, bounds, Math.Max(1.0, scale)));
                return true;
            },
            IntPtr.Zero);

        if (list.Count == 0)
        {
            var x = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
            var y = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
            var w = Math.Max(1, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN));
            var h = Math.Max(1, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN));
            list.Add(new MonitorDescriptor(1, new RectD(x, y, w, h), 1.0));
        }

        return list;
    }

    /// <summary>
    /// Captures all monitors into opaque 32-bpp BGRA pixel buffers before any overlay window is shown.
    /// </summary>
    public static List<CapturedDisplay> CaptureAllDisplays()
    {
        var monitors = EnumerateMonitors();
        var results = new List<CapturedDisplay>(monitors.Count);
        foreach (var monitor in monitors)
        {
            var pixels = CaptureRegionPhysical(monitor.PhysicalBounds);
            results.Add(new CapturedDisplay(monitor, pixels));
        }
        return results;
    }

    public static PixelBuffer CaptureRegionPhysical(RectD physicalBounds)
    {
        var x = (int)Math.Round(physicalBounds.X, MidpointRounding.AwayFromZero);
        var y = (int)Math.Round(physicalBounds.Y, MidpointRounding.AwayFromZero);
        var width = Math.Max(1, (int)Math.Round(physicalBounds.Width, MidpointRounding.AwayFromZero));
        var height = Math.Max(1, (int)Math.Round(physicalBounds.Height, MidpointRounding.AwayFromZero));

        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            throw new InvalidOperationException("GetDC(NULL) failed.");
        }

        IntPtr memDc = IntPtr.Zero;
        IntPtr dib = IntPtr.Zero;
        IntPtr oldObj = IntPtr.Zero;
        try
        {
            memDc = NativeMethods.CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateCompatibleDC failed.");
            }

            var bmi = new NativeMethods.BITMAPINFO
            {
                bmiHeader = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                    biWidth = width,
                    // Negative height produces a top-down DIB matching PixelBuffer row order.
                    biHeight = -height,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = NativeMethods.BI_RGB
                }
            };

            dib = NativeMethods.CreateDIBSection(memDc, ref bmi, NativeMethods.DIB_RGB_COLORS, out var bitsPtr, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero || bitsPtr == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateDIBSection failed.");
            }

            oldObj = NativeMethods.SelectObject(memDc, dib);
            if (!BitBltFunc(memDc, 0, 0, width, height, screenDc, x, y, NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT))
            {
                var err = Marshal.GetLastWin32Error();
                throw new InvalidOperationException($"BitBlt failed (Win32 error {err}).");
            }

            var byteCount = width * height * 4;
            var raw = new byte[byteCount];
            Marshal.Copy(bitsPtr, raw, 0, byteCount);

            var buffer = new PixelBuffer(width, height, PixelChannelOrder.Bgra32, raw, width * 4);
            // CRITICAL: BitBlt leaves alpha bytes as 0; treat as fully opaque.
            buffer.ForceOpaqueAlpha();
            return buffer;
        }
        finally
        {
            if (oldObj != IntPtr.Zero && memDc != IntPtr.Zero)
            {
                NativeMethods.SelectObject(memDc, oldObj);
            }
            if (dib != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(dib);
            }
            if (memDc != IntPtr.Zero)
            {
                NativeMethods.DeleteDC(memDc);
            }
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
