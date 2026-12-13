package aria.monitor.app.ui

import aria.monitor.R
import aria.monitor.core.BeatGridDto
import aria.monitor.core.ControlLink
import aria.monitor.core.ControlState
import aria.monitor.core.DeckContent
import aria.monitor.core.RemoteCommand
import aria.monitor.core.TrackDigestEntry
import aria.monitor.core.TransportState
import aria.monitor.core.formatClockMs
import androidx.compose.foundation.background
import androidx.compose.foundation.basicMarquee
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameMillis
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.changedToDown
import androidx.compose.ui.input.pointer.changedToUp
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay
import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.floor

private const val BPM_MIN = 20.0
private const val BPM_MAX = 300.0
private const val DEFAULT_BEATS_PER_BAR = 4
private const val LOW_REMAINING_MS = 10_000L
private const val DISABLED_ALPHA = 0.4f
private const val RATIO_MIN = 0f
private const val RATIO_MAX = 1f
private const val SEEK_PENDING_TIMEOUT_MS = 3_000L
private const val SEEK_CATCH_UP_MIN_MS = 1_500L
private const val SEEK_CATCH_UP_MAX_MS = 3_000L
private const val METER_SMOOTHING_RELEASE_MS = 250
private const val METER_SMOOTHING_ENABLED = true
private const val FIRST_METER_ELAPSED_MS = 33.0
private const val MAX_METER_ELAPSED_MS = 1000L

private val NowPanelShape = RoundedCornerShape(8.dp)
private val NowButtonShape = RoundedCornerShape(6.dp)
private val SeekThumbSize = 16.dp
private val SeekTrackHeight = 4.dp
private val SeekTrackShape = RoundedCornerShape(2.dp)

internal fun trackTotalEndMs(current: DeckContent?): Long? {
    val deck = current ?: return null
    val endMs = deck.cueOutMs ?: deck.durationMs ?: return null
    return endMs.takeIf { it > 0 }
}

internal fun seekPositionMs(current: DeckContent?, ratio: Float): Long? {
    val totalEndMs = trackTotalEndMs(current) ?: return null
    val clamped = ratio.coerceIn(RATIO_MIN, RATIO_MAX)
    return floor(clamped.toDouble() * totalEndMs.toDouble() + 0.5).toLong().coerceIn(0L, totalEndMs)
}

internal fun seekBarRatio(current: DeckContent?, positionMs: Long?, dragRatio: Float?, pendingMs: Long? = null): Float {
    dragRatio?.let { return it.coerceIn(RATIO_MIN, RATIO_MAX) }
    val totalEndMs = trackTotalEndMs(current) ?: return RATIO_MIN
    val held = heldSeekPositionMs(positionMs, pendingMs, totalEndMs) ?: return RATIO_MIN
    return (held.toFloat() / totalEndMs.toFloat()).coerceIn(RATIO_MIN, RATIO_MAX)
}

internal fun seekCatchUpToleranceMs(totalEndMs: Long?): Long {
    val scaled = (totalEndMs ?: 0L) / 100
    return scaled.coerceIn(SEEK_CATCH_UP_MIN_MS, SEEK_CATCH_UP_MAX_MS)
}

internal fun seekPendingCaughtUp(positionMs: Long?, pendingMs: Long?, totalEndMs: Long?): Boolean {
    val pending = pendingMs ?: return false
    val position = positionMs ?: return false
    return abs(position - pending) <= seekCatchUpToleranceMs(totalEndMs)
}

internal fun heldSeekPositionMs(positionMs: Long?, pendingMs: Long?, totalEndMs: Long?): Long? {
    val held = pendingMs ?: return positionMs
    return if (seekPendingCaughtUp(positionMs, held, totalEndMs)) positionMs else held
}

internal fun shouldClearPendingSeek(positionMs: Long?, pendingMs: Long?, totalEndMs: Long?, elapsedSinceReleaseMs: Long): Boolean {
    pendingMs ?: return false
    if (elapsedSinceReleaseMs >= SEEK_PENDING_TIMEOUT_MS) return true
    return seekPendingCaughtUp(positionMs, pendingMs, totalEndMs)
}

internal fun seekRatioAt(xPx: Float, widthPx: Float): Float {
    if (!xPx.isFinite() || !(widthPx > 0f)) return RATIO_MIN
    return (xPx / widthPx).coerceIn(RATIO_MIN, RATIO_MAX)
}

