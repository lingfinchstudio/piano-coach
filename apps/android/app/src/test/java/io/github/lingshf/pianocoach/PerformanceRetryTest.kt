package io.github.lingshf.pianocoach

import io.github.lingshf.pianocoach.history.MemoryProfileStore
import io.github.lingshf.pianocoach.history.PieceSettingsStore
import io.github.lingshf.pianocoach.history.ProfileStore
import io.github.lingshf.pianocoach.score.LoadedScore
import io.github.lingshf.pianocoach.score.ScoreBackend
import io.github.lingshf.pianocoach.score.ScoreInfo
import io.github.lingshf.pianocoach.ui.AppCore
import io.github.lingshf.pianocoach.ui.Screen
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import pianocoach.practice.PieceSettings
import pianocoach.practice.Section
import pianocoach.profile.ProfileList
import pianocoach.profile.Profiles
import pianocoach.score.HandSelection

/** #354 R2 (M0's regressions): a performance settings read finished late changes only the profile and piece it was for. */
@OptIn(ExperimentalCoroutinesApi::class)
class PerformanceRetryTest {
    @Test
    fun aRetryCompletedAfterBackAndAnotherProfileCannotRestoreTheOldPiece() =
        runTest {
            val first = fixtureScore("twinkle")
            val second = fixtureScore("c-major-scale")
            val firstSettings = PieceSettings(HandSelection.LEFT, Section(1, 2), 70, metronome = true)
            val secondSettings = PieceSettings(HandSelection.RIGHT, tempoPercent = 85)
            val base =
                MemoryProfileStore(
                    list = Profiles.add(ProfileList(listOf(Profiles.legacyDefault()), null), "k1", "Mia", "cat"),
                )
            base.settings(Profiles.DEFAULT_ID).save(
                mapOf(AppCore.historyId(first.info) to firstSettings, AppCore.historyId(second.info) to secondSettings),
            )
            val retry = CompletableDeferred<Unit>()
            val firstRead = CompletableDeferred<Unit>()
            var loads = 0
            var saves = 0
            val slow =
                object : PieceSettingsStore {
                    override suspend fun load(): Map<String, PieceSettings> {
                        loads++
                        if (loads == 1) {
                            firstRead.await()
                            error("read failed")
                        }
                        retry.await()
                        return mapOf(AppCore.historyId(first.info) to firstSettings)
                    }

                    override suspend fun save(pieces: Map<String, PieceSettings>) {
                        saves++
                    }
                }
            val store =
                object : ProfileStore by base {
                    override fun settings(id: String) = if (id == "k1") slow else base.settings(id)
                }
            val backend =
                object : ScoreBackend by ReadyBackend(first) {
                    override suspend fun listScores() = listOf(first.info, second.info)

                    override suspend fun load(info: ScoreInfo): LoadedScore = if (info == second.info) second else first

                    override suspend fun load(info: ScoreInfo, fingering: io.github.lingshf.pianocoach.score.FingeringView) = load(info)
                }
            val core = AppCore(backgroundScope, backend, SilentSynth(), MutableSharedFlow(), profileStore = store)
            runCurrent()
            core.selectProfile(Profiles.DEFAULT_ID)
            runCurrent()
            core.selectProfile("k1")
            runCurrent()
            core.navigate(Screen.DETAIL)
            core.perform()
            runCurrent()
            firstRead.complete(Unit)
            runCurrent()
            assertTrue(
                core.ui.value.performance!!
                    .readFailed,
            )
            core.retryPerformanceSettings()
            runCurrent()
            assertTrue(
                core.ui.value.performance!!
                    .reading,
            )
            assertEquals(2, loads)
            core.back()
            runCurrent()
            assertNull(core.ui.value.performance)
            core.selectProfile(Profiles.DEFAULT_ID)
            core.selectScore(second.info)
            runCurrent()
            assertEquals(second.info, core.ui.value.selected)
            assertFalse(core.ui.value.loading)
            assertEquals(HandSelection.RIGHT, core.ui.value.hands)
            assertEquals(85, core.ui.value.tempoPercent)
            retry.complete(Unit)
            runCurrent()
            assertEquals("The old retry must not restore its piece into the new selection", HandSelection.RIGHT, core.ui.value.hands)
            assertNull(core.ui.value.section)
            assertEquals(85, core.ui.value.tempoPercent)
            assertEquals(0, saves)
        }

