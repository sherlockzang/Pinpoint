import AppKit
import PinpointCore

@MainActor
final class AnnotationSidebarView: NSView {
    private let headerLabel = NSTextField(wrappingLabelWithString: "")
    private let metaSummaryLabel = NSTextField(labelWithString: "")
    private let scrollView = NSScrollView()
    private let rowsStack = NSStackView()
    private let emptyHintLabel = NSTextField(wrappingLabelWithString: tr("在截图上点击或拖动来添加批注\n\n1 单点   2 框选   3 箭头   4 打码\n写完意见按 ↩ 回到画布，⌘↩ 复制给 AI", "Click or drag on the screenshot to annotate\n\n1 Pin   2 Box   3 Arrow   4 Redact\n↩ returns to the canvas, ⌘↩ copies for AI"))
    private let globalNoteField = NSTextField()

    private var rowViewsByID: [UUID: AnnotationRowView] = [:]
    private var lastSelectedID: UUID?

    var onSelectItem: ((UUID) -> Void)?
    var onCommentChange: ((UUID, String) -> Void)?
    var onDeleteItem: ((UUID) -> Void)?
    var onGlobalNoteChange: ((String) -> Void)?
    /// ↩ or Esc in a text field: hand the keyboard back to the canvas.
    var onFinishTyping: (() -> Void)?

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        buildUI()
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    private func buildUI() {
        wantsLayer = true

        let bgEffect = NSVisualEffectView()
        bgEffect.material = .sidebar
        bgEffect.blendingMode = .withinWindow
        bgEffect.state = .followsWindowActiveState
        bgEffect.translatesAutoresizingMaskIntoConstraints = false
        addSubview(bgEffect)
        NSLayoutConstraint.activate([
            bgEffect.topAnchor.constraint(equalTo: topAnchor),
            bgEffect.leadingAnchor.constraint(equalTo: leadingAnchor),
            bgEffect.trailingAnchor.constraint(equalTo: trailingAnchor),
            bgEffect.bottomAnchor.constraint(equalTo: bottomAnchor)
        ])

        let headerBox = NSStackView()
        headerBox.orientation = .vertical
        headerBox.alignment = .leading
        headerBox.spacing = 2
        headerBox.translatesAutoresizingMaskIntoConstraints = false
        headerBox.edgeInsets = NSEdgeInsets(top: 10, left: 12, bottom: 8, right: 12)
        headerBox.setContentHuggingPriority(.required, for: .vertical)

        headerLabel.font = .systemFont(ofSize: 12.5, weight: .semibold)
        headerLabel.lineBreakMode = .byTruncatingTail
        headerLabel.maximumNumberOfLines = 1
        headerLabel.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)

        metaSummaryLabel.font = .monospacedDigitSystemFont(ofSize: 11, weight: .regular)
        metaSummaryLabel.textColor = .secondaryLabelColor

        headerBox.addArrangedSubview(headerLabel)
        headerBox.addArrangedSubview(metaSummaryLabel)
        headerLabel.widthAnchor.constraint(equalTo: headerBox.widthAnchor, constant: -24).isActive = true

        let topDivider = NSBox()
        topDivider.boxType = .separator
        topDivider.translatesAutoresizingMaskIntoConstraints = false

        // Scrollable annotation rows
        rowsStack.orientation = .vertical
        rowsStack.alignment = .leading
        rowsStack.spacing = 8
        rowsStack.edgeInsets = NSEdgeInsets(top: 10, left: 10, bottom: 10, right: 10)
        rowsStack.translatesAutoresizingMaskIntoConstraints = false

        let docView = FlippedContainerView()
        docView.translatesAutoresizingMaskIntoConstraints = false
        docView.addSubview(rowsStack)