internal fun seekRatioAtPhysical(xPx: Float, widthPx: Float, isRtl: Boolean): Float =
    seekRatioAt(if (isRtl) widthPx - xPx else xPx, widthPx)

internal fun bpmGridFor(trackId: String, transport: TransportState?, digest: List<TrackDigestEntry>): BeatGridDto? {
    transport?.current?.takeIf { it.trackId == trackId }?.grid?.let { return it }
    transport?.next?.takeIf { it.trackId == trackId }?.grid?.let { return it }
    return digest.firstOrNull { it.trackId == trackId }?.grid
}

internal fun bpmCommand(trackId: String, text: String, grid: BeatGridDto?): RemoteCommand? {
    val raw = text.trim()
    if (raw.isEmpty()) return RemoteCommand.SetTrackGrid(trackId, null)
    val parsed = raw.replace(',', '.').toDoubleOrNull() ?: return null
    if (!(parsed >= BPM_MIN && parsed <= BPM_MAX)) return null
    val bpm = floor(parsed * 10.0 + 0.5) / 10.0
    return RemoteCommand.SetTrackGrid(
        trackId,
        BeatGridDto(
            bpm = bpm,
            beatsPerBar = grid?.beatsPerBar ?: DEFAULT_BEATS_PER_BAR,
            firstBeatMs = grid?.firstBeatMs ?: 0L,
        ),
    )
}

internal fun peakFraction(peak: Float?): Float {
    val value = peak ?: return RATIO_MIN
    if (value.isNaN()) return RATIO_MIN
    return value.coerceIn(RATIO_MIN, RATIO_MAX)
}

internal fun smoothLevel(shown: Double, target: Double, elapsedMs: Double, releaseMs: Int, enabled: Boolean): Double {
    if (!enabled || releaseMs <= 0 || target >= shown) {
        return target
    }
    val gain = 1.0 - exp(-elapsedMs / releaseMs)
    return shown + (target - shown) * gain
}

internal fun meterElapsedMs(lastStampMs: Long, nowMs: Long): Double {
    if (lastStampMs == 0L) {
        return FIRST_METER_ELAPSED_MS
    }
    return (nowMs - lastStampMs).coerceIn(0L, MAX_METER_ELAPSED_MS).toDouble()
}

internal fun meterReset(status: String?, lufsPresent: Boolean): Boolean =
    !lufsPresent || status == "Panicked" || status == "Stopped"

internal fun meterTickLevels(
    shownLeft: Double,
    shownRight: Double,
    targetLeft: Double,
    targetRight: Double,
    elapsedMs: Double,
    reset: Boolean,
): Pair<Double, Double> {
    if (reset) {
        return 0.0 to 0.0
    }
    return smoothLevel(shownLeft, targetLeft, elapsedMs, METER_SMOOTHING_RELEASE_MS, METER_SMOOTHING_ENABLED) to
        smoothLevel(shownRight, targetRight, elapsedMs, METER_SMOOTHING_RELEASE_MS, METER_SMOOTHING_ENABLED)
}

internal fun longTextMaxLines(wrapLongText: Boolean): Int = if (wrapLongText) Int.MAX_VALUE else 1

internal fun Modifier.longTextMarquee(wrapLongText: Boolean): Modifier =
    if (wrapLongText) this else basicMarquee()

@Composable
internal fun ControlNow(control: ControlState, send: (RemoteCommand) -> Unit, wrapLongText: Boolean) {
    val transport = control.transport
    val current = transport?.current
    val show = control.show
    val online = control.link == ControlLink.Online
    Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
        NowPanel {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                Text(
                    text = transport?.status?.takeIf { it.isNotEmpty() }?.uppercase() ?: stringResource(R.string.now_status_stop),
                    style = StageText.Title.copy(fontSize = 28.sp),
                    color = statusColor(transport?.status),
                    maxLines = 1,
                    modifier = Modifier.weight(1f, fill = false),
                )
                if (show?.locked == true) {
                    Text(
                        text = stringResource(R.string.badge_locked),
                        style = StageText.Chip,
                        color = StageColors.Fault,
                        modifier = Modifier
                            .background(StageColors.FaultSoft, RoundedCornerShape(4.dp))
                            .padding(horizontal = 10.dp, vertical = 8.dp),
                    )
                }
            }
            Text(
                text = current?.displayName ?: stringResource(R.string.title_none),
                style = StageText.Title,
                maxLines = longTextMaxLines(wrapLongText),
                modifier = Modifier.fillMaxWidth().longTextMarquee(wrapLongText),
            )
            Text(
                text = stringResource(
                    R.string.next_format,
                    transport?.next?.displayName ?: stringResource(R.string.next_none),
                ),
                style = StageText.Meta,
                maxLines = longTextMaxLines(wrapLongText),
                overflow = if (wrapLongText) TextOverflow.Clip else TextOverflow.Ellipsis,
            )
            SeekBar(control, current, online, send)
            LufsMeters(control)
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column {
                    Text(stringResource(R.string.label_show_clock), style = StageText.Label)
                    Text(formatClockMs(show?.clock?.elapsedMs), style = StageText.Value)
                }
                BpmField(
                    trackId = current?.trackId,
                    grid = current?.trackId?.let { bpmGridFor(it, transport, show?.trackDigest.orEmpty()) },
                    enabled = online,
                    send = send,
                    modifier = Modifier.width(132.dp),
                )
            }
        }
        TransportRow(online, send)
        EndActionRow(selected = show?.defaultEndAction, enabled = online && show != null, send = send)
    }
}

