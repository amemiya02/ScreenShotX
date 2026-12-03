import CoreGraphics
import XCTest

@testable import ScreenShotXCore

final class SelectionGeometryTests: XCTestCase {
    typealias G = SelectionGeometry

    /// A typical single display.
    let main = CGRect(x: 0, y: 0, width: 1920, height: 1080)
    /// A display whose origin is not (0, 0).
    let offset = CGRect(x: 100, y: 50, width: 800, height: 600)
    /// A display to the left of the main one.
    let left = CGRect(x: -1920, y: 0, width: 1920, height: 1080)

    func r(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat) -> CGRect {
        CGRect(x: x, y: y, width: w, height: h)
    }

    // MARK: rect(from:to:)

    func testDragEndPointsAreInclusive() {
        let rect = G.rect(from: CGPoint(x: 300, y: 300), to: CGPoint(x: 800, y: 600), within: main)
        XCTAssertEqual(rect, r(300, 300, 501, 301))
    }

    func testDragInAnyDirectionGivesSameRect() {
        let a = CGPoint(x: 300, y: 300), b = CGPoint(x: 800, y: 600)
        let expected = r(300, 300, 501, 301)
        XCTAssertEqual(G.rect(from: a, to: b, within: main), expected)
        XCTAssertEqual(G.rect(from: b, to: a, within: main), expected)
        XCTAssertEqual(G.rect(from: CGPoint(x: 800, y: 300), to: CGPoint(x: 300, y: 600), within: main), expected)
        XCTAssertEqual(G.rect(from: CGPoint(x: 300, y: 600), to: CGPoint(x: 800, y: 300), within: main), expected)
    }

    func testClickWithoutDragIsOnePoint() {
        let p = CGPoint(x: 10, y: 20)
        XCTAssertEqual(G.rect(from: p, to: p, within: main), r(10, 20, 1, 1))
    }

    func testFractionalPointsAreFloored() {
        let rect = G.rect(from: CGPoint(x: 300.7, y: 300.2), to: CGPoint(x: 800.9, y: 600.5), within: main)
        XCTAssertEqual(rect, r(300, 300, 501, 301))
    }

    func testSquareInAllFourDirections() {
        let a = CGPoint(x: 500, y: 500)
        // Down-right: the shorter side (50) wins.
        XCTAssertEqual(G.rect(from: a, to: CGPoint(x: 600, y: 550), square: true, within: main), r(500, 500, 51, 51))
        // Down-left.
        XCTAssertEqual(G.rect(from: a, to: CGPoint(x: 400, y: 550), square: true, within: main), r(450, 500, 51, 51))
        // Up-right.
        XCTAssertEqual(G.rect(from: a, to: CGPoint(x: 600, y: 450), square: true, within: main), r(500, 450, 51, 51))
        // Up-left.
        XCTAssertEqual(G.rect(from: a, to: CGPoint(x: 400, y: 450), square: true, within: main), r(450, 450, 51, 51))
    }

    func testSquareUsesShorterSideWhenHeightIsLonger() {
        let rect = G.rect(from: CGPoint(x: 500, y: 500), to: CGPoint(x: 520, y: 900), square: true, within: main)
        XCTAssertEqual(rect, r(500, 500, 21, 21))
    }

    func testSquareStaysSquareWhenClamped() {
        // Drag far beyond the top-left corner.
        let rect = G.rect(from: CGPoint(x: 10, y: 10), to: CGPoint(x: -50, y: 200), square: true, within: main)
        XCTAssertEqual(rect, r(0, 10, 11, 11))
        XCTAssertEqual(rect.width, rect.height)
    }

    func testSquareWithZeroSide() {
        let rect = G.rect(from: CGPoint(x: 10, y: 10), to: CGPoint(x: 10, y: 400), square: true, within: main)
        XCTAssertEqual(rect, r(10, 10, 1, 1))
    }

    func testDragIsClampedToBounds() {
        XCTAssertEqual(
            G.rect(from: CGPoint(x: -100, y: -100), to: CGPoint(x: 5000, y: 5000), within: main), main)
        XCTAssertEqual(
            G.rect(from: CGPoint(x: 1900, y: 1000), to: CGPoint(x: 5000, y: 5000), within: main),
            r(1900, 1000, 20, 80))
    }