        NSLayoutConstraint.activate([
            rowsStack.topAnchor.constraint(equalTo: docView.topAnchor),
            rowsStack.leadingAnchor.constraint(equalTo: docView.leadingAnchor),
            rowsStack.trailingAnchor.constraint(equalTo: docView.trailingAnchor),
            rowsStack.bottomAnchor.constraint(equalTo: docView.bottomAnchor)
        ])

        scrollView.documentView = docView
        scrollView.hasVerticalScroller = true
        scrollView.autohidesScrollers = true
        scrollView.drawsBackground = false
        scrollView.borderType = .noBorder
        scrollView.translatesAutoresizingMaskIntoConstraints = false
        scrollView.setContentHuggingPriority(.init(1), for: .vertical)
        scrollView.setContentCompressionResistancePriority(.defaultLow, for: .vertical)

        NSLayoutConstraint.activate([
            docView.topAnchor.constraint(equalTo: scrollView.contentView.topAnchor),
            docView.leadingAnchor.constraint(equalTo: scrollView.contentView.leadingAnchor),
            docView.trailingAnchor.constraint(equalTo: scrollView.contentView.trailingAnchor),
            docView.widthAnchor.constraint(equalTo: scrollView.contentView.widthAnchor)
        ])

        emptyHintLabel.alignment = .center
        emptyHintLabel.font = .systemFont(ofSize: 12)
        emptyHintLabel.textColor = .secondaryLabelColor
        emptyHintLabel.translatesAutoresizingMaskIntoConstraints = false

        let bottomDivider = NSBox()
        bottomDivider.boxType = .separator
        bottomDivider.translatesAutoresizingMaskIntoConstraints = false

        let noteContainer = NSStackView()
        noteContainer.orientation = .vertical
        noteContainer.alignment = .leading
        noteContainer.spacing = 4
        noteContainer.edgeInsets = NSEdgeInsets(top: 8, left: 10, bottom: 10, right: 10)
        noteContainer.translatesAutoresizingMaskIntoConstraints = false
        noteContainer.setContentHuggingPriority(.required, for: .vertical)

        let noteTitle = NSTextField(labelWithString: tr("整体补充说明（可选）", "Overall note (optional)"))
        noteTitle.font = .systemFont(ofSize: 11, weight: .medium)
        noteTitle.textColor = .secondaryLabelColor

        globalNoteField.placeholderString = tr("例如：保持深色模式对比度与现有间距风格", "e.g. Keep the current spacing and contrast")
        globalNoteField.font = .systemFont(ofSize: 12)
        globalNoteField.bezelStyle = .roundedBezel
        globalNoteField.delegate = self
        globalNoteField.translatesAutoresizingMaskIntoConstraints = false

        noteContainer.addArrangedSubview(noteTitle)
        noteContainer.addArrangedSubview(globalNoteField)
        globalNoteField.widthAnchor.constraint(equalTo: noteContainer.widthAnchor, constant: -20).isActive = true

        addSubview(headerBox)
        addSubview(topDivider)
        addSubview(scrollView)
        addSubview(emptyHintLabel)
        addSubview(bottomDivider)
        addSubview(noteContainer)

