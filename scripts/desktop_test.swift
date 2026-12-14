// Uses the text in the editor of Kadraj like a person, and connects Claude: clicks, presses keys, types. Everything is
// found through the accessibility interface of macOS, so what this test cannot find VoiceOver cannot find either. It needs
// that permission, which GitHub's machines give to whatever their shell starts. Wiro is played by scripts/fake_wiro.py.
// It takes over the mouse, the keys and the clipboard: nothing for a Mac that somebody is working with.
//
//     swiftc -swift-version 5 scripts/desktop_test.swift -o desktop_test
//     ./desktop_test <Kadraj.app> <project in the library> <folder of a running fake_wiro.py> <folder for pictures>
//
// The app has to be built with the developer's tools, and the project to be the sample of --make-sample. A copy of the app
// has to be in /Applications, and the app itself somewhere else: Claude is only told about the one in /Applications.
import AppKit
import ApplicationServices
import Carbon.HIToolbox

// MARK: - What is on the screen

struct Element {
    let reference: AXUIElement

    func attribute(_ name: String) -> CFTypeRef? {
        var value: CFTypeRef?
        return AXUIElementCopyAttributeValue(reference, name as CFString, &value) == .success ? value : nil
    }

    func text(_ name: String) -> String { attribute(name) as? String ?? "" }

    var role: String { text("AXRole") }
    var value: String { text("AXValue") }
    /// What VoiceOver would call it
    var names: [String] { ["AXTitle", "AXDescription", "AXValue"].map { text($0) }.filter { !$0.isEmpty } }
    var isEnabled: Bool { (attribute("AXEnabled") as? NSNumber)?.boolValue ?? true }
    var isOn: Bool { (attribute("AXValue") as? NSNumber)?.boolValue ?? false }

    var children: [Element] {
        let found = attribute("AXChildren") as? [AXUIElement] ?? []
        return found.map { Element(reference: $0) }
    }

    /// This one and everything that is in it
    var all: [Element] { [self] + children.flatMap { $0.all } }

    /// Counted from the top left of the screen, like the places of the mouse
    var frame: CGRect {
        var origin = CGPoint.zero, size = CGSize.zero
        if let value = attribute("AXPosition") { AXValueGetValue(value as! AXValue, .cgPoint, &origin) }
        if let value = attribute("AXSize") { AXValueGetValue(value as! AXValue, .cgSize, &size) }
        return CGRect(origin: origin, size: size)
    }

    func has(_ name: String, _ role: String?) -> Bool {
        (role == nil || self.role == role) && names.contains(name)
    }

    func press() { AXUIElementPerformAction(reference, "AXPress" as CFString) }

    func focus() { AXUIElementSetAttributeValue(reference, "AXFocused" as CFString, kCFBooleanTrue) }
}

// MARK: - The hands of the user

func post(_ event: CGEvent?, _ flags: CGEventFlags = []) {
    event?.flags = flags
    event?.post(tap: .cghidEventTap)
    usleep(30_000)
}

func click(_ point: CGPoint) {
    for type in [CGEventType.leftMouseDown, .leftMouseUp] {
        let event = CGEvent(mouseEventSource: nil, mouseType: type, mouseCursorPosition: point, mouseButton: .left)
        event?.setIntegerValueField(.mouseEventClickState, value: 1)
        post(event)
    }
}

/// - times: more than one: the key is held down, and its further presses are repetitions.
func press(key: Int, _ flags: CGEventFlags = [], times: Int = 1) {
    for n in 0..<times {
        let event = CGEvent(keyboardEventSource: nil, virtualKey: CGKeyCode(key), keyDown: true)
        event?.setIntegerValueField(.keyboardEventAutorepeat, value: n == 0 ? 0 : 1)
        post(event, flags)
    }
    post(CGEvent(keyboardEventSource: nil, virtualKey: CGKeyCode(key), keyDown: false), flags)
}

func enter(_ text: String) {
    for character in text {
        let units = Array(String(character).utf16)
        for isDown in [true, false] {
            let event = CGEvent(keyboardEventSource: nil, virtualKey: 0, keyDown: isDown)
            event?.keyboardSetUnicodeString(stringLength: units.count, unicodeString: units)
            post(event)
        }
    }
}

