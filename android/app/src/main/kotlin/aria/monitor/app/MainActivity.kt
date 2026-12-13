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
import aria.monitor.app.ui.StageButton
import aria.monitor.app.ui.StageColors
import aria.monitor.app.ui.StoppedDialog
import aria.monitor.core.RemoteRole
import android.graphics.Color
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewmodel.initializer
import androidx.lifecycle.viewmodel.viewModelFactory

class MainActivity : ComponentActivity() {
    private val sessions by lazy { AppStores.sessions(applicationContext) }

    private val appFlow: AppFlowViewModel by viewModels {
        viewModelFactory {
            initializer {
                val stores = AppStores.settings(applicationContext)
                AppFlowViewModel(stores, stores, sessions, AppStores.scope) { pairing ->
                    AppStores.control(applicationContext).start(pairing)
                }
            }
        }
    }

    private val viewModel: MonitorViewModel by viewModels {
        viewModelFactory { initializer { MonitorViewModel(sessions, appFlow::openPairing, appFlow::forgetHost) } }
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
        setContent { MonitorTheme { AppRoot(appFlow, viewModel, controlViewModel) } }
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
private fun AppRoot(flow: AppFlowViewModel, monitor: MonitorViewModel, control: ControlViewModel) {
    val destination by flow.destination.collectAsStateWithLifecycle()
    val pairingNotSaved by flow.pairingNotSaved.collectAsStateWithLifecycle()
    val monitorStopped by flow.monitorStopped.collectAsStateWithLifecycle()
    val keepScreenOn by monitor.keepScreenOn.collectAsStateWithLifecycle()
    val controlUi by control.state.collectAsStateWithLifecycle()
    val context = LocalContext.current
    var controlTabSelected by rememberSaveable { mutableStateOf(false) }
    val showControlTab = controlUi.effectiveRole == RemoteRole.Control
    LaunchedEffect(pairingNotSaved) {
        if (pairingNotSaved) Toast.makeText(context, R.string.pairing_not_saved, Toast.LENGTH_LONG).show()
    }
    LaunchedEffect(showControlTab) {
        if (!showControlTab) controlTabSelected = false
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
            Column(modifier = Modifier.fillMaxSize().background(StageColors.Background)) {
                if (showControlTab) {
                    Row(
                        modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 12.dp),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        StageButton(
                            text = stringResource(R.string.tab_monitoring),
                            primary = !controlTabSelected,
                            onClick = { controlTabSelected = false },
                            modifier = Modifier.weight(1f),
                        )
                        StageButton(
                            text = stringResource(R.string.tab_control),
                            primary = controlTabSelected,
                            onClick = { controlTabSelected = true },
                            modifier = Modifier.weight(1f),
                        )
                    }
                }
                Box(modifier = Modifier.weight(1f)) {
                    if (showControlTab && controlTabSelected) {
                        ControlScreen(control)
                    } else {
                        MonitorScreen(monitor)
                        if (monitorStopped) StoppedDialog(onReconnect = flow::reconnect)
                    }
                }
            }
        }
    }
}
