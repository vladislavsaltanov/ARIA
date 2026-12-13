package aria.monitor.app.ui

import aria.monitor.R
import aria.monitor.core.ControlLink
import aria.monitor.core.ControlState
import aria.monitor.core.EntryContent
import aria.monitor.core.Project
import aria.monitor.core.ProjectEntry
import aria.monitor.core.ProjectOverrides
import aria.monitor.core.RemoteCommand
import aria.monitor.core.TrackDigestEntry
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.text.KeyboardOptions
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
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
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
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import kotlin.math.floor

private val ProjectsPanelShape = RoundedCornerShape(8.dp)
private val ProjectsButtonShape = RoundedCornerShape(6.dp)

internal data class OverridesDraft(
    val name: String,
    val gainText: String,
    val cueInText: String,
    val cueOutText: String,
    val endAction: String,
)

internal fun overridesDraftFrom(entry: ProjectEntry): OverridesDraft {
    val overrides = (entry.content as? EntryContent.Track)?.overrides
    return OverridesDraft(
        name = overrides?.name ?: "",
        gainText = overrides?.gainDb?.let(::formatGainText) ?: "",
        cueInText = overrides?.cueInMs?.toString() ?: "",
        cueOutText = overrides?.cueOutMs?.toString() ?: "",
        endAction = overrides?.endAction ?: "",
    )
}

internal fun draftToOverrides(draft: OverridesDraft, existing: ProjectOverrides?): ProjectOverrides? {
    val result = ProjectOverrides(
        name = draft.name.trim().ifEmpty { null },
        color = existing?.color,
        note = existing?.note,
        gainDb = parseGainText(draft.gainText),
        endAction = draft.endAction.trim().ifEmpty { null },
        fadeIn = existing?.fadeIn,
        fadeOut = existing?.fadeOut,
        cueInMs = parseCueText(draft.cueInText),
        cueOutMs = parseCueText(draft.cueOutText),
        markers = existing?.markers,
        backingTrackId = existing?.backingTrackId,
    )
    val empty = result.name == null &&
        result.color == null &&
        result.note == null &&
        result.gainDb == null &&
        result.endAction == null &&
        result.fadeIn == null &&
        result.fadeOut == null &&
        result.cueInMs == null &&
        result.cueOutMs == null &&
        result.markers.isNullOrEmpty() &&
        result.backingTrackId == null
    return if (empty) null else result
}

private fun formatGainText(gainDb: Double): String =
    if (gainDb == floor(gainDb)) gainDb.toLong().toString() else gainDb.toString()

private fun parseGainText(text: String): Double? {
    val value = text.trim().replace(',', '.').toDoubleOrNull() ?: return null
    return value.takeIf { it.isFinite() }
}

private fun parseCueText(text: String): Long? {
    val value = text.trim().replace(',', '.').toDoubleOrNull() ?: return null
    if (!value.isFinite()) return null
    return floor(value + 0.5).toLong()
}

internal enum class ProjectHeaderAction {
    OpenCurrentProject,
    ToggleOpen,
}

internal fun projectHeaderAction(active: Boolean): ProjectHeaderAction =
    if (active) ProjectHeaderAction.OpenCurrentProject else ProjectHeaderAction.ToggleOpen

internal fun showTemporaryBanner(active: Boolean, open: Boolean): Boolean = open && !active

internal fun openProjectIdAfterActivation(openProjectId: String?, activatedProjectId: String): String? =
    if (openProjectId == activatedProjectId) null else openProjectId

