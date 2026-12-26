import Darwin

import Foundation

import QuartzCore

/// Timings for the performance benchmark (`PerfBenchmarkUITests`, the CI perf job). Off unless the launch
/// environment sets `PERF_PROBE_OUT` to a file; then every measurement is appended to it as one JSON line, written
/// off the main thread. Each call is a single check of `enabled` when it is off.
///
/// Phases name what the app is doing (launch, open, zoom, scroll, practice, demo), so a main-thread stall or the
/// peak memory is attributed to the work that caused it.
///
/// A "drawn" time ends at the first display refresh after the frame that draws it: a layout's at a page of that
/// very engraving, a note's at the frame that shows what that note changed. A note whose change is never drawn,
/// or that changes nothing on screen, is written as missing (`noteFeedbackMissing`), never left out or timed to
/// another frame.
import os

/// The target of a one-shot display link (which retains it): calls back once, at the first refresh.
final class PerfProbe: @unchecked Sendable {
    static let shared = PerfProbe(path: ProcessInfo.processInfo.environment["PERF_PROBE_OUT"])
    static var enabled: Bool { shared.output != nil }

    private struct State {
        var phase = "launch"
        var phaseStall = 0.0
        var phasePeak: UInt64 = 0
        var firstFrame = false
        /// A layout being made: its start, and once it is on screen the ids of its pages.
        var layout: (kind: String, start: UInt64, pages: Set<UUID>?)?
        var nextNote = 0
        /// Note-ons (by sequence number) not graded yet, and the one being graded.
        var arrived: [Int: UInt64] = [:]
        var grading: Int?
        /// When the note being graded reached the main thread.
        var gradingStart: UInt64 = 0
        /// Graded notes waiting for the frame that shows their change.
        var shown: [Shown] = []
        var demoStart: UInt64?
        var demoLead = 0.0
    }

    /// A graded note waiting for its frame, with when it was graded, for the parts of its time.
    private struct Shown {
        let note: Int
        let arrival: UInt64
        let change: NoteChange
        /// Its grading started (the main thread took it) and ended.
        let gradeStart: UInt64
        var gradeEnd: UInt64?
    }

