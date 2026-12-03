import XCTest

@testable import ScreenShotXCore

final class FileNameTemplateTests: XCTestCase {
    /// 2023-11-14 22:13:20 UTC, a Tuesday.
    let date = Date(timeIntervalSince1970: 1_700_000_000)
    let utc = TimeZone(identifier: "UTC")!

    func render(_ raw: String, title: String? = nil, tz: TimeZone? = nil) -> String {
        FileNameTemplate(raw).render(date: date, windowTitle: title, timeZone: tz ?? utc)
    }

    func testDefaultTemplate() {
        XCTAssertEqual(FileNameTemplate.defaultTemplate, "ScreenShotX_$yyyy-MM-dd_HH-mm-ss$.png")
        XCTAssertEqual(render(FileNameTemplate.defaultTemplate), "ScreenShotX_2023-11-14_22-13-20.png")
    }

    func testLiteralTemplateIsUnchanged() {
        XCTAssertEqual(render("plain.png"), "plain.png")
        XCTAssertEqual(render(""), "")
    }

    func testDatePatterns() {
        XCTAssertEqual(render("$yyyy$"), "2023")
        XCTAssertEqual(render("$yy$"), "23")
        XCTAssertEqual(render("$MM$"), "11")
        XCTAssertEqual(render("$dd$"), "14")
        XCTAssertEqual(render("$HH-mm-ss$"), "22-13-20")
        XCTAssertEqual(render("$yyyyMMdd'T'HHmmss$"), "20231114T221320")
        XCTAssertEqual(render("$EEE$"), "Tue")
        XCTAssertEqual(render("$MMM$"), "Nov")
        XCTAssertEqual(render("$MMMM$"), "November")
        XCTAssertEqual(render("$SSS$"), "000")
    }

    func testTwelveHourClock() {
        let la = TimeZone(identifier: "America/Los_Angeles")!
        XCTAssertEqual(render("$hh-mm a$", tz: la), "02-13 PM")
        XCTAssertEqual(render("$HH$", tz: la), "14")
    }

    func testTimeZoneShiftsTheDate() {
        let tokyo = TimeZone(identifier: "Asia/Tokyo")!
        XCTAssertEqual(render("$yyyy-MM-dd_HH-mm-ss$", tz: tokyo), "2023-11-15_07-13-20")
        let la = TimeZone(identifier: "America/Los_Angeles")!
        XCTAssertEqual(render("$yyyy-MM-dd_HH-mm-ss$", tz: la), "2023-11-14_14-13-20")
    }

    func testMultiplePlaceholders() {
        XCTAssertEqual(render("a_$yyyy$_b_$MM$_c_$dd$.png"), "a_2023_b_11_c_14.png")
        XCTAssertEqual(render("$yyyy$$MM$$dd$"), "20231114")
        XCTAssertEqual(render("$yyyy$/$MM$"), "2023/11")
    }

    func testUnbalancedDollarIsKeptLiteral() {
        XCTAssertEqual(render("cost$5.png"), "cost$5.png")
        XCTAssertEqual(render("$yyyy"), "$yyyy")
        XCTAssertEqual(render("a$yyyy$b$c"), "a2023b$c")
        XCTAssertEqual(render("$"), "$")
        XCTAssertEqual(render("a$"), "a$")
        XCTAssertEqual(render("$yyyy$$"), "2023$")
        XCTAssertEqual(render("$yyyy$ $MM"), "2023 $MM")
    }

    func testTitlePlaceholder() {
        XCTAssertEqual(render("%title%.png", title: "Safari"), "Safari.png")
        XCTAssertEqual(render("%title%_%title%", title: "A"), "A_A")
        XCTAssertEqual(render("$yyyy$_%title%", title: "Notes"), "2023_Notes")
        XCTAssertEqual(render("x_%title%_y", title: nil), "x__y")
        XCTAssertEqual(render("x_%title%_y", title: ""), "x__y")
        XCTAssertEqual(render("%TITLE%", title: "A"), "%TITLE%")
        XCTAssertEqual(render("%title", title: "A"), "%title")
    }

    func testTitleIsSanitised() {
        XCTAssertEqual(render("%title%", title: "a/b\\c:d*e?f\"g<h>i|j"), "abcdefghij")
        XCTAssertEqual(render("%title%.png", title: "Report: Q3/Q4"), "Report Q3Q4.png")
        XCTAssertEqual(render("%title%", title: "  padded  "), "padded")
        XCTAssertEqual(render("%title%", title: "line1\nline2\r\ntab\there"), "line1line2tabhere")
        XCTAssertEqual(render("%title%", title: "///"), "")
        XCTAssertEqual(render("%title%", title: "日本語 – ünïcode ✓"), "日本語 – ünïcode ✓")
    }

    func testTitleCannotInjectPlaceholdersOrPaths() {
        XCTAssertEqual(render("%title%", title: "$yyyy$"), "$yyyy$")
        let out = render("%title%.png", title: "../../etc/passwd")
        XCTAssertFalse(out.contains("/"))
    }

