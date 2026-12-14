@file:OptIn(ExperimentalCoroutinesApi::class)

package aria.monitor.app.ui

import aria.monitor.core.AuthResult
import aria.monitor.core.Authenticator
import aria.monitor.core.BeatGridDto
import aria.monitor.core.ControlLink
import aria.monitor.core.ControlSession
import aria.monitor.core.ControlTransport
import aria.monitor.core.DeckContent
import aria.monitor.core.MonitorSocket
import aria.monitor.core.Pairing
import aria.monitor.core.PreviewSettings
import aria.monitor.core.QueueItem
import aria.monitor.core.RemoteCommand
import aria.monitor.core.RemoteRole
import aria.monitor.core.SettingsStore
import aria.monitor.core.SocketListener
import aria.monitor.core.TrackDigestEntry
import aria.monitor.core.TransportState
import androidx.compose.ui.Modifier
import androidx.lifecycle.ViewModelStore
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestCoroutineScheduler
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.double
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.long
import java.util.concurrent.CopyOnWriteArrayList
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

private class FakeControlAuthenticator(var role: RemoteRole) : Authenticator {
    var gate: CompletableDeferred<Unit>? = null
    val calls = CopyOnWriteArrayList<Pairing>()

    override suspend fun authenticate(pairing: Pairing): AuthResult {
        calls += pairing
        gate?.await()
        return AuthResult.Ok("token-${calls.size}", role)
    }
}

private class FakeControlSocket(
    val pairing: Pairing,
    val token: String,
    private val listener: SocketListener,
) : MonitorSocket {
    val sentTexts = CopyOnWriteArrayList<String>()

    @Volatile
    var closed = false

    override fun send(text: String): Boolean {
        sentTexts += text
        return true
    }

    override fun close() {
        closed = true
    }

    fun open() = listener.onOpen()

    fun text(json: String) = listener.onText(json)
}

private class FakeControlTransport : ControlTransport {
    val sockets = CopyOnWriteArrayList<FakeControlSocket>()

    override fun open(pairing: Pairing, token: String, listener: SocketListener): MonitorSocket =
        FakeControlSocket(pairing, token, listener).also { sockets += it }
}

private fun FakeControlSocket.frames(): List<JsonObject> =
    sentTexts.map { Json.parseToJsonElement(it).jsonObject }

private fun FakeControlSocket.commandTypes(): List<String> =
    frames().map { it.getValue("command").jsonObject.getValue("type").jsonPrimitive.content }

private class GatedRoleStore(
    private val delegate: RecordingStore,
    var gate: CompletableDeferred<Unit>,
) : SettingsStore by delegate {
    override suspend fun loadPairingRole(): RemoteRole? {
        gate.await()
        return delegate.loadPairingRole()
    }
}

private class ControlRig(private val scope: TestScope, role: RemoteRole = RemoteRole.Control) {
    val authenticator = FakeControlAuthenticator(role)
    val transport = FakeControlTransport()
    val store = RecordingStore()
    val session = ControlSession(scope.backgroundScope, authenticator, transport, store) {
        store.loadPreviewSettings()
    }

    val socket: FakeControlSocket get() = transport.sockets.last()

    fun viewModel(): ControlViewModel {
        Dispatchers.setMain(UnconfinedTestDispatcher(scope.testScheduler))
        val viewModel = ControlViewModel(session, store, scope.backgroundScope)
        scope.backgroundScope.launch(UnconfinedTestDispatcher(scope.testScheduler)) { viewModel.state.collect {} }
        return viewModel
    }

    fun online() {
        session.start(SHOW_PAIRING)
        scope.runCurrent()
        socket.open()
        scope.runCurrent()
    }
}

class ControlViewModelTest {
    @AfterTest
    fun resetMain() {
        Dispatchers.resetMain()
    }

    @Test
    fun effectiveRoleComesFromTheSavedRoleBeforeTheFirstAuth() = runTest {
        val rig = ControlRig(this)
        rig.store.pairingRole = RemoteRole.Control
        rig.authenticator.gate = CompletableDeferred()
        rig.session.start(SHOW_PAIRING)
        runCurrent()

        val viewModel = rig.viewModel()
        runCurrent()

        assertEquals(ControlLink.Connecting, viewModel.state.value.control.link)
        assertEquals(null, viewModel.state.value.control.role)
        assertEquals(RemoteRole.Control, viewModel.state.value.effectiveRole)
        assertFalse(viewModel.send(RemoteCommand.Play))

        rig.authenticator.gate?.complete(Unit)
        runCurrent()

        assertEquals(RemoteRole.Control, viewModel.state.value.control.role)
        assertEquals(RemoteRole.Control, viewModel.state.value.effectiveRole)
    }