    func testDragWithOffsetBounds() {
        XCTAssertEqual(G.rect(from: .zero, to: CGPoint(x: 5000, y: 5000), within: offset), offset)
        XCTAssertEqual(
            G.rect(from: CGPoint(x: 150, y: 100), to: CGPoint(x: 250, y: 200), within: offset),
            r(150, 100, 101, 101))
    }

    func testDragOnNegativeOriginDisplay() {
        let rect = G.rect(from: CGPoint(x: -1900, y: 10), to: CGPoint(x: -1000, y: 500), within: left)
        XCTAssertEqual(rect, r(-1900, 10, 901, 491))
        // Dragging towards the main display is stopped at the last point of this display.
        let clamped = G.rect(from: CGPoint(x: -100, y: 10), to: CGPoint(x: 500, y: 20), within: left)
        XCTAssertEqual(clamped.maxX, 0)
        XCTAssertEqual(clamped, r(-100, 10, 100, 11))
        XCTAssertEqual(G.rect(from: CGPoint(x: -5000, y: -5000), to: CGPoint(x: 5000, y: 5000), within: left), left)
    }

    func testNegativeFractionsFloorTowardsMinusInfinity() {
        let rect = G.rect(from: CGPoint(x: -10.5, y: 5), to: CGPoint(x: -5, y: 5), within: left)
        XCTAssertEqual(rect.minX, -11)
    }

    func testClamp() {
        XCTAssertEqual(G.clamp(CGPoint(x: -5, y: -5), to: main), CGPoint(x: 0, y: 0))
        XCTAssertEqual(G.clamp(CGPoint(x: 5000, y: 5000), to: main), CGPoint(x: 1919, y: 1079))
        XCTAssertEqual(G.clamp(CGPoint(x: 5, y: 7), to: main), CGPoint(x: 5, y: 7))
        XCTAssertEqual(G.clamp(CGPoint(x: 0, y: 0), to: offset), CGPoint(x: 100, y: 50))
        XCTAssertEqual(G.clamp(CGPoint(x: 5000, y: 5000), to: offset), CGPoint(x: 899, y: 649))
        XCTAssertEqual(G.clamp(CGPoint(x: 5, y: 5), to: left), CGPoint(x: -1, y: 5))
    }

    // MARK: moved

    func testMovedInside() {
        XCTAssertEqual(G.moved(r(100, 100, 200, 100), dx: 5, dy: -7, within: main), r(105, 93, 200, 100))
        XCTAssertEqual(G.moved(r(100, 100, 200, 100), dx: 0, dy: 0, within: main), r(100, 100, 200, 100))
    }

    func testMovedStopsAtEveryEdge() {
        let rect = r(100, 100, 200, 100)
        XCTAssertEqual(G.moved(rect, dx: -500, dy: 0, within: main), r(0, 100, 200, 100))
        XCTAssertEqual(G.moved(rect, dx: 5000, dy: 0, within: main), r(1720, 100, 200, 100))
        XCTAssertEqual(G.moved(rect, dx: 0, dy: -500, within: main), r(100, 0, 200, 100))
        XCTAssertEqual(G.moved(rect, dx: 0, dy: 5000, within: main), r(100, 980, 200, 100))
        XCTAssertEqual(G.moved(rect, dx: -5000, dy: -5000, within: main), r(0, 0, 200, 100))
        XCTAssertEqual(G.moved(rect, dx: 5000, dy: 5000, within: main), r(1720, 980, 200, 100))
    }

    func testMovedKeepsSizeAndFlushWithEdgeIsAllowed() {
        let flush = r(1720, 980, 200, 100)
        XCTAssertEqual(G.moved(flush, dx: 1, dy: 1, within: main), flush)
        XCTAssertEqual(G.moved(flush, dx: -1, dy: -1, within: main), r(1719, 979, 200, 100))
    }

    func testMovedWithOffsetAndNegativeBounds() {
        let rect = r(200, 100, 100, 100)
        XCTAssertEqual(G.moved(rect, dx: -5000, dy: -5000, within: offset), r(100, 50, 100, 100))
        XCTAssertEqual(G.moved(rect, dx: 5000, dy: 5000, within: offset), r(800, 550, 100, 100))
        let neg = r(-1900, 10, 200, 100)
        XCTAssertEqual(G.moved(neg, dx: -100, dy: 0, within: left), r(-1920, 10, 200, 100))
        XCTAssertEqual(G.moved(neg, dx: 5000, dy: 0, within: left), r(-200, 10, 200, 100))
    }

