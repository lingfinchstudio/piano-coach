package pianocoach.score

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.double
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonPrimitive
import org.xml.sax.Attributes
import org.xml.sax.InputSource
import org.xml.sax.helpers.DefaultHandler
import java.io.StringReader
import javax.xml.parsers.SAXParserFactory

/**
 * Builds the ordered expected events of a score from Verovio output (rule R1).
 *
 * Inputs are Verovio's timemap JSON (`includeRests: false`, `includeMeasures: true`),
 * the MEI export, and a pitch lookup (the MEI's own, [MeiIndex.pitches]), all produced with
 * `xmlIdSeed: 1`. This class has no Verovio or Android dependency.
 */
object ExpectedEventBuilder {
    /**
     * Facts about one MEI note that R1 needs. [staff] is the hand within the piano part (R8.1): 1 for
     * its upper (or only) staff, 2 for its lower one and 0 for notes of other parts; a cross-staff
     * note (`note@staff` or `chord@staff`) counts for the staff it is drawn on. [grace] marks grace notes.
     */
    data class MeiNote(
        val staff: Int,
        val measureId: String,
        val measureNumber: Int,
        val tieEnd: Boolean,
        val grace: Boolean = false,
    )

    /**
     * The notes, every measure's number by id (also measures without notes) and the measure ids in
     * written order, so the k-th `<measure>` of the MusicXML (R8.2) is `measureOrder[k]`.
     * [together] gives each note in a chord, or under an arpeggio, all the notes written to start
     * with it; Verovio's timemap spreads an arpeggio's notes out (R8.4 keeps them one event).
     * [pitches] holds each note's MIDI pitch as Verovio's `getMIDIValuesForElement` gives it
     * ([parseMei]), read in the same pass instead of one Verovio lookup per note (AN35).
     */
    data class MeiIndex(
        val notes: Map<String, MeiNote>,
        val measureNumbers: Map<String, Int> = emptyMap(),
        val measureOrder: List<String> = emptyList(),
        val together: Map<String, List<String>> = emptyMap(),
        val pitches: Map<String, Int> = emptyMap(),
        val marks: List<MeiMark> = emptyList(),
        val meterUnits: Map<String, Int> = emptyMap(),
        val articulations: Map<String, Set<String>> = emptyMap(),
    ) {
        /**
         * The pitch of the timemap note [id]. Repeat expansion copies a note as `<id>-rend<N>`, once per
         * level (Verovio's `ExpansionMap`), and the copy keeps the pitch; the nearest written id wins, so a
         * written `foo-rend1` is never read as `foo`. Null when no written note matches.
         */
        fun pitchOf(id: String): Int? {
            var key = id
            while (true) {
                pitches[key]?.let { return it }
                key = EXPANDED_COPY.find(key)?.let { key.substring(0, it.range.first) } ?: return null
            }
        }
    }

    private val EXPANDED_COPY = Regex("-rend\\d+$")

    /** What a performance mark asks of playback (AN36). */
    enum class MarkKind { PEDAL_DOWN, PEDAL_UP, PEDAL_CHANGE, DYNAMIC, CRESCENDO, DIMINUENDO }

    /**
     * A pedal, dynamic or hairpin of the piano, written in [measureId] at MEI `tstamp` (in beats of the
     * measure's meter, from 1) or on note [startId]; a hairpin ends at [tstamp2] (`Xm+B`) or [endId].
     * A dynamic keeps its [text].
     */
    data class MeiMark(
        val kind: MarkKind,
        val measureId: String,
        val tstamp: Double? = null,
        val startId: String? = null,
        val tstamp2: String? = null,
        val endId: String? = null,
        val text: String = "",
    )

    fun build(
        timemapJson: String,
        mei: String,
        hands: HandSelection,
        pitchOf: (noteId: String) -> Int?,
    ): List<ExpectedEvent> = build(parseTimemap(timemapJson), parseMei(mei), hands, pitchOf)

    /** One timemap entry; [tstampMs] and [off] are used by demo playback, [tempo] (BPM) where it is set. */
    data class TimemapEntry(
        val qstamp: Double,
        val on: List<String>,
        val measureOn: String?,
        val tstampMs: Double = 0.0,
        val off: List<String> = emptyList(),
        val tempo: Double? = null,
    )

