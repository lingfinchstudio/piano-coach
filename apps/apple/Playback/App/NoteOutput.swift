import AVFoundation
import InputCore
import Observation
import PlaybackCore
import Practice

/// Where demo notes and on-screen keyboard notes sound: the device speaker or the piano over MIDI.
@MainActor
protocol NoteOutput: AnyObject {
    /// Makes the output ready to sound. `false` means it can't, with the reason in the UI.
    func prepare() -> Bool
    func noteOn(pitch: UInt8, velocity: UInt8)
    func noteOff(pitch: UInt8)
    /// Sustain pedal (CC64) down or up, from the score's pedal marks.
    func sustain(_ down: Bool)
    func allNotesOff()
    /// Called after the demo released its own notes (pause, stop, end, switching output): a piano is
    /// also sent all notes off (CC123) in case a note-off was lost. The speaker has nothing more to do,
    /// so on-screen keyboard notes keep sounding.
    func endDemo()
}

/// Which piano sound the speaker plays.
enum PianoSound: Equatable, Sendable {
    /// `GrandPiano/GrandPiano.sf2`: trimmed Salamander Grand Piano V3 (CC BY 3.0), built by
    /// `SoundFont/salamander_sf2.py`.
    case grand
    /// `PianoSound/Piano.sf2`: the CC0 FreePats "Upright Piano KW" fetched by `SoundFont/fetch-soundfont.sh`,
    /// kept as the fallback.
    case upright
    /// The sampler's built-in tone, when neither SoundFont loads.
    case defaultTone

    /// The bundled SoundFonts, best first.
    static func bundled(in bundle: Bundle = .main) -> [(PianoSound, URL?)] {
        [
            (.grand, bundle.url(forResource: "GrandPiano", withExtension: "sf2", subdirectory: "GrandPiano")),
            (.upright, bundle.url(forResource: "Piano", withExtension: "sf2", subdirectory: "PianoSound")),
        ]
    }

    /// Loads the first of [candidates] that [sampler] accepts. The warning says why a better sound
    /// isn't used; `nil` when the first one loaded. Reading a SoundFont takes up to seconds, so the app calls this
    /// off the main thread.
    static func load(
        into sampler: AVAudioUnitSampler,
        candidates: [(PianoSound, URL?)] = bundled()
    ) -> (sound: PianoSound, warning: String?) {
        var failed = false
        for (sound, url) in candidates {
            guard let url else {
                failed = true
                continue
            }
            do {
                try sampler.loadSoundBankInstrument(
                    at: url,
                    program: 0,
                    bankMSB: UInt8(kAUSampler_DefaultMelodicBankMSB),
                    bankLSB: UInt8(kAUSampler_DefaultBankLSB)
                )
                let warning =
                    failed
                    ? String(localized: "The grand piano sound could not be loaded; using the upright piano.")
                    : nil
                return (sound, warning)
            } catch {
                failed = true
            }
        }
        return (.defaultTone, String(localized: "The piano sound could not be loaded; using the default tone."))
    }
}

/// AVAudioEngine + AVAudioUnitSampler playing the grand piano (`PianoSound.grand`), else the upright,
/// else the sampler's built-in tone; the reason is shown when the grand isn't used. One for the app (`shared`),
/// made on first use: each one starts its own engine and reads the ~30 MB SoundFont, and a screen's `@State`
/// default would make one every time SwiftUI re-creates that screen's struct.
///
/// The SoundFont is read off the main thread into a second sampler; it took the main thread 1–2.4 s when a score
/// first opened. Until it is in, notes sound in the sampler's built-in tone; then the loaded sampler takes over.
@MainActor
@Observable
final class SamplerOutput: NoteOutput {
    static let shared = SamplerOutput()

    /// Why the speaker can't play, shown in the UI; `nil` when sound works.
    private(set) var lastError: String?
    /// Why the grand piano sound isn't used; `nil` when it loaded.
    private(set) var soundWarning: String?
    /// The sound that loaded; `.defaultTone` while the SoundFont is still read.
    private(set) var sound: PianoSound = .defaultTone
    @ObservationIgnored private let engine = AVAudioEngine()
    @ObservationIgnored private var sampler = AVAudioUnitSampler()
    @ObservationIgnored private var started = false
    @ObservationIgnored private var sounding: Set<UInt8> = []
    /// The sustain pedal as last sent, so the loaded sampler takes it over.
    @ObservationIgnored private var pedalDown = false
    @ObservationIgnored private var loading: Task<Void, Never>?

    /// A sampler in the engine that the loading task reads the SoundFont into; nothing plays it until then.
    private struct Unplayed: @unchecked Sendable {
        let sampler: AVAudioUnitSampler
    }

