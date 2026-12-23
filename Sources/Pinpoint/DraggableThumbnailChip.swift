import AppKit
import CoreGraphics
import PinpointCore

/// Draggable thumbnail chip in the bottom action bar.
/// On drag start, asks the controller to export the annotated PNG to disk and exposes the file URL
/// so users can drag the image directly into Antigravity / Cursor / Claude / Slack chat boxes.
@MainActor
final class DraggableThumbnailChip: NSView, NSDraggingSource {
    private static let thumbSize = NSSize(width: 26, height: 18)

    private let thumbView = NSView()
    private let label = NSTextField(labelWithString: tr("拖出 PNG", "Drag PNG"))
    private var dragStartPoint: NSPoint?
    private var thumbnail: CGImage?

    var onPrepareFileURL: (() -> URL?)?

    init(thumbnailImage: CGImage) {
        super.init(frame: .zero)
        buildUI()
        updateThumbnail(thumbnailImage)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    private func buildUI() {
        wantsLayer = true
        layer?.cornerRadius = 13
        layer?.borderWidth = 0.5
        translatesAutoresizingMaskIntoConstraints = false
        toolTip = tr("按住拖拽可直接将标注图拖入聊天窗口或访达", "Drag the annotated image into a chat or Finder")
        setAccessibilityElement(true)
        setAccessibilityRole(.image)
        setAccessibilityLabel(tr("标注图缩略图，可拖出为 PNG 文件", "Annotated image, can be dragged out as a PNG file"))

        thumbView.wantsLayer = true
        thumbView.layerContentsRedrawPolicy = .never
        thumbView.layer?.cornerRadius = 4
        thumbView.layer?.masksToBounds = true
        thumbView.layer?.contentsGravity = .resizeAspectFill
        thumbView.translatesAutoresizingMaskIntoConstraints = false
        NSLayoutConstraint.activate([
            thumbView.widthAnchor.constraint(equalToConstant: Self.thumbSize.width),
            thumbView.heightAnchor.constraint(equalToConstant: Self.thumbSize.height)
        ])

        label.font = .systemFont(ofSize: 11.5, weight: .medium)
        label.textColor = .secondaryLabelColor

        let stack = NSStackView(views: [thumbView, label])
        stack.orientation = .horizontal
        stack.alignment = .centerY
        stack.spacing = 6
        stack.edgeInsets = NSEdgeInsets(top: 4, left: 7, bottom: 4, right: 11)
        stack.translatesAutoresizingMaskIntoConstraints = false

        addSubview(stack)
        NSLayoutConstraint.activate([
            heightAnchor.constraint(equalToConstant: 26),
            stack.topAnchor.constraint(equalTo: topAnchor),
            stack.leadingAnchor.constraint(equalTo: leadingAnchor),
            stack.trailingAnchor.constraint(equalTo: trailingAnchor),
            stack.bottomAnchor.constraint(equalTo: bottomAnchor)
        ])
    }

    override var wantsUpdateLayer: Bool { true }

    override func updateLayer() {
        let surface = SurfaceColors(for: effectiveAppearance)
        layer?.backgroundColor = surface.fill
        layer?.borderColor = surface.border
    }

    override func resetCursorRects() {
        addCursorRect(bounds, cursor: .openHand)
    }

    /// The panel can be moved by its background, which would otherwise swallow this drag.
    override var mouseDownCanMoveWindow: Bool { false }

    func updateThumbnail(_ image: CGImage) {
        thumbnail = ImageScaler.thumbnail(of: image, maxPixelSide: 160)
        thumbView.layer?.contents = thumbnail
    }

    override func mouseDown(with event: NSEvent) {
        dragStartPoint = convert(event.locationInWindow, from: nil)
    }

    override func mouseDragged(with event: NSEvent) {
        guard let start = dragStartPoint else { return }
        let current = convert(event.locationInWindow, from: nil)
        guard hypot(current.x - start.x, current.y - start.y) >= 4 else { return }
        dragStartPoint = nil

        guard let fileURL = onPrepareFileURL?() else { return }

        let draggingItem = NSDraggingItem(pasteboardWriter: fileURL as NSURL)
        if let thumbnail {
            let side: CGFloat = 96
            let ratio = side / CGFloat(max(thumbnail.width, thumbnail.height))
            let size = NSSize(width: CGFloat(thumbnail.width) * ratio, height: CGFloat(thumbnail.height) * ratio)
            let frame = NSRect(x: current.x - size.width / 2, y: current.y - size.height / 2, width: size.width, height: size.height)
            draggingItem.setDraggingFrame(frame, contents: NSImage(cgImage: thumbnail, size: size))
        } else {
            draggingItem.setDraggingFrame(bounds, contents: nil)
        }
        beginDraggingSession(with: [draggingItem], event: event, source: self)
    }

    func draggingSession(_ session: NSDraggingSession, sourceOperationMaskFor context: NSDraggingContext) -> NSDragOperation {
        .copy
    }
}
