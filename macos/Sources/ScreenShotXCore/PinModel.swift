import CoreGraphics
import Foundation

/// What a pin was made from. Decides which extra operations it offers.
public enum PinKind: String, Codable, Sendable {
    case image
    case text
    case color
}

/// The persistent state of one pin (spec 03, 3.7).
public struct PinRecord: Equatable, Codable, Identifiable, Sendable {
    public var id: UUID
    public var kind: PinKind
    /// File name of the bitmap, relative to the pins folder.
    public var imageFile: String
    /// Top-left corner in global top-left-origin points.
    public var origin: CGPoint
    /// Size in points at 100 % zoom.
    public var baseSize: CGSize
    public var zoom: Double = 1
    /// Opacity as a percentage, 10...100.
    public var opacity: Int = 100
    /// Clockwise quarter turns, 0...3.
    public var quarterTurns: Int = 0
    public var flippedHorizontally = false
    public var flippedVertically = false
    public var shadow = true
    public var smoothScaling = true
    public var clickThrough = false
    /// The original text when the pin was made from text.
    public var sourceText: String?
    public var group: String = PinManifest.defaultGroup

    public init(
        id: UUID = UUID(), kind: PinKind, imageFile: String, origin: CGPoint, baseSize: CGSize,
        sourceText: String? = nil
    ) {
        self.id = id
        self.kind = kind
        self.imageFile = imageFile
        self.origin = origin
        self.baseSize = baseSize
        self.sourceText = sourceText
    }

    /// Lenient decoding: only the identity, the image and the geometry are
    /// required. Everything else falls back to its default, so a manifest
    /// written by an older build or by the other platform still loads.
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = try c.decode(UUID.self, forKey: .id)
        imageFile = try c.decode(String.self, forKey: .imageFile)
        origin = try c.decode(CGPoint.self, forKey: .origin)
        baseSize = try c.decode(CGSize.self, forKey: .baseSize)
        kind = (try? c.decodeIfPresent(PinKind.self, forKey: .kind)) ?? .image
        zoom = min(max((try? c.decodeIfPresent(Double.self, forKey: .zoom)) ?? 1, PinTransform.minZoom), PinTransform.maxZoom)
        opacity = min(max((try? c.decodeIfPresent(Int.self, forKey: .opacity)) ?? 100, 10), 100)
        quarterTurns = (((try? c.decodeIfPresent(Int.self, forKey: .quarterTurns)) ?? 0) % 4 + 4) % 4
        flippedHorizontally = (try? c.decodeIfPresent(Bool.self, forKey: .flippedHorizontally)) ?? false
        flippedVertically = (try? c.decodeIfPresent(Bool.self, forKey: .flippedVertically)) ?? false
        shadow = (try? c.decodeIfPresent(Bool.self, forKey: .shadow)) ?? true
        smoothScaling = (try? c.decodeIfPresent(Bool.self, forKey: .smoothScaling)) ?? true
        clickThrough = (try? c.decodeIfPresent(Bool.self, forKey: .clickThrough)) ?? false
        sourceText = try? c.decodeIfPresent(String.self, forKey: .sourceText)
        group = (try? c.decodeIfPresent(String.self, forKey: .group)) ?? PinManifest.defaultGroup
    }

    /// The on-screen size in points, after rotation and zoom.
    public var displaySize: CGSize {
        let turned = quarterTurns % 2 == 0 ? baseSize : CGSize(width: baseSize.height, height: baseSize.width)
        return CGSize(width: max(1, turned.width * zoom), height: max(1, turned.height * zoom))
    }
}

public enum PinTransform {
    public static let minZoom = 0.1
    public static let maxZoom = 16.0
    public static let zoomStep = 0.1
    public static let opacityStep = 10

    /// Zoom changes in steps of 10 percentage points. `steps` is positive to
    /// enlarge.
    public static func zoom(_ current: Double, steps: Int) -> Double {
        let snapped = ((current + Double(steps) * zoomStep) * 100).rounded() / 100
        return min(max(snapped, minZoom), maxZoom)
    }

    public static func opacity(_ current: Int, steps: Int) -> Int {
        min(max(current + steps * opacityStep, 10), 100)
    }

    /// New origin so that the content under `anchor` stays under it while the
    /// size changes from `oldSize` to `newSize` (spec 05: zoom at pointer).
    public static func origin(
        keeping anchor: CGPoint, oldOrigin: CGPoint, oldSize: CGSize, newSize: CGSize
    ) -> CGPoint {
        guard oldSize.width > 0, oldSize.height > 0 else { return oldOrigin }
        let fx = (anchor.x - oldOrigin.x) / oldSize.width
        let fy = (anchor.y - oldOrigin.y) / oldSize.height
        return CGPoint(x: anchor.x - fx * newSize.width, y: anchor.y - fy * newSize.height)
    }

    public static func rotated(_ turns: Int, clockwise: Bool) -> Int {
        ((turns + (clockwise ? 1 : -1)) % 4 + 4) % 4
    }
}

/// The index of everything that is pinned, written next to the bitmaps.
public struct PinManifest: Equatable, Codable, Sendable {
    public static let currentVersion = 1
    public static let defaultGroup = "Default"

    public var version = PinManifest.currentVersion
    public var currentGroup = PinManifest.defaultGroup
    public var groups: [String] = [PinManifest.defaultGroup]
    /// Front-to-back order is the array order, last on top.
    public var pins: [PinRecord] = []
    public var allHidden = false

