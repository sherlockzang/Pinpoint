import CoreGraphics
import Foundation

/// Zoom / pan state of the annotation canvas. Pure geometry in view coordinates.
public struct CanvasViewport: Equatable, Sendable {
    public static let maximumZoom: CGFloat = 8

    public let logicalSize: CGSize
    public var padding: CGFloat = 14
    public var maximumFitScale: CGFloat = 1.5
    /// 1 means "fit to window".
    public private(set) var zoom: CGFloat = 1
    private var offset: CGVector = .zero

    public init(logicalSize: CGSize) {
        self.logicalSize = logicalSize
    }

    public var isZoomed: Bool { zoom > 1 }

    /// Where the whole image sits inside `bounds`, after zoom and pan.
    public func imageRect(in bounds: CGRect) -> CGRect {
        let fit = fitRect(in: bounds)
        guard isZoomed, !fit.isEmpty else { return fit }
        return zoomedRect(fit: fit, zoom: zoom, offset: clamped(offset, zoom: zoom, in: bounds))
    }

    /// Zooms while keeping the image point under `anchor` in place.
    public mutating func zoom(by factor: CGFloat, around anchor: CGPoint, in bounds: CGRect) {
        let current = imageRect(in: bounds)
        guard !current.isEmpty, factor > 0 else { return }
        let target = max(1, min(Self.maximumZoom, zoom * factor))
        guard target > 1 else {
            reset()
            return
        }

        let fit = fitRect(in: bounds)
        let size = CGSize(width: fit.width * target, height: fit.height * target)
        let nx = (anchor.x - current.minX) / current.width
        let ny = (anchor.y - current.minY) / current.height
        let origin = CGPoint(x: anchor.x - nx * size.width, y: anchor.y - ny * size.height)
        zoom = target
        offset = clamped(
            CGVector(dx: origin.x + size.width / 2 - fit.midX, dy: origin.y + size.height / 2 - fit.midY),
            zoom: target,
            in: bounds
        )
    }

    public mutating func pan(by delta: CGVector, in bounds: CGRect) {
        guard isZoomed else { return }
        offset = clamped(CGVector(dx: offset.dx + delta.dx, dy: offset.dy + delta.dy), zoom: zoom, in: bounds)
    }

    public mutating func reset() {
        zoom = 1
        offset = .zero
    }

    private func fitRect(in bounds: CGRect) -> CGRect {
        let available = bounds.insetBy(dx: padding, dy: padding)
        guard available.width > 10, available.height > 10 else { return .zero }
        let width = max(1, logicalSize.width)
        let height = max(1, logicalSize.height)
        let scale = min(available.width / width, available.height / height, maximumFitScale)
        let size = CGSize(width: width * scale, height: height * scale)
        return CGRect(
            x: available.midX - size.width / 2,
            y: available.midY - size.height / 2,
            width: size.width,
            height: size.height
        )
    }

    private func zoomedRect(fit: CGRect, zoom: CGFloat, offset: CGVector) -> CGRect {
        let size = CGSize(width: fit.width * zoom, height: fit.height * zoom)
        return CGRect(
            x: fit.midX + offset.dx - size.width / 2,
            y: fit.midY + offset.dy - size.height / 2,
            width: size.width,
            height: size.height
        )
    }

    /// An axis that already fits stays centred; otherwise the image may not be dragged past its own edge.
    private func clamped(_ offset: CGVector, zoom: CGFloat, in bounds: CGRect) -> CGVector {
        let available = bounds.insetBy(dx: padding, dy: padding)
        let fit = fitRect(in: bounds)
        let slackX = max(0, (fit.width * zoom - available.width) / 2)
        let slackY = max(0, (fit.height * zoom - available.height) / 2)
        return CGVector(
            dx: max(-slackX, min(slackX, offset.dx)),
            dy: max(-slackY, min(slackY, offset.dy))
        )
    }
}