    @Test
    fun aLiveListenRoleOverridesASavedControlRole() = runTest {
        val rig = ControlRig(this, role = RemoteRole.Listen)
        rig.store.pairingRole = RemoteRole.Control
        val viewModel = rig.viewModel()
        runCurrent()
        assertEquals(RemoteRole.Control, viewModel.state.value.effectiveRole)

        rig.session.start(SHOW_PAIRING)
        runCurrent()

        assertEquals(ControlLink.ListenOnly, viewModel.state.value.control.link)
        assertEquals(RemoteRole.Listen, viewModel.state.value.effectiveRole)
        assertTrue(rig.transport.sockets.isEmpty())
    }

    @Test
    fun aLiveControlRoleOverridesASavedListenRole() = runTest {
        val rig = ControlRig(this, role = RemoteRole.Control)
        rig.store.pairingRole = RemoteRole.Listen
        val viewModel = rig.viewModel()
        runCurrent()
        assertEquals(RemoteRole.Listen, viewModel.state.value.effectiveRole)

        rig.session.start(SHOW_PAIRING)
        runCurrent()

        assertEquals(RemoteRole.Control, viewModel.state.value.control.role)
        assertEquals(RemoteRole.Control, viewModel.state.value.effectiveRole)
    }

    @Test
    fun savePreviewPersistsAndSendsBothPreviewCommands() = runTest {
        val rig = ControlRig(this)
        rig.online()
        val viewModel = rig.viewModel()
        runCurrent()
        assertEquals(ControlLink.Online, viewModel.state.value.control.link)

        val settings = PreviewSettings(muted = true, gainPct = 50.0)
        viewModel.savePreview(settings)
        runCurrent()

        assertEquals(settings, rig.store.previewSettings)
        assertEquals(listOf("set_preview_gain", "set_preview_muted"), rig.socket.commandTypes())
        val frames = rig.socket.frames()
        assertEquals(-12.0, frames[0].getValue("command").jsonObject.getValue("gain_db").jsonPrimitive.double)
        assertEquals(true, frames[1].getValue("command").jsonObject.getValue("muted").jsonPrimitive.boolean)
        assertEquals(listOf(1L, 2L), frames.map { it.getValue("seq").jsonPrimitive.long })

        assertTrue(viewModel.send(RemoteCommand.Play))
        assertEquals(listOf("set_preview_gain", "set_preview_muted", "play"), rig.socket.commandTypes())
        assertEquals(listOf(1L, 2L, 3L), rig.socket.frames().map { it.getValue("seq").jsonPrimitive.long })
    }

    @Test
    fun sendDelegatesToTheSession() = runTest {
        val rig = ControlRig(this)
        val viewModel = rig.viewModel()
        runCurrent()

        assertFalse(viewModel.send(RemoteCommand.Pause))

        rig.online()
        runCurrent()

        assertTrue(viewModel.send(RemoteCommand.Pause))
        assertEquals(listOf("pause"), rig.socket.commandTypes())
    }

    @Test
    fun forgetClearsTheCachedRoleUntilTheNewPairAuthenticates() = runTest {
        val rig = ControlRig(this, role = RemoteRole.Control)
        val viewModel = rig.viewModel()
        rig.online()
        runCurrent()
        assertEquals(RemoteRole.Control, viewModel.state.value.effectiveRole)

        rig.session.start(null)
        runCurrent()
        assertEquals(ControlLink.Idle, viewModel.state.value.control.link)
        assertEquals(null, viewModel.state.value.effectiveRole)

        rig.authenticator.role = RemoteRole.Listen
        rig.authenticator.gate = CompletableDeferred()
        rig.session.start(SHOW_PAIRING)
        runCurrent()

        assertEquals(ControlLink.Connecting, viewModel.state.value.control.link)
        assertEquals(null, viewModel.state.value.control.role)
        assertEquals(null, viewModel.state.value.effectiveRole)

        rig.authenticator.gate?.complete(Unit)
        runCurrent()

        assertEquals(ControlLink.ListenOnly, viewModel.state.value.control.link)
        assertEquals(RemoteRole.Listen, viewModel.state.value.effectiveRole)
    }

