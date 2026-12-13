package aria.monitor.app.ui

import aria.monitor.R
import aria.monitor.core.ControlLink
import aria.monitor.core.ControlState
import aria.monitor.core.DeckContent
import aria.monitor.core.EntryContent
import aria.monitor.core.NumberingMode
import aria.monitor.core.Project
import aria.monitor.core.ProjectEntry
import aria.monitor.core.RemoteCommand
import aria.monitor.core.ShowState
import aria.monitor.core.TrackDigestEntry
import aria.monitor.core.effectiveNumbering
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp

private val CurrentProjectRowShape = RoundedCornerShape(8.dp)

internal fun activeProject(show: ShowState?): Project? {
    val activeId = show?.activeId ?: return null
    return show.projects.firstOrNull { it.id == activeId }
}

internal fun projectEntryLabel(entry: ProjectEntry, digest: List<TrackDigestEntry>, dangling: String): String =
    when (val content = entry.content) {
        is EntryContent.Track -> {
            val base = digest.firstOrNull { it.trackId == content.trackId }?.displayName ?: dangling
            val overrideName = content.overrides?.name?.takeIf { it.isNotEmpty() }
            if (overrideName != null) "$base → $overrideName" else base
        }

        is EntryContent.Note -> content.text
    }

internal fun entryNumbers(entries: List<ProjectEntry>, mode: NumberingMode): List<String?> {
    var next = 0
    return entries.map { entry ->
        when (mode) {
            NumberingMode.Off -> null
            NumberingMode.All -> (++next).toString().padStart(2, '0')
            NumberingMode.TracksOnly ->
                if (entry.content is EntryContent.Track) (++next).toString().padStart(2, '0') else null
        }
    }
}

internal fun isProjectEntryPlaying(entry: ProjectEntry, current: DeckContent?): Boolean {
    val deck = current ?: return false
    val track = entry.content as? EntryContent.Track ?: return false
    val entryId = deck.entryId
    return if (entryId != null) entry.id == entryId else track.trackId == deck.trackId
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
internal fun ControlCurrentProject(control: ControlState, send: (RemoteCommand) -> Unit, wrapLongText: Boolean) {
    val show = control.show
    val project = activeProject(show)
    val online = control.link == ControlLink.Online
    var selectedEntryId by rememberSaveable(project?.id) { mutableStateOf<String?>(null) }
    Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Text(
            text = stringResource(R.string.current_project_double_tap_hint),
            style = StageText.Hint,
            modifier = Modifier.fillMaxWidth(),
        )
        if (project == null) {
            Text(
                text = stringResource(R.string.current_project_none),
                style = StageText.Meta,
                color = StageColors.Dim,
            )
        } else {
            Text(
                text = project.name,
                style = StageText.Title,
                maxLines = longTextMaxLines(wrapLongText),
                overflow = if (wrapLongText) TextOverflow.Clip else TextOverflow.Ellipsis,
                modifier = Modifier.fillMaxWidth().longTextMarquee(wrapLongText),
            )
            if (project.entries.isEmpty()) {
                Text(
                    text = stringResource(R.string.projects_empty),
                    style = StageText.Meta,
                    color = StageColors.Dim,
                )
            }
            val digest = show?.trackDigest.orEmpty()
            val current = control.transport?.current
            val numberingMode = effectiveNumbering(project.numbering, control.mixer?.globalNumbering)
            val numbers = entryNumbers(project.entries, numberingMode)
            project.entries.forEachIndexed { index, entry ->
                key(entry.id) {
                    CurrentEntryRow(
                        entry = entry,
                        digest = digest,
                        playing = isProjectEntryPlaying(entry, current),
                        selected = entry.id == selectedEntryId,
                        enabled = online,
                        wrapLongText = wrapLongText,
                        number = numbers[index],
                        showNumberGutter = numberingMode != NumberingMode.Off,
                        onSelect = { selectedEntryId = entry.id },
                        send = send,
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun CurrentEntryRow(
    entry: ProjectEntry,
    digest: List<TrackDigestEntry>,
    playing: Boolean,
    selected: Boolean,
    enabled: Boolean,
    wrapLongText: Boolean,
    number: String?,
    showNumberGutter: Boolean,
    onSelect: () -> Unit,
    send: (RemoteCommand) -> Unit,
) {
    val track = entry.content as? EntryContent.Track
    val dangling = stringResource(R.string.entry_dangling)
    val label = projectEntryLabel(entry, digest, dangling)
    val stripe = track?.overrides?.color?.let(::queueColorArgb)?.let { Color(it) }
        ?: if (playing) StageColors.Ok else StageColors.Line
    val playingDescription = stringResource(R.string.queue_playing)
    val selectedDescription = stringResource(R.string.current_project_selected)
    val borderColor = when {
        playing -> StageColors.Signal
        selected -> StageColors.Signal
        else -> StageColors.Line
    }
    val backgroundColor = when {
        playing -> StageColors.SignalSoft
        selected -> StageColors.SurfaceHigh
        else -> StageColors.SurfaceAlt
    }
    val rowModifier = Modifier
        .fillMaxWidth()
        .heightIn(min = 52.dp)
        .height(IntrinsicSize.Max)
        .background(backgroundColor, CurrentProjectRowShape)
        .border(1.dp, borderColor, CurrentProjectRowShape)
        .then(
            if (track != null) {
                Modifier.combinedClickable(
                    onClick = { onSelect() },
                    onDoubleClick = {
                        onSelect()
                        if (enabled) send(RemoteCommand.JumpTo(entry.id))
                    },
                )
            } else {
                Modifier
            },
        )
        .padding(horizontal = 8.dp, vertical = 6.dp)
        .semantics {
            if (selected) stateDescription = selectedDescription
            if (playing) stateDescription = playingDescription
        }
    Row(
        modifier = rowModifier,
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        if (showNumberGutter) {
            Text(
                text = number ?: "",
                style = StageText.Meta,
                color = if (playing) StageColors.Signal else StageColors.Dim,
                maxLines = 1,
                textAlign = TextAlign.End,
                modifier = Modifier.width(36.dp).clearAndSetSemantics {},
            )
        }
        if (track != null) {
            Box(
                modifier = Modifier
                    .width(4.dp)
                    .fillMaxHeight()
                    .background(stripe, RoundedCornerShape(2.dp)),
            )
        }
        if (playing) {
            Text(
                text = "▶",
                style = StageText.Value,
                color = StageColors.Signal,
                maxLines = 1,
                modifier = Modifier.clearAndSetSemantics {},
            )
        }
        Text(
            text = label,
            style = if (track == null) StageText.Value.copy(fontStyle = FontStyle.Italic) else StageText.Value,
            color = when {
                playing -> StageColors.Signal
                track == null -> StageColors.Dim
                else -> StageColors.Foreground
            },
            maxLines = longTextMaxLines(wrapLongText),
            overflow = if (wrapLongText) TextOverflow.Clip else TextOverflow.Ellipsis,
            modifier = Modifier.weight(1f).longTextMarquee(wrapLongText),
        )
    }
}
