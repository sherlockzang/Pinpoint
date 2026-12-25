using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinpoint.App.Interop;

namespace Pinpoint.App.Shell;

/// <summary>
/// Draws Pinpoint's monochrome capture-frame + pin tray icon directly in code so it stays sharp
/// at any DPI and adapts to light/dark taskbars (no third-party icon library needed).
/// </summary>
internal static class StatusGlyph
{
    public static IntPtr CreateIconHandle(int size, bool lightGlyph)
    {
        var visual = new DrawingVisual();
        var strokeColor = lightGlyph ? Colors.White : Color.FromRgb(24, 28, 36);
        var brush = new SolidColorBrush(strokeColor);
        var s = size / 18.0;
        var pen = new Pen(brush, Math.Max(1.2, 1.5 * s))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };

        using (var dc = visual.RenderOpen())
        {
            // 4 corner bracket arms forming a capture frame around center (9,9)
            const double min = 2.0, max = 16.0, arm = 4.0, r = 2.5;
            var corners = new StreamGeometry();
            using (var ctx = corners.Open())
            {
                // Top-left
                ctx.BeginFigure(new Point((min + arm) * s, min * s), false, false);
                ctx.LineTo(new Point((min + r) * s, min * s), true, false);
                ctx.QuadraticBezierTo(new Point(min * s, min * s), new Point(min * s, (min + r) * s), true, false);
                ctx.LineTo(new Point(min * s, (min + arm) * s), true, false);
                // Top-right
                ctx.BeginFigure(new Point((max - arm) * s, min * s), false, false);
                ctx.LineTo(new Point((max - r) * s, min * s), true, false);
                ctx.QuadraticBezierTo(new Point(max * s, min * s), new Point(max * s, (min + r) * s), true, false);
                ctx.LineTo(new Point(max * s, (min + arm) * s), true, false);
                // Bottom-left
                ctx.BeginFigure(new Point((min + arm) * s, max * s), false, false);
                ctx.LineTo(new Point((min + r) * s, max * s), true, false);
                ctx.QuadraticBezierTo(new Point(min * s, max * s), new Point(min * s, (max - r) * s), true, false);
                ctx.LineTo(new Point(min * s, (max - arm) * s), true, false);
                // Bottom-right
                ctx.BeginFigure(new Point((max - arm) * s, max * s), false, false);
                ctx.LineTo(new Point((max - r) * s, max * s), true, false);
                ctx.QuadraticBezierTo(new Point(max * s, max * s), new Point(max * s, (max - r) * s), true, false);
                ctx.LineTo(new Point(max * s, (max - arm) * s), true, false);
            }
            corners.Freeze();
            dc.DrawGeometry(null, pen, corners);

            // Teardrop pin with bottom-left tip and hole
            var pin = new CombinedGeometry(
                GeometryCombineMode.Exclude,
                new GeometryGroup
                {
                    Children =
                    {
                        new EllipseGeometry(new Point(9 * s, 9 * s), 3.7 * s, 3.7 * s),
                        new RectangleGeometry(new Rect(5.3 * s, 9 * s, 3.7 * s, 3.7 * s))
                    }
                },
                new EllipseGeometry(new Point(9 * s, 9 * s), 1.35 * s, 1.35 * s));
            pin.Freeze();
            dc.DrawGeometry(brush, null, pin);
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var ms = new System.IO.MemoryStream();
        encoder.Save(ms);
        var png = ms.ToArray();

        // Build single-image ICO bytes in memory and call CreateIconFromResourceEx.
        var ico = new byte[22 + png.Length];
        // ICONDIR
        ico[2] = 1; // ICO
        ico[4] = 1; // 1 image
        // ICONDIRENTRY
        ico[6] = (byte)(size >= 256 ? 0 : size);
        ico[7] = (byte)(size >= 256 ? 0 : size);
        ico[10] = 1; // planes
        ico[12] = 32; // bpp
        BitConverter.GetBytes(png.Length).CopyTo(ico, 14);
        BitConverter.GetBytes(22).CopyTo(ico, 18);
        Buffer.BlockCopy(png, 0, ico, 22, png.Length);

        var pinned = GCHandle.Alloc(ico, GCHandleType.Pinned);
        try
        {
            return CreateIconFromResourceEx(
                IntPtr.Add(pinned.AddrOfPinnedObject(), 22),
                (uint)png.Length,
                true,
                0x00030000,
                size,
                size,
                0);
        }
        finally
        {
            pinned.Free();
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconFromResourceEx(
        IntPtr pbIconBits,
        uint cbIconBits,
        bool fIcon,
        uint dwVersion,
        int cxDesired,
        int cyDesired,
        uint uFlags);
}
