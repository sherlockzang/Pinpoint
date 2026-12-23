import AppKit
import CoreGraphics
import Darwin.malloc
import ImageIO
import PinpointCore

enum CaptureSessionMode {
    case newCapture
    case reopen(UUID)
}

/// Short-lived child process delegate (`Pinpoint --capture` or `Pinpoint --edit <id>`).
/// Runs ScreenCaptureKit, full-screen selection overlays, floating NSPanel editor,
/// and offline Vision OCR. Exits cleanly when done so 100% of graphics/ML memory returns to macOS.
@MainActor
final class CaptureSessionDelegate: NSObject, NSApplicationDelegate {
    private let mode: CaptureSessionMode
    private let configStore = PinpointConfigStore()
    private var overlayController: SelectionOverlayController?
    private var editorController: AnnotationEditorController?
    private var isFinished = false

    init(mode: CaptureSessionMode) {
        self.mode = mode
        super.init()
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)
        ProcessMenuSetup.installMinimalEditMenu()

        DistributedNotificationCenter.default().addObserver(
            self,
            selector: #selector(handleFocusCapture),
            name: PinpointIPC.focusCaptureNotification,
            object: nil
        )

        switch mode {
        case .newCapture:
            startNewCapture()
        case .reopen(let id):
            reopenExistingSession(id: id)
        }
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard !isFinished, let editorController, editorController.hasUnsavedWork else { return .terminateNow }
        handleFocusCapture()
        editorController.closeAfterConfirmation()
        return .terminateCancel
    }

    private func finish() {
        isFinished = true
        NSApp.terminate(nil)
    }

    func applicationWillTerminate(_ notification: Notification) {
        DistributedNotificationCenter.default().removeObserver(self)
    }

    @objc private func handleFocusCapture() {
        NSApp.activate(ignoringOtherApps: true)
        editorController?.window?.makeKeyAndOrderFront(nil)
    }

    private func startNewCapture() {
        if !ScreenCaptureService.hasScreenRecordingPermission() {
            presentPermissionAlertAndExit()
            return
        }

        let windowsInfo = WindowContextInspector.captureWindowSnapshots(excludingPID: getpid())
        var displayScales: [UInt32: CGFloat] = [:]
        for screen in NSScreen.screens {
            if let num = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber {
                displayScales[num.uint32Value] = screen.backingScaleFactor
            }
        }

        let scalesCopy = displayScales
        Task { [weak self] in
            do {
                let displays = try await ScreenCaptureService.captureAllDisplays(
                    excludingPID: getpid(),
                    displayScales: scalesCopy
                )
                await MainActor.run {
                    self?.showOverlays(displays: displays, windowsInfo: windowsInfo)
                }
            } catch {
                await MainActor.run {
                    self?.presentCaptureErrorAndExit(error)
                }
            }
        }
    }

    private func showOverlays(displays: [CapturedDisplay], windowsInfo: [WindowInfoSnapshot]) {
        let controller = SelectionOverlayController()
        overlayController = controller
        controller.present(
            displays: displays,
            windowsInfo: windowsInfo,
            onComplete: { [weak self] result in
                guard let self else { return }
                self.overlayController = nil
                // Release full-screen display CGImages immediately before opening editor.
                malloc_zone_pressure_relief(nil, 0)
                self.openEditor(for: result)
            },
            onCancel: {
                NSApp.terminate(nil)
            }
        )
    }

    private func openEditor(for result: SelectionResult) {
        let config = configStore.load()
        let storage = CaptureStorage(capturesDirectory: config.capturesDirectoryURL)
        let pendingURL = storage.nextCaptureFileURL()

        let document = AnnotationDocument(
            imagePath: pendingURL.path,
            geometry: result.geometry,
            sourceContext: result.sourceContext,
            badgeTheme: config.badgeTheme
        )

        let editor = AnnotationEditorController(
            baseImage: result.croppedImage,
            document: document,
            configStore: configStore,
            storage: storage
        )
        editor.onFinish = { [weak self] in
            self?.finish()
        }
        editorController = editor
        NSApp.activate(ignoringOtherApps: true)
        editor.showWindow(nil)
        editor.window?.makeKeyAndOrderFront(nil)
        editor.beginOCRIfEnabled()
    }

    private func reopenExistingSession(id: UUID) {
        let config = configStore.load()
        let storage = CaptureStorage(capturesDirectory: config.capturesDirectoryURL)
        guard let doc = storage.loadDocumentState(id: id),
              let rawPath = doc.rawImagePath,
              let source = CGImageSourceCreateWithURL(URL(fileURLWithPath: rawPath) as CFURL, nil),
              let image = CGImageSourceCreateImageAtIndex(source, 0, nil) else {
            let alert = NSAlert()
            alert.messageText = tr("无法重新打开该批注", "These annotations cannot be reopened")
            alert.informativeText = tr("原始未标注底图已不存在或会话文件已清理。", "The original screenshot has been removed or cleaned up.")
            alert.addButton(withTitle: tr("好", "OK"))
            NSApp.activate(ignoringOtherApps: true)
            alert.runModal()
            NSApp.terminate(nil)
            return
        }

        let editor = AnnotationEditorController(
            baseImage: image,
            document: doc,
            configStore: configStore,
            storage: storage
        )
        editor.onFinish = { [weak self] in
            self?.finish()
        }
        editorController = editor
        NSApp.activate(ignoringOtherApps: true)
        editor.showWindow(nil)
        editor.window?.makeKeyAndOrderFront(nil)
        editor.beginOCRIfEnabled()
    }

    private func presentPermissionAlertAndExit() {
        NSApp.activate(ignoringOtherApps: true)
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = tr("需要「屏幕录制」权限", "Screen Recording permission needed")
        alert.informativeText = tr("Pinpoint 需要屏幕录制权限来截取多显示器 Retina 画面并在离线本地识别文字。授权后请重新触发截图。", "Pinpoint needs it to capture the screen. Everything is processed on this Mac. Start the capture again after allowing it.")
        alert.addButton(withTitle: tr("请求授权并打开系统设置", "Open System Settings"))
        alert.addButton(withTitle: tr("取消", "Cancel"))

        if alert.runModal() == .alertFirstButtonReturn {
            ScreenCaptureService.requestScreenRecordingPermission()
            AppDelegate.openScreenRecordingSystemSettings()
        }
        NSApp.terminate(nil)
    }

    private func presentCaptureErrorAndExit(_ error: Error) {
        NSApp.activate(ignoringOtherApps: true)
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = tr("无法开始截图", "Cannot start the capture")
        alert.informativeText = error.localizedDescription
        alert.addButton(withTitle: tr("好", "OK"))
        alert.runModal()
        NSApp.terminate(nil)
    }
}
