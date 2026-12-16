import XCTest

@testable import PianoCoach

/// The benchmark's stall sampler: a long main-thread stall is written with where the main thread was.
@MainActor
final class PerfStackSamplerTests: XCTestCase {
    private final class Records: @unchecked Sendable {
        private let lock = NSLock()
        private var all: [[String: Any]] = []

        func add(_ record: [String: Any]) { lock.withLock { all.append(record) } }
        var stalls: [[String: Any]] { lock.withLock { all.filter { $0["metric"] as? String == "stallStack" } } }
    }

    func testALongStallIsWrittenWithTheMainThreadsStack() throws {
        #if !arch(arm64)
            throw XCTSkip("stacks are sampled on arm64 only")
        #endif
        let records = Records()
        let written = expectation(description: "a stall stack")
        written.assertForOverFulfill = false
        let sink: @Sendable ([String: Any]) -> Void = { record in
            records.add(record)
            written.fulfill()
        }
        let sampler = PerfStackSampler(sink: sink, phase: { "test" })
        sampler.start()
        defer { sampler.stop() }
        RunLoop.main.run(until: Date().addingTimeInterval(0.05))

        XCTAssertGreaterThan(Self.spinMainThread(seconds: 0.8), 0)
        wait(for: [written], timeout: 5)

        let stall = try XCTUnwrap(records.stalls.last)
        XCTAssertEqual(stall["phase"] as? String, "test")
        XCTAssertGreaterThanOrEqual(stall["ms"] as? Double ?? 0, 750)
        XCTAssertGreaterThanOrEqual(stall["samples"] as? Int ?? 0, 3)
        let stack = try XCTUnwrap(stall["stack"] as? [String])
        let hot = try XCTUnwrap(stall["hot"] as? [String])
        XCTAssertTrue(stack.contains { $0.contains("spinMainThread") }, "\(stack)")
        XCTAssertTrue(hot.contains { $0.contains("spinMainThread") }, "\(hot)")
        let leaves = try XCTUnwrap(stall["leaves"] as? [String])
        XCTAssertTrue(leaves.contains { $0.contains("spinMainThread") }, "\(leaves)")
    }

    func testAStallThatHasNotEndedIsWrittenWhileItLasts() throws {
        #if !arch(arm64)
            throw XCTSkip("stacks are sampled on arm64 only")
        #endif
        let records = Records()
        let sampler = PerfStackSampler(sink: { records.add($0) }, phase: { "test" })
        sampler.start()
        defer { sampler.stop() }
        RunLoop.main.run(until: Date().addingTimeInterval(0.05))

        XCTAssertGreaterThan(Self.spinMainThread(seconds: 3.5), 0)
        // Still inside the stall: the run loop has not run since, so only the ongoing record can be there.
        let stall = try XCTUnwrap(records.stalls.first, "nothing written during the stall")
        XCTAssertEqual(stall["ongoing"] as? Bool, true)
        XCTAssertGreaterThanOrEqual(stall["ms"] as? Double ?? 0, 3000)
        let hot = try XCTUnwrap(stall["hot"] as? [String])
        XCTAssertTrue(hot.contains { $0.contains("spinMainThread") }, "\(hot)")
    }

    /// Keeps the main thread busy without waiting for events.
    @inline(never)
    private static func spinMainThread(seconds: Double) -> Int {
        let end = Date().addingTimeInterval(seconds)
        var turns = 0
        while Date() < end { turns &+= 1 }
        return turns
    }
}
