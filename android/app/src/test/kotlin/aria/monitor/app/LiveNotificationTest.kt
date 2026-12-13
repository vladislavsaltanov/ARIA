package aria.monitor.app

import aria.monitor.R
import aria.monitor.app.ui.LinkStatus
import aria.monitor.app.ui.StageColors
import aria.monitor.app.ui.controlSignalBars
import aria.monitor.app.ui.headerSignalBars
import aria.monitor.app.ui.lufsDisplay
import android.app.Notification
import androidx.compose.ui.graphics.toArgb
import aria.monitor.core.ControlLink
import aria.monitor.core.ControlState
import aria.monitor.core.DeckContent
import aria.monitor.core.DeckTimeline
import aria.monitor.core.Levels
import aria.monitor.core.LinkState
import aria.monitor.core.NextTimeline
import aria.monitor.core.RemoteCommand
import aria.monitor.core.ServerMessage
import aria.monitor.core.SessionState
import aria.monitor.core.TransportState
import aria.monitor.core.VoiceTimeline
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

private const val RATE = 48000.0

private fun voice(playing: Boolean = true, endFrame: Long? = 9_600_000L) = VoiceTimeline(
    id = 1,
    epoch = 1,
    track = "track-1",
    kind = "backing",
    fallback = false,
    gainDb = 0.0,
    anchorUs = 0L,
    anchorFrame = 0L,
    playing = playing,
    endFrame = endFrame,
    fade = null,
)

private fun timeline(title: String? = "Господин", voices: List<VoiceTimeline> = listOf(voice())) =
    ServerMessage.Timeline(
        seq = 1,
        rate = RATE,
        voices = voices,
        grid = null,
        deck = DeckTimeline(status = "Playing", title = title, next = null),
        test = null,
    )

private fun sessionState(link: LinkState = LinkState.Locked, tl: ServerMessage.Timeline? = timeline()) = SessionState(
    link = link,
    uncertaintyUs = 2_400,
    timeline = tl,
    levels = Levels(0.0, true, 0.0, true),
    trimMs = 0,
    outputOk = true,
    testClick = false,
    kicked = false,
    needsPairing = false,
    name = "",
)

class LiveNotificationTest {
    @Test
    fun monitorTickCarriesTrackPositionAndProgress() {
        val tick = monitorTick(sessionState(), hostNowUs = 101_000_000.0)

        assertEquals(LinkStatus.Locked("2,4"), tick.status)
        assertEquals("Господин", tick.live.trackTitle)
        assertEquals(101_000L, tick.live.elapsedMs)
        assertEquals(200_000, tick.live.progressTotalMs)
        assertEquals(101_000, tick.live.progressMs)
    }

    @Test
    fun monitorTickWithoutTimelineFallsBack() {
        val tick = monitorTick(sessionState(tl = null), hostNowUs = 101_000_000.0)

        assertNull(tick.live.trackTitle)
        assertNull(tick.live.elapsedMs)
        assertEquals(1, tick.live.progressTotalMs)
        assertEquals(0, tick.live.progressMs)
    }

    @Test
    fun monitorTickWithoutHostClockFallsBack() {
        val tick = monitorTick(sessionState(), hostNowUs = null)

        assertNull(tick.live.elapsedMs)
        assertEquals(1, tick.live.progressTotalMs)
        assertEquals(0, tick.live.progressMs)
    }

    @Test
    fun monitorTickPositionClampsToTrackEnd() {
        val tick = monitorTick(sessionState(), hostNowUs = 500_000_000.0)

        assertEquals(200_000, tick.live.progressMs)
        assertEquals(200_000L, tick.live.elapsedMs)
    }

    @Test
    fun monitorTickPausedVoiceKeepsAnchorPosition() {
        val tl = timeline(voices = listOf(voice(playing = false, endFrame = 9_600_000L)))
        val state = sessionState(tl = tl).copy(timeline = tl)
        val paused = state.copy(
            timeline = tl.copy(
                voices = listOf(
                    VoiceTimeline(
                        id = 1, epoch = 1, track = "track-1", kind = "backing", fallback = false,
                        gainDb = 0.0, anchorUs = 0L, anchorFrame = 4_800_000L, playing = false,
                        endFrame = 9_600_000L, fade = null,
                    ),
                ),
            ),
        )

        val tick = monitorTick(paused, hostNowUs = 300_000_000.0)

        assertEquals(100_000L, tick.live.elapsedMs)
    }

