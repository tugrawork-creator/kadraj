import AppKit
import CryptoKit
import Foundation

/// Something that was started: the id stops it while it waits, the token does everything else.
struct WiroRun: Sendable {
    var id: String
    var token: String
    /// Somebody's voice was sent along.
    var hasSound = false
}

/// What a key may do.
enum WiroAccess: Sendable {
    case unknown
    /// Only look: nothing can be run with it.
    case read
    /// Run models, but not delete what was sent
    case run
    case full
}

/// How a run is doing.
struct WiroTask: Sendable {
    struct File: Sendable {
        var name: String
        var address: String
    }

    var status = ""
    var hasSucceeded = false
    /// US dollars. Only runs that have succeeded cost something.
    var cost = 0.0
    var error = ""
    /// What a language model has written
    var answer = ""
    var files: [File] = []

    /// A state that Wiro may add some day is not the end either.
    var isOver: Bool { status == "task_postprocess_end" || status == "task_cancel" }
    var isWaiting: Bool { status == "task_queue" }
}

/// What has become of the files of a run.
enum WiroFiles: Sendable {
    case deleted
    /// The key may not do that: Wiro keeps them for a month.
    case forbidden
    /// It did not work: Wiro keeps them for a month, too.
    case left
}

/// What a model gets.
struct WiroBody: Sendable {
    var type: String
    var data: Data
    var hasSound = false

    /// - fields: everything that JSON knows
    static func json(_ fields: [String: Any]) throws -> WiroBody {
        WiroBody(type: "application/json", data: try JSONSerialization.data(withJSONObject: fields))
    }

    /// Texts and a sound file
    static func form(_ fields: [(name: String, value: String)], file: URL, as name: String) throws -> WiroBody {
        let boundary = "----Kadraj" + UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()
        let begin = "--\(boundary)\r\nContent-Disposition: form-data; name="
        var data = Data()
        for field in fields {
            data.append(Data("\(begin)\"\(field.name)\"\r\n\r\n\(field.value)\r\n".utf8))
        }
        // The name says nothing about the recording.
        let sound = "\(begin)\"\(name)\"; filename=\"kadraj.m4a\"\r\nContent-Type: audio/mp4\r\n\r\n"
        data.append(Data(sound.utf8))
        data.append(try Data(contentsOf: file))
        data.append(Data("\r\n--\(boundary)--\r\n".utf8))
        return WiroBody(type: "multipart/form-data; boundary=\(boundary)", data: data, hasSound: true)
    }
}

/// Runs models of wiro.ai with the user's own key: what they cost is paid from the account that key belongs to. The
/// same rules as on Windows (WiroClient.cs).
///
/// The key goes to api.wiro.ai and to nobody else. Files that a model has made are public for everyone who knows their
/// address, so they are fetched without it. A run is never repeated unless Wiro has said that it did not begin: the
/// user would pay twice. And whoever is cancelled leaves nothing behind that costs money or keeps the user's sound.
struct WiroClient: Sendable {
    let key: WiroKey

    private static let mostBytes = 50_000_000
    /// Seconds. An hour of sound takes a few minutes, a full queue a few more.
    private static let longestWait = 2400.0, longestQueue = 240.0
    /// Looks in a row that have shown nothing: about ten minutes without a network.
    private static let mostFailures = 60

    /// The tests are in a hurry: 1 = the pauses as they should be.
    nonisolated(unsafe) static var pace = 1.0

    // MARK: Where it is

    private static var address: URL {
        #if KADRAJ_TOOLS
        if let testAddress { return testAddress }
        #endif
        return URL(string: "https://api.wiro.ai/v1/")!
    }

    #if KADRAJ_TOOLS
    /// Tests bring a Wiro of their own, on this Mac. No other address is accepted.
    static var testAddress: URL? {
        guard let value = getenv("KADRAJ_WIRO_URL"), let test = URLComponents(string: String(cString: value)),
              test.scheme == "http", test.host == "127.0.0.1", test.user == nil, test.password == nil
        else { return nil }
        return test.url
    }
    #endif

