ST-5W: bad score files never crash.

- Adds shared `fixtures/bad/` with a README for Apple/Android reuse: `empty.musicxml`, `truncated.mxl`, `unparseable.musicxml`. The 100 001-measure score is generated at test time; its shape is in the README.
- `ScoreImport.MusicXml` now calls `ScoreImport.Check`, which streams the XML once with no DTD. The file must be well-formed, and the first part may have at most 5 000 measures. Every open (built-in, imported and private) now goes through it, off the UI thread.
- An open failure shows "这首曲子打不开 · This piece can't be opened: <cause>" with 重试 (opens it again) and 返回 (goes to the library). The previous score stays loaded. `XmlException` and `InvalidDataException` are now caught too.
- Tests: `BadScoreTests` runs each bad fixture plus the generated score; every bundled score still passes. The E2E opens each bad file as a private piece, checks the notice within 10 s, Retry and Back, and then the library opens Satie.
- Backlog: ST-5 row.
