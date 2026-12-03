import CoreGraphics
import Foundation

/// Annotation tools (spec 02, 2.2).
public enum AnnotationTool: String, Codable, CaseIterable, Sendable {
    case rectangle, ellipse, line, arrow, pencil, marker, mosaic, blur, text
    /// Paints the original pixels back over earlier annotations.
    case eraser
    /// A numbered badge; each one placed counts up (spec 02, 2.2).
    case number

    /// Tools whose shape is defined by two corner points.
    public var isBox: Bool {
        switch self {
        case .rectangle, .ellipse, .mosaic, .blur: return true
        default: return false
        }
    }

    /// Tools that record the whole pointer path.
    public var isFreehand: Bool { self == .pencil || self == .marker || self == .eraser }

    /// The other shape behind the same key: Tab switches between the two
    /// (spec 02, 2.2).
    public var sibling: AnnotationTool? {
        switch self {
        case .rectangle: return .ellipse
        case .ellipse: return .rectangle
        case .line: return .arrow
        case .arrow: return .line
        case .mosaic: return .blur
        case .blur: return .mosaic
        default: return nil
        }
    }

    /// Tools that paint with a colour. The others rework the pixels below.
    public var usesColor: Bool {
        switch self {
        case .mosaic, .blur, .eraser: return false
        default: return true
        }
    }
}

public struct AnnotationStyle: Equatable, Codable, Sendable {
    public var color: RGBColor
    /// 0...1. The marker keeps its own, lower value (spec 02, 2.3).
    public var opacity: Double
    public var lineWidth: Double
    public var fontSize: Double
    /// Block size for mosaic, radius for blur, in points.
    public var strength: Double

    public init(
        color: RGBColor = RGBColor(red: 237, green: 28, blue: 36), opacity: Double = 1, lineWidth: Double = 3,
        fontSize: Double = 18, strength: Double = 12
    ) {
        self.color = color
        self.opacity = opacity
        self.lineWidth = lineWidth
        self.fontSize = fontSize
        self.strength = strength
    }

    public static let minLineWidth = 1.0
    public static let maxLineWidth = 40.0

    /// Stroke width after `steps` notches of the wheel or presses of 1 / 2.
    public func adjustingLineWidth(steps: Int) -> AnnotationStyle {
        var copy = self
        copy.lineWidth = min(max(lineWidth + Double(steps), Self.minLineWidth), Self.maxLineWidth)
        return copy
    }

    public static func defaultStyle(for tool: AnnotationTool) -> AnnotationStyle {
        switch tool {
        case .marker: return AnnotationStyle(color: RGBColor(red: 255, green: 242, blue: 0), opacity: 0.4, lineWidth: 16)
        case .eraser: return AnnotationStyle(lineWidth: 16)
        default: return AnnotationStyle()
        }
    }
}

/// One annotation. Points are in the selection's own coordinate space: points
/// from its top-left corner, y down. This is the shared format both platforms
/// read and write.
public struct Annotation: Equatable, Codable, Identifiable, Sendable {
    public var id: UUID
    public var tool: AnnotationTool
    public var style: AnnotationStyle
    /// Box tools: two opposite corners. Line and arrow: start and end.
    /// Freehand tools: the path. Text: the top-left corner of the text.
    public var points: [CGPoint]
    public var text: String?

    public init(id: UUID = UUID(), tool: AnnotationTool, style: AnnotationStyle, points: [CGPoint], text: String? = nil) {
        self.id = id
        self.tool = tool
        self.style = style
        self.points = points
        self.text = text
    }

    /// The rectangle spanned by the first two points, normalised.
    public var box: CGRect {
        guard points.count >= 2 else { return .null }
        let a = points[0], b = points[1]
        return CGRect(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(a.x - b.x), height: abs(a.y - b.y))
    }

    /// Whether the annotation is too small to keep, e.g. an accidental click
    /// (spec 02, 2.2: an annotation added by mistake is dropped).
    public var isNegligible: Bool {
        switch tool {
        case .text:
            return (text ?? "").trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        case .number:
            return points.isEmpty || (text ?? "").isEmpty
        case .pencil, .marker, .eraser:
            return points.count < 2
        case .line, .arrow:
            guard points.count >= 2 else { return true }
            return hypot(points[1].x - points[0].x, points[1].y - points[0].y) < 2
        default:
            // A long, thin box is deliberate; only a box that is tiny in both
            // directions is an accident.
            return box.isNull || (box.width < 2 && box.height < 2)
        }
    }
}

/// The annotations of one capture or pin, with undo and redo.
public struct AnnotationDocument: Equatable, Codable, Sendable {
    public static let currentVersion = 1

    public var version = AnnotationDocument.currentVersion
    public private(set) var annotations: [Annotation] = []
    private var redoStack: [Annotation] = []

    public init() {}

    /// The number the next step badge gets: one more than the highest so far.
    public var nextNumber: Int {
        (annotations.filter { $0.tool == .number }.compactMap { Int($0.text ?? "") }.max() ?? 0) + 1
    }

    public var canUndo: Bool { !annotations.isEmpty }
    public var canRedo: Bool { !redoStack.isEmpty }
    public var isEmpty: Bool { annotations.isEmpty }

