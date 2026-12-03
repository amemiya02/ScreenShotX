import XCTest

@testable import ScreenShotXCore

final class SettingsTests: XCTestCase {
    func decode(_ json: String) throws -> Settings {
        try JSONDecoder().decode(Settings.self, from: Data(json.utf8))
    }

    func testDefaults() {
        let s = Settings()
        XCTAssertEqual(s.version, Settings.currentVersion)
        XCTAssertTrue(s.detectWindows)
        XCTAssertFalse(s.detectElements)
        XCTAssertFalse(s.captureCursor)
        XCTAssertTrue(s.cancelOnDeactivate)
        XCTAssertFalse(s.confirmOnEscape)
        XCTAssertEqual(s.selectionBorderWidth, 2)
        XCTAssertTrue(s.showAnchors)
        XCTAssertTrue(s.showKeyTips)
        XCTAssertEqual(s.maxHistoryRecords, 20)
        XCTAssertEqual(s.maxHistoryAreas, 8)
        XCTAssertFalse(s.playSoundOnCopy)
        XCTAssertEqual(s.colorFormats, [.rgb, .hex])
        XCTAssertFalse(s.uppercaseHex)
        XCTAssertFalse(s.omitHexHash)
        XCTAssertTrue(s.pinShadow)
        XCTAssertEqual(s.pinDefaultOpacity, 100)
        XCTAssertTrue(s.pinUseCapturePosition)
        XCTAssertTrue(s.pinZoomAtPointer)
        XCTAssertTrue(s.pinSmoothScaling)
        XCTAssertTrue(s.pinOnAllSpaces)
        XCTAssertTrue(s.pinActivateOnCreate)
        XCTAssertEqual(s.maxRecoverableClosedPins, 1)
        XCTAssertEqual(s.thumbnailSize, 50)
        XCTAssertTrue(s.textToImage)
        XCTAssertTrue(s.neverPinFilePaths)
        XCTAssertEqual(s.textPinMargin, 10)
        XCTAssertEqual(s.textPinMaxWidth, 600)
        XCTAssertEqual(s.textPinFontSize, 13)
        XCTAssertTrue(s.autoBackup)
        XCTAssertEqual(s.imageQuality, -1)
        XCTAssertEqual(s.fileNameTemplate, FileNameTemplate.defaultTemplate)
        XCTAssertEqual(s.quickSaveFolder, "~/Desktop")
        XCTAssertTrue(s.quickSaveNotification)
        XCTAssertFalse(s.autoSave)
        XCTAssertEqual(s.autoSaveFolder, "~/Pictures")
        XCTAssertTrue(s.rememberLastExtension)
        XCTAssertEqual(s.lastExtension, "png")
        XCTAssertTrue(s.hotkeysEnabled)
        XCTAssertFalse(s.allowSimpleHotkeys)
    }

    func testDefaultHotkeys() {
        let s = Settings()
        XCTAssertEqual(s.hotkeys.count, 6)
        XCTAssertEqual(s.hotkey(for: .customCapture), .function(1, modifiers: [.shift]))
        XCTAssertEqual(s.hotkey(for: .switchGroup), .function(3, modifiers: [.command]))
        XCTAssertNil(s.hotkey(for: .toggleClickThrough))
        XCTAssertEqual(s.hotkey(for: .capture), .function(1))
        XCTAssertEqual(s.hotkey(for: .captureAndCopy), .function(1, modifiers: [.command]))
        XCTAssertEqual(s.hotkey(for: .pin), .function(3))
        XCTAssertEqual(s.hotkey(for: .togglePins), .function(3, modifiers: [.shift]))
        XCTAssertNil(s.hotkey(for: .toggleClickThrough))
    }

    func testCodableRoundTrip() throws {
        var s = Settings()
        s.detectElements = true
        s.maxHistoryRecords = 77
        s.colorFormats = [.hsv, .hsl, .hsi, .rgbFloat]
        s.fileNameTemplate = "x_$yyyy$_%title%.jpg"
        s.hotkeys["toggleClickThrough"] = KeyCombo(keyCode: 6, modifiers: [.control, .option])
        s.selectionBorderWidth = 3.5
        s.textPinFontSize = 17.5
        s.quickSaveFolder = "/tmp/a b"
        let data = try JSONEncoder().encode(s)
        XCTAssertEqual(try JSONDecoder().decode(Settings.self, from: data), s)
        XCTAssertEqual(try JSONDecoder().decode(Settings.self, from: JSONEncoder().encode(Settings())), Settings())
    }

    func testEmptyObjectGivesDefaults() throws {
        XCTAssertEqual(try decode("{}"), Settings())
    }

