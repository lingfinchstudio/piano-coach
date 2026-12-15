import Darwin
import Foundation
import os

/// Timings for the performance benchmark (`PerfBenchmarkUITests`, the CI perf job). Off unless the launch
/// environment sets `PERF_PROBE_OUT` to a file; then every measurement is appended to it as one JSON line, written
/// off the main thread. Each call is a single check of `enabled` when it is off.
///
/// Phases name what the app is doing (launch, open, zoom, scroll, practice, demo), so a main-thread stall or the
/// peak memory is attributed to the work that caused it.
final class PerfProbe: @unchecked Sendable {
    static let shared = PerfProbe(path: ProcessInfo.processInfo.environment["PERF_PROBE_OUT"])
    static var enabled: Bool { shared.output != nil }

    private struct State {
        var phase = "launch"
        var phaseStall = 0.0
        var phasePeak: UInt64 = 0
        var firstFrame = false
        /// A layout being made: its start, and whether its pages are now on screen to be drawn.
        var layout: (kind: String, start: UInt64, armed: Bool)?
        var arrivals: [UInt64] = []
        var demoStart: UInt64?
        var demoLead = 0.0
    }

    private let output: FileHandle?
    private let queue = DispatchQueue(label: "Perf probe", qos: .utility)
    private let state = OSAllocatedUnfairLock(initialState: State())
    private var busySince: UInt64 = 0
    private var observer: CFRunLoopObserver?
    private var sampler: DispatchSourceTimer?
    private let pid = ProcessInfo.processInfo.processIdentifier

    private init(path: String?) {
        guard let path, !path.isEmpty else {
            output = nil
            return
        }
        if !FileManager.default.fileExists(atPath: path) {
            FileManager.default.createFile(atPath: path, contents: nil)
        }
        output = FileHandle(forWritingAtPath: path)
        _ = try? output?.seekToEnd()
    }

    /// Starts watching the main thread and memory; called once, as the app starts.
    @MainActor static func start() {
        guard enabled else { return }
        shared.watch()
    }

    // MARK: - Events

    /// The first frame of the first screen: the cold start, from the process start.
    @MainActor static func firstFrame() {
        guard enabled else { return }
        let first = shared.state.withLock { state in
            defer { state.firstFrame = true }
            return !state.firstFrame
        }
        guard first, let start = processStart() else { return }
        // After this frame is committed.
        DispatchQueue.main.async {
            let now = Date().timeIntervalSince1970
            shared.write(["metric": "coldStart", "ms": (now - start) * 1000])
            shared.enter("browse")
        }
    }

    /// A score layout starts: `open` (its first) or `zoom` (a new width).
    static func layoutStarted(_ kind: String, score: String) {
        guard enabled else { return }
        let now = clock()
        // A layout restarted before it was drawn (the view width settling) is timed from its first start.
        let restarted = shared.state.withLock { state -> Bool in
            if let layout = state.layout, layout.kind == kind {
                state.layout?.armed = false
                return true
            }
            state.layout = (kind, now, false)
            return false
        }
        if !restarted { shared.enter("\(kind):\(score)") }
    }

    /// The layout is on screen: the next page drawn is its first.
    static func layoutShown() {
        guard enabled else { return }
        shared.state.withLock { state in state.layout?.armed = true }
    }

    /// A page of notation was drawn.
    static func pageDrawn() {
        guard enabled else { return }
        let now = clock()
        let done = shared.state.withLock { state -> (String, UInt64)? in
            guard let layout = state.layout, layout.armed else { return nil }
            state.layout = nil
            return (layout.kind, layout.start)
        }
        guard let (kind, start) = done else { return }
        shared.write(["metric": kind, "ms": ms(now - start)])
        shared.enter("practice")
    }

    /// Parts of a score load in the engine, in milliseconds.
    static func engine(_ kind: String, parts: [String: Double]) {
        guard enabled else { return }
        var record: [String: Any] = ["metric": "engine", "kind": kind]
        for (key, value) in parts { record[key] = value }
        shared.write(record)
    }

    /// A note-on arrived from CoreMIDI (any thread).
    static func noteArrived() {
        guard enabled else { return }
        let now = clock()
        shared.state.withLock { $0.arrivals.append(now) }
    }

    /// The practice highlight was drawn: the feedback of every note that arrived before it. Notes with no change
    /// to show for half a second are dropped rather than timed to a later one.
    static func feedbackDrawn() {
        guard enabled else { return }
        let now = clock()
        let arrivals = shared.state.withLock { state in
            defer { state.arrivals = [] }
            return state.arrivals
        }
        for arrival in arrivals where ms(now - arrival) < 500 {
            shared.write(["metric": "noteFeedback", "ms": ms(now - arrival)])
        }
    }

