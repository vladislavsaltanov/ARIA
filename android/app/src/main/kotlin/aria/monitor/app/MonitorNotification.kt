package aria.monitor.app

import aria.monitor.R
import aria.monitor.app.ui.LinkStatus
import aria.monitor.app.ui.StageColors
import aria.monitor.app.ui.qualityLabelRes
import aria.monitor.app.ui.textRes
import aria.monitor.app.ui.toUi
import aria.monitor.core.SAMPLE_RATE
import aria.monitor.core.ServerMessage
import aria.monitor.core.SessionState
import aria.monitor.core.VoiceTimeline
import aria.monitor.core.frameAt
import aria.monitor.core.formatClockMs
import aria.monitor.core.monitorSignalLevel
import androidx.compose.ui.graphics.toArgb
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.graphics.drawable.Icon
import android.os.Build
import android.os.Bundle
import androidx.annotation.RequiresApi
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.conflate
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.transform
import kotlin.math.min

internal const val MONITOR_CHANNEL = "monitor_v2"
internal const val MONITOR_CHANNEL_IMPORTANCE = NotificationManager.IMPORTANCE_DEFAULT
internal const val MONITOR_NOTIFICATION_ID = 1
internal const val STOPPED_NOTIFICATION_ID = 2
internal const val EXTRA_REQUEST_PROMOTED_ONGOING = "android.requestPromotedOngoing"
internal const val SHORT_CRITICAL_MAX_LENGTH = 7

internal data class MonitorLiveInfo(
    val trackTitle: String?,
    val elapsedMs: Long?,
    val progressTotalMs: Int,
    val progressMs: Int,
)

internal data class MonitorTick(
    val status: LinkStatus,
    val live: MonitorLiveInfo,
    val signalBars: Int = 0,
)

private val NO_LIVE = MonitorLiveInfo(trackTitle = null, elapsedMs = null, progressTotalMs = 1, progressMs = 0)

internal fun fallbackLiveInfo(): MonitorLiveInfo = NO_LIVE

internal fun monitorTick(state: SessionState, hostNowUs: Double?): MonitorTick =
    MonitorTick(
        status = state.toUi().status,
        live = state.timeline?.let { timeline -> hostNowUs?.let { monitorLiveInfo(timeline, it) } } ?: NO_LIVE,
        signalBars = monitorSignalLevel(state.link, state.uncertaintyUs),
    )

private fun monitorLiveInfo(timeline: ServerMessage.Timeline, hostNowUs: Double): MonitorLiveInfo {
    val voice = mainVoice(timeline) ?: return NO_LIVE
    val positionFrames = frameAt(voice, hostNowUs, timeline.rate)
    if (!positionFrames.isFinite() || positionFrames < 0.0) return NO_LIVE
    val totalMs = voice.endFrame?.takeIf { it > 0 }?.let { framesToMs(it.toDouble()) }
    val elapsedMs = framesToMs(positionFrames).let { position -> totalMs?.let { minOf(position, it) } ?: position }
    return MonitorLiveInfo(
        trackTitle = timeline.deck.title?.takeIf { it.isNotEmpty() },
        elapsedMs = elapsedMs,
        progressTotalMs = totalMs?.let { minOf(it, Int.MAX_VALUE.toLong()).toInt() } ?: 1,
        progressMs = if (totalMs != null) minOf(elapsedMs, Int.MAX_VALUE.toLong()).toInt() else 0,
    )
}

private fun mainVoice(timeline: ServerMessage.Timeline): VoiceTimeline? =
    timeline.grid?.let { grid -> timeline.voices.firstOrNull { it.id == grid.voice } }
        ?: timeline.voices.firstOrNull { it.playing }
        ?: timeline.voices.firstOrNull()

private fun framesToMs(frames: Double): Long = (frames * 1000.0 / SAMPLE_RATE).toLong()

internal fun Flow<SessionState>.notificationUpdates(
    minIntervalMs: Long,
    hostNowUs: () -> Double?,
): Flow<MonitorTick> =
    combine(this, ticker(minIntervalMs)) { state, _ -> monitorTick(state, hostNowUs()) }
        .distinctUntilChanged()
        .conflate()
        .transform {
            emit(it)
            delay(minIntervalMs)
        }

private fun ticker(minIntervalMs: Long): Flow<Unit> =
    flow {
        while (true) {
            emit(Unit)
            delay(minIntervalMs)
        }
    }

internal fun Context.createMonitorChannel() {
    getSystemService(NotificationManager::class.java)?.createNotificationChannel(
        NotificationChannel(MONITOR_CHANNEL, getString(R.string.notification_channel), MONITOR_CHANNEL_IMPORTANCE)
            .apply { lockscreenVisibility = liveNotificationVisibility() },
    )
}

internal fun liveNotificationVisibility(): Int = Notification.VISIBILITY_PUBLIC

internal data class PromotedStyleSpec(
    val segmentColorArgb: Int,
    val pointColorArgb: Int,
    val trackerIconRes: Int,
    val visibility: Int,
)

