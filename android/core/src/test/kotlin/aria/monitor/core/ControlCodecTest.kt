package aria.monitor.core

import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertIs
import kotlin.test.assertNull
import kotlin.test.assertTrue

private fun fixture(name: String): String = File("../../tests/fixtures/control/$name").readText()

class ControlCodecTest {
    @Test
    fun snapshotDecodesAllParticles() {
        val frame = assertIs<ControlFrame.Snapshot>(ControlCodec.decode(fixture("snapshot.json")))

        assertEquals("66666666-6666-6666-6666-666666666666", frame.show.activeId)
        assertEquals(false, frame.show.locked)
        assertEquals("Pause", frame.show.defaultEndAction)
        assertEquals(ShowClockState(elapsedMs = 3_723_000L, running = true), frame.show.clock)

        assertEquals(1, frame.show.projects.size)
        val project = frame.show.projects[0]
        assertEquals("66666666-6666-6666-6666-666666666666", project.id)
        assertEquals("Main", project.name)
        assertEquals(3, project.entries.size)

        val first = assertIs<EntryContent.Track>(project.entries[0].content)
        assertEquals("11111111-1111-1111-1111-111111111111", first.trackId)
        val overrides = first.overrides ?: error("overrides missing")
        assertEquals("Opening (edit)", overrides.name)
        assertEquals("#3a7bd5", overrides.color)
        assertEquals("проверить уровни", overrides.note)
        assertEquals(-2.5, overrides.gainDb)
        assertEquals("Pause", overrides.endAction)
        assertEquals(FadeDto(durationMs = 500L, curve = "Linear"), overrides.fadeIn)
        assertEquals(FadeDto(durationMs = 2_000L, curve = "SCurve"), overrides.fadeOut)
        assertEquals(1_250L, overrides.cueInMs)
        assertEquals(170_000L, overrides.cueOutMs)
        assertEquals("22222222-2222-2222-2222-222222222222", overrides.backingTrackId)
        assertEquals(4, overrides.markers?.size)
        assertEquals(MarkerDto(name = "Intro", positionMs = 0L, action = "Restart"), overrides.markers?.get(0))
        assertEquals(MarkerDto(name = "Finale", positionMs = 150_000L, action = "RepeatFromPrevious"), overrides.markers?.get(2))

        val second = assertIs<EntryContent.Track>(project.entries[1].content)
        assertEquals("33333333-3333-3333-3333-333333333333", second.trackId)
        assertNull(second.overrides)

        val note = assertIs<EntryContent.Note>(project.entries[2].content)
        assertEquals("Антракт — проверить пульт", note.text)

        assertEquals(2, frame.show.scripts.size)
        val evening = frame.show.scripts[0]
        assertEquals("Вечер", evening.name)
        assertEquals(3, evening.lines.size)
        assertEquals(0L, evening.lines[0].atElapsedMs)
        assertEquals(emptyList(), evening.lines[0].mentions)
        assertEquals(600_000L, evening.lines[1].atElapsedMs)
        assertEquals("звучат фанфары", evening.lines[1].text)
        assertEquals(listOf("11111111-1111-1111-1111-111111111111"), evening.lines[1].mentions)
        assertEquals(
            listOf("11111111-1111-1111-1111-111111111111", "33333333-3333-3333-3333-333333333333"),
            evening.lines[2].mentions,
        )
        assertEquals(0, frame.show.scripts[1].lines.size)

        assertEquals(4, frame.show.trackDigest.size)
        assertEquals("Opening", frame.show.trackDigest[0].displayName)
        assertEquals(BeatGridDto(bpm = 120.0, beatsPerBar = 4, firstBeatMs = 500L), frame.show.trackDigest[0].grid)
        assertNull(frame.show.trackDigest[1].grid)
        assertEquals(118.5, frame.show.trackDigest[2].grid?.bpm)
        assertEquals(3, frame.show.trackDigest[2].grid?.beatsPerBar)

        assertEquals("Playing", frame.transport.status)
        val current = frame.transport.current ?: error("current missing")
        assertEquals("77777777-7777-7777-7777-777777777777", current.entryId)
        assertEquals("Opening", current.displayName)
        assertEquals("Pause", current.endAction)
        assertEquals(180_000L, current.durationMs)
        assertEquals(1_250L, current.cueInMs)
        assertEquals(170_000L, current.cueOutMs)
        assertEquals(500L, current.grid?.firstBeatMs)
        assertEquals(4, current.markers.size)
        assertEquals("22222222-2222-2222-2222-222222222222", current.backingTrackId)
        val next = frame.transport.next ?: error("next missing")
        assertEquals("Next song", next.displayName)
        assertNull(next.cueOutMs)
        assertNull(next.grid)
        assertEquals(
            listOf("44444444-4444-4444-4444-444444444444", "55555555-5555-5555-5555-555555555555"),
            frame.transport.faulted,
        )

        assertEquals(3, frame.queue.items.size)
        assertEquals(
            QueueItem(entryId = null, trackId = "33333333-3333-3333-3333-333333333333", displayName = "Next song", color = null),
            frame.queue.items[1],
        )

        assertEquals(MixerState(masterGainDb = -3.5, muted = false), frame.mixer)
    }

