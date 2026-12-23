import CoreGraphics
import Foundation

public struct HotKeyShortcut: Codable, Equatable, Sendable {
    public var keyCode: UInt32
    public var carbonModifiers: UInt32

    public static let cmdMask: UInt32 = 0x0100     // cmdKey
    public static let shiftMask: UInt32 = 0x0200   // shiftKey
    public static let optionMask: UInt32 = 0x0800  // optionKey
    public static let controlMask: UInt32 = 0x1000 // controlKey

    /// Default global shortcut: ⌥ + A
    public static let defaultCapture = HotKeyShortcut(keyCode: 0x00, carbonModifiers: optionMask)

    public init(keyCode: UInt32, carbonModifiers: UInt32) {
        self.keyCode = keyCode
        self.carbonModifiers = carbonModifiers & (Self.cmdMask | Self.shiftMask | Self.optionMask | Self.controlMask)
    }

    public var hasCommand: Bool { (carbonModifiers & Self.cmdMask) != 0 }
    public var hasShift: Bool { (carbonModifiers & Self.shiftMask) != 0 }
    public var hasOption: Bool { (carbonModifiers & Self.optionMask) != 0 }
    public var hasControl: Bool { (carbonModifiers & Self.controlMask) != 0 }

    public var isValid: Bool {
        carbonModifiers != 0 && Self.keyCodeToDisplay[keyCode] != nil
    }

    public var displayString: String {
        var result = ""
        if hasControl { result += "⌃" }
        if hasOption { result += "⌥" }
        if hasShift { result += "⇧" }
        if hasCommand { result += "⌘" }
        result += Self.keyCodeToDisplay[keyCode] ?? "Key\(keyCode)"
        return result
    }

    public var menuKeyEquivalent: String {
        switch keyCode {
        case 0x31: return " "
        default:
            guard let label = Self.keyCodeToDisplay[keyCode], label.count == 1 else {
                return ""
            }
            return label.lowercased()
        }
    }

    public var keyDisplayName: String {
        Self.keyCodeToDisplay[keyCode] ?? "Key\(keyCode)"
    }

    public static let keyCodeToDisplay: [UInt32: String] = [
        0x00: "A", 0x01: "S", 0x02: "D", 0x03: "F", 0x04: "H",
        0x05: "G", 0x06: "Z", 0x07: "X", 0x08: "C", 0x09: "V",
        0x0B: "B", 0x0C: "Q", 0x0D: "W", 0x0E: "E", 0x0F: "R",
        0x10: "Y", 0x11: "T", 0x12: "1", 0x13: "2", 0x14: "3",
        0x15: "4", 0x16: "6", 0x17: "5", 0x18: "=", 0x19: "9",
        0x1A: "7", 0x1B: "-", 0x1C: "8", 0x1D: "0", 0x1E: "]",
        0x1F: "O", 0x20: "U", 0x21: "[", 0x22: "I", 0x23: "P",
        0x25: "L", 0x26: "J", 0x27: "'", 0x28: "K", 0x29: ";",
        0x2A: "\\", 0x2B: ",", 0x2C: "/", 0x2D: "N", 0x2E: "M",
        0x2F: ".", 0x31: "Space", 0x32: "`",
        0x7A: "F1", 0x78: "F2", 0x63: "F3", 0x76: "F4",
        0x60: "F5", 0x61: "F6", 0x62: "F7", 0x64: "F8",
        0x65: "F9", 0x6D: "F10", 0x67: "F11", 0x6F: "F12"
    ]
}

public enum BadgeColorTheme: String, Codable, CaseIterable, Sendable {
    case vermilion
    case orange
    case blue
    case purple

    public var displayName: String {
        switch self {
        case .vermilion: return tr("朱红（高对比）", "Vermilion (high contrast)")
        case .orange: return tr("活力橙", "Orange")
        case .blue: return tr("系统蓝", "Blue")
        case .purple: return tr("优雅紫", "Purple")
        }
    }

    public var hex: String {
        switch self {
        case .vermilion: return "#FF3B30"
        case .orange: return "#FF6B00"
        case .blue: return "#007AFF"
        case .purple: return "#AF52DE"
        }
    }

    public var rgb: (r: CGFloat, g: CGFloat, b: CGFloat) {
        switch self {
        case .vermilion: return (1.0, 59.0 / 255.0, 48.0 / 255.0)
        case .orange: return (1.0, 107.0 / 255.0, 0.0)
        case .blue: return (0.0, 122.0 / 255.0, 1.0)
        case .purple: return (175.0 / 255.0, 82.0 / 255.0, 222.0 / 255.0)
        }
    }
}

public enum AutoCleanupPolicy: String, Codable, CaseIterable, Sendable {
    case never
    case days3
    case days7
    case days30
    case keepLatest30
    case keepLatest100

    public var displayName: String {
        switch self {
        case .never: return tr("不自动清理", "Keep forever")
        case .days3: return tr("清理 3 天前的截图", "Delete after 3 days")
        case .days7: return tr("清理 7 天前的截图（推荐）", "Delete after 7 days (recommended)")
        case .days30: return tr("清理 30 天前的截图", "Delete after 30 days")
        case .keepLatest30: return tr("仅保留最近 30 张", "Keep the latest 30")
        case .keepLatest100: return tr("仅保留最近 100 张", "Keep the latest 100")
        }
    }

    public var maxAgeSeconds: TimeInterval? {
        switch self {
        case .days3: return 3 * 86_400
        case .days7: return 7 * 86_400
        case .days30: return 30 * 86_400
        case .never, .keepLatest30, .keepLatest100: return nil
        }
    }

    public var maxFileCount: Int? {
        switch self {
        case .keepLatest30: return 30
        case .keepLatest100: return 100
        case .never, .days3, .days7, .days30: return nil
        }
    }
}