        NSLayoutConstraint.activate([
            headerBox.topAnchor.constraint(equalTo: topAnchor),
            headerBox.leadingAnchor.constraint(equalTo: leadingAnchor),
            headerBox.trailingAnchor.constraint(equalTo: trailingAnchor),

            topDivider.topAnchor.constraint(equalTo: headerBox.bottomAnchor),
            topDivider.leadingAnchor.constraint(equalTo: leadingAnchor),
            topDivider.trailingAnchor.constraint(equalTo: trailingAnchor),

            scrollView.topAnchor.constraint(equalTo: topDivider.bottomAnchor),
            scrollView.leadingAnchor.constraint(equalTo: leadingAnchor),
            scrollView.trailingAnchor.constraint(equalTo: trailingAnchor),
            scrollView.bottomAnchor.constraint(equalTo: bottomDivider.topAnchor),
            scrollView.heightAnchor.constraint(greaterThanOrEqualToConstant: 240),

            emptyHintLabel.centerXAnchor.constraint(equalTo: scrollView.centerXAnchor),
            emptyHintLabel.centerYAnchor.constraint(equalTo: scrollView.centerYAnchor),
            emptyHintLabel.leadingAnchor.constraint(greaterThanOrEqualTo: scrollView.leadingAnchor, constant: 16),
            emptyHintLabel.trailingAnchor.constraint(lessThanOrEqualTo: scrollView.trailingAnchor, constant: -16),

            bottomDivider.leadingAnchor.constraint(equalTo: leadingAnchor),
            bottomDivider.trailingAnchor.constraint(equalTo: trailingAnchor),
            bottomDivider.bottomAnchor.constraint(equalTo: noteContainer.topAnchor),

            noteContainer.leadingAnchor.constraint(equalTo: leadingAnchor),
            noteContainer.trailingAnchor.constraint(equalTo: trailingAnchor),
            noteContainer.bottomAnchor.constraint(equalTo: bottomAnchor)
        ])
    }

    func setHeader(sourceContext: SourceWindowContext?, geometry: CaptureGeometry, redactionCount: Int) {
        if let ctx = sourceContext {
            headerLabel.stringValue = ctx.shortSummary
        } else {
            headerLabel.stringValue = tr("屏幕区域截图", "Screen area")
        }
        var summary = "\(Int(geometry.logicalSize.width.rounded()))×\(Int(geometry.logicalSize.height.rounded())) pt · @\(geometry.scaleLabel)"
        if redactionCount > 0 {
            summary += tr(" · \(redactionCount) 处打码", " · \(redactionCount) redacted")
        }
        metaSummaryLabel.stringValue = summary
    }

    func setGlobalNote(_ note: String) {
        if globalNoteField.stringValue != note {
            globalNoteField.stringValue = note
        }
    }

    func update(
        annotations: [AnnotationItem],
        geometry: CaptureGeometry,
        selectedID: UUID?,
        theme: BadgeColorTheme,
        focusID: UUID? = nil
    ) {
        emptyHintLabel.isHidden = !annotations.isEmpty

        // Keep existing rows in place so the field being edited never loses focus or scroll position.
        let currentIDs = Set(annotations.map(\.id))
        for (id, row) in rowViewsByID where !currentIDs.contains(id) {
            rowsStack.removeArrangedSubview(row)
            row.removeFromSuperview()
            rowViewsByID[id] = nil
        }
        for (index, item) in annotations.enumerated() {
            let row = rowViewsByID[item.id] ?? makeRow(for: item.id)
            let arranged = rowsStack.arrangedSubviews
            if index >= arranged.count || arranged[index] !== row {
                let isNew = row.superview == nil
                rowsStack.insertArrangedSubview(row, at: index)
                if isNew {
                    row.widthAnchor.constraint(equalTo: rowsStack.widthAnchor, constant: -20).isActive = true
                }
            }
            row.configure(
                number: index + 1,
                item: item,
                geometry: geometry,
                theme: theme,
                isSelected: item.id == selectedID
            )
        }

        let selectionChanged = selectedID != lastSelectedID
        lastSelectedID = selectedID
        if let focusID, let row = rowViewsByID[focusID] {
            layoutSubtreeIfNeeded()
            row.scrollToVisible(row.bounds.insetBy(dx: 0, dy: -12))
            row.focusCommentField()
        } else if selectionChanged, let selectedID, let row = rowViewsByID[selectedID] {
            layoutSubtreeIfNeeded()
            row.scrollToVisible(row.bounds.insetBy(dx: 0, dy: -12))
        }
    }

    private func makeRow(for id: UUID) -> AnnotationRowView {
        let row = AnnotationRowView(annotationID: id)
        row.onSelect = { [weak self] id in
            self?.onSelectItem?(id)
        }
        row.onCommentChange = { [weak self] id, text in
            self?.onCommentChange?(id, text)
        }
        row.onDelete = { [weak self] id in
            self?.onDeleteItem?(id)
        }
        row.onFinishTyping = { [weak self] in
            self?.onFinishTyping?()
        }
        rowViewsByID[id] = row
        return row
    }

    func commitActiveEdits() {
        window?.makeFirstResponder(nil)
    }
}

