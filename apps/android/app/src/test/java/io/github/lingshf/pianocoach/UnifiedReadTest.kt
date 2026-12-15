package io.github.lingshf.pianocoach

import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.test.assertIsEnabled
import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.test.ext.junit.runners.AndroidJUnit4
import io.github.lingshf.pianocoach.history.HistoryStore
import io.github.lingshf.pianocoach.history.MemoryProfileStore
import io.github.lingshf.pianocoach.history.PieceSettingsStore
import io.github.lingshf.pianocoach.history.ProfileStore
import io.github.lingshf.pianocoach.ui.AppCore
import io.github.lingshf.pianocoach.ui.PieceDetailScreen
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
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import pianocoach.practice.HistoryEntry
import pianocoach.practice.PieceSettings
import pianocoach.profile.ProfileList
import pianocoach.profile.Profiles
import pianocoach.score.HandSelection
import java.io.IOException

private fun readReviewProfiles() =
    MemoryProfileStore(
        list = Profiles.add(ProfileList(listOf(Profiles.legacyDefault()), null), "k1", "Mia", "cat"),
    )

@OptIn(ExperimentalCoroutinesApi::class)
class UnifiedReadTest {
    @Test
    fun historyFailureInReadyPerformanceRetriesOnlyHistoryAndRestoresThePieceAfterBack() =
        runTest {
            val score = fixtureScore("twinkle")
            val memory = readReviewProfiles()
            val pending = CompletableDeferred<List<HistoryEntry>>()
            var historyLoads = 0
            var settingsLoads = 0
            var historyWrites = 0
            var settingsWrites = 0
            val saved = PieceSettings(HandSelection.LEFT, tempoPercent = 70, metronome = true)
            val store =
                object : ProfileStore by memory {
                    override fun history(id: String): HistoryStore =
                        if (id == "k1") {
                            object : HistoryStore {
                                override suspend fun load(): List<HistoryEntry> {
                                    historyLoads++
                                    return if (historyLoads == 1) pending.await() else emptyList()
                                }

                                override suspend fun save(entries: List<HistoryEntry>) {
                                    historyWrites++
                                }
                            }
                        } else {
                            memory.history(id)
                        }

                    override fun settings(id: String): PieceSettingsStore =
                        if (id == "k1") {
                            object : PieceSettingsStore {
                                override suspend fun load(): Map<String, PieceSettings> {
                                    settingsLoads++
                                    return mapOf(AppCore.historyId(score.info) to saved)
                                }

                                override suspend fun save(pieces: Map<String, PieceSettings>) {
                                    settingsWrites++
                                }
                            }
                        } else {
                            memory.settings(id)
                        }
                }
            val core = AppCore(backgroundScope, ReadyBackend(score), SilentSynth(), MutableSharedFlow(), profileStore = store)
            runCurrent()
            core.selectProfile(Profiles.DEFAULT_ID)
            runCurrent()
            core.navigate(Screen.DETAIL)
            core.selectProfile("k1")
            runCurrent()
            assertEquals(ReadState.LOADING, core.ui.value.pieceRead)
            core.perform()
            runCurrent()
            assertNotNull(core.ui.value.performance)
            core.beginPerformance()
            assertFalse(
                core.ui.value.performance!!
                    .begun,
            )
            pending.completeExceptionally(IOException("locked history"))
            runCurrent()
            assertEquals(ReadState.FAILED, core.ui.value.pieceRead)
            core.beginPerformance()
            assertFalse(
                core.ui.value.performance!!
                    .begun,
            )
            core.retryPerformanceSettings()
            runCurrent()
            assertEquals(ReadState.READY, core.ui.value.pieceRead)
            assertEquals(2, historyLoads)
            assertEquals(1, settingsLoads)
            assertEquals(70, core.ui.value.tempoPercent)
            core.beginPerformance()
            assertTrue(
                core.ui.value.performance!!
                    .begun,
            )
            core.endPerformance()
            core.back()
            runCurrent()
            assertNull(core.ui.value.performance)
            assertEquals(saved.hands, core.ui.value.hands)
            assertEquals(saved.tempoPercent, core.ui.value.tempoPercent)
            assertEquals(saved.metronome, core.ui.value.metronome)
            assertEquals(0, historyWrites)
            assertEquals(0, settingsWrites)
            core.close()
        }

