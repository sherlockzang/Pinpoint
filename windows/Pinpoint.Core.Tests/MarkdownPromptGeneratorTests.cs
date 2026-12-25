using System.Globalization;
using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Xunit;

namespace Pinpoint.Core.Tests;

public class MarkdownPromptGeneratorTests
{
    [Fact]
    public void GeneratesStructuredMarkdownWithFullMetadata()
    {
        var doc = new AnnotationDocument
        {
            ImagePath = @"C:\Users\demo\.pinpoint\captures\2026-12-23_203000.png",
            Geometry = new CaptureGeometry(new SizeD(1000, 500), new SizeD(1500, 750), 1.5),
            SourceContext = new SourceWindowContext
            {
                AppName = "Cursor",
                WindowTitle = "SettingsView.xaml",
                BundleIdentifier = "cursor.exe",
                WindowLogicalSize = new SizeD(1200, 800),
                DisplayID = 1,
                ScaleFactor = 1.5
            },
            Annotations =
            [
                new AnnotationItem
                {
                    Kind = AnnotationKind.Pin,
                    Point = new PointD(250, 125),
                    Comment = "按钮圆角改为 8px",
                    SrgbColor = new SRGBColor(59, 130, 246),
                    OcrText = "Save Preset"
                },
                new AnnotationItem
                {
                    Kind = AnnotationKind.Box,
                    Point = new PointD(100, 200),
                    Size = new SizeD(300, 100),
                    Comment = "卡片间距增大到 16px",
                    SrgbColor = new SRGBColor(17, 24, 39),
                    OcrText = "General · Shortcuts"
                },
                new AnnotationItem
                {
                    Kind = AnnotationKind.Arrow,
                    Point = new PointD(800, 400),
                    TailPoint = new PointD(700, 350),
                    Comment = "图标对齐基线"
                }
            ],
            Redactions = [new RedactionRegion(new RectD(50, 50, 120, 24))],
            GlobalNote = "保持深色模式风格"
        };

        var md = Localization.WithLanguage(DisplayLanguage.Chinese, () => MarkdownPromptGenerator.Generate(doc));

        Assert.Contains(@"C:\Users\demo\.pinpoint\captures\2026-12-23_203000.png", md);
        Assert.Contains("Cursor", md);
        Assert.Contains("SettingsView.xaml", md);
        // Windows screenshot size format
        Assert.Contains("1000×500 px（图片文件 1500×750 px，缩放 1.5x）", md);
        Assert.Contains("1 处敏感区域", md);
        Assert.Contains("保持深色模式风格", md);
        Assert.Contains("[单点 #1]", md);
        Assert.Contains("按钮圆角改为 8px", md);
        Assert.Contains("(250, 125) px", md);
        Assert.Contains("25.0%, 25.0%", md);
        Assert.Contains("#3B82F6", md);
        Assert.Contains("\"Save Preset\"", md);
        Assert.Contains("[区域 #2]", md);
        Assert.Contains("300×100 px", md);
        Assert.Contains("[箭头 #3]", md);
        Assert.Contains("图标对齐基线", md);
    }

    [Fact]
    public void HandlesEmptyAnnotationsAndBatch()
    {
        var doc1 = new AnnotationDocument
        {
            ImagePath = @"C:\temp\a.png",
            Geometry = new CaptureGeometry(new SizeD(400, 300), new SizeD(400, 300), 1.0)
        };
        var single = Localization.WithLanguage(DisplayLanguage.Chinese, () => MarkdownPromptGenerator.Generate(doc1));
        Assert.Contains(@"C:\temp\a.png", single);
        Assert.Contains("协助审查", single);

        var doc2 = new AnnotationDocument
        {
            ImagePath = @"C:\temp\b.png",
            Geometry = new CaptureGeometry(new SizeD(500, 400), new SizeD(1000, 800), 2.0)
        };
        var batch = Localization.WithLanguage(DisplayLanguage.Chinese, () => MarkdownPromptGenerator.GenerateBatch([doc1, doc2]));
        Assert.Contains("共 2 张截图", batch);
        Assert.Contains(@"C:\temp\a.png", batch);
        Assert.Contains(@"C:\temp\b.png", batch);
    }

    [Fact]
    public void UsesInvariantCultureUnderCommaDecimalLocale()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var doc = new AnnotationDocument
            {
                ImagePath = @"C:\temp\a.png",
                Geometry = new CaptureGeometry(new SizeD(760, 440), new SizeD(950, 550), 1.25),
                Annotations =
                [
                    new AnnotationItem { Kind = AnnotationKind.Pin, Point = new PointD(100, 55), Comment = "Check" }
                ]
            };
            var en = Localization.WithLanguage(DisplayLanguage.English, () => MarkdownPromptGenerator.Generate(doc));
            Assert.Contains("760×440 px (image file 950×550 px, 1.25x scale)", en);
            Assert.Contains("13.2%, 12.5%", en);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
