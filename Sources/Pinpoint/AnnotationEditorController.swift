import AppKit
import CoreGraphics
import PinpointCore

final class AnnotationPanel: NSPanel {
    var onCopyForAIShortcut: (() -> Void)?
    var onToolShortcut: ((EditorTool) -> Void)?
    var onUndoShortcut: (() -> Void)?
    var onRedoShortcut: (() -> Void)?

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { true }

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
        let chars = event.charactersIgnoringModifiers ?? ""

        // ⌘ + Enter (or numpad Enter): primary "Copy for AI" action anywhere in the panel.
        if flags == .command && (chars == "\r" || chars == "\u{3}" || event.keyCode == 36 || event.keyCode == 76) {
            onCopyForAIShortcut?()
            return true
        }

        // Only handle tool / undo shortcuts directly when not actively typing inside a text field.
        let isEditingText = (firstResponder is NSTextView)
        if !isEditingText {
            if flags == .command && chars.lowercased() == "z" {
                onUndoShortcut?()
                return true
            }
            if flags == [.command, .shift] && chars.lowercased() == "z" {
                onRedoShortcut?()
                return true
            }
            if flags.isEmpty {
                switch chars {
                case "1": onToolShortcut?(.pin); return true
                case "2": onToolShortcut?(.box); return true
                case "3": onToolShortcut?(.arrow); return true
                case "4": onToolShortcut?(.mosaic); return true
                default: break
                }
            }
        }

        return super.performKeyEquivalent(with: event)
    }
}

@MainActor
final class AnnotationEditorController: NSWindowController, NSWindowDelegate, NSToolbarDelegate {
    private let baseImage: CGImage
    private let configStore: PinpointConfigStore
    private let storage: CaptureStorage
    private let config: PinpointConfig

    private var annotationDocument: AnnotationDocument
    private var undoStack = UndoRedoStack<AnnotationSnapshot>(capacity: 60)
    private var ocrBlocks: [OCRTextBlock] = []
    private var selectedID: UUID?
    private var lastSavedFileURL: URL?

    // Toolbar items
    private static let toolbarID = NSToolbar.Identifier("PinpointEditorToolbar")
    private static let toolsItemID = NSToolbarItem.Identifier("tools")
    private static let ocrStatusItemID = NSToolbarItem.Identifier("ocrStatus")
    private static let undoItemID = NSToolbarItem.Identifier("undo")
    private static let redoItemID = NSToolbarItem.Identifier("redo")
    private static let deleteItemID = NSToolbarItem.Identifier("delete")
    private static let clearItemID = NSToolbarItem.Identifier("clear")

    private let toolSegment = NSSegmentedControl()
    private let undoToolbarItem = NSToolbarItem(itemIdentifier: undoItemID)
    private let redoToolbarItem = NSToolbarItem(itemIdentifier: redoItemID)
    private let deleteToolbarItem = NSToolbarItem(itemIdentifier: deleteItemID)
    private let clearToolbarItem = NSToolbarItem(itemIdentifier: clearItemID)
    private let ocrSpinner = NSProgressIndicator()
    private let ocrStatusLabel = NSTextField(labelWithString: "")

    private let canvasView: AnnotationCanvasView
    private let sidebarView = AnnotationSidebarView(frame: .zero)
    private let thumbnailChip: DraggableThumbnailChip
    private let statusLabel = NSTextField(labelWithString: "")

    var onFinish: (() -> Void)?

