package pianocoach.score

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/** A1: the streamed [ExpectedEventBuilder.parseMei] reads exactly what the DOM reading it replaced did. */
class MeiStreamGoldenTest {
    private val fixtures = File(System.getProperty("fixtures.dir") ?: "../../../fixtures")

    @Test
    fun everyFixtureMeiIndexesAsTheDomReadingDid() {
        val native = File(fixtures.absoluteFile.parentFile, "apps/android/app/src/test/resources/verovio-native")
        val files =
            listOf(File(fixtures, "verovio"), native)
                .flatMap { dir -> dir.listFiles { f -> f.name.endsWith(".mei") }.orEmpty().toList() }
                .sortedBy { it.path }
        assertTrue("MEI fixtures in $fixtures and $native", files.size >= 9)
        for (file in files) {
            val mei = file.readText()
            assertSameIndex(file.name, mei, null)
            assertSameIndex("${file.name}/P1", mei, "P1")
        }
    }

    @Test
    fun edgeCasesIndexAsTheDomReadingDid() {
        for (partId in listOf(null, "P0", "P1", "grp-all", "absent")) assertSameIndex("grouped/$partId", GROUPED, partId)
        for (partId in listOf(null, "P0", "P2")) assertSameIndex("labelled/$partId", LABELLED, partId)
        assertSameIndex("undeclared", UNDECLARED, null)
    }

    @Test
    fun edgeCasesAreNotTrivial() {
        val index = ExpectedEventBuilder.parseMei(GROUPED)
        assertEquals(setOf("stacc", "acc", "ten"), index.articulations["n1"])
        assertEquals(listOf("n1", "n2", "n3"), index.together["n1"])
        assertEquals("mf", index.marks.first { it.kind == ExpectedEventBuilder.MarkKind.DYNAMIC }.text)
        assertEquals(1, index.notes.getValue("n1").staff)
        assertEquals(2, index.notes.getValue("n3").staff)
        assertEquals(0, index.notes.getValue("n5").staff)
        assertTrue(index.notes.getValue("n4").tieEnd)
        assertEquals(listOf(8, 8, 16), index.measureOrder.map { index.meterUnits.getValue(it) })
    }

    private fun assertSameIndex(
        name: String,
        mei: String,
        partId: String?,
    ) {
        val want = DomMeiReference.parseMei(mei, partId)
        val got = ExpectedEventBuilder.parseMei(mei, partId)
        assertEquals(name, want, got)
        assertEquals("$name notes order", want.notes.toList(), got.notes.toList())
        assertEquals("$name measures order", want.measureNumbers.toList(), got.measureNumbers.toList())
        assertEquals("$name together order", want.together.toList(), got.together.toList())
        assertEquals("$name pitches order", want.pitches.toList(), got.pitches.toList())
        assertEquals("$name meter order", want.meterUnits.toList(), got.meterUnits.toList())
        assertEquals(
            "$name articulations order",
            want.articulations.map { (k, v) -> k to v.toList() },
            got.articulations.map { (k, v) -> k to v.toList() },
        )
    }

    private companion object {
        val GROUPED =
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <mei xmlns="http://www.music-encoding.org/ns/mei"><music><body><mdiv><score>
            <scoreDef meter.unit="4"><staffGrp xml:id="grp-all">
             <staffDef n="1" xml:id="P0"><label>Violin</label></staffDef>
             <staffGrp xml:id="P1"><label>Pi<rend>ano</rend></label><staffDef n="2"/><staffDef n="3" meter.unit="8"/></staffGrp>
            </staffGrp></scoreDef>
            <section>
            <measure xml:id="m1" n="1">
             <staff n="2"><layer n="1">
              <chord xml:id="c1" artic="stacc" grace="acc"><artic artic="acc"/>
               <note xml:id="n1" pname="c" oct="4" artic="ten"><accid accid.ges="s"/><accid accid="f"/></note>
               <note xml:id="n2" pname="e" oct="4" tie="i"/></chord>
              <note xml:id="n3" pname="g" oct="4" staff="3" tie="t"><artic artic="marc stacc"/></note>
              <note pname="a" oct="4"><artic artic="stacc"/></note>
             </layer></staff>
             <staff n="3"><layer n="1"><note xml:id="n4" pname="c" oct="3"/><note xml:id="n4" pname="d" oct="3" accid="s"/></layer></staff>
             <staff n="1"><layer n="1"><note xml:id="n5" pname="b" oct="5" grace="unacc"/><chord staff="2"><note xml:id="n7" pnum="70"/></chord></layer></staff>
             <dynam staff="2" tstamp="1" xml:id="d1">  m<rend>f</rend>  </dynam>
             <dynam staff="1" tstamp="2">p</dynam>
             <pedal dir="down" startid="#n1" tstamp="1"/>
             <pedal dir="up" staff="x 3" tstamp="4"/>
             <pedal dir="bounce" tstamp="3"/>
             <hairpin form="cres" staff="2" tstamp="1" tstamp2="0m+3" endid="#n3"/>
             <hairpin form="dim" staff="1" tstamp="2"/>
             <tie startid="#n2" endid="#n4"/>
             <arpeg plist="#c1 #n3"/>
            </measure>
            <measure><scoreDef meter.unit="2"/><staff n="2"><layer n="1"><meterSig unit="16"/><note xml:id="n6" pname="f" oct="4"/></layer></staff></measure>
            <measure xml:id="m3" n="x"><staff><layer><note xml:id="n8" pname="q" oct="4"/></layer></staff></measure>
            </section></score></mdiv></body></music></mei>
            """.trimIndent()

        val LABELLED =
            """
            <mei xmlns="http://www.music-encoding.org/ns/mei"><music><body><mdiv><score>
            <scoreDef><staffGrp><staffDef n="1" xml:id="P0"><label>Flute</label></staffDef>
            <staffDef n="2" xml:id="P2"><label>Grand PIANO</label></staffDef><staffDef n="3"/></staffGrp></scoreDef>
            <section><measure n="1"><staff n="1"><layer><note xml:id="a" pname="c" oct="5"/></layer></staff>
            <staff n="2"><layer><note xml:id="b" pname="c" oct="4"/></layer></staff>
            <staff n="3"><layer><note xml:id="c" pname="c" oct="3"/></layer></staff>
            <dynam staff="2">ff</dynam><dynam staff="3">pp</dynam></measure></section></score></mdiv></body></music></mei>
            """.trimIndent()

        val UNDECLARED =
            """
            <mei xmlns="http://www.music-encoding.org/ns/mei"><music><body><mdiv><score><section>
            <measure n="4"><staff n="1"><layer><note xml:id="a" pname="c" oct="5"/></layer></staff>
            <staff n="2"><layer><note xml:id="b" pname="c" oct="4"/></layer></staff><staff n="3"><layer><note xml:id="c" pname="c" oct="3"/></layer></staff>
            </measure></section></score></mdiv></body></music></mei>
            """.trimIndent()
    }
}
