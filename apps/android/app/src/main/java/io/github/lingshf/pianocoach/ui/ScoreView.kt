package io.github.lingshf.pianocoach.ui

import android.graphics.Bitmap
import android.graphics.Paint
import android.graphics.Picture
import android.graphics.RectF
import android.os.Handler
import android.os.Looper
import android.util.Log
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.calculateZoom
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.interaction.DragInteraction
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.sizeIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.caverock.androidsvg.RenderOptions
import com.caverock.androidsvg.SVG
import io.github.lingshf.pianocoach.score.ScorePage
import io.github.lingshf.pianocoach.score.StageTimes
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withTimeoutOrNull
import pianocoach.profile.ScoreZoom
import pianocoach.score.PageLayout
import java.util.concurrent.atomic.AtomicInteger
import kotlin.math.roundToInt
import pianocoach.score.Box as PageBox

/** CSS that colours engraved notes by id; the ids come from Verovio (`xmlIdSeed: 1`). */
fun highlightCss(current: Collection<String>, matched: Collection<String>, demo: Collection<String>): String =
    buildString {
        // Verovio hides placeholders through an id-scoped rule that AndroidSVG does not apply.
        append(".placeholder { display: none; }\n")

        fun rule(ids: Collection<String>, color: String) {
            if (ids.isEmpty()) return
            append(ids.joinToString(", ") { "#$it, #$it *" })
            append(" { fill: $color; stroke: $color; color: $color; }\n")
        }
        rule(current, "#1E63D6")
        rule(matched, "#2E9E48")
        rule(demo, "#E07A10")
    }

/**
 * The coloured notes. Each page gets CSS for only the notes it engraves, so a highlight change
 * re-renders just the pages it touches rather than every page of a long score.
 */
data class Highlight(
    val current: Collection<String> = emptyList(),
    val matched: Collection<String> = emptyList(),
    val demo: Collection<String> = emptyList(),
) {
    fun cssFor(pageNoteIds: Set<String>): String =
        if (pageNoteIds.isEmpty()) {
            highlightCss(current, matched, demo)
        } else {
            highlightCss(current.filter { it in pageNoteIds }, matched.filter { it in pageNoteIds }, demo.filter { it in pageNoteIds })
        }

    /**
     * Rings around the heads of the [current] and [demo] notes engraved on [layout]. Drawn over the
     * page in the next frame, they show where the music is at once; re-colouring the notes through
     * CSS re-renders the whole page, which takes tens of milliseconds (perf pass).
     */
    fun ringsOn(layout: PageLayout): List<Ring> =
        demo.mapNotNull { id -> layout.noteHeads[id]?.let { Ring(id, it, DemoColor) } } +
            current.mapNotNull { id -> layout.noteHeads[id]?.let { Ring(id, it, CurrentColor) } }
}

/** A ring drawn around the head of note [id], whose head is at [head] on its page. */
data class Ring(
    val id: String,
    val head: PageBox,
    val color: Color,
)

private val CurrentColor = Color(0xFF1E63D6)
private val DemoColor = Color(0xFFE07A10)

/**
 * The engraved pages, stacked. While [following], the view keeps the whole system of [measure] at
 * its top and the next one in sight when there is room (AN15, R8.11) and tints [measure]; dragging
 * the score calls [onUserScroll], and the follow button ([onFollow]) shows until following resumes.
 * A page that cannot be drawn is reported through [onPageError] rather than left blank.
 *
 * Above the score, − / N% / + change the [zoom] through [onZoom] (AN18), and so does a pinch, shown
 * scaled while the fingers move and engraved again when they lift; N% goes back to 100%, the
 * normal size. Pages engraved at another zoom ([engravedZoom]) are shown scaled to [zoom] at once,
 * the current system staying where it is, until they are engraved again (ux.md "Stability and
 * performance"). With [onNoteTap], tapping near a note head tells which note (to set its finger).
 */
