import Foundation

/// The languages the interface is available in (spec 05, 5.7).
public enum InterfaceLanguage: String, CaseIterable, Sendable {
    case english = "en"
    case simplifiedChinese = "zh-Hans"

    /// The `language` setting value that follows the operating system.
    public static let systemSetting = "system"

    /// The language's name in that language, as the settings list shows it.
    public var nativeName: String {
        switch self {
        case .english: return "English"
        case .simplifiedChinese: return "简体中文"
        }
    }

    /// The language a `language` setting stands for, given the user's
    /// preferred languages in order (BCP 47 tags such as "zh-Hans-CN").
    /// `system` and values this build does not know follow the preferences.
    public static func resolve(setting: String, preferred: [String]) -> InterfaceLanguage {
        if let chosen = InterfaceLanguage(rawValue: setting) { return chosen }
        for tag in preferred {
            if let language = matching(tag) { return language }
        }
        return .english
    }

    /// The interface language a preferred-language tag asks for, if we have it.
    static func matching(_ tag: String) -> InterfaceLanguage? {
        let parts = tag.replacingOccurrences(of: "_", with: "-").split(separator: "-").map { $0.lowercased() }
        guard let base = parts.first else { return nil }
        switch base {
        case "en":
            return .english
        case "zh":
            let rest = Set(parts.dropFirst())
            if rest.contains("hant") { return nil }
            if rest.contains("hans") { return .simplifiedChinese }
            // Without a script, the region decides: these use Traditional.
            if !rest.isDisjoint(with: ["tw", "hk", "mo"]) { return nil }
            return .simplifiedChinese
        default:
            return nil
        }
    }
}
