package io.github.lingshf.pianocoach

import io.github.lingshf.pianocoach.score.PageCache
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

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
        val left = File(folder.root, "pages-123.tmp").apply { writeText("half") }
        cache.put("a", pages)
        assertFalse(left.exists())
        assertEquals(pages, cache.get("a"))
    }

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
