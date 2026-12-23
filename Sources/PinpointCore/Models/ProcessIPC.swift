import Darwin
import Foundation

public enum PinpointIPC {
    public static let suiteName = PinpointConfigStore.suiteName

    public static let reopenNotification = Notification.Name("com.pinpoint.app.reopen")
    public static let quitNotification = Notification.Name("com.pinpoint.app.quit")
    public static let configChangedNotification = Notification.Name("com.pinpoint.app.configChanged")
    public static let historyUpdatedNotification = Notification.Name("com.pinpoint.app.historyUpdated")
    public static let focusSettingsNotification = Notification.Name("com.pinpoint.app.focusSettings")
    public static let focusCaptureNotification = Notification.Name("com.pinpoint.app.focusCapture")

    public static var appSupportDirectory: URL {
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support", isDirectory: true)
        return base.appendingPathComponent("Pinpoint", isDirectory: true)
    }

    public static var mainPIDFileURL: URL {
        appSupportDirectory.appendingPathComponent("main.pid")
    }

    public static func writeMainPID(_ pid: pid_t) {
        let fm = FileManager.default
        try? fm.createDirectory(at: appSupportDirectory, withIntermediateDirectories: true)
        try? "\(pid)".write(to: mainPIDFileURL, atomically: true, encoding: .utf8)
    }

    /// File name of the program running as `pid`, or `nil` if there is no such process.
    public static func executableName(of pid: pid_t) -> String? {
        var buffer = [CChar](repeating: 0, count: 4 * Int(MAXPATHLEN))
        let length = proc_pidpath(pid, &buffer, UInt32(buffer.count))
        guard length > 0 else { return nil }
        let path = String(decoding: buffer.prefix(Int(length)).map { UInt8(bitPattern: $0) }, as: UTF8.self)
        return URL(fileURLWithPath: path).lastPathComponent
    }

    /// PID of the resident copy, if one is really running. The PID file survives a crash or a forced restart,
    /// and macOS reuses PIDs, so the process must also be Pinpoint. Otherwise the app would refuse to launch.
    public static func readLiveMainPID(
        excluding currentPID: pid_t,
        executableName expectedName: String = "Pinpoint",
        fileURL: URL = mainPIDFileURL
    ) -> pid_t? {
        guard let raw = try? String(contentsOf: fileURL, encoding: .utf8),
              let pid = pid_t(raw.trimmingCharacters(in: .whitespacesAndNewlines)),
              pid > 0,
              pid != currentPID else {
            return nil
        }
        return executableName(of: pid) == expectedName ? pid : nil
    }

    public static func removeMainPIDIfMatches(_ pid: pid_t) {
        guard let raw = try? String(contentsOf: mainPIDFileURL, encoding: .utf8),
              let stored = pid_t(raw.trimmingCharacters(in: .whitespacesAndNewlines)),
              stored == pid else {
            return
        }
        try? FileManager.default.removeItem(at: mainPIDFileURL)
    }
}
