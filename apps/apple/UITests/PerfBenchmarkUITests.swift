import UIKit

/// The performance benchmark (CI perf job, `apps/apple/Perf/perf_report.py`): each score of a fixed corpus, from
/// the smallest to the heaviest, opened in its own launch of a Release build with the fake piano. The app times
/// itself (`PerfProbe`) into one JSON-lines file per score under `PERF_DIR`; this test only drives it: open, zoom in
/// and back, two page turns, the fake piano playing in wait mode, then Listen.
///
/// Skipped unless the test runner's environment has `PERF_DIR` (`TEST_RUNNER_PERF_DIR` for xcodebuild), so the E2E
/// suite does not run it.
import XCTest

/// The app's timing records so far (`<path>.jsonl`, one JSON object per line), and the spans in which this test
/// only read them (`<path>.quiet`). XCTest's accessibility queries run on the app's main thread, so a stall
/// outside those spans may be the test's; the report holds only the quiet ones to the budget.
@MainActor
final class PerfBenchmarkUITests: XCTestCase {
    private var app: XCUIApplication!

    /// Score id (the output file), search text and the Library row's title.
    static let corpus = [
        ("c-major-scale", "C Major Scale", "C Major Scale"),
        ("fur-elise", "WoO 59", "Für Elise, WoO 59"),
        ("chopin-nocturne-op9-no2", "Op. 9 No. 2", "Nocturne in E-flat major"),
        ("debussy-clair-de-lune", "Clair de lune", "Clair de lune"),
        ("beethoven-moonlight-3", "Presto agitato", "Moonlight Sonata"),
    ]

    /// Notes the fake piano plays per score; the shortest score (the scale) has 21.
    static let notes = 20

    func testBenchmark() throws {
        let directory = try XCTUnwrap(
            ProcessInfo.processInfo.environment["PERF_DIR"].flatMap { $0.isEmpty ? nil : $0 },
            "set PERF_DIR to run the benchmark")
        continueAfterFailure = false
        let device = UIDevice.current.userInterfaceIdiom == .pad ? "iPad" : "iPhone"
        for (id, search, title) in Self.corpus {
            let path = "\(directory)/\(device)-\(id)"
            try? FileManager.default.removeItem(atPath: "\(path).jsonl")
            try? FileManager.default.removeItem(atPath: "\(path).quiet")
            measure(path: path, search: search, title: title)
        }
    }

    override func setUp() async throws {
        let directory = ProcessInfo.processInfo.environment["PERF_DIR"] ?? ""
        try XCTSkipIf(directory.isEmpty, "the benchmark runs in the CI perf job (PERF_DIR)")
    }