    init(
        baseImage: CGImage,
        document: AnnotationDocument,
        configStore: PinpointConfigStore,
        storage: CaptureStorage
    ) {
        self.baseImage = baseImage
        self.annotationDocument = document
        self.configStore = configStore
        self.storage = storage
        self.config = configStore.load()
        self.canvasView = AnnotationCanvasView(
            baseImage: baseImage,
            geometry: document.geometry,
            badgeTheme: document.badgeTheme
        )
        self.thumbnailChip = DraggableThumbnailChip(thumbnailImage: baseImage)

        let sidebarWidth: CGFloat = 310
        let screenFrame = NSScreen.main?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
        let maxPanelW = screenFrame.width * 0.88
        let maxPanelH = screenFrame.height * 0.86

        let desiredCanvasW = max(520, min(document.geometry.logicalSize.width + 48, maxPanelW - sidebarWidth))
        let desiredCanvasH = max(380, min(document.geometry.logicalSize.height + 48, maxPanelH - 56))

        let panelW = max(840, min(desiredCanvasW + sidebarWidth, maxPanelW))
        let panelH = max(460, min(desiredCanvasH + 56, maxPanelH))

        let panel = AnnotationPanel(
            contentRect: NSRect(x: 0, y: 0, width: panelW, height: panelH),
            styleMask: [.titled, .closable, .resizable],
            backing: .buffered,
            defer: false
        )
        panel.title = "Pinpoint"
        panel.titleVisibility = .hidden
        panel.toolbarStyle = .unified
        panel.isMovableByWindowBackground = true
        panel.level = .floating
        panel.contentMinSize = NSSize(width: 780, height: 440)
        panel.isReleasedWhenClosed = false

        super.init(window: panel)
        panel.delegate = self

        panel.onCopyForAIShortcut = { [weak self] in
            self?.handleCopyForAI()
        }
        panel.onToolShortcut = { [weak self] tool in
            self?.selectTool(tool)
        }
        panel.onUndoShortcut = { [weak self] in
            self?.handleUndo()
        }
        panel.onRedoShortcut = { [weak self] in
            self?.handleRedo()
        }

        configureToolbar(on: panel)
        buildUI()
        panel.setContentSize(NSSize(width: panelW, height: panelH))
        panel.layoutIfNeeded()
        panel.center()
        wireCallbacks()
        syncAllUI()
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    private func configureToolbar(on panel: NSPanel) {
        toolSegment.segmentCount = EditorTool.allCases.count
        toolSegment.trackingMode = .selectOne
        toolSegment.segmentStyle = .automatic
        for tool in EditorTool.allCases {
            toolSegment.setLabel(tool.displayName, forSegment: tool.rawValue)
            toolSegment.setToolTip("\(tool.displayName) (\(tool.rawValue + 1))", forSegment: tool.rawValue)
            if let img = NSImage(systemSymbolName: tool.symbolName, accessibilityDescription: tool.displayName) {
                toolSegment.setImage(img, forSegment: tool.rawValue)
                toolSegment.setImageScaling(.scaleProportionallyDown, forSegment: tool.rawValue)
            }
            toolSegment.setWidth(72, forSegment: tool.rawValue)
        }
        toolSegment.selectedSegment = 0
        toolSegment.target = self
        toolSegment.action = #selector(toolSegmentChanged)

        ocrSpinner.style = .spinning
        ocrSpinner.controlSize = .small
        ocrSpinner.isDisplayedWhenStopped = false
        ocrSpinner.translatesAutoresizingMaskIntoConstraints = false

        ocrStatusLabel.font = .systemFont(ofSize: 11)
        ocrStatusLabel.textColor = .secondaryLabelColor
        ocrStatusLabel.stringValue = ""
        ocrStatusLabel.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)

        configureActionToolbarItem(
            undoToolbarItem,
            symbol: "arrow.uturn.backward",
            label: "撤销",
            toolTip: "撤销 (⌘Z)",
            action: #selector(handleUndo)
        )
        configureActionToolbarItem(
            redoToolbarItem,
            symbol: "arrow.uturn.forward",
            label: "重做",
            toolTip: "重做 (⇧⌘Z)",
            action: #selector(handleRedo)
        )
        configureActionToolbarItem(
            deleteToolbarItem,
            symbol: "trash",
            label: "删除",
            toolTip: "删除选中标注 (⌫)",
            action: #selector(handleDeleteSelected)
        )
        configureActionToolbarItem(
            clearToolbarItem,
            symbol: "eraser",
            label: "清空",
            toolTip: "清空全部标注",
            action: #selector(handleClearAll)
        )

        let toolbar = NSToolbar(identifier: Self.toolbarID)
        toolbar.delegate = self
        toolbar.displayMode = .iconOnly
        toolbar.allowsUserCustomization = false
        toolbar.autosavesConfiguration = false
        panel.toolbar = toolbar
    }