    init(candidates: [(PianoSound, URL?)] = PianoSound.bundled()) {
        engine.attach(sampler)
        engine.connect(sampler, to: engine.mainMixerNode, format: nil)
        let next = Unplayed(sampler: AVAudioUnitSampler())
        engine.attach(next.sampler)
        engine.connect(next.sampler, to: engine.mainMixerNode, format: nil)
        loading = Task { [weak self] in
            let loaded = await Task.detached(priority: .userInitiated) {
                PianoSound.load(into: next.sampler, candidates: candidates)
            }.value
            self?.install(next.sampler, loaded)
        }
    }

    /// Returns once the SoundFont is read and its sampler plays the notes.
    func soundLoaded() async {
        await loading?.value
    }

    /// Notes from now on sound in `next`, with the pedal as it is; the built-in tone's notes are let go.
    private func install(_ next: AVAudioUnitSampler, _ loaded: (sound: PianoSound, warning: String?)) {
        let old = sampler
        old.sendController(64, withValue: 0, onChannel: 0)
        for pitch in sounding {
            old.stopNote(pitch, onChannel: 0)
        }
        sounding.removeAll()
        sampler = next
        if pedalDown {
            next.sendController(64, withValue: 127, onChannel: 0)
        }
        engine.detach(old)
        sound = loaded.sound
        soundWarning = loaded.warning
        loading = nil
    }

    func prepare() -> Bool {
        startIfNeeded()
        return started
    }

    private func startIfNeeded() {
        guard !started else {
            return
        }
        do {
            #if os(iOS)
                try AVAudioSession.sharedInstance().setCategory(.playback, mode: .default)
                try AVAudioSession.sharedInstance().setActive(true)
            #endif
            try engine.start()
            started = true
            lastError = nil
        } catch {
            started = false
            lastError = String(localized: "Sound is unavailable: \(error.localizedDescription)")
        }
    }

    /// Releases everything and stops the engine (the app went to the background); the next note restarts it.
    func suspend() {
        allNotesOff()
        guard started else { return }
        engine.stop()
        started = false
        #if os(iOS)
            try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation)
        #endif
    }

    func noteOn(pitch: UInt8, velocity: UInt8) {
        startIfNeeded()
        sampler.startNote(pitch, withVelocity: velocity, onChannel: 0)
        sounding.insert(pitch)
    }

    func noteOff(pitch: UInt8) {
        sampler.stopNote(pitch, onChannel: 0)
        sounding.remove(pitch)
    }

    func sustain(_ down: Bool) {
        pedalDown = down
        sampler.sendController(64, withValue: down ? 127 : 0, onChannel: 0)
    }

    func allNotesOff() {
        sustain(false)
        for pitch in sounding {
            sampler.stopNote(pitch, onChannel: 0)
        }
        sounding.removeAll()
    }

    func endDemo() {}
}

/// Sends notes to the connected piano, so the FP-10 itself plays the demo. One per demo run on that
/// piano; its first failure is kept (a later successful send does not clear it), and pianos whose
/// notes could not be released stay in `MIDIManager.health`. Letting go of the piano
/// (`MIDIManager.cleanUp`) retires the run at once: its held notes are released and nothing more
/// reaches the piano, even before the demo itself pauses.
@MainActor
@Observable
final class MIDIDeviceOutput: NoteOutput {
    @ObservationIgnored private let midi: MIDIManager
    @ObservationIgnored private let run: PianoRun?
    let destination: MIDIEndpointInfo
    /// Why sending to the piano failed during this run; `nil` while everything was sent.
    private(set) var failure: String?

    init(midi: MIDIManager, destination: MIDIEndpointInfo) {
        self.midi = midi
        self.destination = destination
        run = midi.startRun(on: destination)
        run?.onFailure = { [weak self] error in self?.failure = error }
    }

    func prepare() -> Bool {
        guard let run, !run.isRetired else { return false }
        return midi.destinations.contains { $0.id == destination.id }
    }

    func noteOn(pitch: UInt8, velocity: UInt8) {
        run?.noteOn(pitch, velocity: velocity)
    }

    func noteOff(pitch: UInt8) {
        run?.noteOff(pitch)
    }

    func sustain(_ down: Bool) {
        run?.sustain(down)
    }

    func allNotesOff() {
        run?.allNotesOff()
    }

    func endDemo() {
        allNotesOff()
    }
}

/// The sampler also sounds the count-in and metronome clicks (R14.6).
extension SamplerOutput: ClickOutput {}
/// A click output that can never sound, for UI tests of a click-audio failure (R14):
/// `-uiTestFailClickAudio YES`.
@MainActor
final class FailingClickOutput: ClickOutput {
    static let enabledKey = "uiTestFailClickAudio"
    static let shared = FailingClickOutput()

    let lastError: String? = "Sound is unavailable: test audio failure."

    func prepare() -> Bool { false }
    func noteOn(pitch: UInt8, velocity: UInt8) {}
    func noteOff(pitch: UInt8) {}
}
