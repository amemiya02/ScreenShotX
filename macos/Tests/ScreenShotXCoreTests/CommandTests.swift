import CoreGraphics
import XCTest

@testable import ScreenShotXCore

final class CommandParserTests: XCTestCase {
    func parse(_ args: String...) throws -> Command { try CommandParser.parse(args) }

    func assertParseError(_ args: [String], file: StaticString = #filePath, line: UInt = #line) {
        XCTAssertThrowsError(try CommandParser.parse(args), "\(args)", file: file, line: line) { error in
            XCTAssertTrue(error is CommandParseError, "\(error)", file: file, line: line)
        }
    }

    func capture(_ args: String...) throws -> CaptureRequest {
        guard case .capture(let request) = try CommandParser.parse(["capture"] + args) else {
            XCTFail("not a capture")
            return CaptureRequest()
        }
        return request
    }

    // MARK: simple commands

    func testSimpleCommands() throws {
        XCTAssertEqual(try parse("show-pins"), .showPins)
        XCTAssertEqual(try parse("hide-pins"), .hidePins)
        XCTAssertEqual(try parse("toggle-pins"), .togglePins)
        XCTAssertEqual(try parse("clear-group"), .clearGroup)
        XCTAssertEqual(try parse("clear-history"), .clearHistory)
        XCTAssertEqual(try parse("enable-hotkeys"), .setHotkeysEnabled(true))
        XCTAssertEqual(try parse("disable-hotkeys"), .setHotkeysEnabled(false))
        XCTAssertEqual(try parse("toggle-hotkeys"), .setHotkeysEnabled(nil))
        XCTAssertEqual(try parse("preferences"), .openPreferences)
        XCTAssertEqual(try parse("quit"), .quit)
    }

    func testSimpleCommandsRejectExtraArguments() {
        for name in ["show-pins", "hide-pins", "toggle-pins", "clear-group", "clear-history", "enable-hotkeys", "disable-hotkeys", "toggle-hotkeys", "preferences", "quit"] {
            assertParseError([name, "extra"])
            assertParseError([name, "--force"])
        }
    }

    func testEmptyAndUnknownCommand() {
        assertParseError([])
        assertParseError([""])
        assertParseError(["bogus"])
        assertParseError(["Capture"])  // case sensitive
        assertParseError(["--capture"])
        assertParseError(["capture-all"])
    }

    // MARK: capture

    func testBareCapture() throws {
        XCTAssertEqual(try parse("capture"), .capture(CaptureRequest()))
        let r = try capture()
        XCTAssertEqual(r.region, .interactive)
        XCTAssertEqual(r.delay, 0)
        XCTAssertEqual(r.outputs, [])
    }

    func testAreaOption() throws {
        XCTAssertEqual(try capture("--area", "10", "20", "300", "400").region, .area(CGRect(x: 10, y: 20, width: 300, height: 400)))
        // Negative origin: a display to the left of the main one.
        XCTAssertEqual(try capture("--area", "-1920", "-50", "100", "100").region, .area(CGRect(x: -1920, y: -50, width: 100, height: 100)))
        XCTAssertEqual(try capture("--area", "0.5", "1.5", "2.5", "3.5").region, .area(CGRect(x: 0.5, y: 1.5, width: 2.5, height: 3.5)))
        XCTAssertEqual(try capture("--area", "0", "0", "1", "1").region, .area(CGRect(x: 0, y: 0, width: 1, height: 1)))
    }

    func testAreaErrors() {
        assertParseError(["capture", "--area"])
        assertParseError(["capture", "--area", "1", "2", "3"])
        assertParseError(["capture", "--area", "1", "2", "3", "x"])
        assertParseError(["capture", "--area", "a", "2", "3", "4"])
        assertParseError(["capture", "--area", "1", "2", "0", "4"])
        assertParseError(["capture", "--area", "1", "2", "3", "0"])
        assertParseError(["capture", "--area", "1", "2", "-3", "4"])
        assertParseError(["capture", "--area", "1", "2", "0.5", "4"])
        assertParseError(["capture", "--area", "nan", "2", "3", "4"])
        assertParseError(["capture", "--area", "inf", "2", "3", "4"])
        assertParseError(["capture", "--area", "1", "2", "3", "--full"])
        assertParseError(["capture", "--area", "1,2,3,4"])
    }

