import AppKit
import ScreenShotXCore

/// Turns clipboard content into bitmaps for pinning (spec 03, 3.2).
enum PinRendering {
    static var screenScale: CGFloat { NSScreen.main?.backingScaleFactor ?? 2 }

    static func snapshot(of pasteboard: NSPasteboard = .general) -> ClipboardSnapshot {
        let urls =
            (pasteboard.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL]) ?? []
        let types = pasteboard.types ?? []
        let hasImage = types.contains(.png) || types.contains(.tiff)
        return ClipboardSnapshot(
            hasImage: hasImage,
            html: pasteboard.string(forType: .html),
            text: pasteboard.string(forType: .string),
            filePaths: urls.map(\.path))
    }

    /// The bitmap on the pasteboard, with the scale it should be shown at.
    static func image(from pasteboard: NSPasteboard = .general) -> OutputImage? {
        for type in [NSPasteboard.PasteboardType.png, .tiff] {
            guard let data = pasteboard.data(forType: type), let rep = NSBitmapImageRep(data: data),
                let cgImage = rep.cgImage
            else { continue }
            return OutputImage(image: cgImage, scale: scale(of: rep))
        }
        return nil
    }

    /// The image carried by a drag: an image file, or bitmap data.
    static func droppedImage(from pasteboard: NSPasteboard) -> OutputImage? {
        let urls =
            (pasteboard.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL]) ?? []
        if let file = urls.first(where: { ClipboardClassifier.isImageFile($0.path) }) { return image(fromFile: file.path) }
        return image(from: pasteboard)
    }

    static func image(fromFile path: String) -> OutputImage? {
        guard let data = try? Data(contentsOf: URL(fileURLWithPath: path)), let rep = NSBitmapImageRep(data: data),
            let cgImage = rep.cgImage
        else { return nil }
        return OutputImage(image: cgImage, scale: scale(of: rep))
    }

    /// Pixels per point as recorded in the image's DPI. Anything implausible is
    /// treated as 1.
    private static func scale(of rep: NSBitmapImageRep) -> CGFloat {
        guard rep.size.width > 0 else { return 1 }
        let ratio = CGFloat(rep.pixelsWide) / rep.size.width
        return (ratio >= 0.9 && ratio <= 4.1) ? ratio : 1
    }

    static func image(fromText text: String, settings: Settings) -> OutputImage? {
        let attributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: settings.textPinFontSize),
            .foregroundColor: NSColor.black,
        ]
        return image(from: NSAttributedString(string: text, attributes: attributes), settings: settings)
    }

    static func image(fromHTML html: String, settings: Settings) -> OutputImage? {
        guard let data = html.data(using: .utf8),
            let attributed = try? NSAttributedString(
                data: data,
                options: [
                    .documentType: NSAttributedString.DocumentType.html,
                    .characterEncoding: String.Encoding.utf8.rawValue,
                ], documentAttributes: nil), attributed.length > 0
        else { return nil }
        return image(from: attributed, settings: settings)
    }

    private static func image(from text: NSAttributedString, settings: Settings) -> OutputImage? {
        let margin = CGFloat(settings.textPinMargin)
        let maxTextWidth = max(20, CGFloat(settings.textPinMaxWidth) - margin * 2)
        let bounds = text.boundingRect(
            with: CGSize(width: maxTextWidth, height: .greatestFiniteMagnitude),
            options: [.usesLineFragmentOrigin, .usesFontLeading])
        let size = CGSize(
            width: ceil(bounds.width) + margin * 2, height: ceil(bounds.height) + margin * 2)
        return draw(size: size) { _ in
            NSColor.white.setFill()
            NSRect(origin: .zero, size: size).fill()
            text.draw(
                with: NSRect(x: margin, y: margin, width: ceil(bounds.width), height: ceil(bounds.height)),
                options: [.usesLineFragmentOrigin, .usesFontLeading])
        }
    }

    /// A colour card: a strip of the colour above one row per format.
    static func image(fromColor color: PixelColor, settings: Settings) -> OutputImage? {
        let options = ColorFormatOptions(uppercaseHex: settings.uppercaseHex, omitHash: false)
        let rows: [(String, String)] = [
            ("RGB", color.formatted(.rgb, options: options)),
            ("RGB", color.formatted(.rgbFloat, options: options)),
            ("HSV", color.formatted(.hsv, options: options)),
            ("HSL", color.formatted(.hsl, options: options)),
            ("HSI", color.formatted(.hsi, options: options)),
            ("HEX", color.formatted(.hex, options: options)),
        ]
        let font = NSFont.monospacedSystemFont(ofSize: 12, weight: .regular)
        let attributes: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: NSColor.black]
        let rowHeight: CGFloat = 20
        let stripHeight: CGFloat = 28
        let width: CGFloat = 170
        let size = CGSize(width: width, height: stripHeight + rowHeight * CGFloat(rows.count) + 8)
        return draw(size: size) { _ in
            NSColor.white.setFill()
            NSRect(origin: .zero, size: size).fill()
            NSColor(
                srgbRed: CGFloat(color.red) / 255, green: CGFloat(color.green) / 255, blue: CGFloat(color.blue) / 255,
                alpha: 1
            ).setFill()
            // The drawing context is flipped, so y = 0 is the top edge.
            NSRect(x: 0, y: 0, width: width, height: stripHeight).fill()
            for (index, row) in rows.enumerated() {
                let y = stripHeight + 4 + rowHeight * CGFloat(index)
                ("\(row.0):" as NSString).draw(at: NSPoint(x: 8, y: y + 2), withAttributes: attributes)
                let value = row.1 as NSString
                let valueWidth = value.size(withAttributes: attributes).width
                value.draw(at: NSPoint(x: width - 8 - valueWidth, y: y + 2), withAttributes: attributes)
            }
        }
    }

    /// Renders into a bitmap at the main screen's scale. The context is
    /// flipped (top-left origin) to match text layout.
    private static func draw(size: CGSize, _ body: (CGContext) -> Void) -> OutputImage? {
        let scale = screenScale
        let width = Int((size.width * scale).rounded()), height = Int((size.height * scale).rounded())
        guard width > 0, height > 0, width <= 20000, height <= 20000,
            let context = CGContext(
                data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                space: CGColorSpace(name: CGColorSpace.sRGB)!,
                bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)
        else { return nil }
        context.translateBy(x: 0, y: CGFloat(height))
        context.scaleBy(x: scale, y: -scale)
        let graphics = NSGraphicsContext(cgContext: context, flipped: true)
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = graphics
        body(context)
        NSGraphicsContext.restoreGraphicsState()
        guard let image = context.makeImage() else { return nil }
        return OutputImage(image: image, scale: scale)
    }

    /// Applies a pin's rotation and flips to its bitmap, for copy and save.
    static func transformed(_ image: CGImage, quarterTurns: Int, flipH: Bool, flipV: Bool) -> CGImage {
        let turns = ((quarterTurns % 4) + 4) % 4
        guard turns != 0 || flipH || flipV else { return image }
        let sourceWidth = CGFloat(image.width), sourceHeight = CGFloat(image.height)
        let swapped = turns % 2 == 1
        let width = swapped ? image.height : image.width
        let height = swapped ? image.width : image.height
        guard
            let context = CGContext(
                data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                space: CGColorSpace(name: CGColorSpace.sRGB)!,
                bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)
        else { return image }
        context.translateBy(x: CGFloat(width) / 2, y: CGFloat(height) / 2)
        // Flips are applied in screen space, after the rotation.
        context.scaleBy(x: flipH ? -1 : 1, y: flipV ? -1 : 1)
        // CoreGraphics rotates counter-clockwise for positive angles.
        context.rotate(by: -CGFloat(turns) * .pi / 2)
        context.draw(
            image, in: CGRect(x: -sourceWidth / 2, y: -sourceHeight / 2, width: sourceWidth, height: sourceHeight))
        return context.makeImage() ?? image
    }
}
