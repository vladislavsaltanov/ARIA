package aria.monitor.app.ui

import aria.monitor.R
import aria.monitor.core.ControlLink
import aria.monitor.core.ControlSignalInput
import aria.monitor.core.ControlState
import aria.monitor.core.RemoteCommand
import aria.monitor.core.controlSignalLevel
import aria.monitor.core.formatClockMs
import android.widget.Toast
import androidx.compose.foundation.background
import androidx.compose.foundation.border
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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import kotlinx.coroutines.delay

private enum class ControlTab(val titleRes: Int) {
    Now(R.string.subtab_now),
    CurrentProject(R.string.subtab_current_project),
    Queue(R.string.subtab_queue),
    Projects(R.string.subtab_projects),
    Script(R.string.subtab_script),
    Sound(R.string.subtab_sound),
    Monitoring(R.string.tab_monitoring),
}

private val ControlButtonShape = RoundedCornerShape(6.dp)
private const val MAX_CONTENT_WIDTH_DP = 520
private const val SIGNAL_TICK_MS = 1_000L

@Composable
fun ControlScreen(
    viewModel: ControlViewModel,
    monitoringWanted: Boolean,
    onToggleMonitoring: (Boolean) -> Unit,
    onForgetHost: () -> Unit,
    onStopApp: () -> Unit,
    monitorSignalBars: Int,
    monitorContent: @Composable () -> Unit,
) {
    val ui by viewModel.state.collectAsStateWithLifecycle()
    val control = ui.control
    val haptic = LocalHapticFeedback.current
    val context = LocalContext.current
    val send: (RemoteCommand) -> Unit = remember(viewModel, haptic) {
        { command ->
            if (viewModel.send(command)) haptic.performHapticFeedback(HapticFeedbackType.TextHandleMove)
        }
    }
    var tab by rememberSaveable { mutableStateOf(ControlTab.Now) }
    var panicConfirm by remember { mutableStateOf(false) }
    var confirmForget by remember { mutableStateOf(false) }
    var confirmStopApp by remember { mutableStateOf(false) }
    var settingsOpen by remember { mutableStateOf(false) }
    var sectionsExpanded by rememberSaveable { mutableStateOf(true) }
    var seenRejected by rememberSaveable { mutableStateOf(-1L) }
    LaunchedEffect(control.rejectedSignal) {
        if (control.rejectedSignal != seenRejected) {
            if (seenRejected != -1L && control.rejectedSignal > 0) {
                Toast.makeText(context, R.string.command_rejected, Toast.LENGTH_SHORT).show()
                haptic.performHapticFeedback(HapticFeedbackType.LongPress)
            }
            seenRejected = control.rejectedSignal
        }
    }
    val online = control.link == ControlLink.Online
    val panicEnabled = online && control.transport?.status != "Panicked"
    var signalNowMs by remember { mutableLongStateOf(System.currentTimeMillis()) }
    LaunchedEffect(Unit) {
        while (true) {
            delay(SIGNAL_TICK_MS)
            signalNowMs = System.currentTimeMillis()
        }
    }
    Box(Modifier.fillMaxSize().background(StageColors.Background)) {
        Column(
            modifier = Modifier
                .align(Alignment.TopCenter)
                .widthIn(max = MAX_CONTENT_WIDTH_DP.dp)
                .fillMaxWidth()
                .fillMaxSize()
                .padding(horizontal = 16.dp, vertical = 12.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Text(
                    text = statusTitle(control.transport?.status, control.positionMs),
                    style = StageText.Title,
                    modifier = Modifier.weight(1f),
                )
                SignalBars(
                    headerSignalBars(
                        monitoringTab = tab == ControlTab.Monitoring,
                        monitoringWanted = monitoringWanted,
                        controlBars = controlSignalBars(control, signalNowMs),
                        monitorBars = monitorSignalBars,
                    ),
                )
                ConnectionChip(control.link)
            }
            FlowRow(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                TextButton(
                    onClick = { sectionsExpanded = !sectionsExpanded },
                    modifier = Modifier.heightIn(min = 48.dp),
                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 8.dp),
                ) {
                    Text(
                        text = "${if (sectionsExpanded) "▾" else "▸"} ${stringResource(R.string.control_sections)}",
                        style = StageText.Chip,
                        color = StageColors.Signal,
                        maxLines = 1,
                    )
                }
                TextButton(
                    onClick = { settingsOpen = true },
                    modifier = Modifier.heightIn(min = 48.dp),
                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 8.dp),
                ) {
                    Text(
                        "⚙ ${stringResource(R.string.control_settings)}",
                        style = StageText.Chip,
                        color = StageColors.Signal,
                        maxLines = 1,
                    )
                }
                TextButton(
                    onClick = { confirmForget = true },
                    modifier = Modifier.heightIn(min = 48.dp),
                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 8.dp),
                ) {
                    Text(stringResource(R.string.host_forget_short), style = StageText.Chip, color = StageColors.Fault)
                }
                TextButton(
                    onClick = { confirmStopApp = true },
                    modifier = Modifier.heightIn(min = 48.dp),
                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 8.dp),
                ) {
                    Text(stringResource(R.string.stop_app_short), style = StageText.Chip, color = StageColors.Fault)
                }
            }
            if (sectionsExpanded) {
                SubtabRow(tab) { tab = it }
            }
            Box(modifier = Modifier.weight(1f).fillMaxWidth()) {
                when (tab) {
                    ControlTab.Now -> Column(
                        modifier = Modifier.fillMaxSize().verticalScroll(rememberScrollState()),
                        verticalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        ControlNow(control, send, ui.wrapLongText)
                    }

                    ControlTab.CurrentProject -> Column(
                        modifier = Modifier.fillMaxSize().verticalScroll(rememberScrollState()),
                        verticalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        ControlCurrentProject(control, send, ui.wrapLongText)
                    }

                    ControlTab.Queue -> Column(
                        modifier = Modifier.fillMaxSize().verticalScroll(rememberScrollState()),
                        verticalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        ControlQueue(control, send, ui.wrapLongText)
                    }

                    ControlTab.Projects -> Column(
                        modifier = Modifier.fillMaxSize().verticalScroll(rememberScrollState()),
                        verticalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        ControlProjects(control, send, ui.wrapLongText) { tab = ControlTab.CurrentProject }
                    }
                    ControlTab.Script -> ControlScript(control, send)
                    ControlTab.Sound -> Column(
                        modifier = Modifier.fillMaxSize().verticalScroll(rememberScrollState()),
                        verticalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        ControlSound(control, ui.preview, send, viewModel::savePreview)
                    }
                    ControlTab.Monitoring -> {
                        if (monitoringWanted) {
                            Column(
                                modifier = Modifier.fillMaxSize(),
                                verticalArrangement = Arrangement.spacedBy(12.dp),
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Text(
                                        text = stringResource(R.string.monitoring_enabled),
                                        style = StageText.Label,
                                        modifier = Modifier.weight(1f),
                                    )
                                    TextButton(
                                        onClick = { onToggleMonitoring(false) },
                                        modifier = Modifier.heightIn(min = 48.dp),
                                        contentPadding = PaddingValues(horizontal = 8.dp, vertical = 8.dp),
                                    ) {
                                        Text(
                                            stringResource(R.string.monitoring_disable),
                                            style = StageText.Chip,
                                            color = StageColors.Fault,
                                        )
                                    }
                                }
                                Box(modifier = Modifier.weight(1f).fillMaxWidth()) {
                                    monitorContent()
                                }
                            }
                        } else {
                            Column(
                                modifier = Modifier.fillMaxWidth(),
                                verticalArrangement = Arrangement.spacedBy(16.dp),
                            ) {
                                Text(
                                    text = stringResource(R.string.monitoring_off_body),
                                    style = StageText.Value,
                                )
                                StageButton(
                                    text = stringResource(R.string.monitoring_enable),
                                    primary = true,
                                    onClick = { onToggleMonitoring(true) },
                                )
                            }
                        }
                    }
                }
            }
            Button(
                onClick = { panicConfirm = true },
                enabled = panicEnabled,
                shape = ControlButtonShape,
                colors = ButtonDefaults.buttonColors(
                    containerColor = StageColors.Fault,
                    contentColor = StageColors.Background,
                    disabledContainerColor = StageColors.SurfaceHigh,
                    disabledContentColor = StageColors.Dim,
                ),
                modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp),
            ) {
                Text(
                    stringResource(R.string.panic_button),
                    style = StageText.Chip,
                    color = LocalContentColor.current,
                )
            }
        }
    }
    if (panicConfirm) {
        AlertDialog(
            onDismissRequest = { panicConfirm = false },
            title = { Text(stringResource(R.string.panic_confirm_title)) },
            text = { Text(stringResource(R.string.panic_confirm_body)) },
            confirmButton = {
                TextButton(
                    onClick = {
                        panicConfirm = false
                        send(RemoteCommand.Panic)
                    },
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.panic_confirm), style = StageText.Chip, color = StageColors.Fault)
                }
            },
            dismissButton = {
                TextButton(onClick = { panicConfirm = false }, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(stringResource(R.string.panic_cancel), style = StageText.Chip, color = StageColors.Signal)
                }
            },
        )
    }
    if (confirmForget) {
        AlertDialog(
            onDismissRequest = { confirmForget = false },
            title = { Text(stringResource(R.string.host_forget_title)) },
            text = { Text(stringResource(R.string.host_forget_body)) },
            confirmButton = {
                TextButton(
                    onClick = {
                        confirmForget = false
                        onForgetHost()
                    },
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(
                        stringResource(R.string.host_forget_confirm),
                        style = StageText.Chip,
                        color = StageColors.Fault,
                    )
                }
            },
            dismissButton = {
                TextButton(onClick = { confirmForget = false }, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(stringResource(R.string.dialog_dismiss), style = StageText.Chip, color = StageColors.Signal)
                }
            },
        )
    }
    if (settingsOpen) {
        val wrapLabel = stringResource(R.string.wrap_long_text)
        val liveLabel = stringResource(R.string.live_notifications_title)
        AlertDialog(
            onDismissRequest = { settingsOpen = false },
            title = { Text(stringResource(R.string.control_settings)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        Text(text = wrapLabel, style = StageText.Value, modifier = Modifier.weight(1f))
                        Switch(
                            checked = ui.wrapLongText,
                            onCheckedChange = { viewModel.setWrapLongText(it) },
                            modifier = Modifier.semantics { contentDescription = wrapLabel },
                        )
                    }
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        Text(text = liveLabel, style = StageText.Value, modifier = Modifier.weight(1f))
                        Switch(
                            checked = ui.liveNotifications,
                            onCheckedChange = { viewModel.setLiveNotifications(it) },
                            modifier = Modifier.semantics { contentDescription = liveLabel },
                        )
                    }
                    Text(stringResource(R.string.live_notifications_hint), style = StageText.Hint)
                    TextButton(
                        onClick = {
                            settingsOpen = false
                            confirmStopApp = true
                        },
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.settings_stop_app), style = StageText.Chip, color = StageColors.Fault)
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = { settingsOpen = false }, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(stringResource(R.string.dialog_dismiss), style = StageText.Chip, color = StageColors.Signal)
                }
            },
        )
    }
    if (confirmStopApp) {
        AlertDialog(
            onDismissRequest = { confirmStopApp = false },
            title = { Text(stringResource(R.string.stop_app_title)) },
            text = { Text(stringResource(R.string.stop_app_body)) },
            confirmButton = {
                TextButton(
                    onClick = {
                        confirmStopApp = false
                        onStopApp()
                    },
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.stop_app_confirm), style = StageText.Chip, color = StageColors.Fault)
                }
            },
            dismissButton = {
                TextButton(onClick = { confirmStopApp = false }, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(stringResource(R.string.dialog_dismiss), style = StageText.Chip, color = StageColors.Signal)
                }
            },
        )
    }
}

