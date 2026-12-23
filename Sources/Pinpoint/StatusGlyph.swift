import AppKit

/// Menu bar version of the app icon: a capture frame around a comment pin.
/// Drawn in code so it stays sharp at any scale, and used as a template so macOS picks the colour.
enum StatusGlyph {
    static func image() -> NSImage {
        let image = NSImage(size: NSSize(width: 18, height: 18), flipped: false) { _ in
            guard let context = NSGraphicsContext.current?.cgContext else { return false }
            context.setStrokeColor(.black)
            context.setFillColor(.black)
            context.setLineWidth(1.5)
            context.setLineCap(.round)
            context.addPath(frame(center: CGPoint(x: 9, y: 9), side: 14, radius: 3.4, arm: 4))
            context.strokePath()

            context.addPath(pin(center: CGPoint(x: 9, y: 9), radius: 3.75, tip: 0.6))
            context.addEllipse(in: CGRect(x: 7.75, y: 7.75, width: 2.5, height: 2.5))
            context.fillPath(using: .evenOdd)
            return true
        }
        image.isTemplate = true
        image.accessibilityDescription = "Pinpoint"
        return image
    }

    private static func frame(center: CGPoint, side: CGFloat, radius: CGFloat, arm: CGFloat) -> CGPath {
        let path = CGMutablePath()
        for (sx, sy) in [(-1, -1), (1, -1), (1, 1), (-1, 1)] as [(CGFloat, CGFloat)] {
            let corner = CGPoint(x: center.x + sx * side / 2, y: center.y + sy * side / 2)
            let end = CGPoint(x: corner.x, y: corner.y - sy * arm)
            path.move(to: CGPoint(x: corner.x - sx * arm, y: corner.y))
            path.addArc(tangent1End: corner, tangent2End: end, radius: radius)
            path.addLine(to: end)
        }
        return path
    }

    /// A circle whose bottom-left corner points at the spot.
    private static func pin(center: CGPoint, radius: CGFloat, tip: CGFloat) -> CGPath {
        let path = CGMutablePath()
        let bottom = CGPoint(x: center.x, y: center.y - radius)
        path.move(to: bottom)
        path.addArc(center: center, radius: radius, startAngle: -.pi / 2, endAngle: .pi, clockwise: false)
        path.addArc(tangent1End: CGPoint(x: center.x - radius, y: center.y - radius), tangent2End: bottom, radius: tip)
        path.closeSubpath()
        return path
    }
}