@Composable
internal fun ControlProjects(
    control: ControlState,
    send: (RemoteCommand) -> Unit,
    wrapLongText: Boolean,
    onOpenCurrentProject: () -> Unit,
) {
    val show = control.show
    val online = control.link == ControlLink.Online
    var editMode by rememberSaveable { mutableStateOf(false) }
    var openProjectId by rememberSaveable { mutableStateOf<String?>(null) }
    var overridesEntryId by remember { mutableStateOf<String?>(null) }
    var renameTargetId by remember { mutableStateOf<String?>(null) }
    var renameText by remember { mutableStateOf("") }
    var deleteTargetId by remember { mutableStateOf<String?>(null) }
    var creatingProject by remember { mutableStateOf(false) }
    var newProjectName by remember { mutableStateOf("") }
    val projects = show?.projects.orEmpty()
    val digest = show?.trackDigest.orEmpty()
    Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Spacer(Modifier.weight(1f))
            OutlinedButton(
                onClick = { editMode = !editMode },
                shape = ProjectsButtonShape,
                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                colors = ButtonDefaults.outlinedButtonColors(contentColor = StageColors.Signal),
                modifier = Modifier.heightIn(min = 48.dp),
            ) {
                Text(
                    text = stringResource(if (editMode) R.string.projects_done else R.string.projects_edit),
                    style = StageText.Chip,
                    maxLines = 1,
                )
            }
        }
        projects.forEach { project ->
            key(project.id) {
                ProjectCard(
                    project = project,
                    active = show?.activeId == project.id,
                    open = openProjectId == project.id,
                    digest = digest,
                    enabled = online,
                    editMode = editMode,
                    wrapLongText = wrapLongText,
                    renaming = renameTargetId == project.id,
                    renameText = renameText,
                    deleting = deleteTargetId == project.id,
                    overridesEntryId = overridesEntryId,
                    onToggleOpen = {
                        openProjectId = if (openProjectId == project.id) null else project.id
                        overridesEntryId = null
                    },
                    onOpenCurrentProject = onOpenCurrentProject,
                    onCloseTemporary = {
                        if (openProjectId == project.id) openProjectId = null
                        overridesEntryId = null
                    },
                    onActivate = {
                        send(RemoteCommand.SetActiveProject(project.id))
                        val wasOpen = openProjectId == project.id
                        openProjectId = openProjectIdAfterActivation(openProjectId, project.id)
                        if (wasOpen) overridesEntryId = null
                    },
                    onRenameStart = {
                        renameTargetId = project.id
                        renameText = project.name
                    },
                    onRenameTextChange = { renameText = it },
                    onRenameConfirm = {
                        val name = renameText.trim()
                        if (name.isNotEmpty() && name != project.name) {
                            send(RemoteCommand.RenameProject(project.id, name))
                        }
                        renameTargetId = null
                    },
                    onRenameCancel = { renameTargetId = null },
                    onDeleteStart = { deleteTargetId = project.id },
                    onDeleteConfirm = {
                        send(RemoteCommand.DeleteProject(project.id))
                        deleteTargetId = null
                        if (openProjectId == project.id) openProjectId = null
                        overridesEntryId = null
                    },
                    onDeleteCancel = { deleteTargetId = null },
                    onToggleEditor = { entryId ->
                        overridesEntryId = if (overridesEntryId == entryId) null else entryId
                    },
                    send = send,
                )
            }
        }
        if (editMode && creatingProject) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                OutlinedTextField(
                    value = newProjectName,
                    onValueChange = { newProjectName = it },
                    label = { Text(stringResource(R.string.project_new_name_label)) },
                    enabled = online,
                    singleLine = true,
                    textStyle = StageText.Value,
                    modifier = Modifier.weight(1f),
                )
                OutlinedButton(
                    onClick = {
                        val name = newProjectName.trim()
                        if (name.isNotEmpty()) send(RemoteCommand.CreateProject(name))
                        creatingProject = false
                        newProjectName = ""
                    },
                    enabled = online,
                    shape = ProjectsButtonShape,
                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.project_create), style = StageText.Chip, maxLines = 1)
                }
                TextButton(
                    onClick = {
                        creatingProject = false
                        newProjectName = ""
                    },
                    enabled = online,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.panic_cancel), style = StageText.Chip, color = StageColors.Signal, maxLines = 1)
                }
            }
        }
        if (editMode) {
            OutlinedButton(
                onClick = {
                    creatingProject = !creatingProject
                    if (!creatingProject) newProjectName = ""
                },
                enabled = online,
                shape = ProjectsButtonShape,
                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                colors = ButtonDefaults.outlinedButtonColors(contentColor = StageColors.Signal),
                modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp),
            ) {
                Text(
                    text = stringResource(if (creatingProject) R.string.panic_cancel else R.string.project_create_toggle),
                    style = StageText.Chip,
                    maxLines = 1,
                )
            }
        }
    }
}

