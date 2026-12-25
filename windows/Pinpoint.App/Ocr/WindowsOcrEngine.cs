using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinpoint.App.Capture;
using Pinpoint.Core.Color;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Pinpoint.Core.OCR;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Pinpoint.App.Ocr;

public sealed record OcrAvailability(
    bool IsAvailable,
    string? LanguageTag,
    string? DisplayName,
    bool IsChineseAvailable,
    string? UnavailableReason,
    string? SettingsNote);

public static class WindowsOcrEngine
{
    public static IReadOnlyList<Language> GetAvailableLanguages()
    {
        try
        {
            return OcrEngine.AvailableRecognizerLanguages;
        }
        catch
        {
            return [];
        }
    }

    public static bool HasChineseLanguagePack()
        => GetAvailableLanguages().Any(l => l.LanguageTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase));

    public static bool HasAnyLanguagePack()
        => GetAvailableLanguages().Count > 0;

    public static OcrAvailability GetAvailability()
    {
        var languages = GetAvailableLanguages();
        if (languages.Count == 0)
        {
            var reason = L.Tr(
                "未安装系统文字识别语言包，已跳过文字识别",
                "No system OCR language pack installed; text recognition skipped");
            var note = L.Tr(
                "当前系统未安装文字识别语言包。截图与批注仍可正常使用；如需识别文字，请在「Windows 设置 → 时间和语言 → 语言和区域」中添加语言包。",
                "No OCR language pack is installed on this PC. Capturing and annotating still work; add a language in Windows Settings → Time & language → Language & region to enable OCR.");
            return new OcrAvailability(false, null, null, false, reason, note);
        }

        var chosen = SelectBestLanguage(languages);
        var isChinese = chosen.LanguageTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        var noteText = isChinese
            ? null
            : L.Tr(
                $"当前使用系统语言包 {chosen.LanguageTag}（未检测到简体中文识别包）。",
                $"Using system OCR language pack: {chosen.LanguageTag}.");
        return new OcrAvailability(true, chosen.LanguageTag, chosen.DisplayName, isChinese, null, noteText);
    }

    public static async Task<(List<OCRTextBlock> Blocks, string? UnavailableReason)> RecognizeAsync(
        PixelBuffer basePixels,
        SizeD logicalSize)
    {
        var availability = GetAvailability();
        if (!availability.IsAvailable)
        {
            return ([], availability.UnavailableReason);
        }

        return await Task.Run(async () =>
        {
            var engine = CreateEngine();
            if (engine is null)
            {
                return ([], L.Tr(
                    "无法初始化系统文字识别引擎，已跳过文字识别",
                    "Could not initialize Windows OCR engine; text recognition skipped"));
            }

            var (ocrPixels, ocrW, ocrH) = PrepareBitmapWithinMaxDimension(basePixels, (int)OcrEngine.MaxImageDimension);

            using var softwareBitmap = new SoftwareBitmap(
                BitmapPixelFormat.Bgra8,
                ocrW,
                ocrH,
                BitmapAlphaMode.Premultiplied);
            softwareBitmap.CopyFromBuffer(ocrPixels.AsBuffer());

            var result = await engine.RecognizeAsync(softwareBitmap);
            var ocrSize = new SizeD(ocrW, ocrH);
            var blocks = new List<OCRTextBlock>(result.Lines.Count);

            foreach (var line in result.Lines)
            {
                if (line.Words.Count == 0) continue;
                var tokens = new List<OcrWordToken>(line.Words.Count);
                foreach (var word in line.Words)
                {
                    var br = word.BoundingRect;
                    tokens.Add(new OcrWordToken(word.Text, new RectD(br.X, br.Y, br.Width, br.Height)));
                }
                var assembled = OcrLineAssembler.AssembleLine(tokens, ocrSize, logicalSize, confidence: 1.0f);
                if (assembled is not null)
                {
                    blocks.Add(assembled);
                }
            }

            return (blocks, (string?)null);
        }).ConfigureAwait(false);
    }

    private static OcrEngine? CreateEngine()
    {
        var languages = GetAvailableLanguages();
        if (languages.Count == 0)
        {
            return null;
        }
        var chosen = SelectBestLanguage(languages);
        return OcrEngine.TryCreateFromLanguage(chosen)
               ?? OcrEngine.TryCreateFromUserProfileLanguages()
               ?? OcrEngine.TryCreateFromLanguage(languages[0]);
    }

    private static Language SelectBestLanguage(IReadOnlyList<Language> available)
    {
        // Prefer Simplified Chinese (zh-Hans / zh-CN), then any Chinese, then English, then first available.
        var zhHans = available.FirstOrDefault(l =>
            l.LanguageTag.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase)
            || l.LanguageTag.Equals("zh-CN", StringComparison.OrdinalIgnoreCase));
        if (zhHans is not null) return zhHans;

        var anyZh = available.FirstOrDefault(l => l.LanguageTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase));
        if (anyZh is not null) return anyZh;

        var en = available.FirstOrDefault(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        if (en is not null) return en;

        return available[0];
    }

    /// <summary>
    /// Scales the pixel buffer down proportionally if either dimension exceeds OcrEngine.MaxImageDimension.
    /// Coordinates returned by OCR are scaled back to logicalSize inside OcrLineAssembler.
    /// </summary>
    internal static (byte[] BgraBytes, int Width, int Height) PrepareBitmapWithinMaxDimension(
        PixelBuffer source,
        int maxDimension)
    {
        var safeMax = Math.Max(64, maxDimension);
        var w = source.Width;
        var h = source.Height;

        if (w <= safeMax && h <= safeMax && source.Stride == w * 4 && source.ChannelOrder == PixelChannelOrder.Bgra32)
        {
            return (source.Pixels, w, h);
        }

        var bitmap = CapturedDisplay.CreateFrozenBitmap(source);
        BitmapSource target = bitmap;
        var longest = Math.Max(w, h);
        if (longest > safeMax)
        {
            var scale = (double)safeMax / longest;
            var transformed = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));
            transformed.Freeze();
            target = transformed;
        }

        if (target.Format != PixelFormats.Bgra32)
        {
            var converted = new FormatConvertedBitmap(target, PixelFormats.Bgra32, null, 0);
            converted.Freeze();
            target = converted;
        }

        var tw = Math.Max(1, target.PixelWidth);
        var th = Math.Max(1, target.PixelHeight);
        var stride = tw * 4;
        var bytes = new byte[stride * th];
        target.CopyPixels(bytes, stride, 0);
        return (bytes, tw, th);
    }
}
