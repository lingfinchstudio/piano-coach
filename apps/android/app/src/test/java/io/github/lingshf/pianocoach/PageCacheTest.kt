package io.github.lingshf.pianocoach

import io.github.lingshf.pianocoach.score.PageCache
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeFalse
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.concurrent.thread

class PageCacheTest {
    @get:Rule val folder = TemporaryFolder()

    private val pages = listOf("<svg id=\"1\">é</svg>", "", "<svg id=\"3\"/>")

    private fun entry(
        dir: File,
        key: String,
    ) = File(dir, "$key.pages")

    @Test
    fun pagesStoredComeBackTheSame() {
        val cache = PageCache(folder.root)
        cache.put("a", pages)
        assertEquals(pages, cache.get("a"))
        assertNull(cache.get("b"))
    }

    @Test
    fun aTruncatedEntryIsDroppedNotRead() {
        val cache = PageCache(folder.root)
        cache.put("a", pages)
        val file = entry(folder.root, "a")
        file.writeBytes(file.readBytes().copyOf(file.length().toInt() - 3))
        assertNull(cache.get("a"))
        assertFalse(file.exists())
    }

    @Test
    fun aDamagedEntryIsDroppedNotRead() {
        val cache = PageCache(folder.root)
        cache.put("a", pages)
        val file = entry(folder.root, "a")
        val bytes = file.readBytes()
        bytes[14] = (bytes[14] + 1).toByte()
        file.writeBytes(bytes)
        assertNull(cache.get("a"))
        assertFalse(file.exists())
    }

    @Test
    fun aForeignFileIsDroppedNotRead() {
        val cache = PageCache(folder.root)
        entry(folder.root, "a").writeBytes(byteArrayOf(0x7f, 0x7f, 0x7f, 0x7f, 0x7f, 0x7f, 0x7f, 0x7f))
        assertNull(cache.get("a"))
        assertFalse(entry(folder.root, "a").exists())
    }

    @Test
    fun theLeastRecentlyUsedEntryGoesFirstWhenFull() {
        val page = "x".repeat(1000)
        val cache = PageCache(folder.root, maxBytes = 2500)
        cache.put("old", listOf(page))
        cache.put("used", listOf(page))
        entry(folder.root, "old").setLastModified(1_000_000)
        entry(folder.root, "used").setLastModified(2_000_000)
        cache.put("new", listOf(page))
        assertNull(cache.get("old"))
        assertEquals(listOf(page), cache.get("used"))
        assertEquals(listOf(page), cache.get("new"))
    }

    @Test
    fun aTemporaryFileLeftByAKilledWriteIsRemovedOnTheNextStore() {
        val cache = PageCache(folder.root)
        val left = stale(File(folder.root, "pages-123.tmp").apply { writeText("half") })
        cache.put("a", pages)
        assertFalse(left.exists())
        assertEquals(pages, cache.get("a"))
    }

    @Test
    fun aTemporaryFileAnotherStoreIsStillWritingIsKept() {
        val cache = PageCache(folder.root)
        val writing = File(folder.root, "pages-456.tmp").apply { writeText("half") }
        cache.put("a", pages)
        assertTrue(writing.exists())
    }

    @Test
    fun aSweepWithoutAStoreRemovesWhatWasLeftAndKeepsTheSize() {
        val page = "x".repeat(1000)
        PageCache(folder.root).apply {
            put("old", listOf(page))
            put("used", listOf(page))
            put("new", listOf(page))
        }
        entry(folder.root, "old").setLastModified(1_000_000)
        entry(folder.root, "used").setLastModified(2_000_000)
        entry(folder.root, "new").setLastModified(3_000_000)
        val left = stale(File(folder.root, "pages-123.tmp").apply { writeText("half") })
        val cache = PageCache(folder.root, maxBytes = 2500)
        cache.sweep()
        assertFalse(left.exists())
        assertNull(cache.get("old"))
        assertEquals(listOf(page), cache.get("used"))
        assertEquals(listOf(page), cache.get("new"))
    }

    @Test
    fun aReadWhileTheEntryIsReplacedGetsOneVersionWhole() {
        // Windows will not rename over a file a reader holds open; Android (POSIX) replaces it atomically.
        assumeFalse(System.getProperty("os.name").startsWith("Windows"))
        val cache = PageCache(folder.root)
        val first = listOf("a".repeat(50_000), "b".repeat(50_000))
        val second = listOf("c".repeat(70_000))
        cache.put("k", first)
        val done = AtomicBoolean(false)
        val writer =
            thread {
                repeat(200) { cache.put("k", if (it % 2 == 0) second else first) }
                done.set(true)
            }
        var reads = 0
        while (writer.isAlive || reads < 200) {
            val got = cache.get("k")
            assertTrue("read ${got?.map { it.length }}", got == first || got == second)
            reads++
        }
        writer.join()
        assertTrue("the writer failed", done.get())
        assertTrue(cache.get("k") == first || cache.get("k") == second)
    }

    private fun stale(file: File) = file.apply { setLastModified(System.currentTimeMillis() - PageCache.STALE_TMP_MS - 1000) }

    @Test
    fun theKeyChangesWithEveryPartAndWhereThePartsSplit() {
        val key = PageCache.key("v1", "app", "{zoom:100}", "<xml/>")
        assertEquals(key, PageCache.key("v1", "app", "{zoom:100}", "<xml/>"))
        assertNotEquals(key, PageCache.key("v2", "app", "{zoom:100}", "<xml/>"))
        assertNotEquals(key, PageCache.key("v1", "app2", "{zoom:100}", "<xml/>"))
        assertNotEquals(key, PageCache.key("v1", "app", "{zoom:80}", "<xml/>"))
        assertNotEquals(key, PageCache.key("v1", "app", "{zoom:100}", "<xml />"))
        assertNotEquals(PageCache.key("ab", "c"), PageCache.key("a", "bc"))
    }
}
