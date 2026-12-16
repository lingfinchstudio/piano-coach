package io.github.lingshf.pianocoach

import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.width
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.test.assertContentDescriptionEquals
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.assertTextContains
import androidx.compose.ui.test.assertTextEquals
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.compose.ui.test.performTextClearance
import androidx.compose.ui.test.performTouchInput
import androidx.compose.ui.unit.dp
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.caverock.androidsvg.SVG
import io.github.lingshf.pianocoach.score.ScoreInfo
import io.github.lingshf.pianocoach.score.ScorePage
import io.github.lingshf.pianocoach.ui.Highlight
import io.github.lingshf.pianocoach.ui.HomeScreen
import io.github.lingshf.pianocoach.ui.ImportDetailsDialog
import io.github.lingshf.pianocoach.ui.PageRenderer
import io.github.lingshf.pianocoach.ui.PianoKeyboard
import io.github.lingshf.pianocoach.ui.ReportBody
import io.github.lingshf.pianocoach.ui.ScoreView
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import pianocoach.practice.HistoryEntry
import pianocoach.practice.MeasureErrors
import pianocoach.practice.PassSummary
import pianocoach.practice.PracticeReport
import pianocoach.practice.WrongNote
import pianocoach.score.Bilingual
import pianocoach.score.ExpectedEventBuilder
import pianocoach.score.HandSelection
import pianocoach.score.ImportDetails
import pianocoach.score.LibraryCatalog
import pianocoach.score.TagFacet
import java.io.File
import java.time.LocalDate
import java.time.ZoneId

@RunWith(AndroidJUnit4::class)
@Config(sdk = [34])
class UiTest {
    @get:Rule val compose = createComposeRule()
    private val fixtures = File(System.getProperty("fixtures.dir") ?: "../../../fixtures")

    @Test
    fun verovioSvgParsesAndCarriesTheNoteIdsUsedForHighlighting() {
        val text = File(fixtures, "verovio/twinkle.page1.svg").readText()
        val svg = SVG.getFromString(text)
        assertNotNull(svg.documentViewBox)
        val pitches = ExpectedEventBuilder.parsePitchMap(File(fixtures, "verovio/twinkle.pitches.json").readText())
        val firstId = pitches.keys.first()
        assertTrue("note $firstId in SVG", text.contains("id=\"$firstId\""))
        svg.renderToPicture(
            com.caverock.androidsvg
                .RenderOptions()
                .css(
                    io.github.lingshf.pianocoach.ui
                        .highlightCss(listOf(firstId), emptyList(), emptyList()),
                ),
        )
    }

    @Test
    fun thePagesNearTheViewAreThoseOfTheListShownNotOfTheFirstPageShownBeforeIt() {
        val first = ScorePage("<svg id=\"0\"/>")
        val early = listOf(first)
        val full = listOf(first, ScorePage("<svg id=\"1\"/>"))
        var shown by mutableStateOf(early)
        compose.setContent {
            ScoreView(shown, 1, Highlight(), null, true, {}, {}, { _, _ -> }, Modifier.width(400.dp).height(800.dp))
        }
        compose.waitForIdle()
        assertSame(early, PageRenderer.near.pages)
        shown = full
        compose.waitForIdle()
        // The early page is the full list's first: only the list itself tells the two apart.
        assertSame(full, PageRenderer.near.pages)
        assertEquals(full.toSet(), PageRenderer.near.near)
    }

    @Test
    fun reportShowsAccuracyMistakesAndWrongNotes() {
        val report =
            PracticeReport(
                totalEvents = 10,
                completedEvents = 10,
                firstTryEvents = 9,
                accuracy = 0.9,
                wrongNoteCount = 1,
                elapsedMs = 65_000,
                streak = 0,
                goalReached = false,
                finished = false,
                passes = listOf(PassSummary(1, false)),
                wrongNotes = listOf(WrongNote(1, 3, 2, 1.0, listOf(64), 65)),
                measureErrors = listOf(MeasureErrors(2, 1)),
            )
        compose.setContent { ReportBody(report) }
        compose.onNodeWithText("Accuracy 90% (9/10 first try)").assertIsDisplayed()
        compose.onNodeWithText("Measure 2: 1").assertIsDisplayed()
        compose.onNodeWithText("Pass 1, m.2 b.1: played F4, expected E4").assertIsDisplayed()
        compose.onNodeWithText("Practice time 1:05").assertIsDisplayed()
    }