// MARK: - Looking and waiting

var failures = 0
var running: Element?

func everything() -> [Element] { running?.all ?? [] }

func find(_ name: String, _ role: String? = nil) -> Element? { everything().first { $0.has(name, role) } }

@discardableResult
func wait(_ seconds: Double = 15, until condition: () -> Bool) -> Bool {
    let end = Date(timeIntervalSinceNow: seconds)
    while !condition() {
        if Date() > end { return false }
        // macOS tells only whoever listens which programs are running.
        RunLoop.main.run(until: Date(timeIntervalSinceNow: 0.05))
        usleep(150_000)
    }
    return true
}

@discardableResult
func run(_ tool: String, _ arguments: [String]) -> Int32 {
    let process = Process()
    process.executableURL = URL(fileURLWithPath: tool)
    process.arguments = arguments
    guard (try? process.run()) != nil else { return -1 }
    process.waitUntilExit()
    return process.terminationStatus
}

func shoot(_ name: String) {
    run("/usr/sbin/screencapture", ["-x", pictures.appendingPathComponent("desktop-\(name).png").path])
}

/// How bright the middle of the preview is (0 ... 1): it lies above the middle of the buttons that play it.
func brightness() -> Double {
    guard let first = find("Başa git", "AXButton")?.frame, let last = find("Sona git", "AXButton")?.frame else { return -1 }
    let file = pictures.appendingPathComponent("desktop-point.png")
    let x = Int(first.midX + last.midX) / 2 - 20, y = Int(first.midY) - 210
    run("/usr/sbin/screencapture", ["-x", "-R", "\(x),\(y),40,40", file.path])
    guard let data = try? Data(contentsOf: file), let picture = NSBitmapImageRep(data: data) else { return -1 }
    var sum = 0.0
    for x in 0..<8 {
        for y in 0..<8 {
            let color = picture.colorAt(x: x * picture.pixelsWide / 8, y: y * picture.pixelsHigh / 8)
            sum += Double(color?.usingColorSpace(.sRGB)?.brightnessComponent ?? 0)
        }
    }
    return sum / 64
}

func check(_ isRight: Bool, _ what: String) {
    print("  \(isRight ? "✓" : "✗ HATA:") \(what)")
    guard !isRight else { return }
    failures += 1
    shoot("failure-\(failures)")
}

/// Waits for something and presses it.
func press(_ name: String, _ role: String = "AXButton") {
    var found: Element?
    wait {
        found = find(name, role)
        return found?.isEnabled == true
    }
    guard let found else {
        check(false, "“\(name)” bulunamadı (\(role))")
        return
    }
    found.press()
}

/// An entry of the menu beside the sections of the tab
func choose(_ entry: String) {
    var button: Element?
    wait {
        button = everything().first { $0.names.contains("Diğer") && $0.role != "AXMenuItem" }
        return button != nil
    }
    guard let button else {
        check(false, "menü bulunamadı")
        return
    }
    // With the mouse: whoever asks macOS to press a menu has to wait until it is closed again.
    click(CGPoint(x: button.frame.midX, y: button.frame.midY))
    press(entry, "AXMenuItem")
}

/// A button of a question, a window or sheet that has both of these. Others may have the same name elsewhere.
func button(_ choice: String, beside other: String) -> Element? {
    // A sheet lies in its window: the last one that has both is the question itself.
    let question = everything().last { element in
        guard ["AXSheet", "AXWindow"].contains(element.role) else { return false }
        let names = element.all.filter { $0.role == "AXButton" }.flatMap { $0.names }
        return names.contains(choice) && names.contains(other)
    }
    return question?.all.first { $0.has(choice, "AXButton") }
}

/// Answers a question with the first of these two buttons.
/// - return: Return is pressed before. Whoever does that without looking must not have chosen anything.
func answer(_ choice: String, _ other: String, _ what: String, return isPressed: Bool = false) {
    check(wait(8) { button(choice, beside: other) != nil }, what)
    shoot("question-\(choice)")
    if isPressed {
        usleep(500_000)
        press(key: kVK_Return)
        usleep(500_000)
        check(button(choice, beside: other) != nil, "Enter'a basmak hiçbirini seçmiyor")
    }
    button(choice, beside: other)?.press()
}

