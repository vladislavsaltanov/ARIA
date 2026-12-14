package aria.monitor.app.ui

import aria.monitor.R
import aria.monitor.core.ControlLink
import aria.monitor.core.ControlState
import aria.monitor.core.RemoteCommand
import aria.monitor.core.Script
import aria.monitor.core.ScriptLine
import aria.monitor.core.TrackDigestEntry
import aria.monitor.core.formatClockMs
import aria.monitor.core.parseClockInputMs
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp

private val ScriptPanelShape = RoundedCornerShape(8.dp)
private val ScriptButtonShape = RoundedCornerShape(6.dp)
private const val ADDING_LINE_KEY = "__adding__"

internal data class ScriptLineDraft(
    val timeText: String,
    val text: String,
    val trackId: String?,
)

internal fun scriptLineDraftFrom(line: ScriptLine): ScriptLineDraft = ScriptLineDraft(
    timeText = formatClockMs(line.atElapsedMs),
    text = line.text,
    trackId = line.mentions.firstOrNull(),
)

internal class ScriptLineEditorState(
    val scriptId: String,
    val lineId: String?,
    initialDraft: ScriptLineDraft,
) {
    var draft: ScriptLineDraft by mutableStateOf(initialDraft)
    var confirmDelete: Boolean by mutableStateOf(false)
}

internal fun followIndex(lines: List<ScriptLine>, elapsedMs: Long?): Int {
    if (elapsedMs == null) return -1
    var index = -1
    lines.forEachIndexed { position, line ->
        if (line.atElapsedMs <= elapsedMs) index = position
    }
    return index
}

internal fun scriptLineCommand(scriptId: String, lineId: String?, draft: ScriptLineDraft): RemoteCommand? {
    val atMs = parseClockInputMs(draft.timeText) ?: return null
    val mentions = draft.trackId?.let { listOf(it) } ?: emptyList()
    return if (lineId == null) {
        RemoteCommand.AddScriptLine(scriptId, atMs, draft.text, mentions)
    } else {
        RemoteCommand.UpdateScriptLine(scriptId, lineId, atMs, draft.text, mentions)
    }
}

internal fun freshScriptId(knownIds: Set<String>, scripts: List<Script>): String? =
    scripts.firstOrNull { it.id !in knownIds }?.id

private enum class ScriptManage { None, Create, Rename, Delete }

