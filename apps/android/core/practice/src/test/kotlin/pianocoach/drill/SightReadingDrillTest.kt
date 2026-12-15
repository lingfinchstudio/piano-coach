package pianocoach.drill

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test
import pianocoach.score.SightReading
import kotlin.random.Random

/** AN50: adapting, unseen excerpts and the saved file (docs/ux.md "Sight-reading"). */
class SightReadingDrillTest {
    private fun record(
        at: Long,
        level: Int,
        stars: Int,
        identity: String = "id$at",
    ) = SightRecord(at, level, identity, 20, 15, 2, 1, stars, 30)

    @Test
    fun twoThreeStarExcerptsInARowRaiseTheLevelAndTwoLowOnesLowerIt() {
        val start = SightLevel(2, 0, 0)
        assertEquals(SightLevel(2, 1, 0), SightLevels.after(start, 3))
        assertEquals(SightLevel(3, 0, 0), SightLevels.after(SightLevels.after(start, 3), 3))
        assertEquals(SightLevel(2, 0, 0), SightLevels.after(SightLevels.after(start, 3), 2))
        assertEquals(SightLevel(2, 0, 1), SightLevels.after(SightLevels.after(start, 3), 1))
        assertEquals(SightLevel(1, 0, 0), SightLevels.after(SightLevel(2, 0, 1), 0))
        // The ends: level 1 and level 6 stay put but keep counting.
        assertEquals(SightLevel(1, 0, 2), SightLevels.after(SightLevel(1, 0, 1), 1))
        assertEquals(SightLevel(6, 2, 0), SightLevels.after(SightLevel(6, 1, 0), 3))
    }

    @Test
    fun theSavedExcerptsRestoreTheLevelAndTheRun() {
        assertEquals(SightLevel(1, 0, 0), SightLevels.of(emptyList()))
        val up = listOf(record(2, 1, 3), record(1, 1, 3))
        assertEquals(SightLevel(2, 0, 0), SightLevels.of(up))
        assertEquals(SightLevel(2, 1, 0), SightLevels.of(up + record(3, 2, 3)))
        assertEquals(SightLevel(3, 0, 0), SightLevels.of(up + record(3, 2, 3) + record(4, 2, 3)))
        assertEquals(SightLevel(1, 0, 0), SightLevels.of(listOf(record(1, 2, 0), record(2, 2, 1))))
        // A record at another level (an older app, a hand edit) restarts the run there.
        assertEquals(SightLevel(5, 0, 1), SightLevels.of(listOf(record(1, 2, 3), record(2, 5, 1))))
        assertEquals(SightLevel(4, 0, 0), SightLevels.of(listOf(record(1, 2, 3), record(2, 5, 1), record(3, 5, 0))))
    }

    @Test
    fun aNewExcerptIsNoneOfTheLastFiftySavedNorTheOneJustShown() {
        val level = 1
        val shown = SightReading.excerpt(level, Random(7)).identity
        val identities =
            generateSequence(
                100,
            ) { it + 1 }.map { SightReading.excerpt(level, Random(it)).identity }.filter { it != shown }.distinct().take(60).toList()
        val saved = identities.mapIndexed { i, id -> record(i.toLong(), level, 2, id) }
        val recent =
            saved
                .sortedByDescending { it.finishedAtMs }
                .take(SightLevels.UNSEEN)
                .map { it.identity }
                .toSet()
        repeat(200) {
            val e = SightLevels.unseen(level, saved, shown, Random(it))
            assertTrue(e.identity !in recent && e.identity != shown)
            assertEquals(level, e.level)
        }
        // Older than the newest fifty may come again.
        val old = saved.minBy { it.finishedAtMs }.identity
        assertFalse(old in recent)
        assertEquals(old, SightLevels.unseen(level, saved, shown, Random(100)).identity)
    }

    @Test
    fun everyLevelHasFarMoreExcerptsThanTheUnseenWindow() {
        for (level in 1..SightReading.MAX_LEVEL) {
            val distinct = (0 until 2_000).map { SightReading.excerpt(level, Random(it)).identity }.toSet().size
            assertTrue("level $level: $distinct", distinct > 10 * SightLevels.UNSEEN)
        }
    }

    @Test
    fun drawingGivesUpAfterItsTries() {
        val identity = SightReading.excerpt(1, Random(1)).identity
        assertEquals(identity, SightLevels.unseen(1, emptyList(), identity, Random(1), tries = 1).identity)
    }

    @Test
    fun percentCountsMissedEventsAndRoundsHalfUp() {
        assertEquals(75, record(1, 1, 2).percent)
        assertEquals(67, SightRecord(1, 1, "x", 3, 2, 0, 1, 1, null).percent)
        assertEquals(50, SightRecord(1, 1, "x", 8, 4, 0, 4, 1, null).percent)
        assertEquals(0, SightRecord(1, 1, "x", 0, 0, 0, 0, 0, null).percent)
    }

    @Test
    fun theFileRoundTripsNewestFirstAndLeavesOutUnreadableExcerpts() {
        val records = listOf(record(1, 1, 3), record(3, 2, 0).copy(meanOffsetMs = null), record(2, 1, 3))
        val decoded = SightFile.decode(SightFile.encode(records))
        assertEquals(records.sortedByDescending { it.finishedAtMs }, decoded)
        assertNull(decoded.first().meanOffsetMs)
        // Every wrong note of the pass is counted, however many (R6).
        val wild = record(4, 1, 0).copy(wrongNotes = Int.MAX_VALUE)
        assertEquals(listOf(wild), SightFile.decode(SightFile.encode(listOf(wild))))
        val good = SightFile.encode(listOf(record(1, 1, 3))).removeSuffix("]}")
        for (bad in listOf(
            "\"totalEvents\":2000000000",
            "\"missedEvents\":6",
            "\"wrongNotes\":-1",
            "\"level\":7",
            "\"level\":0",
            "\"stars\":4",
            "\"firstTryEvents\":21",
            "\"missedEvents\":-1",
            "\"identity\":\"\"",
        )) {
            val text = "$good,${SightFile.encode(
                listOf(record(5, 1, 3)),
            ).substringAfter("[").removeSuffix("]}").replace(Regex("\"${bad.substringBefore(":").trim('"')}\":[^,}]+"), bad)}]}"
            assertEquals(bad, listOf(1L), SightFile.decode(text).map { it.finishedAtMs })
        }
        assertThrows(IllegalArgumentException::class.java) { SightFile.decode("{\"version\":2,\"excerpts\":[]}") }
        assertThrows(IllegalArgumentException::class.java) { SightFile.decode("not json") }
        assertThrows(IllegalArgumentException::class.java) { SightFile.decode("{\"version\":1}") }
    }
}
