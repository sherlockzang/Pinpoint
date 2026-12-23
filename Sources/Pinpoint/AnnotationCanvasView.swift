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
        case .pin: return tr("单点", "Pin")
        case .box: return tr("框选", "Box")
        case .arrow: return tr("箭头", "Arrow")
        case .mosaic: return tr("打码", "Redact")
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

/// Screenshot canvas: owns interaction state and geometry. The screenshot itself lives in a GPU layer
/// (`CanvasImageView`), so dragging a marker only repaints the light vector overlay (`CanvasMarksView`).
@MainActor
final class AnnotationCanvasView: NSView {
    private let baseImage: CGImage
    let geometry: CaptureGeometry

    private let imageView = CanvasImageView()
    private let marksView = CanvasMarksView()
    private var viewport: CanvasViewport
    private var trackingArea: NSTrackingArea?

    /// The screenshot with redactions applied. Colours are sampled from this image as well.
    private(set) var visibleImage: CGImage

    var activeTool: EditorTool = .pin {
        didSet {
            if activeTool != .mosaic { selectedRedactionID = nil }
            refreshCursor()
        }
    }

    var badgeTheme: BadgeColorTheme = .vermilion {
        didSet { if badgeTheme != oldValue { marksView.needsDisplay = true } }
    }

    var annotations: [AnnotationItem] = [] {
        didSet { if annotations != oldValue { marksView.needsDisplay = true } }
    }

    var redactions: [RedactionRegion] = [] {
        didSet {
            guard redactions != oldValue else { return }
            visibleImage = AnnotationRenderer.renderRedactedPreview(
                baseImage: baseImage,
                geometry: geometry,
                redactions: redactions
            ) ?? baseImage
            if let id = selectedRedactionID, !redactions.contains(where: { $0.id == id }) {
                selectedRedactionID = nil
            }
            updateImageLayout()
        }
    }

    var selectedAnnotationID: UUID? {
        didSet { if selectedAnnotationID != oldValue { marksView.needsDisplay = true } }
    }

    private(set) var selectedRedactionID: UUID? {
        didSet {
            guard selectedRedactionID != oldValue else { return }
            marksView.needsDisplay = true
            onSelectRedaction?(selectedRedactionID)
        }
    }

    // Callbacks to AnnotationEditorController
    var onCreateAnnotation: ((AnnotationItem) -> Void)?
    var onCreateRedaction: ((RedactionRegion) -> Void)?
    var onSelectAnnotation: ((UUID?) -> Void)?
    var onSelectRedaction: ((UUID?) -> Void)?
    /// Called once per drag, right before the annotation first changes.
    var onWillChangeAnnotation: (() -> Void)?
    var onDidChangeAnnotation: ((AnnotationItem) -> Void)?
    var onNudgeSelected: ((CGVector) -> Void)?
    var onRequestDeleteSelected: (() -> Void)?
    var onRequestEscape: (() -> Void)?
    var onZoomChanged: ((CGFloat) -> Void)?

    fileprivate enum DragMode {
        case none
        case creating(start: CGPoint, current: CGPoint)
        case adjusting(original: AnnotationItem, handle: Handle, start: CGPoint, changed: Bool)
    }

    fileprivate enum Handle: Equatable {
        case whole
        case arrowTip
        case arrowTail
        case corner(BoxCorner)
    }

    fileprivate var dragMode: DragMode = .none

    init(baseImage: CGImage, geometry: CaptureGeometry, badgeTheme: BadgeColorTheme) {
        self.baseImage = baseImage
        self.visibleImage = baseImage
        self.geometry = geometry
        self.badgeTheme = badgeTheme
        self.viewport = CanvasViewport(logicalSize: geometry.logicalSize)
        super.init(frame: .zero)
        wantsLayer = true
        clipsToBounds = true
        marksView.canvas = self
        for view in [imageView, marksView] {
            view.frame = bounds
            view.autoresizingMask = [.width, .height]
            addSubview(view)
        }
        setAccessibilityElement(true)
        setAccessibilityRole(.image)
        setAccessibilityLabel(tr("截图画布", "Screenshot canvas"))
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    override var acceptsFirstResponder: Bool { true }
    override var wantsUpdateLayer: Bool { true }
    /// The panel moves by its background; dragging here must draw instead.
    override var mouseDownCanMoveWindow: Bool { false }

    override func updateLayer() {
        // Subtle recessed studio backdrop so both dark and light screenshots pop cleanly.
        layer?.backgroundColor = isDark
            ? CGColor(srgbRed: 0.095, green: 0.098, blue: 0.11, alpha: 1)
            : CGColor(srgbRed: 0.925, green: 0.93, blue: 0.945, alpha: 1)
    }

    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        needsDisplay = true
        updateImageLayout()
    }

