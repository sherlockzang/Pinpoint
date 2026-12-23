import CoreGraphics
import Foundation

public enum OCRMatcher {
    public static let pointMatchDistance: CGFloat = 64
    public static let boxFallbackDistance: CGFloat = 24

    /// Finds the best matching OCR text near a logical top-left point (for `.pin` and `.arrow` annotations).
    /// Long lines are reduced to the clause or label the point is on.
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
            return normalizeSnippet(text(of: direct.block, near: point), maxLength: 80)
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
        return normalizeSnippet(text(of: match.block, near: point), maxLength: 80)
    }

    /// Extracts the words inside a logical top-left box, line by line in reading order. Falls back to the nearest text block within `fallbackDistance` if empty.
    public static func textInBox(
        _ rect: CGRect,
        in blocks: [OCRTextBlock],
        fallbackDistance: CGFloat = boxFallbackDistance
    ) -> String? {
        guard !blocks.isEmpty else { return nil }
        let target = rect.standardized

        let inside = blocks.compactMap { block -> OCRTextBlock? in
            guard block.segments.isEmpty else { return wordsInside(target, of: block) }
            let b = block.boundingBox.standardized
            let center = CGPoint(x: b.midX, y: b.midY)
            if target.contains(center) { return block }
            let inter = target.intersection(b)
            if inter.isNull { return nil }
            let blockArea = max(1.0, b.width * b.height)
            return (inter.width * inter.height) / blockArea >= 0.3 ? block : nil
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

    // MARK: - Word-level matching

    /// Longest text attached to a single point, counting a Chinese character as two. Labels are shorter than this.
    private static let pointTextWidth = 28
    private static let clauseBreaks: Set<Character> = ["，", "。", "；", "！", "？", ",", ";", "!", "?"]
    private static let edgePunctuation = CharacterSet(charactersIn: "，、。；：,;:").union(.whitespacesAndNewlines)

    /// The part of a line that lies inside `target`, or `nil` when the box does not really cover the line.
    private static func wordsInside(_ target: CGRect, of block: OCRTextBlock) -> OCRTextBlock? {
        let line = block.boundingBox.standardized
        let coveredHeight = min(target.maxY, line.maxY) - max(target.minY, line.minY)
        guard coveredHeight >= line.height * 0.5 else { return nil }

        let covered = block.segments.indices.filter { index in
            let box = block.segments[index].boundingBox
            return box.midX >= target.minX && box.midX < target.maxX
        }
        guard let first = covered.first, let last = covered.last else { return nil }
        let words = block.segments[first...last]
        let text = words.map(\.text).joined().trimmingCharacters(in: edgePunctuation)
        guard !text.isEmpty else { return nil }

        var part = block
        part.text = text
        part.boundingBox = words.reduce(CGRect.null) { $0.union($1.boundingBox) }
        part.segments = []
        return part
    }

    /// The label or clause of `block` that `point` is on.
    private static func text(of block: OCRTextBlock, near point: CGPoint) -> String {
        guard let run = nearestRun(to: point, in: block) else { return block.text }
        func isBlank(_ index: Int) -> Bool {
            block.segments[index].text.allSatisfy(\.isWhitespace)
        }
        func text(_ range: ClosedRange<Int>) -> String {
            block.segments[range].map(\.text).joined().trimmingCharacters(in: edgePunctuation)
        }
        let whole = text(run)
        guard displayWidth(whole) > pointTextWidth else { return whole }

        // Grow outwards from the word under the point until a clause ends or the text gets too long.
        func isBreak(_ index: Int) -> Bool {
            block.segments[index].text.contains { clauseBreaks.contains($0) }
        }
        let words = run.filter { !isBlank($0) && !isBreak($0) }
        guard let center = words.min(by: {
            horizontalDistance(from: point.x, to: block.segments[$0].boundingBox) < horizontalDistance(from: point.x, to: block.segments[$1].boundingBox)
        }) else { return whole }

        var lower = center
        var upper = center
        var width = displayWidth(block.segments[center].text)
        var cutLeft = false
        var cutRight = false
        var canGrowLeft = true
        var canGrowRight = true
        while canGrowLeft || canGrowRight {
            let growLeft = canGrowLeft && (!canGrowRight || center - lower <= upper - center)
            let next = growLeft ? lower - 1 : upper + 1
            let reachedEnd = !run.contains(next) || isBreak(next)
            let nextWidth = reachedEnd ? 0 : displayWidth(block.segments[next].text)
            if reachedEnd || width + nextWidth > pointTextWidth {
                if growLeft {
                    canGrowLeft = false
                    cutLeft = !reachedEnd
                } else {
                    canGrowRight = false
                    cutRight = !reachedEnd
                }
                continue
            }
            width += nextWidth
            if growLeft { lower = next } else { upper = next }
        }
        return (cutLeft ? "…" : "") + text(lower...upper) + (cutRight ? "…" : "")
    }

    /// Recognition joins neighbouring controls on one row ("保存  取消") into a single line.
    /// A gap wider than half the line height separates them again.
    private static func nearestRun(to point: CGPoint, in block: OCRTextBlock) -> ClosedRange<Int>? {
        var runs: [ClosedRange<Int>] = []
        var start: Int?
        var previous: Int?
        for (index, segment) in block.segments.enumerated() where !segment.text.allSatisfy(\.isWhitespace) {
            if let first = start, let last = previous,
               segment.boundingBox.minX - block.segments[last].boundingBox.maxX > block.boundingBox.height * 0.5 {
                runs.append(first...last)
                start = index
            } else if start == nil {
                start = index
            }
            previous = index
        }
        if let start, let previous { runs.append(start...previous) }

        func gap(_ run: ClosedRange<Int>) -> CGFloat {
            let left = block.segments[run.lowerBound].boundingBox.minX
            let right = block.segments[run.upperBound].boundingBox.maxX
            return max(0, left - point.x, point.x - right)
        }
        return runs.min { gap($0) < gap($1) }
    }

    private static func horizontalDistance(from x: CGFloat, to box: CGRect) -> CGFloat {
        max(0, box.minX - x, x - box.maxX)
    }

    private static func displayWidth(_ text: String) -> Int {
        text.unicodeScalars.reduce(0) { $0 + ($1.value > 0x2E7F ? 2 : 1) }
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
