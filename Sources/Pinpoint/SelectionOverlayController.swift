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
            window.setFrame(appKitFrame, display: true)
            window.level = .screenSaver
            window.isOpaque = true
            window.hasShadow = false
            window.backgroundColor = .black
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
                frame: NSRect(origin: .zero, size: appKitFrame.size)
            )
            view.onFinishSelection = { [weak self] localTopLeftRect in
                self?.completeSelection(
                    on: display,
                    localTopLeftRect: localTopLeftRect,
                    windowsInfo: windowsInfo
                )
            }
            view.onCancel = { [weak self] in
                self?.cancel()
            }
            window.contentView = view
            window.orderFrontRegardless()
            windows.append(window)
        }

        if let first = windows.first {
            first.makeKeyAndOrderFront(nil)
            NSApp.activate(ignoringOtherApps: true)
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

        let globalQuartzRect = CGRect(
            x: display.quartzFrame.origin.x + localTopLeftRect.minX,
            y: display.quartzFrame.origin.y + localTopLeftRect.minY,
            width: localTopLeftRect.width,
            height: localTopLeftRect.height
        )

        let sourceContext = WindowContextInspector.detectSourceWindow(
            forSelectionQuartzRect: globalQuartzRect,
            displayID: display.displayID,
            scaleFactor: display.scaleFactor,
            windows: windowsInfo,
            bundleIdentifierResolver: { pid in
                NSRunningApplication(processIdentifier: pid)?.bundleIdentifier
            }
        )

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

@MainActor
private final class SelectionOverlayView: NSView {
    private let display: CapturedDisplay
    private var trackingArea: NSTrackingArea?

    private var cursorPoint: NSPoint?
    private var dragStart: NSPoint?
    private var dragCurrent: NSPoint?
    private var cachedLoupePatch: CGImage?
    private var cachedLoupeHex: String = "#000000"
    private var cachedLoupeColor: SRGBColor = SRGBColor(red: 0, green: 0, blue: 0)
    private var lastSampledPixel: (x: Int, y: Int)?

    var onFinishSelection: ((CGRect) -> Void)?
    var onCancel: (() -> Void)?

    init(display: CapturedDisplay, frame: NSRect) {
        self.display = display
        super.init(frame: frame)
        wantsLayer = true
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    override var acceptsFirstResponder: Bool { true }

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

    override func keyDown(with event: NSEvent) {
        if event.keyCode == 53 { // Escape
            onCancel?()
            return
        }
        super.keyDown(with: event)
    }

    override func rightMouseDown(with event: NSEvent) {
        onCancel?()
    }

    override func mouseEntered(with event: NSEvent) {
        window?.makeKey()
        updateCursor(from: event)
    }

    override func mouseExited(with event: NSEvent) {
        if dragStart == nil {
            cursorPoint = nil
            needsDisplay = true
        }
    }

    override func mouseMoved(with event: NSEvent) {
        updateCursor(from: event)
    }

    override func mouseDown(with event: NSEvent) {
        let p = clampedPoint(convert(event.locationInWindow, from: nil))
        dragStart = p
        dragCurrent = p
        updateCursor(at: p)
    }

    override func mouseDragged(with event: NSEvent) {
        let p = clampedPoint(convert(event.locationInWindow, from: nil))
        dragCurrent = p
        updateCursor(at: p)
    }

    override func mouseUp(with event: NSEvent) {
        guard let start = dragStart else { return }
        let end = clampedPoint(convert(event.locationInWindow, from: nil))
        dragStart = nil
        dragCurrent = nil

        let appKitRect = CGRect(
            x: min(start.x, end.x),
            y: min(start.y, end.y),
            width: abs(end.x - start.x),
            height: abs(end.y - start.y)
        )

        if appKitRect.width >= 4 && appKitRect.height >= 4 {
            let topLeftRect = CoordinateMapper.appKitLocalRectToTopLeft(
                appKitRect,
                containerHeight: bounds.height
            )
            onFinishSelection?(topLeftRect)
        } else {
            needsDisplay = true
        }
    }

    private func updateCursor(from event: NSEvent) {
        let p = clampedPoint(convert(event.locationInWindow, from: nil))
        updateCursor(at: p)
    }

    private func updateCursor(at point: NSPoint) {
        cursorPoint = point
        let topLeft = CoordinateMapper.appKitLocalPointToTopLeft(point, containerHeight: bounds.height)
        let geom = CaptureGeometry(
            logicalSize: display.logicalSize,
            pixelSize: CGSize(width: display.image.width, height: display.image.height),
            scaleFactor: display.scaleFactor
        )
        let px = CoordinateMapper.logicalPointToPixel(topLeft, geometry: geom)
        if lastSampledPixel?.x != px.x || lastSampledPixel?.y != px.y {
            lastSampledPixel = px
            if let sampled = ColorSampler.sampleSRGBPatch(
                from: display.image,
                centerPixelX: px.x,
                centerPixelY: px.y,
                radius: 5
            ) {
                cachedLoupePatch = sampled.patchImage
                cachedLoupeColor = sampled.centerColor
                cachedLoupeHex = sampled.centerColor.hex
            }
        }
        needsDisplay = true
    }

    private func clampedPoint(_ p: NSPoint) -> NSPoint {
        NSPoint(
            x: max(0, min(bounds.width, p.x)),
            y: max(0, min(bounds.height, p.y))
        )
    }

    private var activeSelectionRect: CGRect? {
        guard let start = dragStart, let current = dragCurrent else { return nil }
        let r = CGRect(
            x: min(start.x, current.x),
            y: min(start.y, current.y),
            width: abs(current.x - start.x),
            height: abs(current.y - start.y)
        )
        return (r.width >= 1 || r.height >= 1) ? r : nil
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let ctx = NSGraphicsContext.current?.cgContext else { return }

        // 1. Frozen screenshot background
        ctx.draw(display.image, in: bounds)

        // 2. Dimmed scrim with cutout for active selection
        let scrimPath = CGMutablePath()
        scrimPath.addRect(bounds)
        if let sel = activeSelectionRect {
            scrimPath.addRect(sel)
        }
        ctx.saveGState()
        ctx.addPath(scrimPath)
        ctx.setFillColor(NSColor.black.withAlphaComponent(0.32).cgColor)
        ctx.fillPath(using: .evenOdd)
        ctx.restoreGState()

        // 3. Crosshair lines (before drag or subtly during drag)
        if let cursor = cursorPoint {
            ctx.saveGState()
            ctx.setStrokeColor(NSColor.white.withAlphaComponent(activeSelectionRect == nil ? 0.55 : 0.30).cgColor)
            ctx.setLineWidth(1.0)
            ctx.setLineDash(phase: 0, lengths: [4, 3])
            ctx.move(to: CGPoint(x: cursor.x, y: 0))
            ctx.addLine(to: CGPoint(x: cursor.x, y: bounds.height))
            ctx.move(to: CGPoint(x: 0, y: cursor.y))
            ctx.addLine(to: CGPoint(x: bounds.width, y: cursor.y))
            ctx.strokePath()
            ctx.restoreGState()
        }

        // 4. Selection border, corner handles, and live dimension pill
        if let sel = activeSelectionRect {
            ctx.saveGState()
            ctx.setStrokeColor(NSColor.white.withAlphaComponent(0.95).cgColor)
            ctx.setLineWidth(1.5)
            ctx.stroke(sel)

            ctx.setStrokeColor(NSColor(srgbRed: 1.0, green: 0.23, blue: 0.19, alpha: 1.0).cgColor)
            ctx.setLineWidth(1.0)
            ctx.setLineDash(phase: 0, lengths: [5, 4])
            ctx.stroke(sel.insetBy(dx: -1.5, dy: -1.5))
            ctx.restoreGState()

            // Corner handles
            let handleSize: CGFloat = 6
            let corners = [
                CGPoint(x: sel.minX, y: sel.minY),
                CGPoint(x: sel.maxX, y: sel.minY),
                CGPoint(x: sel.minX, y: sel.maxY),
                CGPoint(x: sel.maxX, y: sel.maxY)
            ]
            ctx.saveGState()
            ctx.setFillColor(NSColor.white.cgColor)
            ctx.setStrokeColor(NSColor.black.withAlphaComponent(0.45).cgColor)
            ctx.setLineWidth(0.75)
            for c in corners {
                let hr = CGRect(x: c.x - handleSize / 2, y: c.y - handleSize / 2, width: handleSize, height: handleSize)
                ctx.fill(hr)
                ctx.stroke(hr)
            }
            ctx.restoreGState()

            drawDimensionHUD(for: sel)
        }

        // 5. Magnifier loupe + live sRGB Hex readout near cursor
        if let cursor = cursorPoint, let patch = cachedLoupePatch {
            drawMagnifierLoupe(near: cursor, patch: patch, color: cachedLoupeColor, hex: cachedLoupeHex)
        }
    }

    private func drawDimensionHUD(for sel: CGRect) {
        let lw = Int(sel.width.rounded())
        let lh = Int(sel.height.rounded())
        let scale = display.scaleFactor
        let pw = Int((sel.width * scale).rounded())
        let ph = Int((sel.height * scale).rounded())
        let labelText = scale > 1.05 ? "\(lw) × \(lh) pt  (\(pw)×\(ph) px)" : "\(lw) × \(lh) px"

        let attrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.monospacedDigitSystemFont(ofSize: 11.5, weight: .semibold),
            .foregroundColor: NSColor.white
        ]
        let str = NSAttributedString(string: labelText, attributes: attrs)
        let size = str.size()
        let padX: CGFloat = 8
        let padY: CGFloat = 4
        let pillW = size.width + padX * 2
        let pillH = size.height + padY * 2

        var pillX = sel.minX
        var pillY = sel.maxY + 8
        if pillY + pillH > bounds.height - 8 {
            pillY = max(8, sel.maxY - pillH - 8)
        }
        if pillX + pillW > bounds.width - 8 {
            pillX = bounds.width - pillW - 8
        }
        pillX = max(8, pillX)

        let pillRect = CGRect(x: pillX, y: pillY, width: pillW, height: pillH)
        let path = NSBezierPath(roundedRect: pillRect, xRadius: 6, yRadius: 6)
        NSColor.black.withAlphaComponent(0.78).setFill()
        path.fill()
        NSColor.white.withAlphaComponent(0.18).setStroke()
        path.lineWidth = 0.75
        path.stroke()

        str.draw(at: NSPoint(x: pillX + padX, y: pillY + padY))
    }

    private func drawMagnifierLoupe(near cursor: NSPoint, patch: CGImage, color: SRGBColor, hex: String) {
        guard let ctx = NSGraphicsContext.current?.cgContext else { return }

        let loupeW: CGFloat = 132
        let gridH: CGFloat = 99
        let footerH: CGFloat = 34
        let totalH = gridH + footerH
        let offset: CGFloat = 20

        var x = cursor.x + offset
        var y = cursor.y - totalH - offset
        if x + loupeW > bounds.width - 10 {
            x = cursor.x - loupeW - offset
        }
        if y < 10 {
            y = cursor.y + offset
        }
        x = max(10, min(bounds.width - loupeW - 10, x))
        y = max(10, min(bounds.height - totalH - 10, y))

        let cardRect = CGRect(x: x, y: y, width: loupeW, height: totalH)
        let gridRect = CGRect(x: x, y: y + footerH, width: loupeW, height: gridH)

        // Outer shadow & dark backing
        ctx.saveGState()
        let cardPath = CGPath(roundedRect: cardRect, cornerWidth: 10, cornerHeight: 10, transform: nil)
        ctx.setShadow(offset: CGSize(width: 0, height: -3), blur: 10, color: NSColor.black.withAlphaComponent(0.45).cgColor)
        ctx.addPath(cardPath)
        ctx.setFillColor(NSColor(srgbRed: 0.1, green: 0.1, blue: 0.12, alpha: 0.96).cgColor)
        ctx.fillPath()
        ctx.restoreGState()

        // Clip inside card
        ctx.saveGState()
        ctx.addPath(cardPath)
        ctx.clip()

        // Magnified nearest-neighbor pixel patch (11x11 -> loupeW x gridH)
        ctx.saveGState()
        ctx.interpolationQuality = .none
        ctx.draw(patch, in: gridRect)
        ctx.restoreGState()

        // Center pixel reticle
        let cellW = loupeW / 11.0
        let cellH = gridH / 11.0
        let centerCell = CGRect(x: gridRect.minX + cellW * 5.0, y: gridRect.minY + cellH * 5.0, width: cellW, height: cellH)
        ctx.setStrokeColor(NSColor(srgbRed: 1.0, green: 0.23, blue: 0.19, alpha: 0.95).cgColor)
        ctx.setLineWidth(1.5)
        ctx.stroke(centerCell)

        // Footer divider
        ctx.setStrokeColor(NSColor.white.withAlphaComponent(0.14).cgColor)
        ctx.setLineWidth(1.0)
        ctx.move(to: CGPoint(x: x, y: y + footerH))
        ctx.addLine(to: CGPoint(x: x + loupeW, y: y + footerH))
        ctx.strokePath()

        // Color swatch + sRGB Hex text + hint
        let swatchRect = CGRect(x: x + 9, y: y + 10, width: 14, height: 14)
        let swatchPath = CGPath(roundedRect: swatchRect, cornerWidth: 3.5, cornerHeight: 3.5, transform: nil)
        let rgb = color.normalizedComponents
        ctx.addPath(swatchPath)
        ctx.setFillColor(NSColor(srgbRed: rgb.r, green: rgb.g, blue: rgb.b, alpha: 1.0).cgColor)
        ctx.fillPath()
        ctx.addPath(swatchPath)
        ctx.setStrokeColor(NSColor.white.withAlphaComponent(0.45).cgColor)
        ctx.setLineWidth(0.75)
        ctx.strokePath()

        let hexAttrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.monospacedSystemFont(ofSize: 11.5, weight: .semibold),
            .foregroundColor: NSColor.white
        ]
        NSAttributedString(string: hex, attributes: hexAttrs).draw(at: NSPoint(x: x + 28, y: y + 10))

        let tagAttrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: 8.5, weight: .medium),
            .foregroundColor: NSColor.white.withAlphaComponent(0.55)
        ]
        NSAttributedString(string: "sRGB", attributes: tagAttrs).draw(at: NSPoint(x: x + loupeW - 30, y: y + 12))

        ctx.restoreGState()

        // Border stroke
        ctx.saveGState()
        ctx.addPath(cardPath)
        ctx.setStrokeColor(NSColor.white.withAlphaComponent(0.24).cgColor)
        ctx.setLineWidth(1.0)
        ctx.strokePath()
        ctx.restoreGState()
    }
}
