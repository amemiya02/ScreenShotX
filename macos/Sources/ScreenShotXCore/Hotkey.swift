import Foundation

/// Modifier keys of a shortcut, independent of AppKit and Carbon.
public struct KeyModifiers: OptionSet, Hashable, Codable, Sendable {
    public let rawValue: Int
    public init(rawValue: Int) { self.rawValue = rawValue }

    public static let command = KeyModifiers(rawValue: 1 << 0)
    public static let shift = KeyModifiers(rawValue: 1 << 1)
    public static let option = KeyModifiers(rawValue: 1 << 2)
    public static let control = KeyModifiers(rawValue: 1 << 3)
}

/// A key plus modifiers. `keyCode` is the macOS virtual key code, which
/// identifies a physical key, so shortcuts keep working on non-US layouts
/// (spec 04, 4.2).
public struct KeyCombo: Hashable, Codable, Sendable {
    public var keyCode: UInt16
    public var modifiers: KeyModifiers

    public init(keyCode: UInt16, modifiers: KeyModifiers = []) {
        self.keyCode = keyCode
        self.modifiers = modifiers
    }

    /// Function keys F1...F12 by number. Numbers outside that range are
    /// clamped to it.
    public static func function(_ number: Int, modifiers: KeyModifiers = []) -> KeyCombo {
        let index = min(max(number, 1), KeyCode.functionKeys.count) - 1
        return KeyCombo(keyCode: KeyCode.functionKeys[index], modifiers: modifiers)
    }

    /// "Simple" keys must not be used as global hotkeys unless the user opts
    /// in, because they would swallow ordinary typing: a lone letter, digit,
    /// punctuation, arrow, Esc or Return, or Shift plus a letter, digit or
    /// punctuation (spec 04, 4.2).
    public var isSimple: Bool {
        // A letter, digit or punctuation key. Arrows, Esc, Return and the like
        // also have one-character display names, but those are symbols.
        let printable =
            KeyCode.name(for: keyCode).map { name in
                name.count == 1 && name.unicodeScalars.allSatisfy { $0.isASCII }
            } ?? false
        if modifiers.isEmpty {
            return printable || KeyCode.plainSpecialKeys.contains(keyCode)
        }
        if modifiers == [.shift] { return printable }
        return false
    }

    /// Human-readable form in the macOS convention, e.g. `⇧⌘A`.
    public var displayString: String {
        var text = ""
        if modifiers.contains(.control) { text += "⌃" }
        if modifiers.contains(.option) { text += "⌥" }
        if modifiers.contains(.shift) { text += "⇧" }
        if modifiers.contains(.command) { text += "⌘" }
        return text + (KeyCode.name(for: keyCode) ?? "Key\(keyCode)")
    }
}

/// macOS virtual key codes used by the app.
public enum KeyCode {
    public static let a: UInt16 = 0
    public static let s: UInt16 = 1
    public static let d: UInt16 = 2
    public static let z: UInt16 = 6
    public static let c: UInt16 = 8
    public static let v: UInt16 = 9
    public static let w: UInt16 = 13
    public static let r: UInt16 = 15
    public static let y: UInt16 = 16
    public static let t: UInt16 = 17
    public static let one: UInt16 = 18
    public static let two: UInt16 = 19
    public static let three: UInt16 = 20
    public static let four: UInt16 = 21
    public static let equal: UInt16 = 24
    public static let minus: UInt16 = 27
    public static let p: UInt16 = 35
    public static let returnKey: UInt16 = 36
    public static let comma: UInt16 = 43
    public static let period: UInt16 = 47
    public static let tab: UInt16 = 48
    public static let space: UInt16 = 49
    public static let grave: UInt16 = 50
    public static let delete: UInt16 = 51
    public static let escape: UInt16 = 53
    public static let keypadEnter: UInt16 = 76
    public static let left: UInt16 = 123
    public static let right: UInt16 = 124
    public static let down: UInt16 = 125
    public static let up: UInt16 = 126

    public static let functionKeys: [UInt16] = [122, 120, 99, 118, 96, 97, 98, 100, 101, 109, 103, 111]

    static let plainSpecialKeys: Set<UInt16> = [returnKey, keypadEnter, escape, left, right, down, up, space, tab, delete]

    private static let names: [UInt16: String] = {
        var map: [UInt16: String] = [
            0: "A", 1: "S", 2: "D", 3: "F", 4: "H", 5: "G", 6: "Z", 7: "X", 8: "C", 9: "V",
            11: "B", 12: "Q", 13: "W", 14: "E", 15: "R", 16: "Y", 17: "T",
            18: "1", 19: "2", 20: "3", 21: "4", 22: "6", 23: "5", 24: "=", 25: "9", 26: "7",
            27: "-", 28: "8", 29: "0", 30: "]", 31: "O", 32: "U", 33: "[", 34: "I", 35: "P",
            37: "L", 38: "J", 39: "'", 40: "K", 41: ";", 42: "\\", 43: ",", 44: "/", 45: "N",
            46: "M", 47: ".", 50: "`",
            36: "↩", 48: "⇥", 49: "Space", 51: "⌫", 53: "⎋", 76: "⌤",
            123: "←", 124: "→", 125: "↓", 126: "↑",
        ]
        for (index, code) in functionKeys.enumerated() { map[code] = "F\(index + 1)" }
        return map
    }()

    public static func name(for keyCode: UInt16) -> String? { names[keyCode] }
}

/// The commands that can have a global hotkey.
public enum HotkeyAction: String, CaseIterable, Codable, Sendable {
    case capture
    case captureAndCopy
    case pin
    case togglePins
    case toggleClickThrough

    /// Defaults follow the reference product on macOS (spec 04, 4.2).
    public var defaultCombo: KeyCombo? {
        switch self {
        case .capture: return .function(1)
        case .captureAndCopy: return .function(1, modifiers: [.command])
        case .pin: return .function(3)
        case .togglePins: return .function(3, modifiers: [.shift])
        case .toggleClickThrough: return nil
        }
    }
}
