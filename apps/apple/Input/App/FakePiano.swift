import CoreMIDI
import Foundation
import InputCore
import Observation

/// A simulated piano for testing without the FP-10 (Devices ▸ Testing, or launch with `-fakePiano YES`).
///
/// It publishes a CoreMIDI virtual source and destination, so the app finds and connects to it through
/// the same `MIDIManager` path as a real device. Scripts play note-on/off through the source; unplugging
/// removes both endpoints (a disconnect); what the app sends to the destination is recorded. Both endpoints
/// share one name, like a real piano's input and output, so the demo plays on it while it is connected.
@MainActor
@Observable
final class FakePiano {
    static let enabledKey = "fakePiano"
    static let sourceName = "Fake Piano"
    static let destinationName = "Fake Piano"
    // Fixed so a reconnect is recognised as the same device, like a real piano's unique ID.
    private static let sourceID: MIDIUniqueID = 0x4650_4E31
    private static let destinationID: MIDIUniqueID = 0x4650_4E32

    private(set) var isPlugged = false
    private(set) var playing: String?
    /// Note-on messages sent by scripts since launch.
    private(set) var sentNotes = 0
    /// Everything the app sent to the fake piano (the demo on the piano), as `MIDIDecoder.describe` entries.
    private(set) var received: [String] = []
    private(set) var error: String?
    /// The piano refuses everything the app sends (a failed output check, or a fault mid-demo).
    var failsOutput = false

    /// Script `start`/`pause`/`resume` steps, which a player would do on screen.
    @ObservationIgnored var onControl: ((FakePianoScript.Action) -> Void)?
    /// Called after the endpoints change, so device lists refresh even if a notification is late.
    @ObservationIgnored var onTopologyChange: (() -> Void)?

    @ObservationIgnored private var client = MIDIClientRef()
    @ObservationIgnored private var source = MIDIEndpointRef()
    @ObservationIgnored private var destination = MIDIEndpointRef()
    @ObservationIgnored private var runner: FakeScriptRunner?
    /// Drops destination messages from an unplugged endpoint or from callbacks that began before a clear.
    @ObservationIgnored private let recordGate = RecordGate()

    var receivedNoteOns: Int {
        received.count { $0.hasPrefix("+") }
    }

    /// What the app sent, in order: `+60` note-on, `-60` note-off, `cc123` all notes off.
    var receivedLog: String {
        received.joined(separator: " ")
    }

    func plugIn() {
        guard !isPlugged else { return }
        if client == 0 {
            let status = MIDIClientCreateWithBlock("PianoCoach Fake Piano" as CFString, &client, nil)
            guard status == noErr else {
                error = "Could not create the fake piano (\(status))."
                return
            }
        }
        let gate = recordGate
        let endpoint = gate.plugIn()
        var status = MIDISourceCreateWithProtocol(client, Self.sourceName as CFString, ._1_0, &source)
        if status == noErr {
            MIDIObjectSetIntegerProperty(source, kMIDIPropertyUniqueID, Self.sourceID)
            status = MIDIDestinationCreateWithProtocol(
                client, Self.destinationName as CFString, ._1_0, &destination
            ) { @Sendable [weak self] list, _ in
                let stamp = gate.stamp(endpoint: endpoint)
                let messages = MIDIDecoder.describe(words: MIDIManager.words(list))
                guard !messages.isEmpty else { return }
                DispatchQueue.main.async {
                    MainActor.assumeIsolated { self?.record(messages, stamp: stamp) }
                }
            }
        }
        guard status == noErr else {
            error = "Could not create the fake piano endpoints (\(status))."
            recordGate.unplug()
            disposeEndpoints()
            return
        }
        MIDIObjectSetIntegerProperty(destination, kMIDIPropertyUniqueID, Self.destinationID)
        error = nil
        isPlugged = true
        onTopologyChange?()
    }

    /// Simulates pulling the cable: both endpoints disappear.
    func unplug() {
        stop()
        recordGate.unplug()
        disposeEndpoints()
        isPlugged = false
        onTopologyChange?()
    }

