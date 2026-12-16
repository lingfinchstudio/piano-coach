import Foundation
import InputCore
import ScoreCore
import Testing

@testable import Practice

@Suite("R1 expected events")
struct ExpectedEventTests {
    @Test(arguments: Fixtures.scores)
    func matchesSharedFixture(score: String) throws {
        let (timemap, mei, pitches) = try Fixtures.verovio(score)
        let expected = try Fixtures.json("expected/\(score).expected-events.json") as! [String: Any]
        for hands in HandSelection.allCases {
            let events = ExpectedEventBuilder.build(timemap: timemap, mei: mei, pitches: pitches, hands: hands)
            let want = expected[hands.rawValue] as! [[String: Any]]
            #expect(events.count == want.count, "\(score) \(hands)")
            for (event, row) in zip(events, want) {
                #expect(event.quarter == (row["quarter"] as! NSNumber).doubleValue, "\(score) \(hands)")
                #expect(event.measure == row["measure"] as! Int, "\(score) \(hands) q\(event.quarter)")
                #expect(event.beat == (row["beat"] as! NSNumber).doubleValue, "\(score) \(hands) q\(event.quarter)")
                #expect(
                    event.pitches == (row["pitches"] as! [Int]).map { UInt8($0) }, "\(score) \(hands) q\(event.quarter)"
                )
            }
        }
    }

    /// The app reads pitches from Verovio's MEI instead of asking Verovio for each note (open time on long
    /// scores); they must be the pitches Verovio gives, for every note it plays.
    @Test(arguments: Fixtures.scores + ["debussy-clair-de-lune"])
    func meiPitchesAreVerovios(score: String) throws {
        let (timemap, mei, pitches) = try Fixtures.verovio(score)
        let played = Set(timemap.flatMap { $0.on ?? [] })
        #expect(!played.isEmpty && Set(pitches.keys) == played, "\(score)")
        for (id, pitch) in pitches {
            #expect(mei.pitchOfNote[id] == Int(pitch), "\(score) \(id)")
        }
    }
}

@Suite("R2–R5 practice fixtures")
struct PracticeFixtureTests {
    @Test(arguments: PracticeFixture.names)
    func replay(name: String) throws {
        let fixture = try PracticeFixture(name)
        var session = try PracticeSession(
            events: fixture.expected,
            section: fixture.section,
            goal: fixture.goal ?? PracticeSession.defaultGoal
        )
        for step in fixture.input {
            switch step.type {
            case "pause":
                session.pause(atMs: step.t)
            case "resume":
                session.resume(atMs: step.t)
            case "on", "off":
                // Route through the MIDI decoder so R2 (velocity 0 = release) is exercised.
                let status: UInt8 = step.type == "on" ? 0x90 : 0x80
                let messages = MIDIDecoder.decode(bytes: [status, step.pitch!, step.velocity ?? 0])
                #expect(messages.count == 1)
                var result: PracticeSession.Result?
                if case .on(let pitch, _) = messages.first {
                    result = session.play(pitch: pitch, atMs: step.t)
                }
                #expect(result?.rawValue == step.result, "\(name) t=\(step.t)")
            default:
                Issue.record("unknown step \(step.type)")
            }
        }
        let report = session.report(atMs: fixture.reportAt)
        let want = fixture.report
        #expect(report.totalEvents == want["totalEvents"] as! Int)
        #expect(report.completedEvents == want["completedEvents"] as! Int)
        #expect(report.firstTryEvents == want["firstTryEvents"] as! Int)
        #expect(abs(report.accuracy - (want["accuracy"] as! NSNumber).doubleValue) < 1e-6)
        #expect(report.wrongNoteCount == want["wrongNoteCount"] as! Int)
        #expect(report.elapsedMs == Int64(want["elapsedMs"] as! Int))
        #expect(report.streak == want["streak"] as! Int)
        #expect(report.goalReached == want["goalReached"] as! Bool)
        #expect(report.finished == want["finished"] as! Bool)
        let passes = (want["passes"] as! [[String: Any]]).map {
            PassSummary(wrongNotes: $0["wrongNotes"] as! Int, clean: $0["clean"] as! Bool)
        }
        #expect(report.passes == passes)
        let wrongNotes = (want["wrongNotes"] as! [[String: Any]]).map {
            WrongNote(
                pass: $0["pass"] as! Int,
                event: $0["event"] as! Int,
                measure: $0["measure"] as! Int,
                beat: ($0["beat"] as! NSNumber).doubleValue,
                expected: ($0["expected"] as! [Int]).map { UInt8($0) },
                played: UInt8($0["played"] as! Int)
            )
        }
        #expect(report.wrongNotes == wrongNotes)
        let measureErrors = (want["measureErrors"] as! [[String: Int]]).map {
            MeasureErrors(measure: $0["measure"]!, errors: $0["errors"]!)
        }
        #expect(report.measureErrors == measureErrors)
    }
}

@Suite("R4 limits and setup")
struct PracticeLimitTests {
    @Test func passLimitEndsSession() throws {
        var session = try PracticeSession(events: [ExpectedEvent(measure: 1, beat: 1, pitches: [60])], goal: 1)
        var results: [PracticeSession.Result] = []
        for pass in 0..<PracticeSession.passLimit {
            _ = session.play(pitch: 61, atMs: Int64(pass * 10))
            results.append(session.play(pitch: 60, atMs: Int64(pass * 10 + 5)))
        }
        #expect(results.dropLast().allSatisfy { $0 == .passCompleted })
        #expect(results.last == .passLimitReached)
        #expect(session.isFinished)
        #expect(session.play(pitch: 60, atMs: 10_000) == .ignored)
        #expect(session.report(atMs: 20_000).passes.count == PracticeSession.passLimit)
    }

    @Test func wrongNoteRecordsAreCapped() throws {
        var session = try PracticeSession(events: [ExpectedEvent(measure: 1, beat: 1, pitches: [60])])
        for i in 0..<1_005 {
            _ = session.play(pitch: 61, atMs: Int64(i))
        }
        let report = session.report(atMs: 2_000)
        #expect(report.wrongNoteCount == 1_005)
        #expect(report.wrongNotes.count == PracticeSession.maxWrongNoteRecords)
    }

    @Test func restartKeepsSetup() throws {
        var session = try PracticeSession(
            events: [
                ExpectedEvent(measure: 1, beat: 1, pitches: [60]), ExpectedEvent(measure: 2, beat: 1, pitches: [62]),
            ],
            section: Section(from: 2, to: 2),
            goal: 2
        )
        #expect(session.play(pitch: 62, atMs: 0) == .passCompleted)
        session.restart()
        #expect(session.report(atMs: 1).completedEvents == 0)
        #expect(session.events.count == 1 && session.goal == 2)
    }

    @Test func rejectsEmptySectionAndBadGoal() {
        let events = [ExpectedEvent(measure: 1, beat: 1, pitches: [60])]
        #expect(throws: PracticeSession.SetupError.noExpectedEvents) {
            try PracticeSession(events: events, section: Section(from: 5, to: 6))
        }
        #expect(throws: PracticeSession.SetupError.invalidGoal) {
            try PracticeSession(events: events, goal: 0)
        }
    }
}