    /// Only from Wiro itself, whatever an answer says
    private static func mayFetch(_ url: URL) -> Bool {
        guard let place = URLComponents(url: url, resolvingAgainstBaseURL: true),
              let home = URLComponents(url: address, resolvingAgainstBaseURL: true),
              let host = place.host?.lowercased(), let scheme = place.scheme?.lowercased(),
              place.user == nil, place.password == nil else { return false }
        if scheme == home.scheme, host == home.host, place.port == home.port { return true }
        return scheme == "https" && (place.port ?? 443) == 443 && (host == "wiro.ai" || host.hasSuffix(".wiro.ai"))
    }

    // MARK: What Wiro can do

    /// The money in the account, US dollars. Costs nothing, so this is how a key is tried.
    func balance() async throws -> Double {
        var sum = 0.0
        for wallet in try await patiently("Wallet/List").objects("wallet") where wallet.text("symbol") == "USD" {
            sum += wallet.number("amount") + wallet.number("giftedamount") + wallet.number("storeamount")
        }
        return sum
    }

    /// What this key may do; asking costs nothing. Wiro tells it along with the spend limits.
    func access() async throws -> WiroAccess {
        let answer: Fields
        do {
            answer = try await patiently("SpendLimit/List")
        } catch let failure as SpeechFailure {
            return failure.cause == .key ? .read : .unknown
        }
        switch answer.object("caller")?.text("keyaccess") ?? "" {
        case "full": return .full
        case "run": return .run
        case "read": return .read
        default: return .unknown
        }
    }

    /// Starts a model. If other runs of the account are in the way, it waits for them for a while.
    /// - sent: 0 ... 1 while the body is on its way
    func run(_ model: String, _ body: WiroBody,
             sent: @escaping @Sendable (Double) -> Void = { _ in }) async throws -> WiroRun {
        let watch = Stopwatch()
        var delay = 5.0
        while true {
            do {
                return try await start(model, body, sent)
            } catch let failure as SpeechFailure where failure.cause == .busy {
                if watch.seconds > Self.longestQueue * Self.pace { throw failure }
            }
            try await pause(delay)
            delay = min(60, delay * 2)
        }
    }

