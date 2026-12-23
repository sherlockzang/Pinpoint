import AppKit
import CoreGraphics
import PinpointCore

enum EditorTool: Int, CaseIterable {
    case pin = 0
    case box = 1
    case arrow = 2
    case mosaic = 3

    var displayName: String {
        switch self {
        case .pin: return "单点"
        case .box: return "框选"
        case .arrow: return "箭头"
        case .mosaic: return "打码"
        }
    }

    var symbolName: String {
        switch self {
        case .pin: return "mappin"
        case .box: return "rectangle.dashed"
        case .arrow: return "arrow.up.right"
        case .mosaic: return "checkerboard.rectangle"
        }
    }
}

@MainActor
final class AnnotationCanvasView: NSView {
    private let baseImage: CGImage
    private var redactedPreviewImage: CGImage
    let geometry: CaptureGeometry

    var activeTool: EditorTool = .pin {
        didSet {
            updateCursor()
            needsDisplay = true
        }
    }

    var badgeTheme: BadgeColorTheme = .vermilion {
        didSet { needsDisplay = true }
    }

    var annotations: [AnnotationItem] = [] {
        didSet { needsDisplay = true }
    }

    var redactions: [RedactionRegion] = [] {
        didSet {
            rebuildRedactedPreview()
            needsDisplay = true
        }
    }

    var selectedAnnotationID: UUID? {
        didSet { needsDisplay = true }
    }

    // Callbacks to AnnotationEditorController
    var onCreateAnnotation: ((AnnotationItem) -> Void)?
    var onCreateRedaction: ((RedactionRegion) -> Void)?
    var onSelectAnnotation: ((UUID?) -> Void)?
    var onWillMoveAnnotation: (() -> Void)?
    var onDidMoveAnnotation: ((UUID, AnnotationItem) -> Void)?
    var onRequestDeleteSelected: (() -> Void)?
    var onRequestEscape: (() -> Void)?

    // Drag states
    private enum DragMode {
        case none
        case creating(startLogical: CGPoint, currentLogical: CGPoint)
        case movingPin(id: UUID, grabOffset: CGPoint)
        case movingBox(id: UUID, grabOffset: CGPoint)
        case movingArrow(id: UUID, kind: ArrowHandle, originalTip: CGPoint, originalTail: CGPoint, startLogical: CGPoint)
    }

    private enum ArrowHandle {
        case whole
        case tip
        case tail
    }

    private var dragMode: DragMode = .none