@Composable
fun ScoreView(
    pages: List<ScorePage>,
    engraving: Int,
    highlight: Highlight,
    measure: String?,
    following: Boolean,
    onUserScroll: () -> Unit,
    onFollow: () -> Unit,
    onViewport: (widthDp: Int, heightDp: Int) -> Unit,
    modifier: Modifier = Modifier,
    onPageError: (page: ScorePage, reason: String) -> Unit = { _, _ -> },
    zoom: Int = ScoreZoom.DEFAULT,
    onZoom: (Int) -> Unit = {},
    showZoom: Boolean = true,
    onNoteTap: ((String) -> Unit)? = null,
    engravedZoom: Int = zoom,
) {
    Column(modifier.background(Color.White)) {
        if (showZoom) ZoomBar(zoom, onZoom)
        ScoreColumn(pages, engraving, highlight, measure, following, onUserScroll, onFollow, onViewport, onPageError, zoom, engravedZoom, onZoom, onNoteTap)
    }
}

@Composable
internal fun ZoomBar(
    zoom: Int,
    onZoom: (Int) -> Unit,
) {
    val size = Modifier.sizeIn(minWidth = 40.dp, minHeight = 40.dp)
    Row(Modifier.fillMaxWidth().padding(horizontal = 4.dp), horizontalArrangement = Arrangement.End, verticalAlignment = Alignment.CenterVertically) {
        TextButton(
            onClick = { onZoom(ScoreZoom.zoomOut(zoom)) },
            enabled = zoom > ScoreZoom.MIN,
            modifier = size.testTag("zoomOut").semantics { contentDescription = "Zoom out" },
            contentPadding = PaddingValues(0.dp),
        ) { Text("−", fontSize = 20.sp) }
        TextButton(
            onClick = { onZoom(ScoreZoom.DEFAULT) },
            modifier = size.testTag("zoomReset").semantics { contentDescription = "Zoom $zoom percent, back to 100" },
            contentPadding = PaddingValues(horizontal = 4.dp),
        ) { Text("$zoom%", fontSize = 14.sp) }
        TextButton(
            onClick = { onZoom(ScoreZoom.zoomIn(zoom)) },
            enabled = zoom < ScoreZoom.MAX,
            modifier = size.testTag("zoomIn").semantics { contentDescription = "Zoom in" },
            contentPadding = PaddingValues(0.dp),
        ) { Text("+", fontSize = 20.sp) }
    }
}

