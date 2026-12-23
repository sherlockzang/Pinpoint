import AppKit
import PinpointCore

/// Short-lived child process delegate (`Pinpoint --settings`).
/// Closing the settings window exits the process immediately, returning all UI memory to macOS.
@MainActor
final class SettingsProcessDelegate: NSObject, NSApplicationDelegate {
    private let configStore = PinpointConfigStore()
    private var windowController: SettingsWindowController?

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)
        ProcessMenuSetup.installMinimalEditMenu()

        let controller = SettingsWindowController(config: configStore.load())
        controller.onUpdateConfig = { [weak self] updater in
            guard let self else { return }
            self.configStore.update(updater)
            DistributedNotificationCenter.default().postNotificationName(
                PinpointIPC.configChangedNotification,
                object: nil,
                userInfo: nil,
                deliverImmediately: true
            )
        }
        controller.onClose = {
            NSApp.terminate(nil)
        }
        windowController = controller

        DistributedNotificationCenter.default().addObserver(
            self,
            selector: #selector(handleFocusSettings),
            name: PinpointIPC.focusSettingsNotification,
            object: nil
        )

        NSApp.activate(ignoringOtherApps: true)
        controller.showWindow(nil)
        controller.window?.makeKeyAndOrderFront(nil)
    }

    func applicationDidBecomeActive(_ notification: Notification) {
        windowController?.refreshSystemStatuses()
    }

    func applicationWillTerminate(_ notification: Notification) {
        DistributedNotificationCenter.default().removeObserver(self)
    }

    @objc private func handleFocusSettings() {
        NSApp.activate(ignoringOtherApps: true)
        windowController?.window?.makeKeyAndOrderFront(nil)
        windowController?.refreshSystemStatuses()
    }
}
