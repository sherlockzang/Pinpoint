import CoreGraphics
import Foundation

public struct WindowInfoSnapshot: Equatable, Sendable {
    public var windowID: UInt32
    public var ownerPID: pid_t
    public var ownerName: String
    public var windowTitle: String?
    /// Global Quartz coordinates (origin top-left of primary display, Y down).
    public var bounds: CGRect
    public var layer: Int
    public var alpha: Double

    public init(
        windowID: UInt32,
        ownerPID: pid_t,
        ownerName: String,
        windowTitle: String? = nil,
        bounds: CGRect,
        layer: Int = 0,
        alpha: Double = 1.0
    ) {
        self.windowID = windowID
        self.ownerPID = ownerPID
        self.ownerName = ownerName
        self.windowTitle = windowTitle
        self.bounds = bounds
        self.layer = layer
        self.alpha = alpha
    }
}

public enum WindowContextInspector {
    /// Captures on-screen window metadata in front-to-back z-order via `CGWindowListCopyWindowInfo`.
    public static func captureWindowSnapshots(excludingPID: pid_t) -> [WindowInfoSnapshot] {
        guard let rawList = CGWindowListCopyWindowInfo(
            [.optionOnScreenOnly, .excludeDesktopElements],
            kCGNullWindowID
        ) as? [[String: Any]] else {
            return []
        }

        var result: [WindowInfoSnapshot] = []
        result.reserveCapacity(rawList.count)

        for entry in rawList {
            guard let pidNum = entry[kCGWindowOwnerPID as String] as? NSNumber else { continue }
            let pid = pidNum.int32Value
            if pid == excludingPID { continue }

            let alpha = (entry[kCGWindowAlpha as String] as? NSNumber)?.doubleValue ?? 1.0
            if alpha <= 0.01 { continue }

            let layer = (entry[kCGWindowLayer as String] as? NSNumber)?.intValue ?? 0
            guard let boundsDict = entry[kCGWindowBounds as String] as? [String: Any],
                  let bounds = CGRect(dictionaryRepresentation: boundsDict as CFDictionary),
                  bounds.width >= 8, bounds.height >= 8 else {
                continue
            }

            let windowID = (entry[kCGWindowNumber as String] as? NSNumber)?.uint32Value ?? 0
            let ownerName = (entry[kCGWindowOwnerName as String] as? String) ?? ""
            let rawTitle = entry[kCGWindowName as String] as? String
            let title = rawTitle?.trimmingCharacters(in: .whitespacesAndNewlines)

            result.append(
                WindowInfoSnapshot(
                    windowID: windowID,
                    ownerPID: pid,
                    ownerName: ownerName,
                    windowTitle: (title?.isEmpty == false) ? title : nil,
                    bounds: bounds,
                    layer: layer,
                    alpha: alpha
                )
            )
        }

        return result
    }

    /// Front-most window under a global Quartz point that a user would expect to capture with one click.
    /// Covers normal windows, floating panels and open menus; skips the menu bar, Dock and tiny helper windows.
    public static func selectableWindow(at point: CGPoint, in windows: [WindowInfoSnapshot]) -> WindowInfoSnapshot? {
        windows.first { window in
            let isOrdinary = (0..<20).contains(window.layer) || window.layer == popUpMenuLayer
            return isOrdinary
                && !window.ownerName.isEmpty
                && !systemOwners.contains(window.ownerName)
                && window.bounds.width >= 40
                && window.bounds.height >= 40
                && window.bounds.contains(point)
        }
    }

    private static let popUpMenuLayer = 101
    private static let systemOwners: Set<String> = ["Window Server", "Dock"]

    public static func sourceContext(
        for window: WindowInfoSnapshot,
        displayID: UInt32,
        scaleFactor: CGFloat,
        bundleIdentifierResolver: (pid_t) -> String? = { _ in nil }
    ) -> SourceWindowContext {
        SourceWindowContext(
            appName: window.ownerName,
            windowTitle: window.windowTitle,
            bundleIdentifier: bundleIdentifierResolver(window.ownerPID),
            windowLogicalSize: window.bounds.size,
            displayID: displayID,
            scaleFactor: scaleFactor
        )
    }

    /// Selects the most likely source window behind a selection rectangle (in global Quartz coordinates).
    /// Prefers normal layer-0 windows containing the selection center; falls back to largest intersection ratio.
    public static func detectSourceWindow(
        forSelectionQuartzRect selectionRect: CGRect,
        displayID: UInt32,
        scaleFactor: CGFloat,
        windows: [WindowInfoSnapshot],
        bundleIdentifierResolver: (pid_t) -> String? = { _ in nil }
    ) -> SourceWindowContext? {
        let sel = selectionRect.standardized
        let selArea = max(1.0, sel.width * sel.height)
        let center = CGPoint(x: sel.midX, y: sel.midY)

        let normalCandidates = windows.filter {
            $0.layer == 0
                && !$0.ownerName.isEmpty
                && !systemOwners.contains($0.ownerName)
                && $0.alpha > 0.01
                && $0.bounds.intersects(sel)
        }

        if let hit = normalCandidates.first(where: { $0.bounds.contains(center) }) {
            return sourceContext(
                for: hit,
                displayID: displayID,
                scaleFactor: scaleFactor,
                bundleIdentifierResolver: bundleIdentifierResolver
            )
        }

        let bestByOverlap = normalCandidates.max { lhs, rhs in
            let li = lhs.bounds.intersection(sel)
            let ri = rhs.bounds.intersection(sel)
            return (li.width * li.height) / selArea < (ri.width * ri.height) / selArea
        }

        if let best = bestByOverlap {
            return sourceContext(
                for: best,
                displayID: displayID,
                scaleFactor: scaleFactor,
                bundleIdentifierResolver: bundleIdentifierResolver
            )
        }

        // Fall back to any visible intersecting window (e.g. menu bar popovers / panels).
        if let fallback = windows.first(where: {
            !$0.ownerName.isEmpty && $0.ownerName != "Window Server" && $0.bounds.contains(center)
        }) {
            return sourceContext(
                for: fallback,
                displayID: displayID,
                scaleFactor: scaleFactor,
                bundleIdentifierResolver: bundleIdentifierResolver
            )
        }

        return nil
    }
}