    @Test
    fun editingOverFailedHistoryCannotDeleteTheSettingsWhenOnlyHistoryIsRetried() =
        runTest {
            val score = fixtureScore("twinkle")
            val memory = readReviewProfiles()
            var locked = true
            var writes = 0
            var settingsLoads = 0
            val saved = PieceSettings(HandSelection.LEFT, tempoPercent = 70)
            val store =
                object : ProfileStore by memory {
                    override fun history(id: String) =
                        object : HistoryStore {
                            override suspend fun load(): List<HistoryEntry> =
                                if (locked) throw IOException("locked") else emptyList()

                            override suspend fun save(entries: List<HistoryEntry>) = Unit
                        }

                    override fun settings(id: String) =
                        object : PieceSettingsStore {
                            override suspend fun load(): Map<String, PieceSettings> {
                                settingsLoads++
                                return mapOf(AppCore.historyId(score.info) to saved)
                            }

                            override suspend fun save(pieces: Map<String, PieceSettings>) {
                                writes++
                            }
                        }
                }
            val core = AppCore(backgroundScope, ReadyBackend(score), SilentSynth(), MutableSharedFlow(), profileStore = store)
            runCurrent()
            core.selectProfile("k1")
            runCurrent()
            core.navigate(Screen.DETAIL)
            assertEquals(ReadState.FAILED, core.ui.value.pieceRead)
            core.setTempoPercent(100)
            core.setHands(HandSelection.BOTH)
            runCurrent()
            assertEquals(0, writes)
            val before = settingsLoads
            locked = false
            core.retryPieceRead()
            runCurrent()
            assertEquals(ReadState.READY, core.ui.value.pieceRead)
            assertEquals(before, settingsLoads)
            assertEquals(70, core.ui.value.tempoPercent)
            assertEquals(HandSelection.LEFT, core.ui.value.hands)
            assertEquals(0, writes)
            core.close()
        }
}

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w1280dp-h800dp-land-mdpi")
class UnifiedReadUiTest {
    @get:Rule val compose = createComposeRule()

    @Test
    fun loadingPieceKeepsPerformReachableWithBeginGatedRatherThanDisablingEntry() {
        val scope = TestScope()
        val score = fixtureScore("twinkle")
        val memory = readReviewProfiles()
        val pending = CompletableDeferred<Map<String, PieceSettings>>()
        val store =
            object : ProfileStore by memory {
                override fun settings(id: String): PieceSettingsStore =
                    if (id == "k1") {
                        object : PieceSettingsStore {
                            override suspend fun load() = pending.await()

                            override suspend fun save(pieces: Map<String, PieceSettings>) = Unit
                        }
                    } else {
                        memory.settings(id)
                    }
            }
        val core = AppCore(scope.backgroundScope, ReadyBackend(score), SilentSynth(), MutableSharedFlow(), profileStore = store)

        fun settle() {
            repeat(3) {
                scope.runCurrent()
                compose.waitForIdle()
            }
        }
        scope.runCurrent()
        core.selectProfile(Profiles.DEFAULT_ID)
        scope.runCurrent()
        core.navigate(Screen.DETAIL)
        core.selectProfile("k1")
        scope.runCurrent()
        compose.setContent {
            val state by core.ui.collectAsState()
            MaterialTheme {
                PieceDetailScreen(core, state, emptyList(), pianoPill = {}, onHistory = {}, wide = true)
            }
        }
        settle()
        assertFalse(core.ui.value.loading)
        assertEquals(ReadState.LOADING, core.ui.value.pieceRead)
        compose.onNodeWithTag("detail-start").performScrollTo().assertIsNotEnabled()
        compose.onNodeWithTag("detail-listen").assertIsNotEnabled()
        compose.onNodeWithTag("detail-perform").assertIsEnabled().performClick()
        settle()
        assertNotNull(core.ui.value.performance)
        core.beginPerformance()
        assertFalse(
            core.ui.value.performance!!
                .begun,
        )
        core.close()
    }
}
