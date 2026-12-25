using System.Globalization;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;

namespace Pinpoint.Core.Export;

public static class MarkdownPromptGenerator
{
    public static string Generate(AnnotationDocument document)
    {
        var lines = new List<string>();
        var w = FormatCoord(document.Geometry.LogicalSize.Width);
        var h = FormatCoord(document.Geometry.LogicalSize.Height);
        var pw = (int)CoordinateMapper.RoundAwayFromZero(document.Geometry.PixelSize.Width);
        var ph = (int)CoordinateMapper.RoundAwayFromZero(document.Geometry.PixelSize.Height);
        var scaleLabel = document.Geometry.ScaleLabel;

        var size = L.Tr(
            $"{w}×{h} px（图片文件 {pw}×{ph} px，缩放 {scaleLabel}）",
            $"{w}×{h} px (image file {pw}×{ph} px, {scaleLabel} scale)");

        lines.Add(L.Tr("## UI 批注修改指令", "## UI change requests"));
        lines.Add(L.Tr("- **标注图片**：", "- **Annotated image**: ") + $"`{document.ImagePath}`");

        if (document.SourceContext is { } ctx)
        {
            var sourceParts = new List<string> { ctx.AppName };
            var title = ctx.WindowTitle?.Trim();
            if (!string.IsNullOrEmpty(title))
            {
                sourceParts.Add($"\"{title}\"");
            }
            if (ctx.WindowLogicalSize is { } winSize)
            {
                sourceParts.Add(L.Tr("窗口", "window") + $" {FormatCoord(winSize.Width)}×{FormatCoord(winSize.Height)} px");
            }
            sourceParts.Add(L.Tr("截图", "screenshot") + $" {size}");
            lines.Add(L.Tr("- **来源上下文**：", "- **Source**: ") + string.Join(" | ", sourceParts));
        }
        else
        {
            lines.Add(L.Tr("- **截图尺寸**：", "- **Screenshot size**: ") + size);
        }

        if (document.Redactions.Count > 0)
        {
            var count = document.Redactions.Count;
            lines.Add(L.Tr(
                $"- **隐私打码**：已对 {count} 处敏感区域做不可逆马赛克处理",
                $"- **Redacted**: {count} sensitive {(count == 1 ? "area is" : "areas are")} hidden behind a mosaic"));
        }

        var trimmedGlobal = document.GlobalNote.Trim();
        if (trimmedGlobal.Length > 0)
        {
            lines.Add(L.Tr("- **整体说明**：", "- **Overall note**: ") + trimmedGlobal);
        }

        lines.Add("");
        lines.Add(L.Tr("### 修改清单", "### Changes"));

        if (document.Annotations.Count == 0)
        {
            lines.Add(L.Tr(
                "请先查看上方截图，根据视觉内容协助审查或等待补充具体修改意见。",
                "Look at the screenshot above first, then review what it shows or wait for more specific requests."));
        }
        else
        {
            for (var i = 0; i < document.Annotations.Count; i++)
            {
                var item = document.Annotations[i];
                var number = i + 1;
                var kindTag = $"[{item.Kind.DisplayName()} #{number}]";
                var comment = item.Comment.Trim();
                var effectiveComment = comment.Length == 0
                    ? L.Tr("（未填写文字意见，请结合图中编号位置确认）", "(No comment. See the numbered position in the image)")
                    : comment;
                lines.Add($"{number}. **{kindTag}** {effectiveComment}");

                var meta = new List<string>();
                switch (item.Kind)
                {
                    case AnnotationKind.Pin:
                    {
                        var (xp, yp) = CoordinateMapper.RelativePercent(item.Point, document.Geometry.LogicalSize);
                        meta.Add(L.Tr("坐标", "position") + $" `({FormatCoord(item.Point.X)}, {FormatCoord(item.Point.Y)}) px` (`{FormatPercent(xp)}, {FormatPercent(yp)}`)");
                        break;
                    }
                    case AnnotationKind.Box:
                    {
                        var r = item.Rect;
                        var (x, y, rw, rh) = CoordinateMapper.RelativePercentRect(r, document.Geometry.LogicalSize);
                        meta.Add(L.Tr("区域", "area") + $" `({FormatCoord(r.MinX)}, {FormatCoord(r.MinY)}) px` · `{FormatCoord(r.Width)}×{FormatCoord(r.Height)} px` (`{FormatPercent(x)}, {FormatPercent(y)}` · `{FormatPercent(rw)}×{FormatPercent(rh)}`)");
                        break;
                    }
                    case AnnotationKind.Arrow:
                    {
                        var (xp, yp) = CoordinateMapper.RelativePercent(item.Point, document.Geometry.LogicalSize);
                        meta.Add(L.Tr("指向", "points to") + $" `({FormatCoord(item.Point.X)}, {FormatCoord(item.Point.Y)}) px` (`{FormatPercent(xp)}, {FormatPercent(yp)}`)");
                        break;
                    }
                }

                if (item.SrgbColor is { } color)
                {
                    meta.Add(L.Tr("色值", "color") + $" `{color.Hex}` (sRGB)");
                }

                var ocr = item.OcrText?.Trim();
                if (!string.IsNullOrEmpty(ocr))
                {
                    var escaped = ocr.Replace("\"", "\\\"");
                    meta.Add(L.Tr("附近文案", "nearby text") + $" `\"{escaped}\"`");
                }

                lines.Add($"   - {string.Join(" | ", meta)}");
            }
        }

        return string.Join("\n", lines);
    }

    public static string GenerateBatch(IReadOnlyList<AnnotationDocument> documents)
    {
        if (documents.Count == 0)
        {
            return L.Tr("（暂无批注文档）", "(No annotations yet)");
        }
        if (documents.Count == 1)
        {
            return Generate(documents[0]);
        }

        var sections = new List<string>(documents.Count + 1)
        {
            L.Tr($"# 批量 UI 批注审查（共 {documents.Count} 张截图）", $"# UI review ({documents.Count} screenshots)")
        };
        for (var i = 0; i < documents.Count; i++)
        {
            sections.Add($"---\n\n### {L.Tr("截图", "Screenshot")} {i + 1}\n\n{Generate(documents[i])}");
        }
        return string.Join("\n\n", sections);
    }

    private static string FormatCoord(double value)
        => ((int)CoordinateMapper.RoundAwayFromZero(value)).ToString(CultureInfo.InvariantCulture);

    private static string FormatPercent(double value)
        => value.ToString("0.0", CultureInfo.InvariantCulture) + "%";
}
