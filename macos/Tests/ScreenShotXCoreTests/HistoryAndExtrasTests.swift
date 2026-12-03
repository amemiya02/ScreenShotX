import CoreGraphics
import XCTest

@testable import ScreenShotXCore

final class CaptureHistoryPolicyTests: XCTestCase {
    func testFolderNamesSortByAge() {
        XCTAssertEqual(CaptureHistoryPolicy.folderName(sequence: 7), "00000007")
        XCTAssertLessThan(CaptureHistoryPolicy.folderName(sequence: 9), CaptureHistoryPolicy.folderName(sequence: 10))
        XCTAssertEqual(CaptureHistoryPolicy.folderName(sequence: -3), "00000000")
    }

    func testNextSequence() {
        XCTAssertEqual(CaptureHistoryPolicy.nextSequence(existing: []), 1)
        XCTAssertEqual(CaptureHistoryPolicy.nextSequence(existing: ["00000004", "00000002", ".DS_Store"]), 5)
    }

    func testRecordsIgnoreOtherEntries() {
        let names = ["00000002", ".writing-00000003", "notes.txt", "00000001", "123"]
        XCTAssertEqual(CaptureHistoryPolicy.records(in: names), ["00000001", "00000002"])
    }

    func testExcessDropsTheOldest() {
        let names = (1...5).map { CaptureHistoryPolicy.folderName(sequence: $0) }
        XCTAssertEqual(CaptureHistoryPolicy.excess(in: names, limit: 3), ["00000001", "00000002"])
        XCTAssertEqual(CaptureHistoryPolicy.excess(in: names, limit: 5), [])
        XCTAssertEqual(CaptureHistoryPolicy.excess(in: names, limit: 9), [])
        XCTAssertEqual(CaptureHistoryPolicy.excess(in: names, limit: 0), names)
        XCTAssertEqual(CaptureHistoryPolicy.excess(in: names, limit: -1), names)
    }

    func testRecordRoundTrip() throws {
        var document = AnnotationDocument()
        document.add(
            Annotation(tool: .rectangle, style: AnnotationStyle(), points: [CGPoint(x: 1, y: 2), CGPoint(x: 30, y: 40)]))
        let record = CaptureRecord(
            date: Date(timeIntervalSince1970: 1_700_000_000),
            displays: [.init(displayID: 1, frame: CGRect(x: 0, y: 0, width: 1470, height: 956), scale: 2, file: "display-0.png")],
            selection: CGRect(x: 10, y: 20, width: 300, height: 200), annotations: document)
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        let decoded = try decoder.decode(CaptureRecord.self, from: encoder.encode(record))
        XCTAssertEqual(decoded, record)
        XCTAssertEqual(decoded.annotations.annotations.count, 1)
        XCTAssertEqual(decoded.version, CaptureRecord.currentVersion)
    }

    func testRecordMatchesOnlyTheSameDisplayArrangement() {
        let builtIn = CGRect(x: 0, y: 0, width: 1470, height: 956)
        let external = CGRect(x: 1470, y: 0, width: 2560, height: 1440)
        let record = CaptureRecord(
            date: Date(), displays: [.init(displayID: 1, frame: builtIn, scale: 2, file: "a.png")],
            selection: .zero, annotations: AnnotationDocument())
        XCTAssertTrue(record.matches(displays: [(builtIn, 2)]))
        XCTAssertFalse(record.matches(displays: [(builtIn, 1)]))
        XCTAssertFalse(record.matches(displays: [(builtIn, 2), (external, 1)]))
        XCTAssertFalse(record.matches(displays: [(external, 2)]))
        XCTAssertFalse(record.matches(displays: []))
    }
}

final class VersionNumberTests: XCTestCase {
    func testComponents() {
        XCTAssertEqual(VersionNumber.components("v1.2.3"), [1, 2, 3])
        XCTAssertEqual(VersionNumber.components(" 0.1.0-dev "), [0, 1, 0])
        XCTAssertEqual(VersionNumber.components("2.0+build5"), [2, 0])
        XCTAssertEqual(VersionNumber.components(""), [])
    }

