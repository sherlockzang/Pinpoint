import AppKit
import CoreGraphics
import PinpointCore

final class AnnotationPanel: NSPanel {
    var onCopyForAIShortcut: (() -> Void)?
    var onToolShortcut: ((EditorTool) -> Void)?
    var onUndoShortcut: (() -> Void)?
    var onRedoShortcut: (() -> Void)?
    var onZoomShortcut: ((ZoomCommand) -> Void)?

    enum ZoomCommand {
        case zoomIn
        case zoomOut
        case fit
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { true }

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        // Caps Lock and the numeric keypad must not disable shortcuts.
        let flags = event.modifierFlags.intersection([.command, .shift, .option, .control])
        let chars = event.charactersIgnoringModifiers ?? ""

        // ⌘ + Enter (or numpad Enter): primary "Copy for AI" action anywhere in the panel.
        if flags == .command && (chars == "\r" || chars == "\u{3}" || event.keyCode == 36 || event.keyCode == 76) {
            onCopyForAIShortcut?()
            return true
        }

        if flags.subtracting(.shift) == .command {
            switch chars {
            case "=", "+": onZoomShortcut?(.zoomIn); return true
            case "-", "_": onZoomShortcut?(.zoomOut); return true
            case "0": onZoomShortcut?(.fit); return true
            default: break
            }
        }

