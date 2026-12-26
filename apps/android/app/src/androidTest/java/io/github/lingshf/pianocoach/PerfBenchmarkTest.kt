package io.github.lingshf.pianocoach

import android.os.Build
import android.os.Debug
import android.os.Looper
import android.os.SystemClock
import android.util.Log
import android.util.Printer
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onAllNodesWithTag
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.compose.ui.test.performSemanticsAction
import androidx.lifecycle.ViewModelProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.filters.LargeTest
import androidx.test.platform.app.InstrumentationRegistry
import io.github.lingshf.pianocoach.input.FakePiano
import io.github.lingshf.pianocoach.score.PageCache
import io.github.lingshf.pianocoach.score.ScoreInfo
import io.github.lingshf.pianocoach.score.ScorePage
import io.github.lingshf.pianocoach.score.StageTimes
import io.github.lingshf.pianocoach.ui.AppUiState
import io.github.lingshf.pianocoach.ui.AppViewModel
import io.github.lingshf.pianocoach.ui.PageImage
import io.github.lingshf.pianocoach.ui.PageRenderer
import io.github.lingshf.pianocoach.ui.ReadState
import io.github.lingshf.pianocoach.ui.Screen
import kotlinx.coroutines.flow.StateFlow
import org.json.JSONArray
import org.json.JSONObject
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import pianocoach.profile.ScoreZoom
import java.io.File
import java.util.Collections

/**
 * The performance baseline: a fixed corpus (smallest, typical, the heaviest pieces) through the real
 * app on the emulator, timing score open to the first page picture ready (recorded for Compose, before the Canvas draws it), a page turn, a zoom re-engraving,
 * the demo start and a played note to its highlight, with the longest main-thread message in each
 * and the peak memory. Writes perf/perf.json to the instrumentation's additional output; CI turns
 * it into the run summary's table (tools/perf_summary.py). It times, it does not judge budgets.
 */
@LargeTest
@RunWith(AndroidJUnit4::class)
class PerfBenchmarkTest {
    @get:Rule val compose = createAndroidComposeRule<MainActivity>()

    private val vm: AppViewModel get() = ViewModelProvider(compose.activity)[AppViewModel::class.java]
    private val piano: FakePiano get() = checkNotNull(vm.fakePiano) { "debug builds have the fake piano" }

    /**
     * The app state, taken on the test thread for the watchdog: reaching [vm] goes through the activity scenario,
     * which waits for the main thread, so the watchdog of a stuck main thread must never touch it.
     */
    @Volatile private var uiState: StateFlow<AppUiState>? = null

    /** A page's picture ready on the main thread, with its time in ms of [now]. */
    private class Picture(
        val at: Double,
        val page: ScorePage,
        val css: String,
    )

    private val pictures: MutableList<Picture> = Collections.synchronizedList(mutableListOf())

    /** A frame drawing the rings around [ids], at [at] ms of [now]. */
    private class Rings(
        val at: Double,
        val ids: List<String>,
    )

    private val rings: MutableList<Rings> = Collections.synchronizedList(mutableListOf())

    /** A frame laying the score out shown at [zoom], at [at] ms of [now]. */
    private class ZoomShown(
        val at: Double,
        val zoom: Int,
    )

    private val zoomsShown: MutableList<ZoomShown> = Collections.synchronizedList(mutableListOf())

    /** When each frame of a wait was advanced, in ms of [now]: the frame that drew a ring tells waiting for a frame from its work. */
    private val frames: MutableList<Double> = Collections.synchronizedList(mutableListOf())

    private fun now() = System.nanoTime() / 1e6

    /** The longest main-looper message since [reset], in ms. */
    private object MainWatch : Printer {
        @Volatile private var max = 0L
        private var start = 0L

        override fun println(x: String) {
            val t = SystemClock.uptimeMillis()
            if (x.startsWith(">")) {
                start = t
            } else if (start > 0) {
                if (t - start > max) max = t - start
                start = 0
            }
        }