@Composable
private fun ProjectCard(
    project: Project,
    active: Boolean,
    open: Boolean,
    digest: List<TrackDigestEntry>,
    enabled: Boolean,
    editMode: Boolean,
    wrapLongText: Boolean,
    renaming: Boolean,
    renameText: String,
    deleting: Boolean,
    overridesEntryId: String?,
    onToggleOpen: () -> Unit,
    onOpenCurrentProject: () -> Unit,
    onCloseTemporary: () -> Unit,
    onActivate: () -> Unit,
    onRenameStart: () -> Unit,
    onRenameTextChange: (String) -> Unit,
    onRenameConfirm: () -> Unit,
    onRenameCancel: () -> Unit,
    onDeleteStart: () -> Unit,
    onDeleteConfirm: () -> Unit,
    onDeleteCancel: () -> Unit,
    onToggleEditor: (String) -> Unit,
    send: (RemoteCommand) -> Unit,
) {
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .background(StageColors.Surface, ProjectsPanelShape)
            .border(1.dp, if (active) StageColors.Signal else StageColors.Line, ProjectsPanelShape)
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        val showRename = renaming && editMode
        val showDelete = deleting && editMode
        when {
            showRename -> RenameRow(
                text = renameText,
                enabled = enabled,
                onTextChange = onRenameTextChange,
                onConfirm = onRenameConfirm,
                onCancel = onRenameCancel,
            )

            showDelete -> DeleteRow(
                project = project,
                enabled = enabled,
                onConfirm = onDeleteConfirm,
                onCancel = onDeleteCancel,
            )

            else -> ProjectHeader(
                project = project,
                active = active,
                open = open,
                enabled = enabled,
                editMode = editMode,
                onToggleOpen = onToggleOpen,
                onOpenCurrentProject = onOpenCurrentProject,
                onActivate = onActivate,
                onRenameStart = onRenameStart,
                onDeleteStart = onDeleteStart,
                wrapLongText = wrapLongText,
            )
        }
        if (open && !showRename && !showDelete) {
            ProjectBody(
                project = project,
                digest = digest,
                enabled = enabled,
                editMode = editMode,
                showBanner = showTemporaryBanner(active, open),
                wrapLongText = wrapLongText,
                overridesEntryId = overridesEntryId,
                onToggleEditor = onToggleEditor,
                onCloseTemporary = onCloseTemporary,
                onActivate = onActivate,
                send = send,
            )
        }
    }
}

@Composable
private fun ProjectHeader(
    project: Project,
    active: Boolean,
    open: Boolean,
    enabled: Boolean,
    editMode: Boolean,
    onToggleOpen: () -> Unit,
    onOpenCurrentProject: () -> Unit,
    onActivate: () -> Unit,
    onRenameStart: () -> Unit,
    onDeleteStart: () -> Unit,
    wrapLongText: Boolean,
) {
    val openState = stringResource(if (open) R.string.project_state_open else R.string.project_state_closed)
    Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Text(
            text = project.name,
            style = StageText.Title,
            maxLines = longTextMaxLines(wrapLongText),
            overflow = if (wrapLongText) TextOverflow.Clip else TextOverflow.Ellipsis,
            modifier = Modifier
                .weight(1f)
                .heightIn(min = 48.dp)
                .clickable {
                    when (projectHeaderAction(active)) {
                        ProjectHeaderAction.OpenCurrentProject -> onOpenCurrentProject()
                        ProjectHeaderAction.ToggleOpen -> onToggleOpen()
                    }
                }
                .then(if (active) Modifier else Modifier.semantics { stateDescription = openState })
                .padding(vertical = 12.dp)
                .longTextMarquee(wrapLongText),
        )
        if (active) {
            Text(
                text = stringResource(R.string.project_active_badge),
                style = StageText.Chip,
                color = StageColors.Signal,
                maxLines = 1,
                modifier = Modifier
                    .background(StageColors.SignalSoft, RoundedCornerShape(4.dp))
                    .padding(horizontal = 10.dp, vertical = 8.dp),
            )
        } else {
            OutlinedButton(
                onClick = onActivate,
                enabled = enabled,
                shape = ProjectsButtonShape,
                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                modifier = Modifier.heightIn(min = 48.dp),
            ) {
                Text(stringResource(R.string.project_activate), style = StageText.Chip, maxLines = 1)
            }
        }
        if (editMode) {
            GlyphButton("✎", R.string.project_rename_description, enabled) { onRenameStart() }
            GlyphButton("×", R.string.project_delete_description, enabled, fault = true) { onDeleteStart() }
        }
    }
}

