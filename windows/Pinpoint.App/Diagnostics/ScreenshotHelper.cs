using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinpoint.Core.Color;

namespace Pinpoint.App.Diagnostics;

internal static class ScreenshotHelper
{
    public static void SaveVisualPng(FrameworkElement element, double width, double height, string outputPath)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();

        var pxW = Math.Max(1, (int)Math.Ceiling(width));
        var pxH = Math.Max(1, (int)Math.Ceiling(height));
        var rtb = new RenderTargetBitmap(pxW, pxH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(element);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        var dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        using var stream = File.Create(outputPath);
        encoder.Save(stream);
    }

    public static PixelBuffer RenderVisualToPixelBuffer(FrameworkElement element, int width, int height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(element);

        var stride = width * 4;
        var bytes = new byte[stride * height];
        rtb.CopyPixels(bytes, stride, 0);
        var buf = new PixelBuffer(width, height, PixelChannelOrder.Bgra32, bytes, stride);
        buf.ForceOpaqueAlpha();
        return buf;
    }
}
