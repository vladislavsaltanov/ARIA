package aria.monitor.app

import aria.monitor.R
import aria.monitor.app.ui.AppFlowViewModel
import aria.monitor.app.ui.ControlScreen
import aria.monitor.app.ui.ControlViewModel
import aria.monitor.app.ui.Destination
import aria.monitor.app.ui.KeepScreenOn
import aria.monitor.app.ui.MonitorScreen
import aria.monitor.app.ui.MonitorTheme
import aria.monitor.app.ui.MonitorViewModel
import aria.monitor.app.ui.OnboardingScreen
import aria.monitor.app.ui.PairingScreen
import aria.monitor.app.ui.StageColors
import aria.monitor.app.ui.StoppedDialog
import aria.monitor.core.RemoteRole
import android.app.NotificationManager
import android.graphics.Color
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.launch
import androidx.lifecycle.viewmodel.initializer
import androidx.lifecycle.viewmodel.viewModelFactory

class MainActivity : ComponentActivity() {
    private val sessions by lazy { AppStores.sessions(applicationContext) }

    private val appFlow: AppFlowViewModel by viewModels {
        viewModelFactory {
            initializer {
                val stores = AppStores.settings(applicationContext)
                AppFlowViewModel(stores, stores, sessions, AppStores.scope, AppStores.controlRole(applicationContext)) { pairing ->
                    AppStores.control(applicationContext).start(pairing)
                }
            }
        }
    }

    private val viewModel: MonitorViewModel by viewModels {
        viewModelFactory {
            initializer {
                MonitorViewModel(sessions, appFlow::openPairing, appFlow::forgetHost, onStopApp = { stopEverything() })
            }
        }
    }

    private val controlViewModel: ControlViewModel by viewModels {
        viewModelFactory {
            initializer {
                ControlViewModel(
                    AppStores.control(applicationContext),
                    AppStores.settings(applicationContext),
                    AppStores.scope,
                )
            }
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.dark(Color.TRANSPARENT),
            navigationBarStyle = SystemBarStyle.dark(Color.TRANSPARENT),
        )
        setContent { MonitorTheme { AppRoot(appFlow, viewModel, controlViewModel, onStopApp = { stopEverything() }) } }
    }

    private fun stopEverything() {
        lifecycleScope.launch {
            AppStores.control(applicationContext).stop().join()
            if (AppStores.monitorForeground.active.value || sessions.session.value != null) {
                applicationContext.startService(MonitorService.stopIntent(applicationContext))
            }
            getSystemService(NotificationManager::class.java)?.cancel(CONTROL_NOTIFICATION_ID)
            finishAffinity()
        }
    }

    override fun onStart() {
        super.onStart()
        sessions.bind()
        appFlow.resume()
    }

    override fun onStop() {
        appFlow.onActivityStopped(isChangingConfigurations)
        sessions.unbind()
        super.onStop()
    }
}

@Composable
private fun AppRoot(
    flow: AppFlowViewModel,
    monitor: MonitorViewModel,
    control: ControlViewModel,
    onStopApp: () -> Unit,
) {
    val destination by flow.destination.collectAsStateWithLifecycle()
    val pairingNotSaved by flow.pairingNotSaved.collectAsStateWithLifecycle()
    val monitorStopped by flow.monitorStopped.collectAsStateWithLifecycle()
    val monitoringWanted by flow.monitoringWanted.collectAsStateWithLifecycle()
    val keepScreenOn by monitor.keepScreenOn.collectAsStateWithLifecycle()
    val controlUi by control.state.collectAsStateWithLifecycle()
    val monitorUi by monitor.ui.collectAsStateWithLifecycle()
    val context = LocalContext.current
    val showControl = controlUi.effectiveRole == RemoteRole.Control
    LaunchedEffect(pairingNotSaved) {
        if (pairingNotSaved) Toast.makeText(context, R.string.pairing_not_saved, Toast.LENGTH_LONG).show()
    }
    when (val current = destination) {
        Destination.Loading -> Box(Modifier.fillMaxSize().background(StageColors.Background))
        Destination.Onboarding -> OnboardingScreen(onFinish = flow::finishOnboarding)
        is Destination.Pairing -> PairingScreen(
            canCancel = current.canCancel,
            onPaired = flow::paired,
            onBack = flow::cancelPairing,
        )
        Destination.Monitor -> {
            KeepScreenOn(keepScreenOn)
            Box(Modifier.fillMaxSize().background(StageColors.Background).safeDrawingPadding()) {
                if (showControl) {
                    ControlScreen(
                        control,
                        monitoringWanted = monitoringWanted,
                        onToggleMonitoring = flow::setMonitoringWanted,
                        onForgetHost = flow::forgetHost,
                        onStopApp = onStopApp,
                        monitorSignalBars = monitorUi.signalBars,
                        monitorContent = {
                            MonitorScreen(monitor)
                            if (monitoringWanted && monitorStopped) StoppedDialog(onReconnect = flow::reconnect)
                        },
                    )
                } else {
                    MonitorScreen(monitor)
                    if (monitorStopped) StoppedDialog(onReconnect = flow::reconnect)
                }
            }
        }
    }
}