@Composable
private fun RenameRow(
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
            label = { Text(stringResource(R.string.project_rename_label)) },
            enabled = enabled,
            singleLine = true,
            textStyle = StageText.Value,
            modifier = Modifier.weight(1f),
        )
        OutlinedButton(
            onClick = onConfirm,
            enabled = enabled,
            shape = ProjectsButtonShape,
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
private fun DeleteRow(
    project: Project,
    enabled: Boolean,
    onConfirm: () -> Unit,
    onCancel: () -> Unit,
) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Text(
            text = stringResource(R.string.project_delete_question, project.name),
            style = StageText.Value,
            modifier = Modifier.weight(1f),
        )
        OutlinedButton(
            onClick = onConfirm,
            enabled = enabled,
            shape = ProjectsButtonShape,
            contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
            colors = ButtonDefaults.outlinedButtonColors(contentColor = StageColors.Fault),
            modifier = Modifier.heightIn(min = 48.dp),
        ) {
            Text(stringResource(R.string.project_delete), style = StageText.Chip, maxLines = 1)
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
private fun TemporaryBannerRow(enabled: Boolean, onClose: () -> Unit, onActivate: () -> Unit) {
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .background(StageColors.SignalSoft, ProjectsPanelShape)
            .border(1.dp, StageColors.Signal, ProjectsPanelShape)
            .padding(horizontal = 8.dp, vertical = 6.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Text(
            text = stringResource(R.string.project_temporary),
            style = StageText.Chip,
            color = StageColors.Signal,
            maxLines = 1,
        )
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            TextButton(
                onClick = onClose,
                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                modifier = Modifier.heightIn(min = 48.dp),
            ) {
                Text(stringResource(R.string.project_temporary_close), style = StageText.Chip, color = StageColors.Signal, maxLines = 1)
            }
            OutlinedButton(
                onClick = onActivate,
                enabled = enabled,
                shape = ProjectsButtonShape,
                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                colors = ButtonDefaults.outlinedButtonColors(contentColor = StageColors.Signal),
                modifier = Modifier.heightIn(min = 48.dp),
            ) {
                Text(stringResource(R.string.project_make_active), style = StageText.Chip, maxLines = 1)
            }
        }
    }
}

@Composable
private fun ProjectBody(
    project: Project,
    digest: List<TrackDigestEntry>,
    enabled: Boolean,
    editMode: Boolean,
    showBanner: Boolean,
    wrapLongText: Boolean,
    overridesEntryId: String?,
    onToggleEditor: (String) -> Unit,
    onCloseTemporary: () -> Unit,
    onActivate: () -> Unit,
    send: (RemoteCommand) -> Unit,
) {
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        if (showBanner) {
            TemporaryBannerRow(enabled = enabled, onClose = onCloseTemporary, onActivate = onActivate)
        }
        if (project.entries.isEmpty()) {
            Text(
                text = stringResource(R.string.projects_empty),
                style = StageText.Meta,
                color = StageColors.Dim,
            )
        }
        project.entries.forEachIndexed { index, entry ->
            key(entry.id) {
                EntryRow(
                    entry = entry,
                    index = index,
                    count = project.entries.size,
                    digest = digest,
                    enabled = enabled,
                    editMode = editMode,
                    wrapLongText = wrapLongText,
                    editorOpen = entry.id == overridesEntryId,
                    onToggleEditor = { onToggleEditor(entry.id) },
                    send = send,
                )
            }
        }
        if (editMode) {
            AddEntryRow(projectId = project.id, digest = digest, enabled = enabled, send = send)
        }
    }
}

