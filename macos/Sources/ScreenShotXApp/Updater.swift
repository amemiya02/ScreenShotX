import AppKit
import CryptoKit
import ScreenShotXCore
import Security

/// Looks for a newer release and installs it (spec 06, 6.7). The only thing
/// sent is an ordinary request for the public release page; nothing about the
/// user or the machine goes with it.
enum Updater {
    enum Outcome {
        case newer(ReleaseInfo)
        case upToDate
        case failed(String)
    }

    struct Failure: Error {
        let message: String
        init(_ message: String) { self.message = message }
    }

    static let platform = "macos"

    private static func request(_ url: URL, timeout: TimeInterval) -> URLRequest {
        var request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: timeout)
        request.setValue("ScreenShotX-update-check", forHTTPHeaderField: "User-Agent")
        return request
    }

    static func check(completion: @escaping (Outcome) -> Void) {
        guard let url = URL(string: AppInfo.releasesAPI) else { return }
        var request = request(url, timeout: 15)
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        URLSession.shared.dataTask(with: request) { data, response, error in
            let outcome: Outcome
            if let error {
                outcome = .failed(error.localizedDescription)
            } else if let http = response as? HTTPURLResponse, http.statusCode == 404 {
                // No release has been published yet.
                outcome = .upToDate
            } else if let data, let release = try? JSONDecoder().decode(ReleaseInfo.self, from: data) {
                outcome = VersionNumber.isNewer(release.tagName, than: AppInfo.version) ? .newer(release) : .upToDate
            } else {
                outcome = .failed(L("The answer from the release server could not be read."))
            }
            DispatchQueue.main.async { completion(outcome) }
        }.resume()
    }

    // MARK: Installing

    /// Why this copy of the app cannot replace itself, or nil when it can.
    static func obstacle(for release: ReleaseInfo) -> String? {
        let bundle = Bundle.main.bundleURL
        guard bundle.pathExtension == "app" else { return L("This copy is not an application bundle.") }
        guard let package = release.package(platform: platform) else {
            return L("The release has no package for macOS.")
        }
        guard package.sha256 != nil, package.isServed(from: AppInfo.releaseDownloadPrefix) else {
            return L("The release's package cannot be checked.")
        }
        // An app opened straight from a download runs from a read-only copy.
        if bundle.path.contains("/AppTranslocation/") {
            return L("Move ScreenShotX to the Applications folder first.")
        }
        let parent = bundle.deletingLastPathComponent().path
        guard FileManager.default.isWritableFile(atPath: parent), FileManager.default.isWritableFile(atPath: bundle.path)
        else { return L("ScreenShotX is in a folder that cannot be written to.") }
        return nil
    }

    /// Downloads the release's package, checks it and puts it in place of the
    /// running app. On success the caller restarts with `relaunch()`.
    static func install(_ release: ReleaseInfo, completion: @escaping (Result<Void, Failure>) -> Void) {
        func finish(_ result: Result<Void, Failure>) { DispatchQueue.main.async { completion(result) } }
        if let obstacle = obstacle(for: release) { return finish(.failure(Failure(obstacle))) }
        guard let package = release.package(platform: platform), let expected = package.sha256,
            let url = URL(string: package.downloadURL)
        else { return finish(.failure(Failure(L("The release's package cannot be checked.")))) }

        Log.info("Update: downloading \(package.name)")
        URLSession.shared.downloadTask(with: request(url, timeout: 60)) { file, response, error in
            if let error { return finish(.failure(Failure(error.localizedDescription))) }
            guard let file, let http = response as? HTTPURLResponse, http.statusCode == 200 else {
                return finish(.failure(Failure(L("The download did not finish."))))
            }
            do {
                try place(archive: file, sha256: expected, version: release.version)
                finish(.success(()))
            } catch let failure as Failure {
                finish(.failure(failure))
            } catch {
                finish(.failure(Failure(error.localizedDescription)))
            }
        }.resume()
    }

    private static func place(archive: URL, sha256 expected: String, version: String) throws {
        let files = FileManager.default
        let bundle = Bundle.main.bundleURL

        let data = try Data(contentsOf: archive, options: .mappedIfSafe)
        let actual = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        guard actual == expected else { throw Failure(L("The download does not match the release (checksum differs).")) }

        // A folder on the app's own volume, so the swap below is two renames.
        let work = try files.url(for: .itemReplacementDirectory, in: .userDomainMask, appropriateFor: bundle, create: true)
        var keepWork = false
        defer { if !keepWork { try? files.removeItem(at: work) } }

        let unpacked = work.appendingPathComponent("new", isDirectory: true)
        try files.createDirectory(at: unpacked, withIntermediateDirectories: true)
        let ditto = Process()
        ditto.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
        ditto.arguments = ["-x", "-k", archive.path, unpacked.path]
        try ditto.run()
        ditto.waitUntilExit()
        guard ditto.terminationStatus == 0 else { throw Failure(L("The download could not be unpacked.")) }

        let fresh = unpacked.appendingPathComponent("\(AppInfo.name).app", isDirectory: true)
        try verify(app: fresh, version: version)

        // Swap. If the second rename fails the old app goes back.
        let old = work.appendingPathComponent("old.app", isDirectory: true)
        try files.moveItem(at: bundle, to: old)
        do {
            try files.moveItem(at: fresh, to: bundle)
        } catch {
            try? files.moveItem(at: old, to: bundle)
            throw Failure(L("The new version could not be put in place: %@", error.localizedDescription))
        }
        // The running process still has files of the old bundle open; the
        // folder is removed by the system's cleanup of temporary items.
        keepWork = true
        Log.info("Update: \(version) is in place")
    }

    /// The unpacked app must be this app, in the release's version, with an
    /// intact signature, and from the same signer when this copy has one.
    private static func verify(app: URL, version: String) throws {
        guard let info = NSDictionary(contentsOf: app.appendingPathComponent("Contents/Info.plist")),
            info["CFBundleIdentifier"] as? String == AppInfo.bundleIdentifier
        else { throw Failure(L("The download is not ScreenShotX.")) }
        guard info["CFBundleShortVersionString"] as? String == version else {
            throw Failure(L("The download is not version %@.", version))
        }

        var staticCode: SecStaticCode?
        guard SecStaticCodeCreateWithPath(app as CFURL, [], &staticCode) == errSecSuccess, let staticCode else {
            throw Failure(L("The download's signature could not be read."))
        }
        var text = "identifier \"\(AppInfo.bundleIdentifier)\""
        if let team = ownTeam() {
            guard team.allSatisfy({ $0.isLetter || $0.isNumber }) else {
                throw Failure(L("This copy's signature could not be read."))
            }
            text += " and anchor apple generic and certificate leaf[subject.OU] = \"\(team)\""
        }
        var requirement: SecRequirement?
        guard SecRequirementCreateWithString(text as CFString, [], &requirement) == errSecSuccess, let requirement else {
            throw Failure(L("The download's signature could not be checked."))
        }
        let flags = SecCSFlags(rawValue: kSecCSCheckAllArchitectures | kSecCSStrictValidate | kSecCSCheckNestedCode)
        let status = SecStaticCodeCheckValidity(staticCode, flags, requirement)
        guard status == errSecSuccess else {
            Log.warning("Update: signature check failed (\(status))")
            throw Failure(L("The download's signature is damaged or is not from the same developer."))
        }
    }

    /// The team that signed the running app; nil for an ad-hoc signature.
    private static func ownTeam() -> String? {
        var code: SecCode?
        guard SecCodeCopySelf([], &code) == errSecSuccess, let code else { return nil }
        var staticCode: SecStaticCode?
        guard SecCodeCopyStaticCode(code, [], &staticCode) == errSecSuccess, let staticCode else { return nil }
        var info: CFDictionary?
        let flags = SecCSFlags(rawValue: kSecCSSigningInformation)
        guard SecCodeCopySigningInformation(staticCode, flags, &info) == errSecSuccess,
            let dictionary = info as? [String: Any]
        else { return nil }
        let team = dictionary[kSecCodeInfoTeamIdentifier as String] as? String
        return (team?.isEmpty ?? true) ? nil : team
    }

    /// Starts the app again once this process has gone, then quits.
    static func relaunch() {
        let script = "while /bin/kill -0 \"$1\" 2>/dev/null; do /bin/sleep 0.2; done; /usr/bin/open \"$2\""
        let helper = Process()
        helper.executableURL = URL(fileURLWithPath: "/bin/sh")
        helper.arguments = ["-c", script, "sh", String(ProcessInfo.processInfo.processIdentifier), Bundle.main.bundleURL.path]
        do {
            try helper.run()
        } catch {
            Log.warning("Update: could not schedule the restart: \(error.localizedDescription)")
        }
        NSApp.terminate(nil)
    }
}
