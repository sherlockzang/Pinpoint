import CoreGraphics
import Foundation

public enum CaptureExportError: Error, Sendable {
    case renderingFailed
}

/// Renders, encodes and stores one finished capture. Safe to run off the main thread.
public struct CaptureExporter: Sendable {
    public struct Result: @unchecked Sendable {
        /// The document with its final `imagePath` / `rawImagePath`.
        public let document: AnnotationDocument
        public let renderedImage: CGImage
    }

    private let storage: CaptureStorage
    private let maxHistoryCount: Int
    private let cleanupPolicy: AutoCleanupPolicy

    public init(storage: CaptureStorage, maxHistoryCount: Int, cleanupPolicy: AutoCleanupPolicy) {
        self.storage = storage
        self.maxHistoryCount = maxHistoryCount
        self.cleanupPolicy = cleanupPolicy
    }

    /// - Parameter rawPNG: the already encoded unannotated screenshot, if one was prepared ahead of time.
    public func export(
        baseImage: CGImage,
        document: AnnotationDocument,
        to targetURL: URL,
        rawPNG: Data?
    ) throws -> Result {
        try storage.ensureDirectoriesExist()
        guard let rendered = AnnotationRenderer.render(baseImage: baseImage, document: document),
              let png = AnnotationRenderer.encodePNG(rendered) else {
            throw CaptureExportError.renderingFailed
        }
        try storage.savePNG(png, to: targetURL)

        var saved = document
        saved.imagePath = targetURL.path

        // The raw screenshot is written once so "重新打开批注" works from history.
        if saved.rawImagePath == nil, let raw = rawPNG ?? AnnotationRenderer.encodePNG(baseImage) {
            let rawURL = storage.rawCaptureFileURL(for: saved.id)
            if (try? storage.savePNG(raw, to: rawURL)) != nil {
                saved.rawImagePath = rawURL.path
            }
        }
        try? storage.saveDocumentState(saved)
        try? storage.appendHistory(historyEntry(for: saved), maxCount: maxHistoryCount)
        if cleanupPolicy != .never {
            storage.cleanupOldCaptures(policy: cleanupPolicy)
        }
        return Result(document: saved, renderedImage: rendered)
    }

    private func historyEntry(for document: AnnotationDocument) -> CaptureHistoryEntry {
        CaptureHistoryEntry(
            id: document.id,
            createdAt: document.createdAt,
            imagePath: document.imagePath,
            rawImagePath: document.rawImagePath,
            appName: document.sourceContext?.appName ?? tr("屏幕区域", "Screen area"),
            windowTitle: document.sourceContext?.windowTitle,
            annotationCount: document.annotations.count,
            markdownPrompt: MarkdownPromptGenerator.generate(for: document),
            logicalWidth: Int(document.geometry.logicalSize.width.rounded()),
            logicalHeight: Int(document.geometry.logicalSize.height.rounded()),
            scaleFactor: Double(document.geometry.scaleFactor)
        )
    }
}