        fun reset(): Long = max.also { max = 0 }
    }

    /** Peak memory over the run, sampled every 100 ms. */
    private class MemoryWatch : Thread("perf-memory") {
        @Volatile var running = true

        @Volatile var pssKb = 0L

        @Volatile var nativeBytes = 0L

        @Volatile var javaBytes = 0L

        override fun run() {
            while (running) {
                sample()
                SystemClock.sleep(100)
            }
        }

        fun sample() {
            pssKb = maxOf(pssKb, Debug.getPss())
            nativeBytes = maxOf(nativeBytes, Debug.getNativeHeapAllocatedSize())
            val r = Runtime.getRuntime()
            javaBytes = maxOf(javaBytes, r.totalMemory() - r.freeMemory())
        }

        fun reset() {
            pssKb = 0
            nativeBytes = 0
            javaBytes = 0
        }
    }

    private val memory = MemoryWatch()

    private fun onUi(block: () -> Unit) = compose.runOnUiThread(block)

    /**
     * Polls [condition] without waiting for Compose to be idle, so the time is not that of an idle wait. The test
     * clock drives Compose's frames, so one frame is advanced every 16 ms, as vsync would.
     */
    private fun until(
        what: String,
        timeoutMs: Long = 60_000,
        condition: () -> Boolean,
    ) {
        val end = SystemClock.uptimeMillis() + timeoutMs
        if (uiState == null) uiState = vm.ui
        val waiter = Thread.currentThread()
        // A2: the loop itself can block (a frame waits for a stuck main thread), so it never reaches its own
        // timeout; the watchdog then logs where every thread is.
        val watchdog =
            Thread(
                {
                    try {
                        Thread.sleep(timeoutMs + WATCHDOG_GRACE_MS)
                        Log.e(TAG, "Still waiting ${timeoutMs + WATCHDOG_GRACE_MS} ms for: $what; the wait itself is blocked\n${diagnostics(waiter)}")
                    } catch (e: InterruptedException) {
                        Log.v(TAG, "Done waiting for: $what (${e.javaClass.simpleName})")
                    } catch (e: Throwable) {
                        // An exception escaping this thread would end the instrumentation process.
                        Log.e(TAG, "The watchdog for: $what failed", e)
                    }
                },
                "perf-watchdog",
            ).apply {
                isDaemon = true
                start()
            }
        try {
            var nextFrame = 0L
            while (!condition()) {
                if (SystemClock.uptimeMillis() > end) {
                    val report = diagnostics(waiter)
                    Log.e(TAG, "Timed out after $timeoutMs ms waiting for: $what\n$report")
                    throw AssertionError("Timed out after $timeoutMs ms waiting for: $what\n$report")
                }
                if (SystemClock.uptimeMillis() >= nextFrame) {
                    frames += now()
                    compose.mainClock.advanceTimeByFrame()
                    nextFrame = SystemClock.uptimeMillis() + 16
                }
                SystemClock.sleep(1)
            }
        } finally {
            watchdog.interrupt()
        }
    }

    /**
     * What a stuck wait needs to be told apart: the busy threads (first, as they never block), the app state, the
     * pages near the view and their pictures. Safe on any thread: it never waits for the main thread.
     */
    private fun diagnostics(waiter: Thread): String {
        val threads =
            Thread
                .getAllStackTraces()
                .filterKeys { t -> t === waiter || t.name == "main" || t.name == "verovio" || t.name.startsWith("DefaultDispatcher") }
                .entries
                .joinToString("\n") { (t, stack) ->
                    "  ${t.name} (${t.state}):\n" + stack.take(STACK_FRAMES).joinToString("\n") { "    at $it" }
                }
        val u = uiState?.value ?: return "app state not read yet\n$threads"
        val shown = PageRenderer.near
        val ready = readyPages(shown.pages)
        val nearIndexes = shown.pages.indices.filter { shown.pages[it] in shown.near }
        val missing = nearIndexes.filter { shown.pages[it] !in ready }
        return "screen ${u.screen}, read ${u.pieceRead}, loading ${u.loading}, pages ${u.pages.size}, engraving ${u.engraving}, " +
            "error ${u.error}; shown column ${if (shown.pages === u.pages) "is" else "is not"} the current pages, " +
            "${shown.pages.size} pages, near ${nearIndexes.map { it + 1 }}, without a picture ${missing.map { it + 1 }}, " +
            "renders pending ${PageRenderer.pending.get()}, pictures ${pictures.size}\n$threads"
    }

