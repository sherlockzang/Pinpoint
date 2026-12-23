import AppKit
import CoreGraphics
import PinpointCore

struct SelectionResult: @unchecked Sendable {
    let croppedImage: CGImage
    let geometry: CaptureGeometry
    let sourceContext: SourceWindowContext?
}

@MainActor
final class SelectionOverlayController {
    private var windows: [SelectionOverlayWindow] = []
    private var onComplete: ((SelectionResult) -> Void)?
    private var onCancel: (() -> Void)?
    private var finished = false

    func present(
        displays: [CapturedDisplay],
        windowsInfo: [WindowInfoSnapshot],
        onComplete: @escaping (SelectionResult) -> Void,
        onCancel: @escaping () -> Void
    ) {
        self.onComplete = onComplete
        self.onCancel = onCancel
        self.finished = false

        let screens = NSScreen.screens
        let primaryScreenHeight = screens.first(where: { $0.frame.origin == .zero })?.frame.height
            ?? screens.first?.frame.height
            ?? 0

        for display in displays {
            let targetScreen = screens.first(where: { displayID(of: $0) == display.displayID })
            let appKitFrame = targetScreen?.frame
                ?? CoordinateMapper.quartzRectToAppKit(display.quartzFrame, primaryScreenHeight: primaryScreenHeight)

            let window = SelectionOverlayWindow(
                contentRect: appKitFrame,
                styleMask: [.borderless],
                backing: .buffered,
                defer: false
            )
            window.setFrame(appKitFrame, display: false)
            window.level = .screenSaver
            window.isOpaque = true
            window.hasShadow = false
            window.backgroundColor = .black
            window.animationBehavior = .none
            window.acceptsMouseMovedEvents = true
            window.isReleasedWhenClosed = false
            window.collectionBehavior = [
                .canJoinAllSpaces,
                .fullScreenAuxiliary,
                .stationary,
                .ignoresCycle
            ]

            let view = SelectionOverlayView(
                display: display,
                windowsInfo: windowsInfo,
                frame: NSRect(origin: .zero, size: appKitFrame.size)
            )
            view.onFinishSelection = { [weak self] localTopLeftRect, pickedWindow in
                self?.completeSelection(
                    on: display,
                    localTopLeftRect: localTopLeftRect,
                    pickedWindow: pickedWindow,
                    windowsInfo: windowsInfo
                )
            }
            view.onCancel = { [weak self] in
                self?.cancel()
            }
            window.contentView = view
            window.initialFirstResponder = view
            window.orderFrontRegardless()
            windows.append(window)
        }

        // Keyboard input goes to the display under the pointer.
        let mouse = NSEvent.mouseLocation
        if let active = windows.first(where: { $0.frame.contains(mouse) }) ?? windows.first {
            NSApp.activate(ignoringOtherApps: true)
            active.makeKeyAndOrderFront(nil)
            active.makeFirstResponder(active.contentView)
            if active.frame.contains(mouse) {
                (active.contentView as? SelectionOverlayView)?.updateCursor(at: active.convertPoint(fromScreen: mouse))
            }
        }
        NSCursor.crosshair.push()
    }

    func dismiss() {
        NSCursor.pop()
        for window in windows {
            window.contentView = nil
            window.orderOut(nil)
            window.close()
        }
        windows.removeAll()
    }

