package io.github.lingshf.pianocoach

import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import io.github.lingshf.pianocoach.playback.DemoSchedule
import io.github.lingshf.pianocoach.practice.PracticeController
import io.github.lingshf.pianocoach.ui.Highlight
import io.github.lingshf.pianocoach.ui.KeyboardLayout
import io.github.lingshf.pianocoach.ui.highlightCss
import io.github.lingshf.pianocoach.ui.keyboardRangeFor
import io.github.lingshf.pianocoach.ui.next
import io.github.lingshf.pianocoach.ui.shifted
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import pianocoach.input.KeyEvent
import pianocoach.practice.NoteResult
import pianocoach.practice.Section
import pianocoach.score.Box
import pianocoach.score.ExpectedEventBuilder
import pianocoach.score.HandSelection
import pianocoach.score.PageLayout
import java.io.File

class AppLogicTest {
    private val fixtures = File(System.getProperty("fixtures.dir") ?: "../../../fixtures")
    private val scores = listOf("c-major-scale", "minuet-in-g", "ode-to-joy", "twinkle")

    private fun load(name: String) =
        Triple(
            ExpectedEventBuilder.parseTimemap(File(fixtures, "verovio/$name.timemap.json").readText()),
            ExpectedEventBuilder.parseMei(File(fixtures, "verovio/$name.mei").readText()),
            ExpectedEventBuilder.parsePitchMap(File(fixtures, "verovio/$name.pitches.json").readText()),
        )

    @Test
    fun demoStrikesExactlyTheExpectedEventsForEveryHandSelection() {
        for (name in scores) {
            for (hands in HandSelection.entries) {
                val (timemap, mei, pitches) = load(name)
                val expected = ExpectedEventBuilder.build(timemap, mei, hands, pitches::get).map { it.pitches.sorted() }
                val steps = DemoSchedule.build(timemap, mei, pitches, hands)
                val struck = steps.filter { it.on.isNotEmpty() }.map { it.on.sorted() }
                assertEquals("$name $hands", expected, struck)
                assertTrue("$name $hands ends silent", steps.last().sounding.isEmpty())
            }
        }
    }

    @Test
    fun demoTempoAndSectionScaleTheSchedule() {
        val (timemap, mei, pitches) = load("ode-to-joy")
        val normal = DemoSchedule.build(timemap, mei, pitches, HandSelection.BOTH)
        val slow = DemoSchedule.build(timemap, mei, pitches, HandSelection.BOTH, tempoFactor = 0.5)
        assertTrue(kotlin.math.abs(normal.last().atMs * 2 - slow.last().atMs) <= 2)
        val section = DemoSchedule.build(timemap, mei, pitches, HandSelection.BOTH, fromMeasure = 2, toMeasure = 3)
        assertEquals(0L, section.first().atMs)
        val ids = section.flatMap { it.sounding }.toSet()
        assertTrue(ids.all { mei.notes.getValue(it).measureNumber in 2..3 })
    }

    @Test
    fun demoFollowsMeasureStartsThroughRestsAndSilentMeasures() {
        // 4/4 at 120 BPM. Right hand: m1 a note, m2 a half rest then c, m3 silent, m4 e. Left hand only in m1-m2.
        fun note(staff: Int, m: Int) = ExpectedEventBuilder.MeiNote(staff, "m$m", m, tieEnd = false)
        val mei =
            ExpectedEventBuilder.MeiIndex(
                mapOf("a" to note(1, 1), "b" to note(2, 1), "c" to note(1, 2), "d" to note(2, 2), "e" to note(1, 4)),
                mapOf("m1" to 1, "m2" to 2, "m3" to 3, "m4" to 4),
            )
        val pitches = mapOf("a" to 72, "b" to 48, "c" to 74, "d" to 50, "e" to 76)
        val timemap =
            listOf(
                ExpectedEventBuilder.TimemapEntry(0.0, listOf("a", "b"), "m1", 0.0),
                ExpectedEventBuilder.TimemapEntry(4.0, listOf("d"), "m2", 2000.0, off = listOf("a", "b")),
                ExpectedEventBuilder.TimemapEntry(6.0, listOf("c"), null, 3000.0),
                ExpectedEventBuilder.TimemapEntry(8.0, emptyList(), "m3", 4000.0, off = listOf("c", "d")),
                ExpectedEventBuilder.TimemapEntry(12.0, listOf("e"), "m4", 6000.0),
                ExpectedEventBuilder.TimemapEntry(16.0, emptyList(), null, 8000.0, off = listOf("e")),
            )

        fun measureAt(steps: List<io.github.lingshf.pianocoach.playback.DemoStep>, ms: Long) = steps.last { it.atMs <= ms }.measure

        val right = DemoSchedule.build(timemap, mei, pitches, HandSelection.RIGHT)
        assertEquals("m1", measureAt(right, 1999))
        assertEquals("the leading rest of m2 is in m2", "m2", measureAt(right, 2000))
        assertTrue(right.single { it.atMs == 2000L }.on.isEmpty())
        assertEquals("a silent measure is followed too", "m3", measureAt(right, 4000))
        assertEquals("m4", measureAt(right, 6000))
        assertEquals(listOf(listOf(72), listOf(74), listOf(76)), right.filter { it.on.isNotEmpty() }.map { it.on })

        // A section starting in m2 starts at its first note and still passes through m3.
        val section = DemoSchedule.build(timemap, mei, pitches, HandSelection.RIGHT, fromMeasure = 2, toMeasure = 4)
        assertEquals(listOf(0L to "m2", 1000L to "m3", 3000L to "m4", 5000L to "m4"), section.map { it.atMs to it.measure })
    }

