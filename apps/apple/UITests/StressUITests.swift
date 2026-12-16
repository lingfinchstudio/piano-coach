import XCTest

/// The main flow over and over (the user hit crashes and hangs after several pieces): practise a piece to its
/// report, sometimes Again, back to the detail, listen to another piece, back, and round again. Each round must
/// end with the same report and one more saved session, and the history must still be there after a relaunch.
@MainActor
final class StressUITests: XCTestCase {
    private var app: XCUIApplication!
    private static let rounds = 4

    func testPractiseReportListenRepeatedly() {
        continueAfterFailure = false
        app = XCUIApplication()
        app.launchArguments = ["-fakePiano", "YES", "-uiTestFreshData", "YES"]
        app.launch()

        app.openPiece("C Major Scale")
        connectOnDetail()
        tapOnDetail(app.buttons["Right"])
        setGoalToOne()
        var saved = 0
        var times: [String] = []
        for round in 1...Self.rounds {
            let started = Date()
            app.startFromDetail()
            practiseToReport(round: round)
            saved += 1
            if round.isMultiple(of: 2) {
                // Again starts a new session on the same screen; it is saved once more.
                let report = app.navigationBars["Practice report"]
                tap(app.buttons["reportAgain"])
                XCTAssertTrue(waitUntilGone(report), "round \(round): Again did not close the report")
                practiseToReport(round: round)
                saved += 1
            }
            tap(app.buttons["reportBack"])
            XCTAssertTrue(
                app.buttons["detailStart"].waitForExistence(timeout: 10), "round \(round): Back left no detail")

            app.openPiece("Twinkle")
            app.listenFromDetail()
            XCTAssertTrue(app.buttons["Pause"].waitForExistence(timeout: 10), "round \(round): Listen did not play")
            tap(app.buttons["Stop"])
            XCTAssertTrue(app.buttons["Play"].waitForExistence(timeout: 10), "round \(round): the demo did not stop")
            tap(app.buttons["practiceBack"])
            XCTAssertTrue(
                app.buttons["detailStart"].waitForExistence(timeout: 10), "round \(round): no Twinkle detail")

            app.openPiece("C Major Scale")
            times.append(String(format: "round %d: %.1f s", round, Date().timeIntervalSince(started)))
        }
        let timing = XCTAttachment(string: times.joined(separator: "\n"))
        timing.name = "stress-round-times"
        timing.lifetime = .keepAlways
        add(timing)

        let entries = app.descendants(matching: .any).matching(identifier: "historyEntry")
        app.openSection("history")
        XCTAssertTrue(app.navigationBars["History"].waitForExistence(timeout: 10))
        XCTAssertTrue(waitForCount(entries, saved), "History shows \(entries.count) sessions, not \(saved)")

        // The sessions are on disk: a relaunch shows them all, and the piece opens and plays again.
        app.terminate()
        app.launchArguments = ["-fakePiano", "YES"]
        app.launch()
        app.openSection("history")
        XCTAssertTrue(app.navigationBars["History"].waitForExistence(timeout: 10))
        XCTAssertTrue(waitForCount(entries, saved), "after a relaunch History shows \(entries.count), not \(saved)")
        app.openPiece("C Major Scale")
        app.listenFromDetail()
        XCTAssertTrue(app.buttons["Pause"].waitForExistence(timeout: 10), "Listen did not play after a relaunch")
        tap(app.buttons["Stop"])
        tap(app.buttons["practiceBack"])
        XCTAssertTrue(app.buttons["detailStart"].waitForExistence(timeout: 10), "no detail after a relaunch")
    }

    /// Plays one clean pass of the scale's right hand (goal 1) and checks its report.
    private func practiseToReport(round: Int, line: UInt = #line) {
        XCTAssertTrue(
            progress("Pass 1 · Clean 0/1").waitForExistence(timeout: 10), "round \(round): no first pass", line: line)
        playFromMenu("Play this piece")
        let report = app.navigationBars["Practice report"]
        XCTAssertTrue(report.waitForExistence(timeout: 30), "round \(round): the goal was not reached", line: line)
        assertReportRow("Events completed", "16", round: round, line: line)
        assertReportRow("Wrong notes", "0", round: round, line: line)
    }

