import AppKit
import Foundation
import Observation

/// Tells the user that a newer Kadraj is out. Never downloads or installs anything by itself.
///
/// Once a day it asks GitHub for the latest release. All it takes from the answer is a version number, and the page
/// it opens is fixed: whatever comes back, Kadraj can neither show nor open anything else.
@MainActor
@Observable
final class UpdateChecker {
    static let shared = UpdateChecker()

    /// Version number such as "1.0.2" when a newer Kadraj is out and the user has not dismissed it, else nil.
    private(set) var availableVersion: String?
    /// The answer to "Güncellemeleri Denetle…" is on its way.
    private(set) var isChecking = false
    /// "Güncellemeleri Otomatik Denetle".
    var isAutomatic: Bool {
        didSet { defaults.set(isAutomatic, forKey: Key.isAutomatic) }
    }

    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private let currentVersion: String
    @ObservationIgnored private let isRecording: @MainActor () -> Bool
    @ObservationIgnored private let fetch: @Sendable () async throws -> Data
    @ObservationIgnored private var isStarted = false

    private enum Key {
        static let isAutomatic = "updates.automatic"
        static let lastCheck = "updates.lastCheck"
        static let latestVersion = "updates.latestVersion"
        static let dismissedVersion = "updates.dismissedVersion"
        static let dismissedAt = "updates.dismissedAt"
    }

    /// How long "Daha Sonra" lasts: a week.
    private static let dismissalTime: TimeInterval = 7 * 24 * 3600

    /// Other values than the defaults are for tests.
    init(defaults: UserDefaults = .standard,
         currentVersion: String = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "",
         isRecording: @escaping @MainActor () -> Bool = { RecordingCoordinator.shared.isBusy },
         fetch: @escaping @Sendable () async throws -> Data = { try await UpdateChecker.fetchLatestRelease() }) {
        self.defaults = defaults
        self.currentVersion = currentVersion
        self.isRecording = isRecording
        self.fetch = fetch
        isAutomatic = defaults.object(forKey: Key.isAutomatic) as? Bool ?? true
        updateAvailableVersion()
    }

    /// Begins the daily check. Not called in developer commands.
    func start() {
        guard !isStarted else { return }
        isStarted = true
        Task {
            try? await Task.sleep(for: .seconds(10))        // not while the app is busy starting
            while true {
                await checkIfDue()
                try? await Task.sleep(for: .seconds(3600))
            }
        }
    }

    /// Opens the (fixed) download page in the browser.
    func openDownloadPage() {
        NSWorkspace.shared.open(Self.downloadPage)
    }

    /// "Daha Sonra": hides the notice about this version for a week.
    func dismiss() {
        defaults.set(defaults.string(forKey: Key.latestVersion), forKey: Key.dismissedVersion)
        defaults.set(Date(), forKey: Key.dismissedAt)
        updateAvailableVersion()
    }

    /// "Güncellemeleri Denetle…": always answers, even if there is nothing new.
    func checkNow() {
        guard !isChecking else { return }
        isChecking = true
        Task {
            let latest = await check()
            isChecking = false
            RecUIAppWiring.performOnRunLoop { self.showAnswer(latest) }
        }
    }

    // MARK: - Checking

    /// The automatic check: silent, and at most once a day.
    func checkIfDue() async {
        guard isAutomatic, !isChecking, !isRecording(),
              Self.isCheckDue(lastCheck: defaults.object(forKey: Key.lastCheck) as? Date, now: Date()) else { return }
        _ = await check()
    }

    /// Returns the version of the latest release, or nil if that could not be found out.
    private func check() async -> String? {
        let previousCheck = defaults.object(forKey: Key.lastCheck)
        defaults.set(Date(), forKey: Key.lastCheck)
        do {
            guard let version = Self.version(ofRelease: try await fetch()) else { return nil }
            defaults.set(version, forKey: Key.latestVersion)
            updateAvailableVersion()
            return version
        } catch {
            if (error as? URLError)?.code == .notConnectedToInternet {
                defaults.set(previousCheck, forKey: Key.lastCheck)      // nothing was sent: try again in an hour
            }
            return nil
        }
    }

    private func updateAvailableVersion() {
        // Remembered, so that the notice is still there when Kadraj is opened again before the next check.
        let latest = defaults.string(forKey: Key.latestVersion) ?? ""
        let dismissedFor = (defaults.object(forKey: Key.dismissedAt) as? Date).map { Date().timeIntervalSince($0) }
        let isLater = dismissedFor.map { !(0..<Self.dismissalTime).contains($0) } ?? true
        let seen = isLater ? "0" : defaults.string(forKey: Key.dismissedVersion) ?? "0"
        let isNews = Self.isNewer(latest, than: currentVersion) && Self.isNewer(latest, than: seen)
        availableVersion = isNews ? latest : nil
    }

