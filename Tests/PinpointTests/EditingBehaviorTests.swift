import CoreGraphics
import Foundation
import Testing
@testable import PinpointCore

@Suite("Editing Behavior Tests")
struct EditingBehaviorTests {
    private let canvas = CGSize(width: 400, height: 300)

    @Test func undoKeepsCommentsTypedAfterTheSnapshot() {
        let first = AnnotationItem(kind: .pin, point: CGPoint(x: 10, y: 10), comment: "")
        let second = AnnotationItem(kind: .pin, point: CGPoint(x: 50, y: 50), comment: "")
        let beforeSecond = AnnotationSnapshot(annotations: [first], redactions: [])

        var live = [first, second]
        live[0].comment = "撤销前输入的意见"

        let restored = beforeSecond.keepingComments(from: live)
        #expect(restored.annotations.count == 1)
        #expect(restored.annotations[0].comment == "撤销前输入的意见")
    }

    @Test func undoRestoresCommentOfDeletedAnnotation() {
        let deleted = AnnotationItem(kind: .pin, point: .zero, comment: "删除前的意见")
        let snapshot = AnnotationSnapshot(annotations: [deleted], redactions: [])
        #expect(snapshot.keepingComments(from: []).annotations[0].comment == "删除前的意见")
    }

    @Test func movingStaysInsideCanvasWithoutDistortingArrows() {
        let arrow = AnnotationItem(kind: .arrow, point: CGPoint(x: 380, y: 100), tailPoint: CGPoint(x: 300, y: 150))
        let moved = arrow.moved(by: CGVector(dx: 100, dy: 0), within: canvas)
        #expect(moved.point == CGPoint(x: 400, y: 100))
        #expect(moved.tailPoint == CGPoint(x: 320, y: 150))

        let box = AnnotationItem(kind: .box, point: CGPoint(x: 20, y: 20), size: CGSize(width: 100, height: 60))
        let movedBox = box.moved(by: CGVector(dx: -500, dy: 500), within: canvas)
        #expect(movedBox.rect == CGRect(x: 0, y: 240, width: 100, height: 60))

        let pin = AnnotationItem(kind: .pin, point: CGPoint(x: 5, y: 5))
        #expect(pin.moved(by: CGVector(dx: -10, dy: 1), within: canvas).point == CGPoint(x: 0, y: 6))
    }

    @Test func resizingBoxKeepsOppositeCornerAndMinimumSize() {
        let box = AnnotationItem(kind: .box, point: CGPoint(x: 100, y: 100), size: CGSize(width: 80, height: 40))
        let grown = box.resized(corner: .bottomRight, to: CGPoint(x: 250, y: 200), within: canvas)
        #expect(grown.rect == CGRect(x: 100, y: 100, width: 150, height: 100))

        let flipped = box.resized(corner: .topLeft, to: CGPoint(x: 200, y: 180), within: canvas)
        #expect(flipped.rect == CGRect(x: 180, y: 140, width: 20, height: 40))

        let tiny = box.resized(corner: .bottomRight, to: CGPoint(x: 101, y: 101), within: canvas)
        #expect(tiny.rect.width >= AnnotationItem.minimumBoxSide)
        #expect(tiny.rect.height >= AnnotationItem.minimumBoxSide)
        #expect(tiny.rect.origin == CGPoint(x: 100, y: 100))
    }

    @Test func viewportFitsZoomsAroundAnchorAndClampsPan() {
        let bounds = CGRect(x: 0, y: 0, width: 828, height: 628)
        var viewport = CanvasViewport(logicalSize: CGSize(width: 1600, height: 1200))
        let fit = viewport.imageRect(in: bounds)
        #expect(abs(fit.width - 800) < 0.001 && abs(fit.height - 600) < 0.001)
        #expect(abs(fit.midX - bounds.midX) < 0.001)

        let anchor = CGPoint(x: 300, y: 200)
        let before = CGPoint(x: (anchor.x - fit.minX) / fit.width, y: (anchor.y - fit.minY) / fit.height)
        viewport.zoom(by: 2, around: anchor, in: bounds)
        let zoomed = viewport.imageRect(in: bounds)
        #expect(viewport.isZoomed)
        #expect(abs(zoomed.width - 1600) < 0.001)
        #expect(abs((anchor.x - zoomed.minX) / zoomed.width - before.x) < 0.001)
        #expect(abs((anchor.y - zoomed.minY) / zoomed.height - before.y) < 0.001)

        viewport.pan(by: CGVector(dx: 99_999, dy: -99_999), in: bounds)
        let panned = viewport.imageRect(in: bounds)
        #expect(panned.minX <= bounds.midX && panned.maxY >= bounds.midY)

        viewport.zoom(by: 0.0001, around: anchor, in: bounds)
        #expect(!viewport.isZoomed)
        #expect(viewport.imageRect(in: bounds) == fit)
    }
}