@Composable
private fun ColumnScope.ScoreColumn(
    pages: List<ScorePage>,
    engraving: Int,
    highlight: Highlight,
    measure: String?,
    following: Boolean,
    onUserScroll: () -> Unit,
    onFollow: () -> Unit,
    onViewport: (widthDp: Int, heightDp: Int) -> Unit,
    onPageError: (page: ScorePage, reason: String) -> Unit,
    zoom: Int,
    engravedZoom: Int,
    onZoom: (Int) -> Unit,
    onNoteTap: ((String) -> Unit)?,
) {
    // The pinch so far (1 = none): the score is shown scaled by it until the fingers lift.
    var pinch by remember { mutableFloatStateOf(1f) }
    val zoomNow by rememberUpdatedState(zoom)
    val commit by rememberUpdatedState(onZoom)
    val pinchLimits = ScoreZoom.MIN.toFloat() / zoom..ScoreZoom.MAX.toFloat() / zoom
    // Pages of another zoom are shown at the one chosen until engraved again: a zoom shows at once (perf pass).
    val preview = zoom.toFloat() / engravedZoom.coerceAtLeast(1)
    BoxWithConstraints(
        Modifier
            .weight(1f)
            .fillMaxWidth()
            .clipToBounds()
            .testTag("score")
            .pointerInput(Unit) {
                awaitEachGesture {
                    awaitFirstDown(requireUnconsumed = false, pass = PointerEventPass.Initial)
                    var scale = 1f
                    var pinching = false
                    do {
                        val event = awaitPointerEvent(PointerEventPass.Initial)
                        if (event.changes.count { it.pressed } >= 2) {
                            pinching = true
                            scale = (scale * event.calculateZoom()).coerceIn(ScoreZoom.MIN.toFloat() / zoomNow, ScoreZoom.MAX.toFloat() / zoomNow)
                            pinch = scale
                            // Two fingers zoom; the scroll never sees them.
                            event.changes.forEach { it.consume() }
                        }
                    } while (event.changes.any { it.pressed })
                    if (pinching) commit(ScoreZoom.clamp(zoomNow * scale.toDouble()))
                    pinch = 1f
                }
            },
    ) {
        val w = maxWidth.value.toInt()
        val h = maxHeight.value.toInt()
        LaunchedEffect(w, h) { if (w > 0 && h > 0) onViewport(w, h) }
        val scroll = rememberScrollState()
        val userScroll by rememberUpdatedState(onUserScroll)
        LaunchedEffect(scroll) {
            scroll.interactionSource.interactions.collect { if (it is DragInteraction.Start) userScroll() }
        }
        val widthPx = constraints.maxWidth.toFloat()
        val viewportPx = constraints.maxHeight
        val spans = remember(pages, measure, widthPx) { measure?.let { ScoreFollow.spans(pages.map { it.layout }, it, widthPx) } }
        val margin = with(LocalDensity.current) { FOLLOW_MARGIN.toPx() }
        // Only the pages on screen, and a screen's worth above and below, are parsed and drawn: a long
        // score has dozens of pages, and drawing them all held the first one back by seconds (perf pass).
        val heights = remember(pages) { mutableStateMapOf<Int, Int>() }
        val near by remember(pages, widthPx, viewportPx) {
            derivedStateOf { nearPages(pages, heights, widthPx, scroll.value, viewportPx) }
        }
        SideEffect { PageRenderer.near = NearPages(pages, near.mapTo(HashSet()) { pages[it] }) }
        // With reduce motion the score jumps to the next system rather than scrolling there.
        val still = reduceMotion()
        val seen = remember { FollowSeen() }
        LaunchedEffect(spans, following, viewportPx) {
            // Pages engraved again (a zoom, a turn of the device) put the current system back where it was on screen.
            val before = seen.spans.takeIf { seen.pages !== pages }
            seen.pages = pages
            seen.spans = spans
            val (current, next) = spans ?: return@LaunchedEffect
            if (!following) return@LaunchedEffect
            if (before != null) {
                val to = ScoreFollow.anchor(before.first.top - scroll.value, viewportPx, current, next, margin)
                // The taller pages may not be laid out yet, and scrolling past the end stops at it.
                withTimeoutOrNull(ANCHOR_WAIT_MS) { snapshotFlow { scroll.maxValue }.first { it >= to } }
                scroll.scrollTo(to)
                return@LaunchedEffect
            }
            ScoreFollow.target(scroll.value, viewportPx, current, next, margin)?.let { if (still) scroll.scrollTo(it) else scroll.animateScrollTo(it) }
        }
        Column(
            Modifier
                .fillMaxSize()
                .graphicsLayer {
                    val p = pinch.coerceIn(pinchLimits) * preview
                    scaleX = p
                    scaleY = p
                    // Scaled about the current system's top, so it stays where it is until the pages are engraved again.
                    val top = spans?.first?.top?.let { (it - scroll.value) / viewportPx.coerceAtLeast(1) } ?: 0f
                    transformOrigin = TransformOrigin(0.5f, top.coerceIn(0f, 1f))
                    PageRenderer.onZoomShown?.invoke(zoom)
                }.verticalScroll(scroll)
                .testTag("score-scroll"),
        ) {
            pages.forEachIndexed { i, page ->
                val css = remember(page, highlight) { highlight.cssFor(page.layout.noteIds) }
                val rings = remember(page, highlight) { highlight.ringsOn(page.layout) }
                SvgPage(
                    page,
                    engraving,
                    css,
                    rings,
                    measure,
                    i in near,
                    onPageError,
                    Modifier.testTag("score-page-$i").onSizeChanged { heights[i] = it.height },
                    onNoteTap,
                )
            }
        }
        if (!following) {
            Button(onClick = onFollow, modifier = Modifier.align(Alignment.BottomEnd).padding(8.dp).testTag("score-follow")) {
                Text("跟随 Follow")
            }
        }
    }
}

/**
 * Parses and draws engraved pages off the main thread, one at a time: AndroidSVG documents are not
 * thread-safe, and a page takes long enough to render that on the main thread it would delay the
 * demo's note commands. [pending] counts renders not yet shown, for tests that wait for the picture.
 */
const val PAGE_DRAWN = "drawn"
const val PAGE_DRAWING = "drawing"

