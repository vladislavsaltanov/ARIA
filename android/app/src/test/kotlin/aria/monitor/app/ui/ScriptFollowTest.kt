package aria.monitor.app.ui

import aria.monitor.core.RemoteCommand
import aria.monitor.core.Script
import aria.monitor.core.ScriptLine
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class ScriptFollowTest {
    @Test
    fun followIndexIsMinusOneForEmptyList() {
        assertEquals(-1, followIndex(emptyList(), 90_000L))
    }

    @Test
    fun followIndexIsMinusOneWhenElapsedIsBeforeFirstLine() {
        assertEquals(-1, followIndex(lines(), 59_999L))
    }

    @Test
    fun followIndexPicksLineBetweenRows() {
        assertEquals(0, followIndex(lines(), 89_999L))
        assertEquals(1, followIndex(lines(), 179_999L))
    }

    @Test
    fun followIndexPicksExactLineTime() {
        assertEquals(0, followIndex(lines(), 60_000L))
        assertEquals(1, followIndex(lines(), 90_000L))
    }

    @Test
    fun followIndexStaysOnLastLineAfterEnd() {
        assertEquals(2, followIndex(lines(), 3_600_000L))
    }

    @Test
    fun followIndexIsMinusOneWithoutElapsed() {
        assertEquals(-1, followIndex(lines(), null))
    }

    @Test
    fun followIndexPicksLastOfLinesSharingTime() {
        val shared = listOf(line("a", 60_000L), line("b", 60_000L))
        assertEquals(1, followIndex(shared, 60_000L))
    }

    @Test
    fun scriptLineCommandAddsLineWithoutTrack() {
        assertEquals(
            RemoteCommand.AddScriptLine("s1", 90_000L, "текст", emptyList()),
            scriptLineCommand("s1", null, ScriptLineDraft("1:30", "текст", null)),
        )
    }

    @Test
    fun scriptLineCommandAddsLineWithSingleMention() {
        assertEquals(
            RemoteCommand.AddScriptLine("s1", 180_000L, "текст", listOf("t1")),
            scriptLineCommand("s1", null, ScriptLineDraft("3:00", "текст", "t1")),
        )
    }

    @Test
    fun scriptLineCommandUpdatesExistingLine() {
        assertEquals(
            RemoteCommand.UpdateScriptLine("s1", "l2", 3_723_000L, "новый", listOf("t2")),
            scriptLineCommand("s1", "l2", ScriptLineDraft("1:02:03", "новый", "t2")),
        )
    }

    @Test
    fun scriptLineCommandParsesPlainSeconds() {
        assertEquals(
            RemoteCommand.AddScriptLine("s1", 90_000L, "", emptyList()),
            scriptLineCommand("s1", null, ScriptLineDraft("90", "", null)),
        )
    }

    @Test
    fun scriptLineCommandIsNullForInvalidTime() {
        assertNull(scriptLineCommand("s1", null, ScriptLineDraft("", "текст", null)))
        assertNull(scriptLineCommand("s1", null, ScriptLineDraft("abc", "текст", null)))
        assertNull(scriptLineCommand("s1", "l1", ScriptLineDraft("1:75", "текст", "t1")))
        assertNull(scriptLineCommand("s1", "l1", ScriptLineDraft("1:2:3:4", "текст", null)))
        assertNull(scriptLineCommand("s1", "l1", ScriptLineDraft("-1:00", "текст", null)))
    }

    @Test
    fun scriptLineDraftFromReadsLineFields() {
        assertEquals(
            ScriptLineDraft("1:30", "реплика", "t1"),
            scriptLineDraftFrom(line("l1", 90_000L, "реплика", listOf("t1"))),
        )
        assertEquals(
            ScriptLineDraft("0:00", "", null),
            scriptLineDraftFrom(line("l2", 0L, "", emptyList())),
        )
    }

    @Test
    fun scriptLineDraftFromKeepsOnlyFirstMention() {
        val draft = scriptLineDraftFrom(line("l1", 60_000L, "текст", listOf("t1", "t2")))
        assertEquals("t1", draft.trackId)
    }

    @Test
    fun draftBuiltOnceSurvivesIncomingDelta() {
        val opened = scriptLineDraftFrom(line("l1", 60_000L, "было", listOf("t1")))
        val edited = opened.copy(timeText = "2:00", text = "черновик", trackId = null)
        val afterDelta = line("l1", 120_000L, "дельта", listOf("t2"))
        assertEquals(ScriptLineDraft("1:00", "было", "t1"), opened)
        assertEquals(
            RemoteCommand.UpdateScriptLine("s1", "l1", 120_000L, "черновик", emptyList()),
            scriptLineCommand("s1", afterDelta.id, edited),
        )
    }

    @Test
    fun editorStateKeepsDraftAndConfirmAfterDeltaReplacesLine() {
        val openedLine = line("l1", 60_000L, "было", listOf("t1"))
        val state = ScriptLineEditorState("s1", openedLine.id, scriptLineDraftFrom(openedLine))
        state.draft = state.draft.copy(timeText = "2:00", text = "черновик", trackId = null)
        state.confirmDelete = true
        val afterDelta = line("l1", 120_000L, "дельта", listOf("t2"))
        assertEquals(ScriptLineDraft(timeText = "2:00", text = "черновик", trackId = null), state.draft)
        assertTrue(state.confirmDelete)
        assertEquals(
            RemoteCommand.UpdateScriptLine("s1", afterDelta.id, 120_000L, "черновик", emptyList()),
            scriptLineCommand(state.scriptId, state.lineId, state.draft),
        )
    }

    @Test
    fun newEditorStateForSameLineStartsFromLatestLine() {
        val firstLine = line("l1", 60_000L, "было", listOf("t1"))
        val first = ScriptLineEditorState("s1", firstLine.id, scriptLineDraftFrom(firstLine))
        first.draft = first.draft.copy(text = "черновик")
        first.confirmDelete = true
        val latestLine = line("l1", 120_000L, "дельта", listOf("t2"))
        val second = ScriptLineEditorState("s1", latestLine.id, scriptLineDraftFrom(latestLine))
        assertEquals(scriptLineDraftFrom(latestLine), second.draft)
        assertFalse(second.confirmDelete)
    }

    @Test
    fun freshScriptIdPicksFirstUnknownScript() {
        val scripts = listOf(script("s1"), script("s2"), script("s3"))
        assertEquals("s2", freshScriptId(setOf("s1"), scripts))
        assertEquals("s1", freshScriptId(emptySet(), scripts))
        assertNull(freshScriptId(setOf("s1", "s2", "s3"), scripts))
    }

    private fun lines(): List<ScriptLine> = listOf(
        line("l1", 60_000L),
        line("l2", 90_000L),
        line("l3", 180_000L),
    )

    private fun line(id: String, atMs: Long, text: String = "", mentions: List<String> = emptyList()): ScriptLine =
        ScriptLine(id = id, atElapsedMs = atMs, text = text, mentions = mentions)

    private fun script(id: String): Script = Script(id = id, name = id, lines = emptyList())
}
