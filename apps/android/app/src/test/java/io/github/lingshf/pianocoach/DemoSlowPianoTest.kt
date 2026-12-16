package io.github.lingshf.pianocoach

import io.github.lingshf.pianocoach.playback.MidiNoteOut
import io.github.lingshf.pianocoach.playback.PianoOutput
import io.github.lingshf.pianocoach.practice.PracticeController
import io.github.lingshf.pianocoach.ui.AppCore
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.asCoroutineDispatcher
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger

/**
 * A piano slow to take messages (a busy Bluetooth link) holds only the demo's own thread: starting, stopping and
 * moving the demo never wait for it on the app's thread, which would freeze the screen (an ANR) for as long as
 * the piano takes.
 */
@OptIn(ExperimentalCoroutinesApi::class)
class DemoSlowPianoTest {
    /** Takes messages only while open; a send while held waits, counted in [waiting]. */
    private class SlowPiano {
        private val gate = Object()
        private var open = true
        val waiting = AtomicInteger()
        val sent = CopyOnWriteArrayList<List<Int>>()
        val notes =
            MidiNoteOut { bytes ->
                synchronized(gate) {
                    waiting.incrementAndGet()
                    while (!open) gate.wait()
                    waiting.decrementAndGet()
                }
                sent += bytes.map { it.toInt() and 0xFF }
            }

        fun hold() = synchronized(gate) { open = false }

        fun release() =
            synchronized(gate) {
                open = true
                gate.notifyAll()
            }
    }

    private fun TestScope.until(
        what: String,
        done: () -> Boolean,
    ) {
        val end = System.nanoTime() + TimeUnit.SECONDS.toNanos(10)
        while (true) {
            runCurrent()
            if (done()) return
            check(System.nanoTime() < end) { "timed out waiting for $what" }
            Thread.sleep(5)
        }
    }

    private val allNotesOff = listOf(0xB0, 123, 0)

    @Test(timeout = 30_000)
    fun startingAndStoppingTheDemoNeverWaitForTheBusyPiano() {
        val thread = Executors.newSingleThreadExecutor()
        try {
            runTest {
                val piano = SlowPiano()
                val core =
                    AppCore(
                        backgroundScope,
                        ReadyBackend(fixtureScore("twinkle")),
                        SilentSynth(),
                        MutableSharedFlow(),
                        PracticeController { 0L },
                        clockMs = { testScheduler.currentTime },
                        pianoOut = MutableStateFlow<PianoOutput>(PianoOutput.Ready("Test piano", "test", piano.notes)),
                        demoContext = thread.asCoroutineDispatcher(),
                    )
                runCurrent()

                fun demoThreadIdle() = thread.submit {}.get(10, TimeUnit.SECONDS)

                // The start's check (All Notes Off) waits at the piano; Listen and Listen again both return.
                piano.hold()
                core.toggleDemo()
                until("the start's check to reach the piano") { piano.waiting.get() > 0 }
                assertFalse(core.ui.value.demoPlaying)
                assertTrue("Listen shows Stop while the piano is checked", core.ui.value.demoStarting)
                core.toggleDemo()
                assertFalse(core.ui.value.demoStarting)
                piano.release()
                until("the start's check to go out") { allNotesOff in piano.sent }
                demoThreadIdle()
                runCurrent()
                assertFalse("a start stopped while its piano was checked never plays", core.ui.value.demoPlaying)
                assertTrue(piano.sent.none { it[0] == 0x90 })

                // A note waits at the piano mid-demo: Listen stops at once, and the release follows that note.
                core.toggleDemo()
                until("the demo's first note") { core.ui.value.demoPlaying && piano.sent.any { it[0] == 0x90 } }
                piano.hold()
                until("a demo note to wait at the piano") { piano.waiting.get() > 0 }
                core.toggleDemo()
                assertFalse(core.ui.value.demoPlaying)
                assertTrue("the note is still waiting", piano.waiting.get() > 0)
                piano.release()
                until("the stop's release") { piano.sent.last() == allNotesOff }
                demoThreadIdle()
                runCurrent()
                assertEquals("nothing reaches the piano after its release", allNotesOff, piano.sent.last())
                assertTrue(piano.notes.released == true)
                assertEquals(null, core.ui.value.pianoStuckNotes)
            }
        } finally {
            thread.shutdownNow()
        }
    }
}
