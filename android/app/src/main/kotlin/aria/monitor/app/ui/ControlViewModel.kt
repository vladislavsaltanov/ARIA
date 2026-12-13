package aria.monitor.app.ui

import aria.monitor.core.ControlLink
import aria.monitor.core.ControlSession
import aria.monitor.core.ControlState
import aria.monitor.core.PreviewSettings
import aria.monitor.core.RemoteCommand
import aria.monitor.core.RemoteRole
import aria.monitor.core.SettingsStore
import aria.monitor.core.pctToGainDb
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

private const val UI_STOP_TIMEOUT_MS = 5_000L

data class ControlUiState(
    val control: ControlState,
    val effectiveRole: RemoteRole?,
    val preview: PreviewSettings = PreviewSettings(),
    val wrapLongText: Boolean = false,
    val liveNotifications: Boolean = true,
)

class ControlViewModel(
    private val session: ControlSession,
    private val store: SettingsStore,
    private val scope: CoroutineScope,
) : ViewModel() {
    private val savedRole = MutableStateFlow<RemoteRole?>(null)
    private var loadedRole: RemoteRole? = null
    private var hasLoaded = false
    private var liveRoleSeen = false
    private val creationEpoch: Long = session.state.value.pairingEpoch
    private val savedPreview = MutableStateFlow(PreviewSettings())
    private var previewSaved = false
    private val savedWrapLongText = MutableStateFlow(false)
    private var wrapSaved = false
    private val savedLiveNotifications = MutableStateFlow(true)
    private var liveSaved = false

    val state: StateFlow<ControlUiState> =
        combine(session.state, savedRole, savedPreview, savedWrapLongText, savedLiveNotifications) { control, saved, preview, wrap, live ->
            ControlUiState(
                control = control,
                effectiveRole = control.role ?: saved,
                preview = preview,
                wrapLongText = wrap,
                liveNotifications = live,
            )
        }.stateIn(
            viewModelScope,
            SharingStarted.WhileSubscribed(UI_STOP_TIMEOUT_MS),
            ControlUiState(control = session.state.value, effectiveRole = session.state.value.role),
        )

    init {
        viewModelScope.launch {
            val loaded = store.loadPreviewSettings()
            if (!previewSaved) savedPreview.value = loaded
        }
        viewModelScope.launch {
            val loaded = store.loadWrapLongText()
            if (!wrapSaved) savedWrapLongText.value = loaded
        }
        viewModelScope.launch {
            val loaded = store.loadLiveNotifications()
            if (!liveSaved) savedLiveNotifications.value = loaded
        }
        viewModelScope.launch {
            val loaded = store.loadPairingRole()
            if (!liveRoleSeen && session.state.value.pairingEpoch == creationEpoch) {
                loadedRole = loaded
                hasLoaded = true
                val current = session.state.value
                if (current.role == null && current.link != ControlLink.Idle) {
                    savedRole.value = loaded
                }
            }
        }
        viewModelScope.launch {
            var previousLink: ControlLink? = null
            var lastSeenEpoch: Long? = null
            session.state.collect { control ->
                val epochChanged = lastSeenEpoch != null && control.pairingEpoch != lastSeenEpoch
                lastSeenEpoch = control.pairingEpoch
                val enteredIdle =
                    control.link == ControlLink.Idle && previousLink != null && previousLink != ControlLink.Idle
                previousLink = control.link
                val live = control.role
                when {
                    live != null -> {
                        liveRoleSeen = true
                        loadedRole = live
                        hasLoaded = true
                        savedRole.value = live
                    }

                    epochChanged || enteredIdle -> {
                        if (epochChanged) liveRoleSeen = false
                        loadedRole = null
                        hasLoaded = false
                        savedRole.value = null
                    }

                    hasLoaded -> savedRole.value = loadedRole
                }
            }
        }
    }

    fun send(command: RemoteCommand): Boolean = session.send(command)

    fun setWrapLongText(wrap: Boolean) {
        wrapSaved = true
        savedWrapLongText.value = wrap
        scope.launch { store.saveWrapLongText(wrap) }
    }

    fun setLiveNotifications(enabled: Boolean) {
        liveSaved = true
        savedLiveNotifications.value = enabled
        scope.launch { store.saveLiveNotifications(enabled) }
    }

    fun savePreview(settings: PreviewSettings) {
        previewSaved = true
        savedPreview.value = settings
        scope.launch {
            store.savePreviewSettings(settings)
            send(RemoteCommand.SetPreviewGain(pctToGainDb(settings.gainPct)))
            send(RemoteCommand.SetPreviewMuted(settings.muted))
        }
    }
}
