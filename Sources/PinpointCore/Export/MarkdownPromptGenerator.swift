import CoreGraphics
import Foundation

public enum MarkdownPromptGenerator {
    public static func generate(for document: AnnotationDocument) -> String {
        var lines: [String] = []
        let w = formatCoord(document.geometry.logicalSize.width)
        let h = formatCoord(document.geometry.logicalSize.height)
        let pw = Int(document.geometry.pixelSize.width.rounded())
        let ph = Int(document.geometry.pixelSize.height.rounded())

        lines.append("## UI 批注修改指令")
        lines.append("- **标注图片**：`\(document.imagePath)`")

        if let ctx = document.sourceContext {
            var sourceParts: [String] = [ctx.appName]
            if let title = ctx.windowTitle?.trimmingCharacters(in: .whitespacesAndNewlines), !title.isEmpty {
                sourceParts.append("\"\(title)\"")
            }
            if let winSize = ctx.windowLogicalSize {
                sourceParts.append("窗口 \(formatCoord(winSize.width))×\(formatCoord(winSize.height)) pt")
            }
            sourceParts.append("截图 \(w)×\(h) pt（\(pw)×\(ph) px @\(document.geometry.scaleLabel)）")
            lines.append("- **来源上下文**：\(sourceParts.joined(separator: " | "))")
        } else {
            lines.append("- **截图尺寸**：\(w)×\(h) pt（\(pw)×\(ph) px @\(document.geometry.scaleLabel)）")
        }

        if !document.redactions.isEmpty {
            lines.append("- **隐私打码**：已对 \(document.redactions.count) 处敏感区域做不可逆马赛克处理")
        }

        let trimmedGlobal = document.globalNote.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmedGlobal.isEmpty {
            lines.append("- **整体说明**：\(trimmedGlobal)")
        }

        lines.append("")
        lines.append("### 修改清单")

        if document.annotations.isEmpty {
            lines.append("请先查看上方截图，根据视觉内容协助审查或等待补充具体修改意见。")
        } else {
            for (index, item) in document.annotations.enumerated() {
                let number = index + 1
                let kindTag = "[\(item.kind.displayName) #\(number)]"
                let comment = item.comment.trimmingCharacters(in: .whitespacesAndNewlines)
                let effectiveComment = comment.isEmpty ? "（未填写文字意见，请结合图中编号位置确认）" : comment
                lines.append("\(number). **\(kindTag)** \(effectiveComment)")

                var meta: [String] = []
                switch item.kind {
                case .pin:
                    let pct = CoordinateMapper.relativePercent(for: item.point, in: document.geometry.logicalSize)
                    meta.append("坐标 `(\(formatCoord(item.point.x)), \(formatCoord(item.point.y))) pt` (`\(formatPercent(pct.xPercent)), \(formatPercent(pct.yPercent))`)")
                case .box:
                    let r = item.rect
                    let pctRect = CoordinateMapper.relativePercentRect(for: r, in: document.geometry.logicalSize)
                    meta.append("区域 `(\(formatCoord(r.minX)), \(formatCoord(r.minY))) pt` · `\(formatCoord(r.width))×\(formatCoord(r.height)) pt` (`\(formatPercent(pctRect.x)), \(formatPercent(pctRect.y))` · `\(formatPercent(pctRect.w))×\(formatPercent(pctRect.h))`)")
                case .arrow:
                    let tipPct = CoordinateMapper.relativePercent(for: item.point, in: document.geometry.logicalSize)
                    meta.append("指向 `(\(formatCoord(item.point.x)), \(formatCoord(item.point.y))) pt` (`\(formatPercent(tipPct.xPercent)), \(formatPercent(tipPct.yPercent))`)")
                }

                if let color = item.srgbColor {
                    meta.append("色值 `\(color.hex)` (sRGB)")
                }

                if let ocr = item.ocrText?.trimmingCharacters(in: .whitespacesAndNewlines), !ocr.isEmpty {
                    let escaped = ocr.replacingOccurrences(of: "\"", with: "\\\"")
                    meta.append("附近文案 `\"\(escaped)\"`")
                }

                lines.append("   - \(meta.joined(separator: " | "))")
            }
        }

        return lines.joined(separator: "\n")
    }

    public static func generateBatch(for documents: [AnnotationDocument]) -> String {
        guard !documents.isEmpty else {
            return "（暂无批注文档）"
        }
        if documents.count == 1 {
            return generate(for: documents[0])
        }
        var sections: [String] = ["# 批量 UI 批注审查（共 \(documents.count) 张截图）"]
        for (idx, doc) in documents.enumerated() {
            sections.append("---\n\n### 截图 \(idx + 1)\n\n" + generate(for: doc))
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
