import Foundation

/// Plays a fake-piano script on a thread of its own with absolute deadlines.
///
/// Notes are sent from that thread, never from the main thread or the shared task pool: a busy main thread
/// (UI-test snapshots, score rendering) or a stalled pool must not delay them, or the app receives a note
/// late and grades it against the next one (A14b, A39). Only the `start`/`pause`/`resume` steps, which a
/// player does on screen, go through `control`; later steps follow the moment `start` returned, like a
/// player counting from the count-in.
public final class FakeScriptRunner: @unchecked Sendable {
    private let lock = NSLock()
    private var cancelled = false

    /// The longest single sleep, so a cancel is seen soon.
    private static let slice = Duration.milliseconds(50)

    public init() {}

    public var isCancelled: Bool { lock.withLock { cancelled } }

    /// Stops the script. Waits for a send in progress, so nothing is sent once this returns.
    public func cancel() {
        lock.withLock { cancelled = true }
    }

    /// Runs `script` on a new user-interactive thread; `finished` is called on it once the script ends or is
    /// cancelled.
    public func start(
        _ script: FakePianoScript,
        send: @escaping @Sendable (FakePianoScript.Action) -> Void,
        control: @escaping @Sendable (FakePianoScript.Action) -> Void,
        finished: @escaping @Sendable () -> Void = {}
    ) {
        let thread = Thread { [self] in
            run(script, send: send, control: control)
            finished()
        }
        thread.name = "Fake piano script"
        thread.qualityOfService = .userInteractive
        thread.start()
    }

    /// Runs `script` on the calling thread until it ends or is cancelled. `send` is called for note steps,
    /// `control` for the other steps.
    public func run(
        _ script: FakePianoScript,
        send: @Sendable (FakePianoScript.Action) -> Void,
        control: @Sendable (FakePianoScript.Action) -> Void
    ) {
        let clock = ContinuousClock()
        var begin = clock.now
        for step in script.steps {
            guard sleep(until: begin.advanced(by: .milliseconds(step.atMs)), clock: clock) else { return }
            switch step.action {
            case .start, .pause, .resume:
                control(step.action)
                if case .start = step.action { begin = clock.now.advanced(by: .milliseconds(-step.atMs)) }
            case .noteOn, .noteOff:
                let sent = lock.withLock {
                    guard !cancelled else { return false }
                    send(step.action)
                    return true
                }
                guard sent else { return }
            }
        }
    }

    /// Sleeps until `deadline` in short slices; false once cancelled.
    private func sleep(until deadline: ContinuousClock.Instant, clock: ContinuousClock) -> Bool {
        while !isCancelled {
            let left = deadline - clock.now
            guard left > .zero else { return true }
            let nap = min(left, Self.slice)
            Thread.sleep(forTimeInterval: Double(nap.components.seconds) + Double(nap.components.attoseconds) / 1e18)
        }
        return false
    }
}