    // MARK: grown

    func testGrownEachEdge() {
        let rect = r(100, 100, 200, 100)
        XCTAssertEqual(G.grown(rect, edge: .left, by: 5, within: main), r(95, 100, 205, 100))
        XCTAssertEqual(G.grown(rect, edge: .right, by: 5, within: main), r(100, 100, 205, 100))
        XCTAssertEqual(G.grown(rect, edge: .top, by: 5, within: main), r(100, 95, 200, 105))
        XCTAssertEqual(G.grown(rect, edge: .bottom, by: 5, within: main), r(100, 100, 200, 105))
        XCTAssertEqual(G.grown(rect, edge: .left, by: 0, within: main), rect)
    }

    func testGrownStopsAtBounds() {
        let rect = r(100, 100, 200, 100)
        XCTAssertEqual(G.grown(rect, edge: .left, by: 5000, within: main), r(0, 100, 300, 100))
        XCTAssertEqual(G.grown(rect, edge: .right, by: 5000, within: main), r(100, 100, 1820, 100))
        XCTAssertEqual(G.grown(rect, edge: .top, by: 5000, within: main), r(100, 0, 200, 200))
        XCTAssertEqual(G.grown(rect, edge: .bottom, by: 5000, within: main), r(100, 100, 200, 980))
    }

    func testGrownAtBoundsDoesNothing() {
        XCTAssertEqual(G.grown(main, edge: .left, by: 3, within: main), main)
        XCTAssertEqual(G.grown(main, edge: .right, by: 3, within: main), main)
        XCTAssertEqual(G.grown(main, edge: .top, by: 3, within: main), main)
        XCTAssertEqual(G.grown(main, edge: .bottom, by: 3, within: main), main)
    }

    func testGrownWithOffsetAndNegativeBounds() {
        let rect = r(200, 100, 100, 100)
        XCTAssertEqual(G.grown(rect, edge: .left, by: 5000, within: offset), r(100, 100, 200, 100))
        XCTAssertEqual(G.grown(rect, edge: .top, by: 5000, within: offset), r(200, 50, 100, 150))
        XCTAssertEqual(G.grown(rect, edge: .right, by: 5000, within: offset), r(200, 100, 700, 100))
        XCTAssertEqual(G.grown(rect, edge: .bottom, by: 5000, within: offset), r(200, 100, 100, 550))
        XCTAssertEqual(G.grown(r(-1900, 10, 100, 100), edge: .left, by: 5000, within: left), r(-1920, 10, 120, 100))
        XCTAssertEqual(G.grown(r(-1900, 10, 100, 100), edge: .right, by: 5000, within: left), r(-1900, 10, 1900, 100))
    }

    // MARK: shrunk

    func testShrunkEachEdge() {
        let rect = r(100, 100, 200, 100)
        XCTAssertEqual(G.shrunk(rect, edge: .left, by: 5), r(105, 100, 195, 100))
        XCTAssertEqual(G.shrunk(rect, edge: .right, by: 5), r(100, 100, 195, 100))
        XCTAssertEqual(G.shrunk(rect, edge: .top, by: 5), r(100, 105, 200, 95))
        XCTAssertEqual(G.shrunk(rect, edge: .bottom, by: 5), r(100, 100, 200, 95))
    }

    func testShrunkNeverBelowOnePoint() {
        let rect = r(100, 100, 200, 100)
        XCTAssertEqual(G.shrunk(rect, edge: .left, by: 5000), r(299, 100, 1, 100))
        XCTAssertEqual(G.shrunk(rect, edge: .right, by: 5000), r(100, 100, 1, 100))
        XCTAssertEqual(G.shrunk(rect, edge: .top, by: 5000), r(100, 199, 200, 1))
        XCTAssertEqual(G.shrunk(rect, edge: .bottom, by: 5000), r(100, 100, 200, 1))
        // A one point rectangle stays put.
        let tiny = r(10, 10, 1, 1)
        for edge in [SelectionEdge.left, .right, .top, .bottom] {
            XCTAssertEqual(G.shrunk(tiny, edge: edge, by: 1), tiny)
        }
    }