    @Test
    fun rePairingClearsTheEffectiveRoleWhileTheNewPairingAuthenticates() = runTest {
        val rig = ControlRig(this, role = RemoteRole.Control)
        val viewModel = rig.viewModel()
        rig.online()
        runCurrent()
        assertEquals(ControlLink.Online, viewModel.state.value.control.link)
        assertEquals(RemoteRole.Control, viewModel.state.value.effectiveRole)

        val otherPairing = Pairing("192.168.1.30", 5000, "phone", "other")
        rig.authenticator.gate = CompletableDeferred()
        rig.session.start(otherPairing)
        runCurrent()

        assertEquals(ControlLink.Connecting, viewModel.state.value.control.link)
        assertEquals(null, viewModel.state.value.control.role)
        assertEquals(null, viewModel.state.value.effectiveRole)

        rig.authenticator.gate?.complete(Unit)
        runCurrent()

        assertEquals(RemoteRole.Control, viewModel.state.value.control.role)
        assertEquals(RemoteRole.Control, viewModel.state.value.effectiveRole)
        assertEquals(otherPairing, rig.socket.pairing)
    }

    @Test
    fun rePairingClearsTheEffectiveRoleWhenTheCollectorSkipsTheTransientIdle() = runTest {
        val rig = ControlRig(this, role = RemoteRole.Control)
        val mainDispatcher = StandardTestDispatcher(TestCoroutineScheduler())
        val mainScope = TestScope(mainDispatcher)
        Dispatchers.setMain(mainDispatcher)
        rig.online()
        runCurrent()

        val viewModel = ControlViewModel(rig.session, rig.store, backgroundScope)
        val collector = mainScope.backgroundScope.launch { viewModel.state.collect {} }
        mainScope.runCurrent()

        assertEquals(ControlLink.Online, viewModel.state.value.control.link)
        assertEquals(RemoteRole.Control, viewModel.state.value.effectiveRole)

        val otherPairing = Pairing("192.168.1.30", 5000, "phone", "other")
        rig.authenticator.gate = CompletableDeferred()
        rig.session.start(otherPairing)
        runCurrent()

        assertEquals(ControlLink.Connecting, rig.session.state.value.link)
        assertEquals(null, rig.session.state.value.role)

        mainScope.runCurrent()

        assertEquals(ControlLink.Connecting, viewModel.state.value.control.link)
        assertEquals(null, viewModel.state.value.control.role)
        assertEquals(null, viewModel.state.value.effectiveRole)

        rig.authenticator.gate?.complete(Unit)
        runCurrent()
        mainScope.runCurrent()

        assertEquals(RemoteRole.Control, viewModel.state.value.control.role)
        assertEquals(RemoteRole.Control, viewModel.state.value.effectiveRole)
        assertEquals(otherPairing, rig.socket.pairing)
        collector.cancel()
    }

    @Test
    fun restartingWithTheIdenticalPairingKeepsTheEffectiveRoleWhileAuthenticating() = runTest {
        val rig = ControlRig(this, role = RemoteRole.Control)
        val viewModel = rig.viewModel()
        rig.online()
        runCurrent()
        assertEquals(RemoteRole.Control, viewModel.state.value.effectiveRole)

        rig.authenticator.gate = CompletableDeferred()
        rig.session.start(SHOW_PAIRING)
        runCurrent()

        assertEquals(ControlLink.Connecting, viewModel.state.value.control.link)
        assertEquals(null, viewModel.state.value.control.role)
        assertEquals(RemoteRole.Control, viewModel.state.value.effectiveRole)

        rig.authenticator.gate?.complete(Unit)
        runCurrent()

        assertEquals(RemoteRole.Control, viewModel.state.value.effectiveRole)
    }

    @Test
    fun aLateSavedRoleLoadDoesNotOverwriteASeenLiveRole() = runTest {
        val rig = ControlRig(this, role = RemoteRole.Listen)
        rig.session.start(SHOW_PAIRING)
        runCurrent()
        assertEquals(RemoteRole.Listen, rig.session.state.value.role)
        rig.store.pairingRole = RemoteRole.Control

        Dispatchers.setMain(UnconfinedTestDispatcher(testScheduler))
        val gated = GatedRoleStore(rig.store, CompletableDeferred())
        val viewModel = ControlViewModel(rig.session, gated, backgroundScope)
        backgroundScope.launch(UnconfinedTestDispatcher(testScheduler)) { viewModel.state.collect {} }
        runCurrent()
        assertEquals(RemoteRole.Listen, viewModel.state.value.effectiveRole)

        gated.gate.complete(Unit)
        runCurrent()
        assertEquals(RemoteRole.Listen, viewModel.state.value.effectiveRole)

        rig.authenticator.gate = CompletableDeferred()
        rig.session.start(SHOW_PAIRING)
        runCurrent()

        assertEquals(ControlLink.Connecting, viewModel.state.value.control.link)
        assertEquals(null, viewModel.state.value.control.role)
        assertEquals(RemoteRole.Listen, viewModel.state.value.effectiveRole)
    }

