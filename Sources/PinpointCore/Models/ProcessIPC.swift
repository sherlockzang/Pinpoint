import Darwin
import Foundation

public enum PinpointIPC {
    public static let suiteName = PinpointConfigStore.suiteName

    public static let reopenNotification = Notification.Name("com.pinpoint.app.reopen")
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

    public static func readLiveMainPID(excluding currentPID: pid_t) -> pid_t? {
        guard let raw = try? String(contentsOf: mainPIDFileURL, encoding: .utf8),
              let pid = pid_t(raw.trimmingCharacters(in: .whitespacesAndNewlines)),
              pid > 0,
              pid != currentPID else {
            return nil
        }
        // Check if process exists and is reachable.
        if kill(pid, 0) == 0 || errno == EPERM {
            return pid
        }
        return nil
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
