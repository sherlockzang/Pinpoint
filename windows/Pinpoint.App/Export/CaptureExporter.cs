using Pinpoint.App.Rendering;
using Pinpoint.Core.Color;
using Pinpoint.Core.Export;
using Pinpoint.Core.Models;

namespace Pinpoint.App.Export;

public sealed record CaptureExportResult(AnnotationDocument Document, PixelBuffer RenderedPixels);

public sealed class CaptureExporter
{
    private readonly CaptureStorage _storage;
    private readonly int _maxHistoryCount;
    private readonly AutoCleanupPolicy _cleanupPolicy;

    public CaptureExporter(CaptureStorage storage, int maxHistoryCount, AutoCleanupPolicy cleanupPolicy)
    {
        _storage = storage;
        _maxHistoryCount = maxHistoryCount;
        _cleanupPolicy = cleanupPolicy;
    }

    public CaptureExportResult Export(
        PixelBuffer basePixels,
        AnnotationDocument document,
        string targetPath,
        byte[]? rawPng = null)
    {
        _storage.EnsureDirectoriesExist();
        var rendered = AnnotationRenderer.Render(basePixels, document);
        var png = AnnotationRenderer.EncodePng(rendered);
        _storage.SavePng(png, targetPath);

        var saved = document with { ImagePath = targetPath };

        // Write the unannotated raw screenshot once so "Reopen Annotations" works from history.
        if (string.IsNullOrEmpty(saved.RawImagePath))
        {
            var rawBytes = rawPng ?? AnnotationRenderer.EncodePng(basePixels);
            var rawPath = _storage.RawCaptureFilePath(saved.Id);
            try
            {
                _storage.SavePng(rawBytes, rawPath);
                saved = saved with { RawImagePath = rawPath };
            }
            catch { }
        }

        try { _storage.SaveDocumentState(saved); } catch { }
        try { _storage.AppendHistory(BuildHistoryEntry(saved), _maxHistoryCount); } catch { }

        if (_cleanupPolicy != AutoCleanupPolicy.Never)
        {
            try
            {
                _storage.CleanupOldCaptures(_cleanupPolicy);
            }
            catch
            {
                // Post-save cleanup must never fail an already-saved export.
            }
        }

        return new CaptureExportResult(saved, rendered);
    }

    private static CaptureHistoryEntry BuildHistoryEntry(AnnotationDocument document) => new()
    {
        Id = document.Id,
        CreatedAt = document.CreatedAt,
        ImagePath = document.ImagePath,
        RawImagePath = document.RawImagePath,
        AppName = document.SourceContext?.AppName ?? L.Tr("屏幕区域", "Screen area"),
        WindowTitle = document.SourceContext?.WindowTitle,
        AnnotationCount = document.Annotations.Count,
        MarkdownPrompt = MarkdownPromptGenerator.Generate(document),
        LogicalWidth = (int)Math.Round(document.Geometry.LogicalSize.Width, MidpointRounding.AwayFromZero),
        LogicalHeight = (int)Math.Round(document.Geometry.LogicalSize.Height, MidpointRounding.AwayFromZero),
        ScaleFactor = document.Geometry.ScaleFactor
    };
}
