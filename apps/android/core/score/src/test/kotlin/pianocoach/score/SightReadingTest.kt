package pianocoach.score

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import kotlin.math.abs
import kotlin.random.Random

/** AN50: the generated sight-reading excerpts (docs/ux.md "Sight-reading", Levels). */
class SightReadingTest {
    private fun excerpts(level: Int) = (0 until 300).map { SightReading.excerpt(level, Random(level * 1_000 + it)) }

    /** The pitches of the five-finger position starting [base] degrees above [key]'s tonic in [octave]. */
    private fun position(
        key: SightKey,
        base: Int,
        octave: Int,
    ) = (base..base + 4).associateBy { SightReading.note(key, it, octave, 1).midi }

    /** Each measure's lengths in eighths; fails if a note crosses a barline or the hand does not fill its measures. */
    private fun measures(
        notes: List<SightNote>,
        e: SightExcerpt,
    ): List<List<Int>> =
        (0 until e.measures).map { m ->
            val here = SightReading.inMeasure(notes, m, e.beats * 2)
            assertEquals("measure ${m + 1} of ${e.identity}", e.beats * 2, here.sumOf { it.second.eighths })
            here.map { it.second.eighths }
        }

    @Test
    fun eachLevelHasItsKeysMetersTempoMeasuresAndHands() {
        for (level in 1..SightReading.MAX_LEVEL) {
            val all = excerpts(level)
            for (e in all) {
                assertTrue(e.key in SightReading.keys(level))
                assertEquals(SightReading.tempo(level), e.tempoBpm)
                assertEquals(if (level == 6) 8 else 4, e.measures)
                when (level) {
                    1 -> assertTrue(e.right.isNotEmpty() && e.left.isEmpty())
                    2 -> assertTrue(e.right.isEmpty() && e.left.isNotEmpty())
                    3 -> assertTrue(e.right.isEmpty() != e.left.isEmpty())
                    else -> assertTrue(e.right.isNotEmpty() && e.left.isNotEmpty())
                }
            }
            val meters = all.map { it.beats }.toSet()
            assertEquals(if (level < 3) setOf(4) else setOf(3, 4), meters)
            assertEquals("every key of level $level is drawn", SightReading.keys(level).toSet(), all.map { it.key }.toSet())
        }
        assertEquals(listOf(60, 60, 66, 66, 72, 80), (1..6).map(SightReading::tempo))
        assertEquals(1, SightReading.keys(2).size)
        assertEquals(10, SightReading.keys(6).size)
        assertTrue(excerpts(3).any { it.right.isEmpty() } && excerpts(3).any { it.left.isEmpty() })
    }

    @Test
    fun theMelodyWalksItsPositionFromTheTonicToTheTonicWithinTheLevelsMoves() {
        for (level in 1..SightReading.MAX_LEVEL) {
            for (e in excerpts(level)) {
                val melody = if (e.right.isNotEmpty()) e.right else e.left
                val octave = if (e.right.isNotEmpty()) 4 else 3
                val tonic = SightReading.note(e.key, 0, octave, 1).midi
                assertEquals(tonic, melody.first().midi)
                assertEquals(tonic, melody.last().midi)
                assertEquals("the last note fills its measure", e.beats * 2, melody.last().eighths)
                var degree = 0
                var at = 0
                for ((i, n) in melody.withIndex()) {
                    val base = SightReading.positionBase(level, at / (e.beats * 2))
                    val d = position(e.key, base, octave)[n.midi]
                    assertTrue("note $i of ${e.identity} is in its position", d != null)
                    if (i > 0) {
                        assertTrue("no repeated note in ${e.identity}", d != degree)
                        assertTrue("move within the level in ${e.identity}", abs(d!! - degree) <= SightReading.maxMove(level))
                    }
                    degree = d!!
                    at += n.eighths
                }
            }
        }
    }

    @Test
    fun rhythmsComeFromTheLevelAndFillEveryMeasure() {
        for (level in 1..SightReading.MAX_LEVEL) {
            val seen = mutableSetOf<List<Int>>()
            for (e in excerpts(level)) {
                val melody = if (e.right.isNotEmpty()) e.right else e.left
                val ms = measures(melody, e)
                ms.dropLast(1).forEach { assertTrue("$it at level $level", it in SightReading.melodyRhythms(level, e.beats)) }
                assertEquals(listOf(e.beats * 2), ms.last())
                if (e.beats == 4) seen += ms.dropLast(1)
                if (level >= 4) {
                    val bass = measures(e.left, e)
                    bass.dropLast(1).forEach { assertTrue("$it at level $level", it in SightReading.bassRhythms(level, e.beats)) }
                    assertEquals(listOf(e.beats * 2), bass.last())
                }
            }
            val dotted = seen.any { 6 in it }
            val eighths = seen.any { 1 in it || 3 in it }
            assertEquals("dotted halves at level $level", level >= 3, dotted)
            assertEquals("eighths at level $level", level >= 5, eighths)
        }
        assertFalse(SightReading.bassRhythms(5, 4).any { 2 in it })
        assertTrue(SightReading.bassRhythms(6, 4).any { 2 in it })
        assertEquals(listOf(listOf(6)), SightReading.bassRhythms(4, 3))
    }