    override func layout() {
        super.layout()
        updateImageLayout()
    }

    override func viewDidChangeBackingProperties() {
        super.viewDidChangeBackingProperties()
        updateImageLayout()
    }

    override func viewDidEndLiveResize() {
        super.viewDidEndLiveResize()
        updateImageLayout()
    }

    private var isDark: Bool {
        effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
    }

    private func updateImageLayout() {
        imageView.show(
            visibleImage,
            in: displayedImageRect,
            backingScale: window?.backingScaleFactor ?? 2,
            resample: !inLiveResize && !viewport.isZoomed,
            isDark: isDark
        )
        marksView.needsDisplay = true
    }

    // MARK: - Geometry

    fileprivate var displayedImageRect: CGRect {
        viewport.imageRect(in: bounds)
    }

    private func viewPointToLogical(_ viewPoint: NSPoint) -> CGPoint {
        let imgRect = displayedImageRect
        guard imgRect.width > 0, imgRect.height > 0 else { return .zero }
        let nx = (viewPoint.x - imgRect.minX) / imgRect.width
        let ny = 1 - (viewPoint.y - imgRect.minY) / imgRect.height
        return clampLogical(CGPoint(x: nx * geometry.logicalSize.width, y: ny * geometry.logicalSize.height))
    }

    fileprivate func logicalToViewPoint(_ logical: CGPoint) -> CGPoint {
        let imgRect = displayedImageRect
        return CGPoint(
            x: imgRect.minX + logical.x / max(1, geometry.logicalSize.width) * imgRect.width,
            y: imgRect.maxY - logical.y / max(1, geometry.logicalSize.height) * imgRect.height
        )
    }

    fileprivate func logicalToViewRect(_ logicalRect: CGRect) -> CGRect {
        let r = logicalRect.standardized
        let topLeft = logicalToViewPoint(r.origin)
        let bottomRight = logicalToViewPoint(CGPoint(x: r.maxX, y: r.maxY))
        return CGRect(x: topLeft.x, y: bottomRight.y, width: bottomRight.x - topLeft.x, height: topLeft.y - bottomRight.y)
    }

    private func clampLogical(_ p: CGPoint) -> CGPoint {
        CGPoint(
            x: max(0, min(geometry.logicalSize.width, p.x)),
            y: max(0, min(geometry.logicalSize.height, p.y))
        )
    }

    fileprivate func badgeCenter(for item: AnnotationItem) -> CGPoint {
        let anchor = logicalToViewPoint(item.anchorPoint)
        let imgRect = displayedImageRect
        let pad: CGFloat = 13
        guard imgRect.width > pad * 2, imgRect.height > pad * 2 else { return anchor }
        return CGPoint(
            x: max(imgRect.minX + pad, min(imgRect.maxX - pad, anchor.x)),
            y: max(imgRect.minY + pad, min(imgRect.maxY - pad, anchor.y))
        )
    }

    fileprivate func cornerPoints(of viewRect: CGRect) -> [(BoxCorner, CGPoint)] {
        [
            (.topLeft, CGPoint(x: viewRect.minX, y: viewRect.maxY)),
            (.topRight, CGPoint(x: viewRect.maxX, y: viewRect.maxY)),
            (.bottomLeft, CGPoint(x: viewRect.minX, y: viewRect.minY)),
            (.bottomRight, CGPoint(x: viewRect.maxX, y: viewRect.minY))
        ]
    }

    // MARK: - Zoom

    private var center: CGPoint { CGPoint(x: bounds.midX, y: bounds.midY) }

    func zoomIn() { applyZoom(factor: 1.25, around: center) }
    func zoomOut() { applyZoom(factor: 0.8, around: center) }

    func zoomToFit() {
        viewport.reset()
        didChangeViewport()
    }

    private func applyZoom(factor: CGFloat, around anchor: CGPoint) {
        viewport.zoom(by: factor, around: anchor, in: bounds)
        didChangeViewport()
    }

    private func didChangeViewport() {
        updateImageLayout()
        onZoomChanged?(viewport.zoom)
    }

    override func magnify(with event: NSEvent) {
        applyZoom(factor: 1 + event.magnification, around: convert(event.locationInWindow, from: nil))
    }

