package aria.monitor.app.ui

import aria.monitor.R
import aria.monitor.core.ControlLink
import aria.monitor.core.ControlState
import aria.monitor.core.GlobalNormalize
import aria.monitor.core.NormalizeSettings
import aria.monitor.core.PreviewSettings
import aria.monitor.core.RemoteCommand
import aria.monitor.core.formatDb
import aria.monitor.core.gainDbToPct
import aria.monitor.core.pctToGainDb
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.unit.dp
import kotlin.math.abs
import kotlin.math.floor
import kotlin.math.min

private const val GAIN_PCT_MIN = 0f
private const val GAIN_PCT_MAX = 125f
private const val GAIN_PCT_MIN_DB = 0.0
private const val GAIN_PCT_MAX_DB = 125.0
private const val GAIN_PCT_DEFAULT = 100.0
private const val GAIN_PCT_STEPS = 124
private const val GAIN_PCT_CATCH_UP_TOLERANCE = 0.5
private const val LUFS_FLOOR_DB = -60.0
private const val LUFS_SPAN_DB = 60.0
private const val LUFS_HOT_DB = -18.0
private const val NO_LUFS_VALUE = "—"
private const val RATIO_MIN = 0f
private const val RATIO_MAX = 1f
private const val NORMALIZE_TARGET_MIN = -36.0
private const val NORMALIZE_TARGET_MAX = -6.0
private const val NORMALIZE_TARGET_DEFAULT = -16.0
private const val NORMALIZE_TARGET_STEPS = 59
private const val NORMALIZE_TARGET_MIN_F = -36f
private const val NORMALIZE_TARGET_MAX_F = -6f

private val SoundPanelShape = RoundedCornerShape(8.dp)
private val SoundButtonShape = RoundedCornerShape(6.dp)

internal fun lufsDisplay(value: Double?): Pair<String, Float> {
    val raw = value ?: return NO_LUFS_VALUE to RATIO_MIN
    val clamped = min(raw, 0.0)
    val fraction = ((clamped - LUFS_FLOOR_DB) / LUFS_SPAN_DB).toFloat().coerceIn(RATIO_MIN, RATIO_MAX)
    return formatDb(clamped) to fraction
}

internal fun masterGainCommands(muted: Boolean, pct: Double, unmuteSent: Boolean = false): List<RemoteCommand> {
    val gain = RemoteCommand.SetMasterGain(pctToGainDb(pct))
    return if (muted && !unmuteSent) listOf(RemoteCommand.SetMuted(false), gain) else listOf(gain)
}

private fun pctsClose(a: Double, b: Double): Boolean = abs(a - b) <= GAIN_PCT_CATCH_UP_TOLERANCE

internal fun gainStepToSend(stepPct: Double, lastSentPct: Double?): Double? =
    if (lastSentPct != null && pctsClose(stepPct, lastSentPct)) null else stepPct

internal fun retainedDisplayPct(externalPct: Double, retainedPct: Double?): Double {
    val held = retainedPct ?: return externalPct
    return if (pctsClose(externalPct, held)) externalPct else held
}

internal fun shouldClearRetained(externalPct: Double, retainedPct: Double?, retainedOriginPct: Double?): Boolean {
    val held = retainedPct ?: return false
    if (pctsClose(externalPct, held)) return true
    val origin = retainedOriginPct ?: return false
    return !pctsClose(externalPct, origin)
}

internal enum class NormalizeEnabledChoice {
    Global,
    On,
    Off,
}

internal data class EffectiveNormalize(val enabled: Boolean, val targetLufs: Double)

internal fun effectiveNormalize(settings: NormalizeSettings?, global: GlobalNormalize?): EffectiveNormalize =
    EffectiveNormalize(
        enabled = settings?.enabled ?: global?.enabled ?: false,
        targetLufs = settings?.targetLufs ?: global?.targetLufs ?: NORMALIZE_TARGET_DEFAULT,
    )

internal fun normalizeEnabledChoice(enabled: Boolean?): NormalizeEnabledChoice =
    when (enabled) {
        true -> NormalizeEnabledChoice.On
        false -> NormalizeEnabledChoice.Off
        null -> NormalizeEnabledChoice.Global
    }

internal fun normalizeEnabledValue(choice: NormalizeEnabledChoice): Boolean? =
    when (choice) {
        NormalizeEnabledChoice.On -> true
        NormalizeEnabledChoice.Off -> false
        NormalizeEnabledChoice.Global -> null
    }