/// What ⌘C has copied
func copied() -> String {
    NSPasteboard.general.clearContents()
    press(key: kVK_ANSI_C, .maskCommand)
    var text = ""
    wait(3) {
        text = NSPasteboard.general.string(forType: .string) ?? ""
        return !text.isEmpty
    }
    return text
}

/// A file of the project or of the server, as JSON
func json(_ url: URL) -> [String: Any] {
    guard let data = try? Data(contentsOf: url) else { return [:] }
    return (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] ?? [:]
}

// MARK: - Before it begins

let arguments = CommandLine.arguments
guard arguments.count == 5 else {
    print("usage: desktop_test <Kadraj.app> <project> <folder of fake_wiro.py> <folder for pictures>")
    exit(2)
}
let app = arguments[1]
let project = URL(fileURLWithPath: arguments[2])
let server = URL(fileURLWithPath: arguments[3])
let pictures = URL(fileURLWithPath: arguments[4])
setvbuf(stdout, nil, _IOLBF, 0)

print("Yazı, gerçek fare ve klavyeyle:")
guard AXIsProcessTrusted() else {
    print("Erişilebilirlik izni yok")
    exit(2)
}
guard let address = try? String(contentsOf: server.appendingPathComponent("address.txt"), encoding: .utf8) else {
    print("fake_wiro.py yok")
    exit(2)
}

// What Wiro will answer later: the sentences of the sample, each a little different, so that the new text can be told
// from the old one.
let sentences = json(project.appendingPathComponent("transcript.json"))["sentences"] as? [[String: Any]] ?? []

func segment(_ sentence: [String: Any]) -> [String: Any]? {
    guard var words = sentence["words"] as? [[String: Any]], let first = words.first, let last = words.last else {
        return nil
    }
    words[0]["text"] = "Yeni"
    var made = [String: Any]()
    made["start"] = first["start"]
    made["end"] = last["end"]
    made["speaker"] = NSNull()
    made["text"] = words.compactMap { $0["text"] as? String }.joined(separator: " ")
    made["words"] = words
    return made
}

let segments: [[String: Any]] = sentences.compactMap { segment($0) }
let heard: [String: Any] = ["version": 1, "media": [String: Any](), "timing": "word", "speakers": [String: Any](),
                            "segments": segments, "language": "tr"]
try JSONSerialization.data(withJSONObject: heard).write(to: server.appendingPathComponent("transcript.json"))
let suggestion = """
    {"titles": ["Örnek Ekran nasıl kullanılır?"], "description": "Bu videoda örnek ekranı gösteriyorum.",
     "chapters": [{"sentence": 1, "title": "Giriş"}]}
    """
try Data(suggestion.utf8).write(to: server.appendingPathComponent("writing.txt"))

/// What was asked at Wiro with keys of this kind, or at all
func requests(_ kind: String? = nil) -> [String] {
    let log = (try? String(contentsOf: server.appendingPathComponent("requests.txt"), encoding: .utf8)) ?? ""
    return log.split(separator: "\n").compactMap { line -> String? in
        let entry = (try? JSONSerialization.jsonObject(with: Data(line.utf8))) as? [String: Any]
        guard let post = entry?["post"] as? String else { return nil }
        return kind == nil || entry?["key"] as? String == kind ? post : nil
    }
}

func isRunning(_ program: NSRunningApplication) -> Bool { kill(program.processIdentifier, 0) == 0 }

/// Opens Kadraj, with its newest recording in the editor unless the flags say something else.
func open(_ path: String = app, _ flags: [String] = ["--open-editor", "--inspector=text"]) -> NSRunningApplication {
    run("/usr/bin/open", ["-n", path, "--env", "KADRAJ_WIRO_URL=\(address)", "--args"] + flags
        + ["-AppleLanguages", "(tr)", "-ApplePersistenceIgnoreState", "YES"])
    var found: NSRunningApplication?
    wait(30) {
        found = NSRunningApplication.runningApplications(withBundleIdentifier: "app.kadraj.studio").first(where: isRunning)
        return found != nil
    }
    guard let found else {
        print("Kadraj açılmadı")
        exit(1)
    }
    running = Element(reference: AXUIElementCreateApplication(found.processIdentifier))
    return found
}

