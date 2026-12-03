import CoreGraphics
import Foundation

/// Every feature is a command. Global hotkeys, the status menu and the command
/// line all dispatch the same values (spec 04, 4.1).
public enum Command: Equatable, Codable, Sendable {
    case capture(CaptureRequest)
    case pin(PinRequest)
    case showPins
    case hidePins
    case togglePins
    case clearGroup
    case clearHistory
    case setHotkeysEnabled(Bool?)  // nil toggles
    case openPreferences
    case quit
    /// A blank screen to draw on (spec 01, 1.9).
    case whiteboard
    /// The dialog that asks for a region and a delay (spec 01, 1.1).
    case customCapture
    case group(GroupCommand)
    /// Toggles click-through for the pin under the pointer, or turns it off
    /// everywhere when there is none (spec 03, 3.3). `false` always turns it
    /// off for every pin.
    case clickThrough(Bool?)
    case restoreOffscreenPins
    case checkForUpdates
}

extension Command {
    /// The command with relative file paths made absolute against `base`.
    /// A second process hands its command to the running app, whose working
    /// directory is not the caller's (spec 04, 4.7).
    public func resolvingPaths(relativeTo base: String) -> Command {
        func absolute(_ path: String) -> String {
            if path.hasPrefix("/") || path.hasPrefix("~") { return path }
            return URL(fileURLWithPath: path, relativeTo: URL(fileURLWithPath: base, isDirectory: true))
                .standardizedFileURL.path
        }
        switch self {
        case .capture(var request):
            request.outputs = request.outputs.map {
                if case .file(let path) = $0 { return .file(absolute(path)) }
                return $0
            }
            return .capture(request)
        case .pin(var request):
            if case .files(let paths) = request.source { request.source = .files(paths.map(absolute)) }
            return .pin(request)
        default:
            return self
        }
    }
}

public enum GroupCommand: Equatable, Codable, Sendable {
    case create(String)
    case switchTo(String)
    case next
    case close(String)
    case rename(String, String)
}

public struct CaptureRequest: Equatable, Codable, Sendable {
    public enum Region: Equatable, Codable, Sendable {
        /// Let the user choose.
        case interactive
        /// A rectangle in global top-left-origin points.
        case area(CGRect)
        /// A fixed size centred on the pointer.
        case size(CGSize)
        /// All displays.
        case full
        /// The display under the pointer.
        case activeScreen
        /// The region of the last successful capture.
        case last
        /// The front window of the active application.
        case activeWindow
    }

    public enum Output: Equatable, Codable, Sendable {
        case clipboard
        case pin
        case quickSave
        case fileDialog
        case file(String)
        /// Recognize the text and codes in the region and copy them as text.
        case ocr
        case print
    }

    public var region: Region
    public var delay: TimeInterval
    /// Empty means "show the toolbar and let the user decide".
    public var outputs: [Output]

    public init(region: Region = .interactive, delay: TimeInterval = 0, outputs: [Output] = []) {
        self.region = region
        self.delay = delay
        self.outputs = outputs
    }

    /// A request that needs no interaction at all.
    public var isSilent: Bool {
        // Every preset region is fully determined without the user, including
        // a fixed size, which is centred on the pointer.
        if case .interactive = region { return false }
        return !outputs.isEmpty
    }

    /// Outputs always run in this order, whatever order they were written in
    /// (spec 01, 1.11).
    public var orderedOutputs: [Output] {
        func rank(_ output: Output) -> Int {
            switch output {
            case .file: return 0
            case .fileDialog: return 1
            case .print: return 2
            case .quickSave: return 3
            case .clipboard: return 4
            // After the image copy, so the recognized text is what stays on
            // the clipboard when both are asked for.
            case .ocr: return 5
            case .pin: return 6
            }
        }
        var seen: [Output] = []
        for output in outputs where !seen.contains(output) { seen.append(output) }
        return seen.sorted { rank($0) < rank($1) }
    }
}

