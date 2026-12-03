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
    public var playSoundOnQuickSave = false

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
    public var pinFlashOnGroupSwitch = true
    public var pinSnapDistance = 20
    public var pinKeepOriginalOnDrop = false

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
    /// Corner name ("topLeft", "topRight", "bottomLeft", "bottomRight") to a
    /// command line as typed after `screenshotx` (spec 04, 4.6).
    public var hotCorners: [String: String] = [:]
    public var hotCornersEnabled = true

    // General
    public var checkForUpdates = true
    /// "system", or a language code of `InterfaceLanguage` (spec 05, 5.7).
    /// Kept as text so a language added by a newer version survives.
    public var language = InterfaceLanguage.systemSetting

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
        playSoundOnQuickSave = value(.playSoundOnQuickSave, d.playSoundOnQuickSave)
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
        pinFlashOnGroupSwitch = value(.pinFlashOnGroupSwitch, d.pinFlashOnGroupSwitch)
        pinSnapDistance = min(max(value(.pinSnapDistance, d.pinSnapDistance), 0), 200)
        pinKeepOriginalOnDrop = value(.pinKeepOriginalOnDrop, d.pinKeepOriginalOnDrop)
        imageQuality = min(max(value(.imageQuality, d.imageQuality), -1), 100)
        fileNameTemplate = value(.fileNameTemplate, d.fileNameTemplate)
        quickSaveFolder = value(.quickSaveFolder, d.quickSaveFolder)
        quickSaveNotification = value(.quickSaveNotification, d.quickSaveNotification)
        autoSave = value(.autoSave, d.autoSave)
        autoSaveFolder = value(.autoSaveFolder, d.autoSaveFolder)
        rememberLastExtension = value(.rememberLastExtension, d.rememberLastExtension)
        lastExtension = value(.lastExtension, d.lastExtension)
        // Hotkeys (spec 05, 5.5): an action missing from the file keeps its
        // default, an empty string means "not set", and an entry that cannot
        // be used here (a key a Mac does not have) leaves the action unset.
        hotkeys = d.hotkeys
        if let entries = try? c.decodeIfPresent([String: HotkeyEntry].self, forKey: .hotkeys) {
            for (action, entry) in entries { hotkeys[action] = entry.combo }
        }
        hotkeysEnabled = value(.hotkeysEnabled, d.hotkeysEnabled)
        allowSimpleHotkeys = value(.allowSimpleHotkeys, d.allowSimpleHotkeys)
        hotCorners = value(.hotCorners, d.hotCorners)
        hotCornersEnabled = value(.hotCornersEnabled, d.hotCornersEnabled)
        checkForUpdates = value(.checkForUpdates, d.checkForUpdates)
        language = value(.language, d.language)
    }
}

/// One value of the `hotkeys` object, read without failing.
private struct HotkeyEntry: Decodable {
    let combo: KeyCombo?

    init(from decoder: Decoder) throws {
        combo = try? KeyCombo(from: decoder)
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
        let data = try Self.merged(settings, into: try? Data(contentsOf: url))
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        // Atomic so a crash mid-write cannot leave a truncated file.
        try data.write(to: url, options: .atomic)
    }

    /// The file content for `settings`, keeping what an existing file holds
    /// that this build does not know: keys of the other platform or of a
    /// newer version, and hotkeys this platform cannot use (spec 05, 5.5).
    public static func merged(_ settings: Settings, into existing: Data?) throws -> Data {
        let encoded = try JSONEncoder().encode(settings)
        guard var object = try JSONSerialization.jsonObject(with: encoded) as? [String: Any] else { return encoded }
        let previous = existing.flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: Any] } ?? [:]
        let previousHotkeys = previous["hotkeys"] as? [String: Any] ?? [:]

        var hotkeys = previousHotkeys.merging(object["hotkeys"] as? [String: Any] ?? [:]) { _, new in new }
        for action in HotkeyAction.allCases where settings.hotkeys[action.rawValue] == nil {
            // Unset here. A value from the file that this platform could not
            // read stays as it was; anything else is written as "not set".
            if let kept = previousHotkeys[action.rawValue] as? String, !kept.isEmpty, KeyCombo(text: kept) == nil {
                hotkeys[action.rawValue] = kept
            } else {
                hotkeys[action.rawValue] = ""
            }
        }
        object["hotkeys"] = hotkeys
        for (key, value) in previous where object[key] == nil { object[key] = value }
        return try JSONSerialization.data(withJSONObject: object, options: [.prettyPrinted, .sortedKeys])
    }
}
