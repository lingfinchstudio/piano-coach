package io.github.lingshf.pianocoach

import io.github.lingshf.pianocoach.history.DrillStore
import io.github.lingshf.pianocoach.history.EarStore
import io.github.lingshf.pianocoach.history.HistoryStore
import io.github.lingshf.pianocoach.history.IntervalStore
import io.github.lingshf.pianocoach.history.MemoryProfileStore
import io.github.lingshf.pianocoach.history.PieceSettingsStore
import io.github.lingshf.pianocoach.history.ProfileStore
import io.github.lingshf.pianocoach.practice.HistoryRead
import io.github.lingshf.pianocoach.score.LoadedScore
import io.github.lingshf.pianocoach.score.ScoreBackend
import io.github.lingshf.pianocoach.score.ScoreInfo
import io.github.lingshf.pianocoach.ui.AppCore
import io.github.lingshf.pianocoach.ui.Screen
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Test
import pianocoach.drill.DrillRecord
import pianocoach.drill.EarRecord
import pianocoach.drill.IntervalRecord
import pianocoach.practice.HistoryEntry
import pianocoach.practice.PieceSettings
import pianocoach.practice.Section
import pianocoach.profile.ProfileList
import pianocoach.profile.Profiles
import pianocoach.score.HandSelection
import pianocoach.score.PerformanceScore
import pianocoach.score.Scales
import java.io.IOException

/**
 * The read sweep after #354 R2: a settings, history or drill read (or its Try again) that completes after its profile
 * was left changes nothing shown for the profile and piece now active, and writes nothing.
 */
@OptIn(ExperimentalCoroutinesApi::class)
class StaleReadTest {
    private val twinkle = fixtureScore("twinkle")
    private val d = Scales.MAJORS.first { it.slug == "d-major" }

    /** A read that fails the first time, if [failFirst], then waits for [gate] before returning [value]. */
    private class Slow<T>(
        private val value: T,
        private val failFirst: Boolean,
    ) {
        val gate = CompletableDeferred<Unit>()
        var loads = 0
        var saves = 0

        suspend fun load(): T {
            loads++
            if (failFirst && loads == 1) throw IOException("busy")
            gate.await()
            return value
        }
    }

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

    private fun base() = MemoryProfileStore(list = Profiles.add(ProfileList(listOf(Profiles.legacyDefault()), null), "k1", "Mia", "cat"))

    private fun TestScope.core(store: ProfileStore) =
        AppCore(backgroundScope, Backend(), SilentSynth(), MutableSharedFlow(), profileStore = store).also {
            runCurrent()
            it.selectProfile(Profiles.DEFAULT_ID)
            runCurrent()
        }

    private fun drillStore(slow: Slow<List<DrillRecord>>) =
        object : DrillStore {
            override suspend fun load() = slow.load()

            override suspend fun save(sets: List<DrillRecord>) {
                slow.saves++
            }
        }

    @Test
    fun aNoteReadingRetryFinishedAfterBackAndAnotherProfileChangesNothing() =
        runTest {
            val mine = DrillRecord(9, 10, 10, 800, 2, 2)
            val base = base()
            base.drills(Profiles.DEFAULT_ID).save(listOf(mine))
            val slow = Slow(listOf(DrillRecord(5, 10, 9, 900, 4, 4)), failFirst = true)
            val core =
                core(
                    object : ProfileStore by base {
                        override fun drills(id: String) = if (id == "k1") drillStore(slow) else base.drills(id)
                    },
                )
            core.selectProfile("k1")
            runCurrent()
            assertEquals(HistoryRead.FAILED, core.drill.historyRead.value)
            core.startDrill()
            core.drill.retryRead(thenStart = true)
            runCurrent()
            core.navigate(Screen.HOME)
            core.selectProfile(Profiles.DEFAULT_ID)
            runCurrent()
            slow.gate.complete(Unit)
            runCurrent()
            assertFalse("the retry's start was for a screen since left", core.drill.ui.value.running)
            assertEquals(listOf(mine), core.drill.sets.value)
            assertEquals(HistoryRead.READY, core.drill.historyRead.value)
            assertEquals(0, slow.saves)
        }