    private func completeSelection(
        on display: CapturedDisplay,
        localTopLeftRect: CGRect,
        pickedWindow: WindowInfoSnapshot?,
        windowsInfo: [WindowInfoSnapshot]
    ) {
        guard !finished else { return }
        finished = true

        let cropRect = CoordinateMapper.topLeftRectToPixelCropRect(
            localTopLeftRect,
            displayLogicalSize: display.logicalSize,
            imagePixelSize: CGSize(width: display.image.width, height: display.image.height)
        )

        guard let cropped = display.image.cropping(to: cropRect) else {
            let cancelCB = onCancel
            onComplete = nil
            onCancel = nil
            dismiss()
            cancelCB?()
            return
        }

        let geometry = CaptureGeometry(
            logicalSize: localTopLeftRect.standardized.size,
            pixelSize: CGSize(width: cropped.width, height: cropped.height),
            scaleFactor: display.scaleFactor
        )

        let resolveBundleID: (pid_t) -> String? = { pid in
            NSRunningApplication(processIdentifier: pid)?.bundleIdentifier
        }
        let sourceContext: SourceWindowContext?
        if let pickedWindow {
            sourceContext = WindowContextInspector.sourceContext(
                for: pickedWindow,
                displayID: display.displayID,
                scaleFactor: display.scaleFactor,
                bundleIdentifierResolver: resolveBundleID
            )
        } else {
            sourceContext = WindowContextInspector.detectSourceWindow(
                forSelectionQuartzRect: localTopLeftRect.offsetBy(
                    dx: display.quartzFrame.origin.x,
                    dy: display.quartzFrame.origin.y
                ),
                displayID: display.displayID,
                scaleFactor: display.scaleFactor,
                windows: windowsInfo,
                bundleIdentifierResolver: resolveBundleID
            )
        }

        let callback = onComplete
        onComplete = nil
        onCancel = nil
        dismiss()

        callback?(SelectionResult(
            croppedImage: cropped,
            geometry: geometry,
            sourceContext: sourceContext
        ))
    }

    private func cancel() {
        guard !finished else { return }
        finished = true
        let callback = onCancel
        onComplete = nil
        onCancel = nil
        dismiss()
        callback?()
    }

    private func displayID(of screen: NSScreen) -> CGDirectDisplayID? {
        guard let num = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber else {
            return nil
        }
        return num.uint32Value
    }
}

private final class SelectionOverlayWindow: NSWindow {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { true }
}

/// Fonts used while the pointer moves. They live for the whole process on purpose: creating and releasing
/// the monospaced system font on every frame makes CoreText raise "attempt to insert nil object"
/// after a few hundred frames on macOS 27.4, which used to close the app in the middle of a selection.
@MainActor
private enum OverlayText {
    static let pill = attributes(.monospacedDigitSystemFont(ofSize: 11.5, weight: .semibold), .white)
    static let hex = attributes(.monospacedSystemFont(ofSize: 12, weight: .semibold), .white)
    static let tag = attributes(.systemFont(ofSize: 9, weight: .medium), NSColor.white.withAlphaComponent(0.6))
    static let hint = attributes(.systemFont(ofSize: 12.5, weight: .medium), .white)

    private static func attributes(_ font: NSFont, _ color: NSColor) -> [NSAttributedString.Key: Any] {
        [.font: font, .foregroundColor: color]
    }
}

/// Rounded dark label used for the size readout and the shortcut hint.
@MainActor
private final class PillLayer {
    let layer = CALayer()
    private let textLayer = CATextLayer()
    private let attributes: [NSAttributedString.Key: Any]
    private let padding: CGSize
    private(set) var text = ""

    init(attributes: [NSAttributedString.Key: Any], padding: CGSize, cornerRadius: CGFloat, scale: CGFloat) {
        self.attributes = attributes
        self.padding = padding
        layer.backgroundColor = NSColor.black.withAlphaComponent(0.78).cgColor
        layer.borderColor = NSColor.white.withAlphaComponent(0.18).cgColor
        layer.borderWidth = 0.75
        layer.cornerRadius = cornerRadius
        layer.cornerCurve = .continuous
        textLayer.contentsScale = scale
        layer.addSublayer(textLayer)
        layer.isHidden = true
    }

