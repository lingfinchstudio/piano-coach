package io.github.lingshf.pianocoach

import io.github.lingshf.pianocoach.history.HistoryStore
import io.github.lingshf.pianocoach.history.MemoryProfileStore
import io.github.lingshf.pianocoach.history.PieceSettingsStore
import io.github.lingshf.pianocoach.history.ProfileStore
import io.github.lingshf.pianocoach.score.LoadedScore
import io.github.lingshf.pianocoach.score.ScoreBackend
import io.github.lingshf.pianocoach.score.ScoreInfo
import io.github.lingshf.pianocoach.ui.AppCore
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableSharedFlow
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
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicReference

/** #361 R1: switching profiles never waits on, or spins over, the previous profile's reads (M0's regressions). */
@OptIn(ExperimentalCoroutinesApi::class)
class ProfileWakeupTest {
    @Test
    fun aScaleWaitingForHistorySwitchesWithoutWaitingForTheOldHistory() =
        runTest {
            val piece = fixtureScore("twinkle")
            val scale = Scales.MAJORS.first { it.slug == "d-major" }
            val id = Scales.id(scale, 1)
            val pending = CompletableDeferred<List<HistoryEntry>>()
            val memory = MemoryProfileStore(list = Profiles.add(ProfileList(listOf(Profiles.legacyDefault()), null), "k1", "Mia", "cat"))
            memory.settings("k1").save(mapOf(id to PieceSettings(HandSelection.RIGHT, tempoPercent = 85)))
            val store =
                object : ProfileStore by memory {
                    override fun history(id: String): HistoryStore =
                        if (id == Profiles.DEFAULT_ID) {
                            object : HistoryStore {
                                override suspend fun load() = pending.await()

                                override suspend fun save(entries: List<HistoryEntry>) = Unit
                            }
                        } else {
                            memory.history(id)
                        }
                }
            val backend =
                object : ScoreBackend by ReadyBackend(piece) {
                    override suspend fun load(info: ScoreInfo): LoadedScore {
                        val parsed = Scales.parseId(info.asset) ?: return piece
                        return LoadedScore(
                            info,
                            emptyList(),
                            piece.mei,
                            emptyMap(),
                            requireNotNull(PerformanceScore.parse(Scales.musicXml(parsed.first, parsed.second))),
                        )
                    }

                    override suspend fun load(info: ScoreInfo, fingering: io.github.lingshf.pianocoach.score.FingeringView) = load(info)
                }
            val core = AppCore(backgroundScope, backend, SilentSynth(), MutableSharedFlow(), profileStore = store)
            runCurrent()
            core.selectProfile(Profiles.DEFAULT_ID)
            runCurrent()
            core.openScale(scale)
            runCurrent()
            assertTrue(core.ui.value.loading)
            core.selectProfile("k1")
            runCurrent()
            assertFalse("only the previous profile's history is pending", core.ui.value.loading)
            assertEquals(HandSelection.RIGHT, core.ui.value.hands)
            assertEquals(85, core.ui.value.tempoPercent)
            pending.complete(emptyList())
            runCurrent()
            assertEquals(HandSelection.RIGHT, core.ui.value.hands)
        }

    @Test
    fun anInlineReadContinuationDoesNotBlockChoosingTheNextProfile() {
        val piece = fixtureScore("twinkle")
        val pending = CompletableDeferred<Map<String, PieceSettings>>()
        val memory = MemoryProfileStore(list = Profiles.add(ProfileList(listOf(Profiles.legacyDefault()), null), "k1", "Mia", "cat"))
        val store =
            object : ProfileStore by memory {
                override fun settings(id: String): PieceSettingsStore =
                    if (id == Profiles.DEFAULT_ID) {
                        object : PieceSettingsStore {
                            override suspend fun load() = pending.await()

                            override suspend fun save(pieces: Map<String, PieceSettings>) = Unit
                        }
                    } else {
                        memory.settings(id)
                    }
            }
        val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
        val core = AppCore(scope, ReadyBackend(piece), SilentSynth(), MutableSharedFlow(), profileStore = store)
        core.selectProfile(Profiles.DEFAULT_ID)
        core.selectScore(piece.info)
        val returned = CountDownLatch(1)
        val error = AtomicReference<Throwable?>()
        val switch =
            Thread {
                try {
                    core.selectProfile("k1")
                } catch (failure: Throwable) {
                    error.set(failure)
                } finally {
                    returned.countDown()
                }
            }.apply {
                isDaemon = true
                start()
            }
        val finished = returned.await(1, TimeUnit.SECONDS)
        val stack = switch.stackTrace.joinToString("\n")
        try {
            assertTrue("Profile switch is blocked before the next profile's read starts:\n$stack\n${error.get()}", finished && error.get() == null)
        } finally {
            // Release the observed spin without modifying product code or leaving a runaway thread.
            if (!finished) {
                val slot =
                    AppCore::class.java
                        .getDeclaredField("slot")
                        .apply { isAccessible = true }
                        .get(core)!!
                for (name in listOf("settingsRead", "loaded")) {
                    @Suppress("UNCHECKED_CAST")
                    val read =
                        slot.javaClass
                            .getDeclaredField(name)
                            .apply { isAccessible = true }
                            .get(slot) as CompletableDeferred<Boolean>
                    read.complete(false)
                }
            }
            switch.join(2000)
            scope.cancel()
            check(!switch.isAlive) { "Profile-switch worker did not stop after recovery" }
        }
    }
}
