package aria.monitor.app

import aria.monitor.app.ui.LinkStatus
import aria.monitor.core.Pairing
import aria.monitor.core.Session
import android.app.NotificationManager
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.os.Binder
import android.os.Build
import android.os.IBinder
import android.util.Log
import kotlinx.coroutines.MainScope
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch

private const val TAG = "AriaMonitor"
private const val TYPED_FOREGROUND_SDK = 29
private const val NOTIFICATION_MIN_INTERVAL_MS = 1000L
private const val EXTRA_HOST = "aria.monitor.extra.HOST"
private const val EXTRA_PORT = "aria.monitor.extra.PORT"
private const val EXTRA_IDENTIFIER = "aria.monitor.extra.IDENTIFIER"
private const val EXTRA_PASSWORD = "aria.monitor.extra.PASSWORD"
private const val NO_PORT = -1

class MonitorService : Service() {
    private lateinit var instance: MonitorInstance
    private val ui = MainScope()
    private val access = Access()
    private var foreground = false

    private val connectivityManager: ConnectivityManager?
        get() = getSystemService(ConnectivityManager::class.java)

    private val networkCallback = object : ConnectivityManager.NetworkCallback() {
        override fun onAvailable(network: Network) {
            instance.session.value?.networkRestored()
        }
    }

    inner class Access : Binder() {
        val session: StateFlow<Session?> get() = instance.session

        internal val sessionStarts: Int get() = instance.runtime.value?.sessionStarts ?: 0
    }

    override fun onCreate() {
        super.onCreate()
        instance = MonitorInstance(
            AppStores.lifecycle,
            { MonitorRuntime.create(this) },
            { SystemHolds(this, AppStores.processNetwork) },
        )
        instance.open()
        connectivityManager?.registerNetworkCallback(
            NetworkRequest.Builder().addTransportType(NetworkCapabilities.TRANSPORT_WIFI).build(),
            networkCallback,
        )
        createMonitorChannel()
        ui.launch {
            val session = instance.session.filterNotNull().first()
            combine(
                session.state.notificationUpdates(NOTIFICATION_MIN_INTERVAL_MS) { session.hostNowUs() },
                AppStores.liveNotifications(this@MonitorService),
            ) { tick, liveEnabled -> tick to liveEnabled }.collect { (tick, liveEnabled) ->
                if (foreground && notificationsGranted()) {
                    getSystemService(NotificationManager::class.java)
                        ?.notify(MONITOR_NOTIFICATION_ID, monitorNotification(tick, stopIntent(this@MonitorService), liveEnabled))
                }
            }
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            AppStores.stopReports.report(deliberate = true)
            instance.session.value?.stop()
            stopNow(startId)
            return START_NOT_STICKY
        }
        if (!enterForeground()) {
            AppStores.stopReports.report(deliberate = false)
            postStoppedNotice()
            stopNow(startId)
            return START_NOT_STICKY
        }
        getSystemService(NotificationManager::class.java)?.cancel(STOPPED_NOTIFICATION_ID)
        instance.start(intent?.pairing())
        return START_STICKY
    }

    override fun onBind(intent: Intent): IBinder = access

    override fun onDestroy() {
        connectivityManager?.unregisterNetworkCallback(networkCallback)
        ui.cancel()
        leaveForeground()
        instance.close()
        super.onDestroy()
    }

    private fun enterForeground(): Boolean {
        if (foreground) return true
        val session = instance.session.value
        val tick = session?.state?.value?.let { monitorTick(it, session.hostNowUs()) }
            ?: MonitorTick(LinkStatus.Offline, fallbackLiveInfo())
        val notification = monitorNotification(tick, stopIntent(this), AppStores.liveNotifications(this).value)
        try {
            if (Build.VERSION.SDK_INT >= TYPED_FOREGROUND_SDK) {
                startForeground(MONITOR_NOTIFICATION_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK)
            } else {
                startForeground(MONITOR_NOTIFICATION_ID, notification)
            }
        } catch (refused: IllegalStateException) {
            Log.w(TAG, "monitor foreground refused", refused)
            return false
        } catch (denied: SecurityException) {
            Log.w(TAG, "monitor foreground denied", denied)
            return false
        }
        foreground = true
        AppStores.monitorForeground.setForeground(true)
        return true
    }

    private fun postStoppedNotice() {
        if (!notificationsGranted()) return
        try {
            getSystemService(NotificationManager::class.java)?.notify(STOPPED_NOTIFICATION_ID, stoppedNotification())
        } catch (denied: SecurityException) {
            Log.w(TAG, "monitor stopped notice denied", denied)
        }
    }

    private fun stopNow(startId: Int) {
        leaveForeground()
        stopSelf(startId)
    }

    private fun leaveForeground() {
        foreground = false
        AppStores.monitorForeground.setForeground(false)
        stopForeground(STOP_FOREGROUND_REMOVE)
    }

    companion object {
        internal const val ACTION_STOP = "aria.monitor.action.STOP"

        fun start(context: Context, pairing: Pairing?): Boolean =
            try {
                context.startForegroundService(Intent(context, MonitorService::class.java).withPairing(pairing))
                true
            } catch (refused: IllegalStateException) {
                Log.w(TAG, "monitor service start refused", refused)
                false
            } catch (denied: SecurityException) {
                Log.w(TAG, "monitor service start denied", denied)
                false
            }

        internal fun stopIntent(context: Context): Intent =
            Intent(context, MonitorService::class.java).setAction(ACTION_STOP)

        internal fun Intent.withPairing(pairing: Pairing?): Intent =
            if (pairing == null) {
                this
            } else {
                putExtra(EXTRA_HOST, pairing.host)
                    .putExtra(EXTRA_PORT, pairing.port)
                    .putExtra(EXTRA_IDENTIFIER, pairing.identifier)
                    .putExtra(EXTRA_PASSWORD, pairing.password)
            }

        internal fun Intent.pairing(): Pairing? {
            val host = getStringExtra(EXTRA_HOST) ?: return null
            val port = getIntExtra(EXTRA_PORT, NO_PORT).takeIf { it != NO_PORT } ?: return null
            val identifier = getStringExtra(EXTRA_IDENTIFIER) ?: return null
            val password = getStringExtra(EXTRA_PASSWORD) ?: return null
            return Pairing(host, port, identifier, password)
        }
    }
}
