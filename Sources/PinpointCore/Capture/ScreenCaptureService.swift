import CoreGraphics
import Foundation
import ScreenCaptureKit

public enum ScreenCaptureError: LocalizedError, Sendable {
    case permissionDenied
    case noDisplaysFound
    case captureFailed(String)

    public var errorDescription: String? {
        switch self {
        case .permissionDenied:
            return tr("未授予「屏幕录制」权限，请在系统设置 → 隐私与安全性 → 屏幕录制中允许 Pinpoint。", "Pinpoint does not have Screen Recording permission. Allow it in System Settings → Privacy & Security → Screen Recording.")
        case .noDisplaysFound:
            return tr("未检测到可截取的活跃显示器。", "No active display was found.")
        case .captureFailed(let message):
            return tr("截图失败：\(message)", "Capture failed: \(message)")
        }
    }
}

public struct CapturedDisplay: @unchecked Sendable {
    public let displayID: UInt32
    /// Global Quartz frame (origin top-left of primary display, Y down).
    public let quartzFrame: CGRect
    public let logicalSize: CGSize
    public let scaleFactor: CGFloat
    public let image: CGImage

    public init(
        displayID: UInt32,
        quartzFrame: CGRect,
        logicalSize: CGSize,
        scaleFactor: CGFloat,
        image: CGImage
    ) {
        self.displayID = displayID
        self.quartzFrame = quartzFrame
        self.logicalSize = logicalSize
        self.scaleFactor = scaleFactor
        self.image = image
    }
}

public enum ScreenCaptureService {
    public static func hasScreenRecordingPermission() -> Bool {
        CGPreflightScreenCaptureAccess()
    }

    @discardableResult
    public static func requestScreenRecordingPermission() -> Bool {
        CGRequestScreenCaptureAccess()
    }

    /// Captures all active displays at native Retina pixel resolution using ScreenCaptureKit.
    /// Excludes windows belonging to `excludingPID`.
    public static func captureAllDisplays(
        excludingPID: pid_t,
        displayScales: [UInt32: CGFloat] = [:]
    ) async throws -> [CapturedDisplay] {
        guard hasScreenRecordingPermission() else {
            throw ScreenCaptureError.permissionDenied
        }

        let content: SCShareableContent
        do {
            content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        } catch {
            throw ScreenCaptureError.captureFailed(error.localizedDescription)
        }

        guard !content.displays.isEmpty else {
            throw ScreenCaptureError.noDisplaysFound
        }

        let excludedWindows = content.windows.filter { window in
            window.owningApplication?.processID == excludingPID
        }

        // Capture every display at the same moment so multi-display setups do not wait one by one.
        return try await withThrowingTaskGroup(of: (Int, CapturedDisplay).self) { group in
            for (index, display) in content.displays.enumerated() {
                let source = CaptureSource(display: display, excludedWindows: excludedWindows)
                group.addTask {
                    (index, try await capture(source, displayScales: displayScales))
                }
            }
            var results: [(Int, CapturedDisplay)] = []
            for try await item in group {
                results.append(item)
            }
            return results.sorted { $0.0 < $1.0 }.map(\.1)
        }
    }

    /// ScreenCaptureKit's descriptors are immutable snapshots, so handing them to a child task is safe.
    private struct CaptureSource: @unchecked Sendable {
        let display: SCDisplay
        let excludedWindows: [SCWindow]
    }

    private static func capture(
        _ source: CaptureSource,
        displayScales: [UInt32: CGFloat]
    ) async throws -> CapturedDisplay {
        let display = source.display
        let displayID = display.displayID
        let logicalSize = CGSize(width: CGFloat(display.width), height: CGFloat(display.height))
        let quartzFrame = CGDisplayBounds(displayID)
        let scale = max(1.0, displayScales[displayID] ?? inferredScaleFactor(for: displayID, logicalSize: logicalSize))

        let filter = SCContentFilter(display: display, excludingWindows: source.excludedWindows)
        let config = SCStreamConfiguration()
        config.width = max(1, Int((logicalSize.width * scale).rounded()))
        config.height = max(1, Int((logicalSize.height * scale).rounded()))
        config.scalesToFit = false
        config.showsCursor = false
        config.captureResolution = .best
        config.pixelFormat = kCVPixelFormatType_32BGRA

        do {
            let image = try await SCScreenshotManager.captureImage(
                contentFilter: filter,
                configuration: config
            )
            let actualScaleX = CGFloat(image.width) / max(1.0, logicalSize.width)
            let effectiveScale = actualScaleX > 0.1 ? actualScaleX : scale
            return CapturedDisplay(
                displayID: displayID,
                quartzFrame: quartzFrame,
                logicalSize: logicalSize,
                scaleFactor: effectiveScale,
                image: image
            )
        } catch {
            throw ScreenCaptureError.captureFailed(tr("显示器 \(displayID)：\(error.localizedDescription)", "Display \(displayID): \(error.localizedDescription)"))
        }
    }

    private static func inferredScaleFactor(for displayID: CGDirectDisplayID, logicalSize: CGSize) -> CGFloat {
        guard let mode = CGDisplayCopyDisplayMode(displayID), logicalSize.width > 0 else {
            return 2.0
        }
        let ratio = CGFloat(mode.pixelWidth) / logicalSize.width
        return max(1.0, ratio)
    }
}
