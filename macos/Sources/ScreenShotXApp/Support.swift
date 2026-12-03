import AppKit
import ScreenShotXCore

/// Identifiers and file locations (spec 05, 5.2 and 06, 6.5).
enum AppInfo {
    static let name = "ScreenShotX"
    static let bundleIdentifier = "io.github.amemiya02.ScreenShotX"
    static let commandNotification = Notification.Name("io.github.amemiya02.ScreenShotX.command")

    static var version: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0.1.0-dev"
    }

    static let supportDirectory: URL = {
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        let url = base.appendingPathComponent(name, isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }()

    static var settingsURL: URL { supportDirectory.appendingPathComponent("settings.json") }
    static var stateURL: URL { supportDirectory.appendingPathComponent("state.json") }
    static var lockURL: URL { supportDirectory.appendingPathComponent("instance.lock") }
    static var logURL: URL { supportDirectory.appendingPathComponent("screenshotx.log") }
    static var historyDirectory: URL {
        let url = supportDirectory.appendingPathComponent("history", isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }
    static let releasesAPI = "https://api.github.com/repos/amemiya02/ScreenShotX/releases/latest"
    static let releasesPage = "https://github.com/amemiya02/ScreenShotX/releases"
    /// Where release packages are served from; an update is taken from nowhere else.
    static let releaseDownloadPrefix = "https://github.com/amemiya02/ScreenShotX/releases/download/"
    static let helpPage = "https://github.com/amemiya02/ScreenShotX#readme"
    static var pinsDirectory: URL {
        let url = supportDirectory.appendingPathComponent("pins", isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }
}

/// A small append-only log file. It never records clipboard or image content
/// (spec 06, 6.5).
enum Log {
    private static let queue = DispatchQueue(label: "screenshotx.log")
    private static let maxBytes = 2 * 1024 * 1024
    private static let formatter: DateFormatter = {
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.dateFormat = "yyyy-MM-dd HH:mm:ss.SSS"
        return f
    }()

    static func info(_ message: String) { write("I", message) }
    static func warning(_ message: String) { write("W", message) }
    static func error(_ message: String) { write("E", message) }

    private static func write(_ level: String, _ message: String) {
        let line = "[\(formatter.string(from: Date()))] [\(level)] \(message)\n"
        queue.async {
            let url = AppInfo.logURL
            if let size = try? FileManager.default.attributesOfItem(atPath: url.path)[.size] as? Int, size > maxBytes {
                let old = url.deletingPathExtension().appendingPathExtension("1.log")
                try? FileManager.default.removeItem(at: old)
                try? FileManager.default.moveItem(at: url, to: old)
            }
            guard let data = line.data(using: .utf8) else { return }
            if let handle = try? FileHandle(forWritingTo: url) {
                defer { try? handle.close() }
                _ = try? handle.seekToEnd()
                try? handle.write(contentsOf: data)
            } else {
                try? data.write(to: url)
            }
        }
    }
}

/// Conversions between AppKit's bottom-left-origin global space and the
/// top-left-origin space used by CoreGraphics and by the core library.
enum Coordinates {
    /// Height of the display whose origin is (0, 0) in both spaces.
    static var primaryHeight: CGFloat {
        NSScreen.screens.first?.frame.height ?? 0
    }

    static func toCG(_ point: NSPoint) -> CGPoint {
        CGPoint(x: point.x, y: primaryHeight - point.y)
    }

    static func toCG(_ rect: NSRect) -> CGRect {
        CGRect(x: rect.minX, y: primaryHeight - rect.maxY, width: rect.width, height: rect.height)
    }

    static func toAppKit(_ rect: CGRect) -> NSRect {
        NSRect(x: rect.minX, y: primaryHeight - rect.maxY, width: rect.width, height: rect.height)
    }

    static var pointer: CGPoint { toCG(NSEvent.mouseLocation) }
}

extension NSScreen {
    var displayID: CGDirectDisplayID {
        (deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value ?? 0
    }

    var cgFrame: CGRect { Coordinates.toCG(frame) }
}

extension KeyModifiers {
    init(_ flags: NSEvent.ModifierFlags) {
        var value: KeyModifiers = []
        if flags.contains(.command) { value.insert(.command) }
        if flags.contains(.shift) { value.insert(.shift) }
        if flags.contains(.option) { value.insert(.option) }
        if flags.contains(.control) { value.insert(.control) }
        self = value
    }
}

/// App-wide mutable state that is not a user setting.
struct AppState: Codable {
    var regionHistory = RegionHistory(limit: 8)
    /// Annotation styles by tool name (spec 02, 2.5).
    var styles: [String: AnnotationStyle] = [:]
    /// When the last automatic update check ran.
    var lastUpdateCheck: Date?

    init() {}

    /// Lenient, so a state file from an older build still loads.
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        regionHistory = (try? c.decodeIfPresent(RegionHistory.self, forKey: .regionHistory)) ?? RegionHistory(limit: 8)
        styles = (try? c.decodeIfPresent([String: AnnotationStyle].self, forKey: .styles)) ?? [:]
        lastUpdateCheck = try? c.decodeIfPresent(Date.self, forKey: .lastUpdateCheck)
    }

    static func load() -> AppState {
        guard let data = try? Data(contentsOf: AppInfo.stateURL),
            let state = try? JSONDecoder().decode(AppState.self, from: data)
        else { return AppState() }
        return state
    }

    func save() {
        guard let data = try? JSONEncoder().encode(self) else { return }
        try? data.write(to: AppInfo.stateURL, options: .atomic)
    }
}

enum Theme {
    static var accent: NSColor { NSColor.controlAccentColor.usingColorSpace(.sRGB) ?? .systemBlue }
    static let mask = NSColor(white: 0, alpha: 0.42)
    static let panel = NSColor(white: 0.12, alpha: 0.88)
    static let monospaced = NSFont.monospacedSystemFont(ofSize: 12, weight: .regular)
}

/// The core colour type. Named apart from QuickDraw's `RGBColor`, which AppKit
/// still brings into scope.
typealias PixelColor = ScreenShotXCore.RGBColor

/// The core settings type. Named apart from SwiftUI's `Settings` scene.
typealias AppSettings = ScreenShotXCore.Settings

/// Turns scroll events into whole steps. A mouse wheel gives one step per
/// notch; a trackpad sends many small deltas, which are added up so that a
/// light swipe is a step or two rather than dozens (spec 03, 3.3).
struct ScrollStepper {
    private var accumulated: CGFloat = 0
    private let pointsPerStep: CGFloat = 24

    mutating func steps(for event: NSEvent) -> Int {
        // Momentum after the fingers lift would overshoot.
        guard event.momentumPhase.isEmpty, event.scrollingDeltaY != 0 else { return 0 }
        guard event.hasPreciseScrollingDeltas else { return event.scrollingDeltaY > 0 ? 1 : -1 }
        if event.phase == .began { accumulated = 0 }
        accumulated += event.scrollingDeltaY
        let whole = Int(accumulated / pointsPerStep)
        accumulated -= CGFloat(whole) * pointsPerStep
        return whole
    }
}