    func testSizeOption() throws {
        XCTAssertEqual(try capture("--size", "640", "480").region, .size(CGSize(width: 640, height: 480)))
        XCTAssertEqual(try capture("--size", "1", "1").region, .size(CGSize(width: 1, height: 1)))
        assertParseError(["capture", "--size"])
        assertParseError(["capture", "--size", "640"])
        assertParseError(["capture", "--size", "0", "480"])
        assertParseError(["capture", "--size", "640", "0"])
        assertParseError(["capture", "--size", "-1", "480"])
        assertParseError(["capture", "--size", "640", "abc"])
        assertParseError(["capture", "--size", "640x480"])
    }

    func testRegionFlags() throws {
        XCTAssertEqual(try capture("--full").region, .full)
        XCTAssertEqual(try capture("--screen").region, .activeScreen)
        XCTAssertEqual(try capture("--last").region, .last)
    }

    func testRegionOptionsConflict() {
        let options: [[String]] = [["--full"], ["--screen"], ["--last"], ["--area", "1", "2", "3", "4"], ["--size", "5", "6"]]
        for a in options {
            for b in options {
                assertParseError(["capture"] + a + b)
            }
        }
    }

    func testDelay() throws {
        XCTAssertEqual(try capture("--delay", "3").delay, 3)
        XCTAssertEqual(try capture("--delay", "0.5").delay, 0.5)
        XCTAssertEqual(try capture("--delay", "0").delay, 0)
        XCTAssertEqual(try capture("--delay", "3600").delay, 3600)
        assertParseError(["capture", "--delay"])
        assertParseError(["capture", "--delay", "-1"])
        assertParseError(["capture", "--delay", "3600.5"])
        assertParseError(["capture", "--delay", "abc"])
        assertParseError(["capture", "--delay", "inf"])
        assertParseError(["capture", "--delay", "nan"])
        assertParseError(["capture", "--delay", ""])
        assertParseError(["capture", "--delay", "--full"])
    }

    func testDelayCombinesWithRegionInAnyOrder() throws {
        let a = try capture("--delay", "2", "--full")
        let b = try capture("--full", "--delay", "2")
        XCTAssertEqual(a, b)
        XCTAssertEqual(a.region, .full)
        XCTAssertEqual(a.delay, 2)
    }

    func testOutputTargets() throws {
        XCTAssertEqual(try capture("-o", "clipboard").outputs, [.clipboard])
        XCTAssertEqual(try capture("--output", "clipboard").outputs, [.clipboard])
        XCTAssertEqual(try capture("-o", "pin").outputs, [.pin])
        XCTAssertEqual(try capture("-o", "quick-save").outputs, [.quickSave])
        XCTAssertEqual(try capture("-o", "file-dialog").outputs, [.fileDialog])
        XCTAssertEqual(try capture("-o", "file:/tmp/a.png").outputs, [.file("/tmp/a.png")])
    }

    func testOutputListWithSemicolons() throws {
        XCTAssertEqual(try capture("-o", "clipboard;pin").outputs, [.clipboard, .pin])
        XCTAssertEqual(try capture("-o", "pin;clipboard;quick-save;file-dialog;file:/x.png").outputs,
                       [.pin, .clipboard, .quickSave, .fileDialog, .file("/x.png")])
        XCTAssertEqual(try capture("-o", "clipboard;").outputs, [.clipboard])
    }

    func testRepeatedOutputOptionsAccumulate() throws {
        XCTAssertEqual(try capture("-o", "clipboard", "--output", "pin", "-o", "quick-save").outputs, [.clipboard, .pin, .quickSave])
    }