    override func smartMagnify(with event: NSEvent) {
        if viewport.isZoomed {
            zoomToFit()
        } else {
            applyZoom(factor: 2.5, around: convert(event.locationInWindow, from: nil))
        }
    }

    override func scrollWheel(with event: NSEvent) {
        if event.modifierFlags.contains(.command) {
            let step = event.hasPreciseScrollingDeltas ? event.scrollingDeltaY * 0.01 : event.scrollingDeltaY * 0.1
            applyZoom(factor: max(0.5, min(2, 1 + step)), around: convert(event.locationInWindow, from: nil))
        } else if viewport.isZoomed {
            let unit: CGFloat = event.hasPreciseScrollingDeltas ? 1 : 10
            viewport.pan(by: CGVector(dx: event.scrollingDeltaX * unit, dy: -event.scrollingDeltaY * unit), in: bounds)
            updateImageLayout()
        }
    }

    // MARK: - Keyboard

    override func keyDown(with event: NSEvent) {
        switch event.keyCode {
        case 53: // Escape
            if case .creating = dragMode {
                dragMode = .none
                marksView.needsDisplay = true
            } else {
                onRequestEscape?()
            }
        case 51, 117: // Delete / Forward Delete
            onRequestDeleteSelected?()
        case 123, 124, 125, 126:
            guard selectedAnnotationID != nil else { return super.keyDown(with: event) }
            let step: CGFloat = event.modifierFlags.contains(.shift) ? 10 : 1
            switch event.keyCode {
            case 123: onNudgeSelected?(CGVector(dx: -step, dy: 0))
            case 124: onNudgeSelected?(CGVector(dx: step, dy: 0))
            case 125: onNudgeSelected?(CGVector(dx: 0, dy: step))
            default: onNudgeSelected?(CGVector(dx: 0, dy: -step))
            }
        default:
            super.keyDown(with: event)
        }
    }

