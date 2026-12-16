import ScoreCore
import XCTest

@testable import PianoCoach

/// The engine keeps the score it read last and lays it out again for a new width, or draws its pages a few at a
/// time; what it draws must be what a new read of the file draws, and a damaged kept copy is only a miss.
final class ScoreLayoutTests: XCTestCase {
    private let fingers = FingerDisplay(mode: .keyNotes)

    private func furElise() throws -> ScoreFile {
        try XCTUnwrap(ScoreFile.bundled().first { $0.id == "fur-elise" }, "Für Elise is not bundled")
    }

    private func assertSamePages(
        _ actual: [ScorePage], _ expected: [ScorePage], file: StaticString = #filePath, line: UInt = #line
    ) {
        XCTAssertEqual(actual.count, expected.count, "page count", file: file, line: line)
        for (index, (a, b)) in zip(actual, expected).enumerated() {
            XCTAssertEqual(a.viewBox, b.viewBox, "page \(index + 1) size", file: file, line: line)
            XCTAssertEqual(a.items, b.items, "page \(index + 1) drawing", file: file, line: line)
            XCTAssertEqual(a.noteBounds, b.noteBounds, "page \(index + 1) notes", file: file, line: line)
            XCTAssertEqual(a.measureBounds, b.measureBounds, "page \(index + 1) measures", file: file, line: line)
        }
    }

    func testANewWidthDrawsWhatANewReadDraws() async throws {
        let file = try furElise()
        let engine = ScoreEngine()
        _ = try await engine.load(file, width: 1600, fingers: fingers)
        let relaid = try await engine.load(file, width: 1000, fingers: fingers)
        let fresh = try await ScoreEngine().load(file, width: 1000, fingers: fingers)
        XCTAssertGreaterThan(fresh.pages.count, 1, "Für Elise should take several pages at this width")
        XCTAssertEqual(relaid.pageCount, fresh.pageCount)
        XCTAssertEqual(relaid.pitches, fresh.pitches)
        assertSamePages(relaid.pages, fresh.pages)
    }

    func testTheFirstPageThenTheRestIsTheWholeScore() async throws {
        let file = try furElise()
        let engine = ScoreEngine()
        let first = try await engine.load(file, width: 1000, fingers: fingers, pageLimit: 1)
        XCTAssertEqual(first.pages.count, 1)
        var pages = first.pages
        while pages.count < first.pageCount {
            let more = try await engine.pages(of: first, from: pages.count, count: 2)
            XCTAssertFalse(more.isEmpty)
            pages += more
        }
        let whole = try await ScoreEngine().load(file, width: 1000, fingers: fingers)
        XCTAssertEqual(first.pageCount, whole.pages.count)
        assertSamePages(pages, whole.pages)
    }

    func testMorePagesOfAReplacedScoreAreRefused() async throws {
        let file = try furElise()
        let other = try XCTUnwrap(ScoreFile.bundled().first { $0.id == "c-major-scale" })
        let engine = ScoreEngine()
        let first = try await engine.load(file, width: 1000, fingers: fingers, pageLimit: 1)
        _ = try await engine.load(other, width: 1000, fingers: fingers)
        do {
            _ = try await engine.pages(of: first, from: 1, count: 2)
            XCTFail("pages of a score no longer prepared were drawn")
        } catch {}
    }

    func testADamagedKeptScoreIsReadAgainFromItsFile() async throws {
        let file = try furElise()
        let engine = ScoreEngine()
        _ = try await engine.load(file, width: 1600, fingers: fingers)
        await engine.damagePreparedSource()
        let relaid = try await engine.load(file, width: 1000, fingers: fingers)
        let fresh = try await ScoreEngine().load(file, width: 1000, fingers: fingers)
        XCTAssertEqual(relaid.pitches, fresh.pitches)
        assertSamePages(relaid.pages, fresh.pages)

        // Its pages, a few at a time, from a damaged copy too.
        let first = try await engine.load(file, width: 1000, fingers: fingers, pageLimit: 1)
        await engine.damagePreparedSource()
        do {
            _ = try await engine.pages(of: first, from: 1, count: 2)
            XCTFail("pages were drawn from a damaged copy")
        } catch {}
        let again = try await engine.load(file, width: 1000, fingers: fingers)
        assertSamePages(again.pages, fresh.pages)
    }

    func testMorePagesFollowTheGenerationOfNewFingerNumbers() async throws {
        let file = try furElise()
        let engine = ScoreEngine()
        let first = try await engine.load(file, width: 1000, fingers: fingers, pageLimit: 1)
        let result = await engine.redraw(first, fingers: FingerDisplay(mode: .all))
        let drawn = try XCTUnwrap(result, "Für Elise's finger numbers could not be engraved")
        XCTAssertNotEqual(drawn.generation, first.generation, "a new engraving is a new generation")
        var redrawn = first
        redrawn.pageCount = drawn.pages.count
        redrawn.generation = drawn.generation
        let more = try await engine.pages(of: redrawn, from: 1, count: 1)
        XCTAssertEqual(more.count, 1)
        do {
            _ = try await engine.pages(of: first, from: 1, count: 1)
            XCTFail("pages were drawn for the engraving the new finger numbers replaced")
        } catch {}
    }
}
