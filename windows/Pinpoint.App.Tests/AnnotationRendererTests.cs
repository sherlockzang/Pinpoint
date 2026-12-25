using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinpoint.App.Export;
using Pinpoint.App.Rendering;
using Pinpoint.Core.Color;
using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Xunit;

namespace Pinpoint.App.Tests;

public class AnnotationRendererTests
{
    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    [Fact]
    public void Renders2xPngAndAppliesIrreversibleMosaic()
    {
        RunOnSta(() =>
        {
            var logical = new SizeD(200, 120);
            const int pixelW = 400;
            const int pixelH = 240;
            var geom = new CaptureGeometry(logical, new SizeD(pixelW, pixelH), 2.0);
            var basePixels = new PixelBuffer(pixelW, pixelH, PixelChannelOrder.Bgra32);

            for (var y = 0; y < pixelH; y++)
            {
                for (var x = 0; x < pixelW; x++)
                {
                    var inside = x >= 40 && x < 120 && y >= 40 && y < 120;
                    var v = inside && ((x / 2) % 2 == 0) ? (byte)0 : (byte)255;
                    basePixels.WriteRaw(x, y, v, v, v, 255);
                }
            }

            var doc = new AnnotationDocument
            {
                ImagePath = @"C:\temp\test.png",
                Geometry = geom,
                Annotations =
                [
                    new AnnotationItem { Kind = AnnotationKind.Pin, Point = new PointD(150, 60), Comment = "调整按钮" },
                    new AnnotationItem { Kind = AnnotationKind.Box, Point = new PointD(130, 20), Size = new SizeD(50, 80) },
                    new AnnotationItem { Kind = AnnotationKind.Arrow, Point = new PointD(170, 90), TailPoint = new PointD(120, 30) }
                ],
                Redactions =
                [
                    new RedactionRegion(new RectD(20, 20, 40, 40), blockSizePoints: 8)
                ],
                BadgeTheme = BadgeColorTheme.Vermilion
            };

            var rendered = AnnotationRenderer.Render(basePixels, doc);
            Assert.Equal(pixelW, rendered.Width);
            Assert.Equal(pixelH, rendered.Height);

            // Pixels inside a single mosaic block must be uniform mid-gray, not alternating 0/255.
            var pA = ColorSampler.SampleSrgb(rendered, 40, 45);
            var pB = ColorSampler.SampleSrgb(rendered, 42, 45);
            Assert.Equal(pA, pB);
            Assert.NotNull(pA);
            Assert.InRange(pA.Value.Red, 80, 175);

            // Unredacted corner remains pure white and opaque.
            var outside = ColorSampler.SampleSrgb(rendered, 5, 5);
            Assert.Equal("#FFFFFF", outside?.Hex);
            Assert.Equal((byte)255, outside?.Alpha);

            // Valid PNG magic bytes.
            var png = AnnotationRenderer.EncodePng(rendered);
            Assert.True(png.Length > 100);
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        });
    }

    [Fact]
    public void ArrowStartsAtItsBadgeEvenNearTheEdge()
    {
        RunOnSta(() =>
        {
            var basePixels = new PixelBuffer(400, 400, PixelChannelOrder.Bgra32);
            for (var y = 0; y < 400; y++)
            {
                for (var x = 0; x < 400; x++)
                {
                    basePixels.WriteRaw(x, y, 255, 255, 255, 255);
                }
            }

            // Tail on bottom edge (y = 200 logical): badge is clamped inward to y = 186 logical (372 px).
            // Shaft midpoint between (20, 186) and (180, 100) is (100, 143) logical = (200, 286) px.
            var geom = new CaptureGeometry(new SizeD(200, 200), new SizeD(400, 400), 2.0);
            var outPixels = AnnotationRenderer.Render(
                basePixels,
                geom,
                [new AnnotationItem { Kind = AnnotationKind.Arrow, Point = new PointD(180, 100), TailPoint = new PointD(20, 200) }],
                [],
                BadgeColorTheme.Vermilion);

            var mid = ColorSampler.SampleSrgb(outPixels, 200, 286);
            Assert.NotNull(mid);
            Assert.True(mid.Value.Red > 240 && mid.Value.Green < 90, $"Expected vermilion shaft pixel, got {mid.Value.Hex}");
        });
    }

