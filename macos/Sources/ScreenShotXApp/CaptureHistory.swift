import AppKit
import ImageIO
import ScreenShotXCore
import UniformTypeIdentifiers

/// Capture history on disk (spec 01, 1.8): one folder per successful capture,
/// holding the frozen frame of every display and a `record.json`.
///
/// The frames are screen content and never leave the machine; clearing really
/// deletes the files (spec 06, 6.5).
final class CaptureHistory {
    private let directory: URL
    private let queue = DispatchQueue(label: "screenshotx.history", qos: .utility)
    private var nextSequence: Int

    init(directory: URL = AppInfo.historyDirectory) {
        self.directory = directory
        nextSequence = CaptureHistoryPolicy.nextSequence(existing: Self.names(in: directory))
    }

    private static func names(in directory: URL) -> [String] {
        (try? FileManager.default.contentsOfDirectory(atPath: directory.path)) ?? []
    }

    /// Complete records, oldest first.
    func recordNames() -> [String] {
        CaptureHistoryPolicy.records(in: Self.names(in: directory))
    }

    /// Writes a record in the background. The folder is built under a
    /// temporary name and renamed when complete, so a crash halfway never
    /// leaves a damaged record.
    func add(shots: [DisplayShot], selection: CGRect, annotations: AnnotationDocument, limit: Int) {
        guard limit > 0 else { return }
        let name = CaptureHistoryPolicy.folderName(sequence: nextSequence)
        nextSequence += 1
        let directory = self.directory
        queue.async {
            let temporary = directory.appendingPathComponent(".writing-\(name)", isDirectory: true)
            let final = directory.appendingPathComponent(name, isDirectory: true)
            do {
                try? FileManager.default.removeItem(at: temporary)
                try FileManager.default.createDirectory(at: temporary, withIntermediateDirectories: true)
                var displays: [CaptureRecord.Display] = []
                for (index, shot) in shots.enumerated() {
                    let file = "display-\(index).png"
                    guard
                        let destination = CGImageDestinationCreateWithURL(
                            temporary.appendingPathComponent(file) as CFURL, UTType.png.identifier as CFString, 1, nil)
                    else { throw CaptureError.failed("Could not create \(file)") }
                    CGImageDestinationAddImage(destination, shot.image, nil)
                    guard CGImageDestinationFinalize(destination) else {
                        throw CaptureError.failed("Could not write \(file)")
                    }
                    displays.append(
                        CaptureRecord.Display(
                            displayID: shot.displayID, frame: shot.frame, scale: Double(shot.scale), file: file))
                }
                let record = CaptureRecord(
                    date: Date(), displays: displays, selection: selection, annotations: annotations)
                let encoder = JSONEncoder()
                encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
                encoder.dateEncodingStrategy = .iso8601
                try encoder.encode(record).write(to: temporary.appendingPathComponent("record.json"), options: .atomic)
                try FileManager.default.moveItem(at: temporary, to: final)
            } catch {
                Log.error("Capture history: could not write record \(name): \(error)")
                try? FileManager.default.removeItem(at: temporary)
            }
            for old in CaptureHistoryPolicy.excess(in: Self.names(in: directory), limit: limit) {
                try? FileManager.default.removeItem(at: directory.appendingPathComponent(old))
            }
        }
    }

    func load(_ name: String) -> (record: CaptureRecord, shots: [DisplayShot])? {
        let folder = directory.appendingPathComponent(name, isDirectory: true)
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        guard let data = try? Data(contentsOf: folder.appendingPathComponent("record.json")),
            let record = try? decoder.decode(CaptureRecord.self, from: data)
        else { return nil }
        var shots: [DisplayShot] = []
        for display in record.displays {
            guard
                let source = CGImageSourceCreateWithURL(folder.appendingPathComponent(display.file) as CFURL, nil),
                let image = CGImageSourceCreateImageAtIndex(source, 0, nil)
            else { return nil }
            shots.append(
                DisplayShot(
                    displayID: display.displayID, frame: display.frame, scale: CGFloat(display.scale), image: image))
        }
        return (record, shots)
    }

    /// Deletes every record.
    func clear() {
        let directory = self.directory
        queue.async {
            for name in Self.names(in: directory) {
                try? FileManager.default.removeItem(at: directory.appendingPathComponent(name))
            }
            Log.info("Capture history cleared")
        }
    }

    /// Start-up housekeeping: half-written folders and records beyond the
    /// limit are removed.
    func cleanUp(limit: Int) {
        let directory = self.directory
        queue.async {
            let names = Self.names(in: directory)
            var removed = 0
            for name in names where name.hasPrefix(".writing-") {
                try? FileManager.default.removeItem(at: directory.appendingPathComponent(name))
                removed += 1
            }
            for name in CaptureHistoryPolicy.excess(in: names, limit: limit) {
                try? FileManager.default.removeItem(at: directory.appendingPathComponent(name))
                removed += 1
            }
            if removed > 0 { Log.info("Capture history: \(removed) stale entries removed") }
        }
    }
}