    /// Asks once. Whoever is cancelled meanwhile does not wait for the answer, but somebody has to hear it: without the
    /// token nobody could stop what has begun.
    private func start(_ model: String, _ body: WiroBody,
                       _ sent: @escaping @Sendable (Double) -> Void) async throws -> WiroRun {
        try Task.checkCancellation()
        let handover = WiroHandover(), watcher = WiroWatcher(size: body.data.count, sent: sent)
        let request = SpeechWork.shared.finish { () async -> Void in
            let result = await begin(model, body, watcher)
            if !handover.deliver(result), case .success(let run) = result {
                // This task may have been cancelled itself, and then it could not ask for anything any more.
                await SpeechWork.shared.finish { await abandon(run) }.value
            }
        }
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { handover.wait($0) }
        } onCancel: {
            handover.leave()
            if watcher.canStop { request.cancel() }
        }
    }

    private func begin(_ model: String, _ body: WiroBody, _ watcher: WiroWatcher) async -> Result<WiroRun, Error> {
        do {
            let answer = try await send("Run/" + model, body, idle: 300, longest: 3600, watcher)
            let run = WiroRun(id: answer.text("taskid"), token: answer.text("socketaccesstoken"),
                              hasSound: body.hasSound)
            return run.token.isEmpty ? .failure(Self.misunderstood) : .success(run)
        } catch let problem as NoAnswer {
            return .failure(problem.mayHaveArrived ? Self.unanswered : Self.unreachable)
        } catch {
            return .failure(error)
        }
    }

    /// Waits until the run is over, however it ended. If that fails, or nobody needs it any more, the run is given up.
    /// Whoever has started something has to come here next, whatever has happened meanwhile.
    func finish(_ run: WiroRun, seen: (WiroTask) -> Void = { _ in }) async throws -> WiroTask {
        do {
            return try await wait(for: run, seen)
        } catch {
            await giveUp(run)
            guard var failure = error as? SpeechFailure else { throw error }
            failure.message += " " + String(localized: "İş Wiro'da başlamıştı, ücreti alınmış olabilir.")
            throw failure
        }
    }

    /// Stops a run that nobody needs any more, and deletes its files. If that takes longer, it goes on in the background.
    func giveUp(_ run: WiroRun) async {
        let end = SpeechWork.shared.finish { await abandon(run) }
        _ = await RecWait.limited(to: 4) { await end.value }
    }

    private func wait(for run: WiroRun, _ seen: (WiroTask) -> Void) async throws -> WiroTask {
        let watch = Stopwatch()
        var failures = 0
        while true {
            let passed = watch.seconds / Self.pace
            try await pause(passed < 15 ? 2 : passed < 60 ? 5 : 10)
            let task: WiroTask
            do {
                task = try await look(at: run)
            } catch let failure as SpeechFailure {
                // The Mac may have slept, the network may come back, and an "internal error" of Wiro says nothing about
                // the run.
                failures += 1
                if failure.cause == .key || failures >= Self.mostFailures { throw failure }
                continue
            }
            failures = 0
            seen(task)
            if task.isOver { return task }
            // Only now: while nobody could look the run may have come to its end.
            if passed > Self.longestWait {
                throw SpeechFailure(message: String(localized: """
                    Wiro işi çok uzun süredir bitiremedi. Biraz sonra yeniden dene.
                    """))
            }
        }
    }

    private func look(at run: WiroRun) async throws -> WiroTask {
        let answer: Fields
        do {
            answer = try await ask("Task/Detail", ["tasktoken": run.token])
        } catch is NoAnswer {
            throw Self.unreachable
        }
        guard let row = answer.objects("tasklist").first else { throw Self.unreachable }
        var task = WiroTask(status: row.text("status"), error: row.text("debugerror"))
        task.hasSucceeded = task.status == "task_postprocess_end" && row.text("pexit") == "0"
        // Until Wiro has written down what it has charged there is only the price, also for what is never charged.
        if task.hasSucceeded {
            task.cost = row.number(row.text("chargedcost").isEmpty ? "totalcost" : "chargedcost")
        }
        if task.error.isEmpty { task.error = row.text("debugoutput") }
        for output in row.objects("outputs") {
            if let content = output.object("content") {
                task.answer += Self.written(content)
            } else {
                task.files.append(WiroTask.File(name: output.text("name"), address: output.text("url")))
            }
        }
        if task.answer.isEmpty { task.answer = row.text("debugoutput") }
        return task
    }

    /// The answer of a language model: a text, or several that follow each other.
    private static func written(_ content: Fields) -> String {
        var text = content.text("answer")
        for part in content.list("answer") {
            text += part as? String ?? Fields(part)?.text("text") ?? ""
        }
        return text.contains(where: { !$0.isWhitespace }) ? text : content.text("raw")
    }

    /// A file that a run has made. It is paid for, so this is tried for two minutes.
    func fetch(_ address: String) async throws -> Data {
        for attempt in 1...12 {
            if let data = try await fetchOnce(address) { return data }
            if attempt < 12 { try await pause(min(Double(attempt) * 2, 20)) }
        }
        throw SpeechFailure(message: String(localized: """
            Metin hazır ama Wiro'dan indirilemedi. Gönderilen sesle birlikte wiro.ai'daki işlerinde duruyor. Yeniden \
            denersen ücreti yeniden alınır.
            """))
    }

    /// The text is there, but not in the form or at the place where it has always been.
    static var unreadable: SpeechFailure {
        SpeechFailure(message: String(localized: """
            Metin hazır ama Kadraj onu okuyamadı. Gönderilen sesle birlikte wiro.ai'daki işlerinde duruyor. Yeniden \
            denersen ücreti yeniden alınır.
            """))
    }

    /// nil: nothing came back that makes sense.
    private func fetchOnce(_ address: String) async throws -> Data? {
        var next = URL(string: address)
        for _ in 0..<4 {
            guard let url = next, Self.mayFetch(url) else { break }
            switch try await Self.download(url) {
            case .data(let data): return data
            case .elsewhere(let place): next = place
            case .nothing: return nil
            }
        }
        throw Self.unreadable
    }

    private enum Download {
        case data(Data), elsewhere(URL?), nothing
    }

    private static func download(_ url: URL) async throws -> Download {
        let watcher = WiroWatcher(), session = makeSession(idle: 60, longest: 600, watcher)
        defer { session.invalidateAndCancel() }
        do {
            let question = URLRequest(url: url, timeoutInterval: 60)
            let (bytes, answer) = try await session.bytes(for: question, delegate: watcher)
            guard let response = answer as? HTTPURLResponse else { return .nothing }
            if (300..<400).contains(response.statusCode),
               let place = response.value(forHTTPHeaderField: "Location"), !place.isEmpty {
                return .elsewhere(URL(string: place, relativeTo: url)?.absoluteURL)
            }
            guard response.statusCode == 200 else { return .nothing }
            var data = Data()
            for try await byte in bytes {
                data.append(byte)
                if data.count > mostBytes { return .nothing }
            }
            return .data(data)
        } catch {
            try Task.checkCancellation()
            return .nothing
        }
    }

    /// Deletes the sent file and the results of a run that is over, also if the one who has asked for them is
    /// cancelled. If it takes longer, it goes on in the background.
    func delete(_ run: WiroRun, attempts: Int) async -> WiroFiles {
        let end = SpeechWork.shared.finish { await remove(run, attempts) }
        return await RecWait.limited(to: 30) { await end.value } ?? .left
    }

    /// For a task that is not cancelled itself. As long as the run goes on it costs money, and Wiro deletes nothing
    /// before it is over: so Wiro is asked again and again until it has heard it.
    private func abandon(_ run: WiroRun) async {
        var cost: Double?, files = WiroFiles.left
        // About three quarters of an hour: by then every run has come to its end.
        for attempt in 1...90 {
            if cost == nil { cost = await stop(run) }
            if cost != nil { files = await remove(run, 1) }
            if files != .left { break }
            try? await pause(attempt <= 12 ? min(Double(attempt), 5) : 30)
        }
        tellWhatIsLeft(of: run, cost ?? 0, files)
    }

    /// What a run has cost nevertheless (US dollars), once it is over; nil: it goes on, or nobody knows.
    private func stop(_ run: WiroRun) async -> Double? {
        // Only runs that wait can be cancelled, the others have to be killed. Shortly before its end a run can be
        // neither.
        if await !succeeds("Task/Cancel", ["taskid": run.id]) {
            _ = await succeeds("Task/Kill", ["socketaccesstoken": run.token])
        }
        do {
            let task = try await look(at: run)
            return task.isOver ? task.cost : nil
        } catch let failure as SpeechFailure where failure.cause == .key {
            return 0                // With this key nobody can do anything any more.
        } catch {
            return nil
        }
    }

    /// Nobody waits for that: the main thread may stand still because Kadraj is quitting.
    private func tellWhatIsLeft(of run: WiroRun, _ cost: Double, _ files: WiroFiles) {
        let hasLeftSound = run.hasSound && files != .deleted
        let mayDelete: Bool? = run.hasSound && files == .forbidden ? false : nil
        Task { @MainActor in
            WiroAccount.shared.hasGivenUp(cost: cost, hasLeftSound: hasLeftSound, mayDelete: mayDelete)
        }
    }

    /// For some seconds after its end Wiro may refuse to delete the files of a run.
    private func remove(_ run: WiroRun, _ attempts: Int) async -> WiroFiles {
        for attempt in 1...attempts {
            do {
                _ = try await patiently("Task/InputOutputDelete", ["tasktoken": run.token])
                return .deleted
            } catch let failure as SpeechFailure where failure.cause == .key {
                return .forbidden
            } catch {
                if attempt < attempts { try? await pause(min(Double(attempt), 5)) }
            }
        }
        return .left
    }

    private func succeeds(_ path: String, _ fields: [String: String]) async -> Bool {
        (try? await patiently(path, fields)) != nil
    }

    // MARK: Questions and answers

    /// Nothing came back that makes sense.
    private struct NoAnswer: Error {
        /// The question may have reached Wiro, and may have had its effect.
        var mayHaveArrived: Bool
    }

    /// For questions that may be asked more than once
    private func patiently(_ path: String, _ fields: [String: String] = [:]) async throws -> Fields {
        for attempt in 1...3 {
            do {
                return try await ask(path, fields)
            } catch is NoAnswer {
                if attempt < 3 { try await pause(Double(attempt)) }
            }
        }
        throw Self.unreachable
    }

    private func ask(_ path: String, _ fields: [String: String]) async throws -> Fields {
        let body = try WiroBody.json(fields)
        return try await send(path, body, idle: 30, longest: 120, WiroWatcher(size: body.data.count))
    }

    /// - idle: nothing has to happen for so long before the attempt has failed (seconds)
    private func send(_ path: String, _ body: WiroBody, idle: Double, longest: Double,
                      _ watcher: WiroWatcher) async throws -> Fields {
        var request = URLRequest(url: Self.address.appendingPathComponent(path), timeoutInterval: idle)
        request.httpMethod = "POST"
        request.setValue(body.type, forHTTPHeaderField: "Content-Type")
        request.setValue(key.key, forHTTPHeaderField: "x-api-key")
        if !key.secret.isEmpty {
            let nonce = String(Int(Date().timeIntervalSince1970 * 1000))
            let signature = Self.signature(key: key.key, secret: key.secret, nonce: nonce)
            request.setValue(nonce, forHTTPHeaderField: "x-nonce")
            request.setValue(signature, forHTTPHeaderField: "x-signature")
        }
        let session = Self.makeSession(idle: idle, longest: longest, watcher)
        defer { session.invalidateAndCancel() }
        let answer: (data: Data, response: URLResponse)
        do {
            answer = try await session.upload(for: request, from: body.data, delegate: watcher)
        } catch {
            try Task.checkCancellation()
            throw NoAnswer(mayHaveArrived: watcher.mayHaveArrived(error))
        }
        return try understand(answer.data, status: (answer.response as? HTTPURLResponse)?.statusCode ?? 0)
    }

    /// A new one for every request: a connection that was used before may be closing just now, and then URLSession
    /// sends the request once more by itself, or nobody can say whether it has arrived.
    private static func makeSession(idle: Double, longest: Double, _ watcher: WiroWatcher) -> URLSession {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.httpCookieStorage = nil
        configuration.httpShouldSetCookies = false
        configuration.urlCache = nil
        configuration.requestCachePolicy = .reloadIgnoringLocalCacheData
        configuration.urlCredentialStorage = nil
        configuration.timeoutIntervalForRequest = idle
        configuration.timeoutIntervalForResource = longest
        // Some gatekeepers want a name; it tells nothing about the user. What Wiro refuses is understood in English.
        configuration.httpAdditionalHeaders = ["User-Agent": "Kadraj", "Accept-Language": "en"]
        return URLSession(configuration: configuration, delegate: watcher, delegateQueue: nil)
    }

    static func signature(key: String, secret: String, nonce: String) -> String {
        let code = HMAC<SHA256>.authenticationCode(for: Data((secret + nonce).utf8),
                                                   using: SymmetricKey(data: Data(key.utf8)))
        return code.map { String(format: "%02x", $0) }.joined()
    }

    private func understand(_ data: Data, status: Int) throws -> Fields {
        guard let answer = Fields(try? JSONSerialization.jsonObject(with: data)),
              status != 408, status != 429, status < 500 else { throw NoAnswer(mayHaveArrived: true) }
        if status == 200, answer.isTrue("result") { return answer }
        let first = answer.objects("errors").first
        let code = Int(exactly: (first?.number("code") ?? 0).rounded(.towardZero)) ?? 0
        throw refusal(status, code, first?.text("message") ?? "")
    }

    // MARK: What has gone wrong

    static var misunderstood: SpeechFailure {
        SpeechFailure(message: String(localized: "Wiro'nun cevabı anlaşılamadı."))
    }

    private static var unreachable: SpeechFailure {
        SpeechFailure(message: String(localized: """
            Wiro'ya ulaşılamadı. İnternet bağlantını kontrol edip yeniden dene.
            """))
    }

    private static var unanswered: SpeechFailure {
        SpeechFailure(message: String(localized: """
            İstek gönderildi ama Wiro'dan cevap gelmedi. İş yine de başlamış olabilir; yeniden denemeden önce \
            wiro.ai'daki işlerine bakabilirsin.
            """))
    }

    /// Wiro's codes are the stable part; where everything has the same code, its sentences are known from the
    /// documentation.
    private func refusal(_ status: Int, _ code: Int, _ message: String) -> SpeechFailure {
        if status == 401 || code == 98 || code == 99 { return stranger(message) }
        if status == 403 {
            return SpeechFailure(cause: .key, message: String(localized: """
                Bu anahtarın bu işe izni yok. wiro.ai'daki projede “Key Access” ayarını “Full Access” yap.
                """))
        }
        switch code {
        case 92:
            return SpeechFailure(message: String(localized: """
                Wiro hesabının model izinleri bu işe izin vermiyor. İzinleri wiro.ai'dan değiştirebilirsin.
                """))
        case 93:
            let sentence = String(localized: "wiro.ai'da koyduğun harcama sınırı doldu.")
            return SpeechFailure(message: withReason(sentence, message))
        case 96:
            return SpeechFailure(cause: .busy, message: String(localized: """
                Wiro hesabında şu anda başka işler çalışıyor. Onlar bitince yeniden dene.
                """))
        case 97:
            return SpeechFailure(cause: .balance, message: String(localized: """
                Wiro bakiyen yetmiyor. Bir işin başlaması için hesapta en az 0,50 $ olmalı.
                """))
        default:
            return SpeechFailure(message: withReason(String(localized: "Wiro isteği kabul etmedi."), message))
        }
    }

    /// The key is not known, or not enough.
    private func stranger(_ message: String) -> SpeechFailure {
        func says(_ part: String) -> Bool { message.range(of: part, options: .caseInsensitive) != nil }
        if says("requires signature") {
            return SpeechFailure(cause: .key, message: String(localized: """
                Bu anahtarın projesi imza istiyor. “API Secret” değerini de gir ya da wiro.ai'da türü “API Key Only” \
                olan bir proje aç.
                """), needsSecret: true)
        }
        if says("is not valid") {
            return SpeechFailure(cause: .key, message: String(localized: "“API Secret” bu anahtara uymuyor."),
                                 needsSecret: true)
        }
        if says("requested ip") {
            return SpeechFailure(cause: .key, message: String(localized: """
                Bu anahtar yalnızca belirli internet adreslerinden kullanılabiliyor. Sınırı wiro.ai'daki proje \
                ayarlarından kaldırabilirsin.
                """))
        }
        return SpeechFailure(cause: .key, message: String(localized: """
            Wiro bu anahtarı tanımıyor. Eksik kopyalanmış ya da silinmiş olabilir.
            """))
    }

    /// The sentence and, in brackets, what Wiro says about it: one line, and not too long.
    func withReason(_ sentence: String, _ reason: String) -> String {
        var text = reason.replacingOccurrences(of: "[\\s\\p{C}]+", with: " ", options: .regularExpression)
            .trimmingCharacters(in: .whitespaces)
        // Whatever comes back: the key is not for the screen.
        for secret in [key.key, key.secret] where !secret.isEmpty {
            text = text.replacingOccurrences(of: secret, with: "…")
        }
        if text.isEmpty { return sentence }
        if text.utf16.count > 200 { text = "…" + String(units: text.units.suffix(200)) }
        return "\(sentence) (\(text))"
    }

    private func pause(_ seconds: Double) async throws {
        try await Task.sleep(for: .seconds(seconds * Self.pace))
    }
}

