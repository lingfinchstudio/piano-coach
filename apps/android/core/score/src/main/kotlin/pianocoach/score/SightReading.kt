package pianocoach.score

import kotlin.random.Random

/**
 * The key of a sight-reading excerpt: its tonic's letter [step] (one of `CDEFGAB`) and [alter], its key signature
 * in [fifths] and its scale as semitones above the tonic for degrees 1–7.
 */
data class SightKey(
    val step: Char,
    val alter: Int,
    val fifths: Int,
    val minor: Boolean,
    internal val intervals: IntArray,
) {
    /** "B♭ major", "E minor". */
    val name: String get() = "$step${mapOf(-1 to "♭", 0 to "", 1 to "♯").getValue(alter)} ${if (minor) "minor" else "major"}"

    override fun equals(other: Any?) = other is SightKey && other.name == name && other.intervals.contentEquals(intervals)

    override fun hashCode() = name.hashCode()
}

/** One note of an excerpt: its spelling and length in eighths. */
data class SightNote(
    val step: Char,
    val alter: Int,
    val octave: Int,
    val eighths: Int,
) {
    val midi: Int get() = (octave + 1) * 12 + SIGHT_NATURALS.getValue(step) + alter
}

/** A generated excerpt (docs/ux.md "Sight-reading"); a hand not played has no notes. */
data class SightExcerpt(
    val level: Int,
    val key: SightKey,
    val beats: Int,
    val tempoBpm: Int,
    val measures: Int,
    val right: List<SightNote>,
    val left: List<SightNote>,
) {
    /** The excerpt's identity: key, meter and each hand's pitches and durations in order. */
    val identity: String
        get() {
            fun hand(n: List<SightNote>) = n.joinToString(",") { "${it.midi}/${it.eighths}" }
            return "${key.name}|$beats/4|R:${hand(right)}|L:${hand(left)}"
        }
}

/**
 * Generated sight-reading excerpts (backlog P12 part 1, docs/ux.md "Sight-reading"): six levels of rules, each
 * excerpt drawn with [Random] and written as a MusicXML score. Pure.
 */
object SightReading {
    const val MAX_LEVEL = 6

    private val MAJOR = intArrayOf(0, 2, 4, 5, 7, 9, 11)
    private val NATURAL_MINOR = intArrayOf(0, 2, 3, 5, 7, 8, 10)
    private val HARMONIC_MINOR = intArrayOf(0, 2, 3, 5, 7, 8, 11)

    val C = SightKey('C', 0, 0, false, MAJOR)
    val G = SightKey('G', 0, 1, false, MAJOR)
    val F = SightKey('F', 0, -1, false, MAJOR)
    val D = SightKey('D', 0, 2, false, MAJOR)
    val B_FLAT = SightKey('B', -1, -2, false, MAJOR)
    val A_MINOR = SightKey('A', 0, 0, true, NATURAL_MINOR)
    val A = SightKey('A', 0, 3, false, MAJOR)
    val E_FLAT = SightKey('E', -1, -3, false, MAJOR)
    val E_MINOR = SightKey('E', 0, 1, true, HARMONIC_MINOR)
    val D_MINOR = SightKey('D', 0, -1, true, HARMONIC_MINOR)

    /** The keys of [level]. */
    fun keys(level: Int): List<SightKey> =
        when (level) {
            1, 2 -> listOf(C)
            3, 4 -> listOf(C, G, F)
            5 -> listOf(C, G, F, D, B_FLAT, A_MINOR)
            else -> listOf(C, G, F, D, B_FLAT, A_MINOR, A, E_FLAT, E_MINOR, D_MINOR)
        }

    fun tempo(level: Int): Int = intArrayOf(60, 60, 66, 66, 72, 80)[level - 1]

    fun measures(level: Int): Int = if (level == MAX_LEVEL) 8 else 4

    /** The largest move between two notes of the melody, in scale degrees: steps, then thirds, then up to a fifth. */
    fun maxMove(level: Int): Int =
        when (level) {
            1, 2 -> 1
            3, 4 -> 2
            else -> 4
        }

    /** Melody rhythms of one measure of [beats] quarters at [level], in eighths. */
    fun melodyRhythms(
        level: Int,
        beats: Int,
    ): List<List<Int>> {
        val base =
            if (beats == 4) {
                listOf(listOf(8), listOf(4, 4), listOf(4, 2, 2), listOf(2, 2, 4), listOf(2, 2, 2, 2))
            } else {
                listOf(listOf(4, 2), listOf(2, 4), listOf(2, 2, 2))
            }
        val dotted = if (beats == 4) listOf(listOf(6, 2)) else listOf(listOf(6))
        val eighths =
            if (beats == 4) {
                listOf(listOf(1, 1, 2, 2, 2), listOf(2, 1, 1, 4), listOf(3, 1, 2, 2), listOf(2, 2, 3, 1), listOf(3, 1, 4))
            } else {
                listOf(listOf(1, 1, 2, 2), listOf(3, 1, 2), listOf(2, 1, 1, 2))
            }
        return when {
            level <= 2 -> base
            level <= 4 -> base + dotted
            else -> base + dotted + eighths
        }
    }

