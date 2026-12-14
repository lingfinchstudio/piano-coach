package io.github.lingshf.pianocoach

import io.github.lingshf.pianocoach.history.HistoryStore
import io.github.lingshf.pianocoach.history.MemoryProfileStore
import io.github.lingshf.pianocoach.history.PieceSettingsStore
import io.github.lingshf.pianocoach.history.ProfileStore
import io.github.lingshf.pianocoach.score.LoadedScore
import io.github.lingshf.pianocoach.score.ScoreBackend
import io.github.lingshf.pianocoach.score.ScoreInfo
import io.github.lingshf.pianocoach.ui.AppCore
import io.github.lingshf.pianocoach.ui.PracticeMode
import io.github.lingshf.pianocoach.ui.ReadState
import io.github.lingshf.pianocoach.ui.Screen
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import pianocoach.practice.HistoryEntry
import pianocoach.practice.PieceSettings
import pianocoach.profile.ProfileList
import pianocoach.profile.Profiles
import pianocoach.score.HandSelection
import pianocoach.score.PerformanceScore
import pianocoach.score.Scales
import java.io.IOException

/**
 * A scale whose history or settings could not be read is not treated as never practised (Windows #344 R1): Start stays
 * off, no first-use defaults are shown or written, and Try again reads them again.
 */
@OptIn(ExperimentalCoroutinesApi::class)
class ScaleReadGateTest {
    private val twinkle = fixtureScore("twinkle")
    private val d = Scales.MAJORS.first { it.slug == "d-major" }
    private val id = Scales.id(d, 1)
    private val practised = HistoryEntry("e1", id, "D major", HandSelection.BOTH, null, 1, 1, 0, false, 0.9, 1, 1000, 1000)

    private inner class Backend : ScoreBackend by ReadyBackend(twinkle) {
        override suspend fun load(info: ScoreInfo): LoadedScore {
            val scale = Scales.parseId(info.asset) ?: return twinkle
            val performance = requireNotNull(PerformanceScore.parse(Scales.musicXml(scale.first, scale.second)))
            return LoadedScore(info, emptyList(), twinkle.mei, emptyMap(), performance)
        }

        override suspend fun load(
            info: ScoreInfo,
            fingering: io.github.lingshf.pianocoach.score.FingeringView,
        ) = load(info)
    }

    /** Fails while [locked]; counts reads and writes. */
    private class Gate {
        var locked = true
        var reads = 0
        var writes = 0

        fun read() {
            reads++
            if (locked) throw IOException("locked")
        }
    }

    private fun TestScope.core(store: ProfileStore) =
        AppCore(backgroundScope, Backend(), SilentSynth(), MutableSharedFlow(), profileStore = store).also {
            runCurrent()
            it.selectProfile(Profiles.DEFAULT_ID)
            runCurrent()
        }

    private fun TestScope.assertLocked(core: AppCore) {
        val ui = core.ui.value
        assertEquals("the scale's read failed", ReadState.FAILED, ui.pieceRead)
        assertFalse("not treated as never practised", ui.tempoLadder)
        assertEquals(PracticeMode.WAIT, ui.mode)
        core.navigate(Screen.PRACTICE)
        core.listen()
        runCurrent()
        assertEquals("Start stays off", Screen.DETAIL, core.ui.value.screen)
    }

