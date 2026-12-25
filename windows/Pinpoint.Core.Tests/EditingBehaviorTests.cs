using Pinpoint.Core.Capture;
using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Pinpoint.Core.OCR;
using Xunit;

namespace Pinpoint.Core.Tests;

public class EditingBehaviorTests
{
    private static readonly SizeD Canvas = new(400, 300);

    [Fact]
    public void UndoKeepsCommentsTypedAfterTheSnapshot()
    {
        var first = new AnnotationItem { Kind = AnnotationKind.Pin, Point = new PointD(10, 10), Comment = "" };
        var second = new AnnotationItem { Kind = AnnotationKind.Pin, Point = new PointD(50, 50), Comment = "" };
        var beforeSecond = new AnnotationSnapshot([first], []);

        var live = new[] { first with { Comment = "撤销前输入的意见" }, second };
        var restored = beforeSecond.KeepingComments(live);
        Assert.Single(restored.Annotations);
        Assert.Equal("撤销前输入的意见", restored.Annotations[0].Comment);
    }

    [Fact]
    public void UndoRestoresCommentOfDeletedAnnotation()
    {
        var deleted = new AnnotationItem { Kind = AnnotationKind.Pin, Point = PointD.Zero, Comment = "删除前的意见" };
        var snapshot = new AnnotationSnapshot([deleted], []);
        Assert.Equal("删除前的意见", snapshot.KeepingComments([]).Annotations[0].Comment);
    }

    [Fact]
    public void MovingStaysInsideCanvasWithoutDistortingArrows()
    {
        var arrow = new AnnotationItem { Kind = AnnotationKind.Arrow, Point = new PointD(380, 100), TailPoint = new PointD(300, 150) };
        var moved = arrow.Moved(new VectorD(100, 0), Canvas);
        Assert.Equal(new PointD(400, 100), moved.Point);
        Assert.Equal(new PointD(320, 150), moved.TailPoint);

        var box = new AnnotationItem { Kind = AnnotationKind.Box, Point = new PointD(20, 20), Size = new SizeD(100, 60) };
        var movedBox = box.Moved(new VectorD(-500, 500), Canvas);
        Assert.Equal(new RectD(0, 240, 100, 60), movedBox.Rect);

        var pin = new AnnotationItem { Kind = AnnotationKind.Pin, Point = new PointD(5, 5) };
        Assert.Equal(new PointD(0, 6), pin.Moved(new VectorD(-10, 1), Canvas).Point);
    }

    [Fact]
    public void ResizingBoxKeepsOppositeCornerAndMinimumSize()
    {
        var box = new AnnotationItem { Kind = AnnotationKind.Box, Point = new PointD(100, 100), Size = new SizeD(80, 40) };
        var grown = box.Resized(BoxCorner.BottomRight, new PointD(250, 200), Canvas);
        Assert.Equal(new RectD(100, 100, 150, 100), grown.Rect);

        var flipped = box.Resized(BoxCorner.TopLeft, new PointD(200, 180), Canvas);
        Assert.Equal(new RectD(180, 140, 20, 40), flipped.Rect);

        var tiny = box.Resized(BoxCorner.BottomRight, new PointD(101, 101), Canvas);
        Assert.True(tiny.Rect.Width >= AnnotationItem.MinimumBoxSide);
        Assert.True(tiny.Rect.Height >= AnnotationItem.MinimumBoxSide);
        Assert.Equal(new PointD(100, 100), tiny.Rect.Origin);
    }