    // MARK: - Cursor

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let trackingArea { removeTrackingArea(trackingArea) }
        let area = NSTrackingArea(
            rect: .zero,
            options: [.mouseMoved, .cursorUpdate, .activeInKeyWindow, .inVisibleRect],
            owner: self,
            userInfo: nil
        )
        addTrackingArea(area)
        trackingArea = area
    }

    override func cursorUpdate(with event: NSEvent) {
        cursor(at: convert(event.locationInWindow, from: nil)).set()
    }

    override func mouseMoved(with event: NSEvent) {
        cursor(at: convert(event.locationInWindow, from: nil)).set()
    }

    private func refreshCursor() {
        guard let window, window.isKeyWindow else { return }
        let point = convert(window.mouseLocationOutsideOfEventStream, from: nil)
        if bounds.contains(point) { cursor(at: point).set() }
    }

    private func cursor(at point: NSPoint) -> NSCursor {
        guard displayedImageRect.contains(point) else { return .arrow }
        guard let hit = hitTestAnnotation(at: point) else {
            return activeTool == .pin ? .pointingHand : .crosshair
        }
        switch hit.handle {
        case .corner(.topLeft): return .frameResize(position: .topLeft, directions: .all)
        case .corner(.topRight): return .frameResize(position: .topRight, directions: .all)
        case .corner(.bottomLeft): return .frameResize(position: .bottomLeft, directions: .all)
        case .corner(.bottomRight): return .frameResize(position: .bottomRight, directions: .all)
        case .whole, .arrowTip, .arrowTail: return .openHand
        }
    }

    // MARK: - Mouse Interaction

    override func mouseDown(with event: NSEvent) {
        window?.makeFirstResponder(self)
        let viewPt = convert(event.locationInWindow, from: nil)
        guard displayedImageRect.contains(viewPt) else {
            selectedRedactionID = nil
            onSelectAnnotation?(nil)
            return
        }
        let logicalPt = viewPointToLogical(viewPt)

        // Existing annotations win, so they can always be selected and dragged.
        if let hit = hitTestAnnotation(at: viewPt) {
            selectedRedactionID = nil
            onSelectAnnotation?(hit.item.id)
            dragMode = .adjusting(original: hit.item, handle: hit.handle, start: logicalPt, changed: false)
            return
        }

        if activeTool == .pin {
            dragMode = .none
            onCreateAnnotation?(AnnotationItem(kind: .pin, point: logicalPt))
        } else {
            dragMode = .creating(start: logicalPt, current: logicalPt)
        }
    }

    override func mouseDragged(with event: NSEvent) {
        let logicalPt = viewPointToLogical(convert(event.locationInWindow, from: nil))

        switch dragMode {
        case .none:
            break
        case .creating(let start, _):
            dragMode = .creating(start: start, current: logicalPt)
            marksView.needsDisplay = true
        case .adjusting(let original, let handle, let start, let changed):
            guard let idx = annotations.firstIndex(where: { $0.id == original.id }) else { return }
            let delta = CGVector(dx: logicalPt.x - start.x, dy: logicalPt.y - start.y)
            if !changed {
                guard delta != .zero else { return }
                onWillChangeAnnotation?()
                dragMode = .adjusting(original: original, handle: handle, start: start, changed: true)
            }

            var item = original
            switch handle {
            case .whole:
                item = original.moved(by: delta, within: geometry.logicalSize)
                NSCursor.closedHand.set()
            case .arrowTip:
                item.point = clampLogical(CGPoint(x: original.point.x + delta.dx, y: original.point.y + delta.dy))
            case .arrowTail:
                let tail = original.tailPoint ?? original.point
                item.tailPoint = clampLogical(CGPoint(x: tail.x + delta.dx, y: tail.y + delta.dy))
            case .corner(let corner):
                item = original.resized(corner: corner, to: logicalPt, within: geometry.logicalSize)
            }
            // Keep any text typed since the drag began.
            item.comment = annotations[idx].comment
            annotations[idx] = item
        }
    }

    override func mouseUp(with event: NSEvent) {
        let finishedMode = dragMode
        dragMode = .none
        marksView.needsDisplay = true

        switch finishedMode {
        case .none:
            break
        case .creating(let start, let end):
            finishCreating(from: start, to: end)
        case .adjusting(let original, _, _, let changed):
            if changed, let item = annotations.first(where: { $0.id == original.id }) {
                onDidChangeAnnotation?(item)
            }
        }
        refreshCursor()
    }

    private func finishCreating(from start: CGPoint, to end: CGPoint) {
        let rect = CGRect(
            x: min(start.x, end.x),
            y: min(start.y, end.y),
            width: abs(end.x - start.x),
            height: abs(end.y - start.y)
        )
        let isLargeEnough = rect.width >= AnnotationItem.minimumBoxSide && rect.height >= AnnotationItem.minimumBoxSide

        switch activeTool {
        case .pin:
            break
        case .box:
            if isLargeEnough {
                onCreateAnnotation?(AnnotationItem(kind: .box, point: rect.origin, size: rect.size))
            } else {
                onSelectAnnotation?(nil)
            }
        case .arrow:
            // The user drags from the badge (tail) to the target (tip).
            if hypot(rect.width, rect.height) >= 12 {
                onCreateAnnotation?(AnnotationItem(kind: .arrow, point: end, tailPoint: start))
            } else {
                onSelectAnnotation?(nil)
            }
        case .mosaic:
            if isLargeEnough {
                onCreateRedaction?(RedactionRegion(rect: rect))
            } else {
                // A plain click picks an existing mosaic so it can be removed with ⌫.
                onSelectAnnotation?(nil)
                selectedRedactionID = redactions.last { $0.rect.contains(end) }?.id
            }
        }
    }

    /// Boxes are grabbed by their badge, outline or corners. Their inside stays free so that
    /// more annotations can be placed on top of a boxed area.
    private func hitTestAnnotation(at pt: NSPoint) -> (item: AnnotationItem, handle: Handle)? {
        if let selected = annotations.first(where: { $0.id == selectedAnnotationID }), selected.kind == .box {
            let corners = cornerPoints(of: logicalToViewRect(selected.rect))
            // The top-left corner sits under the badge, which moves the box instead.
            if let corner = corners.first(where: { $0.0 != .topLeft && hypot(pt.x - $0.1.x, pt.y - $0.1.y) <= 9 }) {
                return (selected, .corner(corner.0))
            }
        }

        // Test in reverse order so the top-most badge wins.
        for item in annotations.reversed() {
            let badge = badgeCenter(for: item)
            let onBadge = hypot(pt.x - badge.x, pt.y - badge.y) <= 15
            switch item.kind {
            case .pin:
                if onBadge { return (item, .whole) }
            case .box:
                let vr = logicalToViewRect(item.rect)
                let inner = vr.insetBy(dx: 6, dy: 6)
                let onOutline = vr.insetBy(dx: -5, dy: -5).contains(pt) && (inner.isNull || inner.isEmpty || !inner.contains(pt))
                if onBadge || onOutline { return (item, .whole) }
            case .arrow:
                if onBadge { return (item, .arrowTail) }
                let tip = logicalToViewPoint(item.point)
                if hypot(pt.x - tip.x, pt.y - tip.y) <= 12 { return (item, .arrowTip) }
                if distanceToSegment(point: pt, a: badge, b: tip) <= 8 { return (item, .whole) }
            }
        }
        return nil
    }

    private func distanceToSegment(point p: CGPoint, a: CGPoint, b: CGPoint) -> CGFloat {
        let dx = b.x - a.x
        let dy = b.y - a.y
        let lenSq = dx * dx + dy * dy
        guard lenSq > 0.001 else { return hypot(p.x - a.x, p.y - a.y) }
        let t = max(0, min(1, ((p.x - a.x) * dx + (p.y - a.y) * dy) / lenSq))
        return hypot(p.x - (a.x + t * dx), p.y - (a.y + t * dy))
    }
}