    private func measure(path: String, search: String, title: String) {
        app = XCUIApplication()
        app.launchArguments = [
            "-fakePiano", "YES", "-uiTestFreshData", "YES", "-uiTestFakePieceNotes", String(Self.notes),
        ]
        app.launchEnvironment["PERF_PROBE_OUT"] = "\(path).jsonl"
        app.launch()
        let records = Records(path: path)

        open(search: search, title: title)
        tapOnDetail(app.buttons["Connect piano"])
        tap(app.buttons["source.Fake Piano"])
        tap(app.buttons["Done"])
        // Waited for through the app's records only: no accessibility queries while it lays the score out.
        tap(app.buttons["detailStart"])
        XCTAssertTrue(records.wait(for: "open", count: 1, timeout: 60), "\(title): no first page")

        // Zoom in and back: two new layouts.
        tap(app.buttons["transportMore"])
        tap(app.buttons["zoomIn"])
        XCTAssertTrue(records.wait(for: "zoom", count: 1, timeout: 60), "\(title): zoom in drew nothing")
        tap(app.buttons["zoomReset"])
        XCTAssertTrue(records.wait(for: "zoom", count: 2, timeout: 60), "\(title): zoom back drew nothing")
        app.windows.firstMatch.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.15)).tap()

        // Page turns: drag the score a screen down and back.
        let score = app.scrollViews["scoreScroll"].firstMatch
        score.swipeUp()
        score.swipeUp()
        score.swipeDown()
        records.quiet(seconds: 1)

        // The fake piano plays a fixed number of the piece's notes in wait mode, every one timed while the test only
        // reads the records: XCTest's queries run on the app's main thread, and querying while notes arrived blocked
        // it for ~150 ms a note.
        tap(app.buttons["fakePianoMenu"])
        tap(app.buttons["Play this piece"])
        XCTAssertTrue(
            records.waitForAnswers(atLeast: Self.notes, timeout: 60),
            "\(title): fewer than \(Self.notes) notes answered")
        records.quiet(seconds: 1)

        // Listen: the demo's first note.
        tap(app.buttons["demoToggle"])
        XCTAssertTrue(records.wait(for: "demoStart", count: 1, timeout: 30), "\(title): the demo did not start")
        records.quiet(seconds: 2)
        app.goBack()
        records.quiet(seconds: 1)
        app.terminate()
    }

    private func open(search text: String, title: String) {
        app.openLibrary()
        let search = app.searchFields.firstMatch
        search.tap()
        search.typeText(text)
        let row = app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH %@", title)).firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: 10), "no Library row \(title)")
        row.tap()
        XCTAssertTrue(app.buttons["detailStart"].waitForExistence(timeout: 30), "the detail of \(title) did not open")
    }

    private func tapOnDetail(_ element: XCUIElement) {
        app.reveal(element)
        tap(element)
    }

    private func tap(_ element: XCUIElement, file: StaticString = #filePath, line: UInt = #line) {
        XCTAssertTrue(element.waitForExistence(timeout: 15), "missing \(element)", file: file, line: line)
        let frame = element.frame
        if !frame.isEmpty, app.windows.firstMatch.frame.contains(CGPoint(x: frame.midX, y: frame.midY)) {
            element.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5)).tap()
        } else {
            element.tap()
        }
    }
}
private struct Records {
    let path: String

    func count(_ metric: String) -> Int {
        guard let text = try? String(contentsOfFile: "\(path).jsonl", encoding: .utf8) else { return 0 }
        return text.split(separator: "\n").filter { $0.contains("\"metric\":\"\(metric)\"") }.count
    }

    func wait(for metric: String, count wanted: Int, timeout: TimeInterval) -> Bool {
        let from = Date()
        let deadline = from.addingTimeInterval(timeout)
        while count(metric) < wanted, Date() < deadline {
            usleep(100_000)
        }
        let done = count(metric) >= wanted
        // A timed-out wait is written down, so the report shows that measurement as invalid, not as missing.
        noteQuiet(from: from, timedOut: done ? nil : metric)
        return done
    }

    /// Waits until at least `wanted` notes arrived and every arrived note has an outcome: timed, missing or
    /// excluded. A missing or excluded note is the report's to judge, not a reason to stop the run.
    func waitForAnswers(atLeast wanted: Int, timeout: TimeInterval) -> Bool {
        let from = Date()
        let deadline = from.addingTimeInterval(timeout)
        func answered() -> Bool {
            let arrived = count("noteArrived")
            let outcomes = count("noteFeedback") + count("noteFeedbackMissing") + count("noteFeedbackExcluded")
            return arrived >= wanted && outcomes >= arrived
        }
        while !answered(), Date() < deadline {
            usleep(100_000)
        }
        let done = answered()
        noteQuiet(from: from, timedOut: done ? nil : "noteFeedback")
        return done
    }

    /// Waits without touching the app.
    func quiet(seconds: Double) {
        let from = Date()
        usleep(UInt32(seconds * 1_000_000))
        noteQuiet(from: from)
    }

    private func noteQuiet(from: Date, timedOut metric: String? = nil) {
        let timeout = metric.map { ",\"timeout\":\"\($0)\"" } ?? ""
        let line = "{\"from\":\(from.timeIntervalSince1970),\"to\":\(Date().timeIntervalSince1970)\(timeout)}\n"
        let file = "\(path).quiet"
        if !FileManager.default.fileExists(atPath: file) {
            FileManager.default.createFile(atPath: file, contents: nil)
        }
        guard let handle = FileHandle(forWritingAtPath: file) else { return }
        defer { try? handle.close() }
        _ = try? handle.seekToEnd()
        try? handle.write(contentsOf: Data(line.utf8))
    }
}
