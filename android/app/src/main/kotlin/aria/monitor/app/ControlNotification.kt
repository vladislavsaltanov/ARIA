package aria.monitor.app

import aria.monitor.R
import aria.monitor.app.ui.controlSignalBars
import aria.monitor.app.ui.lufsDisplay
import aria.monitor.app.ui.qualityLabelRes
import aria.monitor.app.ui.statusTitle
import aria.monitor.app.ui.trackTotalEndMs
import aria.monitor.core.ControlLink
import aria.monitor.core.ControlSession
import aria.monitor.core.ControlState
import aria.monitor.core.RemoteRole
import aria.monitor.core.formatClockMs
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.graphics.drawable.Icon
import android.os.Build
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.conflate
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.transform
import kotlinx.coroutines.launch

internal const val CONTROL_CHANNEL = "control_v2"
internal const val CONTROL_CHANNEL_IMPORTANCE = NotificationManager.IMPORTANCE_DEFAULT
internal const val CONTROL_NOTIFICATION_ID = 3
internal const val CONTROL_NOTIFICATION_INTERVAL_MS = 1000L

internal const val CONTROL_ACTION_TOGGLE = "aria.monitor.action.CONTROL_TOGGLE"
internal const val CONTROL_ACTION_NEXT = "aria.monitor.action.CONTROL_NEXT"

internal data class ControlLiveContent(
    val title: String,
    val currentTitle: String?,
    val nextTitle: String?,
    val progressTotalMs: Int,
    val progressMs: Int,
    val progressPointMs: Int?,
    val shortCriticalText: String?,
    val playing: Boolean,
    val lufsText: String?,
    val signalLevel: Int,
)

internal fun controlLiveContent(state: ControlState, nowMs: Long = System.currentTimeMillis()): ControlLiveContent {
    val transport = state.transport
    val totalMs = trackTotalEndMs(transport?.current)
    val positionMs = state.positionMs
    val cueInMs = transport?.current?.cueInMs
    return ControlLiveContent(
        title = statusTitle(transport?.status, positionMs),
        currentTitle = transport?.current?.displayName,
        nextTitle = transport?.next?.displayName,
        progressTotalMs = totalMs?.let { value -> minOf(value, Int.MAX_VALUE.toLong()) }?.toInt() ?: 1,
        progressMs = if (totalMs != null && positionMs != null) positionMs.coerceIn(0, totalMs).toInt() else 0,
        progressPointMs = cueInMs?.takeIf { cueIn -> cueIn > 0 && totalMs != null && cueIn < totalMs }?.toInt(),
        shortCriticalText = positionMs?.let(::formatClockMs)?.takeIf { it.length <= SHORT_CRITICAL_MAX_LENGTH },
        playing = transport?.status == "Playing",
        lufsText = state.lufs?.let { lufsDisplay(it).first },
        signalLevel = controlSignalBars(state, nowMs),
    )
}

internal fun Context.createControlChannel() {
    getSystemService(NotificationManager::class.java)?.createNotificationChannel(
        NotificationChannel(CONTROL_CHANNEL, getString(R.string.notification_channel_control), CONTROL_CHANNEL_IMPORTANCE)
            .apply { lockscreenVisibility = liveNotificationVisibility() },
    )
}

internal fun Context.controlNotification(content: ControlLiveContent, liveEnabled: Boolean): Notification {
    val promoted = promotedNotificationsAllowed(liveEnabled)
    val text = buildString {
        append(content.currentTitle ?: getString(R.string.title_none))
        content.nextTitle?.let { append(" · ").append(getString(R.string.next_format, it)) }
    }
    val toggleAction = Notification.Action.Builder(
        Icon.createWithResource(this, if (content.playing) android.R.drawable.ic_media_pause else android.R.drawable.ic_media_play),
        getString(if (content.playing) R.string.notification_pause else R.string.notification_play),
        PendingIntent.getBroadcast(this, 1, controlActionIntent(CONTROL_ACTION_TOGGLE), PendingIntent.FLAG_IMMUTABLE),
    ).build()
    val nextAction = Notification.Action.Builder(
        Icon.createWithResource(this, android.R.drawable.ic_media_next),
        getString(R.string.notification_next),
        PendingIntent.getBroadcast(this, 2, controlActionIntent(CONTROL_ACTION_NEXT), PendingIntent.FLAG_IMMUTABLE),
    ).build()
    val builder = Notification.Builder(this, CONTROL_CHANNEL)
        .setSmallIcon(android.R.drawable.ic_media_play)
        .setContentTitle(content.title)
        .setContentText(text)
        .setSubText(subText(content))
        .setContentIntent(openApp())
        .setOngoing(true)
        .setOnlyAlertOnce(true)
        .setShowWhen(false)
        .setVisibility(liveNotificationVisibility())
        .setCategory(Notification.CATEGORY_SERVICE)
        .addAction(toggleAction)
        .addAction(nextAction)
    if (promoted && Build.VERSION.SDK_INT >= Build.VERSION_CODES.BAKLAVA) {
        builder.promoteLive(
            content.progressTotalMs,
            content.progressMs,
            content.progressPointMs,
            Icon.createWithResource(this, promotedStyleSpec().trackerIconRes),
            content.shortCriticalText,
        )
    }
    return builder.build()
}

internal data class ControlActionIntentSpec(
    val targetClass: String,
    val action: String,
)

internal fun controlActionIntentSpec(action: String): ControlActionIntentSpec =
    ControlActionIntentSpec(targetClass = ControlActionReceiver::class.java.name, action = action)

private fun Context.subText(content: ControlLiveContent): String {
    val lufsPart = content.lufsText?.let { lufsText ->
        getString(R.string.notification_lufs_format, getString(R.string.level_db, lufsText))
    } ?: getString(R.string.notification_lufs_none)
    val quality = getString(R.string.quality_description, getString(qualityLabelRes(content.signalLevel)))
    return "$lufsPart · $quality"
}

private fun Context.controlActionIntent(action: String): Intent {
    val spec = controlActionIntentSpec(action)
    return Intent().setComponent(ComponentName(packageName, spec.targetClass)).setAction(spec.action)
}

internal fun controlNotificationActive(
    link: ControlLink,
    role: RemoteRole?,
    monitorActive: Boolean,
    liveEnabled: Boolean,
): Boolean =
    liveEnabled && link != ControlLink.Idle && role == RemoteRole.Control && !monitorActive

internal fun startControlNotifications(context: Context, session: ControlSession) {
    val appContext = context.applicationContext
    appContext.createControlChannel()
    AppStores.scope.launch {
        combine(session.state, AppStores.monitorForeground.active, AppStores.liveNotifications(appContext)) { state, monitorActive, liveEnabled ->
            Triple(
                controlLiveContent(state, System.currentTimeMillis()),
                controlNotificationActive(state.link, state.role, monitorActive, liveEnabled),
                liveEnabled,
            )
        }
            .distinctUntilChanged()
            .conflate()
            .transform { update ->
                emit(update)
                delay(CONTROL_NOTIFICATION_INTERVAL_MS)
            }
            .collect { (content, active, liveEnabled) ->
                val manager = appContext.getSystemService(NotificationManager::class.java) ?: return@collect
                if (!active || !appContext.notificationsGranted()) {
                    manager.cancel(CONTROL_NOTIFICATION_ID)
                } else {
                    manager.notify(CONTROL_NOTIFICATION_ID, appContext.controlNotification(content, liveEnabled))
                }
            }
    }
}
