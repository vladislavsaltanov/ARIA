package aria.monitor.app.ui

import aria.monitor.core.DeckContent
import aria.monitor.core.EntryContent
import aria.monitor.core.NumberingMode
import aria.monitor.core.Project
import aria.monitor.core.ProjectEntry
import aria.monitor.core.ProjectOverrides
import aria.monitor.core.ShowClockState
import aria.monitor.core.ShowState
import aria.monitor.core.TrackDigestEntry
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class CurrentProjectTest {
    @Test
    fun activeProjectReturnsProjectNamedByActiveId() {
        val first = Project(id = "p1", name = "One", entries = emptyList())
        val second = Project(id = "p2", name = "Two", entries = emptyList())
        assertEquals(second, activeProject(show(activeId = "p2", projects = listOf(first, second))))
        assertEquals(first, activeProject(show(activeId = "p1", projects = listOf(first, second))))
    }

    @Test
    fun activeProjectIsNullWithoutActiveIdOrShow() {
        val project = Project(id = "p1", name = "One", entries = emptyList())
        assertNull(activeProject(show(activeId = null, projects = listOf(project))))
        assertNull(activeProject(show(activeId = "missing", projects = listOf(project))))
        assertNull(activeProject(null))
    }

    @Test
    fun projectEntryLabelUsesOverrideOnlyAndDigestOtherwise() {
        val digest = listOf(TrackDigestEntry(trackId = "t1", displayName = "Base", grid = null))
        val plain = ProjectEntry(id = "e1", content = EntryContent.Track(trackId = "t1", overrides = null))
        assertEquals("Base", projectEntryLabel(plain, digest, dangling = "(dangling)"))

        val overridden = ProjectEntry(
            id = "e2",
            content = EntryContent.Track(
                trackId = "t1",
                overrides = overrides(name = "Alt"),
            ),
        )
        assertEquals("Alt", projectEntryLabel(overridden, digest, dangling = "(dangling)"))

        val violeDigest = listOf(TrackDigestEntry(trackId = "t2", displayName = "ВиОле", grid = null))
        val viole = ProjectEntry(
            id = "e3",
            content = EntryContent.Track(
                trackId = "t2",
                overrides = overrides(name = "ВиОле 11:30 - 11:35"),
            ),
        )
        assertEquals("ВиОле 11:30 - 11:35", projectEntryLabel(viole, violeDigest, dangling = "(dangling)"))
    }

    @Test
    fun projectEntryLabelFallsBackToDigestForBlankOverrideAndDeduplicatesEqualNames() {
        val digest = listOf(TrackDigestEntry(trackId = "t1", displayName = "Base", grid = null))

        val equal = ProjectEntry(
            id = "e1",
            content = EntryContent.Track(trackId = "t1", overrides = overrides(name = "Base")),
        )
        assertEquals("Base", projectEntryLabel(equal, digest, dangling = "(dangling)"))

        val emptyOverride = ProjectEntry(
            id = "e2",
            content = EntryContent.Track(trackId = "t1", overrides = overrides(name = "")),
        )
        assertEquals("Base", projectEntryLabel(emptyOverride, digest, dangling = "(dangling)"))

        val blankOverride = ProjectEntry(
            id = "e3",
            content = EntryContent.Track(trackId = "t1", overrides = overrides(name = "   ")),
        )
        assertEquals("Base", projectEntryLabel(blankOverride, digest, dangling = "(dangling)"))
    }

    @Test
    fun projectEntryLabelFallsBackToDanglingAndShowsNotes() {
        val dangling = ProjectEntry(id = "e1", content = EntryContent.Track(trackId = "gone", overrides = null))
        assertEquals("(dangling)", projectEntryLabel(dangling, emptyList(), dangling = "(dangling)"))

        val danglingOverridden = ProjectEntry(
            id = "e2",
            content = EntryContent.Track(trackId = "gone", overrides = overrides(name = "Alt")),
        )
        assertEquals("Alt", projectEntryLabel(danglingOverridden, emptyList(), dangling = "(dangling)"))

        val note = ProjectEntry(id = "e3", content = EntryContent.Note(text = "cue here"))
        assertEquals("cue here", projectEntryLabel(note, emptyList(), dangling = "(dangling)"))
    }

    @Test
    fun isProjectEntryPlayingMatchesCurrentEntryId() {
        val entry = ProjectEntry(id = "e1", content = EntryContent.Track(trackId = "t1", overrides = null))
        assertTrue(isProjectEntryPlaying(entry, deck(entryId = "e1", trackId = "t1")))
        assertFalse(isProjectEntryPlaying(entry, deck(entryId = "e2", trackId = "t1")))
        assertFalse(isProjectEntryPlaying(entry, deck(entryId = "e2", trackId = "t2")))
        assertFalse(isProjectEntryPlaying(entry, null))
    }

    @Test
    fun isProjectEntryPlayingFallsBackToTrackIdWithoutEntryId() {
        val entry = ProjectEntry(id = "e1", content = EntryContent.Track(trackId = "t1", overrides = null))
        assertTrue(isProjectEntryPlaying(entry, deck(entryId = null, trackId = "t1")))
        assertFalse(isProjectEntryPlaying(entry, deck(entryId = null, trackId = "t2")))
    }

    @Test
    fun isProjectEntryPlayingNeverMatchesNotes() {
        val note = ProjectEntry(id = "e1", content = EntryContent.Note(text = "hello"))
        assertFalse(isProjectEntryPlaying(note, deck(entryId = "e1", trackId = "t1")))
    }

    @Test
    fun projectHeaderTapNavigatesForActiveAndTogglesForOthers() {
        assertEquals(ProjectHeaderAction.OpenCurrentProject, projectHeaderAction(active = true))
        assertEquals(ProjectHeaderAction.ToggleOpen, projectHeaderAction(active = false))
    }

    @Test
    fun temporaryBannerShowsOnlyForOpenNonActiveProject() {
        assertTrue(showTemporaryBanner(active = false, open = true))
        assertFalse(showTemporaryBanner(active = true, open = true))
        assertFalse(showTemporaryBanner(active = false, open = false))
        assertFalse(showTemporaryBanner(active = true, open = false))
    }

    @Test
    fun activationClearsTheOpenProjectOnlyWhenItIsTheActivatedOne() {
        assertEquals(null, openProjectIdAfterActivation(openProjectId = "p1", activatedProjectId = "p1"))
        assertEquals("p2", openProjectIdAfterActivation(openProjectId = "p2", activatedProjectId = "p1"))
        assertEquals(null, openProjectIdAfterActivation(openProjectId = null, activatedProjectId = "p1"))
    }

    @Test
    fun entryNumbersAllNumbersEveryEntry() {
        val entries = listOf(track("e1"), note("e2"), track("e3"), note("e4"))

        assertEquals(listOf("01", "02", "03", "04"), entryNumbers(entries, NumberingMode.All))
    }

    @Test
    fun entryNumbersTracksOnlyNumbersTracksAndBlanksNotes() {
        val entries = listOf(track("e1"), note("e2"), track("e3"), note("e4"), track("e5"))

        assertEquals(listOf("01", null, "02", null, "03"), entryNumbers(entries, NumberingMode.TracksOnly))
    }

    @Test
    fun entryNumbersOffNumbersNothing() {
        val entries = listOf(track("e1"), note("e2"), track("e3"))

        assertEquals(listOf(null, null, null), entryNumbers(entries, NumberingMode.Off))
    }

    @Test
    fun entryNumbersEmptyProjectIsEmpty() {
        assertEquals(emptyList(), entryNumbers(emptyList(), NumberingMode.All))
        assertEquals(emptyList(), entryNumbers(emptyList(), NumberingMode.TracksOnly))
        assertEquals(emptyList(), entryNumbers(emptyList(), NumberingMode.Off))
    }

    @Test
    fun entryNumbersGrowPastNinetyNine() {
        val tracks = (1..105).map { track("t$it") }

        val all = entryNumbers(tracks, NumberingMode.All)
        assertEquals("01", all[0])
        assertEquals("99", all[98])
        assertEquals("100", all[99])
        assertEquals("105", all[104])

        val tracksOnly = entryNumbers(tracks + note("tail"), NumberingMode.TracksOnly)
        assertEquals("100", tracksOnly[99])
        assertEquals("105", tracksOnly[104])
        assertNull(tracksOnly[105])
    }

    private fun track(id: String): ProjectEntry =
        ProjectEntry(id = id, content = EntryContent.Track(trackId = "trk-$id", overrides = null))

    private fun note(id: String): ProjectEntry =
        ProjectEntry(id = id, content = EntryContent.Note(text = "note-$id"))

    private fun show(activeId: String?, projects: List<Project>): ShowState = ShowState(
        projects = projects,
        activeId = activeId,
        locked = false,
        clock = ShowClockState(elapsedMs = 0, running = false),
        scripts = emptyList(),
        trackDigest = emptyList(),
        defaultEndAction = "Advance",
    )

    private fun deck(entryId: String?, trackId: String): DeckContent = DeckContent(
        entryId = entryId,
        trackId = trackId,
        displayName = "Base",
        color = null,
        endAction = "Advance",
        durationMs = null,
        cueInMs = null,
        cueOutMs = null,
        grid = null,
        markers = emptyList(),
        backingTrackId = null,
    )

    private fun overrides(name: String?): ProjectOverrides = ProjectOverrides(
        name = name,
        color = null,
        note = null,
        gainDb = null,
        endAction = null,
        fadeIn = null,
        fadeOut = null,
        cueInMs = null,
        cueOutMs = null,
        markers = null,
        backingTrackId = null,
    )
}