    func testIsNewer() {
        XCTAssertTrue(VersionNumber.isNewer("v0.2.0", than: "0.1.0"))
        XCTAssertTrue(VersionNumber.isNewer("1.0", than: "0.9.9"))
        XCTAssertTrue(VersionNumber.isNewer("0.1.1", than: "0.1"))
        XCTAssertTrue(VersionNumber.isNewer("0.10.0", than: "0.9.0"))
        XCTAssertFalse(VersionNumber.isNewer("0.1.0", than: "0.1.0"))
        XCTAssertFalse(VersionNumber.isNewer("0.1", than: "0.1.0"))
        XCTAssertFalse(VersionNumber.isNewer("0.0.9", than: "0.1.0"))
        XCTAssertFalse(VersionNumber.isNewer("", than: "0.1.0"))
        XCTAssertFalse(VersionNumber.isNewer("nonsense", than: "0.1.0"))
        // A development build of the same number is not older than the release.
        XCTAssertFalse(VersionNumber.isNewer("0.1.0", than: "0.1.0-dev"))
    }
}

final class ScreenCornerTests: XCTestCase {
    let frame = CGRect(x: 0, y: 0, width: 1470, height: 956)

    func testCorners() {
        XCTAssertEqual(ScreenCorner.corner(at: CGPoint(x: 0, y: 0), in: frame), .topLeft)
        XCTAssertEqual(ScreenCorner.corner(at: CGPoint(x: 1469.5, y: 0), in: frame), .topRight)
        XCTAssertEqual(ScreenCorner.corner(at: CGPoint(x: 1, y: 955), in: frame), .bottomLeft)
        XCTAssertEqual(ScreenCorner.corner(at: CGPoint(x: 1469, y: 955.9), in: frame), .bottomRight)
    }

    func testNotACorner() {
        XCTAssertNil(ScreenCorner.corner(at: CGPoint(x: 700, y: 0), in: frame))
        XCTAssertNil(ScreenCorner.corner(at: CGPoint(x: 0, y: 400), in: frame))
        XCTAssertNil(ScreenCorner.corner(at: CGPoint(x: 20, y: 20), in: frame))
        XCTAssertNil(ScreenCorner.corner(at: CGPoint(x: 700, y: 400), in: frame))
    }

    func testOtherDisplaysDoNotCount() {
        let second = CGRect(x: 1470, y: 0, width: 2560, height: 1440)
        // The top-left corner of the second display is not a corner of the first.
        XCTAssertEqual(ScreenCorner.corner(at: CGPoint(x: 1470, y: 0), in: second), .topLeft)
        XCTAssertNil(ScreenCorner.corner(at: CGPoint(x: 3000, y: 700), in: frame))
        XCTAssertNil(ScreenCorner.corner(at: CGPoint(x: -400, y: 0), in: frame))
    }

    func testNamesAreSettingsKeys() {
        XCTAssertEqual(ScreenCorner.allCases.map(\.rawValue), ["topLeft", "topRight", "bottomLeft", "bottomRight"])
    }
}

final class PinGroupTests: XCTestCase {
    func testAddGroup() throws {
        var manifest = PinManifest()
        try manifest.addGroup("  Work ")
        XCTAssertEqual(manifest.groups, ["Default", "Work"])
        XCTAssertThrowsError(try manifest.addGroup("Work")) { XCTAssertEqual($0 as? PinManifest.GroupError, .duplicate) }
        XCTAssertThrowsError(try manifest.addGroup("   ")) { XCTAssertEqual($0 as? PinManifest.GroupError, .emptyName) }
    }

