import SwiftUI
import AppKit
import Observation

/// What is said in the recording, sentence by sentence, under a head that scrolls with it. Words are chosen with the
/// mouse like in any text; what they do then is up to the model.
struct SpokenList<Head: View>: NSViewRepresentable {
    let viewModel: EditorViewModel
    let head: Head

    init(viewModel: EditorViewModel, @ViewBuilder head: () -> Head) {
        self.viewModel = viewModel
        self.head = head()
    }

    func makeNSView(context: Context) -> SpokenScrollView {
        SpokenScrollView(SpokenListView(viewModel))
    }

    func updateNSView(_ scroller: SpokenScrollView, context: Context) {
        scroller.list.setHead(AnyView(head))
    }

    static func dismantleNSView(_ scroller: SpokenScrollView, coordinator: ()) {
        scroller.list.leave()
    }
}

/// Scrolls the text and tells it how much room there is.
final class SpokenScrollView: NSScrollView {
    let list: SpokenListView

    init(_ list: SpokenListView) {
        self.list = list
        super.init(frame: .zero)
        drawsBackground = false
        automaticallyAdjustsContentInsets = false
        hasVerticalScroller = true
        // A scroller that comes and goes would change the width, and with it every line.
        autohidesScrollers = false
        documentView = list
        NotificationCenter.default.addObserver(list, selector: #selector(SpokenListView.wasScrolled(_:)),
                                               name: NSScrollView.didLiveScrollNotification, object: self)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not supported")
    }

    override func tile() {
        super.tile()
        list.fit(contentSize)
    }
}

/// The text and its head: the document of the scroll view. An hour has thousands of words, so the text is laid out once
/// for each width, and what happens to the words only changes their colours and what is drawn around them.
final class SpokenListView: NSView, NSMenuItemValidation {
    private enum Ink {
        case first, second, third, doomed

        /// `tertiaryLabelColor` cannot be read any more when the words are marked as well.
        static let faint = NSColor(name: nil) { appearance in
            let isDark = appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
            return NSColor(white: isDark ? 1 : 0, alpha: 0.47)
        }

        var color: NSColor {
            switch self {
            case .first: return .labelColor
            case .second: return .secondaryLabelColor
            case .third: return Ink.faint
            case .doomed: return .systemOrange
            }
        }
    }

    private struct Line {
        let glyphs: NSRange
        /// UTF-16
        let characters: NSRange
        let sentence: Int
        /// From the top of the text
        let baseline: CGFloat

        var top: CGFloat { baseline - 14.5 }
        var bottom: CGFloat { top + SpokenListView.lineHeight }
    }

    /// Everything in the model that can change what is seen here
    private struct Shown {
        var spoken: SpokenText?
        var texts: [String] = []
        var kept: [Bool] = []
        var doomed: [Bool] = []
        var clips: [ClipSegment] = []
        var marked: ItemRange?
        /// The playhead, OUTPUT seconds
        var time = 0.0
    }

    private static let margin: CGFloat = 14
    /// The times have a column of their own; what is right of its edge belongs to the words.
    private static let textLeft: CGFloat = 53
    private static let timeEdge: CGFloat = 47
    nonisolated private static let lineHeight: CGFloat = 21
    /// Between two sentences
    private static let gap: CGFloat = 9
    /// Seconds that the text stays where somebody has scrolled it to while the video plays.
    private static let rest = 4.0

    private static let font = NSFont.systemFont(ofSize: 13)
    private static let pauseFont = NSFont.systemFont(ofSize: 11)
    private static let timeFont = NSFont.monospacedDigitSystemFont(ofSize: 10.5, weight: .regular)
    /// "1:02:45" would not fit otherwise.
    private static let longTimeFont = NSFont.monospacedDigitSystemFont(ofSize: 9, weight: .regular)

    private let viewModel: EditorViewModel
    private let head = NSHostingView(rootView: AnyView(EmptyView()))
    private let voice = SpokenTextElement(frame: .zero)
    private let storage = NSTextStorage()
    private let manager = NSLayoutManager()
    private let container = NSTextContainer(size: NSSize(width: 100, height: CGFloat.greatestFiniteMagnitude))

