import CoreGraphics
import XCTest

@testable import ScreenShotXCore

final class AnnotationTests: XCTestCase {
    // MARK: Helpers

    private func pt(_ x: Double, _ y: Double) -> CGPoint { CGPoint(x: x, y: y) }

    private func make(_ tool: AnnotationTool, _ points: [CGPoint], text: String? = nil) -> Annotation {
        Annotation(tool: tool, style: AnnotationStyle.defaultStyle(for: tool), points: points, text: text)
    }

    private func rect(_ w: Double = 20, _ h: Double = 20) -> Annotation {
        make(.rectangle, [pt(0, 0), pt(w, h)])
    }

    private func assertPoint(
        _ a: CGPoint, _ b: CGPoint, accuracy: Double = 1e-9, file: StaticString = #filePath, line: UInt = #line
    ) {
        XCTAssertEqual(a.x, b.x, accuracy: accuracy, file: file, line: line)
        XCTAssertEqual(a.y, b.y, accuracy: accuracy, file: file, line: line)
    }

    // MARK: Tool classification

    func testIsBoxForEveryTool() {
        let boxes: Set<AnnotationTool> = [.rectangle, .ellipse, .mosaic, .blur]
        for tool in AnnotationTool.allCases {
            XCTAssertEqual(tool.isBox, boxes.contains(tool), "\(tool)")
        }
    }

    func testIsFreehandForEveryTool() {
        let freehand: Set<AnnotationTool> = [.pencil, .marker, .eraser]
        for tool in AnnotationTool.allCases {
            XCTAssertEqual(tool.isFreehand, freehand.contains(tool), "\(tool)")
        }
    }

    func testToolHasElevenCases() {
        XCTAssertEqual(AnnotationTool.allCases.count, 11)
    }

    func testSiblingsPairUp() {
        for tool in AnnotationTool.allCases {
            if let sibling = tool.sibling { XCTAssertEqual(sibling.sibling, tool, "\(tool)") }
        }
        XCTAssertEqual(AnnotationTool.rectangle.sibling, .ellipse)
        XCTAssertEqual(AnnotationTool.line.sibling, .arrow)
        XCTAssertEqual(AnnotationTool.mosaic.sibling, .blur)
        XCTAssertNil(AnnotationTool.text.sibling)
        XCTAssertNil(AnnotationTool.eraser.sibling)
    }

    func testUsesColor() {
        let colorless: Set<AnnotationTool> = [.mosaic, .blur, .eraser]
        for tool in AnnotationTool.allCases { XCTAssertEqual(tool.usesColor, !colorless.contains(tool), "\(tool)") }
    }

    func testEraserDefaultIsWide() {
        XCTAssertEqual(AnnotationStyle.defaultStyle(for: .eraser).lineWidth, 16)
    }

    func testNumberAnnotations() {
        var document = AnnotationDocument()
        XCTAssertEqual(document.nextNumber, 1)
        let style = AnnotationStyle()
        XCTAssertTrue(document.add(Annotation(tool: .number, style: style, points: [CGPoint(x: 5, y: 5)], text: "1")))
        XCTAssertTrue(document.add(Annotation(tool: .number, style: style, points: [CGPoint(x: 9, y: 9)], text: "2")))
        XCTAssertEqual(document.nextNumber, 3)
        document.undo()
        XCTAssertEqual(document.nextNumber, 2)
        // A badge without a number or a place is dropped.
        XCTAssertFalse(document.add(Annotation(tool: .number, style: style, points: [], text: "4")))
        XCTAssertFalse(document.add(Annotation(tool: .number, style: style, points: [.zero], text: nil)))
        XCTAssertGreaterThanOrEqual(AnnotationGeometry.badgeRadius(lineWidth: 1), 9)
        XCTAssertGreaterThan(AnnotationGeometry.badgeRadius(lineWidth: 10), AnnotationGeometry.badgeRadius(lineWidth: 3))
    }

    func testEraserNeedsAStroke() {
        let style = AnnotationStyle.defaultStyle(for: .eraser)
        XCTAssertTrue(Annotation(tool: .eraser, style: style, points: [.zero]).isNegligible)
        XCTAssertFalse(Annotation(tool: .eraser, style: style, points: [.zero, CGPoint(x: 9, y: 0)]).isNegligible)
    }

    // MARK: Styles

    func testDefaultStyleIsRedOpaque() {
        let style = AnnotationStyle()
        XCTAssertEqual(style.color, ScreenShotXCore.RGBColor(red: 237, green: 28, blue: 36))
        XCTAssertEqual(style.opacity, 1)
        XCTAssertEqual(style.lineWidth, 3)
        XCTAssertEqual(style.strength, 12)
    }

