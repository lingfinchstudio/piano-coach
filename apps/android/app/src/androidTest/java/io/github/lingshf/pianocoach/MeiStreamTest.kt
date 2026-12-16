package io.github.lingshf.pianocoach

import android.os.Debug
import android.os.SystemClock
import android.util.Log
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import io.github.lingshf.pianocoach.score.ScoreEngine
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import pianocoach.score.DomMeiReference
import pianocoach.score.ExpectedEventBuilder

/**
 * A1: on the device's own parser, the streamed MEI reading gives every library piece exactly the index
 * the DOM reading gave, and allocates less. The cost of each is logged (tag A1Mei) for the PR.
 */
@RunWith(AndroidJUnit4::class)
class MeiStreamTest {
    private class Cost {
        var bytes = 0L
        var gcs = 0L
        var gcMs = 0L
        var ms = 0L

        /** False when the runtime did not report its allocation and GC counters; they are then not shown as 0. */
        var counted = true

        override fun toString() =
            if (counted) "${bytes / 1_048_576} MiB allocated, $gcs GCs, $gcMs ms in GC, $ms ms" else "allocation unavailable, $ms ms"
    }

    private fun stat(name: String) = Debug.getRuntimeStat(name)?.toLongOrNull()

    private fun <T> measure(
        cost: Cost,
        work: () -> T,
    ): T {
        val before = COUNTERS.map(::stat)
        val start = SystemClock.elapsedRealtime()
        val result = work()
        cost.ms += SystemClock.elapsedRealtime() - start
        val after = COUNTERS.map(::stat)
        if (before.any { it == null } || after.any { it == null }) {
            cost.counted = false
        } else {
            cost.bytes += after[0]!! - before[0]!!
            cost.gcs += after[1]!! - before[1]!!
            cost.gcMs += after[2]!! - before[2]!!
        }
        return result
    }

    @Test
    fun everyLibraryMeiIndexesAsTheDomReadingDidWithLessGarbage() {
        val engine = ScoreEngine(InstrumentationRegistry.getInstrumentation().targetContext)
        try {
            runBlocking {
                val pieces = engine.listScores().filter { !it.imported && it.piece != null }
                assertEquals(43, pieces.size)
                val dom = Cost()
                val stream = Cost()
                var largest = 0
                for ((i, info) in pieces.withIndex()) {
                    val (mei, partId) = engine.meiOf(info)
                    largest = maxOf(largest, mei.length)
                    // Alternated, so neither reading is always charged for the collection the other one started.
                    val want: ExpectedEventBuilder.MeiIndex
                    val got: ExpectedEventBuilder.MeiIndex
                    if (i % 2 == 0) {
                        want = measure(dom) { DomMeiReference.parseMei(mei, partId) }
                        got = measure(stream) { ExpectedEventBuilder.parseMei(mei, partId) }
                    } else {
                        got = measure(stream) { ExpectedEventBuilder.parseMei(mei, partId) }
                        want = measure(dom) { DomMeiReference.parseMei(mei, partId) }
                    }
                    assertEquals(info.asset, want, got)
                    assertEquals("${info.asset} notes order", want.notes.toList(), got.notes.toList())
                    assertEquals("${info.asset} together order", want.together.toList(), got.together.toList())
                    assertEquals("${info.asset} pitches order", want.pitches.toList(), got.pitches.toList())
                    assertEquals(
                        "${info.asset} articulations order",
                        want.articulations.map { (k, v) -> k to v.toList() },
                        got.articulations.map { (k, v) -> k to v.toList() },
                    )
                }
                Log.i(TAG, "parseMei over ${pieces.size} library pieces (largest MEI ${largest / 1024} KiB): DOM $dom; streamed $stream")
                assertTrue("the runtime reported no allocation counters", stream.counted && dom.counted)
                assertTrue("streamed $stream, DOM $dom", stream.bytes < dom.bytes)
            }
        } finally {
            engine.close()
        }
    }

    private companion object {
        const val TAG = "A1Mei"
        val COUNTERS = listOf("art.gc.bytes-allocated", "art.gc.gc-count", "art.gc.gc-time")
    }
}
