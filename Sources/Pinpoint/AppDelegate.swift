import AppKit
import Darwin.malloc
import PinpointCore

/// Resident menu bar daemon delegate.
/// - Never creates NSWindow / NSPanel in this process.
/// - Never calls ScreenCaptureKit / Vision / CoreImage in this process.
/// - Launches short-lived child processes (`--capture`, `--edit <id>`, `--settings`)
///   of the same signed binary so all heavy graphics/ML memory is reclaimed on close.
@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    private let configStore = PinpointConfigStore()
    private let hotKeyManager = HotKeyManager()
    private var menuBarController: MenuBarController?

    private var captureProcess: Process?
    private var settingsProcess: Process?

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)
        PinpointIPC.writeMainPID(getpid())

        let controller = MenuBarController(configStore: configStore)
        controller.onStartCapture = { [weak self] in
            self?.launchCaptureProcess()
        }
        controller.onReopenEdit = { [weak self] id in
            self?.launchEditProcess(sessionID: id)
        }
        controller.onOpenCapturesDirectory = { [weak self] in
            self?.openCapturesDirectory()
        }
        controller.onOpenSettings = { [weak self] in
            self?.launchSettingsProcess()
        }
        controller.onOpenScreenRecordingSettings = {
            Self.openScreenRecordingSystemSettings()
        }
        controller.onQuit = {
            NSApp.terminate(nil)
        }
        menuBarController = controller

        registerConfiguredHotKey()
        registerDistributedObservers()

        DispatchQueue.main.asyncAfter(deadline: .now() + 2.0) { [weak self] in
            if let config = self?.configStore.load(), config.autoCleanupPolicy != .never {
                let capturesURL = config.capturesDirectoryURL
                let policy = config.autoCleanupPolicy
                DispatchQueue.global(qos: .background).async {
                    CaptureStorage(capturesDirectory: capturesURL).cleanupOldCaptures(policy: policy)
                }
            }
            malloc_zone_pressure_relief(nil, 0)
        }
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        launchSettingsProcess()
        return true
    }

    func applicationWillTerminate(_ notification: Notification) {
        hotKeyManager.teardown()
        DistributedNotificationCenter.default().removeObserver(self)
        PinpointIPC.removeMainPIDIfMatches(getpid())
    }

    // MARK: - HotKey & Observers

    private func registerConfiguredHotKey() {
        let config = configStore.load()
        let registered = hotKeyManager.register(shortcut: config.captureShortcut) { [weak self] in
            self?.launchCaptureProcess()
        }
        menuBarController?.isShortcutRegistered = registered
        menuBarController?.updateIconVisibility()
        menuBarController?.updateShortcutTooltip(config.captureShortcut)
    }

    private func registerDistributedObservers() {
        let dnc = DistributedNotificationCenter.default()
        dnc.addObserver(
            self,
            selector: #selector(handleConfigChanged),
            name: PinpointIPC.configChangedNotification,
            object: nil
        )
        dnc.addObserver(
            self,
            selector: #selector(handleReopenRequest),
            name: PinpointIPC.reopenNotification,
            object: nil
        )
        dnc.addObserver(
            self,
            selector: #selector(handleQuitRequest),
            name: PinpointIPC.quitNotification,
            object: nil
        )
    }

    @objc private func handleConfigChanged() {
        configStore.applyLanguage()
        registerConfiguredHotKey()
    }

    @objc private func handleQuitRequest() {
        NSApp.terminate(nil)
    }

    @objc private func handleReopenRequest() {
        launchSettingsProcess()
    }

    // MARK: - Short-Lived Child Processes

    private func launchCaptureProcess() {
        if let proc = captureProcess, proc.isRunning {
            DistributedNotificationCenter.default().postNotificationName(
                PinpointIPC.focusCaptureNotification,
                object: nil,
                userInfo: nil,
                deliverImmediately: true
            )
            return
        }
        captureProcess = spawnChild(arguments: ["--capture"]) { [weak self] in
            self?.captureProcess = nil
            malloc_zone_pressure_relief(nil, 0)
        }
    }

    private func launchEditProcess(sessionID: UUID) {
        if let proc = captureProcess, proc.isRunning {
            DistributedNotificationCenter.default().postNotificationName(
                PinpointIPC.focusCaptureNotification,
                object: nil,
                userInfo: nil,
                deliverImmediately: true
            )
            return
        }
        captureProcess = spawnChild(arguments: ["--edit", sessionID.uuidString]) { [weak self] in
            self?.captureProcess = nil
            malloc_zone_pressure_relief(nil, 0)
        }
    }

    private func launchSettingsProcess() {
        if let proc = settingsProcess, proc.isRunning {
            DistributedNotificationCenter.default().postNotificationName(
                PinpointIPC.focusSettingsNotification,
                object: nil,
                userInfo: nil,
                deliverImmediately: true
            )
            return
        }
        settingsProcess = spawnChild(arguments: ["--settings"]) { [weak self] in
            self?.settingsProcess = nil
            malloc_zone_pressure_relief(nil, 0)
        }
    }

    private func spawnChild(arguments: [String], onExit: @escaping @MainActor () -> Void) -> Process? {
        guard let executableURL = Bundle.main.executableURL else { return nil }
        let process = Process()
        process.executableURL = executableURL
        process.arguments = arguments
        process.terminationHandler = { _ in
            DispatchQueue.main.async {
                MainActor.assumeIsolated {
                    onExit()
                }
            }
        }
        do {
            try process.run()
            return process
        } catch {
            return nil
        }
    }

    // MARK: - Helpers

    private func openCapturesDirectory() {
        let dir = configStore.load().capturesDirectoryURL
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        NSWorkspace.shared.open(dir)
    }

    static func openScreenRecordingSystemSettings() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture") {
            NSWorkspace.shared.open(url)
        }
    }
}
