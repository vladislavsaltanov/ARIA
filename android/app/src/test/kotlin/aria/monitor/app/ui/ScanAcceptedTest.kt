package aria.monitor.app.ui

import aria.monitor.core.PairingKind
import kotlin.test.Test
import kotlin.test.assertFalse
import kotlin.test.assertTrue

private const val MONITOR_LINK = "http://192.168.1.10:5000/monitor?id=abc&key=xyz"
private const val CONTROL_LINK = "http://192.168.1.10:5000/?id=abc&key=xyz"

class ScanAcceptedTest {
    @Test
    fun monitorModeAcceptsOnlyMonitorQr() {
        assertTrue(scanAccepted(PairingKind.Monitor, MONITOR_LINK))
        assertTrue(scanAccepted(PairingKind.Monitor, "  $MONITOR_LINK  "))
        assertFalse(scanAccepted(PairingKind.Monitor, CONTROL_LINK))
    }

    @Test
    fun controlModeAcceptsOnlyControlQr() {
        assertTrue(scanAccepted(PairingKind.Control, CONTROL_LINK))
        assertTrue(scanAccepted(PairingKind.Control, "\n$CONTROL_LINK\t"))
        assertFalse(scanAccepted(PairingKind.Control, MONITOR_LINK))
    }

    @Test
    fun bothModesRejectForeignAndTruncated() {
        for (mode in PairingKind.entries) {
            assertFalse(scanAccepted(mode, null))
            assertFalse(scanAccepted(mode, ""))
            assertFalse(scanAccepted(mode, "hello"))
            assertFalse(scanAccepted(mode, "https://example.com"))
            assertFalse(scanAccepted(mode, "http://192.168.1.10:5000/monitor?id=abc"))
            assertFalse(scanAccepted(mode, "http://192.168.1.10:5000/?id=abc&key="))
        }
    }
}