    @Test
    fun theLeftHandUnderAMelodyPlaysTheTonicOrTheDominantBelowAndEndsOnTheTonic() {
        for (level in 4..SightReading.MAX_LEVEL) {
            for (e in excerpts(level)) {
                val tonic = SightReading.note(e.key, 0, 3, 1).midi
                val dominant = SightReading.note(e.key, -3, 3, 1).midi
                assertEquals(5, tonic - dominant)
                assertTrue(e.left.all { it.midi == tonic || it.midi == dominant })
                assertEquals(tonic, e.left.last().midi)
            }
        }
    }

    @Test
    fun levelSixMovesToTheDominantsPositionForMeasuresFiveAndSix() {
        assertEquals(listOf(0, 0, 0, 0, 4, 4, 0, 0), (0 until 8).map { SightReading.positionBase(6, it) })
        assertEquals(List(4) { 0 }, (0 until 4).map { SightReading.positionBase(5, it) })
        // In E minor (harmonic) the dominant's position B–F♯ holds the raised seventh D♯.
        val e = SightReading.E_MINOR
        assertEquals(listOf("B4", "C5", "D♯5", "E5", "F♯5"), (4..8).map { name(SightReading.note(e, it, 4, 1)) })
        assertEquals(listOf("D4", "E4", "F4", "G4", "A4"), (0..4).map { name(SightReading.note(SightReading.D_MINOR, it, 4, 1)) })
        assertEquals("C♯5", name(SightReading.note(SightReading.D_MINOR, 6, 4, 1)))
        assertEquals("G5", name(SightReading.note(SightReading.A_MINOR, 6, 4, 1)))
        assertEquals(listOf("B♭3", "F3"), listOf(0, -3).map { name(SightReading.note(SightReading.B_FLAT, it, 3, 1)) })
        assertEquals("E♭4", name(SightReading.note(SightReading.E_FLAT, 0, 4, 1)))
    }

    private fun name(n: SightNote) = "${n.step}${mapOf(-1 to "♭", 0 to "", 1 to "♯").getValue(n.alter)}${n.octave}"

    @Test
    fun theScoreReadsBackAsTheExcerpt() {
        for (level in 1..SightReading.MAX_LEVEL) {
            for (e in excerpts(level).take(40)) {
                val xml = SightReading.musicXml(e)
                val score = PerformanceScore.parse(xml)!!
                assertEquals(e.measures, score.measures.size)
                assertEquals(e.tempoBpm.toDouble(), score.tempo, 0.0)
                val onsets = mutableMapOf<Double, MutableList<Int>>()
                for (hand in listOf(e.right, e.left)) {
                    var at = 0
                    for (n in hand) {
                        onsets.getOrPut(at / 2.0) { mutableListOf() } += n.midi
                        at += n.eighths
                    }
                }
                val both = score.events(HandSelection.BOTH)
                assertEquals(xml, onsets.keys.sorted(), both.map { it.quarter })
                assertEquals(onsets.toSortedMap().values.map { it.sorted() }, both.map { it.pitches.sorted() })
                assertTrue(xml.contains("<time><beats>${e.beats}</beats><beat-type>4</beat-type></time>"))
                assertTrue(xml.contains("<fifths>${e.key.fifths}</fifths>"))
                val clefs = Regex("<sign>([GF])</sign>").findAll(xml).map { it.groupValues[1] }.toList()
                val expected =
                    when {
                        e.right.isEmpty() -> listOf("F")
                        e.left.isEmpty() -> listOf("G")
                        else -> listOf("G", "F")
                    }
                assertEquals(expected, clefs)
            }
        }
    }

    @Test
    fun accidentalsShowTheRaisedSeventhOncePerMeasure() {
        val key = SightReading.E_MINOR
        val ds = SightReading.note(key, 6, 4, 2)
        val e5 = SightReading.note(key, 7, 4, 2)
        val b4 = SightReading.note(key, 4, 4, 2)
        val e =
            SightExcerpt(
                level = 6,
                key = key,
                beats = 4,
                tempoBpm = 80,
                measures = 2,
                right = listOf(b4, ds, e5, ds, SightReading.note(key, 0, 4, 8)),
                left = listOf(SightReading.note(key, 0, 3, 8), SightReading.note(key, 0, 3, 8)),
            )
        val xml = SightReading.musicXml(e)
        assertEquals(listOf("sharp"), Regex("<accidental>([a-z-]+)</accidental>").findAll(xml).map { it.groupValues[1] }.toList())
        assertTrue(xml.contains("<key><fifths>1</fifths><mode>minor</mode></key>"))
        assertEquals(e.identity, e.copy().identity)
        assertTrue(e.identity.startsWith("E minor|4/4|R:"))
    }

    @Test
    fun dottedNotesAndEighthPairsAreWrittenAsSuch() {
        val key = SightReading.C

        fun n(
            d: Int,
            eighths: Int,
        ) = SightReading.note(key, d, 4, eighths)
        val e = SightExcerpt(5, key, 4, 72, 2, listOf(n(0, 1), n(1, 1), n(2, 3), n(1, 1), n(0, 2), n(0, 8)), emptyList())
        val xml = SightReading.musicXml(e)
        assertEquals(1, Regex("<dot/>").findAll(xml).count())
        assertEquals(1, Regex("<beam number=\"1\">begin</beam>").findAll(xml).count())
        assertEquals(1, Regex("<beam number=\"1\">end</beam>").findAll(xml).count())
        assertTrue(xml.contains("<work-title>Sight-reading · Level 5</work-title>"))
    }
}
