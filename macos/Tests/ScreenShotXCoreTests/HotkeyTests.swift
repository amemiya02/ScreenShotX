import XCTest

@testable import ScreenShotXCore

final class KeyComboTests: XCTestCase {
    func combo(_ code: UInt16, _ mods: KeyModifiers = []) -> KeyCombo { KeyCombo(keyCode: code, modifiers: mods) }

    // MARK: isSimple

    func testLoneLettersDigitsAndPunctuationAreSimple() {
        for code in [KeyCode.a, KeyCode.s, KeyCode.z, KeyCode.one, KeyCode.four, KeyCode.equal, KeyCode.minus, KeyCode.comma, KeyCode.period, KeyCode.grave, 29, 33, 30, 39, 41, 42, 44] {
            XCTAssertTrue(combo(code).isSimple, "\(code)")
        }
    }

    func testLoneArrowEscReturnAreSimple() {
        for code in [KeyCode.left, KeyCode.right, KeyCode.up, KeyCode.down, KeyCode.escape, KeyCode.returnKey, KeyCode.keypadEnter] {
            XCTAssertTrue(combo(code).isSimple, "\(code)")
        }
    }

    func testOtherCommonKeysAreSimple() {
        for code in [KeyCode.space, KeyCode.tab, KeyCode.delete] { XCTAssertTrue(combo(code).isSimple, "\(code)") }
    }

    func testLoneFunctionKeysAreNotSimple() {
        for n in 1...12 { XCTAssertFalse(KeyCombo.function(n).isSimple, "F\(n)") }
    }

    func testUnknownKeyCodeIsNotSimple() {
        XCTAssertFalse(combo(200).isSimple)
    }

    func testShiftPlusLetterDigitPunctuationIsSimple() {
        for code in [KeyCode.a, KeyCode.one, KeyCode.comma, KeyCode.period, KeyCode.minus, KeyCode.grave, KeyCode.z] {
            XCTAssertTrue(combo(code, [.shift]).isSimple, "\(code)")
        }
    }

    /// "Shift + arrow key, Shift + Esc and similar are not restricted" (spec 04, 4.2).
    func testShiftPlusArrowIsNotSimple() {
        for code in [KeyCode.left, KeyCode.right, KeyCode.up, KeyCode.down] {
            XCTAssertFalse(combo(code, [.shift]).isSimple, "shift+\(code)")
        }
    }

    func testShiftPlusEscIsNotSimple() {
        XCTAssertFalse(combo(KeyCode.escape, [.shift]).isSimple)
    }

    func testShiftPlusOtherSpecialKeysIsNotSimple() {
        XCTAssertFalse(combo(KeyCode.returnKey, [.shift]).isSimple)
        XCTAssertFalse(combo(KeyCode.tab, [.shift]).isSimple)
        XCTAssertFalse(combo(KeyCode.delete, [.shift]).isSimple)
        XCTAssertFalse(combo(KeyCode.keypadEnter, [.shift]).isSimple)
    }

    func testShiftPlusFunctionKeyIsNotSimple() {
        XCTAssertFalse(KeyCombo.function(3, modifiers: [.shift]).isSimple)
    }

    func testAnyOtherModifierMakesItNotSimple() {
        for mods: KeyModifiers in [[.command], [.option], [.control], [.command, .shift], [.shift, .option], [.shift, .control], [.command, .option, .control, .shift]] {
            XCTAssertFalse(combo(KeyCode.a, mods).isSimple, "\(mods)")
            XCTAssertFalse(combo(KeyCode.escape, mods).isSimple, "\(mods)")
            XCTAssertFalse(combo(KeyCode.left, mods).isSimple, "\(mods)")
            XCTAssertFalse(combo(KeyCode.one, mods).isSimple, "\(mods)")
        }
    }

    // MARK: displayString

    func testDisplayStringBasics() {
        XCTAssertEqual(combo(KeyCode.a, [.shift, .command]).displayString, "⇧⌘A")
        XCTAssertEqual(combo(KeyCode.a).displayString, "A")
        XCTAssertEqual(combo(KeyCode.a, [.command]).displayString, "⌘A")
        XCTAssertEqual(combo(KeyCode.s, [.control]).displayString, "⌃S")
        XCTAssertEqual(combo(KeyCode.s, [.option]).displayString, "⌥S")
        XCTAssertEqual(combo(KeyCode.s, [.shift]).displayString, "⇧S")
    }