    func testFileOutputWithColonsAndSpaces() throws {
        XCTAssertEqual(try capture("-o", "file:/tmp/my shots/a b.png").outputs, [.file("/tmp/my shots/a b.png")])
        XCTAssertEqual(try capture("-o", "file:C:\\Users\\me\\a.png").outputs, [.file("C:\\Users\\me\\a.png")])
        XCTAssertEqual(try capture("-o", "file:/tmp/a:b:c.png").outputs, [.file("/tmp/a:b:c.png")])
        XCTAssertEqual(try capture("-o", "file:file:x").outputs, [.file("file:x")])
        XCTAssertEqual(try capture("-o", "file:~/Desktop/shot.png").outputs, [.file("~/Desktop/shot.png")])
        XCTAssertEqual(try capture("-o", "file:relative/path.png;clipboard").outputs, [.file("relative/path.png"), .clipboard])
        XCTAssertEqual(try capture("-o", "file:$yyyy$.png").outputs, [.file("$yyyy$.png")])
        XCTAssertEqual(try capture("-o", "file: lead.png").outputs, [.file(" lead.png")])
    }

    func testOutputErrors() {
        assertParseError(["capture", "-o"])
        assertParseError(["capture", "--output"])
        assertParseError(["capture", "-o", "bogus"])
        assertParseError(["capture", "-o", "Clipboard"])
        assertParseError(["capture", "-o", "clipboard;bogus"])
        assertParseError(["capture", "-o", "file:"])
        assertParseError(["capture", "-o", "file"])
        assertParseError(["capture", "-o", "clipboard,pin"])
        assertParseError(["capture", "-o", "clipboard; pin"])
        assertParseError(["capture", "-o", "quick_save"])
    }

    func testUnknownCaptureOptions() {
        assertParseError(["capture", "--bogus"])
        assertParseError(["capture", "-x"])
        assertParseError(["capture", "full"])
        assertParseError(["capture", "--full", "--bogus"])
        assertParseError(["capture", "--Full"])
        assertParseError(["capture", "-d", "3"])
    }

    func testFullCombination() throws {
        let r = try capture("--area", "1", "2", "3", "4", "--delay", "1.5", "-o", "file:/a.png;clipboard")
        XCTAssertEqual(r, CaptureRequest(region: .area(CGRect(x: 1, y: 2, width: 3, height: 4)), delay: 1.5, outputs: [.file("/a.png"), .clipboard]))
    }

    // MARK: pin

    func pin(_ args: String...) throws -> PinRequest {
        guard case .pin(let request) = try CommandParser.parse(["pin"] + args) else {
            XCTFail("not a pin")
            return PinRequest()
        }
        return request
    }

    func testBarePin() throws {
        XCTAssertEqual(try parse("pin"), .pin(PinRequest()))
        XCTAssertEqual(try pin().source, .clipboard)
        XCTAssertNil(try pin().position)
    }

    func testPinText() throws {
        XCTAssertEqual(try pin("--text", "hello world").source, .text("hello world"))
        XCTAssertEqual(try pin("--text", "").source, .text(""))
        XCTAssertEqual(try pin("--text", "--file").source, .text("--file"))
        assertParseError(["pin", "--text"])
    }

    func testPinFiles() throws {
        XCTAssertEqual(try pin("--file", "a.png").source, .files(["a.png"]))
        XCTAssertEqual(try pin("--file", "a.png", "b c.png", "/x/y.jpg").source, .files(["a.png", "b c.png", "/x/y.jpg"]))
        assertParseError(["pin", "--file"])
        assertParseError(["pin", "--file", "--pos", "1", "2"])
    }

    func testPinPosition() throws {
        XCTAssertEqual(try pin("--pos", "10", "20").position, CGPoint(x: 10, y: 20))
        XCTAssertEqual(try pin("--pos", "-1920", "-5.5").position, CGPoint(x: -1920, y: -5.5))
        assertParseError(["pin", "--pos"])
        assertParseError(["pin", "--pos", "1"])
        assertParseError(["pin", "--pos", "1", "b"])
        assertParseError(["pin", "--pos", "inf", "1"])
    }

