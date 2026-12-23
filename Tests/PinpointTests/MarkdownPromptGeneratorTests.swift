import CoreGraphics
import Foundation
import Testing
@testable import PinpointCore

@Suite("MarkdownPromptGenerator Tests")
struct MarkdownPromptGeneratorTests {
    @Test func generatesStructuredMarkdownWithFullMetadata() {
        let doc = AnnotationDocument(
            imagePath: "/Users/test/.pinpoint/captures/2026-12-23_203000.png",
            geometry: CaptureGeometry(
                logicalSize: CGSize(width: 1000, height: 500),
                pixelSize: CGSize(width: 2000, height: 1000),
                scaleFactor: 2.0
            ),
            sourceContext: SourceWindowContext(
                appName: "Cursor",
                windowTitle: "SettingsView.swift",
                bundleIdentifier: "com.todesktop.230313mzl4w4u92",
                windowLogicalSize: CGSize(width: 1200, height: 800),
                displayID: 1,
                scaleFactor: 2.0
            ),
            annotations: [
                AnnotationItem(
                    kind: .pin,
                    point: CGPoint(x: 250, y: 125),
                    comment: "按钮圆角改为 8px",
                    srgbColor: SRGBColor(red: 59, green: 130, blue: 246),
                    ocrText: "Save Preset"
                ),
                AnnotationItem(
                    kind: .box,
                    point: CGPoint(x: 100, y: 200),
                    size: CGSize(width: 300, height: 100),
                    comment: "卡片间距增大到 16pt",
                    srgbColor: SRGBColor(red: 17, green: 24, blue: 39),
                    ocrText: "General · Shortcuts"
                ),
                AnnotationItem(
                    kind: .arrow,
                    point: CGPoint(x: 800, y: 400),
                    tailPoint: CGPoint(x: 700, y: 350),
                    comment: "图标对齐基线"
                )
            ],
            redactions: [
                RedactionRegion(rect: CGRect(x: 50, y: 50, width: 120, height: 24))
            ],
            globalNote: "保持深色模式风格"
        )

        let md = MarkdownPromptGenerator.generate(for: doc)

        #expect(md.contains("/Users/test/.pinpoint/captures/2026-12-23_203000.png"))
        #expect(md.contains("Cursor"))
        #expect(md.contains("SettingsView.swift"))
        #expect(md.contains("1000×500 pt"))
        #expect(md.contains("2000×1000 px"))
        #expect(md.contains("@2x"))
        #expect(md.contains("1 处敏感区域"))
        #expect(md.contains("保持深色模式风格"))
        #expect(md.contains("[单点 #1]"))
        #expect(md.contains("按钮圆角改为 8px"))
        #expect(md.contains("(250, 125) pt"))
        #expect(md.contains("25.0%, 25.0%"))
        #expect(md.contains("#3B82F6"))
        #expect(md.contains("\"Save Preset\""))
        #expect(md.contains("[区域 #2]"))
        #expect(md.contains("300×100 pt"))
        #expect(md.contains("[箭头 #3]"))
        #expect(md.contains("图标对齐基线"))
    }

    @Test func handlesEmptyAnnotationsAndBatch() {
        let doc1 = AnnotationDocument(
            imagePath: "/tmp/a.png",
            geometry: CaptureGeometry(logicalSize: CGSize(width: 400, height: 300), pixelSize: CGSize(width: 400, height: 300), scaleFactor: 1.0)
        )
        let single = MarkdownPromptGenerator.generate(for: doc1)
        #expect(single.contains("/tmp/a.png"))
        #expect(single.contains("协助审查"))

        let doc2 = AnnotationDocument(
            imagePath: "/tmp/b.png",
            geometry: CaptureGeometry(logicalSize: CGSize(width: 500, height: 400), pixelSize: CGSize(width: 1000, height: 800), scaleFactor: 2.0)
        )
        let batch = MarkdownPromptGenerator.generateBatch(for: [doc1, doc2])
        #expect(batch.contains("共 2 张截图"))
        #expect(batch.contains("/tmp/a.png"))
        #expect(batch.contains("/tmp/b.png"))
    }
}