    func testShrunkRepeatedNeverGoesNegative() {
        var rect = r(0, 0, 5, 5)
        for _ in 0..<20 {
            rect = G.shrunk(rect, edge: .left, by: 1)
            rect = G.shrunk(rect, edge: .top, by: 1)
        }
        XCTAssertEqual(rect.width, 1)
        XCTAssertEqual(rect.height, 1)
    }

    func testShrunkStaysInsideOriginalRect() {
        let rect = r(-1900, 10, 200, 100)
        let s = G.shrunk(rect, edge: .left, by: 50)
        XCTAssertEqual(s, r(-1850, 10, 150, 100))
        XCTAssertTrue(rect.contains(s))
    }

    // MARK: resized

    func testResizedEveryHandleMovesOnlyItsEdges() {
        let rect = r(100, 100, 200, 100)  // x 100...300, y 100...200
        XCTAssertEqual(G.resized(rect, handle: .topLeft, to: CGPoint(x: 50, y: 60), within: main), r(50, 60, 250, 140))
        XCTAssertEqual(G.resized(rect, handle: .top, to: CGPoint(x: 999, y: 60), within: main), r(100, 60, 200, 140))
        XCTAssertEqual(G.resized(rect, handle: .topRight, to: CGPoint(x: 400, y: 60), within: main), r(100, 60, 300, 140))
        XCTAssertEqual(G.resized(rect, handle: .right, to: CGPoint(x: 400, y: 999), within: main), r(100, 100, 300, 100))
        XCTAssertEqual(G.resized(rect, handle: .bottomRight, to: CGPoint(x: 400, y: 300), within: main), r(100, 100, 300, 200))
        XCTAssertEqual(G.resized(rect, handle: .bottom, to: CGPoint(x: 999, y: 300), within: main), r(100, 100, 200, 200))
        XCTAssertEqual(G.resized(rect, handle: .bottomLeft, to: CGPoint(x: 50, y: 300), within: main), r(50, 100, 250, 200))
        XCTAssertEqual(G.resized(rect, handle: .left, to: CGPoint(x: 50, y: 999), within: main), r(50, 100, 250, 100))
    }

    func testResizedFlipsPastOppositeSide() {
        let rect = r(100, 100, 200, 100)
        // Right handle dragged past the left edge.
        XCTAssertEqual(G.resized(rect, handle: .right, to: CGPoint(x: 50, y: 0), within: main), r(50, 100, 50, 100))
        // Left handle dragged past the right edge.
        XCTAssertEqual(G.resized(rect, handle: .left, to: CGPoint(x: 400, y: 0), within: main), r(300, 100, 100, 100))
        // Top handle past the bottom edge.
        XCTAssertEqual(G.resized(rect, handle: .top, to: CGPoint(x: 0, y: 500), within: main), r(100, 200, 200, 300))
        // Bottom handle past the top edge.
        XCTAssertEqual(G.resized(rect, handle: .bottom, to: CGPoint(x: 0, y: 40), within: main), r(100, 40, 200, 60))
        // Corner past both opposite sides.
        XCTAssertEqual(G.resized(rect, handle: .topLeft, to: CGPoint(x: 500, y: 500), within: main), r(300, 200, 200, 300))
        XCTAssertEqual(G.resized(rect, handle: .bottomRight, to: CGPoint(x: 0, y: 0), within: main), r(0, 0, 100, 100))
    }

    func testResizedNeverProducesZeroOrNegativeSize() {
        let rect = r(100, 100, 200, 100)
        let collapsed = G.resized(rect, handle: .right, to: CGPoint(x: 100, y: 0), within: main)
        XCTAssertGreaterThanOrEqual(collapsed.width, 1)
        XCTAssertGreaterThanOrEqual(collapsed.height, 1)
        let c2 = G.resized(rect, handle: .bottom, to: CGPoint(x: 0, y: 100), within: main)
        XCTAssertGreaterThanOrEqual(c2.height, 1)
    }