internal fun headerSignalBars(
    monitoringTab: Boolean,
    monitoringWanted: Boolean,
    controlBars: Int,
    monitorBars: Int,
): Int =
    if (monitoringTab && monitoringWanted) monitorBars else controlBars

internal fun controlSignalBars(state: ControlState, nowMs: Long): Int {
    val status = state.transport?.status
    return controlSignalLevel(
        ControlSignalInput(
            link = state.link,
            streamActive = status == "Playing" || status == "Paused",
            msSinceLastFrame = state.lastFrameAtMs?.let { (nowMs - it).coerceAtLeast(0L) },
            avgGapMs = state.positionGapAvgMs,
            maxGapMs = state.positionGapMaxMs,
            msSincePositionFrame = state.lastPositionAtMs?.let { (nowMs - it).coerceAtLeast(0L) },
        ),
    )
}

internal fun statusTitle(status: String?, positionMs: Long?): String {
    val label = when (status) {
        "Playing" -> "Играет"
        "Paused" -> "Пауза"
        "Stopped" -> "Стоп"
        "Panicked" -> "PANIC"
        else -> return "Управление"
    }
    val timed = status == "Playing" || status == "Paused"
    return if (timed && positionMs != null) "$label · ${formatClockMs(positionMs)}" else label
}

