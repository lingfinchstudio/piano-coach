package io.github.lingshf.pianocoach.ui

import pianocoach.score.PageLayout
import kotlin.math.roundToInt

/** A vertical extent in px from the top of the score column. */
data class Span(val top: Float, val bottom: Float)

/** Where the score view scrolls to follow the music (AN15); pages are stacked at [widthPx] wide. */
object ScoreFollow {
    /**
     * The system holding [measureId] and the one after it (the same on the last), or null if it is
     * not engraved. Each spans everything drawn for it, slurs and ornaments included (R8.11).
     */
    fun spans(
        pages: List<PageLayout>,
        measureId: String,
        widthPx: Float,
    ): Pair<Span, Span>? {
        val all = ArrayList<Span>()
        var current = -1
        var pageTop = 0f
        for (page in pages) {
            val height = widthPx / page.aspect
            for (s in page.systems) {
                if (measureId in s.measures) current = all.size
                all += Span(pageTop + s.drawnTop * height, pageTop + s.drawnBottom * height)
            }
            pageTop += height
        }
        if (current < 0) return null
        return all[current] to (all.getOrNull(current + 1) ?: all[current])
    }

    /**
     * The scroll position that brings [current] and [next] into a [viewport] px high view scrolled to
     * [scroll], or null when both are already in view. The whole current system goes to the top,
     * [margin] px below it (less when the margin would cut the system off), so a new system turns in
     * at once and the music never creeps line by line.
     */
    fun target(
        scroll: Int,
        viewport: Int,
        current: Span,
        next: Span,
        margin: Float = 0f,
    ): Int? {
        val room = (viewport - (current.bottom - current.top)).coerceAtLeast(0f)
        val top = (current.top - margin.coerceAtMost(room)).coerceAtLeast(0f)
        if (top >= scroll && next.bottom <= scroll + viewport) return null
        return top.toInt()
    }

    /**
     * The scroll position for pages engraved again (a zoom, a turn of the device): [current] stays [y]
     * px below the view's top, where it was before, unless it no longer fits there whole; then
     * [target] places it, so the whole current system stays in view.
     */
    fun anchor(
        y: Float,
        viewport: Int,
        current: Span,
        next: Span,
        margin: Float = 0f,
    ): Int {
        val anchored = (current.top - y.coerceIn(0f, viewport.toFloat())).roundToInt().coerceAtLeast(0)
        if (current.top >= anchored && current.bottom <= anchored + viewport) return anchored
        return target(anchored, viewport, current, next, margin) ?: anchored
    }
}