    /** Where the time went since the last [StageTimes.reset], ms per stage. */
    private fun stages(): JSONObject = JSONObject().apply { StageTimes.reset().toSortedMap().forEach { (k, v) -> put(k, v) } }

    private fun readyPages(pages: List<ScorePage>): Set<ScorePage> {
        val ids = Collections.newSetFromMap(java.util.IdentityHashMap<ScorePage, Boolean>())
        synchronized(pictures) { pictures.forEach { p -> if (pages.any { it === p.page }) ids += p.page } }
        return ids
    }

    /** The pages near the viewport (the ones the score draws), once they are pages of [pages] and all have a picture. */
    private fun nearReady(pages: List<ScorePage>): Set<ScorePage>? {
        // Near pages of the column showing this very list, not of the first page shown before it.
        val shown = PageRenderer.near
        if (shown.pages !== pages) return null
        val near = shown.near
        if (near.isEmpty()) return null
        val ready = readyPages(pages)
        return near.takeIf { it.all { n -> n in ready } }
    }

    private fun lastPicture(
        since: Double,
        pages: Set<ScorePage>,
    ): Double = synchronized(pictures) { pictures.filter { p -> p.at >= since && pages.any { it === p.page } }.maxOf { it.at } }

    private fun firstPicture(
        since: Double,
        page: ScorePage,
    ): Double? = synchronized(pictures) { pictures.firstOrNull { it.at >= since && it.page === page }?.at }

    @Before
    fun setUp() {
        until("profiles read") { vm.core.profiles.value.list != null }
        val list = vm.core.profiles.value.list!!
        val extra = list.profiles.drop(1)
        if (extra.isNotEmpty()) {
            onUi { vm.core.openProfiles() }
            extra.forEach { p -> onUi { assertTrue(vm.core.deleteProfile(p.id)) } }
            onUi { vm.core.closeProfiles() }
        }
        val first =
            vm.core.profiles.value.list!!
                .profiles
                .single()
        if (vm.core.profiles.value.list!!
                .activeId != first.id
        ) {
            onUi { vm.core.selectProfile(first.id) }
        }
        until("first profile active") {
            vm.core.profiles.value.list
                ?.active
                ?.id == first.id
        }
        onUi { vm.core.setZoom(ScoreZoom.DEFAULT) }
        PageRenderer.onPicture = { page, css -> pictures += Picture(now(), page, css) }
        PageRenderer.onRings = { _, ids -> rings += Rings(now(), ids) }
        PageRenderer.onZoomShown = { z -> zoomsShown += ZoomShown(now(), z) }
        Looper.getMainLooper().setMessageLogging(MainWatch)
        memory.start()
    }

    @After
    fun tearDown() {
        PageRenderer.onPicture = null
        PageRenderer.onRings = null
        PageCache.reads = true
        PageRenderer.onZoomShown = null
        Looper.getMainLooper().setMessageLogging(null)
        memory.running = false
    }

    private fun score(id: String): ScoreInfo =
        vm.ui.value.scores
            .first { it.piece?.id == id }

    private fun isLoaded(info: ScoreInfo) =
        vm.ui.value.let { it.selected == info && !it.loading && it.error == null && vm.core.loadedScore?.info == info }