    @Test
    fun aFindingKeysRetryFinishedAfterAnotherProfileChangesNothing() =
        runTest {
            val mine = DrillRecord(9, 10, 10, 800, 2, 2)
            val base = base()
            base.keyDrills(Profiles.DEFAULT_ID).save(listOf(mine))
            val slow = Slow(listOf(DrillRecord(5, 10, 9, 900, 4, 4)), failFirst = true)
            val core =
                core(
                    object : ProfileStore by base {
                        override fun keyDrills(id: String) = if (id == "k1") drillStore(slow) else base.keyDrills(id)
                    },
                )
            core.selectProfile("k1")
            runCurrent()
            assertEquals(HistoryRead.FAILED, core.keys.historyRead.value)
            core.keys.retryRead()
            runCurrent()
            core.selectProfile(Profiles.DEFAULT_ID)
            runCurrent()
            slow.gate.complete(Unit)
            runCurrent()
            assertFalse(core.keys.ui.value.running)
            assertEquals(listOf(mine), core.keys.sets.value)
            assertEquals(HistoryRead.READY, core.keys.historyRead.value)
            core.startKeys()
            runCurrent()
            assertEquals("the active profile's level", 2, core.keys.ui.value.level)
            assertEquals(0, slow.saves)
        }

    @Test
    fun aPlayItBackRetryFinishedAfterAnotherProfileChangesNothing() =
        runTest {
            val mine = EarRecord(9, 10, 7, 2, 1800, 2, 2)
            val base = base()
            base.ears(Profiles.DEFAULT_ID).save(listOf(mine))
            val slow = Slow(listOf(EarRecord(5, 10, 9, 0, 900, 4, 4)), failFirst = true)
            val core =
                core(
                    object : ProfileStore by base {
                        override fun ears(id: String) =
                            if (id == "k1") {
                                object : EarStore {
                                    override suspend fun load() = slow.load()

                                    override suspend fun save(sets: List<EarRecord>) {
                                        slow.saves++
                                    }
                                }
                            } else {
                                base.ears(id)
                            }
                    },
                )
            core.selectProfile("k1")
            runCurrent()
            assertEquals(HistoryRead.FAILED, core.ear.historyRead.value)
            core.ear.retryRead()
            runCurrent()
            core.selectProfile(Profiles.DEFAULT_ID)
            runCurrent()
            slow.gate.complete(Unit)
            runCurrent()
            assertFalse(core.ear.ui.value.running)
            assertEquals(listOf(mine), core.ear.sets.value)
            assertEquals(HistoryRead.READY, core.ear.historyRead.value)
            core.startEar()
            runCurrent()
            assertEquals(2, core.ear.ui.value.level)
            assertEquals(0, slow.saves)
        }

    @Test
    fun anIntervalsRetryFinishedAfterAnotherProfileChangesNothing() =
        runTest {
            val mine = IntervalRecord(9, 10, 8, 1, 1200, 2, 2)
            val base = base()
            base.intervals(Profiles.DEFAULT_ID).save(listOf(mine))
            val slow = Slow(listOf(IntervalRecord(5, 10, 9, 0, 900, 4, 4)), failFirst = true)
            val core =
                core(
                    object : ProfileStore by base {
                        override fun intervals(id: String) =
                            if (id == "k1") {
                                object : IntervalStore {
                                    override suspend fun load() = slow.load()

                                    override suspend fun save(sets: List<IntervalRecord>) {
                                        slow.saves++
                                    }
                                }
                            } else {
                                base.intervals(id)
                            }
                    },
                )
            core.selectProfile("k1")
            runCurrent()
            assertEquals(HistoryRead.FAILED, core.intervals.historyRead.value)
            core.intervals.retryRead()
            runCurrent()
            core.selectProfile(Profiles.DEFAULT_ID)
            runCurrent()
            slow.gate.complete(Unit)
            runCurrent()
            assertFalse(core.intervals.ui.value.running)
            assertEquals(listOf(mine), core.intervals.sets.value)
            assertEquals(HistoryRead.READY, core.intervals.historyRead.value)
            core.startIntervals()
            runCurrent()
            assertEquals(2, core.intervals.ui.value.level)
            assertEquals(0, slow.saves)
        }