    private func connectOnDetail() {
        tapOnDetail(app.buttons["Connect piano"])
        tap(app.buttons["source.Fake Piano"])
        tap(app.buttons["Done"])
    }

    /// Lowers the goal from 3 to 1 in the detail's More settings.
    private func setGoalToOne() {
        tapOnDetail(app.buttons["practiceMore"])
        let goal = app.steppers.matching(NSPredicate(format: "label BEGINSWITH 'Goal'")).firstMatch
        XCTAssertTrue(goal.waitForExistence(timeout: 10))
        goal.buttons.element(boundBy: 0).tap()
        goal.buttons.element(boundBy: 0).tap()
        XCTAssertTrue(
            app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS 'Goal: 1 clean'")).firstMatch
                .waitForExistence(timeout: 5))
        tap(app.buttons["practiceMoreDone"])
    }

    private func progress(_ prefix: String) -> XCUIElement {
        app.staticTexts.matching(
            NSPredicate(format: "identifier == 'practiceProgress' AND label BEGINSWITH %@", prefix)
        ).firstMatch
    }

    private func assertReportRow(_ title: String, _ value: String, round: Int, line: UInt) {
        // A row far down a report's list may not exist until the sheet's list scrolls to it.
        let row = app.staticTexts[title]
        for _ in 0..<4 where !row.exists || row.frame.maxY > app.frame.maxY - 40 {
            let start = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.6))
            start.press(forDuration: 0.05, thenDragTo: start.withOffset(CGVector(dx: 0, dy: -200)))
        }
        let cell = app.cells.containing(NSPredicate(format: "label == %@", title)).firstMatch
        let scope: XCUIElement = cell.exists ? cell : app
        let match = scope.descendants(matching: .any).matching(
            NSPredicate(
                format: "label == %@ OR value == %@ OR (label BEGINSWITH %@ AND label ENDSWITH %@)",
                value, value, title, value)
        ).firstMatch
        XCTAssertTrue(match.exists, "round \(round): report row \(title) is not \(value)", line: line)
    }

    private func tapOnDetail(_ element: XCUIElement, file: StaticString = #filePath, line: UInt = #line) {
        app.reveal(element)
        tap(element, file: file, line: line)
    }

    private func playFromMenu(_ item: String) {
        tap(app.buttons["fakePianoMenu"])
        tap(app.buttons[item])
    }

    private func waitUntilGone(_ element: XCUIElement, timeout: TimeInterval = 5) -> Bool {
        let gone = XCTNSPredicateExpectation(predicate: NSPredicate(format: "exists == false"), object: element)
        return XCTWaiter.wait(for: [gone], timeout: timeout) == .completed
    }

    private func waitForCount(_ query: XCUIElementQuery, _ count: Int, timeout: TimeInterval = 10) -> Bool {
        let deadline = Date().addingTimeInterval(timeout)
        while query.count != count, Date() < deadline {
            usleep(200_000)
        }
        return query.count == count
    }

    private func tap(_ element: XCUIElement, file: StaticString = #filePath, line: UInt = #line) {
        guard element.waitForExistence(timeout: 15) else {
            let attachment = XCTAttachment(screenshot: app.screenshot())
            attachment.name = "missing-element-line-\(line)"
            attachment.lifetime = .keepAlways
            add(attachment)
            XCTFail("missing \(element)", file: file, line: line)
            return
        }
        // Tap on-screen elements at their centre: `isHittable` can fail while a SwiftUI menu animates in.
        let frame = element.frame
        if !frame.isEmpty, app.windows.firstMatch.frame.contains(CGPoint(x: frame.midX, y: frame.midY)) {
            element.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5)).tap()
        } else {
            element.tap()
        }
    }
}