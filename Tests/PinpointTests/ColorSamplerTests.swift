import CoreGraphics
import Foundation
import Testing
@testable import PinpointCore

@Suite("ColorSampler Tests")
struct ColorSamplerTests {
    @Test func samplesExactSRGBHex() throws {
        let srgb = CGColorSpace(name: CGColorSpace.sRGB)!
        let info = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        let ctx = try #require(CGContext(data: nil, width: 10, height: 10, bitsPerComponent: 8, bytesPerRow: 40, space: srgb, bitmapInfo: info))

        // Fill with #3B82F6
        ctx.setFillColor(CGColor(colorSpace: srgb, components: [59.0 / 255.0, 130.0 / 255.0, 246.0 / 255.0, 1.0])!)
        ctx.fill(CGRect(x: 0, y: 0, width: 10, height: 10))
        let image = try #require(ctx.makeImage())

        let sampled = try #require(ColorSampler.sampleSRGB(from: image, atPixelX: 5, pixelY: 5))
        #expect(sampled.hex == "#3B82F6")
    }

    @Test func convertsDisplayP3ExplicitlyToSRGB() throws {
        let p3 = try #require(CGColorSpace(name: CGColorSpace.displayP3))
        let srgb = ColorSampler.sRGBColorSpace
        let info = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        let ctx = try #require(CGContext(data: nil, width: 8, height: 8, bitsPerComponent: 8, bytesPerRow: 32, space: p3, bitmapInfo: info))

        // Saturated P3 green-ish color where Display P3 != sRGB channels.
        let p3Color = try #require(CGColor(colorSpace: p3, components: [0.2, 0.7, 0.3, 1.0]))
        ctx.setFillColor(p3Color)
        ctx.fill(CGRect(x: 0, y: 0, width: 8, height: 8))
        let p3Image = try #require(ctx.makeImage())

        let expected = try #require(ColorSampler.sRGBColor(from: p3Color))
        let sampled = try #require(ColorSampler.sampleSRGB(from: p3Image, atPixelX: 3, pixelY: 4))

        // Raw unconverted P3 (0.2, 0.7, 0.3) would be #33B34D; converted sRGB must differ noticeably.
        #expect(sampled.hex != "#33B34D")
        #expect(abs(Int(sampled.red) - Int(expected.red)) <= 1)
        #expect(abs(Int(sampled.green) - Int(expected.green)) <= 1)
        #expect(abs(Int(sampled.blue) - Int(expected.blue)) <= 1)
        #expect(p3Image.colorSpace?.name == p3.name)
        _ = srgb
    }

    @Test func patchSamplingHandlesEdgesSafely() throws {
        let srgb = ColorSampler.sRGBColorSpace
        let info = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        let ctx = try #require(CGContext(data: nil, width: 4, height: 4, bitsPerComponent: 8, bytesPerRow: 16, space: srgb, bitmapInfo: info))
        ctx.setFillColor(CGColor(colorSpace: srgb, components: [1.0, 0.0, 0.0, 1.0])!)
        ctx.fill(CGRect(x: 0, y: 0, width: 4, height: 4))
        let img = try #require(ctx.makeImage())

        let result = try #require(ColorSampler.sampleSRGBPatch(from: img, centerPixelX: 0, centerPixelY: 0, radius: 5))
        #expect(result.patchImage.width == 11)
        #expect(result.patchImage.height == 11)
        #expect(result.centerColor.hex == "#FF0000")
    }
}
