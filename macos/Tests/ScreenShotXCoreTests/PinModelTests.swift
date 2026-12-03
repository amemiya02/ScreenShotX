import CoreGraphics
import XCTest

@testable import ScreenShotXCore

final class PinRecordTests: XCTestCase {
    func record(_ w: CGFloat = 200, _ h: CGFloat = 100) -> PinRecord {
        PinRecord(kind: .image, imageFile: "a.png", origin: CGPoint(x: 10, y: 20), baseSize: CGSize(width: w, height: h))
    }

    func testDefaults() {
        let r = record()
        XCTAssertEqual(r.zoom, 1)
        XCTAssertEqual(r.opacity, 100)
        XCTAssertEqual(r.quarterTurns, 0)
        XCTAssertFalse(r.flippedHorizontally)
        XCTAssertFalse(r.flippedVertically)
        XCTAssertTrue(r.shadow)
        XCTAssertTrue(r.smoothScaling)
        XCTAssertFalse(r.clickThrough)
        XCTAssertNil(r.sourceText)
        XCTAssertEqual(r.group, "Default")
    }

    func testDisplaySizeRotation() {
        var r = record(200, 100)
        XCTAssertEqual(r.displaySize, CGSize(width: 200, height: 100))
        r.quarterTurns = 1
        XCTAssertEqual(r.displaySize, CGSize(width: 100, height: 200))
        r.quarterTurns = 2
        XCTAssertEqual(r.displaySize, CGSize(width: 200, height: 100))
        r.quarterTurns = 3
        XCTAssertEqual(r.displaySize, CGSize(width: 100, height: 200))
    }

    func testDisplaySizeZoom() {
        var r = record(200, 100)
        r.zoom = 2
        XCTAssertEqual(r.displaySize, CGSize(width: 400, height: 200))
        r.zoom = 0.5
        XCTAssertEqual(r.displaySize, CGSize(width: 100, height: 50))
        r.quarterTurns = 1
        r.zoom = 2
        XCTAssertEqual(r.displaySize, CGSize(width: 200, height: 400))
    }

    func testDisplaySizeNeverBelowOnePoint() {
        var r = record(2, 2)
        r.zoom = 0.1
        XCTAssertEqual(r.displaySize, CGSize(width: 1, height: 1))
        XCTAssertEqual(record(0, 0).displaySize, CGSize(width: 1, height: 1))
    }

    func testDisplaySizeIgnoresFlipsAndOpacity() {
        var r = record()
        r.flippedHorizontally = true
        r.flippedVertically = true
        r.opacity = 10
        XCTAssertEqual(r.displaySize, CGSize(width: 200, height: 100))
    }

    func testNegativeTurnsStillSwapOddQuarterTurns() {
        var r = record(200, 100)
        r.quarterTurns = -1
        XCTAssertEqual(r.displaySize, CGSize(width: 100, height: 200))
    }

    func testCodableRoundTrip() throws {
        var r = PinRecord(id: UUID(), kind: .text, imageFile: "t.png", origin: CGPoint(x: -5, y: 7.5), baseSize: CGSize(width: 30, height: 40), sourceText: "héllo")
        r.zoom = 1.5
        r.opacity = 60
        r.quarterTurns = 3
        r.flippedVertically = true
        r.shadow = false
        r.clickThrough = true
        r.group = "Work"
        XCTAssertEqual(try JSONDecoder().decode(PinRecord.self, from: JSONEncoder().encode(r)), r)
        XCTAssertEqual(PinKind.color.rawValue, "color")
    }

    func testManifestDefaultsAndRoundTrip() throws {
        var m = PinManifest()
        XCTAssertEqual(m.version, 1)
        XCTAssertEqual(m.currentGroup, "Default")
        XCTAssertEqual(m.groups, ["Default"])
        XCTAssertTrue(m.pins.isEmpty)
        XCTAssertFalse(m.allHidden)
        m.pins = [record(), record(5, 6)]
        m.allHidden = true
        XCTAssertEqual(try JSONDecoder().decode(PinManifest.self, from: JSONEncoder().encode(m)), m)
    }
}

