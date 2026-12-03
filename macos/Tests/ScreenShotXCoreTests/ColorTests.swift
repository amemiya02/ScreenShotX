import XCTest

@testable import ScreenShotXCore

typealias RGBColor = ScreenShotXCore.RGBColor

final class RGBColorFormatTests: XCTestCase {
    func c(_ r: UInt8, _ g: UInt8, _ b: UInt8) -> RGBColor { RGBColor(red: r, green: g, blue: b) }

    func testRGBFormat() {
        XCTAssertEqual(c(255, 128, 0).formatted(.rgb), "255, 128, 0")
        XCTAssertEqual(c(0, 0, 0).formatted(.rgb), "0, 0, 0")
    }

    func testHexFormatAndOptions() {
        let color = c(255, 128, 10)
        XCTAssertEqual(color.formatted(.hex), "#ff800a")
        XCTAssertEqual(color.formatted(.hex, options: .init(uppercaseHex: true)), "#FF800A")
        XCTAssertEqual(color.formatted(.hex, options: .init(omitHash: true)), "ff800a")
        XCTAssertEqual(color.formatted(.hex, options: .init(uppercaseHex: true, omitHash: true)), "FF800A")
    }

    func testHexIsZeroPadded() {
        XCTAssertEqual(c(1, 2, 3).formatted(.hex), "#010203")
        XCTAssertEqual(c(0, 0, 0).formatted(.hex, options: .init(uppercaseHex: true)), "#000000")
    }

    func testOptionsOnlyAffectHex() {
        let opts = ColorFormatOptions(uppercaseHex: true, omitHash: true)
        XCTAssertEqual(c(255, 128, 0).formatted(.rgb, options: opts), "255, 128, 0")
        XCTAssertEqual(c(255, 128, 0).formatted(.hsv, options: opts), "30, 100, 100")
    }

    func testRGBFloatFormat() {
        XCTAssertEqual(c(255, 128, 0).formatted(.rgbFloat), "1.00, 0.50, 0.00")
        XCTAssertEqual(c(0, 0, 0).formatted(.rgbFloat), "0.00, 0.00, 0.00")
        XCTAssertEqual(c(51, 102, 204).formatted(.rgbFloat), "0.20, 0.40, 0.80")
    }

    func testHSVFormat() {
        XCTAssertEqual(c(255, 0, 0).formatted(.hsv), "0, 100, 100")
        XCTAssertEqual(c(255, 128, 0).formatted(.hsv), "30, 100, 100")
        XCTAssertEqual(c(64, 128, 192).formatted(.hsv), "210, 67, 75")
        XCTAssertEqual(c(0, 0, 0).formatted(.hsv), "0, 0, 0")
        XCTAssertEqual(c(255, 255, 255).formatted(.hsv), "0, 0, 100")
    }

    func testHSLFormat() {
        XCTAssertEqual(c(255, 0, 0).formatted(.hsl), "0, 100, 50")
        XCTAssertEqual(c(0, 0, 255).formatted(.hsl), "240, 100, 50")
        XCTAssertEqual(c(64, 128, 192).formatted(.hsl), "210, 50, 50")
        XCTAssertEqual(c(0, 0, 0).formatted(.hsl), "0, 0, 0")
        XCTAssertEqual(c(255, 255, 255).formatted(.hsl), "0, 0, 100")
    }

    func testHSIFormat() {
        XCTAssertEqual(c(255, 0, 0).formatted(.hsi), "0, 100, 33")
        XCTAssertEqual(c(255, 255, 0).formatted(.hsi), "60, 100, 67")
        XCTAssertEqual(c(64, 128, 192).formatted(.hsi), "210, 50, 50")
        XCTAssertEqual(c(0, 0, 0).formatted(.hsi), "0, 0, 0")
        XCTAssertEqual(c(255, 255, 255).formatted(.hsi), "0, 0, 100")
    }

    func testHueOfGreysIsZero() {
        for v: UInt8 in [0, 1, 64, 128, 200, 255] {
            XCTAssertEqual(c(v, v, v).hue, 0)
            XCTAssertEqual(c(v, v, v).hsv.h, 0)
            XCTAssertEqual(c(v, v, v).hsl.s, 0)
            XCTAssertEqual(c(v, v, v).hsv.s, 0)
        }
    }

    func testPrimaryAndSecondaryHues() {
        XCTAssertEqual(c(255, 0, 0).hue, 0, accuracy: 1e-9)
        XCTAssertEqual(c(255, 255, 0).hue, 60, accuracy: 1e-9)
        XCTAssertEqual(c(0, 255, 0).hue, 120, accuracy: 1e-9)
        XCTAssertEqual(c(0, 255, 255).hue, 180, accuracy: 1e-9)
        XCTAssertEqual(c(0, 0, 255).hue, 240, accuracy: 1e-9)
        XCTAssertEqual(c(255, 0, 255).hue, 300, accuracy: 1e-9)
        XCTAssertEqual(c(255, 0, 128).hue, 329.9, accuracy: 0.1)
    }

