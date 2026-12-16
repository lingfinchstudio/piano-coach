package io.github.lingshf.pianocoach

import io.github.lingshf.pianocoach.history.FileHistoryStore
import io.github.lingshf.pianocoach.history.HistoryStore
import io.github.lingshf.pianocoach.history.MemoryHistoryStore
import io.github.lingshf.pianocoach.history.UnreadableHistoryException
import io.github.lingshf.pianocoach.practice.PracticeController
import io.github.lingshf.pianocoach.score.ScoreInfo
import io.github.lingshf.pianocoach.ui.AppCore
import io.github.lingshf.pianocoach.ui.PracticeMode
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import pianocoach.input.KeyEvent
import pianocoach.practice.HistoryEntry
import pianocoach.practice.PracticeHistory
import pianocoach.practice.Section
import pianocoach.practice.TimingCounts
import pianocoach.score.ExpectedEvent
import pianocoach.score.HandSelection
import java.io.File
import java.io.IOException
import kotlin.coroutines.CoroutineContext

/** AN10: finished sessions are saved locally, listed per score, and can be deleted. */
@OptIn(ExperimentalCoroutinesApi::class)
class PracticeHistoryAppTest {
    @get:Rule val tmp = TemporaryFolder()

    private val info = ScoreInfo("two.musicxml", "Two notes")
    private val score = EventsScore(info, listOf(ExpectedEvent(1, 1.0, listOf(60)), ExpectedEvent(2, 1.0, listOf(62))), fixtureScore("twinkle"))

    private class Gated(val inner: HistoryStore) : HistoryStore {
        val loadGate = CompletableDeferred<Unit>()
        var saves = 0
        var failSave = false

        override suspend fun load(): List<HistoryEntry> {
            loadGate.await()
            return inner.load()
        }

        override suspend fun save(entries: List<HistoryEntry>) {
            if (failSave) throw IOException("disk full")
            saves++
            inner.save(entries)
        }
    }

    private class Run(scope: TestScope, store: HistoryStore, backend: ReadyBackend) {
        val keys = MutableSharedFlow<KeyEvent>(extraBufferCapacity = 64)
        var now = 0L
        val core =
            AppCore(scope.backgroundScope, backend, SilentSynth(), keys, PracticeController { now }, clockMs = { now }, historyStore = store, wallClockMs = {
                1_700_000_000_000L +
                    now
            })

        fun play(vararg pitches: Int) {
            pitches.forEach {
                now += 500
                core.practice.onKey(KeyEvent.Played(it, 80, now))
                core.practice.onKey(KeyEvent.Released(it, now + 100))
            }
        }
    }

    private fun entry(
        id: String,
        scoreId: String = AppCore.historyId(info),
        at: Long = 1,
    ) = HistoryEntry(id, scoreId, "t", HandSelection.BOTH, null, 1, 1, 1, true, 1.0, 0, at, 1000)

    @Test
    fun aFinishedSessionIsSavedWithItsSettingsAndAnUnfinishedOneIsNot() =
        runTest(UnconfinedTestDispatcher()) {
            val store = MemoryHistoryStore()
            val run = Run(this, store, ReadyBackend(score))
            run.core.setHands(HandSelection.RIGHT)
            run.core.setSection(Section(1, 2))
            run.core.setGoal(1)
            run.play(60) // restarted half-way: not finished, not saved
            run.core.restartPractice()
            run.play(60, 61, 62) // one wrong note: not a clean pass
            run.play(60, 62) // the clean pass that reaches the goal
            runCurrent()

            val saved = store.entries.single()
            assertEquals("bundled:two.musicxml", saved.scoreId)
            assertEquals("Two notes", saved.scoreTitle)
            assertEquals(HandSelection.RIGHT, saved.hands)
            assertEquals(Section(1, 2), saved.section)
            assertEquals(1, saved.goal)
            assertEquals(2, saved.passes)
            assertEquals(1, saved.cleanPasses)
            assertTrue(saved.goalReached)
            assertEquals(0.75, saved.accuracy, 1e-9)
            assertEquals(1, saved.wrongNotes)
            assertEquals(
                run.core.ui.value.report!!
                    .elapsedMs,
                saved.durationMs,
            )
            assertEquals(1_700_000_000_000L + run.now, saved.finishedAtMs)
            assertEquals(store.entries, run.core.history.value)
            run.core.close()
        }