    func testSanitizeDirectly() {
        XCTAssertEqual(FileNameTemplate.sanitize(""), "")
        XCTAssertEqual(FileNameTemplate.sanitize("ok"), "ok")
        XCTAssertEqual(FileNameTemplate.sanitize("a\u{0000}b\u{0007}c"), "abc")
        XCTAssertEqual(FileNameTemplate.sanitize("a\u{2028}b"), "ab")
    }

    func testSanitizeLimitsLength() {
        let long = String(repeating: "x", count: 500)
        XCTAssertEqual(FileNameTemplate.sanitize(long).count, 120)
        XCTAssertEqual(render("%title%", title: long).count, 120)
        // Forbidden characters do not count against the limit.
        let withSlashes = String(repeating: "/x", count: 200)
        XCTAssertEqual(FileNameTemplate.sanitize(withSlashes).count, 120)
    }

    func testFileExtension() {
        XCTAssertEqual(FileNameTemplate(FileNameTemplate.defaultTemplate).fileExtension, "png")
        XCTAssertEqual(FileNameTemplate("a.PNG").fileExtension, "png")
        XCTAssertEqual(FileNameTemplate("a.JpEg").fileExtension, "jpeg")
        XCTAssertEqual(FileNameTemplate("a.tar.gz").fileExtension, "gz")
        XCTAssertEqual(FileNameTemplate("%title%.webp").fileExtension, "webp")
        XCTAssertEqual(FileNameTemplate("shot.mp4").fileExtension, "mp4")
    }

    func testFileExtensionAbsent() {
        XCTAssertNil(FileNameTemplate("noext").fileExtension)
        XCTAssertNil(FileNameTemplate("").fileExtension)
        XCTAssertNil(FileNameTemplate("trailing.").fileExtension)
        XCTAssertNil(FileNameTemplate(".hidden").fileExtension)
        XCTAssertNil(FileNameTemplate("a.b c").fileExtension)
        XCTAssertNil(FileNameTemplate("dir.d/file").fileExtension)
        XCTAssertNil(FileNameTemplate("a.png/").fileExtension)
        XCTAssertNil(FileNameTemplate("a.$yyyy$").fileExtension)
    }

    func testFileExtensionIgnoresDotsInsideDatePatterns() {
        XCTAssertNil(FileNameTemplate("shot_$yyyy.MM.dd$").fileExtension)
        XCTAssertEqual(FileNameTemplate("shot_$yyyy.MM.dd$.png").fileExtension, "png")
    }

    func testUniquedReturnsNameWhenFree() {
        XCTAssertEqual(FileNameTemplate.uniqued("a.png", exists: { _ in false }), "a.png")
    }

    func testUniquedAppendsCounter() {
        let taken: Set<String> = ["a.png"]
        XCTAssertEqual(FileNameTemplate.uniqued("a.png", exists: taken.contains), "a (2).png")
        let taken3: Set<String> = ["a.png", "a (2).png"]
        XCTAssertEqual(FileNameTemplate.uniqued("a.png", exists: taken3.contains), "a (3).png")
        let gap: Set<String> = ["a.png", "a (3).png"]
        XCTAssertEqual(FileNameTemplate.uniqued("a.png", exists: gap.contains), "a (2).png")
    }

    func testUniquedWithoutExtension() {
        let taken: Set<String> = ["shot", "shot (2)"]
        XCTAssertEqual(FileNameTemplate.uniqued("shot", exists: taken.contains), "shot (3)")
    }

    func testUniquedMultiDotAndSpaces() {
        XCTAssertEqual(FileNameTemplate.uniqued("my shot.tar.gz", exists: { $0 == "my shot.tar.gz" }), "my shot.tar (2).gz")
        XCTAssertEqual(FileNameTemplate.uniqued("a b.PNG", exists: { $0 == "a b.PNG" }), "a b (2).PNG")
    }

    func testUniquedKeepsExtensionCase() {
        XCTAssertEqual(FileNameTemplate.uniqued("A.JPG", exists: { $0 == "A.JPG" }), "A (2).JPG")
    }

    func testUniquedHiddenFileAndUnicode() {
        XCTAssertEqual(FileNameTemplate.uniqued(".png", exists: { $0 == ".png" }), ".png (2)")
        XCTAssertEqual(FileNameTemplate.uniqued("截图.png", exists: { $0 == "截图.png" }), "截图 (2).png")
    }

    func testUniquedTerminatesAfterManyCollisions() {
        let result = FileNameTemplate.uniqued("a.png", exists: { name in !name.contains("(500)") })
        XCTAssertEqual(result, "a (500).png")
    }

    func testEquatable() {
        XCTAssertEqual(FileNameTemplate("x"), FileNameTemplate("x"))
        XCTAssertNotEqual(FileNameTemplate("x"), FileNameTemplate("y"))
    }
}