    func testPinFilesFollowedByPosition() throws {
        let r = try pin("--file", "a.png", "b.png", "--pos", "5", "6")
        XCTAssertEqual(r.source, .files(["a.png", "b.png"]))
        XCTAssertEqual(r.position, CGPoint(x: 5, y: 6))
        let r2 = try pin("--pos", "5", "6", "--file", "a.png")
        XCTAssertEqual(r2.source, .files(["a.png"]))
        XCTAssertEqual(r2.position, CGPoint(x: 5, y: 6))
    }

    func testPinSourceConflicts() {
        assertParseError(["pin", "--text", "a", "--file", "b.png"])
        assertParseError(["pin", "--file", "b.png", "--text", "a"])
        assertParseError(["pin", "--text", "a", "--text", "b"])
        assertParseError(["pin", "--file", "a.png", "--file", "b.png"])
    }

    func testPinUnknownOptions() {
        assertParseError(["pin", "--bogus"])
        assertParseError(["pin", "stray"])
        assertParseError(["pin", "--text", "a", "stray"])
    }

    func testUsageMentionsEveryCommand() {
        for word in ["capture", "pin", "show-pins", "hide-pins", "toggle-pins", "clear-group", "clear-history", "enable-hotkeys", "disable-hotkeys", "toggle-hotkeys", "preferences", "quit", "--area", "--size", "--full", "--screen", "--last", "--delay", "--output", "--text", "--file", "--pos"] {
            XCTAssertTrue(CommandParser.usage.contains(word), word)
        }
    }

    func testParseErrorDescription() {
        XCTAssertEqual(CommandParseError("x").description, "x")
        XCTAssertEqual(CommandParseError("x"), CommandParseError("x"))
        do {
            _ = try CommandParser.parse(["nope"])
            XCTFail()
        } catch let e as CommandParseError {
            XCTAssertTrue(e.message.contains("nope"))
        } catch { XCTFail() }
    }
}

final class CaptureRequestTests: XCTestCase {
    func testIsSilent() {
        let out: [CaptureRequest.Output] = [.clipboard]
        XCTAssertFalse(CaptureRequest().isSilent)
        XCTAssertFalse(CaptureRequest(region: .interactive, outputs: out).isSilent)
        XCTAssertFalse(CaptureRequest(region: .full, outputs: []).isSilent)
        XCTAssertFalse(CaptureRequest(region: .area(CGRect(x: 0, y: 0, width: 5, height: 5)), outputs: []).isSilent)
        XCTAssertTrue(CaptureRequest(region: .full, outputs: out).isSilent)
        XCTAssertTrue(CaptureRequest(region: .activeScreen, outputs: out).isSilent)
        XCTAssertTrue(CaptureRequest(region: .last, outputs: out).isSilent)
        XCTAssertTrue(CaptureRequest(region: .area(CGRect(x: 0, y: 0, width: 5, height: 5)), outputs: [.pin]).isSilent)
    }

    /// A given size is one of the preset selections; with an output target it
    /// completes without any UI (spec 01, 1.1 and spec 04, 4.4).
    func testSizePresetWithOutputIsSilent() {
        XCTAssertTrue(CaptureRequest(region: .size(CGSize(width: 100, height: 100)), outputs: [.clipboard]).isSilent)
        XCTAssertFalse(CaptureRequest(region: .size(CGSize(width: 100, height: 100)), outputs: []).isSilent)
    }

    func testOrderedOutputsFixedOrder() {
        let all: [CaptureRequest.Output] = [.pin, .clipboard, .quickSave, .fileDialog, .file("/a")]
        let expected: [CaptureRequest.Output] = [.file("/a"), .fileDialog, .quickSave, .clipboard, .pin]
        XCTAssertEqual(CaptureRequest(outputs: all).orderedOutputs, expected)
        XCTAssertEqual(CaptureRequest(outputs: all.reversed()).orderedOutputs, expected)
        XCTAssertEqual(CaptureRequest(outputs: [.clipboard, .file("/a"), .pin, .quickSave, .fileDialog]).orderedOutputs, expected)
    }

