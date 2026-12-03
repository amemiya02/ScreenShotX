import AppKit
import CoreImage
import ScreenShotXCore

/// Draws annotations. The same code draws the live preview on the capture
/// screen and the final image, so what is saved is what was shown.
enum AnnotationRenderer {
    private static let ciContext = CIContext(options: [.useSoftwareRenderer: false])

    /// Processed mosaic and blur patches. The capture screen redraws on every
    /// pointer move, and recomputing a blur each time would make it lag.
    private struct EffectKey: Hashable {
        let base: ObjectIdentifier
        let tool: AnnotationTool
        let pixels: CGRect
        let strength: CGFloat
    }
    private static var effectCache: [EffectKey: CGImage] = [:]

    /// The cache is keyed by the identity of the base image, which is only
    /// unique while that image is alive. Called when an editing session ends.
    static func resetCache() { effectCache.removeAll() }

    /// Draws into a context that is already set up as the selection's space:
    /// origin at its top-left corner, y down, one unit per point.
    ///
    /// - Parameters:
    ///   - base: the unannotated pixels of the selection, needed by mosaic and
    ///     blur, which rework what is underneath them.
    ///   - baseSize: the size of `base` in points.
    static func draw(_ annotations: [Annotation], base: CGImage?, baseSize: CGSize, in context: CGContext) {
        for annotation in annotations { draw(annotation, base: base, baseSize: baseSize, in: context) }
    }

    private static func color(_ style: AnnotationStyle) -> CGColor {
        CGColor(
            srgbRed: CGFloat(style.color.red) / 255, green: CGFloat(style.color.green) / 255,
            blue: CGFloat(style.color.blue) / 255, alpha: CGFloat(style.opacity))
    }

    private static func draw(_ annotation: Annotation, base: CGImage?, baseSize: CGSize, in context: CGContext) {
        let style = annotation.style
        context.saveGState()
        defer { context.restoreGState() }
        context.setStrokeColor(color(style))
        context.setFillColor(color(style))
        context.setLineWidth(CGFloat(style.lineWidth))
        context.setLineJoin(.round)
        context.setLineCap(.round)

        switch annotation.tool {
        case .rectangle:
            context.setLineJoin(.miter)
            context.stroke(annotation.box)
        case .ellipse:
            context.strokeEllipse(in: annotation.box)
        case .line:
            guard annotation.points.count >= 2 else { return }
            context.move(to: annotation.points[0])
            context.addLine(to: annotation.points[1])
            context.strokePath()
        case .arrow:
            guard annotation.points.count >= 2 else { return }
            let start = annotation.points[0], tip = annotation.points[1]
            let width = CGFloat(style.lineWidth)
            context.move(to: start)
            context.addLine(to: AnnotationGeometry.arrowShaftEnd(from: start, to: tip, lineWidth: width))
            context.strokePath()
            let head = AnnotationGeometry.arrowHead(from: start, to: tip, lineWidth: width)
            context.move(to: head[0])
            context.addLine(to: head[1])
            context.addLine(to: head[2])
            context.closePath()
            context.fillPath()
        case .pencil, .marker:
            guard let first = annotation.points.first else { return }
            if annotation.tool == .marker {
                // A flat tip reads as a highlighter. Plain translucency rather
                // than a multiply blend: multiply is invisible on dark
                // backgrounds, which is where terminals and editors live.
                context.setLineCap(.butt)
            }
            context.move(to: first)
            let points = annotation.points
            if points.count > 2 {
                // Quadratic segments through the midpoints smooth the path.
                for index in 1..<points.count - 1 {
                    let mid = CGPoint(
                        x: (points[index].x + points[index + 1].x) / 2, y: (points[index].y + points[index + 1].y) / 2)
                    context.addQuadCurve(to: mid, control: points[index])
                }
                context.addLine(to: points[points.count - 1])
            } else if points.count == 2 {
                context.addLine(to: points[1])
            }
            context.strokePath()
        case .eraser:
            // The stroke becomes a window onto the unannotated picture.
            guard let base, annotation.points.count >= 2 else { return }
            context.move(to: annotation.points[0])
            for point in annotation.points.dropFirst() { context.addLine(to: point) }
            context.replacePathWithStrokedPath()
            context.clip()
            context.translateBy(x: 0, y: baseSize.height)
            context.scaleBy(x: 1, y: -1)
            context.draw(base, in: CGRect(origin: .zero, size: baseSize))
        case .number:
            guard let center = annotation.points.first, let text = annotation.text else { return }
            let radius = AnnotationGeometry.badgeRadius(lineWidth: CGFloat(style.lineWidth))
            context.fillEllipse(in: CGRect(x: center.x - radius, y: center.y - radius, width: radius * 2, height: radius * 2))
            // White digits, or black on a light badge.
            let luminance = 0.299 * Double(style.color.red) + 0.587 * Double(style.color.green) + 0.114 * Double(style.color.blue)
            let attributes: [NSAttributedString.Key: Any] = [
                .font: NSFont.systemFont(ofSize: radius * (text.count > 2 ? 0.85 : 1.15), weight: .bold),
                .foregroundColor: luminance > 170 ? NSColor.black : NSColor.white,
            ]
            let size = (text as NSString).size(withAttributes: attributes)
            let graphics = NSGraphicsContext(cgContext: context, flipped: true)
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = graphics
            (text as NSString).draw(
                at: CGPoint(x: center.x - size.width / 2, y: center.y - size.height / 2), withAttributes: attributes)
            NSGraphicsContext.restoreGraphicsState()
        case .mosaic, .blur:
            drawEffect(annotation, base: base, baseSize: baseSize, in: context)
        case .text:
            guard let text = annotation.text, let origin = annotation.points.first else { return }
            let attributes = textAttributes(for: style)
            let graphics = NSGraphicsContext(cgContext: context, flipped: true)
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = graphics
            (text as NSString).draw(at: origin, withAttributes: attributes)
            NSGraphicsContext.restoreGraphicsState()
        }
    }

