import AppKit
import SwiftUI

/// Colours, fonts and surfaces shared by every piece of our own interface.
///
/// On macOS 26 and later the floating surfaces (toolbars, toasts) use the
/// system's Liquid Glass; earlier systems get a blurred material instead.
enum Theme {
    static var accent: NSColor { NSColor.controlAccentColor.usingColorSpace(.sRGB) ?? .systemBlue }
    /// The dimming over everything outside the capture region.
    static let mask = NSColor(white: 0, alpha: 0.45)
    /// Heads-up panels drawn on the capture screen: size label, key tips,
    /// magnifier.
    static let panel = NSColor(white: 0.07, alpha: 0.80)
    static let panelStroke = NSColor(white: 1, alpha: 0.14)
    static let panelText = NSColor(white: 1, alpha: 0.96)
    static let panelSecondaryText = NSColor(white: 1, alpha: 0.62)
    static let keyCap = NSColor(white: 1, alpha: 0.13)
    static let monospaced = NSFont.monospacedDigitSystemFont(ofSize: 12, weight: .medium)

    static func rounded(_ size: CGFloat, weight: NSFont.Weight = .regular) -> NSFont {
        let font = NSFont.systemFont(ofSize: size, weight: weight)
        guard let descriptor = font.fontDescriptor.withDesign(.rounded) else { return font }
        return NSFont(descriptor: descriptor, size: size) ?? font
    }

    /// Fills a heads-up panel with its hairline outline.
    static func fillPanel(_ rect: CGRect, radius: CGFloat) {
        let path = NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius)
        panel.setFill()
        path.fill()
        panelStroke.setStroke()
        let outline = NSBezierPath(roundedRect: rect.insetBy(dx: 0.5, dy: 0.5), xRadius: radius - 0.5, yRadius: radius - 0.5)
        outline.lineWidth = 1
        outline.stroke()
    }
}

// MARK: SwiftUI surfaces

extension View {
    /// A floating surface: Liquid Glass where the system has it, a blurred
    /// material otherwise. `withinWindow` blurs what the same window draws
    /// below (the capture screen); otherwise what is behind the window.
    @ViewBuilder
    func floatingSurface<S: Shape>(in shape: S, withinWindow: Bool = false) -> some View {
        if #available(macOS 26.0, *) {
            self.glassEffect(.regular, in: shape)
        } else {
            self.background {
                VisualEffectBackground(material: .hudWindow, blending: withinWindow ? .withinWindow : .behindWindow)
                    .clipShape(shape)
                    .overlay(shape.stroke(Color.primary.opacity(0.12), lineWidth: 1))
            }
        }
    }
}

struct VisualEffectBackground: NSViewRepresentable {
    let material: NSVisualEffectView.Material
    let blending: NSVisualEffectView.BlendingMode

    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.material = material
        view.blendingMode = blending
        view.state = .active
        return view
    }

    func updateNSView(_ view: NSVisualEffectView, context: Context) {
        view.material = material
        view.blendingMode = blending
    }
}

/// A key or shortcut drawn as a keyboard key.
struct KeyCap: View {
    let text: String
    var prominent = false

    var body: some View {
        Text(text)
            .font(.system(size: 11.5, weight: .medium, design: .rounded))
            .monospacedDigit()
            .padding(.horizontal, 7)
            .padding(.vertical, 3)
            .frame(minWidth: 22)
            .background {
                RoundedRectangle(cornerRadius: 6, style: .continuous)
                    .fill(prominent ? AnyShapeStyle(Color.accentColor.opacity(0.18)) : AnyShapeStyle(.quaternary))
            }
            .overlay {
                RoundedRectangle(cornerRadius: 6, style: .continuous)
                    .strokeBorder(Color.primary.opacity(0.10), lineWidth: 1)
            }
    }
}

/// The coloured rounded square behind a sidebar or section symbol, in the
/// manner of System Settings.
struct SymbolTile: View {
    let symbol: String
    let color: Color
    var size: CGFloat = 22

    var body: some View {
        Image(systemName: symbol)
            .font(.system(size: size * 0.55, weight: .semibold))
            .foregroundStyle(.white)
            .frame(width: size, height: size)
            .background {
                RoundedRectangle(cornerRadius: size * 0.27, style: .continuous)
                    .fill(color.gradient)
            }
    }
}
