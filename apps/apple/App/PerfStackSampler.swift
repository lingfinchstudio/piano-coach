import Darwin
import Foundation
import os

/// Where the main thread is during a long stall, for the benchmark (`PerfProbe`, on only when it is): once the main
/// thread has been busy for `threshold` without waiting for events, its stack is sampled every `interval`; when the
/// stall ends, one `stallStack` record gives the frames most samples share (`hot`, most shared and nearest the leaf
/// first), the frames most samples were in near their leaf (`leaves`: where the time went, past the shared callers)
/// and one sample in full (`stack`, leaf first). A stall still going after `ongoing` is also written once while
/// it lasts (`"ongoing": true`), so a main thread that hangs for good is caught too. Stacks are walked through frame
/// pointers, on arm64 only (the CI simulators and Apple silicon Macs); elsewhere nothing is sampled.
///
/// The main thread is suspended only to copy its return addresses into a buffer made in advance: nothing that
/// allocates or takes a lock runs meanwhile, as the main thread may hold the malloc or a runtime lock.
final class PerfStackSampler: @unchecked Sendable {
    static let shared = PerfStackSampler(sink: { record in PerfProbe.record(record) }, phase: { PerfProbe.phase })

    static let threshold: UInt64 = 250_000_000
    static let interval: UInt64 = 50_000_000
    static let maxDepth = 96
    static let maxSamples = 200
    /// `hot` and `leaves` keep this many frames; a frame within `leafDepth` of a sample's leaf counts toward `leaves`.
    static let hotFrames = 80
    static let leafFrames = 25
    static let leafDepth = 10
    /// A stall still going after this is reported once while it lasts (`ongoing`), in case it never ends.
    static let ongoing: UInt64 = 3_000_000_000

    private let sink: @Sendable ([String: Any]) -> Void
    private let phase: @Sendable () -> String
    private let queue = DispatchQueue(label: "Perf stacks", qos: .userInitiated)
    /// When the main thread last stopped waiting for events; nil while it waits.
    private let busySince = OSAllocatedUnfairLock<UInt64?>(initialState: nil)
    private let buffer = UnsafeMutablePointer<UInt>.allocate(capacity: maxDepth)
    private var thread: thread_act_t = 0
    private var stackTop: UInt = 0
    private var observer: CFRunLoopObserver?
    private var timer: DispatchSourceTimer?
    // On `queue`: the samples of the stall that began at `sampledStall`.
    private var samples: [[UInt]] = []
    private var sampledStall: UInt64 = 0
    private var lastSample: UInt64 = 0
    private var reportedOngoing = false

    init(sink: @escaping @Sendable ([String: Any]) -> Void, phase: @escaping @Sendable () -> String) {
        self.sink = sink
        self.phase = phase
    }

    deinit {
        buffer.deallocate()
    }

    /// Starts watching the main thread; called on it.
    @MainActor func start() {
        guard observer == nil else { return }
        thread = pthread_mach_thread_np(pthread_self())
        stackTop = UInt(bitPattern: pthread_get_stackaddr_np(pthread_self()))
        busySince.withLock { $0 = Self.clock() }
        let activities = CFRunLoopActivity.afterWaiting.rawValue | CFRunLoopActivity.beforeWaiting.rawValue
        let observer = CFRunLoopObserverCreateWithHandler(nil, activities, true, 0) { [self] _, activity in
            let now = Self.clock()
            if activity == .afterWaiting {
                busySince.withLock { $0 = now }
                return
            }
            let since = busySince.withLock { since in
                defer { since = nil }
                return since
            }
            guard let since, now > since, now - since >= Self.threshold else { return }
            let ms = Double(now - since) / 1_000_000
            queue.async { [self] in flush(stall: since, ms: ms) }
        }
        CFRunLoopAddObserver(CFRunLoopGetMain(), observer, .commonModes)
        self.observer = observer
        let timer = DispatchSource.makeTimerSource(queue: queue)
        timer.schedule(deadline: .now(), repeating: .milliseconds(20))
        // @Sendable keeps the handler off the main actor; it runs on `queue`, where an isolation check would trap.
        timer.setEventHandler { @Sendable [self] in tick() }
        timer.resume()
        self.timer = timer
    }

    @MainActor func stop() {
        if let observer { CFRunLoopRemoveObserver(CFRunLoopGetMain(), observer, .commonModes) }
        observer = nil
        timer?.cancel()
        timer = nil
    }

    private func tick() {
        let now = Self.clock()
        guard let since = busySince.withLock({ $0 }), now > since, now - since >= Self.threshold else { return }
        if since != sampledStall {
            samples = []
            sampledStall = since
            lastSample = 0
            reportedOngoing = false
        }
        guard samples.count < Self.maxSamples, now - lastSample >= Self.interval else { return }
        lastSample = now
        if let trace = sample() { samples.append(trace) }
        // A main thread that never returns to its run loop never ends its stall: say where it is so far.
        if !reportedOngoing, now - since >= Self.ongoing, !samples.isEmpty {
            reportedOngoing = true
            write(samples, ms: Double(now - since) / 1_000_000, ongoing: true)
        }
    }