    @Test
    fun clearingTheViewModelReleasesItsJobsWhileTheSessionKeepsRunning() = runTest {
        val rig = ControlRig(this)
        rig.online()
        val viewModel = rig.viewModel()
        runCurrent()
        assertEquals(RemoteRole.Control, viewModel.state.value.effectiveRole)
        assertEquals(null, viewModel.state.value.control.lufs)

        val store = ViewModelStore()
        store.put("control", viewModel)
        store.clear()
        runCurrent()

        rig.socket.text("""{"event":"lufs","momentaryLufs":-9.5}""")
        runCurrent()

        assertEquals(ControlLink.Online, rig.session.state.value.link)
        assertEquals(-9.5, rig.session.state.value.lufs)
        assertFalse(rig.socket.closed)
        assertEquals(null, viewModel.state.value.control.lufs)

        val settings = PreviewSettings(muted = true, gainPct = 50.0)
        viewModel.savePreview(settings)
        runCurrent()

        assertEquals(settings, rig.store.previewSettings)
        assertEquals(listOf("set_preview_gain", "set_preview_muted"), rig.socket.commandTypes())
    }

    @Test
    fun lufsFramesCarryStereoPeaksIntoControlState() = runTest {
        val rig = ControlRig(this)
        rig.online()
        runCurrent()

        rig.socket.text("""{"event":"lufs","momentaryLufs":-9.5,"peakLeft":0.25,"peakRight":0.75}""")
        runCurrent()

        assertEquals(-9.5, rig.session.state.value.lufs)
        assertEquals(0.25f, rig.session.state.value.lufsPeakLeft)
        assertEquals(0.75f, rig.session.state.value.lufsPeakRight)

        rig.socket.text("""{"event":"lufs","momentaryLufs":-12.0}""")
        runCurrent()

        assertEquals(-12.0, rig.session.state.value.lufs)
        assertEquals(null, rig.session.state.value.lufsPeakLeft)
        assertEquals(null, rig.session.state.value.lufsPeakRight)
    }

    @Test
    fun trackTotalEndMsUsesCueOutWhenPresentAndDurationOtherwise() {
        assertEquals(170_000L, trackTotalEndMs(deck(cueInMs = 10_000, cueOutMs = 170_000, durationMs = 180_000)))
        assertEquals(180_000L, trackTotalEndMs(deck(cueInMs = 10_000, cueOutMs = null, durationMs = 180_000)))
        assertEquals(180_000L, trackTotalEndMs(deck(cueInMs = null, cueOutMs = null, durationMs = 180_000)))
        assertEquals(180_000L, trackTotalEndMs(deck(cueInMs = 10_000, cueOutMs = 180_000, durationMs = null)))
        assertEquals(null, trackTotalEndMs(null))
        assertEquals(null, trackTotalEndMs(deck(cueInMs = null, cueOutMs = null, durationMs = null)))
        assertEquals(90_000L, trackTotalEndMs(deck(cueInMs = 100_000, cueOutMs = 90_000, durationMs = 180_000)))
        assertEquals(100_000L, trackTotalEndMs(deck(cueInMs = 100_000, cueOutMs = 100_000, durationMs = 180_000)))
        assertEquals(165_000L, trackTotalEndMs(deck(cueInMs = 100_000, cueOutMs = null, durationMs = 165_000)))
        assertEquals(null, trackTotalEndMs(deck(cueInMs = null, cueOutMs = null, durationMs = 0)))
    }

    @Test
    fun seekPositionMsMapsRatioOntoTheTotalEndAndClamps() {
        val current = deck(cueInMs = 10_000, cueOutMs = 170_000, durationMs = 180_000)
        assertEquals(0L, seekPositionMs(current, 0f))
        assertEquals(85_000L, seekPositionMs(current, 0.5f))
        assertEquals(170_000L, seekPositionMs(current, 1f))
        assertEquals(0L, seekPositionMs(current, -0.5f))
        assertEquals(170_000L, seekPositionMs(current, 1.5f))
        assertEquals(null, seekPositionMs(null, 0.5f))
        assertEquals(null, seekPositionMs(deck(cueInMs = null, cueOutMs = null, durationMs = null), 0.5f))
        val gospodin = deck(trackId = "t-gospodin", cueInMs = 100_000, cueOutMs = null, durationMs = 165_000)
        assertEquals(0L, seekPositionMs(gospodin, 0f))
        assertEquals(100_650L, seekPositionMs(gospodin, 0.61f))
        assertEquals(165_000L, seekPositionMs(gospodin, 1f))
    }