/// An object of JSON. Wiro writes most numbers as texts, but not all.
private struct Fields {
    private let values: [String: Any]

    init?(_ value: Any?) {
        guard let values = value as? [String: Any] else { return nil }
        self.values = values
    }

    /// Yes and no are numbers to Foundation, too.
    private static func isAnswer(_ number: NSNumber) -> Bool { CFGetTypeID(number) == CFBooleanGetTypeID() }

    func text(_ name: String) -> String {
        if let text = values[name] as? String { return text }
        guard let number = values[name] as? NSNumber, !Self.isAnswer(number) else { return "" }
        return number.stringValue
    }

    func number(_ name: String) -> Double {
        guard let number = Double(text(name).trimmingCharacters(in: .whitespaces)), number.isFinite else { return 0 }
        return number
    }

    func isTrue(_ name: String) -> Bool {
        guard let number = values[name] as? NSNumber else { return false }
        return Self.isAnswer(number) && number.boolValue
    }

    func list(_ name: String) -> [Any] { values[name] as? [Any] ?? [] }
    func objects(_ name: String) -> [Fields] { list(name).compactMap { Fields($0) } }
    func object(_ name: String) -> Fields? { Fields(values[name]) }
}

/// How long something takes. The time that this Mac sleeps does not count.
private struct Stopwatch {
    private let begin = SuspendingClock().now