    static func textAttributes(for style: AnnotationStyle) -> [NSAttributedString.Key: Any] {
        [
            .font: NSFont.systemFont(ofSize: CGFloat(style.fontSize), weight: .medium),
            .foregroundColor: NSColor(cgColor: color(style)) ?? .red,
        ]
    }

    private static func drawEffect(_ annotation: Annotation, base: CGImage?, baseSize: CGSize, in context: CGContext) {
        let box = annotation.box.intersection(CGRect(origin: .zero, size: baseSize))
        guard let base, !box.isNull, box.width >= 1, box.height >= 1, baseSize.width > 0 else { return }
        let scale = CGFloat(base.width) / baseSize.width
        let pixels = CGRect(
            x: (box.minX * scale).rounded(), y: (box.minY * scale).rounded(), width: (box.width * scale).rounded(),
            height: (box.height * scale).rounded())
        let strength = max(2, CGFloat(annotation.style.strength))
        let key = EffectKey(base: ObjectIdentifier(base), tool: annotation.tool, pixels: pixels, strength: strength)
        let processed: CGImage
        if let cached = effectCache[key] {
            processed = cached
        } else {
            guard let crop = base.cropping(to: pixels) else { return }
            let made =
                annotation.tool == .mosaic
                ? pixellated(crop, block: strength * scale) : blurred(crop, radius: strength * scale / 2)
            guard let made else { return }
            // A shape being dragged produces a new key per frame; keep the
            // cache from growing without bound.
            if effectCache.count > 64 { effectCache.removeAll() }
            effectCache[key] = made
            processed = made
        }
        // The context is y-down; CGImages draw y-up.
        context.translateBy(x: box.minX, y: box.maxY)
        context.scaleBy(x: 1, y: -1)
        context.interpolationQuality = annotation.tool == .mosaic ? .none : .high
        context.draw(processed, in: CGRect(origin: .zero, size: box.size))
    }

    /// Averages the image down to one sample per block; drawing it back up
    /// without interpolation gives the mosaic.
    private static func pixellated(_ image: CGImage, block: CGFloat) -> CGImage? {
        let width = max(1, Int((CGFloat(image.width) / block).rounded(.up)))
        let height = max(1, Int((CGFloat(image.height) / block).rounded(.up)))
        guard
            let context = CGContext(
                data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                space: CGColorSpace(name: CGColorSpace.sRGB)!,
                bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)
        else { return nil }
        context.interpolationQuality = .medium
        context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
        return context.makeImage()
    }

    private static func blurred(_ image: CGImage, radius: CGFloat) -> CGImage? {
        let input = CIImage(cgImage: image)
        // Clamping first keeps the edges from fading to transparent.
        let output = input.clampedToExtent().applyingGaussianBlur(sigma: Double(radius)).cropped(to: input.extent)
        return ciContext.createCGImage(output, from: input.extent)
    }

    /// The selection's pixels with the annotations painted on.
    static func compose(_ base: OutputImage, annotations: [Annotation]) -> OutputImage {
        guard !annotations.isEmpty,
            let context = CGContext(
                data: nil, width: base.image.width, height: base.image.height, bitsPerComponent: 8, bytesPerRow: 0,
                space: base.image.colorSpace ?? CGColorSpace(name: CGColorSpace.sRGB)!,
                bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)
        else { return base }
        let height = CGFloat(base.image.height)
        context.draw(base.image, in: CGRect(x: 0, y: 0, width: CGFloat(base.image.width), height: height))
        // Switch to the selection's space: top-left origin, points.
        context.translateBy(x: 0, y: height)
        context.scaleBy(x: base.scale, y: -base.scale)
        draw(annotations, base: base.image, baseSize: base.pointSize, in: context)
        guard let image = context.makeImage() else { return base }
        return OutputImage(image: image, scale: base.scale)
    }
}