final class PinTransformTests: XCTestCase {
    func testZoomSteps() {
        XCTAssertEqual(PinTransform.zoom(1.0, steps: 1), 1.1, accuracy: 1e-9)
        XCTAssertEqual(PinTransform.zoom(1.0, steps: -1), 0.9, accuracy: 1e-9)
        XCTAssertEqual(PinTransform.zoom(1.0, steps: 5), 1.5, accuracy: 1e-9)
        XCTAssertEqual(PinTransform.zoom(1.0, steps: 0), 1.0, accuracy: 1e-9)
        XCTAssertEqual(PinTransform.zoom(0.5, steps: 1), 0.6, accuracy: 1e-9)
    }

    func testZoomDoesNotDrift() {
        var z = 1.0
        for _ in 0..<10 { z = PinTransform.zoom(z, steps: 1) }
        XCTAssertEqual(z, 2.0, accuracy: 1e-9)
        for _ in 0..<10 { z = PinTransform.zoom(z, steps: -1) }
        XCTAssertEqual(z, 1.0, accuracy: 1e-9)
    }

    func testZoomClamps() {
        XCTAssertEqual(PinTransform.zoom(0.1, steps: -1), 0.1, accuracy: 1e-9)
        XCTAssertEqual(PinTransform.zoom(1.0, steps: -100), 0.1, accuracy: 1e-9)
        XCTAssertEqual(PinTransform.zoom(16, steps: 1), 16, accuracy: 1e-9)
        XCTAssertEqual(PinTransform.zoom(1.0, steps: 1000), 16, accuracy: 1e-9)
        XCTAssertEqual(PinTransform.zoom(20, steps: 0), 16, accuracy: 1e-9)
        XCTAssertEqual(PinTransform.zoom(0.01, steps: 0), 0.1, accuracy: 1e-9)
        XCTAssertEqual(PinTransform.minZoom, 0.1)
        XCTAssertEqual(PinTransform.maxZoom, 16)
    }

    func testOpacitySteps() {
        XCTAssertEqual(PinTransform.opacity(100, steps: -1), 90)
        XCTAssertEqual(PinTransform.opacity(55, steps: 1), 65)
        XCTAssertEqual(PinTransform.opacity(50, steps: -2), 30)
        XCTAssertEqual(PinTransform.opacity(50, steps: 0), 50)
    }

    func testOpacityClamps() {
        XCTAssertEqual(PinTransform.opacity(100, steps: 1), 100)
        XCTAssertEqual(PinTransform.opacity(10, steps: -1), 10)
        XCTAssertEqual(PinTransform.opacity(50, steps: -20), 10)
        XCTAssertEqual(PinTransform.opacity(50, steps: 20), 100)
        XCTAssertEqual(PinTransform.opacity(95, steps: 1), 100)
        XCTAssertEqual(PinTransform.opacity(0, steps: 0), 10)
        XCTAssertEqual(PinTransform.opacity(500, steps: 0), 100)
    }

    func testOriginKeepingAnchorFixed() {
        let o = PinTransform.origin(
            keeping: CGPoint(x: 150, y: 125), oldOrigin: CGPoint(x: 100, y: 100),
            oldSize: CGSize(width: 200, height: 100), newSize: CGSize(width: 400, height: 200))
        XCTAssertEqual(o, CGPoint(x: 50, y: 75))
    }

    func testOriginAnchorAtCornersAndCentre() {
        let oldOrigin = CGPoint(x: 100, y: 100)
        let oldSize = CGSize(width: 200, height: 100)
        let newSize = CGSize(width: 300, height: 300)
        // Top-left anchor: the origin does not move.
        XCTAssertEqual(PinTransform.origin(keeping: oldOrigin, oldOrigin: oldOrigin, oldSize: oldSize, newSize: newSize), oldOrigin)
        // Bottom-right anchor stays at the new bottom-right.
        let br = CGPoint(x: 300, y: 200)
        XCTAssertEqual(PinTransform.origin(keeping: br, oldOrigin: oldOrigin, oldSize: oldSize, newSize: newSize), CGPoint(x: 0, y: -100))
        // Centre anchor stays at the new centre.
        let centre = CGPoint(x: 200, y: 150)
        let o = PinTransform.origin(keeping: centre, oldOrigin: oldOrigin, oldSize: oldSize, newSize: newSize)
        XCTAssertEqual(o.x + newSize.width / 2, centre.x, accuracy: 1e-9)
        XCTAssertEqual(o.y + newSize.height / 2, centre.y, accuracy: 1e-9)
    }