public struct PinpointConfig: Codable, Equatable, Sendable {
    public var captureShortcut: HotKeyShortcut
    public var capturesDirectoryPath: String
    public var enableAutoOCR: Bool
    public var badgeTheme: BadgeColorTheme
    public var closeAfterCopyForAI: Bool
    public var maxRecentHistoryCount: Int
    public var autoCleanupPolicy: AutoCleanupPolicy
    public var language: AppLanguage
    public var showMenuBarIcon: Bool

    public static var defaultCapturesDirectoryURL: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent(".pinpoint", isDirectory: true)
            .appendingPathComponent("captures", isDirectory: true)
    }

    public static var defaultCapturesDirectoryPath: String {
        defaultCapturesDirectoryURL.path
    }

    public init(
        captureShortcut: HotKeyShortcut = .defaultCapture,
        capturesDirectoryPath: String = PinpointConfig.defaultCapturesDirectoryPath,
        enableAutoOCR: Bool = true,
        badgeTheme: BadgeColorTheme = .vermilion,
        closeAfterCopyForAI: Bool = true,
        maxRecentHistoryCount: Int = 20,
        autoCleanupPolicy: AutoCleanupPolicy = .days7,
        language: AppLanguage = .system,
        showMenuBarIcon: Bool = true
    ) {
        self.captureShortcut = captureShortcut
        self.capturesDirectoryPath = capturesDirectoryPath
        self.enableAutoOCR = enableAutoOCR
        self.badgeTheme = badgeTheme
        self.closeAfterCopyForAI = closeAfterCopyForAI
        self.maxRecentHistoryCount = max(1, min(100, maxRecentHistoryCount))
        self.autoCleanupPolicy = autoCleanupPolicy
        self.language = language
        self.showMenuBarIcon = showMenuBarIcon
    }

    private enum CodingKeys: String, CodingKey {
        case captureShortcut
        case capturesDirectoryPath
        case enableAutoOCR
        case badgeTheme
        case closeAfterCopyForAI
        case maxRecentHistoryCount
        case autoCleanupPolicy
        case language
        case showMenuBarIcon
    }

    public init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        self.captureShortcut = try container.decodeIfPresent(HotKeyShortcut.self, forKey: .captureShortcut) ?? .defaultCapture
        self.capturesDirectoryPath = try container.decodeIfPresent(String.self, forKey: .capturesDirectoryPath) ?? Self.defaultCapturesDirectoryPath
        self.enableAutoOCR = try container.decodeIfPresent(Bool.self, forKey: .enableAutoOCR) ?? true
        self.badgeTheme = try container.decodeIfPresent(BadgeColorTheme.self, forKey: .badgeTheme) ?? .vermilion
        self.closeAfterCopyForAI = try container.decodeIfPresent(Bool.self, forKey: .closeAfterCopyForAI) ?? true
        let rawMax = try container.decodeIfPresent(Int.self, forKey: .maxRecentHistoryCount) ?? 20
        self.maxRecentHistoryCount = max(1, min(100, rawMax))
        self.autoCleanupPolicy = try container.decodeIfPresent(AutoCleanupPolicy.self, forKey: .autoCleanupPolicy) ?? .days7
        // Settings saved before 1.0 come from a Chinese-only version.
        self.language = try container.decodeIfPresent(AppLanguage.self, forKey: .language) ?? .chinese
        self.showMenuBarIcon = try container.decodeIfPresent(Bool.self, forKey: .showMenuBarIcon) ?? true
    }

    /// A hidden icon comes back while another app owns the shortcut. Otherwise there would be no way left to capture.
    public func needsMenuBarIcon(shortcutRegistered: Bool) -> Bool {
        showMenuBarIcon || !shortcutRegistered
    }

    public var capturesDirectoryURL: URL {
        let expanded = (capturesDirectoryPath as NSString).expandingTildeInPath
        return URL(fileURLWithPath: expanded, isDirectory: true)
    }
}

public final class PinpointConfigStore: @unchecked Sendable {
    public static let suiteName = "com.pinpoint.app"
    private static let configKey = "pinpoint.config.v1"

    private let defaults: UserDefaults
    private let encoder = JSONEncoder()
    private let decoder = JSONDecoder()

    public init(userDefaults: UserDefaults? = nil) {
        if let userDefaults {
            self.defaults = userDefaults
        } else if Bundle.main.bundleIdentifier == Self.suiteName {
            self.defaults = .standard
        } else {
            self.defaults = UserDefaults(suiteName: Self.suiteName) ?? .standard
        }
    }

    public func load() -> PinpointConfig {
        guard let data = defaults.data(forKey: Self.configKey),
              let config = try? decoder.decode(PinpointConfig.self, from: data) else {
            return PinpointConfig()
        }
        return config
    }

    public func save(_ config: PinpointConfig) {
        guard let data = try? encoder.encode(config) else { return }
        defaults.set(data, forKey: Self.configKey)
    }

    /// Versions before 1.0 only existed in Chinese. Someone updating with untouched settings has no saved
    /// language, so without this their interface would switch to the system language.
    /// The answer is saved on the first launch: later on, a new user has captures too.
    public func keepChineseWhenUpdating(hasEarlierCaptures: @autoclosure () -> Bool) {
        guard defaults.data(forKey: Self.configKey) == nil else { return }
        let language: AppLanguage = hasEarlierCaptures() ? .chinese : .system
        update { $0.language = language }
    }

    /// Applies the saved language to this process.
    public func applyLanguage() {
        Localization.use(load().language.resolved())
    }

    @discardableResult
    public func update(_ transform: (inout PinpointConfig) -> Void) -> PinpointConfig {
        var config = load()
        transform(&config)
        save(config)
        return config
    }
}