    /**
     * Opens [info] for practice: ms to loaded, to the first page picture ready and to every page near
     * the view picture ready, put as [prefix]LoadMs and so on.
     */
    private fun open(
        info: ScoreInfo,
        out: JSONObject,
        prefix: String = "open",
    ) {
        // Records of other scores would keep their pages in memory.
        pictures.clear()
        frames.clear()
        val before = vm.ui.value.engraving
        MainWatch.reset()
        StageTimes.reset()
        val t0 = now()
        onUi { vm.core.practise(info) }
        until("${info.asset} loaded", 600_000) { isLoaded(info) || vm.ui.value.error != null }
        assertNull(info.asset, vm.ui.value.error)
        val loaded = now()
        // Practice opens once the profile's settings of the piece are read; at start-up they may still be on their way.
        if (vm.ui.value.screen != Screen.PRACTICE) {
            until("${info.asset} read", 60_000) { vm.ui.value.pieceRead == ReadState.READY }
            onUi { vm.core.navigate(Screen.PRACTICE) }
        }
        until("${info.asset} engraved", 300_000) {
            vm.ui.value.engraving > before &&
                vm.ui.value.pages
                    .isNotEmpty()
        }
        val pages = vm.ui.value.pages
        until("${info.asset} first page picture ready", PICTURE_TIMEOUT_MS) { firstPicture(t0, pages.first()) != null }
        val first = firstPicture(t0, pages.first())!!
        until("${info.asset} pages near the view picture ready", PICTURE_TIMEOUT_MS) { nearReady(pages) != null }
        val near = nearReady(pages)!!
        out.put("pages", pages.size)
        out.put("nearPages", near.size)
        out.put("${prefix}LoadMs", loaded - t0)
        out.put("${prefix}FirstPageMs", first - t0)
        out.put("${prefix}NearPagesMs", lastPicture(t0, near) - t0)
        out.put("${prefix}MainBlockMs", MainWatch.reset())
        out.put("${prefix}Stages", stages())
    }

    /** Before each open: the last piece's work on the main thread done, its garbage collected, the memory peaks reset. */
    private fun settle() {
        compose.waitForIdle()
        System.gc()
        memory.reset()
    }

    /** Scrolls to the next page and back: the slowest of the turns, ms until the scroll settled. */
    private fun pageTurn(out: JSONObject) {
        val pages = vm.ui.value.pages.size
        if (pages < 2) return
        compose.waitForIdle()
        MainWatch.reset()
        StageTimes.reset()
        var worst = 0.0
        for (i in listOf(1, minOf(2, pages - 1), 0)) {
            val t0 = now()
            compose.onNodeWithTag("score-page-$i").performScrollTo()
            worst = maxOf(worst, now() - t0)
        }
        out.put("pageTurnMs", worst)
        out.put("pageTurnMainBlockMs", MainWatch.reset())
        // The three turns together.
        out.put("pageTurnStages", stages())
    }

    /**
     * Zooms to 125% and back, the slower of the two: ms to the score shown at the zoom (scaled at
     * once, the budget), and to the first page and the pages near the view engraved again and
     * picture ready (no budget).
     */
    private fun zoom(out: JSONObject) {
        MainWatch.reset()
        StageTimes.reset()
        var shown = 0.0
        var first = 0.0
        var all = 0.0
        for (z in listOf(125, ScoreZoom.DEFAULT)) {
            val before = vm.ui.value.engraving
            val t0 = now()
            onUi { vm.core.setZoom(z) }
            until("zoom $z shown", 600_000) { zoomShown(t0, z) != null }
            shown = maxOf(shown, zoomShown(t0, z)!! - t0)
            until("zoom $z engraved", 600_000) { vm.ui.value.engraving > before || vm.ui.value.error != null }
            assertNull(vm.ui.value.error)
            val pages = vm.ui.value.pages
            until("zoom $z first page picture ready", PICTURE_TIMEOUT_MS) { firstPicture(t0, pages.first()) != null }
            first = maxOf(first, firstPicture(t0, pages.first())!! - t0)
            until("zoom $z pages near the view picture ready", PICTURE_TIMEOUT_MS) { nearReady(pages) != null }
            all = maxOf(all, lastPicture(t0, nearReady(pages)!!) - t0)
        }
        out.put("zoomShownMs", shown)
        out.put("zoomFirstPageMs", first)
        out.put("zoomNearPagesMs", all)
        out.put("zoomMainBlockMs", MainWatch.reset())
        // Both zooms, in and back.
        out.put("zoomStages", stages())
    }

