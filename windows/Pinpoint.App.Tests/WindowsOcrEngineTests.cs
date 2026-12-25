using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pinpoint.App.Diagnostics;
using Pinpoint.App.Ocr;
using Pinpoint.Core.Color;
using Pinpoint.Core.Geometry;
using Windows.Media.Ocr;
using Xunit;

namespace Pinpoint.App.Tests;

public class WindowsOcrEngineTests
{
    private static PixelBuffer RenderTextImage(string line1, string line2, int width, int height, double fontSize = 36)
    {
        PixelBuffer? result = null;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var panel = new StackPanel
                {
                    Width = width,
                    Height = height,
                    Background = Brushes.White,
                    VerticalAlignment = VerticalAlignment.Center
                };
                panel.Children.Add(new TextBlock
                {
                    Text = line1,
                    FontSize = fontSize,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.Black,
                    FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
                    Margin = new Thickness(40, 40, 40, 16)
                });
                panel.Children.Add(new TextBlock
                {
                    Text = line2,
                    FontSize = fontSize,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.Black,
                    FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
                    Margin = new Thickness(40, 8, 40, 40)
                });
                result = ScreenshotHelper.RenderVisualToPixelBuffer(panel, width, height);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        return result!;
    }

    [Fact]
    public async Task RecognizesEnglishTextWhenLanguagePackAvailable()
    {
        if (!WindowsOcrEngine.HasAnyLanguagePack())
        {
            Assert.Skip("No Windows OCR language pack installed on this runner.");
        }

        var pixels = RenderTextImage("Save Changes", "Cancel Settings", 640, 240);
        var (blocks, unavailable) = await WindowsOcrEngine.RecognizeAsync(pixels, new SizeD(640, 240));
        Assert.Null(unavailable);
        var joined = string.Join(" ", blocks.Select(b => b.Text));
        Assert.Contains("Save", joined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Cancel", joined, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RecognizesChineseTextWhenChinesePackAvailable()
    {
        if (!WindowsOcrEngine.HasChineseLanguagePack())
        {
            Assert.Skip("Simplified Chinese OCR language pack (zh-CN / zh-Hans) is not installed on this runner.");
        }

        var pixels = RenderTextImage("保存更改", "通用设置", 640, 240);
        var (blocks, unavailable) = await WindowsOcrEngine.RecognizeAsync(pixels, new SizeD(640, 240));
        Assert.Null(unavailable);
        var joined = string.Join(" ", blocks.Select(b => b.Text));
        Assert.True(joined.Contains("保存") || joined.Contains("通用"), $"Expected Chinese OCR text, got: '{joined}'");
    }

    [Fact]
    public async Task DownscalesOversizedImagesBeyondMaxImageDimension()
    {
        var maxDim = (int)OcrEngine.MaxImageDimension;
        var oversizedW = maxDim + 900;
        var logicalSize = new SizeD(oversizedW, 240);

        var (bytes, preparedW, preparedH) = WindowsOcrEngine.PrepareBitmapWithinMaxDimension(
            new PixelBuffer(oversizedW, 240, PixelChannelOrder.Bgra32),
            maxDim);
        Assert.True(preparedW <= maxDim && preparedH <= maxDim);
        Assert.Equal(preparedW * preparedH * 4, bytes.Length);

        if (!WindowsOcrEngine.HasAnyLanguagePack())
        {
            Assert.Skip("No Windows OCR language pack installed on this runner.");
        }

        var pixels = RenderTextImage("Save Changes", "Oversized Check", oversizedW, 240, fontSize: 48);
        var (blocks, unavailable) = await WindowsOcrEngine.RecognizeAsync(pixels, logicalSize);
        Assert.Null(unavailable);
        Assert.NotEmpty(blocks);
        Assert.All(blocks, b =>
        {
            Assert.InRange(b.BoundingBox.MinX, 0, logicalSize.Width);
            Assert.InRange(b.BoundingBox.MinY, 0, logicalSize.Height);
        });
    }
}
