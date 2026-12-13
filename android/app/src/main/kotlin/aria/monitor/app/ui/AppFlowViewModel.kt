package aria.monitor.app.ui

import aria.monitor.app.SessionSource
import aria.monitor.core.Pairing
import aria.monitor.core.RemoteRole
import aria.monitor.core.SettingsStore
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch

interface OnboardingStore {
    suspend fun isDone(): Boolean

    suspend fun markDone()
}

sealed interface Destination {
    data object Loading : Destination

    data object Onboarding : Destination

    data class Pairing(val canCancel: Boolean) : Destination

    data object Monitor : Destination
}

class AppFlowViewModel(
    private val settings: SettingsStore,
    private val onboarding: OnboardingStore,
    private val sessions: SessionSource,
    private val appScope: CoroutineScope,
    private val controlRole: StateFlow<RemoteRole?>,
    private val onPairingChanged: (Pairing?) -> Unit = {},
) : ViewModel() {
    private val current = MutableStateFlow<Destination>(Destination.Loading)
    val destination: StateFlow<Destination> = current.asStateFlow()
    private val notSaved = MutableStateFlow(false)
    val pairingNotSaved: StateFlow<Boolean> = notSaved.asStateFlow()
    private val stopped = MutableStateFlow(false)
    val monitorStopped: StateFlow<Boolean> = stopped.asStateFlow()
    private val wanted = MutableStateFlow(false)
    val monitoringWanted: StateFlow<Boolean> = wanted.asStateFlow()
    private val storedRole = MutableStateFlow<RemoteRole?>(null)

    @Volatile
    private var deliberate = false
    private var visible = true
    private var returningFromBackground = false
    private var armed = false
    private var rolePending = false
    private var armGeneration = 0
    private var deferredArm: Job? = null

    init {
        viewModelScope.launch {
            current.value = if (onboarding.isDone()) afterOnboarding() else Destination.Onboarding
        }
        viewModelScope.launch {
            var hadSession = false
            sessions.session.collect { session ->
                if (session != null) {
                    hadSession = true
                    armed = true
                    stopped.value = false
                    if (monitoringGated()) {
                        deliberate = true
                        stopped.value = false
                        stopServiceIfActive()
                    }
                } else if (hadSession) {
                    hadSession = false
                    armed = false
                    if (visible && !monitoringGated()) stopped.value = true
                }
            }
        }
        viewModelScope.launch {
            sessions.stops.drop(1).filterNotNull().collect { stop ->
                if (stop.deliberate) deliberate = true
                armed = false
                if (!monitoringGated()) stopped.value = true
            }
        }
        viewModelScope.launch {
            var previous: RemoteRole? = controlRole.value
            controlRole.collect { role ->
                val transitioningToListen = role == RemoteRole.Listen && previous != RemoteRole.Listen
                previous = role
                if (monitoringGated()) {
                    if (serviceActive()) {
                        deliberate = true
                        stopped.value = false
                        stopServiceIfActive()
                    }
                } else if (transitioningToListen && current.value == Destination.Monitor && !serviceActive()) {
                    deliberate = false
                    rearm()
                }
            }
        }
    }

    fun resume() {
        visible = true
        if (returningFromBackground) {
            returningFromBackground = false
            deliberate = false
        }
        if (!deliberate) rearm()
    }

    fun onActivityStopped(changingConfigurations: Boolean) {
        visible = false
        if (!changingConfigurations) returningFromBackground = true
    }

    fun reconnect() {
        deliberate = false
        rearm()
    }

    fun setMonitoringWanted(enabled: Boolean) {
        wanted.value = enabled
        if (enabled) {
            cancelDeferredArm()
            deliberate = false
            rearm()
        } else {
            cancelDeferredArm()
            armed = false
            deliberate = true
            stopped.value = false
            sessions.stop()
        }
    }

    private fun monitoringGated() = (controlRole.value ?: storedRole.value) == RemoteRole.Control && !wanted.value

    private fun serviceActive() = armed || sessions.session.value != null

    private fun stopServiceIfActive() {
        if (serviceActive()) sessions.stop()
        armed = false
    }

    private fun cancelDeferredArm() {
        rolePending = false
        armGeneration++
        deferredArm?.cancel()
        deferredArm = null
    }

    private fun rearm() {
        if (current.value == Destination.Monitor) arm(null)
    }

    fun finishOnboarding() {
        if (current.value != Destination.Onboarding) return
        viewModelScope.launch {
            onboarding.markDone()
            current.value = afterOnboarding()
        }
    }

    fun openPairing() {
        if (current.value == Destination.Monitor) current.value = Destination.Pairing(canCancel = true)
    }

    fun forgetHost() {
        if (current.value != Destination.Monitor) return
        cancelDeferredArm()
        storedRole.value = null
        armed = false
        wanted.value = false
        deliberate = true
        current.value = Destination.Pairing(canCancel = false)
        stopped.value = false
        sessions.session.value?.forgetHost()
        appScope.launch {
            settings.savePairing(null)
            onPairingChanged(null)
            sessions.stop()
        }
    }

    fun cancelPairing() {
        if ((current.value as? Destination.Pairing)?.canCancel == true) current.value = Destination.Monitor
    }

    fun paired(pairing: Pairing) {
        if (current.value !is Destination.Pairing) return
        current.value = Destination.Monitor
        deliberate = false
        cancelDeferredArm()
        storedRole.value = null
        rolePending = true
        val generation = armGeneration
        deferredArm = appScope.launch {
            settings.savePairing(pairing)
            onPairingChanged(pairing)
            notSaved.value = settings.loadPairing() != pairing
            controlRole.first { it != null }
            if (generation != armGeneration) return@launch
            rolePending = false
            arm(pairing)
        }
    }

    private suspend fun afterOnboarding(): Destination {
        val pairing = settings.loadPairing() ?: return Destination.Pairing(canCancel = false)
        storedRole.value = settings.loadPairingRole()
        onPairingChanged(pairing)
        arm(null)
        return Destination.Monitor
    }

    private fun arm(pairing: Pairing?) {
        if (rolePending) return
        if (monitoringGated()) {
            armed = false
            stopped.value = false
            stopServiceIfActive()
            return
        }
        armed = sessions.start(pairing)
        stopped.value = !armed
    }
}
