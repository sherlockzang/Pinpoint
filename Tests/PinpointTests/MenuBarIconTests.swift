import Foundation
import Testing
@testable import PinpointCore

@Suite("Menu Bar Icon Tests")
struct MenuBarIconTests {
    @Test func iconIsShownByDefaultAndAfterUpdating() throws {
        #expect(PinpointConfig().showMenuBarIcon)
        let saved = Data(#"{"enableAutoOCR":true,"language":"en"}"#.utf8)
        #expect(try JSONDecoder().decode(PinpointConfig.self, from: saved).showMenuBarIcon)
    }

    @Test func hidingTheIconIsSaved() throws {
        let suite = "com.pinpoint.tests.\(UUID().uuidString)"
        let defaults = try #require(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        PinpointConfigStore(userDefaults: defaults).update { $0.showMenuBarIcon = false }
        #expect(PinpointConfigStore(userDefaults: defaults).load().showMenuBarIcon == false)
    }

    /// With no icon and no working shortcut there would be no way left to capture.
    @Test func hiddenIconComesBackWhileTheShortcutIsTaken() {
        var config = PinpointConfig()
        #expect(config.needsMenuBarIcon(shortcutRegistered: true))
        #expect(config.needsMenuBarIcon(shortcutRegistered: false))
        config.showMenuBarIcon = false
        #expect(!config.needsMenuBarIcon(shortcutRegistered: true))
        #expect(config.needsMenuBarIcon(shortcutRegistered: false))
    }
}