@Composable
internal fun ControlScript(control: ControlState, send: (RemoteCommand) -> Unit) {
    val show = control.show
    val online = control.link == ControlLink.Online
    val scripts = show?.scripts.orEmpty()
    val digest = show?.trackDigest.orEmpty()
    var selectedScriptId by rememberSaveable { mutableStateOf<String?>(null) }
    var pendingKnownIds by remember { mutableStateOf<Set<String>?>(null) }
    var manage by remember { mutableStateOf(ScriptManage.None) }
    var createName by remember { mutableStateOf("") }
    var renameText by remember { mutableStateOf("") }
    var editingLineId by remember { mutableStateOf<String?>(null) }
    var addingLine by remember { mutableStateOf(false) }
    var editorDraft by remember { mutableStateOf<ScriptLineEditorState?>(null) }
    var mentionLineId by remember { mutableStateOf<String?>(null) }

    LaunchedEffect(scripts) {
        val known = pendingKnownIds
        if (known != null) {
            pendingKnownIds = null
            freshScriptId(known, scripts)?.let { selectedScriptId = it }
        }
    }

    val selected = scripts.firstOrNull { it.id == selectedScriptId } ?: scripts.firstOrNull()

    LaunchedEffect(selected?.id) {
        addingLine = false
        mentionLineId = null
        manage = ScriptManage.None
        editorDraft = null
        val currentLines = selected?.lines.orEmpty()
        if (editingLineId != null && currentLines.none { it.id == editingLineId }) {
            editingLineId = null
        }
    }

    Column(
        modifier = Modifier.fillMaxSize(),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        if (scripts.isEmpty()) {
            if (manage == ScriptManage.Create) {
                ScriptNameRow(
                    text = createName,
                    enabled = online,
                    onTextChange = { createName = it },
                    onConfirm = {
                        val name = createName.trim()
                        if (name.isNotEmpty()) {
                            pendingKnownIds = scripts.map { it.id }.toSet()
                            send(RemoteCommand.CreateScript(name))
                        }
                        createName = ""
                        manage = ScriptManage.None
                    },
                    onCancel = {
                        createName = ""
                        manage = ScriptManage.None
                    },
                )
            } else {
                OutlinedButton(
                    onClick = { manage = ScriptManage.Create },
                    enabled = online,
                    shape = ScriptButtonShape,
                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                    colors = ButtonDefaults.outlinedButtonColors(contentColor = StageColors.Signal),
                    modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.script_create_toggle), style = StageText.Chip, maxLines = 1)
                }
            }
        } else {
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                scripts.forEach { script ->
                    val isSelected = selected?.id == script.id
                    val tabName = script.name.takeIf { it.isNotEmpty() } ?: stringResource(R.string.script_unnamed)
                    Box(
                        modifier = Modifier
                            .heightIn(min = 48.dp)
                            .background(if (isSelected) StageColors.SignalSoft else StageColors.SurfaceAlt, ScriptButtonShape)
                            .border(1.dp, if (isSelected) StageColors.Signal else StageColors.Line, ScriptButtonShape)
                            .selectable(selected = isSelected, role = Role.Tab) {
                                selectedScriptId = script.id
                                editingLineId = null
                                addingLine = false
                                editorDraft = null
                                mentionLineId = null
                                manage = ScriptManage.None
                            }
                            .padding(horizontal = 14.dp, vertical = 12.dp),
                        contentAlignment = Alignment.Center,
                    ) {
                        Text(
                            text = tabName,
                            style = StageText.Chip,
                            color = if (isSelected) StageColors.Signal else StageColors.Foreground,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.clearAndSetSemantics {},
                        )
                    }
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                OutlinedButton(
                    onClick = {
                        selected?.let { script ->
                            editorDraft = ScriptLineEditorState(
                                scriptId = script.id,
                                lineId = null,
                                initialDraft = ScriptLineDraft(timeText = "", text = "", trackId = null),
                            )
                            addingLine = true
                            editingLineId = null
                        }
                    },
                    enabled = online,
                    shape = ScriptButtonShape,
                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.script_add_line), style = StageText.Chip, maxLines = 1)
                }
                OutlinedButton(
                    onClick = {
                        createName = ""
                        manage = if (manage == ScriptManage.Create) ScriptManage.None else ScriptManage.Create
                    },
                    enabled = online,
                    shape = ScriptButtonShape,
                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.script_create_toggle), style = StageText.Chip, maxLines = 1)
                }
                GlyphButton("✎", R.string.script_rename_description, online) {
                    if (selected != null) {
                        renameText = selected.name
                        manage = if (manage == ScriptManage.Rename) ScriptManage.None else ScriptManage.Rename
                    }
                }
                GlyphButton("×", R.string.script_delete_description, online, fault = true) {
                    manage = if (manage == ScriptManage.Delete) ScriptManage.None else ScriptManage.Delete
                }
            }
            when (manage) {
                ScriptManage.Create -> ScriptNameRow(
                    text = createName,
                    enabled = online,
                    onTextChange = { createName = it },
                    onConfirm = {
                        val name = createName.trim()
                        if (name.isNotEmpty()) {
                            pendingKnownIds = scripts.map { it.id }.toSet()
                            send(RemoteCommand.CreateScript(name))
                        }
                        createName = ""
                        manage = ScriptManage.None
                    },
                    onCancel = {
                        createName = ""
                        manage = ScriptManage.None
                    },
                )

                ScriptManage.Rename -> if (selected != null) {
                    ScriptNameRow(
                        text = renameText,
                        enabled = online,
                        onTextChange = { renameText = it },
                        onConfirm = {
                            val name = renameText.trim()
                            if (name.isNotEmpty() && name != selected.name) {
                                send(RemoteCommand.RenameScript(selected.id, name))
                            }
                            manage = ScriptManage.None
                        },
                        onCancel = { manage = ScriptManage.None },
                    )
                }

                ScriptManage.Delete -> if (selected != null) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Text(
                            text = stringResource(R.string.script_delete_question, selected.name),
                            style = StageText.Value,
                            modifier = Modifier.weight(1f),
                        )
                        OutlinedButton(
                            onClick = {
                                send(RemoteCommand.DeleteScript(selected.id))
                                selectedScriptId = null
                                editingLineId = null
                                addingLine = false
                                editorDraft = null
                                mentionLineId = null
                                manage = ScriptManage.None
                            },
                            enabled = online,
                            shape = ScriptButtonShape,
                            contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                            colors = ButtonDefaults.outlinedButtonColors(contentColor = StageColors.Fault),
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) {
                            Text(stringResource(R.string.project_delete), style = StageText.Chip, maxLines = 1)
                        }
                        TextButton(
                            onClick = { manage = ScriptManage.None },
                            enabled = online,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) {
                            Text(stringResource(R.string.panic_cancel), style = StageText.Chip, color = StageColors.Signal, maxLines = 1)
                        }
                    }
                }

                ScriptManage.None -> Unit
            }
            if (selected != null) {
                ScriptLines(
                    script = selected,
                    digest = digest,
                    elapsedMs = show?.clock?.elapsedMs,
                    enabled = online,
                    editingLineId = editingLineId,
                    addingLine = addingLine,
                    editorDraft = editorDraft,
                    onEditLine = { line ->
                        editorDraft = ScriptLineEditorState(
                            scriptId = selected.id,
                            lineId = line.id,
                            initialDraft = scriptLineDraftFrom(line),
                        )
                        editingLineId = line.id
                        addingLine = false
                    },
                    onCloseEditor = {
                        editingLineId = null
                        addingLine = false
                        editorDraft = null
                    },
                    onLineTap = { line ->
                        if (line.mentions.size == 1) {
                            send(RemoteCommand.PlayTrack(line.mentions[0]))
                        } else if (line.mentions.size > 1) {
                            mentionLineId = line.id
                        }
                    },
                    send = send,
                    modifier = Modifier.weight(1f),
                )
            }
        }
    }

    val menuLine = mentionLineId?.let { lineId ->
        scripts.asSequence().flatMap { it.lines }.firstOrNull { it.id == lineId }
    }
    if (menuLine != null) {
        AlertDialog(
            onDismissRequest = { mentionLineId = null },
            title = { Text(stringResource(R.string.script_mention_choose)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    menuLine.mentions.forEach { trackId ->
                        val name = digest.firstOrNull { it.trackId == trackId }?.displayName
                        OutlinedButton(
                            onClick = {
                                mentionLineId = null
                                if (name != null) send(RemoteCommand.PlayTrack(trackId))
                            },
                            enabled = online && name != null,
                            shape = ScriptButtonShape,
                            contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                            modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp),
                        ) {
                            Text(
                                text = name ?: stringResource(R.string.script_mention_dangling),
                                style = StageText.Chip,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = { mentionLineId = null }, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(stringResource(R.string.panic_cancel), style = StageText.Chip, color = StageColors.Signal)
                }
            },
        )
    }
}

@Composable
private fun ScriptLines(
    script: Script,
    digest: List<TrackDigestEntry>,
    elapsedMs: Long?,
    enabled: Boolean,
    editingLineId: String?,
    addingLine: Boolean,
    editorDraft: ScriptLineEditorState?,
    onEditLine: (ScriptLine) -> Unit,
    onCloseEditor: () -> Unit,
    onLineTap: (ScriptLine) -> Unit,
    send: (RemoteCommand) -> Unit,
    modifier: Modifier = Modifier,
) {
    val follow = followIndex(script.lines, elapsedMs)
    val editorOpen = editingLineId != null || addingLine
    val listState = remember(script.id) { LazyListState() }
    LaunchedEffect(script.id, follow, editorOpen) {
        if (!editorOpen && follow >= 0) {
            listState.animateScrollToItem(follow)
        }
    }
    LaunchedEffect(addingLine) {
        if (addingLine) {
            listState.animateScrollToItem(script.lines.size)
        }
    }
    LazyColumn(
        state = listState,
        modifier = modifier.fillMaxWidth(),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        itemsIndexed(script.lines, key = { _, line -> line.id }) { index, line ->
            val holder = editorDraft
            if (editingLineId == line.id && holder != null && holder.lineId == line.id) {
                ScriptLineEditor(
                    scriptId = script.id,
                    line = line,
                    holder = holder,
                    digest = digest,
                    enabled = enabled,
                    onClose = onCloseEditor,
                    send = send,
                )
            } else {
                ScriptLineRow(
                    line = line,
                    digest = digest,
                    enabled = enabled,
                    isFollow = index == follow,
                    onTap = { onLineTap(line) },
                    onEdit = { onEditLine(line) },
                )
            }
        }
        if (addingLine) {
            item(key = ADDING_LINE_KEY) {
                val holder = editorDraft
                if (holder != null && holder.lineId == null && holder.scriptId == script.id) {
                    ScriptLineEditor(
                        scriptId = script.id,
                        line = null,
                        holder = holder,
                        digest = digest,
                        enabled = enabled,
                        onClose = onCloseEditor,
                        send = send,
                    )
                }
            }
        }
    }
}

@Composable
private fun ScriptLineRow(
    line: ScriptLine,
    digest: List<TrackDigestEntry>,
    enabled: Boolean,
    isFollow: Boolean,
    onTap: () -> Unit,
    onEdit: () -> Unit,
) {
    val followState = stringResource(R.string.script_follow_state)
    val dangling = stringResource(R.string.script_mention_dangling)
    var rowModifier = Modifier
        .fillMaxWidth()
        .background(if (isFollow) StageColors.SignalSoft else StageColors.Surface, ScriptPanelShape)
        .border(1.dp, if (isFollow) StageColors.Signal else StageColors.Line, ScriptPanelShape)
        .clickable(enabled = enabled) { onTap() }
    if (isFollow) {
        rowModifier = rowModifier.semantics { stateDescription = followState }
    }
    Row(
        modifier = rowModifier.padding(12.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Text(
            text = formatClockMs(line.atElapsedMs),
            style = StageText.Value,
            maxLines = 1,
            modifier = Modifier.widthIn(min = 56.dp),
        )
        Column(
            modifier = Modifier.weight(1f),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            if (line.text.isNotEmpty()) {
                Text(text = line.text, style = StageText.Value)
            }
            if (line.mentions.isNotEmpty()) {
                FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    line.mentions.forEach { trackId ->
                        val name = digest.firstOrNull { it.trackId == trackId }?.displayName
                        Box(
                            modifier = Modifier
                                .background(StageColors.SurfaceHigh, RoundedCornerShape(4.dp))
                                .padding(horizontal = 10.dp, vertical = 6.dp),
                        ) {
                            Text(
                                text = name ?: dangling,
                                style = StageText.Chip,
                                color = if (name == null) StageColors.Dim else StageColors.Foreground,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                    }
                }
            }
        }
        GlyphButton("✎", R.string.script_line_edit_description, enabled) { onEdit() }
    }
}

@Composable
private fun ScriptLineEditor(
    scriptId: String,
    line: ScriptLine?,
    holder: ScriptLineEditorState,
    digest: List<TrackDigestEntry>,
    enabled: Boolean,
    onClose: () -> Unit,
    send: (RemoteCommand) -> Unit,
) {
    var expanded by remember(holder) { mutableStateOf(false) }
    val draft = holder.draft
    val timeValid = parseClockInputMs(draft.timeText) != null
    val deleteDescription = stringResource(R.string.script_line_delete_description)
    val trackLabel = when {
        draft.trackId == null -> stringResource(R.string.script_no_track)
        else -> digest.firstOrNull { it.trackId == draft.trackId }?.displayName
            ?: stringResource(R.string.script_mention_dangling)
    }
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .background(StageColors.SurfaceAlt, ScriptPanelShape)
            .border(1.dp, StageColors.Line, ScriptPanelShape)
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        OutlinedTextField(
            value = draft.timeText,
            onValueChange = { holder.draft = holder.draft.copy(timeText = it) },
            label = { Text(stringResource(R.string.script_time_label)) },
            enabled = enabled,
            singleLine = true,
            isError = draft.timeText.isNotEmpty() && !timeValid,
            textStyle = StageText.Value,
            modifier = Modifier.fillMaxWidth(),
        )
        OutlinedTextField(
            value = draft.text,
            onValueChange = { holder.draft = holder.draft.copy(text = it) },
            label = { Text(stringResource(R.string.script_text_label)) },
            enabled = enabled,
            singleLine = true,
            textStyle = StageText.Value,
            modifier = Modifier.fillMaxWidth(),
        )
        Box(modifier = Modifier.fillMaxWidth()) {
            OutlinedButton(
                onClick = { expanded = true },
                enabled = enabled,
                shape = ScriptButtonShape,
                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp),
            ) {
                Text(
                    text = "$trackLabel ▾",
                    style = StageText.Chip,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            DropdownMenu(expanded = expanded, onDismissRequest = { expanded = false }) {
                DropdownMenuItem(
                    text = { Text(stringResource(R.string.script_no_track), maxLines = 1) },
                    onClick = {
                        holder.draft = holder.draft.copy(trackId = null)
                        expanded = false
                    },
                    enabled = enabled,
                )
                digest.forEach { item ->
                    DropdownMenuItem(
                        text = { Text(item.displayName, maxLines = 1, overflow = TextOverflow.Ellipsis) },
                        onClick = {
                            holder.draft = holder.draft.copy(trackId = item.trackId)
                            expanded = false
                        },
                        enabled = enabled,
                    )
                }
            }
        }
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            if (line != null) {
                OutlinedButton(
                    onClick = {
                        if (!holder.confirmDelete) {
                            holder.confirmDelete = true
                        } else {
                            send(RemoteCommand.RemoveScriptLine(scriptId, line.id))
                            onClose()
                        }
                    },
                    enabled = enabled,
                    shape = ScriptButtonShape,
                    contentPadding = PaddingValues(horizontal = 6.dp, vertical = 6.dp),
                    colors = ButtonDefaults.outlinedButtonColors(
                        contentColor = if (holder.confirmDelete) StageColors.Fault else StageColors.Dim,
                        disabledContentColor = StageColors.Dim,
                    ),
                    modifier = Modifier
                        .heightIn(min = 48.dp)
                        .widthIn(min = 48.dp)
                        .semantics { contentDescription = deleteDescription },
                ) {
                    Text(
                        text = if (holder.confirmDelete) "?" else "✕",
                        style = StageText.Value,
                        maxLines = 1,
                        modifier = Modifier.clearAndSetSemantics {},
                    )
                }
            }
            TextButton(
                onClick = onClose,
                enabled = enabled,
                modifier = Modifier.weight(1f).heightIn(min = 48.dp),
            ) {
                Text(stringResource(R.string.panic_cancel), style = StageText.Chip, color = StageColors.Signal, maxLines = 1)
            }
            Button(
                onClick = {
                    scriptLineCommand(scriptId, line?.id, holder.draft)?.let { command ->
                        send(command)
                        onClose()
                    }
                },
                enabled = enabled && timeValid,
                shape = ScriptButtonShape,
                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                modifier = Modifier.weight(1f).heightIn(min = 48.dp),
            ) {
                Text(
                    stringResource(R.string.project_ok),
                    style = StageText.Chip,
                    color = LocalContentColor.current,
                    maxLines = 1,
                )
            }
        }
    }
}

@Composable
private fun ScriptNameRow(
    text: String,
    enabled: Boolean,
    onTextChange: (String) -> Unit,
    onConfirm: () -> Unit,
    onCancel: () -> Unit,
) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        OutlinedTextField(
            value = text,
            onValueChange = onTextChange,
            label = { Text(stringResource(R.string.script_name_label)) },
            enabled = enabled,
            singleLine = true,
            textStyle = StageText.Value,
            modifier = Modifier.weight(1f),
        )
        OutlinedButton(
            onClick = onConfirm,
            enabled = enabled,
            shape = ScriptButtonShape,
            contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
            modifier = Modifier.heightIn(min = 48.dp),
        ) {
            Text(stringResource(R.string.project_ok), style = StageText.Chip, maxLines = 1)
        }
        TextButton(
            onClick = onCancel,
            enabled = enabled,
            modifier = Modifier.heightIn(min = 48.dp),
        ) {
            Text(stringResource(R.string.panic_cancel), style = StageText.Chip, color = StageColors.Signal, maxLines = 1)
        }
    }
}

@Composable
private fun GlyphButton(glyph: String, descriptionRes: Int, enabled: Boolean, fault: Boolean = false, onClick: () -> Unit) {
    val description = stringResource(descriptionRes)
    OutlinedButton(
        onClick = onClick,
        enabled = enabled,
        shape = ScriptButtonShape,
        contentPadding = PaddingValues(horizontal = 6.dp, vertical = 6.dp),
        colors = ButtonDefaults.outlinedButtonColors(
            contentColor = if (fault) StageColors.Fault else StageColors.Foreground,
            disabledContentColor = StageColors.Dim,
        ),
        modifier = Modifier
            .heightIn(min = 48.dp)
            .widthIn(min = 48.dp)
            .semantics { contentDescription = description },
    ) {
        Text(
            text = glyph,
            style = StageText.Value,
            maxLines = 1,
            modifier = Modifier.clearAndSetSemantics {},
        )
    }
}
