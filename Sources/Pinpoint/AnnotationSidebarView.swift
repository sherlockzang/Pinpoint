import AppKit
import PinpointCore

@MainActor
final class AnnotationSidebarView: NSView {
    private let headerLabel = NSTextField(wrappingLabelWithString: "")
    private let metaSummaryLabel = NSTextField(labelWithString: "")
    private let scrollView = NSScrollView()
    private let rowsStack = NSStackView()
    private let emptyHintLabel = NSTextField(wrappingLabelWithString: "点击左侧图片添加编号标注\n支持单点、框选、箭头和马赛克打码")
    private let globalNoteField = NSTextField()

    private var rowViewsByID: [UUID: AnnotationRowView] = [:]
    private var currentTheme: BadgeColorTheme = .vermilion

    var onSelectItem: ((UUID) -> Void)?
    var onCommentChange: ((UUID, String) -> Void)?
    var onDeleteItem: ((UUID) -> Void)?
    var onGlobalNoteChange: ((String) -> Void)?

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

        metaSummaryLabel.font = .monospacedDigitSystemFont(ofSize: 10.5, weight: .regular)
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
        emptyHintLabel.textColor = .tertiaryLabelColor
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

        let noteTitle = NSTextField(labelWithString: "整体补充说明（可选）")
        noteTitle.font = .systemFont(ofSize: 10.5, weight: .medium)
        noteTitle.textColor = .secondaryLabelColor

