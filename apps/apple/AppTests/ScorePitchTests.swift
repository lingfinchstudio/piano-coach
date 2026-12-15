import XCTest

@testable import PianoCoach

/// The pitches a score opens with come from Verovio's MEI export; they must be Verovio's own, note by note, for
/// every bundled score (the slow per-note lookup they replace).
final class ScorePitchTests: XCTestCase {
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