    func testNextGroupWraps() throws {
        var manifest = PinManifest()
        XCTAssertEqual(manifest.nextGroup, "Default")
        try manifest.addGroup("A")
        try manifest.addGroup("B")
        XCTAssertEqual(manifest.nextGroup, "A")
        manifest.currentGroup = "B"
        XCTAssertEqual(manifest.nextGroup, "Default")
    }

    func testRemoveGroup() throws {
        var manifest = PinManifest()
        XCTAssertThrowsError(try manifest.removeGroup("Default")) {
            XCTAssertEqual($0 as? PinManifest.GroupError, .lastGroup)
        }
        try manifest.addGroup("A")
        XCTAssertThrowsError(try manifest.removeGroup("Nope")) { XCTAssertEqual($0 as? PinManifest.GroupError, .unknown) }
        manifest.currentGroup = "A"
        try manifest.removeGroup("A")
        XCTAssertEqual(manifest.groups, ["Default"])
        XCTAssertEqual(manifest.currentGroup, "Default")
    }

    func testRemovingAnotherGroupKeepsTheCurrentOne() throws {
        var manifest = PinManifest()
        try manifest.addGroup("A")
        try manifest.addGroup("B")
        manifest.currentGroup = "B"
        try manifest.removeGroup("A")
        XCTAssertEqual(manifest.currentGroup, "B")
        XCTAssertEqual(manifest.groups, ["Default", "B"])
    }

    func testRenameGroupMovesItsPins() throws {
        var manifest = PinManifest()
        try manifest.addGroup("A")
        var pin = PinRecord(kind: .image, imageFile: "x.png", origin: .zero, baseSize: CGSize(width: 10, height: 10))
        pin.group = "A"
        manifest.pins = [pin]
        manifest.currentGroup = "A"
        try manifest.renameGroup("A", to: " Work ")
        XCTAssertEqual(manifest.groups, ["Default", "Work"])
        XCTAssertEqual(manifest.currentGroup, "Work")
        XCTAssertEqual(manifest.pins[0].group, "Work")
        XCTAssertThrowsError(try manifest.renameGroup("Work", to: "Default"))
        XCTAssertThrowsError(try manifest.renameGroup("Gone", to: "X"))
        XCTAssertThrowsError(try manifest.renameGroup("Work", to: " "))
        XCTAssertNoThrow(try manifest.renameGroup("Work", to: "Work"))
    }

    func testRepairGroups() {
        var manifest = PinManifest()
        var pin = PinRecord(kind: .image, imageFile: "x.png", origin: .zero, baseSize: CGSize(width: 10, height: 10))
        pin.group = "Lost"
        manifest.pins = [pin]
        manifest.groups = []
        manifest.currentGroup = "Nowhere"
        manifest.repairGroups()
        XCTAssertEqual(manifest.groups, ["Default", "Lost"])
        XCTAssertEqual(manifest.currentGroup, "Default")
    }
}

final class PinThumbnailAndSnappingTests: XCTestCase {
    func record() -> PinRecord {
        PinRecord(kind: .image, imageFile: "x.png", origin: CGPoint(x: 100, y: 200), baseSize: CGSize(width: 400, height: 300))
    }

    func testFrameOfAFullPin() {
        XCTAssertEqual(record().frame(thumbnailSize: 50), CGRect(x: 100, y: 200, width: 400, height: 300))
    }

    func testThumbnailIsCentredOnItsAnchor() {
        var pin = record()
        pin.thumbnail = true
        pin.thumbnailAnchor = CGPoint(x: 200, y: 150)
        XCTAssertEqual(pin.frame(thumbnailSize: 50), CGRect(x: 275, y: 325, width: 50, height: 50))
        // Dragging the thumbnail moves the pin with it.
        pin.origin.x += 40
        XCTAssertEqual(pin.frame(thumbnailSize: 50).minX, 315)
    }

    func testThumbnailFieldsSurviveCoding() throws {
        var pin = record()
        pin.thumbnail = true
        pin.thumbnailAnchor = CGPoint(x: 12, y: 34)
        let decoded = try JSONDecoder().decode(PinRecord.self, from: JSONEncoder().encode(pin))
        XCTAssertEqual(decoded, pin)
    }