/** A page away from the viewport: not drawn until it comes near. */
const val PAGE_AWAY = "away"

/**
 * The indices of [pages] within one viewport above and below the visible part of the column scrolled
 * to [scroll]; a page not yet measured is taken to be as tall as its layout says.
 */
internal fun nearPages(
    pages: List<ScorePage>,
    heights: Map<Int, Int>,
    widthPx: Float,
    scroll: Int,
    viewportPx: Int,
): Set<Int> {
    val from = scroll - viewportPx
    val to = scroll + 2 * viewportPx
    var top = 0
    val near = HashSet<Int>()
    for ((i, page) in pages.withIndex()) {
        if (top >= to) break
        val h = heights[i] ?: (widthPx / layoutAspect(page)).roundToInt()
        if (top + h > from) near += i
        top += h
    }
    return near
}

/** The pages and current system the score's follow last saw. */
private class FollowSeen {
    var pages: List<ScorePage>? = null
    var spans: Pair<Span, Span>? = null
}

private fun layoutAspect(page: ScorePage): Float = page.layout.aspect.takeIf { page.layout.systems.isNotEmpty() && it > 0f } ?: 1f

/**
 * The [near] pages of the column showing [pages], that very list: the first page shown early is
 * the same page in the full list, so only the list tells the early column from the full one.
 */
class NearPages(
    val pages: List<ScorePage>,
    val near: Set<ScorePage>,
)

object PageRenderer {
    @OptIn(ExperimentalCoroutinesApi::class)
    val dispatcher: CoroutineDispatcher = Dispatchers.Default.limitedParallelism(1)
    val pending = AtomicInteger(0)

    /** The pages near the viewport, which are the ones drawn; the benchmark waits for them. */
    @Volatile var near: NearPages = NearPages(emptyList(), emptySet())

    /** Told on the main thread each time a page's picture is ready to draw, with its CSS; the benchmark times by it. */
    @Volatile var onPicture: ((page: ScorePage, css: String) -> Unit)? = null

    /** Told on the main thread each time a frame lays the score out shown at a zoom, scaled or engraved; the benchmark times by it. */
    @Volatile var onZoomShown: ((zoom: Int) -> Unit)? = null

    /**
     * Told while a frame's Canvas records the drawing of a page's rings, with their note ids; the benchmark times by it.
     * The time is that of the draw being recorded on the main thread, before the frame is rendered and presented.
     */
    @Volatile var onRings: ((page: ScorePage, ids: List<String>) -> Unit)? = null

    /** How pages are drawn from now on; the benchmark alternates the two to compare them on the same runner. */
    @Volatile var image: PageImage = PageImage.BITMAP
    private val main = Handler(Looper.getMainLooper())

    /**
     * Runs [block] on [dispatcher] and resumes on the main looper, so a composition effect never
     * continues on a worker thread (the Compose test clock would run a frame there). A result that
     * comes after the caller was cancelled is given to [discard] on the main looper.
     */
    suspend fun <T> offMain(
        discard: (T) -> Unit = {},
        block: () -> T,
    ): T =
        suspendCancellableCoroutine { c ->
            val job =
                CoroutineScope(dispatcher).launch {
                    val result = runCatching(block)
                    main.post { if (c.isActive) c.resumeWith(result) else result.onSuccess(discard) }
                }
            c.invokeOnCancellation { job.cancel() }
        }
}

/**
 * How a page reaches the screen. [BITMAP]: the page's Picture is drawn into a GPU bitmap off the
 * main thread, so a frame only draws the bitmap. [PICTURE]: a frame plays the Picture back into
 * its display list on the main thread, which for a dense page blocks it for tens of ms.
 */
enum class PageImage { BITMAP, PICTURE }

/** A page ready for its Canvas: a GPU [bitmap] drawn off the main thread, or else its [picture], played back on the main thread. */
private class PageDrawing(
    val picture: Picture?,
    val bitmap: Bitmap?,
) {
    fun draw(
        c: android.graphics.Canvas,
        width: Float,
        height: Float,
    ) {
        if (bitmap != null) {
            if (!bitmap.isRecycled) c.drawBitmap(bitmap, null, RectF(0f, 0f, width, height), BITMAP_PAINT)
            return
        }
        val pic = picture ?: return
        c.save()
        c.scale(width / pic.width, height / pic.height)
        c.drawPicture(pic)
        c.restore()
    }

    /** Frees the bitmap's memory now rather than at a GC; a display list already holding it keeps its own reference. */
    fun release() {
        bitmap?.recycle()
    }
}