    @Test
    fun aFailedHistoryReadIsNotFirstUseAndTryAgainShowsTheScaleAsPractised() =
        runTest {
            val gate = Gate()
            val base = MemoryProfileStore()
            val settingsWrites = mutableListOf<Map<String, PieceSettings>>()
            val core =
                core(
                    object : ProfileStore by base {
                        override fun history(id: String) =
                            object : HistoryStore {
                                override suspend fun load(): List<HistoryEntry> {
                                    gate.read()
                                    return listOf(practised)
                                }

                                override suspend fun save(entries: List<HistoryEntry>) {
                                    gate.writes++
                                }
                            }

                        override fun settings(id: String) =
                            object : PieceSettingsStore {
                                override suspend fun load() = emptyMap<String, PieceSettings>()

                                override suspend fun save(pieces: Map<String, PieceSettings>) {
                                    settingsWrites += pieces
                                }
                            }
                    },
                )
            core.openScale(d)
            runCurrent()
            assertLocked(core)
            assertEquals(emptyList<Map<String, PieceSettings>>(), settingsWrites)
            assertEquals(0, gate.writes)

            val before = gate.reads
            gate.locked = false
            core.retryPieceRead()
            runCurrent()
            assertTrue("Try again reads the history again", gate.reads > before)
            assertEquals(ReadState.READY, core.ui.value.pieceRead)
            assertFalse("practised before: the ladder is not the first-use default", core.ui.value.tempoLadder)
            assertEquals(listOf(practised), core.history.value)
            assertTrue(settingsWrites.none { it[id]?.tempoLadder == true })
            core.navigate(Screen.PRACTICE)
            assertEquals(Screen.PRACTICE, core.ui.value.screen)
        }

    @Test
    fun aFailedSettingsReadIsNotFirstUseAndTryAgainShowsTheSavedSettings() =
        runTest {
            val gate = Gate()
            val base = MemoryProfileStore()
            val saved = PieceSettings(HandSelection.RIGHT, tempoPercent = 85)
            val core =
                core(
                    object : ProfileStore by base {
                        override fun settings(id: String) =
                            object : PieceSettingsStore {
                                override suspend fun load(): Map<String, PieceSettings> {
                                    gate.read()
                                    return mapOf(this@ScaleReadGateTest.id to saved)
                                }

                                override suspend fun save(pieces: Map<String, PieceSettings>) {
                                    gate.writes++
                                }
                            }
                    },
                )
            core.openScale(d)
            runCurrent()
            assertLocked(core)
            // A change cannot be kept while the settings are unknown.
            core.setTempoLadder(true)
            runCurrent()
            assertEquals(0, gate.writes)

            gate.locked = false
            core.retryPieceRead()
            runCurrent()
            assertEquals(ReadState.READY, core.ui.value.pieceRead)
            assertEquals(HandSelection.RIGHT, core.ui.value.hands)
            assertEquals(85, core.ui.value.tempoPercent)
            assertFalse(core.ui.value.tempoLadder)
            assertEquals(0, gate.writes)
        }

    @Test
    fun theFirstUseDefaultsAreKeptOnlyOnceBothReadsFindNothing() =
        runTest {
            val gate = Gate()
            val base = MemoryProfileStore()
            val writes = mutableListOf<Map<String, PieceSettings>>()
            val core =
                core(
                    object : ProfileStore by base {
                        override fun history(id: String) =
                            object : HistoryStore {
                                override suspend fun load(): List<HistoryEntry> {
                                    gate.read()
                                    return emptyList()
                                }

                                override suspend fun save(entries: List<HistoryEntry>) {}
                            }

                        override fun settings(id: String) =
                            object : PieceSettingsStore {
                                override suspend fun load() = emptyMap<String, PieceSettings>()

                                override suspend fun save(pieces: Map<String, PieceSettings>) {
                                    writes += pieces
                                }
                            }
                    },
                )
            core.openScale(d)
            runCurrent()
            assertLocked(core)
            assertEquals(emptyList<Map<String, PieceSettings>>(), writes)

            gate.locked = false
            core.retryPieceRead()
            runCurrent()
            assertEquals(ReadState.READY, core.ui.value.pieceRead)
            assertTrue(core.ui.value.tempoLadder)
            assertEquals(PracticeMode.TEMPO, core.ui.value.mode)
            assertEquals(PieceSettings(tempoLadder = true), writes.last()[id])
        }

    private fun profiles() = MemoryProfileStore(list = Profiles.add(ProfileList(listOf(Profiles.legacyDefault()), null), "k1", "Mia", "cat"))