    /** When a frame first laid the score out shown at [zoom] after [t0], or null. */
    private fun zoomShown(
        t0: Double,
        zoom: Int,
    ): Double? = synchronized(zoomsShown) { zoomsShown.firstOrNull { it.at >= t0 && it.zoom == zoom }?.at }

    /** Listen: ms from the tap to the first note highlight set in the UI state (audio output is not observed). */
    private fun demo(out: JSONObject) {
        compose.waitForIdle()
        MainWatch.reset()
        val t0 = now()
        onUi { vm.core.toggleDemo() }
        until("demo highlights a note") {
            vm.ui.value.demoHighlight
                .isNotEmpty() ||
                vm.ui.value.error != null ||
                vm.ui.value.audioError != null
        }
        val started = now()
        assertNull(vm.ui.value.error)
        assertNull(vm.ui.value.audioError)
        out.put("demoStartMs", started - t0)
        SystemClock.sleep(1_000)
        onUi { vm.core.toggleDemo() }
        until("demo stopped") { !vm.ui.value.demoPlaying }
        out.put("demoMainBlockMs", MainWatch.reset())
    }

    /** Every note sample of a score over the rounds, and each round's own figures. */
    private class Feedback {
        val state = mutableListOf<Double>()
        val drawn = mutableListOf<Double>()
        val toFrame = mutableListOf<Double>()
        val frameWork = mutableListOf<Double>()
        val screen = mutableListOf<Double>()
        var requested = 0
        var screenExpected = 0
        var mainBlock = 0L
        val rounds = mutableListOf<Map<String, Double?>>()
    }

    /**
     * One round of wait mode with the fake piano: for each of [count] events, ms from the note-on to the
     * cursor moving on (state), to a frame recording the ring around the next note (drawn), and to the
     * page picture with the next note's highlight ready (screen). A drawn sample is split at the start of
     * the frame that drew the ring: note to that frame (toFrame, waiting for a frame) and frame to ring
     * (frameWork, recomposing and recording it). Every expected sample is counted; a
     * missing one is left out of the figures and shows in the counts, which the summary rejects.
     */
    private fun feedback(
        count: Int,
        acc: Feedback,
    ) {
        compose.waitForIdle()
        SystemClock.sleep(500)
        MainWatch.reset()
        frames.clear()
        val state = mutableListOf<Double>()
        val screen = mutableListOf<Double>()
        val drawn = mutableListOf<Double>()
        val toFrame = mutableListOf<Double>()
        val frameWork = mutableListOf<Double>()
        repeat(count) {
            val view = vm.practice.view.value ?: return@repeat
            val cursor = view.cursor
            val pitches = view.current.pitches
            val t0 = now()
            pitches.forEach { assertTrue(piano.noteOn(it)) }
            until("event $cursor matched", 10_000) {
                (
                    vm.practice.view.value
                        ?.cursor ?: -1
                ) > cursor
            }
            state += now() - t0
            val next =
                vm.practice.view.value!!
                    .current.noteIds
            if (next.isNotEmpty()) {
                acc.screenExpected++
                val rules = next.map { "#$it, #$it *" }

                fun ready() = synchronized(pictures) { pictures.firstOrNull { p -> p.at >= t0 && rules.any { it in p.css } }?.at }

                fun ringed() = synchronized(rings) { rings.firstOrNull { r -> r.at >= t0 && next.any { it in r.ids } }?.at }
                // A timeout is recorded as a missing sample, not a failure, so the other numbers still report.
                runCatching { until("event $cursor ring drawn", 10_000) { ringed() != null } }
                ringed()?.let { ring ->
                    drawn += ring - t0
                    // The last frame started before the ring was recorded, and after the note.
                    synchronized(frames) { frames.lastOrNull { it in t0..ring } }?.let { frame ->
                        toFrame += frame - t0
                        frameWork += ring - frame
                    }
                }
                runCatching { until("event $cursor highlight picture ready", 10_000) { ready() != null } }
                ready()?.let { screen += it - t0 }
            }
            pitches.forEach { piano.noteOff(it) }
            SystemClock.sleep(150)
        }
        val block = MainWatch.reset()
        acc.requested += count
        acc.state += state
        acc.drawn += drawn
        acc.toFrame += toFrame
        acc.frameWork += frameWork
        acc.screen += screen
        acc.mainBlock = maxOf(acc.mainBlock, block)
        acc.rounds += figures(state, drawn, screen, toFrame, frameWork) + ("feedbackMainBlockMs" to block.toDouble())
    }