    @Test
    fun deltaTransportReplacesTransport() {
        val frame = assertIs<ControlFrame.TransportUpdated>(ControlCodec.decode(fixture("delta-transport.json")))

        assertEquals("Paused", frame.state.status)
        assertEquals("Opening", frame.state.current?.displayName)
        assertEquals(2, frame.state.faulted.size)
    }

    @Test
    fun deltaQueueReplacesQueue() {
        val frame = assertIs<ControlFrame.QueueUpdated>(ControlCodec.decode(fixture("delta-queue.json")))

        assertEquals(3, frame.state.items.size)
        assertEquals("Next song", frame.state.items[1].displayName)
        assertNull(frame.state.items[1].entryId)
    }

    @Test
    fun deltaShowReplacesShow() {
        val frame = assertIs<ControlFrame.ShowUpdated>(ControlCodec.decode(fixture("delta-show.json")))

        assertEquals(true, frame.state.locked)
        assertEquals(3_724_000L, frame.state.clock.elapsedMs)
        assertEquals(3, frame.state.scripts[0].lines.size)
        assertEquals(2, frame.state.scripts[0].lines[2].mentions.size)
    }

    @Test
    fun deltaMixerReplacesMixer() {
        val frame = assertIs<ControlFrame.MixerUpdated>(ControlCodec.decode(fixture("delta-mixer.json")))

        assertEquals(MixerState(masterGainDb = -6.0, muted = true), frame.state)
    }

    @Test
    fun positionFrameDecodes() {
        val frame = assertIs<ControlFrame.Position>(ControlCodec.decode(fixture("position.json")))

        assertEquals(13_595L, frame.filePositionMs)
        assertEquals(156_405L, frame.remainingMs)
    }

    @Test
    fun lufsFrameDecodes() {
        val frame = assertIs<ControlFrame.Lufs>(ControlCodec.decode(fixture("lufs.json")))

        assertEquals(-14.2, frame.momentary)
    }

    @Test
    fun ackFrameDecodes() {
        assertEquals(ControlFrame.Ack(seq = 42L), ControlCodec.decode("""{"event":"ack","seq":42}"""))
    }

    @Test
    fun rejectedFrameDecodes() {
        assertEquals(
            ControlFrame.Rejected(seq = 7L, reason = "locked"),
            ControlCodec.decode("""{"event":"rejected","seq":7,"reason":"locked"}"""),
        )
        assertEquals(
            ControlFrame.Rejected(seq = 7L, reason = null),
            ControlCodec.decode("""{"event":"rejected","seq":7}"""),
        )
    }

    @Test
    fun garbageDecodesToNull() {
        assertNull(ControlCodec.decode("not json"))
        assertNull(ControlCodec.decode(""))
        assertNull(ControlCodec.decode("{}"))
        assertNull(ControlCodec.decode("""{"event":"nope"}"""))
        assertNull(ControlCodec.decode("""{"seq":1}"""))
        assertNull(ControlCodec.decode("""{"event":"delta","partition":"nope","state":{}}"""))
    }

    @Test
    fun missingOptionalFieldsDoNotCrash() {
        assertEquals(ControlFrame.Lufs(momentary = null), ControlCodec.decode("""{"event":"lufs"}"""))
        assertEquals(
            ControlFrame.Position(filePositionMs = null, remainingMs = null),
            ControlCodec.decode("""{"event":"position"}"""),
        )
        assertEquals(
            ControlFrame.MixerUpdated(state = MixerState(masterGainDb = -1.5, muted = false)),
            ControlCodec.decode("""{"event":"delta","partition":"mixer","version":1,"state":{"masterGainDb":-1.5}}"""),
        )
        assertTrue(ControlCodec.decode("""{"event":"snapshot","show":{"state":{}},"transport":{"state":{}},"queue":{"state":{}},"mixer":{"state":{}}}""") is ControlFrame.Snapshot)
    }

    @Test
    fun deltaWithoutStateDecodesToNull() {
        assertNull(ControlCodec.decode("""{"event":"delta","partition":"show","version":1}"""))
        assertNull(ControlCodec.decode("""{"event":"delta","partition":"transport","version":1}"""))
        assertNull(ControlCodec.decode("""{"event":"delta","partition":"queue","version":1}"""))
        assertNull(ControlCodec.decode("""{"event":"delta","partition":"mixer","version":1}"""))
    }

    @Test
    fun snapshotMissingParticleDecodesToNull() {
        assertNull(ControlCodec.decode("""{"event":"snapshot","show":{"state":{}},"transport":{"state":{}},"queue":{"state":{}}}"""))
        assertNull(ControlCodec.decode("""{"event":"snapshot","show":{"state":{}},"transport":{"state":{}},"queue":{"state":{}},"mixer":{}}"""))
        assertNull(ControlCodec.decode("""{"event":"snapshot","show":{"state":{}},"transport":{"state":{}},"queue":{"state":{}},"mixer":{"version":1}}"""))
    }

    @Test
    fun ackAndRejectedWithoutSeqDecodeToNull() {
        assertNull(ControlCodec.decode("""{"event":"ack"}"""))
        assertNull(ControlCodec.decode("""{"event":"rejected","reason":"locked"}"""))
    }
}
