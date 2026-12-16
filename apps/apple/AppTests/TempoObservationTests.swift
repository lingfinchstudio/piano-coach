import InputCore
import Observation
import XCTest

@testable import PianoCoach

/// The tempo clock ticks every 10 ms. Observers (the whole practice screen) must hear only of what they show
/// changing: a graded or missed event, the finish, a count-in beat; not of every tick.
@MainActor
final class TempoObservationTests: XCTestCase {
    private final class Clock: @unchecked Sendable {
        var ms: Int64 = 0
    }

    private final class Flag: @unchecked Sendable {
        var raised = false
    }

    /// Whether reading `read` was invalidated within `wait` of the clock running.
    private func invalidated(_ read: @escaping () -> Void, within wait: Duration) async throws -> Bool {
        let flag = Flag()
        withObservationTracking(read) { flag.raised = true }
        try await Task.sleep(for: wait)
        return flag.raised
    }

    func testIdleTicksDoNotInvalidateAndAMissDoes() async throws {
        let file = try XCTUnwrap(ScoreFile.bundled().first { $0.id == "c-major-scale" })
        let score = try await ScoreEngine().load(file, width: 2100)
        let clock = Clock()
        let tempo = TempoController()
        tempo.timeline = InputTimeline { clock.ms }
        tempo.start(score: score, hands: .both, section: nil)
        defer { tempo.stop() }
        let session = try XCTUnwrap(tempo.session)
        XCTAssertGreaterThan(session.countInBeats, 0)
        XCTAssertEqual(tempo.countInBeat, 1)

        // Frozen time: some 30 ticks grade nothing.
        let shown = {
            _ = tempo.session
            _ = tempo.countInBeat
        }
        let idle = try await invalidated(shown, within: .milliseconds(300))
        XCTAssertFalse(idle, "a tick that changed nothing shown invalidated the screen")
        XCTAssertEqual(tempo.session?.nextEventIndex, 0)

        // Past the first event's window: the next tick misses it, and the count-in is over.
        clock.ms = Int64(session.due[0]) + 2_000
        let missed = try await invalidated({ _ = tempo.session }, within: .milliseconds(300))
        XCTAssertTrue(missed, "a missed event did not reach the screen")
        XCTAssertNotEqual(tempo.session?.nextEventIndex, 0)
        XCTAssertNil(tempo.countInBeat)
    }
}