internal fun promotedStyleSpec(): PromotedStyleSpec =
    PromotedStyleSpec(
        segmentColorArgb = StageColors.Signal.toArgb(),
        pointColorArgb = 0xFFFFFFFF.toInt(),
        trackerIconRes = R.drawable.ic_progress_tracker,
        visibility = Notification.VISIBILITY_PUBLIC,
    )

internal fun livePresentationAllowed(sdkInt: Int, canPostPromoted: Boolean, liveEnabled: Boolean): Boolean =
    liveEnabled && sdkInt >= Build.VERSION_CODES.BAKLAVA && canPostPromoted

internal fun Context.promotedNotificationsAllowed(liveEnabled: Boolean): Boolean {
    val canPost = Build.VERSION.SDK_INT >= Build.VERSION_CODES.BAKLAVA &&
        getSystemService(NotificationManager::class.java)?.canPostPromotedNotifications() == true
    return livePresentationAllowed(
        sdkInt = Build.VERSION.SDK_INT,
        canPostPromoted = canPost,
        liveEnabled = liveEnabled,
    )
}

@RequiresApi(Build.VERSION_CODES.BAKLAVA)
internal fun Notification.Builder.promoteLive(
    progressTotalMs: Int,
    progressMs: Int,
    progressPointMs: Int?,
    trackerIcon: Icon,
    shortCriticalText: String?,
) {
    val spec = promotedStyleSpec()
    val style = Notification.ProgressStyle()
        .addProgressSegment(
            Notification.ProgressStyle.Segment(progressTotalMs.coerceAtLeast(1)).setColor(spec.segmentColorArgb),
        )
        .setProgress(progressMs.coerceAtLeast(0))
        .setStyledByProgress(false)
        .setProgressTrackerIcon(trackerIcon)
    progressPointMs?.let { position ->
        style.addProgressPoint(Notification.ProgressStyle.Point(position).setColor(spec.pointColorArgb))
    }
    setStyle(style)
    shortCriticalText?.takeIf { it.length <= SHORT_CRITICAL_MAX_LENGTH }?.let { setShortCriticalText(it) }
    addExtras(Bundle().apply { putBoolean(EXTRA_REQUEST_PROMOTED_ONGOING, true) })
}

internal fun Context.monitorNotification(tick: MonitorTick, stop: Intent, liveEnabled: Boolean): Notification {
    val promoted = promotedNotificationsAllowed(liveEnabled)
    val live = tick.live
    val elapsedText = live.elapsedMs?.let(::formatClockMs)
    val text = if (promoted && live.trackTitle != null && elapsedText != null) {
        "${live.trackTitle} · $elapsedText"
    } else {
        statusText(tick.status)
    }
    val builder = Notification.Builder(this, MONITOR_CHANNEL)
        .setSmallIcon(android.R.drawable.ic_media_play)
        .setContentTitle(getString(R.string.app_name))
        .setContentText(text)
        .setSubText(subText(tick))
        .setContentIntent(openApp())
        .setOngoing(true)
        .setOnlyAlertOnce(true)
        .setShowWhen(false)
        .setVisibility(liveNotificationVisibility())
        .setCategory(Notification.CATEGORY_SERVICE)
        .addAction(stopAction(stop))
    if (promoted && Build.VERSION.SDK_INT >= Build.VERSION_CODES.BAKLAVA) {
        builder.promoteLive(
            live.progressTotalMs,
            live.progressMs,
            null,
            Icon.createWithResource(this, promotedStyleSpec().trackerIconRes),
            elapsedText,
        )
    }
    return builder.build()
}

private fun Context.subText(tick: MonitorTick): String {
    val status = statusText(tick.status)
    if (tick.signalBars <= 0) return status
    val quality = getString(R.string.quality_description, getString(qualityLabelRes(tick.signalBars)))
    return "$status · $quality"
}

private fun Context.statusText(status: LinkStatus): String =
    if (status is LinkStatus.Locked) getString(status.textRes, status.uncertaintyMs) else getString(status.textRes)

private fun Context.stopAction(stop: Intent): Notification.Action =
    Notification.Action.Builder(
        Icon.createWithResource(this, android.R.drawable.ic_media_pause),
        getString(R.string.notification_stop),
        PendingIntent.getService(this, 0, stop, PendingIntent.FLAG_IMMUTABLE),
    ).build()

internal fun Context.stoppedNotification(): Notification =
    Notification.Builder(this, MONITOR_CHANNEL)
        .setSmallIcon(android.R.drawable.ic_media_pause)
        .setContentTitle(getString(R.string.app_name))
        .setContentText(getString(R.string.notification_stopped))
        .setContentIntent(openApp())
        .setAutoCancel(true)
        .build()

internal fun Context.openApp(): PendingIntent =
    PendingIntent.getActivity(
        this,
        0,
        Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
        PendingIntent.FLAG_IMMUTABLE,
    )