/// Ends it without a question.
func end(_ program: NSRunningApplication) {
    program.terminate()
    if !wait(10, until: { !isRunning(program) }) { program.forceTerminate() }
    wait(10) { !isRunning(program) }
}

let kadraj = open()

/// The text of the recording as it can be read now
func words() -> String { find("Konuşma metni", "AXTextArea")?.value ?? "" }

/// Opens the form for a key of the tests, and gives it to Kadraj.
func connect(_ key: String) {
    let names = ["API anahtarı", "API anahtarını yapıştır"]
    func field() -> Element? {
        everything().first { $0.role == "AXTextField" && (!Set($0.names).isDisjoint(with: names)
                                                          || names.contains($0.text("AXPlaceholderValue"))) }
    }
    check(wait { field() != nil }, "anahtar soruluyor")
    field()?.focus()
    usleep(300_000)
    enter(key)
    press("Bağla")
    check(wait { find("Yazıya Dök", "AXButton")?.isEnabled == true }, "anahtar kabul edildi")
}

// MARK: - Words

check(wait(30) { words().contains("Merhaba,") }, "metin okunabiliyor: \(words().prefix(60))")
usleep(500_000)
shoot("text")
let place = find("Konuşma metni", "AXTextArea")?.frame ?? .zero

/// The first word of the first line
func clickFirstWord() { click(CGPoint(x: place.minX + 14, y: place.minY + 11)) }

clickFirstWord()
check(wait { find("Kes", "AXButton")?.isEnabled == true }, "kelimeye tıklayınca seçiliyor")
var text = copied()
check(text == "Merhaba,", "⌘C kopyalıyor: \(text)")
press(key: kVK_RightArrow)
text = copied()
check(text == "bu", "sağ ok sonraki kelimeye gidiyor: \(text)")
press(key: kVK_RightArrow, .maskShift)
text = copied()
check(text == "bu kayıtta", "Shift ile iki kelime: \(text)")
press(key: kVK_DownArrow)
text = copied()
check(text == "Iıı,", "aşağı ok sonraki cümleye gidiyor: \(text)")
press(key: kVK_UpArrow)
text = copied()
check(text == "Merhaba,", "yukarı ok geri geliyor: \(text)")

let before = brightness()
press("Kes")
let after = (0..<6).map { _ in brightness() }
check(wait { find("Geri Getir", "AXButton") != nil }, "kesildi")
check(before > 0.2 && after.allSatisfy { $0 > before / 2 },
      "önizleme kararmıyor: \(([before] + after).map { String(format: "%.2f", $0) }.joined(separator: " "))")
shoot("cut")
press("Geri Getir")
check(wait { find("Kes", "AXButton") != nil }, "geri getirildi")
clickFirstWord()
press(key: kVK_Delete, times: 6)
usleep(500_000)
check(find("Geri Getir", "AXButton") != nil, "basılı tutulan silme tuşu bir kez kesiyor")
press(key: kVK_ANSI_Z, .maskCommand)
check(wait { find("Kes", "AXButton") != nil }, "⌘Z geri alıyor")
press(key: kVK_Escape)
check(wait { find("Kes", "AXButton") == nil }, "Esc seçimi bırakıyor")

print("Düzeltme:")
func field() -> Element? { find("Düzeltilmiş metin") }
clickFirstWord()
press("Düzelt")
check(wait { field() != nil }, "düzeltme alanı açıldı")
usleep(500_000)
press(key: kVK_ANSI_A, .maskCommand)
enter("Selamlar,")
shoot("correction")
press(key: kVK_Return)
check(wait { words().hasPrefix("Selamlar, bu") }, "kelime düzeltildi: \(words().prefix(40))")
clickFirstWord()
press(key: kVK_RightArrow)
press("Düzelt")
check(wait { field()?.value == "bu" }, "ikinci kelime yazılabiliyor")
usleep(500_000)
press(key: kVK_ANSI_Z, .maskCommand)
usleep(300_000)
check(field()?.value == "bu" && words().hasPrefix("Selamlar, bu"),
      "⌘Z ne öbür alanda yazılanı ne de videonun son adımını geri alıyor: \(field()?.value ?? "alan yok")")
