import CoreGraphics
import Foundation
import Testing
@testable import PinpointCore

@Suite("AnnotationRenderer & CaptureStorage Tests")
struct AnnotationRendererTests {
    @Test func renders2xRetinaPNGAndAppliesIrreversibleMosaic() throws {
        let logical = CGSize(width: 200, height: 120)
        let pixelW = 400
        let pixelH = 240
        let geom = CaptureGeometry(
            logicalSize: logical,
            pixelSize: CGSize(width: pixelW, height: pixelH),
            scaleFactor: 2.0
        )

        let bytesPerRow = pixelW * 4
        var raw = [UInt8](repeating: 255, count: bytesPerRow * pixelH)

        // Create a crisp alternating black/white vertical stripe pattern inside x: [40..120), y: [40..120) (px)
        // Outside remains solid white (255, 255, 255).
        for y in 40..<120 {
            for x in 40..<120 {
                let isDark = ((x / 2) % 2 == 0)
                let v: UInt8 = isDark ? 0 : 255
                let idx = y * bytesPerRow + x * 4
                raw[idx] = v
                raw[idx + 1] = v
                raw[idx + 2] = v
                raw[idx + 3] = 255
            }
        }

        let info = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        let ctx = try #require(CGContext(data: &raw, width: pixelW, height: pixelH, bitsPerComponent: 8, bytesPerRow: bytesPerRow, space: ColorSampler.sRGBColorSpace, bitmapInfo: info))
        let baseImage = try #require(ctx.makeImage())

        // Redact logical rect (20, 20, 40, 40) -> pixel rect (40, 40, 80, 80)
        let doc = AnnotationDocument(
            imagePath: "/tmp/test.png",
            geometry: geom,
            annotations: [
                AnnotationItem(kind: .pin, point: CGPoint(x: 150, y: 60), comment: "调整按钮"),
                AnnotationItem(kind: .box, point: CGPoint(x: 130, y: 20), size: CGSize(width: 50, height: 80)),
                AnnotationItem(kind: .arrow, point: CGPoint(x: 170, y: 90), tailPoint: CGPoint(x: 120, y: 30))
            ],
            redactions: [
                RedactionRegion(rect: CGRect(x: 20, y: 20, width: 40, height: 40), blockSizePoints: 8)
            ],
            badgeTheme: .vermilion
        )

        let rendered = try #require(AnnotationRenderer.render(baseImage: baseImage, document: doc))
        #expect(rendered.width == pixelW)
        #expect(rendered.height == pixelH)

        // Check that pixels inside one mosaic block (e.g. px 40..44, py 45) are now uniform mid-gray,
        // NOT alternating 0 / 255!
        let pA = try #require(ColorSampler.sampleSRGB(from: rendered, atPixelX: 40, pixelY: 45))
        let pB = try #require(ColorSampler.sampleSRGB(from: rendered, atPixelX: 42, pixelY: 45))
        #expect(pA == pB)
        #expect(pA.red > 80 && pA.red < 175)

        // Check unredacted corner pixel remains pure white.
        let outside = try #require(ColorSampler.sampleSRGB(from: rendered, atPixelX: 5, pixelY: 5))
        #expect(outside.hex == "#FFFFFF")

        // Check valid PNG magic bytes.
        let pngData = try #require(AnnotationRenderer.encodePNG(rendered))
        #expect(pngData.count > 100)
        #expect(Array(pngData.prefix(8)) == [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
    }