    func testDefaultStyleForNonMarkerToolsEqualsBase() {
        for tool in AnnotationTool.allCases where tool != .marker && tool != .eraser {
            XCTAssertEqual(AnnotationStyle.defaultStyle(for: tool), AnnotationStyle(), "\(tool)")
        }
    }

    func testMarkerDefaultStyleDiffers() {
        let marker = AnnotationStyle.defaultStyle(for: .marker)
        XCTAssertNotEqual(marker, AnnotationStyle())
        XCTAssertLessThan(marker.opacity, 1)
        XCTAssertGreaterThan(marker.lineWidth, AnnotationStyle().lineWidth)
        XCTAssertNotEqual(marker.color, AnnotationStyle().color)
    }

    func testAdjustingLineWidthBasic() {
        let style = AnnotationStyle(lineWidth: 5)
        XCTAssertEqual(style.adjustingLineWidth(steps: 3).lineWidth, 8)
        XCTAssertEqual(style.adjustingLineWidth(steps: -2).lineWidth, 3)
        XCTAssertEqual(style.adjustingLineWidth(steps: 0).lineWidth, 5)
    }

    func testAdjustingLineWidthClampsLow() {
        let style = AnnotationStyle(lineWidth: 2)
        XCTAssertEqual(style.adjustingLineWidth(steps: -1).lineWidth, 1)
        XCTAssertEqual(style.adjustingLineWidth(steps: -100).lineWidth, AnnotationStyle.minLineWidth)
    }

    func testAdjustingLineWidthClampsHigh() {
        let style = AnnotationStyle(lineWidth: 39)
        XCTAssertEqual(style.adjustingLineWidth(steps: 1).lineWidth, 40)
        XCTAssertEqual(style.adjustingLineWidth(steps: 100).lineWidth, AnnotationStyle.maxLineWidth)
    }

    func testAdjustingLineWidthDoesNotMutateOriginalOrOtherFields() {
        let style = AnnotationStyle(opacity: 0.5, lineWidth: 5, fontSize: 30, strength: 9)
        let adjusted = style.adjustingLineWidth(steps: 1)
        XCTAssertEqual(style.lineWidth, 5)
        XCTAssertEqual(adjusted.opacity, 0.5)
        XCTAssertEqual(adjusted.fontSize, 30)
        XCTAssertEqual(adjusted.strength, 9)
        XCTAssertEqual(adjusted.color, style.color)
    }

    // MARK: Annotation.box

    func testBoxNormalisedForAllDragDirections() {
        let expected = CGRect(x: 10, y: 20, width: 30, height: 40)
        // down-right, down-left, up-right, up-left
        XCTAssertEqual(make(.rectangle, [pt(10, 20), pt(40, 60)]).box, expected)
        XCTAssertEqual(make(.rectangle, [pt(40, 20), pt(10, 60)]).box, expected)
        XCTAssertEqual(make(.rectangle, [pt(10, 60), pt(40, 20)]).box, expected)
        XCTAssertEqual(make(.rectangle, [pt(40, 60), pt(10, 20)]).box, expected)
    }

    func testBoxIsNullWithFewerThanTwoPoints() {
        XCTAssertTrue(make(.rectangle, []).box.isNull)
        XCTAssertTrue(make(.rectangle, [pt(1, 1)]).box.isNull)
    }

    func testBoxUsesOnlyFirstTwoPoints() {
        let a = make(.pencil, [pt(0, 0), pt(5, 5), pt(100, 100)])
        XCTAssertEqual(a.box, CGRect(x: 0, y: 0, width: 5, height: 5))
    }

    func testBoxOfIdenticalPointsIsEmptyButNotNull() {
        let box = make(.rectangle, [pt(3, 4), pt(3, 4)]).box
        XCTAssertFalse(box.isNull)
        XCTAssertEqual(box.width, 0)
        XCTAssertEqual(box.height, 0)
    }

    // MARK: isNegligible

    func testBoxToolsNegligibleThresholds() {
        for tool in [AnnotationTool.rectangle, .ellipse, .mosaic, .blur] {
            XCTAssertFalse(make(tool, [pt(0, 0), pt(2, 2)]).isNegligible, "\(tool) 2x2")
            XCTAssertFalse(make(tool, [pt(0, 0), pt(50, 2)]).isNegligible, "\(tool) 50x2")
            XCTAssertFalse(make(tool, [pt(0, 0), pt(2, 50)]).isNegligible, "\(tool) 2x50")
            // A long, thin box is deliberate and is kept; only a box that is
            // tiny in both directions counts as an accident.
            XCTAssertFalse(make(tool, [pt(0, 0), pt(1.9, 50)]).isNegligible, "\(tool) 1.9 wide")
            XCTAssertFalse(make(tool, [pt(0, 0), pt(50, 1.9)]).isNegligible, "\(tool) 1.9 high")
            XCTAssertTrue(make(tool, [pt(0, 0), pt(1.9, 1.9)]).isNegligible, "\(tool) 1.9 both ways")
            XCTAssertTrue(make(tool, [pt(0, 0), pt(0, 0)]).isNegligible, "\(tool) zero")
            XCTAssertTrue(make(tool, [pt(0, 0), pt(1, 1)]).isNegligible, "\(tool) 1x1")
            XCTAssertTrue(make(tool, [pt(5, 5)]).isNegligible, "\(tool) one point")
            XCTAssertTrue(make(tool, []).isNegligible, "\(tool) no points")
        }
    }

