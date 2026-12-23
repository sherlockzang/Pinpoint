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
        setupStatusItem()
        rebuildMenu()
    }

    private func setupStatusItem() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.menu = menu
        if let button = item.button {
            let symbol = NSImage(systemSymbolName: "scope", accessibilityDescription: "Pinpoint")
            symbol?.isTemplate = true
            button.image = symbol
            button.toolTip = "Pinpoint · 面向 AI 的截图批注工具"
        }
        statusItem = item
    }

    func updateShortcutTooltip(_ shortcut: HotKeyShortcut) {
        statusItem?.button?.toolTip = "Pinpoint · 区域截图 (\(shortcut.displayString))"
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
            title: "区域截图",
            action: #selector(handleStartCapture),
            keyEquivalent: config.captureShortcut.menuKeyEquivalent
        )
        captureItem.target = self
        captureItem.keyEquivalentModifierMask = modifierFlags(for: config.captureShortcut)
        if config.captureShortcut.menuKeyEquivalent.isEmpty {
            captureItem.title = "区域截图 (\(config.captureShortcut.displayString))"
        }
        menu.addItem(captureItem)

        if !isShortcutRegistered {
            let conflictItem = NSMenuItem(
                title: "快捷键 \(config.captureShortcut.displayString) 已被占用（点击更换）",
                action: #selector(handleOpenSettings),
                keyEquivalent: ""
            )
            conflictItem.target = self
            conflictItem.image = NSImage(systemSymbolName: "keyboard.badge.ellipsis", accessibilityDescription: nil)
            menu.addItem(conflictItem)
        }

        if !hasPermission {
            let permItem = NSMenuItem(
                title: "需要「屏幕录制」权限（点击前往设置）",
                action: #selector(handleOpenPermissionSettings),
                keyEquivalent: ""
            )
            permItem.target = self
            permItem.image = NSImage(systemSymbolName: "exclamationmark.triangle.fill", accessibilityDescription: nil)
            menu.addItem(permItem)
        }

        menu.addItem(.separator())

        if #available(macOS 14.0, *) {
            menu.addItem(.sectionHeader(title: "最近截图"))
        } else {
            let header = NSMenuItem(title: "最近截图", action: nil, keyEquivalent: "")
            header.isEnabled = false
            menu.addItem(header)
        }

        let entries = Array(storage.loadHistory().prefix(8))
        if entries.isEmpty {
            let emptyItem = NSMenuItem(title: "暂无截图记录", action: nil, keyEquivalent: "")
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
                    title: "复制 Markdown 指令",
                    action: #selector(handleCopyEntryMarkdown(_:)),
                    keyEquivalent: ""
                )
                copyMDItem.target = self
                copyMDItem.representedObject = entry.id.uuidString
                sub.addItem(copyMDItem)

                let copyImgItem = NSMenuItem(
                    title: "复制标注图 (PNG)",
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
                        title: "重新打开批注…",
                        action: #selector(handleReopenEntry(_:)),
                        keyEquivalent: ""
                    )
                    reopenItem.target = self
                    reopenItem.representedObject = entry.id.uuidString
                    sub.addItem(reopenItem)
                }

                sub.addItem(.separator())

                let revealItem = NSMenuItem(
                    title: "在访达中显示",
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

        let openDirItem = NSMenuItem(title: "打开截图目录", action: #selector(handleOpenDirectory), keyEquivalent: "")
        openDirItem.target = self
        menu.addItem(openDirItem)

        let settingsItem = NSMenuItem(title: "设置…", action: #selector(handleOpenSettings), keyEquivalent: ",")
        settingsItem.target = self
        menu.addItem(settingsItem)

        menu.addItem(.separator())

        let quitItem = NSMenuItem(title: "退出 Pinpoint", action: #selector(handleQuit), keyEquivalent: "q")
        quitItem.target = self
        menu.addItem(quitItem)
    }

    private func formatEntryLabel(_ entry: CaptureHistoryEntry, formatter: DateFormatter) -> String {
        let timeStr = formatter.string(from: entry.createdAt)
        let app = entry.appName.isEmpty ? "截图" : entry.appName
        let countTag = entry.annotationCount > 0 ? " · \(entry.annotationCount) 处批注" : ""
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