    func setText(_ newText: String) {
        guard newText != text else { return }
        text = newText
        let string = NSAttributedString(string: newText, attributes: attributes)
        let size = string.size()
        let textSize = CGSize(width: ceil(size.width), height: ceil(size.height))
        textLayer.string = string
        textLayer.frame = CGRect(x: padding.width, y: padding.height, width: textSize.width, height: textSize.height)
        layer.bounds = CGRect(x: 0, y: 0, width: textSize.width + padding.width * 2, height: textSize.height + padding.height * 2)
    }

    func place(at origin: CGPoint) {
        layer.anchorPoint = .zero
        layer.position = CGPoint(x: origin.x.rounded(), y: origin.y.rounded())
    }
}

/// Frozen screenshot plus selection chrome. Everything is a CALayer: the screenshot is uploaded once,
/// and moving the pointer only repositions a few small layers instead of repainting the whole display.
@MainActor
private final class SelectionOverlayView: NSView {
    private static let accent = NSColor(srgbRed: 1.0, green: 0.23, blue: 0.19, alpha: 1.0).cgColor
    private static let dragThreshold: CGFloat = 4
    private static let loupeRadius = 5
    private static let loupeSide: CGFloat = 132
    private static let loupeFooter: CGFloat = 34
    private static let hintText = tr("拖动框选  ·  单击截取窗口  ·  ↩ 整个屏幕  ·  C 复制色值  ·  Esc 取消", "Drag to select  ·  Click a window  ·  ↩ Full screen  ·  C Copy color  ·  Esc Cancel")

    private let display: CapturedDisplay
    private let windowsInfo: [WindowInfoSnapshot]
    private let captureGeometry: CaptureGeometry
    private var trackingArea: NSTrackingArea?

    private var cursorPoint: NSPoint?
    private var dragStart: NSPoint?
    private var dragCurrent: NSPoint?
    private var hovered: (window: WindowInfoSnapshot, rect: CGRect)?
    private var sampledColor = SRGBColor(red: 0, green: 0, blue: 0)
    private var lastSampledPixel: (x: Int, y: Int)?
    private var highlightedRect: CGRect?
    private var isClosing = false

    private let imageLayer = CALayer()
    private let scrimLayer = CAShapeLayer()
    private let verticalLine = CAShapeLayer()
    private let horizontalLine = CAShapeLayer()
    private let selectionLayer = CAShapeLayer()
    private let selectionDashLayer = CAShapeLayer()
    private let handlesLayer = CAShapeLayer()
    private let sizePill: PillLayer
    private let hintPill: PillLayer
    private let loupeLayer = CALayer()
    private let loupeCard = CALayer()
    private let loupePixels = CALayer()
    private let loupeSwatch = CALayer()
    private let loupeHex = CATextLayer()

    /// Reports the selection in top-left points, plus the window when it was picked with a click.
    var onFinishSelection: ((CGRect, WindowInfoSnapshot?) -> Void)?
    var onCancel: (() -> Void)?

