import CoreGraphics
import Foundation

public enum MarkdownPromptGenerator {
    public static func generate(for document: AnnotationDocument) -> String {
        var lines: [String] = []
        let w = formatCoord(document.geometry.logicalSize.width)
        let h = formatCoord(document.geometry.logicalSize.height)
        let pw = Int(document.geometry.pixelSize.width.rounded())
        let ph = Int(document.geometry.pixelSize.height.rounded())
        let pixels = "\(pw)×\(ph) px @\(document.geometry.scaleLabel)"
        let size = "\(w)×\(h) pt" + tr("（\(pixels)）", " (\(pixels))")

        lines.append(tr("## UI 批注修改指令", "## UI change requests"))
        lines.append(tr("- **标注图片**：", "- **Annotated image**: ") + "`\(document.imagePath)`")

        if let ctx = document.sourceContext {
            var sourceParts: [String] = [ctx.appName]
            if let title = ctx.windowTitle?.trimmingCharacters(in: .whitespacesAndNewlines), !title.isEmpty {
                sourceParts.append("\"\(title)\"")
            }
            if let winSize = ctx.windowLogicalSize {
                sourceParts.append(tr("窗口", "window") + " \(formatCoord(winSize.width))×\(formatCoord(winSize.height)) pt")
            }
            sourceParts.append(tr("截图", "screenshot") + " \(size)")
            lines.append(tr("- **来源上下文**：", "- **Source**: ") + sourceParts.joined(separator: " | "))
        } else {
            lines.append(tr("- **截图尺寸**：", "- **Screenshot size**: ") + size)
        }

        if !document.redactions.isEmpty {
            let count = document.redactions.count
            lines.append(tr(
                "- **隐私打码**：已对 \(count) 处敏感区域做不可逆马赛克处理",
                "- **Redacted**: \(count) sensitive \(count == 1 ? "area is" : "areas are") hidden behind a mosaic"
            ))
        }

        let trimmedGlobal = document.globalNote.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmedGlobal.isEmpty {
            lines.append(tr("- **整体说明**：", "- **Overall note**: ") + trimmedGlobal)
        }

        lines.append("")
        lines.append(tr("### 修改清单", "### Changes"))

        if document.annotations.isEmpty {
            lines.append(tr(
                "请先查看上方截图，根据视觉内容协助审查或等待补充具体修改意见。",
                "Look at the screenshot above first, then review what it shows or wait for more specific requests."
            ))
        } else {
            for (index, item) in document.annotations.enumerated() {
                let number = index + 1
                let kindTag = "[\(item.kind.displayName) #\(number)]"
                let comment = item.comment.trimmingCharacters(in: .whitespacesAndNewlines)
                let effectiveComment = comment.isEmpty
                    ? tr("（未填写文字意见，请结合图中编号位置确认）", "(No comment. See the numbered position in the image)")
                    : comment
                lines.append("\(number). **\(kindTag)** \(effectiveComment)")

                var meta: [String] = []
                switch item.kind {
                case .pin:
                    let pct = CoordinateMapper.relativePercent(for: item.point, in: document.geometry.logicalSize)
                    meta.append(tr("坐标", "position") + " `(\(formatCoord(item.point.x)), \(formatCoord(item.point.y))) pt` (`\(formatPercent(pct.xPercent)), \(formatPercent(pct.yPercent))`)")
                case .box:
                    let r = item.rect
                    let pctRect = CoordinateMapper.relativePercentRect(for: r, in: document.geometry.logicalSize)
                    meta.append(tr("区域", "area") + " `(\(formatCoord(r.minX)), \(formatCoord(r.minY))) pt` · `\(formatCoord(r.width))×\(formatCoord(r.height)) pt` (`\(formatPercent(pctRect.x)), \(formatPercent(pctRect.y))` · `\(formatPercent(pctRect.w))×\(formatPercent(pctRect.h))`)")
                case .arrow:
                    let tipPct = CoordinateMapper.relativePercent(for: item.point, in: document.geometry.logicalSize)
                    meta.append(tr("指向", "points to") + " `(\(formatCoord(item.point.x)), \(formatCoord(item.point.y))) pt` (`\(formatPercent(tipPct.xPercent)), \(formatPercent(tipPct.yPercent))`)")
                }

                if let color = item.srgbColor {
                    meta.append(tr("色值", "color") + " `\(color.hex)` (sRGB)")
                }

                if let ocr = item.ocrText?.trimmingCharacters(in: .whitespacesAndNewlines), !ocr.isEmpty {
                    let escaped = ocr.replacingOccurrences(of: "\"", with: "\\\"")
                    meta.append(tr("附近文案", "nearby text") + " `\"\(escaped)\"`")
                }

                lines.append("   - \(meta.joined(separator: " | "))")
            }
        }

        return lines.joined(separator: "\n")
    }

    public static func generateBatch(for documents: [AnnotationDocument]) -> String {
        guard !documents.isEmpty else {
            return tr("（暂无批注文档）", "(No annotations yet)")
        }
        if documents.count == 1 {
            return generate(for: documents[0])
        }
        var sections: [String] = [tr("# 批量 UI 批注审查（共 \(documents.count) 张截图）", "# UI review (\(documents.count) screenshots)")]
        for (idx, doc) in documents.enumerated() {
            sections.append("---\n\n### " + tr("截图", "Screenshot") + " \(idx + 1)\n\n" + generate(for: doc))
        }
        return sections.joined(separator: "\n\n")
    }

    private static func formatCoord(_ value: CGFloat) -> String {
        "\(Int(value.rounded()))"
    }

    private static func formatPercent(_ value: Double) -> String {
        String(format: "%.1f%%", value)
    }
}