    @Test
    fun onScreenKeyboardReportsPressAndRelease() {
        val keys = mutableListOf<Pair<Int, Boolean>>()
        compose.setContent {
            PianoKeyboard(
                60..71,
                emptySet(),
                emptySet(),
                null,
                { p, d -> keys += p to d },
                Modifier.fillMaxWidth().height(120.dp),
            )
        }
        compose.onNodeWithTag("keyboard").performTouchInput {
            down(
                androidx.compose.ui.geometry
                    .Offset(width / 14f, height - 5f),
            )
            up()
        }
        assertEquals(listOf(60 to true, 60 to false), keys)
    }

    /** S5: every profile sees today's practice against the 20-minute goal and this week's practice days. */
    @Test
    fun homeContinuesTheLastPieceAndShowsTodayAgainstTheGoalAndThisWeeksDays() {
        val zone = ZoneId.of("UTC")
        val today = LocalDate.of(2026, 5, 13)

        fun at(
            day: LocalDate,
            minutes: Long,
        ): HistoryEntry {
            val finished =
                day
                    .atTime(12, 0)
                    .atZone(zone)
                    .toInstant()
                    .toEpochMilli()
            return HistoryEntry("s$day$minutes", "bundled:t.json", "T", HandSelection.BOTH, null, 1, 1, 1, true, 1.0, 0, finished, minutes * 60_000)
        }
        val history = listOf(at(today, 7), at(today, 5), at(today.minusDays(2), 30))
        val other = ScoreInfo("other.json", "Other")
        val last = ScoreInfo("t.json", "T")
        var practised: ScoreInfo? = null
        compose.setContent {
            HomeScreen(listOf(other, last), history, selected = other, onPractise = { practised = it }, onLibrary = {}, zone = zone, today = today)
        }
        compose.onNodeWithTag("dailyGoal").assertTextEquals("Today 12/20 min")
        compose.onNodeWithTag("weekDays").assertContentDescriptionEquals("2 practice days this week")
        // Continue opens the piece practised last, not the one merely open.
        compose.onNodeWithTag("continue").performClick()
        assertEquals(last, practised)
        compose.onNodeWithTag("recent-t.json").assertIsDisplayed()
    }

    @Test
    fun theImportDetailsArePrefilledAndSaveTheEditedLevelAndTags() {
        val info =
            ScoreInfo("t.musicxml", "t", imported = true)
                .withDetails(ImportDetails(Bilingual("小星星", "Twinkle"), Bilingual("", "Mozart"), tags = setOf("my-own")))
        val catalog =
            LibraryCatalog(
                emptyList(),
                listOf(
                    TagFacet(
                        "skill",
                        Bilingual("技巧", "Skill"),
                        mapOf(
                            "folk" to Bilingual("民歌", "Folk"),
                            "hands-together" to Bilingual("双手", "Hands together"),
                        ),
                    ),
                ),
                emptyList(),
            )
        var saved: ImportDetails? = null
        compose.setContent { ImportDetailsDialog(info, catalog, null, onSave = { _, d -> saved = d }, onClose = {}) }
        compose.onNodeWithTag("detailsTitleZh").assertTextContains("小星星")
        compose.onNodeWithTag("detailsComposerEn").assertTextContains("Mozart")
        compose.onNodeWithTag("detailsLevel-2").performScrollTo().performClick()
        // Tags come only from the catalog; an old one outside it is named and dropped.
        compose.onNodeWithTag("detailsDroppedTags").performScrollTo().assertTextContains("my-own", substring = true)
        compose.onNodeWithTag("detailsTag-folk").performScrollTo().performClick()
        compose.onNodeWithTag("detailsTag-hands-together").performScrollTo().performClick()
        compose.onNodeWithTag("saveDetails").performClick()
        assertEquals(ImportDetails(Bilingual("小星星", "Twinkle"), Bilingual("", "Mozart"), 2, setOf("folk", "hands-together")), saved)

        compose.onNodeWithTag("detailsTitleZh").performTextClearance()
        compose.onNodeWithTag("detailsTitleEn").performTextClearance()
        compose.onNodeWithTag("saveDetails").assertIsNotEnabled()
    }
}