    func testResizedClampsToBoundsOnMinSide() {
        let rect = r(100, 100, 200, 100)
        XCTAssertEqual(G.resized(rect, handle: .topLeft, to: CGPoint(x: -50, y: -50), within: main), r(0, 0, 300, 200))
        XCTAssertEqual(G.resized(rect, handle: .topLeft, to: CGPoint(x: 0, y: 0), within: offset), r(100, 50, 200, 150))
        let neg = r(-1900, 10, 200, 100)
        XCTAssertEqual(G.resized(neg, handle: .left, to: CGPoint(x: -5000, y: 0), within: left), r(-1920, 10, 220, 100))
    }

    func testResizedResultStaysInsideBounds() {
        let rect = r(100, 100, 200, 100)
        for handle in SelectionHandle.allCases {
            for p in [CGPoint(x: -9999, y: -9999), CGPoint(x: 9999, y: 9999), CGPoint(x: -9999, y: 9999)] {
                let out = G.resized(rect, handle: handle, to: p, within: main)
                XCTAssertTrue(main.contains(out), "\(handle) to \(p) gave \(out)")
            }
        }
    }

    /// The selection can be created over the whole display (drag gives `main`), so
    /// dragging the right or bottom handle to the display edge must reach it too.
    func testResizedCanReachRightAndBottomBoundsEdge() {
        let rect = r(100, 100, 200, 100)
        let right = G.resized(rect, handle: .right, to: CGPoint(x: 5000, y: 0), within: main)
        XCTAssertEqual(right.maxX, main.maxX)
        let bottom = G.resized(rect, handle: .bottom, to: CGPoint(x: 0, y: 5000), within: main)
        XCTAssertEqual(bottom.maxY, main.maxY)
        let corner = G.resized(rect, handle: .bottomRight, to: CGPoint(x: 5000, y: 5000), within: main)
        XCTAssertEqual(corner, r(100, 100, 1820, 980))
    }

    func testResizedFullDisplayKeepsFullDisplayWhenDraggingLeftHandleWithinIt() {
        let out = G.resized(main, handle: .left, to: CGPoint(x: 0, y: 0), within: main)
        XCTAssertEqual(out, main)
    }

    func testResizedOffsetBoundsRightEdge() {
        let rect = r(200, 100, 100, 100)
        let out = G.resized(rect, handle: .right, to: CGPoint(x: 5000, y: 0), within: offset)
        XCTAssertEqual(out.maxX, offset.maxX)
    }

    // MARK: handle points and hit testing

    func testHandlePoints() {
        let rect = r(100, 100, 200, 100)
        XCTAssertEqual(G.point(of: .topLeft, in: rect), CGPoint(x: 100, y: 100))
        XCTAssertEqual(G.point(of: .top, in: rect), CGPoint(x: 200, y: 100))
        XCTAssertEqual(G.point(of: .topRight, in: rect), CGPoint(x: 300, y: 100))
        XCTAssertEqual(G.point(of: .right, in: rect), CGPoint(x: 300, y: 150))
        XCTAssertEqual(G.point(of: .bottomRight, in: rect), CGPoint(x: 300, y: 200))
        XCTAssertEqual(G.point(of: .bottom, in: rect), CGPoint(x: 200, y: 200))
        XCTAssertEqual(G.point(of: .bottomLeft, in: rect), CGPoint(x: 100, y: 200))
        XCTAssertEqual(G.point(of: .left, in: rect), CGPoint(x: 100, y: 150))
    }

    func testHitTestCorners() {
        let rect = r(100, 100, 200, 100)
        for handle in [SelectionHandle.topLeft, .topRight, .bottomRight, .bottomLeft] {
            let p = G.point(of: handle, in: rect)
            XCTAssertEqual(G.handle(at: p, in: rect, tolerance: 6), handle)
            XCTAssertEqual(G.handle(at: CGPoint(x: p.x + 4, y: p.y - 3), in: rect, tolerance: 6), handle)
        }
    }

    func testHitTestEdgeHandlesRespondAlongTheWholeEdge() {
        let rect = r(100, 100, 200, 100)
        XCTAssertEqual(G.handle(at: CGPoint(x: 150, y: 100), in: rect, tolerance: 6), .top)
        XCTAssertEqual(G.handle(at: CGPoint(x: 250, y: 103), in: rect, tolerance: 6), .top)
        XCTAssertEqual(G.handle(at: CGPoint(x: 150, y: 200), in: rect, tolerance: 6), .bottom)
        XCTAssertEqual(G.handle(at: CGPoint(x: 100, y: 130), in: rect, tolerance: 6), .left)
        XCTAssertEqual(G.handle(at: CGPoint(x: 296, y: 170), in: rect, tolerance: 6), .right)
        XCTAssertEqual(G.handle(at: CGPoint(x: 200, y: 100), in: rect, tolerance: 6), .top)
    }