    var seconds: Double { begin.duration(to: SuspendingClock().now) / Duration.seconds(1) }
}

/// Follows a request on its way.
private final class WiroWatcher: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
    private let size: Int
    private let sent: @Sendable (Double) -> Void
    private let watch = Stopwatch()
    private let lock = NSLock()
    private var count = 0

    /// - size: of the body
    init(size: Int = 0, sent: @escaping @Sendable (Double) -> Void = { _ in }) {
        self.size = size
        self.sent = sent
    }

    /// Nobody may send the key to another place. Files that have moved are looked at once more before they are fetched.
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest) async -> URLRequest? {
        nil
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didSendBodyData bytesSent: Int64,
                    totalBytesSent: Int64, totalBytesExpectedToSend: Int64) {
        sent(min(1, Double(noted(Int(totalBytesSent))) / Double(max(1, size))))
    }

    /// What was sent once counts, even if it should be sent again.
    private func noted(_ total: Int) -> Int {
        lock.lock()
        defer { lock.unlock() }
        count = max(count, total)
        return count
    }

    private var missing: Int {
        lock.lock()
        defer { lock.unlock() }
        return size - count
    }

    /// So much is still missing (a megabyte, and more than fits into the next second) that the request cannot arrive as
    /// a whole before it is stopped.
    var canStop: Bool {
        let missing = self.missing
        return missing > 1_000_000 && Double(missing) * watch.seconds > Double(size - missing)
    }

    /// Whether Wiro may have got the whole request although this came back instead of an answer.
    func mayHaveArrived(_ error: Error) -> Bool {
        let missing = self.missing
        if missing < size { return missing <= 1_000_000 }
        guard let code = (error as? URLError)?.code else { return true }
        return !Self.before.contains(code)
    }

    /// These come before anything was sent.
    private static let before: Set<URLError.Code> = [
        .notConnectedToInternet, .cannotFindHost, .dnsLookupFailed, .cannotConnectToHost, .secureConnectionFailed,
        .serverCertificateHasBadDate, .serverCertificateUntrusted, .serverCertificateHasUnknownRoot,
        .serverCertificateNotYetValid, .clientCertificateRejected, .clientCertificateRequired, .internationalRoamingOff,
        .callIsActive, .dataNotAllowed, .appTransportSecurityRequiresSecureConnection,
    ]
}

