package aria.monitor.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.put
import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertIs
import kotlin.test.assertNull
import kotlin.test.assertFailsWith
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

        assertEquals(2, frame.show.projects.size)
        val project = frame.show.projects[0]
        assertEquals("66666666-6666-6666-6666-666666666666", project.id)
        assertEquals("Main", project.name)
        assertEquals(3, project.entries.size)
        assertEquals(NormalizeSettings(enabled = false, targetLufs = -14.0), project.settings)
        assertEquals(NumberingMode.All, project.numbering)

        val other = frame.show.projects[1]
        assertEquals("12121212-1212-1212-1212-121212121212", other.id)
        assertEquals("Second", other.name)
        assertEquals(0, other.entries.size)
        assertEquals(NormalizeSettings(enabled = null, targetLufs = null), other.settings)
        assertNull(other.numbering)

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
        assertEquals(MarkerDto(name = "Bridge", positionMs = 60_000L, action = "Pause", fadeMs = 400L), overrides.markers?.get(1))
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

        assertEquals(
            MixerState(
                masterGainDb = -3.5,
                muted = false,
                global = GlobalNormalize(enabled = true, targetLufs = -16.0),
                globalNumbering = NumberingMode.Off,
            ),
            frame.mixer,
        )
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
        assertNull(frame.state.global)
        assertNull(frame.state.globalNumbering)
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
        assertEquals(0.5f, frame.peakLeft)
        assertEquals(0.25f, frame.peakRight)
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
        val minimal = assertIs<ControlFrame.Snapshot>(
            ControlCodec.decode(
                """{"event":"snapshot","show":{"state":{"projects":[{"id":"p1","name":"P","entries":[]}]}},"transport":{"state":{}},"queue":{"state":{}},"mixer":{"state":{}}}""",
            ),
        )
        assertNull(minimal.show.projects[0].settings)
        assertNull(minimal.mixer.global)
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

    private fun numberingSnapshot(settings: String?, global: String?): ControlFrame.Snapshot {
        val settingsJson = settings?.let { ",\"settings\":$it" } ?: ""
        val globalJson = global?.let { ",\"global\":$it" } ?: ""
        return assertIs<ControlFrame.Snapshot>(
            ControlCodec.decode(
                """{"event":"snapshot","show":{"state":{"activeId":"p1","projects":[{"id":"p1","name":"P","entries":[]$settingsJson}]}},"transport":{"state":{}},"queue":{"state":{}},"mixer":{"state":{"masterGainDb":-1.0$globalJson}}}""",
            ),
        )
    }

    @Test
    fun regeneratedFixtureNumberingDecodesAndInheritsGlobalOff() {
        val frame = assertIs<ControlFrame.Snapshot>(ControlCodec.decode(fixture("snapshot.json")))

        assertEquals(NumberingMode.All, frame.show.projects[0].numbering)
        assertNull(frame.show.projects[1].numbering)
        assertEquals(NumberingMode.Off, frame.mixer.globalNumbering)
        assertEquals(
            NumberingMode.All,
            effectiveNumbering(frame.show.projects[0].numbering, frame.mixer.globalNumbering),
        )
        assertEquals(
            NumberingMode.Off,
            effectiveNumbering(frame.show.projects[1].numbering, frame.mixer.globalNumbering),
        )
    }

    @Test
    fun numberingDecodesProjectModes() {
        for ((wire, expected) in listOf(
            "All" to NumberingMode.All,
            "TracksOnly" to NumberingMode.TracksOnly,
            "Off" to NumberingMode.Off,
        )) {
            val frame = numberingSnapshot(settings = """{"numbering":"$wire"}""", global = null)
            assertEquals(expected, frame.show.projects[0].numbering, wire)
            assertEquals(expected, effectiveNumbering(frame.show.projects[0].numbering, frame.mixer.globalNumbering), wire)
        }
    }

    @Test
    fun numberingNullAndUnknownFallThroughToGlobal() {
        val nullProject = numberingSnapshot(settings = """{"numbering":null}""", global = """{"numbering":"All"}""")
        assertNull(nullProject.show.projects[0].numbering)
        assertEquals(NumberingMode.All, nullProject.mixer.globalNumbering)
        assertEquals(
            NumberingMode.All,
            effectiveNumbering(nullProject.show.projects[0].numbering, nullProject.mixer.globalNumbering),
        )

        val unknownProject = numberingSnapshot(settings = """{"numbering":"Bogus"}""", global = """{"numbering":"Off"}""")
        assertNull(unknownProject.show.projects[0].numbering)
        assertEquals(
            NumberingMode.Off,
            effectiveNumbering(unknownProject.show.projects[0].numbering, unknownProject.mixer.globalNumbering),
        )

        val unknownSolo = numberingSnapshot(settings = """{"numbering":"Bogus"}""", global = null)
        assertNull(unknownSolo.show.projects[0].numbering)
        assertEquals(
            NumberingMode.TracksOnly,
            effectiveNumbering(unknownSolo.show.projects[0].numbering, unknownSolo.mixer.globalNumbering),
        )
    }

    @Test
    fun numberingLegacyCountNotesFallback() {
        val legacyAll = numberingSnapshot(settings = """{"countNotesInNumbering":true}""", global = """{"numbering":"Off"}""")
        assertEquals(NumberingMode.All, legacyAll.show.projects[0].numbering)

        val legacyInherit = numberingSnapshot(settings = """{"countNotesInNumbering":false}""", global = """{"numbering":"Off"}""")
        assertNull(legacyInherit.show.projects[0].numbering)
        assertEquals(
            NumberingMode.Off,
            effectiveNumbering(legacyInherit.show.projects[0].numbering, legacyInherit.mixer.globalNumbering),
        )

        val newWinsOverLegacyTrue = numberingSnapshot(settings = """{"numbering":"Off","countNotesInNumbering":true}""", global = null)
        assertEquals(NumberingMode.Off, newWinsOverLegacyTrue.show.projects[0].numbering)

        val newWinsOverLegacyFalse = numberingSnapshot(settings = """{"numbering":"All","countNotesInNumbering":false}""", global = null)
        assertEquals(NumberingMode.All, newWinsOverLegacyFalse.show.projects[0].numbering)
    }

    @Test
    fun numberingAbsentSettingsAndGlobalVariants() {
        val noSettings = numberingSnapshot(settings = null, global = null)
        assertNull(noSettings.show.projects[0].settings)
        assertNull(noSettings.show.projects[0].numbering)
        assertNull(noSettings.mixer.globalNumbering)

        val globalWithoutNumbering = numberingSnapshot(settings = null, global = """{"normalizeEnabled":true}""")
        assertNull(globalWithoutNumbering.mixer.globalNumbering)

        val globalUnknown = numberingSnapshot(settings = null, global = """{"numbering":"Bogus"}""")
        assertNull(globalUnknown.mixer.globalNumbering)
    }

    @Test
    fun effectiveNumberingPrefersProjectThenGlobalThenTracksOnly() {
        assertEquals(NumberingMode.All, effectiveNumbering(NumberingMode.All, NumberingMode.Off))
        assertEquals(NumberingMode.Off, effectiveNumbering(NumberingMode.Off, NumberingMode.All))
        assertEquals(NumberingMode.TracksOnly, effectiveNumbering(NumberingMode.TracksOnly, NumberingMode.All))
        assertEquals(NumberingMode.All, effectiveNumbering(null, NumberingMode.All))
        assertEquals(NumberingMode.Off, effectiveNumbering(null, NumberingMode.Off))
        assertEquals(NumberingMode.TracksOnly, effectiveNumbering(null, NumberingMode.TracksOnly))
        assertEquals(NumberingMode.TracksOnly, effectiveNumbering(null, null))
    }

    @Test
    fun deltaMixerDecodesGlobalNumbering() {
        val frame = assertIs<ControlFrame.MixerUpdated>(
            ControlCodec.decode(
                """{"event":"delta","partition":"mixer","version":1,"state":{"masterGainDb":-3.0,"global":{"numbering":"All"}}}""",
            ),
        )

        assertEquals(NumberingMode.All, frame.state.globalNumbering)
    }

    private fun encodedCommand(command: RemoteCommand): JsonObject =
        assertIs<JsonObject>(
            Json.parseToJsonElement(ControlCodec.encode("client-1", 7L, command)).jsonObject["command"],
        )

    @Test
    fun encodeWrapsClientSeqAndCommand() {
        assertEquals(
            """{"client":"c","seq":1,"command":{"type":"play"}}""",
            ControlCodec.encode("c", 1L, RemoteCommand.Play),
        )
        val frame = Json.parseToJsonElement(ControlCodec.encode("client-1", 7L, RemoteCommand.Pause)).jsonObject
        assertEquals(JsonPrimitive("client-1"), frame["client"])
        assertEquals(JsonPrimitive(7L), frame["seq"])
    }

    @Test
    fun encodeParameterlessCommands() {
        val cases = listOf(
            RemoteCommand.Play to "play",
            RemoteCommand.Pause to "pause",
            RemoteCommand.Stop to "stop",
            RemoteCommand.Next to "next",
            RemoteCommand.Replay to "replay",
            RemoteCommand.Panic to "panic",
            RemoteCommand.ClearQueue to "clear_queue",
        )
        for ((command, type) in cases) {
            assertEquals(buildJsonObject { put("type", type) }, encodedCommand(command), type)
        }
    }

    @Test
    fun encodeSeekTo() {
        assertEquals(
            buildJsonObject {
                put("type", "seek_to")
                put("position_ms", 12_345L)
            },
            encodedCommand(RemoteCommand.SeekTo(positionMs = 12_345L)),
        )
    }

    @Test
    fun encodeTrackGrid() {
        assertEquals(
            buildJsonObject {
                put("type", "set_track_grid")
                put("track", "t1")
                put("bpm", 120.0)
                put("beats_per_bar", 4)
                put("first_beat_ms", 500L)
            },
            encodedCommand(RemoteCommand.SetTrackGrid(trackId = "t1", grid = BeatGridDto(bpm = 120.0, beatsPerBar = 4, firstBeatMs = 500L))),
        )
        assertEquals(
            buildJsonObject {
                put("type", "set_track_grid")
                put("track", "t1")
                put("bpm", 118.5)
                put("beats_per_bar", 3)
                put("first_beat_ms", 0L)
            },
            encodedCommand(RemoteCommand.SetTrackGrid(trackId = "t1", grid = BeatGridDto(bpm = 118.5, beatsPerBar = 3, firstBeatMs = null))),
        )
        assertEquals(
            buildJsonObject {
                put("type", "set_track_grid")
                put("track", "t1")
                put("bpm", JsonNull)
            },
            encodedCommand(RemoteCommand.SetTrackGrid(trackId = "t1", grid = null)),
        )
    }

    @Test
    fun encodeSetDefaultEndAction() {
        assertEquals(
            buildJsonObject {
                put("type", "set_default_end_action")
                put("end_action", "Pause")
            },
            encodedCommand(RemoteCommand.SetDefaultEndAction(endAction = "Pause")),
        )
    }

    @Test
    fun encodeQueueCommands() {
        assertEquals(
            buildJsonObject {
                put("type", "remove_from_queue")
                put("index", 2)
            },
            encodedCommand(RemoteCommand.RemoveFromQueue(index = 2)),
        )
        assertEquals(
            buildJsonObject {
                put("type", "move_queue_item")
                put("from", 1)
                put("to", 3)
            },
            encodedCommand(RemoteCommand.MoveQueueItem(from = 1, to = 3)),
        )
    }

    @Test
    fun encodeProjectCommands() {
        assertEquals(
            buildJsonObject {
                put("type", "create_project")
                put("name", "Основная")
            },
            encodedCommand(RemoteCommand.CreateProject(name = "Основная")),
        )
        assertEquals(
            buildJsonObject {
                put("type", "rename_project")
                put("id", "p1")
                put("name", "Новая")
            },
            encodedCommand(RemoteCommand.RenameProject(id = "p1", name = "Новая")),
        )
        assertEquals(
            buildJsonObject {
                put("type", "delete_project")
                put("id", "p1")
            },
            encodedCommand(RemoteCommand.DeleteProject(id = "p1")),
        )
        assertEquals(
            buildJsonObject {
                put("type", "set_active_project")
                put("id", "p1")
            },
            encodedCommand(RemoteCommand.SetActiveProject(id = "p1")),
        )
    }

    @Test
    fun encodeEntryCommands() {
        assertEquals(
            buildJsonObject {
                put("type", "add_entry")
                put("project", "p1")
                put("track", "t1")
            },
            encodedCommand(RemoteCommand.AddEntry(projectId = "p1", trackId = "t1")),
        )
        assertEquals(
            buildJsonObject {
                put("type", "move_entry")
                put("entry", "e1")
                put("new_index", 2)
            },
            encodedCommand(RemoteCommand.MoveEntry(entryId = "e1", newIndex = 2)),
        )
        assertEquals(
            buildJsonObject {
                put("type", "remove_entry")
                put("entry", "e1")
            },
            encodedCommand(RemoteCommand.RemoveEntry(entryId = "e1")),
        )
        assertEquals(
            buildJsonObject {
                put("type", "jump_to")
                put("entry", "e1")
            },
            encodedCommand(RemoteCommand.JumpTo(entryId = "e1")),
        )
        assertEquals(
            buildJsonObject {
                put("type", "play_track")
                put("track", "t1")
            },
            encodedCommand(RemoteCommand.PlayTrack(trackId = "t1")),
        )
    }

    @Test
    fun encodeScriptCommands() {
        assertEquals(
            buildJsonObject {
                put("type", "create_script")
                put("name", "Вечер")
            },
            encodedCommand(RemoteCommand.CreateScript(name = "Вечер")),
        )
        assertEquals(
            buildJsonObject {
                put("type", "rename_script")
                put("id", "s1")
                put("name", "Ночной")
            },
            encodedCommand(RemoteCommand.RenameScript(id = "s1", name = "Ночной")),
        )
        assertEquals(
            buildJsonObject {
                put("type", "delete_script")
                put("id", "s1")
            },
            encodedCommand(RemoteCommand.DeleteScript(id = "s1")),
        )
        assertEquals(
            buildJsonObject {
                put("type", "add_script_line")
                put("script", "s1")
                put("at_ms", 60_000L)
                put("text", "фанфары")
                put("mentions", buildJsonArray {
                    add(JsonPrimitive("t1"))
                    add(JsonPrimitive("t2"))
                })
            },
            encodedCommand(
                RemoteCommand.AddScriptLine(scriptId = "s1", atMs = 60_000L, text = "фанфары", mentions = listOf("t1", "t2")),
            ),
        )
        assertEquals(
            buildJsonObject {
                put("type", "update_script_line")
                put("script", "s1")
                put("line", "l1")
                put("at_ms", 61_000L)
                put("text", "тишина")
                put("mentions", buildJsonArray { add(JsonPrimitive("t1")) })
            },
            encodedCommand(
                RemoteCommand.UpdateScriptLine(scriptId = "s1", lineId = "l1", atMs = 61_000L, text = "тишина", mentions = listOf("t1")),
            ),
        )
        assertEquals(
            buildJsonObject {
                put("type", "remove_script_line")
                put("script", "s1")
                put("line", "l1")
            },
            encodedCommand(RemoteCommand.RemoveScriptLine(scriptId = "s1", lineId = "l1")),
        )
    }

    @Test
    fun encodeMixerCommands() {
        assertEquals(
            buildJsonObject {
                put("type", "set_master_gain")
                put("gain_db", -3.5)
            },
            encodedCommand(RemoteCommand.SetMasterGain(gainDb = -3.5)),
        )
        assertEquals(
            buildJsonObject {
                put("type", "set_muted")
                put("muted", true)
            },
            encodedCommand(RemoteCommand.SetMuted(muted = true)),
        )
        assertEquals(
            buildJsonObject {
                put("type", "set_preview_gain")
                put("gain_db", -6.0)
            },
            encodedCommand(RemoteCommand.SetPreviewGain(gainDb = -6.0)),
        )
        assertEquals(
            buildJsonObject {
                put("type", "set_preview_muted")
                put("muted", false)
            },
            encodedCommand(RemoteCommand.SetPreviewMuted(muted = false)),
        )
    }

    @Test
    fun encodeNormalizeCommands() {
        assertEquals(
            buildJsonObject {
                put("type", "set_normalize_settings")
                put("project", "p1")
                put("enabled", true)
                put("target_lufs", -14.0)
            },
            encodedCommand(RemoteCommand.SetNormalizeSettings(projectId = "p1", enabled = true, targetLufs = -14.0)),
        )
        assertEquals(
            buildJsonObject {
                put("type", "set_normalize_settings")
                put("project", "p1")
                put("enabled", JsonNull)
                put("target_lufs", JsonNull)
            },
            encodedCommand(RemoteCommand.SetNormalizeSettings(projectId = "p1", enabled = null, targetLufs = null)),
        )
        assertEquals(
            """{"client":"c","seq":1,"command":{"type":"set_normalize_settings","project":"p1","enabled":null,"target_lufs":null}}""",
            ControlCodec.encode("c", 1L, RemoteCommand.SetNormalizeSettings(projectId = "p1", enabled = null, targetLufs = null)),
        )
        assertEquals(
            buildJsonObject {
                put("type", "normalize_project")
                put("playlist", "p1")
            },
            encodedCommand(RemoteCommand.NormalizeProject(projectId = "p1")),
        )
    }

    private fun overrides(
        name: String? = null,
        color: String? = null,
        note: String? = null,
        gainDb: Double? = null,
        endAction: String? = null,
        fadeIn: FadeDto? = null,
        fadeOut: FadeDto? = null,
        cueInMs: Long? = null,
        cueOutMs: Long? = null,
        markers: List<MarkerDto>? = null,
        backingTrackId: String? = null,
    ): ProjectOverrides = ProjectOverrides(
        name = name,
        color = color,
        note = note,
        gainDb = gainDb,
        endAction = endAction,
        fadeIn = fadeIn,
        fadeOut = fadeOut,
        cueInMs = cueInMs,
        cueOutMs = cueOutMs,
        markers = markers,
        backingTrackId = backingTrackId,
    )

    @Test
    fun encodeOverridesWithMarkersAndFades() {
        val command = RemoteCommand.SetEntryOverrides(
            entryId = "e1",
            overrides = overrides(
                name = "Буря",
                color = "#ff0000",
                note = "громче",
                gainDb = -2.5,
                endAction = "Pause",
                fadeIn = FadeDto(durationMs = 500L, curve = "Linear"),
                fadeOut = FadeDto(durationMs = 2_000L, curve = "SCurve"),
                cueInMs = 1_250L,
                cueOutMs = 170_000L,
                markers = listOf(MarkerDto(name = "гром", positionMs = 30_000L, action = "Pause", fadeMs = 400L)),
                backingTrackId = "t2",
            ),
        )
        assertEquals(
            buildJsonObject {
                put("type", "set_entry_overrides")
                put("entry", "e1")
                put("overrides", buildJsonObject {
                    put("name", "Буря")
                    put("color", "#ff0000")
                    put("note", "громче")
                    put("gain_db", -2.5)
                    put("end_action", "Pause")
                    put("in_ticks", 5_000_000L)
                    put("in_curve", 0)
                    put("out_ticks", 20_000_000L)
                    put("out_curve", 3)
                    put("cue_in_ticks", 12_500_000L)
                    put("cue_out_ticks", 1_700_000_000L)
                    put("markers", buildJsonArray {
                        add(buildJsonObject {
                            put("name", "гром")
                            put("position_ticks", 300_000_000L)
                            put("action", 0)
                            put("fade_ticks", 4_000_000L)
                        })
                    })
                    put("backing", "t2")
                })
            },
            encodedCommand(command),
        )
        assertTrue(
            ControlCodec.encode("c", 1L, command).contains("""{"name":"гром","position_ticks":300000000,"action":0,"fade_ticks":4000000}"""),
        )
    }

    @Test
    fun encodeMarkerActionOrdinals() {
        val cases = mapOf(
            "Pause" to 0,
            "None" to 1,
            "RepeatFromPrevious" to 2,
            "Restart" to 3,
        )
        for ((action, ordinal) in cases) {
            val command = RemoteCommand.SetEntryOverrides(
                entryId = "e1",
                overrides = overrides(markers = listOf(MarkerDto(name = "m", positionMs = 1_000L, action = action))),
            )
            assertEquals(
                buildJsonObject {
                    put("type", "set_entry_overrides")
                    put("entry", "e1")
                    put("overrides", buildJsonObject {
                        put("markers", buildJsonArray {
                            add(buildJsonObject {
                                put("name", "m")
                                put("position_ticks", 10_000_000L)
                                put("action", ordinal)
                            })
                        })
                    })
                },
                encodedCommand(command),
                action,
            )
        }
    }

    @Test
    fun encodeFadeCurveOrdinals() {
        val cases = mapOf(
            "Linear" to 0,
            "Logarithmic" to 1,
            "Exponential" to 2,
            "SCurve" to 3,
        )
        for ((curve, ordinal) in cases) {
            val command = RemoteCommand.SetEntryOverrides(
                entryId = "e1",
                overrides = overrides(
                    fadeIn = FadeDto(durationMs = 100L, curve = curve),
                    fadeOut = FadeDto(durationMs = 200L, curve = curve),
                ),
            )
            assertEquals(
                buildJsonObject {
                    put("type", "set_entry_overrides")
                    put("entry", "e1")
                    put("overrides", buildJsonObject {
                        put("in_ticks", 1_000_000L)
                        put("in_curve", ordinal)
                        put("out_ticks", 2_000_000L)
                        put("out_curve", ordinal)
                    })
                },
                encodedCommand(command),
                curve,
            )
        }
    }

    @Test
    fun encodeUnknownMarkerActionThrows() {
        val command = RemoteCommand.SetEntryOverrides(
            entryId = "e1",
            overrides = overrides(markers = listOf(MarkerDto(name = "m", positionMs = 1_000L, action = "Bounce"))),
        )
        val error = assertFailsWith<IllegalArgumentException> { ControlCodec.encode("c", 1L, command) }
        assertTrue(error.message.orEmpty().contains("Bounce"))
    }

    @Test
    fun encodeUnknownFadeCurveThrows() {
        val fadeInCommand = RemoteCommand.SetEntryOverrides(
            entryId = "e1",
            overrides = overrides(fadeIn = FadeDto(durationMs = 100L, curve = "Wobbly")),
        )
        val fadeInError = assertFailsWith<IllegalArgumentException> { ControlCodec.encode("c", 1L, fadeInCommand) }
        assertTrue(fadeInError.message.orEmpty().contains("Wobbly"))
        val fadeOutCommand = RemoteCommand.SetEntryOverrides(
            entryId = "e1",
            overrides = overrides(fadeOut = FadeDto(durationMs = 100L, curve = "Wobbly")),
        )
        val fadeOutError = assertFailsWith<IllegalArgumentException> { ControlCodec.encode("c", 1L, fadeOutCommand) }
        assertTrue(fadeOutError.message.orEmpty().contains("Wobbly"))
    }

    @Test
    fun encodeOverridesOmitsNullFields() {
        assertEquals(
            buildJsonObject {
                put("type", "set_entry_overrides")
                put("entry", "e1")
                put("overrides", buildJsonObject { put("name", "Тишина") })
            },
            encodedCommand(RemoteCommand.SetEntryOverrides(entryId = "e1", overrides = overrides(name = "Тишина"))),
        )
        assertEquals(
            buildJsonObject {
                put("type", "set_entry_overrides")
                put("entry", "e1")
                put("overrides", buildJsonObject {
                    put("markers", buildJsonArray {})
                })
            },
            encodedCommand(RemoteCommand.SetEntryOverrides(entryId = "e1", overrides = overrides(markers = emptyList()))),
        )
    }

    @Test
    fun encodeNullOverridesOmitsOverridesKey() {
        assertEquals(
            buildJsonObject {
                put("type", "set_entry_overrides")
                put("entry", "e1")
            },
            encodedCommand(RemoteCommand.SetEntryOverrides(entryId = "e1", overrides = null)),
        )
    }
}
