package io.github.lingshf.pianocoach

import io.github.lingshf.pianocoach.score.ScorePage
import io.github.lingshf.pianocoach.ui.nearPages
import org.junit.Assert.assertEquals
import org.junit.Test

class NearPagesTest {
    // Without a layout a page is taken to be square: 100 px tall at 100 px wide.
    private val pages = List(10) { ScorePage("<svg id=\"$it\"/>") }

    @Test
    fun atTheTopOnlyTheFirstScreenAndTheNextAreNear() {
        assertEquals(setOf(0, 1), nearPages(pages, emptyMap(), 100f, scroll = 0, viewportPx = 100))
    }

    @Test
    fun aScreenAboveAndBelowTheViewAreNear() {
        assertEquals(setOf(3, 4, 5, 6), nearPages(pages, emptyMap(), 100f, scroll = 450, viewportPx = 100))
    }

    @Test
    fun measuredHeightsWinOverTheLayout() {
        // Page 0 measured 1000 px tall pushes every other page out of reach.
        assertEquals(setOf(0), nearPages(pages, mapOf(0 to 1000), 100f, scroll = 0, viewportPx = 100))
    }
}
