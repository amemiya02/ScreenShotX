import Foundation

/// An 8-bit sRGB colour.
public struct RGBColor: Equatable, Hashable, Codable, Sendable {
    public var red: UInt8
    public var green: UInt8
    public var blue: UInt8

    public init(red: UInt8, green: UInt8, blue: UInt8) {
        self.red = red
        self.green = green
        self.blue = blue
    }
}

public enum ColorFormat: String, CaseIterable, Codable, Sendable {
    case rgb, hex, rgbFloat, hsv, hsl, hsi
}

public struct ColorFormatOptions: Equatable, Codable, Sendable {
    public var uppercaseHex: Bool
    public var omitHash: Bool

    public init(uppercaseHex: Bool = false, omitHash: Bool = false) {
        self.uppercaseHex = uppercaseHex
        self.omitHash = omitHash
    }
}

extension RGBColor {
    private var unit: (r: Double, g: Double, b: Double) {
        (Double(red) / 255, Double(green) / 255, Double(blue) / 255)
    }

    /// Hue in degrees, 0..<360. Greys report 0 (spec 01, 1.6).
    public var hue: Double {
        let (r, g, b) = unit
        let maxV = max(r, g, b), minV = min(r, g, b)
        let delta = maxV - minV
        guard delta > 0 else { return 0 }
        var h: Double
        if maxV == r {
            h = ((g - b) / delta).truncatingRemainder(dividingBy: 6)
        } else if maxV == g {
            h = (b - r) / delta + 2
        } else {
            h = (r - g) / delta + 4
        }
        h *= 60
        return h < 0 ? h + 360 : h
    }

    /// HSV with S and V as percentages 0...100.
    public var hsv: (h: Double, s: Double, v: Double) {
        let (r, g, b) = unit
        let maxV = max(r, g, b), minV = min(r, g, b)
        let s = maxV == 0 ? 0 : (maxV - minV) / maxV
        return (hue, s * 100, maxV * 100)
    }

    /// HSL with S and L as percentages 0...100.
    public var hsl: (h: Double, s: Double, l: Double) {
        let (r, g, b) = unit
        let maxV = max(r, g, b), minV = min(r, g, b)
        let l = (maxV + minV) / 2
        let delta = maxV - minV
        let s = delta == 0 ? 0 : delta / (1 - abs(2 * l - 1))
        return (hue, s * 100, l * 100)
    }

    /// HSI with S and I as percentages 0...100.
    public var hsi: (h: Double, s: Double, i: Double) {
        let (r, g, b) = unit
        let i = (r + g + b) / 3
        let s = i == 0 ? 0 : 1 - min(r, g, b) / i
        return (hue, s * 100, i * 100)
    }

    public func formatted(_ format: ColorFormat, options: ColorFormatOptions = .init()) -> String {
        func whole(_ value: Double) -> String { String(Int(value.rounded())) }
        // 359.6 rounds to 360, which is the same hue as 0.
        func degrees(_ value: Double) -> String { String(Int(value.rounded()) % 360) }
        switch format {
        case .rgb:
            return "\(red), \(green), \(blue)"
        case .hex:
            let digits = String(format: options.uppercaseHex ? "%02X%02X%02X" : "%02x%02x%02x", red, green, blue)
            return options.omitHash ? digits : "#" + digits
        case .rgbFloat:
            let (r, g, b) = unit
            return String(format: "%.2f, %.2f, %.2f", r, g, b)
        case .hsv:
            let c = hsv
            return "\(degrees(c.h)), \(whole(c.s)), \(whole(c.v))"
        case .hsl:
            let c = hsl
            return "\(degrees(c.h)), \(whole(c.s)), \(whole(c.l))"
        case .hsi:
            let c = hsi
            return "\(degrees(c.h)), \(whole(c.s)), \(whole(c.i))"
        }
    }

    /// Recognises clipboard text that is a colour value (spec 03, 3.2):
    /// `#RGB`, `#RRGGBB`, three integers 0-255, or three decimals 0-1.
    /// Deliberately strict so that ordinary text is not mistaken for a colour.
    public static func parse(_ text: String) -> RGBColor? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, trimmed.count <= 40 else { return nil }

        if trimmed.hasPrefix("#") {
            let digits = String(trimmed.dropFirst())
            guard digits.allSatisfy(\.isHexDigit) else { return nil }
            var expanded = digits
            if digits.count == 3 { expanded = digits.map { "\($0)\($0)" }.joined() }
            guard expanded.count == 6, let value = UInt32(expanded, radix: 16) else { return nil }
            return RGBColor(
                red: UInt8((value >> 16) & 0xFF), green: UInt8((value >> 8) & 0xFF), blue: UInt8(value & 0xFF))
        }

        var body = trimmed
        let lower = body.lowercased()
        if lower.hasPrefix("rgb(") && lower.hasSuffix(")") {
            body = String(body.dropFirst(4).dropLast())
        }
        let separators = CharacterSet(charactersIn: ", \t")
        let parts = body.components(separatedBy: separators).filter { !$0.isEmpty }
        guard parts.count == 3 else { return nil }
        // Only digits and at most one decimal point per component.
        guard parts.allSatisfy({ $0.allSatisfy { $0.isNumber || $0 == "." } && $0.filter { $0 == "." }.count <= 1 })
        else { return nil }

        if parts.allSatisfy({ !$0.contains(".") }) {
            let values = parts.compactMap { Int($0) }
            guard values.count == 3, values.allSatisfy({ (0...255).contains($0) }) else { return nil }
            return RGBColor(red: UInt8(values[0]), green: UInt8(values[1]), blue: UInt8(values[2]))
        }
        // Decimal form: every component must be written as a decimal in 0...1.
        guard parts.allSatisfy({ $0.contains(".") }) else { return nil }
        let values = parts.compactMap { Double($0) }
        guard values.count == 3, values.allSatisfy({ (0...1).contains($0) }) else { return nil }
        return RGBColor(
            red: UInt8((values[0] * 255).rounded()),
            green: UInt8((values[1] * 255).rounded()),
            blue: UInt8((values[2] * 255).rounded()))
    }
}