        globalNoteField.placeholderString = "例如：保持深色模式对比度与现有间距风格"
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
            headerLabel.stringValue = "屏幕区域截图"
        }
        var summary = "\(Int(geometry.logicalSize.width.rounded()))×\(Int(geometry.logicalSize.height.rounded())) pt · @\(geometry.scaleLabel)"
        if redactionCount > 0 {
            summary += " · \(redactionCount) 处打码"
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
        currentTheme = theme
        emptyHintLabel.isHidden = !annotations.isEmpty

        // Reuse existing row views when IDs match so typing keeps focus seamlessly.
        let existingIDs = rowsStack.arrangedSubviews.compactMap { ($0 as? AnnotationRowView)?.annotationID }
        let newIDs = annotations.map(\.id)

        if existingIDs == newIDs {
            for (index, item) in annotations.enumerated() {
                if let row = rowViewsByID[item.id] {
                    row.configure(
                        number: index + 1,
                        item: item,
                        geometry: geometry,
                        theme: theme,
                        isSelected: item.id == selectedID
                    )
                }
            }
        } else {
            for view in rowsStack.arrangedSubviews {
                rowsStack.removeArrangedSubview(view)
                view.removeFromSuperview()
            }
            rowViewsByID.removeAll()

            for (index, item) in annotations.enumerated() {
                let row = AnnotationRowView(annotationID: item.id)
                row.configure(
                    number: index + 1,
                    item: item,
                    geometry: geometry,
                    theme: theme,
                    isSelected: item.id == selectedID
                )
                row.onSelect = { [weak self] id in
                    self?.onSelectItem?(id)
                }
                row.onCommentChange = { [weak self] id, text in
                    self?.onCommentChange?(id, text)
                }
                row.onDelete = { [weak self] id in
                    self?.onDeleteItem?(id)
                }
                rowsStack.addArrangedSubview(row)
                row.widthAnchor.constraint(equalTo: rowsStack.widthAnchor, constant: -20).isActive = true
                rowViewsByID[item.id] = row
            }
        }

        if let focusID, let row = rowViewsByID[focusID] {
            layoutSubtreeIfNeeded()
            row.scrollToVisible(row.bounds.insetBy(dx: 0, dy: -12))
            row.focusCommentField()
        }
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
    private let ocrLabel = NSTextField(wrappingLabelWithString: "")

    var onSelect: ((UUID) -> Void)?
    var onCommentChange: ((UUID, String) -> Void)?
    var onDelete: ((UUID) -> Void)?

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
        layer?.borderWidth = 1.0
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

        deleteButton.image = NSImage(systemSymbolName: "xmark", accessibilityDescription: "删除标注")
        deleteButton.isBordered = false
        deleteButton.bezelStyle = .inline
        deleteButton.contentTintColor = .secondaryLabelColor
        deleteButton.target = self
        deleteButton.action = #selector(handleDelete)

        topRow.addArrangedSubview(badgeView)
        topRow.addArrangedSubview(kindLabel)
        topRow.addArrangedSubview(makeRowSpacer())
        topRow.addArrangedSubview(deleteButton)

        commentField.placeholderString = "输入修改意见（如：主按钮圆角改为 8px）"
        commentField.font = .systemFont(ofSize: 12)
        commentField.bezelStyle = .roundedBezel
        commentField.delegate = self
        commentField.focusRingType = .default

        let metaRow = NSStackView()
        metaRow.orientation = .horizontal
        metaRow.alignment = .centerY
        metaRow.spacing = 5

        coordsLabel.font = .monospacedDigitSystemFont(ofSize: 10, weight: .regular)
        coordsLabel.textColor = .secondaryLabelColor

        colorSwatch.wantsLayer = true
        colorSwatch.layer?.cornerRadius = 3
        colorSwatch.layer?.borderWidth = 0.5
        colorSwatch.layer?.borderColor = NSColor.separatorColor.cgColor
        colorSwatch.translatesAutoresizingMaskIntoConstraints = false
        NSLayoutConstraint.activate([
            colorSwatch.widthAnchor.constraint(equalToConstant: 10),
            colorSwatch.heightAnchor.constraint(equalToConstant: 10)
        ])

        hexLabel.font = .monospacedSystemFont(ofSize: 10, weight: .medium)
        hexLabel.textColor = .secondaryLabelColor

        metaRow.addArrangedSubview(coordsLabel)
        metaRow.addArrangedSubview(makeRowSpacer())
        metaRow.addArrangedSubview(colorSwatch)
        metaRow.addArrangedSubview(hexLabel)

        ocrLabel.font = .systemFont(ofSize: 10.5)
        ocrLabel.textColor = .tertiaryLabelColor
        ocrLabel.lineBreakMode = .byTruncatingTail
        ocrLabel.maximumNumberOfLines = 1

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

        if let color = item.srgbColor {
            let c = color.normalizedComponents
            colorSwatch.isHidden = false
            hexLabel.isHidden = false
            colorSwatch.layer?.backgroundColor = NSColor(srgbRed: c.r, green: c.g, blue: c.b, alpha: 1.0).cgColor
            hexLabel.stringValue = color.hex
        } else {
            colorSwatch.isHidden = true
            hexLabel.isHidden = true
        }

        if let ocr = item.ocrText?.trimmingCharacters(in: .whitespacesAndNewlines), !ocr.isEmpty {
            ocrLabel.isHidden = false
            ocrLabel.stringValue = "OCR: \"\(ocr)\""
        } else {
            ocrLabel.isHidden = true
        }

        if isSelected {
            layer?.backgroundColor = NSColor.labelColor.withAlphaComponent(0.075).cgColor
            layer?.borderColor = NSColor.controlAccentColor.withAlphaComponent(0.55).cgColor
        } else {
            layer?.backgroundColor = NSColor.labelColor.withAlphaComponent(0.035).cgColor
            layer?.borderColor = NSColor.separatorColor.withAlphaComponent(0.35).cgColor
        }
    }

    func focusCommentField() {
        window?.makeFirstResponder(commentField)
    }

    override func mouseDown(with event: NSEvent) {
        onSelect?(annotationID)
        super.mouseDown(with: event)
    }

    func controlTextDidBeginEditing(_ obj: Notification) {
        onSelect?(annotationID)
    }

    func controlTextDidChange(_ obj: Notification) {
        onCommentChange?(annotationID, commentField.stringValue)
    }

    @objc private func handleDelete() {
        onDelete?(annotationID)
    }
}

@MainActor
private final class NumberBadgeView: NSView {
    private var number = 1
    private var color: NSColor = .systemRed

    private func makeRowSpacer() -> NSView {
        let spacer = NSView()
        spacer.translatesAutoresizingMaskIntoConstraints = false
        spacer.setContentHuggingPriority(.init(1), for: .horizontal)
        spacer.setContentCompressionResistancePriority(.init(1), for: .horizontal)
        spacer.heightAnchor.constraint(equalToConstant: 1).isActive = true
        return spacer
    }

    func configure(number: Int, color: NSColor) {
        self.number = number
        self.color = color
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        color.setFill()
        NSBezierPath(ovalIn: bounds).fill()

        let text = "\(number)"
        let attrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: number >= 10 ? 9.5 : 11, weight: .bold),
            .foregroundColor: NSColor.white
        ]
        let str = NSAttributedString(string: text, attributes: attrs)
        let sz = str.size()
        str.draw(at: NSPoint(x: (bounds.width - sz.width) / 2, y: (bounds.height - sz.height) / 2))
    }
}