internal fun clampNormalizeTarget(value: Double): Double {
    val clamped = value.coerceIn(NORMALIZE_TARGET_MIN, NORMALIZE_TARGET_MAX)
    return floor(clamped * 2.0 + 0.5) / 2.0
}

internal fun normalizeSettingsCommand(
    projectId: String,
    enabled: Boolean?,
    targetLufs: Double?,
): RemoteCommand.SetNormalizeSettings =
    RemoteCommand.SetNormalizeSettings(
        projectId = projectId,
        enabled = enabled,
        targetLufs = targetLufs?.takeIf { it.isFinite() }?.let(::clampNormalizeTarget),
    )

@Composable
internal fun ControlSound(
    control: ControlState,
    preview: PreviewSettings,
    send: (RemoteCommand) -> Unit,
    savePreview: (PreviewSettings) -> Unit,
) {
    val mixer = control.mixer
    val online = control.link == ControlLink.Online
    val masterEnabled = online && mixer != null
    val (lufsText, lufsFraction) = lufsDisplay(control.lufs)
    val lufsHot = control.lufs?.let { min(it, 0.0) > LUFS_HOT_DB } == true
    val lufsValueText = if (control.lufs == null) lufsText else stringResource(R.string.level_db, lufsText)
    Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
        SoundPanel {
            GainRow(
                labelRes = R.string.label_master,
                valuePct = mixer?.let { gainDbToPct(it.masterGainDb) } ?: GAIN_PCT_DEFAULT,
                muted = mixer?.muted ?: false,
                enabled = masterEnabled,
                descriptionRes = R.string.master_description,
                onStep = { pct, firstStep ->
                    masterGainCommands(
                        muted = mixer?.muted ?: false,
                        pct = pct,
                        unmuteSent = !firstStep,
                    ).forEach { send(it) }
                },
                onMuteToggle = { mixer?.let { send(RemoteCommand.SetMuted(!it.muted)) } },
            )
            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(stringResource(R.string.label_lufs), style = StageText.Label)
                    Text(
                        text = lufsValueText,
                        style = StageText.Value,
                        color = if (lufsHot) StageColors.Fault else StageColors.Foreground,
                        maxLines = 1,
                    )
                }
                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(12.dp)
                        .background(StageColors.SurfaceHigh, RoundedCornerShape(2.dp)),
                ) {
                    Box(
                        modifier = Modifier
                            .fillMaxWidth(lufsFraction)
                            .height(12.dp)
                            .background(if (lufsHot) StageColors.Fault else StageColors.Signal, RoundedCornerShape(2.dp)),
                    )
                }
            }
        }
        SoundPanel {
            GainRow(
                labelRes = R.string.label_preview,
                valuePct = preview.gainPct,
                muted = preview.muted,
                enabled = true,
                descriptionRes = R.string.preview_description,
                onStep = { pct, firstStep -> savePreview(PreviewSettings(muted = preview.muted, gainPct = pct)) },
                onMuteToggle = { savePreview(PreviewSettings(muted = !preview.muted, gainPct = preview.gainPct)) },
            )
        }
        NormalizePanel(control = control, send = send)
    }
}

