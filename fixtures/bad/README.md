# Bad score files (ST-5)

Files that must never crash or hang an app. Opening or importing each one shows "这首曲子打不开：<cause>" (or the
platform's import error) with **重试** / **返回** within 10 s. The library stays usable, the score loaded before stays
loaded and nothing is saved for the bad file. Then opening a normal piece (Twinkle) works.

| File | What is wrong | Expected cause |
|---|---|---|
| `empty.musicxml` | Zero bytes. | The file is empty. |
| `truncated.mxl` | The first half of a valid compressed MusicXML (Twinkle in a zip with `META-INF/container.xml`): the zip's central directory is missing. | Not MusicXML. |
| `unparseable.musicxml` | Twinkle cut in measure 2: the start of a valid score, then unclosed elements and the end of the file. | Not valid MusicXML (the XML parser's message). |
| 100 001 measures (generated) | A well-formed one-part score with 100 001 measures, too long to lay out in time. | Too many measures. |

The 100 001-measure score is generated at test time instead of being committed (9 MB as text). Its shape, so every
platform builds the same file:

```xml
<?xml version="1.0" encoding="UTF-8"?>
<score-partwise version="4.0"><part-list><score-part id="P1"><part-name>Piano</part-name></score-part></part-list><part id="P1">
<measure number="1"><attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time><clef><sign>G</sign><line>2</line></clef></attributes><note><pitch><step>C</step><octave>4</octave></pitch><duration>4</duration><type>whole</type></note></measure>
<!-- measures 2 … 100001, each: -->
<measure number="N"><note><pitch><step>C</step><octave>4</octave></pitch><duration>4</duration><type>whole</type></note></measure>
</part></score-partwise>
```

An app refuses it by counting the first part's measures while it checks the file, before any layout. Windows opens at
most 5 000 measures (the longest library piece has about 200).
