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
    /// Thumbnail mode: the pin shows only a small square of itself
    /// (spec 03, 3.3).
    public var thumbnail = false
    /// The point of the pin, in points from its top-left corner at the current
    /// zoom, that the thumbnail is centred on.
    public var thumbnailAnchor: CGPoint = .zero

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
        // A file name inside the pins folder; a path is never followed out of
        // it (spec 03, 3.10).
        imageFile = (try c.decode(String.self, forKey: .imageFile) as NSString).lastPathComponent
        guard !imageFile.isEmpty, imageFile != ".", imageFile != ".." else {
            throw DecodingError.dataCorruptedError(forKey: .imageFile, in: c, debugDescription: "Not a file name")
        }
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
        thumbnail = (try? c.decodeIfPresent(Bool.self, forKey: .thumbnail)) ?? false
        thumbnailAnchor = (try? c.decodeIfPresent(CGPoint.self, forKey: .thumbnailAnchor)) ?? .zero
    }

    /// The window's frame on screen: the whole pin, or the thumbnail square
    /// around the anchor.
    public func frame(thumbnailSize: CGFloat) -> CGRect {
        let full = CGRect(origin: origin, size: displaySize)
        guard thumbnail else { return full }
        let side = max(1, thumbnailSize)
        return CGRect(
            x: (origin.x + thumbnailAnchor.x - side / 2).rounded(), y: (origin.y + thumbnailAnchor.y - side / 2).rounded(),
            width: side, height: side)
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

/// Aligning a dragged pin with its neighbours (spec 03, 3.3: snapping).
public enum PinSnapping {
    /// Moves `frame` so that an edge within `distance` of an edge of one of
    /// the `guides` lines up with it. Each axis snaps on its own, to the
    /// nearest candidate.
    public static func snapped(_ frame: CGRect, to guides: [CGRect], distance: CGFloat) -> CGRect {
        guard distance > 0 else { return frame }
        var bestX: CGFloat?, bestY: CGFloat?
        func consider(_ delta: CGFloat, _ best: inout CGFloat?) {
            guard abs(delta) <= distance else { return }
            if let current = best, abs(current) <= abs(delta) { return }
            best = delta
        }
        for guide in guides {
            // Only neighbours that overlap, or nearly do, on the other axis.
            let near = frame.insetBy(dx: -distance, dy: -distance).intersects(guide)
            guard near else { continue }
            for edge in [guide.minX, guide.maxX] {
                consider(edge - frame.minX, &bestX)
                consider(edge - frame.maxX, &bestX)
            }
            for edge in [guide.minY, guide.maxY] {
                consider(edge - frame.minY, &bestY)
                consider(edge - frame.maxY, &bestY)
            }
        }
        return frame.offsetBy(dx: bestX ?? 0, dy: bestY ?? 0)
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

    /// Why a group name was refused.
    public enum GroupError: Error, Equatable {
        case emptyName, duplicate, unknown, lastGroup
    }

    public static func normalized(_ name: String) -> String {
        name.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    public mutating func addGroup(_ name: String) throws {
        let name = Self.normalized(name)
        guard !name.isEmpty else { throw GroupError.emptyName }
        guard !groups.contains(name) else { throw GroupError.duplicate }
        groups.append(name)
    }

    /// The group after the current one, wrapping around.
    public var nextGroup: String {
        guard let index = groups.firstIndex(of: currentGroup), !groups.isEmpty else {
            return groups.first ?? PinManifest.defaultGroup
        }
        return groups[(index + 1) % groups.count]
    }

    /// Removes a group from the list. The caller destroys its pins. The last
    /// remaining group cannot be removed.
    public mutating func removeGroup(_ name: String) throws {
        guard groups.contains(name) else { throw GroupError.unknown }
        guard groups.count > 1 else { throw GroupError.lastGroup }
        let following = nextGroup
        groups.removeAll { $0 == name }
        if currentGroup == name { currentGroup = following == name ? groups[0] : following }
    }

    public mutating func renameGroup(_ old: String, to new: String) throws {
        let new = Self.normalized(new)
        guard let index = groups.firstIndex(of: old) else { throw GroupError.unknown }
        guard !new.isEmpty else { throw GroupError.emptyName }
        guard new == old || !groups.contains(new) else { throw GroupError.duplicate }
        groups[index] = new
        if currentGroup == old { currentGroup = new }
        for i in pins.indices where pins[i].group == old { pins[i].group = new }
    }

    /// Makes the lists consistent after loading: the current group and every
    /// pin's group exist in `groups`.
    public mutating func repairGroups() {
        if groups.isEmpty { groups = [PinManifest.defaultGroup] }
        for pin in pins where !groups.contains(pin.group) { groups.append(pin.group) }
        if !groups.contains(currentGroup) { currentGroup = groups[0] }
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