    func testOlderRecordsHaveNoThumbnail() throws {
        let json = #"{"id":"11111111-2222-3333-4444-555555555555","imageFile":"a.png","origin":[1,2],"baseSize":[3,4]}"#
        let decoded = try JSONDecoder().decode(PinRecord.self, from: Data(json.utf8))
        XCTAssertFalse(decoded.thumbnail)
        XCTAssertEqual(decoded.thumbnailAnchor, .zero)
    }

    func testSnapsToTheNearestEdge() {
        let neighbour = CGRect(x: 0, y: 0, width: 100, height: 100)
        let dragged = CGRect(x: 108, y: 5, width: 50, height: 50)
        let snapped = PinSnapping.snapped(dragged, to: [neighbour], distance: 20)
        // Left edge meets the neighbour's right edge; top edges line up.
        XCTAssertEqual(snapped, CGRect(x: 100, y: 0, width: 50, height: 50))
    }

    func testDoesNotSnapBeyondTheDistance() {
        let neighbour = CGRect(x: 0, y: 0, width: 100, height: 100)
        let dragged = CGRect(x: 140, y: 150, width: 50, height: 50)
        XCTAssertEqual(PinSnapping.snapped(dragged, to: [neighbour], distance: 20), dragged)
    }

    func testFarNeighboursOnTheOtherAxisAreIgnored() {
        // Same x as the neighbour's edge, but far below it.
        let neighbour = CGRect(x: 0, y: 0, width: 100, height: 100)
        let dragged = CGRect(x: 103, y: 600, width: 50, height: 50)
        XCTAssertEqual(PinSnapping.snapped(dragged, to: [neighbour], distance: 20), dragged)
    }

    func testSnapsInsideAScreenEdge() {
        let screen = CGRect(x: 0, y: 0, width: 1470, height: 956)
        let dragged = CGRect(x: 1415, y: 400, width: 50, height: 50)
        XCTAssertEqual(PinSnapping.snapped(dragged, to: [screen], distance: 20).maxX, 1470)
    }

    func testZeroDistanceTurnsSnappingOff() {
        let neighbour = CGRect(x: 0, y: 0, width: 100, height: 100)
        let dragged = CGRect(x: 101, y: 1, width: 50, height: 50)
        XCTAssertEqual(PinSnapping.snapped(dragged, to: [neighbour], distance: 0), dragged)
    }
}

final class NewCommandTests: XCTestCase {
    func testCaptureWindowAndNewOutputs() throws {
        XCTAssertEqual(
            try CommandParser.parse(["capture", "--window", "-o", "ocr;print"]),
            .capture(CaptureRequest(region: .activeWindow, outputs: [.ocr, .print])))
        XCTAssertThrowsError(try CommandParser.parse(["capture", "--window", "--full"]))
    }

    func testOutputOrderWithTheNewTargets() {
        let request = CaptureRequest(outputs: [.pin, .ocr, .clipboard, .print, .quickSave, .fileDialog, .file("/tmp/a.png")])
        XCTAssertEqual(
            request.orderedOutputs, [.file("/tmp/a.png"), .fileDialog, .print, .quickSave, .clipboard, .ocr, .pin])
    }

    func testSimpleCommands() throws {
        XCTAssertEqual(try CommandParser.parse(["whiteboard"]), .whiteboard)
        XCTAssertEqual(try CommandParser.parse(["custom-capture"]), .customCapture)
        XCTAssertEqual(try CommandParser.parse(["restore-pins"]), .restoreOffscreenPins)
        XCTAssertEqual(try CommandParser.parse(["check-updates"]), .checkForUpdates)
        XCTAssertThrowsError(try CommandParser.parse(["whiteboard", "extra"]))
    }