/// The screenshot with its rounded frame and shadow, drawn entirely by Core Animation.
@MainActor
private final class CanvasImageView: NSView {
    private let shadowLayer = CALayer()
    private let imageLayer = CALayer()
    private var resampled: (source: CGImage, image: CGImage)?

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        wantsLayer = true
        layerContentsRedrawPolicy = .never
        shadowLayer.shadowColor = .black
        shadowLayer.shadowRadius = 8
        shadowLayer.shadowOffset = CGSize(width: 0, height: -3)
        imageLayer.contentsGravity = .resize
        imageLayer.minificationFilter = .trilinear
        imageLayer.masksToBounds = true
        imageLayer.borderWidth = 0.75
        layer?.addSublayer(shadowLayer)
        layer?.addSublayer(imageLayer)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    override func hitTest(_ point: NSPoint) -> NSView? { nil }
    override var mouseDownCanMoveWindow: Bool { false }

    /// - Parameter resample: shrink large screenshots once with a high-quality filter so small text stays
    ///   readable. Skipped while resizing or zoomed, where the GPU scales the full image instead.
    func show(_ image: CGImage, in rect: CGRect, backingScale: CGFloat, resample: Bool, isDark: Bool) {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        defer { CATransaction.commit() }

        let isVisible = !rect.isEmpty
        shadowLayer.isHidden = !isVisible
        imageLayer.isHidden = !isVisible
        guard isVisible else { return }

        let corner: CGFloat = 6
        shadowLayer.frame = rect
        shadowLayer.shadowPath = CGPath(roundedRect: CGRect(origin: .zero, size: rect.size), cornerWidth: corner, cornerHeight: corner, transform: nil)
        shadowLayer.shadowOpacity = isDark ? 0.5 : 0.18
        imageLayer.frame = rect
        imageLayer.cornerRadius = corner
        imageLayer.borderColor = isDark
            ? CGColor(gray: 1, alpha: 0.14)
            : CGColor(gray: 0, alpha: 0.12)
        imageLayer.contents = contents(for: image, size: rect.size, backingScale: backingScale, resample: resample)
    }

    private func contents(for image: CGImage, size: CGSize, backingScale: CGFloat, resample: Bool) -> CGImage {
        let width = Int((size.width * backingScale).rounded())
        let height = Int((size.height * backingScale).rounded())
        guard resample, width < image.width else { return image }
        if let resampled, resampled.source === image, resampled.image.width == width, resampled.image.height == height {
            return resampled.image
        }
        guard let scaled = ImageScaler.resized(image, toPixelWidth: width, height: height) else { return image }
        resampled = (image, scaled)
        return scaled
    }
}

/// Boxes, arrows, badges and drag previews.
@MainActor
private final class CanvasMarksView: NSView {
    weak var canvas: AnnotationCanvasView?

    private static let badgeFont = NSFont.systemFont(ofSize: 12.5, weight: .bold)
    private static let compactBadgeFont = NSFont.systemFont(ofSize: 11, weight: .bold)

