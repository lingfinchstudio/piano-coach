package pianocoach.score

import org.w3c.dom.Element
import org.w3c.dom.Node
import pianocoach.score.ExpectedEventBuilder.MarkKind
import pianocoach.score.ExpectedEventBuilder.MeiIndex
import pianocoach.score.ExpectedEventBuilder.MeiMark
import pianocoach.score.ExpectedEventBuilder.MeiNote
import java.io.ByteArrayInputStream
import javax.xml.parsers.DocumentBuilderFactory

/**
 * The DOM reading of Verovio's MEI that [ExpectedEventBuilder.parseMei] replaced (A1), kept verbatim for
 * tests only: the streamed reading must give exactly the same index, in the same order.
 */
object DomMeiReference {
    fun parseMei(
        mei: String,
        pianoPartId: String? = null,
    ): MeiIndex {
        val factory =
            DocumentBuilderFactory.newInstance().apply {
                isNamespaceAware = true
                setFeatureSafe("http://apache.org/xml/features/nonvalidating/load-external-dtd", false)
            }
        val doc = factory.newDocumentBuilder().parse(ByteArrayInputStream(mei.toByteArray(Charsets.UTF_8)))
        val piano = pianoStaves(doc.documentElement, pianoPartId)

        // Hand 1 = upper staff, 2 = lower; a piano of one staff (or more than two) is all right hand (R8.1).
        fun hand(n: Int): Int =
            if (piano.size == 2) {
                piano.indexOf(n) + 1
            } else if (n in piano) {
                1
            } else {
                0
            }
        val notes = HashMap<String, MeiNote>()
        val pitches = HashMap<String, Int>()
        val tieEnds = HashSet<String>()
        val measures = HashMap<String, Int>()
        val order = ArrayList<String>()
        var measureIndex = 0
        val groups = HashMap<String, List<String>>()
        val arpeggios = ArrayList<List<String>>()
        val marks = ArrayList<MeiMark>()
        val meterUnits = HashMap<String, Int>()
        val articulations = HashMap<String, MutableSet<String>>()
        var unit = 4

        fun Element.ref(name: String) = getAttribute(name).removePrefix("#").takeIf { it.isNotEmpty() }

        fun Element.onPiano() = getAttribute("staff").split(' ').firstNotNullOfOrNull { it.toIntOrNull() }?.let { hand(it) != 0 } ?: true

        fun mark(
            e: Element,
            kind: MarkKind,
            measureId: String,
            text: String = "",
        ) {
            if (e.onPiano()) {
                marks +=
                    MeiMark(kind, measureId, e.getAttribute("tstamp").toDoubleOrNull(), e.ref("startid"), e.ref("tstamp2"), e.ref("endid"), text)
            }
        }

        fun articulate(
            ids: List<String>,
            value: String,
        ) = value.split(' ').filter { it.isNotEmpty() }.forEach { a -> ids.forEach { articulations.getOrPut(it) { LinkedHashSet() } += a } }

        fun notesIn(e: Element) = e.getElementsByTagNameNS("*", "note").let { l -> (0 until l.length).mapNotNull { (l.item(it) as Element).xmlId() } }

        fun walk(
            node: Node,
            staff: Int,
            measureId: String,
            measureNumber: Int,
            grace: Boolean = false,
        ) {
            var s = staff
            var g = grace
            var mId = measureId
            var mN = measureNumber
            if (node is Element) {
                when (node.localName ?: node.tagName) {
                    "measure" -> {
                        measureIndex++
                        mId = node.xmlId() ?: "m$measureIndex"
                        mN = node.getAttribute("n").toIntOrNull() ?: measureIndex
                        measures[mId] = mN
                        order += mId
                        meterUnits[mId] = unit
                    }
                    "scoreDef", "staffDef" -> node.getAttribute("meter.unit").toIntOrNull()?.let { unit = it }
                    "meterSig" -> node.getAttribute("unit").toIntOrNull()?.let { unit = it }
                    "pedal" ->
                        when (node.getAttribute("dir")) {
                            "down" -> mark(node, MarkKind.PEDAL_DOWN, mId)
                            "up" -> mark(node, MarkKind.PEDAL_UP, mId)
                            "bounce" -> mark(node, MarkKind.PEDAL_CHANGE, mId)
                        }
                    "dynam" -> mark(node, MarkKind.DYNAMIC, mId, node.textContent.trim())
                    "hairpin" ->
                        when (node.getAttribute("form")) {
                            "cres" -> mark(node, MarkKind.CRESCENDO, mId)
                            "dim" -> mark(node, MarkKind.DIMINUENDO, mId)
                        }
                    "artic" -> {
                        val parent = node.parentNode as? Element
                        val ids =
                            when (parent?.let { it.localName ?: it.tagName }) {
                                "note" -> listOfNotNull(parent.xmlId())
                                "chord" -> notesIn(parent)
                                else -> emptyList()
                            }
                        articulate(ids, node.getAttribute("artic"))
                    }
                    "staff" -> s = node.getAttribute("n").toIntOrNull()?.let(::hand) ?: 0
                    "tie" ->
                        node
                            .getAttribute("endid")
                            .removePrefix("#")
                            .takeIf { it.isNotEmpty() }
                            ?.let { tieEnds += it }
                    "chord" -> {
                        node.getAttribute("staff").toIntOrNull()?.let { s = hand(it) }
                        if (node.hasAttribute("grace")) g = true
                        node.xmlId()?.let { id -> groups[id] = notesIn(node) }
                        articulate(notesIn(node), node.getAttribute("artic"))
                    }
                    "arpeg" ->
                        arpeggios +=
                            node
                                .getAttribute("plist")
                                .split(' ')
                                .map { it.trim().removePrefix("#") }
                                .filter { it.isNotEmpty() }
                    "note" ->
                        node.xmlId()?.let { id ->
                            val tieAttr = node.getAttribute("tie")
                            val drawnOn = node.getAttribute("staff").toIntOrNull()?.let(::hand) ?: s
                            notes[id] = MeiNote(drawnOn, mId, mN, tieAttr == "t" || tieAttr == "m", g || node.hasAttribute("grace"))
                            pitches[id] = meiPitch(node)
                            articulate(listOf(id), node.getAttribute("artic"))
                        }
                }
            }
            var child = node.firstChild
            while (child != null) {
                walk(child, s, mId, mN, g)
                child = child.nextSibling
            }
        }
        walk(doc.documentElement, 0, "", 0)
        for (id in tieEnds) notes[id]?.let { notes[id] = it.copy(tieEnd = true) }
        val together = HashMap<String, List<String>>()
        for (members in groups.values) members.forEach { together[it] = members }
        for (plist in arpeggios) {
            val members = plist.flatMap { groups[it] ?: listOf(it) }.distinct()
            members.forEach { together[it] = members }
        }
        return MeiIndex(notes, measures, order, together, pitches, marks, meterUnits, articulations)
    }