/// Gives what has been started to the one who waits for it, and knows if that one has gone.
private final class WiroHandover: @unchecked Sendable {
    private enum State {
        case open, left
        case waiting(CheckedContinuation<WiroRun, Error>)
        case answered(Result<WiroRun, Error>)
    }

    private let lock = NSLock()
    private var state = State.open

    func wait(_ continuation: CheckedContinuation<WiroRun, Error>) {
        lock.lock()
        defer { lock.unlock() }
        switch state {
        case .open, .waiting: state = .waiting(continuation)
        case .answered(let result): continuation.resume(with: result)
        case .left: continuation.resume(throwing: CancellationError())
        }
    }

    /// false: nobody is there to take it.
    func deliver(_ result: Result<WiroRun, Error>) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        switch state {
        case .open: break
        case .waiting(let continuation): continuation.resume(with: result)
        case .answered, .left: return false
        }
        state = .answered(result)
        return true
    }

    /// Nobody waits any more. What has been delivered by then is still taken.
    func leave() {
        lock.lock()
        defer { lock.unlock() }
        switch state {
        case .open: break
        case .waiting(let continuation): continuation.resume(throwing: CancellationError())
        case .answered, .left: return
        }
        state = .left
    }
}

/// What must not simply be forgotten: sound that was sent somewhere, files that lie about. Quitting cancels it and
/// gives it some time to clear up, because nobody could do that afterwards.
final class SpeechWork: @unchecked Sendable {
    static let shared = SpeechWork()