    @Test
    fun seekBarRatioStaysAtPositionAcrossPauseTransition() {
        val playingDeck = deck(trackId = "t-gospodin", cueInMs = 0, cueOutMs = null, durationMs = 165_000)
        val expected = 101_000f / 165_000f
        assertEquals(expected, seekBarRatio(playingDeck, 101_000, null), 0.0001f)

        val pausedDeck = playingDeck.copy()
        assertEquals(expected, seekBarRatio(pausedDeck, 101_000, null), 0.0001f)

        assertEquals(0.25f, seekBarRatio(pausedDeck, 101_000, 0.25f), 0.0001f)
        assertEquals(0f, seekBarRatio(null, 101_000, null), 0.0001f)
        assertEquals(0f, seekBarRatio(playingDeck, null, null), 0.0001f)
        assertEquals(1f, seekBarRatio(playingDeck, 999_000, null), 0.0001f)
        val gospodin = deck(trackId = "t-gospodin", cueInMs = 100_000, cueOutMs = null, durationMs = 165_000)
        assertEquals(100_000f / 165_000f, seekBarRatio(gospodin, 100_000, null), 0.0001f)
        assertEquals(0f, seekBarRatio(gospodin, 0, null), 0.0001f)
        assertEquals(1f, seekBarRatio(gospodin, 999_000, null), 0.0001f)
    }

    @Test
    fun seekRatioAtClampsTapPositionToWidth() {
        assertEquals(0.5f, seekRatioAt(50f, 100f), 0.0001f)
        assertEquals(0f, seekRatioAt(-10f, 100f), 0.0001f)
        assertEquals(1f, seekRatioAt(150f, 100f), 0.0001f)
        assertEquals(0f, seekRatioAt(50f, 0f), 0.0001f)
    }

    @Test
    fun seekRatioAtPhysicalMapsRtlTapToLogicalRatio() {
        val width = 1000f
        val ratio = 0.61f
        assertEquals(ratio, seekRatioAtPhysical(ratio * width, width, isRtl = false), 0.0001f)
        assertEquals(ratio, seekRatioAtPhysical((1f - ratio) * width, width, isRtl = true), 0.0001f)
        assertEquals(0f, seekRatioAtPhysical(width, width, isRtl = true), 0.0001f)
        assertEquals(1f, seekRatioAtPhysical(0f, width, isRtl = true), 0.0001f)
        assertEquals(0f, seekRatioAtPhysical(0f, width, isRtl = false), 0.0001f)
        assertEquals(1f, seekRatioAtPhysical(width, width, isRtl = false), 0.0001f)
        assertEquals(0f, seekRatioAtPhysical(500f, 0f, isRtl = true), 0.0001f)
        assertEquals(0f, seekRatioAtPhysical(500f, 0f, isRtl = false), 0.0001f)
    }

    @Test
    fun seekThumbPhysicalSpotTapsBackToSameLogicalRatio() {
        val width = 1000f
        val ratio = 0.61f
        val ltrThumbX = ratio * width
        val rtlThumbX = (1f - ratio) * width
        assertEquals(ratio, seekRatioAtPhysical(ltrThumbX, width, isRtl = false), 0.0001f)
        assertEquals(ratio, seekRatioAtPhysical(rtlThumbX, width, isRtl = true), 0.0001f)
    }

    @Test
    fun seekCatchUpToleranceScalesWithTrackEndWithinBounds() {
        assertEquals(1500L, seekCatchUpToleranceMs(null))
        assertEquals(1500L, seekCatchUpToleranceMs(60_000))
        assertEquals(1650L, seekCatchUpToleranceMs(165_000))
        assertEquals(3000L, seekCatchUpToleranceMs(3_600_000))
    }

    @Test
    fun heldSeekPositionStaysAtTargetWhileHostPositionIsStale() {
        val gospodin = deck(trackId = "t-gospodin", cueInMs = 100_000, cueOutMs = null, durationMs = 165_000)
        assertEquals(30_000L, heldSeekPositionMs(100_000, 30_000, 165_000))
        assertEquals(30_000f / 165_000f, seekBarRatio(gospodin, 100_000, null, 30_000), 0.0001f)
        assertEquals(100_000L, heldSeekPositionMs(100_000, null, 165_000))
        assertEquals(30_000L, heldSeekPositionMs(null, 30_000, 165_000))
        assertEquals(null, heldSeekPositionMs(null, null, 165_000))
    }

    @Test
    fun pendingSeekClearsWhenHostCatchesUpWithinTolerance() {
        assertTrue(seekPendingCaughtUp(31_000, 30_000, 165_000))
        assertTrue(seekPendingCaughtUp(31_650, 30_000, 165_000))
        assertFalse(seekPendingCaughtUp(31_651, 30_000, 165_000))
        assertFalse(seekPendingCaughtUp(100_000, 30_000, 165_000))
        assertFalse(seekPendingCaughtUp(null, 30_000, 165_000))
        assertFalse(seekPendingCaughtUp(30_000, null, 165_000))
        assertEquals(31_650L, heldSeekPositionMs(31_650, 30_000, 165_000))
        assertTrue(shouldClearPendingSeek(31_000, 30_000, 165_000, 0))
        assertFalse(shouldClearPendingSeek(100_000, 30_000, 165_000, 0))
    }

