package pianocoach.drill

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.long
import pianocoach.score.SightExcerpt
import pianocoach.score.SightReading
import kotlin.random.Random

/**
 * One finished sight-reading excerpt (docs/ux.md "Sight-reading"): its [level], [identity] and the R6.8 counts,
 * stars (R9) and mean timing offset of its one pass.
 */
data class SightRecord(
    val finishedAtMs: Long,
    val level: Int,
    val identity: String,
    val totalEvents: Int,
    val firstTryEvents: Int,
    val wrongNotes: Int,
    val missedEvents: Int,
    val stars: Int,
    val meanOffsetMs: Int?,
) {
    /** First-try events over all events, as R9 counts them, rounded half up; 0 for an empty excerpt. */
    val percent: Int get() = if (totalEvents == 0) 0 else ((200L * firstTryEvents + totalEvents) / (2L * totalEvents)).toInt()
}

/** The level and run reached after a profile's excerpts (docs/ux.md "Sight-reading", Adapting). */
data class SightLevel(
    val level: Int,
    val threeStars: Int,
    val lowStars: Int,
)

object SightLevels {
    const val RUN = 2
    const val UNSEEN = 50

    /** The run after [records] (any order): each record starts at its own level; two 3-star or two 0–1 star excerpts in a row move it. */
    fun of(records: List<SightRecord>): SightLevel {
        var state = SightLevel(1, 0, 0)
        for (r in records.sortedBy { it.finishedAtMs }) state = after(if (r.level == state.level) state else SightLevel(r.level, 0, 0), r.stars)
        return state
    }

    /** The run after one more excerpt with [stars] at [state]'s level. */
    fun after(
        state: SightLevel,
        stars: Int,
    ): SightLevel {
        val three = if (stars == 3) state.threeStars + 1 else 0
        val low = if (stars <= 1) state.lowStars + 1 else 0
        return when {
            three >= RUN && state.level < SightReading.MAX_LEVEL -> SightLevel(state.level + 1, 0, 0)
            low >= RUN && state.level > 1 -> SightLevel(state.level - 1, 0, 0)
            else -> SightLevel(state.level, three, low)
        }
    }

    /**
     * A new excerpt at [level] that is none of the [UNSEEN] newest of [records] and not [shown]. Gives up after
     * [tries] draws and returns the last one, so a level with few excerpts never hangs.
     */
    fun unseen(
        level: Int,
        records: List<SightRecord>,
        shown: String?,
        random: Random,
        tries: Int = 1_000,
    ): SightExcerpt {
        val seen =
            records
                .sortedByDescending { it.finishedAtMs }
                .take(UNSEEN)
                .map { it.identity }
                .toSet() + listOfNotNull(shown)
        var e = SightReading.excerpt(level, random)
        var n = 1
        while (e.identity in seen && n < tries) {
            e = SightReading.excerpt(level, random)
            n++
        }
        return e
    }
}

/** `sightreading-<profile>.json`: every saved excerpt of one profile, newest first. */
object SightFile {
    const val VERSION = 1
    const val MAX_EVENTS = 1_000

    fun encode(records: List<SightRecord>): String =
        JsonObject(
            mapOf(
                "version" to JsonPrimitive(VERSION),
                "excerpts" to JsonArray(records.sortedByDescending { it.finishedAtMs }.map(::toJson)),
            ),
        ).toString()

    /** The excerpts in [text], newest first; throws [IllegalArgumentException] if it is not a sight-reading file of this version. One that cannot be read is left out. */
    fun decode(text: String): List<SightRecord> {
        val excerpts =
            try {
                val root = Json.parseToJsonElement(text).jsonObject
                require(root.getValue("version").jsonPrimitive.int == VERSION) { "Unknown sight-reading file version" }
                root.getValue("excerpts").jsonArray
            } catch (e: IllegalArgumentException) {
                throw e
            } catch (e: Exception) {
                throw IllegalArgumentException("Not a sight-reading file", e)
            }
        return excerpts.mapNotNull(::fromJson).sortedByDescending { it.finishedAtMs }
    }

    private fun toJson(r: SightRecord) =
        JsonObject(
            mapOf(
                "finishedAt" to JsonPrimitive(r.finishedAtMs),
                "level" to JsonPrimitive(r.level),
                "identity" to JsonPrimitive(r.identity),
                "totalEvents" to JsonPrimitive(r.totalEvents),
                "firstTryEvents" to JsonPrimitive(r.firstTryEvents),
                "wrongNotes" to JsonPrimitive(r.wrongNotes),
                "missedEvents" to JsonPrimitive(r.missedEvents),
                "stars" to JsonPrimitive(r.stars),
                "meanOffsetMs" to (r.meanOffsetMs?.let(::JsonPrimitive) ?: JsonNull),
            ),
        )

    private fun fromJson(json: JsonElement): SightRecord? =
        try {
            val o = json.jsonObject

            fun int(key: String) = o.getValue(key).jsonPrimitive.int
            val total = int("totalEvents")
            val first = int("firstTryEvents")
            val missed = int("missedEvents")
            val identity = o.getValue("identity").jsonPrimitive.content
            require(int("level") in 1..SightReading.MAX_LEVEL && identity.isNotEmpty())
            // An excerpt has at most 128 onsets; bounding the counts keeps any total over the file from overflowing.
            require(total in 0..MAX_EVENTS && first in 0..total && missed in 0..total - first && int("wrongNotes") in 0..MAX_EVENTS * 10)
            require(int("stars") in 0..3)
            SightRecord(
                finishedAtMs = o.getValue("finishedAt").jsonPrimitive.long,
                level = int("level"),
                identity = identity,
                totalEvents = total,
                firstTryEvents = first,
                wrongNotes = int("wrongNotes"),
                missedEvents = missed,
                stars = int("stars"),
                meanOffsetMs = o["meanOffsetMs"]?.takeIf { it != JsonNull }?.jsonPrimitive?.int,
            )
        } catch (e: Exception) {
            null
        }
}