@Composable
private fun EntryRow(
    entry: ProjectEntry,
    index: Int,
    count: Int,
    digest: List<TrackDigestEntry>,
    enabled: Boolean,
    editMode: Boolean,
    wrapLongText: Boolean,
    editorOpen: Boolean,
    onToggleEditor: () -> Unit,
    send: (RemoteCommand) -> Unit,
) {
    val track = entry.content as? EntryContent.Track
    val label = when (val content = entry.content) {
        is EntryContent.Track -> {
            val base = digest.firstOrNull { it.trackId == content.trackId }?.displayName
                ?: stringResource(R.string.entry_dangling)
            val overrideName = content.overrides?.name?.takeIf { it.isNotEmpty() }
            if (overrideName != null) {
                stringResource(R.string.entry_name_override_format, base, overrideName)
            } else {
                base
            }
        }

        is EntryContent.Note -> content.text
    }
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .background(StageColors.SurfaceAlt, ProjectsPanelShape)
                .border(1.dp, StageColors.Line, ProjectsPanelShape)
                .padding(horizontal = 8.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Text(
                text = label,
                style = StageText.Value,
                maxLines = longTextMaxLines(wrapLongText),
                overflow = if (wrapLongText) TextOverflow.Clip else TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f).longTextMarquee(wrapLongText),
            )
            if (track != null) {
                GlyphButton("▶", R.string.entry_jump_description, enabled) {
                    send(RemoteCommand.JumpTo(entry.id))
                }
            }
            if (editMode && index > 0) {
                GlyphButton("↑", R.string.entry_up_description, enabled) {
                    send(RemoteCommand.MoveEntry(entry.id, index - 1))
                }
            }
            if (editMode && index < count - 1) {
                GlyphButton("↓", R.string.entry_down_description, enabled) {
                    send(RemoteCommand.MoveEntry(entry.id, index + 1))
                }
            }
            if (editMode && track != null) {
                GlyphButton("⚙", R.string.entry_editor_description, enabled) { onToggleEditor() }
            }
            if (editMode) {
                GlyphButton("×", R.string.entry_remove_description, enabled, fault = true) {
                    send(RemoteCommand.RemoveEntry(entry.id))
                }
            }
        }
        if (editMode && track != null && editorOpen) {
            OverridesEditor(entry = entry, track = track, enabled = enabled, onClose = onToggleEditor, send = send)
        }
    }
}

@Composable
private fun OverridesEditor(
    entry: ProjectEntry,
    track: EntryContent.Track,
    enabled: Boolean,
    onClose: () -> Unit,
    send: (RemoteCommand) -> Unit,
) {
    var draft by remember(entry.id) { mutableStateOf(overridesDraftFrom(entry)) }
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .background(StageColors.SurfaceAlt, ProjectsPanelShape)
            .border(1.dp, StageColors.Line, ProjectsPanelShape)
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        OutlinedTextField(
            value = draft.name,
            onValueChange = { draft = draft.copy(name = it) },
            label = { Text(stringResource(R.string.overrides_name_label)) },
            enabled = enabled,
            singleLine = true,
            textStyle = StageText.Value,
            modifier = Modifier.fillMaxWidth(),
        )
        OutlinedTextField(
            value = draft.gainText,
            onValueChange = { draft = draft.copy(gainText = it) },
            label = { Text(stringResource(R.string.overrides_gain_label)) },
            enabled = enabled,
            singleLine = true,
            textStyle = StageText.Value,
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
            modifier = Modifier.fillMaxWidth(),
        )
        OutlinedTextField(
            value = draft.cueInText,
            onValueChange = { draft = draft.copy(cueInText = it) },
            label = { Text(stringResource(R.string.overrides_cue_in_label)) },
            enabled = enabled,
            singleLine = true,
            textStyle = StageText.Value,
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
            modifier = Modifier.fillMaxWidth(),
        )
        OutlinedTextField(
            value = draft.cueOutText,
            onValueChange = { draft = draft.copy(cueOutText = it) },
            label = { Text(stringResource(R.string.overrides_cue_out_label)) },
            enabled = enabled,
            singleLine = true,
            textStyle = StageText.Value,
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
            modifier = Modifier.fillMaxWidth(),
        )
        EndActionChips(selected = draft.endAction, enabled = enabled) { draft = draft.copy(endAction = it) }
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Button(
                onClick = {
                    send(RemoteCommand.SetEntryOverrides(entry.id, draftToOverrides(draft, track.overrides)))
                    onClose()
                },
                enabled = enabled,
                shape = ProjectsButtonShape,
                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                modifier = Modifier.weight(1f).heightIn(min = 48.dp),
            ) {
                Text(
                    stringResource(R.string.overrides_apply),
                    style = StageText.Chip,
                    color = LocalContentColor.current,
                    maxLines = 1,
                )
            }
            OutlinedButton(
                onClick = {
                    send(RemoteCommand.SetEntryOverrides(entry.id, null))
                    onClose()
                },
                enabled = enabled,
                shape = ProjectsButtonShape,
                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                colors = ButtonDefaults.outlinedButtonColors(contentColor = StageColors.Fault),
                modifier = Modifier.weight(1f).heightIn(min = 48.dp),
            ) {
                Text(stringResource(R.string.overrides_reset), style = StageText.Chip, maxLines = 1)
            }
            TextButton(
                onClick = onClose,
                enabled = enabled,
                modifier = Modifier.weight(1f).heightIn(min = 48.dp),
            ) {
                Text(stringResource(R.string.panic_cancel), style = StageText.Chip, color = StageColors.Signal, maxLines = 1)
            }
        }
    }
}

