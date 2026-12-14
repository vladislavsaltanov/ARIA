package aria.monitor.app.ui

import aria.monitor.R
import aria.monitor.core.ControlLink
import aria.monitor.core.ControlState
import aria.monitor.core.DeckContent
import aria.monitor.core.QueueItem
import aria.monitor.core.RemoteCommand
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp

private const val QUEUE_COLOR_RGB_LENGTH = 6
private const val QUEUE_COLOR_ARGB_LENGTH = 8
private const val QUEUE_COLOR_ALPHA_MASK = 0xFF000000L

private val QueueRowShape = RoundedCornerShape(8.dp)
private val QueueButtonShape = RoundedCornerShape(6.dp)

internal fun isQueuePlaying(item: QueueItem, current: DeckContent?): Boolean {
    val deck = current ?: return false
    val itemEntryId = item.entryId
    val currentEntryId = deck.entryId
    return if (itemEntryId != null && currentEntryId != null) {
        itemEntryId == currentEntryId
    } else {
        item.trackId == deck.trackId
    }
}

internal fun queueColorArgb(text: String?): Long? {
    val raw = text?.trim()?.removePrefix("#") ?: return null
    if (raw.length != QUEUE_COLOR_RGB_LENGTH && raw.length != QUEUE_COLOR_ARGB_LENGTH) return null
    val value = raw.toLongOrNull(16) ?: return null
    return if (raw.length == QUEUE_COLOR_RGB_LENGTH) QUEUE_COLOR_ALPHA_MASK or value else value
}

@Composable
internal fun ControlQueue(control: ControlState, send: (RemoteCommand) -> Unit, wrapLongText: Boolean) {
    val items = control.queue
    val current = control.transport?.current
    val online = control.link == ControlLink.Online
    var clearConfirm by remember { mutableStateOf(false) }
    Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(R.string.subtab_queue),
                style = StageText.Title,
                maxLines = 1,
                modifier = Modifier.weight(1f),
            )
            OutlinedButton(
                onClick = { clearConfirm = true },
                enabled = online && items.isNotEmpty(),
                shape = QueueButtonShape,
                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                colors = ButtonDefaults.outlinedButtonColors(
                    contentColor = StageColors.Fault,
                    disabledContentColor = StageColors.Dim,
                ),
                modifier = Modifier.heightIn(min = 48.dp),
            ) {
                Text(stringResource(R.string.queue_clear), style = StageText.Chip, maxLines = 1)
            }
        }
        if (items.isEmpty()) {
            Text(
                text = stringResource(R.string.queue_empty),
                style = StageText.Meta,
                color = StageColors.Dim,
            )
        } else {
            items.forEachIndexed { index, item ->
                QueueRow(
                    item = item,
                    current = current,
                    index = index,
                    count = items.size,
                    enabled = online,
                    wrapLongText = wrapLongText,
                    send = send,
                )
            }
        }
    }
    if (clearConfirm) {
        AlertDialog(
            onDismissRequest = { clearConfirm = false },
            title = { Text(stringResource(R.string.queue_clear_title)) },
            text = { Text(stringResource(R.string.queue_clear_body)) },
            confirmButton = {
                TextButton(
                    onClick = {
                        clearConfirm = false
                        send(RemoteCommand.ClearQueue)
                    },
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.queue_clear), style = StageText.Chip, color = StageColors.Fault)
                }
            },
            dismissButton = {
                TextButton(
                    onClick = { clearConfirm = false },
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.panic_cancel), style = StageText.Chip, color = StageColors.Signal)
                }
            },
        )
    }
}

@Composable
private fun QueueRow(
    item: QueueItem,
    current: DeckContent?,
    index: Int,
    count: Int,
    enabled: Boolean,
    wrapLongText: Boolean,
    send: (RemoteCommand) -> Unit,
) {
    val playing = isQueuePlaying(item, current)
    val stripe = queueColorArgb(item.color)?.let { Color(it) }
        ?: if (playing) StageColors.Ok else StageColors.Line
    val playingDescription = stringResource(R.string.queue_playing)
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .height(IntrinsicSize.Max)
            .background(if (playing) StageColors.SignalSoft else StageColors.Surface, QueueRowShape)
            .border(1.dp, if (playing) StageColors.Signal else StageColors.Line, QueueRowShape)
            .padding(horizontal = 8.dp, vertical = 6.dp)
            .semantics {
                if (playing) stateDescription = playingDescription
            },
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Box(
            modifier = Modifier
                .width(4.dp)
                .fillMaxHeight()
                .background(stripe, RoundedCornerShape(2.dp)),
        )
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
            text = item.displayName,
            style = StageText.Value,
            color = if (playing) StageColors.Signal else StageColors.Foreground,
            maxLines = longTextMaxLines(wrapLongText),
            overflow = if (wrapLongText) TextOverflow.Clip else TextOverflow.Ellipsis,
            modifier = Modifier
                .weight(1f)
                .longTextMarquee(wrapLongText),
        )
        if (index > 0) {
            QueueButton("↑", R.string.queue_up_description, enabled) {
                send(RemoteCommand.MoveQueueItem(from = index, to = index - 1))
            }
        }
        if (index < count - 1) {
            QueueButton("↓", R.string.queue_down_description, enabled) {
                send(RemoteCommand.MoveQueueItem(from = index, to = index + 1))
            }
        }
        QueueButton("×", R.string.queue_remove_description, enabled, fault = true) {
            send(RemoteCommand.RemoveFromQueue(index))
        }
    }
}

@Composable
private fun QueueButton(glyph: String, descriptionRes: Int, enabled: Boolean, fault: Boolean = false, onClick: () -> Unit) {
    val description = stringResource(descriptionRes)
    OutlinedButton(
        onClick = onClick,
        enabled = enabled,
        shape = QueueButtonShape,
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