    init(display: CapturedDisplay, windowsInfo: [WindowInfoSnapshot], frame: NSRect) {
        self.display = display
        self.windowsInfo = windowsInfo
        self.captureGeometry = CaptureGeometry(
            logicalSize: display.logicalSize,
            pixelSize: CGSize(width: display.image.width, height: display.image.height),
            scaleFactor: display.scaleFactor
        )
        self.sizePill = PillLayer(attributes: OverlayText.pill, padding: CGSize(width: 8, height: 4), cornerRadius: 6, scale: display.scaleFactor)
        self.hintPill = PillLayer(attributes: OverlayText.hint, padding: CGSize(width: 16, height: 9), cornerRadius: 12, scale: display.scaleFactor)
        super.init(frame: frame)
        wantsLayer = true
        layerContentsRedrawPolicy = .never
        withoutAnimation {
            buildLayers()
            refresh()
        }
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    override var acceptsFirstResponder: Bool { true }

    // MARK: - Layers

    private func buildLayers() {
        guard let root = layer else { return }
        let scale = display.scaleFactor

        imageLayer.frame = bounds
        imageLayer.contents = display.image
        imageLayer.contentsGravity = .resize

        scrimLayer.fillColor = NSColor.black.withAlphaComponent(0.34).cgColor
        scrimLayer.fillRule = .evenOdd

        for line in [verticalLine, horizontalLine] {
            line.strokeColor = NSColor.white.withAlphaComponent(0.55).cgColor
            line.lineWidth = 1
            line.lineDashPattern = [4, 3]
        }
        let vertical = CGMutablePath()
        vertical.move(to: .zero)
        vertical.addLine(to: CGPoint(x: 0, y: bounds.height))
        verticalLine.path = vertical
        let horizontal = CGMutablePath()
        horizontal.move(to: .zero)
        horizontal.addLine(to: CGPoint(x: bounds.width, y: 0))
        horizontalLine.path = horizontal

        for shape in [selectionLayer, selectionDashLayer] {
            shape.fillColor = nil
        }
        selectionDashLayer.strokeColor = Self.accent
        selectionDashLayer.lineDashPattern = [5, 4]
        handlesLayer.fillColor = NSColor.white.cgColor
        handlesLayer.strokeColor = NSColor.black.withAlphaComponent(0.45).cgColor
        handlesLayer.lineWidth = 0.75

        hintPill.setText(Self.hintText)
        hintPill.place(at: CGPoint(x: (bounds.width - hintPill.layer.bounds.width) / 2, y: 44))
        buildLoupe(scale: scale)

        let order: [CALayer] = [
            imageLayer, scrimLayer, verticalLine, horizontalLine,
            selectionLayer, selectionDashLayer, handlesLayer,
            hintPill.layer, sizePill.layer, loupeLayer
        ]
        for sublayer in order {
            sublayer.contentsScale = scale
            root.addSublayer(sublayer)
        }
        imageLayer.contentsScale = 1
    }

    private func buildLoupe(scale: CGFloat) {
        let size = CGSize(width: Self.loupeSide, height: Self.loupeSide + Self.loupeFooter)
        let frame = CGRect(origin: .zero, size: size)
        loupeLayer.anchorPoint = .zero
        loupeLayer.bounds = frame
        loupeLayer.shadowPath = CGPath(roundedRect: frame, cornerWidth: 11, cornerHeight: 11, transform: nil)
        loupeLayer.shadowColor = NSColor.black.cgColor
        loupeLayer.shadowOpacity = 0.45
        loupeLayer.shadowRadius = 8
        loupeLayer.shadowOffset = CGSize(width: 0, height: -3)

        loupeCard.frame = frame
        loupeCard.backgroundColor = NSColor(srgbRed: 0.1, green: 0.1, blue: 0.12, alpha: 0.96).cgColor
        loupeCard.borderColor = NSColor.white.withAlphaComponent(0.26).cgColor
        loupeCard.borderWidth = 1
        loupeCard.cornerRadius = 11
        loupeCard.masksToBounds = true
        loupeLayer.addSublayer(loupeCard)

        // Square grid, so one screen pixel is shown as one square cell.
        loupePixels.frame = CGRect(x: 0, y: Self.loupeFooter, width: Self.loupeSide, height: Self.loupeSide)
        loupePixels.magnificationFilter = .nearest
        loupePixels.contentsGravity = .resize
        loupeCard.addSublayer(loupePixels)

        let cell = Self.loupeSide / CGFloat(Self.loupeRadius * 2 + 1)
        let reticle = CAShapeLayer()
        reticle.path = CGPath(
            rect: CGRect(
                x: cell * CGFloat(Self.loupeRadius),
                y: Self.loupeFooter + cell * CGFloat(Self.loupeRadius),
                width: cell,
                height: cell
            ),
            transform: nil
        )
        reticle.fillColor = nil
        reticle.strokeColor = Self.accent
        reticle.lineWidth = 1.5
        reticle.contentsScale = scale
        loupeCard.addSublayer(reticle)

        loupeSwatch.frame = CGRect(x: 10, y: 10, width: 14, height: 14)
        loupeSwatch.cornerRadius = 3.5
        loupeSwatch.borderColor = NSColor.white.withAlphaComponent(0.45).cgColor
        loupeSwatch.borderWidth = 0.75
        loupeCard.addSublayer(loupeSwatch)

        loupeHex.frame = CGRect(x: 30, y: 9, width: 66, height: 16)
        loupeHex.contentsScale = scale
        loupeCard.addSublayer(loupeHex)

        let tag = CATextLayer()
        tag.string = NSAttributedString(string: "sRGB", attributes: OverlayText.tag)
        tag.frame = CGRect(x: Self.loupeSide - 32, y: 11, width: 26, height: 12)
        tag.contentsScale = scale
        loupeCard.addSublayer(tag)
        loupeLayer.isHidden = true
    }

    private func withoutAnimation(_ changes: () -> Void) {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        changes()
        CATransaction.commit()
    }

    // MARK: - Events

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let existing = trackingArea {
            removeTrackingArea(existing)
        }
        let area = NSTrackingArea(
            rect: bounds,
            options: [.mouseMoved, .activeAlways, .mouseEnteredAndExited, .inVisibleRect],
            owner: self,
            userInfo: nil
        )
        addTrackingArea(area)
        trackingArea = area
    }

