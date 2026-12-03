import Foundation

/// A published release, as the project's release page describes it
/// (spec 06, 6.7). Decodes the GitHub "latest release" answer.
public struct ReleaseInfo: Decodable, Equatable, Sendable {
    public struct Asset: Decodable, Equatable, Sendable {
        public var name: String
        public var downloadURL: String
        /// "sha256:<hex>", as the release page lists it.
        public var digest: String?
        public var size: Int?

        public init(name: String, downloadURL: String, digest: String? = nil, size: Int? = nil) {
            self.name = name
            self.downloadURL = downloadURL
            self.digest = digest
            self.size = size
        }

        enum CodingKeys: String, CodingKey {
            case name, digest, size
            case downloadURL = "browser_download_url"
        }

        /// The SHA-256 of the file in lower-case hex, when the release lists
        /// one in a form we understand.
        public var sha256: String? {
            guard let digest, digest.lowercased().hasPrefix("sha256:") else { return nil }
            let hex = digest.dropFirst("sha256:".count).lowercased()
            guard hex.count == 64, hex.allSatisfy({ $0.isHexDigit }) else { return nil }
            return hex
        }

        /// Whether the file is served from the project's own release page
        /// over HTTPS. `prefix` is that page's download address.
        public func isServed(from prefix: String) -> Bool {
            guard prefix.hasPrefix("https://"), prefix.hasSuffix("/"), downloadURL.hasPrefix(prefix),
                let url = URL(string: downloadURL), url.scheme == "https"
            else { return false }
            // Nothing that could step out of the release folder.
            return !downloadURL.contains("..") && !downloadURL.contains("?") && !downloadURL.contains("#")
        }
    }

    public var tagName: String
    public var htmlURL: String?
    public var assets: [Asset]

    public init(tagName: String, htmlURL: String? = nil, assets: [Asset] = []) {
        self.tagName = tagName
        self.htmlURL = htmlURL
        self.assets = assets
    }

    enum CodingKeys: String, CodingKey {
        case assets
        case tagName = "tag_name"
        case htmlURL = "html_url"
    }

    public init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        tagName = try container.decode(String.self, forKey: .tagName)
        htmlURL = try container.decodeIfPresent(String.self, forKey: .htmlURL)
        assets = try container.decodeIfPresent([Asset].self, forKey: .assets) ?? []
    }

    /// The version the tag names, without the leading "v".
    public var version: String {
        var text = tagName.trimmingCharacters(in: .whitespacesAndNewlines)
        if text.hasPrefix("v") || text.hasPrefix("V") { text.removeFirst() }
        return text
    }

    /// The package for one platform: `ScreenShotX-<version>-<platform>.zip`,
    /// with `platform` being "macos" or "windows-x64".
    public func package(platform: String) -> Asset? {
        let name = Self.packageName(version: version, platform: platform)
        return assets.first { $0.name == name }
    }

    public static func packageName(version: String, platform: String) -> String {
        "ScreenShotX-\(version)-\(platform).zip"
    }
}
