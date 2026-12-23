import Foundation
import ServiceManagement
import PinpointCore

@MainActor
enum LoginItemManager {
    static var isEnabled: Bool {
        SMAppService.mainApp.status == .enabled
    }

    static var needsAttention: Bool {
        SMAppService.mainApp.status == .requiresApproval
    }

    static var statusDescription: String {
        switch SMAppService.mainApp.status {
        case .enabled:
            return tr("已启用开机自启", "Opens at login")
        case .requiresApproval:
            return tr("需要在「系统设置 → 登录项」中手动允许", "Allow it in System Settings → Login Items")
        case .notRegistered, .notFound:
            return tr("未启用", "Off")
        @unknown default:
            return tr("状态未知", "Unknown")
        }
    }

    @discardableResult
    static func setEnabled(_ enabled: Bool) -> Bool {
        do {
            if enabled {
                try SMAppService.mainApp.register()
            } else {
                try SMAppService.mainApp.unregister()
            }
            return true
        } catch {
            return false
        }
    }
}