@Composable
private fun SvgPage(
    page: ScorePage,
    engraving: Int,
    css: String,
    rings: List<Ring>,
    measure: String?,
    near: Boolean,
    onPageError: (page: ScorePage, reason: String) -> Unit,
    modifier: Modifier,
    onNoteTap: ((String) -> Unit)? = null,
) {
    val pageError by rememberUpdatedState(onPageError)
    val noteTap by rememberUpdatedState(onNoteTap)
    val taps =
        if (onNoteTap == null) {
            Modifier
        } else {
            Modifier.pointerInput(page) {
                detectTapGestures { o -> page.layout.noteAt(o.x / size.width, o.y / size.height)?.let { noteTap?.invoke(it) } }
            }
        }
    // Until a page is parsed, its layout gives the shape; the last drawing stays until the next is ready.
    var svg by remember(page.svg, engraving) { mutableStateOf<SVG?>(null) }
    var drawing by remember(page.svg, engraving) { mutableStateOf<PageDrawing?>(null) }
    DisposableEffect(drawing) {
        val shown = drawing
        onDispose { shown?.release() }
    }
    // The page's width in pixels, which a bitmap is drawn at; 0 until the page is laid out.
    var widthPx by remember { mutableIntStateOf(0) }
    // The shape stays once known, so a page leaving and coming back does not move the ones below it.
    var ratio by remember(page.svg, engraving) { mutableFloatStateOf(layoutAspect(page)) }
    LaunchedEffect(page.svg, engraving, near) {
        if (!near) {
            // Away from the viewport a page keeps nothing but its shape.
            svg = null
            drawing = null
            return@LaunchedEffect
        }
        if (svg != null) return@LaunchedEffect
        PageRenderer.pending.incrementAndGet()
        try {
            val parsed = PageRenderer.offMain { StageTimes.time("svgParse") { SVG.getFromString(page.svg) } }
            ratio = size(parsed).let { (w, h) -> w / h }
            svg = parsed
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            pageError(page, "the page is not drawable SVG (${e.message ?: e.javaClass.simpleName})")
        } finally {
            PageRenderer.pending.decrementAndGet()
        }
    }
    val image = PageRenderer.image
    LaunchedEffect(svg, css, image, if (image == PageImage.BITMAP) widthPx else 0) {
        val doc = svg ?: return@LaunchedEffect
        if (image == PageImage.BITMAP && widthPx <= 0) return@LaunchedEffect
        val width = widthPx
        PageRenderer.pending.incrementAndGet()
        try {
            // A newer highlight cancels this one; a cancelled render is never shown.
            drawing = PageRenderer.offMain(discard = { it.release() }) { drawPage(doc, css, image, width) }
            PageRenderer.onPicture?.invoke(page, css)
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            pageError(page, "the page could not be rendered (${e.message ?: e.javaClass.simpleName})")
        } finally {
            PageRenderer.pending.decrementAndGet()
        }
    }
    val box = measure?.let { m -> page.layout.systems.firstNotNullOfOrNull { s -> s.measures[m]?.let { it to s.box.height } } }
    // Says whether the page shows notes yet, for tests and accessibility services.
    val drawn = drawing != null
    BoxWithConstraints(
        modifier
            .fillMaxWidth()
            .aspectRatio(ratio)
            .onSizeChanged { widthPx = it.width }
            .then(taps)
            .semantics {
                stateDescription =
                    when {
                        drawn -> PAGE_DRAWN
                        near -> PAGE_DRAWING
                        else -> PAGE_AWAY
                    }
            },
    ) {
        box?.let { (b, systemHeight) ->
            // Behind the notes: a tint over the measure, a little above and below its staff lines.
            val pad = systemHeight * MEASURE_PAD
            Box(
                Modifier
                    .offset(maxWidth * b.left, maxHeight * (b.top - pad))
                    .size(maxWidth * (b.right - b.left), maxHeight * (b.height + 2 * pad))
                    .background(MeasureTint)
                    .testTag("score-measure"),
            )
        }
        // The page and its rings are drawn in layers of their own, so a ring or a page nearby does not
        // redraw the page; drawing a page's bitmap is cheap, playing its Picture back is not.
        Canvas(Modifier.fillMaxSize().graphicsLayer {}) {
            val d = drawing ?: return@Canvas
            StageTimes.time("pageDraw") { drawIntoCanvas { d.draw(it.nativeCanvas, size.width, size.height) } }
        }
        Canvas(Modifier.fillMaxSize().graphicsLayer {}) {
            if (drawing == null || rings.isEmpty()) return@Canvas
            for (r in rings) {
                val b = r.head
                val h = (b.bottom - b.top) * size.height
                val grow = h * RING_GROW
                drawOval(
                    r.color,
                    Offset(b.left * size.width - grow, b.top * size.height - grow),
                    Size((b.right - b.left) * size.width + 2 * grow, h + 2 * grow),
                    style = Stroke(width = h * RING_WIDTH),
                )
            }
            PageRenderer.onRings?.invoke(page, rings.map { it.id })
        }
    }
}

