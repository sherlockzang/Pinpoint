import AppKit
import CoreGraphics
import Darwin.malloc
import PinpointCore

/// Pure native `NSStatusItem` + `NSMenu` controller.
/// Zero custom `NSView` / `CALayer` / SwiftUI overhead in the resident daemon process.
@MainActor
final class MenuBarController: NSObject, NSMenuDelegate {
    private var statusItem: NSStatusItem?
    private let menu = NSMenu()
    private let configStore: PinpointConfigStore

    /// False when another app already owns the global shortcut.
    var isShortcutRegistered = true

    private var recentEntriesByID: [UUID: CaptureHistoryEntry] = [:]

    var onStartCapture: (() -> Void)?
    var onReopenEdit: ((UUID) -> Void)?
    var onOpenCapturesDirectory: (() -> Void)?
    var onOpenSettings: (() -> Void)?
    var onOpenScreenRecordingSettings: (() -> Void)?
    var onQuit: (() -> Void)?

    init(configStore: PinpointConfigStore) {
        self.configStore = configStore
        super.init()
        menu.delegate = self
        menu.autoenablesItems = false
        updateIconVisibility()
        rebuildMenu()
    }

    /// Adds or removes the icon to match the settings. Call after a settings or shortcut change.
    func updateIconVisibility() {
        let isNeeded = configStore.load().needsMenuBarIcon(shortcutRegistered: isShortcutRegistered)
        if isNeeded, statusItem == nil {
            setupStatusItem()
        } else if !isNeeded, let item = statusItem {
            NSStatusBar.system.removeStatusItem(item)
            statusItem = nil
        }
    }