enter("şu")
check(wait { field()?.value == "şu" }, "yazınca seçili kelimenin yerine geçiyor: \(field()?.value ?? "alan yok")")
press(key: kVK_ANSI_Z, .maskCommand)
check(wait { field()?.value == "bu" }, "⌘Z bu alanda yazılanı geri alıyor: \(field()?.value ?? "alan yok")")
press(key: kVK_Delete, times: 2)
usleep(300_000)
check(words().hasPrefix("Selamlar, bu"), "alanda basılan silme tuşu videoyu kesmiyor")
press(key: kVK_Escape)
check(wait { field() == nil }, "Esc yazmayı bırakıyor")
check(words().hasPrefix("Selamlar, bu"), "ve hiçbir şeyi değiştirmiyor: \(words().prefix(40))")

print("Altyazı:")
press("Altyazı", "AXRadioButton")
press("Vurgulu")
/// The switch, not the words beside it
func isShown() -> Bool {
    everything().contains { $0.names.contains("Videoda göster") && $0.role != "AXStaticText" && $0.isOn }
}
check(wait { isShown() }, "stil seçilince altyazı açılıyor")
usleep(800_000)
shoot("subtitles")

// MARK: - Wiro

print("Wiro'yla yeniden:")
press("Metin", "AXRadioButton")
choose("Yeniden Yazıya Dök…")

press("Wiro", "AXRadioButton")
check(wait { find("Bağla", "AXButton") != nil }, "bağlanma adımları görünüyor")
check(requests().isEmpty, "bağlanmadan önce bir şey gönderilmedi")
shoot("steps")
connect("good-12345678")
shoot("order")
press("Yazıya Dök")
check(wait(60) { words().hasPrefix("Yeni bu") }, "yeni metin geldi: \(words().prefix(40))")
usleep(500_000)
shoot("new-text")
let saved = json(project.appendingPathComponent("transcript.json"))
check(saved["engine"] as? String == "wiro" && "\(saved["sentences"] ?? "")".contains("Yeni"), "metin dosyası yazıldı")

press("YouTube", "AXRadioButton")
press("Öneri Yaz")
check(wait(30) { everything().contains { $0.value.contains("Örnek Ekran nasıl") } }, "başlık önerildi")
shoot("youtube")

print("Kapatırken:")
press("Metin", "AXRadioButton")
choose("Wiro Bağlantısını Kaldır")
answer("Bağlantıyı Kaldır", "Vazgeç", "bağlantı sorularak kaldırılıyor")
choose("Yeniden Yazıya Dök…")
connect("slow-12345678")
press("Yazıya Dök")
func isWaiting() -> Bool { find("Wiro'da sıra bekleniyor…") != nil }
check(wait(30) { isWaiting() }, "sırada bekliyor")
press(key: kVK_ANSI_W, .maskCommand)
answer("Vazgeç", "Durdur ve Kapat", "pencere kapanırken soruluyor")
usleep(800_000)
check(isWaiting(), "vazgeçince pencere de iş de duruyor")
press(key: kVK_ANSI_Q, .maskCommand)
answer("Vazgeç", "Durdur ve Çık", "çıkarken soruluyor", return: true)
usleep(800_000)
check(isRunning(kadraj) && isWaiting(), "vazgeçince Kadraj açık kalıyor")

let file = project.appendingPathComponent("project.json")
press(key: kVK_ANSI_W, .maskCommand)
answer("Durdur ve Kapat", "Vazgeç", "yine soruluyor")
check(wait { !isWaiting() }, "pencere kapandı")
check(wait(20) { requests("slow").contains("Task/InputOutputDelete") }, "Wiro'daki iş durduruldu, sesi silindi")
end(kadraj)

print("Çıkarken:")
let again = open()
check(wait(30) { words().hasPrefix("Yeni bu") }, "kayıt yeniden açıldı")
choose("Yeniden Yazıya Dök…")
press("Wiro", "AXRadioButton")
connect("slow-87654321")
press("Yazıya Dök")
check(wait(30) { isWaiting() }, "yine sırada")

