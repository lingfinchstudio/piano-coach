package io.github.lingshf.pianocoach

import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertIsEnabled
import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.performClick
import androidx.test.ext.junit.runners.AndroidJUnit4
import io.github.lingshf.pianocoach.history.HistoryStore
import io.github.lingshf.pianocoach.score.FingeringView
import io.github.lingshf.pianocoach.score.LoadedScore
import io.github.lingshf.pianocoach.score.ScoreBackend
import io.github.lingshf.pianocoach.score.ScoreInfo
import io.github.lingshf.pianocoach.ui.ReadState
import io.github.lingshf.pianocoach.ui.Screen
import kotlinx.coroutines.CompletableDeferred
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import pianocoach.practice.HistoryEntry
import pianocoach.score.PerformanceScore
import pianocoach.score.Scales
import java.io.File
import java.io.IOException

/** A scale's detail after a failed history read: the calm notice, Start and Listen off, until Try again reads it (#363). */
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w1280dp-h800dp-land-mdpi")
class ScaleReadUiTest {
    @get:Rule val compose = createComposeRule()

    private class FlakyHistory : HistoryStore {
        var failing = true
        var saves = 0

        override suspend fun load(): List<HistoryEntry> = if (failing) throw IOException("busy") else emptyList()

        override suspend fun save(entries: List<HistoryEntry>) {
            saves++
        }
    }

    private class ScaleBackend(
        private val base: ReadyBackend,
        private val twinkle: LoadedScore,
    ) : ScoreBackend by base {
        override suspend fun load(info: ScoreInfo): LoadedScore {
            val scale = Scales.parseId(info.asset) ?: return twinkle
            val performance = requireNotNull(PerformanceScore.parse(Scales.musicXml(scale.first, scale.second)))
            return LoadedScore(info, emptyList(), twinkle.mei, emptyMap(), performance)
        }

        override suspend fun load(
            info: ScoreInfo,
            fingering: FingeringView,
        ) = load(info)
    }

    @Test
    fun aScaleWhoseHistoryCouldNotBeReadOffersTryAgainNotStart() {
        val twinkle = fixtureScore("twinkle")
        val svg = File(fixturesDir, "verovio/twinkle.page1.svg").readText()
        val history = FlakyHistory()
        val rig = FakePianoRig(compose, ScaleBackend(ReadyBackend(twinkle, svg), twinkle), history, screen = Screen.HOME)
        val d = Scales.MAJORS.first { it.slug == "d-major" }
        rig.core.openScale(d)
        rig.settle()
        assertEquals(Screen.DETAIL, rig.core.ui.value.screen)
        assertEquals(ReadState.FAILED, rig.core.ui.value.pieceRead)

        compose.onNodeWithTag("pieceReadFailed").assertIsDisplayed()
        compose.onNodeWithTag("pieceReadBack").assertIsDisplayed()
        for (tag in listOf("detail-start", "detail-listen")) compose.onNodeWithTag(tag).assertIsNotEnabled()
        // Scales are not performed (ux.md "Performance"), so there is no Perform to enable.
        compose.onNodeWithTag("detail-perform").assertDoesNotExist()

        compose.onNodeWithTag("pieceReadRetry").performClick()
        rig.settle()
        assertEquals("still unreadable", ReadState.FAILED, rig.core.ui.value.pieceRead)
        compose.onNodeWithTag("detail-start").assertIsNotEnabled()
        assertEquals(0, history.saves)

        history.failing = false
        compose.onNodeWithTag("pieceReadRetry").performClick()
        rig.settle()
        assertEquals(ReadState.READY, rig.core.ui.value.pieceRead)
        compose.onNodeWithTag("pieceReadFailed").assertDoesNotExist()
        assertTrue("read and never practised: the first-use ladder", rig.core.ui.value.tempoLadder)
        for (tag in listOf("detail-start", "detail-listen")) compose.onNodeWithTag(tag).assertIsEnabled()
        compose.onNodeWithTag("detail-start").performClick()
        rig.settle()
        assertEquals(Screen.PRACTICE, rig.core.ui.value.screen)
    }

    @Test
    fun backLeavesTheUnreadScaleWithoutWriting() {
        val twinkle = fixtureScore("twinkle")
        val history = FlakyHistory()
        val rig = FakePianoRig(compose, ScaleBackend(ReadyBackend(twinkle), twinkle), history, screen = Screen.HOME)
        rig.core.openScale(Scales.MAJORS.first { it.slug == "d-major" })
        rig.settle()
        compose.onNodeWithTag("pieceReadBack").performClick()
        rig.settle()
        assertTrue(rig.core.ui.value.screen != Screen.DETAIL)
        assertEquals(0, history.saves)
    }

    /** A piece whose history is still being read: Perform opens, Begin stays off until the read finishes (#368 review). */
    @Test
    fun aPieceStillBeingReadOpensPerformWithBeginOff() {
        val twinkle = fixtureScore("twinkle")
        val svg = File(fixturesDir, "verovio/twinkle.page1.svg").readText()
        val pending = CompletableDeferred<List<HistoryEntry>>()
        val history =
            object : HistoryStore {
                override suspend fun load() = pending.await()

                override suspend fun save(entries: List<HistoryEntry>) = Unit
            }
        val rig = FakePianoRig(compose, ReadyBackend(twinkle, svg), history, screen = Screen.HOME)
        rig.core.openPiece(twinkle.info)
        rig.settle()
        assertEquals(Screen.DETAIL, rig.core.ui.value.screen)
        assertEquals(ReadState.LOADING, rig.core.ui.value.pieceRead)
        for (tag in listOf("detail-start", "detail-listen")) compose.onNodeWithTag(tag).assertIsNotEnabled()

        compose.onNodeWithTag("detail-perform").assertIsEnabled().performClick()
        rig.settle()
        assertNotNull(rig.core.ui.value.performance)
        compose.onNodeWithTag("performanceBegin").assertIsNotEnabled()

        pending.complete(emptyList())
        rig.settle()
        assertEquals(ReadState.READY, rig.core.ui.value.pieceRead)
        compose.onNodeWithTag("performanceBegin").assertIsEnabled()
    }
}
