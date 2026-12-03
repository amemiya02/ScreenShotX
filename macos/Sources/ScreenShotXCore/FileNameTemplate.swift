import Foundation

/// File name templates for saved images (spec 05, 5.3).
///
/// A template is literal text with two kinds of placeholders:
/// - `$pattern$`: a date pattern, e.g. `$yyyy-MM-dd_HH-mm-ss$`
/// - `%title%`: the title of the window that was active when capturing
///
/// Example: `ScreenShotX_$yyyy-MM-dd_HH-mm-ss$.png`
public struct FileNameTemplate: Equatable, Sendable {
    public static let defaultTemplate = "ScreenShotX_$yyyy-MM-dd_HH-mm-ss$.png"

    public let raw: String

    public init(_ raw: String) {
        self.raw = raw
    }

    public func render(
        date: Date,
        windowTitle: String? = nil,
        timeZone: TimeZone = .current,
        locale: Locale = Locale(identifier: "en_US_POSIX")
    ) -> String {
        var output = ""
        var remainder = Substring(raw)
        while let open = remainder.firstIndex(of: "$") {
            output += remainder[..<open]
            let afterOpen = remainder.index(after: open)
            guard let close = remainder[afterOpen...].firstIndex(of: "$") else {
                // Unbalanced `$`: keep the rest as literal text.
                output += remainder[open...]
                remainder = ""
                break
            }
            let pattern = String(remainder[afterOpen..<close])
            let formatter = DateFormatter()
            formatter.locale = locale
            formatter.timeZone = timeZone
            formatter.dateFormat = pattern
            output += formatter.string(from: date)
            remainder = remainder[remainder.index(after: close)...]
        }
        output += remainder
        output = output.replacingOccurrences(of: "%title%", with: Self.sanitize(windowTitle ?? ""))
        return output
    }

    /// Removes characters that cannot appear in a file name on macOS or
    /// Windows, so templates behave the same on both platforms.
    public static func sanitize(_ component: String) -> String {
        let forbidden = CharacterSet(charactersIn: "/\\:*?\"<>|").union(.controlCharacters).union(.newlines)
        let cleaned = component.unicodeScalars.filter { !forbidden.contains($0) }
        let result = String(String.UnicodeScalarView(cleaned)).trimmingCharacters(in: .whitespaces)
        return String(result.prefix(120))
    }

    /// The extension of the rendered name, lowercased, without the dot.
    public var fileExtension: String? {
        guard let dot = raw.lastIndex(of: "."), dot != raw.startIndex else { return nil }
        let ext = raw[raw.index(after: dot)...]
        guard !ext.isEmpty, ext.allSatisfy({ $0.isLetter || $0.isNumber }) else { return nil }
        return ext.lowercased()
    }

    /// Returns a name that does not collide with `exists`, by appending
    /// ` (2)`, ` (3)`, ... before the extension.
    public static func uniqued(_ name: String, exists: (String) -> Bool) -> String {
        guard exists(name) else { return name }
        let url = URL(fileURLWithPath: name)
        let ext = url.pathExtension
        let stem = ext.isEmpty ? name : String(name.dropLast(ext.count + 1))
        var index = 2
        while true {
            let candidate = ext.isEmpty ? "\(stem) (\(index))" : "\(stem) (\(index)).\(ext)"
            if !exists(candidate) { return candidate }
            index += 1
        }
    }
}