    @Test
    fun aScaleSettingsReadForALeftProfileDoesNotChangeTheScaleShown() =
        runTest {
            val id = Scales.id(d, 1)
            val mine = PieceSettings(HandSelection.RIGHT, tempoPercent = 85)
            val base = base()
            base.settings(Profiles.DEFAULT_ID).save(mapOf(id to mine))
            val slow = Slow(mapOf(id to PieceSettings(HandSelection.LEFT, Section(1, 1), 70, tempoLadder = true)), failFirst = false)
            val core =
                core(
                    object : ProfileStore by base {
                        override fun settings(id: String) =
                            if (id == "k1") {
                                object : PieceSettingsStore {
                                    override suspend fun load() = slow.load()

                                    override suspend fun save(pieces: Map<String, PieceSettings>) {
                                        slow.saves++
                                    }
                                }
                            } else {
                                base.settings(id)
                            }
                    },
                )
            core.selectProfile("k1")
            runCurrent()
            core.openScale(d)
            runCurrent()
            core.selectProfile(Profiles.DEFAULT_ID)
            runCurrent()
            assertEquals(HandSelection.RIGHT, core.ui.value.hands)
            slow.gate.complete(Unit)
            runCurrent()
            assertEquals(
                id,
                core.ui.value.selected
                    ?.let(AppCore::historyId),
            )
            assertEquals(HandSelection.RIGHT, core.ui.value.hands)
            assertNull(core.ui.value.section)
            assertEquals(85, core.ui.value.tempoPercent)
            assertFalse(core.ui.value.tempoLadder)
            assertEquals(0, slow.saves)
        }

    @Test
    fun aSettingsRetryForALeftProfileDoesNotChangeTheScaleShown() =
        runTest {
            val id = Scales.id(d, 1)
            val mine = PieceSettings(HandSelection.RIGHT, tempoPercent = 85)
            val base = base()
            base.settings(Profiles.DEFAULT_ID).save(mapOf(id to mine, AppCore.historyId(twinkle.info) to mine))
            val slow = Slow(mapOf(id to PieceSettings(HandSelection.LEFT, Section(1, 1), 70)), failFirst = true)
            val core =
                core(
                    object : ProfileStore by base {
                        override fun settings(id: String) =
                            if (id == "k1") {
                                object : PieceSettingsStore {
                                    override suspend fun load() = slow.load()

                                    override suspend fun save(pieces: Map<String, PieceSettings>) {
                                        slow.saves++
                                    }
                                }
                            } else {
                                base.settings(id)
                            }
                    },
                )
            core.selectProfile("k1")
            runCurrent()
            core.openScale(d)
            runCurrent()
            // Choosing k1 again reads its settings again; the profile is left before that read finishes.
            core.selectProfile("k1")
            runCurrent()
            assertEquals(2, slow.loads)
            core.selectProfile(Profiles.DEFAULT_ID)
            runCurrent()
            core.openPiece(twinkle.info)
            runCurrent()
            core.openScale(d)
            runCurrent()
            slow.gate.complete(Unit)
            runCurrent()
            assertEquals(HandSelection.RIGHT, core.ui.value.hands)
            assertNull(core.ui.value.section)
            assertEquals(85, core.ui.value.tempoPercent)
            assertEquals(0, slow.saves)
        }

    @Test
    fun aHistoryReadForALeftProfileIsNotShown() =
        runTest {
            val theirs = HistoryEntry("old", AppCore.historyId(twinkle.info), "twinkle", HandSelection.BOTH, null, 1, 1, 0, false, 0.9, 1, 1000, 1000)
            val slow = Slow(listOf(theirs), failFirst = false)
            val base = base()
            val core =
                core(
                    object : ProfileStore by base {
                        override fun history(id: String) =
                            if (id == "k1") {
                                object : HistoryStore {
                                    override suspend fun load() = slow.load()

                                    override suspend fun save(entries: List<HistoryEntry>) {
                                        slow.saves++
                                    }
                                }
                            } else {
                                base.history(id)
                            }
                    },
                )
            core.selectProfile("k1")
            runCurrent()
            core.selectProfile(Profiles.DEFAULT_ID)
            runCurrent()
            slow.gate.complete(Unit)
            runCurrent()
            assertEquals(emptyList<HistoryEntry>(), core.history.value)
        }
}