    func testOrderedOutputsDeduplicates() {
        XCTAssertEqual(CaptureRequest(outputs: [.clipboard, .clipboard, .pin, .clipboard]).orderedOutputs, [.clipboard, .pin])
        XCTAssertEqual(CaptureRequest(outputs: [.file("/a"), .file("/a")]).orderedOutputs, [.file("/a")])
    }

    func testOrderedOutputsKeepsDistinctFilesInGivenOrder() {
        XCTAssertEqual(
            CaptureRequest(outputs: [.pin, .file("/b"), .file("/a"), .clipboard]).orderedOutputs,
            [.file("/b"), .file("/a"), .clipboard, .pin])
    }

    func testOrderedOutputsEmptyAndDoesNotMutate() {
        XCTAssertEqual(CaptureRequest().orderedOutputs, [])
        let r = CaptureRequest(outputs: [.pin, .clipboard])
        _ = r.orderedOutputs
        XCTAssertEqual(r.outputs, [.pin, .clipboard])
    }

    func testDefaults() {
        let r = CaptureRequest()
        XCTAssertEqual(r.region, .interactive)
        XCTAssertEqual(r.delay, 0)
        XCTAssertTrue(r.outputs.isEmpty)
        let p = PinRequest()
        XCTAssertEqual(p.source, .clipboard)
        XCTAssertNil(p.position)
    }
}

final class CommandCodableTests: XCTestCase {
    func roundTrip(_ command: Command, file: StaticString = #filePath, line: UInt = #line) throws {
        let data = try JSONEncoder().encode(command)
        let back = try JSONDecoder().decode(Command.self, from: data)
        XCTAssertEqual(back, command, file: file, line: line)
    }

    func testRoundTripEveryCase() throws {
        let commands: [Command] = [
            .capture(CaptureRequest()),
            .capture(CaptureRequest(region: .area(CGRect(x: -10, y: 5, width: 300, height: 200)), delay: 1.5, outputs: [.clipboard, .file("/a b:c.png"), .pin, .quickSave, .fileDialog])),
            .capture(CaptureRequest(region: .size(CGSize(width: 10, height: 20)))),
            .capture(CaptureRequest(region: .full)),
            .capture(CaptureRequest(region: .activeScreen)),
            .capture(CaptureRequest(region: .last, delay: 3600)),
            .pin(PinRequest()),
            .pin(PinRequest(source: .text("héllo \"quoted\" \n 日本"), position: CGPoint(x: 1, y: -2))),
            .pin(PinRequest(source: .files(["a.png", "b c.png"]), position: nil)),
            .pin(PinRequest(source: .files([]), position: nil)),
            .showPins, .hidePins, .togglePins, .clearGroup, .clearHistory,
            .setHotkeysEnabled(true), .setHotkeysEnabled(false), .setHotkeysEnabled(nil),
            .openPreferences, .quit,
        ]
        for command in commands { try roundTrip(command) }
    }

    func testDifferentCommandsEncodeDifferently() throws {
        let a = try JSONEncoder().encode(Command.setHotkeysEnabled(true))
        let b = try JSONEncoder().encode(Command.setHotkeysEnabled(false))
        let c = try JSONEncoder().encode(Command.setHotkeysEnabled(nil))
        XCTAssertNotEqual(a, b)
        XCTAssertNotEqual(a, c)
        XCTAssertNotEqual(b, c)
    }

    func testDecodingGarbageThrows() {
        XCTAssertThrowsError(try JSONDecoder().decode(Command.self, from: Data("{}".utf8)))
        XCTAssertThrowsError(try JSONDecoder().decode(Command.self, from: Data("\"quit\"".utf8)))
        XCTAssertThrowsError(try JSONDecoder().decode(Command.self, from: Data("[1,2]".utf8)))
        XCTAssertThrowsError(try JSONDecoder().decode(Command.self, from: Data()))
    }

    func testParsedCommandSurvivesRoundTrip() throws {
        let parsed = try CommandParser.parse(["capture", "--area", "1", "2", "3", "4", "-o", "file:/x y/z:1.png;pin"])
        try roundTrip(parsed)
    }
}