extension AnnotationSidebarView: NSTextFieldDelegate {
    func controlTextDidChange(_ obj: Notification) {
        if (obj.object as? NSTextField) === globalNoteField {
            onGlobalNoteChange?(globalNoteField.stringValue)
        }
    }

    func control(_ control: NSControl, textView: NSTextView, doCommandBy commandSelector: Selector) -> Bool {
        guard TypingExit.matches(commandSelector) else { return false }
        onFinishTyping?()
        return true
    }
}

/// Keys that end typing. Input methods consume ↩ and Esc themselves while composing Chinese text.
private enum TypingExit {
    static func matches(_ selector: Selector) -> Bool {
        selector == #selector(NSResponder.insertNewline(_:)) || selector == #selector(NSResponder.cancelOperation(_:))
    }
}

private final class FlippedContainerView: NSView {
    override var isFlipped: Bool { true }
}

@MainActor
private final class AnnotationRowView: NSView, NSTextFieldDelegate {
    let annotationID: UUID

    private let badgeView = NumberBadgeView()
    private let kindLabel = NSTextField(labelWithString: "")
    private let deleteButton = NSButton()
    private let commentField = NSTextField()
    private let coordsLabel = NSTextField(labelWithString: "")
    private let colorSwatch = NSView()
    private let hexLabel = NSTextField(labelWithString: "")
    private let ocrLabel = NSTextField(labelWithString: "")
    private var isSelected = false
    private var swatchColor: SRGBColor?

    var onSelect: ((UUID) -> Void)?
    var onCommentChange: ((UUID, String) -> Void)?
    var onDelete: ((UUID) -> Void)?
    var onFinishTyping: (() -> Void)?