    /// The stall that began at `stall` ended after `ms`: its samples are written as one record.
    private func flush(stall: UInt64, ms: Double) {
        guard stall == sampledStall, !samples.isEmpty else { return }
        let samples = samples
        self.samples = []
        sampledStall = 0
        write(samples, ms: ms, ongoing: false)
    }

    private func write(_ samples: [[UInt]], ms: Double, ongoing: Bool) {
        let stacks = samples.map { trace in trace.enumerated().map { Self.symbol($0.element, leaf: $0.offset == 0) } }
        var counts: [String: Int] = [:]
        var depths: [String: Int] = [:]
        var near: [String: Int] = [:]
        for stack in stacks {
            for frame in Set(stack.prefix(Self.leafDepth)) { near[frame, default: 0] += 1 }
            for (depth, frame) in stack.enumerated() where depth < depths[frame, default: .max] {
                depths[frame] = depth
            }
            for frame in Set(stack) { counts[frame, default: 0] += 1 }
        }
        let hot = counts.sorted { a, b in
            a.value != b.value ? a.value > b.value : depths[a.key, default: 0] < depths[b.key, default: 0]
        }
        sink([
            "metric": "stallStack", "phase": phase(), "ms": ms, "samples": stacks.count, "ongoing": ongoing,
            "hot": hot.prefix(Self.hotFrames).map { "\($0.value) \($0.key)" },
            "leaves": near.sorted { $0.value > $1.value }.prefix(Self.leafFrames).map { "\($0.value) \($0.key)" },
            "stack": Array(stacks[stacks.count / 2].prefix(48)),
        ])
    }

    /// The main thread's return addresses, leaf first.
    private func sample() -> [UInt]? {
        #if arch(arm64)
            let thread = thread
            let top = stackTop
            let buffer = buffer
            let capacity = Self.maxDepth
            guard thread != 0, thread_suspend(thread) == KERN_SUCCESS else { return nil }
            // From here to the resume: no allocation, no locks.
            var state = arm_thread_state64_t()
            var count = mach_msg_type_number_t(MemoryLayout<arm_thread_state64_t>.size / MemoryLayout<natural_t>.size)
            let status = withUnsafeMutablePointer(to: &state) { pointer in
                pointer.withMemoryRebound(to: natural_t.self, capacity: Int(count)) {
                    thread_get_state(thread, thread_state_flavor_t(ARM_THREAD_STATE64), $0, &count)
                }
            }
            var depth = 0
            if status == KERN_SUCCESS {
                buffer[0] = UInt(state.__pc)
                depth = 1
                // Each frame record is above the last, between the stack pointer and the top of the stack.
                var low = UInt(state.__sp)
                var frame = UInt(state.__fp)
                while depth < capacity, frame >= low, frame & 7 == 0, top > 16, frame < top - 16 {
                    let record = UnsafePointer<UInt>(bitPattern: frame)!
                    let next = record[0]
                    let returnAddress = record[1]
                    guard returnAddress != 0 else { break }
                    buffer[depth] = returnAddress
                    depth += 1
                    low = frame + 16
                    frame = next
                }
            }
            thread_resume(thread)
            return depth > 0 ? Array(UnsafeBufferPointer(start: buffer, count: depth)) : nil
        #else
            return nil
        #endif
    }

    /// "image symbol" for a code address; a return address is looked up just before it, inside its call.
    private static func symbol(_ address: UInt, leaf: Bool) -> String {
        let pc = leaf || address == 0 ? address : address - 1
        var info = Dl_info()
        guard dladdr(UnsafeRawPointer(bitPattern: pc), &info) != 0 else {
            return String(format: "0x%lx", pc)
        }
        let image = info.dli_fname.map { (String(cString: $0) as NSString).lastPathComponent } ?? "?"
        guard let name = info.dli_sname else {
            return "\(image) +0x\(String(pc &- UInt(bitPattern: info.dli_fbase), radix: 16))"
        }
        return "\(image) \(demangle(String(cString: name)).prefix(200))"
    }

    private typealias Text = UnsafeMutablePointer<CChar>
    private typealias Demangler = @convention(c) (UnsafePointer<CChar>?, Int, Text?, OpaquePointer?, UInt32) -> Text?

    /// The Swift runtime's `swift_demangle` (name, length, buffer, buffer size, flags), looked up once.
    private nonisolated(unsafe) static let demangler: Demangler? = {
        guard let symbol = dlsym(UnsafeMutableRawPointer(bitPattern: -2), "swift_demangle") else { return nil }
        return unsafeBitCast(symbol, to: Demangler.self)
    }()

    private static func demangle(_ name: String) -> String {
        guard name.hasPrefix("$s") || name.hasPrefix("_$s"), let demangler else { return name }
        let readable = name.withCString { demangler($0, strlen($0), nil, nil, 0) }
        guard let readable else { return name }
        defer { free(readable) }
        return String(cString: readable)
    }

    private static func clock() -> UInt64 { DispatchTime.now().uptimeNanoseconds }
}