    func testOriginAnchorOutsidePinAndShrinking() {
        let o = PinTransform.origin(
            keeping: CGPoint(x: 0, y: 0), oldOrigin: CGPoint(x: 100, y: 100),
            oldSize: CGSize(width: 100, height: 100), newSize: CGSize(width: 200, height: 200))
        // fx = (0-100)/100 = -1, so origin = 0 - (-1*200) = 200
        XCTAssertEqual(o.x, 200)
        let s = PinTransform.origin(
            keeping: CGPoint(x: 150, y: 150), oldOrigin: CGPoint(x: 100, y: 100),
            oldSize: CGSize(width: 100, height: 100), newSize: CGSize(width: 50, height: 50))
        XCTAssertEqual(s, CGPoint(x: 125, y: 125))
    }

    func testOriginWithZeroOldSizeIsUnchanged() {
        let old = CGPoint(x: 3, y: 4)
        XCTAssertEqual(PinTransform.origin(keeping: .zero, oldOrigin: old, oldSize: .zero, newSize: CGSize(width: 5, height: 5)), old)
        XCTAssertEqual(PinTransform.origin(keeping: .zero, oldOrigin: old, oldSize: CGSize(width: 0, height: 5), newSize: CGSize(width: 5, height: 5)), old)
        XCTAssertEqual(PinTransform.origin(keeping: .zero, oldOrigin: old, oldSize: CGSize(width: 5, height: 0), newSize: CGSize(width: 5, height: 5)), old)
    }

    func testOriginSameSizeIsUnchanged() {
        let size = CGSize(width: 123, height: 77)
        let old = CGPoint(x: -40, y: 12)
        XCTAssertEqual(PinTransform.origin(keeping: CGPoint(x: -10, y: 30), oldOrigin: old, oldSize: size, newSize: size), old)
    }

    func testRotated() {
        XCTAssertEqual(PinTransform.rotated(0, clockwise: true), 1)
        XCTAssertEqual(PinTransform.rotated(3, clockwise: true), 0)
        XCTAssertEqual(PinTransform.rotated(0, clockwise: false), 3)
        XCTAssertEqual(PinTransform.rotated(2, clockwise: false), 1)
        XCTAssertEqual(PinTransform.rotated(1, clockwise: false), 0)
        XCTAssertEqual(PinTransform.rotated(5, clockwise: true), 2)
        XCTAssertEqual(PinTransform.rotated(-1, clockwise: false), 2)
        var t = 0
        for _ in 0..<4 { t = PinTransform.rotated(t, clockwise: true) }
        XCTAssertEqual(t, 0)
        for turns in 0...3 {
            XCTAssertEqual(PinTransform.rotated(PinTransform.rotated(turns, clockwise: true), clockwise: false), turns)
        }
    }
}

final class ClosedPinStackTests: XCTestCase {
    func pin(_ n: Int) -> PinRecord {
        PinRecord(
            id: UUID(uuidString: "00000000-0000-0000-0000-\(String(format: "%012d", n))")!, kind: .image,
            imageFile: "\(n).png", origin: .zero, baseSize: CGSize(width: 1, height: 1))
    }

    func testPushPopLIFO() {
        var s = ClosedPinStack(limit: 3)
        XCTAssertTrue(s.isEmpty)
        XCTAssertNil(s.pop())
        XCTAssertEqual(s.push(pin(1)), [])
        XCTAssertEqual(s.push(pin(2)), [])
        XCTAssertFalse(s.isEmpty)
        XCTAssertEqual(s.pop(), pin(2))
        XCTAssertEqual(s.pop(), pin(1))
        XCTAssertNil(s.pop())
        XCTAssertTrue(s.isEmpty)
    }

    func testEvictionIsOldestFirst() {
        var s = ClosedPinStack(limit: 2)
        XCTAssertEqual(s.push(pin(1)), [])
        XCTAssertEqual(s.push(pin(2)), [])
        XCTAssertEqual(s.push(pin(3)), [pin(1)])
        XCTAssertEqual(s.push(pin(4)), [pin(2)])
        XCTAssertEqual(s.entries, [pin(3), pin(4)])
        XCTAssertEqual(s.pop(), pin(4))
        XCTAssertEqual(s.pop(), pin(3))
    }