    @Test
    fun monitorTickUntitledDeckKeepsPositionWithoutTitle() {
        val tick = monitorTick(sessionState(tl = timeline(title = null)), hostNowUs = 65_000_000.0)

        assertNull(tick.live.trackTitle)
        assertEquals(65_000L, tick.live.elapsedMs)
    }

    private fun deck(
        name: String,
        durationMs: Long? = 200_000L,
        cueOutMs: Long? = null,
        cueInMs: Long? = null,
    ) = DeckContent(
        entryId = "e1",
        trackId = "t1",
        displayName = name,
        color = null,
        endAction = "stop",
        durationMs = durationMs,
        cueInMs = cueInMs,
        cueOutMs = cueOutMs,
        grid = null,
        markers = emptyList(),
        backingTrackId = null,
    )

    private fun controlState(
        status: String? = "Playing",
        positionMs: Long? = 101_000L,
        current: DeckContent? = deck("Господин"),
        next: DeckContent? = deck("Финал"),
        link: ControlLink = ControlLink.Online,
        lufs: Double? = null,
    ) = ControlState(
        link = link,
        role = null,
        show = null,
        transport = status?.let { TransportState(status = it, current = current, next = next, faulted = emptyList()) },
        queue = emptyList(),
        mixer = null,
        positionMs = positionMs,
        remainingMs = 99_000L,
        lufs = lufs,
    )

    @Test
    fun controlContentPlaying() {
        val content = controlLiveContent(controlState())

        assertEquals("Играет · 1:41", content.title)
        assertEquals("Господин", content.currentTitle)
        assertEquals("Финал", content.nextTitle)
        assertEquals(200_000, content.progressTotalMs)
        assertEquals(101_000, content.progressMs)
        assertEquals("1:41", content.shortCriticalText)
        assertTrue(content.playing)
    }

    @Test
    fun controlContentPaused() {
        val content = controlLiveContent(controlState(status = "Paused"))

        assertEquals("Пауза · 1:41", content.title)
        assertEquals(false, content.playing)
        assertEquals("1:41", content.shortCriticalText)
    }

    @Test
    fun controlContentStoppedHasNoPosition() {
        val content = controlLiveContent(controlState(status = "Stopped", positionMs = null, current = null, next = null))

        assertEquals("Стоп", content.title)
        assertNull(content.shortCriticalText)
        assertEquals(1, content.progressTotalMs)
        assertEquals(0, content.progressMs)
    }

    @Test
    fun controlContentCueOutDefinesTrackWindow() {
        val content = controlLiveContent(controlState(current = deck("Господин", durationMs = 300_000L, cueOutMs = 180_000L)))

        assertEquals(180_000, content.progressTotalMs)
    }

    @Test
    fun controlContentPositionClampsToWindow() {
        val content = controlLiveContent(controlState(positionMs = 250_000L))

        assertEquals(200_000, content.progressMs)
    }

    @Test
    fun controlContentLufsTextMatchesSoundTab() {
        assertEquals("-12,3", controlLiveContent(controlState(lufs = -12.34)).lufsText)
        assertEquals(lufsDisplay(-12.34).first, controlLiveContent(controlState(lufs = -12.34)).lufsText)
        assertEquals(lufsDisplay(5.0).first, controlLiveContent(controlState(lufs = 5.0)).lufsText)
        assertNull(controlLiveContent(controlState()).lufsText)
    }

    @Test
    fun controlContentSignalLevelUsesEstimator() {
        val steady = controlState().copy(
            lastFrameAtMs = 0L,
            lastPositionAtMs = 0L,
            positionGapAvgMs = 100.0,
            positionGapMaxMs = 120L,
        )
        assertEquals(4, controlLiveContent(steady, nowMs = 100L).signalLevel)
        assertEquals(1, controlLiveContent(steady, nowMs = 10_000L).signalLevel)
        assertEquals(0, controlLiveContent(controlState(link = ControlLink.Offline)).signalLevel)
    }