@Composable
private fun EndActionChips(selected: String, enabled: Boolean, onSelect: (String) -> Unit) {
    val options = listOf(
        "" to R.string.overrides_end_action_as_is,
        "Pause" to R.string.end_action_pause,
        "Stop" to R.string.end_action_stop,
        "Replay" to R.string.end_action_replay,
        "Advance" to R.string.end_action_advance,
    )
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Text(stringResource(R.string.overrides_end_action_label), style = StageText.Label)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            options.forEach { (value, labelRes) ->
                val isSelected = value == selected
                Box(
                    modifier = Modifier
                        .heightIn(min = 48.dp)
                        .background(if (isSelected) StageColors.SignalSoft else StageColors.Surface, ProjectsButtonShape)
                        .border(1.dp, if (isSelected) StageColors.Signal else StageColors.Line, ProjectsButtonShape)
                        .selectable(selected = isSelected, enabled = enabled, role = Role.RadioButton) { onSelect(value) }
                        .padding(horizontal = 14.dp, vertical = 12.dp),
                    contentAlignment = Alignment.Center,
                ) {
                    Text(
                        text = stringResource(labelRes),
                        style = StageText.Chip,
                        color = if (isSelected) StageColors.Signal else StageColors.Foreground,
                        maxLines = 1,
                        modifier = Modifier.clearAndSetSemantics {},
                    )
                }
            }
        }
    }
}

@Composable
private fun AddEntryRow(
    projectId: String,
    digest: List<TrackDigestEntry>,
    enabled: Boolean,
    send: (RemoteCommand) -> Unit,
) {
    var selectedTrackId by remember(projectId) { mutableStateOf<String?>(null) }
    var expanded by remember(projectId) { mutableStateOf(false) }
    val selected = digest.firstOrNull { it.trackId == selectedTrackId } ?: digest.firstOrNull()
    val placeholder = stringResource(R.string.add_entry_no_tracks)
    Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Box(modifier = Modifier.weight(1f)) {
            OutlinedButton(
                onClick = { expanded = true },
                enabled = enabled && digest.isNotEmpty(),
                shape = ProjectsButtonShape,
                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp),
            ) {
                Text(
                    text = "${selected?.displayName ?: placeholder} ▾",
                    style = StageText.Chip,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            DropdownMenu(expanded = expanded, onDismissRequest = { expanded = false }) {
                digest.forEach { item ->
                    DropdownMenuItem(
                        text = { Text(item.displayName, maxLines = 1) },
                        onClick = {
                            selectedTrackId = item.trackId
                            expanded = false
                        },
                        enabled = enabled,
                    )
                }
            }
        }
        OutlinedButton(
            onClick = { selected?.let { send(RemoteCommand.AddEntry(projectId, it.trackId)) } },
            enabled = enabled && selected != null,
            shape = ProjectsButtonShape,
            contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
            modifier = Modifier.heightIn(min = 48.dp),
        ) {
            Text(stringResource(R.string.add_entry_button), style = StageText.Chip, maxLines = 1)
        }
    }
}

@Composable
private fun GlyphButton(glyph: String, descriptionRes: Int, enabled: Boolean, fault: Boolean = false, onClick: () -> Unit) {
    val description = stringResource(descriptionRes)
    OutlinedButton(
        onClick = onClick,
        enabled = enabled,
        shape = ProjectsButtonShape,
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
