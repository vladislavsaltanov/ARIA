@file:OptIn(ExperimentalCoroutinesApi::class)

package aria.monitor.core

import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.double
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.long
import java.io.File
import java.util.concurrent.CopyOnWriteArrayList
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class FakeControlSocket(
    val pairing: Pairing,
    val token: String,
    private val listener: SocketListener,
) : MonitorSocket {
    val sentTexts = CopyOnWriteArrayList<String>()

    @Volatile
    var closed = false

    @Volatile
    var acceptSend = true

    override fun send(text: String): Boolean {
        if (!acceptSend) return false
        sentTexts += text
        return true
    }

    override fun close() {
        closed = true
    }

    fun open() = listener.onOpen()

    fun text(json: String) = listener.onText(json)

    fun closeFromServer(unauthorized: Boolean = false) = listener.onClosed(unauthorized)
}

class FakeControlTransport : ControlTransport {
    val sockets = CopyOnWriteArrayList<FakeControlSocket>()

    override fun open(pairing: Pairing, token: String, listener: SocketListener): MonitorSocket {
        val socket = FakeControlSocket(pairing, token, listener)
        sockets += socket
        return socket
    }
}

class ControlRig(scope: TestScope, var preview: PreviewSettings = PreviewSettings(muted = true, gainPct = 50.0)) {
    val clock = TestClock(scope.testScheduler)
    val authenticator = FakeAuthenticator(clock)
    val transport = FakeControlTransport()
    val store = FakeStore()

    var previewCalls = 0

    var previewSuspend: (suspend (Int) -> Unit)? = null

    val session = ControlSession(scope.backgroundScope, authenticator, transport, store) {
        previewCalls++
        val captured = preview
        previewSuspend?.invoke(previewCalls)
        captured
    }

    val socket: FakeControlSocket get() = transport.sockets.last()

    fun authTimes(): List<Double> = authenticator.calls.map { it.atMs - LOCAL_START_MS }
}

private fun controlFixture(name: String): String = File("../../tests/fixtures/control/$name").readText()

private fun FakeControlSocket.frames(): List<JsonObject> =
    sentTexts.map { Json.parseToJsonElement(it).jsonObject }

private fun FakeControlSocket.commandTypes(): List<String> =
    frames().map { it.getValue("command").jsonObject.getValue("type").jsonPrimitive.content }

private fun JsonObject.command(): JsonObject = getValue("command").jsonObject

private fun overridesWith(markers: List<MarkerDto>? = null, fadeIn: FadeDto? = null): ProjectOverrides =
    ProjectOverrides(
        name = null,
        color = null,
        note = null,
        gainDb = null,
        endAction = null,
        fadeIn = fadeIn,
        fadeOut = null,
        cueInMs = null,
        cueOutMs = null,
        markers = markers,
        backingTrackId = null,
    )

private fun TestScope.step(ms: Long) {
    advanceTimeBy(ms)
    runCurrent()
}

private fun TestScope.online(rig: ControlRig = ControlRig(this)): ControlRig {
    rig.authenticator.respond = { AuthResult.Ok("token-$it", RemoteRole.Control) }
    rig.session.start(SHOW_PAIRING)
    runCurrent()
    rig.socket.open()
    runCurrent()
    return rig
}

class ControlSessionTest {
    @Test
    fun listenRoleYieldsListenOnlyWithoutSocketAndSavesRole() = runTest {
        val rig = ControlRig(this)
        rig.authenticator.respond = { AuthResult.Ok("token-$it", RemoteRole.Listen) }

        rig.session.start(SHOW_PAIRING)
        runCurrent()

        val state = rig.session.state.value
        assertEquals(ControlLink.ListenOnly, state.link)
        assertEquals(RemoteRole.Listen, state.role)
        assertEquals(RemoteRole.Listen, rig.store.pairingRole)
        assertTrue(rig.transport.sockets.isEmpty())

        step(60_000)
        assertEquals(1, rig.authenticator.calls.size)
        assertTrue(rig.transport.sockets.isEmpty())
    }