    func testBoxNegligibleIndependentOfDragDirection() {
        XCTAssertFalse(make(.rectangle, [pt(30, 30), pt(10, 10)]).isNegligible)
        XCTAssertFalse(make(.rectangle, [pt(11, 30), pt(10, 10)]).isNegligible)
        XCTAssertTrue(make(.rectangle, [pt(11, 11), pt(10, 10)]).isNegligible)
    }

    func testLineAndArrowNegligibleThresholds() {
        for tool in [AnnotationTool.line, .arrow] {
            XCTAssertFalse(make(tool, [pt(0, 0), pt(2, 0)]).isNegligible, "\(tool) length 2")
            XCTAssertFalse(make(tool, [pt(0, 0), pt(0, 2)]).isNegligible, "\(tool) vertical length 2")
            XCTAssertTrue(make(tool, [pt(0, 0), pt(1.99, 0)]).isNegligible, "\(tool) length 1.99")
            XCTAssertTrue(make(tool, [pt(0, 0), pt(0, 0)]).isNegligible, "\(tool) zero")
            // Diagonal of length ~2.83 counts, ~1.41 does not.
            XCTAssertFalse(make(tool, [pt(0, 0), pt(2, 2)]).isNegligible, "\(tool) diagonal 2.83")
            XCTAssertTrue(make(tool, [pt(0, 0), pt(1, 1)]).isNegligible, "\(tool) diagonal 1.41")
            XCTAssertTrue(make(tool, [pt(0, 0)]).isNegligible, "\(tool) one point")
            XCTAssertTrue(make(tool, []).isNegligible, "\(tool) no points")
        }
    }

    func testFreehandNegligibleThresholds() {
        for tool in [AnnotationTool.pencil, .marker] {
            XCTAssertTrue(make(tool, []).isNegligible, "\(tool) empty")
            XCTAssertTrue(make(tool, [pt(1, 1)]).isNegligible, "\(tool) one point")
            XCTAssertFalse(make(tool, [pt(1, 1), pt(5, 5)]).isNegligible, "\(tool) two points")
            XCTAssertFalse(make(tool, [pt(1, 1), pt(5, 5), pt(9, 9)]).isNegligible, "\(tool) three points")
        }
    }

    func testTextNegligibleThresholds() {
        XCTAssertTrue(make(.text, [pt(0, 0)], text: nil).isNegligible)
        XCTAssertTrue(make(.text, [pt(0, 0)], text: "").isNegligible)
        XCTAssertTrue(make(.text, [pt(0, 0)], text: "   ").isNegligible)
        XCTAssertTrue(make(.text, [pt(0, 0)], text: " \n\t ").isNegligible)
        XCTAssertFalse(make(.text, [pt(0, 0)], text: "a").isNegligible)
        XCTAssertFalse(make(.text, [pt(0, 0)], text: "  hi  ").isNegligible)
    }

    // MARK: AnnotationDocument

    func testNewDocumentIsEmpty() {
        let doc = AnnotationDocument()
        XCTAssertTrue(doc.isEmpty)
        XCTAssertFalse(doc.canUndo)
        XCTAssertFalse(doc.canRedo)
        XCTAssertEqual(doc.version, AnnotationDocument.currentVersion)
        XCTAssertEqual(AnnotationDocument.currentVersion, 1)
    }

    func testAddAcceptsNormalAnnotation() {
        var doc = AnnotationDocument()
        XCTAssertTrue(doc.add(rect()))
        XCTAssertEqual(doc.annotations.count, 1)
        XCTAssertFalse(doc.isEmpty)
        XCTAssertTrue(doc.canUndo)
        XCTAssertFalse(doc.canRedo)
    }

    func testAddRejectsNegligible() {
        var doc = AnnotationDocument()
        XCTAssertFalse(doc.add(make(.rectangle, [pt(0, 0), pt(1, 1)])))
        XCTAssertFalse(doc.add(make(.text, [pt(0, 0)], text: " ")))
        XCTAssertTrue(doc.isEmpty)
        XCTAssertFalse(doc.canUndo)
    }

    func testRejectedAddDoesNotClearRedo() {
        var doc = AnnotationDocument()
        doc.add(rect())
        doc.undo()
        XCTAssertTrue(doc.canRedo)
        XCTAssertFalse(doc.add(make(.rectangle, [pt(0, 0), pt(1, 1)])))
        XCTAssertTrue(doc.canRedo)
    }

