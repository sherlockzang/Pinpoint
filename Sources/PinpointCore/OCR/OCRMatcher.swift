import CoreGraphics
import Foundation

public enum OCRMatcher {
    public static let pointMatchDistance: CGFloat = 64
    public static let boxFallbackDistance: CGFloat = 24

    /// Finds the best matching OCR text near a logical top-left point (for `.pin` and `.arrow` annotations).
    public static func nearestText(
        at point: CGPoint,
        in blocks: [OCRTextBlock],
        maxDistance: CGFloat = pointMatchDistance
    ) -> String? {
        guard !blocks.isEmpty else { return nil }

        // First prefer direct containment (with slight 6pt padding for near-edge clicks).
        let paddedHits = blocks
            .map { (block: $0, distance: distance(from: point, to: $0.boundingBox.insetBy(dx: -6, dy: -6))) }
            .filter { $0.distance == 0 }
            .sorted { lhs, rhs in
                let la = lhs.block.boundingBox.width * lhs.block.boundingBox.height
                let ra = rhs.block.boundingBox.width * rhs.block.boundingBox.height
                if abs(la - ra) > 1 { return la < ra }
                return lhs.block.confidence > rhs.block.confidence
            }

        if let direct = paddedHits.first {
            return normalizeSnippet(direct.block.text, maxLength: 80)
        }

        // Otherwise pick the closest block within maxDistance.
        let nearest = blocks
            .map { (block: $0, distance: distance(from: point, to: $0.boundingBox)) }
            .filter { $0.distance <= maxDistance }
            .min { lhs, rhs in
                if abs(lhs.distance - rhs.distance) > 0.5 {
                    return lhs.distance < rhs.distance
                }
                return lhs.block.confidence > rhs.block.confidence
            }

        guard let match = nearest else { return nil }
        return normalizeSnippet(match.block.text, maxLength: 80)
    }

    /// Extracts text blocks contained within (or substantially overlapping) a logical top-left box,
    /// sorted in reading order. Falls back to the nearest text block within `fallbackDistance` if empty.
    public static func textInBox(
        _ rect: CGRect,
        in blocks: [OCRTextBlock],
        fallbackDistance: CGFloat = boxFallbackDistance
    ) -> String? {
        guard !blocks.isEmpty else { return nil }
        let target = rect.standardized

        let inside = blocks.filter { block in
            let b = block.boundingBox.standardized
            let center = CGPoint(x: b.midX, y: b.midY)
            if target.contains(center) { return true }
            let inter = target.intersection(b)
            if inter.isNull { return false }
            let blockArea = max(1.0, b.width * b.height)
            return (inter.width * inter.height) / blockArea >= 0.3
        }

        if !inside.isEmpty {
            let ordered = inside.sorted { lhs, rhs in
                let yDiff = lhs.boundingBox.minY - rhs.boundingBox.minY
                let rowTolerance = min(lhs.boundingBox.height, rhs.boundingBox.height) * 0.5
                if abs(yDiff) > max(4.0, rowTolerance) {
                    return lhs.boundingBox.minY < rhs.boundingBox.minY
                }
                return lhs.boundingBox.minX < rhs.boundingBox.minX
            }
            let joined = ordered
                .map { $0.text.trimmingCharacters(in: .whitespacesAndNewlines) }
                .filter { !$0.isEmpty }
                .joined(separator: " · ")
            return normalizeSnippet(joined, maxLength: 120)
        }

        let center = CGPoint(x: target.midX, y: target.midY)
        return nearestText(at: center, in: blocks, maxDistance: fallbackDistance)
    }

    public static func matchText(
        for annotation: AnnotationItem,
        in blocks: [OCRTextBlock]
    ) -> String? {
        switch annotation.kind {
        case .pin, .arrow:
            return nearestText(at: annotation.point, in: blocks)
        case .box:
            return textInBox(annotation.rect, in: blocks)
        }
    }

    /// Re-derives the text next to every annotation, leaving out anything covered by a redaction.
    /// Without this, a box drawn around a mosaic would still carry the hidden text into the Markdown.
    /// - Parameter blocks: recognised text, or `nil` when recognition is off or has not finished.
    public static func refreshText(
        in annotations: [AnnotationItem],
        blocks: [OCRTextBlock]?,
        redactions: [RedactionRegion]
    ) -> [AnnotationItem] {
        if let blocks, !blocks.isEmpty {
            let visible = blocks.filter { block in
                !redactions.contains { $0.rect.intersects(block.boundingBox) }
            }
            return annotations.map { item in
                var updated = item
                updated.ocrText = matchText(for: item, in: visible)
                return updated
            }
        }

        // The stored text may have come from anywhere within matching distance, so drop it when in doubt.
        return annotations.map { item in
            guard item.ocrText != nil else { return item }
            let reach = item.kind == .box
                ? item.rect.insetBy(dx: -boxFallbackDistance, dy: -boxFallbackDistance)
                : CGRect(origin: item.point, size: .zero).insetBy(dx: -pointMatchDistance, dy: -pointMatchDistance)
            guard redactions.contains(where: { $0.rect.intersects(reach) }) else { return item }
            var updated = item
            updated.ocrText = nil
            return updated
        }
    }

    private static func distance(from point: CGPoint, to rect: CGRect) -> CGFloat {
        let r = rect.standardized
        let dx: CGFloat
        if point.x < r.minX {
            dx = r.minX - point.x
        } else if point.x > r.maxX {
            dx = point.x - r.maxX
        } else {
            dx = 0
        }

        let dy: CGFloat
        if point.y < r.minY {
            dy = r.minY - point.y
        } else if point.y > r.maxY {
            dy = point.y - r.maxY
        } else {
            dy = 0
        }

        return hypot(dx, dy)
    }

    private static func normalizeSnippet(_ text: String, maxLength: Int) -> String? {
        let cleaned = text
            .replacingOccurrences(of: "\n", with: " ")
            .replacingOccurrences(of: "\\s+", with: " ", options: .regularExpression)
            .trimmingCharacters(in: .whitespacesAndNewlines)
        guard !cleaned.isEmpty else { return nil }
        if cleaned.count <= maxLength {
            return cleaned
        }
        return String(cleaned.prefix(maxLength - 1)) + "…"
    }
}