    @Test
    fun controlRoleOpensSocketWithToken() = runTest {
        val rig = ControlRig(this)
        rig.authenticator.respond = { AuthResult.Ok("token-$it", RemoteRole.Control) }

        rig.session.start(SHOW_PAIRING)
        runCurrent()

        assertEquals(listOf(SHOW_PAIRING), rig.authenticator.calls.map { it.pairing })
        assertEquals(1, rig.transport.sockets.size)
        assertEquals(SHOW_PAIRING, rig.socket.pairing)
        assertEquals("token-1", rig.socket.token)
        assertEquals(RemoteRole.Control, rig.session.state.value.role)
        assertEquals(RemoteRole.Control, rig.store.pairingRole)
        assertEquals(ControlLink.Connecting, rig.session.state.value.link)

        rig.socket.open()
        runCurrent()

        assertEquals(ControlLink.Online, rig.session.state.value.link)
    }

    @Test
    fun snapshotAppliesParticlesAndPushesPreviewOnce() = runTest {
        val rig = online()
        assertEquals(0, rig.previewCalls)

        rig.socket.text(controlFixture("snapshot.json"))
        runCurrent()

        val state = rig.session.state.value
        assertEquals(ControlLink.Online, state.link)
        assertEquals("66666666-6666-6666-6666-666666666666", state.show?.activeId)
        assertEquals("Playing", state.transport?.status)
        assertEquals(3, state.queue.size)
        assertEquals(
            MixerState(
                masterGainDb = -3.5,
                muted = false,
                global = GlobalNormalize(enabled = true, targetLufs = -16.0),
                globalNumbering = NumberingMode.Off,
            ),
            state.mixer,
        )
        assertEquals(1, rig.previewCalls)
        assertEquals(listOf("set_preview_gain", "set_preview_muted"), rig.socket.commandTypes())
        val frames = rig.socket.frames()
        assertEquals(-12.0, frames[0].command().getValue("gain_db").jsonPrimitive.double)
        assertEquals(true, frames[1].command().getValue("muted").jsonPrimitive.boolean)
        assertEquals(listOf(1L, 2L), frames.map { it.getValue("seq").jsonPrimitive.long })

        rig.socket.text(controlFixture("snapshot.json"))
        runCurrent()

        assertEquals(1, rig.previewCalls)
        assertEquals(listOf("set_preview_gain", "set_preview_muted"), rig.socket.commandTypes())
    }

    @Test
    fun deltaTransportChangesStateAndPositionLufsUpdateFields() = runTest {
        val rig = online()
        rig.socket.text(controlFixture("snapshot.json"))
        runCurrent()
        assertEquals("Playing", rig.session.state.value.transport?.status)

        rig.socket.text(controlFixture("delta-transport.json"))
        runCurrent()
        assertEquals("Paused", rig.session.state.value.transport?.status)

        rig.socket.text(controlFixture("delta-mixer.json"))
        runCurrent()
        assertEquals(MixerState(masterGainDb = -6.0, muted = true), rig.session.state.value.mixer)

        rig.socket.text(controlFixture("position.json"))
        runCurrent()
        assertEquals(13_595L, rig.session.state.value.positionMs)
        assertEquals(156_405L, rig.session.state.value.remainingMs)

        rig.socket.text(controlFixture("lufs.json"))
        runCurrent()
        assertEquals(-14.2, rig.session.state.value.lufs)
    }

    @Test
    fun positionSilenceAfterOnlineKeepsOnline() = runTest {
        val rig = online()
        rig.socket.text(controlFixture("snapshot.json"))
        runCurrent()
        assertEquals(ControlLink.Online, rig.session.state.value.link)
        assertEquals(null, rig.session.state.value.positionMs)

        step(60_000)

        assertEquals(ControlLink.Online, rig.session.state.value.link)
    }

    @Test
    fun sendWhileOfflineReturnsFalseAndDoesNotSpendSeq() = runTest {
        val rig = ControlRig(this)
        rig.authenticator.respond = { AuthResult.Ok("token-$it", RemoteRole.Control) }

        assertFalse(rig.session.send(RemoteCommand.Play))

        rig.session.start(SHOW_PAIRING)
        runCurrent()
        rig.socket.open()
        runCurrent()

        assertTrue(rig.session.send(RemoteCommand.Play))
        assertEquals(listOf(1L), rig.socket.frames().map { it.getValue("seq").jsonPrimitive.long })
        assertEquals(listOf("play"), rig.socket.commandTypes())
    }