    /** M0's #363 R1: a setting changed while the settings were being read does not hide that the read then failed. */
    @Test
    fun anEarlyEditDoesNotHideALaterSettingsReadFailure() =
        runTest {
            val memory = profiles()
            val pending = CompletableDeferred<Map<String, PieceSettings>>()
            var writes = 0
            val core =
                core(
                    object : ProfileStore by memory {
                        override fun settings(id: String): PieceSettingsStore =
                            if (id == "k1") {
                                object : PieceSettingsStore {
                                    override suspend fun load() = pending.await()

                                    override suspend fun save(pieces: Map<String, PieceSettings>) {
                                        writes++
                                    }
                                }
                            } else {
                                memory.settings(id)
                            }
                    },
                )
            core.openScale(d)
            runCurrent()
            core.selectProfile("k1")
            runCurrent()
            assertEquals(ReadState.LOADING, core.ui.value.pieceRead)
            core.navigate(Screen.PRACTICE)
            assertEquals("Start waits for the read", Screen.DETAIL, core.ui.value.screen)
            core.setTempoPercent(75)
            runCurrent()
            pending.completeExceptionally(IOException("locked"))
            runCurrent()
            assertEquals(0, writes)
            assertEquals(ReadState.FAILED, core.ui.value.pieceRead)
            core.navigate(Screen.PRACTICE)
            assertEquals(Screen.DETAIL, core.ui.value.screen)
        }

    /** M0's #363 R2: settings already read, history still pending for the scale opened since: its failure is seen. */
    @Test
    fun aPendingHistoryIsObservedForTheScaleOpenedSince() =
        runTest {
            val memory = profiles()
            val pending = CompletableDeferred<List<HistoryEntry>>()
            val core =
                core(
                    object : ProfileStore by memory {
                        override fun history(id: String): HistoryStore =
                            if (id == "k1") {
                                object : HistoryStore {
                                    override suspend fun load() = pending.await()

                                    override suspend fun save(entries: List<HistoryEntry>) = Unit
                                }
                            } else {
                                memory.history(id)
                            }
                    },
                )
            core.selectProfile("k1")
            runCurrent()
            core.selectProfile(Profiles.DEFAULT_ID)
            runCurrent()
            core.openScale(d)
            runCurrent()
            core.selectProfile("k1")
            runCurrent()
            assertEquals(ReadState.LOADING, core.ui.value.pieceRead)
            pending.completeExceptionally(IOException("locked"))
            runCurrent()
            assertEquals(ReadState.FAILED, core.ui.value.pieceRead)
            core.navigate(Screen.PRACTICE)
            core.listen()
            runCurrent()
            assertEquals(Screen.DETAIL, core.ui.value.screen)
        }

    /** The same state for a piece: its failed settings read keeps Start, Listen and Perform off until Try again reads it. */
    @Test
    fun aPieceWhoseSettingsCouldNotBeReadIsNotStartedEither() =
        runTest {
            val gate = Gate()
            val saved = PieceSettings(HandSelection.LEFT, tempoPercent = 70)
            val core =
                core(
                    object : ProfileStore by profiles() {
                        override fun settings(id: String) =
                            object : PieceSettingsStore {
                                override suspend fun load(): Map<String, PieceSettings> {
                                    gate.read()
                                    return mapOf("bundled:${twinkle.info.asset}" to saved)
                                }

                                override suspend fun save(pieces: Map<String, PieceSettings>) {
                                    gate.writes++
                                }
                            }
                    },
                )
            core.selectScore(twinkle.info)
            runCurrent()
            assertEquals(ReadState.FAILED, core.ui.value.pieceRead)
            core.navigate(Screen.PRACTICE)
            core.perform()
            runCurrent()
            assertEquals(Screen.HOME, core.ui.value.screen)
            assertEquals(null, core.ui.value.performance)
            gate.locked = false
            core.retryPieceRead()
            runCurrent()
            assertEquals(ReadState.READY, core.ui.value.pieceRead)
            assertEquals(0, gate.writes)
            core.navigate(Screen.PRACTICE)
            assertEquals(Screen.PRACTICE, core.ui.value.screen)
        }
}