    func testHueIsAlwaysInRange() {
        for r in stride(from: 0, through: 255, by: 15) {
            for g in stride(from: 0, through: 255, by: 15) {
                for b in stride(from: 0, through: 255, by: 15) {
                    let h = c(UInt8(r), UInt8(g), UInt8(b)).hue
                    XCTAssertTrue(h >= 0 && h < 360, "\(r),\(g),\(b) -> \(h)")
                }
            }
        }
        // Just below a full turn.
        XCTAssertTrue(c(255, 0, 1).hue > 359)
    }

    /// The hue range is 0..<360, so a hue that rounds to 360 must be shown as 0.
    func testFormattedHueNeverShows360() {
        let color = c(255, 0, 1)  // hue 359.76
        XCTAssertFalse(color.formatted(.hsv).hasPrefix("360"), color.formatted(.hsv))
        XCTAssertFalse(color.formatted(.hsl).hasPrefix("360"), color.formatted(.hsl))
        XCTAssertFalse(color.formatted(.hsi).hasPrefix("360"), color.formatted(.hsi))
    }

    func testPercentagesWithinRange() {
        for r in stride(from: 0, through: 255, by: 17) {
            for g in stride(from: 0, through: 255, by: 17) {
                for b in stride(from: 0, through: 255, by: 17) {
                    let col = c(UInt8(r), UInt8(g), UInt8(b))
                    for v in [col.hsv.s, col.hsv.v, col.hsl.s, col.hsl.l, col.hsi.s, col.hsi.i] {
                        XCTAssertTrue(v >= -1e-9 && v <= 100.0000001, "\(col) -> \(v)")
                    }
                }
            }
        }
    }

    func testAllFormatsProduceSomething() {
        for f in ColorFormat.allCases { XCTAssertFalse(c(10, 20, 30).formatted(f).isEmpty) }
        XCTAssertEqual(ColorFormat.allCases.count, 6)
    }

    func testCodableRoundTrip() throws {
        let color = c(1, 2, 3)
        let data = try JSONEncoder().encode(color)
        XCTAssertEqual(try JSONDecoder().decode(RGBColor.self, from: data), color)
        let opts = ColorFormatOptions(uppercaseHex: true, omitHash: false)
        XCTAssertEqual(try JSONDecoder().decode(ColorFormatOptions.self, from: JSONEncoder().encode(opts)), opts)
        XCTAssertEqual(ColorFormat.rgbFloat.rawValue, "rgbFloat")
    }
}

final class RGBColorParseTests: XCTestCase {
    func c(_ r: UInt8, _ g: UInt8, _ b: UInt8) -> RGBColor { RGBColor(red: r, green: g, blue: b) }

    func testHexForms() {
        XCTAssertEqual(RGBColor.parse("#fff"), c(255, 255, 255))
        XCTAssertEqual(RGBColor.parse("#FFF"), c(255, 255, 255))
        XCTAssertEqual(RGBColor.parse("#abc"), c(0xaa, 0xbb, 0xcc))
        XCTAssertEqual(RGBColor.parse("#000"), c(0, 0, 0))
        XCTAssertEqual(RGBColor.parse("#ff8000"), c(255, 128, 0))
        XCTAssertEqual(RGBColor.parse("#FF8000"), c(255, 128, 0))
        XCTAssertEqual(RGBColor.parse("#010203"), c(1, 2, 3))
        XCTAssertEqual(RGBColor.parse("  #ff8000\n"), c(255, 128, 0))
    }

    func testBadHex() {
        for s in ["#", "#1", "#12", "#1234", "#12345", "#1234567", "#GGG", "#12345G", "#ff 80 00", "##fff", "ff8000", "fff", "# fff"] {
            XCTAssertNil(RGBColor.parse(s), s)
        }
    }

    func testIntegerForms() {
        XCTAssertEqual(RGBColor.parse("255, 128, 0"), c(255, 128, 0))
        XCTAssertEqual(RGBColor.parse("255,128,0"), c(255, 128, 0))
        XCTAssertEqual(RGBColor.parse("255 128 0"), c(255, 128, 0))
        XCTAssertEqual(RGBColor.parse("255\t128\t0"), c(255, 128, 0))
        XCTAssertEqual(RGBColor.parse("rgb(255,128,0)"), c(255, 128, 0))
        XCTAssertEqual(RGBColor.parse("rgb(255, 128, 0)"), c(255, 128, 0))
        XCTAssertEqual(RGBColor.parse("RGB(1, 2, 3)"), c(1, 2, 3))
        XCTAssertEqual(RGBColor.parse("0, 0, 0"), c(0, 0, 0))
        XCTAssertEqual(RGBColor.parse(" 12 34 56 \n"), c(12, 34, 56))
        XCTAssertEqual(RGBColor.parse("1, 1, 1"), c(1, 1, 1))  // integers, not decimals
        XCTAssertEqual(RGBColor.parse("007, 8, 9"), c(7, 8, 9))
    }

