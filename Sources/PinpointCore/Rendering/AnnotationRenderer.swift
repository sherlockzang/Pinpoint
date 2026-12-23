import CoreGraphics
import CoreText
import Foundation
import ImageIO
import UniformTypeIdentifiers

public enum AnnotationRenderer {
    /// Renders the final annotated image at full native pixel resolution:
    /// 1) Applies irreversible pure-CPU pixel mosaic redactions directly on RGBA bytes.
    /// 2) Draws area boxes, arrows, and numbered badges using CoreGraphics + CoreText (no AppKit required).
    public static func render(baseImage: CGImage, document: AnnotationDocument) -> CGImage? {
        render(
            baseImage: baseImage,
            geometry: document.geometry,
            annotations: document.annotations,
            redactions: document.redactions,
            badgeTheme: document.badgeTheme
        )
    }

    public static func render(
        baseImage: CGImage,
        geometry: CaptureGeometry,
        annotations: [AnnotationItem],
        redactions: [RedactionRegion],
        badgeTheme: BadgeColorTheme
    ) -> CGImage? {
        let width = baseImage.width
        let height = baseImage.height
        guard width > 0, height > 0 else { return nil }

        let bytesPerRow = width * 4
        let bitmapInfo = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue

        guard let ctx = CGContext(
            data: nil,
            width: width,
            height: height,
            bitsPerComponent: 8,
            bytesPerRow: bytesPerRow,
            space: ColorSampler.sRGBColorSpace,
            bitmapInfo: bitmapInfo
        ) else {
            return nil
        }

        let imageRect = CGRect(x: 0, y: 0, width: width, height: height)
        ctx.draw(baseImage, in: imageRect)

        // Step A: Irreversible pure-CPU block mosaic redaction directly in RGBA buffer.
        if !redactions.isEmpty, let basePtr = ctx.data {
            let pixels = basePtr.assumingMemoryBound(to: UInt8.self)
            for region in redactions {
                applyMosaic(
                    to: pixels,
                    imageWidth: width,
                    imageHeight: height,
                    bytesPerRow: bytesPerRow,
                    region: region,
                    geometry: geometry
                )
            }
        }

        // Drawing helpers using logical-to-pixel scale.
        let scale = max(1.0, (geometry.scaleX + geometry.scaleY) * 0.5)
        let themeRGB = badgeTheme.rgb
        let themeColor = CGColor(
            colorSpace: ColorSampler.sRGBColorSpace,
            components: [themeRGB.r, themeRGB.g, themeRGB.b, 1.0]
        )!
        let whiteColor = CGColor(
            colorSpace: ColorSampler.sRGBColorSpace,
            components: [1.0, 1.0, 1.0, 1.0]
        )!
        let softFillColor = CGColor(
            colorSpace: ColorSampler.sRGBColorSpace,
            components: [themeRGB.r, themeRGB.g, themeRGB.b, 0.08]
        )!

        // Helper: convert top-left logical point to bottom-left pixel CGPoint.
        func toPixelCGPoint(_ logicalPoint: CGPoint) -> CGPoint {
            let px = logicalPoint.x * geometry.scaleX
            let py = CGFloat(height) - logicalPoint.y * geometry.scaleY
            return CGPoint(x: px, y: py)
        }

        // Helper: convert top-left logical rect to bottom-left pixel CGRect.
        func toPixelCGRect(_ logicalRect: CGRect) -> CGRect {
            let r = logicalRect.standardized
            let px = r.origin.x * geometry.scaleX
            let pw = r.size.width * geometry.scaleX
            let ph = r.size.height * geometry.scaleY
            let py = CGFloat(height) - r.origin.y * geometry.scaleY - ph
            return CGRect(x: px, y: py, width: pw, height: ph)
        }

        let badgeRadius = 12.0 * scale

        func clampBadgeCenter(_ pt: CGPoint) -> CGPoint {
            let pad = badgeRadius + 2.0 * scale
            let cx = max(pad, min(CGFloat(width) - pad, pt.x))
            let cy = max(pad, min(CGFloat(height) - pad, pt.y))
            return CGPoint(x: cx, y: cy)
        }

        // Step B: Draw box outlines & fills underneath badges.
        for item in annotations where item.kind == .box {
            let boxRect = toPixelCGRect(item.rect)
            let corner = min(6.0 * scale, min(boxRect.width, boxRect.height) * 0.25)
            let path = CGPath(roundedRect: boxRect, cornerWidth: corner, cornerHeight: corner, transform: nil)

            ctx.saveGState()
            ctx.addPath(path)
            ctx.setFillColor(softFillColor)
            ctx.fillPath()
            ctx.restoreGState()

            ctx.saveGState()
            ctx.addPath(path)
            ctx.setStrokeColor(CGColor(colorSpace: ColorSampler.sRGBColorSpace, components: [1, 1, 1, 0.9])!)
            ctx.setLineWidth(4.5 * scale)
            ctx.strokePath()
            ctx.restoreGState()

            ctx.saveGState()
            ctx.addPath(path)
            ctx.setStrokeColor(themeColor)
            ctx.setLineWidth(2.5 * scale)
            ctx.strokePath()
            ctx.restoreGState()
        }

        // Step C: Draw arrow shafts & filled arrowheads underneath badges.
        for item in annotations where item.kind == .arrow {
            let tip = toPixelCGPoint(item.point)
            // Start at the badge, which may have been pushed in from the image edge.
            let tail = clampBadgeCenter(toPixelCGPoint(item.tailPoint ?? item.point))
            drawArrow(
                in: ctx,
                from: tail,
                to: tip,
                scale: scale,
                themeColor: themeColor,
                whiteColor: whiteColor
            )
        }

        // Step D: Draw numbered badges on top for all annotations.
        for (index, item) in annotations.enumerated() {
            let number = index + 1
            let rawAnchor: CGPoint
            switch item.kind {
            case .pin:
                rawAnchor = toPixelCGPoint(item.point)
            case .box:
                let r = toPixelCGRect(item.rect)
                rawAnchor = CGPoint(x: r.minX, y: r.maxY)
            case .arrow:
                rawAnchor = toPixelCGPoint(item.tailPoint ?? item.point)
            }

            let center = clampBadgeCenter(rawAnchor)

            // If a pin badge had to be clamped away from the image edge, show a tiny exact anchor dot.
            if item.kind == .pin && hypot(center.x - rawAnchor.x, center.y - rawAnchor.y) > 4.0 * scale {
                let dotR = 3.0 * scale
                let dotRect = CGRect(x: rawAnchor.x - dotR, y: rawAnchor.y - dotR, width: dotR * 2, height: dotR * 2)
                ctx.saveGState()
                ctx.setFillColor(themeColor)
                ctx.fillEllipse(in: dotRect)
                ctx.setStrokeColor(whiteColor)
                ctx.setLineWidth(1.2 * scale)
                ctx.strokeEllipse(in: dotRect)
                ctx.restoreGState()
            }

            drawBadge(
                in: ctx,
                center: center,
                radius: badgeRadius,
                number: number,
                scale: scale,
                themeColor: themeColor,
                whiteColor: whiteColor
            )
        }

        return ctx.makeImage()
    }

