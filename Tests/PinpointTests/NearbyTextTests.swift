import CoreGraphics
import Foundation
import Testing
@testable import PinpointCore

@Suite("Nearby Text Tests")
struct NearbyTextTests {
    /// Lays words out left to right, 10 pt per character, on a 20 pt high line. `nil` adds a wide gap.
    private func line(_ words: [String?], y: CGFloat) -> OCRTextBlock {
        var x: CGFloat = 0
        var text = ""
        var segments: [OCRTextSegment] = []
        for word in words {
            guard let word else {
                text += " "
                x += 30
                continue
            }
            let width = CGFloat(word.count) * 10
            segments.append(OCRTextSegment(text: word, boundingBox: CGRect(x: x, y: y, width: width, height: 20)))
            text += word
            x += width
        }
        return OCRTextBlock(text: text, boundingBox: CGRect(x: 0, y: y, width: x, height: 20), confidence: 1, segments: segments)
    }

    private var paragraph: [OCRTextBlock] {
        [
            line(["菜单栏", "进程", "运行", "正常", "，", "占用", "约", "15", "MB", "内存", "。"], y: 0),
            line(["同", "一个", "构建", "，", "你", "的", "设置", "和", "截图", "记录", "没有", "动", "。", "签名", "没", "变"], y: 30)
        ]
    }

    @Test func boxTakesOnlyTheWordsInsideIt() {
        // Covers x 90–180 of both lines: the left half and the far right must not leak in.
        let text = OCRMatcher.textInBox(CGRect(x: 88, y: -4, width: 92, height: 60), in: paragraph)
        #expect(text == "占用约15MB · 设置和截图记录没有动")
    }

    @Test func boxIgnoresLinesItBarelyTouches() {
        let text = OCRMatcher.textInBox(CGRect(x: 0, y: -4, width: 300, height: 38), in: paragraph)
        #expect(text == "菜单栏进程运行正常，占用约15MB内存")
    }

    @Test func pointTakesTheClauseItIsIn() {
        #expect(OCRMatcher.nearestText(at: CGPoint(x: 100, y: 40), in: paragraph) == "你的设置和截图记录没有动")
        #expect(OCRMatcher.nearestText(at: CGPoint(x: 10, y: 40), in: paragraph) == "同一个构建")
    }

    @Test func pointInAVeryLongClauseKeepsNearbyWordsOnly() throws {
        let words = (0..<30).map { "词\($0 % 10)" }
        let text = try #require(OCRMatcher.nearestText(at: CGPoint(x: 305, y: 10), in: [line(words, y: 0)]))
        #expect(text.hasPrefix("…") && text.hasSuffix("…"))
        #expect(text.contains("词5"))
        #expect(text.count <= 24)
    }

    @Test func neighbouringButtonsOnOneLineStaySeparate() {
        let buttons = [line(["保存", "更改", nil, "取消"], y: 0)]
        #expect(OCRMatcher.nearestText(at: CGPoint(x: 80, y: 10), in: buttons) == "取消")
        #expect(OCRMatcher.nearestText(at: CGPoint(x: 15, y: 10), in: buttons) == "保存更改")
    }

    @Test func shortLabelIsKeptWhole() {
        #expect(OCRMatcher.nearestText(at: CGPoint(x: 5, y: 10), in: [line(["Save", " ", "Preset"], y: 0)]) == "Save Preset")
    }
}

@Suite("Language Tests")
struct LanguageTests {
    /// Chinese characters and full-width punctuation. `\p{Han}` also matches "·", which English text uses too.
    private func containsChinese(_ text: String) -> Bool {
        text.unicodeScalars.contains { (0x3000...0x303F).contains($0.value) || (0x3400...0x9FFF).contains($0.value) || (0xFF00...0xFFEF).contains($0.value) }
    }