    func testClickThrough() throws {
        XCTAssertEqual(try CommandParser.parse(["click-through"]), .clickThrough(nil))
        XCTAssertEqual(try CommandParser.parse(["click-through", "off"]), .clickThrough(false))
        XCTAssertThrowsError(try CommandParser.parse(["click-through", "on"]))
        XCTAssertThrowsError(try CommandParser.parse(["click-through", "off", "x"]))
    }

    func testRelativePathsAreResolvedAgainstTheCaller() throws {
        let capture = try CommandParser.parse(["capture", "--full", "-o", "file:out/a.png;file:/abs/b.png;file:~/c.png;clipboard"])
        XCTAssertEqual(
            capture.resolvingPaths(relativeTo: "/Users/me/work"),
            .capture(
                CaptureRequest(
                    region: .full,
                    outputs: [.file("/Users/me/work/out/a.png"), .file("/abs/b.png"), .file("~/c.png"), .clipboard])))
        let pin = try CommandParser.parse(["pin", "--file", "../x.png", "/y.png"])
        XCTAssertEqual(
            pin.resolvingPaths(relativeTo: "/Users/me/work"),
            .pin(PinRequest(source: .files(["/Users/me/x.png", "/y.png"]))))
        XCTAssertEqual(Command.togglePins.resolvingPaths(relativeTo: "/x"), .togglePins)
    }

    func testGroupCommands() throws {
        XCTAssertEqual(try CommandParser.parse(["group", "new", "Work"]), .group(.create("Work")))
        XCTAssertEqual(try CommandParser.parse(["group", "switch", "Two words"]), .group(.switchTo("Two words")))
        XCTAssertEqual(try CommandParser.parse(["group", "next"]), .group(.next))
        XCTAssertEqual(try CommandParser.parse(["group", "close", "Work"]), .group(.close("Work")))
        XCTAssertEqual(try CommandParser.parse(["group", "rename", "A", "B"]), .group(.rename("A", "B")))
        XCTAssertThrowsError(try CommandParser.parse(["group"]))
        XCTAssertThrowsError(try CommandParser.parse(["group", "new"]))
        XCTAssertThrowsError(try CommandParser.parse(["group", "new", " "]))
        XCTAssertThrowsError(try CommandParser.parse(["group", "rename", "A"]))
        XCTAssertThrowsError(try CommandParser.parse(["group", "next", "x"]))
        XCTAssertThrowsError(try CommandParser.parse(["group", "explode"]))
    }

    func testNewCommandsSurviveForwarding() throws {
        // A second process sends its command to the first as JSON.
        let commands: [Command] = [
            .whiteboard, .customCapture, .group(.rename("A", "B")), .group(.next), .clickThrough(nil),
            .clickThrough(false), .restoreOffscreenPins, .checkForUpdates,
            .capture(CaptureRequest(region: .activeWindow, outputs: [.ocr])),
        ]
        for command in commands {
            XCTAssertEqual(try JSONDecoder().decode(Command.self, from: JSONEncoder().encode(command)), command)
        }
    }

    func testNewSettingsDefaultsAndClamping() throws {
        let settings = Settings()
        XCTAssertTrue(settings.checkForUpdates)
        XCTAssertTrue(settings.hotCornersEnabled)
        XCTAssertEqual(settings.hotCorners, [:])
        XCTAssertEqual(settings.pinSnapDistance, 20)
        XCTAssertFalse(settings.pinKeepOriginalOnDrop)
        XCTAssertTrue(settings.pinFlashOnGroupSwitch)
        XCTAssertFalse(settings.playSoundOnQuickSave)
        let json = #"{"pinSnapDistance": 9999, "hotCorners": {"topLeft": "toggle-pins"}, "checkForUpdates": false}"#
        let decoded = try JSONDecoder().decode(Settings.self, from: Data(json.utf8))
        XCTAssertEqual(decoded.pinSnapDistance, 200)
        XCTAssertEqual(decoded.hotCorners, ["topLeft": "toggle-pins"])
        XCTAssertFalse(decoded.checkForUpdates)
    }
}