        // While typing, digits are text, and ⌘Z belongs to the text field until it has nothing left to undo.
        // A new annotation focuses its empty comment field, so ⌘Z right after it still removes the annotation.
        let editedText = firstResponder as? NSTextView
        let isRedo = flags.contains(.shift)
        let textOwnsUndo = isRedo ? editedText?.undoManager?.canRedo == true : editedText?.undoManager?.canUndo == true
        if editedText == nil || (chars.lowercased() == "z" && !textOwnsUndo) {
            if flags == .command && chars.lowercased() == "z" {
                onUndoShortcut?()
                return true
            }
            if flags == [.command, .shift] && chars.lowercased() == "z" {
                onRedoShortcut?()
                return true
            }
            if editedText == nil && flags.isEmpty {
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
    /// `nil` until text recognition has finished.
    private var ocrBlocks: [OCRTextBlock]?
    private var selectedID: UUID?
    private var lastNudge: (id: UUID, time: TimeInterval)?

    // Export state
    private let exporter: CaptureExporter
    private var savedFileURL: URL?
    /// The document as last written to disk (or as reopened), used to skip repeated exports.
    private var savedDocument: AnnotationDocument
    private var hasExported = false
    private var isExporting = false
    private var rawPNG: Data?
    private var rawPNGTask: Task<Data?, Never>?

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
        let config = configStore.load()
        self.config = config
        self.savedDocument = document
        self.exporter = CaptureExporter(
            storage: storage,
            maxHistoryCount: config.maxRecentHistoryCount,
            cleanupPolicy: config.autoCleanupPolicy
        )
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
        // NSPanel hides when its app loses focus by default. This app has no Dock icon to bring it back with,
        // so switching away to check something would look like losing the annotations.
        panel.hidesOnDeactivate = false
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
        panel.onZoomShortcut = { [weak self] command in
            switch command {
            case .zoomIn: self?.canvasView.zoomIn()
            case .zoomOut: self?.canvasView.zoomOut()
            case .fit: self?.canvasView.zoomToFit()
            }
        }

        configureToolbar(on: panel)
        buildUI()
        panel.setContentSize(NSSize(width: panelW, height: panelH))
        panel.layoutIfNeeded()
        panel.center()
        wireCallbacks()
        syncAllUI()
        panel.initialFirstResponder = canvasView
        prepareRawPNG()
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
            label: tr("撤销", "Undo"),
            toolTip: tr("撤销 (⌘Z)", "Undo (⌘Z)"),
            action: #selector(handleUndo)
        )
        configureActionToolbarItem(
            redoToolbarItem,
            symbol: "arrow.uturn.forward",
            label: tr("重做", "Redo"),
            toolTip: tr("重做 (⇧⌘Z)", "Redo (⇧⌘Z)"),
            action: #selector(handleRedo)
        )
        configureActionToolbarItem(
            deleteToolbarItem,
            symbol: "trash",
            label: tr("删除", "Delete"),
            toolTip: tr("删除选中的标注或打码 (⌫)", "Delete the selected annotation or redaction (⌫)"),
            action: #selector(handleDeleteSelected)
        )
        configureActionToolbarItem(
            clearToolbarItem,
            symbol: "eraser",
            label: tr("清空", "Clear"),
            toolTip: tr("清空全部标注", "Remove all annotations"),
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
            item.label = tr("工具", "Tools")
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

        let copyImageButton = NSButton(title: tr("仅复制图片", "Copy Image"), target: self, action: #selector(handleCopyImageOnly))
        copyImageButton.bezelStyle = .rounded

        let copyTextButton = NSButton(title: tr("仅复制文本", "Copy Text"), target: self, action: #selector(handleCopyTextOnly))
        copyTextButton.bezelStyle = .rounded

        let cancelButton = NSButton(title: tr("取消", "Cancel"), target: self, action: #selector(handleCancel))
        cancelButton.bezelStyle = .rounded

        let copyAIButton = NSButton(title: tr("复制给 AI ⌘↵", "Copy for AI ⌘↵"), target: self, action: #selector(handleCopyForAI))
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
        canvasView.onCreateAnnotation = { [weak self] item in
            guard let self else { return }
            self.recordUndoSnapshot()
            self.annotationDocument.annotations.append(item)
            self.selectedID = item.id
            self.refreshMetadata()
            self.syncAllUI(focusID: item.id)
        }

        canvasView.onCreateRedaction = { [weak self] region in
            guard let self else { return }
            self.recordUndoSnapshot()
            self.annotationDocument.redactions.append(region)
            self.refreshMetadata()
            self.syncAllUI()
            self.showTemporaryStatus(tr("已打码，导出图和指令里都不会出现这里的内容", "Redacted in both the image and the instructions"))
        }

        canvasView.onSelectAnnotation = { [weak self] id in
            guard let self, self.selectedID != id else { return }
            self.selectedID = id
            self.syncAllUI()
        }

        canvasView.onSelectRedaction = { [weak self] _ in
            self?.updateToolbarButtons()
        }

        canvasView.onWillChangeAnnotation = { [weak self] in
            self?.recordUndoSnapshot()
        }

        canvasView.onDidChangeAnnotation = { [weak self] item in
            self?.commitGeometryChange(of: item)
        }

        canvasView.onNudgeSelected = { [weak self] delta in
            self?.nudgeSelected(by: delta)
        }

        canvasView.onRequestDeleteSelected = { [weak self] in
            self?.handleDeleteSelected()
        }

        canvasView.onRequestEscape = { [weak self] in
            self?.handleCancel()
        }

        canvasView.onZoomChanged = { [weak self] zoom in
            self?.showTemporaryStatus(zoom > 1 ? tr("\(Int((zoom * 100).rounded()))%  ·  ⌘0 适合窗口", "\(Int((zoom * 100).rounded()))%  ·  ⌘0 to fit") : tr("适合窗口", "Fit to window"))
        }

        sidebarView.onSelectItem = { [weak self] id in
            guard let self, self.selectedID != id else { return }
            self.selectedID = id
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

        sidebarView.onFinishTyping = { [weak self] in
            guard let self else { return }
            self.window?.makeFirstResponder(self.canvasView)
        }

        thumbnailChip.onPrepareFileURL = { [weak self] in
            self?.exportForDragging()
        }
    }

    // MARK: - Vision OCR Enrichment

    func beginOCRIfEnabled() {
        guard config.enableAutoOCR else { return }
        ocrSpinner.startAnimation(nil)
        ocrStatusLabel.stringValue = tr("正在识别文字…", "Recognizing text…")

        let image = baseImage
        let logicalSize = annotationDocument.geometry.logicalSize

        Task { [weak self] in
            let blocks = await OCREngine.recognizeTextBlocks(in: image, logicalSize: logicalSize)
            guard let self else { return }
            self.ocrBlocks = blocks
            self.ocrSpinner.stopAnimation(nil)
            self.ocrStatusLabel.stringValue = blocks.isEmpty ? "" : tr("已识别 \(blocks.count) 处文字", "Text found: \(blocks.count)")

            // Fill in annotations created before recognition finished.
            let before = self.annotationDocument.annotations
            self.refreshMetadata()
            if self.annotationDocument.annotations != before {
                self.syncAllUI()
            }
        }
    }

    /// Colour and nearby text follow both the annotations and the redactions, so nothing
    /// that is hidden in the image can still be read from the copied instructions.
    private func refreshMetadata() {
        canvasView.redactions = annotationDocument.redactions
        var items = OCRMatcher.refreshText(
            in: annotationDocument.annotations,
            blocks: ocrBlocks,
            redactions: annotationDocument.redactions
        )
        for index in items.indices {
            items[index].srgbColor = ColorSampler.sampleSRGB(
                from: canvasView.visibleImage,
                atLogicalPoint: items[index].samplePoint,
                geometry: annotationDocument.geometry
            )
        }
        annotationDocument.annotations = items
    }

    // MARK: - State & Undo/Redo

    private var currentSnapshot: AnnotationSnapshot {
        AnnotationSnapshot(annotations: annotationDocument.annotations, redactions: annotationDocument.redactions)
    }

    private func recordUndoSnapshot() {
        undoStack.recordBeforeMutation(currentSnapshot)
        lastNudge = nil
        updateToolbarButtons()
    }

    private func commitGeometryChange(of item: AnnotationItem) {
        guard let idx = annotationDocument.annotations.firstIndex(where: { $0.id == item.id }) else { return }
        var updated = item
        updated.comment = annotationDocument.annotations[idx].comment
        // Text recognised at the old position no longer applies.
        updated.ocrText = nil
        annotationDocument.annotations[idx] = updated
        refreshMetadata()
        syncAllUI()
    }

    private func nudgeSelected(by delta: CGVector) {
        guard let id = selectedID,
              let item = annotationDocument.annotations.first(where: { $0.id == id }) else { return }
        let moved = item.moved(by: delta, within: annotationDocument.geometry.logicalSize)
        guard moved != item else { return }

        // A run of key presses counts as one undo step.
        let now = ProcessInfo.processInfo.systemUptime
        if lastNudge?.id != id || now - (lastNudge?.time ?? 0) > 1 {
            recordUndoSnapshot()
        }
        commitGeometryChange(of: moved)
        lastNudge = (id, now)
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
        deleteToolbarItem.isEnabled = selectedID != nil || canvasView.selectedRedactionID != nil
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
        window?.makeFirstResponder(canvasView)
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
        guard let previous = undoStack.undo(currentState: currentSnapshot) else { return }
        restore(previous)
    }

    @objc private func handleRedo() {
        guard let next = undoStack.redo(currentState: currentSnapshot) else { return }
        restore(next)
    }

    private func restore(_ snapshot: AnnotationSnapshot) {
        let merged = snapshot.keepingComments(from: annotationDocument.annotations)
        annotationDocument.annotations = merged.annotations
        annotationDocument.redactions = merged.redactions
        lastNudge = nil
        if let sid = selectedID, !merged.annotations.contains(where: { $0.id == sid }) {
            selectedID = merged.annotations.last?.id
        }
        refreshMetadata()
        syncAllUI()
        // The field being edited may have just been removed; keep the keyboard on the canvas.
        if !(window?.firstResponder is NSTextView) {
            window?.makeFirstResponder(canvasView)
        }
    }

    @objc private func handleDeleteSelected() {
        if let redactionID = canvasView.selectedRedactionID {
            recordUndoSnapshot()
            annotationDocument.redactions.removeAll { $0.id == redactionID }
            refreshMetadata()
            syncAllUI()
        } else if let id = selectedID {
            deleteAnnotation(id: id)
        }
    }

    @objc private func handleClearAll() {
        guard !annotationDocument.annotations.isEmpty || !annotationDocument.redactions.isEmpty else { return }
        recordUndoSnapshot()
        annotationDocument.annotations.removeAll()
        annotationDocument.redactions.removeAll()
        selectedID = nil
        syncAllUI()
        showTemporaryStatus(tr("已清空，⌘Z 可恢复", "Cleared. ⌘Z to restore"))
    }

    @objc private func handleCopyImageOnly() {
        sidebarView.commitActiveEdits()
        let image = baseImage
        let document = annotationDocument
        showStatus(tr("正在导出…", "Exporting…"))
        Task { [weak self] in
            let png = await Task.detached(priority: .userInitiated) {
                AnnotationRenderer.render(baseImage: image, document: document).flatMap(AnnotationRenderer.encodePNG)
            }.value
            guard let self else { return }
            guard let png else {
                self.showTemporaryStatus(tr("导出失败", "Export failed"))
                return
            }
            let pb = NSPasteboard.general
            pb.clearContents()
            pb.setData(png, forType: .png)
            self.showTemporaryStatus(tr("已复制标注图", "Image copied"))
        }
    }

    @objc private func handleCopyTextOnly() {
        copyInstructions(closeWhenDone: false)
    }

    @objc private func handleCopyForAI() {
        copyInstructions(closeWhenDone: config.closeAfterCopyForAI)
    }

    /// Puts the Markdown on the clipboard and closes the panel right away; the PNG it points to is written
    /// in the background (about 0.1 s for a full Retina screen) and the process exits once that is done.
    private func copyInstructions(closeWhenDone: Bool) {
        guard !isExporting else { return }
        sidebarView.commitActiveEdits()
        let url = reserveFileURL()
        annotationDocument.imagePath = url.path

        let pb = NSPasteboard.general
        pb.clearContents()
        pb.setString(MarkdownPromptGenerator.generate(for: annotationDocument), forType: .string)
        let clipboardVersion = pb.changeCount

        if closeWhenDone { window?.orderOut(nil) }
        export(to: url) { [weak self] succeeded in
            guard let self else { return }
            if succeeded {
                if closeWhenDone {
                    self.onFinish?()
                } else {
                    self.showTemporaryStatus(tr("已复制修改指令，截图已保存", "Instructions copied, image saved"))
                }
                return
            }
            // Never leave instructions on the clipboard that point to a file which does not exist.
            if pb.changeCount == clipboardVersion { pb.clearContents() }
            self.window?.makeKeyAndOrderFront(nil)
            self.presentSaveFailure()
        }
    }

    @objc private func handleCancel() {
        closeAfterConfirmation()
    }

    // MARK: - Closing

    /// True when closing now would throw away annotations that were never exported.
    var hasUnsavedWork: Bool {
        let isEmpty = annotationDocument.annotations.isEmpty
            && annotationDocument.redactions.isEmpty
            && annotationDocument.globalNote.isEmpty
        guard !isEmpty else { return false }
        // Colour and recognised text are derived, so refreshing them on reopen is not an edit.
        func userContent(_ items: [AnnotationItem]) -> [AnnotationItem] {
            items.map { item in
                var plain = item
                plain.srgbColor = nil
                plain.ocrText = nil
                return plain
            }
        }
        return userContent(annotationDocument.annotations) != userContent(savedDocument.annotations)
            || annotationDocument.redactions != savedDocument.redactions
            || annotationDocument.globalNote != savedDocument.globalNote
    }

    private var matchesSavedDocument: Bool {
        annotationDocument.annotations == savedDocument.annotations
            && annotationDocument.redactions == savedDocument.redactions
            && annotationDocument.globalNote == savedDocument.globalNote
    }

    /// Closes the panel, asking first if there is unsaved work.
    func closeAfterConfirmation() {
        guard let window, !isExporting, window.attachedSheet == nil else { return }
        guard hasUnsavedWork else {
            closeAndFinish()
            return
        }
        let alert = NSAlert()
        alert.messageText = tr("放弃这次批注？", "Discard these annotations?")
        alert.informativeText = tr("这些批注还没有复制或导出，关闭后无法找回。", "They have not been copied or exported, and cannot be recovered after closing.")
        alert.addButton(withTitle: tr("继续编辑", "Keep Editing"))
        let discard = alert.addButton(withTitle: tr("放弃", "Discard"))
        discard.hasDestructiveAction = true
        alert.beginSheetModal(for: window) { [weak self] response in
            if response == .alertSecondButtonReturn {
                self?.closeAndFinish()
            }
        }
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        closeAfterConfirmation()
        return false
    }

    private func closeAndFinish() {
        window?.orderOut(nil)
        onFinish?()
    }

    // MARK: - Persistence & Export

    /// Encoding the untouched screenshot takes as long as the annotated one, so start as soon as the panel opens.
    private func prepareRawPNG() {
        guard annotationDocument.rawImagePath == nil else { return }
        let image = baseImage
        let task = Task.detached(priority: .utility) { AnnotationRenderer.encodePNG(image) }
        rawPNGTask = task
        Task { [weak self] in
            let data = await task.value
            self?.rawPNG = data
        }
    }

    private func reserveFileURL() -> URL {
        if let savedFileURL { return savedFileURL }
        let url = storage.nextCaptureFileURL(at: annotationDocument.createdAt)
        savedFileURL = url
        return url
    }

    private func export(to url: URL, completion: @escaping (Bool) -> Void) {
        if hasExported && matchesSavedDocument {
            completion(true)
            return
        }
        isExporting = true
        let image = baseImage
        let document = annotationDocument
        let exporter = exporter
        let rawTask = rawPNGTask
        Task { [weak self] in
            let result = await Task.detached(priority: .userInitiated) { () -> CaptureExporter.Result? in
                let raw = document.rawImagePath == nil ? await rawTask?.value : nil
                return try? exporter.export(baseImage: image, document: document, to: url, rawPNG: raw)
            }.value
            guard let self else { return }
            self.isExporting = false
            if let result { self.adopt(result) }
            completion(result != nil)
        }
    }

    /// Dragging needs the file to exist before the drag starts, so this one waits.
    private func exportForDragging() -> URL? {
        guard !isExporting else { return nil }
        sidebarView.commitActiveEdits()
        let url = reserveFileURL()
        if hasExported && matchesSavedDocument { return url }
        guard let result = try? exporter.export(baseImage: baseImage, document: annotationDocument, to: url, rawPNG: rawPNG) else {
            presentSaveFailure()
            return nil
        }
        adopt(result)
        return url
    }

    /// Takes over the saved paths. Edits made while the export was running stay untouched.
    private func adopt(_ result: CaptureExporter.Result) {
        annotationDocument.imagePath = result.document.imagePath
        annotationDocument.rawImagePath = result.document.rawImagePath
        savedDocument = result.document
        hasExported = true
        rawPNG = nil
        rawPNGTask = nil
        thumbnailChip.updateThumbnail(result.renderedImage)
    }

    private func presentSaveFailure() {
        guard let window else { return }
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = tr("截图没有保存成功", "The screenshot could not be saved")
        alert.informativeText = tr("请检查保存目录是否可写、磁盘空间是否足够：\n\(storage.capturesDirectory.path)", "Check that this folder is writable and the disk has enough space:\n\(storage.capturesDirectory.path)")
        alert.addButton(withTitle: tr("好", "OK"))
        alert.beginSheetModal(for: window)
    }

    private func showStatus(_ message: String) {
        statusLabel.stringValue = message
    }

    private func showTemporaryStatus(_ message: String) {
        showStatus(message)
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.5) { [weak self] in
            if self?.statusLabel.stringValue == message {
                self?.statusLabel.stringValue = ""
            }
        }
    }
}
