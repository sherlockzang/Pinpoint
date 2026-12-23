import CoreGraphics
import Foundation

public enum AnnotationKind: String, Codable, Equatable, Sendable, CaseIterable {
    case pin
    case box
    case arrow

    public var displayName: String {
        switch self {
        case .pin: return tr("单点", "Pin")
        case .box: return tr("区域", "Area")
        case .arrow: return tr("箭头", "Arrow")
        }
    }
}

public struct AnnotationItem: Identifiable, Codable, Equatable, Sendable {
    public var id: UUID
    public var kind: AnnotationKind
    /// Top-left logical points within capture.
    /// - `.pin`: pin badge position
    /// - `.box`: top-left corner of rectangle
    /// - `.arrow`: arrow tip (pointing to target UI element)
    public var point: CGPoint
    /// Only used by `.box` (logical points).
    public var size: CGSize
    /// Only used by `.arrow`: arrow start/tail position where numbered badge sits.
    public var tailPoint: CGPoint?
    public var comment: String
    public var srgbColor: SRGBColor?
    public var ocrText: String?

    public init(
        id: UUID = UUID(),
        kind: AnnotationKind,
        point: CGPoint,
        size: CGSize = .zero,
        tailPoint: CGPoint? = nil,
        comment: String = "",
        srgbColor: SRGBColor? = nil,
        ocrText: String? = nil
    ) {
        self.id = id
        self.kind = kind
        self.point = point
        self.size = size
        self.tailPoint = tailPoint
        self.comment = comment
        self.srgbColor = srgbColor
        self.ocrText = ocrText
    }

    public var rect: CGRect {
        CGRect(origin: point, size: size).standardized
    }

    public var anchorPoint: CGPoint {
        switch kind {
        case .pin:
            return point
        case .box:
            return rect.origin
        case .arrow:
            return tailPoint ?? point
        }
    }

    public var samplePoint: CGPoint {
        switch kind {
        case .pin, .arrow:
            return point
        case .box:
            let r = rect
            return CGPoint(x: r.midX, y: r.midY)
        }
    }
}

public enum BoxCorner: CaseIterable, Sendable {
    case topLeft
    case topRight
    case bottomLeft
    case bottomRight
}

extension AnnotationItem {
    /// Smallest side a box can be drawn or resized to (logical points).
    public static let minimumBoxSide: CGFloat = 6

    /// Moves the whole annotation, stopping at the canvas edge without changing its shape.
    public func moved(by delta: CGVector, within canvas: CGSize) -> AnnotationItem {
        let extent: CGRect
        switch kind {
        case .pin:
            extent = CGRect(origin: point, size: .zero)
        case .box:
            extent = rect
        case .arrow:
            let tail = tailPoint ?? point
            extent = CGRect(x: min(point.x, tail.x), y: min(point.y, tail.y), width: abs(point.x - tail.x), height: abs(point.y - tail.y))
        }
        let dx = max(-extent.minX, min(canvas.width - extent.maxX, delta.dx))
        let dy = max(-extent.minY, min(canvas.height - extent.maxY, delta.dy))

        var result = self
        result.point = CGPoint(x: point.x + dx, y: point.y + dy)
        if let tailPoint {
            result.tailPoint = CGPoint(x: tailPoint.x + dx, y: tailPoint.y + dy)
        }
        return result
    }

    /// Drags one corner of a box while the opposite corner stays put.
    public func resized(corner: BoxCorner, to location: CGPoint, within canvas: CGSize) -> AnnotationItem {
        guard kind == .box else { return self }
        let r = rect
        let fixed: CGPoint
        switch corner {
        case .topLeft: fixed = CGPoint(x: r.maxX, y: r.maxY)
        case .topRight: fixed = CGPoint(x: r.minX, y: r.maxY)
        case .bottomLeft: fixed = CGPoint(x: r.maxX, y: r.minY)
        case .bottomRight: fixed = CGPoint(x: r.minX, y: r.minY)
        }

        func span(from anchor: CGFloat, to value: CGFloat, limit: CGFloat) -> (origin: CGFloat, length: CGFloat) {
            let end = max(0, min(limit, value))
            let length = max(Self.minimumBoxSide, abs(end - anchor))
            let growsForward = end >= anchor ? anchor + length <= limit : anchor - length < 0
            return (growsForward ? anchor : anchor - length, length)
        }
        let x = span(from: fixed.x, to: location.x, limit: canvas.width)
        let y = span(from: fixed.y, to: location.y, limit: canvas.height)

        var result = self
        result.point = CGPoint(x: x.origin, y: y.origin)
        result.size = CGSize(width: x.length, height: y.length)
        return result
    }
}