final class SharedHotkeyFormatTests: XCTestCase {
    func testTextForm() {
        XCTAssertEqual(KeyCombo.function(1).text, "F1")
        XCTAssertEqual(KeyCombo.function(1, modifiers: [.command]).text, "Mod+F1")
        XCTAssertEqual(KeyCombo(keyCode: KeyCode.a, modifiers: [.command, .shift]).text, "Mod+Shift+A")
        XCTAssertEqual(KeyCombo(keyCode: KeyCode.space, modifiers: [.control, .option]).text, "Ctrl+Alt+Space")
        XCTAssertEqual(KeyCombo(keyCode: KeyCode.comma).text, ",")
        XCTAssertEqual(KeyCombo(keyCode: KeyCode.escape, modifiers: [.shift]).text, "Shift+Esc")
        XCTAssertNil(KeyCombo(keyCode: 200).text)
    }

    func testParsing() {
        XCTAssertEqual(KeyCombo(text: "F3"), .function(3))
        XCTAssertEqual(KeyCombo(text: "mod+f1"), .function(1, modifiers: [.command]))
        XCTAssertEqual(KeyCombo(text: " Shift + F3 "), .function(3, modifiers: [.shift]))
        XCTAssertEqual(KeyCombo(text: "Ctrl+Alt+Shift+Mod+A"), KeyCombo(keyCode: KeyCode.a, modifiers: [.command, .shift, .option, .control]))
        // The Windows key is the primary modifier's key on a Mac.
        XCTAssertEqual(KeyCombo(text: "Meta+Left"), KeyCombo(keyCode: KeyCode.left, modifiers: [.command]))
        XCTAssertEqual(KeyCombo(text: "Enter"), KeyCombo(keyCode: KeyCode.returnKey))
        XCTAssertEqual(KeyCombo(text: "Alt+`"), KeyCombo(keyCode: KeyCode.grave, modifiers: [.option]))
        XCTAssertEqual(KeyCombo(text: "F13")?.keyCode, 105)
    }

    func testRejected() {
        for text in ["", "+", "Mod+", "Hyper+A", "Mod+Mod", "PrintScreen", "F25", "Pause", "A+B", "Shift"] {
            XCTAssertNil(KeyCombo(text: text), text)
        }
    }

    func testEveryNamedKeyRoundTrips() {
        for code in UInt16(0)...127 {
            guard let name = KeyCode.sharedName(for: code) else { continue }
            let combo = KeyCombo(keyCode: code, modifiers: [.command, .shift])
            XCTAssertEqual(combo.text.flatMap(KeyCombo.init(text:)), combo, name)
        }
        for action in HotkeyAction.allCases {
            if let combo = action.defaultCombo { XCTAssertNotNil(combo.text, action.rawValue) }
        }
    }