    override func resetCursorRects() {
        addCursorRect(bounds, cursor: .crosshair)
    }

    override func keyDown(with event: NSEvent) {
        guard !isClosing else { return }
        switch event.keyCode {
        case 53: // Escape
            onCancel?()
        case 36, 76: // Return, Enter
            onFinishSelection?(CGRect(origin: .zero, size: display.logicalSize), nil)
        case 8 where event.modifierFlags.intersection([.command, .control, .option]).isEmpty: // C
            copyColorAndClose()
        default:
            super.keyDown(with: event)
        }
    }

    override func rightMouseDown(with event: NSEvent) {
        onCancel?()
    }

    override func mouseEntered(with event: NSEvent) {
        window?.makeKey()
        window?.makeFirstResponder(self)
        updateCursor(from: event)
    }

    override func mouseExited(with event: NSEvent) {
        guard dragStart == nil else { return }
        cursorPoint = nil
        hovered = nil
        withoutAnimation { refresh() }
    }

    override func mouseMoved(with event: NSEvent) {
        updateCursor(from: event)
    }

    override func mouseDown(with event: NSEvent) {
        guard !isClosing else { return }
        let p = clampedPoint(convert(event.locationInWindow, from: nil))
        updateCursor(at: p)
        dragStart = p
        dragCurrent = p
    }

    override func mouseDragged(with event: NSEvent) {
        guard dragStart != nil else { return }
        let p = clampedPoint(convert(event.locationInWindow, from: nil))
        dragCurrent = p
        updateCursor(at: p)
    }

    override func mouseUp(with event: NSEvent) {
        guard let start = dragStart else { return }
        dragCurrent = clampedPoint(convert(event.locationInWindow, from: nil))
        let selection = activeSelectionRect
        let travelled = hypot((dragCurrent?.x ?? start.x) - start.x, (dragCurrent?.y ?? start.y) - start.y)
        dragStart = nil
        dragCurrent = nil

        if let selection, selection.width >= Self.dragThreshold, selection.height >= Self.dragThreshold {
            onFinishSelection?(topLeft(selection), nil)
        } else if travelled < Self.dragThreshold, let hovered {
            onFinishSelection?(topLeft(hovered.rect), hovered.window)
        } else {
            withoutAnimation { refresh() }
        }
    }

    private func updateCursor(from event: NSEvent) {
        updateCursor(at: clampedPoint(convert(event.locationInWindow, from: nil)))
    }