    /// Listen was pressed.
    static func demoRequested() {
        guard enabled else { return }
        let now = clock()
        shared.state.withLock { $0.demoStart = now }
        shared.enter("demo")
    }

    /// The demo sent a note; the first after Listen, less `leadMs` of music before it (a rest), is the start.
    static func demoNote(leadMs: Double) {
        guard enabled else { return }
        let now = clock()
        let start = shared.state.withLock { state in
            defer { state.demoStart = nil }
            return state.demoStart
        }
        guard let start else { return }
        shared.write(["metric": "demoStart", "ms": max(0, ms(now - start) - leadMs), "leadMs": leadMs])
        shared.enter("demoPlaying")
    }

    /// The player is dragging the score (a page turn), or let go.
    static func scrolling(_ active: Bool) {
        enter(active ? "scroll" : "practice")
    }

    /// The app moves on to `phase`; the finished phase's longest stall and peak memory are written.
    static func enter(_ phase: String) {
        guard enabled else { return }
        shared.enter(phase)
    }

    // MARK: - Recording

    private func enter(_ phase: String) {
        let finished = state.withLock { state -> (String, Double, UInt64) in
            defer {
                state.phase = phase
                state.phaseStall = 0
                state.phasePeak = 0
            }
            return (state.phase, state.phaseStall, state.phasePeak)
        }
        write([
            "metric": "phase", "phase": finished.0, "maxStallMs": finished.1,
            "peakMB": Double(finished.2) / 1_048_576,
        ])
    }

    /// Not main-actor isolated: the sampler's handler runs on `queue`, and a closure isolated to the main actor
    /// would trap there under Swift 6. The run-loop observer is added to the main run loop, so it runs on main.
    private func watch() {
        let activities = CFRunLoopActivity.afterWaiting.rawValue | CFRunLoopActivity.beforeWaiting.rawValue
        busySince = Self.clock()
        let observer = CFRunLoopObserverCreateWithHandler(nil, activities, true, 0) { [self] _, activity in
            let now = Self.clock()
            if activity == .afterWaiting {
                busySince = now
            } else {
                stalled(Self.ms(now - busySince))
            }
        }
        CFRunLoopAddObserver(CFRunLoopGetMain(), observer, .commonModes)
        self.observer = observer
        let sampler = DispatchSource.makeTimerSource(queue: queue)
        sampler.schedule(deadline: .now(), repeating: .milliseconds(20))
        sampler.setEventHandler { [self] in
            guard let footprint = Self.footprint() else { return }
            state.withLock { state in state.phasePeak = max(state.phasePeak, footprint) }
        }
        sampler.resume()
        self.sampler = sampler
    }

    /// The main thread was busy for `busy` ms without waiting for events: no frame was drawn meanwhile.
    private func stalled(_ busy: Double) {
        let phase = state.withLock { state -> String? in
            state.phaseStall = max(state.phaseStall, busy)
            return busy >= 50 ? state.phase : nil
        }
        if let phase {
            write(["metric": "stall", "phase": phase, "ms": busy])
        }
    }

    private func write(_ record: [String: Any]) {
        guard let output else { return }
        var record = record
        record["pid"] = Int(pid)
        record["t"] = Date().timeIntervalSince1970
        queue.async {
            guard var line = try? JSONSerialization.data(withJSONObject: record, options: [.sortedKeys]) else {
                return
            }
            line.append(0x0A)
            try? output.write(contentsOf: line)
        }
    }

    // MARK: - Clocks and memory

    private static func clock() -> UInt64 { DispatchTime.now().uptimeNanoseconds }
    private static func ms(_ nanoseconds: UInt64) -> Double { Double(nanoseconds) / 1_000_000 }

    /// When the process started, in seconds since 1970.
    private static func processStart() -> Double? {
        var info = kinfo_proc()
        var size = MemoryLayout<kinfo_proc>.stride
        var name: [Int32] = [CTL_KERN, KERN_PROC, KERN_PROC_PID, getpid()]
        guard sysctl(&name, 4, &info, &size, nil, 0) == 0 else { return nil }
        let start = info.kp_proc.p_un.__p_starttime
        return Double(start.tv_sec) + Double(start.tv_usec) / 1_000_000
    }

    /// The app's memory footprint (what iOS counts against its limit), in bytes.
    private static func footprint() -> UInt64? {
        var info = task_vm_info_data_t()
        var count = mach_msg_type_number_t(MemoryLayout<task_vm_info_data_t>.size / MemoryLayout<natural_t>.size)
        let result = withUnsafeMutablePointer(to: &info) { pointer in
            pointer.withMemoryRebound(to: integer_t.self, capacity: Int(count)) {
                task_info(mach_task_self_, task_flavor_t(TASK_VM_INFO), $0, &count)
            }
        }
        return result == KERN_SUCCESS ? info.phys_footprint : nil
    }
}