    func testHitTestMissesAndBoundary() {
        let rect = r(100, 100, 200, 100)
        XCTAssertNil(G.handle(at: CGPoint(x: 200, y: 150), in: rect, tolerance: 6))  // interior
        XCTAssertNil(G.handle(at: CGPoint(x: 0, y: 0), in: rect, tolerance: 6))
        XCTAssertNil(G.handle(at: CGPoint(x: 200, y: 93), in: rect, tolerance: 6))  // just outside
        XCTAssertNil(G.handle(at: CGPoint(x: 90, y: 50), in: rect, tolerance: 6))  // left of rect, above it
        XCTAssertEqual(G.handle(at: CGPoint(x: 200, y: 94), in: rect, tolerance: 6), .top)  // exactly on tolerance
        XCTAssertEqual(G.handle(at: CGPoint(x: 94, y: 94), in: rect, tolerance: 6), .topLeft)
        XCTAssertNil(G.handle(at: CGPoint(x: 100, y: 100), in: rect, tolerance: -1))
    }

    func testCornersWinOverEdges() {
        let rect = r(100, 100, 200, 100)
        // Within tolerance of both the top edge and the left edge.
        XCTAssertEqual(G.handle(at: CGPoint(x: 103, y: 104), in: rect, tolerance: 6), .topLeft)
        XCTAssertEqual(G.handle(at: CGPoint(x: 297, y: 197), in: rect, tolerance: 6), .bottomRight)
    }

    /// On a tiny rectangle the pointer sitting exactly on a handle must pick that handle.
    func testHitTestOnTinyRectPicksTheHandleUnderThePointer() {
        let tiny = r(100, 100, 4, 4)
        XCTAssertEqual(G.handle(at: G.point(of: .topLeft, in: tiny), in: tiny, tolerance: 6), .topLeft)
        XCTAssertEqual(G.handle(at: G.point(of: .topRight, in: tiny), in: tiny, tolerance: 6), .topRight)
        XCTAssertEqual(G.handle(at: G.point(of: .bottomRight, in: tiny), in: tiny, tolerance: 6), .bottomRight)
        XCTAssertEqual(G.handle(at: G.point(of: .bottomLeft, in: tiny), in: tiny, tolerance: 6), .bottomLeft)
    }

    func testHitTestWithOffsetAndNegativeRects() {
        let rect = r(-1900, 10, 200, 100)
        XCTAssertEqual(G.handle(at: CGPoint(x: -1900, y: 10), in: rect, tolerance: 4), .topLeft)
        XCTAssertEqual(G.handle(at: CGPoint(x: -1800, y: 10), in: rect, tolerance: 4), .top)
        XCTAssertEqual(G.handle(at: CGPoint(x: -1700, y: 60), in: rect, tolerance: 4), .right)
    }

    // MARK: size label

    func testSizeLabelAboveTopLeft() {
        let o = G.sizeLabelOrigin(for: r(300, 300, 200, 100), labelSize: CGSize(width: 80, height: 20), gap: 4, within: main)
        XCTAssertEqual(o, CGPoint(x: 300, y: 276))
    }

    func testSizeLabelInsideWhenNoRoomAbove() {
        let size = CGSize(width: 80, height: 20)
        XCTAssertEqual(
            G.sizeLabelOrigin(for: r(300, 10, 200, 100), labelSize: size, gap: 4, within: main), CGPoint(x: 300, y: 14))
        XCTAssertEqual(
            G.sizeLabelOrigin(for: r(300, 0, 200, 100), labelSize: size, gap: 4, within: main), CGPoint(x: 300, y: 4))
    }

    func testSizeLabelJustFitsAbove() {
        // 24 - 4 - 20 == 0 == bounds.minY: still above.
        let o = G.sizeLabelOrigin(for: r(300, 24, 200, 100), labelSize: CGSize(width: 80, height: 20), gap: 4, within: main)
        XCTAssertEqual(o, CGPoint(x: 300, y: 0))
    }