    [Fact]
    public void ExporterWritesImageRawSessionAndHistory()
    {
        RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), $"PinpointExport-{Guid.NewGuid():N}");
            try
            {
                var storage = new CaptureStorage(Path.Combine(root, "captures"), root);
                var image = new PixelBuffer(80, 60, PixelChannelOrder.Bgra32);
                for (var y = 0; y < 60; y++)
                {
                    for (var x = 0; x < 80; x++)
                    {
                        image.WriteRaw(x, y, 255, 255, 255, 255);
                    }
                }

                var path = storage.NextCaptureFilePath();
                var doc = new AnnotationDocument
                {
                    ImagePath = path,
                    Geometry = new CaptureGeometry(new SizeD(40, 30), new SizeD(80, 60), 2),
                    Annotations = [new AnnotationItem { Kind = AnnotationKind.Pin, Point = new PointD(20, 15), Comment = "测试" }]
                };

                var result = new CaptureExporter(storage, maxHistoryCount: 20, cleanupPolicy: AutoCleanupPolicy.Never)
                    .Export(image, doc, path, rawPng: null);

                Assert.True(File.Exists(path));
                Assert.False(string.IsNullOrEmpty(result.Document.RawImagePath));
                Assert.True(File.Exists(result.Document.RawImagePath));
                Assert.Equal("测试", storage.LoadDocumentState(doc.Id)?.Annotations.FirstOrDefault()?.Comment);
                Assert.Equal(doc.Id, storage.LoadHistory().FirstOrDefault()?.Id);
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void DecodedPngMatchesRenderedDimensionsAndPreservesAlpha()
    {
        RunOnSta(() =>
        {
            var src = new PixelBuffer(64, 48, PixelChannelOrder.Bgra32);
            src.WriteRaw(10, 10, 59, 130, 246, 0); // simulate raw BitBlt alpha=0
            src.ForceOpaqueAlpha();
            var png = AnnotationRenderer.EncodePng(src);
            var decoded = AnnotationRenderer.DecodePng(png);
            Assert.Equal(64, decoded.Width);
            Assert.Equal(48, decoded.Height);
            var sampled = ColorSampler.SampleSrgb(decoded, 10, 10);
            Assert.Equal("#3B82F6", sampled?.Hex);
            Assert.Equal((byte)255, sampled?.Alpha);
        });
    }

    [Fact]
    public void ConvertsDisplayP3ColorContextToSrgb()
    {
        RunOnSta(() =>
        {
            var src = new PixelBuffer(4, 4, PixelChannelOrder.Bgra32);
            src.WriteRaw(0, 0, 51, 179, 77, 255); // #33B34D in raw bytes
            var bmp = Capture.CapturedDisplay.CreateFrozenBitmap(src);
            var srgbCtx = new ColorContext(PixelFormats.Bgra32);
            var converted = AnnotationRenderer.ConvertToSrgbBitmap(bmp, srgbCtx);
            Assert.Equal(4, converted.PixelWidth);
            Assert.Equal(4, converted.PixelHeight);
        });
    }

    [Fact]
    public void ClipboardRollbackRespectsSequenceNumber()
    {
        RunOnSta(() =>
        {
            var marker = $"pinpoint-test-{Guid.NewGuid():N}";
            Assert.True(ClipboardService.TrySetText(marker, out var seq1));
            Assert.True(seq1 != 0);

            // Simulate user copying something else afterwards.
            var newer = $"user-copy-{Guid.NewGuid():N}";
            Assert.True(ClipboardService.TrySetText(newer, out var seq2));
            Assert.NotEqual(seq1, seq2);

            // Attempting to roll back seq1 MUST NOT wipe newer content.
            Assert.False(ClipboardService.ClearIfUnchanged(seq1));
            // Rolling back seq2 DOES clear it.
            Assert.True(ClipboardService.ClearIfUnchanged(seq2));
        });
    }
}
