package aria.monitor.app

import aria.monitor.core.MonitorSocket
import mockwebserver3.MockResponse
import mockwebserver3.MockWebServer
import okhttp3.OkHttpClient
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import kotlin.test.AfterTest
import kotlin.test.BeforeTest
import kotlin.test.Test
import kotlin.test.assertEquals

class OkHttpControlTransportTest {
    private val server = MockWebServer()
    private val transport = OkHttpControlTransport(OkHttpClient())
    private val sockets = mutableListOf<MonitorSocket>()

    @BeforeTest
    fun start() = server.start()

    @AfterTest
    fun stop() {
        sockets.forEach { it.close() }
        server.close()
    }

    private fun open(listener: RecordingListener, token: String = "tok"): MonitorSocket =
        transport.open(server.pairing(), token, listener).also { sockets += it }

    private fun upgrade(onMessage: (String) -> Unit = {}): MockResponse =
        MockResponse.Builder().webSocketUpgrade(object : WebSocketListener() {
            override fun onMessage(webSocket: WebSocket, text: String) = onMessage(text)

            override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
                webSocket.close(code, null)
            }
        }).build()

    @Test
    fun upgradeRequestTargetsControlSocketWithTheToken() {
        server.enqueue(upgrade())
        val listener = RecordingListener()

        open(listener, token = "a b&c=d")
        assertEquals("open", listener.next())

        val url = server.nextRequest().url
        assertEquals("/ws", url.encodedPath)
        assertEquals("a b&c=d", url.queryParameter("token"))
    }

    @Test
    fun unauthorizedUpgradeIsReportedAsUnauthorized() {
        server.enqueue(MockResponse.Builder().code(401).build())
        val listener = RecordingListener()

        open(listener)

        assertEquals("closed:true", listener.next())
    }
}