    init(annotationID: UUID) {
        self.annotationID = annotationID
        super.init(frame: .zero)
        buildUI()
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    private func buildUI() {
        wantsLayer = true
        layer?.cornerRadius = 10
        layer?.cornerCurve = .continuous
        translatesAutoresizingMaskIntoConstraints = false

        let topRow = NSStackView()
        topRow.orientation = .horizontal
        topRow.alignment = .centerY
        topRow.spacing = 6

        badgeView.translatesAutoresizingMaskIntoConstraints = false
        NSLayoutConstraint.activate([
            badgeView.widthAnchor.constraint(equalToConstant: 20),
            badgeView.heightAnchor.constraint(equalToConstant: 20)
        ])

        kindLabel.font = .systemFont(ofSize: 11, weight: .semibold)
        kindLabel.textColor = .secondaryLabelColor

        deleteButton.image = NSImage(systemSymbolName: "xmark", accessibilityDescription: tr("删除标注", "Delete annotation"))
        deleteButton.isBordered = false
        deleteButton.bezelStyle = .inline
        deleteButton.contentTintColor = .secondaryLabelColor
        deleteButton.toolTip = tr("删除这条批注", "Delete this annotation")
        deleteButton.target = self
        deleteButton.action = #selector(handleDelete)

        topRow.addArrangedSubview(badgeView)
        topRow.addArrangedSubview(kindLabel)
        topRow.addArrangedSubview(makeRowSpacer())
        topRow.addArrangedSubview(deleteButton)

        commentField.placeholderString = tr("写下修改意见，如：圆角改为 8px", "What should change? e.g. 8px corners")
        commentField.font = .systemFont(ofSize: 12)
        commentField.bezelStyle = .roundedBezel
        commentField.delegate = self
        commentField.focusRingType = .default

        let metaRow = NSStackView()
        metaRow.orientation = .horizontal
        metaRow.alignment = .centerY
        metaRow.spacing = 5

        coordsLabel.font = .monospacedDigitSystemFont(ofSize: 11, weight: .regular)
        coordsLabel.textColor = .secondaryLabelColor

        colorSwatch.wantsLayer = true
        colorSwatch.layer?.cornerRadius = 3
        colorSwatch.layer?.borderWidth = 0.5
        colorSwatch.translatesAutoresizingMaskIntoConstraints = false
        NSLayoutConstraint.activate([
            colorSwatch.widthAnchor.constraint(equalToConstant: 10),
            colorSwatch.heightAnchor.constraint(equalToConstant: 10)
        ])

        hexLabel.font = .monospacedSystemFont(ofSize: 11, weight: .medium)
        hexLabel.isSelectable = true
        hexLabel.toolTip = tr("采样点的 sRGB 色值，可选中复制", "sRGB color at the sampled point. Select to copy")
        hexLabel.textColor = .secondaryLabelColor

        metaRow.addArrangedSubview(coordsLabel)
        metaRow.addArrangedSubview(makeRowSpacer())
        metaRow.addArrangedSubview(colorSwatch)
        metaRow.addArrangedSubview(hexLabel)

        ocrLabel.font = .systemFont(ofSize: 11)
        ocrLabel.textColor = .secondaryLabelColor
        ocrLabel.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        ocrLabel.lineBreakMode = .byTruncatingTail

        let stack = NSStackView(views: [topRow, commentField, metaRow, ocrLabel])
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 5
        stack.edgeInsets = NSEdgeInsets(top: 8, left: 9, bottom: 8, right: 9)
        stack.translatesAutoresizingMaskIntoConstraints = false

        addSubview(stack)
        NSLayoutConstraint.activate([
            stack.topAnchor.constraint(equalTo: topAnchor),
            stack.leadingAnchor.constraint(equalTo: leadingAnchor),
            stack.trailingAnchor.constraint(equalTo: trailingAnchor),
            stack.bottomAnchor.constraint(equalTo: bottomAnchor),
            topRow.widthAnchor.constraint(equalTo: stack.widthAnchor, constant: -18),
            commentField.widthAnchor.constraint(equalTo: stack.widthAnchor, constant: -18),
            metaRow.widthAnchor.constraint(equalTo: stack.widthAnchor, constant: -18),
            ocrLabel.widthAnchor.constraint(equalTo: stack.widthAnchor, constant: -18)
        ])
    }

    private func makeRowSpacer() -> NSView {
        let spacer = NSView()
        spacer.translatesAutoresizingMaskIntoConstraints = false
        spacer.setContentHuggingPriority(.init(1), for: .horizontal)
        spacer.setContentCompressionResistancePriority(.init(1), for: .horizontal)
        spacer.heightAnchor.constraint(equalToConstant: 1).isActive = true
        return spacer
    }

    func configure(
        number: Int,
        item: AnnotationItem,
        geometry: CaptureGeometry,
        theme: BadgeColorTheme,
        isSelected: Bool
    ) {
        let rgb = theme.rgb
        let themeColor = NSColor(srgbRed: rgb.r, green: rgb.g, blue: rgb.b, alpha: 1.0)
        badgeView.configure(number: number, color: themeColor)
        kindLabel.stringValue = "\(item.kind.displayName) #\(number)"

        if commentField.stringValue != item.comment && window?.firstResponder !== commentField.currentEditor() {
            commentField.stringValue = item.comment
        }

        switch item.kind {
        case .pin:
            let pct = CoordinateMapper.relativePercent(for: item.point, in: geometry.logicalSize)
            coordsLabel.stringValue = String(
                format: "(%d, %d) · %.0f%%, %.0f%%",
                Int(item.point.x.rounded()),
                Int(item.point.y.rounded()),
                pct.xPercent,
                pct.yPercent
            )
        case .box:
            let r = item.rect
            coordsLabel.stringValue = String(
                format: "(%d, %d) · %d×%d pt",
                Int(r.minX.rounded()),
                Int(r.minY.rounded()),
                Int(r.width.rounded()),
                Int(r.height.rounded())
            )
        case .arrow:
            let pct = CoordinateMapper.relativePercent(for: item.point, in: geometry.logicalSize)
            coordsLabel.stringValue = String(
                format: "→ (%d, %d) · %.0f%%, %.0f%%",
                Int(item.point.x.rounded()),
                Int(item.point.y.rounded()),
                pct.xPercent,
                pct.yPercent
            )
        }

        colorSwatch.isHidden = item.srgbColor == nil
        hexLabel.isHidden = item.srgbColor == nil
        hexLabel.stringValue = item.srgbColor?.hex ?? ""

        if let ocr = item.ocrText?.trimmingCharacters(in: .whitespacesAndNewlines), !ocr.isEmpty {
            ocrLabel.isHidden = false
            ocrLabel.stringValue = tr("附近文字「\(ocr)」", "Text: “\(ocr)”")
            ocrLabel.toolTip = ocr
        } else {
            ocrLabel.isHidden = true
        }

        if self.isSelected != isSelected || swatchColor != item.srgbColor {
            self.isSelected = isSelected
            swatchColor = item.srgbColor
            needsDisplay = true
        }
    }

    // Layer colours are resolved here so they follow light / dark mode changes while the panel is open.
    override var wantsUpdateLayer: Bool { true }

    override func updateLayer() {
        let surface = SurfaceColors(for: effectiveAppearance)
        let accent = NSColor.controlAccentColor
        layer?.borderWidth = isSelected ? 1.5 : 0.5
        layer?.borderColor = isSelected ? accent.cgColor : surface.border
        layer?.backgroundColor = isSelected ? accent.withAlphaComponent(0.12).cgColor : surface.fill
        colorSwatch.layer?.borderColor = surface.border
        if let rgb = swatchColor?.normalizedComponents {
            colorSwatch.layer?.backgroundColor = CGColor(srgbRed: rgb.r, green: rgb.g, blue: rgb.b, alpha: 1)
        }
    }

    func focusCommentField() {
        window?.makeFirstResponder(commentField)
    }

    override func mouseDown(with event: NSEvent) {
        onSelect?(annotationID)
    }

    override var mouseDownCanMoveWindow: Bool { false }

    func controlTextDidBeginEditing(_ obj: Notification) {
        onSelect?(annotationID)
    }

    func controlTextDidChange(_ obj: Notification) {
        onCommentChange?(annotationID, commentField.stringValue)
    }

    func control(_ control: NSControl, textView: NSTextView, doCommandBy commandSelector: Selector) -> Bool {
        guard TypingExit.matches(commandSelector) else { return false }
        onFinishTyping?()
        return true
    }

    @objc private func handleDelete() {
        onDelete?(annotationID)
    }
}

@MainActor
private final class NumberBadgeView: NSView {
    private static let font = NSFont.systemFont(ofSize: 11, weight: .bold)
    private static let compactFont = NSFont.systemFont(ofSize: 9.5, weight: .bold)

    private var number = 0
    private var color: NSColor = .systemRed

    func configure(number: Int, color: NSColor) {
        guard number != self.number || color != self.color else { return }
        self.number = number
        self.color = color
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        color.setFill()
        NSBezierPath(ovalIn: bounds).fill()

        let text = "\(number)"
        let attrs: [NSAttributedString.Key: Any] = [
            .font: number >= 10 ? Self.compactFont : Self.font,
            .foregroundColor: NSColor.white
        ]
        let str = NSAttributedString(string: text, attributes: attrs)
        let sz = str.size()
        str.draw(at: NSPoint(x: (bounds.width - sz.width) / 2, y: (bounds.height - sz.height) / 2))
    }
}
