import CryptoKit
import Foundation
import Practice
import ScoreCore
import Verovio

/// A built-in score laid out by Verovio, with everything Practice and Playback need.
struct LoadedScore: Sendable {
    let id: String
    let title: String
    var pages: [ScorePage]
    /// Pages in the layout; `pages` may hold only the first of them while the rest are engraved.
    var pageCount = 0
    /// Which prepared source of `ScoreEngine` these pages are laid out from.
    var generation = 0
    let timemap: [TimemapEntry]
    let mei: MEIIndex
    let pitches: [String: UInt8]
    var layoutWidth: Int
    /// R8 performance order (repeats, jumps, graces, ornaments, tempo map) read from the MusicXML.
    /// Compressed scores have none and keep R1's written order.
    var performance: PerformanceScore? = nil
    /// Finger numbers (A25): the score's notes as fingering reads them, Verovio's MEI to engrave them into,
    /// and what the pages show. `nil` for a compressed score, or when loaded without finger numbers.
    var fingering: ScoreFingering? = nil
    var baseMEI: String? = nil
    var fingerDisplay: FingerDisplay? = nil

    func events(for hands: HandSelection) -> [ExpectedEvent] {
        guard let performance else {
            return ExpectedEventBuilder.build(timemap: timemap, mei: mei, pitches: pitches, hands: hands)
        }
        return PerformanceNoteIDs.resolve(
            performance.events(hands), score: performance, timemap: timemap, mei: mei, pitches: pitches)
    }

    var measureRange: ClosedRange<Int> {
        let numbers = mei.measureNumberByID.values
        return (numbers.min() ?? 1)...(numbers.max() ?? 1)
    }

    /// The MEI ids of every measure whose written number is in `numbers`.
    func measureIDs(numbered numbers: Set<Int>) -> Set<String> {
        guard !numbers.isEmpty else { return [] }
        return Set(mei.measureNumberByID.filter { numbers.contains($0.value) }.keys)
    }
}

enum ScoreLoadError: LocalizedError {
    case resourcesMissing
    case loadFailed(String)
    case noNotes
    case unsupported(String)

    var errorDescription: String? {
        switch self {
        case .resourcesMissing: "Verovio resources are missing from the app bundle."
        case .loadFailed(let log): "Verovio could not read the score. \(log)"
        case .noNotes: "The score has no notes to play."
        case .unsupported(let message): "This score's repeats can't be followed: \(message)."
        }
    }
}

