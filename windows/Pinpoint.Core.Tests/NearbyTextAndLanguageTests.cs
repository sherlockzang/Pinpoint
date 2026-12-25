using System.Text.Json;
using Pinpoint.Core.Capture;
using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Pinpoint.Core.OCR;
using Xunit;

namespace Pinpoint.Core.Tests;

public class NearbyTextAndLanguageTests
{
    private static OCRTextBlock Line(string?[] words, double y)
    {
        double x = 0;
        var text = "";
        var segments = new List<OCRTextSegment>();
        foreach (var word in words)
        {
            if (word is null)
            {
                text += " ";
                x += 30;
                continue;
            }
            var width = word.Length * 10.0;
            segments.Add(new OCRTextSegment(word, new RectD(x, y, width, 20)));
            text += word;
            x += width;
        }
        return new OCRTextBlock
        {
            Text = text,
            BoundingBox = new RectD(0, y, x, 20),
            Confidence = 1f,
            Segments = segments
        };
    }

    private static List<OCRTextBlock> Paragraph =>
    [
        Line(["菜单栏", "进程", "运行", "正常", "，", "占用", "约", "15", "MB", "内存", "。"], 0),
        Line(["同", "一个", "构建", "，", "你", "的", "设置", "和", "截图", "记录", "没有", "动", "。", "签名", "没", "变"], 30)
    ];

    private static bool ContainsChinese(string text)
        => text.EnumerateRunes().Any(r =>
            (r.Value >= 0x3000 && r.Value <= 0x303F)
            || (r.Value >= 0x3400 && r.Value <= 0x9FFF)
            || (r.Value >= 0xFF00 && r.Value <= 0xFFEF));

    [Fact]
    public void BoxTakesOnlyTheWordsInsideIt()
    {
        var text = OCRMatcher.TextInBox(new RectD(88, -4, 92, 60), Paragraph);
        Assert.Equal("占用约15MB · 设置和截图记录没有动", text);
    }

    [Fact]
    public void BoxIgnoresLinesItBarelyTouches()
    {
        var text = OCRMatcher.TextInBox(new RectD(0, -4, 300, 38), Paragraph);
        Assert.Equal("菜单栏进程运行正常，占用约15MB内存", text);
    }

    [Fact]
    public void PointTakesTheClauseItIsIn()
    {
        Assert.Equal("你的设置和截图记录没有动", OCRMatcher.NearestText(new PointD(100, 40), Paragraph));
        Assert.Equal("同一个构建", OCRMatcher.NearestText(new PointD(10, 40), Paragraph));
    }

    [Fact]
    public void PointInAVeryLongClauseKeepsNearbyWordsOnly()
    {
        var words = Enumerable.Range(0, 30).Select(i => (string?)$"词{i % 10}").ToArray();
        var text = OCRMatcher.NearestText(new PointD(305, 10), [Line(words, 0)]);
        Assert.NotNull(text);
        Assert.StartsWith("…", text);
        Assert.EndsWith("…", text);
        Assert.Contains("词5", text);
        Assert.True(text.Length <= 24);
    }

    [Fact]
    public void NeighbouringButtonsOnOneLineStaySeparate()
    {
        var buttons = new[] { Line(["保存", "更改", null, "取消"], 0) };
        Assert.Equal("取消", OCRMatcher.NearestText(new PointD(80, 10), buttons));
        Assert.Equal("保存更改", OCRMatcher.NearestText(new PointD(15, 10), buttons));
    }

    [Fact]
    public void ShortLabelIsKeptWhole()
    {
        Assert.Equal("Save Preset", OCRMatcher.NearestText(new PointD(5, 10), [Line(["Save", " ", "Preset"], 0)]));
    }

    [Fact]
    public void FollowsTheFirstPreferredLanguage()
    {
        Assert.Equal(DisplayLanguage.English, AppLanguage.System.Resolved(["en-US", "zh-Hans-US"]));
        Assert.Equal(DisplayLanguage.Chinese, AppLanguage.System.Resolved(["zh-Hant-TW", "en-US"]));
        Assert.Equal(DisplayLanguage.English, AppLanguage.System.Resolved(["fr-FR"]));
        Assert.Equal(DisplayLanguage.Chinese, AppLanguage.Chinese.Resolved(["en-US"]));
        Assert.Equal(DisplayLanguage.English, AppLanguage.English.Resolved(["zh-Hans"]));
    }

    /// <summary>
    /// Windows version starts fresh and has no legacy Chinese-only migration rule.
    /// Default config follows system language.
    /// </summary>
    [Fact]
    public void NewWindowsConfigDefaultsToSystemLanguage()
    {
        var config = new PinpointConfig();
        Assert.Equal(AppLanguage.System, config.Language);

        var partial = JsonSerializer.Deserialize<PinpointConfig>("""{"enableAutoOCR":true}""", PinpointConfigStore.JsonOptions);
        Assert.NotNull(partial);
        Assert.Equal(AppLanguage.System, partial.Language);
    }

    [Fact]
    public void MarkdownIsFullyEnglishInEnglish()
    {
        var doc = new AnnotationDocument
        {
            ImagePath = @"C:\temp\a.png",
            Geometry = new CaptureGeometry(new SizeD(760, 440), new SizeD(1140, 660), 1.5),
            SourceContext = new SourceWindowContext
            {
                AppName = "Edge",
                WindowTitle = "Docs",
                WindowLogicalSize = new SizeD(900, 700),
                DisplayID = 1,
                ScaleFactor = 1.5
            },
            Annotations =
            [
                new AnnotationItem { Kind = AnnotationKind.Pin, Point = new PointD(10, 10), SrgbColor = new SRGBColor(1, 2, 3), OcrText = "Save" },
                new AnnotationItem { Kind = AnnotationKind.Box, Point = new PointD(10, 10), Size = new SizeD(50, 50), Comment = "Bigger" },
                new AnnotationItem { Kind = AnnotationKind.Arrow, Point = new PointD(90, 90), TailPoint = PointD.Zero }
            ],
            Redactions = [new RedactionRegion(new RectD(0, 0, 20, 20))],
            GlobalNote = "Keep the style"
        };

        var english = Localization.WithLanguage(DisplayLanguage.English, () => MarkdownPromptGenerator.Generate(doc));
        Assert.Contains("[Pin #1]", english);
        Assert.Contains("[Area #2]", english);
        Assert.Contains("Bigger", english);
        Assert.Contains("760×440 px (image file 1140×660 px, 1.5x scale)", english);
        Assert.Contains("nearby text `\"Save\"`", english);
        Assert.False(ContainsChinese(english));

        var chinese = Localization.WithLanguage(DisplayLanguage.Chinese, () => MarkdownPromptGenerator.Generate(doc));
        Assert.Contains("修改清单", chinese);
    }

    [Fact]
    public void EveryChoiceHasANameInBothLanguages()
    {
        string[] Names() =>
        [
            .. Enum.GetValues<BadgeColorTheme>().Select(t => t.DisplayName()),
            .. Enum.GetValues<AutoCleanupPolicy>().Select(p => p.DisplayName()),
            .. Enum.GetValues<AnnotationKind>().Select(k => k.DisplayName())
        ];

        var english = Localization.WithLanguage(DisplayLanguage.English, Names);
        var chinese = Localization.WithLanguage(DisplayLanguage.Chinese, Names);
        Assert.All(english, s => Assert.False(ContainsChinese(s)));
        Assert.All(english.Zip(chinese), pair => Assert.NotEqual(pair.First, pair.Second));
    }
}