    /** Left-hand rhythms of one measure under a melody, from level 4. */
    fun bassRhythms(
        level: Int,
        beats: Int,
    ): List<List<Int>> {
        val long = if (beats == 4) listOf(listOf(8), listOf(4, 4)) else listOf(listOf(6))
        val quarters = if (beats == 4) listOf(listOf(4, 2, 2), listOf(2, 2, 4), listOf(2, 2, 2, 2)) else listOf(listOf(4, 2), listOf(2, 2, 2))
        return if (level == MAX_LEVEL) long + quarters else long
    }

    /** A new excerpt at [level]. */
    fun excerpt(
        level: Int,
        random: Random,
    ): SightExcerpt {
        require(level in 1..MAX_LEVEL) { "level must be 1..$MAX_LEVEL" }
        val keys = keys(level)
        val key = keys[random.nextInt(keys.size)]
        val beats = if (level >= 3 && random.nextBoolean()) 3 else 4
        val measures = measures(level)
        val hand =
            when (level) {
                1 -> ScaleHand.RIGHT
                2 -> ScaleHand.LEFT
                3 -> if (random.nextBoolean()) ScaleHand.RIGHT else ScaleHand.LEFT
                else -> null
            }
        val melodyOctave = if (hand == ScaleHand.LEFT) 3 else 4
        var drawn: List<SightNote>? = null
        while (drawn == null) drawn = melody(level, key, beats, measures, melodyOctave, random)
        val melody: List<SightNote> = drawn
        val bass = if (hand == null) bass(level, key, beats, measures, random) else emptyList()
        return SightExcerpt(
            level = level,
            key = key,
            beats = beats,
            tempoBpm = tempo(level),
            measures = measures,
            right = if (hand == ScaleHand.LEFT) emptyList() else melody,
            left = if (hand == ScaleHand.LEFT) melody else bass,
        )
    }

    /**
     * The five-finger position's lowest degree in [measure] (0-based): the tonic's, except at level 6 where measures
     * 5–6 are on the dominant's.
     */
    fun positionBase(
        level: Int,
        measure: Int,
    ): Int = if (level == MAX_LEVEL && measure in 4..5) 4 else 0

    /** A melody starting and ending on the tonic, or null when the walk drawn cannot end there. */
    private fun melody(
        level: Int,
        key: SightKey,
        beats: Int,
        measures: Int,
        octave: Int,
        random: Random,
    ): List<SightNote>? {
        val rhythms = melodyRhythms(level, beats)
        val move = maxMove(level)
        val notes = mutableListOf<SightNote>()
        var degree = 0
        for (m in 0 until measures) {
            val last = m == measures - 1
            val rhythm = if (last) listOf(beats * 2) else rhythms[random.nextInt(rhythms.size)]
            val base = positionBase(level, m)
            for ((i, eighths) in rhythm.withIndex()) {
                if (m > 0 || i > 0) {
                    degree =
                        if (last) {
                            0
                        } else {
                            val penultimate = m == measures - 2 && i == rhythm.lastIndex
                            val options =
                                (base..base + 4).filter { d ->
                                    d != degree && kotlin.math.abs(d - degree) <= move && (!penultimate || d in 1..move)
                                }
                            // A walk that cannot reach the tonic in time is drawn again.
                            if (options.isEmpty()) return null
                            options[random.nextInt(options.size)]
                        }
                }
                notes += note(key, degree, octave, eighths)
            }
        }
        return notes
    }

    private fun bass(
        level: Int,
        key: SightKey,
        beats: Int,
        measures: Int,
        random: Random,
    ): List<SightNote> {
        val rhythms = bassRhythms(level, beats)
        return (0 until measures).flatMap { m ->
            if (m == measures - 1) {
                listOf(note(key, 0, 3, beats * 2))
            } else {
                rhythms[random.nextInt(rhythms.size)].map { note(key, if (random.nextBoolean()) 0 else -3, 3, it) }
            }
        }
    }

    /** Scale degree [degree] (0 the tonic, negative below it) with the tonic in [octave]. */
    internal fun note(
        key: SightKey,
        degree: Int,
        octave: Int,
        eighths: Int,
    ): SightNote {
        val steps = "CDEFGAB"
        val stepIndex = steps.indexOf(key.step) + degree
        val step = steps[Math.floorMod(stepIndex, 7)]
        val target = SIGHT_NATURALS.getValue(key.step) + key.alter + key.intervals[Math.floorMod(degree, 7)]
        val alter = Math.floorMod(target - SIGHT_NATURALS.getValue(step) + 6, 12) - 6
        return SightNote(step, alter, octave + Math.floorDiv(stepIndex, 7), eighths)
    }

    /** "Sight-reading · Level 2". */
    fun title(level: Int) = "Sight-reading · Level $level"

