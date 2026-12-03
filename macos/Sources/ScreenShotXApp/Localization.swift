import AppKit
import ScreenShotXCore

/// The interface language, switchable while the app runs (spec 05, 5.7).
///
/// Texts are looked up by their English wording in
/// `<language>.lproj/Localizable.strings` inside the app bundle, so English
/// needs no table and a missing translation shows the English text. The
/// system's own lookup is not used because it fixes the language when the
/// process starts.
final class Localization: ObservableObject {
    static let shared = Localization()
    static let didChange = Notification.Name("io.github.amemiya02.ScreenShotX.languageDidChange")

    @Published private(set) var language: InterfaceLanguage = .english
    private var table: [String: String] = [:]
    private(set) var setting = InterfaceLanguage.systemSetting

    /// The language `system` stands for right now.
    var systemLanguage: InterfaceLanguage {
        InterfaceLanguage.resolve(setting: InterfaceLanguage.systemSetting, preferred: Locale.preferredLanguages)
    }

    var locale: Locale { Locale(identifier: language.rawValue) }

    /// Applies the `language` setting. Everything that shows text listens to
    /// `didChange` or observes this object.
    func apply(setting: String) {
        self.setting = setting
        let resolved = InterfaceLanguage.resolve(setting: setting, preferred: Locale.preferredLanguages)
        guard resolved != language || table.isEmpty && resolved != .english else { return }
        table = Self.loadTable(for: resolved)
        language = resolved
        NotificationCenter.default.post(name: Self.didChange, object: self)
    }

    func string(_ key: String) -> String { table[key] ?? key }

    /// For long texts that are looked up by a short key rather than by their
    /// English wording.
    func string(_ key: String, default english: String) -> String { table[key] ?? english }

    private static func loadTable(for language: InterfaceLanguage) -> [String: String] {
        guard language != .english,
            let url = Bundle.main.url(
                forResource: "Localizable", withExtension: "strings", subdirectory: nil,
                localization: language.rawValue),
            let table = NSDictionary(contentsOf: url) as? [String: String]
        else {
            if language != .english { Log.warning("No \(language.rawValue) texts in the app bundle") }
            return [:]
        }
        return table
    }
}

/// The text for `key` (its English wording) in the interface language.
func L(_ key: String) -> String { Localization.shared.string(key) }

/// The same, with `%@`, `%d` … filled in.
func L(_ key: String, _ arguments: CVarArg...) -> String {
    String(format: Localization.shared.string(key), locale: Localization.shared.locale, arguments: arguments)
}