    /// The parts of a note's time, in order; they add up to its `ms`: the hop to the main thread, grading, the
    /// app's update until the overlay's renderer runs, then until the display refresh after that frame.
    static func noteParts(arrival: UInt64, gradeStart: UInt64, gradeEnd: UInt64, drawn: UInt64, presented: UInt64)
        -> [String: Double]
    {
        // Clamped so a part never goes negative, even if the clock readings were taken out of order.
        let gradeStart = max(arrival, gradeStart)
        let gradeEnd = max(gradeStart, gradeEnd)
        let drawn = max(gradeEnd, drawn)
        let presented = max(drawn, presented)
        return [
            "hopMs": ms(gradeStart - arrival), "gradeMs": ms(gradeEnd - gradeStart), "updateMs": ms(drawn - gradeEnd),
            "presentMs": ms(presented - drawn),
        ]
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
                state.layout?.pages = nil
                return true
            }
            state.layout = (kind, now, nil)
            return false
        }
        if !restarted { shared.enter("\(kind):\(score)") }
    }

    /// The layout with these pages is on screen: the first of them drawn ends it.
    static func layoutShown(pages: [UUID]) {
        guard enabled else { return }
        shared.state.withLock { state in state.layout?.pages = Set(pages) }
    }

    /// A page of notation was drawn (in its canvas's renderer).
    static func pageDrawn(_ page: UUID) {
        guard enabled else { return }
        let done = shared.state.withLock { state -> (String, UInt64)? in
            guard let layout = state.layout, layout.pages?.contains(page) == true else { return nil }
            state.layout = nil
            return (layout.kind, layout.start)
        }
        guard let (kind, start) = done else { return }
        afterFrame { now in
            shared.write(["metric": kind, "ms": ms(now - start)])
            shared.enter("practice")
        }
    }

    /// Parts of a score load in the engine, in milliseconds.
    static func engine(_ kind: String, parts: [String: Double]) {
        guard enabled else { return }
        var record: [String: Any] = ["metric": "engine", "kind": kind]
        for (key, value) in parts { record[key] = value }
        shared.write(record)
    }

    /// What grading a note changed on screen.
    enum NoteChange: Sendable {
        /// These notes of the current event turned green.
        case matched(Set<String>)
        /// The cursor moved on: these notes are now the highlighted ones.
        case current(Set<String>)
        /// Nothing to time, for this reason (the session ended, tempo mode): written as excluded.
        case excluded(String)
    }

    /// A batch with a note-on arrived from CoreMIDI (any thread). Its number goes to `grading(_:_:)`.
    static func noteArrived() -> Int? {
        guard enabled else { return nil }
        let now = clock()
        let note = shared.state.withLock { state in
            defer { state.nextNote += 1 }
            state.arrived[state.nextNote] = now
            return state.nextNote
        }
        shared.write(["metric": "noteArrived", "note": note])
        shared.expire(now: now)
        return note
    }

    /// Runs the delivery of note `note` (from `noteArrived()`); the app reports what it changed with `noteShows`.
    static func grading(_ note: Int?, _ body: () -> Void) {
        guard enabled, let note else { return body() }
        let start = clock()
        shared.state.withLock { state in
            state.grading = note
            state.gradingStart = start
        }
        body()
        let end = clock()
        let ungraded = shared.state.withLock { state -> Bool in
            state.grading = nil
            for index in state.shown.indices where state.shown[index].note == note {
                state.shown[index].gradeEnd = end
            }
            return state.arrived.removeValue(forKey: note) != nil
        }
        if ungraded { shared.missing(note, "not graded") }
    }

    /// What the note being graded changed on screen.
    static func noteShows(_ change: NoteChange) {
        guard enabled else { return }
        let graded = shared.state.withLock { state -> (Int, UInt64, UInt64)? in
            guard let note = state.grading, let arrival = state.arrived.removeValue(forKey: note) else { return nil }
            return (note, arrival, state.gradingStart)
        }
        guard let (note, arrival, gradeStart) = graded else { return }
        switch change {
        case .excluded(let reason):
            shared.write(["metric": "noteFeedbackExcluded", "note": note, "reason": reason])
        case .matched(let ids) where ids.isEmpty, .current(let ids) where ids.isEmpty:
            shared.missing(note, "no visible change")
        default:
            shared.state.withLock {
                $0.shown.append(Shown(note: note, arrival: arrival, change: change, gradeStart: gradeStart))
            }
        }
    }

    /// The practice overlay of one page was drawn (in its canvas's renderer) with these notes green and these
    /// highlighted: it ends every note whose change it shows. Notes graded before such a note end with it too
    /// (`coalesced`): a chord's last note moves the cursor on before a frame shows its first notes turning green,
    /// and this frame is the first to show their effect. Their time still runs from their own arrival.
    static func feedbackDrawn(matched: Set<String>, highlighted: Set<String>) {
        guard enabled else { return }
        let drawn = clock()
        let done = shared.state.withLock { state -> [(entry: Shown, coalesced: Bool)] in
            let shows = state.shown.map { entry in
                switch entry.change {
                case .matched(let ids): !ids.isDisjoint(with: matched)
                case .current(let ids): !ids.isDisjoint(with: highlighted)
                case .excluded: false
                }
            }
            guard let last = shows.lastIndex(of: true) else { return [] }
            let done = state.shown[...last].enumerated().map { offset, entry in (entry, !shows[offset]) }
            state.shown.removeFirst(last + 1)
            return done
        }
        guard !done.isEmpty else { return }
        afterFrame { now in
            for (entry, coalesced) in done {
                var record: [String: Any] = [
                    "metric": "noteFeedback", "note": entry.note, "ms": ms(now - entry.arrival),
                ]
                // Drawn while still being graded (in the same pass): its grading ends at the draw.
                let parts = noteParts(
                    arrival: entry.arrival, gradeStart: entry.gradeStart, gradeEnd: entry.gradeEnd ?? drawn,
                    drawn: drawn, presented: now)
                for (key, value) in parts { record[key] = value }
                if coalesced { record["coalesced"] = true }
                shared.write(record)
            }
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
        expire(now: Self.clock())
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

    private func missing(_ note: Int, _ reason: String) {
        write(["metric": "noteFeedbackMissing", "note": note, "reason": reason])
    }

    /// Notes not graded or not drawn two seconds after they arrived are missing: their feedback never came.
    private func expire(now: UInt64) {
        let limit: UInt64 = 2_000_000_000
        let expired = state.withLock { state -> [Int] in
            var expired = state.arrived.filter { now > $0.value + limit && $0.key != state.grading }.map(\.key)
            for note in expired { state.arrived[note] = nil }
            let late = state.shown.filter { now > $0.arrival + limit }.map(\.note)
            state.shown.removeAll { now > $0.arrival + limit }
            expired += late
            return expired
        }
        for note in expired.sorted() { missing(note, "not drawn within 2 s") }
    }

    /// Runs `body` at the first display refresh after the frame being made now is committed, with the time.
    private static func afterFrame(_ body: @escaping @Sendable (UInt64) -> Void) {
        DispatchQueue.main.async {
            MainActor.assumeIsolated {
                let link = CADisplayLink(target: FrameWaiter(body), selector: #selector(FrameWaiter.tick(_:)))
                link.add(to: .main, forMode: .common)
            }
        }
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
        // A NaN or infinite time is written as such (the report rejects it), never dropped.
        var record = record.mapValues { value -> Any in
            if let number = value as? Double, !number.isFinite { return "non-finite" }
            return value
        }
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
private final class FrameWaiter: NSObject {
    private let body: @Sendable (UInt64) -> Void

    init(_ body: @escaping @Sendable (UInt64) -> Void) { self.body = body }

    @objc func tick(_ link: CADisplayLink) {
        link.invalidate()
        body(DispatchTime.now().uptimeNanoseconds)
    }
}
