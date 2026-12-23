import CoreGraphics
import Foundation

public struct CaptureGeometry: Codable, Equatable, Sendable {
    public var logicalSize: CGSize
    public var pixelSize: CGSize
    public var scaleFactor: CGFloat

    public init(logicalSize: CGSize, pixelSize: CGSize, scaleFactor: CGFloat) {
        self.logicalSize = logicalSize
        self.pixelSize = pixelSize
        self.scaleFactor = max(1.0, scaleFactor)
    }

    public var scaleX: CGFloat {
        pixelSize.width / max(1.0, logicalSize.width)
    }

    public var scaleY: CGFloat {
        pixelSize.height / max(1.0, logicalSize.height)
    }

    public var scaleLabel: String {
        if abs(scaleFactor.rounded() - scaleFactor) < 0.01 {
            return "\(Int(scaleFactor.rounded()))x"
        }
        return String(format: "%.1fx", Double(scaleFactor))
    }
}

public struct SourceWindowContext: Codable, Equatable, Sendable {
    public var appName: String
    public var windowTitle: String?
    public var bundleIdentifier: String?
    public var windowLogicalSize: CGSize?
    public var displayID: UInt32
    public var scaleFactor: CGFloat

    public init(
        appName: String,
        windowTitle: String? = nil,
        bundleIdentifier: String? = nil,
        windowLogicalSize: CGSize? = nil,
        displayID: UInt32,
        scaleFactor: CGFloat
    ) {
        self.appName = appName
        self.windowTitle = windowTitle
        self.bundleIdentifier = bundleIdentifier
        self.windowLogicalSize = windowLogicalSize
        self.displayID = displayID
        self.scaleFactor = scaleFactor
    }

    public var shortSummary: String {
        var parts: [String] = [appName]
        if let title = windowTitle?.trimmingCharacters(in: .whitespacesAndNewlines), !title.isEmpty {
            parts.append(title)
        }
        return parts.joined(separator: " · ")
    }
}

public struct SRGBColor: Codable, Equatable, Sendable {
    public var red: UInt8
    public var green: UInt8
    public var blue: UInt8
    public var alpha: UInt8

    public init(red: UInt8, green: UInt8, blue: UInt8, alpha: UInt8 = 255) {
        self.red = red
        self.green = green
        self.blue = blue
        self.alpha = alpha
    }

    public var hex: String {
        String(format: "#%02X%02X%02X", red, green, blue)
    }

    public var normalizedComponents: (r: CGFloat, g: CGFloat, b: CGFloat) {
        (CGFloat(red) / 255.0, CGFloat(green) / 255.0, CGFloat(blue) / 255.0)
    }
}

/// One word, or the punctuation / space between two words, inside a recognised line.
public struct OCRTextSegment: Codable, Equatable, Sendable {
    public var text: String
    public var boundingBox: CGRect

    public init(text: String, boundingBox: CGRect) {
        self.text = text
        self.boundingBox = boundingBox
    }
}

public struct OCRTextBlock: Codable, Equatable, Sendable {
    public var text: String
    /// Top-left origin in logical points within the captured image.
    public var boundingBox: CGRect
    public var confidence: Float
    /// The line split into words, left to right. Empty when only the whole line is known.
    public var segments: [OCRTextSegment]

    public init(text: String, boundingBox: CGRect, confidence: Float, segments: [OCRTextSegment] = []) {
        self.text = text
        self.boundingBox = boundingBox
        self.confidence = confidence
        self.segments = segments
    }
}