@Composable
private fun NormalizePanel(control: ControlState, send: (RemoteCommand) -> Unit) {
    val online = control.link == ControlLink.Online
    val project = activeProject(control.show)
    val settings = project?.settings
    val effective = effectiveNormalize(settings, control.mixer?.global)
    var dragTarget by remember(project?.id) { mutableStateOf<Float?>(null) }
    var retainedTarget by remember(project?.id) { mutableStateOf<Double?>(null) }
    var retainedOriginTarget by remember(project?.id) { mutableStateOf<Double?>(null) }
    LaunchedEffect(project?.id, settings?.targetLufs) {
        val own = settings?.targetLufs
        if (own == null || shouldClearRetained(own, retainedTarget, retainedOriginTarget)) {
            retainedTarget = null
            retainedOriginTarget = null
        }
    }
    SoundPanel {
        if (project == null) {
            Text(stringResource(R.string.normalize_title), style = StageText.Label)
            Text(
                text = stringResource(R.string.normalize_no_project),
                style = StageText.Meta,
                color = StageColors.Dim,
            )
        } else {
            val controlsEnabled = online
            val choice = normalizeEnabledChoice(settings?.enabled)
            val ownTarget = settings?.targetLufs != null
            val effectiveTarget = clampNormalizeTarget(effective.targetLufs)
            val sliderTarget = dragTarget?.toDouble()?.let(::clampNormalizeTarget)
                ?: clampNormalizeTarget(retainedDisplayPct(effectiveTarget, retainedTarget))
            val targetValueText = "${formatDb(sliderTarget)} LUFS"
            val effectiveText = stringResource(
                R.string.normalize_effective_format,
                stringResource(if (effective.enabled) R.string.normalize_choice_on else R.string.normalize_choice_off),
                formatDb(sliderTarget),
            )
            val targetDescription = stringResource(R.string.normalize_target_description)
            val sliderStateText = formatDb(sliderTarget)
            val ownTargetLabel = stringResource(R.string.normalize_own_target)
            Text(
                text = stringResource(R.string.normalize_title_format, project.name),
                style = StageText.Label,
                maxLines = 1,
            )
            Text(text = effectiveText, style = StageText.Value, maxLines = 1)
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                val options = listOf(
                    NormalizeEnabledChoice.Global to R.string.normalize_choice_global,
                    NormalizeEnabledChoice.On to R.string.normalize_choice_on,
                    NormalizeEnabledChoice.Off to R.string.normalize_choice_off,
                )
                options.forEach { (option, labelRes) ->
                    val isSelected = option == choice
                    Box(
                        modifier = Modifier
                            .heightIn(min = 48.dp)
                            .background(if (isSelected) StageColors.SignalSoft else StageColors.Surface, SoundButtonShape)
                            .border(1.dp, if (isSelected) StageColors.Signal else StageColors.Line, SoundButtonShape)
                            .selectable(selected = isSelected, enabled = controlsEnabled, role = Role.RadioButton) {
                                send(
                                    normalizeSettingsCommand(
                                        projectId = project.id,
                                        enabled = normalizeEnabledValue(option),
                                        targetLufs = settings?.targetLufs,
                                    ),
                                )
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
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Text(
                    text = stringResource(R.string.normalize_own_target),
                    style = StageText.Value,
                    modifier = Modifier.weight(1f),
                )
                Switch(
                    checked = ownTarget,
                    onCheckedChange = { checked ->
                        val target = if (checked) effectiveTarget else null
                        send(
                            normalizeSettingsCommand(
                                projectId = project.id,
                                enabled = settings?.enabled,
                                targetLufs = target,
                            ),
                        )
                    },
                    enabled = controlsEnabled,
                    modifier = Modifier.semantics {
                        contentDescription = ownTargetLabel
                    },
                )
            }
            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(stringResource(R.string.label_lufs), style = StageText.Label)
                    Text(text = targetValueText, style = StageText.Value, maxLines = 1)
                }
                Slider(
                    value = sliderTarget.toFloat(),
                    onValueChange = { dragTarget = it },
                    onValueChangeFinished = {
                        val finished = dragTarget
                        dragTarget = null
                        if (finished != null) {
                            retainedTarget = clampNormalizeTarget(finished.toDouble())
                            retainedOriginTarget = effectiveTarget
                            send(
                                normalizeSettingsCommand(
                                    projectId = project.id,
                                    enabled = settings?.enabled,
                                    targetLufs = finished.toDouble(),
                                ),
                            )
                        }
                    },
                    enabled = controlsEnabled && ownTarget,
                    valueRange = NORMALIZE_TARGET_MIN_F..NORMALIZE_TARGET_MAX_F,
                    steps = NORMALIZE_TARGET_STEPS,
                    colors = SliderDefaults.colors(
                        thumbColor = StageColors.Signal,
                        activeTrackColor = StageColors.Signal,
                        inactiveTrackColor = StageColors.SurfaceHigh,
                    ),
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 48.dp)
                        .semantics {
                            contentDescription = targetDescription
                            stateDescription = sliderStateText
                        },
                )
            }
            Button(
                onClick = { send(RemoteCommand.NormalizeProject(project.id)) },
                enabled = controlsEnabled && effective.enabled,
                shape = SoundButtonShape,
                colors = ButtonDefaults.buttonColors(
                    containerColor = StageColors.SignalSoft,
                    contentColor = StageColors.Signal,
                    disabledContainerColor = StageColors.SurfaceHigh,
                    disabledContentColor = StageColors.Dim,
                ),
                modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp),
            ) {
                Text(stringResource(R.string.normalize_project_button), style = StageText.Chip, maxLines = 1)
            }
        }
    }
}