@Suite("Privacy & Capture Tests")
struct PrivacyAndCaptureTests {
    private let secret = OCRTextBlock(text: "token-demo-secret", boundingBox: CGRect(x: 100, y: 50, width: 200, height: 20), confidence: 0.99)
    private let label = OCRTextBlock(text: "API 密钥", boundingBox: CGRect(x: 100, y: 20, width: 80, height: 20), confidence: 0.99)

    @Test func redactedTextNeverReachesMarkdown() {
        let redaction = RedactionRegion(rect: CGRect(x: 160, y: 48, width: 150, height: 24))
        var box = AnnotationItem(kind: .box, point: CGPoint(x: 90, y: 10), size: CGSize(width: 240, height: 80))
        box.ocrText = "API 密钥 · token-demo-secret"

        let refreshed = OCRMatcher.refreshText(in: [box], blocks: [secret, label], redactions: [redaction])
        #expect(refreshed[0].ocrText == "API 密钥")

        let doc = AnnotationDocument(
            imagePath: "/tmp/a.png",
            geometry: CaptureGeometry(logicalSize: CGSize(width: 400, height: 200), pixelSize: CGSize(width: 800, height: 400), scaleFactor: 2),
            annotations: refreshed,
            redactions: [redaction]
        )
        #expect(!MarkdownPromptGenerator.generate(for: doc).contains("token-demo-secret"))
    }

    @Test func redactionWithoutOCRBlocksDropsOverlappingText() {
        let redaction = RedactionRegion(rect: CGRect(x: 100, y: 50, width: 200, height: 20))
        let pinOnSecret = AnnotationItem(kind: .pin, point: CGPoint(x: 150, y: 60), ocrText: "token-demo-secret")
        let pinElsewhere = AnnotationItem(kind: .pin, point: CGPoint(x: 350, y: 180), ocrText: "保存")
        let refreshed = OCRMatcher.refreshText(in: [pinOnSecret, pinElsewhere], blocks: nil, redactions: [redaction])
        #expect(refreshed[0].ocrText == nil)
        #expect(refreshed[1].ocrText == "保存")
    }

    @Test func picksFrontmostSelectableWindow() {
        let windows = [
            WindowInfoSnapshot(windowID: 1, ownerPID: 1, ownerName: "Window Server", bounds: CGRect(x: 0, y: 0, width: 1920, height: 30), layer: 24),
            WindowInfoSnapshot(windowID: 2, ownerPID: 2, ownerName: "Dock", bounds: CGRect(x: 0, y: 0, width: 1920, height: 1080), layer: 20),
            WindowInfoSnapshot(windowID: 3, ownerPID: 3, ownerName: "Panel", bounds: CGRect(x: 200, y: 200, width: 200, height: 200), layer: 3),
            WindowInfoSnapshot(windowID: 4, ownerPID: 4, ownerName: "Tiny", bounds: CGRect(x: 600, y: 600, width: 12, height: 12), layer: 0),
            WindowInfoSnapshot(windowID: 5, ownerPID: 5, ownerName: "Safari", bounds: CGRect(x: 100, y: 100, width: 900, height: 700), layer: 0)
        ]
        #expect(WindowContextInspector.selectableWindow(at: CGPoint(x: 250, y: 250), in: windows)?.windowID == 3)
        #expect(WindowContextInspector.selectableWindow(at: CGPoint(x: 605, y: 605), in: windows)?.windowID == 5)
        #expect(WindowContextInspector.selectableWindow(at: CGPoint(x: 1500, y: 900), in: windows) == nil)
    }

