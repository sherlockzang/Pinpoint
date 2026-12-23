import AppKit
import CoreGraphics

/// Draggable thumbnail chip in the bottom action bar.
/// On drag start, asks the controller to export the annotated PNG to disk and exposes the file URL
/// so users can drag the image directly into Antigravity / Cursor / Claude / Slack chat boxes.
@MainActor
final class DraggableThumbnailChip: NSView, NSDraggingSource {
    private let thumbView = NSImageView()
    private let label = NSTextField(labelWithString: "拖出 PNG")
    private var dragStartPoint: NSPoint?

    var onPrepareFileURL: (() -> URL?)?

    init(thumbnailImage: CGImage) {
        super.init(frame: .zero)
        buildUI(thumbnailImage: thumbnailImage)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    private func buildUI(thumbnailImage: CGImage) {
        wantsLayer = true
        layer?.cornerRadius = 13
        layer?.backgroundColor = NSColor.labelColor.withAlphaComponent(0.06).cgColor
        layer?.borderColor = NSColor.separatorColor.withAlphaComponent(0.45).cgColor
        layer?.borderWidth = 0.5
        translatesAutoresizingMaskIntoConstraints = false
        toolTip = "按住拖拽可直接将标注图拖入聊天窗口或访达"

        let nsThumb = NSImage(cgImage: thumbnailImage, size: NSSize(width: 24, height: 18))
        thumbView.image = nsThumb
        thumbView.imageScaling = .scaleProportionallyUpOrDown
        thumbView.wantsLayer = true
        thumbView.layer?.cornerRadius = 4
        thumbView.layer?.masksToBounds = true
        thumbView.translatesAutoresizingMaskIntoConstraints = false
        NSLayoutConstraint.activate([
            thumbView.widthAnchor.constraint(equalToConstant: 24),
            thumbView.heightAnchor.constraint(equalToConstant: 18)
        ])

        label.font = .systemFont(ofSize: 11.5, weight: .medium)
        label.textColor = .secondaryLabelColor

        let stack = NSStackView(views: [thumbView, label])
        stack.orientation = .horizontal
        stack.alignment = .centerY
        stack.spacing = 6
        stack.edgeInsets = NSEdgeInsets(top: 4, left: 6, bottom: 4, right: 10)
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

    func updateThumbnail(_ image: CGImage) {
        thumbView.image = NSImage(cgImage: image, size: NSSize(width: 28, height: 20))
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
        let previewFrame = bounds
        if let thumb = thumbView.image {
            draggingItem.setDraggingFrame(previewFrame, contents: thumb)
        } else {
            draggingItem.setDraggingFrame(previewFrame, contents: nil)
        }
        beginDraggingSession(with: [draggingItem], event: event, source: self)
    }

    func draggingSession(_ session: NSDraggingSession, sourceOperationMaskFor context: NSDraggingContext) -> NSDragOperation {
        context == .outsideApplication ? .copy : .copy
    }
}