    @Test func storageFilenameCollisionAndHistoryRoundTrip() throws {
        let tmpRoot = FileManager.default.temporaryDirectory
            .appendingPathComponent("PinpointTests-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tmpRoot) }

        let capturesDir = tmpRoot.appendingPathComponent("captures", isDirectory: true)
        let storage = CaptureStorage(capturesDirectory: capturesDir, baseDirectory: tmpRoot)
        try storage.ensureDirectoriesExist()

        let fixedDate = Date(timeIntervalSince1970: 1_766_492_400)
        let url1 = storage.nextCaptureFileURL(at: fixedDate)
        #expect(url1.pathExtension == "png")
        try storage.savePNG(Data([1, 2, 3]), to: url1)

        let url2 = storage.nextCaptureFileURL(at: fixedDate)
        #expect(url2 != url1)
        #expect(url2.lastPathComponent.contains("_2.png"))

        let entry = CaptureHistoryEntry(
            imagePath: url1.path,
            appName: "Xcode",
            windowTitle: "ContentView.swift",
            annotationCount: 2,
            markdownPrompt: "## UI 批注修改指令",
            logicalWidth: 800,
            logicalHeight: 600,
            scaleFactor: 2.0
        )
        try storage.appendHistory(entry, maxCount: 5)
        let loaded = storage.loadHistory()
        #expect(loaded.count == 1)
        #expect(loaded[0].appName == "Xcode")
        #expect(loaded[0].annotationCount == 2)
    }

    @Test func cleanupByAgeProtectsNonPinpointFiles() throws {
        let tmpRoot = FileManager.default.temporaryDirectory
            .appendingPathComponent("PinpointCleanupAge-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tmpRoot) }

        let capturesDir = tmpRoot.appendingPathComponent("captures", isDirectory: true)
        let storage = CaptureStorage(capturesDirectory: capturesDir, baseDirectory: tmpRoot)
        try storage.ensureDirectoriesExist()

        let now = Date()
        let oldDate = now.addingTimeInterval(-10 * 86_400)
        let recentDate = now.addingTimeInterval(-2 * 86_400)

        let oldFile = capturesDir.appendingPathComponent("2026-12-01_100000.png")
        let recentFile = capturesDir.appendingPathComponent("2026-12-21_100000.png")
        let personalFile = capturesDir.appendingPathComponent("personal_photo.png")

        let payload = Data(repeating: 7, count: 1024)
        try storage.savePNG(payload, to: oldFile)
        try storage.savePNG(payload, to: recentFile)
        try storage.savePNG(payload, to: personalFile)

        let fm = FileManager.default
        try fm.setAttributes([.modificationDate: oldDate], ofItemAtPath: oldFile.path)
        try fm.setAttributes([.modificationDate: recentDate], ofItemAtPath: recentFile.path)
        try fm.setAttributes([.modificationDate: oldDate], ofItemAtPath: personalFile.path)

        let result = storage.cleanupOldCaptures(policy: .days7, now: now)
        #expect(result.removedFiles == 1)
        #expect(result.freedBytes >= 1024)
        #expect(!fm.fileExists(atPath: oldFile.path))
        #expect(fm.fileExists(atPath: recentFile.path))
        #expect(fm.fileExists(atPath: personalFile.path))
    }

    @Test func cleanupByCountPrunesHistoryEntries() throws {
        let tmpRoot = FileManager.default.temporaryDirectory
            .appendingPathComponent("PinpointCleanupCount-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tmpRoot) }

        let capturesDir = tmpRoot.appendingPathComponent("captures", isDirectory: true)
        let storage = CaptureStorage(capturesDirectory: capturesDir, baseDirectory: tmpRoot)
        try storage.ensureDirectoriesExist()

        let fm = FileManager.default
        let now = Date()

        // Create 35 Pinpoint captures with staggered modification dates (keepLatest30 should remove oldest 5).
        for idx in 0..<35 {
            let fileURL = capturesDir.appendingPathComponent(String(format: "2026-12-20_10%02d00.png", idx))
            try storage.savePNG(Data(repeating: 1, count: 256), to: fileURL)
            let mdate = now.addingTimeInterval(TimeInterval(-((35 - idx) * 60)))
            try fm.setAttributes([.modificationDate: mdate], ofItemAtPath: fileURL.path)

            let entry = CaptureHistoryEntry(
                imagePath: fileURL.path,
                appName: "TestApp",
                annotationCount: 1,
                markdownPrompt: "item \(idx)",
                logicalWidth: 100,
                logicalHeight: 100,
                scaleFactor: 2.0
            )
            try storage.appendHistory(entry, maxCount: 50)
        }

        let result = storage.cleanupOldCaptures(policy: .keepLatest30, now: now)
        #expect(result.removedFiles == 5)
        let remainingHistory = storage.loadHistory()
        #expect(remainingHistory.count == 30)
        #expect(!fm.fileExists(atPath: capturesDir.appendingPathComponent("2026-12-20_100000.png").path))
        #expect(fm.fileExists(atPath: capturesDir.appendingPathComponent("2026-12-20_103400.png").path))
    }
}
