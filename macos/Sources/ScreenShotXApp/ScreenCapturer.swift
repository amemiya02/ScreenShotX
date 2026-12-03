import AppKit
import ScreenCaptureKit

/// One display's frozen frame.
struct DisplayShot {
    let displayID: CGDirectDisplayID
    /// The display's frame in global top-left-origin points.
    let frame: CGRect
    /// Pixels per point.
    let scale: CGFloat
    let image: CGImage
}

/// A window on screen at the moment of capture, used for window detection.
struct DetectedWindow {
    let frame: CGRect
    let ownerPID: pid_t
    let title: String?
}

enum CaptureError: Error, CustomStringConvertible {
    case permissionDenied
    case noDisplays
    case failed(String)

    var description: String {
        switch self {
        case .permissionDenied: return L("Screen recording permission has not been granted.")
        case .noDisplays: return L("No display is available for capture.")
        case .failed(let reason): return reason
        }
    }
}

/// Grabs every display with ScreenCaptureKit, in physical pixels (spec 06, 6.2).
@MainActor
final class ScreenCapturer {
    private var content: SCShareableContent?
    private var reconfigurationObserver: NSObjectProtocol?

    init() {
        // The cached display list is stale after a monitor is plugged in or
        // removed; dropping it here is what keeps the next capture sharp and
        // correctly placed without restarting the app.
        reconfigurationObserver = NotificationCenter.default.addObserver(
            forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main
        ) { [weak self] _ in
            Task { @MainActor in
                self?.content = nil
                await self?.prewarm()
            }
        }
    }

    nonisolated static var hasPermission: Bool { CGPreflightScreenCaptureAccess() }

    /// Whether a cached display list still describes the displays that are
    /// attached now. A list fetched in the middle of a reconfiguration (for
    /// example while waking from sleep) can be out of date.
    private func isCurrent(_ shareable: SCShareableContent) -> Bool {
        let cached = Dictionary(uniqueKeysWithValues: shareable.displays.map { ($0.displayID, CGSize(width: $0.width, height: $0.height)) })
        let screens = NSScreen.screens
        guard cached.count == screens.count else { return false }
        return screens.allSatisfy { screen in
            guard let size = cached[screen.displayID] else { return false }
            return abs(size.width - screen.frame.width) < 1 && abs(size.height - screen.frame.height) < 1
        }
    }

    /// Fetching the shareable content is the slow part of a capture, so it is
    /// done ahead of time and reused.
    func prewarm() async {
        guard Self.hasPermission else { return }
        content = try? await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
    }

    func captureAll(showCursor: Bool) async throws -> [DisplayShot] {
        guard Self.hasPermission else { throw CaptureError.permissionDenied }
        let shareable: SCShareableContent
        if let content, isCurrent(content) {
            shareable = content
        } else {
            do {
                shareable = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
                content = shareable
            } catch {
                throw CaptureError.failed("Could not list displays: \(error.localizedDescription)")
            }
        }
        guard !shareable.displays.isEmpty else { throw CaptureError.noDisplays }

        let scales = Dictionary(
            uniqueKeysWithValues: NSScreen.screens.map { ($0.displayID, $0.backingScaleFactor) })

        let shots = await withTaskGroup(of: DisplayShot?.self) { group in
            for display in shareable.displays {
                let scale = scales[display.displayID] ?? 1
                group.addTask {
                    let filter = SCContentFilter(display: display, excludingWindows: [])
                    let configuration = SCStreamConfiguration()
                    configuration.width = Int((CGFloat(display.width) * scale).rounded())
                    configuration.height = Int((CGFloat(display.height) * scale).rounded())
                    configuration.showsCursor = showCursor
                    configuration.captureResolution = .best
                    configuration.scalesToFit = false
                    do {
                        let image = try await SCScreenshotManager.captureImage(
                            contentFilter: filter, configuration: configuration)
                        return DisplayShot(
                            displayID: display.displayID, frame: CGDisplayBounds(display.displayID), scale: scale,
                            image: image)
                    } catch {
                        // One display failing must not cost the others.
                        Log.error("Display \(display.displayID) could not be captured: \(error.localizedDescription)")
                        return nil
                    }
                }
            }
            var shots: [DisplayShot] = []
            for await shot in group {
                // Mirrored displays report the same frame; one copy is enough.
                if let shot, !shots.contains(where: { $0.frame == shot.frame }) { shots.append(shot) }
            }
            // Stable order: main display first, then left to right.
            return shots.sorted { ($0.frame.minX, $0.frame.minY) < ($1.frame.minX, $1.frame.minY) }
        }
        guard !shots.isEmpty else {
            content = nil
            throw CaptureError.failed(L("No display could be captured."))
        }
        return shots
    }

    /// Blank frames for the whiteboard, one per display.
    static func blankShots(color: CGColor = CGColor(gray: 1, alpha: 1)) -> [DisplayShot] {
        NSScreen.screens.compactMap { screen in
            let scale = screen.backingScaleFactor
            let width = Int((screen.frame.width * scale).rounded()), height = Int((screen.frame.height * scale).rounded())
            guard
                let context = CGContext(
                    data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                    space: CGColorSpace(name: CGColorSpace.sRGB)!,
                    bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)
            else { return nil }
            context.setFillColor(color)
            context.fill(CGRect(x: 0, y: 0, width: width, height: height))
            guard let image = context.makeImage() else { return nil }
            return DisplayShot(displayID: screen.displayID, frame: screen.cgFrame, scale: scale, image: image)
        }
    }

