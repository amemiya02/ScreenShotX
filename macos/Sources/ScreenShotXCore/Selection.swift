import CoreGraphics
import Foundation

/// The eight resize handles around a selection.
public enum SelectionHandle: CaseIterable, Sendable {
    case topLeft, top, topRight, right, bottomRight, bottom, bottomLeft, left
}

public enum SelectionEdge: Sendable {
    case left, right, top, bottom
}

/// Selection geometry for the capture screen.
///
/// All coordinates are in points in a top-left-origin space with y growing
/// downwards (the same space `CGDisplayBounds` uses), so one model covers every
/// display. Rectangles are kept on whole points.
public enum SelectionGeometry {
    /// The rectangle spanned by a drag. Both end points are part of the result,
    /// so dragging from x=300 to x=800 gives a width of 501 (spec 01, 1.4).
    public static func rect(
        from anchor: CGPoint, to current: CGPoint, square: Bool = false, within bounds: CGRect
    ) -> CGRect {
        let a = clamp(anchor, to: bounds)
        var c = clamp(current, to: bounds)
        if square {
            let side = min(abs(c.x - a.x), abs(c.y - a.y))
            c = CGPoint(
                x: a.x + (c.x >= a.x ? side : -side),
                y: a.y + (c.y >= a.y ? side : -side))
        }
        let minX = floor(min(a.x, c.x))
        let minY = floor(min(a.y, c.y))
        let maxX = floor(max(a.x, c.x))
        let maxY = floor(max(a.y, c.y))
        let rect = CGRect(x: minX, y: minY, width: maxX - minX + 1, height: maxY - minY + 1)
        return rect.intersection(bounds)
    }

    /// Moves the rectangle, keeping it fully inside `bounds`.
    public static func moved(_ rect: CGRect, dx: CGFloat, dy: CGFloat, within bounds: CGRect) -> CGRect {
        var r = rect.offsetBy(dx: dx, dy: dy)
        if r.minX < bounds.minX { r.origin.x = bounds.minX }
        if r.minY < bounds.minY { r.origin.y = bounds.minY }
        if r.maxX > bounds.maxX { r.origin.x = bounds.maxX - r.width }
        if r.maxY > bounds.maxY { r.origin.y = bounds.maxY - r.height }
        return r
    }

    /// Pushes one edge outwards by `amount` points, stopping at `bounds`.
    public static func grown(_ rect: CGRect, edge: SelectionEdge, by amount: CGFloat, within bounds: CGRect) -> CGRect {
        var minX = rect.minX, minY = rect.minY, maxX = rect.maxX, maxY = rect.maxY
        switch edge {
        case .left: minX = max(bounds.minX, minX - amount)
        case .right: maxX = min(bounds.maxX, maxX + amount)
        case .top: minY = max(bounds.minY, minY - amount)
        case .bottom: maxY = min(bounds.maxY, maxY + amount)
        }
        return CGRect(x: minX, y: minY, width: maxX - minX, height: maxY - minY)
    }

    /// Pulls one edge inwards by `amount` points. The rectangle never gets
    /// smaller than one point in either direction.
    public static func shrunk(_ rect: CGRect, edge: SelectionEdge, by amount: CGFloat) -> CGRect {
        var minX = rect.minX, minY = rect.minY, maxX = rect.maxX, maxY = rect.maxY
        switch edge {
        case .left: minX = min(maxX - 1, minX + amount)
        case .right: maxX = max(minX + 1, maxX - amount)
        case .top: minY = min(maxY - 1, minY + amount)
        case .bottom: maxY = max(minY + 1, maxY - amount)
        }
        return CGRect(x: minX, y: minY, width: maxX - minX, height: maxY - minY)
    }

    /// The rectangle after dragging `handle` to `point`. Dragging a handle past
    /// the opposite side flips the rectangle instead of producing a negative
    /// size.
    public static func resized(
        _ rect: CGRect, handle: SelectionHandle, to point: CGPoint, within bounds: CGRect
    ) -> CGRect {
        // Handles sit on the rectangle's edges, and an edge may lie exactly on
        // the far side of the bounds, so the limit here is inclusive.
        let p = CGPoint(
            x: min(max(point.x, bounds.minX), bounds.maxX), y: min(max(point.y, bounds.minY), bounds.maxY))
        var x0 = rect.minX, y0 = rect.minY, x1 = rect.maxX, y1 = rect.maxY
        switch handle {
        case .topLeft: x0 = p.x; y0 = p.y
        case .top: y0 = p.y
        case .topRight: x1 = p.x; y0 = p.y
        case .right: x1 = p.x
        case .bottomRight: x1 = p.x; y1 = p.y
        case .bottom: y1 = p.y
        case .bottomLeft: x0 = p.x; y1 = p.y
        case .left: x0 = p.x
        }
        let minX = floor(min(x0, x1)), maxX = floor(max(x0, x1))
        let minY = floor(min(y0, y1)), maxY = floor(max(y0, y1))
        return CGRect(x: minX, y: minY, width: max(1, maxX - minX), height: max(1, maxY - minY))
    }

