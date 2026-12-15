import Practice
import ScoreCore
import SwiftUI

/// The practice settings card (docs/ux.md "Practice settings"): hands, section, wait or tempo mode, the tempo
/// presets and More (custom tempo, goal and the metronome, R14). Changes apply to the next pass. The container
/// presents More with `practiceMoreSheet(isPresented:settings:score:)`.
struct PracticeSettingsCard: View {
    @Binding var settings: PracticeSettings
    /// The laid-out score, for the section's measures and the tempo in beats per minute; `nil` while loading.
    let score: LoadedScore?
    /// More is up; the container owns the sheet.
    @Binding var showMore: Bool
    @State private var showSection = false

    var body: some View {
        SwiftUI.Section {
            if settings.inTurn {
                // R13.2: the choice is kept and applies again once Hands in turn is off.
                LabeledContent("Hands", value: String(localized: "In turn"))
                    .accessibilityIdentifier("detailHandsInTurn")
            } else {
                LabeledContent("Hands") {
                    Picker("Hands", selection: $settings.hands) {
                        Text("Left").tag(HandSelection.left)
                        Text("Right").tag(HandSelection.right)
                        Text("Both").tag(HandSelection.both)
                    }
                    .pickerStyle(.segmented)
                    .fixedSize()
                    .accessibilityIdentifier("detailHands")
                }
            }
            Button {
                showSection = true
            } label: {
                LabeledContent("Section", value: settings.section?.title ?? String(localized: "Whole piece"))
                    .frame(minHeight: 44)
                    .contentShape(Rectangle())
            }
            .foregroundStyle(.primary)
            .disabled(score == nil)
            .accessibilityIdentifier("detailSection")
            .popover(isPresented: $showSection) {
                if let score {
                    SectionEditor(section: $settings.section, score: score) { showSection = false }
                }
            }
            LabeledContent("Mode") {
                Picker("Mode", selection: $settings.mode) {
                    Text("Wait").tag(PracticeSettings.Mode.wait)
                    Text("Tempo").tag(PracticeSettings.Mode.tempo)
                }
                .pickerStyle(.segmented)
                .fixedSize()
                .accessibilityIdentifier("detailMode")
            }
            if settings.mode == .tempo {
                LabeledContent("Tempo") {
                    Picker("Tempo", selection: tempoPreset) {
                        ForEach(PracticeSettings.tempoPresets, id: \.self) { percent in
                            Text("\(percent) %").tag(Int?.some(percent))
                        }
                    }
                    .pickerStyle(.segmented)
                    .fixedSize()
                    .accessibilityIdentifier("detailTempo")
                }
            }
            Button {
                showMore = true
            } label: {
                LabeledContent("More", value: moreSummary)
                    .frame(minHeight: 44)
                    .contentShape(Rectangle())
            }
            .foregroundStyle(.primary)
            .accessibilityIdentifier("practiceMore")
        } header: {
            Text("Practice settings")
        } footer: {
            Text(settings.summary)
                .accessibilityIdentifier("detailSummary")
        }
    }

    /// A custom tempo leaves no preset chosen; choosing one sets the tempo.
    private var tempoPreset: Binding<Int?> {
        Binding(
            get: { settings.tempoPreset },
            set: { if let percent = $0 { settings.tempoPercent = percent } }
        )
    }

    /// What More holds for the current mode, e.g. "Goal 3 · Metronome off" or "85 % · Metronome on".
    private var moreSummary: String {
        let metronome = settings.metronome ? String(localized: "Metronome on") : String(localized: "Metronome off")
        switch settings.mode {
        case .wait:
            let chunks = settings.chunks ? String(localized: " · Chunks") : ""
            let handsInTurn = settings.handsInTurn ? String(localized: " · Hands in turn") : ""
            return String(localized: "Goal \(settings.goal)") + chunks + handsInTurn + " · " + metronome
        case .tempo:
            let tempo = settings.tempoPreset == nil ? "\(settings.tempoPercent) % · " : ""
            let ladder = settings.tempoLadder ? String(localized: " · Ladder") : ""
            return tempo + metronome + ladder
        }
    }
}