    /// Adds an annotation unless it is negligible. Adding clears redo.
    @discardableResult
    public mutating func add(_ annotation: Annotation) -> Bool {
        guard !annotation.isNegligible else { return false }
        annotations.append(annotation)
        redoStack.removeAll()
        return true
    }

    public mutating func undo() {
        guard let last = annotations.popLast() else { return }
        redoStack.append(last)
    }

    public mutating func redo() {
        guard let next = redoStack.popLast() else { return }
        annotations.append(next)
    }

    /// Shifts every annotation, including the ones waiting in redo. Used when
    /// the selection's origin moves, so that annotations stay over the same
    /// pixels of the frozen picture.
    public mutating func translate(dx: CGFloat, dy: CGFloat) {
        func shifted(_ annotation: Annotation) -> Annotation {
            var copy = annotation
            copy.points = annotation.points.map { CGPoint(x: $0.x + dx, y: $0.y + dy) }
            return copy
        }
        annotations = annotations.map(shifted)
        redoStack = redoStack.map(shifted)
    }

    /// Removes everything. This cannot be undone (spec 02, 2.5).
    public mutating func clear() {
        annotations.removeAll()
        redoStack.removeAll()
    }

    private enum CodingKeys: String, CodingKey { case version, annotations }
}

public enum AnnotationGeometry {
    /// Applies the Shift constraint for a tool (spec 02, 2.2): squares and
    /// circles for box tools, multiples of 45 degrees for lines and arrows.
    public static func constrained(_ point: CGPoint, from anchor: CGPoint, tool: AnnotationTool) -> CGPoint {
        let dx = point.x - anchor.x, dy = point.y - anchor.y
        if tool.isBox {
            let side = min(abs(dx), abs(dy))
            return CGPoint(x: anchor.x + (dx >= 0 ? side : -side), y: anchor.y + (dy >= 0 ? side : -side))
        }
        if tool == .line || tool == .arrow {
            let length = hypot(dx, dy)
            guard length > 0 else { return point }
            let step = Double.pi / 4
            let angle = (atan2(dy, dx) / step).rounded() * step
            return CGPoint(x: anchor.x + cos(angle) * length, y: anchor.y + sin(angle) * length)
        }
        return point
    }

    /// The three corners of an arrow head at `tip`. Its size depends on the
    /// stroke width only, not on the length of the line (spec 02, 2.2).
    public static func arrowHead(from start: CGPoint, to tip: CGPoint, lineWidth: CGFloat) -> [CGPoint] {
        let angle = atan2(tip.y - start.y, tip.x - start.x)
        let length = max(10, lineWidth * 4)
        let spread = CGFloat.pi / 7
        let left = CGPoint(x: tip.x - length * cos(angle - spread), y: tip.y - length * sin(angle - spread))
        let right = CGPoint(x: tip.x - length * cos(angle + spread), y: tip.y - length * sin(angle + spread))
        return [tip, left, right]
    }

    /// Where the shaft of an arrow should stop so that it does not poke through
    /// the tip of the head.
    public static func arrowShaftEnd(from start: CGPoint, to tip: CGPoint, lineWidth: CGFloat) -> CGPoint {
        let total = hypot(tip.x - start.x, tip.y - start.y)
        let length = max(10, lineWidth * 4) * cos(CGFloat.pi / 7)
        guard total > length else { return start }
        let ratio = (total - length) / total
        return CGPoint(x: start.x + (tip.x - start.x) * ratio, y: start.y + (tip.y - start.y) * ratio)
    }

    /// The radius of a step badge for a stroke size.
    public static func badgeRadius(lineWidth: CGFloat) -> CGFloat { max(9, lineWidth * 3 + 3) }

    /// Drops points that are closer than `minimumDistance` to the previous
    /// kept point, to keep freehand paths small without changing their shape.
    public static func thinned(_ points: [CGPoint], minimumDistance: CGFloat) -> [CGPoint] {
        guard var last = points.first else { return [] }
        var result = [last]
        for point in points.dropFirst() {
            let distance = hypot(point.x - last.x, point.y - last.y)
            // Exact repeats are dropped whatever the threshold.
            guard distance > 0, distance >= minimumDistance else { continue }
            result.append(point)
            last = point
        }
        if let final = points.last, final != result.last { result.append(final) }
        return result
    }
}

/// The preset palette shown on the toolbar (spec 02, 2.3).
public enum AnnotationPalette {
    public static let colors: [RGBColor] = [
        RGBColor(red: 0, green: 0, blue: 0),
        RGBColor(red: 127, green: 127, blue: 127),
        RGBColor(red: 237, green: 28, blue: 36),
        RGBColor(red: 255, green: 127, blue: 39),
        RGBColor(red: 255, green: 242, blue: 0),
        RGBColor(red: 34, green: 177, blue: 76),
        RGBColor(red: 0, green: 162, blue: 232),
        RGBColor(red: 63, green: 72, blue: 204),
        RGBColor(red: 163, green: 73, blue: 164),
        RGBColor(red: 255, green: 255, blue: 255),
    ]
}