    @Test
    fun pendingSeekClearsOnTimeoutEvenIfHostNeverCatchesUp() {
        assertFalse(shouldClearPendingSeek(100_000, 30_000, 165_000, 2_999))
        assertTrue(shouldClearPendingSeek(100_000, 30_000, 165_000, 3_000))
        assertTrue(shouldClearPendingSeek(null, 30_000, 165_000, 3_000))
        assertFalse(shouldClearPendingSeek(null, 30_000, 165_000, 0))
        assertFalse(shouldClearPendingSeek(100_000, null, 165_000, 10_000))
    }

    @Test
    fun dragPreviewOverridesPendingSeekTarget() {
        val gospodin = deck(trackId = "t-gospodin", cueInMs = 100_000, cueOutMs = null, durationMs = 165_000)
        assertEquals(0.5f, seekBarRatio(gospodin, 100_000, 0.5f, 30_000), 0.0001f)
    }

    @Test
    fun bpmGridForPrefersCurrentThenNextThenDigest() {
        val currentGrid = BeatGridDto(bpm = 120.0, beatsPerBar = 4, firstBeatMs = 100)
        val nextGrid = BeatGridDto(bpm = 110.0, beatsPerBar = 3, firstBeatMs = 200)
        val digestGrid = BeatGridDto(bpm = 100.0, beatsPerBar = 2, firstBeatMs = 300)
        val digest = listOf(
            TrackDigestEntry(trackId = "t1", displayName = "One", grid = digestGrid),
            TrackDigestEntry(trackId = "t2", displayName = "Two", grid = digestGrid),
            TrackDigestEntry(trackId = "t3", displayName = "Three", grid = digestGrid),
        )
        val both = transport(current = deck(trackId = "t1", grid = currentGrid), next = deck(trackId = "t2", grid = nextGrid))
        assertEquals(currentGrid, bpmGridFor("t1", both, digest))
        assertEquals(nextGrid, bpmGridFor("t2", both, digest))

        val currentWithoutGrid = transport(current = deck(trackId = "t1"), next = deck(trackId = "t2", grid = nextGrid))
        assertEquals(digestGrid, bpmGridFor("t1", currentWithoutGrid, digest))

        val nextWithoutGrid = transport(current = deck(trackId = "t9"), next = deck(trackId = "t2"))
        assertEquals(digestGrid, bpmGridFor("t2", nextWithoutGrid, digest))

        assertEquals(digestGrid, bpmGridFor("t3", null, digest))
        assertEquals(null, bpmGridFor("missing", both, digest))
        assertEquals(null, bpmGridFor("t1", null, emptyList()))
    }

    @Test
    fun bpmCommandClearsTheGridOnEmptyTextAndKeepsGridFields() {
        val grid = BeatGridDto(bpm = 100.0, beatsPerBar = 3, firstBeatMs = 250)
        assertEquals(RemoteCommand.SetTrackGrid("t1", null), bpmCommand("t1", "  ", grid))
        assertEquals(
            RemoteCommand.SetTrackGrid("t1", BeatGridDto(bpm = 120.0, beatsPerBar = 3, firstBeatMs = 250)),
            bpmCommand("t1", "120", grid),
        )
        assertEquals(
            RemoteCommand.SetTrackGrid("t1", BeatGridDto(bpm = 120.5, beatsPerBar = 4, firstBeatMs = 0)),
            bpmCommand("t1", "120,5", null),
        )
        assertEquals(
            RemoteCommand.SetTrackGrid("t1", BeatGridDto(bpm = 120.0, beatsPerBar = 4, firstBeatMs = 0)),
            bpmCommand("t1", "120.04", null),
        )
    }

    @Test
    fun bpmCommandRejectsOutOfRangeAndNonNumericText() {
        assertEquals(RemoteCommand.SetTrackGrid("t1", BeatGridDto(bpm = 20.0, beatsPerBar = 4, firstBeatMs = 0)), bpmCommand("t1", "20", null))
        assertEquals(RemoteCommand.SetTrackGrid("t1", BeatGridDto(bpm = 300.0, beatsPerBar = 4, firstBeatMs = 0)), bpmCommand("t1", "300", null))
        assertEquals(null, bpmCommand("t1", "19.9", null))
        assertEquals(null, bpmCommand("t1", "300.1", null))
        assertEquals(null, bpmCommand("t1", "abc", null))
        assertEquals(null, bpmCommand("t1", "12o", null))
    }

