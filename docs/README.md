# Piano Coach knowledge

The single entry point for how the apps are designed, built and used.

## Design

- [Domain](domain.md): glossary, contexts (Score, Input, Practice, Playback, UI, Profile) and invariants D1–D12.
- [Matching rules](../spec/matching-rules.md): detailed rules R1–R9.
- [UX](ux.md): profiles, the practice screen, feedback wording and the shared visual style.
- [Competitor benchmark](benchmark.md) and the [December 2026 redesign mockups and flows](design/redesign-2026-12/flows.md);
  the ordered work is the [redesign programme](backlog.md#redesign-programme-december-2026).
- [Fixtures](../fixtures/README.md): shared matching examples and cross-platform test contracts;
  they do not establish visual or native runtime equivalence.
- Architecture: three native apps with no shared code (Apple, Windows, Android). Each splits code
  into the domain contexts; data flows Score/Input → Practice → UI. The domain model has six logical
  contexts (Profile was added with D11); the current implementation modules still follow the original
  five (Score, Input, Practice, Playback, UI); where an app implements profiles, their rules sit in its
  Practice module (Windows `PianoCoach.Practice`, Android `core/practice`). Profiles are plain named
  players with separate local progress, not kid/adult modes or parent gates; library levels are ordinary filters.

## Implementation

| Part | Where | Status |
| --- | --- | --- |
| Apple app (iPhone, iPad, Mac via Catalyst) | [`apps/apple`](../apps/apple/README.md) | In progress |
| Windows app | [`apps/windows`](../apps/windows/README.md) | In progress |
| Android app (tablets, phones) | [`apps/android`](../apps/android/README.md) | In progress |
| Web prototype (TypeScript) | Branch `lingshf-m0-score-practice-design`, `web/` | Frozen reference |

Build and test commands are in each app's README.

## Trade-offs

- **Native per platform.** Each platform uses its strongest native stack; behaviour stays the same
  through the shared rules and fixtures (D6), not shared code.
- **Verovio for engraving.** Best open-source layout quality and runs everywhere. It is LGPL-3.0, so
  the Apple app links it as a separate dynamic framework built from unmodified source; see the
  Apple README for relinking; the Apple app's About screen shows all licences and notices. The Android app ships it as a separate `libverovio.so` behind a thin
  JNI library; see [Android THIRD_PARTY.md](../apps/android/THIRD_PARTY.md).
- **Apple builds without a local Mac build host.** GitHub Actions macOS runners build the Apple app;
  Mac Catalyst is a supported app target, not excluded by this build arrangement. The iPhone/iPad
  installation path uses an unsigned IPA and Sideloadly with a free Apple ID (re-sign every 7 days).
  Mac installation has its own artifact and instructions in the Apple README.

## Usage

- Install on iPhone/iPad: [Apple README → Install](../apps/apple/README.md#install-with-sideloadly).
- Install on a Mac: [Apple README → Install on a Mac](../apps/apple/README.md#install-on-a-mac-apple-silicon-macos-14).
- Connect the Roland FP-10: [Apple README → Connect the piano](../apps/apple/README.md#connect-the-piano).
- Install on Android: [Android README → Install](../apps/android/README.md#install-sideload);
  connect the FP-10: [Android README → Connect the piano](../apps/android/README.md#connect-the-piano-roland-fp-10).
- Build, run and troubleshoot on Windows: [Windows README](../apps/windows/README.md).
- Practise: pick a score, choose hands, press **Practice** and play; the report appears at the end.
- Your own scores: [Apple README → Your own scores](../apps/apple/README.md#your-own-scores) (kept on the device only).

## Maintaining and learning the system

For a first read, follow Domain → matching rules → UX, then use the README for the platform you
want to run. For implementation work, continue from that platform's module and test instructions
to the relevant fixtures. For operations or handoff, start with the platform's prerequisites,
installation, connection and recovery limitations; packaging or startup alone is not behavioral acceptance.
The platform READMEs remain authoritative for commands and dependency/relinking procedures.

Product/Design maintains domain meaning and design rationale with the domain decision owner;
platform maintainers supply implementation facts. Knowledge Lead maintains this entry and integrated
reading paths. Release maintainers supply operational facts, while independent review and critical-guide
execution remain separate checks.

The coverage map below describes where to look, not a completed platform audit. Its source baseline
is `931427bd1c31650e5035f33c9d4507450521369c`. Factual verification by owners, structural integration
and independent procedure execution must be distinguished; links alone do not prove coverage.

| Scope / applicable goals | Canonical explanation | Factual owner | Verification and gaps |
| --- | --- | --- | --- |
| Shared behavior: design, implementation contracts, trade-offs, usage meaning | [Domain](domain.md), [matching rules](../spec/matching-rules.md), [UX](ux.md), [fixtures](../fixtures/README.md) | Product/Design; platform maintainers verify realization | Navigation integrated; full factual/independent four-goal coverage remains unknown. Matching fixtures do not validate native UI. No rule change is made here, so Domain/spec/UX are linked rather than duplicated. |
| Apple: design, implementation, trade-offs, usage | [Apple README](../apps/apple/README.md), shared design above | Apple maintainer; release maintainer for packaging facts | Independent current runtime, visual/performance and critical install/relink/connect guide execution not revalidated here. Existing device and package limitations remain. |
| Windows: design, implementation, trade-offs, usage | [Windows README](../apps/windows/README.md), shared design above | Windows maintainer; release maintainer for packaging facts | Independent current runtime and critical-guide execution not revalidated here; current workflow verification unknown. Historical device evidence is scoped, not general acceptance. |
| Android: design, implementation, trade-offs, usage | [Android README](../apps/android/README.md), [dependency notices](../apps/android/THIRD_PARTY.md), shared design above | Android maintainer; release maintainer for packaging facts | Independent current runtime, provider/device and critical-guide execution not revalidated here. Historical simulator/core evidence retains its original limits. |
| Cross-platform choices: design and trade-offs | Architecture and Trade-offs on this page; platform dependency/build explanations | Product/Design and affected maintainers | Native-stack and engraving rationale is summarized; exhaustive alternatives, costs and invalidation-condition coverage is unknown, not inferred from links. |
| Safe operations: implementation and usage | Platform READMEs and their CI recipes | Platform and release maintainers; QA executes critical guides | Packaging is distinct from installation, availability and acceptance. A safe local deployment target and actual deployment record are not verified; no deployment procedure is invented here. |

Open verification and retirement/compatibility work remains in the
[existing Backlog reconciliation](backlog.md#reconciliation--2026-11-30), under the affected profile,
redesign, delivery and hardware-check records. This integration does not replace independent review
or claim full coverage. Relevant design/code/config changes require a coverage recheck; milestone
and handoff audits also examine obsolete or conflicting instructions and justified no-change decisions.

## Team

[Team, DoD and handoff](team.md) · [Backlog](backlog.md)
