import CoreGraphics
import Foundation
import Testing
@testable import PinpointCore

@Suite("OCRMatcher, UndoRedo, Config & WindowContext Tests")
struct OCRMatcherAndConfigTests {
    @Test func ocrNearestAndBoxMatching() {
        let blocks = [
            OCRTextBlock(text: "Save Preset", boundingBox: CGRect(x: 100, y: 50, width: 90, height: 22), confidence: 0.99),
            OCRTextBlock(text: "Cancel", boundingBox: CGRect(x: 220, y: 50, width: 60, height: 22), confidence: 0.95),
            OCRTextBlock(text: "Footer Note", boundingBox: CGRect(x: 100, y: 300, width: 100, height: 20), confidence: 0.90)
        ]

        #expect(OCRMatcher.nearestText(at: CGPoint(x: 140, y: 60), in: blocks) == "Save Preset")
        #expect(OCRMatcher.nearestText(at: CGPoint(x: 215, y: 60), in: blocks) == "Cancel")
        #expect(OCRMatcher.nearestText(at: CGPoint(x: 500, y: 500), in: blocks, maxDistance: 50) == nil)

        let boxText = OCRMatcher.textInBox(CGRect(x: 90, y: 40, width: 200, height: 40), in: blocks)
        #expect(boxText == "Save Preset · Cancel")
    }

    @Test func undoRedoStackBehavior() {
        var stack = UndoRedoStack<Int>(capacity: 3)
        var value = 0

        stack.recordBeforeMutation(value)
        value = 1
        stack.recordBeforeMutation(value)
        value = 2
        stack.recordBeforeMutation(value)
        value = 3

        #expect(stack.canUndo)
        #expect(!stack.canRedo)

        value = stack.undo(currentState: value)!
        #expect(value == 2)
        value = stack.undo(currentState: value)!
        #expect(value == 1)
        #expect(stack.canRedo)

        // New mutation clears redo history.
        stack.recordBeforeMutation(value)
        value = 99
        #expect(!stack.canRedo)
    }

    @Test func hotKeyShortcutAndConfigStoreRoundTrip() {
        let def = HotKeyShortcut.defaultCapture
        #expect(def.displayString == "⌥A")
        #expect(def.menuKeyEquivalent == "a")
        #expect(def.isValid)

        let suiteName = "com.pinpoint.tests.\(UUID().uuidString)"
        let defaults = UserDefaults(suiteName: suiteName)!
        defer { defaults.removePersistentDomain(forName: suiteName) }

        let store = PinpointConfigStore(userDefaults: defaults)
        var cfg = store.load()
        #expect(cfg.captureShortcut == .defaultCapture)

        cfg.captureShortcut = HotKeyShortcut(keyCode: 0x15, carbonModifiers: HotKeyShortcut.cmdMask | HotKeyShortcut.shiftMask)
        #expect(cfg.captureShortcut.displayString == "⇧⌘4")
        cfg.badgeTheme = .blue
        cfg.enableAutoOCR = false
        store.save(cfg)

        let reloaded = store.load()
        #expect(reloaded.captureShortcut.displayString == "⇧⌘4")
        #expect(reloaded.badgeTheme == .blue)
        #expect(reloaded.enableAutoOCR == false)
    }

    @Test func legacyConfigWithoutCleanupPolicyDefaultsToDays7() throws {
        let legacyJSON = """
        {
          "captureShortcut": { "keyCode": 0, "carbonModifiers": 2048 },
          "capturesDirectoryPath": "/tmp/pinpoint-legacy",
          "enableAutoOCR": false,
          "badgeTheme": "blue",
          "closeAfterCopyForAI": false,
          "maxRecentHistoryCount": 15
        }
        """.data(using: .utf8)!

        let decoded = try JSONDecoder().decode(PinpointConfig.self, from: legacyJSON)
        #expect(decoded.capturesDirectoryPath == "/tmp/pinpoint-legacy")
        #expect(decoded.badgeTheme == .blue)
        #expect(decoded.enableAutoOCR == false)
        #expect(decoded.closeAfterCopyForAI == false)
        #expect(decoded.maxRecentHistoryCount == 15)
        #expect(decoded.autoCleanupPolicy == .days7)
    }

    @Test func detectsFrontMostSourceWindow() {
        let windows = [
            WindowInfoSnapshot(windowID: 1, ownerPID: 10, ownerName: "Dock", windowTitle: nil, bounds: CGRect(x: 0, y: 1000, width: 1920, height: 80), layer: 20),
            WindowInfoSnapshot(windowID: 2, ownerPID: 20, ownerName: "Antigravity", windowTitle: "Pinpoint", bounds: CGRect(x: 100, y: 100, width: 900, height: 700), layer: 0),
            WindowInfoSnapshot(windowID: 3, ownerPID: 30, ownerName: "Safari", windowTitle: "Docs", bounds: CGRect(x: 0, y: 0, width: 1920, height: 1080), layer: 0)
        ]

        let ctx = WindowContextInspector.detectSourceWindow(
            forSelectionQuartzRect: CGRect(x: 200, y: 200, width: 300, height: 200),
            displayID: 1,
            scaleFactor: 2.0,
            windows: windows,
            bundleIdentifierResolver: { pid in pid == 20 ? "com.google.antigravity" : nil }
        )

        #expect(ctx?.appName == "Antigravity")
        #expect(ctx?.windowTitle == "Pinpoint")
        #expect(ctx?.bundleIdentifier == "com.google.antigravity")
        #expect(ctx?.scaleFactor == 2.0)
    }
}
