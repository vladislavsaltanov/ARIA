package aria.monitor.core

import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlin.coroutines.ContinuationInterceptor
import kotlin.random.Random

private const val POSITION_GAP_WINDOW = 20

private const val CLIENT_SUFFIX_LENGTH = 6
private const val CLIENT_ALPHABET = "abcdefghijklmnopqrstuvwxyz0123456789"

enum class ControlLink { Idle, Connecting, Online, Offline, ListenOnly, Denied }

data class ControlState(
    val link: ControlLink,
    val role: RemoteRole?,
    val show: ShowState?,
    val transport: TransportState?,
    val queue: List<QueueItem>,
    val mixer: MixerState?,
    val positionMs: Long?,
    val remainingMs: Long?,
    val lufs: Double?,
    val lufsPeakLeft: Float? = null,
    val lufsPeakRight: Float? = null,
    val rejectedSignal: Long = 0,
    val pairingEpoch: Long = 0,
    val lastFrameAtMs: Long? = null,
    val lastPositionAtMs: Long? = null,
    val positionGapAvgMs: Double? = null,
    val positionGapMaxMs: Long? = null,
)

class ControlSession(
    scope: CoroutineScope,
    private val authenticator: Authenticator,
    private val transport: ControlTransport,
    private val store: SettingsStore,
    private val clockMs: () -> Long = { System.currentTimeMillis() },
    private val previewSettings: suspend () -> PreviewSettings,
) {
    private val control = CoroutineScope(scope.coroutineContext + SupervisorJob(scope.coroutineContext[Job]) + controlSerial(scope))
    private val mutableState = MutableStateFlow(
        ControlState(
            link = ControlLink.Idle,
            role = null,
            show = null,
            transport = null,
            queue = emptyList(),
            mixer = null,
            positionMs = null,
            remainingMs = null,
            lufs = null,
        ),
    )
    val state: StateFlow<ControlState> = mutableState.asStateFlow()

    private val clientId: String =
        "pult-" + List(CLIENT_SUFFIX_LENGTH) { CLIENT_ALPHABET[Random.nextInt(CLIENT_ALPHABET.length)] }.joinToString("")

    private val sendLock = Any()
    private var lastSeq = 0L
    private val pending = mutableSetOf<Long>()

    private var run: CoroutineScope? = null
    private var pairing: Pairing? = null
    private var startedPairing: Pairing? = null
    private var pairingEpoch = 0L
    private var socket: MonitorSocket? = null
    private var socketId = 0L

    @Volatile
    private var connected = false

    private var authJob: Job? = null
    private var reconnectDelayMs = LinkPolicy.RECONNECT_MIN_MS
    private var previewPushed = false

    private var lastFrameAtMs: Long? = null
    private var lastPositionAtMs: Long? = null
    private val positionGaps = ArrayDeque<Long>()

    fun start(pairing: Pairing?) {
        onControl {
            halt()
            val previousPairing = startedPairing
            startedPairing = pairing
            if (previousPairing != null && previousPairing != pairing) {
                pairingEpoch++
            }
            if (pairing == null) {
                mutableState.update { it.copy(link = ControlLink.Idle, role = null, pairingEpoch = pairingEpoch) }
                return@onControl
            }
            val runScope = CoroutineScope(control.coroutineContext + SupervisorJob(control.coroutineContext[Job]))
            run = runScope
            runScope.launch { begin(pairing) }
        }
    }

    fun stop(): Job = control.launch {
        halt()
        mutableState.update { it.copy(link = ControlLink.Idle) }
    }

    fun send(command: RemoteCommand): Boolean {
        if (!connected) return false
        synchronized(sendLock) {
            val target = socket ?: return false
            if (!connected) return false
            val seq = lastSeq + 1
            val text = try {
                ControlCodec.encode(clientId, seq, command)
            } catch (_: IllegalArgumentException) {
                return false
            }
            if (!target.send(text)) return false
            lastSeq = seq
            pending += seq
            return true
        }
    }

    private fun onControl(action: suspend () -> Unit) {
        control.launch { action() }
    }

    private suspend fun CoroutineScope.begin(target: Pairing) {
        pairing = target
        reconnectDelayMs = LinkPolicy.RECONNECT_MIN_MS
        previewPushed = false
        mutableState.update { it.copy(link = ControlLink.Connecting, role = null, pairingEpoch = pairingEpoch) }
        authenticate(afterBackoff = false, ::connect)
    }

    private fun halt() {
        run?.cancel()
        run = null
        authJob?.cancel()
        authJob = null
        dropSocket()
    }

    private fun authenticate(afterBackoff: Boolean, onToken: (Pairing, String) -> Unit) {
        authJob?.cancel()
        authJob = run?.launch {
            if (afterBackoff) backoff()
            while (!attemptFinished(onToken)) backoff()
        }
    }

    private suspend fun attemptFinished(onToken: (Pairing, String) -> Unit): Boolean {
        val target = pairing ?: return true
        return when (val outcome = signIn(target, authenticator)) {
            is SignInOutcome.Ok -> {
                store.savePairingRole(outcome.role)
                if (outcome.role == RemoteRole.Control) {
                    mutableState.update { it.copy(role = outcome.role) }
                    onToken(target, outcome.token)
                } else {
                    dropSocket()
                    mutableState.update { it.copy(link = ControlLink.ListenOnly, role = outcome.role) }
                }
                true
            }
            SignInOutcome.Retry -> {
                mutableState.update { it.copy(link = ControlLink.Offline) }
                false
            }
            SignInOutcome.DeniedLogin -> {
                mutableState.update { it.copy(link = ControlLink.Denied) }
                true
            }
            SignInOutcome.NeedLogin -> {
                mutableState.update { it.copy(link = ControlLink.Idle) }
                true
            }
        }
    }

    private suspend fun backoff() {
        val waitMs = reconnectDelayMs
        reconnectDelayMs = LinkPolicy.nextDelay(waitMs)
        delay(waitMs)
    }

    private fun connect(target: Pairing, token: String) {
        dropSocket()
        previewPushed = false
        mutableState.update { it.copy(link = ControlLink.Connecting) }
        socket = transport.open(target, token, Link(socketId))
    }

    private fun opened() {
        synchronized(sendLock) { connected = true }
        reconnectDelayMs = LinkPolicy.RECONNECT_MIN_MS
        previewPushed = false
        lastFrameAtMs = null
        lastPositionAtMs = null
        positionGaps.clear()
        mutableState.update {
            it.copy(
                link = ControlLink.Online,
                lastFrameAtMs = null,
                lastPositionAtMs = null,
                positionGapAvgMs = null,
                positionGapMaxMs = null,
            )
        }
    }

    private fun connectionLost(unauthorized: Boolean) {
        dropSocket()
        if (unauthorized) reconnectDelayMs = LinkPolicy.RECONNECT_MIN_MS
        mutableState.update { it.copy(link = ControlLink.Offline) }
        authenticate(afterBackoff = true, ::connect)
    }

    private fun dropSocket() {
        socketId++
        val oldSocket: MonitorSocket?
        synchronized(sendLock) {
            oldSocket = socket
            socket = null
            connected = false
            pending.clear()
        }
        oldSocket?.close()
    }

    private fun recordFrame(positionFrame: Boolean) {
        val now = clockMs()
        lastFrameAtMs = now
        if (positionFrame) {
            val previous = lastPositionAtMs
            if (previous != null) {
                val gap = now - previous
                if (gap > 0) {
                    positionGaps.addLast(gap)
                    if (positionGaps.size > POSITION_GAP_WINDOW) positionGaps.removeFirst()
                }
            }
            lastPositionAtMs = now
        }
        mutableState.update {
            it.copy(
                lastFrameAtMs = lastFrameAtMs,
                lastPositionAtMs = lastPositionAtMs,
                positionGapAvgMs = positionGaps.takeIf { gaps -> gaps.isNotEmpty() }?.average(),
                positionGapMaxMs = positionGaps.maxOrNull(),
            )
        }
    }

    private suspend fun received(id: Long, text: String) {
        val frame = ControlCodec.decode(text) ?: return
        recordFrame(frame is ControlFrame.Position)
        when (frame) {
            is ControlFrame.Snapshot -> {
                mutableState.update {
                    it.copy(
                        show = frame.show,
                        transport = frame.transport,
                        queue = frame.queue.items,
                        mixer = frame.mixer,
                    )
                }
                if (!previewPushed) {
                    previewPushed = true
                    pushPreview(id)
                }
            }
            is ControlFrame.TransportUpdated -> mutableState.update { it.copy(transport = frame.state) }
            is ControlFrame.QueueUpdated -> mutableState.update { it.copy(queue = frame.state.items) }
            is ControlFrame.ShowUpdated -> mutableState.update { it.copy(show = frame.state) }
            is ControlFrame.MixerUpdated -> mutableState.update { it.copy(mixer = frame.state) }
            is ControlFrame.Position -> mutableState.update {
                it.copy(positionMs = frame.filePositionMs, remainingMs = frame.remainingMs)
            }
            is ControlFrame.Lufs -> mutableState.update {
                it.copy(lufs = frame.momentary, lufsPeakLeft = frame.peakLeft, lufsPeakRight = frame.peakRight)
            }
            is ControlFrame.Ack -> synchronized(sendLock) { pending.remove(frame.seq) }
            is ControlFrame.Rejected -> {
                synchronized(sendLock) { pending.remove(frame.seq) }
                mutableState.update { it.copy(rejectedSignal = it.rejectedSignal + 1) }
            }
        }
    }

    private suspend fun pushPreview(id: Long) {
        val settings = previewSettings()
        if (id != socketId) return
        send(RemoteCommand.SetPreviewGain(pctToGainDb(settings.gainPct)))
        send(RemoteCommand.SetPreviewMuted(settings.muted))
    }

    private inner class Link(private val id: Long) : SocketListener {
        override fun onOpen() = whileCurrent { opened() }

        override fun onText(text: String) {
            whileCurrent { received(id, text) }
        }

        override fun onClosed(unauthorized: Boolean) = whileCurrent { connectionLost(unauthorized) }

        private fun whileCurrent(action: suspend () -> Unit) = onControl { if (id == socketId) action() }
    }
}

private fun controlSerial(scope: CoroutineScope): CoroutineDispatcher =
    (scope.coroutineContext[ContinuationInterceptor] as? CoroutineDispatcher ?: Dispatchers.Default).limitedParallelism(1)
