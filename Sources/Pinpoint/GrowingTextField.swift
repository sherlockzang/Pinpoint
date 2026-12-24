import AppKit

/// A wrapping text field that is always as tall as its text.
/// The system's rounded text field stays one line high whatever it contains, so a second line pushes the first one
/// out of view. This one draws the same rounded shape itself and can grow.
@MainActor
final class GrowingTextField: NSTextField {
    /// Longer text scrolls inside the field. `nil` means no limit.
    private let maximumLines: Int?
    private var measuredWidth: CGFloat = 0
    private lazy var measuringCell: NSTextFieldCell? = cell?.copy() as? NSTextFieldCell

    override static var cellClass: AnyClass? {
        get { RoundedTextFieldCell.self }
        set {}
    }

    init(maximumLines: Int? = nil) {
        self.maximumLines = maximumLines
        super.init(frame: .zero)
        font = .systemFont(ofSize: 12)
        isBezeled = false
        isBordered = false
        drawsBackground = false
        usesSingleLineMode = false
        lineBreakMode = .byWordWrapping
        cell?.wraps = true
        cell?.isScrollable = false
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    /// Borderless fields hang 2 pt over each side by default, to line up their text. This one has an outline to line up.
    override var alignmentRectInsets: NSEdgeInsets { NSEdgeInsets() }

    override var stringValue: String {
        didSet { invalidateIntrinsicContentSize() }
    }

    override var intrinsicContentSize: NSSize {
        let base = super.intrinsicContentSize
        guard bounds.width > 0 else { return base }
        // While typing, the text lives in the field editor. This includes characters an input method is still composing.
        let text = currentEditor()?.string ?? stringValue
        var height = max(base.height, height(of: text))
        if let maximumLines {
            height = min(height, self.height(of: Array(repeating: "A", count: maximumLines).joined(separator: "\n")))
        }
        return NSSize(width: NSView.noIntrinsicMetric, height: ceil(height))
    }

    private func height(of text: String) -> CGFloat {
        guard let measuringCell, !text.isEmpty else { return 0 }
        // A trailing line break starts a new line that has no characters to measure yet.
        measuringCell.stringValue = text.hasSuffix("\n") ? text + " " : text
        return measuringCell.cellSize(forBounds: NSRect(x: 0, y: 0, width: bounds.width, height: .greatestFiniteMagnitude)).height
    }

    override func layout() {
        super.layout()
        if measuredWidth != bounds.width {
            measuredWidth = bounds.width
            invalidateIntrinsicContentSize()
        }
    }

    override func textDidChange(_ notification: Notification) {
        super.textDidChange(notification)
        invalidateIntrinsicContentSize()
        window?.layoutIfNeeded()
        revealCaret()
    }

    /// Growing can push the line being typed below the visible part of the sidebar, or of the field at its line limit.
    /// The text system only reports the visible part of the caret, so its line is measured from the text before it.
    private func revealCaret() {
        guard let editor = currentEditor() as? NSTextView else { return }
        let selection = editor.selectedRange()
        editor.scrollRangeToVisible(selection)
        let textBefore = (editor.string as NSString).substring(to: selection.upperBound)
        let lineHeight = super.intrinsicContentSize.height
        let bottom = max(lineHeight, height(of: textBefore))
        scrollToVisible(NSRect(x: 0, y: bottom - lineHeight, width: 1, height: lineHeight).insetBy(dx: 0, dy: -10))
    }
}

/// Looks like `.roundedBezel`, but its height is free.
private final class RoundedTextFieldCell: NSTextFieldCell {
    private static let cornerRadius: CGFloat = 6

    // Same text position as the system's field: one 15 pt line in a 22 pt high field.
    override func drawingRect(forBounds rect: NSRect) -> NSRect {
        NSRect(x: rect.minX + 9, y: rect.minY + 3, width: max(0, rect.width - 18), height: max(0, rect.height - 7))
    }

    override func cellSize(forBounds rect: NSRect) -> NSSize {
        let text = super.cellSize(forBounds: drawingRect(forBounds: rect))
        return NSSize(width: text.width + 18, height: text.height + 7)
    }

    // Without a system bezel the editor would cover the whole field, so give it the text area.
    override func edit(withFrame rect: NSRect, in controlView: NSView, editor: NSText, delegate: Any?, event: NSEvent?) {
        super.edit(withFrame: drawingRect(forBounds: rect), in: controlView, editor: editor, delegate: delegate, event: event)
    }

    override func select(withFrame rect: NSRect, in controlView: NSView, editor: NSText, delegate: Any?, start: Int, length: Int) {
        super.select(withFrame: drawingRect(forBounds: rect), in: controlView, editor: editor, delegate: delegate, start: start, length: length)
    }

    override func draw(withFrame cellFrame: NSRect, in controlView: NSView) {
        let isDark = controlView.effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
        let contrast: CGFloat = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast ? 0.45 : 0
        let line = NSColor(white: isDark ? 1 : 0, alpha: 1)

        // The outline is a little stronger along the bottom edge.
        let edge = cellFrame.insetBy(dx: 0.5, dy: 0)
        let body = NSRect(x: edge.minX + 0.5, y: edge.minY + 0.5, width: edge.width - 1, height: edge.height - 1.5)
        let outline = Self.shape(edge, radius: Self.cornerRadius)
        outline.append(Self.shape(body, radius: Self.cornerRadius - 0.5))
        outline.windingRule = .evenOdd
        let side = line.withAlphaComponent((isDark ? 0.14 : 0.07) + contrast)
        let bottom = line.withAlphaComponent((isDark ? 0.25 : 0.16) + contrast)
        NSGradient(colorsAndLocations: (side, 0), (side, 1 - 4 / max(cellFrame.height, 5)), (bottom, 1))?
            .draw(in: outline, angle: controlView.isFlipped ? 90 : -90)

        NSColor(white: 1, alpha: isDark ? 0.062 : 1).setFill()
        Self.shape(body, radius: Self.cornerRadius - 0.5).fill()
        drawInterior(withFrame: cellFrame, in: controlView)
    }

    override func drawFocusRingMask(withFrame cellFrame: NSRect, in controlView: NSView) {
        Self.shape(cellFrame.insetBy(dx: 0.5, dy: 0), radius: Self.cornerRadius).fill()
    }

    private static func shape(_ rect: NSRect, radius: CGFloat) -> NSBezierPath {
        NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius)
    }
}
