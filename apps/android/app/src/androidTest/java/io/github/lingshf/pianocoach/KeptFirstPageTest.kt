package io.github.lingshf.pianocoach

import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import io.github.lingshf.pianocoach.score.FirstPage
import io.github.lingshf.pianocoach.score.LoadView
import io.github.lingshf.pianocoach.score.ScoreEngine
import io.github.lingshf.pianocoach.score.ScoreInfo
import io.github.lingshf.pianocoach.score.ScorePage
import io.github.lingshf.pianocoach.score.StageTimes
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File

/** ux.md "Kept pages": an open with kept pages shows their first page while Verovio loads, and a damaged entry is only a miss. */
@RunWith(AndroidJUnit4::class)
class KeptFirstPageTest {
    private val target = InstrumentationRegistry.getInstrumentation().targetContext
    private val kept = File(target.cacheDir, ScoreEngine.PAGE_CACHE_DIR)

    private fun entries() = kept.listFiles { f -> f.name.endsWith(".pages") }.orEmpty().toList()

    /** Opens [info] as the app does, for the view; the first page told during load, and the pages render gives. */
    private suspend fun open(
        engine: ScoreEngine,
        info: ScoreInfo,
    ): Pair<ScorePage, List<ScorePage>> {
        val first = CompletableDeferred<ScorePage>()
        val loaded = withContext(LoadView(W, H, SCALE) + FirstPage { first.complete(it) }) { engine.load(info) }
        val told = withTimeout(TIMEOUT_MS) { first.await() }
        return told to withContext(FirstPage {}) { engine.render(loaded, W, H, SCALE) }
    }

    @Test
    fun keptPagesShowTheirFirstPageAndADamagedEntryIsEngravedAgain() =
        runBlocking {
            val engine = ScoreEngine(target)
            val assets = InstrumentationRegistry.getInstrumentation().context.assets
            kept.listFiles()?.forEach { it.delete() }
            val info = engine.importScore({ NAME }) { assets.open("complex/$NAME") }
            try {
                // Verovio's own ids (systems, pages) count from the options the last layout left, so the engine's
                // very first engraving differs from later ones in them; engraved once, later ones compare.
                open(engine, info)
                engine.awaitPageCacheWrites()
                kept.listFiles()?.forEach { it.delete() }
                val engraved = open(engine, info).second
                engine.awaitPageCacheWrites()
                assertEquals("pages kept", 1, entries().size)

                StageTimes.reset()
                val (told, pages) = open(engine, info)
                val stages = StageTimes.reset()
                assertFalse("kept pages are neither laid out nor drawn: $stages", "layout" in stages || "toSvg" in stages)
                assertSame("render's first page is the one load told", told, pages[0])
                assertEquals(engraved.map { it.svg }, pages.map { it.svg })

                entries().single().writeBytes(byteArrayOf(1, 2, 3))
                StageTimes.reset()
                val (toldAgain, again) = open(engine, info)
                assertTrue("a damaged entry is engraved again", "toSvg" in StageTimes.reset())
                assertSame(toldAgain, again[0])
                assertEquals(engraved.map { it.svg }, again.map { it.svg })
                engine.awaitPageCacheWrites()
                assertTrue("the entry is stored again whole", entries().single().length() > 3)
            } finally {
                engine.deleteScore(info)
            }
        }

    private companion object {
        const val NAME = "synthetic-single-staff.musicxml"
        const val W = 800
        const val H = 1000
        const val SCALE = 40
        const val TIMEOUT_MS = 30_000L
    }
}