    func testDisplayStringModifierOrderIsControlOptionShiftCommand() {
        XCTAssertEqual(combo(KeyCode.a, [.command, .shift, .option, .control]).displayString, "⌃⌥⇧⌘A")
        XCTAssertEqual(combo(KeyCode.a, [.control, .option, .shift, .command]).displayString, "⌃⌥⇧⌘A")
        XCTAssertEqual(combo(KeyCode.a, [.option, .command]).displayString, "⌥⌘A")
        XCTAssertEqual(combo(KeyCode.a, [.control, .shift]).displayString, "⌃⇧A")
    }

    func testDisplayStringFunctionKeys() {
        for n in 1...12 { XCTAssertEqual(KeyCombo.function(n).displayString, "F\(n)") }
        XCTAssertEqual(KeyCombo.function(1, modifiers: [.command]).displayString, "⌘F1")
        XCTAssertEqual(KeyCombo.function(3, modifiers: [.shift]).displayString, "⇧F3")
        XCTAssertEqual(KeyCombo.function(12, modifiers: [.control, .command]).displayString, "⌃⌘F12")
    }

    func testDisplayStringSpecialAndUnknownKeys() {
        XCTAssertEqual(combo(KeyCode.space).displayString, "Space")
        XCTAssertEqual(combo(KeyCode.left).displayString, "←")
        XCTAssertEqual(combo(KeyCode.right).displayString, "→")
        XCTAssertEqual(combo(KeyCode.up).displayString, "↑")
        XCTAssertEqual(combo(KeyCode.down).displayString, "↓")
        XCTAssertEqual(combo(KeyCode.returnKey).displayString, "↩")
        XCTAssertEqual(combo(KeyCode.escape).displayString, "⎋")
        XCTAssertEqual(combo(KeyCode.tab).displayString, "⇥")
        XCTAssertEqual(combo(KeyCode.delete).displayString, "⌫")
        XCTAssertEqual(combo(KeyCode.comma).displayString, ",")
        XCTAssertEqual(combo(200).displayString, "Key200")
        XCTAssertEqual(combo(200, [.command]).displayString, "⌘Key200")
    }

    // MARK: key codes and function keys

    func testFunctionKeyCodes() {
        let expected: [UInt16] = [122, 120, 99, 118, 96, 97, 98, 100, 101, 109, 103, 111]
        XCTAssertEqual(KeyCode.functionKeys, expected)
        for (i, code) in expected.enumerated() { XCTAssertEqual(KeyCombo.function(i + 1).keyCode, code) }
        XCTAssertEqual(Set(KeyCode.functionKeys).count, 12)
        XCTAssertEqual(KeyCombo.function(5, modifiers: [.option]).modifiers, [.option])
    }

    func testKeyNamesForCommonKeys() {
        XCTAssertEqual(KeyCode.name(for: KeyCode.a), "A")
        XCTAssertEqual(KeyCode.name(for: KeyCode.s), "S")
        XCTAssertEqual(KeyCode.name(for: KeyCode.z), "Z")
        XCTAssertEqual(KeyCode.name(for: KeyCode.c), "C")
        XCTAssertEqual(KeyCode.name(for: KeyCode.v), "V")
        XCTAssertEqual(KeyCode.name(for: KeyCode.w), "W")
        XCTAssertEqual(KeyCode.name(for: KeyCode.r), "R")
        XCTAssertEqual(KeyCode.name(for: KeyCode.t), "T")
        XCTAssertEqual(KeyCode.name(for: KeyCode.p), "P")
        XCTAssertEqual(KeyCode.name(for: KeyCode.one), "1")
        XCTAssertEqual(KeyCode.name(for: KeyCode.two), "2")
        XCTAssertEqual(KeyCode.name(for: KeyCode.three), "3")
        XCTAssertEqual(KeyCode.name(for: KeyCode.four), "4")
        XCTAssertEqual(KeyCode.name(for: KeyCode.equal), "=")
        XCTAssertEqual(KeyCode.name(for: KeyCode.minus), "-")
        XCTAssertEqual(KeyCode.name(for: KeyCode.period), ".")
        XCTAssertEqual(KeyCode.name(for: KeyCode.grave), "`")
        XCTAssertNil(KeyCode.name(for: 200))
    }