    private func configureActionToolbarItem(
        _ item: NSToolbarItem,
        symbol: String,
        label: String,
        toolTip: String,
        action: Selector
    ) {
        item.label = label
        item.paletteLabel = label
        item.toolTip = toolTip
        item.image = NSImage(systemSymbolName: symbol, accessibilityDescription: label)
        item.isBordered = true
        item.autovalidates = false
        item.target = self
        item.action = action
    }

    func toolbarAllowedItemIdentifiers(_ toolbar: NSToolbar) -> [NSToolbarItem.Identifier] {
        [
            Self.toolsItemID,
            .flexibleSpace,
            Self.ocrStatusItemID,
            Self.undoItemID,
            Self.redoItemID,
            Self.deleteItemID,
            Self.clearItemID
        ]
    }

    func toolbarDefaultItemIdentifiers(_ toolbar: NSToolbar) -> [NSToolbarItem.Identifier] {
        toolbarAllowedItemIdentifiers(toolbar)
    }

    func toolbar(
        _ toolbar: NSToolbar,
        itemForItemIdentifier itemIdentifier: NSToolbarItem.Identifier,
        willBeInsertedIntoToolbar flag: Bool
    ) -> NSToolbarItem? {
        switch itemIdentifier {
        case Self.toolsItemID:
            let item = NSToolbarItem(itemIdentifier: itemIdentifier)
            item.label = "工具"
            item.view = toolSegment
            return item
        case Self.ocrStatusItemID:
            let item = NSToolbarItem(itemIdentifier: itemIdentifier)
            let stack = NSStackView(views: [ocrSpinner, ocrStatusLabel])
            stack.orientation = .horizontal
            stack.alignment = .centerY
            stack.spacing = 6
            stack.edgeInsets = NSEdgeInsets(top: 0, left: 4, bottom: 0, right: 4)
            item.view = stack
            return item
        case Self.undoItemID:
            return undoToolbarItem
        case Self.redoItemID:
            return redoToolbarItem
        case Self.deleteItemID:
            return deleteToolbarItem
        case Self.clearItemID:
            return clearToolbarItem
        default:
            return nil
        }
    }

    private func buildUI() {
        guard let contentView = window?.contentView else { return }
        contentView.wantsLayer = true

        // Center split area: Canvas + Sidebar
        canvasView.translatesAutoresizingMaskIntoConstraints = false
        canvasView.setContentHuggingPriority(.init(1), for: .horizontal)
        canvasView.setContentHuggingPriority(.init(1), for: .vertical)
        sidebarView.translatesAutoresizingMaskIntoConstraints = false
        sidebarView.setContentHuggingPriority(.init(1), for: .vertical)

        let midDivider = NSBox()
        midDivider.boxType = .separator
        midDivider.translatesAutoresizingMaskIntoConstraints = false

        // Bottom action bar
        let bottomDivider = NSBox()
        bottomDivider.boxType = .separator
        bottomDivider.translatesAutoresizingMaskIntoConstraints = false

        let bottomBar = NSVisualEffectView()
        bottomBar.material = .titlebar
        bottomBar.blendingMode = .withinWindow
        bottomBar.state = .followsWindowActiveState
        bottomBar.translatesAutoresizingMaskIntoConstraints = false

        statusLabel.font = .systemFont(ofSize: 11.5)
        statusLabel.textColor = .secondaryLabelColor
        statusLabel.stringValue = ""
        statusLabel.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)