    func testDecimalForms() {
        XCTAssertEqual(RGBColor.parse("0.2, 0.5, 1.0"), c(51, 128, 255))
        XCTAssertEqual(RGBColor.parse("0.1, 0.5, 1.0")?.green, 128)
        XCTAssertEqual(RGBColor.parse("0.1, 0.5, 1.0")?.blue, 255)
        XCTAssertEqual(RGBColor.parse("0.0, 0.0, 0.0"), c(0, 0, 0))
        XCTAssertEqual(RGBColor.parse("1.0 1.0 1.0"), c(255, 255, 255))
        XCTAssertEqual(RGBColor.parse("1.0,0.0,0.0"), c(255, 0, 0))
        XCTAssertEqual(RGBColor.parse("rgb(0.2,0.5,1.0)"), c(51, 128, 255))
        XCTAssertEqual(RGBColor.parse("0.00, 0.50, 1.00"), c(0, 128, 255))
    }

    func testRoundTripThroughFormats() {
        for color in [c(0, 0, 0), c(255, 255, 255), c(12, 200, 99), c(255, 128, 0), c(1, 2, 3)] {
            XCTAssertEqual(RGBColor.parse(color.formatted(.rgb)), color)
            XCTAssertEqual(RGBColor.parse(color.formatted(.hex)), color)
            XCTAssertEqual(RGBColor.parse(color.formatted(.hex, options: .init(uppercaseHex: true))), color)
        }
    }

    func testRejectsOrdinaryText() {
        for s in ["hello", "hello world", "red green blue", "abc def ghi", "The quick brown", "a, b, c", "foo(1,2,3)", "rgb 1 2 3", "x1 y2 z3", "e e e"] {
            XCTAssertNil(RGBColor.parse(s), s)
        }
    }

    func testRejectsOutOfRange() {
        for s in ["256, 0, 0", "0, 256, 0", "0, 0, 256", "300 0 0", "99999999999999999999 0 0", "1.5, 0.5, 0.5", "0.5, 0.5, 1.01", "2.0, 0.0, 0.0"] {
            XCTAssertNil(RGBColor.parse(s), s)
        }
    }

    func testRejectsMixedIntegerAndDecimal() {
        for s in ["1.0, 0, 0", "0.5, 1, 0.5", "0, 0, 0.5", "255, 0.5, 0", "1 0.5 0"] {
            XCTAssertNil(RGBColor.parse(s), s)
        }
    }

    func testRejectsWrongComponentCount() {
        for s in ["1, 2", "12 34", "12", "1", "1, 2, 3, 4", "1 2 3 4", "0.1, 0.2", "0.1 0.2 0.3 0.4", "rgb(1,2)", "rgb(1,2,3,4)", "rgba(1,2,3,4)"] {
            XCTAssertNil(RGBColor.parse(s), s)
        }
    }

    func testRejectsVersionLikeAndMalformedNumbers() {
        for s in ["1.2.3", "10.15.7", "1.2.3.4", "10.15.7 1 2", "192.168.1.1", "1..2, 3, 4", ".", "., ., .", "1e2, 0, 0", "0x10, 0x20, 0x30", "1;2;3", "(1, 2, 3)", "rgb(1,2,3"] {
            XCTAssertNil(RGBColor.parse(s), s)
        }
    }

    func testRejectsNegativeNumbers() {
        for s in ["-1, 0, 0", "0, -1, 0", "-0.5, 0.5, 0.5", "0, 0, -0", "+1, 2, 3"] {
            XCTAssertNil(RGBColor.parse(s), s)
        }
    }

    func testRejectsEmptyAndWhitespace() {
        for s in ["", " ", "\n", "\t \n", ",,,", "rgb()"] { XCTAssertNil(RGBColor.parse(s), s) }
    }

    func testRejectsVeryLongInput() {
        XCTAssertNil(RGBColor.parse(String(repeating: "1 ", count: 500)))
        XCTAssertNil(RGBColor.parse(String(repeating: "a", count: 100_000)))
        XCTAssertNil(RGBColor.parse("#" + String(repeating: "f", count: 100)))
        XCTAssertNil(RGBColor.parse("1" + String(repeating: " ", count: 100) + "2 3"))
        XCTAssertNil(RGBColor.parse(String(repeating: "9", count: 1000) + " 0 0"))
    }

    func testRejectsNonAsciiNumerals() {
        XCTAssertNil(RGBColor.parse("\u{0661}\u{0662}\u{0663} 4 5"))  // Arabic-Indic digits
        XCTAssertNil(RGBColor.parse("\u{00BD} \u{00BD} \u{00BD}"))  // vulgar fractions
        XCTAssertNil(RGBColor.parse("\u{00B2} 1 1"))  // superscript two
        XCTAssertNil(RGBColor.parse("#\u{FF21}\u{FF21}\u{FF21}"))  // fullwidth hex digits
    }

    func testMultilineTextIsNotAColour() {
        XCTAssertNil(RGBColor.parse("1\n2\n3\n4"))
        XCTAssertNil(RGBColor.parse("hello\n#fff"))
    }
}
