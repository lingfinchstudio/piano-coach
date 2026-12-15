import UIKit
import XCTest

/// The performance benchmark (CI perf job, `apps/apple/Perf/perf_report.py`): each score of a fixed corpus, from
/// the smallest to the heaviest, opened in its own launch of a Release build with the fake piano. The app times
/// itself (`PerfProbe`) into one JSON-lines file per score under `PERF_DIR`; this test only drives it: open, zoom in
/// and back, two page turns, the fake piano playing in wait mode, then Listen.
///
/// Skipped unless the test runner's environment has `PERF_DIR` (`TEST_RUNNER_PERF_DIR` for xcodebuild), so the E2E
/// suite does not run it.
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

    func testBenchmark() throws {
        let directory = try XCTUnwrap(
            ProcessInfo.processInfo.environment["PERF_DIR"].flatMap { $0.isEmpty ? nil : $0 },
            "set PERF_DIR to run the benchmark")
        continueAfterFailure = false
        let device = UIDevice.current.userInterfaceIdiom == .pad ? "iPad" : "iPhone"
        for (id, search, title) in Self.corpus {
            let path = "\(directory)/\(device)-\(id).jsonl"
            try? FileManager.default.removeItem(atPath: path)
            measure(path: path, search: search, title: title)
        }
    }

    override func setUp() async throws {
        let directory = ProcessInfo.processInfo.environment["PERF_DIR"] ?? ""
        try XCTSkipIf(directory.isEmpty, "the benchmark runs in the CI perf job (PERF_DIR)")
    }

    private func measure(path: String, search: String, title: String) {
        app = XCUIApplication()
        app.launchArguments = ["-fakePiano", "YES", "-uiTestFreshData", "YES"]
        app.launchEnvironment["PERF_PROBE_OUT"] = path
        app.launch()
        let records = Records(path: path)

        open(search: search, title: title)
        tapOnDetail(app.buttons["Connect piano"])
        tap(app.buttons["source.Fake Piano"])
        tap(app.buttons["Done"])
        app.startFromDetail()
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
        sleep(1)

        // The fake piano plays the piece in wait mode: every note's feedback is timed.
        tap(app.buttons["fakePianoMenu"])
        tap(app.buttons["Play this piece"])
        XCTAssertTrue(
            records.wait(for: "noteFeedback", count: 20, timeout: 30), "\(title): fewer than 20 notes answered")
        tap(app.buttons["fakePianoMenu"])
        tap(app.buttons["Stop script"])

        // Listen: the demo's first note.
        tap(app.buttons["demoToggle"])
        XCTAssertTrue(records.wait(for: "demoStart", count: 1, timeout: 30), "\(title): the demo did not start")
        sleep(2)
        app.goBack()
        sleep(1)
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

/// The app's timing records so far (one JSON object per line).
private struct Records {
    let path: String

    func count(_ metric: String) -> Int {
        guard let text = try? String(contentsOfFile: path, encoding: .utf8) else { return 0 }
        return text.split(separator: "\n").filter { $0.contains("\"metric\":\"\(metric)\"") }.count
    }

    func wait(for metric: String, count wanted: Int, timeout: TimeInterval) -> Bool {
        let deadline = Date().addingTimeInterval(timeout)
        while count(metric) < wanted, Date() < deadline {
            usleep(200_000)
        }
        return count(metric) >= wanted
    }
}