    func testMissingKeysTakeDefaults() throws {
        let s = try decode(#"{"maxHistoryRecords": 5, "detectWindows": false}"#)
        XCTAssertEqual(s.maxHistoryRecords, 5)
        XCTAssertFalse(s.detectWindows)
        var expected = Settings()
        expected.maxHistoryRecords = 5
        expected.detectWindows = false
        XCTAssertEqual(s, expected)
    }

    func testUnknownKeysAreIgnored() throws {
        XCTAssertEqual(try decode(#"{"somethingNew": [1,2,3], "alsoNew": {"a": 1}}"#), Settings())
    }

    func testWrongTypedValuesFallBackToDefaults() throws {
        let s = try decode(#"""
        {"maxHistoryRecords": "lots", "detectWindows": "yes", "selectionBorderWidth": "thick",
         "fileNameTemplate": 42, "colorFormats": "hex", "hotkeysEnabled": [1], "pinDefaultOpacity": null,
         "quickSaveFolder": false, "thumbnailSize": 12.5, "version": "one"}
        """#)
        XCTAssertEqual(s, Settings())
    }

    func testWrongTypeOfOneKeyDoesNotDiscardOthers() throws {
        let s = try decode(#"{"maxHistoryRecords": "lots", "maxHistoryAreas": 33, "autoSave": true}"#)
        XCTAssertEqual(s.maxHistoryRecords, 20)
        XCTAssertEqual(s.maxHistoryAreas, 33)
        XCTAssertTrue(s.autoSave)
    }

    func testOutOfRangeNumbersAreClamped() throws {
        let hi = try decode(#"""
        {"selectionBorderWidth": 99, "maxHistoryRecords": 99999, "maxHistoryAreas": 500, "pinDefaultOpacity": 500,
         "maxRecoverableClosedPins": 1000, "thumbnailSize": 9999, "textPinMargin": 9999, "textPinMaxWidth": 99999999,
         "textPinFontSize": 9999, "imageQuality": 500}
        """#)
        XCTAssertEqual(hi.selectionBorderWidth, 10)
        XCTAssertEqual(hi.maxHistoryRecords, 1000)
        XCTAssertEqual(hi.maxHistoryAreas, 100)
        XCTAssertEqual(hi.pinDefaultOpacity, 100)
        XCTAssertEqual(hi.maxRecoverableClosedPins, 100)
        XCTAssertEqual(hi.thumbnailSize, 500)
        XCTAssertEqual(hi.textPinMargin, 200)
        XCTAssertEqual(hi.textPinMaxWidth, 10000)
        XCTAssertEqual(hi.textPinFontSize, 200)
        XCTAssertEqual(hi.imageQuality, 100)

        let lo = try decode(#"""
        {"selectionBorderWidth": 0, "maxHistoryRecords": -5, "maxHistoryAreas": 0, "pinDefaultOpacity": 0,
         "maxRecoverableClosedPins": -3, "thumbnailSize": 0, "textPinMargin": -1, "textPinMaxWidth": 0,
         "textPinFontSize": 1, "imageQuality": -50}
        """#)
        XCTAssertEqual(lo.selectionBorderWidth, 1)
        XCTAssertEqual(lo.maxHistoryRecords, 0)
        XCTAssertEqual(lo.maxHistoryAreas, 1)
        XCTAssertEqual(lo.pinDefaultOpacity, 10)
        XCTAssertEqual(lo.maxRecoverableClosedPins, 0)
        XCTAssertEqual(lo.thumbnailSize, 1)
        XCTAssertEqual(lo.textPinMargin, 0)
        XCTAssertEqual(lo.textPinMaxWidth, 50)
        XCTAssertEqual(lo.textPinFontSize, 6)
        XCTAssertEqual(lo.imageQuality, -1)
    }

    func testInRangeBoundariesAreKept() throws {
        let s = try decode(#"{"pinDefaultOpacity": 10, "imageQuality": 0, "thumbnailSize": 500, "maxHistoryAreas": 100, "maxHistoryRecords": 0}"#)
        XCTAssertEqual(s.pinDefaultOpacity, 10)
        XCTAssertEqual(s.imageQuality, 0)
        XCTAssertEqual(s.thumbnailSize, 500)
        XCTAssertEqual(s.maxHistoryAreas, 100)
        XCTAssertEqual(s.maxHistoryRecords, 0)
    }

    func testIntegerJSONForDoubleFields() throws {
        let s = try decode(#"{"selectionBorderWidth": 4, "textPinFontSize": 20}"#)
        XCTAssertEqual(s.selectionBorderWidth, 4)
        XCTAssertEqual(s.textPinFontSize, 20)
    }

    func testEmptyColorFormatsFallBackToDefault() throws {
        XCTAssertEqual(try decode(#"{"colorFormats": []}"#).colorFormats, [.rgb, .hex])
        XCTAssertEqual(try decode(#"{"colorFormats": ["hsv"]}"#).colorFormats, [.hsv])
        XCTAssertEqual(try decode(#"{"colorFormats": ["bogus"]}"#).colorFormats, [.rgb, .hex])
    }

    func testHotkeysDecoding() throws {
        // The object form of earlier macOS builds is still read.
        let s = try decode(#"{"hotkeys": {"capture": {"keyCode": 0, "modifiers": 3}}}"#)
        XCTAssertEqual(s.hotkey(for: .capture), KeyCombo(keyCode: 0, modifiers: [.command, .shift]))
        // An action missing from the object keeps its default (spec 05, 5.5).
        XCTAssertEqual(s.hotkey(for: .pin), .function(3))
        XCTAssertEqual(try decode(#"{"hotkeys": {}}"#).hotkeys, Settings.defaultHotkeys)
        XCTAssertEqual(try decode(#"{"hotkeys": 5}"#).hotkeys, Settings.defaultHotkeys)
    }

    func testNonObjectTopLevelThrows() {
        XCTAssertThrowsError(try decode("[]"))
        XCTAssertThrowsError(try decode("5"))
        XCTAssertThrowsError(try decode("null"))
        XCTAssertThrowsError(try decode(""))
        XCTAssertThrowsError(try decode("{not json"))
    }

    func testEncodedJSONUsesDocumentedKeys() throws {
        let data = try JSONEncoder().encode(Settings())
        let obj = try XCTUnwrap(try JSONSerialization.jsonObject(with: data) as? [String: Any])
        XCTAssertEqual(obj["version"] as? Int, 1)
        XCTAssertEqual(obj["maxHistoryRecords"] as? Int, 20)
        XCTAssertNotNil(obj["hotkeys"] as? [String: Any])
    }
}

final class SettingsStoreTests: XCTestCase {
    var dir: URL!

    override func setUpWithError() throws {
        dir = FileManager.default.temporaryDirectory.appendingPathComponent("ssx-tests-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
    }

    override func tearDownWithError() throws {
        try? FileManager.default.removeItem(at: dir)
    }

    func testLoadMissingFileGivesDefaults() throws {
        let store = SettingsStore(url: dir.appendingPathComponent("nope.json"))
        XCTAssertEqual(try store.load(), Settings())
    }

    func testSaveThenLoad() throws {
        let store = SettingsStore(url: dir.appendingPathComponent("settings.json"))
        var s = Settings()
        s.maxHistoryRecords = 123
        s.autoSave = true
        s.hotkeys["pin"] = KeyCombo(keyCode: 35, modifiers: [.command])
        try store.save(s)
        XCTAssertTrue(FileManager.default.fileExists(atPath: store.url.path))
        XCTAssertEqual(try store.load(), s)
    }

    func testSaveCreatesIntermediateDirectories() throws {
        let url = dir.appendingPathComponent("a/b/c/settings.json")
        let store = SettingsStore(url: url)
        try store.save(Settings())
        XCTAssertEqual(try store.load(), Settings())
    }

    func testSaveOverwrites() throws {
        let store = SettingsStore(url: dir.appendingPathComponent("s.json"))
        var s = Settings()
        s.maxHistoryRecords = 1
        try store.save(s)
        s.maxHistoryRecords = 2
        try store.save(s)
        XCTAssertEqual(try store.load().maxHistoryRecords, 2)
    }

    func testSavedFileIsValidDeterministicJSON() throws {
        let url = dir.appendingPathComponent("s.json")
        let store = SettingsStore(url: url)
        try store.save(Settings())
        let first = try Data(contentsOf: url)
        try store.save(Settings())
        XCTAssertEqual(first, try Data(contentsOf: url))
        XCTAssertNoThrow(try JSONSerialization.jsonObject(with: first))
    }

    func testLoadCorruptJSONThrows() throws {
        let url = dir.appendingPathComponent("bad.json")
        try Data("{ this is not json".utf8).write(to: url)
        XCTAssertThrowsError(try SettingsStore(url: url).load())
    }

    func testLoadEmptyFileThrows() throws {
        let url = dir.appendingPathComponent("empty.json")
        try Data().write(to: url)
        XCTAssertThrowsError(try SettingsStore(url: url).load())
    }

    func testLoadWrongTopLevelTypeThrows() throws {
        let url = dir.appendingPathComponent("arr.json")
        try Data("[1,2,3]".utf8).write(to: url)
        XCTAssertThrowsError(try SettingsStore(url: url).load())
    }

    func testCorruptFileIsNotOverwrittenByFailedLoad() throws {
        let url = dir.appendingPathComponent("bad.json")
        let bad = Data("garbage".utf8)
        try bad.write(to: url)
        _ = try? SettingsStore(url: url).load()
        XCTAssertEqual(try Data(contentsOf: url), bad)
    }

    func testLoadLenientFileOnDisk() throws {
        let url = dir.appendingPathComponent("lenient.json")
        try Data(#"{"maxHistoryAreas": 9999, "autoSave": "maybe"}"#.utf8).write(to: url)
        let s = try SettingsStore(url: url).load()
        XCTAssertEqual(s.maxHistoryAreas, 100)
        XCTAssertFalse(s.autoSave)
    }
}