    /** The score's first marked tempo in quarter notes per minute, 120 if none (R6.1). */
    fun markedBpm(timemap: List<TimemapEntry>): Double =
        timemap.sortedBy { it.qstamp }.firstNotNullOfOrNull { e -> e.tempo?.takeIf { it > 0 } } ?: 120.0

    /**
     * Length in quarters of each measure (by measure number) from the timemap's measure starts; the
     * last measure ends at the timemap's last time. Measures without notes in [mei] are left out.
     */
    fun measureQuarters(
        timemap: List<TimemapEntry>,
        mei: MeiIndex,
    ): Map<Int, Double> {
        val numberOf = mei.notes.values.associate { it.measureId to it.measureNumber }
        val starts = timemap.filter { it.measureOn != null }.distinctBy { it.measureOn }.sortedBy { it.qstamp }
        val end = timemap.maxOfOrNull { it.qstamp } ?: return emptyMap()
        return starts
            .withIndex()
            .mapNotNull { (i, e) ->
                val number = numberOf[e.measureOn] ?: return@mapNotNull null
                val next = starts.getOrNull(i + 1)?.qstamp ?: end
                (number to next - e.qstamp).takeIf { it.second > 0 }
            }.toMap()
    }

    fun parseTimemap(json: String): List<TimemapEntry> =
        Json.parseToJsonElement(json).jsonArray.map { e ->
            val o = e as JsonObject
            TimemapEntry(
                qstamp = o.getValue("qstamp").jsonPrimitive.double,
                on = (o["on"] as? JsonArray)?.map { it.jsonPrimitive.content } ?: emptyList(),
                measureOn = o["measureOn"]?.jsonPrimitive?.content,
                tstampMs = o["tstamp"]?.jsonPrimitive?.double ?: 0.0,
                off = (o["off"] as? JsonArray)?.map { it.jsonPrimitive.content } ?: emptyList(),
                tempo = o["tempo"]?.jsonPrimitive?.double,
            )
        }

    fun build(
        timemap: List<TimemapEntry>,
        mei: MeiIndex,
        hands: HandSelection,
        pitchOf: (noteId: String) -> Int?,
    ): List<ExpectedEvent> {
        val measureStart = HashMap<String, Double>()
        for (entry in timemap) {
            entry.measureOn?.let { measureStart.putIfAbsent(it, entry.qstamp) }
        }
        val events = ArrayList<ExpectedEvent>()
        for (entry in timemap.sortedBy { it.qstamp }) {
            if (entry.on.isEmpty()) continue
            val ids = ArrayList<String>()
            val pitches = sortedSetOf<Int>()
            var note: MeiNote? = null
            for (id in entry.on) {
                val n = mei.notes[id] ?: continue
                if (n.staff !in hands.staves || n.tieEnd) continue
                val pitch = pitchOf(id) ?: continue
                ids += id
                pitches += pitch
                if (note == null) note = n
            }
            val first = note ?: continue
            val start = measureStart[first.measureId] ?: entry.qstamp
            events +=
                ExpectedEvent(
                    measure = first.measureNumber,
                    beat = entry.qstamp - start + 1.0,
                    pitches = pitches.toList(),
                    quarter = entry.qstamp,
                    noteIds = ids,
                )
        }
        return events
    }

    /**
     * Indexes Verovio's MEI. [pianoPartId] is the MusicXML id of the piano part R8.1 chose (Verovio
     * keeps it as the id of that part's `staffDef` or `staffGrp`); without it the piano is guessed.
     * One streamed pass (A1): a DOM of a long score's MEI was tens of megabytes of short-lived objects.
     */
    fun parseMei(
        mei: String,
        pianoPartId: String? = null,
    ): MeiIndex {
        val reader = MeiReader()
        SAXParserFactory
            .newInstance()
            .apply {
                isNamespaceAware = true
                runCatching { setFeature("http://apache.org/xml/features/nonvalidating/load-external-dtd", false) }
            }.newSAXParser()
            .parse(InputSource(StringReader(mei)), reader)
        return reader.index(pianoPartId)
    }

    /**
     * What [parseMei] reads, in document order. The piano's staves are only known at the end (R8.1 looks
     * at every `staffDef`), so staves are kept as written and turned into hands in [index]; a chord's
     * notes and a dynamic's text fill in as they are read.
     */
    private class MeiReader : DefaultHandler() {
        private class RawNote(
            val staff: Int?,
            val measureId: String,
            val measureNumber: Int,
            val tieEnd: Boolean,
            val grace: Boolean,
        )