    func testCodingUsesTheTextForm() throws {
        let data = try JSONEncoder().encode(["capture": KeyCombo.function(1, modifiers: [.command])])
        XCTAssertEqual(String(data: data, encoding: .utf8), #"{"capture":"Mod+F1"}"#)
        XCTAssertEqual(try JSONDecoder().decode(KeyCombo.self, from: Data(#""Shift+F3""#.utf8)), .function(3, modifiers: [.shift]))
        // The object that earlier macOS builds wrote is still read.
        XCTAssertEqual(
            try JSONDecoder().decode(KeyCombo.self, from: Data(#"{"keyCode":0,"modifiers":3}"#.utf8)),
            KeyCombo(keyCode: 0, modifiers: [.command, .shift]))
        XCTAssertThrowsError(try JSONDecoder().decode(KeyCombo.self, from: Data(#""PrintScreen""#.utf8)))
    }

    func testSettingsHotkeyRules() throws {
        func decode(_ json: String) throws -> Settings { try JSONDecoder().decode(Settings.self, from: Data(json.utf8)) }
        // Missing action: default. Empty string: not set. Unusable key: not set.
        let s = try decode(#"{"hotkeys": {"capture": "Mod+Shift+A", "pin": "", "togglePins": "PrintScreen"}}"#)
        XCTAssertEqual(s.hotkey(for: .capture), KeyCombo(keyCode: KeyCode.a, modifiers: [.command, .shift]))
        XCTAssertNil(s.hotkey(for: .pin))
        XCTAssertNil(s.hotkey(for: .togglePins))
        XCTAssertEqual(s.hotkey(for: .captureAndCopy), .function(1, modifiers: [.command]))
    }

    func testSavingKeepsWhatThisBuildDoesNotKnow() throws {
        let existing = #"""
            {"enterAction": "pin", "futureKey": {"a": [1, 2]}, "showKeyTips": true,
             "hotkeys": {"capture": "PrintScreen", "pin": "F3", "someNewAction": "Mod+F9"}}
            """#
        var settings = try JSONDecoder().decode(Settings.self, from: Data(existing.utf8))
        XCTAssertNil(settings.hotkey(for: .capture))
        settings.showKeyTips = false
        settings.hotkeys[HotkeyAction.togglePins.rawValue] = nil
        let data = try SettingsStore.merged(settings, into: Data(existing.utf8))
        let object = try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [String: Any])
        XCTAssertEqual(object["enterAction"] as? String, "pin")
        XCTAssertNotNil(object["futureKey"])
        XCTAssertEqual(object["showKeyTips"] as? Bool, false)
        let hotkeys = try XCTUnwrap(object["hotkeys"] as? [String: Any])
        // The key this Mac cannot use stays in the file.
        XCTAssertEqual(hotkeys["capture"] as? String, "PrintScreen")
        XCTAssertEqual(hotkeys["pin"] as? String, "F3")
        XCTAssertEqual(hotkeys["someNewAction"] as? String, "Mod+F9")
        XCTAssertEqual(hotkeys["togglePins"] as? String, "")
        XCTAssertEqual(hotkeys["toggleClickThrough"] as? String, "")
        XCTAssertEqual(hotkeys["captureAndCopy"] as? String, "Mod+F1")
        // What was written reads back as the same settings.
        XCTAssertEqual(try JSONDecoder().decode(Settings.self, from: data), settings)
    }

    func testSavingOverABrokenOrMissingFileStillWrites() throws {
        let settings = Settings()
        for existing in [nil, Data("not json".utf8), Data("[1]".utf8)] {
            let data = try SettingsStore.merged(settings, into: existing)
            XCTAssertEqual(try JSONDecoder().decode(Settings.self, from: data), settings)
        }
    }

    func testAClearedHotkeyIsOverwrittenWhenSetAgain() throws {
        let existing = #"{"hotkeys": {"capture": "PrintScreen"}}"#
        var settings = try JSONDecoder().decode(Settings.self, from: Data(existing.utf8))
        settings.hotkeys[HotkeyAction.capture.rawValue] = .function(5)
        let data = try SettingsStore.merged(settings, into: Data(existing.utf8))
        let hotkeys = try XCTUnwrap((JSONSerialization.jsonObject(with: data) as? [String: Any])?["hotkeys"] as? [String: Any])
        XCTAssertEqual(hotkeys["capture"] as? String, "F5")
    }

    func testPinImageFileNeverLeavesThePinsFolder() throws {
        let json = #"{"id":"11111111-2222-3333-4444-555555555555","imageFile":"../../secret/a.png","origin":[1,2],"baseSize":[3,4]}"#
        XCTAssertEqual(try JSONDecoder().decode(PinRecord.self, from: Data(json.utf8)).imageFile, "a.png")
        let bad = #"{"id":"11111111-2222-3333-4444-555555555555","imageFile":"..","origin":[1,2],"baseSize":[3,4]}"#
        XCTAssertThrowsError(try JSONDecoder().decode(PinRecord.self, from: Data(bad.utf8)))
    }
}
