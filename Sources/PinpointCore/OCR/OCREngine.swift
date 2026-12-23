import CoreGraphics
import Foundation
import Vision

public enum OCREngine {
    /// Performs offline text recognition via Apple Vision (`VNRecognizeTextRequest`)
    /// on a detached background task, returning bounding boxes in top-left logical points.
    public static func recognizeTextBlocks(
        in image: CGImage,
        logicalSize: CGSize
    ) async -> [OCRTextBlock] {
        await Task.detached(priority: .userInitiated) {
            performRecognition(in: image, logicalSize: logicalSize)
        }.value
    }

    private static func performRecognition(in image: CGImage, logicalSize: CGSize) -> [OCRTextBlock] {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        request.usesLanguageCorrection = true
        request.automaticallyDetectsLanguage = false
        request.recognitionLanguages = ["zh-Hans", "en-US"]
        request.minimumTextHeight = 0.01

        let handler = VNImageRequestHandler(cgImage: image, orientation: .up, options: [:])
        do {
            try handler.perform([request])
        } catch {
            return []
        }

        guard let observations = request.results else { return [] }
        var blocks: [OCRTextBlock] = []
        blocks.reserveCapacity(observations.count)

        for observation in observations {
            guard let candidate = observation.topCandidates(1).first else { continue }
            let trimmed = candidate.string.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !trimmed.isEmpty else { continue }

            let box = CoordinateMapper.visionNormalizedRectToTopLeft(
                observation.boundingBox,
                logicalSize: logicalSize
            )
            blocks.append(
                OCRTextBlock(
                    text: trimmed,
                    boundingBox: box,
                    confidence: candidate.confidence,
                    segments: segments(of: candidate, line: box, logicalSize: logicalSize)
                )
            )
        }

        return blocks
    }

    /// Splits a recognised line into words with their positions, keeping the punctuation in between.
    private static func segments(of candidate: VNRecognizedText, line: CGRect, logicalSize: CGSize) -> [OCRTextSegment] {
        let text = candidate.string
        var ranges: [Range<String.Index>] = []
        var cursor = text.startIndex
        text.enumerateSubstrings(in: text.startIndex..., options: [.byWords, .substringNotRequired]) { _, word, _, _ in
            if cursor < word.lowerBound { ranges.append(cursor..<word.lowerBound) }
            ranges.append(word)
            cursor = word.upperBound
        }
        if cursor < text.endIndex { ranges.append(cursor..<text.endIndex) }

        var result: [OCRTextSegment] = []
        for range in ranges {
            var box = CGRect.null
            if let observation = try? candidate.boundingBox(for: range), observation.boundingBox.width > 0 {
                box = CoordinateMapper.visionNormalizedRectToTopLeft(observation.boundingBox, logicalSize: logicalSize)
            }
            // Spaces have no box of their own.
            if box.isNull {
                box = CGRect(x: result.last?.boundingBox.maxX ?? line.minX, y: line.minY, width: 0, height: line.height)
            }
            result.append(OCRTextSegment(text: String(text[range]), boundingBox: box))
        }
        return result
    }
}
