import AppKit
import Carbon.HIToolbox
import PinpointCore

@MainActor
final class SettingsWindowController: NSWindowController, NSWindowDelegate {
    private var config: PinpointConfig

    private let languagePopup = NSPopUpButton()
    private let shortcutButton = ShortcutRecorderButton()
    private let capturesPathLabel = NSTextField(labelWithString: "")
    private let themePopup = NSPopUpButton()
    private let cleanupPopup = NSPopUpButton()
    private let cleanupFeedbackLabel = NSTextField(labelWithString: "")
    private let autoOCRCheckbox = NSButton(checkboxWithTitle: tr("自动识别截图里的文字，写进修改指令（离线）", "Recognize text in screenshots and add it to the instructions (offline)"), target: nil, action: nil)
    private let closeAfterCopyCheckbox = NSButton(checkboxWithTitle: tr("「复制给 AI」后关闭批注窗口", "Close the window after Copy for AI"), target: nil, action: nil)
    private let menuBarIconCheckbox = NSButton(checkboxWithTitle: tr("在菜单栏显示图标", "Show icon in the menu bar"), target: nil, action: nil)
    private let menuBarIconHint = NSTextField(wrappingLabelWithString: tr("快捷键照常可用。想回到这里，再打开一次 Pinpoint。", "The shortcut keeps working. Open Pinpoint again to come back here."))
    private let loginItemCheckbox = NSButton(checkboxWithTitle: tr("登录时自动启动 Pinpoint", "Open Pinpoint at login"), target: nil, action: nil)
    private let loginStatusLabel = NSTextField(labelWithString: "")
    private let permissionStatusLabel = NSTextField(labelWithString: "")

    var onUpdateConfig: ((@escaping (inout PinpointConfig) -> Void) -> Void)?
    var onLanguageChange: (() -> Void)?
    var onQuit: (() -> Void)?
    var onClose: (() -> Void)?