    @Test
    fun sendOnlineAssignsMonotonicSeqUnderStableClientId() = runTest {
        val rig = online()

        assertTrue(rig.session.send(RemoteCommand.Play))
        assertTrue(rig.session.send(RemoteCommand.Pause))

        val frames = rig.socket.frames()
        assertEquals(listOf(1L, 2L), frames.map { it.getValue("seq").jsonPrimitive.long })
        assertEquals(listOf("play", "pause"), rig.socket.commandTypes())
        val clients = frames.map { it.getValue("client").jsonPrimitive.content }
        assertEquals(1, clients.toSet().size)
        assertTrue(clients.first().matches(Regex("pult-[a-z0-9]{6}")), clients.first())

        rig.socket.text("""{"event":"ack","seq":1}""")
        runCurrent()
        assertEquals(0L, rig.session.state.value.rejectedSignal)
    }

    @Test
    fun rejectedIncrementsSignalWithoutTouchingTransport() = runTest {
        val rig = online()
        rig.socket.text(controlFixture("snapshot.json"))
        runCurrent()
        val before = rig.session.state.value.transport

        assertTrue(rig.session.send(RemoteCommand.Play))

        rig.socket.text("""{"event":"rejected","seq":3,"reason":"locked"}""")
        runCurrent()

        assertEquals(1L, rig.session.state.value.rejectedSignal)
        assertEquals(before, rig.session.state.value.transport)
    }

    @Test
    fun ordinaryCloseReauthenticatesAfterBackoffAndReconnects() = runTest {
        val rig = online()

        rig.socket.closeFromServer()
        runCurrent()
        assertEquals(ControlLink.Offline, rig.session.state.value.link)
        assertEquals(1, rig.authenticator.calls.size)

        step(499)
        assertEquals(1, rig.authenticator.calls.size)
        step(1)
        assertEquals(listOf(0.0, 500.0), rig.authTimes())
        assertEquals(listOf("token-1", "token-2"), rig.transport.sockets.map { it.token })

        rig.socket.open()
        runCurrent()
        assertEquals(ControlLink.Online, rig.session.state.value.link)

        rig.socket.text(controlFixture("snapshot.json"))
        runCurrent()
        assertEquals(1, rig.previewCalls)
        assertEquals(listOf("set_preview_gain", "set_preview_muted"), rig.socket.commandTypes())
    }

    @Test
    fun unauthorizedCloseReauthenticatesAndReconnects() = runTest {
        val rig = online()

        rig.socket.closeFromServer(unauthorized = true)
        runCurrent()
        step(500)

        assertEquals(listOf(0.0, 500.0), rig.authTimes())
        assertEquals(listOf("token-1", "token-2"), rig.transport.sockets.map { it.token })

        rig.socket.open()
        runCurrent()
        assertEquals(ControlLink.Online, rig.session.state.value.link)
    }

    @Test
    fun deniedAuthStopsWithoutReconnect() = runTest {
        val rig = ControlRig(this)
        rig.authenticator.respond = { AuthResult.Denied }

        rig.session.start(SHOW_PAIRING)
        runCurrent()

        assertEquals(ControlLink.Denied, rig.session.state.value.link)
        assertTrue(rig.transport.sockets.isEmpty())

        step(60_000)
        assertEquals(1, rig.authenticator.calls.size)
        assertTrue(rig.transport.sockets.isEmpty())
    }