    /** Median, p95 and max of each kind of note sample, or null when there is none. */
    private fun figures(
        state: List<Double>,
        drawn: List<Double>,
        screen: List<Double>,
        toFrame: List<Double>,
        frameWork: List<Double>,
    ): Map<String, Double?> {
        val kinds = listOf("State" to state, "Drawn" to drawn, "Screen" to screen, "ToFrame" to toFrame, "FrameWork" to frameWork)
        return kinds
            .flatMap { (kind, xs) ->
                val some = xs.isNotEmpty()
                listOf(
                    "feedback${kind}MedianMs" to (if (some) median(xs) else null),
                    "feedback${kind}P95Ms" to (if (some) p95(xs) else null),
                    "feedback${kind}MaxMs" to xs.maxOrNull(),
                )
            }.toMap()
    }

    /** A score's notes over every round into [out]: the figures of all of them, each round's under "runs". */
    private fun putFeedback(
        acc: Feedback,
        out: JSONObject,
    ) {
        out.put("feedbackRequested", acc.requested)
        out.put("feedbackEvents", acc.state.size)
        out.put("feedbackScreenExpected", acc.screenExpected)
        out.put("feedbackScreenSamples", acc.screen.size)
        out.put("feedbackDrawnSamples", acc.drawn.size)
        figures(acc.state, acc.drawn, acc.screen, acc.toFrame, acc.frameWork).forEach { (k, v) -> if (v != null) out.put(k, v) }
        out.put("feedbackMainBlockMs", acc.mainBlock)
        val runs = out.optJSONObject("runs") ?: JSONObject().also { out.put("runs", it) }
        // A round without a value is null there, which the summary reports as incomplete data.
        acc.rounds.flatMap { it.keys }.distinct().forEach { k ->
            runs.put(k, JSONArray(acc.rounds.map { it[k] ?: JSONObject.NULL }))
        }
    }

    private fun median(xs: List<Double>): Double = xs.sorted()[xs.size / 2]

    /** The nearest-rank 95th percentile. */
    private fun p95(xs: List<Double>): Double = xs.sorted()[(Math.ceil(0.95 * xs.size).toInt() - 1).coerceIn(0, xs.size - 1)]

