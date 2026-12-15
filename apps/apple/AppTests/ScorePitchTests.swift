import XCTest

@testable import PianoCoach

/// The pitches a score opens with come from Verovio's MEI export; they must be Verovio's own, note by note, for
/// every bundled score (the slow per-note lookup they replace).
final class ScorePitchTests: XCTestCase {
    func testARepeatCopyIsLookedUpAsItsOriginal() {
        XCTAssertEqual(ScoreEngine.expansionBase(of: "c1qz1v80-rend2"), "c1qz1v80")
        XCTAssertEqual(ScoreEngine.expansionBase(of: "n-rend-x-rend12"), "n-rend-x")
        XCTAssertNil(ScoreEngine.expansionBase(of: "c1qz1v80"))
        XCTAssertNil(ScoreEngine.expansionBase(of: "c1qz1v80-rend"))
        XCTAssertNil(ScoreEngine.expansionBase(of: "c1qz1v80-rendx"))
    }

    func testEveryBundledScoreHasVeroviosPitches() async throws {
        let files = ScoreFile.bundled()
        XCTAssertGreaterThan(files.count, 40, "the bundled library is missing")
        let engine = ScoreEngine()
        for file in files {
            let score = try await engine.load(file, width: 2100)
            let played = Set(score.timemap.flatMap { $0.on ?? [] })
            let verovio = try await engine.verovioPitches(of: played)
            XCTAssertEqual(verovio.count, played.count, "\(file.id): Verovio has no pitch for some notes")
            XCTAssertFalse(played.isEmpty, file.id)
            for id in played {
                XCTAssertEqual(score.pitches[id].map(Int.init), verovio[id], "\(file.id) \(id)")
            }
        }
    }
}
