import CoreGraphics
import Foundation

public enum ColorSampler {
    public static let sRGBColorSpace: CGColorSpace = CGColorSpace(name: CGColorSpace.sRGB)!

    /// Samples a single pixel from `image` at top-left pixel coordinates `(px, py)`
    /// and explicitly converts from the image's source color space (e.g. Display P3 / monitor ICC)
    /// into `CGColorSpace.sRGB`.
    public static func sampleSRGB(from image: CGImage, atPixelX px: Int, pixelY py: Int) -> SRGBColor? {
        guard image.width > 0, image.height > 0 else { return nil }
        let clampedX = max(0, min(image.width - 1, px))
        let clampedY = max(0, min(image.height - 1, py))

        // Cropping preserves the source CGColorSpace so drawing into an sRGB CGContext performs proper color management.
        guard let pixelImage = image.cropping(to: CGRect(x: clampedX, y: clampedY, width: 1, height: 1)) else {
            return nil
        }

        let bitmapInfo = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        guard let ctx = CGContext(
            data: nil,
            width: 1,
            height: 1,
            bitsPerComponent: 8,
            bytesPerRow: 4,
            space: sRGBColorSpace,
            bitmapInfo: bitmapInfo
        ) else {
            return nil
        }

        ctx.interpolationQuality = .none
        ctx.draw(pixelImage, in: CGRect(x: 0, y: 0, width: 1, height: 1))

        guard let pixel = ctx.data?.assumingMemoryBound(to: UInt8.self) else { return nil }
        return unpremultipliedColor(r: pixel[0], g: pixel[1], b: pixel[2], a: pixel[3])
    }

    /// Samples the sRGB color at a top-left logical point within `image` using `geometry` scale mapping.
    public static func sampleSRGB(
        from image: CGImage,
        atLogicalPoint point: CGPoint,
        geometry: CaptureGeometry
    ) -> SRGBColor? {
        let px = CoordinateMapper.logicalPointToPixel(point, geometry: geometry)
        return sampleSRGB(from: image, atPixelX: px.x, pixelY: px.y)
    }

    /// Extracts a `(2 * radius + 1) × (2 * radius + 1)` sRGB pixel patch centered on `(px, py)`
    /// for the live selection magnifier loupe. Handles image boundaries safely with dark fill padding.
    public static func sampleSRGBPatch(
        from image: CGImage,
        centerPixelX px: Int,
        centerPixelY py: Int,
        radius: Int = 5
    ) -> (patchImage: CGImage, centerColor: SRGBColor)? {
        guard image.width > 0, image.height > 0, radius >= 0 else { return nil }
        let side = radius * 2 + 1
        let clampedCenterX = max(0, min(image.width - 1, px))
        let clampedCenterY = max(0, min(image.height - 1, py))

        let desiredX = clampedCenterX - radius
        let desiredY = clampedCenterY - radius

        let srcMinX = max(0, desiredX)
        let srcMinY = max(0, desiredY)
        let srcMaxX = min(image.width, desiredX + side)
        let srcMaxY = min(image.height, desiredY + side)
        let srcRect = CGRect(x: srcMinX, y: srcMinY, width: max(0, srcMaxX - srcMinX), height: max(0, srcMaxY - srcMinY))

        let bytesPerRow = side * 4
        let bitmapInfo = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue

        guard let ctx = CGContext(
            data: nil,
            width: side,
            height: side,
            bitsPerComponent: 8,
            bytesPerRow: bytesPerRow,
            space: sRGBColorSpace,
            bitmapInfo: bitmapInfo
        ) else {
            return nil
        }

        // Fill padding around screen edges with dark slate.
        ctx.setFillColor(red: 0.08, green: 0.08, blue: 0.1, alpha: 1.0)
        ctx.fill(CGRect(x: 0, y: 0, width: side, height: side))

        if srcRect.width > 0, srcRect.height > 0, let cropped = image.cropping(to: srcRect) {
            ctx.interpolationQuality = .none
            let dstX = CGFloat(srcMinX - desiredX)
            let dstYTop = CGFloat(srcMinY - desiredY)
            // CGContext origin is bottom-left.
            let dstYBottom = CGFloat(side) - dstYTop - srcRect.height
            ctx.draw(cropped, in: CGRect(x: dstX, y: dstYBottom, width: srcRect.width, height: srcRect.height))
        }

        guard let buffer = ctx.data?.assumingMemoryBound(to: UInt8.self) else { return nil }
        let centerIndex = (radius * side + radius) * 4
        let centerColor = unpremultipliedColor(
            r: buffer[centerIndex],
            g: buffer[centerIndex + 1],
            b: buffer[centerIndex + 2],
            a: buffer[centerIndex + 3]
        )

        guard let patchImage = ctx.makeImage() else {
            return nil
        }
        return (patchImage, centerColor)
    }

    /// Converts any `CGColor` explicitly into `CGColorSpace.sRGB`.
    public static func sRGBColor(from cgColor: CGColor) -> SRGBColor? {
        guard let converted = cgColor.converted(to: sRGBColorSpace, intent: .defaultIntent, options: nil),
              let components = converted.components else {
            return nil
        }

        let r: CGFloat
        let g: CGFloat
        let b: CGFloat
        let a: CGFloat

        if components.count >= 4 {
            r = components[0]
            g = components[1]
            b = components[2]
            a = components[3]
        } else if components.count >= 2 {
            r = components[0]
            g = components[0]
            b = components[0]
            a = components[1]
        } else {
            return nil
        }

        func toByte(_ value: CGFloat) -> UInt8 {
            UInt8(max(0, min(255, (value * 255.0).rounded())))
        }
        return SRGBColor(red: toByte(r), green: toByte(g), blue: toByte(b), alpha: toByte(a))
    }

    private static func unpremultipliedColor(r: UInt8, g: UInt8, b: UInt8, a: UInt8) -> SRGBColor {
        if a == 255 || a == 0 {
            return SRGBColor(red: r, green: g, blue: b, alpha: a)
        }
        let af = Double(a) / 255.0
        func unpremul(_ c: UInt8) -> UInt8 {
            UInt8(max(0, min(255, (Double(c) / af).rounded())))
        }
        return SRGBColor(red: unpremul(r), green: unpremul(g), blue: unpremul(b), alpha: a)
    }
}
