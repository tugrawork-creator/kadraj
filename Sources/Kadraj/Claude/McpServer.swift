import Foundation

/// Lets Claude work with the recordings, or any other program that speaks MCP (Model Context Protocol). That program
/// starts "Kadraj mcp", writes its requests to the standard input and reads the answers from the standard output, one
/// JSON text per line. The server ends when the input ends. It listens to nobody else, and nothing goes over the network.
enum McpServer {
    /// Without dashes: the "claude" command keeps those for itself.
    static let command = "mcp"

    static var isAsked: Bool { CommandLine.arguments.dropFirst().first == command }

    /// Answers until the input ends. No window and no Dock icon: NSApplication must not be touched from here.
    static func run() -> Never {
        // Only messages may go to the standard output. Whatever the system prints there goes to the other one.
        let output = dup(STDOUT_FILENO)
        dup2(STDERR_FILENO, STDOUT_FILENO)
        signal(SIGPIPE, SIG_IGN)            // nobody reads any more: then the input ends as well
        let server: McpConversation
        do {
            server = try McpConversation(output: output)
        } catch {
            FileHandle.standardError.write(Data("Kadraj mcp: \(error.localizedDescription)\n".utf8))
            exit(1)
        }
        server.stopWhenTold()
        Thread.detachNewThread { server.listen() }
        dispatchMain()
    }

    /// One of the files that Claude gets to know: Resources/claude.
    static func resource(_ name: String) throws -> Data {
        let folder = Bundle.main.resourceURL ?? Bundle.main.bundleURL
        return try Data(contentsOf: folder.appendingPathComponent("claude").appendingPathComponent(name))
    }

    /// Such as "2.4.0"
    static var version: String { Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "0.0.0" }
}

/// A request that cannot be carried out at all: the protocol has numbers for that.
private struct McpError: Error {
    static let notJSON = -32700, notARequest = -32600, unknownMethod = -32601, wrongParameters = -32602
    static let ownFault = -32603, unsupportedVersion = -32022

    let code: Int
    let message: String
    var details: [String: Any]?

    init(_ code: Int, _ message: String, details: [String: Any]? = nil) {
        self.code = code
        self.message = message
        self.details = details
    }
}

/// The other end of the standard input and output. One thread reads; every call of a tool has a task of its own.
private final class McpConversation: @unchecked Sendable {
    /// Since this version every request stands for itself and says which version it speaks.
    private static let current = "2026-07-28"
    /// Before, both sides agreed on one at the beginning ("initialize"). Newest first.
    private static let older = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"]
    private static let field = "io.modelcontextprotocol/"
    /// How long others may keep what was said about the server and its tools: they only change with an update
    /// (milliseconds).
    private static let keeps = 3_600_000

    private let output: Int32
    private let writing = NSLock()
    private let instructions: String
    private let tools: [Any]
    private let toolbox = Toolbox()
    /// What is being worked on, by the id of the request.
    private var running: [String: Task<Void, Never>] = [:]
    private let lock = NSLock()
    private var signals: [DispatchSourceSignal] = []

    init(output: Int32) throws {
        self.output = output
        let text = try McpServer.resource("instructions.txt")
        instructions = String(decoding: text, as: UTF8.self)
            .replacingOccurrences(of: "\r\n", with: "\n").trimmingCharacters(in: .whitespacesAndNewlines)
        let list = try JSONSerialization.jsonObject(with: McpServer.resource("tools.json"))
        tools = list as? [Any] ?? []
    }

    // MARK: - Receiving

    func listen() {
        let size = 65_536
        var buffer = [UInt8](repeating: 0, count: size)
        var line = Data()
        while true {
            let count = read(STDIN_FILENO, &buffer, size)
            if count < 0, errno == EINTR || errno == EAGAIN {
                usleep(10_000)
                continue
            }
            guard count > 0 else { break }
            var news = buffer[0..<count]
            while let end = news.firstIndex(of: 0x0A) {
                line.append(contentsOf: news[news.startIndex..<end])
                receive(line: line)
                line = Data()
                news = news[(end + 1)..<news.endIndex]
            }
            line.append(contentsOf: news)
        }
        receive(line: line)
        stop()
    }

    private func receive(line: Data) {
        guard line.contains(where: { $0 > 0x20 }) else { return }
        // This thread never ends, so nobody else would clear away what is made here.
        autoreleasepool {
            let mark: [UInt8] = [0xEF, 0xBB, 0xBF]          // some write it at the beginning
            let text = line.starts(with: mark) ? Data(line.dropFirst(mark.count)) : line
            guard let json = try? JSONSerialization.jsonObject(with: text, options: [.fragmentsAllowed]) else {
                send(Self.failure(nil, McpError(McpError.notJSON, "This line is not JSON.")))
                return
            }
            // For a while several messages could come at once.
            if let several = json as? [Any] {
                for one in several { receive(message: one as? [String: Any]) }
            } else {
                receive(message: json as? [String: Any])
            }
        }
    }

