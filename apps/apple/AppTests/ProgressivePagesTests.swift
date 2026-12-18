import ScoreCore
import XCTest

@testable import PianoCoach

/// The pages after the first: when the engine cannot give them and cannot lay the score out again either, the
/// error reaches the screen; a score replaced meanwhile gets neither pages nor an error.
@MainActor
final class ProgressivePagesTests: XCTestCase {
    private struct Failure: Error, Equatable { let name: String }

    private var shown: LoadedScore?
    private var appended = 0

    private func firstPage() async throws -> LoadedScore {
        let file = try XCTUnwrap(ScoreFile.bundled().first { $0.id == "fur-elise" })
        let first = try await ScoreEngine().load(file, width: 1000, fingers: nil, pageLimit: 1)
        XCTAssertGreaterThan(first.pageCount, 1, "Für Elise should take several pages at this width")
        return first
    }

    private func run(
        more: @escaping @MainActor (LoadedScore, Int) async throws -> [ScorePage],
        reload: @escaping @MainActor (LoadedScore) async throws -> LoadedScore
    ) async -> ProgressivePages.Outcome {
        await ProgressivePages.loadRest(
            current: { self.shown }, more: more, reload: reload,
            append: {
                self.shown?.pages += $0
                self.appended += $0.count
            })
    }

    func testBothFailuresReportTheFallbacksError() async throws {
        shown = try await firstPage()
        let outcome = await run(
            more: { _, _ in throw Failure(name: "more") }, reload: { _ in throw Failure(name: "reload") })
        guard case .failed(let error) = outcome else { return XCTFail("expected a failure, got \(outcome)") }
        XCTAssertEqual(error as? Failure, Failure(name: "reload"))
        XCTAssertEqual(shown?.pages.count, 1, "the first page stays")
    }

    func testAFailedPageIsReplacedByTheWholeLayout() async throws {
        let first = try await firstPage()
        shown = first
        var whole = first
        whole.pages = Array(repeating: first.pages[0], count: first.pageCount)
        let outcome = await run(more: { _, _ in throw Failure(name: "more") }, reload: { _ in whole })
        guard case .replaced(let replaced) = outcome else { return XCTFail("expected the whole layout") }
        XCTAssertEqual(replaced.pages.count, first.pageCount)
    }

    func testAFallbackFailureForAReplacedScoreIsNotReported() async throws {
        let first = try await firstPage()
        shown = first
        let outcome = await run(
            more: { _, _ in throw Failure(name: "more") },
            reload: { _ in
                var newer = first
                newer.generation += 1
                self.shown = newer
                throw Failure(name: "reload")
            })
        guard case .stale = outcome else { return XCTFail("expected stale, got \(outcome)") }
    }

    func testEveryPageIsAdded() async throws {
        let first = try await firstPage()
        shown = first
        let outcome = await run(more: { _, _ in [first.pages[0]] }, reload: { _ in throw Failure(name: "reload") })
        guard case .done = outcome else { return XCTFail("expected done, got \(outcome)") }
        XCTAssertEqual(shown?.pages.count, first.pageCount)
        XCTAssertEqual(appended, first.pageCount - 1)
    }
}