    /// Returns a copy of `baseImage` with only pure-CPU mosaic redactions applied (for fast editor canvas preview).
    public static func renderRedactedPreview(
        baseImage: CGImage,
        geometry: CaptureGeometry,
        redactions: [RedactionRegion]
    ) -> CGImage? {
        guard !redactions.isEmpty else { return baseImage }
        return render(
            baseImage: baseImage,
            geometry: geometry,
            annotations: [],
            redactions: redactions,
            badgeTheme: .vermilion
        )
    }

    /// Encodes a `CGImage` as lossless PNG `Data`.
    public static func encodePNG(_ image: CGImage) -> Data? {
        let data = NSMutableData()
        guard let dest = CGImageDestinationCreateWithData(
            data as CFMutableData,
            UTType.png.identifier as CFString,
            1,
            nil
        ) else {
            return nil
        }
        CGImageDestinationAddImage(dest, image, nil)
        guard CGImageDestinationFinalize(dest) else {
            return nil
        }
        return data as Data
    }

    // MARK: - Private Mosaic & Drawing Helpers

    private static func applyMosaic(
        to pixels: UnsafeMutablePointer<UInt8>,
        imageWidth: Int,
        imageHeight: Int,
        bytesPerRow: Int,
        region: RedactionRegion,
        geometry: CaptureGeometry
    ) {
        let pxRect = CoordinateMapper.logicalRectToPixelRect(region.rect, geometry: geometry)
        let startX = max(0, min(imageWidth, Int(pxRect.minX.rounded(.down))))
        let startY = max(0, min(imageHeight, Int(pxRect.minY.rounded(.down))))
        let endX = max(startX, min(imageWidth, Int(pxRect.maxX.rounded(.up))))
        let endY = max(startY, min(imageHeight, Int(pxRect.maxY.rounded(.up))))
        guard endX > startX, endY > startY else { return }

        let avgScale = max(1.0, (geometry.scaleX + geometry.scaleY) * 0.5)
        let blockSize = max(8, Int((region.blockSizePoints * avgScale).rounded()))

        var by = startY
        while by < endY {
            let blockEndY = min(endY, by + blockSize)
            var bx = startX
            while bx < endX {
                let blockEndX = min(endX, bx + blockSize)

                var sumR: UInt64 = 0
                var sumG: UInt64 = 0
                var sumB: UInt64 = 0
                var sumA: UInt64 = 0
                var count: UInt64 = 0

                for y in by..<blockEndY {
                    let rowOffset = y * bytesPerRow
                    for x in bx..<blockEndX {
                        let idx = rowOffset + x * 4
                        sumR += UInt64(pixels[idx])
                        sumG += UInt64(pixels[idx + 1])
                        sumB += UInt64(pixels[idx + 2])
                        sumA += UInt64(pixels[idx + 3])
                        count += 1
                    }
                }

                guard count > 0 else {
                    bx = blockEndX
                    continue
                }

                let avgR = UInt8(sumR / count)
                let avgG = UInt8(sumG / count)
                let avgB = UInt8(sumB / count)
                let avgA = UInt8(sumA / count)

                for y in by..<blockEndY {
                    let rowOffset = y * bytesPerRow
                    for x in bx..<blockEndX {
                        let idx = rowOffset + x * 4
                        pixels[idx] = avgR
                        pixels[idx + 1] = avgG
                        pixels[idx + 2] = avgB
                        pixels[idx + 3] = avgA
                    }
                }

                bx = blockEndX
            }
            by = blockEndY
        }
    }