    func updateCursor(at point: NSPoint) {
        guard !isClosing else { return }
        cursorPoint = point
        let local = CoordinateMapper.appKitLocalPointToTopLeft(point, containerHeight: bounds.height)
        if dragStart == nil {
            hovered = selectableWindow(atLocalTopLeft: local)
        }
        withoutAnimation {
            sampleColor(at: local)
            refresh()
        }
    }

    private func sampleColor(at local: CGPoint) {
        let px = CoordinateMapper.logicalPointToPixel(local, geometry: captureGeometry)
        guard lastSampledPixel?.x != px.x || lastSampledPixel?.y != px.y else { return }
        lastSampledPixel = px
        guard let sampled = ColorSampler.sampleSRGBPatch(
            from: display.image,
            centerPixelX: px.x,
            centerPixelY: px.y,
            radius: Self.loupeRadius
        ) else { return }

        loupePixels.contents = sampled.patchImage
        if sampled.centerColor != sampledColor || loupeHex.string == nil {
            sampledColor = sampled.centerColor
            let rgb = sampledColor.normalizedComponents
            loupeSwatch.backgroundColor = CGColor(srgbRed: rgb.r, green: rgb.g, blue: rgb.b, alpha: 1)
            loupeHex.string = NSAttributedString(string: sampledColor.hex, attributes: OverlayText.hex)
        }
    }

    private func selectableWindow(atLocalTopLeft local: CGPoint) -> (window: WindowInfoSnapshot, rect: CGRect)? {
        let origin = display.quartzFrame.origin
        let global = CGPoint(x: local.x + origin.x, y: local.y + origin.y)
        guard let window = WindowContextInspector.selectableWindow(at: global, in: windowsInfo) else { return nil }
        let localRect = window.bounds.offsetBy(dx: -origin.x, dy: -origin.y)
        let visible = CoordinateMapper.cgRectFromTopLeft(localRect, containerHeight: bounds.height).intersection(bounds)
        guard visible.width >= Self.dragThreshold, visible.height >= Self.dragThreshold else { return nil }
        return (window, visible)
    }

    private func copyColorAndClose() {
        guard cursorPoint != nil else { return }
        isClosing = true
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(sampledColor.hex, forType: .string)
        withoutAnimation {
            hintPill.setText(tr("已复制色值 \(sampledColor.hex)", "Copied \(sampledColor.hex)"))
            hintPill.place(at: CGPoint(x: (bounds.width - hintPill.layer.bounds.width) / 2, y: 44))
            hintPill.layer.isHidden = false
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.7) { [weak self] in
            self?.onCancel?()
        }
    }

    private func clampedPoint(_ p: NSPoint) -> NSPoint {
        NSPoint(
            x: max(0, min(bounds.width, p.x)),
            y: max(0, min(bounds.height, p.y))
        )
    }

    private func topLeft(_ rect: CGRect) -> CGRect {
        CoordinateMapper.appKitLocalRectToTopLeft(rect, containerHeight: bounds.height)
    }

    /// The dragged rectangle once the pointer has moved far enough to not be a click.
    private var activeSelectionRect: CGRect? {
        guard let start = dragStart, let current = dragCurrent else { return nil }
        guard hypot(current.x - start.x, current.y - start.y) >= Self.dragThreshold else { return nil }
        return CGRect(
            x: min(start.x, current.x),
            y: min(start.y, current.y),
            width: abs(current.x - start.x),
            height: abs(current.y - start.y)
        )
    }

    // MARK: - Layout of the chrome

    private func refresh() {
        let selection = activeSelectionRect
        let highlight = selection ?? hovered?.rect
        updateHighlight(highlight, isSelection: selection != nil)
        updateSizePill(selection: selection)
        updateCrosshair(dimmed: selection != nil)
        updateLoupe()
        updateHint(isDragging: selection != nil)
    }