public struct PinRequest: Equatable, Codable, Sendable {
    public enum Source: Equatable, Codable, Sendable {
        case clipboard
        case text(String)
        case files([String])
    }

    public var source: Source
    /// Top-left corner in global top-left-origin points.
    public var position: CGPoint?

    public init(source: Source = .clipboard, position: CGPoint? = nil) {
        self.source = source
        self.position = position
    }
}

public struct CommandParseError: Error, Equatable, CustomStringConvertible {
    public let message: String
    public var description: String { message }
    public init(_ message: String) { self.message = message }
}

/// Parses the command line (without the program name).
public enum CommandParser {
    public static let usage = """
        Usage: screenshotx <command> [options]

        Commands:
          capture                         Start a capture
            --area X Y W H                Preset region (points, top-left origin)
            --size W H                    Fixed size centred on the pointer
            --full                        All displays
            --screen                      The display under the pointer
            --last                        Region of the last successful capture
            --window                      The front window of the active application
            --delay SECONDS               Wait before freezing the screen
            -o, --output TARGETS          clipboard | pin | quick-save | file-dialog | file:PATH
                                          | ocr | print. Several may be joined with ';'
          custom-capture                  Ask for a region and a delay, then capture
          whiteboard                      A blank screen to draw on
          pin                             Pin the clipboard content
            --text TEXT                   Pin this text instead
            --file PATH [PATH...]         Pin these image files instead
            --pos X Y                     Top-left corner of the pin
          show-pins | hide-pins | toggle-pins
          restore-pins                    Move pins that are off every display back into view
          click-through [off]             Toggle for the pin under the pointer; off: for all pins
          group new NAME | switch NAME | next | close NAME | rename OLD NEW
          clear-group                     Destroy every pin in the current group
          clear-history                   Delete the capture history
          enable-hotkeys | disable-hotkeys | toggle-hotkeys
          preferences                     Open the settings window
          check-updates                   Look for a newer release
          quit
        """

    public static func parse(_ arguments: [String]) throws -> Command {
        var args = arguments[...]
        guard let name = args.popFirst() else { throw CommandParseError("missing command") }

        func noOptions(_ command: Command) throws -> Command {
            if let extra = args.first { throw CommandParseError("unexpected argument '\(extra)'") }
            return command
        }

        switch name {
        case "capture": return .capture(try parseCapture(&args))
        case "pin": return .pin(try parsePin(&args))
        case "show-pins": return try noOptions(.showPins)
        case "hide-pins": return try noOptions(.hidePins)
        case "toggle-pins": return try noOptions(.togglePins)
        case "clear-group": return try noOptions(.clearGroup)
        case "clear-history": return try noOptions(.clearHistory)
        case "enable-hotkeys": return try noOptions(.setHotkeysEnabled(true))
        case "disable-hotkeys": return try noOptions(.setHotkeysEnabled(false))
        case "toggle-hotkeys": return try noOptions(.setHotkeysEnabled(nil))
        case "preferences": return try noOptions(.openPreferences)
        case "quit": return try noOptions(.quit)
        case "whiteboard": return try noOptions(.whiteboard)
        case "custom-capture": return try noOptions(.customCapture)
        case "restore-pins": return try noOptions(.restoreOffscreenPins)
        case "check-updates": return try noOptions(.checkForUpdates)
        case "click-through":
            // Alone it toggles; `off` is for every pin (spec 04, 4.7).
            if args.first == "off" {
                args.removeFirst()
                return try noOptions(.clickThrough(false))
            }
            return try noOptions(.clickThrough(nil))
        case "group": return .group(try parseGroup(&args))
        default: throw CommandParseError("unknown command '\(name)'")
        }
    }