        let copyImageButton = NSButton(title: "仅复制图片", target: self, action: #selector(handleCopyImageOnly))
        copyImageButton.bezelStyle = .rounded

        let copyTextButton = NSButton(title: "仅复制文本", target: self, action: #selector(handleCopyTextOnly))
        copyTextButton.bezelStyle = .rounded

        let cancelButton = NSButton(title: "取消", target: self, action: #selector(handleCancel))
        cancelButton.bezelStyle = .rounded

        let copyAIButton = NSButton(title: "复制给 AI ⌘↵", target: self, action: #selector(handleCopyForAI))
        copyAIButton.bezelStyle = .rounded
        copyAIButton.keyEquivalent = "" // Handled in AnnotationPanel.performKeyEquivalent so ⌘↵ works in text fields.
        if #available(macOS 11.0, *) {
            copyAIButton.hasDestructiveAction = false
        }
        copyAIButton.contentTintColor = .white
        copyAIButton.bezelColor = .controlAccentColor

        let bottomStack = NSStackView(views: [
            thumbnailChip,
            statusLabel,
            makeFlexSpacer(),
            copyImageButton,
            copyTextButton,
            cancelButton,
            copyAIButton
        ])
        bottomStack.orientation = .horizontal
        bottomStack.alignment = .centerY
        bottomStack.spacing = 8
        bottomStack.edgeInsets = NSEdgeInsets(top: 9, left: 12, bottom: 9, right: 12)
        bottomStack.translatesAutoresizingMaskIntoConstraints = false
        bottomBar.addSubview(bottomStack)
        NSLayoutConstraint.activate([
            bottomStack.topAnchor.constraint(equalTo: bottomBar.topAnchor),
            bottomStack.leadingAnchor.constraint(equalTo: bottomBar.leadingAnchor),
            bottomStack.trailingAnchor.constraint(equalTo: bottomBar.trailingAnchor),
            bottomStack.bottomAnchor.constraint(equalTo: bottomBar.bottomAnchor)
        ])

        contentView.addSubview(canvasView)
        contentView.addSubview(midDivider)
        contentView.addSubview(sidebarView)
        contentView.addSubview(bottomDivider)
        contentView.addSubview(bottomBar)

        NSLayoutConstraint.activate([
            canvasView.topAnchor.constraint(equalTo: contentView.topAnchor),
            canvasView.leadingAnchor.constraint(equalTo: contentView.leadingAnchor),
            canvasView.bottomAnchor.constraint(equalTo: bottomDivider.topAnchor),
            canvasView.widthAnchor.constraint(greaterThanOrEqualToConstant: 460),
            canvasView.heightAnchor.constraint(greaterThanOrEqualToConstant: 360),

            midDivider.topAnchor.constraint(equalTo: contentView.topAnchor),
            midDivider.leadingAnchor.constraint(equalTo: canvasView.trailingAnchor),
            midDivider.bottomAnchor.constraint(equalTo: bottomDivider.topAnchor),
            midDivider.widthAnchor.constraint(equalToConstant: 1),

            sidebarView.topAnchor.constraint(equalTo: contentView.topAnchor),
            sidebarView.leadingAnchor.constraint(equalTo: midDivider.trailingAnchor),
            sidebarView.trailingAnchor.constraint(equalTo: contentView.trailingAnchor),
            sidebarView.bottomAnchor.constraint(equalTo: bottomDivider.topAnchor),
            sidebarView.widthAnchor.constraint(equalToConstant: 310),

            bottomDivider.leadingAnchor.constraint(equalTo: contentView.leadingAnchor),
            bottomDivider.trailingAnchor.constraint(equalTo: contentView.trailingAnchor),
            bottomDivider.bottomAnchor.constraint(equalTo: bottomBar.topAnchor),

            bottomBar.leadingAnchor.constraint(equalTo: contentView.leadingAnchor),
            bottomBar.trailingAnchor.constraint(equalTo: contentView.trailingAnchor),
            bottomBar.bottomAnchor.constraint(equalTo: contentView.bottomAnchor),
            bottomBar.heightAnchor.constraint(equalToConstant: 48)
        ])
    }

    private func makeFlexSpacer() -> NSView {
        let spacer = NSView()
        spacer.translatesAutoresizingMaskIntoConstraints = false
        spacer.setContentHuggingPriority(.init(1), for: .horizontal)
        spacer.setContentCompressionResistancePriority(.init(1), for: .horizontal)
        spacer.heightAnchor.constraint(equalToConstant: 1).isActive = true
        return spacer
    }

    private func wireCallbacks() {
        canvasView.onCreateAnnotation = { [weak self] rawItem in
            guard let self else { return }
            self.recordUndoSnapshot()
            var item = rawItem
            self.enrichMetadata(for: &item)
            self.annotationDocument.annotations.append(item)
            self.selectedID = item.id
            self.syncAllUI(focusID: item.id)
        }

        canvasView.onCreateRedaction = { [weak self] region in
            guard let self else { return }
            self.recordUndoSnapshot()
            self.annotationDocument.redactions.append(region)
            self.syncAllUI()
            self.showTemporaryStatus("已添加马赛克遮挡区域")
        }

        canvasView.onSelectAnnotation = { [weak self] id in
            guard let self else { return }
            self.selectedID = id
            self.syncAllUI()
        }

        canvasView.onWillMoveAnnotation = { [weak self] in
            self?.recordUndoSnapshot()
        }

        canvasView.onDidMoveAnnotation = { [weak self] id, movedItem in
            guard let self,
                  let idx = self.annotationDocument.annotations.firstIndex(where: { $0.id == id }) else { return }
            var updated = movedItem
            self.enrichMetadata(for: &updated)
            self.annotationDocument.annotations[idx] = updated
            self.syncAllUI()
        }

        canvasView.onRequestDeleteSelected = { [weak self] in
            self?.handleDeleteSelected()
        }

        canvasView.onRequestEscape = { [weak self] in
            self?.handleCancel()
        }

        sidebarView.onSelectItem = { [weak self] id in
            guard let self else { return }
            self.selectedID = id
            self.canvasView.selectedAnnotationID = id
            self.syncAllUI()
        }

        sidebarView.onCommentChange = { [weak self] id, text in
            guard let self,
                  let idx = self.annotationDocument.annotations.firstIndex(where: { $0.id == id }) else { return }
            self.annotationDocument.annotations[idx].comment = text
        }

        sidebarView.onDeleteItem = { [weak self] id in
            self?.deleteAnnotation(id: id)
        }

        sidebarView.onGlobalNoteChange = { [weak self] text in
            self?.annotationDocument.globalNote = text
        }

        thumbnailChip.onPrepareFileURL = { [weak self] in
            self?.exportAndPersist(updateHistory: true)
        }
    }

    // MARK: - Vision OCR Enrichment

    func beginOCRIfEnabled() {
        guard config.enableAutoOCR else { return }
        ocrSpinner.startAnimation(nil)
        ocrStatusLabel.stringValue = "OCR 识别中…"

        let image = baseImage
        let logicalSize = annotationDocument.geometry.logicalSize

        Task { [weak self] in
            let blocks = await OCREngine.recognizeTextBlocks(in: image, logicalSize: logicalSize)
            await MainActor.run {
                guard let self else { return }
                self.ocrBlocks = blocks
                self.ocrSpinner.stopAnimation(nil)
                self.ocrStatusLabel.stringValue = blocks.isEmpty ? "" : "已识别 \(blocks.count) 处文字"

                // Backfill OCR text for annotations created before OCR finished.
                var changed = false
                for idx in self.annotationDocument.annotations.indices {
                    if self.annotationDocument.annotations[idx].ocrText == nil {
                        if let matched = OCRMatcher.matchText(for: self.annotationDocument.annotations[idx], in: blocks) {
                            self.annotationDocument.annotations[idx].ocrText = matched
                            changed = true
                        }
                    }
                }
                if changed {
                    self.syncAllUI()
                }
            }
        }
    }

    private func enrichMetadata(for item: inout AnnotationItem) {
        item.srgbColor = ColorSampler.sampleSRGB(
            from: baseImage,
            atLogicalPoint: item.samplePoint,
            geometry: annotationDocument.geometry
        )
        if !ocrBlocks.isEmpty {
            item.ocrText = OCRMatcher.matchText(for: item, in: ocrBlocks)
        }
    }

    // MARK: - State & Undo/Redo

    private func recordUndoSnapshot() {
        let snapshot = AnnotationSnapshot(
            annotations: annotationDocument.annotations,
            redactions: annotationDocument.redactions
        )
        undoStack.recordBeforeMutation(snapshot)
        updateToolbarButtons()
    }

    private func syncAllUI(focusID: UUID? = nil) {
        canvasView.annotations = annotationDocument.annotations
        canvasView.redactions = annotationDocument.redactions
        canvasView.selectedAnnotationID = selectedID
        canvasView.badgeTheme = annotationDocument.badgeTheme

        sidebarView.setHeader(
            sourceContext: annotationDocument.sourceContext,
            geometry: annotationDocument.geometry,
            redactionCount: annotationDocument.redactions.count
        )
        sidebarView.setGlobalNote(annotationDocument.globalNote)
        sidebarView.update(
            annotations: annotationDocument.annotations,
            geometry: annotationDocument.geometry,
            selectedID: selectedID,
            theme: annotationDocument.badgeTheme,
            focusID: focusID
        )
        updateToolbarButtons()
    }

    private func updateToolbarButtons() {
        undoToolbarItem.isEnabled = undoStack.canUndo
        redoToolbarItem.isEnabled = undoStack.canRedo
        deleteToolbarItem.isEnabled = (selectedID != nil)
        clearToolbarItem.isEnabled = !annotationDocument.annotations.isEmpty || !annotationDocument.redactions.isEmpty
    }

    private func deleteAnnotation(id: UUID) {
        guard let idx = annotationDocument.annotations.firstIndex(where: { $0.id == id }) else { return }
        recordUndoSnapshot()
        annotationDocument.annotations.remove(at: idx)
        if selectedID == id {
            selectedID = annotationDocument.annotations.last?.id
        }
        syncAllUI()
    }

    private func selectTool(_ tool: EditorTool) {
        toolSegment.selectedSegment = tool.rawValue
        canvasView.activeTool = tool
    }

    // MARK: - Actions

    @objc private func toolSegmentChanged() {
        guard let tool = EditorTool(rawValue: toolSegment.selectedSegment) else { return }
        canvasView.activeTool = tool
    }

    @objc private func handleUndo() {
        let current = AnnotationSnapshot(annotations: annotationDocument.annotations, redactions: annotationDocument.redactions)
        guard let prev = undoStack.undo(currentState: current) else { return }
        annotationDocument.annotations = prev.annotations
        annotationDocument.redactions = prev.redactions
        if let sid = selectedID, !annotationDocument.annotations.contains(where: { $0.id == sid }) {
            selectedID = annotationDocument.annotations.last?.id
        }
        syncAllUI()
    }

    @objc private func handleRedo() {
        let current = AnnotationSnapshot(annotations: annotationDocument.annotations, redactions: annotationDocument.redactions)
        guard let next = undoStack.redo(currentState: current) else { return }
        annotationDocument.annotations = next.annotations
        annotationDocument.redactions = next.redactions
        if let sid = selectedID, !annotationDocument.annotations.contains(where: { $0.id == sid }) {
            selectedID = annotationDocument.annotations.last?.id
        }
        syncAllUI()
    }

    @objc private func handleDeleteSelected() {
        guard let id = selectedID else { return }
        deleteAnnotation(id: id)
    }

    @objc private func handleClearAll() {
        guard !annotationDocument.annotations.isEmpty || !annotationDocument.redactions.isEmpty else { return }
        recordUndoSnapshot()
        annotationDocument.annotations.removeAll()
        annotationDocument.redactions.removeAll()
        selectedID = nil
        syncAllUI()
    }

    @objc private func handleCopyImageOnly() {
        sidebarView.commitActiveEdits()
        guard let rendered = AnnotationRenderer.render(baseImage: baseImage, document: annotationDocument),
              let pngData = AnnotationRenderer.encodePNG(rendered) else {
            showTemporaryStatus("导出失败")
            return
        }
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.setData(pngData, forType: .png)
        thumbnailChip.updateThumbnail(rendered)
        showTemporaryStatus("已复制标注图 PNG")
    }

    @objc private func handleCopyTextOnly() {
        sidebarView.commitActiveEdits()
        if let savedURL = exportAndPersist(updateHistory: true) {
            annotationDocument.imagePath = savedURL.path
        }
        let markdown = MarkdownPromptGenerator.generate(for: annotationDocument)
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.setString(markdown, forType: .string)
        showTemporaryStatus("已复制 Markdown 文本")
    }

    @objc private func handleCopyForAI() {
        sidebarView.commitActiveEdits()
        guard let savedURL = exportAndPersist(updateHistory: true) else {
            showTemporaryStatus("保存标注图失败")
            return
        }
        annotationDocument.imagePath = savedURL.path
        let markdown = MarkdownPromptGenerator.generate(for: annotationDocument)

        let pb = NSPasteboard.general
        pb.clearContents()
        pb.setString(markdown, forType: .string)

        DistributedNotificationCenter.default().postNotificationName(
            PinpointIPC.historyUpdatedNotification,
            object: nil,
            userInfo: nil,
            deliverImmediately: true
        )

        if config.closeAfterCopyForAI {
            closeAndFinish()
        } else {
            showTemporaryStatus("已复制给 AI 并保存")
        }
    }

    @objc private func handleCancel() {
        closeAndFinish()
    }

    func windowWillClose(_ notification: Notification) {
        onFinish?()
    }

    private func closeAndFinish() {
        window?.orderOut(nil)
        onFinish?()
    }

    // MARK: - Persistence & Export

    private func exportAndPersist(updateHistory: Bool) -> URL? {
        do {
            try storage.ensureDirectoriesExist()
        } catch {
            return nil
        }

        let targetURL = lastSavedFileURL ?? storage.nextCaptureFileURL(at: annotationDocument.createdAt)
        guard let rendered = AnnotationRenderer.render(baseImage: baseImage, document: annotationDocument),
              let pngData = AnnotationRenderer.encodePNG(rendered) else {
            return nil
        }

        do {
            try storage.savePNG(pngData, to: targetURL)
        } catch {
            return nil
        }

        lastSavedFileURL = targetURL
        annotationDocument.imagePath = targetURL.path
        thumbnailChip.updateThumbnail(rendered)

        // Save raw unannotated screenshot once so "重新打开批注" works from history.
        if annotationDocument.rawImagePath == nil, let rawPNG = AnnotationRenderer.encodePNG(baseImage) {
            let rawURL = storage.rawCaptureFileURL(for: annotationDocument.id)
            if (try? storage.savePNG(rawPNG, to: rawURL)) != nil {
                annotationDocument.rawImagePath = rawURL.path
            }
        }

        try? storage.saveDocumentState(annotationDocument)

        if updateHistory {
            let markdown = MarkdownPromptGenerator.generate(for: annotationDocument)
            let entry = CaptureHistoryEntry(
                id: annotationDocument.id,
                createdAt: annotationDocument.createdAt,
                imagePath: targetURL.path,
                rawImagePath: annotationDocument.rawImagePath,
                appName: annotationDocument.sourceContext?.appName ?? "屏幕区域",
                windowTitle: annotationDocument.sourceContext?.windowTitle,
                annotationCount: annotationDocument.annotations.count,
                markdownPrompt: markdown,
                logicalWidth: Int(annotationDocument.geometry.logicalSize.width.rounded()),
                logicalHeight: Int(annotationDocument.geometry.logicalSize.height.rounded()),
                scaleFactor: Double(annotationDocument.geometry.scaleFactor)
            )
            try? storage.appendHistory(entry, maxCount: config.maxRecentHistoryCount)
            if config.autoCleanupPolicy != .never {
                storage.cleanupOldCaptures(policy: config.autoCleanupPolicy)
            }
        }

        return targetURL
    }

    private func showTemporaryStatus(_ message: String) {
        statusLabel.stringValue = message
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.5) { [weak self] in
            if self?.statusLabel.stringValue == message {
                self?.statusLabel.stringValue = ""
            }
        }
    }
}