    @Test
    fun aWaitPracticeStoppedAfterACompletedPassIsSavedAsAPartialReport() =
        runTest(UnconfinedTestDispatcher()) {
            val store = MemoryHistoryStore()
            val run = Run(this, store, ReadyBackend(score))
            run.play(60, 61, 62) // pass 1 with a wrong note; the goal of 3 clean passes is far away
            run.play(60) // pass 2 under way
            run.core.setHands(HandSelection.RIGHT) // leaving it saves it, with the settings it was played with (R4.4)
            runCurrent()

            val saved = store.entries.single()
            assertEquals(HandSelection.BOTH, saved.hands)
            assertEquals(3, saved.goal)
            assertEquals(1, saved.passes)
            assertEquals(0, saved.cleanPasses)
            assertFalse(saved.goalReached)
            assertEquals(1, saved.wrongNotes)
            assertEquals("2 of 3 completed events first try, counting the pass under way, is one star (R9.1)", 1, saved.stars)
            assertEquals(store.entries, run.core.history.value)

            run.play(60) // stopped before a pass was completed: not saved
            run.core.setMode(PracticeMode.TEMPO)
            run.core.setMode(PracticeMode.WAIT) // an unfinished tempo run is not saved either
            runCurrent()
            assertEquals(1, store.entries.size)

            run.play(60, 62)
            run.core.close() // closing the app saves the practice under way
            assertEquals(2, store.entries.size)
            assertEquals(HandSelection.RIGHT, store.entries.first().hands)
        }

    @Test
    fun aFinishedTempoRunIsSavedWithItsStarsTempoAndTiming() =
        runTest(UnconfinedTestDispatcher()) {
            val store = MemoryHistoryStore(listOf(entry("w", at = 1)))
            val core =
                AppCore(
                    backgroundScope,
                    ReadyBackend(score),
                    SilentSynth(),
                    MutableSharedFlow(),
                    PracticeController { 0 },
                    clockMs = { testScheduler.currentTime },
                    historyStore = store,
                    wallClockMs = { 1_700_000_000_000L },
                )
            runCurrent()
            core.setMode(PracticeMode.TEMPO)
            core.setTempoPercent(80)
            core.startTempo()
            runCurrent()
            assertTrue("an unfinished run is not saved", store.entries.none { it.tempo })
            advanceTimeBy(60_000)
            runCurrent()

            assertNotNull(core.ui.value.tempoReport)
            val saved = store.entries.single { it.tempo }
            assertEquals(80, saved.tempoPercent)
            assertEquals(TimingCounts(0, 0, 0, 2), saved.timing)
            assertEquals("nothing played earns no stars", 0, saved.stars)
            assertEquals(1, saved.passes)
            assertEquals(AppCore.historyId(info), saved.scoreId)
            assertEquals("the best before this run", 3, core.ui.value.bestBefore)
            assertEquals(store.entries, core.history.value)
            core.close()
        }

    @Test
    fun deleteAndClearAllAreSavedAndOnlyTouchTheirScore() =
        runTest(UnconfinedTestDispatcher()) {
            val other = entry("o", scoreId = "bundled:other.musicxml")
            val store = MemoryHistoryStore(listOf(entry("a", at = 2), entry("b", at = 1), other))
            val run = Run(this, store, ReadyBackend(score))
            run.core.deleteHistoryEntry("a")
            assertEquals(listOf("b", "o"), store.entries.map { it.id })
            run.core.clearHistory(AppCore.historyId(info))
            assertEquals(listOf(other), store.entries)
            run.core.close()
        }

    @Test
    fun removingAnImportedScoreRemovesItsHistory() =
        runTest(UnconfinedTestDispatcher()) {
            val imported = ScoreInfo("mine.musicxml", "Mine", imported = true)
            val kept = entry("k")
            val store = MemoryHistoryStore(listOf(entry("i", scoreId = AppCore.historyId(imported)), kept))
            val backend =
                object : io.github.lingshf.pianocoach.score.ScoreBackend by ReadyBackend(score) {
                    override suspend fun listScores() = listOf(info)

                    override suspend fun deleteScore(info: ScoreInfo) {}
                }
            val core = AppCore(backgroundScope, backend, SilentSynth(), MutableSharedFlow(), historyStore = store)
            core.deleteScore(imported)
            assertEquals(listOf(kept), store.entries)
            core.close()
        }