/// The name of the recording above the picture
func title() -> Element? {
    everything().first { element in
        let names = element.names + [element.text("AXPlaceholderValue"), element.text("AXHelp")]
        return element.role == "AXTextField" && names.contains("Proje adı")
    }
}
check(title() != nil, "ad alanı bulundu")
if let place = title()?.frame { click(CGPoint(x: place.midX, y: place.midY)) }
usleep(300_000)
press(key: kVK_ANSI_A, .maskCommand)
enter("Denenmiş ad")
usleep(300_000)
press(key: kVK_ANSI_Q, .maskCommand)
answer("Durdur ve Çık", "Vazgeç", "çıkarken yine soruluyor")
check(wait(40) { !isRunning(again) }, "Kadraj kapandı")
check(requests("slow").filter { $0 == "Task/InputOutputDelete" }.count == 2, "önce Wiro'daki iş durduruldu, sesi silindi")
check(json(file)["name"] as? String == "Denenmiş ad", "onaylanmamış ad da kaydedildi: \(json(file)["name"] ?? "yok")")

// MARK: - Connecting Claude

print("Claude'a bağlarken:")
let menuEntry = "Claude'a Bağla…", installed = "/Applications/Kadraj.app"
let loose = open(app, ["--open-library"])
press(menuEntry, "AXMenuItem")
check(wait(8) { find("Önce Kadraj'ı Uygulamalar klasörüne taşı") != nil }, "başka bir klasördeyse önce taşınması isteniyor")
shoot("claude-place")
press("Tamam")
check(wait(5) { find("Tamam", "AXButton") == nil }, "başka bir şey sorulmuyor")
end(loose)

check(FileManager.default.fileExists(atPath: installed), "Uygulamalar klasöründe de bir Kadraj var")
let placed = open(installed, ["--open-library"])
let command = "claude mcp add --scope user kadraj \"\(installed)/Contents/MacOS/Kadraj\" mcp"
NSPasteboard.general.clearContents()
press(menuEntry, "AXMenuItem")
check(wait(8) { button("Claude Code", beside: "Claude Uygulaması") != nil }, "hangi Claude olduğu soruluyor")
shoot("claude-choice")
press(key: kVK_Escape)
check(wait(5) { button("Claude Code", beside: "Claude Uygulaması") == nil }, "Esc vazgeçiyor")
check(NSPasteboard.general.string(forType: .string) == nil, "vazgeçince bir şey kopyalanmıyor")

press(menuEntry, "AXMenuItem")
answer("Claude Code", "Vazgeç", "yeniden soruluyor")
check(wait(8) { NSPasteboard.general.string(forType: .string) == command },
      "komut kopyalandı: \(NSPasteboard.general.string(forType: .string) ?? "yok")")
shoot("claude-code")
press("Tamam")

// No Claude on this Mac: nothing else may open the extension.
let pack = FileManager.default.temporaryDirectory.appendingPathComponent("Kadraj/Kadraj.mcpb")
press(menuEntry, "AXMenuItem")
answer("Claude Uygulaması", "Vazgeç", "bir daha soruluyor")
check(wait(15) { button("Klasörü Aç", beside: "Vazgeç") != nil }, "Claude yoksa uzantıyı elle bırakmak öneriliyor")
check(FileManager.default.fileExists(atPath: pack.path), "uzantı hazır: \(pack.path)")
shoot("claude-app")
button("Klasörü Aç", beside: "Vazgeç")?.press()
let finder = "com.apple.finder"
check(wait(15) { NSWorkspace.shared.frontmostApplication?.bundleIdentifier == finder }, "klasör Finder'da açılıyor")
usleep(1_500_000)
shoot("claude-folder")
check(isRunning(placed), "Kadraj açık kalıyor")

if failures > 0 {
    // Everything that can be read now, to see what the test should have looked for
    for element in everything() where !element.names.isEmpty {
        print("      \(element.role): \(element.names.joined(separator: " | ").prefix(120))")
    }
}
for program in [kadraj, again, loose, placed] where isRunning(program) { end(program) }
print(failures == 0 ? "Masaüstü sınaması: TÜMÜ GEÇTİ" : "Masaüstü sınaması: \(failures) HATA")
exit(failures == 0 ? 0 : 1)
