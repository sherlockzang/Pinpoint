import Foundation
import Synchronization

/// Language the interface and the copied instructions are written in.
public enum DisplayLanguage: Sendable, Equatable {
    case chinese
    case english
}

/// The user's choice in Settings.
public enum AppLanguage: String, Codable, CaseIterable, Sendable {
    case system
    case chinese = "zh-Hans"
    case english = "en"

    /// Each language is listed in its own name, so it can be found from the other one.
    public var displayName: String {
        switch self {
        case .system: return tr("跟随系统", "Same as System")
        case .chinese: return "简体中文"
        case .english: return "English"
        }
    }

    public func resolved(preferredLanguages: [String] = Locale.preferredLanguages) -> DisplayLanguage {
        switch self {
        case .chinese: return .chinese
        case .english: return .english
        case .system: return preferredLanguages.first?.hasPrefix("zh") == true ? .chinese : .english
        }
    }
}

public enum Localization {
    private static let storage = Mutex(DisplayLanguage.chinese)

    /// Scoped override, used by tests.
    @TaskLocal public static var override: DisplayLanguage?

    public static var current: DisplayLanguage {
        override ?? storage.withLock { $0 }
    }

    /// Call at process start, before any text is created, and again when the setting changes.
    public static func use(_ language: DisplayLanguage) {
        storage.withLock { $0 = language }
    }
}

/// Picks the text for the current language. Both versions sit next to each other in the code,
/// so a string cannot be added in one language only.
public func tr(_ chinese: String, _ english: String) -> String {
    Localization.current == .english ? english : chinese
}