    /**
     * A note's MIDI pitch as Verovio 6.4 computes it (`Note::GetMIDIPitch`): `pnum`, else the pitch
     * class of `pname.ges`/`pname` altered by its accidental (gestural before written; a child
     * `accid` before the note's own attributes) in octave `oct.ges`/`oct`; 0 without a pitch.
     */
    private fun meiPitch(note: Element): Int {
        note.getAttribute("pnum").toIntOrNull()?.let { return it }
        val pname = note.getAttribute("pname.ges").ifEmpty { note.getAttribute("pname") }
        val step = PITCH_CLASS[pname] ?: return 0
        val oct = note.getAttribute("oct.ges").ifEmpty { note.getAttribute("oct") }.toIntOrNull() ?: 0
        val accid =
            (0 until note.childNodes.length)
                .map { note.childNodes.item(it) }
                .firstOrNull { it is Element && (it.localName ?: it.tagName) == "accid" } as Element?
        val ges = accid?.getAttribute("accid.ges")?.takeIf { it.isNotEmpty() } ?: note.getAttribute("accid.ges")
        val written = accid?.getAttribute("accid")?.takeIf { it.isNotEmpty() } ?: note.getAttribute("accid")
        val alter = GESTURAL[ges] ?: WRITTEN[written] ?: 0
        return step + alter + (oct + 1) * 12
    }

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

    /**
     * The MEI staff numbers of the piano part (R8.1): those of [partId] when given and present, else
     * the first staff group of exactly two staves, else the first part labelled piano, else the first
     * staff alone; staves 1 and 2 when the MEI declares none.
     */
    private fun pianoStaves(
        root: Element,
        partId: String?,
    ): List<Int> {
        fun Element.children(name: String) =
            (0 until childNodes.length).mapNotNull { (childNodes.item(it) as? Element)?.takeIf { e -> (e.localName ?: e.tagName) == name } }

        fun all(name: String) =
            root.getElementsByTagNameNS("*", name).let { l -> (0 until l.length).map { l.item(it) as Element } }
        val defs = all("staffDef").mapNotNull { it.getAttribute("n").toIntOrNull() }
        if (defs.isEmpty()) return listOf(1, 2)

        fun staves(e: Element): List<Int> =
            if ((e.localName ?: e.tagName) == "staffDef") {
                listOfNotNull(e.getAttribute("n").toIntOrNull())
            } else {
                e.getElementsByTagNameNS("*", "staffDef").let { l -> (0 until l.length).mapNotNull { (l.item(it) as Element).getAttribute("n").toIntOrNull() } }
            }
        val parts = all("*").filter { (it.localName ?: it.tagName) in setOf("staffDef", "staffGrp") }
        if (partId != null) {
            parts
                .firstOrNull { it.xmlId() == partId }
                ?.let(::staves)
                ?.takeIf { it.isNotEmpty() }
                ?.let { return it }
        }
        all("staffGrp").forEach { g ->
            val staves = g.children("staffDef").mapNotNull { it.getAttribute("n").toIntOrNull() }
            if (staves.size == 2 && g.children("staffGrp").isEmpty()) return staves
        }
        parts
            .firstOrNull { e -> e.children("label").any { "piano" in it.textContent.lowercase() } }
            ?.let(::staves)
            ?.takeIf { it.isNotEmpty() }
            ?.let { return it }
        return listOf(defs.first())
    }

    private fun Element.xmlId(): String? =
        getAttributeNS("http://www.w3.org/XML/1998/namespace", "id").ifEmpty { getAttribute("xml:id") }.ifEmpty { null }

    private fun DocumentBuilderFactory.setFeatureSafe(name: String, value: Boolean) {
        try {
            setFeature(name, value)
        } catch (_: Exception) {
        }
    }
}