    func testDefaultLimitOfOne() {
        var s = ClosedPinStack(limit: 1)
        XCTAssertEqual(s.push(pin(1)), [])
        XCTAssertEqual(s.push(pin(2)), [pin(1)])
        XCTAssertEqual(s.entries, [pin(2)])
    }

    func testLimitZeroEvictsImmediately() {
        var s = ClosedPinStack(limit: 0)
        XCTAssertEqual(s.push(pin(1)), [pin(1)])
        XCTAssertTrue(s.isEmpty)
        XCTAssertNil(s.pop())
        XCTAssertEqual(s.push(pin(2)), [pin(2)])
    }

    func testNegativeInitialLimitBecomesZero() {
        var s = ClosedPinStack(limit: -5)
        XCTAssertEqual(s.limit, 0)
        XCTAssertEqual(s.push(pin(1)), [pin(1)])
    }

    func testLoweringLimitEvictsOnNextPush() {
        var s = ClosedPinStack(limit: 4)
        for n in 1...4 { _ = s.push(pin(n)) }
        s.limit = 2
        XCTAssertEqual(s.push(pin(5)), [pin(1), pin(2), pin(3)])
        XCTAssertEqual(s.entries, [pin(4), pin(5)])
    }

    func testDrain() {
        var s = ClosedPinStack(limit: 3)
        XCTAssertEqual(s.drain(), [])
        _ = s.push(pin(1))
        _ = s.push(pin(2))
        XCTAssertEqual(s.drain(), [pin(1), pin(2)])
        XCTAssertTrue(s.isEmpty)
        XCTAssertEqual(s.drain(), [])
        XCTAssertEqual(s.push(pin(3)), [])
    }
}

final class ClipboardClassifierTests: XCTestCase {
    func settings(textToImage: Bool = true, neverPinFilePaths: Bool = true) -> Settings {
        var s = Settings()
        s.textToImage = textToImage
        s.neverPinFilePaths = neverPinFilePaths
        return s
    }

    let allSettings: [(Bool, Bool)] = [(true, true), (true, false), (false, true), (false, false)]

    func classify(_ snap: ClipboardSnapshot, tti: Bool = true, never: Bool = true) -> PinContent {
        ClipboardClassifier.classify(snap, settings: settings(textToImage: tti, neverPinFilePaths: never))
    }

    func testIsImageFile() {
        for p in ["/a/b.png", "x.JPG", "x.jpeg", "x.gif", "x.webp", "x.bmp", "x.tif", "x.tiff", "x.HEIC", "x.heif", "/a b/c.PnG"] {
            XCTAssertTrue(ClipboardClassifier.isImageFile(p), p)
        }
        for p in ["/a/b.txt", "noext", "x.png.bak", "x.svg", "x.pdf", "/dir.png/file", "", ".png", "png"] {
            XCTAssertFalse(ClipboardClassifier.isImageFile(p), p)
        }
    }

    func testImageFilesWinOverEverythingInAllSettings() {
        let snap = ClipboardSnapshot(hasImage: true, html: "<b>x</b>", text: "#fff", filePaths: ["/a.txt", "/b.png", "/c.JPG"])
        for (t, n) in allSettings {
            XCTAssertEqual(classify(snap, tti: t, never: n), .imageFiles(["/b.png", "/c.JPG"]))
        }
    }

    func testBitmapOnClipboard() {
        for (t, n) in allSettings {
            XCTAssertEqual(classify(ClipboardSnapshot(hasImage: true), tti: t, never: n), .image)
            XCTAssertEqual(classify(ClipboardSnapshot(hasImage: true, html: "<i>", text: "hello"), tti: t, never: n), .image)
            XCTAssertEqual(classify(ClipboardSnapshot(hasImage: true, text: "#ff0000"), tti: t, never: n), .image)
        }
    }

    func testNonImageFileWithIconBitmapIsNotPinnedAsImage() {
        let snap = ClipboardSnapshot(hasImage: true, filePaths: ["/a/b.txt"])
        XCTAssertNotEqual(classify(snap), .image)
        XCTAssertEqual(classify(snap, tti: true, never: false), .text("/a/b.txt"))
    }