    private static func parseGroup(_ args: inout ArraySlice<String>) throws -> GroupCommand {
        guard let verb = args.popFirst() else { throw CommandParseError("group needs new, switch, next, close or rename") }
        func name() throws -> String {
            guard let value = args.popFirst(), !value.trimmingCharacters(in: .whitespaces).isEmpty else {
                throw CommandParseError("group \(verb) needs a name")
            }
            return value
        }
        let command: GroupCommand
        switch verb {
        case "new": command = .create(try name())
        case "switch": command = .switchTo(try name())
        case "next": command = .next
        case "close": command = .close(try name())
        case "rename":
            let old = try name()
            command = .rename(old, try name())
        default: throw CommandParseError("unknown group command '\(verb)'")
        }
        if let extra = args.first { throw CommandParseError("unexpected argument '\(extra)'") }
        return command
    }

    private static func number(_ args: inout ArraySlice<String>, for option: String) throws -> Double {
        guard let text = args.popFirst(), let value = Double(text), value.isFinite else {
            throw CommandParseError("\(option) needs a number")
        }
        return value
    }

    private static func parseCapture(_ args: inout ArraySlice<String>) throws -> CaptureRequest {
        var request = CaptureRequest()
        var regionSet = false

        func setRegion(_ region: CaptureRequest.Region, _ option: String) throws {
            if regionSet { throw CommandParseError("\(option) conflicts with an earlier region option") }
            request.region = region
            regionSet = true
        }

        while let option = args.popFirst() {
            switch option {
            case "--area":
                let x = try number(&args, for: option), y = try number(&args, for: option)
                let w = try number(&args, for: option), h = try number(&args, for: option)
                guard w >= 1, h >= 1 else { throw CommandParseError("--area needs a positive size") }
                try setRegion(.area(CGRect(x: x, y: y, width: w, height: h)), option)
            case "--size":
                let w = try number(&args, for: option), h = try number(&args, for: option)
                guard w >= 1, h >= 1 else { throw CommandParseError("--size needs a positive size") }
                try setRegion(.size(CGSize(width: w, height: h)), option)
            case "--full": try setRegion(.full, option)
            case "--screen": try setRegion(.activeScreen, option)
            case "--last": try setRegion(.last, option)
            case "--window": try setRegion(.activeWindow, option)
            case "--delay":
                let seconds = try number(&args, for: option)
                guard seconds >= 0, seconds <= 3600 else { throw CommandParseError("--delay must be 0...3600") }
                request.delay = seconds
            case "-o", "--output":
                guard let list = args.popFirst() else { throw CommandParseError("\(option) needs a target") }
                for item in list.split(separator: ";") {
                    request.outputs.append(try parseOutput(String(item)))
                }
            default:
                throw CommandParseError("unknown option '\(option)' for capture")
            }
        }
        return request
    }

    private static func parseOutput(_ text: String) throws -> CaptureRequest.Output {
        switch text {
        case "clipboard": return .clipboard
        case "pin": return .pin
        case "quick-save": return .quickSave
        case "file-dialog": return .fileDialog
        case "ocr": return .ocr
        case "print": return .print
        default:
            if text.hasPrefix("file:"), text.count > 5 { return .file(String(text.dropFirst(5))) }
            throw CommandParseError("unknown output target '\(text)'")
        }
    }

    private static func parsePin(_ args: inout ArraySlice<String>) throws -> PinRequest {
        var request = PinRequest()
        var sourceSet = false
        while let option = args.popFirst() {
            switch option {
            case "--text":
                guard !sourceSet, let text = args.popFirst() else {
                    throw CommandParseError("--text needs a value and cannot be combined with --file")
                }
                request.source = .text(text)
                sourceSet = true
            case "--file":
                guard !sourceSet else { throw CommandParseError("--file cannot be combined with --text") }
                var files: [String] = []
                while let next = args.first, !next.hasPrefix("--") {
                    files.append(next)
                    args.removeFirst()
                }
                guard !files.isEmpty else { throw CommandParseError("--file needs at least one path") }
                request.source = .files(files)
                sourceSet = true
            case "--pos":
                let x = try number(&args, for: option), y = try number(&args, for: option)
                request.position = CGPoint(x: x, y: y)
            default:
                throw CommandParseError("unknown option '\(option)' for pin")
            }
        }
        return request
    }
}