    private func updateHighlight(_ rect: CGRect?, isSelection: Bool) {
        handlesLayer.isHidden = !isSelection
        selectionDashLayer.isHidden = !isSelection
        selectionLayer.lineWidth = isSelection ? 1.5 : 3
        selectionLayer.strokeColor = isSelection
            ? NSColor.white.withAlphaComponent(0.95).cgColor
            : NSColor.controlAccentColor.cgColor
        guard rect != highlightedRect || scrimLayer.path == nil else { return }
        highlightedRect = rect

        let scrim = CGMutablePath()
        scrim.addRect(bounds)
        if let rect { scrim.addRect(rect) }
        scrimLayer.path = scrim

        guard let rect else {
            selectionLayer.path = nil
            selectionDashLayer.path = nil
            handlesLayer.path = nil
            return
        }
        selectionLayer.path = CGPath(rect: rect, transform: nil)
        selectionDashLayer.path = CGPath(rect: rect.insetBy(dx: -1.5, dy: -1.5), transform: nil)
        let handles = CGMutablePath()
        for x in [rect.minX, rect.maxX] {
            for y in [rect.minY, rect.maxY] {
                handles.addRect(CGRect(x: x - 3, y: y - 3, width: 6, height: 6))
            }
        }
        handlesLayer.path = handles
    }

    private func updateSizePill(selection: CGRect?) {
        guard let rect = selection ?? hovered?.rect else {
            sizePill.layer.isHidden = true
            return
        }
        let points = "\(Int(rect.width.rounded())) × \(Int(rect.height.rounded()))"
        let scale = display.scaleFactor
        var text = points + " px"
        if scale > 1.05 {
            text = points + " pt  (\(Int((rect.width * scale).rounded()))×\(Int((rect.height * scale).rounded())) px)"
        }
        if selection == nil, let owner = hovered?.window.ownerName {
            text = "\(owner)  ·  \(points)"
        }
        sizePill.setText(text)
        let size = sizePill.layer.bounds.size

        var y = rect.maxY + 8
        if y + size.height > bounds.height - 8 {
            y = max(8, rect.maxY - size.height - 8)
        }
        let x = max(8, min(bounds.width - size.width - 8, rect.minX))
        sizePill.place(at: CGPoint(x: x, y: y))
        sizePill.layer.isHidden = false
    }

    private func updateCrosshair(dimmed: Bool) {
        guard let cursor = cursorPoint else {
            verticalLine.isHidden = true
            horizontalLine.isHidden = true
            return
        }
        for line in [verticalLine, horizontalLine] {
            line.isHidden = false
            line.opacity = dimmed ? 0.55 : 1
        }
        verticalLine.position = CGPoint(x: cursor.x, y: 0)
        horizontalLine.position = CGPoint(x: 0, y: cursor.y)
    }

    private func updateLoupe() {
        guard let cursor = cursorPoint, loupePixels.contents != nil else {
            loupeLayer.isHidden = true
            return
        }
        let size = loupeLayer.bounds.size
        let gap: CGFloat = 20
        var x = cursor.x + gap
        var y = cursor.y - size.height - gap
        if x + size.width > bounds.width - 10 {
            x = cursor.x - size.width - gap
        }
        if y < 10 {
            y = cursor.y + gap
        }
        loupeLayer.position = CGPoint(
            x: max(10, min(bounds.width - size.width - 10, x)).rounded(),
            y: max(10, min(bounds.height - size.height - 10, y)).rounded()
        )
        loupeLayer.isHidden = false
    }

    /// The hint steps aside while dragging and whenever the pointer needs the space it covers.
    private func updateHint(isDragging: Bool) {
        guard let cursor = cursorPoint, !isDragging else {
            hintPill.layer.isHidden = true
            return
        }
        hintPill.layer.isHidden = hintPill.layer.frame.insetBy(dx: -40, dy: -40).contains(cursor)
    }
}
