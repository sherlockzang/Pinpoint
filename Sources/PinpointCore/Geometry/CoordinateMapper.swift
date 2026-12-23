import CoreGraphics
import Foundation

public enum CoordinateMapper {
    /// Converts a rectangle from AppKit global coordinates (origin bottom-left of primary screen, Y up)
    /// to Quartz/CoreGraphics global coordinates (origin top-left of primary screen, Y down).
    public static func appKitRectToQuartz(_ rect: CGRect, primaryScreenHeight: CGFloat) -> CGRect {
        let r = rect.standardized
        return CGRect(
            x: r.origin.x,
            y: primaryScreenHeight - r.origin.y - r.size.height,
            width: r.size.width,
            height: r.size.height
        )
    }

    /// Converts a rectangle from Quartz/CoreGraphics global coordinates to AppKit global coordinates.
    public static func quartzRectToAppKit(_ rect: CGRect, primaryScreenHeight: CGFloat) -> CGRect {
        let r = rect.standardized
        return CGRect(
            x: r.origin.x,
            y: primaryScreenHeight - r.origin.y - r.size.height,
            width: r.size.width,
            height: r.size.height
        )
    }

    /// Converts a point in an AppKit view (bottom-left origin) to top-left origin coordinates.
    public static func appKitLocalPointToTopLeft(_ point: CGPoint, containerHeight: CGFloat) -> CGPoint {
        CGPoint(x: point.x, y: containerHeight - point.y)
    }

    /// Converts a rectangle in an AppKit view (bottom-left origin) to top-left origin coordinates.
    public static func appKitLocalRectToTopLeft(_ rect: CGRect, containerHeight: CGFloat) -> CGRect {
        let r = rect.standardized
        return CGRect(
            x: r.origin.x,
            y: containerHeight - r.origin.y - r.size.height,
            width: r.size.width,
            height: r.size.height
        )
    }

    /// Converts a top-left origin point back to CoreGraphics/AppKit bottom-left origin.
    public static func cgPointFromTopLeft(_ point: CGPoint, containerHeight: CGFloat) -> CGPoint {
        CGPoint(x: point.x, y: containerHeight - point.y)
    }

    /// Converts a top-left origin rectangle back to CoreGraphics/AppKit bottom-left origin.
    public static func cgRectFromTopLeft(_ rect: CGRect, containerHeight: CGFloat) -> CGRect {
        let r = rect.standardized
        return CGRect(
            x: r.origin.x,
            y: containerHeight - r.origin.y - r.size.height,
            width: r.size.width,
            height: r.size.height
        )
    }

    /// Maps a top-left logical selection rectangle on a display to a pixel-accurate `CGImage.cropping(to:)` rect,
    /// clamped within the image bounds.
    public static func topLeftRectToPixelCropRect(
        _ rect: CGRect,
        displayLogicalSize: CGSize,
        imagePixelSize: CGSize
    ) -> CGRect {
        let r = rect.standardized
        let sx = imagePixelSize.width / max(1.0, displayLogicalSize.width)
        let sy = imagePixelSize.height / max(1.0, displayLogicalSize.height)

        let minX = max(0, min(imagePixelSize.width - 1, floor(r.minX * sx)))
        let minY = max(0, min(imagePixelSize.height - 1, floor(r.minY * sy)))
        let maxX = max(minX + 1, min(imagePixelSize.width, ceil(r.maxX * sx)))
        let maxY = max(minY + 1, min(imagePixelSize.height, ceil(r.maxY * sy)))

        return CGRect(x: minX, y: minY, width: maxX - minX, height: maxY - minY)
    }