    func testNonImageFilePaths() {
        let snap = ClipboardSnapshot(filePaths: ["/a/b.txt", "/c d/e.pdf"])
        XCTAssertEqual(classify(snap, tti: true, never: true), .nothing)
        XCTAssertEqual(classify(snap, tti: false, never: true), .nothing)
        XCTAssertEqual(classify(snap, tti: false, never: false), .nothing)
        XCTAssertEqual(classify(snap, tti: true, never: false), .text("/a/b.txt\n/c d/e.pdf"))
    }

    func testFilePathsWinOverTextAndHTML() {
        let snap = ClipboardSnapshot(html: "<b>x</b>", text: "hello", filePaths: ["/a.txt"])
        XCTAssertEqual(classify(snap, tti: true, never: false), .text("/a.txt"))
        XCTAssertEqual(classify(snap, tti: true, never: true), .nothing)
    }

    func testColorText() {
        for (t, n) in allSettings {
            XCTAssertEqual(classify(ClipboardSnapshot(text: "#ff8000"), tti: t, never: n), .color(RGBColor(red: 255, green: 128, blue: 0)))
        }
        XCTAssertEqual(classify(ClipboardSnapshot(text: "255, 0, 0")), .color(RGBColor(red: 255, green: 0, blue: 0)))
        XCTAssertEqual(classify(ClipboardSnapshot(text: " 0.0, 0.0, 1.0 \n")), .color(RGBColor(red: 0, green: 0, blue: 255)))
        // A colour beats HTML.
        XCTAssertEqual(classify(ClipboardSnapshot(html: "<span>#fff</span>", text: "#fff")), .color(RGBColor(red: 255, green: 255, blue: 255)))
    }

    func testPlainText() {
        XCTAssertEqual(classify(ClipboardSnapshot(text: "hello world")), .text("hello world"))
        XCTAssertEqual(classify(ClipboardSnapshot(text: "  \n hello \n ")), .text("hello"))
        XCTAssertEqual(classify(ClipboardSnapshot(text: "hello"), tti: false), .nothing)
        XCTAssertEqual(classify(ClipboardSnapshot(text: "")), .nothing)
        XCTAssertEqual(classify(ClipboardSnapshot(text: "   \n\t")), .nothing)
        XCTAssertEqual(classify(ClipboardSnapshot(text: "10.15.7")), .text("10.15.7"))
        XCTAssertEqual(classify(ClipboardSnapshot(text: "1.2.3")), .text("1.2.3"))
    }

    func testRichText() {
        XCTAssertEqual(classify(ClipboardSnapshot(html: "<b>hi</b>", text: "hi")), .html("<b>hi</b>"))
        XCTAssertEqual(classify(ClipboardSnapshot(html: "<b>hi</b>", text: "hi"), tti: false), .nothing)
        XCTAssertEqual(classify(ClipboardSnapshot(html: "", text: "hi")), .text("hi"))
        XCTAssertEqual(classify(ClipboardSnapshot(html: "<b>hi</b>", text: "  ")), .nothing)
    }

    func testHTMLOnly() {
        XCTAssertEqual(classify(ClipboardSnapshot(html: "<p>x</p>")), .html("<p>x</p>"))
        XCTAssertEqual(classify(ClipboardSnapshot(html: "<p>x</p>"), tti: false), .nothing)
        XCTAssertEqual(classify(ClipboardSnapshot(html: "")), .nothing)
    }

    func testEmptyClipboard() {
        for (t, n) in allSettings { XCTAssertEqual(classify(ClipboardSnapshot(), tti: t, never: n), .nothing) }
    }

    func testSnapshotDefaults() {
        let s = ClipboardSnapshot()
        XCTAssertFalse(s.hasImage)
        XCTAssertNil(s.html)
        XCTAssertNil(s.text)
        XCTAssertEqual(s.filePaths, [])
    }
}

final class RegionHistoryTests: XCTestCase {
    func rect(_ n: CGFloat) -> CGRect { CGRect(x: n, y: n, width: 10, height: 10) }

    func testNewestFirst() {
        var h = RegionHistory(limit: 5)
        h.record(rect(1)); h.record(rect(2)); h.record(rect(3))
        XCTAssertEqual(h.regions, [rect(3), rect(2), rect(1)])
    }