    [Fact]
    public void ViewportFitsZoomsAroundAnchorAndClampsPan()
    {
        var bounds = new RectD(0, 0, 828, 628);
        var viewport = new CanvasViewport(new SizeD(1600, 1200));
        var fit = viewport.ImageRect(bounds);
        Assert.True(Math.Abs(fit.Width - 800) < 0.001 && Math.Abs(fit.Height - 600) < 0.001);
        Assert.True(Math.Abs(fit.MidX - bounds.MidX) < 0.001);

        var anchor = new PointD(300, 200);
        var before = new PointD((anchor.X - fit.MinX) / fit.Width, (anchor.Y - fit.MinY) / fit.Height);
        viewport.Zoom(2, anchor, bounds);
        var zoomed = viewport.ImageRect(bounds);
        Assert.True(viewport.IsZoomed);
        Assert.True(Math.Abs(zoomed.Width - 1600) < 0.001);
        Assert.True(Math.Abs((anchor.X - zoomed.MinX) / zoomed.Width - before.X) < 0.001);
        Assert.True(Math.Abs((anchor.Y - zoomed.MinY) / zoomed.Height - before.Y) < 0.001);

        viewport.Pan(new VectorD(99_999, -99_999), bounds);
        var panned = viewport.ImageRect(bounds);
        Assert.True(panned.MinX <= bounds.MidX && panned.MaxY >= bounds.MidY);

        viewport.Zoom(0.0001, anchor, bounds);
        Assert.False(viewport.IsZoomed);
        Assert.Equal(fit, viewport.ImageRect(bounds));
    }

    [Fact]
    public void RedactedTextNeverReachesMarkdown()
    {
        var secret = new OCRTextBlock { Text = "token-demo-secret", BoundingBox = new RectD(100, 50, 200, 20), Confidence = 0.99f };
        var label = new OCRTextBlock { Text = "API 密钥", BoundingBox = new RectD(100, 20, 80, 20), Confidence = 0.99f };
        var redaction = new RedactionRegion(new RectD(160, 48, 150, 24));
        var box = new AnnotationItem
        {
            Kind = AnnotationKind.Box,
            Point = new PointD(90, 10),
            Size = new SizeD(240, 80),
            OcrText = "API 密钥 · token-demo-secret"
        };

        var refreshed = OCRMatcher.RefreshText([box], [secret, label], [redaction]);
        Assert.Equal("API 密钥", refreshed[0].OcrText);

        var doc = new AnnotationDocument
        {
            ImagePath = @"C:\temp\a.png",
            Geometry = new CaptureGeometry(new SizeD(400, 200), new SizeD(800, 400), 2),
            Annotations = refreshed,
            Redactions = [redaction]
        };
        Assert.DoesNotContain("token-demo-secret", MarkdownPromptGenerator.Generate(doc));
    }

    [Fact]
    public void RedactionWithoutOcrBlocksDropsOverlappingText()
    {
        var redaction = new RedactionRegion(new RectD(100, 50, 200, 20));
        var pinOnSecret = new AnnotationItem { Kind = AnnotationKind.Pin, Point = new PointD(150, 60), OcrText = "token-demo-secret" };
        var pinElsewhere = new AnnotationItem { Kind = AnnotationKind.Pin, Point = new PointD(350, 180), OcrText = "保存" };
        var refreshed = OCRMatcher.RefreshText([pinOnSecret, pinElsewhere], null, [redaction]);
        Assert.Null(refreshed[0].OcrText);
        Assert.Equal("保存", refreshed[1].OcrText);
    }

    [Fact]
    public void PicksFrontmostSelectableWindow()
    {
        var windows = new[]
        {
            new WindowInfoSnapshot { WindowId = 1, OwnerPid = 1, OwnerName = "Shell_TrayWnd", Bounds = new RectD(0, 1040, 1920, 40), Layer = 24 },
            new WindowInfoSnapshot { WindowId = 2, OwnerPid = 2, OwnerName = "Progman", Bounds = new RectD(0, 0, 1920, 1080), Layer = 20 },
            new WindowInfoSnapshot { WindowId = 3, OwnerPid = 3, OwnerName = "Panel", Bounds = new RectD(200, 200, 200, 200), Layer = 3 },
            new WindowInfoSnapshot { WindowId = 4, OwnerPid = 4, OwnerName = "Tiny", Bounds = new RectD(600, 600, 12, 12), Layer = 0 },
            new WindowInfoSnapshot { WindowId = 5, OwnerPid = 5, OwnerName = "Edge", Bounds = new RectD(100, 100, 900, 700), Layer = 0 }
        };
        Assert.Equal((uint)3, WindowSelectionLogic.SelectableWindow(new PointD(250, 250), windows)?.WindowId);
        Assert.Equal((uint)5, WindowSelectionLogic.SelectableWindow(new PointD(605, 605), windows)?.WindowId);
        Assert.Null(WindowSelectionLogic.SelectableWindow(new PointD(1500, 900), windows));
    }
}