    private func setupStatusItem() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.menu = menu
        if let button = item.button {
            button.image = StatusGlyph.image()
            button.toolTip = tr("Pinpoint · 面向 AI 的截图批注工具", "Pinpoint · Annotate screenshots for AI")
        }
        statusItem = item
    }

    func updateShortcutTooltip(_ shortcut: HotKeyShortcut) {
        statusItem?.button?.toolTip = tr("Pinpoint · 区域截图 (\(shortcut.displayString))", "Pinpoint · Capture (\(shortcut.displayString))")
    }

    func menuWillOpen(_ menu: NSMenu) {
        rebuildMenu()
    }

    func menuDidClose(_ menu: NSMenu) {
        DispatchQueue.main.async {
            malloc_zone_pressure_relief(nil, 0)
        }
    }

    private func rebuildMenu() {
        menu.removeAllItems()
        recentEntriesByID.removeAll()

        let config = configStore.load()
        let storage = CaptureStorage(capturesDirectory: config.capturesDirectoryURL)
        let hasPermission = ScreenCaptureService.hasScreenRecordingPermission()
        updateShortcutTooltip(config.captureShortcut)

        if #available(macOS 14.0, *) {
            menu.addItem(.sectionHeader(title: "Pinpoint"))
        } else {
            let header = NSMenuItem(title: "Pinpoint", action: nil, keyEquivalent: "")
            header.isEnabled = false
            menu.addItem(header)
        }

        let captureItem = NSMenuItem(
            title: tr("区域截图", "Capture"),
            action: #selector(handleStartCapture),
            keyEquivalent: config.captureShortcut.menuKeyEquivalent
        )
        captureItem.target = self
        captureItem.keyEquivalentModifierMask = modifierFlags(for: config.captureShortcut)
        if config.captureShortcut.menuKeyEquivalent.isEmpty {
            captureItem.title = tr("区域截图 (\(config.captureShortcut.displayString))", "Capture (\(config.captureShortcut.displayString))")
        }
        menu.addItem(captureItem)

        if !isShortcutRegistered {
            let conflictItem = NSMenuItem(
                title: tr("快捷键 \(config.captureShortcut.displayString) 已被占用（点击更换）", "\(config.captureShortcut.displayString) is used by another app (click to change)"),
                action: #selector(handleOpenSettings),
                keyEquivalent: ""
            )
            conflictItem.target = self
            conflictItem.image = NSImage(systemSymbolName: "keyboard.badge.ellipsis", accessibilityDescription: nil)
            menu.addItem(conflictItem)
        }

        if !hasPermission {
            let permItem = NSMenuItem(
                title: tr("需要「屏幕录制」权限（点击前往设置）", "Screen Recording permission needed (click to open Settings)"),
                action: #selector(handleOpenPermissionSettings),
                keyEquivalent: ""
            )
            permItem.target = self
            permItem.image = NSImage(systemSymbolName: "exclamationmark.triangle.fill", accessibilityDescription: nil)
            menu.addItem(permItem)
        }

        menu.addItem(.separator())

        if #available(macOS 14.0, *) {
            menu.addItem(.sectionHeader(title: tr("最近截图", "Recent")))
        } else {
            let header = NSMenuItem(title: tr("最近截图", "Recent"), action: nil, keyEquivalent: "")
            header.isEnabled = false
            menu.addItem(header)
        }

        let entries = Array(storage.loadHistory().prefix(8))
        if entries.isEmpty {
            let emptyItem = NSMenuItem(title: tr("暂无截图记录", "No captures yet"), action: nil, keyEquivalent: "")
            emptyItem.isEnabled = false
            menu.addItem(emptyItem)
        } else {
            let dateFormatter = DateFormatter()
            dateFormatter.dateFormat = "MM-dd HH:mm"

            for entry in entries {
                recentEntriesByID[entry.id] = entry

                let label = formatEntryLabel(entry, formatter: dateFormatter)
                let item = NSMenuItem(title: label, action: nil, keyEquivalent: "")

                let sub = NSMenu()
                sub.autoenablesItems = false

                let copyMDItem = NSMenuItem(
                    title: tr("复制 Markdown 指令", "Copy Markdown Instructions"),
                    action: #selector(handleCopyEntryMarkdown(_:)),
                    keyEquivalent: ""
                )
                copyMDItem.target = self
                copyMDItem.representedObject = entry.id.uuidString
                sub.addItem(copyMDItem)

                let copyImgItem = NSMenuItem(
                    title: tr("复制标注图 (PNG)", "Copy Annotated Image (PNG)"),
                    action: #selector(handleCopyEntryImage(_:)),
                    keyEquivalent: ""
                )
                copyImgItem.target = self
                copyImgItem.representedObject = entry.id.uuidString
                copyImgItem.isEnabled = FileManager.default.fileExists(atPath: entry.imagePath)
                sub.addItem(copyImgItem)

                let canReopen = FileManager.default.fileExists(atPath: storage.sessionDocumentURL(for: entry.id).path)
                    && (entry.rawImagePath.map { FileManager.default.fileExists(atPath: $0) } ?? false)
                if canReopen {
                    let reopenItem = NSMenuItem(
                        title: tr("重新打开批注…", "Reopen Annotations…"),
                        action: #selector(handleReopenEntry(_:)),
                        keyEquivalent: ""
                    )
                    reopenItem.target = self
                    reopenItem.representedObject = entry.id.uuidString
                    sub.addItem(reopenItem)
                }

                sub.addItem(.separator())

                let revealItem = NSMenuItem(
                    title: tr("在访达中显示", "Show in Finder"),
                    action: #selector(handleRevealEntry(_:)),
                    keyEquivalent: ""
                )
                revealItem.target = self
                revealItem.representedObject = entry.id.uuidString
                revealItem.isEnabled = FileManager.default.fileExists(atPath: entry.imagePath)
                sub.addItem(revealItem)

                item.submenu = sub
                menu.addItem(item)
            }
        }

        menu.addItem(.separator())

        let openDirItem = NSMenuItem(title: tr("打开截图目录", "Open Captures Folder"), action: #selector(handleOpenDirectory), keyEquivalent: "")
        openDirItem.target = self
        menu.addItem(openDirItem)

        let settingsItem = NSMenuItem(title: tr("设置…", "Settings…"), action: #selector(handleOpenSettings), keyEquivalent: ",")
        settingsItem.target = self
        menu.addItem(settingsItem)

        menu.addItem(.separator())

        let quitItem = NSMenuItem(title: tr("退出 Pinpoint", "Quit Pinpoint"), action: #selector(handleQuit), keyEquivalent: "q")
        quitItem.target = self
        menu.addItem(quitItem)
    }

    private func formatEntryLabel(_ entry: CaptureHistoryEntry, formatter: DateFormatter) -> String {
        let timeStr = formatter.string(from: entry.createdAt)
        let app = entry.appName.isEmpty ? tr("截图", "Screenshot") : entry.appName
        let countTag = entry.annotationCount > 0 ? tr(" · \(entry.annotationCount) 处批注", " · \(entry.annotationCount) \(entry.annotationCount == 1 ? "note" : "notes")") : ""
        let raw = "\(timeStr)  \(app)\(countTag)"
        if raw.count > 42 {
            return String(raw.prefix(41)) + "…"
        }
        return raw
    }

    private func modifierFlags(for shortcut: HotKeyShortcut) -> NSEvent.ModifierFlags {
        var flags: NSEvent.ModifierFlags = []
        if shortcut.hasCommand { flags.insert(.command) }
        if shortcut.hasOption { flags.insert(.option) }
        if shortcut.hasShift { flags.insert(.shift) }
        if shortcut.hasControl { flags.insert(.control) }
        return flags
    }

    // MARK: - Actions

    @objc private func handleStartCapture() {
        onStartCapture?()
    }

    @objc private func handleOpenPermissionSettings() {
        onOpenScreenRecordingSettings?()
    }

    @objc private func handleOpenDirectory() {
        onOpenCapturesDirectory?()
    }

    @objc private func handleOpenSettings() {
        onOpenSettings?()
    }

    @objc private func handleQuit() {
        onQuit?()
    }

    @objc private func handleCopyEntryMarkdown(_ sender: NSMenuItem) {
        guard let idStr = sender.representedObject as? String,
              let id = UUID(uuidString: idStr),
              let entry = recentEntriesByID[id] else { return }
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.setString(entry.markdownPrompt, forType: .string)
    }

    @objc private func handleCopyEntryImage(_ sender: NSMenuItem) {
        guard let idStr = sender.representedObject as? String,
              let id = UUID(uuidString: idStr),
              let entry = recentEntriesByID[id],
              let data = try? Data(contentsOf: URL(fileURLWithPath: entry.imagePath)) else { return }
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.setData(data, forType: .png)
    }

    @objc private func handleReopenEntry(_ sender: NSMenuItem) {
        guard let idStr = sender.representedObject as? String,
              let id = UUID(uuidString: idStr) else { return }
        onReopenEdit?(id)
    }

    @objc private func handleRevealEntry(_ sender: NSMenuItem) {
        guard let idStr = sender.representedObject as? String,
              let id = UUID(uuidString: idStr),
              let entry = recentEntriesByID[id] else { return }
        NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: entry.imagePath)])
    }
}