/// More practice settings: the custom tempo and tempo ladder for tempo mode, the goal, Practise in chunks and Hands
/// in turn for wait mode, and the metronome for both.
struct PracticeMoreSettings: View {
    @Binding var settings: PracticeSettings
    let score: LoadedScore?
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            Form {
                SwiftUI.Section {
                    Stepper(
                        TempoController.title(percent: settings.tempoPercent, score: score),
                        value: $settings.tempoPercent, in: TempoSession.tempoPercentRange, step: 5
                    )
                    .accessibilityIdentifier("tempoStepper")
                    // R11: tempo mode only; in wait mode nothing about it is shown.
                    if settings.mode == .tempo {
                        Toggle("Tempo ladder", isOn: $settings.tempoLadder)
                            .accessibilityIdentifier("tempoLadderToggle")
                    }
                } header: {
                    Text("Tempo mode")
                } footer: {
                    Text(
                        settings.laddering
                            ? "Tempo mode counts in for one measure. The ladder starts at 60 % of the tempo and goes up a step after 2 clean passes, down after 2 with mistakes."
                            : "Tempo mode counts in for one measure.")
                }
                SwiftUI.Section {
                    Stepper(
                        "Goal: \(settings.goal) clean in a row", value: $settings.goal, in: PracticeSettings.goalRange
                    )
                    .accessibilityIdentifier("goalStepper")
                    // R12, R13: wait mode only; in tempo mode nothing about them is shown. Turning one on turns the
                    // other off.
                    if settings.mode == .wait {
                        Toggle("Practise in chunks", isOn: chunks)
                            .accessibilityIdentifier("chunksToggle")
                        Toggle("Hands in turn", isOn: handsInTurn)
                            .accessibilityIdentifier("handsInTurnToggle")
                    }
                } header: {
                    Text("Wait mode")
                } footer: {
                    if settings.chunking {
                        Text(
                            "Learns the section two measures at a time, joining each chunk to those before it. Each step needs \(min(2, settings.goal)) clean in a row; the whole section needs the goal."
                        )
                    } else if settings.inTurn {
                        Text(
                            "Learns the section with the right hand, then the left, then both. Each hand needs \(min(2, settings.goal)) clean in a row; both hands need the goal."
                        )
                    }
                }
                SwiftUI.Section {
                    Toggle("Metronome", isOn: $settings.metronome)
                        .accessibilityIdentifier("metronomeToggle")
                } footer: {
                    Text(
                        "Quiet clicks on this device, never on the piano: on every beat in tempo mode, and one measure of count-in before wait mode starts."
                    )
                }
            }
            .navigationTitle("More settings")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("Done") { dismiss() }
                        .accessibilityIdentifier("practiceMoreDone")
                }
            }
        }
        .presentationDetents([.medium, .large])
    }

    /// Practise in chunks goes through `setChunks`, which keeps it apart from Hands in turn (R12, R13).
    private var chunks: Binding<Bool> {
        Binding(get: { settings.chunks }, set: { settings.setChunks($0) })
    }

    /// Hands in turn goes through `setHandsInTurn`, which turns Practise in chunks off (R12, R13).
    private var handsInTurn: Binding<Bool> {
        Binding(get: { settings.handsInTurn }, set: { settings.setHandsInTurn($0) })
    }
}

/// Chooses the measures to practise: from, to and (inside repeats) which time the start is played.
struct SectionEditor: View {
    @Binding var section: Practice.Section?
    let score: LoadedScore
    let onDone: () -> Void

    var body: some View {
        let range = score.measureRange
        let current = { section ?? Practice.Section(from: range.lowerBound, to: range.upperBound) }
        // With repeats a section may end on an earlier written measure played later (R8.10), so the ends
        // move independently; otherwise they stay in ascending order.
        let keepsOrder = !(score.performance?.hasRepeats ?? false)
        let from = Binding(
            get: { current().from },
            set: { section = current().movingStart(to: $0, keepsOrder: keepsOrder, timesPlayed: score.timesPlayed) }
        )
        let to = Binding(
            get: { current().to },
            set: { section = current().movingEnd(to: $0, keepsOrder: keepsOrder, timesPlayed: score.timesPlayed) }
        )
        let occurrence = Binding(
            get: { current().fromOccurrence },
            set: { section = Practice.Section(from: current().from, to: current().to, fromOccurrence: $0) }
        )
        let times = score.timesPlayed(from.wrappedValue)
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text("Practise a section").font(.headline)
                Spacer(minLength: 12)
                Button("Done", action: onDone)
                    .accessibilityIdentifier("sectionDone")
            }
            Stepper("From measure \(from.wrappedValue)", value: from, in: range)
            if times > 1 {
                Stepper("Starting time \(occurrence.wrappedValue) of \(times)", value: occurrence, in: 1...times)
                    .accessibilityIdentifier("sectionOccurrence")
            }
            Stepper("To measure \(to.wrappedValue)", value: to, in: range)
            Button("Whole piece") { section = nil }
                .accessibilityIdentifier("sectionWholePiece")
        }
        .padding()
        .frame(minWidth: 280)
        .presentationCompactAdaptation(.popover)
    }
}

extension LoadedScore {
    /// How often the performance order plays a written measure (R8.10): more than once inside repeats.
    func timesPlayed(_ measure: Int) -> Int {
        max(1, performance?.measures.filter { $0.measure == measure }.count ?? 1)
    }
}

extension TempoController {
    /// "Tempo 75% · ♩=60": the tempo in percent of the marked tempo and, once the score is read, in beats per
    /// minute.
    static func title(percent: Int, score: LoadedScore?) -> String {
        let bpm = score.map { markedBpm($0) * Double(percent) / 100 }
        // Parsed tempos are bounded (R8); still never convert a non-finite or huge value.
        let beat = bpm.flatMap { Int(exactly: $0.rounded()) }.map { " · ♩=\($0)" } ?? ""
        return String(localized: "Tempo \(percent)%\(beat)")
    }
}

extension View {
    /// Presents the card's More sheet from the container (the List or Form), not from the card's row: a lazy row's
    /// cell can be out of the window after a push and back, and a sheet asked of it then never shows (A39).
    func practiceMoreSheet(isPresented: Binding<Bool>, settings: Binding<PracticeSettings>, score: LoadedScore?)
        -> some View
    {
        sheet(isPresented: isPresented) {
            PracticeMoreSettings(settings: settings, score: score)
        }
    }
}