    @Test
    fun isQueuePlayingPrefersEntryIdAndFallsBackToTrackId() {
        val current = deck(trackId = "t1").copy(entryId = "e1")
        assertTrue(isQueuePlaying(queueItem(trackId = "t9", entryId = "e1"), current))
        assertFalse(isQueuePlaying(queueItem(trackId = "t1", entryId = "e2"), current))
        assertTrue(isQueuePlaying(queueItem(trackId = "t1", entryId = null), current))
        assertFalse(isQueuePlaying(queueItem(trackId = "t2", entryId = null), current))

        val noEntry = deck(trackId = "t1").copy(entryId = null)
        assertTrue(isQueuePlaying(queueItem(trackId = "t1", entryId = "e9"), noEntry))
        assertFalse(isQueuePlaying(queueItem(trackId = "t2", entryId = "e9"), noEntry))
        assertFalse(isQueuePlaying(queueItem(trackId = "t1", entryId = "e1"), null))
    }

    @Test
    fun queueColorArgbParsesHexColors() {
        assertEquals(0xFF22AA66L, queueColorArgb("#22aa66"))
        assertEquals(0xFF3A7BD5L, queueColorArgb("#3A7BD5"))
        assertEquals(0x8022AA66L, queueColorArgb("#8022aa66"))
        assertEquals(null, queueColorArgb(null))
        assertEquals(null, queueColorArgb("red"))
        assertEquals(null, queueColorArgb("#12345"))
    }

    @Test
    fun lufsDisplayMatchesWebClampAndFloor() {
        assertEquals("—", lufsDisplay(null).first)
        assertEquals(0f, lufsDisplay(null).second, 0.001f)
        assertEquals("-70", lufsDisplay(-70.0).first)
        assertEquals(0f, lufsDisplay(-70.0).second, 0.001f)
        assertEquals("-60", lufsDisplay(-60.0).first)
        assertEquals(0f, lufsDisplay(-60.0).second, 0.001f)
        assertEquals("-18", lufsDisplay(-18.0).first)
        assertEquals(0.7f, lufsDisplay(-18.0).second, 0.001f)
        assertEquals("-10", lufsDisplay(-10.0).first)
        assertEquals(0.8333f, lufsDisplay(-10.0).second, 0.001f)
        assertEquals("-9,5", lufsDisplay(-9.5).first)
        assertEquals(0.8417f, lufsDisplay(-9.5).second, 0.001f)
        assertEquals("0", lufsDisplay(3.0).first)
        assertEquals(1f, lufsDisplay(3.0).second, 0.001f)
    }

    @Test
    fun peakFractionClampsPeaksIntoUnitRange() {
        assertEquals(0f, peakFraction(null), 0.001f)
        assertEquals(0f, peakFraction(0f), 0.001f)
        assertEquals(0.5f, peakFraction(0.5f), 0.001f)
        assertEquals(1f, peakFraction(1f), 0.001f)
        assertEquals(1f, peakFraction(2.5f), 0.001f)
        assertEquals(0f, peakFraction(-0.25f), 0.001f)
        assertEquals(0f, peakFraction(Float.NaN), 0.001f)
        assertEquals(1f, peakFraction(Float.POSITIVE_INFINITY), 0.001f)
        assertEquals(0f, peakFraction(Float.NEGATIVE_INFINITY), 0.001f)
    }

    @Test
    fun longTextDecisionWrapsOnlyWhenEnabled() {
        assertEquals(1, longTextMaxLines(false))
        assertEquals(Int.MAX_VALUE, longTextMaxLines(true))
        assertEquals(Modifier, Modifier.longTextMarquee(true))
        assertFalse(Modifier.longTextMarquee(false) == Modifier)
    }

    @Test
    fun masterGainCommandsUnmutesBeforeSettingGainWhenMuted() {
        assertEquals(
            listOf(RemoteCommand.SetMuted(false), RemoteCommand.SetMasterGain(-12.0)),
            masterGainCommands(muted = true, pct = 50.0),
        )
        assertEquals(
            listOf(RemoteCommand.SetMasterGain(-12.0)),
            masterGainCommands(muted = false, pct = 50.0),
        )
        assertEquals(
            listOf(RemoteCommand.SetMuted(false), RemoteCommand.SetMasterGain(-80.0)),
            masterGainCommands(muted = true, pct = 0.0),
        )
        assertEquals(
            listOf(RemoteCommand.SetMasterGain(0.0)),
            masterGainCommands(muted = false, pct = 100.0),
        )
    }