    private func receive(message: [String: Any]?) {
        let number = Self.value(message, "id")
        guard let method = Self.value(message, "method") as? String else {
            // An answer is nothing to worry about, though this server never asks.
            if Self.value(message, "result") == nil, Self.value(message, "error") == nil {
                send(Self.failure(number, McpError(McpError.notARequest, "This is not a request.")))
            }
            return
        }
        let parameters = Self.value(message, "params") as? [String: Any] ?? [:]
        guard let id = number else {
            if method == "notifications/cancelled" { cancel(Self.value(parameters, "requestId")) }
            return
        }
        do {
            let meta = Self.value(parameters, "_meta") as? [String: Any]
            let isCurrent = try Self.isCurrent(method, meta)
            if method == "tools/call" {
                try begin(id, parameters, Self.value(meta, "progressToken"), isCurrent)
            } else {
                let result = try answer(method, parameters, isCurrent)
                send(Self.success(id, result, isCurrent))
            }
        } catch let problem as McpError {
            send(Self.failure(id, problem))
        } catch {
            send(Self.failure(id, McpError(McpError.ownFault, "Kadraj ran into a problem: " + error.localizedDescription)))
        }
    }

    private static func value(_ fields: [String: Any]?, _ key: String) -> Any? {
        guard let found = fields?[key], !(found is NSNull) else { return nil }
        return found
    }

    /// Whether a request comes from a program of the present kind, which says so in each of them.
    private static func isCurrent(_ method: String, _ meta: [String: Any]?) throws -> Bool {
        guard let version = value(meta, field + "protocolVersion") else {
            if method != "server/discover" { return false }
            throw McpError(McpError.wrongParameters, "_meta has to contain " + field + "protocolVersion.")
        }
        guard let text = version as? String, text == current else {
            throw McpError(McpError.unsupportedVersion, "Unsupported protocol version",
                           details: ["supported": [current], "requested": version])
        }
        guard value(meta, field + "clientCapabilities") is [String: Any] else {
            throw McpError(McpError.wrongParameters, "_meta has to contain " + field + "clientCapabilities.")
        }
        return true
    }

    // MARK: - Answering

    private static var myself: [String: Any] {
        ["name": "kadraj", "title": "Kadraj", "version": McpServer.version]
    }

    private func answer(_ method: String, _ parameters: [String: Any], _ isCurrent: Bool) throws -> [String: Any] {
        let abilities: [String: Any] = ["tools": [String: Any]()]
        var result: [String: Any] = [:]
        if method == "tools/list" {
            result["tools"] = tools
        } else if isCurrent, method == "server/discover" {
            result["supportedVersions"] = [Self.current]
            result["capabilities"] = abilities
            result["instructions"] = instructions
        } else if !isCurrent, method == "initialize" {
            let asked = Self.value(parameters, "protocolVersion") as? String ?? ""
            result["protocolVersion"] = Self.older.contains(asked) ? asked : Self.older[0]
            result["capabilities"] = abilities
            result["serverInfo"] = Self.myself
            result["instructions"] = instructions
        } else if isCurrent || method != "ping" {
            throw McpError(McpError.unknownMethod, "Unknown method: " + method)
        }
        if isCurrent {
            result["ttlMs"] = Self.keeps
            result["cacheScope"] = "public"
        }
        return result
    }

    private static func success(_ id: Any, _ result: [String: Any], _ isCurrent: Bool) -> [String: Any] {
        var result = result
        if isCurrent {
            result["resultType"] = "complete"
            result["_meta"] = [field + "serverInfo": myself]
        }
        return ["jsonrpc": "2.0", "id": id, "result": result]
    }

    /// `id`: nil if it could not be read; then it is left out.
    private static func failure(_ id: Any?, _ problem: McpError) -> [String: Any] {
        var error: [String: Any] = ["code": problem.code, "message": problem.message]
        if let details = problem.details { error["data"] = details }
        var message: [String: Any] = ["jsonrpc": "2.0", "error": error]
        if let id { message["id"] = id }
        return message
    }

    private func send(_ message: [String: Any]) {
        guard var line = try? JSONSerialization.data(withJSONObject: message,
                                                     options: [.sortedKeys, .withoutEscapingSlashes]) else { return }
        line.append(0x0A)
        writing.lock()
        defer { writing.unlock() }
        line.withUnsafeBytes { (bytes: UnsafeRawBufferPointer) in
            guard let start = bytes.baseAddress else { return }
            var done = 0
            while done < bytes.count {
                let count = write(output, start + done, bytes.count - done)
                if count < 0, errno == EINTR || errno == EAGAIN {
                    usleep(1_000)
                    continue
                }
                guard count > 0 else { return }         // nobody is there any more
                done += count
            }
        }
    }