    /// Maps a top-left logical point to clamped pixel coordinates `(x, y)` inside `geometry.pixelSize`.
    public static func logicalPointToPixel(_ point: CGPoint, geometry: CaptureGeometry) -> (x: Int, y: Int) {
        let maxX = max(0, Int(geometry.pixelSize.width.rounded(.down)) - 1)
        let maxY = max(0, Int(geometry.pixelSize.height.rounded(.down)) - 1)

        let rawX = Int((point.x * geometry.scaleX).rounded(.toNearestOrAwayFromZero))
        let rawY = Int((point.y * geometry.scaleY).rounded(.toNearestOrAwayFromZero))

        return (
            x: max(0, min(maxX, rawX)),
            y: max(0, min(maxY, rawY))
        )
    }

    /// Maps a top-left logical rectangle to a top-left pixel rectangle clamped to `geometry.pixelSize`.
    public static func logicalRectToPixelRect(_ rect: CGRect, geometry: CaptureGeometry) -> CGRect {
        let r = rect.standardized
        let pw = max(1, geometry.pixelSize.width)
        let ph = max(1, geometry.pixelSize.height)

        let minX = max(0, min(pw, floor(r.minX * geometry.scaleX)))
        let minY = max(0, min(ph, floor(r.minY * geometry.scaleY)))
        let maxX = max(minX, min(pw, ceil(r.maxX * geometry.scaleX)))
        let maxY = max(minY, min(ph, ceil(r.maxY * geometry.scaleY)))

        return CGRect(x: minX, y: minY, width: maxX - minX, height: maxY - minY)
    }

    /// Returns clamped `(x%, y%)` relative percentages for a top-left logical point inside `logicalSize`.
    public static func relativePercent(for point: CGPoint, in logicalSize: CGSize) -> (xPercent: Double, yPercent: Double) {
        let w = max(1.0, Double(logicalSize.width))
        let h = max(1.0, Double(logicalSize.height))
        let xp = max(0.0, min(100.0, (Double(point.x) / w) * 100.0))
        let yp = max(0.0, min(100.0, (Double(point.y) / h) * 100.0))
        return (xp, yp)
    }

    /// Returns clamped relative percentage box `(x%, y%, w%, h%)`.
    public static func relativePercentRect(for rect: CGRect, in logicalSize: CGSize) -> (x: Double, y: Double, w: Double, h: Double) {
        let r = rect.standardized
        let w = max(1.0, Double(logicalSize.width))
        let h = max(1.0, Double(logicalSize.height))
        let xp = max(0.0, min(100.0, (Double(r.minX) / w) * 100.0))
        let yp = max(0.0, min(100.0, (Double(r.minY) / h) * 100.0))
        let wp = max(0.0, min(100.0, (Double(r.width) / w) * 100.0))
        let hp = max(0.0, min(100.0, (Double(r.height) / h) * 100.0))
        return (xp, yp, wp, hp)
    }

    /// Converts a Vision normalized bounding box (bottom-left origin, `[0,1]`) to top-left logical points.
    public static func visionNormalizedRectToTopLeft(_ rect: CGRect, logicalSize: CGSize) -> CGRect {
        let r = rect.standardized
        let w = logicalSize.width
        let h = logicalSize.height
        return CGRect(
            x: r.origin.x * w,
            y: (1.0 - r.origin.y - r.size.height) * h,
            width: r.size.width * w,
            height: r.size.height * h
        )
    }

    /// Converts a top-left logical rectangle to a Vision normalized ROI (bottom-left origin, `[0,1]`).
    public static func topLeftRectToVisionNormalized(_ rect: CGRect, logicalSize: CGSize) -> CGRect {
        let r = rect.standardized
        let w = max(1.0, logicalSize.width)
        let h = max(1.0, logicalSize.height)
        let x = max(0.0, min(1.0, r.origin.x / w))
        let yTop = max(0.0, min(1.0, r.origin.y / h))
        let width = max(0.0, min(1.0 - x, r.size.width / w))
        let height = max(0.0, min(1.0 - yTop, r.size.height / h))
        let yBottom = 1.0 - yTop - height
        return CGRect(x: x, y: max(0.0, yBottom), width: width, height: height)
    }
}