    public init() {}

    /// Lenient like `PinRecord`. A pin entry that cannot be decoded is skipped
    /// instead of failing the whole manifest.
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        version = (try? c.decodeIfPresent(Int.self, forKey: .version)) ?? PinManifest.currentVersion
        currentGroup = (try? c.decodeIfPresent(String.self, forKey: .currentGroup)) ?? PinManifest.defaultGroup
        groups = (try? c.decodeIfPresent([String].self, forKey: .groups)) ?? [PinManifest.defaultGroup]
        allHidden = (try? c.decodeIfPresent(Bool.self, forKey: .allHidden)) ?? false
        var list = try c.nestedUnkeyedContainer(forKey: .pins)
        var decoded: [PinRecord] = []
        while !list.isAtEnd {
            if let record = try? list.decode(PinRecord.self) {
                decoded.append(record)
            } else {
                // Step over the entry that failed.
                _ = try? list.decode(SkippedValue.self)
            }
        }
        pins = decoded
    }

    private struct SkippedValue: Decodable {
        init(from decoder: Decoder) throws {}
    }
}

/// Closed pins that can still be brought back by the pin key (spec 03, 3.4).
///
/// Closing pushes; the pin key pops the most recently closed one. When the
/// limit is exceeded the oldest entry is dropped and must be destroyed by the
/// caller.
public struct ClosedPinStack: Equatable, Sendable {
    public private(set) var entries: [PinRecord] = []
    public var limit: Int {
        didSet { if limit < 0 { limit = 0 } }
    }

    public init(limit: Int) {
        self.limit = max(0, limit)
    }

    /// Returns the records that fell off the stack and must be destroyed.
    public mutating func push(_ record: PinRecord) -> [PinRecord] {
        entries.append(record)
        var evicted: [PinRecord] = []
        while entries.count > limit { evicted.append(entries.removeFirst()) }
        return evicted
    }

    public mutating func pop() -> PinRecord? { entries.popLast() }

    public var isEmpty: Bool { entries.isEmpty }

    /// Empties the stack and returns what was in it, for destruction at quit.
    public mutating func drain() -> [PinRecord] {
        defer { entries.removeAll() }
        return entries
    }
}

/// What the clipboard holds, reduced to what matters for pinning.
public struct ClipboardSnapshot: Equatable, Sendable {
    public var hasImage: Bool
    public var html: String?
    public var text: String?
    public var filePaths: [String]

    public init(hasImage: Bool = false, html: String? = nil, text: String? = nil, filePaths: [String] = []) {
        self.hasImage = hasImage
        self.html = html
        self.text = text
        self.filePaths = filePaths
    }
}

public enum PinContent: Equatable, Sendable {
    case image
    case imageFiles([String])
    case color(RGBColor)
    case html(String)
    case text(String)
    case nothing
}

public enum ClipboardClassifier {
    public static let imageExtensions: Set<String> = [
        "png", "jpg", "jpeg", "gif", "webp", "bmp", "tif", "tiff", "heic", "heif",
    ]

    public static func isImageFile(_ path: String) -> Bool {
        imageExtensions.contains((path as NSString).pathExtension.lowercased())
    }

    /// Chooses what to pin (spec 03, 3.2). Order: copied image files, bitmap
    /// data, a colour value, rich text, plain text, file paths as text.
    public static func classify(_ clipboard: ClipboardSnapshot, settings: Settings) -> PinContent {
        let imageFiles = clipboard.filePaths.filter(isImageFile)
        if !imageFiles.isEmpty { return .imageFiles(imageFiles) }
        // A copied non-image file also puts its icon on the clipboard as a
        // bitmap; that is not what the user meant to pin.
        if clipboard.hasImage && clipboard.filePaths.isEmpty { return .image }
        if !clipboard.filePaths.isEmpty {
            guard settings.textToImage, !settings.neverPinFilePaths else { return .nothing }
            return .text(clipboard.filePaths.joined(separator: "\n"))
        }
        if let text = clipboard.text {
            if let color = RGBColor.parse(text) { return .color(color) }
            guard settings.textToImage else { return .nothing }
            let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !trimmed.isEmpty else { return .nothing }
            if let html = clipboard.html, !html.isEmpty { return .html(html) }
            return .text(trimmed)
        }
        if let html = clipboard.html, !html.isEmpty, settings.textToImage { return .html(html) }
        return .nothing
    }
}

/// Recently used capture regions, newest first (spec 01, 1.4: the R key).
public struct RegionHistory: Equatable, Codable, Sendable {
    public private(set) var regions: [CGRect] = []
    public var limit: Int {
        didSet { if limit < 1 { limit = 1 } }
    }

    public init(limit: Int) {
        self.limit = max(1, limit)
    }

    public mutating func record(_ region: CGRect) {
        regions.removeAll { $0 == region }
        regions.insert(region, at: 0)
        if regions.count > limit { regions.removeLast(regions.count - limit) }
    }

    /// The region `offset` steps back from the newest, or nil when there is
    /// none. With `loop`, stepping past the end wraps around.
    public func region(at offset: Int, loop: Bool) -> CGRect? {
        guard !regions.isEmpty else { return nil }
        if loop { return regions[((offset % regions.count) + regions.count) % regions.count] }
        guard regions.indices.contains(offset) else { return nil }
        return regions[offset]
    }
}