    private static func drawArrow(
        in ctx: CGContext,
        from tail: CGPoint,
        to tip: CGPoint,
        scale: CGFloat,
        themeColor: CGColor,
        whiteColor: CGColor
    ) {
        let dx = tip.x - tail.x
        let dy = tip.y - tail.y
        let length = hypot(dx, dy)
        guard length > 4.0 * scale else { return }

        let ux = dx / length
        let uy = dy / length
        let px = -uy
        let py = ux

        let headLength = min(18.0 * scale, length * 0.45)
        let headHalfWidth = headLength * 0.48
        let shaftEnd = CGPoint(x: tip.x - ux * (headLength * 0.72), y: tip.y - uy * (headLength * 0.72))

        let headPath = CGMutablePath()
        headPath.move(to: tip)
        headPath.addLine(to: CGPoint(x: tip.x - ux * headLength + px * headHalfWidth, y: tip.y - uy * headLength + py * headHalfWidth))
        headPath.addLine(to: CGPoint(x: tip.x - ux * headLength - px * headHalfWidth, y: tip.y - uy * headLength - py * headHalfWidth))
        headPath.closeSubpath()

        // White outer halo for high contrast on dark or light UIs.
        ctx.saveGState()
        ctx.setLineCap(.round)
        ctx.setLineJoin(.round)
        ctx.setStrokeColor(CGColor(colorSpace: ColorSampler.sRGBColorSpace, components: [1, 1, 1, 0.92])!)
        ctx.setLineWidth(6.0 * scale)
        ctx.move(to: tail)
        ctx.addLine(to: shaftEnd)
        ctx.strokePath()

        ctx.addPath(headPath)
        ctx.setStrokeColor(whiteColor)
        ctx.setLineWidth(3.0 * scale)
        ctx.strokePath()
        ctx.restoreGState()

        // Theme shaft + head fill.
        ctx.saveGState()
        ctx.setLineCap(.round)
        ctx.setStrokeColor(themeColor)
        ctx.setLineWidth(3.2 * scale)
        ctx.move(to: tail)
        ctx.addLine(to: shaftEnd)
        ctx.strokePath()

        ctx.addPath(headPath)
        ctx.setFillColor(themeColor)
        ctx.fillPath()
        ctx.restoreGState()
    }

    private static func drawBadge(
        in ctx: CGContext,
        center: CGPoint,
        radius: CGFloat,
        number: Int,
        scale: CGFloat,
        themeColor: CGColor,
        whiteColor: CGColor
    ) {
        let badgeRect = CGRect(
            x: center.x - radius,
            y: center.y - radius,
            width: radius * 2.0,
            height: radius * 2.0
        )

        ctx.saveGState()
        ctx.setShadow(
            offset: CGSize(width: 0, height: -1.5 * scale),
            blur: 4.0 * scale,
            color: CGColor(colorSpace: ColorSampler.sRGBColorSpace, components: [0, 0, 0, 0.38])
        )
        ctx.setFillColor(themeColor)
        ctx.fillEllipse(in: badgeRect)
        ctx.restoreGState()

        ctx.saveGState()
        ctx.setStrokeColor(whiteColor)
        ctx.setLineWidth(2.0 * scale)
        ctx.strokeEllipse(in: badgeRect)
        ctx.restoreGState()

        let text = "\(number)"
        let fontSize: CGFloat = number >= 10 ? 11.5 * scale : 13.0 * scale
        let font = CTFontCreateUIFontForLanguage(.emphasizedSystem, fontSize, nil)
            ?? CTFontCreateWithName("Helvetica-Bold" as CFString, fontSize, nil)
        let attrs: [CFString: Any] = [
            kCTFontAttributeName: font,
            kCTForegroundColorAttributeName: whiteColor
        ]
        guard let attrStr = CFAttributedStringCreate(nil, text as CFString, attrs as CFDictionary) else {
            return
        }
        let line = CTLineCreateWithAttributedString(attrStr)
        var ascent: CGFloat = 0
        var descent: CGFloat = 0
        var leading: CGFloat = 0
        let lineWidth = CGFloat(CTLineGetTypographicBounds(line, &ascent, &descent, &leading))

        let tx = center.x - lineWidth / 2.0
        let ty = center.y - (ascent - descent) / 2.0
        ctx.saveGState()
        ctx.textPosition = CGPoint(x: tx, y: ty)
        CTLineDraw(line, ctx)
        ctx.restoreGState()
    }
}