    func testSizeLabelShiftedLeftAtRightEdge() {
        let size = CGSize(width: 80, height: 20)
        let o = G.sizeLabelOrigin(for: r(1900, 300, 20, 100), labelSize: size, gap: 4, within: main)
        XCTAssertEqual(o, CGPoint(x: 1840, y: 276))
    }

    func testSizeLabelFlushAtRightEdgeIsNotShifted() {
        let size = CGSize(width: 80, height: 20)
        let o = G.sizeLabelOrigin(for: r(1840, 300, 80, 100), labelSize: size, gap: 4, within: main)
        XCTAssertEqual(o.x, 1840)
    }

    func testSizeLabelWiderThanBoundsStartsAtLeftEdge() {
        let o = G.sizeLabelOrigin(
            for: r(10, 300, 20, 100), labelSize: CGSize(width: 3000, height: 20), gap: 4, within: main)
        XCTAssertEqual(o.x, 0)
    }

    func testSizeLabelWithOffsetAndNegativeBounds() {
        let size = CGSize(width: 80, height: 20)
        // offset bounds: y=50 is the top, 60 - 4 - 20 = 36 < 50 so inside.
        XCTAssertEqual(
            G.sizeLabelOrigin(for: r(200, 60, 100, 100), labelSize: size, gap: 4, within: offset), CGPoint(x: 200, y: 64))
        // Right edge of the offset display is 900.
        XCTAssertEqual(
            G.sizeLabelOrigin(for: r(890, 300, 10, 100), labelSize: size, gap: 4, within: offset), CGPoint(x: 820, y: 276))
        // Left display.
        XCTAssertEqual(
            G.sizeLabelOrigin(for: r(-1900, 300, 100, 100), labelSize: size, gap: 4, within: left), CGPoint(x: -1900, y: 276))
        XCTAssertEqual(
            G.sizeLabelOrigin(for: r(-10, 300, 10, 100), labelSize: size, gap: 4, within: left), CGPoint(x: -80, y: 276))
    }

    // MARK: toolbar

    let bar = CGSize(width: 240, height: 32)

    func testToolbarBelowAndRightAligned() {
        let o = G.toolbarOrigin(for: r(300, 300, 200, 100), toolbarSize: bar, gap: 8, within: main)
        XCTAssertEqual(o, CGPoint(x: 260, y: 408))
    }

    func testToolbarAboveWhenNoRoomBelow() {
        let o = G.toolbarOrigin(for: r(300, 1000, 200, 70), toolbarSize: bar, gap: 8, within: main)
        XCTAssertEqual(o, CGPoint(x: 260, y: 960))
    }

    func testToolbarInsideAtBottomWhenNoRoomAnywhere() {
        let o = G.toolbarOrigin(for: main, toolbarSize: bar, gap: 8, within: main)
        XCTAssertEqual(o, CGPoint(x: 1680, y: 1040))
    }

    func testToolbarJustFitsBelow() {
        // maxY 1040 + gap 8 + height 32 == 1080
        let o = G.toolbarOrigin(for: r(300, 940, 200, 100), toolbarSize: bar, gap: 8, within: main)
        XCTAssertEqual(o.y, 1048)
        // One point lower and it no longer fits.
        let o2 = G.toolbarOrigin(for: r(300, 941, 200, 100), toolbarSize: bar, gap: 8, within: main)
        XCTAssertEqual(o2.y, 941 - 8 - 32)
    }

    func testToolbarJustFitsAbove() {
        // Needs 8 + 32 = 40 above the selection.
        let o = G.toolbarOrigin(for: r(300, 40, 200, 1040), toolbarSize: bar, gap: 8, within: main)
        XCTAssertEqual(o.y, 0)
        let o2 = G.toolbarOrigin(for: r(300, 39, 200, 1041), toolbarSize: bar, gap: 8, within: main)
        XCTAssertEqual(o2.y, 1080 - 8 - 32)
    }