    init(config: PinpointConfig) {
        self.config = config
        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 520, height: 420),
            styleMask: [.titled, .closable, .miniaturizable],
            backing: .buffered,
            defer: false
        )
        window.title = tr("Pinpoint 设置", "Pinpoint Settings")
        window.titlebarAppearsTransparent = true
        window.center()
        window.isReleasedWhenClosed = false

        super.init(window: window)
        window.delegate = self

        buildUI()
        applyConfig(config)
        refreshSystemStatuses()
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    private func buildUI() {
        guard let window else { return }

        let rootContainer = NSView()
        rootContainer.translatesAutoresizingMaskIntoConstraints = false

        let root = NSStackView()
        root.orientation = .vertical
        root.alignment = .leading
        root.spacing = 12
        root.edgeInsets = NSEdgeInsets(top: 16, left: 18, bottom: 18, right: 18)
        root.translatesAutoresizingMaskIntoConstraints = false

        // 1. General Section
        let languageRow = NSStackView()
        languageRow.orientation = .horizontal
        languageRow.alignment = .centerY
        languageRow.spacing = 8
        let languageTitle = NSTextField(labelWithString: tr("语言", "Language"))
        languageTitle.font = .systemFont(ofSize: 12.5)
        alignTitle(languageTitle)
        for language in AppLanguage.allCases {
            languagePopup.addItem(withTitle: language.displayName)
            languagePopup.lastItem?.representedObject = language.rawValue
        }
        languagePopup.target = self
        languagePopup.action = #selector(handleLanguageChanged)
        languageRow.addArrangedSubview(languageTitle)
        languageRow.addArrangedSubview(languagePopup)
        languageRow.addArrangedSubview(makeFlexSpacer())

        let hotKeyRow = NSStackView()
        hotKeyRow.orientation = .horizontal
        hotKeyRow.alignment = .centerY
        hotKeyRow.spacing = 8

        let hotKeyTitle = NSTextField(labelWithString: tr("截图快捷键", "Capture shortcut"))
        hotKeyTitle.font = .systemFont(ofSize: 12.5)
        hotKeyTitle.setContentHuggingPriority(.required, for: .horizontal)

        shortcutButton.onShortcutRecorded = { [weak self] shortcut in
            self?.config.captureShortcut = shortcut
            self?.onUpdateConfig? { $0.captureShortcut = shortcut }
        }

        let resetShortcutButton = NSButton(title: tr("恢复默认 (⌥A)", "Reset (⌥A)"), target: self, action: #selector(handleResetShortcut))
        resetShortcutButton.bezelStyle = .rounded
        resetShortcutButton.controlSize = .small

        hotKeyRow.addArrangedSubview(hotKeyTitle)
        hotKeyRow.addArrangedSubview(shortcutButton)
        hotKeyRow.addArrangedSubview(makeFlexSpacer())
        hotKeyRow.addArrangedSubview(resetShortcutButton)

        let hotKeyHint = NSTextField(wrappingLabelWithString: tr("点按上面的按钮，再按下新的组合键；按 Esc 取消。", "Click the shortcut, then press a new combination. Esc cancels."))
        hotKeyHint.font = .systemFont(ofSize: 11)
        hotKeyHint.textColor = .secondaryLabelColor
        alignTitle(hotKeyTitle)
        hotKeyHint.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)

        menuBarIconCheckbox.target = self
        menuBarIconCheckbox.action = #selector(handleMenuBarIconToggled)
        menuBarIconHint.font = .systemFont(ofSize: 11)
        menuBarIconHint.textColor = .secondaryLabelColor

        root.addArrangedSubview(makeCard(title: tr("通用", "General"), content: [languageRow, hotKeyRow, hotKeyHint, menuBarIconCheckbox, menuBarIconHint]))

        // 2. Capture & Output Section
        let pathRow = NSStackView()
        pathRow.orientation = .horizontal
        pathRow.alignment = .centerY
        pathRow.spacing = 8

        let pathTitle = NSTextField(labelWithString: tr("保存位置", "Save to"))
        pathTitle.font = .systemFont(ofSize: 12.5)
        pathTitle.setContentHuggingPriority(.required, for: .horizontal)

        capturesPathLabel.font = .monospacedSystemFont(ofSize: 11, weight: .regular)
        capturesPathLabel.lineBreakMode = .byTruncatingMiddle
        capturesPathLabel.textColor = .secondaryLabelColor
        capturesPathLabel.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)

        let openDirButton = NSButton(title: tr("打开", "Open"), target: self, action: #selector(handleOpenCapturesDir))
        openDirButton.bezelStyle = .rounded
        openDirButton.controlSize = .small

        let chooseDirButton = NSButton(title: tr("更改…", "Change…"), target: self, action: #selector(handleChooseCapturesDir))
        chooseDirButton.bezelStyle = .rounded
        chooseDirButton.controlSize = .small

        pathRow.addArrangedSubview(pathTitle)
        pathRow.addArrangedSubview(capturesPathLabel)
        pathRow.addArrangedSubview(makeFlexSpacer())
        pathRow.addArrangedSubview(openDirButton)
        pathRow.addArrangedSubview(chooseDirButton)

        let themeRow = NSStackView()
        themeRow.orientation = .horizontal
        themeRow.alignment = .centerY
        themeRow.spacing = 8
        let themeTitle = NSTextField(labelWithString: tr("编号颜色", "Badge color"))
        themeTitle.font = .systemFont(ofSize: 12.5)
        themeTitle.setContentHuggingPriority(.required, for: .horizontal)
        themePopup.removeAllItems()
        for theme in BadgeColorTheme.allCases {
            themePopup.addItem(withTitle: theme.displayName)
            themePopup.lastItem?.representedObject = theme.rawValue
        }
        themePopup.target = self
        themePopup.action = #selector(handleThemeChanged)
        themeRow.addArrangedSubview(themeTitle)
        themeRow.addArrangedSubview(themePopup)
        themeRow.addArrangedSubview(makeFlexSpacer())

        autoOCRCheckbox.target = self
        autoOCRCheckbox.action = #selector(handleAutoOCRToggled)
        closeAfterCopyCheckbox.target = self
        closeAfterCopyCheckbox.action = #selector(handleCloseAfterCopyToggled)

        let cleanupRow = NSStackView()
        cleanupRow.orientation = .horizontal
        cleanupRow.alignment = .centerY
        cleanupRow.spacing = 8
        let cleanupTitle = NSTextField(labelWithString: tr("清理旧截图", "Old captures"))
        cleanupTitle.font = .systemFont(ofSize: 12.5)
        cleanupTitle.setContentHuggingPriority(.required, for: .horizontal)
        cleanupPopup.removeAllItems()
        for policy in AutoCleanupPolicy.allCases {
            cleanupPopup.addItem(withTitle: policy.displayName)
            cleanupPopup.lastItem?.representedObject = policy.rawValue
        }
        cleanupPopup.target = self
        cleanupPopup.action = #selector(handleCleanupPolicyChanged)

        let cleanupNowButton = NSButton(title: tr("立即清理", "Clean Up Now"), target: self, action: #selector(handleCleanupNow))
        cleanupNowButton.bezelStyle = .rounded
        cleanupNowButton.controlSize = .small

        cleanupRow.addArrangedSubview(cleanupTitle)
        cleanupRow.addArrangedSubview(cleanupPopup)
        cleanupRow.addArrangedSubview(makeFlexSpacer())
        cleanupRow.addArrangedSubview(cleanupNowButton)

        cleanupFeedbackLabel.font = .systemFont(ofSize: 11)
        cleanupFeedbackLabel.textColor = .secondaryLabelColor
        cleanupFeedbackLabel.isHidden = true

        for title in [pathTitle, themeTitle, cleanupTitle] { alignTitle(title) }
        root.addArrangedSubview(makeCard(title: tr("截图与批注", "Capture & Annotation"), content: [pathRow, themeRow, cleanupRow, cleanupFeedbackLabel, autoOCRCheckbox, closeAfterCopyCheckbox]))

        // 3. System & Permissions Section
        let quitButton = NSButton(title: tr("退出 Pinpoint", "Quit Pinpoint"), target: self, action: #selector(handleQuit))
        quitButton.bezelStyle = .rounded
        quitButton.controlSize = .small
        let loginRow = NSStackView(views: [loginItemCheckbox, makeFlexSpacer(), quitButton])
        loginRow.orientation = .horizontal
        loginRow.alignment = .centerY
        loginRow.spacing = 8
        loginItemCheckbox.target = self
        loginItemCheckbox.action = #selector(handleLoginItemToggled)
        loginStatusLabel.font = .systemFont(ofSize: 11)
        loginStatusLabel.textColor = .secondaryLabelColor

        let permRow = NSStackView()
        permRow.orientation = .horizontal
        permRow.alignment = .centerY
        permRow.spacing = 8

        permissionStatusLabel.font = .systemFont(ofSize: 12)
        let openPermButton = NSButton(title: tr("前往系统设置…", "System Settings…"), target: self, action: #selector(handleOpenPermissionSettings))
        openPermButton.bezelStyle = .rounded
        openPermButton.controlSize = .small

        permRow.addArrangedSubview(permissionStatusLabel)
        permRow.addArrangedSubview(makeFlexSpacer())
        permRow.addArrangedSubview(openPermButton)

        root.addArrangedSubview(makeCard(title: tr("系统与权限", "System & Permissions"), content: [loginRow, loginStatusLabel, permRow]))

        for card in root.arrangedSubviews {
            card.widthAnchor.constraint(equalTo: root.widthAnchor, constant: -36).isActive = true
        }

        rootContainer.addSubview(root)
        NSLayoutConstraint.activate([
            root.topAnchor.constraint(equalTo: rootContainer.topAnchor),
            root.leadingAnchor.constraint(equalTo: rootContainer.leadingAnchor),
            root.trailingAnchor.constraint(equalTo: rootContainer.trailingAnchor),
            root.bottomAnchor.constraint(equalTo: rootContainer.bottomAnchor)
        ])

        window.contentView = rootContainer
        fitWindowToContent()
        window.center()
    }

    /// Rows can appear or disappear, so the window follows its content height and keeps its top edge.
    private func fitWindowToContent() {
        guard let window, let container = window.contentView, let root = container.subviews.first else { return }
        container.layoutSubtreeIfNeeded()
        let height = ceil(root.fittingSize.height)
        guard abs(height - container.frame.height) > 0.5 else { return }
        let top = window.frame.maxY
        window.setContentSize(NSSize(width: 520, height: height))
        window.setFrameTopLeftPoint(NSPoint(x: window.frame.minX, y: top))
    }

    /// Gives every row title the same width so the controls line up in one column.
    private func alignTitle(_ title: NSTextField) {
        title.widthAnchor.constraint(equalToConstant: Localization.current == .english ? 108 : 78).isActive = true
    }

    private func makeFlexSpacer() -> NSView {
        let spacer = NSView()
        spacer.translatesAutoresizingMaskIntoConstraints = false
        spacer.setContentHuggingPriority(.init(1), for: .horizontal)
        spacer.setContentCompressionResistancePriority(.init(1), for: .horizontal)
        spacer.heightAnchor.constraint(equalToConstant: 1).isActive = true
        return spacer
    }

    private func makeCard(title: String, content: [NSView]) -> NSView {
        let header = NSTextField(labelWithString: title)
        header.font = .systemFont(ofSize: 12.5, weight: .semibold)
        header.textColor = .labelColor

        let inner = NSStackView(views: [header] + content)
        inner.orientation = .vertical
        inner.alignment = .leading
        inner.spacing = 8
        inner.edgeInsets = NSEdgeInsets(top: 12, left: 14, bottom: 12, right: 14)
        inner.translatesAutoresizingMaskIntoConstraints = false

        for view in content {
            view.translatesAutoresizingMaskIntoConstraints = false
            if view is NSStackView {
                view.widthAnchor.constraint(equalTo: inner.widthAnchor, constant: -28).isActive = true
            } else if let textField = view as? NSTextField, textField.usesSingleLineMode == false {
                textField.widthAnchor.constraint(equalTo: inner.widthAnchor, constant: -28).isActive = true
            }
        }

        if #available(macOS 26.0, *) {
            let glass = NSGlassEffectView()
            glass.style = .regular
            glass.cornerRadius = 12
            glass.contentView = inner
            glass.translatesAutoresizingMaskIntoConstraints = false
            return glass
        } else {
            let card = NSView()
            card.wantsLayer = true
            card.layer?.cornerRadius = 10
            card.layer?.borderWidth = 0.5
            card.layer?.borderColor = NSColor.separatorColor.cgColor
            card.layer?.backgroundColor = NSColor.controlBackgroundColor.cgColor
            card.translatesAutoresizingMaskIntoConstraints = false
            card.addSubview(inner)
            NSLayoutConstraint.activate([
                inner.topAnchor.constraint(equalTo: card.topAnchor),
                inner.leadingAnchor.constraint(equalTo: card.leadingAnchor),
                inner.trailingAnchor.constraint(equalTo: card.trailingAnchor),
                inner.bottomAnchor.constraint(equalTo: card.bottomAnchor)
            ])
            return card
        }
    }

    private func applyConfig(_ config: PinpointConfig) {
        shortcutButton.shortcut = config.captureShortcut
        if let idx = AppLanguage.allCases.firstIndex(of: config.language) {
            languagePopup.selectItem(at: idx)
        }
        capturesPathLabel.stringValue = config.capturesDirectoryURL.path
        if let idx = BadgeColorTheme.allCases.firstIndex(of: config.badgeTheme) {
            themePopup.selectItem(at: idx)
        }
        if let idx = AutoCleanupPolicy.allCases.firstIndex(of: config.autoCleanupPolicy) {
            cleanupPopup.selectItem(at: idx)
        }
        menuBarIconCheckbox.state = config.showMenuBarIcon ? .on : .off
        menuBarIconHint.isHidden = config.showMenuBarIcon
        autoOCRCheckbox.state = config.enableAutoOCR ? .on : .off
        closeAfterCopyCheckbox.state = config.closeAfterCopyForAI ? .on : .off
    }

    func refreshSystemStatuses() {
        loginItemCheckbox.state = LoginItemManager.isEnabled ? .on : .off
        // The checkbox already says on or off; only speak up when the user has to do something.
        loginStatusLabel.stringValue = LoginItemManager.statusDescription
        loginStatusLabel.isHidden = !LoginItemManager.needsAttention

        if ScreenCaptureService.hasScreenRecordingPermission() {
            permissionStatusLabel.stringValue = tr("屏幕录制权限：已授权", "Screen Recording: allowed")
            permissionStatusLabel.textColor = .systemGreen
        } else {
            permissionStatusLabel.stringValue = tr("屏幕录制权限：未授权", "Screen Recording: not allowed")
            permissionStatusLabel.textColor = .systemOrange
        }
        fitWindowToContent()
    }

    func windowWillClose(_ notification: Notification) {
        shortcutButton.stopRecording()
        onClose?()
    }

    // MARK: - Actions

    @objc private func handleLanguageChanged() {
        guard let raw = languagePopup.selectedItem?.representedObject as? String,
              let language = AppLanguage(rawValue: raw), language != config.language else { return }
        config.language = language
        onUpdateConfig? { $0.language = language }
        onLanguageChange?()
    }

    @objc private func handleMenuBarIconToggled() {
        let isShown = menuBarIconCheckbox.state == .on
        config.showMenuBarIcon = isShown
        menuBarIconHint.isHidden = isShown
        fitWindowToContent()
        onUpdateConfig? { $0.showMenuBarIcon = isShown }
    }

    @objc private func handleQuit() {
        onQuit?()
    }

    @objc private func handleResetShortcut() {
        let def = HotKeyShortcut.defaultCapture
        config.captureShortcut = def
        shortcutButton.shortcut = def
        onUpdateConfig? { $0.captureShortcut = def }
    }

    @objc private func handleOpenCapturesDir() {
        let dir = config.capturesDirectoryURL
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        NSWorkspace.shared.open(dir)
    }

    @objc private func handleChooseCapturesDir() {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.allowsMultipleSelection = false
        panel.canCreateDirectories = true
        panel.directoryURL = config.capturesDirectoryURL
        panel.prompt = tr("选择目录", "Choose")

        if panel.runModal() == .OK, let url = panel.url {
            config.capturesDirectoryPath = url.path
            capturesPathLabel.stringValue = url.path
            onUpdateConfig? { $0.capturesDirectoryPath = url.path }
        }
    }

    @objc private func handleThemeChanged() {
        guard let raw = themePopup.selectedItem?.representedObject as? String,
              let theme = BadgeColorTheme(rawValue: raw) else { return }
        config.badgeTheme = theme
        onUpdateConfig? { $0.badgeTheme = theme }
    }

    @objc private func handleCleanupPolicyChanged() {
        guard let raw = cleanupPopup.selectedItem?.representedObject as? String,
              let policy = AutoCleanupPolicy(rawValue: raw) else { return }
        config.autoCleanupPolicy = policy
        onUpdateConfig? { $0.autoCleanupPolicy = policy }
    }

    @objc private func handleCleanupNow() {
        guard config.autoCleanupPolicy != .never else {
            showCleanupFeedback(tr("请先选择自动清理规则", "Choose a cleanup rule first"))
            return
        }
        let storage = CaptureStorage(capturesDirectory: config.capturesDirectoryURL)
        let result = storage.cleanupOldCaptures(policy: config.autoCleanupPolicy)
        if result.removedFiles > 0 {
            let mb = Double(result.freedBytes) / 1_048_576.0
            let sizeText = mb >= 0.1
                ? String(format: "%.1f MB", mb)
                : "\(max(1, Int((Double(result.freedBytes) / 1024.0).rounded()))) KB"
            showCleanupFeedback(tr("已清理 \(result.removedFiles) 张旧截图（释放 \(sizeText)）", "Removed \(result.removedFiles) old captures (\(sizeText) freed)"))
            DistributedNotificationCenter.default().postNotificationName(
                PinpointIPC.historyUpdatedNotification,
                object: nil,
                userInfo: nil,
                deliverImmediately: true
            )
        } else {
            showCleanupFeedback(tr("当前没有需要清理的旧截图", "Nothing to clean up"))
        }
    }

    private func showCleanupFeedback(_ message: String) {
        cleanupFeedbackLabel.stringValue = message
        cleanupFeedbackLabel.isHidden = false
        fitWindowToContent()
        DispatchQueue.main.asyncAfter(deadline: .now() + 4.0) { [weak self] in
            guard let self, self.cleanupFeedbackLabel.stringValue == message else { return }
            self.cleanupFeedbackLabel.isHidden = true
            self.fitWindowToContent()
        }
    }

    @objc private func handleAutoOCRToggled() {
        let enabled = autoOCRCheckbox.state == .on
        config.enableAutoOCR = enabled
        onUpdateConfig? { $0.enableAutoOCR = enabled }
    }

    @objc private func handleCloseAfterCopyToggled() {
        let enabled = closeAfterCopyCheckbox.state == .on
        config.closeAfterCopyForAI = enabled
        onUpdateConfig? { $0.closeAfterCopyForAI = enabled }
    }

    @objc private func handleLoginItemToggled() {
        let enabled = loginItemCheckbox.state == .on
        _ = LoginItemManager.setEnabled(enabled)
        refreshSystemStatuses()
    }

    @objc private func handleOpenPermissionSettings() {
        AppDelegate.openScreenRecordingSystemSettings()
    }
}

/// Native button that records a Carbon-compatible modifier + key shortcut when clicked.
@MainActor
private final class ShortcutRecorderButton: NSButton {
    var shortcut: HotKeyShortcut = .defaultCapture {
        didSet { updateTitle() }
    }

    var onShortcutRecorded: ((HotKeyShortcut) -> Void)?

    private var isRecording = false
    private var monitor: Any?

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        bezelStyle = .rounded
        font = .monospacedSystemFont(ofSize: 12, weight: .medium)
        target = self
        action = #selector(toggleRecording)
        widthAnchor.constraint(greaterThanOrEqualToConstant: 110).isActive = true
        updateTitle()
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    private func updateTitle() {
        title = isRecording ? tr("请按下快捷键…", "Press shortcut…") : shortcut.displayString
    }

    @objc private func toggleRecording() {
        if isRecording {
            stopRecording()
        } else {
            startRecording()
        }
    }

    private func startRecording() {
        isRecording = true
        updateTitle()

        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            guard let self else { return event }
            if event.keyCode == 53 { // Escape cancels recording
                self.stopRecording()
                return nil
            }

            let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
            var carbonMods: UInt32 = 0
            if flags.contains(.command) { carbonMods |= HotKeyShortcut.cmdMask }
            if flags.contains(.shift) { carbonMods |= HotKeyShortcut.shiftMask }
            if flags.contains(.option) { carbonMods |= HotKeyShortcut.optionMask }
            if flags.contains(.control) { carbonMods |= HotKeyShortcut.controlMask }

            let candidate = HotKeyShortcut(keyCode: UInt32(event.keyCode), carbonModifiers: carbonMods)
            if candidate.isValid {
                self.shortcut = candidate
                self.stopRecording()
                self.onShortcutRecorded?(candidate)
                return nil
            }

            NSSound.beep()
            return nil
        }
    }

    func stopRecording() {
        if let monitor {
            NSEvent.removeMonitor(monitor)
            self.monitor = nil
        }
        isRecording = false
        updateTitle()
    }
}