    /**
     * One score's [rounds] as one: the median of each time, the peak of each memory figure, the median
     * of each stage, and every round's times under "runs". A value missing from any round is left out,
     * so the summary reports the data as incomplete rather than a median of fewer rounds.
     */
    private fun combine(rounds: List<JSONObject>): JSONObject {
        val out = JSONObject().put("rounds", rounds.size)
        val each = JSONObject()
        for (key in rounds.first().keys()) {
            val values = rounds.map { it.opt(key) }
            when {
                values.all { it is Number } -> {
                    val xs = values.map { (it as Number).toDouble() }
                    when {
                        key.startsWith("peak") -> out.put(key, xs.max())
                        key in COUNTS -> out.put(key, values.first())
                        else -> {
                            out.put(key, median(xs))
                            each.put(key, JSONArray(xs))
                        }
                    }
                }
                values.all { it is JSONObject } -> {
                    val stages = values.map { it as JSONObject }
                    val merged = JSONObject()
                    stages.flatMap { it.keys().asSequence().toList() }.distinct().forEach { name ->
                        val xs = stages.mapNotNull { s -> s.optDouble(name).takeUnless { it.isNaN() } }
                        if (xs.size == stages.size) merged.put(name, median(xs))
                    }
                    out.put(key, merged)
                }
            }
        }
        return out.put("runs", each)
    }

    private fun connectFakePiano() {
        compose.waitForIdle()
        if (compose.onAllNodesWithTag("inputStatus").fetchSemanticsNodes().isEmpty()) {
            compose.onNodeWithTag("practiceMenu").performClick()
            compose.onNodeWithTag("practicePiano").performClick()
        }
        compose.onNodeWithTag("inputStatus").performScrollTo()
        compose.onNodeWithTag("use-fake:${piano.name}").performScrollTo().performSemanticsAction(SemanticsActions.OnClick)
        until("fake piano connected", 20_000) { piano.connected.value }
        compose.waitForIdle()
        if (compose.onAllNodesWithTag("sheetDone").fetchSemanticsNodes().isNotEmpty()) {
            compose.onNodeWithTag("sheetDone").performSemanticsAction(SemanticsActions.OnClick)
        }
        compose.waitForIdle()
    }