    func testToolbarHorizontalClamps() {
        // Selection narrower than the toolbar at the left edge.
        XCTAssertEqual(
            G.toolbarOrigin(for: r(0, 300, 100, 50), toolbarSize: bar, gap: 8, within: main).x, 0)
        // Selection at the right edge.
        XCTAssertEqual(
            G.toolbarOrigin(for: r(1800, 300, 120, 50), toolbarSize: bar, gap: 8, within: main).x, 1680)
    }

    func testToolbarWithOffsetAndNegativeBounds() {
        // offset display: x 100...900, y 50...650.
        XCTAssertEqual(
            G.toolbarOrigin(for: r(100, 100, 100, 50), toolbarSize: bar, gap: 8, within: offset), CGPoint(x: 100, y: 158))
        XCTAssertEqual(
            G.toolbarOrigin(for: r(700, 600, 200, 50), toolbarSize: bar, gap: 8, within: offset), CGPoint(x: 660, y: 560))
        XCTAssertEqual(
            G.toolbarOrigin(for: offset, toolbarSize: bar, gap: 8, within: offset), CGPoint(x: 660, y: 610))
        // left display
        XCTAssertEqual(
            G.toolbarOrigin(for: r(-1920, 300, 100, 50), toolbarSize: bar, gap: 8, within: left), CGPoint(x: -1920, y: 358))
        XCTAssertEqual(
            G.toolbarOrigin(for: r(-100, 300, 100, 50), toolbarSize: bar, gap: 8, within: left), CGPoint(x: -240, y: 358))
    }

    func testToolbarAlwaysInsideBoundsWhenItFits() {
        let rects = [r(0, 0, 1, 1), r(1919, 1079, 1, 1), r(0, 0, 1920, 1080), r(900, 500, 300, 300), r(0, 1070, 1920, 10)]
        for rect in rects {
            let o = G.toolbarOrigin(for: rect, toolbarSize: bar, gap: 8, within: main)
            XCTAssertTrue(main.contains(CGRect(origin: o, size: bar)), "\(rect) -> \(o)")
        }
    }
}

final class CaptureStateMachineTests: XCTestCase {
    typealias SM = CaptureStateMachine
    let states: [CaptureState] = [.noRegion, .region, .editing]

    func testEscapeAlwaysQuits() {
        for s in states { XCTAssertEqual(SM.next(from: s, on: .escape), .quit, "\(s)") }
    }

    func testRightClick() {
        XCTAssertEqual(SM.next(from: .noRegion, on: .rightClick), .quit)
        XCTAssertEqual(SM.next(from: .region, on: .rightClick), .stay(.noRegion))
        XCTAssertEqual(SM.next(from: .editing, on: .rightClick), .stay(.editing))
    }

    func testRegionChosen() {
        XCTAssertEqual(SM.next(from: .noRegion, on: .regionChosen), .stay(.region))
        XCTAssertEqual(SM.next(from: .region, on: .regionChosen), .stay(.region))
        XCTAssertEqual(SM.next(from: .editing, on: .regionChosen), .stay(.editing))
    }

    func testToolSelected() {
        XCTAssertEqual(SM.next(from: .noRegion, on: .toolSelected), .stay(.noRegion))
        XCTAssertEqual(SM.next(from: .region, on: .toolSelected), .stay(.editing))
        XCTAssertEqual(SM.next(from: .editing, on: .toolSelected), .stay(.editing))
    }

    func testToolDeselected() {
        XCTAssertEqual(SM.next(from: .noRegion, on: .toolDeselected), .stay(.noRegion))
        XCTAssertEqual(SM.next(from: .region, on: .toolDeselected), .stay(.region))
        XCTAssertEqual(SM.next(from: .editing, on: .toolDeselected), .stay(.region))
    }

    func testFullWalkThrough() {
        var state = CaptureState.noRegion
        func step(_ input: CaptureInput) {
            guard case .stay(let next) = SM.next(from: state, on: input) else { return XCTFail("quit on \(input)") }
            state = next
        }
        step(.regionChosen); XCTAssertEqual(state, .region)
        step(.toolSelected); XCTAssertEqual(state, .editing)
        step(.rightClick); XCTAssertEqual(state, .editing)
        step(.toolDeselected); XCTAssertEqual(state, .region)
        step(.rightClick); XCTAssertEqual(state, .noRegion)
        XCTAssertEqual(SM.next(from: state, on: .rightClick), .quit)
    }
}
