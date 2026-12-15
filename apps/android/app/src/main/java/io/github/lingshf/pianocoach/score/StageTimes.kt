package io.github.lingshf.pianocoach.score

import java.util.concurrent.ConcurrentHashMap

/**
 * Wall time spent in each stage of opening and drawing a score, summed since [reset]; the performance
 * benchmark reads it to show where an open or a zoom goes. Recording costs a clock read and a map update.
 */
object StageTimes {
    private val ms = ConcurrentHashMap<String, Double>()

    fun add(
        stage: String,
        millis: Double,
    ) {
        ms.merge(stage, millis, Double::plus)
    }

    inline fun <T> time(
        stage: String,
        block: () -> T,
    ): T {
        val t0 = System.nanoTime()
        try {
            return block()
        } finally {
            add(stage, (System.nanoTime() - t0) / 1e6)
        }
    }

    /** The stages so far, in ms, and clears them. */
    fun reset(): Map<String, Double> = buildMap { ms.keys.toList().forEach { k -> ms.remove(k)?.let { put(k, it) } } }
}
