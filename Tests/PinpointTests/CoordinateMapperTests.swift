import CoreGraphics
import Foundation
import Testing
@testable import PinpointCore

@Suite("CoordinateMapper Tests")
struct CoordinateMapperTests {
    @Test func retinaScaleMapping1x2x3x() {
        let logical = CGSize(width: 400, height: 300)

        for scale: CGFloat in [1.0, 2.0, 3.0] {
            let geom = CaptureGeometry(
                logicalSize: logical,
                pixelSize: CGSize(width: logical.width * scale, height: logical.height * scale),
                scaleFactor: scale
            )

            let px = CoordinateMapper.logicalPointToPixel(CGPoint(x: 120.5, y: 80.25), geometry: geom)
            #expect(px.x == Int((120.5 * scale).rounded(.toNearestOrAwayFromZero)))
            #expect(px.y == Int((80.25 * scale).rounded(.toNearestOrAwayFromZero)))

            // Clamp out-of-bounds points safely.
            let neg = CoordinateMapper.logicalPointToPixel(CGPoint(x: -50, y: -10), geometry: geom)
            #expect(neg.x == 0 && neg.y == 0)

            let over = CoordinateMapper.logicalPointToPixel(CGPoint(x: 9999, y: 9999), geometry: geom)
            #expect(over.x == Int(logical.width * scale) - 1)
            #expect(over.y == Int(logical.height * scale) - 1)
        }
    }

    @Test func topLeftCropRectRetina() {
        let displayLogical = CGSize(width: 1512, height: 982)
        let imagePixels = CGSize(width: 3024, height: 1964)
        let selection = CGRect(x: 100, y: 50, width: 200, height: 120)

        let crop = CoordinateMapper.topLeftRectToPixelCropRect(
            selection,
            displayLogicalSize: displayLogical,
            imagePixelSize: imagePixels
        )
        #expect(crop == CGRect(x: 200, y: 100, width: 400, height: 240))

        // Edge clamping should never exceed pixel bounds.
        let overflow = CGRect(x: 1450, y: 950, width: 200, height: 100)
        let clamped = CoordinateMapper.topLeftRectToPixelCropRect(
            overflow,
            displayLogicalSize: displayLogical,
            imagePixelSize: imagePixels
        )
        #expect(clamped.maxX == imagePixels.width)
        #expect(clamped.maxY == imagePixels.height)
        #expect(clamped.width >= 1 && clamped.height >= 1)
    }

    @Test func multiDisplayAppKitQuartzRoundTrip() {
        let primaryHeight: CGFloat = 1080
        let rects = [
            CGRect(x: 0, y: 0, width: 1920, height: 1080),       // Primary
            CGRect(x: 1920, y: 100, width: 1440, height: 900),   // Right secondary
            CGRect(x: -1440, y: 0, width: 1440, height: 900),    // Left secondary
            CGRect(x: 200, y: 1080, width: 1280, height: 720)    // Above primary
        ]

        for appKitRect in rects {
            let quartz = CoordinateMapper.appKitRectToQuartz(appKitRect, primaryScreenHeight: primaryHeight)
            let restored = CoordinateMapper.quartzRectToAppKit(quartz, primaryScreenHeight: primaryHeight)
            #expect(abs(restored.minX - appKitRect.minX) < 0.001)
            #expect(abs(restored.minY - appKitRect.minY) < 0.001)
            #expect(abs(restored.width - appKitRect.width) < 0.001)
            #expect(abs(restored.height - appKitRect.height) < 0.001)
        }
    }

    @Test func relativePercentAndVisionRoundTrip() {
        let size = CGSize(width: 800, height: 400)
        let pct = CoordinateMapper.relativePercent(for: CGPoint(x: 200, y: 300), in: size)
        #expect(abs(pct.xPercent - 25.0) < 0.001)
        #expect(abs(pct.yPercent - 75.0) < 0.001)

        let topLeftBox = CGRect(x: 160, y: 80, width: 240, height: 120)
        let visionBox = CoordinateMapper.topLeftRectToVisionNormalized(topLeftBox, logicalSize: size)
        #expect(abs(visionBox.minX - 0.2) < 0.001)
        #expect(abs(visionBox.minY - 0.5) < 0.001)
        #expect(abs(visionBox.width - 0.3) < 0.001)
        #expect(abs(visionBox.height - 0.3) < 0.001)

        let back = CoordinateMapper.visionNormalizedRectToTopLeft(visionBox, logicalSize: size)
        #expect(abs(back.minX - topLeftBox.minX) < 0.001)
        #expect(abs(back.minY - topLeftBox.minY) < 0.001)
        #expect(abs(back.width - topLeftBox.width) < 0.001)
        #expect(abs(back.height - topLeftBox.height) < 0.001)
    }
}
