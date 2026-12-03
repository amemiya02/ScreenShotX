import Foundation

/// User settings (spec 05). Stored as versioned JSON.
///
/// Decoding is lenient: a missing key takes its default, so older files and
/// hand-edited files keep working. The JSON shape is shared with the Windows
/// app; change it in the spec first.
public struct Settings: Equatable, Codable, Sendable {
    public static let currentVersion = 1

    public var version: Int = Settings.currentVersion

    // Capture
    public var detectWindows = true
    public var detectElements = false
    public var captureCursor = false
    public var cancelOnDeactivate = true
    public var confirmOnEscape = false
    public var selectionBorderWidth: Double = 2
    public var showAnchors = true
    public var showKeyTips = true
    public var maxHistoryRecords = 20
    public var maxHistoryAreas = 8
    public var playSoundOnCopy = false

    // Magnifier and colours
    public var colorFormats: [ColorFormat] = [.rgb, .hex]
    public var uppercaseHex = false
    public var omitHexHash = false

    // Pins
    public var pinShadow = true
    public var pinDefaultOpacity = 100
    public var pinUseCapturePosition = true
    public var pinZoomAtPointer = true
    public var pinSmoothScaling = true
    public var pinOnAllSpaces = true
    public var pinActivateOnCreate = true
    public var maxRecoverableClosedPins = 1
    public var thumbnailSize = 50
    public var textToImage = true
    public var neverPinFilePaths = true
    public var textPinMargin = 10
    public var textPinMaxWidth = 600
    public var textPinFontSize: Double = 13
    public var autoBackup = true

    // Output
    public var imageQuality = -1
    public var fileNameTemplate = FileNameTemplate.defaultTemplate
    public var quickSaveFolder = "~/Desktop"
    public var quickSaveNotification = true
    public var autoSave = false
    public var autoSaveFolder = "~/Pictures"
    public var rememberLastExtension = true
    public var lastExtension = "png"

    // Control
    public var hotkeys: [String: KeyCombo] = Settings.defaultHotkeys
    public var hotkeysEnabled = true
    public var allowSimpleHotkeys = false

    public static var defaultHotkeys: [String: KeyCombo] {
        var map: [String: KeyCombo] = [:]
        for action in HotkeyAction.allCases {
            if let combo = action.defaultCombo { map[action.rawValue] = combo }
        }
        return map
    }

    public init() {}

    public func hotkey(for action: HotkeyAction) -> KeyCombo? { hotkeys[action.rawValue] }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = Settings()
        func value<T: Decodable>(_ key: CodingKeys, _ fallback: T) -> T {
            // A value of the wrong type falls back to the default rather than
            // discarding the whole file.
            (try? c.decodeIfPresent(T.self, forKey: key)) ?? fallback
        }
        version = value(.version, d.version)
        detectWindows = value(.detectWindows, d.detectWindows)
        detectElements = value(.detectElements, d.detectElements)
        captureCursor = value(.captureCursor, d.captureCursor)
        cancelOnDeactivate = value(.cancelOnDeactivate, d.cancelOnDeactivate)
        confirmOnEscape = value(.confirmOnEscape, d.confirmOnEscape)
        selectionBorderWidth = min(max(value(.selectionBorderWidth, d.selectionBorderWidth), 1), 10)
        showAnchors = value(.showAnchors, d.showAnchors)
        showKeyTips = value(.showKeyTips, d.showKeyTips)
        maxHistoryRecords = min(max(value(.maxHistoryRecords, d.maxHistoryRecords), 0), 1000)
        maxHistoryAreas = min(max(value(.maxHistoryAreas, d.maxHistoryAreas), 1), 100)
        playSoundOnCopy = value(.playSoundOnCopy, d.playSoundOnCopy)
        colorFormats = value(.colorFormats, d.colorFormats)
        if colorFormats.isEmpty { colorFormats = d.colorFormats }
        uppercaseHex = value(.uppercaseHex, d.uppercaseHex)
        omitHexHash = value(.omitHexHash, d.omitHexHash)
        pinShadow = value(.pinShadow, d.pinShadow)
        pinDefaultOpacity = min(max(value(.pinDefaultOpacity, d.pinDefaultOpacity), 10), 100)
        pinUseCapturePosition = value(.pinUseCapturePosition, d.pinUseCapturePosition)
        pinZoomAtPointer = value(.pinZoomAtPointer, d.pinZoomAtPointer)
        pinSmoothScaling = value(.pinSmoothScaling, d.pinSmoothScaling)
        pinOnAllSpaces = value(.pinOnAllSpaces, d.pinOnAllSpaces)
        pinActivateOnCreate = value(.pinActivateOnCreate, d.pinActivateOnCreate)
        maxRecoverableClosedPins = min(max(value(.maxRecoverableClosedPins, d.maxRecoverableClosedPins), 0), 100)
        thumbnailSize = min(max(value(.thumbnailSize, d.thumbnailSize), 1), 500)
        textToImage = value(.textToImage, d.textToImage)
        neverPinFilePaths = value(.neverPinFilePaths, d.neverPinFilePaths)
        textPinMargin = min(max(value(.textPinMargin, d.textPinMargin), 0), 200)
        textPinMaxWidth = min(max(value(.textPinMaxWidth, d.textPinMaxWidth), 50), 10000)
        textPinFontSize = min(max(value(.textPinFontSize, d.textPinFontSize), 6), 200)
        autoBackup = value(.autoBackup, d.autoBackup)
        imageQuality = min(max(value(.imageQuality, d.imageQuality), -1), 100)
        fileNameTemplate = value(.fileNameTemplate, d.fileNameTemplate)
        quickSaveFolder = value(.quickSaveFolder, d.quickSaveFolder)
        quickSaveNotification = value(.quickSaveNotification, d.quickSaveNotification)
        autoSave = value(.autoSave, d.autoSave)
        autoSaveFolder = value(.autoSaveFolder, d.autoSaveFolder)
        rememberLastExtension = value(.rememberLastExtension, d.rememberLastExtension)
        lastExtension = value(.lastExtension, d.lastExtension)
        hotkeys = value(.hotkeys, d.hotkeys)
        hotkeysEnabled = value(.hotkeysEnabled, d.hotkeysEnabled)
        allowSimpleHotkeys = value(.allowSimpleHotkeys, d.allowSimpleHotkeys)
    }
}

public struct SettingsStore: Sendable {
    public let url: URL

    public init(url: URL) {
        self.url = url
    }

    /// Returns defaults when the file is missing. A file that exists but cannot
    /// be parsed is reported, not silently replaced.
    public func load() throws -> Settings {
        guard FileManager.default.fileExists(atPath: url.path) else { return Settings() }
        let data = try Data(contentsOf: url)
        return try JSONDecoder().decode(Settings.self, from: data)
    }

    public func save(_ settings: Settings) throws {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        let data = try encoder.encode(settings)
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        // Atomic so a crash mid-write cannot leave a truncated file.
        try data.write(to: url, options: .atomic)
    }
}