    @Test
    fun benchmark() {
        until("bundled scores listed") {
            vm.ui.value.scores
                .isNotEmpty()
        }
        // One emulator run is noisy (the same code's stages differ by 2x between runs): every score is
        // measured in each of several rounds, and each time reported is the median of its rounds. Each
        // round measures the corpus with pages drawn as bitmaps (shipped) and as Pictures (the baseline),
        // in turn and in alternating order, so the two are compared on the same runner.
        // The budgets are for a piece engraved afresh: these rounds never read pages kept on disk.
        PageCache.reads = false
        val rounds = PageImage.entries.associateWith { CORPUS.associateWith { mutableListOf<JSONObject>() } }
        try {
            repeat(ROUNDS) { round ->
                val order = if (round % 2 == 0) PageImage.entries else PageImage.entries.reversed()
                for (image in order) {
                    PageRenderer.image = image
                    for (entry in CORPUS) {
                        val out = JSONObject()
                        val info = score(entry.first)
                        settle()
                        open(info, out)
                        pageTurn(out)
                        zoom(out)
                        demo(out)
                        memory.sample()
                        out.put("peakPssMb", memory.pssKb / 1024.0)
                        out.put("peakNativeHeapMb", memory.nativeBytes / 1048576.0)
                        out.put("peakJavaHeapMb", memory.javaBytes / 1048576.0)
                        Log.i(TAG, "round ${round + 1} $image: $out")
                        rounds.getValue(image).getValue(entry).add(out)
                    }
                }
            }
        } finally {
            PageRenderer.image = SHIPPED
        }
        // Each piece opened again, its pages kept on disk by the rounds above: the warm open (no budget), drawn
        // the shipped way. Like a cold open it starts settled, never while that piece's pages still fill in.
        PageCache.reads = true
        repeat(ROUNDS) { round ->
            for (entry in CORPUS) {
                settle()
                open(score(entry.first), rounds.getValue(SHIPPED).getValue(entry)[round], "openWarm")
            }
        }
        val combined = { image: PageImage ->
            CORPUS.associateWith {
                combine(rounds.getValue(image).getValue(it))
                    .put("id", it.first)
                    .put("size", it.second)
            }
        }
        val results = combined(SHIPPED)
        val baseline = combined(BASELINE)
        // The demo would play on a connected piano: the played notes come after every demo.
        connectFakePiano()
        // Notes are played in every round too, each score reopened so its notes start from the beginning.
        val notes = CORPUS.associateWith { Feedback() }
        repeat(ROUNDS) { round ->
            for (entry in CORPUS) {
                val info = score(entry.first)
                pictures.clear()
                rings.clear()
                onUi { vm.core.practise(info) }
                until("${info.asset} read", 600_000) { isLoaded(info) && vm.ui.value.pieceRead == ReadState.READY }
                if (vm.ui.value.screen != Screen.PRACTICE) onUi { vm.core.navigate(Screen.PRACTICE) }
                until("${info.asset} reopened", 600_000) {
                    isLoaded(info) &&
                        vm.practice.view.value != null &&
                        vm.ui.value.pages
                            .isNotEmpty()
                }
                until("${info.asset} pages near the view drawn", PICTURE_TIMEOUT_MS) { nearReady(vm.ui.value.pages) != null }
                val acc = notes.getValue(entry)
                feedback(FEEDBACK_EVENTS, acc)
                Log.i(TAG, "notes round ${round + 1} ${entry.first}: ${acc.rounds.last()}")
            }
        }
        for (entry in CORPUS) {
            val out = results.getValue(entry)
            putFeedback(notes.getValue(entry), out)
            Log.i(TAG, out.toString())
        }
        val report =
            JSONObject()
                .put("device", "${Build.MANUFACTURER} ${Build.MODEL} API ${Build.VERSION.SDK_INT} ${Build.SUPPORTED_ABIS.first()}")
                .put("build", BuildConfig.BUILD_TYPE)
                .put("scores", JSONArray(CORPUS.map { results.getValue(it) }))
                .put(
                    "ab",
                    JSONObject()
                        .put("variable", "pageImage")
                        .put("shipped", SHIPPED.name.lowercase())
                        .put("baseline", BASELINE.name.lowercase())
                        .put("scores", JSONArray(CORPUS.map { baseline.getValue(it) })),
                )
        val dir =
            InstrumentationRegistry.getArguments().getString("additionalTestOutputDir")?.let(::File)
                ?: File(compose.activity.externalMediaDirs.first(), "additional_test_output")
        File(dir, "perf").apply { mkdirs() }.resolve("perf.json").writeText(report.toString(2))
        assertEquals(CORPUS.size, report.getJSONArray("scores").length())
    }

    private companion object {
        const val TAG = "PerfBenchmark"

        /** A page's picture comes seconds after its engraving; waiting minutes for it only hides a lost one (A2). */
        const val PICTURE_TIMEOUT_MS = 120_000L

        /** How long past its timeout a blocked wait goes before the watchdog logs the threads. */
        const val WATCHDOG_GRACE_MS = 30_000L

        /** Frames of each thread's stack in a diagnostic. */
        const val STACK_FRAMES = 15

        /** Notes played per score in each round: 60 over the rounds, so a p95 is of enough of them. */
        const val FEEDBACK_EVENTS = 12

        /** Rounds over the corpus; each time is the median of them. */
        const val ROUNDS = 5

        /** How the app draws pages; the benchmark's scores are of it, the "ab" section of the other way. */
        val SHIPPED = PageImage.BITMAP

        /** The other way, measured in the same rounds for the comparison. */
        val BASELINE = PageImage.entries.single { it != SHIPPED }

        /** Counts, the same in every round, not times. */
        val COUNTS = setOf("pages", "nearPages")

        /** Piece id and MusicXML size: smallest, typical, then the heaviest bundled pieces. */
        val CORPUS =
            listOf(
                "mary-had-a-little-lamb" to "6 KB",
                "petzold-minuet-in-g" to "87 KB",
                "chopin-nocturne-op9-no2" to "576 KB",
                "debussy-clair-de-lune" to "746 KB",
                "beethoven-moonlight-3" to "2.2 MB",
            )
    }
}