    /// The centre point of a handle.
    public static func point(of handle: SelectionHandle, in rect: CGRect) -> CGPoint {
        switch handle {
        case .topLeft: return CGPoint(x: rect.minX, y: rect.minY)
        case .top: return CGPoint(x: rect.midX, y: rect.minY)
        case .topRight: return CGPoint(x: rect.maxX, y: rect.minY)
        case .right: return CGPoint(x: rect.maxX, y: rect.midY)
        case .bottomRight: return CGPoint(x: rect.maxX, y: rect.maxY)
        case .bottom: return CGPoint(x: rect.midX, y: rect.maxY)
        case .bottomLeft: return CGPoint(x: rect.minX, y: rect.maxY)
        case .left: return CGPoint(x: rect.minX, y: rect.midY)
        }
    }

    /// The handle under `point`, if any. Corners win over edges. Edge handles
    /// respond along the whole edge, not only at its midpoint.
    public static func handle(at point: CGPoint, in rect: CGRect, tolerance: CGFloat) -> SelectionHandle? {
        // On a small selection several corners are within tolerance at once;
        // the nearest one is the one under the pointer.
        let corners: [SelectionHandle] = [.topLeft, .topRight, .bottomRight, .bottomLeft]
        var best: (handle: SelectionHandle, distance: CGFloat)?
        for corner in corners {
            let c = self.point(of: corner, in: rect)
            guard abs(point.x - c.x) <= tolerance && abs(point.y - c.y) <= tolerance else { continue }
            let distance = hypot(point.x - c.x, point.y - c.y)
            if best == nil || distance < best!.distance { best = (corner, distance) }
        }
        if let best { return best.handle }
        let insideX = point.x >= rect.minX - tolerance && point.x <= rect.maxX + tolerance
        let insideY = point.y >= rect.minY - tolerance && point.y <= rect.maxY + tolerance
        if insideX && abs(point.y - rect.minY) <= tolerance { return .top }
        if insideX && abs(point.y - rect.maxY) <= tolerance { return .bottom }
        if insideY && abs(point.x - rect.minX) <= tolerance { return .left }
        if insideY && abs(point.x - rect.maxX) <= tolerance { return .right }
        return nil
    }

    public static func clamp(_ point: CGPoint, to bounds: CGRect) -> CGPoint {
        CGPoint(
            x: min(max(point.x, bounds.minX), bounds.maxX - 1),
            y: min(max(point.y, bounds.minY), bounds.maxY - 1))
    }

    /// Where the size label goes: just above the top-left corner, or inside the
    /// selection when there is no room above (spec 01, 1.4).
    public static func sizeLabelOrigin(
        for rect: CGRect, labelSize: CGSize, gap: CGFloat, within bounds: CGRect
    ) -> CGPoint {
        var origin = CGPoint(x: rect.minX, y: rect.minY - gap - labelSize.height)
        if origin.y < bounds.minY { origin.y = rect.minY + gap }
        if origin.x + labelSize.width > bounds.maxX { origin.x = bounds.maxX - labelSize.width }
        if origin.x < bounds.minX { origin.x = bounds.minX }
        return origin
    }

    /// Where the toolbar goes: below the selection and right-aligned with it;
    /// above it when there is no room below; inside it at the bottom when there
    /// is no room above either (spec 02, 2.6).
    public static func toolbarOrigin(
        for rect: CGRect, toolbarSize: CGSize, gap: CGFloat, within bounds: CGRect
    ) -> CGPoint {
        var x = rect.maxX - toolbarSize.width
        if x < bounds.minX { x = bounds.minX }
        if x + toolbarSize.width > bounds.maxX { x = bounds.maxX - toolbarSize.width }
        var y = rect.maxY + gap
        if y + toolbarSize.height > bounds.maxY {
            y = rect.minY - gap - toolbarSize.height
            if y < bounds.minY { y = rect.maxY - gap - toolbarSize.height }
        }
        return CGPoint(x: x, y: y)
    }
}

/// The capture screen's top-level state (spec 01, 1.4).
public enum CaptureState: Equatable, Sendable {
    /// Nothing chosen yet; the window under the pointer is highlighted.
    case noRegion
    /// A region exists and can be adjusted.
    case region
    /// An annotation tool is active.
    case editing
}

public enum CaptureInput: Equatable, Sendable {
    case rightClick
    case escape
    case regionChosen
    case toolSelected
    case toolDeselected
}

public enum CaptureTransition: Equatable, Sendable {
    case stay(CaptureState)
    case quit
}

public enum CaptureStateMachine {
    /// Transitions as observed on the reference product, macOS 2.11.3.
    public static func next(from state: CaptureState, on input: CaptureInput) -> CaptureTransition {
        switch (state, input) {
        case (_, .escape): return .quit
        case (.noRegion, .rightClick): return .quit
        case (.region, .rightClick): return .stay(.noRegion)
        // In editing, a right click ends the shape being drawn; it does not
        // leave editing.
        case (.editing, .rightClick): return .stay(.editing)
        case (.noRegion, .regionChosen): return .stay(.region)
        case (_, .regionChosen): return .stay(state)
        case (.region, .toolSelected), (.editing, .toolSelected): return .stay(.editing)
        case (.noRegion, .toolSelected): return .stay(.noRegion)
        case (.editing, .toolDeselected): return .stay(.region)
        case (_, .toolDeselected): return .stay(state)
        }
    }
}
