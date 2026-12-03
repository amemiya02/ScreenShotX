// Draws the application icon and writes Resources/AppIcon.icns.
//
// Usage: swift Scripts/make-icon.swift
//
// The mark is the same as the menu-bar icon: four corner brackets around a
// dot. It is drawn in code so the repository holds no artwork from elsewhere.
import AppKit

func drawIcon(pixels: Int) -> Data {
    let size = CGFloat(pixels)
    let context = CGContext(
        data: nil, width: pixels, height: pixels, bitsPerComponent: 8, bytesPerRow: 0,
        space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    // The system icon grid: a rounded square inset from the canvas.
    let inset = size * 0.098
    let plate = CGRect(x: inset, y: inset, width: size - inset * 2, height: size - inset * 2)
    let radius = plate.width * 0.225
    let path = CGPath(roundedRect: plate, cornerWidth: radius, cornerHeight: radius, transform: nil)

    context.saveGState()
    context.setShadow(
        offset: CGSize(width: 0, height: -size * 0.012), blur: size * 0.03,
        color: CGColor(gray: 0, alpha: 0.3))
    context.addPath(path)
    context.setFillColor(CGColor(srgbRed: 0.16, green: 0.42, blue: 0.95, alpha: 1))
    context.fillPath()
    context.restoreGState()

    context.saveGState()
    context.addPath(path)
    context.clip()
    let gradient = CGGradient(
        colorsSpace: CGColorSpace(name: CGColorSpace.sRGB)!,
        colors: [
            CGColor(srgbRed: 0.30, green: 0.62, blue: 1.0, alpha: 1), CGColor(srgbRed: 0.11, green: 0.33, blue: 0.86, alpha: 1),
        ] as CFArray, locations: [0, 1])!
    context.drawLinearGradient(
        gradient, start: CGPoint(x: plate.midX, y: plate.maxY), end: CGPoint(x: plate.midX, y: plate.minY), options: [])
    context.restoreGState()

    // Brackets.
    let frame = plate.insetBy(dx: plate.width * 0.21, dy: plate.width * 0.21)
    let arm = frame.width * 0.27
    context.setStrokeColor(CGColor(gray: 1, alpha: 1))
    context.setLineWidth(plate.width * 0.07)
    context.setLineCap(.round)
    context.setLineJoin(.round)
    let corners: [(CGPoint, CGFloat, CGFloat)] = [
        (CGPoint(x: frame.minX, y: frame.minY), 1, 1), (CGPoint(x: frame.maxX, y: frame.minY), -1, 1),
        (CGPoint(x: frame.maxX, y: frame.maxY), -1, -1), (CGPoint(x: frame.minX, y: frame.maxY), 1, -1),
    ]
    for (corner, sx, sy) in corners {
        context.move(to: CGPoint(x: corner.x + arm * sx, y: corner.y))
        context.addLine(to: corner)
        context.addLine(to: CGPoint(x: corner.x, y: corner.y + arm * sy))
    }
    context.strokePath()

    // The dot.
    let dot = plate.width * 0.085
    context.setFillColor(CGColor(gray: 1, alpha: 1))
    context.fillEllipse(in: CGRect(x: plate.midX - dot, y: plate.midY - dot, width: dot * 2, height: dot * 2))

    let rep = NSBitmapImageRep(cgImage: context.makeImage()!)
    return rep.representation(using: .png, properties: [:])!
}

let root = URL(fileURLWithPath: CommandLine.arguments[0]).deletingLastPathComponent().deletingLastPathComponent()
let iconset = FileManager.default.temporaryDirectory.appendingPathComponent("ScreenShotX-\(UUID().uuidString).iconset")
try FileManager.default.createDirectory(at: iconset, withIntermediateDirectories: true)
for points in [16, 32, 128, 256, 512] {
    try drawIcon(pixels: points).write(to: iconset.appendingPathComponent("icon_\(points)x\(points).png"))
    try drawIcon(pixels: points * 2).write(to: iconset.appendingPathComponent("icon_\(points)x\(points)@2x.png"))
}
let output = root.appendingPathComponent("Resources/AppIcon.icns")
let tool = Process()
tool.executableURL = URL(fileURLWithPath: "/usr/bin/iconutil")
tool.arguments = ["-c", "icns", iconset.path, "-o", output.path]
try tool.run()
tool.waitUntilExit()
try? FileManager.default.removeItem(at: iconset)
print(tool.terminationStatus == 0 ? "Wrote \(output.path)" : "iconutil failed")