    /// Normal application windows, front to back, in global top-left-origin
    /// points. Fully transparent windows and our own windows are skipped
    /// (spec 01, 1.5).
    nonisolated static func visibleWindows() -> [DetectedWindow] {
        let options: CGWindowListOption = [.optionOnScreenOnly, .excludeDesktopElements]
        guard let list = CGWindowListCopyWindowInfo(options, kCGNullWindowID) as? [[String: Any]] else { return [] }
        let ownPID = ProcessInfo.processInfo.processIdentifier
        var result: [DetectedWindow] = []
        for entry in list {
            guard let layer = entry[kCGWindowLayer as String] as? Int, layer == 0,
                let pid = entry[kCGWindowOwnerPID as String] as? pid_t, pid != ownPID,
                let boundsDictionary = entry[kCGWindowBounds as String] as? [String: Any],
                let bounds = CGRect(dictionaryRepresentation: boundsDictionary as CFDictionary),
                bounds.width >= 8, bounds.height >= 8
            else { continue }
            if let alpha = entry[kCGWindowAlpha as String] as? Double, alpha <= 0.01 { continue }
            result.append(
                DetectedWindow(frame: bounds, ownerPID: pid, title: entry[kCGWindowName as String] as? String))
        }
        return result
    }
}

enum ImageComposer {
    /// Cuts `region` (global points) out of the frozen frames. When the region
    /// spans displays with different scale factors the result uses the highest
    /// one, so nothing is downsampled.
    static func crop(_ region: CGRect, from shots: [DisplayShot]) -> (image: CGImage, scale: CGFloat)? {
        let involved = shots.filter { $0.frame.intersects(region) }
        guard !involved.isEmpty else { return nil }
        let scale = involved.map(\.scale).max() ?? 1

        // The fast path is only right when the display covers the whole region;
        // a region reaching into space no display covers goes through the
        // general path, which leaves that part transparent and keeps the size.
        if involved.count == 1, let shot = involved.first, shot.frame.contains(region) {
            let local = region.intersection(shot.frame).offsetBy(dx: -shot.frame.minX, dy: -shot.frame.minY)
            let pixels = CGRect(
                x: (local.minX * shot.scale).rounded(), y: (local.minY * shot.scale).rounded(),
                width: (local.width * shot.scale).rounded(), height: (local.height * shot.scale).rounded())
            guard let image = shot.image.cropping(to: pixels) else { return nil }
            return (image, shot.scale)
        }

        let width = Int((region.width * scale).rounded())
        let height = Int((region.height * scale).rounded())
        guard width > 0, height > 0,
            let context = CGContext(
                data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                space: CGColorSpace(name: CGColorSpace.sRGB)!,
                bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)
        else { return nil }
        context.interpolationQuality = .high
        for shot in involved {
            // Position of this display inside the region, in output pixels.
            // CoreGraphics contexts are bottom-left origin, hence the flip.
            let x = (shot.frame.minX - region.minX) * scale
            let top = (shot.frame.minY - region.minY) * scale
            let w = shot.frame.width * scale
            let h = shot.frame.height * scale
            context.draw(shot.image, in: CGRect(x: x, y: CGFloat(height) - top - h, width: w, height: h))
        }
        guard let image = context.makeImage() else { return nil }
        return (image, scale)
    }

    /// Paints the captured pointer onto an image whose top-left corner is at
    /// `origin` in global points.
    static func overlay(_ cursor: CursorLayer, on base: OutputImage, origin: CGPoint) -> OutputImage {
        guard
            let context = CGContext(
                data: nil, width: base.image.width, height: base.image.height, bitsPerComponent: 8, bytesPerRow: 0,
                space: base.image.colorSpace ?? CGColorSpace(name: CGColorSpace.sRGB)!,
                bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)
        else { return base }
        let height = CGFloat(base.image.height)
        context.draw(base.image, in: CGRect(x: 0, y: 0, width: CGFloat(base.image.width), height: height))
        let x = (cursor.frame.minX - origin.x) * base.scale
        let top = (cursor.frame.minY - origin.y) * base.scale
        let w = cursor.frame.width * base.scale, h = cursor.frame.height * base.scale
        context.interpolationQuality = .high
        context.draw(cursor.image, in: CGRect(x: x, y: height - top - h, width: w, height: h))
        guard let image = context.makeImage() else { return base }
        return OutputImage(image: image, scale: base.scale)
    }

    /// The colour of the pixel under a global point.
    static func color(at point: CGPoint, in shots: [DisplayShot]) -> (red: UInt8, green: UInt8, blue: UInt8)? {
        guard let shot = shots.first(where: { $0.frame.contains(point) }) else { return nil }
        let px = Int(((point.x - shot.frame.minX) * shot.scale).rounded(.down))
        let py = Int(((point.y - shot.frame.minY) * shot.scale).rounded(.down))
        guard let pixel = shot.image.cropping(to: CGRect(x: px, y: py, width: 1, height: 1)) else { return nil }
        var bytes = [UInt8](repeating: 0, count: 4)
        guard
            let context = CGContext(
                data: &bytes, width: 1, height: 1, bitsPerComponent: 8, bytesPerRow: 4,
                space: CGColorSpace(name: CGColorSpace.sRGB)!,
                bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else { return nil }
        context.draw(pixel, in: CGRect(x: 0, y: 0, width: 1, height: 1))
        return (bytes[0], bytes[1], bytes[2])
    }
}