    @Test
    fun masterGainCommandsSkipsTheUnmuteWhenItWasAlreadySentThisDrag() {
        assertEquals(
            listOf(RemoteCommand.SetMasterGain(-12.0)),
            masterGainCommands(muted = true, pct = 50.0, unmuteSent = true),
        )
        assertEquals(
            listOf(RemoteCommand.SetMuted(false), RemoteCommand.SetMasterGain(-12.0)),
            masterGainCommands(muted = true, pct = 50.0, unmuteSent = false),
        )
        assertEquals(
            listOf(RemoteCommand.SetMasterGain(-12.0)),
            masterGainCommands(muted = false, pct = 50.0, unmuteSent = true),
        )
    }

    @Test
    fun gainStepToSendSkipsRepeatedStepsWithinADrag() {
        assertEquals(50.0, gainStepToSend(stepPct = 50.0, lastSentPct = null))
        assertEquals(null, gainStepToSend(stepPct = 50.0, lastSentPct = 50.0))
        assertEquals(51.0, gainStepToSend(stepPct = 51.0, lastSentPct = 50.0))
        assertEquals(0.0, gainStepToSend(stepPct = 0.0, lastSentPct = null))
        assertEquals(125.0, gainStepToSend(stepPct = 125.0, lastSentPct = 124.0))
    }

    @Test
    fun retainedDisplayPctHoldsTheReleasedValueUntilTheHostCatchesUp() {
        assertEquals(100.0, retainedDisplayPct(externalPct = 100.0, retainedPct = null))
        assertEquals(50.0, retainedDisplayPct(externalPct = 50.0, retainedPct = 50.0))
        assertEquals(50.118, retainedDisplayPct(externalPct = 50.118, retainedPct = 50.0), 0.001)
        assertEquals(50.0, retainedDisplayPct(externalPct = 60.0, retainedPct = 50.0))
        assertEquals(50.0, retainedDisplayPct(externalPct = 40.0, retainedPct = 50.0))
    }

    @Test
    fun shouldClearRetainedWhenTheHostCatchesUpOrMovesElsewhere() {
        assertTrue(shouldClearRetained(externalPct = 50.118, retainedPct = 50.0, retainedOriginPct = 40.0))
        assertFalse(shouldClearRetained(externalPct = 40.0, retainedPct = 50.0, retainedOriginPct = 40.0))
        assertTrue(shouldClearRetained(externalPct = 70.0, retainedPct = 50.0, retainedOriginPct = 40.0))
        assertFalse(shouldClearRetained(externalPct = 70.0, retainedPct = null, retainedOriginPct = null))
        assertFalse(shouldClearRetained(externalPct = 70.0, retainedPct = 50.0, retainedOriginPct = null))
    }

    @Test
    fun previewComesFromTheStoreAndFollowsSavePreview() = runTest {
        val rig = ControlRig(this)
        rig.store.previewSettings = PreviewSettings(muted = true, gainPct = 50.0)
        val viewModel = rig.viewModel()
        runCurrent()

        assertEquals(PreviewSettings(muted = true, gainPct = 50.0), viewModel.state.value.preview)

        viewModel.savePreview(PreviewSettings(muted = false, gainPct = 75.0))
        runCurrent()

        assertEquals(PreviewSettings(muted = false, gainPct = 75.0), viewModel.state.value.preview)
        assertEquals(PreviewSettings(muted = false, gainPct = 75.0), rig.store.previewSettings)
    }

    @Test
    fun wrapLongTextComesFromTheStoreAndFollowsTheSetter() = runTest {
        val rig = ControlRig(this)
        rig.store.wrapLongText = true
        val viewModel = rig.viewModel()
        runCurrent()

        assertTrue(viewModel.state.value.wrapLongText)

        viewModel.setWrapLongText(false)
        runCurrent()

        assertFalse(viewModel.state.value.wrapLongText)
        assertFalse(rig.store.wrapLongText)
    }
}

private fun deck(
    trackId: String = "t1",
    durationMs: Long? = 180_000,
    cueInMs: Long? = 10_000,
    cueOutMs: Long? = 170_000,
    grid: BeatGridDto? = null,
): DeckContent = DeckContent(
    entryId = null,
    trackId = trackId,
    displayName = "Track $trackId",
    color = null,
    endAction = "Pause",
    durationMs = durationMs,
    cueInMs = cueInMs,
    cueOutMs = cueOutMs,
    grid = grid,
    markers = emptyList(),
    backingTrackId = null,
)

private fun queueItem(trackId: String, entryId: String?): QueueItem = QueueItem(
    entryId = entryId,
    trackId = trackId,
    displayName = trackId,
    color = null,
)

private fun transport(current: DeckContent? = null, next: DeckContent? = null): TransportState = TransportState(
    status = "Playing",
    current = current,
    next = next,
    faulted = emptyList(),
)