    @Test
    fun controlContentCuePointMarksPlaybackStart() {
        assertEquals(5_000, controlLiveContent(controlState(current = deck("Господин", cueInMs = 5_000L))).progressPointMs)
        assertNull(controlLiveContent(controlState(current = deck("Господин", cueInMs = 0L))).progressPointMs)
        assertNull(controlLiveContent(controlState(current = deck("Господин", cueInMs = 200_000L))).progressPointMs)
        assertNull(controlLiveContent(controlState(current = deck("Господин", cueInMs = 250_000L))).progressPointMs)
        assertNull(controlLiveContent(controlState()).progressPointMs)
    }

    @Test
    fun promotedStyleUsesAppAmberSegmentAndCustomTracker() {
        val spec = promotedStyleSpec()

        assertEquals(0xFFE5A63B.toInt(), spec.segmentColorArgb)
        assertEquals(StageColors.Signal.toArgb(), spec.segmentColorArgb)
        assertEquals(0xFFFFFFFF.toInt(), spec.pointColorArgb)
        assertEquals(R.drawable.ic_progress_tracker, spec.trackerIconRes)
        assertEquals(Notification.VISIBILITY_PUBLIC, spec.visibility)
        assertEquals(Notification.VISIBILITY_PUBLIC, liveNotificationVisibility())
    }

    @Test
    fun monitorTickCarriesSignalBars() {
        assertEquals(3, monitorTick(sessionState(), hostNowUs = null).signalBars)
        assertEquals(0, monitorTick(sessionState(link = LinkState.Offline), hostNowUs = null).signalBars)
        assertEquals(1, monitorTick(sessionState(link = LinkState.Syncing), hostNowUs = null).signalBars)
    }

    @Test
    fun controlNotificationGateRequiresControlRoleAndNoMonitor() {
        assertTrue(controlNotificationActive(ControlLink.Online, aria.monitor.core.RemoteRole.Control, monitorActive = false, liveEnabled = true))
        assertTrue(controlNotificationActive(ControlLink.Connecting, aria.monitor.core.RemoteRole.Control, monitorActive = false, liveEnabled = true))
        assertEquals(false, controlNotificationActive(ControlLink.Online, aria.monitor.core.RemoteRole.Control, monitorActive = true, liveEnabled = true))
        assertEquals(false, controlNotificationActive(ControlLink.ListenOnly, aria.monitor.core.RemoteRole.Listen, monitorActive = false, liveEnabled = true))
        assertEquals(false, controlNotificationActive(ControlLink.ListenOnly, aria.monitor.core.RemoteRole.Listen, monitorActive = true, liveEnabled = true))
        assertEquals(false, controlNotificationActive(ControlLink.Idle, aria.monitor.core.RemoteRole.Control, monitorActive = false, liveEnabled = true))
        assertEquals(false, controlNotificationActive(ControlLink.Online, null, monitorActive = false, liveEnabled = true))
        assertEquals(false, controlNotificationActive(ControlLink.Denied, null, monitorActive = false, liveEnabled = true))
        assertEquals(false, controlNotificationActive(ControlLink.Online, aria.monitor.core.RemoteRole.Control, monitorActive = false, liveEnabled = false))
    }

    @Test
    fun livePresentationGateCombinesToggleSdkAndPermission() {
        assertTrue(livePresentationAllowed(sdkInt = 36, canPostPromoted = true, liveEnabled = true))
        assertEquals(false, livePresentationAllowed(sdkInt = 36, canPostPromoted = true, liveEnabled = false))
        assertEquals(false, livePresentationAllowed(sdkInt = 35, canPostPromoted = true, liveEnabled = true))
        assertEquals(false, livePresentationAllowed(sdkInt = 36, canPostPromoted = false, liveEnabled = true))
    }

    @Test
    fun liveChannelsUseDefaultImportanceOnVersionedIds() {
        assertEquals("monitor_v2", MONITOR_CHANNEL)
        assertEquals("control_v2", CONTROL_CHANNEL)
        assertEquals(android.app.NotificationManager.IMPORTANCE_DEFAULT, MONITOR_CHANNEL_IMPORTANCE)
        assertEquals(android.app.NotificationManager.IMPORTANCE_DEFAULT, CONTROL_CHANNEL_IMPORTANCE)
    }