    /**
     * The score: one piano part, the key signature, the meter, quarter = the level's tempo, a treble staff for the
     * right hand alone, a bass staff for the left hand alone, a grand staff for both; accidentals where the key
     * signature or an earlier note of the same step and octave in the measure does not give the pitch.
     */
    fun musicXml(e: SightExcerpt): String {
        val measure = e.beats * 2
        val both = e.right.isNotEmpty() && e.left.isNotEmpty()
        val sb = StringBuilder()
        sb.append("""<?xml version="1.0" encoding="UTF-8"?>""")
        sb.append("""<score-partwise version="4.0">""")
        sb.append("<work><work-title>").append(title(e.level)).append("</work-title></work>")
        sb.append("""<part-list><score-part id="P1"><part-name>Piano</part-name></score-part></part-list>""")
        sb.append("""<part id="P1">""")
        for (m in 0 until e.measures) {
            sb.append("""<measure number="${m + 1}">""")
            if (m == 0) {
                sb.append("<attributes><divisions>2</divisions>")
                sb.append("<key><fifths>${e.key.fifths}</fifths>${if (e.key.minor) "<mode>minor</mode>" else ""}</key>")
                sb.append("<time><beats>${e.beats}</beats><beat-type>4</beat-type></time>")
                if (both) {
                    sb.append("<staves>2</staves>")
                    sb.append("""<clef number="1"><sign>G</sign><line>2</line></clef>""")
                    sb.append("""<clef number="2"><sign>F</sign><line>4</line></clef></attributes>""")
                } else if (e.right.isNotEmpty()) {
                    sb.append("<clef><sign>G</sign><line>2</line></clef></attributes>")
                } else {
                    sb.append("<clef><sign>F</sign><line>4</line></clef></attributes>")
                }
                sb.append("""<direction placement="above"><direction-type><metronome><beat-unit>quarter</beat-unit>""")
                sb.append("<per-minute>${e.tempoBpm}</per-minute></metronome></direction-type>")
                sb.append("""<sound tempo="${e.tempoBpm}"/></direction>""")
            }
            if (e.right.isNotEmpty()) appendMeasure(sb, e, e.right, m, measure, voice = 1, staff = if (both) 1 else null)
            if (both) sb.append("<backup><duration>$measure</duration></backup>")
            if (e.left.isNotEmpty()) appendMeasure(sb, e, e.left, m, measure, voice = if (both) 5 else 1, staff = if (both) 2 else null)
            if (m == e.measures - 1) sb.append("""<barline location="right"><bar-style>light-heavy</bar-style></barline>""")
            sb.append("</measure>")
        }
        sb.append("</part></score-partwise>")
        return sb.toString()
    }

    /** The notes of [notes] that fall in [index] (0-based), with their start in eighths within the measure. */
    fun inMeasure(
        notes: List<SightNote>,
        index: Int,
        measureEighths: Int,
    ): List<Pair<Int, SightNote>> {
        var at = 0
        val result = mutableListOf<Pair<Int, SightNote>>()
        for (n in notes) {
            if (at / measureEighths == index) result += at % measureEighths to n
            at += n.eighths
        }
        return result
    }

    private fun appendMeasure(
        sb: StringBuilder,
        e: SightExcerpt,
        notes: List<SightNote>,
        index: Int,
        measure: Int,
        voice: Int,
        staff: Int?,
    ) {
        val signature = Scales.signatureAlters(e.key.fifths)
        val shown = HashMap<Pair<Char, Int>, Int>()
        val here = inMeasure(notes, index, measure)
        for ((i, pair) in here.withIndex()) {
            val (start, n) = pair
            sb.append("<note><pitch><step>${n.step}</step>")
            if (n.alter != 0) sb.append("<alter>${n.alter}</alter>")
            sb.append("<octave>${n.octave}</octave></pitch><duration>${n.eighths}</duration>")
            sb.append("<voice>$voice</voice><type>${TYPES.getValue(n.eighths)}</type>")
            if (n.eighths == 3 || n.eighths == 6) sb.append("<dot/>")
            val current = shown[n.step to n.octave] ?: signature.getValue(n.step)
            if (n.alter != current) {
                sb.append("<accidental>${ACCIDENTALS.getValue(n.alter)}</accidental>")
                shown[n.step to n.octave] = n.alter
            }
            if (staff != null) sb.append("<staff>$staff</staff>")
            if (n.eighths == 1) {
                val pairedNext = start % 2 == 0 && here.getOrNull(i + 1)?.second?.eighths == 1
                val pairedPrev = start % 2 == 1 && here.getOrNull(i - 1)?.let { it.second.eighths == 1 && it.first == start - 1 } == true
                if (pairedNext) sb.append("""<beam number="1">begin</beam>""")
                if (pairedPrev) sb.append("""<beam number="1">end</beam>""")
            }
            sb.append("</note>")
        }
    }

    private val TYPES = mapOf(1 to "eighth", 2 to "quarter", 3 to "quarter", 4 to "half", 6 to "half", 8 to "whole")
    private val ACCIDENTALS = mapOf(-1 to "flat", 0 to "natural", 1 to "sharp")
}

private val SIGHT_NATURALS = mapOf('C' to 0, 'D' to 2, 'E' to 4, 'F' to 5, 'G' to 7, 'A' to 9, 'B' to 11)