@Composable
private fun ConnectionChip(link: ControlLink) {
    val (textRes, color) = when (link) {
        ControlLink.Online -> R.string.control_online to StageColors.Ok
        ControlLink.Connecting -> R.string.control_connecting to StageColors.Signal
        ControlLink.Offline -> R.string.control_offline to StageColors.Fault
        ControlLink.ListenOnly -> R.string.control_listen_only to StageColors.Dim
        ControlLink.Denied -> R.string.control_denied to StageColors.Fault
        ControlLink.Idle -> R.string.control_offline to StageColors.Dim
    }
    Text(
        text = stringResource(textRes),
        style = StageText.Chip,
        color = color,
        modifier = Modifier
            .background(StageColors.SurfaceHigh, RoundedCornerShape(4.dp))
            .padding(horizontal = 10.dp, vertical = 8.dp),
    )
}

@Composable
private fun SubtabRow(selected: ControlTab, onSelect: (ControlTab) -> Unit) {
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        ControlTab.entries.forEach { tab ->
            val isSelected = tab == selected
            Box(
                modifier = Modifier
                    .heightIn(min = 48.dp)
                    .background(if (isSelected) StageColors.SignalSoft else StageColors.SurfaceAlt, ControlButtonShape)
                    .border(1.dp, if (isSelected) StageColors.Signal else StageColors.Line, ControlButtonShape)
                    .selectable(selected = isSelected, role = Role.Tab) { onSelect(tab) }
                    .padding(horizontal = 14.dp, vertical = 12.dp),
                contentAlignment = Alignment.Center,
            ) {
                Text(
                    text = stringResource(tab.titleRes),
                    style = StageText.Chip,
                    color = if (isSelected) StageColors.Signal else StageColors.Foreground,
                    maxLines = 1,
                    modifier = Modifier.clearAndSetSemantics {},
                )
            }
        }
    }
}