        private class RawMark(
            val kind: MarkKind,
            val measureId: String,
            val staff: Int?,
            val tstamp: Double?,
            val startId: String?,
            val tstamp2: String?,
            val endId: String?,
        ) {
            var text = ""
        }

        /** A `staffDef` ([n] its own staff) or a `staffGrp` ([staves] every `staffDef` inside it). */
        private class Part(
            val group: Boolean,
            val id: String?,
            val n: Int?,
        ) {
            val staves = ArrayList<Int>()
            val childStaves = ArrayList<Int>()
            var childGroup = false
            val labels = ArrayList<String>()
        }

        /** The pitch attributes of a note and of its first `accid` child, combined in [midi]. */
        private class Pitch(
            val pnum: String,
            val pname: String,
            val oct: String,
            val accidGes: String,
            val accid: String,
        ) {
            var child = false
            var childGes = ""
            var childWritten = ""
        }

        /** An open element and what its descendants inherit: the staff, grace and measure the DOM walk passed down. */
        private class Frame(
            val name: String,
            var staff: Int?,
            var grace: Boolean,
            var measureId: String,
            var measureNumber: Int,
        ) {
            var noteId: String? = null
            var pitch: Pitch? = null
            var chord: MutableList<String>? = null
            var part: Part? = null
            var text: StringBuilder? = null
            var mark: RawMark? = null

            /** The staff group this element opens, if it is one. */
            val group: Part? get() = part?.takeIf { it.group }
        }

        private val stack = ArrayList<Frame>()
        private val chords = ArrayList<MutableList<String>>()
        private val texts = ArrayList<StringBuilder>()
        private val notes = LinkedHashMap<String, RawNote>()
        private val pitches = HashMap<String, Int>()
        private val tieEnds = HashSet<String>()
        private val measures = HashMap<String, Int>()
        private val order = ArrayList<String>()
        private var measureIndex = 0
        private val groups = HashMap<String, List<String>>()
        private val arpeggios = ArrayList<List<String>>()
        private val marks = ArrayList<RawMark>()
        private val meterUnits = HashMap<String, Int>()
        private val artics = ArrayList<Pair<List<String>, String>>()
        private var unit = 4
        private val defs = ArrayList<Int>()
        private val parts = ArrayList<Part>()
        private val staffGroups = ArrayList<Part>()