/// Owns the Verovio toolkit. Verovio is not thread-safe, so all calls go through this actor.
actor ScoreEngine {
    static let shared = ScoreEngine()

    private var toolkit: UnsafeMutableRawPointer?

    /// What Verovio read for a score, kept in memory so a new layout of it (zoom, rotation, the practice screen
    /// after the piece's preview) does not read the file, parse it or index it again.
    private struct Prepared {
        enum Source {
            case text(String)
            case zip(Data)

            var digest: SHA256.Digest {
                switch self {
                // The string's own UTF-8 bytes, without copying a score's megabytes first.
                case .text(var text): text.withUTF8 { SHA256.hash(data: UnsafeRawBufferPointer($0)) }
                case .zip(let data): SHA256.hash(data: data)
                }
            }
        }

        let data: Data
        let fingers: FingerDisplay?
        /// The score without its pages.
        var score: LoadedScore
        var source: Source
        /// Bumped whenever `source` changes, so a stale `resident` never matches it.
        var generation: Int
        /// `source`'s digest when it was kept. Verovio reads a damaged source without complaint (an empty page),
        /// so the source is read again only if it still has this digest.
        let sealed: SHA256.Digest

        init(data: Data, fingers: FingerDisplay?, score: LoadedScore, source: Source, generation: Int) {
            self.data = data
            self.fingers = fingers
            self.score = score
            self.source = source
            self.generation = generation
            sealed = source.digest
        }

        var isIntact: Bool { source.digest == sealed }
    }

    /// The last score loaded. It is only an optimisation: anything that does not match it, or a source Verovio
    /// can no longer read, is a miss that loads the file again.
    private var prepared: Prepared?
    private var generations = 0
    /// The prepared source the toolkit holds now and the width it is laid out for, so a new width only needs
    /// `redoLayout` (no new read) and more pages of the same layout need nothing at all. `nil` once anything
    /// else is loaded into the toolkit.
    private var resident: (generation: Int, width: Int)?

    /// Page height in layout units for a layout `width` units wide: about one screen, so the first page is
    /// drawn without engraving the rest of a long score. UI tests pass `-scorePageHeight` to choose it.
    nonisolated static func pageHeight(forWidth width: Int) -> Int {
        let height = UserDefaults.standard.integer(forKey: "scorePageHeight")
        return height > 0 ? height : max(2000, width * 2)
    }

    /// Same options as fixtures/tools/export_verovio.py, so note ids match the shared fixtures.
    private static func layoutOptions(width: Int) -> String {
        """
        {"xmlIdSeed": 1, "pageWidth": \(width), "pageHeight": \(pageHeight(forWidth: width)),
         "adjustPageHeight": true, "header": "none", "footer": "none", "svgViewBox": true, "breaks": "auto"}
        """
    }

    private func handle() throws -> UnsafeMutableRawPointer {
        if let toolkit { return toolkit }
        guard let data = Bundle.main.url(forResource: "VerovioData", withExtension: nil) else {
            throw ScoreLoadError.resourcesMissing
        }
        enableLog(false)
        guard let created = vrvToolkit_constructorResourcePath(data.path) else {
            throw ScoreLoadError.resourcesMissing
        }
        toolkit = created
        return created
    }

    func version() throws -> String {
        String(cString: vrvToolkit_getVersion(try handle()))
    }

    /// Verovio's own pitch of each note of the score last loaded, looked up one note at a time (slow: a full
    /// search per id). Only for tests that check `LoadedScore.pitches` against it.
    func verovioPitches(of ids: some Sequence<String>) throws -> [String: Int] {
        let tk = try handle()
        var pitches: [String: Int] = [:]
        for id in ids {
            let json = String(cString: vrvToolkit_getMIDIValuesForElement(tk, id))
            if let object = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [String: Any],
                let pitch = (object["pitch"] as? NSNumber)?.intValue
            {
                pitches[id] = pitch
            }
        }
        return pitches
    }

    /// The id a repeat-expansion copy was cloned from: Verovio names the copies of `id` in the timemap
    /// `id-rend2`, `id-rend3`, … and they are not in its MEI export.
    static func expansionBase(of id: String) -> String? {
        guard let dash = id.range(of: "-rend", options: .backwards), !id[dash.upperBound...].isEmpty,
            id[dash.upperBound...].allSatisfy(\.isNumber)
        else { return nil }
        return String(id[..<dash.lowerBound])
    }

    /// - Parameter width: Verovio page width in layout units. Callers derive it from the view width
    ///   (see `ScoreZoom.layoutWidth`) so systems break to fit the screen.
    /// - Parameter fingers: finger numbers to engrave (A25); `nil` leaves them out, as Verovio reads the file.
    /// - Parameter pageLimit: how many pages to engrave now; the rest come from `pages(of:from:count:)`.
    ///   `nil` engraves them all.
    func load(_ file: ScoreFile, width: Int, fingers: FingerDisplay? = nil, pageLimit: Int? = nil) throws
        -> LoadedScore
    {
        var timer = PerfTimer()
        let data = try Data(contentsOf: file.url)
        let tk = try handle()
        timer.lap("readMs")
        if let cached = prepared, cached.data == data, cached.score.id == file.id, cached.fingers == fingers {
            if layOut(cached, width: width, toolkit: tk) {
                timer.lap("layoutMs")
                var score = cached.score
                score.layoutWidth = width
                score.pages = try renderPages(tk, limit: pageLimit)
                score.pageCount = Int(vrvToolkit_getPageCount(tk))
                score.generation = cached.generation
                timer.lap("renderMs")
                timer.report("relayout", pages: score.pages.count, of: score.pageCount)
                return score
            }
            prepared = nil
        }
        resident = nil
        vrvToolkit_resetOptions(tk)
        _ = vrvToolkit_setOptions(tk, Self.layoutOptions(width: width))
        let loaded: Bool
        var title = file.title
        var performance: PerformanceScore?
        var fingering: ScoreFingering?
        var input = ""
        switch file.format {
        case .musicXML:
            let text = try ScoreImport.decodeMusicXML(data)
            performance = try Self.performance(of: text)
            // Verovio keeps a part's first <staves>; R8 reads every part with its largest count.
            input = PerformanceScore.staffCountsUpFront(text)
            // Each note gets an id, so a finger number (and a tap on the note) maps to its note index.
            if fingers != nil, let read = ScoreFingering(musicXML: text), let withIDs = read.addingNoteIDs(to: input) {
                input = withIDs
                fingering = read
            }
            timer.lap("parseMs")
            loaded = vrvToolkit_loadData(tk, input)
            title = ScoreImport.title(ofMusicXML: text) ?? title
        case .compressed:
            loaded = data.withUnsafeBytes { buffer in
                vrvToolkit_loadZipDataBuffer(
                    tk, buffer.bindMemory(to: UInt8.self).baseAddress, Int32(buffer.count))
            }
        }
        guard loaded else {
            throw ScoreLoadError.loadFailed(String(cString: vrvToolkit_getLog(tk)))
        }
        timer.lap("layoutMs")
        let timemapJSON = String(
            cString: vrvToolkit_renderToTimemap(tk, #"{"includeMeasures": true, "includeRests": false}"#))
        let timemap = try TimemapEntry.decode(Data(timemapJSON.utf8))
        guard timemap.contains(where: { !($0.on ?? []).isEmpty }) else {
            throw ScoreLoadError.noNotes
        }
        let meiText = String(cString: vrvToolkit_getMEI(tk, "{}"))
        let mei = try MEIIndex(mei: Data(meiText.utf8))
        // From the MEI, not `getMIDIValuesForElement` per note: Verovio searches the whole document for each id,
        // which took ~18 s for the 3rd movement of the Moonlight Sonata (AppTests check the pitches are equal).
        let played = Set(timemap.flatMap { $0.on ?? [] })
        var midi = mei.pitchOfNote.filter { played.contains($0.key) }
        let missing = played.filter { midi[$0] == nil }
        for id in missing {
            if let base = Self.expansionBase(of: id), let pitch = mei.pitchOfNote[base] { midi[id] = pitch }
        }
        // Anything the MEI still lacks is looked up the slow way, so a score never loses a note's pitch.
        for (id, pitch) in try verovioPitches(of: missing.filter { midi[$0] == nil }) { midi[id] = pitch }
        let pitches = midi.filter { (0...127).contains($0.value) }.mapValues { UInt8($0) }
        timer.lap("indexMs")

        var score = LoadedScore(
            id: file.id,
            title: title,
            pages: [],
            timemap: timemap,
            mei: mei,
            pitches: pitches,
            layoutWidth: width,
            performance: performance
        )
        var source: Prepared.Source =
            switch file.format {
            case .musicXML: .text(input)
            case .compressed: .zip(data)
            }
        if let fingering, let fingers {
            score.fingering = fingering
            score.baseMEI = meiText
            score.fingerDisplay = fingers
            if fingers.show || meiText.contains("<fing") {
                if let engraved = engrave(score, fingers: fingers, toolkit: tk) {
                    source = .text(engraved)
                } else {
                    // Verovio could not read its own MEI back: show the score as it was read (same note ids).
                    guard vrvToolkit_loadData(tk, input) else {
                        throw ScoreLoadError.loadFailed(String(cString: vrvToolkit_getLog(tk)))
                    }
                    score.fingering = nil
                    score.baseMEI = nil
                    score.fingerDisplay = nil
                }
            }
        }
        generations += 1
        prepared = Prepared(data: data, fingers: fingers, score: score, source: source, generation: generations)
        resident = (generations, width)
        score.generation = generations
        score.pages = try renderPages(tk, limit: pageLimit)
        score.pageCount = Int(vrvToolkit_getPageCount(tk))
        timer.lap("renderMs")
        timer.report("load", pages: score.pages.count, of: score.pageCount)
        return score
    }

    /// Pages `start ..< start + count` of `score`'s layout (0-based), engraved after its first pages were shown.
    /// Throws if the score is no longer the one prepared (another score was loaded since), so the caller lays it
    /// out again.
    func pages(of score: LoadedScore, from start: Int, count: Int) throws -> [ScorePage] {
        let tk = try handle()
        guard let cached = prepared, cached.score.id == score.id, cached.generation == score.generation,
            layOut(cached, width: score.layoutWidth, toolkit: tk)
        else {
            throw ScoreLoadError.loadFailed("The score was replaced while its pages were drawn.")
        }
        let total = Int(vrvToolkit_getPageCount(tk))
        guard total == score.pageCount else {
            throw ScoreLoadError.loadFailed("The score's layout changed while its pages were drawn.")
        }
        var pages: [ScorePage] = []
        for page in max(0, start)..<min(total, start + count) {
            pages.append(try renderPage(tk, page))
        }
        return pages
    }

    /// Puts `cached` in the toolkit at `width`: nothing to do if it is already there, `redoLayout` if only the
    /// width changed, else a new read of its source. `false` if Verovio can no longer read the source.
    private func layOut(_ cached: Prepared, width: Int, toolkit tk: UnsafeMutableRawPointer) -> Bool {
        if let resident, resident.generation == cached.generation, resident.width == width { return true }
        vrvToolkit_resetOptions(tk)
        _ = vrvToolkit_setOptions(tk, Self.layoutOptions(width: width))
        if let resident, resident.generation == cached.generation {
            // Same note, measure and finger ids as a new read, and the same drawing.
            vrvToolkit_redoLayout(tk, "{}")
        } else {
            guard cached.isIntact else {
                resident = nil
                return false
            }
            let read =
                switch cached.source {
                case .text(let text): vrvToolkit_loadData(tk, text)
                case .zip(let data):
                    data.withUnsafeBytes { buffer in
                        vrvToolkit_loadZipDataBuffer(
                            tk, buffer.bindMemory(to: UInt8.self).baseAddress, Int32(buffer.count))
                    }
                }
            guard read, vrvToolkit_getPageCount(tk) > 0 else {
                resident = nil
                return false
            }
        }
        resident = (cached.generation, width)
        return true
    }

    /// Tests only: spoils the prepared source, as if it had been damaged, and takes it out of the toolkit.
    func damagePreparedSource() {
        prepared?.source = .text("<score-partwise><damaged")
        resident = nil
    }

    /// The pages of `score` with `fingers` engraved, and the generation the score has now (more pages of it
    /// come from `pages(of:from:count:)` only with it); `nil` if it has no finger numbers or Verovio fails, so
    /// the pages on screen stay as they are.
    func redraw(_ score: LoadedScore, fingers: FingerDisplay) -> (pages: [ScorePage], generation: Int)? {
        guard score.fingering != nil, score.baseMEI != nil, let tk = try? handle() else { return nil }
        resident = nil
        vrvToolkit_resetOptions(tk)
        _ = vrvToolkit_setOptions(tk, Self.layoutOptions(width: score.layoutWidth))
        guard let engraved = engrave(score, fingers: fingers, toolkit: tk), let pages = try? renderPages(tk) else {
            prepared = nil
            return nil
        }
        var generation = score.generation
        if let cached = prepared, cached.score.id == score.id {
            generations += 1
            generation = generations
            var updated = Prepared(
                data: cached.data, fingers: fingers, score: cached.score, source: .text(engraved),
                generation: generations)
            updated.score.fingerDisplay = fingers
            prepared = updated
            resident = (generations, score.layoutWidth)
        }
        return pages.isEmpty ? nil : (pages, generation)
    }

    /// Loads Verovio's MEI of `score` with `fingers` written in as `<fing>`; the MEI, or `nil` if Verovio
    /// cannot read it or draws no pages.
    private func engrave(_ score: LoadedScore, fingers: FingerDisplay, toolkit tk: UnsafeMutableRawPointer)
        -> String?
    {
        guard let fingering = score.fingering, let base = score.baseMEI else { return nil }
        let mei = FingeringMEI.decorated(base, fingers: fingering.shown(fingers), index: score.mei)
        guard vrvToolkit_loadData(tk, mei), vrvToolkit_getPageCount(tk) > 0 else { return nil }
        return mei
    }

    /// One note reading prompt (A36), engraved as one page fitted tightly around its clef and notes. Throws if
    /// Verovio can't read it or draws nothing, so the drill shows an error instead of a question it can't show.
    func renderDrill(_ mei: String) throws -> ScorePage {
        if UserDefaults.standard.bool(forKey: "uiTestDrillRenderFails") {
            throw ScoreLoadError.loadFailed("The test asked the drill's engraving to fail.")
        }
        let tk = try handle()
        // A later layout of the prepared score reads its source again.
        resident = nil
        vrvToolkit_resetOptions(tk)
        _ = vrvToolkit_setOptions(
            tk,
            """
            {"pageWidth": 2000, "pageHeight": 2000, "adjustPageWidth": true, "adjustPageHeight": true,
             "header": "none", "footer": "none", "svgViewBox": true, "breaks": "none",
             "pageMarginLeft": 20, "pageMarginRight": 20, "pageMarginTop": 20, "pageMarginBottom": 20}
            """)
        guard vrvToolkit_loadData(tk, mei) else {
            throw ScoreLoadError.loadFailed(String(cString: vrvToolkit_getLog(tk)))
        }
        guard let page = try renderPages(tk).first, !page.items.isEmpty, !page.noteBounds.isEmpty else {
            throw ScoreLoadError.loadFailed(String(cString: vrvToolkit_getLog(tk)))
        }
        return page
    }

    /// The first `limit` pages of the layout in the toolkit, or all of them.
    private func renderPages(_ tk: UnsafeMutableRawPointer, limit: Int? = nil) throws -> [ScorePage] {
        let count = Int(vrvToolkit_getPageCount(tk))
        return try (0..<min(count, limit ?? count)).map { try renderPage(tk, $0) }
    }

    /// Page `index` (0-based) of the layout in the toolkit.
    private func renderPage(_ tk: UnsafeMutableRawPointer, _ index: Int) throws -> ScorePage {
        try ScorePage(svg: Data(String(cString: vrvToolkit_renderToSVG(tk, Int32(index + 1), false)).utf8))
    }

    /// R8 reading of a MusicXML score; an ambiguous repeat structure is rejected (R8.8).
    nonisolated static func performance(of musicXML: String) throws -> PerformanceScore? {
        do {
            return try PerformanceScore.parse(musicXML)
        } catch {
            throw ScoreLoadError.unsupported(error.message)
        }
    }
}

/// Milliseconds spent in each part of a score load, for the benchmark (`PerfProbe`); nothing when it is off.
private struct PerfTimer {
    private var last = DispatchTime.now().uptimeNanoseconds
    private var parts: [String: Double] = [:]

    mutating func lap(_ part: String) {
        guard PerfProbe.enabled else { return }
        let now = DispatchTime.now().uptimeNanoseconds
        parts[part, default: 0] += Double(now - last) / 1_000_000
        last = now
    }

    func report(_ kind: String, pages: Int, of total: Int) {
        guard PerfProbe.enabled else { return }
        var parts = parts
        parts["pages"] = Double(pages)
        parts["pageCount"] = Double(total)
        PerfProbe.engine(kind, parts: parts)
    }
}

/// A score in the list: bundled with the app (the D12 catalog, fixtures/library/catalog.json, plus the C major
/// scale), from the private lingshf/scores checkout, or imported by the user into the app sandbox. Imported files never go into the repo, CI or the
/// IPA; their record comes from the details given on import (the `.meta.json` sidecar) and the file itself.
struct ScoreFile: Identifiable, Hashable, Sendable {
    let id: String
    let url: URL
    /// In the app's language (the catalog title), or the file's own title for an imported score.
    let title: String
    let format: ScoreFormat
    let isImported: Bool
    /// The credit line shown under the score and on the About screen (the catalog's attribution).
    var attribution: String? = nil
    /// The catalog record (or an import's): level, tags, both titles, key, metre and length.
    var piece: LibraryPiece? = nil

    /// The title in the other language, shown smaller (nil if it is the same).
    var otherTitle: String? { piece?.title.other(chinese: Self.chinese).nilIfEqual(to: title) }

    /// "C major · 4/4 · 0:32".
    var details: String {
        [piece?.key, piece?.metre, piece?.lengthText].compactMap { $0 }.joined(separator: " · ")
    }

    static var chinese: Bool { Locale.preferredLanguages.first?.hasPrefix("zh") == true }

    /// The catalog bundled from fixtures/library (nil only if the bundle is broken).
    static let catalog: LibraryCatalog? = Bundle.main.url(
        forResource: "catalog", withExtension: "json", subdirectory: "library"
    )
    .flatMap { try? Data(contentsOf: $0) }
    .flatMap { try? LibraryCatalog.parse($0) }

    /// The C major scale is a warm-up with no catalog entry; it opens level 1.
    static let scale = LibraryPiece(
        id: "c-major-scale", title: Bilingual(zh: "C大调音阶", en: "C Major Scale", pinyin: "C da diao yin jie"),
        composer: Bilingual(zh: "练习", en: "Exercise", pinyin: "lian xi"), level: 1, tags: ["five-finger", "scales"],
        key: "C major", metre: "4/4", file: "scores/c-major-scale.musicxml")

    var isPrivate: Bool { id.hasPrefix(PrivateLibrary.idPrefix) }

    static func bundled() -> [ScoreFile] {
        ([scale] + (catalog?.pieces ?? [])).compactMap(file)
    }

    /// Where a catalog piece is in the bundle. The ids of the earlier built-in scores stay as they were, so
    /// their history and stars carry over: `scores/x` is `x`, and the PDMX scores (copied to the bundle root,
    /// as `scores/` has a simplified `fur-elise`) are `pdmx/x`.
    private static func file(_ piece: LibraryPiece) -> ScoreFile? {
        guard piece.source == "bundled", let path = piece.file else {
            return nil
        }
        let name = (path as NSString).lastPathComponent
        let stem = (name as NSString).deletingPathExtension
        let ext = (name as NSString).pathExtension
        let (id, directory): (String, String?) =
            switch (path as NSString).deletingLastPathComponent {
            case "scores": (stem, "scores")
            case "complex/scores": ("pdmx/\(stem)", nil)
            default: (piece.id, "library/scores")
            }
        guard let url = Bundle.main.url(forResource: stem, withExtension: ext, subdirectory: directory),
            let format = ScoreFormat(rawValue: ext.lowercased())
        else {
            return nil
        }
        return ScoreFile(
            id: id, url: url, title: piece.title.inLanguage(chinese: chinese), format: format, isImported: false,
            attribution: piece.attribution, piece: piece)
    }
}

extension String {
    fileprivate func nilIfEqual(to other: String) -> String? { isEmpty || self == other ? nil : self }
}

extension ScoreFile {
    // In an extension so the memberwise initializer stays available.
    /// A piece from the private lingshf/scores checkout, read in place (`PrivateLibrary`).
    init?(private source: PrivatePiece) {
        guard let format = ScoreFormat(rawValue: source.url.pathExtension.lowercased()) else {
            return nil
        }
        self.init(
            id: source.id, url: source.url, title: source.piece.title.inLanguage(chinese: Self.chinese),
            format: format, isImported: false, attribution: source.piece.attribution, piece: source.piece)
    }
}