@Composable
private fun SoundPanel(content: @Composable () -> Unit) {
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .background(StageColors.Surface, SoundPanelShape)
            .border(1.dp, StageColors.Line, SoundPanelShape)
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        content()
    }
}

@Composable
private fun GainRow(
    labelRes: Int,
    valuePct: Double,
    muted: Boolean,
    enabled: Boolean,
    descriptionRes: Int,
    onStep: (Double, Boolean) -> Unit,
    onMuteToggle: () -> Unit,
) {
    var dragPct by remember { mutableStateOf<Float?>(null) }
    var sentPct by remember { mutableStateOf<Double?>(null) }
    var retainedPct by remember { mutableStateOf<Double?>(null) }
    var retainedOriginPct by remember { mutableStateOf<Double?>(null) }
    LaunchedEffect(valuePct) {
        if (shouldClearRetained(valuePct, retainedPct, retainedOriginPct)) {
            retainedPct = null
            retainedOriginPct = null
        }
    }
    val settled = valuePct.coerceIn(GAIN_PCT_MIN_DB, GAIN_PCT_MAX_DB)
    val sliderValue = (dragPct?.toDouble() ?: retainedDisplayPct(settled, retainedPct)).toFloat()
    val shownPct = floor(sliderValue.toDouble() + 0.5).toInt()
    val pctText = stringResource(R.string.sound_gain_percent, shownPct)
    val description = stringResource(descriptionRes)
    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(stringResource(labelRes), style = StageText.Label)
            Text(
                text = pctText,
                style = StageText.Value,
                color = if (muted) StageColors.Dim else StageColors.Foreground,
                maxLines = 1,
            )
        }
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Slider(
                value = sliderValue,
                onValueChange = { raw ->
                    val clampedRaw = raw.coerceIn(GAIN_PCT_MIN, GAIN_PCT_MAX)
                    dragPct = clampedRaw
                    val step = floor(clampedRaw.toDouble() + 0.5).coerceIn(GAIN_PCT_MIN_DB, GAIN_PCT_MAX_DB)
                    val toSend = gainStepToSend(step, sentPct)
                    if (toSend != null) {
                        val firstStep = sentPct == null
                        sentPct = toSend
                        onStep(toSend, firstStep)
                    }
                },
                onValueChangeFinished = {
                    dragPct = null
                    val sent = sentPct
                    if (sent != null) {
                        retainedPct = sent
                        retainedOriginPct = settled
                    }
                    sentPct = null
                },
                enabled = enabled,
                valueRange = GAIN_PCT_MIN..GAIN_PCT_MAX,
                steps = GAIN_PCT_STEPS,
                colors = SliderDefaults.colors(
                    thumbColor = StageColors.Signal,
                    activeTrackColor = StageColors.Signal,
                    inactiveTrackColor = StageColors.SurfaceHigh,
                ),
                modifier = Modifier
                    .weight(1f)
                    .heightIn(min = 48.dp)
                    .semantics {
                        contentDescription = description
                        stateDescription = pctText
                    },
            )
            MuteButton(muted = muted, enabled = enabled, onClick = onMuteToggle)
        }
    }
}

@Composable
private fun MuteButton(muted: Boolean, enabled: Boolean, onClick: () -> Unit) {
    val stateText = stringResource(if (muted) R.string.sound_state_muted else R.string.sound_state_unmuted)
    Button(
        onClick = onClick,
        enabled = enabled,
        shape = SoundButtonShape,
        colors = ButtonDefaults.buttonColors(
            containerColor = if (muted) StageColors.SignalSoft else StageColors.SurfaceAlt,
            contentColor = if (muted) StageColors.Signal else StageColors.Foreground,
            disabledContainerColor = StageColors.SurfaceHigh,
            disabledContentColor = StageColors.Dim,
        ),
        modifier = Modifier
            .heightIn(min = 48.dp)
            .widthIn(min = 72.dp)
            .semantics { stateDescription = stateText },
    ) {
        Text(stringResource(R.string.mute_button), style = StageText.Chip, maxLines = 1)
    }
}
