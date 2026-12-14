package aria.monitor.core

import kotlin.test.Test
import kotlin.test.assertEquals

class SignalQualityTest {
    @Test
    fun monitorOfflineAndConnectingHaveNoSignal() {
        assertEquals(0, monitorSignalLevel(LinkState.Offline, null))
        assertEquals(0, monitorSignalLevel(LinkState.Offline, 1_000))
        assertEquals(0, monitorSignalLevel(LinkState.Connecting, null))
        assertEquals(0, monitorSignalLevel(LinkState.Connecting, 1_000))
    }

    @Test
    fun monitorSyncingIsWeak() {
        assertEquals(1, monitorSignalLevel(LinkState.Syncing, null))
        assertEquals(1, monitorSignalLevel(LinkState.Syncing, 30_000))
    }

    @Test
    fun monitorLockedWithoutUncertaintyIsWeak() {
        assertEquals(1, monitorSignalLevel(LinkState.Locked, null))
    }

    @Test
    fun monitorLockedThresholdsFollowUncertainty() {
        assertEquals(4, monitorSignalLevel(LinkState.Locked, 0))
        assertEquals(4, monitorSignalLevel(LinkState.Locked, 2_000))
        assertEquals(3, monitorSignalLevel(LinkState.Locked, 2_001))
        assertEquals(3, monitorSignalLevel(LinkState.Locked, 5_000))
        assertEquals(2, monitorSignalLevel(LinkState.Locked, 5_001))
        assertEquals(2, monitorSignalLevel(LinkState.Locked, 19_999))
    }

    private fun control(
        link: ControlLink = ControlLink.Online,
        streamActive: Boolean = true,
        msSinceLastFrame: Long? = 100,
        msSincePositionFrame: Long? = 100,
        avgGapMs: Double? = 100.0,
        maxGapMs: Long? = 150,
    ) = controlSignalLevel(
        ControlSignalInput(
            link = link,
            streamActive = streamActive,
            msSinceLastFrame = msSinceLastFrame,
            avgGapMs = avgGapMs,
            maxGapMs = maxGapMs,
            msSincePositionFrame = msSincePositionFrame,
        ),
    )

    @Test
    fun controlNonOnlineLinksHaveNoSignal() {
        assertEquals(0, control(link = ControlLink.Idle))
        assertEquals(0, control(link = ControlLink.Connecting))
        assertEquals(0, control(link = ControlLink.Offline))
        assertEquals(0, control(link = ControlLink.ListenOnly))
        assertEquals(0, control(link = ControlLink.Denied))
    }

    @Test
    fun controlSteadyCadenceIsExcellent() {
        assertEquals(4, control())
        assertEquals(4, control(avgGapMs = 140.0, maxGapMs = 350))
    }

    @Test
    fun controlModerateJitterIsGood() {
        assertEquals(3, control(avgGapMs = 220.0, maxGapMs = 700))
    }

    @Test
    fun controlHeavyJitterIsMedium() {
        assertEquals(2, control(avgGapMs = 200.0, maxGapMs = 900))
        assertEquals(2, control(avgGapMs = 450.0, maxGapMs = 1_500))
    }

    @Test
    fun controlBrokenCadenceIsWeak() {
        assertEquals(1, control(avgGapMs = 900.0, maxGapMs = 4_000))
    }

    @Test
    fun controlFreshStreamWithoutCadenceIsGood() {
        assertEquals(3, control(avgGapMs = null, maxGapMs = null, msSinceLastFrame = 1_500, msSincePositionFrame = 1_500))
        assertEquals(3, control(avgGapMs = null, maxGapMs = null, msSinceLastFrame = 1_999, msSincePositionFrame = 1_999))
    }

    @Test
    fun controlStreamSilenceDegradesLevel() {
        assertEquals(3, control(msSinceLastFrame = 1_000, msSincePositionFrame = 1_000))
        assertEquals(2, control(msSinceLastFrame = 2_500, msSincePositionFrame = 2_500))
        assertEquals(1, control(msSinceLastFrame = 10_000, msSincePositionFrame = 10_000))
    }

    @Test
    fun controlIdleSilenceIsNormal() {
        assertEquals(2, control(streamActive = false, avgGapMs = null, maxGapMs = null, msSinceLastFrame = 60_000))
        assertEquals(3, control(streamActive = false, avgGapMs = null, maxGapMs = null, msSinceLastFrame = 500))
        assertEquals(2, control(streamActive = false, avgGapMs = null, maxGapMs = null, msSinceLastFrame = null))
    }

    @Test
    fun controlIdleKeepsLastKnownCadence() {
        assertEquals(4, control(streamActive = false, msSinceLastFrame = 5_000))
        assertEquals(2, control(streamActive = false, avgGapMs = 200.0, maxGapMs = 900, msSinceLastFrame = 5_000))
    }

    @Test
    fun controlPositionStallDegradesDespiteOtherFramesArriving() {
        assertEquals(2, control(msSinceLastFrame = 100, msSincePositionFrame = 2_500))
        assertEquals(1, control(msSinceLastFrame = 100, msSincePositionFrame = 10_000))
    }

    @Test
    fun controlPausedWithPositionFlowingStaysExcellent() {
        assertEquals(4, control(msSinceLastFrame = 100, msSincePositionFrame = 100))
    }

    @Test
    fun controlStreamWithoutAnyPositionFrameDegrades() {
        assertEquals(2, control(avgGapMs = null, maxGapMs = null, msSinceLastFrame = 100, msSincePositionFrame = null))
        assertEquals(1, control(msSinceLastFrame = 100, msSincePositionFrame = 60_000))
    }

    @Test
    fun controlReconnectDropsCadenceUntilRebuilt() {
        assertEquals(3, control(avgGapMs = null, maxGapMs = null, msSinceLastFrame = 300, msSincePositionFrame = 300))
    }
}
