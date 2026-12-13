package aria.monitor.app.ui

import aria.monitor.core.ControlSession
import aria.monitor.core.ControlState
import aria.monitor.core.PreviewSettings
import aria.monitor.core.RemoteCommand
import aria.monitor.core.RemoteRole
import aria.monitor.core.SettingsStore
import aria.monitor.core.pctToGainDb
import androidx.lifecycle.ViewModel
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

private const val UI_STOP_TIMEOUT_MS = 5_000L

data class ControlUiState(val control: ControlState, val effectiveRole: RemoteRole?)

class ControlViewModel(
    private val session: ControlSession,
    private val store: SettingsStore,
    private val scope: CoroutineScope,
) : ViewModel() {
    private val savedRole = MutableStateFlow<RemoteRole?>(null)

    val state: StateFlow<ControlUiState> = combine(session.state, savedRole) { control, saved ->
        ControlUiState(control = control, effectiveRole = control.role ?: saved)
    }.stateIn(
        scope,
        SharingStarted.WhileSubscribed(UI_STOP_TIMEOUT_MS),
        ControlUiState(control = session.state.value, effectiveRole = session.state.value.role),
    )

    init {
        scope.launch {
            savedRole.value = store.loadPairingRole()
        }
        scope.launch {
            session.state.map { it.role }.filterNotNull().collect { savedRole.value = it }
        }
    }

    fun send(command: RemoteCommand): Boolean = session.send(command)

    fun savePreview(settings: PreviewSettings) {
        scope.launch {
            store.savePreviewSettings(settings)
            send(RemoteCommand.SetPreviewGain(pctToGainDb(settings.gainPct)))
            send(RemoteCommand.SetPreviewMuted(settings.muted))
        }
    }
}
