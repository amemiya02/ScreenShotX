import CoreGraphics
import Foundation

/// One entry of the capture history (spec 01, 1.8): the frozen frames of a
/// successful capture, its region and its annotations, so the capture can be
/// shown again and edited further.
///
/// Stored as `record.json` in a folder of its own, next to one image file per
/// display.
public struct CaptureRecord: Equatable, Codable, Sendable {
    public static let currentVersion = 1

    public struct Display: Equatable, Codable, Sendable {
        public var displayID: UInt32
        /// The display's frame in global top-left-origin points.
        public var frame: CGRect
        /// Pixels per point.
        public var scale: Double
        /// Image file name, relative to the record's folder.
        public var file: String

        public init(displayID: UInt32, frame: CGRect, scale: Double, file: String) {
            self.displayID = displayID
            self.frame = frame
            self.scale = scale
            self.file = file
        }
    }

    public var version = CaptureRecord.currentVersion
    public var date: Date
    public var displays: [Display]
    public var selection: CGRect
    public var annotations: AnnotationDocument

    public init(date: Date, displays: [Display], selection: CGRect, annotations: AnnotationDocument) {
        self.date = date
        self.displays = displays
        self.selection = selection
        self.annotations = annotations
    }

    /// Whether the record can be shown on the given displays: each of them
    /// must have a frame of the same place, size and scale in the record.
    public func matches(displays current: [(frame: CGRect, scale: Double)]) -> Bool {
        guard current.count == displays.count else { return false }
        return current.allSatisfy { now in
            displays.contains { $0.frame == now.frame && abs($0.scale - now.scale) < 0.01 }
        }
    }
}

/// Naming and pruning of history folders. Folder names are zero-padded
/// sequence numbers, so sorting by name is sorting by age.
public enum CaptureHistoryPolicy {
    public static func folderName(sequence: Int) -> String {
        String(format: "%08d", max(0, sequence))
    }

    /// The sequence number for the next record.
    public static func nextSequence(existing names: [String]) -> Int {
        (names.compactMap { Int($0) }.max() ?? 0) + 1
    }

    /// Record folders among `names`, oldest first.
    public static func records(in names: [String]) -> [String] {
        names.filter { $0.count == 8 && Int($0) != nil }.sorted()
    }

    /// The folders to delete so that at most `limit` records remain.
    public static func excess(in names: [String], limit: Int) -> [String] {
        let sorted = records(in: names)
        let keep = max(0, limit)
        guard sorted.count > keep else { return [] }
        return Array(sorted.prefix(sorted.count - keep))
    }
}

/// Dotted version numbers, as used for update checks (spec 06, 6.7).
public enum VersionNumber {
    /// The numeric parts of a version. A leading "v" and anything from the
    /// first "-" or "+" on (pre-release and build tags) are ignored.
    public static func components(_ text: String) -> [Int] {
        var core = text.trimmingCharacters(in: .whitespacesAndNewlines)
        if core.hasPrefix("v") || core.hasPrefix("V") { core.removeFirst() }
        if let cut = core.firstIndex(where: { $0 == "-" || $0 == "+" }) { core = String(core[..<cut]) }
        return core.split(separator: ".").map { Int($0) ?? 0 }
    }

    public static func isNewer(_ candidate: String, than current: String) -> Bool {
        let a = components(candidate), b = components(current)
        guard !a.isEmpty else { return false }
        for index in 0..<max(a.count, b.count) {
            let x = index < a.count ? a[index] : 0
            let y = index < b.count ? b[index] : 0
            if x != y { return x > y }
        }
        return false
    }
}

/// Screen corners that can run a command (spec 04, 4.6).
public enum ScreenCorner: String, CaseIterable, Codable, Sendable {
    case topLeft, topRight, bottomLeft, bottomRight

    /// The corner of `frame` that `point` is in, within `tolerance` points of
    /// both edges.
    public static func corner(at point: CGPoint, in frame: CGRect, tolerance: CGFloat = 2) -> ScreenCorner? {
        let left = point.x - frame.minX <= tolerance, right = frame.maxX - point.x <= tolerance + 1
        let top = point.y - frame.minY <= tolerance, bottom = frame.maxY - point.y <= tolerance + 1
        guard frame.insetBy(dx: -1, dy: -1).contains(point) else { return nil }
        switch (left, right, top, bottom) {
        case (true, _, true, _): return .topLeft
        case (_, true, true, _): return .topRight
        case (true, _, _, true): return .bottomLeft
        case (_, true, _, true): return .bottomRight
        default: return nil
        }
    }
}