    // MARK: - Working

    private static func key(of id: Any) -> String {
        if let text = id as? String { return "s" + text }
        return "n" + ((id as? NSNumber)?.stringValue ?? String(describing: id))
    }

    /// Tools take their time, and meanwhile others can be called.
    private func begin(_ id: Any, _ parameters: [String: Any], _ progressToken: Any?, _ isCurrent: Bool) throws {
        let name = Self.value(parameters, "name") as? String ?? ""
        guard toolbox.has(name) else { throw McpError(McpError.wrongParameters, "Unknown tool: " + name) }
        let given: Any = Self.value(parameters, "arguments") ?? [String: Any]()
        guard let arguments = given as? [String: Any] else {
            throw McpError(McpError.wrongParameters, "arguments has to be an object.")
        }
        let key = Self.key(of: id), progress = report(to: progressToken)
        // The lock also keeps the task from being over before it is noted down.
        lock.lock()
        defer { lock.unlock() }
        running[key] = Task.detached {
            let result = await self.work(name, arguments, progress)
            // Whoever has cancelled a request does not want to hear of it again.
            if !Task.isCancelled { self.send(Self.success(id, result, isCurrent)) }
            self.forget(key)
        }
    }

    private func forget(_ key: String) {
        lock.lock()
        defer { lock.unlock() }
        running[key] = nil
    }

    private func work(_ name: String, _ arguments: [String: Any], _ progress: @escaping ToolProgress) async
        -> [String: Any] {
        let activity = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .idleSystemSleepDisabled],
                                                             reason: "Claude")
        defer { ProcessInfo.processInfo.endActivity(activity) }
        let problem: String
        do {
            let content = try await toolbox.call(name, arguments, progress)
            return ["content": content, "isError": false]
        } catch is CancellationError {
            problem = "This was cancelled."
        } catch let known as ToolProblem {
            problem = known.message
        } catch {
            problem = "Kadraj ran into a problem: " + error.localizedDescription
        }
        let words: [String: Any] = ["type": "text", "text": problem]
        return ["content": [words], "isError": true]
    }

    /// Says how far something is, if somebody wants to know.
    private func report(to token: Any?) -> ToolProgress {
        guard let token else { return { _, _ in } }
        let report = McpReport(token: token) { [self] in send($0) }
        return { done, what in report.tell(done, what) }
    }

    private func cancel(_ id: Any?) {
        guard let id else { return }
        lock.lock()
        let task = running[Self.key(of: id)]
        lock.unlock()
        task?.cancel()
    }

    /// Nobody reads the answers any more: what is under way ends, and puts away what it has begun.
    private func stop() {
        lock.lock()
        let tasks = Array(running.values)
        lock.unlock()
        for task in tasks { task.cancel() }
        let isOver = DispatchSemaphore(value: 0)
        Task.detached {
            await self.toolbox.stop()
            for task in tasks { await task.value }
            isOver.signal()
        }
        _ = isOver.wait(timeout: .now() + 5)
        // Not exit(): that would take apart the libraries of the system while their threads may still be drawing.
        _exit(0)
    }

    /// Some do not only close the input but also tell the process to end, and don't wait long. Unfinished files have to
    /// go then, too.
    func stopWhenTold() {
        for number in [SIGTERM, SIGINT] {
            signal(number, SIG_IGN)
            let source = DispatchSource.makeSignalSource(signal: number, queue: .global())
            source.setEventHandler { self.stop() }
            source.resume()
            signals.append(source)
        }
    }
}

/// Tells how far one call is, and not more often than is useful.
private final class McpReport: @unchecked Sendable {
    /// Between two messages (seconds).
    private static let interval = 0.3

    private let token: Any
    private let send: ([String: Any]) -> Void
    private let lock = NSLock()
    private var told = -1
    private var last = -Double.infinity

    init(token: Any, send: @escaping ([String: Any]) -> Void) {
        self.token = token
        self.send = send
    }

    func tell(_ done: Double, _ what: String) {
        guard done.isFinite else { return }
        lock.lock()
        defer { lock.unlock() }
        let percent = Int(min(max(done, 0), 1) * 100), now = ProcessInfo.processInfo.systemUptime
        guard percent > told, now - last >= Self.interval else { return }
        told = percent
        last = now
        let parameters: [String: Any] = ["progressToken": token, "progress": percent, "total": 100, "message": what]
        send(["jsonrpc": "2.0", "method": "notifications/progress", "params": parameters])
    }
}