    func testAddClearsRedo() {
        var doc = AnnotationDocument()
        doc.add(rect(10, 10))
        doc.add(rect(20, 20))
        doc.undo()
        XCTAssertTrue(doc.canRedo)
        doc.add(rect(30, 30))
        XCTAssertFalse(doc.canRedo)
        doc.redo()  // no effect
        XCTAssertEqual(doc.annotations.count, 2)
    }

    func testUndoRedoSequence() {
        var doc = AnnotationDocument()
        let a = rect(10, 10), b = rect(20, 20), c = rect(30, 30)
        doc.add(a); doc.add(b); doc.add(c)
        XCTAssertEqual(doc.annotations, [a, b, c])

        doc.undo()
        XCTAssertEqual(doc.annotations, [a, b])
        XCTAssertTrue(doc.canRedo)
        doc.undo()
        XCTAssertEqual(doc.annotations, [a])
        doc.redo()
        XCTAssertEqual(doc.annotations, [a, b])
        doc.redo()
        XCTAssertEqual(doc.annotations, [a, b, c])
        XCTAssertFalse(doc.canRedo)
        XCTAssertTrue(doc.canUndo)
    }

    func testUndoPastEmptyIsNoOp() {
        var doc = AnnotationDocument()
        doc.undo()
        XCTAssertTrue(doc.isEmpty)
        XCTAssertFalse(doc.canRedo)

        let a = rect()
        doc.add(a)
        doc.undo()
        doc.undo()
        doc.undo()
        XCTAssertTrue(doc.isEmpty)
        doc.redo()
        XCTAssertEqual(doc.annotations, [a])
        XCTAssertFalse(doc.canRedo)
    }

    func testRedoPastEndIsNoOp() {
        var doc = AnnotationDocument()
        doc.redo()
        XCTAssertTrue(doc.isEmpty)
        let a = rect()
        doc.add(a)
        doc.redo()
        doc.redo()
        XCTAssertEqual(doc.annotations, [a])
    }

    func testClearRemovesEverythingAndCannotBeUndone() {
        var doc = AnnotationDocument()
        doc.add(rect(10, 10))
        doc.add(rect(20, 20))
        doc.undo()
        doc.clear()
        XCTAssertTrue(doc.isEmpty)
        XCTAssertFalse(doc.canUndo)
        XCTAssertFalse(doc.canRedo)
        doc.undo()
        doc.redo()
        XCTAssertTrue(doc.isEmpty)
    }

    func testClearOnEmptyDocument() {
        var doc = AnnotationDocument()
        doc.clear()
        XCTAssertTrue(doc.isEmpty)
        XCTAssertEqual(doc, AnnotationDocument())
    }

    // MARK: Codable

    func testAnnotationCodableRoundTrip() throws {
        let original = Annotation(
            tool: .text,
            style: AnnotationStyle(color: .init(red: 1, green: 2, blue: 3), opacity: 0.25, lineWidth: 7, fontSize: 22, strength: 5),
            points: [pt(1.5, 2.5)],
            text: "hello 你好")
        let data = try JSONEncoder().encode(original)
        let decoded = try JSONDecoder().decode(Annotation.self, from: data)
        XCTAssertEqual(decoded, original)
    }

    func testAnnotationRoundTripForEveryTool() throws {
        for tool in AnnotationTool.allCases {
            let original = make(tool, [pt(1, 2), pt(30, 40), pt(50, 5)])
            let decoded = try JSONDecoder().decode(Annotation.self, from: JSONEncoder().encode(original))
            XCTAssertEqual(decoded, original, "\(tool)")
        }
    }