/** The document's own size: without one AndroidSVG squashes a viewBox-only SVG. */
private fun size(svg: SVG): Pair<Float, Float> {
    val w = svg.documentWidth.takeIf { it > 0 } ?: svg.documentViewBox?.width() ?: 1f
    val h = svg.documentHeight.takeIf { it > 0 } ?: svg.documentViewBox?.height() ?: 1f
    return w to h
}

private fun render(svg: SVG, css: String): Picture {
    val (w, h) = size(svg)
    return svg.renderToPicture(w.roundToInt().coerceAtLeast(1), h.roundToInt().coerceAtLeast(1), RenderOptions().css(css))
}

/**
 * Off the main thread: records the page's Picture and, for [PageImage.BITMAP], draws it into a GPU
 * bitmap [widthPx] wide, so the main thread only draws the bitmap. A page too large for one bitmap, or
 * a bitmap that cannot be made, is played back from its Picture instead.
 */
private fun drawPage(
    svg: SVG,
    css: String,
    image: PageImage,
    widthPx: Int,
): PageDrawing {
    val picture = StageTimes.time("picture") { render(svg, css) }
    if (image == PageImage.PICTURE) return PageDrawing(picture, null)
    val heightPx = (widthPx.toFloat() * picture.height / picture.width).roundToInt().coerceAtLeast(1)
    if (widthPx > MAX_BITMAP_SIDE || heightPx > MAX_BITMAP_SIDE || widthPx.toLong() * heightPx > MAX_BITMAP_PIXELS) {
        Log.w(TAG, "page of ${widthPx}x$heightPx px is too large for a bitmap; drawing its picture")
        return PageDrawing(picture, null)
    }
    return try {
        PageDrawing(null, StageTimes.time("bitmap") { Bitmap.createBitmap(picture, widthPx, heightPx, Bitmap.Config.HARDWARE) })
    } catch (e: RuntimeException) {
        Log.w(TAG, "could not draw the page into a bitmap; drawing its picture", e)
        PageDrawing(picture, null)
    }
}

private const val TAG = "ScoreView"
private const val MAX_BITMAP_SIDE = 8192
private const val MAX_BITMAP_PIXELS = 16L * 1024 * 1024
private val BITMAP_PAINT = Paint(Paint.FILTER_BITMAP_FLAG)

private const val MEASURE_PAD = 0.15f

// A ring clears its note head by this much of the head's height, and is this thick.
private const val RING_GROW = 0.35f
private const val RING_WIDTH = 0.22f

// Room kept above the current system when following, clear of the view's edge.
private val FOLLOW_MARGIN = 8.dp

/** How long the follow waits for pages engraved again to be laid out before anchoring on them. */
private const val ANCHOR_WAIT_MS = 500L
private val MeasureTint = Color(0x331E63D6)

/** Verovio scale for the screen at 100% zoom: larger notation on tablets. */
fun verovioScaleFor(widthDp: Int): Int = if (widthDp >= 840) 55 else 42