        override fun startElement(
            uri: String?,
            localName: String?,
            qName: String?,
            attributes: Attributes,
        ) {
            fun attr(name: String) = attributes.getValue("", name) ?: attributes.getValue(name) ?: ""

            fun has(name: String) = attributes.getIndex("", name) >= 0 || attributes.getIndex(name) >= 0

            fun ref(name: String) = attr(name).removePrefix("#").takeIf { it.isNotEmpty() }

            fun firstStaff() = attr("staff").split(' ').firstNotNullOfOrNull { it.toIntOrNull() }
            val xmlId = (attributes.getValue(XML_NS, "id") ?: "").ifEmpty { attributes.getValue("xml:id") ?: "" }.ifEmpty { null }
            val name = localName?.takeIf { it.isNotEmpty() } ?: qName.orEmpty()
            val parent = stack.lastOrNull()
            var s = parent?.staff
            var g = parent?.grace ?: false
            var mId = parent?.measureId ?: ""
            var mN = parent?.measureNumber ?: 0
            val frame = Frame(name, s, g, mId, mN)

            fun addMark(kind: MarkKind): RawMark {
                val mark = RawMark(kind, mId, firstStaff(), attr("tstamp").toDoubleOrNull(), ref("startid"), ref("tstamp2"), ref("endid"))
                marks += mark
                return mark
            }
            when (name) {
                "measure" -> {
                    measureIndex++
                    mId = xmlId ?: "m$measureIndex"
                    mN = attr("n").toIntOrNull() ?: measureIndex
                    measures[mId] = mN
                    order += mId
                    meterUnits[mId] = unit
                }
                "scoreDef" -> attr("meter.unit").toIntOrNull()?.let { unit = it }
                "staffDef" -> {
                    attr("meter.unit").toIntOrNull()?.let { unit = it }
                    val n = attr("n").toIntOrNull()
                    val part = Part(group = false, id = xmlId, n = n)
                    parts += part
                    frame.part = part
                    if (n != null) {
                        defs += n
                        for (f in stack) f.group?.staves?.add(n)
                        parent?.group?.childStaves?.add(n)
                    }
                }
                "staffGrp" -> {
                    val part = Part(group = true, id = xmlId, n = null)
                    parts += part
                    staffGroups += part
                    frame.part = part
                    parent?.part?.takeIf { it.group }?.childGroup = true
                }
                "label" -> if (parent?.part != null) frame.text = StringBuilder()
                "meterSig" -> attr("unit").toIntOrNull()?.let { unit = it }
                "pedal" ->
                    when (attr("dir")) {
                        "down" -> addMark(MarkKind.PEDAL_DOWN)
                        "up" -> addMark(MarkKind.PEDAL_UP)
                        "bounce" -> addMark(MarkKind.PEDAL_CHANGE)
                    }
                "dynam" -> {
                    frame.mark = addMark(MarkKind.DYNAMIC)
                    frame.text = StringBuilder()
                }
                "hairpin" ->
                    when (attr("form")) {
                        "cres" -> addMark(MarkKind.CRESCENDO)
                        "dim" -> addMark(MarkKind.DIMINUENDO)
                    }
                "artic" ->
                    when (parent?.name) {
                        "note" -> artics += listOfNotNull(parent?.noteId) to attr("artic")
                        "chord" -> parent?.chord?.let { artics += it to attr("artic") }
                    }
                "staff" -> s = attr("n").toIntOrNull()
                "tie" -> ref("endid")?.let { tieEnds += it }
                "chord" -> {
                    attr("staff").toIntOrNull()?.let { s = it }
                    if (has("grace")) g = true
                    val chord = ArrayList<String>()
                    frame.chord = chord
                    if (xmlId != null) groups[xmlId] = chord
                    artics += chord to attr("artic")
                }
                "arpeg" ->
                    arpeggios +=
                        attr("plist")
                            .split(' ')
                            .map { it.trim().removePrefix("#") }
                            .filter { it.isNotEmpty() }
                "note" ->
                    if (xmlId != null) {
                        val tie = attr("tie")
                        notes[xmlId] = RawNote(attr("staff").toIntOrNull() ?: s, mId, mN, tie == "t" || tie == "m", g || has("grace"))
                        pitches[xmlId] = 0
                        artics += listOf(xmlId) to attr("artic")
                        for (c in chords) c += xmlId
                        frame.noteId = xmlId
                        frame.pitch =
                            Pitch(
                                pnum = attr("pnum"),
                                pname = attr("pname.ges").ifEmpty { attr("pname") },
                                oct = attr("oct.ges").ifEmpty { attr("oct") },
                                accidGes = attr("accid.ges"),
                                accid = attr("accid"),
                            )
                    }
                "accid" ->
                    parent?.pitch?.takeIf { !it.child }?.let {
                        it.child = true
                        it.childGes = attr("accid.ges")
                        it.childWritten = attr("accid")
                    }
            }
            frame.staff = s
            frame.grace = g
            frame.measureId = mId
            frame.measureNumber = mN
            stack += frame
            frame.chord?.let { chords += it }
            frame.text?.let { texts += it }
        }

        override fun endElement(
            uri: String?,
            localName: String?,
            qName: String?,
        ) {
            val frame = stack.removeAt(stack.lastIndex)
            if (frame.chord != null) chords.removeAt(chords.lastIndex)
            val text = frame.text
            if (text != null) {
                texts.removeAt(texts.lastIndex)
                val mark = frame.mark
                val owner = stack.lastOrNull()?.part
                if (mark != null) mark.text = text.toString().trim() else owner?.labels?.add(text.toString())
            }
            val id = frame.noteId
            val pitch = frame.pitch
            if (id != null && pitch != null) pitches[id] = pitch.midi()
        }

        override fun characters(
            ch: CharArray,
            start: Int,
            length: Int,
        ) {
            for (t in texts) t.append(ch, start, length)
        }