@Composable
private fun LufsMeters(control: ControlState) {
    var shownLeft by remember { mutableFloatStateOf(0f) }
    var shownRight by remember { mutableFloatStateOf(0f) }
    val targetLeft by rememberUpdatedState(peakFraction(control.lufsPeakLeft))
    val targetRight by rememberUpdatedState(peakFraction(control.lufsPeakRight))
    val reset by rememberUpdatedState(meterReset(control.transport?.status, control.lufs != null))
    LaunchedEffect(Unit) {
        var lastFrameMs = 0L
        while (true) {
            withFrameMillis { frameMs ->
                val elapsedMs = meterElapsedMs(lastFrameMs, frameMs)
                lastFrameMs = frameMs
                val levels = meterTickLevels(
                    shownLeft.toDouble(),
                    shownRight.toDouble(),
                    targetLeft.toDouble(),
                    targetRight.toDouble(),
                    elapsedMs,
                    reset,
                )
                shownLeft = levels.first.toFloat()
                shownRight = levels.second.toFloat()
            }
        }
    }
    val lufsText = lufsDisplay(control.lufs).first
    val valueText = if (control.lufs == null) lufsText else stringResource(R.string.level_db, lufsText)
    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(stringResource(R.string.label_lufs), style = StageText.Label)
            Text(text = valueText, style = StageText.Value, maxLines = 1)
        }
        PeakBar("L", shownLeft)
        PeakBar("R", shownRight)
    }
}

@Composable
private fun PeakBar(label: String, fraction: Float) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Text(text = label, style = StageText.Label, maxLines = 1, modifier = Modifier.width(16.dp))
        Box(
            modifier = Modifier
                .weight(1f)
                .height(8.dp)
                .background(StageColors.SurfaceHigh, RoundedCornerShape(2.dp)),
        ) {
            Box(
                modifier = Modifier
                    .fillMaxWidth(fraction)
                    .height(8.dp)
                    .background(if (fraction >= RATIO_MAX) StageColors.Fault else StageColors.Signal, RoundedCornerShape(2.dp)),
            )
        }
    }
}

private fun statusColor(status: String?) =
    when (status) {
        "Playing" -> StageColors.Ok
        "Paused" -> StageColors.Signal
        "Panicked" -> StageColors.Fault
        else -> StageColors.Foreground
    }

@Composable
private fun NowPanel(content: @Composable () -> Unit) {
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .background(StageColors.Surface, NowPanelShape)
            .border(1.dp, StageColors.Line, NowPanelShape)
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        content()
    }
}