    func testToolEncodesAsRawString() throws {
        let data = try JSONEncoder().encode(make(.rectangle, [pt(0, 0), pt(5, 5)]))
        let object = try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [String: Any])
        XCTAssertEqual(object["tool"] as? String, "rectangle")
    }

    func testDecodingWithoutTextKey() throws {
        let id = UUID()
        let json = """
            {
              "id": "\(id.uuidString)",
              "tool": "rectangle",
              "style": {
                "color": {"red": 237, "green": 28, "blue": 36},
                "opacity": 1, "lineWidth": 3, "fontSize": 18, "strength": 12
              },
              "points": [[0, 0], [10, 20]]
            }
            """
        let decoded = try JSONDecoder().decode(Annotation.self, from: Data(json.utf8))
        XCTAssertNil(decoded.text)
        XCTAssertEqual(decoded.id, id)
        XCTAssertEqual(decoded.tool, .rectangle)
        XCTAssertEqual(decoded.points, [pt(0, 0), pt(10, 20)])
        XCTAssertEqual(decoded.style, AnnotationStyle())
    }

    func testNilTextRoundTripsAsNil() throws {
        let original = rect()
        XCTAssertNil(original.text)
        let decoded = try JSONDecoder().decode(Annotation.self, from: JSONEncoder().encode(original))
        XCTAssertNil(decoded.text)
    }

    func testDecodingUnknownToolFails() {
        let json = """
            {"id": "\(UUID().uuidString)", "tool": "laser",
             "style": {"color": {"red": 0, "green": 0, "blue": 0}, "opacity": 1, "lineWidth": 1, "fontSize": 1, "strength": 1},
             "points": []}
            """
        XCTAssertThrowsError(try JSONDecoder().decode(Annotation.self, from: Data(json.utf8)))
    }

    func testDocumentCodableDropsRedoStack() throws {
        var doc = AnnotationDocument()
        let a = rect(10, 10), b = rect(20, 20), c = make(.text, [pt(1, 1)], text: "x")
        doc.add(a); doc.add(b); doc.add(c)
        doc.undo()
        XCTAssertTrue(doc.canRedo)

        let decoded = try JSONDecoder().decode(AnnotationDocument.self, from: JSONEncoder().encode(doc))
        XCTAssertFalse(decoded.canRedo)
        XCTAssertEqual(decoded.annotations, [a, b])
        XCTAssertEqual(decoded.version, doc.version)
        XCTAssertTrue(decoded.canUndo)
        var copy = decoded
        copy.redo()
        XCTAssertEqual(copy.annotations, [a, b])
    }

    func testDocumentRoundTripWithoutRedoIsEqual() throws {
        var doc = AnnotationDocument()
        doc.add(rect())
        let decoded = try JSONDecoder().decode(AnnotationDocument.self, from: JSONEncoder().encode(doc))
        XCTAssertEqual(decoded, doc)
    }

    func testDocumentJSONOnlyContainsVersionAndAnnotations() throws {
        var doc = AnnotationDocument()
        doc.add(rect())
        doc.undo()
        let data = try JSONEncoder().encode(doc)
        let object = try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [String: Any])
        XCTAssertEqual(Set(object.keys), ["version", "annotations"])
    }

    func testDocumentVersionIsPreserved() throws {
        let json = #"{"version": 7, "annotations": []}"#
        let decoded = try JSONDecoder().decode(AnnotationDocument.self, from: Data(json.utf8))
        XCTAssertEqual(decoded.version, 7)
        XCTAssertTrue(decoded.isEmpty)
    }

    // MARK: AnnotationGeometry.constrained

    func testConstrainedBoxToolsGiveSquaresInAllQuadrants() {
        let anchor = pt(100, 100)
        for tool in [AnnotationTool.rectangle, .ellipse, .mosaic, .blur] {
            // Wider than tall: the shorter side wins.
            assertPoint(AnnotationGeometry.constrained(pt(160, 130), from: anchor, tool: tool), pt(130, 130))
            assertPoint(AnnotationGeometry.constrained(pt(40, 130), from: anchor, tool: tool), pt(70, 130))
            assertPoint(AnnotationGeometry.constrained(pt(160, 70), from: anchor, tool: tool), pt(130, 70))
            assertPoint(AnnotationGeometry.constrained(pt(40, 70), from: anchor, tool: tool), pt(70, 70))
            // Taller than wide.
            assertPoint(AnnotationGeometry.constrained(pt(120, 190), from: anchor, tool: tool), pt(120, 120))
            assertPoint(AnnotationGeometry.constrained(pt(80, 10), from: anchor, tool: tool), pt(80, 80))
        }
    }

    func testConstrainedBoxAlreadySquareUnchanged() {
        let p = AnnotationGeometry.constrained(pt(150, 150), from: pt(100, 100), tool: .rectangle)
        assertPoint(p, pt(150, 150))
    }

    func testConstrainedBoxWithZeroDelta() {
        let anchor = pt(10, 10)
        assertPoint(AnnotationGeometry.constrained(anchor, from: anchor, tool: .ellipse), anchor)
        // A drag along one axis only collapses to the anchor.
        assertPoint(AnnotationGeometry.constrained(pt(50, 10), from: anchor, tool: .rectangle), anchor)
    }

    func testConstrainedLineSnapsToEightDirections() {
        let anchor = pt(50, 50)
        let length = 100.0
        let diag = length / 2.0.squareRoot()
        // (input point, expected snapped point); y points down.
        let cases: [(CGPoint, CGPoint)] = [
            (pt(50 + 100, 50 + 8), pt(50 + length, 50)),  // east
            (pt(50 + 70, 50 + 74), pt(50 + diag, 50 + diag)),  // south-east (angle ~46.6 deg)
            (pt(50 + 6, 50 + 100), pt(50, 50 + length)),  // south
            (pt(50 - 70, 50 + 72), pt(50 - diag, 50 + diag)),  // south-west
            (pt(50 - 100, 50 - 7), pt(50 - length, 50)),  // west
            (pt(50 - 72, 50 - 70), pt(50 - diag, 50 - diag)),  // north-west
            (pt(50 + 5, 50 - 100), pt(50, 50 - length)),  // north
            (pt(50 + 73, 50 - 71), pt(50 + diag, 50 - diag)),  // north-east
        ]
        for tool in [AnnotationTool.line, .arrow] {
            for (input, expected) in cases {
                let inLength = hypot(input.x - anchor.x, input.y - anchor.y)
                let result = AnnotationGeometry.constrained(input, from: anchor, tool: tool)
                // Expected points above were built for length 100; rescale to the real input length.
                let scale = inLength / length
                let scaled = pt(
                    anchor.x + (expected.x - anchor.x) * scale, anchor.y + (expected.y - anchor.y) * scale)
                assertPoint(result, scaled, accuracy: 1e-9)
                XCTAssertEqual(hypot(result.x - anchor.x, result.y - anchor.y), inLength, accuracy: 1e-9, "\(tool) length")
            }
        }
    }

    func testConstrainedLineExactDirectionsUnchanged() {
        let anchor = pt(0, 0)
        for target in [pt(10, 0), pt(0, 10), pt(-10, 0), pt(0, -10), pt(7, 7), pt(-7, 7), pt(-7, -7), pt(7, -7)] {
            let r = AnnotationGeometry.constrained(target, from: anchor, tool: .line)
            assertPoint(r, target, accuracy: 1e-9)
        }
    }

    func testConstrainedLineZeroLengthReturnsPoint() {
        let p = pt(33, 44)
        XCTAssertEqual(AnnotationGeometry.constrained(p, from: p, tool: .line), p)
        XCTAssertEqual(AnnotationGeometry.constrained(p, from: p, tool: .arrow), p)
    }

    func testConstrainedPassesThroughFreehandAndText() {
        let anchor = pt(10, 10), p = pt(37, 91)
        for tool in [AnnotationTool.pencil, .marker, .text] {
            XCTAssertEqual(AnnotationGeometry.constrained(p, from: anchor, tool: tool), p, "\(tool)")
        }
    }

    // MARK: arrowHead

    func testArrowHeadTipIsFirstPointAndThreeCorners() {
        let tip = pt(100, 50)
        let head = AnnotationGeometry.arrowHead(from: pt(0, 50), to: tip, lineWidth: 3)
        XCTAssertEqual(head.count, 3)
        XCTAssertEqual(head[0], tip)
    }

    func testArrowHeadSizeDependsOnLineWidthOnly() {
        let short = AnnotationGeometry.arrowHead(from: pt(0, 0), to: pt(50, 0), lineWidth: 5)
        let long = AnnotationGeometry.arrowHead(from: pt(0, 0), to: pt(500, 0), lineWidth: 5)
        for i in 1...2 {
            let a = hypot(short[i].x - short[0].x, short[i].y - short[0].y)
            let b = hypot(long[i].x - long[0].x, long[i].y - long[0].y)
            XCTAssertEqual(a, b, accuracy: 1e-9)
            XCTAssertEqual(a, 20, accuracy: 1e-9)  // lineWidth * 4
        }
    }

    func testArrowHeadMinimumSize() {
        for width in [0.0, 1.0, 2.0, 2.5] {
            let head = AnnotationGeometry.arrowHead(from: pt(0, 0), to: pt(100, 0), lineWidth: width)
            for i in 1...2 {
                XCTAssertEqual(hypot(head[i].x - 100, head[i].y), 10, accuracy: 1e-9, "width \(width)")
            }
        }
        // Just above the minimum the size scales with line width.
        let head = AnnotationGeometry.arrowHead(from: pt(0, 0), to: pt(100, 0), lineWidth: 3)
        XCTAssertEqual(hypot(head[1].x - 100, head[1].y), 12, accuracy: 1e-9)
    }

    func testArrowHeadGrowsWithLineWidth() {
        let thin = AnnotationGeometry.arrowHead(from: pt(0, 0), to: pt(100, 0), lineWidth: 4)
        let thick = AnnotationGeometry.arrowHead(from: pt(0, 0), to: pt(100, 0), lineWidth: 10)
        XCTAssertGreaterThan(hypot(thick[1].x - 100, thick[1].y), hypot(thin[1].x - 100, thin[1].y))
    }

    func testArrowHeadSymmetricAboutShaftForSeveralDirections() {
        let start = pt(10, 20)
        let targets = [pt(110, 20), pt(10, 120), pt(-90, 20), pt(10, -80), pt(80, 90), pt(-40, 70), pt(53, -31)]
        for tip in targets {
            let head = AnnotationGeometry.arrowHead(from: start, to: tip, lineWidth: 6)
            let dx = tip.x - start.x, dy = tip.y - start.y
            let len = hypot(dx, dy)
            let ux = dx / len, uy = dy / len
            // Components along (back) and across the shaft, measured from the tip.
            func along(_ p: CGPoint) -> Double { (tip.x - p.x) * ux + (tip.y - p.y) * uy }
            func across(_ p: CGPoint) -> Double { -(p.x - tip.x) * uy + (p.y - tip.y) * ux }
            let l = head[1], r = head[2]
            XCTAssertEqual(along(l), along(r), accuracy: 1e-9, "\(tip)")
            XCTAssertEqual(across(l), -across(r), accuracy: 1e-9, "\(tip)")
            XCTAssertGreaterThan(along(l), 0, "head points back along the shaft \(tip)")
            XCTAssertNotEqual(across(l), 0, accuracy: 1e-6)
            XCTAssertEqual(hypot(l.x - tip.x, l.y - tip.y), 24, accuracy: 1e-9)
            XCTAssertEqual(hypot(r.x - tip.x, r.y - tip.y), 24, accuracy: 1e-9)
        }
    }

    func testArrowHeadPointingRight() {
        let head = AnnotationGeometry.arrowHead(from: pt(0, 0), to: pt(100, 0), lineWidth: 5)
        let length = 20.0
        let spread = Double.pi / 7
        // Both corners lie behind the tip (smaller x), one above and one below.
        XCTAssertEqual(head[1].x, 100 - length * cos(spread), accuracy: 1e-9)
        XCTAssertEqual(head[2].x, 100 - length * cos(spread), accuracy: 1e-9)
        XCTAssertEqual(abs(head[1].y), length * sin(spread), accuracy: 1e-9)
        XCTAssertEqual(head[1].y, -head[2].y, accuracy: 1e-9)
    }

    func testArrowHeadPointingStraightUpInYDownCoordinates() {
        // Up on screen means decreasing y; the head must sit below the tip.
        let tip = pt(50, 0)
        let head = AnnotationGeometry.arrowHead(from: pt(50, 100), to: tip, lineWidth: 5)
        let length = 20.0
        let spread = Double.pi / 7
        XCTAssertEqual(head[1].y, length * cos(spread), accuracy: 1e-9)
        XCTAssertEqual(head[2].y, length * cos(spread), accuracy: 1e-9)
        XCTAssertGreaterThan(head[1].y, tip.y)
        XCTAssertEqual(head[1].x - 50, -(head[2].x - 50), accuracy: 1e-9)
        XCTAssertEqual(abs(head[1].x - 50), length * sin(spread), accuracy: 1e-9)
    }

    func testArrowHeadPointingDownAndLeft() {
        let down = AnnotationGeometry.arrowHead(from: pt(0, 0), to: pt(0, 100), lineWidth: 5)
        XCTAssertLessThan(down[1].y, 100)
        XCTAssertLessThan(down[2].y, 100)
        let left = AnnotationGeometry.arrowHead(from: pt(100, 0), to: pt(0, 0), lineWidth: 5)
        XCTAssertGreaterThan(left[1].x, 0)
        XCTAssertGreaterThan(left[2].x, 0)
    }

    // MARK: arrowShaftEnd

    func testArrowShaftEndLiesOnSegmentAndIsShorter() {
        let start = pt(10, 20)
        for tip in [pt(210, 20), pt(10, 220), pt(110, 170), pt(-90, -80)] {
            let end = AnnotationGeometry.arrowShaftEnd(from: start, to: tip, lineWidth: 4)
            let total = hypot(tip.x - start.x, tip.y - start.y)
            let part = hypot(end.x - start.x, end.y - start.y)
            XCTAssertLessThan(part, total)
            XCTAssertGreaterThan(part, 0)
            // Collinear with start->tip (cross product is zero).
            let cross = (end.x - start.x) * (tip.y - start.y) - (end.y - start.y) * (tip.x - start.x)
            XCTAssertEqual(cross, 0, accuracy: 1e-6)
            // Same direction as the tip.
            let dot = (end.x - start.x) * (tip.x - start.x) + (end.y - start.y) * (tip.y - start.y)
            XCTAssertGreaterThan(dot, 0)
        }
    }

    func testArrowShaftEndStopsInsideHeadLength() {
        let start = pt(0, 0), tip = pt(100, 0)
        let end = AnnotationGeometry.arrowShaftEnd(from: start, to: tip, lineWidth: 5)
        let headLength = 20.0
        let remaining = 100 - end.x
        XCTAssertGreaterThan(remaining, 0)
        XCTAssertLessThanOrEqual(remaining, headLength + 1e-9)
        XCTAssertEqual(end.y, 0, accuracy: 1e-9)
        // The shaft end is at the base of the head: its distance back from the tip equals the head depth.
        XCTAssertEqual(remaining, headLength * cos(Double.pi / 7), accuracy: 1e-9)
    }

    func testArrowShaftEndReturnsStartForShortSegments() {
        let start = pt(5, 5)
        XCTAssertEqual(AnnotationGeometry.arrowShaftEnd(from: start, to: pt(5, 5), lineWidth: 3), start)
        XCTAssertEqual(AnnotationGeometry.arrowShaftEnd(from: start, to: pt(10, 5), lineWidth: 3), start)
        XCTAssertEqual(AnnotationGeometry.arrowShaftEnd(from: start, to: pt(5, 12), lineWidth: 3), start)
        // Larger line width means a larger head, so a longer segment is still too short.
        XCTAssertEqual(AnnotationGeometry.arrowShaftEnd(from: start, to: pt(5 + 30, 5), lineWidth: 10), start)
    }

    func testArrowShaftEndDependsOnLineWidth() {
        let start = pt(0, 0), tip = pt(200, 0)
        let thin = AnnotationGeometry.arrowShaftEnd(from: start, to: tip, lineWidth: 3)
        let thick = AnnotationGeometry.arrowShaftEnd(from: start, to: tip, lineWidth: 10)
        XCTAssertGreaterThan(thin.x, thick.x)
    }

    // MARK: thinned

    func testThinnedEmptyAndSingle() {
        XCTAssertEqual(AnnotationGeometry.thinned([], minimumDistance: 5), [])
        XCTAssertEqual(AnnotationGeometry.thinned([pt(1, 2)], minimumDistance: 5), [pt(1, 2)])
    }

    func testThinnedKeepsFirstAndLast() {
        let points = (0...10).map { pt(Double($0), 0) }
        let result = AnnotationGeometry.thinned(points, minimumDistance: 4)
        XCTAssertEqual(result.first, points.first)
        XCTAssertEqual(result.last, points.last)
    }

    func testThinnedDropsClosePoints() {
        let points = (0...10).map { pt(Double($0), 0) }
        let result = AnnotationGeometry.thinned(points, minimumDistance: 4)
        XCTAssertEqual(result, [pt(0, 0), pt(4, 0), pt(8, 0), pt(10, 0)])
        XCTAssertLessThan(result.count, points.count)
    }

    func testThinnedKeepsPointsAtExactlyMinimumDistance() {
        let points = [pt(0, 0), pt(5, 0), pt(10, 0)]
        XCTAssertEqual(AnnotationGeometry.thinned(points, minimumDistance: 5), points)
    }

    func testThinnedZeroDistanceKeepsDistinctPoints() {
        let points = [pt(0, 0), pt(1, 0), pt(2, 0)]
        XCTAssertEqual(AnnotationGeometry.thinned(points, minimumDistance: 0), points)
    }

    func testThinnedNeverReturnsConsecutiveDuplicates() {
        let inputs: [[CGPoint]] = [
            [pt(0, 0), pt(0, 0)],
            [pt(0, 0), pt(0, 0), pt(0, 0)],
            [pt(0, 0), pt(10, 0), pt(10, 0)],
            [pt(0, 0), pt(1, 0), pt(1, 0), pt(1, 0)],
            [pt(0, 0), pt(0, 0), pt(10, 0), pt(10, 0), pt(20, 0)],
            [pt(3, 3), pt(3, 3), pt(3, 3), pt(3, 3)],
        ]
        for input in inputs {
            for distance in [0.0, 0.5, 1, 5, 100] {
                let result = AnnotationGeometry.thinned(input, minimumDistance: distance)
                for pair in zip(result, result.dropFirst()) {
                    XCTAssertNotEqual(pair.0, pair.1, "\(input) @ \(distance) -> \(result)")
                }
            }
        }
    }

    func testThinnedLastPointKeptEvenWhenCloseToPrevious() {
        let result = AnnotationGeometry.thinned([pt(0, 0), pt(10, 0), pt(10.5, 0)], minimumDistance: 5)
        XCTAssertEqual(result, [pt(0, 0), pt(10, 0), pt(10.5, 0)])
    }

    func testThinnedAllIdenticalCollapsesToOne() {
        XCTAssertEqual(AnnotationGeometry.thinned(Array(repeating: pt(2, 2), count: 5), minimumDistance: 3), [pt(2, 2)])
    }

    // MARK: Palette

    func testPaletteHasTenDistinctColours() {
        let colors = AnnotationPalette.colors
        XCTAssertEqual(colors.count, 10)
        XCTAssertEqual(Set(colors).count, 10)
    }

    func testPaletteContainsDefaultRed() {
        XCTAssertTrue(AnnotationPalette.colors.contains(AnnotationStyle().color))
    }

    func testPaletteContainsMarkerYellow() {
        XCTAssertTrue(AnnotationPalette.colors.contains(AnnotationStyle.defaultStyle(for: .marker).color))
    }
}