        fun index(pianoPartId: String?): MeiIndex {
            val piano = pianoStaves(pianoPartId)

            // Hand 1 = upper staff, 2 = lower; a piano of one staff (or more than two) is all right hand (R8.1).
            fun hand(n: Int?): Int =
                if (n == null) {
                    0
                } else if (piano.size == 2) {
                    piano.indexOf(n) + 1
                } else if (n in piano) {
                    1
                } else {
                    0
                }
            val drawn = HashMap<String, MeiNote>()
            for ((id, n) in notes) drawn[id] = MeiNote(hand(n.staff), n.measureId, n.measureNumber, n.tieEnd, n.grace)
            for (id in tieEnds) drawn[id]?.let { drawn[id] = it.copy(tieEnd = true) }
            val articulations = HashMap<String, MutableSet<String>>()
            for ((ids, value) in artics) {
                for (a in value.split(' ')) {
                    if (a.isNotEmpty()) ids.forEach { articulations.getOrPut(it) { LinkedHashSet() } += a }
                }
            }
            val pianoMarks =
                marks
                    .filter { m -> m.staff?.let { hand(it) != 0 } ?: true }
                    .map { MeiMark(it.kind, it.measureId, it.tstamp, it.startId, it.tstamp2, it.endId, it.text) }
            val together = HashMap<String, List<String>>()
            for (members in groups.values) members.forEach { together[it] = members }
            for (plist in arpeggios) {
                val members = plist.flatMap { groups[it] ?: listOf(it) }.distinct()
                members.forEach { together[it] = members }
            }
            return MeiIndex(drawn, measures, order, together, pitches, pianoMarks, meterUnits, articulations)
        }

        /**
         * The MEI staff numbers of the piano part (R8.1): those of [partId] when given and present, else
         * the first staff group of exactly two staves, else the first part labelled piano, else the first
         * staff alone; staves 1 and 2 when the MEI declares none.
         */
        private fun pianoStaves(partId: String?): List<Int> {
            if (defs.isEmpty()) return listOf(1, 2)

            fun staves(p: Part): List<Int> = if (p.group) p.staves else listOfNotNull(p.n)
            if (partId != null) {
                parts
                    .firstOrNull { it.id == partId }
                    ?.let(::staves)
                    ?.takeIf { it.isNotEmpty() }
                    ?.let { return it }
            }
            for (g in staffGroups) if (g.childStaves.size == 2 && !g.childGroup) return g.childStaves
            parts
                .firstOrNull { p -> p.labels.any { "piano" in it.lowercase() } }
                ?.let(::staves)
                ?.takeIf { it.isNotEmpty() }
                ?.let { return it }
            return listOf(defs.first())
        }

        /**
         * A note's MIDI pitch as Verovio 6.4 computes it (`Note::GetMIDIPitch`): `pnum`, else the pitch
         * class of `pname.ges`/`pname` altered by its accidental (gestural before written; a child
         * `accid` before the note's own attributes) in octave `oct.ges`/`oct`; 0 without a pitch.
         */
        private fun Pitch.midi(): Int {
            pnum.toIntOrNull()?.let { return it }
            val step = PITCH_CLASS[pname] ?: return 0
            val octave = oct.toIntOrNull() ?: 0
            val ges = if (child && childGes.isNotEmpty()) childGes else accidGes
            val written = if (child && childWritten.isNotEmpty()) childWritten else accid
            val alter = GESTURAL[ges] ?: WRITTEN[written] ?: 0
            return step + alter + (octave + 1) * 12
        }
    }

    private const val XML_NS = "http://www.w3.org/XML/1998/namespace"

    private val PITCH_CLASS = mapOf("c" to 0, "d" to 2, "e" to 4, "f" to 5, "g" to 7, "a" to 9, "b" to 11)
    private val GESTURAL = mapOf("tf" to -3, "ff" to -2, "f" to -1, "n" to 0, "s" to 1, "ss" to 2, "ts" to 3)
    private val WRITTEN =
        mapOf(
            "tf" to -3,
            "ff" to -2,
            "f" to -1,
            "nf" to -1,
            "n" to 0,
            "ns" to 1,
            "s" to 1,
            "ss" to 2,
            "x" to 2,
            "xs" to 3,
            "sx" to 3,
            "ts" to 3,
        )

    /** Parses a `{ "noteId": midiPitch }` map, as exported in the fixtures' `verovio/<score>.pitches.json`. */
    fun parsePitchMap(json: String): Map<String, Int> =
        (Json.parseToJsonElement(json) as JsonObject).mapValues {
            it.value.jsonPrimitive.content
                .toInt()
        }
}