    @Test
    fun offlineAuthRetriesWithLinkPolicyBackoff() = runTest {
        val rig = ControlRig(this)
        rig.authenticator.respond = { call ->
            if (call == 1) AuthResult.Offline else AuthResult.Ok("token-$call", RemoteRole.Control)
        }

        rig.session.start(SHOW_PAIRING)
        runCurrent()
        assertEquals(ControlLink.Offline, rig.session.state.value.link)
        assertTrue(rig.transport.sockets.isEmpty())

        step(499)
        assertEquals(1, rig.authenticator.calls.size)
        step(1)
        assertEquals(listOf(0.0, 500.0), rig.authTimes())
        assertEquals(1, rig.transport.sockets.size)

        rig.socket.open()
        runCurrent()
        assertEquals(ControlLink.Online, rig.session.state.value.link)
    }

    @Test
    fun encodeThrowReturnsFalseSendsNothingAndDoesNotSpendSeq() = runTest {
        val rig = online()

        val badMarker = RemoteCommand.SetEntryOverrides(
            entryId = "entry-1",
            overrides = overridesWith(markers = listOf(MarkerDto(name = "Hit", positionMs = 0L, action = "Bogus"))),
        )
        val badFade = RemoteCommand.SetEntryOverrides(
            entryId = "entry-1",
            overrides = overridesWith(fadeIn = FadeDto(durationMs = 100L, curve = "Bogus")),
        )

        assertFalse(rig.session.send(badMarker))
        assertFalse(rig.session.send(badFade))
        assertTrue(rig.socket.sentTexts.isEmpty())

        assertTrue(rig.session.send(RemoteCommand.Play))
        assertEquals(listOf(1L), rig.socket.frames().map { it.getValue("seq").jsonPrimitive.long })
        assertEquals(listOf("play"), rig.socket.commandTypes())
    }

    @Test
    fun stopClosesSocketGoesIdleKeepsParticlesAndStopsReconnect() = runTest {
        val rig = online()
        rig.socket.text(controlFixture("snapshot.json"))
        runCurrent()
        val before = rig.session.state.value.transport
        val sentCount = rig.socket.sentTexts.size

        rig.session.stop()
        runCurrent()

        assertTrue(rig.socket.closed)
        assertEquals(ControlLink.Idle, rig.session.state.value.link)
        assertEquals(before, rig.session.state.value.transport)
        assertEquals("66666666-6666-6666-6666-666666666666", rig.session.state.value.show?.activeId)

        rig.socket.text(controlFixture("delta-transport.json"))
        runCurrent()
        step(60_000)

        assertEquals(before, rig.session.state.value.transport)
        assertEquals(sentCount, rig.socket.sentTexts.size)
        assertEquals(1, rig.authenticator.calls.size)
        assertEquals(1, rig.transport.sockets.size)
    }

    @Test
    fun startWithNullPairingGoesIdleWithoutAuth() = runTest {
        val rig = ControlRig(this)

        rig.session.start(null)
        runCurrent()

        assertEquals(ControlLink.Idle, rig.session.state.value.link)
        assertEquals(0, rig.authenticator.calls.size)
        assertTrue(rig.transport.sockets.isEmpty())
    }

    @Test
    fun rePairingWithADifferentPairingBumpsThePairingEpoch() = runTest {
        val rig = online()
        assertEquals(0L, rig.session.state.value.pairingEpoch)

        rig.authenticator.respond = { AuthResult.Denied }
        rig.session.start(OTHER_PAIRING)
        runCurrent()

        assertEquals(ControlLink.Denied, rig.session.state.value.link)
        assertEquals(null, rig.session.state.value.role)
        assertEquals(1L, rig.session.state.value.pairingEpoch)
    }

    @Test
    fun restartingWithTheIdenticalPairingKeepsThePairingEpoch() = runTest {
        val rig = online()
        assertEquals(0L, rig.session.state.value.pairingEpoch)

        rig.session.start(SHOW_PAIRING)
        runCurrent()

        assertEquals(2, rig.authenticator.calls.size)
        assertEquals(RemoteRole.Control, rig.session.state.value.role)
        assertEquals(0L, rig.session.state.value.pairingEpoch)
    }

