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

        showSettingsWindow()

        DistributedNotificationCenter.default().addObserver(
            self,
            selector: #selector(handleFocusSettings),
            name: PinpointIPC.focusSettingsNotification,
            object: nil
        )
    }

    private func showSettingsWindow(topLeft: NSPoint? = nil) {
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
        controller.onLanguageChange = { [weak self] in
            self?.reopenInNewLanguage()
        }
        controller.onQuit = {
            DistributedNotificationCenter.default().postNotificationName(
                PinpointIPC.quitNotification,
                object: nil,
                userInfo: nil,
                deliverImmediately: true
            )
            NSApp.terminate(nil)
        }
        controller.onClose = {
            NSApp.terminate(nil)
        }
        windowController = controller
        if let topLeft { controller.window?.setFrameTopLeftPoint(topLeft) }

        bringWindowToFront()
    }

    /// The annotation panel floats above normal windows, so a normal settings window would open behind it.
    /// Settings floats as well while it is in use, and becomes a normal window once the user turns elsewhere.
    private func bringWindowToFront() {
        guard let window = windowController?.window else { return }
        window.level = .floating
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }

    /// Text is created with its views, so a language change builds the window again in the same place.
    private func reopenInNewLanguage() {
        configStore.applyLanguage()
        ProcessMenuSetup.installMinimalEditMenu()
        let previous = windowController
        previous?.onClose = nil
        let frame = previous?.window?.frame
        showSettingsWindow(topLeft: frame.map { NSPoint(x: $0.minX, y: $0.maxY) })
        previous?.close()
    }

    func applicationDidBecomeActive(_ notification: Notification) {
        windowController?.window?.level = .floating
        windowController?.refreshSystemStatuses()
    }

    func applicationDidResignActive(_ notification: Notification) {
        windowController?.window?.level = .normal
    }

    func applicationWillTerminate(_ notification: Notification) {
        DistributedNotificationCenter.default().removeObserver(self)
    }

    @objc private func handleFocusSettings() {
        bringWindowToFront()
        windowController?.refreshSystemStatuses()
    }
}
