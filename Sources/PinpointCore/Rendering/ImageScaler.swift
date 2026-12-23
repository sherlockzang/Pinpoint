import CoreGraphics
import Foundation

public enum ImageScaler {
    /// High-quality resample to an exact pixel size, keeping the source colour space.
    public static func resized(_ image: CGImage, toPixelWidth width: Int, height: Int) -> CGImage? {
        guard width > 0, height > 0 else { return nil }
        if width == image.width, height == image.height { return image }
        let space = image.colorSpace.flatMap { $0.model == .rgb && $0.supportsOutput ? $0 : nil } ?? ColorSampler.sRGBColorSpace
        guard let ctx = CGContext(
            data: nil,
            width: width,
            height: height,
            bitsPerComponent: 8,
            bytesPerRow: 0,
            space: space,
            bitmapInfo: CGBitmapInfo.byteOrder32Little.rawValue | CGImageAlphaInfo.premultipliedFirst.rawValue
        ) else { return nil }
        ctx.interpolationQuality = .high
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
        return ctx.makeImage()
    }

    /// Downsized copy whose longest side is at most `maxPixelSide`, so previews do not retain full screenshots.
    public static func thumbnail(of image: CGImage, maxPixelSide: Int) -> CGImage? {
        let longest = max(image.width, image.height)
        guard longest > maxPixelSide else { return image }
        let ratio = CGFloat(maxPixelSide) / CGFloat(longest)
        return resized(
            image,
            toPixelWidth: max(1, Int((CGFloat(image.width) * ratio).rounded())),
            height: max(1, Int((CGFloat(image.height) * ratio).rounded()))
        )
    }
}
