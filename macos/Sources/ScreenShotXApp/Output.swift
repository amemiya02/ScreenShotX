import AppKit
import ScreenShotXCore
import UniformTypeIdentifiers

/// A finished image plus the scale it was captured at, so that saved files and
/// clipboard data carry the right physical size.
struct OutputImage {
    let image: CGImage
    let scale: CGFloat

    var pointSize: CGSize {
        CGSize(width: CGFloat(image.width) / scale, height: CGFloat(image.height) / scale)
    }

    var bitmap: NSBitmapImageRep {
        let rep = NSBitmapImageRep(cgImage: image)
        // Setting the point size is what records the DPI in PNG and TIFF data.
        rep.size = pointSize
        return rep
    }
}

enum ImageFormat: String, CaseIterable {
    case png, jpg, tiff

    var fileType: NSBitmapImageRep.FileType {
        switch self {
        case .png: return .png
        case .jpg: return .jpeg
        case .tiff: return .tiff
        }
    }

    var contentType: UTType {
        switch self {
        case .png: return .png
        case .jpg: return .jpeg
        case .tiff: return .tiff
        }
    }

    init(pathExtension: String) {
        switch pathExtension.lowercased() {
        case "jpg", "jpeg": self = .jpg
        case "tif", "tiff": self = .tiff
        default: self = .png
        }
    }
}

enum Output {
    /// Called with the extension chosen in a save panel, so the app can
    /// remember it (spec 05, 5.3).
    static var onExtensionChosen: ((String) -> Void)?

    static func encode(_ output: OutputImage, as format: ImageFormat, quality: Int) -> Data? {
        var properties: [NSBitmapImageRep.PropertyKey: Any] = [:]
        if format == .jpg {
            // -1 means "let the app decide" (spec 05, 5.1).
            let factor = quality < 0 ? 0.9 : Double(quality) / 100
            properties[.compressionFactor] = factor
        }
        return output.bitmap.representation(using: format.fileType, properties: properties)
    }

    /// Puts the image on the general pasteboard as PNG and TIFF.
    @discardableResult
    static func copy(_ output: OutputImage) -> Bool {
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        let rep = output.bitmap
        var wrote = false
        if let png = rep.representation(using: .png, properties: [:]) {
            wrote = pasteboard.setData(png, forType: .png) || wrote
        }
        if let tiff = rep.tiffRepresentation {
            wrote = pasteboard.setData(tiff, forType: .tiff) || wrote
        }
        return wrote
    }

    static func copy(text: String) {
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        pasteboard.setString(text, forType: .string)
    }

    static func expand(_ path: String) -> URL {
        URL(fileURLWithPath: (path as NSString).expandingTildeInPath)
    }

    /// Writes to an explicit path. Returns the URL written.
    @discardableResult
    static func write(_ output: OutputImage, to url: URL, quality: Int) throws -> URL {
        let format = ImageFormat(pathExtension: url.pathExtension)
        guard let data = encode(output, as: format, quality: quality) else {
            throw CaptureError.failed("Could not encode the image as \(format.rawValue).")
        }
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try data.write(to: url, options: .atomic)
        return url
    }

    /// Saves into a folder using the file name template, never overwriting an
    /// existing file. Falls back to the nearest existing parent when the folder
    /// is missing and cannot be created (spec 01, 1.11).
    @discardableResult
    static func save(
        _ output: OutputImage, inFolder folder: String, settings: Settings, windowTitle: String?
    ) throws -> URL {
        var directory = expand(folder)
        var isDirectory: ObjCBool = false
        if !FileManager.default.fileExists(atPath: directory.path, isDirectory: &isDirectory) || !isDirectory.boolValue {
            do {
                try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            } catch {
                directory = directory.deletingLastPathComponent()
            }
        }
        let name = FileNameTemplate(settings.fileNameTemplate).render(date: Date(), windowTitle: windowTitle)
        let unique = FileNameTemplate.uniqued(name) {
            FileManager.default.fileExists(atPath: directory.appendingPathComponent($0).path)
        }
        return try write(output, to: directory.appendingPathComponent(unique), quality: settings.imageQuality)
    }

    /// Shows a save panel. `completion` receives the written URL, or nil when
    /// the user cancelled.
    static func saveWithPanel(
        _ output: OutputImage, settings: Settings, windowTitle: String?, level: NSWindow.Level? = nil,
        completion: @escaping (URL?) -> Void
    ) {
        let panel = NSSavePanel()
        // Above pins, which float; otherwise a pin could cover the panel.
        panel.level = level ?? NSWindow.Level(rawValue: NSWindow.Level.floating.rawValue + 1)
        let template = FileNameTemplate(settings.fileNameTemplate)
        var name = template.render(date: Date(), windowTitle: windowTitle)
        if settings.rememberLastExtension, !settings.lastExtension.isEmpty {
            name = (name as NSString).deletingPathExtension + "." + settings.lastExtension
        }
        panel.nameFieldStringValue = name
        panel.allowedContentTypes = ImageFormat.allCases.map(\.contentType)
        panel.canCreateDirectories = true
        panel.isExtensionHidden = false
        NSApp.activate(ignoringOtherApps: true)
        panel.begin { response in
            guard response == .OK, let url = panel.url else {
                completion(nil)
                return
            }
            do {
                let written = try write(output, to: url, quality: settings.imageQuality)
                let chosen = url.pathExtension.lowercased()
                if !chosen.isEmpty { onExtensionChosen?(chosen) }
                completion(written)
            } catch {
                Log.error("Save failed: \(error)")
                NSAlert(error: error).runModal()
                completion(nil)
            }
        }
    }
}