    private func showAnswer(_ latest: String?) {
        guard !isRecording() else { return }        // one has begun meanwhile
        let alert = NSAlert()
        var isNews = false
        if let latest {
            isNews = Self.isNewer(latest, than: currentVersion)
            alert.messageText = isNews ? String(localized: "Kadraj \(latest) çıktı") : String(localized: "Kadraj güncel")
            alert.informativeText = isNews
                ? String(localized: "Sende \(currentVersion) var. Yeni sürümü kadraj.space adresinden indirebilirsin.")
                : String(localized: "En yeni sürümü kullanıyorsun: \(currentVersion)")
        } else {
            alert.messageText = String(localized: "Güncellemeler denetlenemedi")
            alert.informativeText = String(localized: "İnternet bağlantını kontrol edip biraz sonra yeniden dene.")
        }
        if isNews {
            alert.addButton(withTitle: String(localized: "İndirme Sayfasını Aç"))
            alert.addButton(withTitle: String(localized: "Daha Sonra")).keyEquivalent = "\u{1b}"
        } else {
            alert.addButton(withTitle: String(localized: "Tamam"))
        }
        NSApp.activate(ignoringOtherApps: true)
        let response = alert.runModal()
        guard isNews else { return }
        if response == .alertFirstButtonReturn {
            openDownloadPage()
        } else {
            dismiss()
        }
    }

    // MARK: - Versions

    /// The numbers of "1.0.2" or "v1.0.2"; nil for anything that is more than digits and dots.
    nonisolated static func numbers(in version: String) -> [Int]? {
        let digits = version.hasPrefix("v") ? version.dropFirst() : version[...]
        guard digits.utf8.count <= 20 else { return nil }
        var numbers: [Int] = []
        for part in digits.split(separator: ".", omittingEmptySubsequences: false) {
            // Int() alone would also accept a sign.
            guard part.utf8.allSatisfy({ (UInt8(ascii: "0")...UInt8(ascii: "9")).contains($0) }),
                  let number = Int(part) else { return nil }
            numbers.append(number)
        }
        return numbers
    }

    /// 1.0.10 is newer than 1.0.9, and 1.0.1 is the same as v1.0.1. False for anything that is not a version.
    nonisolated static func isNewer(_ version: String, than other: String) -> Bool {
        guard var new = numbers(in: version), var old = numbers(in: other) else { return false }
        while new.count < old.count { new.append(0) }
        while old.count < new.count { old.append(0) }
        return old.lexicographicallyPrecedes(new)
    }

    /// GitHub's answer -> "1.0.2"; nil for drafts, test versions and everything that does not look like a release.
    nonisolated static func version(ofRelease data: Data) -> String? {
        struct Release: Decodable {
            let tag_name: String
            let draft: Bool
            let prerelease: Bool
        }
        guard let release = try? JSONDecoder().decode(Release.self, from: data),
              !release.draft, !release.prerelease else { return nil }
        return numbers(in: release.tag_name)?.map(String.init).joined(separator: ".")
    }

    nonisolated static func isCheckDue(lastCheck: Date?, now: Date) -> Bool {
        guard let lastCheck else { return true }
        // A last check in the future means that the clock was wrong; don't wait for that day to come.
        return !(0..<86_400).contains(now.timeIntervalSince(lastCheck))
    }

    // MARK: - Network

    nonisolated private static let downloadPage = URL(string: "https://kadraj.space")!
    nonisolated private static let latestRelease =
        URL(string: "https://api.github.com/repos/tugrawork-creator/kadraj/releases/latest")!
    /// GitHub's answer is a few thousand bytes; the release notes in it may have up to 125,000 characters.
    nonisolated static let maximumBytes = 1_000_000

    /// No cookies, no cache, nothing left behind.
    nonisolated static func sessionConfiguration() -> URLSessionConfiguration {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.httpCookieStorage = nil
        configuration.httpShouldSetCookies = false
        configuration.urlCache = nil
        configuration.urlCredentialStorage = nil
        configuration.timeoutIntervalForRequest = 10
        configuration.timeoutIntervalForResource = 10
        // GitHub wants a user agent. The usual one would also tell the versions of Kadraj and macOS, and without a
        // language of its own the request would carry the languages that the user has chosen for this Mac.
        configuration.httpAdditionalHeaders = ["Accept": "application/vnd.github+json", "User-Agent": "Kadraj",
                                               "Accept-Language": "en"]
        return configuration
    }

    nonisolated static func fetchLatestRelease(_ configuration: URLSessionConfiguration = sessionConfiguration())
        async throws -> Data {
        let session = URLSession(configuration: configuration)
        defer { session.invalidateAndCancel() }
        let (bytes, response) = try await session.bytes(from: latestRelease)
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw URLError(.badServerResponse) }
        var data = Data()
        for try await byte in bytes {
            data.append(byte)
            if data.count > maximumBytes { throw URLError(.dataLengthExceedsMaximum) }
        }
        return data
    }
}