    @Test
    fun midiAndOnScreenKeysShareOnePracticePathAndReleasesAreNotGraded() {
        val (timemap, mei, pitches) = load("c-major-scale")
        val events = ExpectedEventBuilder.build(timemap, mei, HandSelection.RIGHT, pitches::get)
        val c = PracticeController(clockMs = { 1000 })
        c.start(events, null, 3)
        val first = events[0].pitches.single()
        assertNull(c.onKey(KeyEvent.Released(first, 10)))
        assertEquals(0, c.view.value!!.cursor)
        assertEquals(NoteResult.WRONG, c.onKey(KeyEvent.Played(first + 1, 90, 20)))
        assertEquals(NoteResult.EVENT_COMPLETED, c.onKey(KeyEvent.Played(first, 90, 30)))
        assertEquals(1, c.view.value!!.cursor)
        assertEquals(2L, c.view.value!!.feedbackSeq)
        c.pause()
        assertEquals(NoteResult.IGNORED, c.onKey(KeyEvent.Played(events[1].pitches.single(), 90, 40)))
        assertEquals(1, c.report()!!.wrongNoteCount)
    }

    @Test
    fun keyboardHitTestPrefersBlackKeysInTheirUpperArea() {
        val layout = KeyboardLayout(60..72, Size(800f, 200f))
        val w = layout.whiteWidth
        assertEquals(60, layout.keyAt(Offset(w * 0.3f, 190f)))
        assertEquals(61, layout.keyAt(Offset(w, 50f)))
        assertEquals(60, layout.keyAt(Offset(w * 0.9f, 190f)))
        assertEquals(72, layout.keyAt(Offset(799f, 100f)))
        assertNull(layout.keyAt(Offset(-1f, 10f)))
    }

    @Test
    fun keyboardRangeCoversThePiece() {
        val r = keyboardRangeFor(listOf(43, 79), 2)
        assertTrue(43 in r && 79 in r && r.first % 12 == 0)
        assertEquals(24, keyboardRangeFor(listOf(62, 64), 2).let { it.last - it.first })
    }

    @Test
    fun highlightCssTargetsNoteIdsAndChildren() {
        val css = highlightCss(listOf("n1"), listOf("n2"), emptyList())
        assertTrue(css.contains("#n1, #n1 *"))
        assertTrue(css.contains("#n2, #n2 *"))
    }

    @Test
    fun ringsGoAroundTheCurrentAndDemoNotesOnThePageOnly() {
        val head = Box(0.1f, 0.2f, 0.12f, 0.21f)
        val layout = PageLayout(1f, emptyList(), setOf("n1", "n2", "n3"), mapOf("n1" to head, "n2" to head, "n3" to head))
        val rings = Highlight(current = listOf("n1", "elsewhere"), matched = listOf("n2"), demo = listOf("n3")).ringsOn(layout)
        // Matched notes keep only their colour; the demo's rings go under the current note's.
        assertEquals(listOf("n3", "n1"), rings.map { it.id })
        assertEquals(head, rings.last().head)
        assertTrue(Highlight().ringsOn(layout).isEmpty())
    }

    @Test
    fun sectionShortcutsKeepTheLengthAndStopAtTheEdges() {
        val piece = 1..14
        assertEquals(Section(5, 8), Section(1, 4).shifted(1, piece))
        assertEquals(Section(11, 14), Section(9, 12).shifted(1, piece))
        assertEquals(Section(11, 14), Section(11, 14).shifted(1, piece))
        assertEquals(Section(1, 4), Section(3, 6).shifted(-1, piece))
        assertEquals(
            HandSelection.BOTH,
            HandSelection.BOTH
                .next()
                .next()
                .next(),
        )
    }
}
