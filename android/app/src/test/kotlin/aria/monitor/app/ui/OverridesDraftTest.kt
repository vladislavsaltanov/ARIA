package aria.monitor.app.ui

import aria.monitor.core.EntryContent
import aria.monitor.core.FadeDto
import aria.monitor.core.MarkerDto
import aria.monitor.core.ProjectEntry
import aria.monitor.core.ProjectOverrides
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class OverridesDraftTest {
    @Test
    fun overridesDraftFromReadsEveryFormField() {
        val entry = trackEntry(
            overrides(
                name = "Alt",
                color = "#112233",
                note = "note",
                gainDb = -3.5,
                endAction = "Pause",
                fadeIn = FadeDto(durationMs = 500, curve = "Linear"),
                fadeOut = FadeDto(durationMs = 700, curve = "SCurve"),
                cueInMs = 1500,
                cueOutMs = 90_000,
                markers = listOf(MarkerDto(name = "M1", positionMs = 30_000, action = "Pause")),
                backingTrackId = "backing-1",
            ),
        )

        assertEquals(
            OverridesDraft(
                name = "Alt",
                gainText = "-3.5",
                cueInText = "1500",
                cueOutText = "90000",
                endAction = "Pause",
            ),
            overridesDraftFrom(entry),
        )
    }

    @Test
    fun overridesDraftFromFormatsWholeGainWithoutTrailingZero() {
        assertEquals("-6", overridesDraftFrom(trackEntry(overrides(gainDb = -6.0))).gainText)
        assertEquals("0", overridesDraftFrom(trackEntry(overrides(gainDb = 0.0))).gainText)
    }

    @Test
    fun overridesDraftFromIsEmptyWithoutOverridesOrForNotes() {
        val empty = OverridesDraft(name = "", gainText = "", cueInText = "", cueOutText = "", endAction = "")
        assertEquals(empty, overridesDraftFrom(trackEntry(null)))
        assertEquals(empty, overridesDraftFrom(ProjectEntry(id = "e2", content = EntryContent.Note(text = "hello"))))
    }

    @Test
    fun draftToOverridesIsNullForEmptyDraftWithoutExisting() {
        assertNull(draftToOverrides(EMPTY_DRAFT, null))
        assertNull(draftToOverrides(EMPTY_DRAFT, overrides()))
    }

    @Test
    fun draftToOverridesKeepsMarkersAndBackingFromExistingOnEmptyDraft() {
        val existing = overrides(
            markers = listOf(MarkerDto(name = "M1", positionMs = 30_000, action = "Restart")),
            backingTrackId = "backing-1",
        )

        assertEquals(existing, draftToOverrides(EMPTY_DRAFT, existing))
    }

    @Test
    fun draftToOverridesTakesFormFieldsFromDraftAndOffFormFieldsFromExisting() {
        val existing = overrides(
            name = "Old",
            color = "#112233",
            note = "keep me",
            gainDb = 9.0,
            endAction = "Stop",
            fadeIn = FadeDto(durationMs = 500, curve = "Linear"),
            fadeOut = FadeDto(durationMs = 700, curve = "Exponential"),
            cueInMs = 1,
            cueOutMs = 2,
            markers = listOf(MarkerDto(name = "M1", positionMs = 30_000, action = "Pause")),
            backingTrackId = "backing-1",
        )
        val draft = OverridesDraft(
            name = "  New  ",
            gainText = "-2,5",
            cueInText = "1500",
            cueOutText = "60000",
            endAction = "Replay",
        )

        assertEquals(
            ProjectOverrides(
                name = "New",
                color = "#112233",
                note = "keep me",
                gainDb = -2.5,
                endAction = "Replay",
                fadeIn = FadeDto(durationMs = 500, curve = "Linear"),
                fadeOut = FadeDto(durationMs = 700, curve = "Exponential"),
                cueInMs = 1500,
                cueOutMs = 60_000,
                markers = listOf(MarkerDto(name = "M1", positionMs = 30_000, action = "Pause")),
                backingTrackId = "backing-1",
            ),
            draftToOverrides(draft, existing),
        )
    }

    @Test
    fun draftToOverridesClearsFormFieldsOfEmptyDraftButKeepsOffFormFields() {
        val existing = overrides(
            name = "Old",
            color = "#112233",
            gainDb = -1.0,
            endAction = "Advance",
            fadeIn = FadeDto(durationMs = 250, curve = "Logarithmic"),
            cueInMs = 100,
            cueOutMs = 200,
            markers = listOf(MarkerDto(name = "M1", positionMs = 1000, action = "None")),
        )

        assertEquals(
            ProjectOverrides(
                name = null,
                color = "#112233",
                note = null,
                gainDb = null,
                endAction = null,
                fadeIn = FadeDto(durationMs = 250, curve = "Logarithmic"),
                fadeOut = null,
                cueInMs = null,
                cueOutMs = null,
                markers = listOf(MarkerDto(name = "M1", positionMs = 1000, action = "None")),
                backingTrackId = null,
            ),
            draftToOverrides(EMPTY_DRAFT, existing),
        )
    }

    @Test
    fun draftBuiltOnceIgnoresLaterSnapshotUntilReopened() {
        val snapshotA = trackEntry(overrides(name = "A", gainDb = -3.5, cueInMs = 100))
        val snapshotB = trackEntry(
            overrides(
                name = "B",
                gainDb = -9.0,
                cueInMs = 200,
                markers = listOf(MarkerDto(name = "M2", positionMs = 5000, action = "Pause")),
            ),
        )
        val draft = overridesDraftFrom(snapshotA)

        assertEquals("-3.5", draft.gainText)
        assertEquals("100", draft.cueInText)
        assertEquals(
            listOf(MarkerDto(name = "M2", positionMs = 5000, action = "Pause")),
            draftToOverrides(draft, snapshotB.overridesNow())?.markers,
        )
        assertEquals(-3.5, draftToOverrides(draft, snapshotB.overridesNow())?.gainDb)
        assertEquals("-9", overridesDraftFrom(snapshotB).gainText)
    }

    @Test
    fun draftToOverridesParsesGainWithDotCommaAndWhitespace() {
        assertEquals(2.5, draftToOverrides(EMPTY_DRAFT.copy(gainText = "2.5"), null)?.gainDb)
        assertEquals(-2.5, draftToOverrides(EMPTY_DRAFT.copy(gainText = "-2,5"), null)?.gainDb)
        assertEquals(-12.0, draftToOverrides(EMPTY_DRAFT.copy(gainText = "  -12  "), null)?.gainDb)
        assertEquals(0.0, draftToOverrides(EMPTY_DRAFT.copy(gainText = "0"), null)?.gainDb)
    }

    @Test
    fun draftToOverridesTreatsUnparseableGainAsMissing() {
        assertNull(draftToOverrides(EMPTY_DRAFT.copy(gainText = "abc"), null)?.gainDb)
        assertNull(draftToOverrides(EMPTY_DRAFT.copy(gainText = "NaN"), null)?.gainDb)
        assertNull(draftToOverrides(EMPTY_DRAFT.copy(gainText = "Infinity"), null))
    }

    @Test
    fun draftToOverridesParsesCueMilliseconds() {
        assertEquals(1500L, draftToOverrides(EMPTY_DRAFT.copy(cueInText = "1500"), null)?.cueInMs)
        assertEquals(1500L, draftToOverrides(EMPTY_DRAFT.copy(cueInText = " 1500 "), null)?.cueInMs)
        assertEquals(1501L, draftToOverrides(EMPTY_DRAFT.copy(cueOutText = "1500.6"), null)?.cueOutMs)
        assertNull(draftToOverrides(EMPTY_DRAFT.copy(cueInText = ""), null)?.cueInMs)
        assertNull(draftToOverrides(EMPTY_DRAFT.copy(cueInText = "abc"), null)?.cueInMs)
    }

    private fun ProjectEntry.overridesNow(): ProjectOverrides? =
        (content as EntryContent.Track).overrides
}

private val EMPTY_DRAFT = OverridesDraft(name = "", gainText = "", cueInText = "", cueOutText = "", endAction = "")

private fun overrides(
    name: String? = null,
    color: String? = null,
    note: String? = null,
    gainDb: Double? = null,
    endAction: String? = null,
    fadeIn: FadeDto? = null,
    fadeOut: FadeDto? = null,
    cueInMs: Long? = null,
    cueOutMs: Long? = null,
    markers: List<MarkerDto>? = null,
    backingTrackId: String? = null,
): ProjectOverrides = ProjectOverrides(
    name = name,
    color = color,
    note = note,
    gainDb = gainDb,
    endAction = endAction,
    fadeIn = fadeIn,
    fadeOut = fadeOut,
    cueInMs = cueInMs,
    cueOutMs = cueOutMs,
    markers = markers,
    backingTrackId = backingTrackId,
)

private fun trackEntry(overrides: ProjectOverrides?): ProjectEntry = ProjectEntry(
    id = "e1",
    content = EntryContent.Track(trackId = "t1", overrides = overrides),
)