    func testDedupMovesToFront() {
        var h = RegionHistory(limit: 5)
        h.record(rect(1)); h.record(rect(2)); h.record(rect(3))
        h.record(rect(1))
        XCTAssertEqual(h.regions, [rect(1), rect(3), rect(2)])
        h.record(rect(1))
        XCTAssertEqual(h.regions, [rect(1), rect(3), rect(2)])
        h.record(CGRect(x: 1, y: 1, width: 10, height: 10))
        XCTAssertEqual(h.regions.count, 3)
    }

    func testSimilarButDifferentRegionsAreKept() {
        var h = RegionHistory(limit: 5)
        h.record(CGRect(x: 0, y: 0, width: 10, height: 10))
        h.record(CGRect(x: 0, y: 0, width: 10, height: 11))
        XCTAssertEqual(h.regions.count, 2)
    }

    func testLimitDropsOldest() {
        var h = RegionHistory(limit: 3)
        for n in 1...5 { h.record(rect(CGFloat(n))) }
        XCTAssertEqual(h.regions, [rect(5), rect(4), rect(3)])
    }

    func testDedupDoesNotEvictAtLimit() {
        var h = RegionHistory(limit: 3)
        for n in 1...3 { h.record(rect(CGFloat(n))) }
        h.record(rect(1))
        XCTAssertEqual(h.regions, [rect(1), rect(3), rect(2)])
    }

    func testLimitIsAtLeastOne() {
        XCTAssertEqual(RegionHistory(limit: 0).limit, 1)
        XCTAssertEqual(RegionHistory(limit: -9).limit, 1)
        var h = RegionHistory(limit: 0)
        h.record(rect(1)); h.record(rect(2))
        XCTAssertEqual(h.regions, [rect(2)])
    }

    func testLoweringLimitTrimsOnNextRecord() {
        var h = RegionHistory(limit: 5)
        for n in 1...5 { h.record(rect(CGFloat(n))) }
        h.limit = 2
        h.record(rect(6))
        XCTAssertEqual(h.regions, [rect(6), rect(5)])
    }

    func testNonLoopIndexing() {
        var h = RegionHistory(limit: 5)
        h.record(rect(1)); h.record(rect(2)); h.record(rect(3))
        XCTAssertEqual(h.region(at: 0, loop: false), rect(3))
        XCTAssertEqual(h.region(at: 1, loop: false), rect(2))
        XCTAssertEqual(h.region(at: 2, loop: false), rect(1))
        XCTAssertNil(h.region(at: 3, loop: false))
        XCTAssertNil(h.region(at: -1, loop: false))
        XCTAssertNil(h.region(at: 1000, loop: false))
    }

    func testLoopIndexing() {
        var h = RegionHistory(limit: 5)
        h.record(rect(1)); h.record(rect(2)); h.record(rect(3))
        XCTAssertEqual(h.region(at: 0, loop: true), rect(3))
        XCTAssertEqual(h.region(at: 2, loop: true), rect(1))
        XCTAssertEqual(h.region(at: 3, loop: true), rect(3))
        XCTAssertEqual(h.region(at: 4, loop: true), rect(2))
        XCTAssertEqual(h.region(at: 300, loop: true), rect(3))
        XCTAssertEqual(h.region(at: -1, loop: true), rect(1))
        XCTAssertEqual(h.region(at: -3, loop: true), rect(3))
        XCTAssertEqual(h.region(at: -4, loop: true), rect(1))
    }

    func testEmptyHistory() {
        let h = RegionHistory(limit: 3)
        for loop in [true, false] {
            XCTAssertNil(h.region(at: 0, loop: loop))
            XCTAssertNil(h.region(at: -1, loop: loop))
            XCTAssertNil(h.region(at: 5, loop: loop))
        }
    }

    func testSingleEntryLoop() {
        var h = RegionHistory(limit: 3)
        h.record(rect(1))
        for i in -3...3 { XCTAssertEqual(h.region(at: i, loop: true), rect(1)) }
    }

    func testCodableRoundTrip() throws {
        var h = RegionHistory(limit: 4)
        h.record(rect(1)); h.record(CGRect(x: -1920, y: 3.5, width: 100, height: 50))
        XCTAssertEqual(try JSONDecoder().decode(RegionHistory.self, from: JSONEncoder().encode(h)), h)
    }
}