    override var isOpaque: Bool { false }
    override var mouseDownCanMoveWindow: Bool { false }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    override func draw(_ dirtyRect: NSRect) {
        guard let canvas, let ctx = NSGraphicsContext.current?.cgContext else { return }
        guard !canvas.displayedImageRect.isEmpty else { return }
        let rgb = canvas.badgeTheme.rgb
        let theme = NSColor(srgbRed: rgb.r, green: rgb.g, blue: rgb.b, alpha: 1.0)

        if let region = canvas.redactions.first(where: { $0.id == canvas.selectedRedactionID }) {
            let path = NSBezierPath(rect: canvas.logicalToViewRect(region.rect).insetBy(dx: -2, dy: -2))
            path.lineWidth = 2
            NSColor.white.setStroke()
            path.stroke()
            NSColor.controlAccentColor.setStroke()
            path.setLineDash([5, 3], count: 2, phase: 0)
            path.stroke()
        }

        for item in canvas.annotations where item.kind == .box {
            drawBox(canvas.logicalToViewRect(item.rect), color: theme, selected: item.id == canvas.selectedAnnotationID, canvas: canvas)
        }
        for item in canvas.annotations where item.kind == .arrow {
            drawArrow(
                in: ctx,
                from: canvas.badgeCenter(for: item),
                to: canvas.logicalToViewPoint(item.point),
                color: theme,
                highlighted: item.id == canvas.selectedAnnotationID
            )
        }
        for (index, item) in canvas.annotations.enumerated() {
            let center = canvas.badgeCenter(for: item)
            let anchor = canvas.logicalToViewPoint(item.anchorPoint)
            if item.kind == .pin && hypot(center.x - anchor.x, center.y - anchor.y) > 4 {
                let dot = CGRect(x: anchor.x - 3, y: anchor.y - 3, width: 6, height: 6)
                ctx.setFillColor(theme.cgColor)
                ctx.fillEllipse(in: dot)
                ctx.setStrokeColor(.white)
                ctx.setLineWidth(1.0)
                ctx.strokeEllipse(in: dot)
            }
            drawBadge(in: ctx, center: center, number: index + 1, color: theme, selected: item.id == canvas.selectedAnnotationID)
        }

        if case .creating(let start, let current) = canvas.dragMode {
            drawCreationPreview(from: start, to: current, color: theme, canvas: canvas, ctx: ctx)
        }
    }

    private func drawBox(_ vr: CGRect, color: NSColor, selected: Bool, canvas: AnnotationCanvasView) {
        let path = NSBezierPath(roundedRect: vr, xRadius: 4, yRadius: 4)
        color.withAlphaComponent(selected ? 0.12 : 0.08).setFill()
        path.fill()
        NSColor.white.withAlphaComponent(0.9).setStroke()
        path.lineWidth = selected ? 5.0 : 4.0
        path.stroke()
        color.setStroke()
        path.lineWidth = selected ? 3.0 : 2.2
        path.stroke()

        guard selected else { return }
        for (corner, point) in canvas.cornerPoints(of: vr) where corner != .topLeft {
            let handle = NSBezierPath(ovalIn: CGRect(x: point.x - 5, y: point.y - 5, width: 10, height: 10))
            NSColor.white.setFill()
            handle.fill()
            NSColor.controlAccentColor.setStroke()
            handle.lineWidth = 2
            handle.stroke()
        }
    }

    private func drawCreationPreview(from start: CGPoint, to current: CGPoint, color: NSColor, canvas: AnnotationCanvasView, ctx: CGContext) {
        let logical = CGRect(x: min(start.x, current.x), y: min(start.y, current.y), width: abs(current.x - start.x), height: abs(current.y - start.y))
        let vr = canvas.logicalToViewRect(logical)
        switch canvas.activeTool {
        case .pin:
            break
        case .box:
            let path = NSBezierPath(roundedRect: vr, xRadius: 4, yRadius: 4)
            color.withAlphaComponent(0.1).setFill()
            path.fill()
            color.setStroke()
            path.lineWidth = 2.0
            path.setLineDash([5, 3], count: 2, phase: 0)
            path.stroke()
        case .arrow:
            drawArrow(in: ctx, from: canvas.logicalToViewPoint(start), to: canvas.logicalToViewPoint(current), color: color, highlighted: false)
        case .mosaic:
            let path = NSBezierPath(rect: vr)
            NSColor.black.withAlphaComponent(0.35).setFill()
            path.fill()
            NSColor.white.withAlphaComponent(0.95).setStroke()
            path.lineWidth = 1.5
            path.setLineDash([4, 3], count: 2, phase: 0)
            path.stroke()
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
            .font: number >= 10 ? Self.compactBadgeFont : Self.badgeFont,
            .foregroundColor: NSColor.white
        ]
        let str = NSAttributedString(string: text, attributes: attrs)
        let sz = str.size()
        str.draw(at: NSPoint(x: center.x - sz.width / 2, y: center.y - sz.height / 2))
    }
}