    private var shown = Shown()
    private var map = TimeMap(clips: [])
    /// The item at the playhead
    private var current: Int?
    /// Where choosing has begun
    private var anchor = 0
    /// What was chosen there may have been more than one item. Whoever goes back beyond its beginning keeps all of it.
    private var anchorEnd = 0
    /// What `EditorViewModel.seeks` was when something was chosen here: nobody has moved the playhead elsewhere since.
    private var ownSeek = -1
    /// Where the mouse button went down, in the window
    private var pressedAt = NSPoint.zero

    /// Where each item begins and ends in the text, UTF-16
    private var starts: [Int] = []
    private var ends: [Int] = []
    private var inks: [Ink] = []
    /// The first item of each sentence, and at the end the number of items
    private var firsts: [Int] = []
    private var lines: [Line] = []
    /// The first line of each sentence, and at the end the number of lines
    private var firstLines: [Int] = []

    /// What can be seen at once
    private var room = NSSize.zero
    /// SwiftUI says how high the head is as soon as it knows the width. Until then: without any card in it.
    private var headHeight: CGFloat = 26
    private var isMeasured = false

    /// Counts how often the model was looked at: only the newest look is allowed to lead to another one.
    private var looks = 0
    /// When somebody has scrolled or chosen something, seconds since the Mac was started
    private var touched = 0.0
    /// The mouse is choosing words.
    private var isDragging = false
    private var dragged: NSEvent?
    private var puller: Timer?

    init(_ viewModel: EditorViewModel) {
        self.viewModel = viewModel
        super.init(frame: .zero)
        focusRingType = .none
        container.lineFragmentPadding = 0
        manager.addTextContainer(container)
        storage.addLayoutManager(manager)
        head.sizingOptions = []       // its place is given to it here
        addSubview(head)
        addSubview(voice)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not supported")
    }

    override var isFlipped: Bool { true }

    /// While words are corrected the field keeps the keys, also if somebody clicks on these words again.
    override var acceptsFirstResponder: Bool { viewModel.speech.correction == nil }