@Composable
private fun SeekBar(control: ControlState, current: DeckContent?, online: Boolean, send: (RemoteCommand) -> Unit) {
    val totalEndMs = trackTotalEndMs(current)
    var dragRatio by remember(current?.trackId) { mutableStateOf<Float?>(null) }
    var pendingSeekMs by remember(current?.trackId) { mutableStateOf<Long?>(null) }
    var pendingToken by remember(current?.trackId) { mutableLongStateOf(0L) }
    LaunchedEffect(control.positionMs, pendingSeekMs, totalEndMs) {
        if (shouldClearPendingSeek(control.positionMs, pendingSeekMs, totalEndMs, 0L)) {
            pendingSeekMs = null
        }
    }
    LaunchedEffect(pendingToken) {
        if (pendingSeekMs != null) {
            delay(SEEK_PENDING_TIMEOUT_MS)
            pendingSeekMs = null
        }
    }
    val enabled = online && totalEndMs != null && current != null
    val ratio = seekBarRatio(current, control.positionMs, dragRatio, pendingSeekMs)
    val shownPositionMs =
        dragRatio?.let { seekPositionMs(current, it) }
            ?: heldSeekPositionMs(control.positionMs, pendingSeekMs, totalEndMs)
    val elapsedText = formatClockMs(shownPositionMs)
    val remaining = control.remainingMs
    val remainingText = remaining?.let { "-" + formatClockMs(it) } ?: formatClockMs(null)
    val low = remaining != null && remaining > 0 && remaining <= LOW_REMAINING_MS
    val seekDescription = stringResource(R.string.now_seek_description)
    val currentState by rememberUpdatedState(current)
    val isRtl = LocalLayoutDirection.current == LayoutDirection.Rtl
    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
        BoxWithConstraints(
            modifier = Modifier
                .fillMaxWidth()
                .heightIn(min = 48.dp)
                .alpha(if (enabled) 1f else DISABLED_ALPHA)
                .semantics {
                    contentDescription = seekDescription
                    stateDescription = elapsedText
                    progressBarRangeInfo = ProgressBarRangeInfo(ratio, RATIO_MIN..RATIO_MAX)
                }
                .then(
                    if (enabled) {
                        Modifier.pointerInput(current.trackId) {
                            awaitPointerEventScope {
                                while (true) {
                                    val down = awaitPointerEvent(PointerEventPass.Initial)
                                        .changes.firstOrNull { it.changedToDown() } ?: continue
                                    down.consume()
                                    val widthPx = size.width.toFloat()
                                    fun ratioAt(xPx: Float): Float = seekRatioAtPhysical(xPx, widthPx, isRtl)
                                    var ratioNow = ratioAt(down.position.x)
                                    dragRatio = ratioNow
                                    var released = false
                                    var cancelled = false
                                    while (!released && !cancelled) {
                                        val change = awaitPointerEvent(PointerEventPass.Initial).changes.firstOrNull()
                                        when {
                                            change == null -> cancelled = true
                                            change.changedToUp() -> {
                                                change.consume()
                                                released = true
                                            }
                                            !change.pressed -> cancelled = true
                                            else -> {
                                                ratioNow = ratioAt(change.position.x)
                                                dragRatio = ratioNow
                                            }
                                        }
                                    }
                                    dragRatio = null
                                    if (released) {
                                        val targetMs = seekPositionMs(currentState, ratioNow)
                                        if (targetMs != null) {
                                            pendingSeekMs = targetMs
                                            pendingToken++
                                            send(RemoteCommand.SeekTo(targetMs))
                                        }
                                    }
                                }
                            }
                        }
                    } else {
                        Modifier
                    },
                ),
        ) {
            Box(
                modifier = Modifier
                    .align(Alignment.Center)
                    .fillMaxWidth()
                    .height(SeekTrackHeight)
                    .background(StageColors.SurfaceHigh, SeekTrackShape),
            )
            Box(
                modifier = Modifier
                    .align(Alignment.CenterStart)
                    .fillMaxWidth(ratio)
                    .height(SeekTrackHeight)
                    .background(StageColors.Signal, SeekTrackShape),
            )
            val thumbTravel = (maxWidth - SeekThumbSize).coerceAtLeast(0.dp)
            Box(
                modifier = Modifier
                    .align(Alignment.CenterStart)
                    .offset(x = thumbTravel * ratio)
                    .size(SeekThumbSize)
                    .background(StageColors.Signal, CircleShape),
            )
        }
        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Text(elapsedText, style = StageText.Meta)
            Column(horizontalAlignment = Alignment.End) {
                Text(stringResource(R.string.label_remaining), style = StageText.Label)
                Text(
                    text = remainingText,
                    style = StageText.Meta,
                    color = if (low) StageColors.Signal else StageColors.Dim,
                )
            }
        }
    }
}

