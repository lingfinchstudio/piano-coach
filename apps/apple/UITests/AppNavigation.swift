import XCTest

/// Moving between the top-level destinations (docs/ux.md Navigation). On iPhone the sidebar is one step back from
/// the screen shown, behind any open piece; on iPad it is beside it.
@MainActor
extension XCUIApplication {
    /// Opens Home, Library or History from the sidebar (`sidebar.home`, `sidebar.library`, `sidebar.history`).
    /// Going back stops at `shown` when it is the section's screen: on iPhone, selecting the section that is
    /// already selected again from the sidebar can leave a row tapped right after it without effect (run
    /// 49476402672).
    func openSection(
        _ section: String, unless shown: XCUIElement? = nil, file: StaticString = #filePath, line: UInt = #line
    ) {
        let row = descendants(matching: .any)["sidebar.\(section)"].firstMatch
        // The first top-level screen shows once the profiles are read.
        _ = row.waitForExistence(timeout: 2) || buttons["openSettings"].waitForExistence(timeout: 30)
        for _ in 0..<4 where !(row.exists && row.isHittable) {
            if let shown, shown.exists { return }
            // The practice screen has its own top bar instead of a navigation bar.
            let practiceBack = buttons["practiceBack"]
            let back = practiceBack.exists ? practiceBack : navigationBars.buttons.element(boundBy: 0)
            guard back.waitForExistence(timeout: 5) else { break }
            back.tap()
            _ = row.waitForExistence(timeout: 2)
        }
        XCTAssertTrue(row.waitForExistence(timeout: 10), "no sidebar row \(section)", file: file, line: line)
        row.tap()
    }

    /// Opens the Library, unless it is already showing, and waits for its search field.
    func openLibrary(file: StaticString = #filePath, line: UInt = #line) {
        if !(navigationBars["Library"].exists && searchFields.firstMatch.exists) {
            openSection("library", unless: navigationBars["Library"], file: file, line: line)
        }
        XCTAssertTrue(
            searchFields.firstMatch.waitForExistence(timeout: 30), "the Library did not open", file: file, line: line)
    }

    /// Opens Settings with the toolbar button every top-level screen has.
    func openSettings(file: StaticString = #filePath, line: UInt = #line) {
        let button = buttons["openSettings"]
        XCTAssertTrue(button.waitForExistence(timeout: 30), "no Settings button", file: file, line: line)
        button.tap()
        XCTAssertTrue(
            navigationBars["Settings"].waitForExistence(timeout: 10), "Settings did not open", file: file, line: line)
    }

    /// The Settings row `identifier`, scrolled into view: Settings is longer than an iPhone screen.
    func settingsRow(_ identifier: String) -> XCUIElement {
        let row = descendants(matching: .any)[identifier].firstMatch
        let form = collectionViews.firstMatch
        for _ in 0..<6 where !(row.exists && row.isHittable) && form.exists {
            form.swipeUp()
        }
        return row
    }

    /// Goes back one screen with the navigation bar's back button (on iPad the sidebar's bar comes first), or the
    /// practice screen's own.
    func goBack() {
        let practiceBack = buttons["practiceBack"]
        let back = practiceBack.exists ? practiceBack : navigationBars.buttons["BackButton"].firstMatch
        if back.waitForExistence(timeout: 5) {
            back.tap()
        } else {
            navigationBars.buttons.element(boundBy: 0).tap()
        }
    }

    /// Whether `element` stops moving: its frame is the same in two reads 0.3 s apart (at most 10 s).
    func waitUntilSettled(_ element: XCUIElement) -> Bool {
        var last = element.frame
        for _ in 0..<33 {
            Thread.sleep(forTimeInterval: 0.3)
            let frame = element.frame
            if frame == last { return true }
            last = frame
        }
        return false
    }

    /// Opens a piece's detail screen from the Library row whose label contains `title`.
    func openPiece(_ title: String, file: StaticString = #filePath, line: UInt = #line) {
        openLibrary(file: file, line: line)
        let row = staticTexts.matching(NSPredicate(format: "label CONTAINS %@", title)).firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: 30), "no Library row \(title)", file: file, line: line)
        let hittable = XCTNSPredicateExpectation(predicate: NSPredicate(format: "isHittable == true"), object: row)
        XCTAssertEqual(
            XCTWaiter.wait(for: [hittable], timeout: 10), .completed, "the Library row \(title) cannot be tapped",
            file: file, line: line)
        // A tap on a list that is still moving only stops it: the row was hittable, the tap synthesized and the
        // app idle, yet no detail opened (run 49490343542, right after the Library column was pushed).
        XCTAssertTrue(waitUntilSettled(row), "the Library row \(title) kept moving", file: file, line: line)
        row.tap()
        XCTAssertTrue(
            buttons["detailStart"].waitForExistence(timeout: 30), "the detail of \(title) did not open", file: file,
            line: line)
    }

    /// Scrolls the piece detail until `element` is fully above Listen and Start, which stay at the bottom over the
    /// list: the settings card sits below the preview.
    func reveal(_ element: XCUIElement) {
        _ = element.waitForExistence(timeout: 5)
        let list = collectionViews.firstMatch
        let bar = buttons["detailStart"]
        for _ in 0..<6 {
            guard list.exists else { return }
            // A row far below may not exist until the list scrolls to it.
            let below = !element.exists || element.frame.maxY > (bar.exists ? bar.frame.minY - 12 : list.frame.maxY)
            if !below, element.isHittable { return }
            // Drag a short way, so an element just below the bar does not pass the top of the list.
            let start = list.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5))
            start.press(forDuration: 0.05, thenDragTo: start.withOffset(CGVector(dx: 0, dy: below ? -160 : 160)))
        }
    }

    /// Taps Start on the piece detail and waits for the practice screen; Start also starts the first pass.
    func startFromDetail(file: StaticString = #filePath, line: UInt = #line) {
        let start = buttons["detailStart"]
        XCTAssertTrue(start.waitForExistence(timeout: 30), "no Start on the detail", file: file, line: line)
        start.tap()
        XCTAssertTrue(
            scrollViews["scoreScroll"].firstMatch.waitForExistence(timeout: 30), "practice did not open", file: file,
            line: line)
    }

    /// Taps Listen on the piece detail and waits for the practice screen playing the demo.
    func listenFromDetail(file: StaticString = #filePath, line: UInt = #line) {
        let listen = buttons["detailListen"]
        XCTAssertTrue(listen.waitForExistence(timeout: 30), "no Listen on the detail", file: file, line: line)
        listen.tap()
        XCTAssertTrue(
            scrollViews["scoreScroll"].firstMatch.waitForExistence(timeout: 30), "practice did not open", file: file,
            line: line)
    }
}