    // MARK: - Looking at the model

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        looks += 1
        if window != nil { watch() }
    }

    /// The view is taken away; the next one goes on where this one was.
    func leave() {
        stopDragging()
        if isMeasured { viewModel.speech.place = Transcription.Place(offset: scrolled, item: current) }
    }

    /// Shows what the model has now, and again as soon as something of it has changed.
    private func watch() {
        looks += 1
        let mine = looks
        let found = withObservationTracking { look() } onChange: { [weak self] in
            // Called right before the change is applied; look again on the next main-actor turn.
            Task { @MainActor [weak self] in
                guard let self, self.looks == mine else { return }
                self.watch()
            }
        }
        show(found)
    }

    private func look() -> Shown {
        let speech = viewModel.speech
        return Shown(spoken: speech.spoken, texts: speech.texts, kept: speech.kept,
                     doomed: speech.cleaning.doomed(in: viewModel), clips: viewModel.project.clips,
                     marked: viewModel.marked, time: viewModel.currentTime)
    }

    /// The mouse must not choose from something that is not true any more.
    private func refresh() { show(look()) }

    /// Called for every picture while the video plays: what has not changed costs nothing.
    private func show(_ now: Shown) {
        let before = shown
        let isOther = now.spoken !== before.spoken, isOtherCut = now.clips != before.clips
        let isSpelledAnew = isOther || now.texts != before.texts
        let hasOtherInks = now.kept != before.kept || now.doomed != before.doomed
        shown = now
        if isOtherCut { map = TimeMap(clips: now.clips) }
        if isSpelledAnew {
            typeset()
            layOut()
            arrange()
            if isOther, before.spoken != nil { scroll(toHeight: 0) }
        } else if hasOtherInks {
            paint(storage)
        }
        if let marked = now.marked, !marked.has(anchor) {
            anchor = marked.first
            anchorEnd = marked.first
        }
        let last = current
        current = itemAtPlayhead()
        if isSpelledAnew || isOtherCut || hasOtherInks {
            needsDisplay = true
        } else {
            if current != last {
                if let last { redraw(last...last) }
                if let current { redraw(current...current) }
            }
            if now.marked != before.marked {
                if let range = before.marked { redraw(range.first...range.last) }
                if let range = now.marked { redraw(range.first...range.last) }
            }
        }
        // Whoever cuts something stays where they are.
        if let current, current != last, !isSpelledAnew, !isOtherCut { follow(current) }
        if now.kept != before.kept, !isOther, let marked = now.marked, marked == before.marked { announce(marked) }
    }

    /// A word that has just been chosen is the one at the playhead, however the sums were rounded on the way there.
    private func itemAtPlayhead() -> Int? {
        guard let spoken = shown.spoken, map.outputDuration > 0 else { return nil }
        let time = min(shown.time, map.outputDuration - 0.001)
        return spoken.item(at: map.sourceTime(atOutput: time) + 0.0005)
    }

    // MARK: - The text

    /// One paragraph for each sentence
    private func typeset() {
        starts = []
        ends = []
        inks = []
        firsts = []
        guard let spoken = shown.spoken else {
            storage.setAttributedString(NSAttributedString())
            return
        }
        let sentences = max(1, spoken.transcript.sentences.count)
        firsts = (0..<sentences).map { spoken.firstItem(of: $0) }
        firsts.append(spoken.items.count)
        var all = "", length = 0
        func add(_ piece: String) {
            all += piece
            length += piece.utf16.count
        }
        for (first, behind) in zip(firsts, firsts.dropFirst()) {
            if first > 0 { add("\n") }
            for item in first..<behind {
                if item > first, hasSpace(before: item, spoken) { add(" ") }
                starts.append(length)
                add(reading(of: item, spoken))
                ends.append(length)
            }
        }
        inks = [Ink](repeating: .first, count: starts.count)

        let style = NSMutableParagraphStyle()
        style.minimumLineHeight = Self.lineHeight
        style.maximumLineHeight = Self.lineHeight
        style.paragraphSpacing = Self.gap
        style.baseWritingDirection = Letters.isFromRight(spoken.transcript.language) ? .rightToLeft : .leftToRight
        let attributes: [NSAttributedString.Key: Any] = [.font: Self.font, .foregroundColor: Ink.first.color,
                                                         .paragraphStyle: style]
        let text = NSMutableAttributedString(string: all, attributes: attributes)
        for (item, each) in spoken.items.enumerated() where each.isPause {
            text.addAttribute(.font, value: Self.pauseFont, range: characters(of: item...item))
        }
        paint(text)
        storage.setAttributedString(text)
    }

    private func reading(of item: Int, _ spoken: SpokenText) -> String {
        guard let word = spoken.items[item].word else {
            // In one piece, also where the line ends.
            let length = SpeechFormat.length(spoken.items[item].length)
            return "\u{202F}" + length.replacingOccurrences(of: " ", with: "\u{A0}") + "\u{202F}"
        }
        let text = shown.texts[word]
        // What no subtitle shows any more must still be there to be chosen.
        return text.isEmpty ? "(" + spoken.words[word].text + ")" : text
    }

    private func hasSpace(before item: Int, _ spoken: SpokenText) -> Bool {
        guard let left = spoken.items[item - 1].word, let right = spoken.items[item].word else { return true }
        return Letters.hasSpace(between: spoken.words[left].text, and: spoken.words[right].text)
    }

    private func characters(of items: ClosedRange<Int>) -> NSRange {
        NSRange(location: starts[items.lowerBound], length: ends[items.upperBound] - starts[items.lowerBound])
    }

    /// Only words that have got another colour are touched: their sentences are laid out anew.
    private func paint(_ text: NSMutableAttributedString) {
        var item = 0
        while item < inks.count {
            let ink = self.ink(of: item), first = item
            while item < inks.count, inks[item] != ink, self.ink(of: item) == ink {
                inks[item] = ink
                item += 1
            }
            if item > first {
                text.addAttribute(.foregroundColor, value: ink.color, range: characters(of: first...(item - 1)))
            } else {
                item += 1
            }
        }
    }

    private func ink(of item: Int) -> Ink {
        guard shown.kept[item] else { return .third }
        if shown.doomed[item] { return .doomed }
        guard let word = shown.spoken?.items[item].word else { return .second }
        return shown.texts[word].isEmpty ? .second : .first
    }

    private func layOut() {
        lines = []
        firstLines = []
        let width = room.width - Self.textLeft - Self.margin
        guard width > 0, storage.length > 0 else { return }
        container.size = NSSize(width: width, height: CGFloat.greatestFiniteMagnitude)
        manager.ensureLayout(for: container)
        var glyph = 0
        while glyph < manager.numberOfGlyphs {
            var glyphs = NSRange(location: glyph, length: 1)
            let place = manager.lineFragmentRect(forGlyphAt: glyph, effectiveRange: &glyphs)
            let characters = manager.characterRange(forGlyphRange: glyphs, actualGlyphRange: nil)
            let next = firstLines.count
            if next < firsts.count - 1, starts[firsts[next]] <= characters.location { firstLines.append(lines.count) }
            lines.append(Line(glyphs: glyphs, characters: characters, sentence: max(0, firstLines.count - 1),
                              baseline: place.minY + manager.location(forGlyphAt: glyphs.location).y))
            glyph = max(NSMaxRange(glyphs), glyph + 1)
        }
        firstLines.append(lines.count)
    }

    // MARK: - Its place

    /// The scroll view has another size.
    func fit(_ size: NSSize) {
        guard size != room else { return }
        let isOtherWidth = size.width != room.width
        room = size
        if isOtherWidth { layOut() }
        arrange()
    }

    /// What lies above the first sentence and scrolls with the text
    func setHead(_ content: AnyView) {
        let measured = content
            .frame(maxWidth: .infinity, alignment: .topLeading)
            .fixedSize(horizontal: false, vertical: true)
            .onGeometryChange(for: CGSize.self) { $0.size } action: { [weak self] size in
                self?.headDidChange(to: size)
            }
        head.rootView = AnyView(
            measured
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
                .ignoresSafeArea())
    }

    private func headDidChange(to size: CGSize) {
        // What it needs for another width than it has means nothing: it will be measured again.
        guard room.width > 0, abs(size.width - room.width) < 1 else { return }
        let isFirst = !isMeasured, before = headHeight, offset = scrolled
        isMeasured = true
        headHeight = size.height
        arrange()
        if isFirst {
            let last = viewModel.speech.place
            scroll(toHeight: last.offset)
            // The playhead was moved while another tab was open.
            if let item = last.item, let current, current != item { reveal(current) }
        } else if offset >= before {
            // Cards come and go up there. Whoever reads further down shall not notice.
            scroll(toHeight: offset + headHeight - before)
        }
    }

    private func arrange() {
        guard room.width > 0 else { return }
        let textHeight = lines.last?.bottom ?? 0
        head.frame = NSRect(x: 0, y: 0, width: room.width, height: isMeasured ? headHeight : max(room.height, 100))
        voice.frame = NSRect(x: Self.textLeft, y: headHeight,
                             width: max(0, room.width - Self.textLeft - Self.margin), height: textHeight)
        setFrameSize(NSSize(width: room.width, height: max(room.height, headHeight + textHeight + Self.margin)))
        window?.invalidateCursorRects(for: self)
        needsDisplay = true
    }

    /// How far the text is scrolled
    private var scrolled: CGFloat { enclosingScrollView?.documentVisibleRect.minY ?? 0 }

    private func scroll(toHeight height: CGFloat) {
        scroll(NSPoint(x: 0, y: min(max(height, 0), max(0, frame.height - room.height))))
    }

    // MARK: - The playhead

    private static var now: TimeInterval { ProcessInfo.processInfo.systemUptime }

    @objc func wasScrolled(_ notification: Notification) { touched = Self.now }

    /// Whoever reads somewhere else is left alone for a while.
    private func follow(_ item: Int) {
        guard !isDragging, Self.now - touched >= Self.rest else { return }
        reveal(item)
    }

    func bringIntoView(_ item: Int) {
        refresh()
        reveal(item)
    }

    /// Scrolls only if the sentence cannot be seen, and then to where the next ones can be seen too.
    private func reveal(_ item: Int) {
        guard let spoken = shown.spoken, starts.indices.contains(item), !lines.isEmpty else { return }
        let sentence = spoken.sentence(at: item)
        let top = headHeight + lines[firstLines[sentence]].top
        let bottom = headHeight + lines[firstLines[sentence + 1] - 1].bottom
        if top >= scrolled, bottom <= scrolled + room.height { return }
        scroll(toHeight: top - room.height * 0.3)
    }

    // MARK: - Drawing

    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        guard shown.spoken != nil else { return }
        let top = dirtyRect.minY - headHeight, bottom = dirtyRect.maxY - headHeight
        for (i, line) in lines.enumerated() where line.bottom > top && line.top < bottom {
            drawGrounds(on: line)
            manager.drawGlyphs(forGlyphRange: line.glyphs, at: NSPoint(x: Self.textLeft, y: headHeight))
            strikeHoles(on: line)
            if firstLines[line.sentence] == i { drawTime(of: line) }
        }
    }

    /// Draws only those lines anew that have something of these items.
    private func redraw(_ items: ClosedRange<Int>) {
        let part = characters(of: items)
        let shared = lines.filter { NSIntersectionRange($0.characters, part).length > 0 }
        guard let first = shared.first, let last = shared.last else { return }
        setNeedsDisplay(NSRect(x: 0, y: headHeight + first.top, width: frame.width, height: last.bottom - first.top))
    }

    private func drawGrounds(on line: Line) {
        let all = items(on: line)
        if let marked = shown.marked, marked.first <= all.upperBound, marked.last >= all.lowerBound {
            let range = max(marked.first, all.lowerBound)...min(marked.last, all.upperBound)
            fill(range, on: line, NSColor.controlAccentColor.withAlphaComponent(0.45))
        }
        for item in all where shown.marked?.has(item) != true {
            if item == current {
                fill(item...item, on: line, NSColor.labelColor.withAlphaComponent(0.19))
            } else if shown.spoken?.items[item].isPause == true {
                fill(item...item, on: line, NSColor.labelColor.withAlphaComponent(0.07))
            }
        }
    }

    private func fill(_ items: ClosedRange<Int>, on line: Line, _ color: NSColor) {
        color.setFill()
        for place in places(of: items, on: line) {
            let ground = NSRect(x: Self.textLeft + place.minX, y: headHeight + line.baseline - 13,
                                width: place.width, height: 18)
            NSBezierPath(roundedRect: ground, xRadius: 3, yRadius: 3).fill()
        }
    }

    /// One line through everything that goes together, also through the spaces between
    private func strikeHoles(on line: Line) {
        let all = items(on: line)
        let height = headHeight + line.baseline - Self.font.xHeight / 2
        Ink.faint.setFill()
        var item = all.lowerBound
        while item <= all.upperBound {
            let first = item
            while item <= all.upperBound, !shown.kept[item] { item += 1 }
            if item == first {
                item += 1
                continue
            }
            for place in places(of: first...(item - 1), on: line) {
                let stroke = NSRect(x: Self.textLeft + place.minX, y: height.rounded(), width: place.width, height: 1)
                NSBezierPath(rect: stroke).fill()
            }
        }
    }

    /// When the first word of the sentence that the video has is said there; nothing if it has none.
    private func drawTime(of line: Line) {
        guard let spoken = shown.spoken else { return }
        let items = firsts[line.sentence]..<firsts[line.sentence + 1]
        guard let first = items.first(where: { shown.kept[$0] && !spoken.items[$0].isPause }),
              let word = spoken.items[first].word else { return }
        let time = SpeechFormat.clock(map.nearestOutputTime(atSource: spoken.words[word].start))
        let font = time.count > 5 ? Self.longTimeFont : Self.timeFont
        let attributes: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: Ink.second.color]
        let place = NSPoint(x: Self.margin, y: headHeight + line.baseline - font.ascender)
        (time as NSString).draw(at: place, withAttributes: attributes)
    }

    // MARK: - Where the items are

    /// The item that a character (UTF-16) belongs to. The space behind an item belongs to it too.
    private func itemHolding(_ character: Int) -> Int {
        var low = 0, high = starts.count
        while low < high {
            let middle = (low + high) / 2
            if starts[middle] <= character { low = middle + 1 } else { high = middle }
        }
        return max(0, low - 1)
    }

    private func items(on line: Line) -> ClosedRange<Int> {
        let last = max(line.characters.location, NSMaxRange(line.characters) - 1)
        return itemHolding(line.characters.location)...itemHolding(last)
    }

    /// The part of some items that is on this line, from the top left of the text. More than one only where the
    /// writing changes its direction.
    private func places(of items: ClosedRange<Int>, on line: Line) -> [NSRect] {
        let part = NSIntersectionRange(characters(of: items), line.characters)
        guard part.length > 0 else { return [] }
        let glyphs = manager.glyphRange(forCharacterRange: part, actualCharacterRange: nil)
        let nothing = NSRange(location: NSNotFound, length: 0)
        var places: [NSRect] = []
        manager.enumerateEnclosingRects(forGlyphRange: glyphs, withinSelectedGlyphRange: nothing,
                                        in: container) { place, _ in
            places.append(place)
        }
        return places
    }

    /// nil: there is no text at this height. The gap below a sentence belongs to it.
    private func lineAt(_ height: CGFloat) -> Line? {
        let y = height - headHeight
        guard let last = lines.last, y >= 0, y < last.bottom + Self.gap else { return nil }
        return lines.last { $0.top <= y } ?? lines.first
    }

    /// The nearest item of a line
    private func item(on line: Line, at x: CGFloat) -> Int {
        let place = NSPoint(x: x - Self.textLeft, y: line.baseline - 4)
        let glyph = manager.glyphIndex(for: place, in: container)
        let inside = min(max(glyph, line.glyphs.location), NSMaxRange(line.glyphs) - 1)
        return itemHolding(manager.characterIndexForGlyph(at: inside))
    }

    /// The middle of an item, or of its first part if the rest is in the next line
    func point(of item: Int) -> NSPoint? {
        refresh()
        guard starts.indices.contains(item) else { return nil }
        let start = starts[item]
        guard let line = lines.last(where: { $0.characters.location <= start }),
              let place = places(of: item...item, on: line).first else { return nil }
        return NSPoint(x: Self.textLeft + place.midX, y: headHeight + line.baseline - 4)
    }

    // MARK: - Choosing words

    /// Marks something and shows it in the video.
    private func choose(_ range: ItemRange) {
        guard let spoken = shown.spoken else { return }
        anchor = range.first
        anchorEnd = range.last
        touched = Self.now        // it can be seen: the text must not move under the mouse
        viewModel.marked = range
        viewModel.seek(toOutput: map.nearestOutputTime(atSource: spoken.items[range.first].from))
        ownSeek = viewModel.seeks
    }

    /// An item, or everything around it that went with it: one click, and it can be put back as a whole.
    private func whole(_ item: Int) -> ItemRange {
        var first = item, last = item
        if !shown.kept[item] {
            while first > 0, !shown.kept[first - 1] { first -= 1 }
            while last + 1 < shown.kept.count, !shown.kept[last + 1] { last += 1 }
        }
        return ItemRange(first, last)
    }

    /// From what was chosen first up to this item
    private func range(to item: Int) -> ItemRange { ItemRange(item < anchor ? anchorEnd : anchor, item) }

    /// Like in any text: the arrows go to the next word or sentence, and with Shift everything up to there is marked.
    /// False if this is another key, or one for the video.
    func go(_ key: UInt16, extending: Bool) -> Bool {
        let isBack = key == 123 || key == 126, isUpright = key == 125 || key == 126     // left, up; down, up
        guard isBack || key == 124 || key == 125 else { return false }
        refresh()
        guard let spoken = shown.spoken, !spoken.items.isEmpty else { return false }
        // Left and right also go through the video, picture by picture. They do that while it plays and once the playhead
        // was sent somewhere else: the word that was chosen before would bring it back.
        let isElsewhere = viewModel.isPlaying || viewModel.seeks != ownSeek
        if !isUpright, viewModel.marked == nil || !extending && isElsewhere { return false }
        var to = max(0, current ?? 0)
        if let now = viewModel.marked {
            let from = extending ? (now.first == anchor ? now.last : now.first) : (isBack ? now.first : now.last)
            let step = isBack ? -1 : 1, last = spoken.items.count - 1
            if !isUpright {
                to = from + step
            } else {
                let sentence = spoken.sentence(at: from) + step
                to = sentence < spoken.transcript.sentences.count ? spoken.firstItem(of: sentence) : last
            }
            to = min(max(to, 0), last)
        }
        if extending, viewModel.marked != nil {
            anchorEnd = anchor
            touched = Self.now
            viewModel.marked = ItemRange(anchor, to)
            announce(ItemRange(to, to))
        } else {
            choose(whole(to))
            announce(whole(to))
        }
        reveal(to)
        return true
    }

    /// The button goes down at a point of this view. True if the mouse chooses words from here on.
    /// - extending: up to there from where choosing has begun
    @discardableResult
    func press(at point: NSPoint, extending: Bool) -> Bool {
        refresh()
        guard let line = lineAt(point.y) else {
            viewModel.marked = nil
            return false
        }
        if point.x < Self.timeEdge {
            choose(ItemRange(firsts[line.sentence], firsts[line.sentence + 1] - 1))
            return false
        }
        let pressed = item(on: line, at: point.x)
        if extending, viewModel.marked != nil {
            viewModel.marked = range(to: pressed)
            ownSeek = viewModel.seeks
        } else {
            choose(whole(pressed))
        }
        return true
    }

    /// The mouse is there now, with its button down.
    func extend(to point: NSPoint) {
        refresh()
        guard let marked = viewModel.marked, let last = lines.last else { return }
        let reached: Int
        if point.y < headHeight {
            reached = 0
        } else if let line = lineAt(point.y) {
            reached = item(on: line, at: point.x)
        } else {
            reached = items(on: last).upperBound
        }
        // A hand that trembles on a hole has not chosen a part of it.
        if marked.first == anchor, marked.last > anchor, marked.has(reached), whole(anchor) == marked { return }
        viewModel.marked = range(to: reached)
    }

    // MARK: - Mouse and keys

    override func mouseDown(with event: NSEvent) {
        if event.modifierFlags.contains(.control) {
            if let choice = menu(for: event) { NSMenu.popUpContextMenu(choice, with: event, for: self) }
            return
        }
        let point = convert(event.locationInWindow, from: nil)
        pressedAt = event.locationInWindow
        if event.clickCount == 1 || point.x < Self.timeEdge {
            if press(at: point, extending: event.modifierFlags.contains(.shift)) { startDragging() }
        } else {
            stopDragging()
            viewModel.beginCorrecting()
        }
        // Other words were corrected until now, and their field still has the keys.
        if acceptsFirstResponder { window?.makeFirstResponder(self) }
    }

    override func mouseDragged(with event: NSEvent) {
        guard isDragging else { return }
        // A hand that trembles has not chosen more. The words may have moved under it: the click has ended the correction
        // of others.
        let way = hypot(event.locationInWindow.x - pressedAt.x, event.locationInWindow.y - pressedAt.y)
        guard dragged != nil || way >= 3 else { return }
        dragged = event
        pull()
    }

    override func mouseUp(with event: NSEvent) { stopDragging() }

    private func startDragging() {
        stopDragging()
        isDragging = true
        // The mouse says nothing while it rests above or below the text.
        let timer = Timer(timeInterval: 0.03, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.keepPulling() }
        }
        RunLoop.main.add(timer, forMode: .common)
        puller = timer
    }

    private func stopDragging() {
        isDragging = false
        dragged = nil
        puller?.invalidate()
        puller = nil
    }

    private func keepPulling() {
        guard NSEvent.pressedMouseButtons & 1 != 0 else {
            stopDragging()
            return
        }
        guard let dragged, !visibleRect.contains(convert(dragged.locationInWindow, from: nil)) else { return }
        pull()
    }

    /// Outside of what can be seen the text comes to the mouse.
    private func pull() {
        guard let dragged else { return }
        _ = autoscroll(with: dragged)
        extend(to: convert(dragged.locationInWindow, from: nil))
    }

    override func resetCursorRects() {
        let text = NSRect(x: 0, y: headHeight, width: frame.width, height: lines.last?.bottom ?? 0)
        let seen = text.intersection(visibleRect)
        guard !seen.isEmpty else { return }
        addCursorRect(NSRect(x: 0, y: seen.minY, width: Self.timeEdge, height: seen.height), cursor: .pointingHand)
        addCursorRect(NSRect(x: Self.timeEdge, y: seen.minY, width: max(0, seen.maxX - Self.timeEdge),
                             height: seen.height), cursor: .iBeam)
    }

    /// The editor has taken its own keys before they come here.
    override func keyDown(with event: NSEvent) {
        let page = max(0, room.height - 2 * Self.lineHeight)
        switch event.keyCode {
        case 116: scroll(toHeight: scrolled - page)     // Page Up
        case 121: scroll(toHeight: scrolled + page)     // Page Down
        default:
            super.keyDown(with: event)
            return
        }
        touched = Self.now
    }

    // MARK: - Menu

    override func menu(for event: NSEvent) -> NSMenu? {
        refresh()
        let point = convert(event.locationInWindow, from: nil)
        if let line = lineAt(point.y), point.x >= Self.timeEdge {
            let pressed = item(on: line, at: point.x)
            if viewModel.marked?.has(pressed) != true { choose(whole(pressed)) }
        }
        // The field has a menu of its own.
        guard shown.spoken != nil, viewModel.speech.correction == nil else { return nil }
        let menu = NSMenu()
        if viewModel.marked != nil {
            let isCut = viewModel.isMarkedCut
            let cut = add(isCut ? String(localized: "Geri Getir") : String(localized: "Kes"),
                          isCut ? "arrow.uturn.backward" : "scissors", #selector(cutMarked(_:)), to: menu)
            cut.keyEquivalent = "\u{8}"
            cut.keyEquivalentModifierMask = []
            if viewModel.canCorrectMarked {
                add(String(localized: "Düzelt"), "pencil", #selector(correctMarked(_:)), to: menu)
            }
            if viewModel.markedWords != nil {
                add(String(localized: "Kopyala"), "doc.on.doc", #selector(copy(_:)), to: menu).keyEquivalent = "c"
            }
            menu.addItem(.separator())
        }
        add(String(localized: "Tüm Metni Kopyala"), "doc.on.doc", #selector(copyAll(_:)), to: menu)
        return menu
    }

    @discardableResult
    private func add(_ title: String, _ symbol: String, _ action: Selector, to menu: NSMenu) -> NSMenuItem {
        let item = NSMenuItem(title: title, action: action, keyEquivalent: "")
        item.target = self
        item.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)
        menu.addItem(item)
        return item
    }

    @objc private func cutMarked(_ sender: Any?) { viewModel.cutMarked() }

    @objc private func correctMarked(_ sender: Any?) { viewModel.beginCorrecting() }

    @objc private func copyAll(_ sender: Any?) { SpokenCopy.copyAll(viewModel) }

    /// Also for the menu "Düzen"
    @objc func copy(_ sender: Any?) { SpokenCopy.copyMarked(viewModel) }

    override func selectAll(_ sender: Any?) {
        guard let spoken = viewModel.speech.spoken, !spoken.items.isEmpty else { return }
        anchor = 0
        anchorEnd = 0
        viewModel.marked = ItemRange(0, spoken.items.count - 1)
        ownSeek = viewModel.seeks
    }

    func validateMenuItem(_ menuItem: NSMenuItem) -> Bool {
        menuItem.action != #selector(copy(_:)) || viewModel.markedWords != nil
    }

    // MARK: - For those who cannot see it

    fileprivate var visibleText: String {
        let top = visibleRect.minY - headHeight, bottom = visibleRect.maxY - headHeight
        let seen = lines.filter { $0.baseline > top && $0.baseline < bottom }
        guard let spoken = shown.spoken, let first = seen.first, let last = seen.last else { return "" }
        let text = (storage.string as NSString).substring(with: NSUnionRange(first.characters, last.characters))
        let cut = (items(on: first).lowerBound...items(on: last).upperBound)
            .filter { !shown.kept[$0] && !spoken.items[$0].isPause }
            .map { reading(of: $0, spoken) }
        guard !cut.isEmpty else { return text }
        let words = cut.joined(separator: " ")
        return text + "\n" + String(localized: "Kesildi: \(words)")
    }

    fileprivate var markedText: String {
        guard let marked = shown.marked else { return "" }
        return said(marked)
    }

    private func said(_ range: ItemRange) -> String {
        guard let spoken = shown.spoken else { return "" }
        let words = (range.first...range.last).map { reading(of: $0, spoken) }.joined(separator: " ")
        let isCut = !shown.kept[range.first...range.last].contains(true)
        return isCut ? String(localized: "Kesildi: \(words)") : words
    }

    /// VoiceOver does not see what the keys have chosen, or that it was cut out.
    private func announce(_ range: ItemRange) {
        guard NSWorkspace.shared.isVoiceOverEnabled, let window, window.firstResponder === self else { return }
        let importance = NSAccessibilityPriorityLevel.high.rawValue
        NSAccessibility.post(element: window, notification: .announcementRequested,
                             userInfo: [.announcement: said(range), .priority: importance])
    }
}

/// The words are only drawn. This says them to VoiceOver.
private final class SpokenTextElement: NSView {
    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    override func isAccessibilityElement() -> Bool { true }

    override func accessibilityRole() -> NSAccessibility.Role? { .textArea }

    override func accessibilityLabel() -> String? { String(localized: "Konuşma metni") }

    override func accessibilityValue() -> Any? { list?.visibleText }

    override func accessibilitySelectedText() -> String? { list?.markedText }

    override func isAccessibilityFocused() -> Bool { window?.firstResponder === superview }

    /// Whoever goes to the text with VoiceOver has the keys of the text.
    override func setAccessibilityFocused(_ accessibilityFocused: Bool) {
        guard accessibilityFocused, let list, list.acceptsFirstResponder else { return }
        window?.makeFirstResponder(list)
    }

    private var list: SpokenListView? { superview as? SpokenListView }
}
