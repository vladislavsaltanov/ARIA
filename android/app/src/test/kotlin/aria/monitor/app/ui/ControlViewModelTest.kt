@file:OptIn(ExperimentalCoroutinesApi::class)

package aria.monitor.app.ui

import aria.monitor.core.AuthResult
import aria.monitor.core.Authenticator
import aria.monitor.core.ControlLink
import aria.monitor.core.ControlSession
import aria.monitor.core.ControlTransport
import aria.monitor.core.MonitorSocket
import aria.monitor.core.Pairing
import aria.monitor.core.PreviewSettings
import aria.monitor.core.RemoteCommand
import aria.monitor.core.RemoteRole
import aria.monitor.core.SettingsStore
import aria.monitor.core.SocketListener
import androidx.lifecycle.ViewModelStore
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.launch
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
}