    @Test
    fun headerSignalBarsFollowActiveContext() {
        assertEquals(3, headerSignalBars(monitoringTab = true, monitoringWanted = true, controlBars = 4, monitorBars = 3))
        assertEquals(4, headerSignalBars(monitoringTab = true, monitoringWanted = false, controlBars = 4, monitorBars = 3))
        assertEquals(4, headerSignalBars(monitoringTab = false, monitoringWanted = true, controlBars = 4, monitorBars = 3))
        assertEquals(4, headerSignalBars(monitoringTab = false, monitoringWanted = false, controlBars = 4, monitorBars = 3))
        assertEquals(0, headerSignalBars(monitoringTab = true, monitoringWanted = true, controlBars = 4, monitorBars = 0))
    }

    @Test
    fun controlToggleCommandDependsOnStatus() {
        assertEquals(RemoteCommand.Pause, controlToggleCommand("Playing"))
        assertEquals(RemoteCommand.Play, controlToggleCommand("Paused"))
        assertEquals(RemoteCommand.Play, controlToggleCommand("Stopped"))
        assertEquals(RemoteCommand.Play, controlToggleCommand(null))
    }

    @Test
    fun controlSignalBarsDegradeWithSilenceWhilePlaying() {
        val state = controlState().copy(
            lastFrameAtMs = 0L,
            lastPositionAtMs = 0L,
            positionGapAvgMs = 100.0,
            positionGapMaxMs = 120L,
        )

        assertEquals(4, controlSignalBars(state, nowMs = 100L))
        assertEquals(2, controlSignalBars(state, nowMs = 2_500L))
        assertEquals(1, controlSignalBars(state, nowMs = 10_000L))
        assertEquals(0, controlSignalBars(state.copy(link = ControlLink.Offline), nowMs = 100L))
    }

    @Test
    fun controlSignalBarsDegradeOnPositionStallDespiteFreshOtherFrames() {
        val state = controlState().copy(
            lastFrameAtMs = 9_900L,
            lastPositionAtMs = 0L,
            positionGapAvgMs = 100.0,
            positionGapMaxMs = 120L,
        )

        assertEquals(1, controlSignalBars(state, nowMs = 10_000L))
    }

    @Test
    fun controlSignalBarsStayExcellentWhilePausedWithPositionFlowing() {
        val state = controlState(status = "Paused").copy(
            lastFrameAtMs = 9_900L,
            lastPositionAtMs = 9_900L,
            positionGapAvgMs = 100.0,
            positionGapMaxMs = 120L,
        )

        assertEquals(4, controlSignalBars(state, nowMs = 10_000L))
    }

    @Test
    fun controlActionIntentsTargetReceiverExplicitly() {
        val toggle = controlActionIntentSpec(CONTROL_ACTION_TOGGLE)
        val next = controlActionIntentSpec(CONTROL_ACTION_NEXT)

        assertEquals(ControlActionReceiver::class.java.name, toggle.targetClass)
        assertEquals(CONTROL_ACTION_TOGGLE, toggle.action)
        assertEquals(ControlActionReceiver::class.java.name, next.targetClass)
        assertEquals(CONTROL_ACTION_NEXT, next.action)
    }

    @Test
    fun controlSignalBarsKeepCadenceWhileStopped() {
        val state = controlState(status = "Stopped", positionMs = null, current = null, next = null)
            .copy(lastFrameAtMs = 0L, positionGapAvgMs = 100.0, positionGapMaxMs = 120L)

        assertEquals(4, controlSignalBars(state, nowMs = 60_000L))
    }

    @Test
    fun controlActionMapping() {
        assertEquals(RemoteCommand.Pause, controlCommandForAction(CONTROL_ACTION_TOGGLE, "Playing"))
        assertEquals(RemoteCommand.Next, controlCommandForAction(CONTROL_ACTION_NEXT, "Playing"))
        assertNull(controlCommandForAction("aria.monitor.action.OTHER", "Playing"))
        assertNull(controlCommandForAction(null, "Playing"))
    }
}