    private let lock = NSLock()
    private var running: [UUID: @Sendable () -> Void] = [:]
    private var isQuitting = false
    private let everything = DispatchGroup()
    /// How much is going on in `everything`
    private var count = 0

    private init() {}

    var isBusy: Bool {
        lock.lock()
        defer { lock.unlock() }
        return count > 0
    }

    private func enter() {
        lock.lock()
        defer { lock.unlock() }
        count += 1
        everything.enter()
    }

    private func leave() {
        lock.lock()
        defer { lock.unlock() }
        count -= 1
        everything.leave()
    }

    /// Work that is cancelled together with the one who waits for it. Then it throws a CancellationError, whatever the
    /// request that was interrupted says.
    func run<T: Sendable>(_ work: @escaping @Sendable () async throws -> T) async throws -> T {
        try Task.checkCancellation()
        await Self.watch()
        let id = UUID()
        guard let task = begin(id, work) else { throw CancellationError() }
        defer { forget(id) }
        return try await withTaskCancellationHandler {
            try await task.value
        } onCancel: {
            task.cancel()
        }
    }

    /// Work that has to be done also if nobody waits for it any more.
    func finish<T: Sendable>(_ work: @escaping @Sendable () async -> T) -> Task<T, Never> {
        enter()
        return Task.detached(priority: .userInitiated) { () async -> T in
            defer { self.leave() }
            return await work()
        }
    }