    @Test
    fun leavingBeforeTheInitialReadCompletesRestoresTheActualSettingsWithoutWriting() =
        runTest {
            val score = fixtureScore("twinkle")
            val saved = PieceSettings(HandSelection.LEFT, Section(1, 2), 70, tempoLadder = true, metronome = true)
            val base =
                MemoryProfileStore(
                    list = Profiles.add(ProfileList(listOf(Profiles.legacyDefault()), null), "k1", "Mia", "cat"),
                )
            val read = CompletableDeferred<Unit>()
            var saves = 0
            val slow =
                object : PieceSettingsStore {
                    override suspend fun load(): Map<String, PieceSettings> {
                        read.await()
                        return mapOf(AppCore.historyId(score.info) to saved)
                    }

                    override suspend fun save(pieces: Map<String, PieceSettings>) {
                        saves++
                    }
                }
            val store =
                object : ProfileStore by base {
                    override fun settings(id: String) = if (id == "k1") slow else base.settings(id)
                }
            val core = AppCore(backgroundScope, ReadyBackend(score), SilentSynth(), MutableSharedFlow(), profileStore = store)
            runCurrent()
            core.selectProfile(Profiles.DEFAULT_ID)
            runCurrent()
            core.selectProfile("k1")
            runCurrent()
            core.navigate(Screen.DETAIL)
            core.perform()
            runCurrent()
            assertNotNull(core.ui.value.performance)
            assertTrue(
                core.ui.value.performance!!
                    .reading,
            )
            core.back()
            runCurrent()
            read.complete(Unit)
            runCurrent()
            assertNull(core.ui.value.performance)
            assertEquals(saved.hands, core.ui.value.hands)
            assertEquals(saved.section, core.ui.value.section)
            assertEquals(saved.tempoPercent, core.ui.value.tempoPercent)
            assertTrue(core.ui.value.tempoLadder)
            assertTrue(core.ui.value.metronome)
            assertEquals(0, saves)
        }

    @Test
    fun aRetryCompletedAfterBackOnTheSamePieceShowsItsSettings() =
        runTest {
            val score = fixtureScore("twinkle")
            val saved = PieceSettings(HandSelection.LEFT, Section(1, 2), 70, metronome = true)
            val base =
                MemoryProfileStore(
                    list = Profiles.add(ProfileList(listOf(Profiles.legacyDefault()), null), "k1", "Mia", "cat"),
                )
            val retry = CompletableDeferred<Unit>()
            val firstRead = CompletableDeferred<Unit>()
            var loads = 0
            var saves = 0
            val slow =
                object : PieceSettingsStore {
                    override suspend fun load(): Map<String, PieceSettings> {
                        loads++
                        if (loads == 1) {
                            firstRead.await()
                            error("read failed")
                        }
                        retry.await()
                        return mapOf(AppCore.historyId(score.info) to saved)
                    }

                    override suspend fun save(pieces: Map<String, PieceSettings>) {
                        saves++
                    }
                }
            val store =
                object : ProfileStore by base {
                    override fun settings(id: String) = if (id == "k1") slow else base.settings(id)
                }
            val core = AppCore(backgroundScope, ReadyBackend(score), SilentSynth(), MutableSharedFlow(), profileStore = store)
            runCurrent()
            core.selectProfile("k1")
            runCurrent()
            core.navigate(Screen.DETAIL)
            core.perform()
            runCurrent()
            firstRead.complete(Unit)
            runCurrent()
            assertTrue(
                core.ui.value.performance!!
                    .readFailed,
            )
            core.retryPerformanceSettings()
            runCurrent()
            core.back()
            runCurrent()
            assertNull(core.ui.value.performance)
            retry.complete(Unit)
            runCurrent()
            assertEquals(saved.hands, core.ui.value.hands)
            assertEquals(saved.section, core.ui.value.section)
            assertEquals(saved.tempoPercent, core.ui.value.tempoPercent)
            assertTrue(core.ui.value.metronome)
            assertEquals(0, saves)
        }
}
