# Piano Coach redesign: flows

Canonical text: [docs/ux.md](../../ux.md), sections Navigation to Stability and performance. Mockups: the PNG files in this folder, from `piano-coach-redesign.html` (open with `#practice`, `#report` and so on). Benchmark: [docs/benchmark.md](../../benchmark.md).

## 1. Main practice loop

```mermaid
flowchart TD
  A[Launch] --> B{Piano connected?}
  B -- no, first run --> C[Connect and test key]
  B -- yes --> D[Home]
  C --> D
  D -- Continue --> F[Practice screen]
  D --> E[Library]
  E --> G[Piece page]
  G --> H[Choose hands, section, mode, tempo]
  H --> F
  F --> I[Play: notes coloured live]
  I --> J[Report]
  J -- Again --> F
  J -- Practise these measures --> F
  J -- Back --> G
```

## 2. Navigation map

```mermaid
flowchart LR
  N[Navigation] --> H[Home]
  N --> L[Library]
  N --> R[History]
  N --> S[Settings]
  H --> P[Piece page]
  H --> D[Drills]
  L --> P
  L --> I[Import]
  R --> P
  P --> X[Practice]
  P --> Y[Listen]
  X --> T[Report]
  T --> P
  S --> K[Piano and test]
```

## 3. Practice screen states (stability)

```mermaid
stateDiagram-v2
  [*] --> Loading
  Loading --> Ready: score shown < 1 s
  Loading --> LoadError: timeout or bad file
  LoadError --> Loading: Try again
  LoadError --> [*]: Back
  Ready --> Playing: Play (wait mode, metronome off)
  Ready --> CountIn: Play (tempo mode, or metronome on)
  CountIn --> Playing
  Playing --> Paused: Space / controls
  Paused --> Playing: Space
  Paused --> Report: End
  Playing --> Disconnected: piano lost
  Disconnected --> Paused: reconnected
  Disconnected --> Playing: use screen keyboard
  Playing --> PassDone: end of section
  PassDone --> Playing: next pass
  PassDone --> Report: goal or last pass
  Report --> [*]
```

## 4. Loop selection on the score

```mermaid
flowchart TD
  A[Score on piece or practice] --> B[Tap a measure]
  B --> C[Section = that measure]
  C --> D[Drag or shift-tap to extend]
  D --> E[A and B handles shown]
  E --> F{Playing?}
  F -- no --> G[Applies to Start]
  F -- yes --> H[Plain wait: next pass; tempo: next run; ladder, chunks, turns: next start]
  E --> I[Drag handle to adjust]
  I --> E
  E --> J[Clear chip x]
  J --> K[Whole piece]
```