    @Test
    fun aSessionFinishedBeforeTheFileIsReadIsMergedAndNothingIsWrittenBefore() =
        runTest(UnconfinedTestDispatcher()) {
            val store = Gated(MemoryHistoryStore(listOf(entry("old"))))
            val run = Run(this, store, ReadyBackend(score))
            run.core.setGoal(1)
            run.play(60, 62)
            runCurrent()
            assertEquals(0, store.saves)
            store.loadGate.complete(Unit)
            runCurrent()
            assertEquals(2, (store.inner as MemoryHistoryStore).entries.size)
            assertTrue(
                "old" in
                    run.core.history.value
                        .map { it.id },
            )
            run.core.close()
        }

    @Test
    fun aFailedSaveIsShown() =
        runTest(UnconfinedTestDispatcher()) {
            val store = Gated(MemoryHistoryStore()).apply { loadGate.complete(Unit) }
            store.failSave = true
            val run = Run(this, store, ReadyBackend(score))
            run.core.setGoal(1)
            run.play(60, 62)
            runCurrent()
            assertEquals("Could not save the practice history: disk full", run.core.ui.value.historyError)
            assertEquals(1, run.core.history.value.size)
            run.core.close()
        }

    @Test
    fun anUnreadableFileIsSetAsideNotOverwrittenAndANewOneStarted() =
        runTest(UnconfinedTestDispatcher()) {
            val file = File(tmp.root, "history.json").apply { writeText("{not json") }
            val run = Run(this, FileHistoryStore(file, testScheduler.let { UnconfinedTestDispatcher(it) }), ReadyBackend(score))
            runCurrent()
            assertNotNull(run.core.ui.value.historyError)
            assertEquals("{not json", File(tmp.root, "history.json.unreadable").readText())
            run.core.setGoal(1)
            run.play(60, 62)
            runCurrent()
            assertEquals(1, PracticeHistory.decode(file.readText()).size)
            assertFalse(File(tmp.root, "history.json.tmp").exists())
            run.core.close()
        }

    @Test
    fun theNextAppReadsTheHistoryAfterTheClosingOneHasWrittenIt() =
        runTest(UnconfinedTestDispatcher()) {
            val file = File(tmp.root, "history.json")
            val disk = HeldDispatcher()
            val first = Run(this, FileHistoryStore(file, disk), ReadyBackend(score))
            disk.release()
            first.play(60, 62) // a pass of three under way
            first.core.close() // its save is still on the disk when the next app reads
            val next = Run(this, FileHistoryStore(file, UnconfinedTestDispatcher(testScheduler)), ReadyBackend(score))
            runCurrent()
            assertEquals(emptyList<HistoryEntry>(), next.core.history.value)
            disk.release()
            runCurrent()
            assertEquals(1, next.core.history.value.size)
            assertEquals(1, PracticeHistory.decode(file.readText()).size)
            next.core.close()
        }

    /** Runs nothing until released, like a disk that is slow to write. */
    private class HeldDispatcher : CoroutineDispatcher() {
        private val held = ArrayDeque<Runnable>()

        override fun dispatch(
            context: CoroutineContext,
            block: Runnable,
        ) {
            held.addLast(block)
        }

        fun release() {
            while (held.isNotEmpty()) held.removeFirst().run()
        }
    }

    @Test
    fun theFileRoundTripsAndAMissingFileIsEmpty() =
        runTest {
            val store = FileHistoryStore(File(tmp.root, "h/history.json"))
            assertEquals(emptyList<HistoryEntry>(), store.load())
            val entries = listOf(entry("a", at = 2), entry("b").copy(section = Section(3, 4), hands = HandSelection.LEFT, goalReached = false))
            store.save(entries)
            assertEquals(entries, store.load())
        }

    @Test(expected = UnreadableHistoryException::class)
    fun anUnreadableFileThrows() =
        runTest {
            val file = File(tmp.root, "history.json").apply { writeText("""{"version":99,"entries":[]}""") }
            FileHistoryStore(file).load()
        }
}
