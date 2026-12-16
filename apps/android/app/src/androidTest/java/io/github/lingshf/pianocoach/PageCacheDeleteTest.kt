package io.github.lingshf.pianocoach

import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import io.github.lingshf.pianocoach.score.ScoreEngine
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File

/** ux.md "Kept pages": pages engraved for an imported score are not kept once it is deleted, however the two overlap. */
@RunWith(AndroidJUnit4::class)
class PageCacheDeleteTest {
    private val target = InstrumentationRegistry.getInstrumentation().targetContext
    private val kept = File(target.cacheDir, ScoreEngine.PAGE_CACHE_DIR)

    private fun entries() =
        kept
            .listFiles { f -> f.name.endsWith(".pages") }
            .orEmpty()
            .map { it.name }
            .toSet()

    @Test
    fun aScoreDeletedWhileItRendersKeepsNoPages() =
        runBlocking {
            val engine = ScoreEngine(target)
            val assets = InstrumentationRegistry.getInstrumentation().context.assets
            kept.listFiles()?.forEach { it.delete() }
            val info = engine.importScore({ NAME }) { assets.open("complex/$NAME") }
            try {
                val loaded = engine.load(info)
                // Without a delete its pages are kept, so the empty folders below are the delete's doing.
                assertTrue(engine.render(loaded, 800, 1000, 40).isNotEmpty())
                engine.awaitPageCacheWrites()
                assertTrue("pages kept before the delete", entries().isNotEmpty())
                // The race: pages engraved, then the whole delete, its clear included, before they reach the writer.
                engine.beforeKeepingPages = { runBlocking { engine.deleteScore(info) } }
                assertTrue(engine.render(loaded, 800, 1000, 45).isNotEmpty())
                engine.beforeKeepingPages = null
                engine.awaitPageCacheWrites()
                assertEquals("pages of a render the delete overtook", emptySet<String>(), entries())
                // Engraved again after the delete, from the copy still in memory: none kept either.
                assertTrue(engine.render(loaded, 800, 1000, 50).isNotEmpty())
                engine.awaitPageCacheWrites()
                assertEquals("pages of a render after the delete", emptySet<String>(), entries())
            } finally {
                engine.beforeKeepingPages = null
                engine.deleteScore(info)
            }
        }

    private companion object {
        const val NAME = "synthetic-single-staff.musicxml"
    }
}