public struct RedactionRegion: Identifiable, Codable, Equatable, Sendable {
    public var id: UUID
    /// Top-left logical points within capture.
    public var rect: CGRect
    /// Mosaic block size in logical points.
    public var blockSizePoints: CGFloat

    public init(id: UUID = UUID(), rect: CGRect, blockSizePoints: CGFloat = 8.0) {
        self.id = id
        self.rect = rect.standardized
        self.blockSizePoints = max(3.0, blockSizePoints)
    }
}

public struct AnnotationDocument: Identifiable, Codable, Equatable, Sendable {
    public var id: UUID
    public var createdAt: Date
    public var imagePath: String
    public var rawImagePath: String?
    public var geometry: CaptureGeometry
    public var sourceContext: SourceWindowContext?
    public var annotations: [AnnotationItem]
    public var redactions: [RedactionRegion]
    public var globalNote: String
    public var badgeTheme: BadgeColorTheme

    public init(
        id: UUID = UUID(),
        createdAt: Date = Date(),
        imagePath: String,
        rawImagePath: String? = nil,
        geometry: CaptureGeometry,
        sourceContext: SourceWindowContext? = nil,
        annotations: [AnnotationItem] = [],
        redactions: [RedactionRegion] = [],
        globalNote: String = "",
        badgeTheme: BadgeColorTheme = .vermilion
    ) {
        self.id = id
        self.createdAt = createdAt
        self.imagePath = imagePath
        self.rawImagePath = rawImagePath
        self.geometry = geometry
        self.sourceContext = sourceContext
        self.annotations = annotations
        self.redactions = redactions
        self.globalNote = globalNote
        self.badgeTheme = badgeTheme
    }
}

public struct AnnotationSnapshot: Equatable, Sendable {
    public var annotations: [AnnotationItem]
    public var redactions: [RedactionRegion]

    public init(annotations: [AnnotationItem], redactions: [RedactionRegion]) {
        self.annotations = annotations
        self.redactions = redactions
    }
}

extension AnnotationSnapshot {
    /// Undo and redo only cover shapes. Text typed since the snapshot was taken is carried over
    /// so stepping back through the canvas never discards a comment.
    public func keepingComments(from live: [AnnotationItem]) -> AnnotationSnapshot {
        let comments = Dictionary(live.map { ($0.id, $0.comment) }, uniquingKeysWith: { _, latest in latest })
        var result = self
        for index in result.annotations.indices {
            if let comment = comments[result.annotations[index].id] {
                result.annotations[index].comment = comment
            }
        }
        return result
    }
}

public struct UndoRedoStack<State: Equatable & Sendable>: Sendable {
    private var undoHistory: [State] = []
    private var redoHistory: [State] = []
    public let capacity: Int

    public init(capacity: Int = 50) {
        self.capacity = max(1, capacity)
    }

    public var canUndo: Bool { !undoHistory.isEmpty }
    public var canRedo: Bool { !redoHistory.isEmpty }

    public mutating func recordBeforeMutation(_ previousState: State) {
        if undoHistory.last == previousState {
            return
        }
        undoHistory.append(previousState)
        if undoHistory.count > capacity {
            undoHistory.removeFirst(undoHistory.count - capacity)
        }
        redoHistory.removeAll(keepingCapacity: true)
    }

    public mutating func undo(currentState: State) -> State? {
        guard let previous = undoHistory.popLast() else { return nil }
        redoHistory.append(currentState)
        return previous
    }

    public mutating func redo(currentState: State) -> State? {
        guard let next = redoHistory.popLast() else { return nil }
        undoHistory.append(currentState)
        return next
    }

    public mutating func reset() {
        undoHistory.removeAll()
        redoHistory.removeAll()
    }
}