    /// What `MIDIManager` reports when sending to `destination` while the output fails.
    func refusal(for destination: MIDIUniqueID) -> String? {
        guard failsOutput, isPlugged, destination == Self.destinationID else { return nil }
        return String(localized: "the fake piano refused it")
    }

    func play(_ script: FakePianoScript) {
        stop()
        guard isPlugged else {
            error = "Plug in the fake piano first."
            return
        }
        playing = script.name
        let runner = FakeScriptRunner()
        self.runner = runner
        let source = self.source
        let sent: @MainActor @Sendable (FakePianoScript.Action, OSStatus) -> Void = { [weak self] action, status in
            self?.sent(action, status: status)
        }
        let control: @MainActor @Sendable (FakePianoScript.Action) -> Void = { [weak self] action in
            guard !runner.isCancelled else { return }
            self?.onControl?(action)
        }
        let finished: @MainActor @Sendable () -> Void = { [weak self] in self?.finished(runner) }
        // Its own thread: notes are sent off the main thread and the task pool (see FakeScriptRunner). A
        // control step waits for the main thread, like a player tapping and seeing the screen respond.
        runner.start(
            script,
            send: { action in
                let status = Self.send(action.midiWords, from: source)
                DispatchQueue.main.async { MainActor.assumeIsolated { sent(action, status) } }
            },
            control: { action in
                DispatchQueue.main.sync { MainActor.assumeIsolated { control(action) } }
            },
            finished: {
                DispatchQueue.main.async { MainActor.assumeIsolated { finished() } }
            })
    }

    private func finished(_ runner: FakeScriptRunner) {
        guard self.runner === runner else { return }
        playing = nil
        self.runner = nil
    }

    func stop() {
        runner?.cancel()
        runner = nil
        playing = nil
    }

    func clearReceived() {
        recordGate.clear()
        received.removeAll()
    }

    private func record(_ messages: [String], stamp: RecordGate.Stamp) {
        guard recordGate.accepts(stamp) else { return }
        received += messages
    }

    private func sent(_ action: FakePianoScript.Action, status: OSStatus) {
        if status != noErr {
            error = "Could not send from the fake piano (\(status))."
        } else if case .noteOn = action {
            sentNotes += 1
        }
    }

    /// Called on the script's own thread; `unplug` cancels the script before disposing `source`.
    private nonisolated static func send(_ words: [UInt32], from source: MIDIEndpointRef) -> OSStatus {
        var list = MIDIEventList()
        return withUnsafeMutablePointer(to: &list) { pointer -> OSStatus in
            let packet = MIDIEventListInit(pointer, ._1_0)
            let added = words.withUnsafeBufferPointer { buffer in
                MIDIEventListAdd(
                    pointer, MemoryLayout<MIDIEventList>.size, packet, 0, buffer.count, buffer.baseAddress!)
            }
            guard added != nil else { return OSStatus(kMIDIMessageSendErr) }
            return MIDIReceivedEventList(source, pointer)
        }
    }

    private func disposeEndpoints() {
        if source != 0 { MIDIEndpointDispose(source) }
        if destination != 0 { MIDIEndpointDispose(destination) }
        source = 0
        destination = 0
    }

    /// The input of each bundled fixture in `folder` (`practice` or `tempo`), as raw MIDI. Played into
    /// the open score, not the fixture's own expected events, so this is not a fixture replay.
    static func fixtureScripts(folder: String) -> [FakePianoScript] {
        (Bundle.main.urls(forResourcesWithExtension: "json", subdirectory: folder) ?? [])
            .sorted { $0.lastPathComponent < $1.lastPathComponent }
            .compactMap { url in
                let name = "\(folder)/\(url.deletingPathExtension().lastPathComponent)"
                return (try? Data(contentsOf: url)).flatMap { try? FakePianoScript(name: name, fixtureJSON: $0) }
            }
    }
}