    @Test
    fun forgettingBumpsThePairingEpochAndRePairingKeepsIt() = runTest {
        val rig = online()

        rig.session.start(null)
        runCurrent()

        assertEquals(ControlLink.Idle, rig.session.state.value.link)
        assertEquals(1L, rig.session.state.value.pairingEpoch)

        rig.authenticator.respond = { AuthResult.Denied }
        rig.session.start(OTHER_PAIRING)
        runCurrent()

        assertEquals(ControlLink.Denied, rig.session.state.value.link)
        assertEquals(1L, rig.session.state.value.pairingEpoch)
    }

    @Test
    fun stalePreviewPushDoesNotFireOnNewConnectionAfterSuspension() = runTest {
        val rig = ControlRig(this)
        rig.authenticator.respond = { AuthResult.Ok("token-$it", RemoteRole.Control) }
        val gate = CompletableDeferred<Unit>()
        rig.previewSuspend = { call -> if (call == 1) gate.await() }

        rig.session.start(SHOW_PAIRING)
        runCurrent()
        val firstSocket = rig.socket
        firstSocket.open()
        runCurrent()
        assertEquals(ControlLink.Online, rig.session.state.value.link)

        firstSocket.text(controlFixture("snapshot.json"))
        runCurrent()
        assertEquals(1, rig.previewCalls)
        assertTrue(firstSocket.sentTexts.isEmpty())

        rig.session.stop()
        runCurrent()
        assertTrue(firstSocket.closed)

        rig.session.start(OTHER_PAIRING)
        runCurrent()
        val secondSocket = rig.socket
        assertEquals(OTHER_PAIRING, secondSocket.pairing)
        secondSocket.open()
        runCurrent()
        assertEquals(ControlLink.Online, rig.session.state.value.link)

        rig.preview = PreviewSettings(muted = false, gainPct = 100.0)
        secondSocket.text(controlFixture("snapshot.json"))
        runCurrent()
        assertEquals(2, rig.previewCalls)
        assertEquals(listOf("set_preview_gain", "set_preview_muted"), secondSocket.commandTypes())
        assertEquals(listOf(0.0), secondSocket.frames().take(1).map { it.command().getValue("gain_db").jsonPrimitive.double })
        assertEquals(listOf(1L, 2L), secondSocket.frames().map { it.getValue("seq").jsonPrimitive.long })

        gate.complete(Unit)
        runCurrent()

        assertTrue(firstSocket.sentTexts.isEmpty())
        assertEquals(listOf("set_preview_gain", "set_preview_muted"), secondSocket.commandTypes())
        assertEquals(listOf(0.0), secondSocket.frames().take(1).map { it.command().getValue("gain_db").jsonPrimitive.double })
        assertEquals(listOf(false), secondSocket.frames().drop(1).map { it.command().getValue("muted").jsonPrimitive.boolean })
        assertEquals(listOf(1L, 2L), secondSocket.frames().map { it.getValue("seq").jsonPrimitive.long })
    }

    @Test
    fun stopJobJoinsHaltBeforeOwnerScopeCancelled() = runTest {
        val ownerJob = Job()
        val owner = CoroutineScope(StandardTestDispatcher(testScheduler) + ownerJob)
        val clock = TestClock(testScheduler)
        val authenticator = FakeAuthenticator(clock)
        authenticator.respond = { AuthResult.Ok("token-$it", RemoteRole.Control) }
        val transport = FakeControlTransport()
        val session = ControlSession(owner, authenticator, transport, FakeStore()) { PreviewSettings() }

        session.start(SHOW_PAIRING)
        runCurrent()
        val socket = transport.sockets.last()
        socket.open()
        runCurrent()
        assertEquals(ControlLink.Online, session.state.value.link)
        assertFalse(socket.closed)

        val stopped: Any? = session.stop()
        val stopJob = stopped as? Job ?: error("stop() must return the halt Job so the owner can join it before cancelling its scope")
        stopJob.join()
        ownerJob.cancel()
        runCurrent()

        assertTrue(socket.closed)
        assertEquals(ControlLink.Idle, session.state.value.link)
    }