    @Test func stalePIDOfAnotherProgramDoesNotBlockLaunch() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("PinpointPID-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        let file = dir.appendingPathComponent("main.pid")
        let ownName = try #require(PinpointIPC.executableName(of: getpid()))

        // PID 1 (launchd) is alive but is not Pinpoint: a leftover file must not count as a running copy.
        try "1".write(to: file, atomically: true, encoding: .utf8)
        #expect(PinpointIPC.readLiveMainPID(excluding: getpid(), executableName: "Pinpoint", fileURL: file) == nil)

        try "\(getpid())".write(to: file, atomically: true, encoding: .utf8)
        #expect(PinpointIPC.readLiveMainPID(excluding: 0, executableName: ownName, fileURL: file) == getpid())
    }

    @Test func exporterWritesImageRawSessionAndHistoryPrivately() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent("PinpointExport-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: root) }
        let storage = CaptureStorage(capturesDirectory: root.appendingPathComponent("captures", isDirectory: true), baseDirectory: root)

        let info = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        let ctx = try #require(CGContext(data: nil, width: 80, height: 60, bitsPerComponent: 8, bytesPerRow: 0, space: ColorSampler.sRGBColorSpace, bitmapInfo: info))
        ctx.setFillColor(CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 1))
        ctx.fill(CGRect(x: 0, y: 0, width: 80, height: 60))
        let image = try #require(ctx.makeImage())

        let url = storage.nextCaptureFileURL()
        let doc = AnnotationDocument(
            imagePath: url.path,
            geometry: CaptureGeometry(logicalSize: CGSize(width: 40, height: 30), pixelSize: CGSize(width: 80, height: 60), scaleFactor: 2),
            annotations: [AnnotationItem(kind: .pin, point: CGPoint(x: 20, y: 15), comment: "测试")]
        )
        let result = try CaptureExporter(storage: storage, maxHistoryCount: 20, cleanupPolicy: .never)
            .export(baseImage: image, document: doc, to: url, rawPNG: nil)

        let fm = FileManager.default
        #expect(fm.fileExists(atPath: url.path))
        let rawPath = try #require(result.document.rawImagePath)
        #expect(fm.fileExists(atPath: rawPath))
        #expect(storage.loadDocumentState(id: doc.id)?.annotations.first?.comment == "测试")
        #expect(storage.loadHistory().first?.id == doc.id)

        // The raw screenshot is unredacted, so other accounts on this Mac must not be able to read it.
        let perms = try #require(fm.attributesOfItem(atPath: storage.sessionsDirectory.path)[.posixPermissions] as? NSNumber)
        #expect(perms.intValue & 0o077 == 0)
    }

    @Test func arrowStartsAtItsBadgeEvenNearTheEdge() throws {
        let info = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        let ctx = try #require(CGContext(data: nil, width: 400, height: 400, bitsPerComponent: 8, bytesPerRow: 0, space: ColorSampler.sRGBColorSpace, bitmapInfo: info))
        ctx.setFillColor(CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 1))
        ctx.fill(CGRect(x: 0, y: 0, width: 400, height: 400))
        let image = try #require(ctx.makeImage())
        // Tail on the very bottom edge: the badge is pushed inwards, and the shaft must follow it.
        let out = try #require(AnnotationRenderer.render(
            baseImage: image,
            geometry: CaptureGeometry(logicalSize: CGSize(width: 200, height: 200), pixelSize: CGSize(width: 400, height: 400), scaleFactor: 2),
            annotations: [AnnotationItem(kind: .arrow, point: CGPoint(x: 180, y: 100), tailPoint: CGPoint(x: 20, y: 200))],
            redactions: [],
            badgeTheme: .vermilion
        ))
        // Badge centre is (20, 186) pt, so the shaft midpoint is (100, 143) pt = (200, 286) px.
        let mid = try #require(ColorSampler.sampleSRGB(from: out, atPixelX: 200, pixelY: 286))
        #expect(mid.red > 240 && mid.green < 90)
    }
}