    init(baseImage: CGImage, geometry: CaptureGeometry, badgeTheme: BadgeColorTheme) {
        self.baseImage = baseImage
        self.redactedPreviewImage = baseImage
        self.geometry = geometry
        self.badgeTheme = badgeTheme
        super.init(frame: .zero)
        wantsLayer = true
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    override var acceptsFirstResponder: Bool { true }

    private func rebuildRedactedPreview() {
        if redactions.isEmpty {
            redactedPreviewImage = baseImage
        } else {
            redactedPreviewImage = AnnotationRenderer.renderRedactedPreview(
                baseImage: baseImage,
                geometry: geometry,
                redactions: redactions
            ) ?? baseImage
        }
    }

    /// Computes aspect-fit image rect inside view bounds (AppKit bottom-left origin).
    private var displayedImageRect: CGRect {
        let padding: CGFloat = 14
        let avail = bounds.insetBy(dx: padding, dy: padding)
        guard avail.width > 10, avail.height > 10 else { return .zero }

        let imgW = max(1, geometry.logicalSize.width)
        let imgH = max(1, geometry.logicalSize.height)
        let fitScale = min(avail.width / imgW, avail.height / imgH, 1.5)

        let drawW = imgW * fitScale
        let drawH = imgH * fitScale
        let x = avail.minX + (avail.width - drawW) * 0.5
        let y = avail.minY + (avail.height - drawH) * 0.5
        return CGRect(x: x, y: y, width: drawW, height: drawH)
    }

    private func viewPointToLogical(_ viewPoint: NSPoint, clamp: Bool = true) -> CGPoint {
        let imgRect = displayedImageRect
        guard imgRect.width > 0, imgRect.height > 0 else { return .zero }

        let nx = (viewPoint.x - imgRect.minX) / imgRect.width
        let nyBottom = (viewPoint.y - imgRect.minY) / imgRect.height
        let nyTop = 1.0 - nyBottom

        var lx = nx * geometry.logicalSize.width
        var ly = nyTop * geometry.logicalSize.height
        if clamp {
            lx = max(0, min(geometry.logicalSize.width, lx))
            ly = max(0, min(geometry.logicalSize.height, ly))
        }
        return CGPoint(x: lx, y: ly)
    }

    private func logicalToViewPoint(_ logical: CGPoint) -> CGPoint {
        let imgRect = displayedImageRect
        let nx = logical.x / max(1, geometry.logicalSize.width)
        let nyTop = logical.y / max(1, geometry.logicalSize.height)
        return CGPoint(
            x: imgRect.minX + nx * imgRect.width,
            y: imgRect.maxY - nyTop * imgRect.height
        )
    }

    private func logicalToViewRect(_ logicalRect: CGRect) -> CGRect {
        let r = logicalRect.standardized
        let p1 = logicalToViewPoint(CGPoint(x: r.minX, y: r.minY))
        let p2 = logicalToViewPoint(CGPoint(x: r.maxX, y: r.maxY))
        return CGRect(
            x: min(p1.x, p2.x),
            y: min(p1.y, p2.y),
            width: abs(p2.x - p1.x),
            height: abs(p2.y - p1.y)
        )
    }

    private var themeNSColor: NSColor {
        let c = badgeTheme.rgb
        return NSColor(srgbRed: c.r, green: c.g, blue: c.b, alpha: 1.0)
    }

    private func updateCursor() {
        window?.invalidateCursorRects(for: self)
    }

    override func resetCursorRects() {
        super.resetCursorRects()
        let cursor: NSCursor = (activeTool == .pin) ? .pointingHand : .crosshair
        addCursorRect(displayedImageRect, cursor: cursor)
    }

    // MARK: - Keyboard

    override func keyDown(with event: NSEvent) {
        if event.keyCode == 53 { // Escape
            onRequestEscape?()
            return
        }
        if event.keyCode == 51 || event.keyCode == 117 { // Delete / Forward Delete
            if selectedAnnotationID != nil {
                onRequestDeleteSelected?()
                return
            }
        }
        super.keyDown(with: event)
    }

    // MARK: - Mouse Interaction

    override func mouseDown(with event: NSEvent) {
        window?.makeFirstResponder(self)
        let viewPt = convert(event.locationInWindow, from: nil)
        let imgRect = displayedImageRect
        guard imgRect.contains(viewPt) else {
            onSelectAnnotation?(nil)
            return
        }

        let logicalPt = viewPointToLogical(viewPt)

        // Check hit-test on existing annotations first so users can always select & drag them.
        if let hit = hitTestAnnotation(atViewPoint: viewPt) {
            onSelectAnnotation?(hit.id)
            onWillMoveAnnotation?()
            switch hit.handle {
            case .pin:
                if let item = annotations.first(where: { $0.id == hit.id }) {
                    dragMode = .movingPin(
                        id: hit.id,
                        grabOffset: CGPoint(x: logicalPt.x - item.point.x, y: logicalPt.y - item.point.y)
                    )
                }
            case .box:
                if let item = annotations.first(where: { $0.id == hit.id }) {
                    dragMode = .movingBox(
                        id: hit.id,
                        grabOffset: CGPoint(x: logicalPt.x - item.point.x, y: logicalPt.y - item.point.y)
                    )
                }
            case .arrow(let arrowHandle):
                if let item = annotations.first(where: { $0.id == hit.id }) {
                    dragMode = .movingArrow(
                        id: hit.id,
                        kind: arrowHandle,
                        originalTip: item.point,
                        originalTail: item.tailPoint ?? item.point,
                        startLogical: logicalPt
                    )
                }
            }
            return
        }

        // Otherwise begin creating a new annotation or redaction.
        if activeTool == .pin {
            let item = AnnotationItem(kind: .pin, point: logicalPt)
            onCreateAnnotation?(item)
            dragMode = .none
        } else {
            dragMode = .creating(startLogical: logicalPt, currentLogical: logicalPt)
            needsDisplay = true
        }
    }

    override func mouseDragged(with event: NSEvent) {
        let viewPt = convert(event.locationInWindow, from: nil)
        let logicalPt = viewPointToLogical(viewPt)

        switch dragMode {
        case .none:
            break
        case .creating(let start, _):
            dragMode = .creating(startLogical: start, currentLogical: logicalPt)
            needsDisplay = true
        case .movingPin(let id, let offset):
            if let idx = annotations.firstIndex(where: { $0.id == id }) {
                var item = annotations[idx]
                item.point = CGPoint(
                    x: max(0, min(geometry.logicalSize.width, logicalPt.x - offset.x)),
                    y: max(0, min(geometry.logicalSize.height, logicalPt.y - offset.y))
                )
                annotations[idx] = item
            }
        case .movingBox(let id, let offset):
            if let idx = annotations.firstIndex(where: { $0.id == id }) {
                var item = annotations[idx]
                let newX = max(0, min(geometry.logicalSize.width - item.size.width, logicalPt.x - offset.x))
                let newY = max(0, min(geometry.logicalSize.height - item.size.height, logicalPt.y - offset.y))
                item.point = CGPoint(x: newX, y: newY)
                annotations[idx] = item
            }
        case .movingArrow(let id, let handle, let origTip, let origTail, let start):
            if let idx = annotations.firstIndex(where: { $0.id == id }) {
                var item = annotations[idx]
                let dx = logicalPt.x - start.x
                let dy = logicalPt.y - start.y
                switch handle {
                case .tip:
                    item.point = clampLogical(CGPoint(x: origTip.x + dx, y: origTip.y + dy))
                case .tail:
                    item.tailPoint = clampLogical(CGPoint(x: origTail.x + dx, y: origTail.y + dy))
                case .whole:
                    item.point = clampLogical(CGPoint(x: origTip.x + dx, y: origTip.y + dy))
                    item.tailPoint = clampLogical(CGPoint(x: origTail.x + dx, y: origTail.y + dy))
                }
                annotations[idx] = item
            }
        }
    }

    override func mouseUp(with event: NSEvent) {
        let currentMode = dragMode
        dragMode = .none

        switch currentMode {
        case .none:
            break
        case .creating(let start, let end):
            switch activeTool {
            case .pin:
                break
            case .box:
                let rect = CGRect(
                    x: min(start.x, end.x),
                    y: min(start.y, end.y),
                    width: abs(end.x - start.x),
                    height: abs(end.y - start.y)
                )
                if rect.width >= 6 && rect.height >= 6 {
                    let item = AnnotationItem(kind: .box, point: rect.origin, size: rect.size)
                    onCreateAnnotation?(item)
                }
            case .arrow:
                if hypot(end.x - start.x, end.y - start.y) >= 12 {
                    // User drags from badge/tail -> target tip.
                    let item = AnnotationItem(kind: .arrow, point: end, tailPoint: start)
                    onCreateAnnotation?(item)
                }
            case .mosaic:
                let rect = CGRect(
                    x: min(start.x, end.x),
                    y: min(start.y, end.y),
                    width: abs(end.x - start.x),
                    height: abs(end.y - start.y)
                )
                if rect.width >= 6 && rect.height >= 6 {
                    onCreateRedaction?(RedactionRegion(rect: rect))
                }
            }
            needsDisplay = true

        case .movingPin(let id, _), .movingBox(let id, _), .movingArrow(let id, _, _, _, _):
            if let item = annotations.first(where: { $0.id == id }) {
                onDidMoveAnnotation?(id, item)
            }
        }
    }

    private func clampLogical(_ p: CGPoint) -> CGPoint {
        CGPoint(
            x: max(0, min(geometry.logicalSize.width, p.x)),
            y: max(0, min(geometry.logicalSize.height, p.y))
        )
    }

    private enum HitHandle {
        case pin
        case box
        case arrow(ArrowHandle)
    }

    private func hitTestAnnotation(atViewPoint pt: NSPoint) -> (id: UUID, handle: HitHandle)? {
        // Test in reverse order so top-most badge wins.
        for item in annotations.reversed() {
            switch item.kind {
            case .pin:
                let c = clampedViewBadgeCenter(for: logicalToViewPoint(item.point), in: displayedImageRect)
                if hypot(pt.x - c.x, pt.y - c.y) <= 15 {
                    return (item.id, .pin)
                }
            case .box:
                let vr = logicalToViewRect(item.rect)
                let badgeCenter = clampedViewBadgeCenter(for: CGPoint(x: vr.minX, y: vr.maxY), in: displayedImageRect)
                if hypot(pt.x - badgeCenter.x, pt.y - badgeCenter.y) <= 15 {
                    return (item.id, .box)
                }
                if vr.insetBy(dx: -4, dy: -4).contains(pt) {
                    return (item.id, .box)
                }
            case .arrow:
                let tip = logicalToViewPoint(item.point)
                let tail = logicalToViewPoint(item.tailPoint ?? item.point)
                let badgeCenter = clampedViewBadgeCenter(for: tail, in: displayedImageRect)
                if hypot(pt.x - badgeCenter.x, pt.y - badgeCenter.y) <= 15 {
                    return (item.id, .arrow(.tail))
                }
                if hypot(pt.x - tip.x, pt.y - tip.y) <= 12 {
                    return (item.id, .arrow(.tip))
                }
                if distanceToSegment(point: pt, a: tail, b: tip) <= 8 {
                    return (item.id, .arrow(.whole))
                }
            }
        }
        return nil
    }

    private func clampedViewBadgeCenter(for raw: CGPoint, in imgRect: CGRect) -> CGPoint {
        let pad: CGFloat = 13
        guard imgRect.width > pad * 2, imgRect.height > pad * 2 else { return raw }
        return CGPoint(
            x: max(imgRect.minX + pad, min(imgRect.maxX - pad, raw.x)),
            y: max(imgRect.minY + pad, min(imgRect.maxY - pad, raw.y))
        )
    }

    private func distanceToSegment(point p: CGPoint, a: CGPoint, b: CGPoint) -> CGFloat {
        let dx = b.x - a.x
        let dy = b.y - a.y
        let lenSq = dx * dx + dy * dy
        guard lenSq > 0.001 else { return hypot(p.x - a.x, p.y - a.y) }
        let t = max(0, min(1, ((p.x - a.x) * dx + (p.y - a.y) * dy) / lenSq))
        let proj = CGPoint(x: a.x + t * dx, y: a.y + t * dy)
        return hypot(p.x - proj.x, p.y - proj.y)
    }

    // MARK: - Drawing

    override func draw(_ dirtyRect: NSRect) {
        guard let ctx = NSGraphicsContext.current?.cgContext else { return }

        let isDark = effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua

        // Subtle recessed studio backdrop so both dark and light screenshots pop cleanly.
        let backdrop = isDark
            ? NSColor(srgbRed: 0.095, green: 0.098, blue: 0.11, alpha: 1.0)
            : NSColor(srgbRed: 0.925, green: 0.93, blue: 0.945, alpha: 1.0)
        backdrop.setFill()
        ctx.fill(bounds)

        let imgRect = displayedImageRect
        guard imgRect.width > 0, imgRect.height > 0 else { return }

        let cornerRadius: CGFloat = 6.0
        let framePath = CGPath(roundedRect: imgRect, cornerWidth: cornerRadius, cornerHeight: cornerRadius, transform: nil)

        // Soft ambient drop shadow behind captured image frame
        ctx.saveGState()
        ctx.setShadow(
            offset: CGSize(width: 0, height: -3),
            blur: 16,
            color: NSColor.black.withAlphaComponent(isDark ? 0.50 : 0.18).cgColor
        )
        ctx.addPath(framePath)
        ctx.setFillColor(NSColor.black.cgColor)
        ctx.fillPath()
        ctx.restoreGState()

        // Draw screenshot clipped to subtle rounded corners
        ctx.saveGState()
        ctx.addPath(framePath)
        ctx.clip()
        ctx.interpolationQuality = .high
        ctx.draw(redactedPreviewImage, in: imgRect)
        ctx.restoreGState()

        // Crisp hairline rim border around screenshot
        let rimColor = isDark
            ? NSColor.white.withAlphaComponent(0.12)
            : NSColor.black.withAlphaComponent(0.10)
        let rimPath = CGPath(roundedRect: imgRect.insetBy(dx: -0.25, dy: -0.25), cornerWidth: cornerRadius, cornerHeight: cornerRadius, transform: nil)
        ctx.saveGState()
        ctx.addPath(rimPath)
        ctx.setStrokeColor(rimColor.cgColor)
        ctx.setLineWidth(0.75)
        ctx.strokePath()
        ctx.restoreGState()

        let theme = themeNSColor

        // Draw boxes
        for item in annotations where item.kind == .box {
            let vr = logicalToViewRect(item.rect)
            let isSelected = (item.id == selectedAnnotationID)
            let path = NSBezierPath(roundedRect: vr, xRadius: 4, yRadius: 4)
            theme.withAlphaComponent(isSelected ? 0.14 : 0.08).setFill()
            path.fill()

            NSColor.white.withAlphaComponent(0.9).setStroke()
            path.lineWidth = isSelected ? 5.0 : 4.0
            path.stroke()

            theme.setStroke()
            path.lineWidth = isSelected ? 3.0 : 2.2
            path.stroke()

            if isSelected {
                let halo = NSBezierPath(roundedRect: vr.insetBy(dx: -3, dy: -3), xRadius: 6, yRadius: 6)
                NSColor.controlAccentColor.withAlphaComponent(0.75).setStroke()
                halo.setLineDash([4, 3], count: 2, phase: 0)
                halo.lineWidth = 1.5
                halo.stroke()
            }
        }

        // Draw arrows
        for item in annotations where item.kind == .arrow {
            let tip = logicalToViewPoint(item.point)
            let tail = logicalToViewPoint(item.tailPoint ?? item.point)
            let isSelected = (item.id == selectedAnnotationID)
            drawArrow(in: ctx, from: tail, to: tip, color: theme, highlighted: isSelected)
        }

        // Draw numbered badges
        for (idx, item) in annotations.enumerated() {
            let isSelected = (item.id == selectedAnnotationID)
            let rawAnchor: CGPoint
            switch item.kind {
            case .pin:
                rawAnchor = logicalToViewPoint(item.point)
            case .box:
                let vr = logicalToViewRect(item.rect)
                rawAnchor = CGPoint(x: vr.minX, y: vr.maxY)
            case .arrow:
                rawAnchor = logicalToViewPoint(item.tailPoint ?? item.point)
            }
            let center = clampedViewBadgeCenter(for: rawAnchor, in: imgRect)

            if item.kind == .pin && hypot(center.x - rawAnchor.x, center.y - rawAnchor.y) > 4 {
                let dot = CGRect(x: rawAnchor.x - 3, y: rawAnchor.y - 3, width: 6, height: 6)
                ctx.setFillColor(theme.cgColor)
                ctx.fillEllipse(in: dot)
                ctx.setStrokeColor(NSColor.white.cgColor)
                ctx.setLineWidth(1.0)
                ctx.strokeEllipse(in: dot)
            }

            drawBadge(in: ctx, center: center, number: idx + 1, color: theme, selected: isSelected)
        }

        // Draw active drag preview
        if case .creating(let start, let current) = dragMode {
            switch activeTool {
            case .pin:
                break
            case .box:
                let lr = CGRect(x: min(start.x, current.x), y: min(start.y, current.y), width: abs(current.x - start.x), height: abs(current.y - start.y))
                let vr = logicalToViewRect(lr)
                let path = NSBezierPath(roundedRect: vr, xRadius: 4, yRadius: 4)
                theme.withAlphaComponent(0.1).setFill()
                path.fill()
                theme.setStroke()
                path.lineWidth = 2.0
                path.setLineDash([5, 3], count: 2, phase: 0)
                path.stroke()
            case .arrow:
                let tail = logicalToViewPoint(start)
                let tip = logicalToViewPoint(current)
                drawArrow(in: ctx, from: tail, to: tip, color: theme, highlighted: false)
            case .mosaic:
                let lr = CGRect(x: min(start.x, current.x), y: min(start.y, current.y), width: abs(current.x - start.x), height: abs(current.y - start.y))
                let vr = logicalToViewRect(lr)
                let path = NSBezierPath(rect: vr)
                NSColor.labelColor.withAlphaComponent(0.15).setFill()
                path.fill()
                NSColor.white.withAlphaComponent(0.95).setStroke()
                path.lineWidth = 1.5
                path.setLineDash([4, 3], count: 2, phase: 0)
                path.stroke()
            }
        }
    }

    private func drawArrow(in ctx: CGContext, from tail: CGPoint, to tip: CGPoint, color: NSColor, highlighted: Bool) {
        let dx = tip.x - tail.x
        let dy = tip.y - tail.y
        let length = hypot(dx, dy)
        guard length > 4 else { return }

        let ux = dx / length
        let uy = dy / length
        let px = -uy
        let py = ux

        let headLength = min(17, length * 0.45)
        let headHalfWidth = headLength * 0.48
        let shaftEnd = CGPoint(x: tip.x - ux * headLength * 0.72, y: tip.y - uy * headLength * 0.72)

        let headPath = CGMutablePath()
        headPath.move(to: tip)
        headPath.addLine(to: CGPoint(x: tip.x - ux * headLength + px * headHalfWidth, y: tip.y - uy * headLength + py * headHalfWidth))
        headPath.addLine(to: CGPoint(x: tip.x - ux * headLength - px * headHalfWidth, y: tip.y - uy * headLength - py * headHalfWidth))
        headPath.closeSubpath()

        ctx.saveGState()
        ctx.setLineCap(.round)
        ctx.setLineJoin(.round)
        ctx.setStrokeColor(NSColor.white.withAlphaComponent(0.92).cgColor)
        ctx.setLineWidth(highlighted ? 6.5 : 5.5)
        ctx.move(to: tail)
        ctx.addLine(to: shaftEnd)
        ctx.strokePath()
        ctx.addPath(headPath)
        ctx.setStrokeColor(NSColor.white.cgColor)
        ctx.setLineWidth(2.6)
        ctx.strokePath()
        ctx.restoreGState()

        ctx.saveGState()
        ctx.setLineCap(.round)
        ctx.setStrokeColor(color.cgColor)
        ctx.setLineWidth(highlighted ? 3.5 : 2.8)
        ctx.move(to: tail)
        ctx.addLine(to: shaftEnd)
        ctx.strokePath()
        ctx.addPath(headPath)
        ctx.setFillColor(color.cgColor)
        ctx.fillPath()
        ctx.restoreGState()
    }

    private func drawBadge(in ctx: CGContext, center: CGPoint, number: Int, color: NSColor, selected: Bool) {
        let radius: CGFloat = selected ? 13.0 : 11.5
        let rect = CGRect(x: center.x - radius, y: center.y - radius, width: radius * 2, height: radius * 2)

        if selected {
            ctx.saveGState()
            let ring = rect.insetBy(dx: -3.5, dy: -3.5)
            ctx.setStrokeColor(NSColor.controlAccentColor.cgColor)
            ctx.setLineWidth(2.0)
            ctx.strokeEllipse(in: ring)
            ctx.restoreGState()
        }

        ctx.saveGState()
        ctx.setShadow(offset: CGSize(width: 0, height: -1.5), blur: 4, color: NSColor.black.withAlphaComponent(0.35).cgColor)
        ctx.setFillColor(color.cgColor)
        ctx.fillEllipse(in: rect)
        ctx.restoreGState()

        ctx.saveGState()
        ctx.setStrokeColor(NSColor.white.cgColor)
        ctx.setLineWidth(2.0)
        ctx.strokeEllipse(in: rect)
        ctx.restoreGState()

        let text = "\(number)"
        let attrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: number >= 10 ? 11 : 12.5, weight: .bold),
            .foregroundColor: NSColor.white
        ]
        let str = NSAttributedString(string: text, attributes: attrs)
        let sz = str.size()
        str.draw(at: NSPoint(x: center.x - sz.width / 2, y: center.y - sz.height / 2))
    }
}