    @Test
    fun pausedDeltaKeepsPositionAndDeckWindowInputs() = runTest {
        val rig = online()
        val deckJson =
            """{"entryId":"e1","trackId":"t-gospodin","displayName":"Господин","color":null,"endAction":"Pause","duration":"00:02:45","cueIn":"00:00:00","cueOut":null,"grid":null,"markers":[],"backing":null}"""
        val snapshot =
            """{"event":"snapshot","show":{"version":1,"state":{}},"transport":{"version":1,"state":{"status":"Playing","current":$deckJson,"next":null,"faulted":[]}},"queue":{"version":1,"state":{"items":[]}},"mixer":{"version":1,"state":{"masterGainDb":0,"muted":false}}}"""
        val position = """{"event":"position","deck":$deckJson,"filePositionMs":101000,"remainingMs":64000}"""
        val pausedDelta =
            """{"event":"delta","partition":"transport","version":2,"state":{"status":"Paused","current":$deckJson,"next":null,"faulted":[]}}"""

        rig.socket.text(snapshot)
        runCurrent()
        var state = rig.session.state.value
        assertEquals("Playing", state.transport?.status)
        assertEquals(165_000L, state.transport?.current?.durationMs)
        assertEquals(0L, state.transport?.current?.cueInMs)
        assertEquals(null, state.transport?.current?.cueOutMs)

        rig.socket.text(position)
        runCurrent()
        state = rig.session.state.value
        assertEquals(101_000L, state.positionMs)
        assertEquals(64_000L, state.remainingMs)

        rig.socket.text(pausedDelta)
        runCurrent()
        state = rig.session.state.value
        assertEquals("Paused", state.transport?.status)
        assertEquals(101_000L, state.positionMs)
        assertEquals(64_000L, state.remainingMs)
        assertEquals(165_000L, state.transport?.current?.durationMs)
        assertEquals(0L, state.transport?.current?.cueInMs)
        assertEquals(null, state.transport?.current?.cueOutMs)

        rig.socket.text(position)
        runCurrent()
        state = rig.session.state.value
        assertEquals("Paused", state.transport?.status)
        assertEquals(101_000L, state.positionMs)
        assertEquals(64_000L, state.remainingMs)
    }

    @Test
    fun positionFramesFeedCadenceStatsAndReopenResetsThem() = runTest {
        var now = 0L
        val clock = TestClock(testScheduler)
        val authenticator = FakeAuthenticator(clock)
        authenticator.respond = { AuthResult.Ok("token-$it", RemoteRole.Control) }
        val transport = FakeControlTransport()
        val session = ControlSession(backgroundScope, authenticator, transport, FakeStore(), clockMs = { now }) {
            PreviewSettings(muted = true, gainPct = 50.0)
        }

        session.start(SHOW_PAIRING)
        runCurrent()
        transport.sockets.last().open()
        runCurrent()

        now = 1_000L
        transport.sockets.last().text(controlFixture("position.json"))
        runCurrent()
        assertEquals(1_000L, session.state.value.lastFrameAtMs)
        assertEquals(null, session.state.value.positionGapAvgMs)

        now = 1_100L
        transport.sockets.last().text(controlFixture("position.json"))
        runCurrent()
        now = 1_350L
        transport.sockets.last().text(controlFixture("position.json"))
        runCurrent()
        assertEquals(1_350L, session.state.value.lastFrameAtMs)
        assertEquals(1_350L, session.state.value.lastPositionAtMs)
        assertEquals(175.0, session.state.value.positionGapAvgMs)
        assertEquals(250L, session.state.value.positionGapMaxMs)

        now = 5_000L
        transport.sockets.last().text(controlFixture("lufs.json"))
        runCurrent()
        assertEquals(5_000L, session.state.value.lastFrameAtMs)
        assertEquals(1_350L, session.state.value.lastPositionAtMs)
        assertEquals(175.0, session.state.value.positionGapAvgMs)
        assertEquals(250L, session.state.value.positionGapMaxMs)

        session.start(SHOW_PAIRING)
        runCurrent()
        transport.sockets.last().open()
        runCurrent()
        assertEquals(null, session.state.value.lastFrameAtMs)
        assertEquals(null, session.state.value.lastPositionAtMs)
        assertEquals(null, session.state.value.positionGapAvgMs)
        assertEquals(null, session.state.value.positionGapMaxMs)
    }
}