@Composable
private fun BpmField(
    trackId: String?,
    grid: BeatGridDto?,
    enabled: Boolean,
    send: (RemoteCommand) -> Unit,
    modifier: Modifier = Modifier,
) {
    var text by remember(trackId) { mutableStateOf(formatBpm(grid)) }
    var committed by remember(trackId) { mutableStateOf(formatBpm(grid)) }
    var focused by remember(trackId) { mutableStateOf(false) }
    var wasFocused by remember(trackId) { mutableStateOf(false) }
    val focusManager = LocalFocusManager.current
    LaunchedEffect(trackId, grid?.bpm, grid?.beatsPerBar, grid?.firstBeatMs, focused) {
        if (!focused) {
            val snapshot = formatBpm(grid)
            text = snapshot
            committed = snapshot
        }
    }
    fun commit() {
        val id = trackId ?: return
        if (text == committed) return
        val command = bpmCommand(id, text, grid)
        if (command == null) {
            text = formatBpm(grid)
            committed = text
        } else {
            committed = text
            send(command)
        }
    }
    OutlinedTextField(
        value = text,
        onValueChange = { text = it },
        enabled = enabled && trackId != null,
        singleLine = true,
        textStyle = StageText.Value,
        label = { Text(stringResource(R.string.label_bpm)) },
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal, imeAction = ImeAction.Done),
        keyboardActions = KeyboardActions(onDone = {
            commit()
            focusManager.clearFocus()
        }),
        modifier = modifier.onFocusChanged { state ->
            focused = state.isFocused
            if (state.isFocused) {
                wasFocused = true
            } else if (wasFocused) {
                wasFocused = false
                commit()
            }
        },
    )
}

private fun formatBpm(grid: BeatGridDto?): String {
    val bpm = grid ?: return ""
    val rounded = floor(bpm.bpm * 10.0 + 0.5) / 10.0
    return if (rounded == floor(rounded)) rounded.toLong().toString() else rounded.toString()
}

@Composable
private fun TransportRow(online: Boolean, send: (RemoteCommand) -> Unit) {
    Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        TransportButton("▶", stringResource(R.string.transport_play), online, Modifier.weight(1f)) { send(RemoteCommand.Play) }
        TransportButton("‖", stringResource(R.string.transport_pause), online, Modifier.weight(1f)) { send(RemoteCommand.Pause) }
        TransportButton("■", stringResource(R.string.transport_stop), online, Modifier.weight(1f)) { send(RemoteCommand.Stop) }
        TransportButton("→", stringResource(R.string.transport_next), online, Modifier.weight(1f)) { send(RemoteCommand.Next) }
        TransportButton("⟲", stringResource(R.string.transport_replay), online, Modifier.weight(1f)) { send(RemoteCommand.Replay) }
    }
}

@Composable
private fun TransportButton(glyph: String, label: String, enabled: Boolean, modifier: Modifier = Modifier, onClick: () -> Unit) {
    OutlinedButton(
        onClick = onClick,
        enabled = enabled,
        shape = NowButtonShape,
        contentPadding = PaddingValues(vertical = 6.dp, horizontal = 2.dp),
        colors = ButtonDefaults.outlinedButtonColors(
            contentColor = StageColors.Foreground,
            disabledContentColor = StageColors.Foreground.copy(alpha = DISABLED_ALPHA),
        ),
        modifier = modifier
            .heightIn(min = 56.dp)
            .semantics { contentDescription = label },
    ) {
        Column(horizontalAlignment = Alignment.CenterHorizontally) {
            Text(glyph, style = StageText.Value.copy(fontSize = 16.sp), color = LocalContentColor.current, maxLines = 1, modifier = Modifier.clearAndSetSemantics {})
            Text(label, style = StageText.Chip.copy(fontSize = 11.sp), color = LocalContentColor.current, maxLines = 1, modifier = Modifier.clearAndSetSemantics {})
        }
    }
}

@Composable
private fun EndActionRow(selected: String?, enabled: Boolean, send: (RemoteCommand) -> Unit) {
    val options = listOf(
        "Pause" to R.string.end_action_pause,
        "Stop" to R.string.end_action_stop,
        "Replay" to R.string.end_action_replay,
        "Advance" to R.string.end_action_advance,
    )
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Text(stringResource(R.string.label_default_end_action), style = StageText.Label)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            options.forEach { (value, labelRes) ->
                val isSelected = value == selected
                Box(
                    modifier = Modifier
                        .alpha(if (enabled) 1f else DISABLED_ALPHA)
                        .heightIn(min = 48.dp)
                        .background(if (isSelected) StageColors.SignalSoft else StageColors.SurfaceAlt, NowButtonShape)
                        .border(1.dp, if (isSelected) StageColors.Signal else StageColors.Outline, NowButtonShape)
                        .selectable(selected = isSelected, enabled = enabled, role = Role.RadioButton) {
                            if (!isSelected) send(RemoteCommand.SetDefaultEndAction(value))
                        }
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