    func testLetterAndDigitNamesAreUniqueAndComplete() {
        // The ANSI letter and digit key codes.
        let letters: [UInt16: String] = [
            0: "A", 11: "B", 8: "C", 2: "D", 14: "E", 3: "F", 5: "G", 4: "H", 34: "I", 38: "J", 40: "K", 37: "L", 46: "M",
            45: "N", 31: "O", 35: "P", 12: "Q", 15: "R", 1: "S", 17: "T", 32: "U", 9: "V", 13: "W", 7: "X", 16: "Y", 6: "Z",
        ]
        for (code, name) in letters { XCTAssertEqual(KeyCode.name(for: code), name, "\(code)") }
        let digits: [UInt16: String] = [29: "0", 18: "1", 19: "2", 20: "3", 21: "4", 23: "5", 22: "6", 26: "7", 28: "8", 25: "9"]
        for (code, name) in digits { XCTAssertEqual(KeyCode.name(for: code), name, "\(code)") }
    }

    // MARK: modifiers and Codable

    func testModifierRawValuesAreStable() {
        XCTAssertEqual(KeyModifiers.command.rawValue, 1)
        XCTAssertEqual(KeyModifiers.shift.rawValue, 2)
        XCTAssertEqual(KeyModifiers.option.rawValue, 4)
        XCTAssertEqual(KeyModifiers.control.rawValue, 8)
    }

    func testCodableRoundTrip() throws {
        for c in [combo(0), KeyCombo.function(1, modifiers: [.command]), combo(KeyCode.a, [.command, .shift, .option, .control]), combo(65535)] {
            let data = try JSONEncoder().encode(c)
            XCTAssertEqual(try JSONDecoder().decode(KeyCombo.self, from: data), c)
        }
    }

    func testHashableAndEquatable() {
        XCTAssertEqual(combo(1, [.shift]), combo(1, [.shift]))
        XCTAssertNotEqual(combo(1, [.shift]), combo(1))
        XCTAssertNotEqual(combo(1), combo(2))
        XCTAssertEqual(Set([combo(1), combo(1), combo(2)]).count, 2)
    }
}

final class HotkeyActionTests: XCTestCase {
    func testDefaults() {
        XCTAssertEqual(HotkeyAction.capture.defaultCombo, KeyCombo(keyCode: 122))
        XCTAssertEqual(HotkeyAction.captureAndCopy.defaultCombo, KeyCombo(keyCode: 122, modifiers: [.command]))
        XCTAssertEqual(HotkeyAction.pin.defaultCombo, KeyCombo(keyCode: 99))
        XCTAssertEqual(HotkeyAction.togglePins.defaultCombo, KeyCombo(keyCode: 99, modifiers: [.shift]))
        XCTAssertNil(HotkeyAction.toggleClickThrough.defaultCombo)
    }

    func testDefaultDisplayStrings() {
        XCTAssertEqual(HotkeyAction.capture.defaultCombo?.displayString, "F1")
        XCTAssertEqual(HotkeyAction.captureAndCopy.defaultCombo?.displayString, "⌘F1")
        XCTAssertEqual(HotkeyAction.pin.defaultCombo?.displayString, "F3")
        XCTAssertEqual(HotkeyAction.togglePins.defaultCombo?.displayString, "⇧F3")
    }

    func testDefaultsAreDistinctAndNotSimple() {
        let combos = HotkeyAction.allCases.compactMap(\.defaultCombo)
        XCTAssertEqual(Set(combos).count, combos.count)
        for c in combos { XCTAssertFalse(c.isSimple, c.displayString) }
    }

    func testRawValuesAreStableBecauseTheyAreSettingsKeys() {
        XCTAssertEqual(HotkeyAction.capture.rawValue, "capture")
        XCTAssertEqual(HotkeyAction.captureAndCopy.rawValue, "captureAndCopy")
        XCTAssertEqual(HotkeyAction.pin.rawValue, "pin")
        XCTAssertEqual(HotkeyAction.togglePins.rawValue, "togglePins")
        XCTAssertEqual(HotkeyAction.toggleClickThrough.rawValue, "toggleClickThrough")
        XCTAssertEqual(HotkeyAction.customCapture.rawValue, "customCapture")
        XCTAssertEqual(HotkeyAction.switchGroup.rawValue, "switchGroup")
        XCTAssertEqual(HotkeyAction.allCases.count, 7)
    }

    func testCodable() throws {
        for a in HotkeyAction.allCases {
            XCTAssertEqual(try JSONDecoder().decode(HotkeyAction.self, from: JSONEncoder().encode(a)), a)
        }
        XCTAssertThrowsError(try JSONDecoder().decode(HotkeyAction.self, from: Data("\"bogus\"".utf8)))
    }
}