    /// nil: Kadraj is quitting.
    private func begin<T: Sendable>(_ id: UUID, _ work: @escaping @Sendable () async throws -> T) -> Task<T, Error>? {
        lock.lock()
        defer { lock.unlock() }
        if isQuitting { return nil }
        count += 1
        everything.enter()
        let task = Task.detached(priority: .userInitiated) { () async throws -> T in
            defer { self.leave() }
            do {
                return try await work()
            } catch {
                try Task.checkCancellation()
                throw error
            }
        }
        running[id] = { task.cancel() }
        return task
    }

    private func forget(_ id: UUID) {
        lock.lock()
        defer { lock.unlock() }
        running[id] = nil
    }

    private func cancelAll() {
        lock.lock()
        isQuitting = true
        let cancels = Array(running.values)
        lock.unlock()
        for cancel in cancels { cancel() }
    }

    /// Cancels everything and waits until it has cleared up, but not longer than so many seconds. Nothing new begins.
    func end(within seconds: Double) async {
        cancelAll()
        let everything = self.everything
        _ = await RecWait.limited(to: seconds) { () async -> Void in
            await withCheckedContinuation { (next: CheckedContinuation<Void, Never>) in
                everything.notify(queue: .global()) { next.resume() }
            }
        }
    }

    @MainActor private static var observer: NSObjectProtocol?

    @MainActor private static func watch() {
        guard observer == nil else { return }
        observer = NotificationCenter.default.addObserver(
            forName: NSApplication.willTerminateNotification, object: nil, queue: nil
        ) { _ in
            // Mostly `end` has done that already. The main thread stands still here.
            SpeechWork.shared.cancelAll()
            _ = SpeechWork.shared.everything.wait(timeout: .now() + 3)
        }
    }
}
