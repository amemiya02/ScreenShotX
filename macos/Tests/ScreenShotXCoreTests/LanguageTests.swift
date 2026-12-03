import XCTest

@testable import ScreenShotXCore

final class LanguageTests: XCTestCase {
    func testExplicitSettingWins() {
        XCTAssertEqual(InterfaceLanguage.resolve(setting: "zh-Hans", preferred: ["en-US"]), .simplifiedChinese)
        XCTAssertEqual(InterfaceLanguage.resolve(setting: "en", preferred: ["zh-Hans-CN"]), .english)
    }

    func testSystemFollowsFirstSupportedPreference() {
        XCTAssertEqual(InterfaceLanguage.resolve(setting: "system", preferred: ["zh-Hans-CN", "en"]), .simplifiedChinese)
        XCTAssertEqual(InterfaceLanguage.resolve(setting: "system", preferred: ["ja-JP", "zh-CN"]), .simplifiedChinese)
        XCTAssertEqual(InterfaceLanguage.resolve(setting: "system", preferred: ["fr", "en-GB", "zh-Hans"]), .english)
        XCTAssertEqual(InterfaceLanguage.resolve(setting: "system", preferred: ["de"]), .english)
        XCTAssertEqual(InterfaceLanguage.resolve(setting: "system", preferred: []), .english)
    }

    func testChineseVariants() {
        for tag in ["zh", "zh-Hans", "zh-CN", "zh-SG", "zh_CN", "zh-Hans-HK"] {
            XCTAssertEqual(InterfaceLanguage.matching(tag), .simplifiedChinese, tag)
        }
        for tag in ["zh-Hant", "zh-TW", "zh-HK", "zh-MO", "zh-Hant-CN"] {
            XCTAssertNil(InterfaceLanguage.matching(tag), tag)
        }
        XCTAssertEqual(InterfaceLanguage.resolve(setting: "system", preferred: ["zh-TW", "en"]), .english)
    }

    func testUnknownValueBehavesAsSystemAndIsKept() throws {
        XCTAssertEqual(InterfaceLanguage.resolve(setting: "ko", preferred: ["zh-CN"]), .simplifiedChinese)
        let data = Data(#"{"version":1,"language":"ko"}"#.utf8)
        let settings = try JSONDecoder().decode(Settings.self, from: data)
        XCTAssertEqual(settings.language, "ko")
        let written = try SettingsStore.merged(settings, into: data)
        let object = try JSONSerialization.jsonObject(with: written) as? [String: Any]
        XCTAssertEqual(object?["language"] as? String, "ko")
    }

    func testDefaultAndWrongType() throws {
        XCTAssertEqual(Settings().language, "system")
        let settings = try JSONDecoder().decode(Settings.self, from: Data(#"{"language":3}"#.utf8))
        XCTAssertEqual(settings.language, "system")
    }
}
