package aria.monitor.app

import aria.monitor.core.ControlSession
import android.annotation.SuppressLint
import android.content.Context
import androidx.datastore.preferences.preferencesDataStoreFile
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import okhttp3.OkHttpClient

internal object AppStores {
    private var settings: DataStoreSettings? = null

    private var control: ControlSession? = null

    @SuppressLint("StaticFieldLeak")
    private var sessions: ServiceSessionSource? = null
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    val lifecycle = MonitorLifecycle(scope)
    val processNetwork = OwnedBinding()
    val stopReports = StopReports()

    @Synchronized
    fun settings(context: Context): DataStoreSettings =
        settings ?: DataStoreSettings(
            monitorDataStore(CoroutineScope(SupervisorJob() + Dispatchers.IO)) {
                context.applicationContext.preferencesDataStoreFile("monitor")
            },
        ).also { settings = it }

    @Synchronized
    fun sessions(context: Context): ServiceSessionSource =
        sessions ?: ServiceSessionSource(context).also { sessions = it }

    @Synchronized
    fun control(context: Context): ControlSession =
        control ?: run {
            val client = OkHttpClient()
            val store = settings(context)
            ControlSession(
                scope,
                HttpAuthenticator(client, ActiveHost()),
                OkHttpControlTransport(client),
                store,
            ) { store.loadPreviewSettings() }.also { control = it }
        }
}