    @Test func followsTheFirstPreferredLanguage() {
        #expect(AppLanguage.system.resolved(preferredLanguages: ["en-US", "zh-Hans-US"]) == .english)
        #expect(AppLanguage.system.resolved(preferredLanguages: ["zh-Hant-TW", "en-US"]) == .chinese)
        #expect(AppLanguage.system.resolved(preferredLanguages: ["fr-FR"]) == .english)
        #expect(AppLanguage.chinese.resolved(preferredLanguages: ["en-US"]) == .chinese)
        #expect(AppLanguage.english.resolved(preferredLanguages: ["zh-Hans"]) == .english)
    }

    /// Versions before 1.0 were Chinese only, so an update must not switch the interface.
    @Test func updatingFromAChineseOnlyVersionKeepsChinese() throws {
        let suite = "com.pinpoint.tests.\(UUID().uuidString)"
        let defaults = try #require(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let store = PinpointConfigStore(userDefaults: defaults)

        store.keepChineseWhenUpdating(hasEarlierCaptures: true)
        #expect(store.load().language == .chinese)

        // An explicit choice is never overwritten.
        store.update { $0.language = .english }
        store.keepChineseWhenUpdating(hasEarlierCaptures: true)
        #expect(store.load().language == .english)

        let legacy = Data(#"{"enableAutoOCR":true}"#.utf8)
        #expect(try JSONDecoder().decode(PinpointConfig.self, from: legacy).language == .chinese)
    }

    /// A new user's own first capture must not make a later launch look like an update.
    @Test func newInstallKeepsFollowingTheSystemAfterItsFirstCapture() throws {
        let suite = "com.pinpoint.tests.\(UUID().uuidString)"
        let defaults = try #require(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let store = PinpointConfigStore(userDefaults: defaults)

        store.keepChineseWhenUpdating(hasEarlierCaptures: false)
        #expect(store.load().language == .system)
        store.keepChineseWhenUpdating(hasEarlierCaptures: true)
        #expect(store.load().language == .system)
    }

    @Test func markdownIsFullyEnglishInEnglish() {
        let doc = AnnotationDocument(
            imagePath: "/tmp/a.png",
            geometry: CaptureGeometry(logicalSize: CGSize(width: 400, height: 300), pixelSize: CGSize(width: 800, height: 600), scaleFactor: 2),
            sourceContext: SourceWindowContext(appName: "Safari", windowTitle: "Docs", windowLogicalSize: CGSize(width: 900, height: 700), displayID: 1, scaleFactor: 2),
            annotations: [
                AnnotationItem(kind: .pin, point: CGPoint(x: 10, y: 10), srgbColor: SRGBColor(red: 1, green: 2, blue: 3), ocrText: "Save"),
                AnnotationItem(kind: .box, point: CGPoint(x: 10, y: 10), size: CGSize(width: 50, height: 50), comment: "Bigger"),
                AnnotationItem(kind: .arrow, point: CGPoint(x: 90, y: 90), tailPoint: .zero)
            ],
            redactions: [RedactionRegion(rect: CGRect(x: 0, y: 0, width: 20, height: 20))],
            globalNote: "Keep the style"
        )
        let english = Localization.$override.withValue(.english) { MarkdownPromptGenerator.generate(for: doc) }
        #expect(english.contains("[Pin #1]") && english.contains("[Area #2]") && english.contains("Bigger"))
        #expect(english.contains("nearby text `\"Save\"`"))
        #expect(!containsChinese(english))
        #expect(MarkdownPromptGenerator.generate(for: doc).contains("修改清单"))
    }

    @Test func everyChoiceHasANameInBothLanguages() {
        let names: () -> [String] = {
            BadgeColorTheme.allCases.map(\.displayName) + AutoCleanupPolicy.allCases.map(\.displayName) + AnnotationKind.allCases.map(\.displayName)
        }
        let english = Localization.$override.withValue(.english, operation: names)
        let chinese = Localization.$override.withValue(.chinese, operation: names)
        #expect(english.allSatisfy { !containsChinese($0) })
        #expect(zip(english, chinese).allSatisfy { $0 != $1 })
    }
}
