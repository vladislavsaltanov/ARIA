package aria.monitor.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.put

data class BeatGridDto(val bpm: Double, val beatsPerBar: Int, val firstBeatMs: Long?)

data class MarkerDto(val name: String, val positionMs: Long, val action: String, val fadeMs: Long? = null)

data class FadeDto(val durationMs: Long, val curve: String)

data class DeckContent(
    val entryId: String?,
    val trackId: String,
    val displayName: String,
    val color: String?,
    val endAction: String,
    val durationMs: Long?,
    val cueInMs: Long?,
    val cueOutMs: Long?,
    val grid: BeatGridDto?,
    val markers: List<MarkerDto>,
    val backingTrackId: String?,
)

data class TransportState(
    val status: String,
    val current: DeckContent?,
    val next: DeckContent?,
    val faulted: List<String>,
)

data class QueueItem(
    val entryId: String?,
    val trackId: String,
    val displayName: String,
    val color: String?,
)

data class QueueState(val items: List<QueueItem>)

data class ShowClockState(val elapsedMs: Long, val running: Boolean)

sealed interface EntryContent {
    data class Track(val trackId: String, val overrides: ProjectOverrides?) : EntryContent
    data class Note(val text: String) : EntryContent
}

data class ProjectOverrides(
    val name: String?,
    val color: String?,
    val note: String?,
    val gainDb: Double?,
    val endAction: String?,
    val fadeIn: FadeDto?,
    val fadeOut: FadeDto?,
    val cueInMs: Long?,
    val cueOutMs: Long?,
    val markers: List<MarkerDto>?,
    val backingTrackId: String?,
)

data class ProjectEntry(val id: String, val content: EntryContent)

enum class NumberingMode {
    All,
    TracksOnly,
    Off,
}

fun effectiveNumbering(projectNumbering: NumberingMode?, globalNumbering: NumberingMode?): NumberingMode =
    projectNumbering ?: globalNumbering ?: NumberingMode.TracksOnly

data class NormalizeSettings(val enabled: Boolean?, val targetLufs: Double?)

data class GlobalNormalize(val enabled: Boolean?, val targetLufs: Double?)

data class Project(
    val id: String,
    val name: String,
    val entries: List<ProjectEntry>,
    val settings: NormalizeSettings? = null,
    val numbering: NumberingMode? = null,
)

data class ScriptLine(
    val id: String,
    val atElapsedMs: Long,
    val text: String,
    val mentions: List<String>,
)

data class Script(val id: String, val name: String, val lines: List<ScriptLine>)

data class TrackDigestEntry(val trackId: String, val displayName: String, val grid: BeatGridDto?)

data class ShowState(
    val projects: List<Project>,
    val activeId: String?,
    val locked: Boolean,
    val clock: ShowClockState,
    val scripts: List<Script>,
    val trackDigest: List<TrackDigestEntry>,
    val defaultEndAction: String,
)

data class MixerState(
    val masterGainDb: Double,
    val muted: Boolean,
    val global: GlobalNormalize? = null,
    val globalNumbering: NumberingMode? = null,
)

sealed interface ControlFrame {
    data class Snapshot(
        val show: ShowState,
        val transport: TransportState,
        val queue: QueueState,
        val mixer: MixerState,
    ) : ControlFrame

    data class TransportUpdated(val state: TransportState) : ControlFrame
    data class QueueUpdated(val state: QueueState) : ControlFrame
    data class ShowUpdated(val state: ShowState) : ControlFrame
    data class MixerUpdated(val state: MixerState) : ControlFrame
    data class Position(val filePositionMs: Long?, val remainingMs: Long?) : ControlFrame
    data class Lufs(val momentary: Double?, val peakLeft: Float? = null, val peakRight: Float? = null) : ControlFrame
    data class Ack(val seq: Long) : ControlFrame
    data class Rejected(val seq: Long, val reason: String?) : ControlFrame
}

sealed interface RemoteCommand {
    data object Play : RemoteCommand
    data object Pause : RemoteCommand
    data object Stop : RemoteCommand
    data object Next : RemoteCommand
    data object Replay : RemoteCommand
    data object Panic : RemoteCommand
    data object ClearQueue : RemoteCommand
    data class SeekTo(val positionMs: Long) : RemoteCommand
    data class JumpTo(val entryId: String) : RemoteCommand
    data class PlayTrack(val trackId: String) : RemoteCommand
    data class RemoveFromQueue(val index: Int) : RemoteCommand
    data class MoveQueueItem(val from: Int, val to: Int) : RemoteCommand
    data class CreateProject(val name: String) : RemoteCommand
    data class RenameProject(val id: String, val name: String) : RemoteCommand
    data class DeleteProject(val id: String) : RemoteCommand
    data class SetActiveProject(val id: String) : RemoteCommand
    data class AddEntry(val projectId: String, val trackId: String) : RemoteCommand
    data class MoveEntry(val entryId: String, val newIndex: Int) : RemoteCommand
    data class RemoveEntry(val entryId: String) : RemoteCommand
    data class SetEntryOverrides(val entryId: String, val overrides: ProjectOverrides?) : RemoteCommand
    data class SetMasterGain(val gainDb: Double) : RemoteCommand
    data class SetMuted(val muted: Boolean) : RemoteCommand
    data class SetPreviewGain(val gainDb: Double) : RemoteCommand
    data class SetPreviewMuted(val muted: Boolean) : RemoteCommand
    data class SetTrackGrid(val trackId: String, val grid: BeatGridDto?) : RemoteCommand
    data class SetDefaultEndAction(val endAction: String) : RemoteCommand
    data class CreateScript(val name: String) : RemoteCommand
    data class RenameScript(val id: String, val name: String) : RemoteCommand
    data class DeleteScript(val id: String) : RemoteCommand
    data class AddScriptLine(val scriptId: String, val atMs: Long, val text: String, val mentions: List<String>) : RemoteCommand
    data class UpdateScriptLine(val scriptId: String, val lineId: String, val atMs: Long, val text: String, val mentions: List<String>) : RemoteCommand
    data class RemoveScriptLine(val scriptId: String, val lineId: String) : RemoteCommand
    data class SetNormalizeSettings(val projectId: String, val enabled: Boolean?, val targetLufs: Double?) : RemoteCommand
    data class NormalizeProject(val projectId: String) : RemoteCommand
}

object ControlCodec {
    private val json = Json { ignoreUnknownKeys = true }

    private const val TICKS_PER_MS = 10_000L

    private val MARKER_ACTION_ORDINALS = mapOf(
        "Pause" to 0,
        "None" to 1,
        "RepeatFromPrevious" to 2,
        "Restart" to 3,
    )

    private val FADE_CURVE_ORDINALS = mapOf(
        "Linear" to 0,
        "Logarithmic" to 1,
        "Exponential" to 2,
        "SCurve" to 3,
    )

    fun encode(client: String, seq: Long, command: RemoteCommand): String =
        buildJsonObject {
            put("client", client)
            put("seq", seq)
            put("command", encodeCommand(command))
        }.toString()

    private fun encodeCommand(command: RemoteCommand): JsonObject =
        buildJsonObject {
            when (command) {
                RemoteCommand.Play -> put("type", "play")
                RemoteCommand.Pause -> put("type", "pause")
                RemoteCommand.Stop -> put("type", "stop")
                RemoteCommand.Next -> put("type", "next")
                RemoteCommand.Replay -> put("type", "replay")
                RemoteCommand.Panic -> put("type", "panic")
                RemoteCommand.ClearQueue -> put("type", "clear_queue")
                is RemoteCommand.SeekTo -> {
                    put("type", "seek_to")
                    put("position_ms", command.positionMs)
                }
                is RemoteCommand.JumpTo -> {
                    put("type", "jump_to")
                    put("entry", command.entryId)
                }
                is RemoteCommand.PlayTrack -> {
                    put("type", "play_track")
                    put("track", command.trackId)
                }
                is RemoteCommand.RemoveFromQueue -> {
                    put("type", "remove_from_queue")
                    put("index", command.index)
                }
                is RemoteCommand.MoveQueueItem -> {
                    put("type", "move_queue_item")
                    put("from", command.from)
                    put("to", command.to)
                }
                is RemoteCommand.CreateProject -> {
                    put("type", "create_project")
                    put("name", command.name)
                }
                is RemoteCommand.RenameProject -> {
                    put("type", "rename_project")
                    put("id", command.id)
                    put("name", command.name)
                }
                is RemoteCommand.DeleteProject -> {
                    put("type", "delete_project")
                    put("id", command.id)
                }
                is RemoteCommand.SetActiveProject -> {
                    put("type", "set_active_project")
                    put("id", command.id)
                }
                is RemoteCommand.AddEntry -> {
                    put("type", "add_entry")
                    put("project", command.projectId)
                    put("track", command.trackId)
                }
                is RemoteCommand.MoveEntry -> {
                    put("type", "move_entry")
                    put("entry", command.entryId)
                    put("new_index", command.newIndex)
                }
                is RemoteCommand.RemoveEntry -> {
                    put("type", "remove_entry")
                    put("entry", command.entryId)
                }
                is RemoteCommand.SetEntryOverrides -> {
                    put("type", "set_entry_overrides")
                    put("entry", command.entryId)
                    command.overrides?.let { put("overrides", encodeOverrides(it)) }
                }
                is RemoteCommand.SetMasterGain -> {
                    put("type", "set_master_gain")
                    put("gain_db", command.gainDb)
                }
                is RemoteCommand.SetMuted -> {
                    put("type", "set_muted")
                    put("muted", command.muted)
                }
                is RemoteCommand.SetPreviewGain -> {
                    put("type", "set_preview_gain")
                    put("gain_db", command.gainDb)
                }
                is RemoteCommand.SetPreviewMuted -> {
                    put("type", "set_preview_muted")
                    put("muted", command.muted)
                }
                is RemoteCommand.SetTrackGrid -> {
                    put("type", "set_track_grid")
                    put("track", command.trackId)
                    val grid = command.grid
                    if (grid == null) {
                        put("bpm", JsonNull)
                    } else {
                        put("bpm", grid.bpm)
                        put("beats_per_bar", grid.beatsPerBar)
                        put("first_beat_ms", grid.firstBeatMs ?: 0L)
                    }
                }
                is RemoteCommand.SetDefaultEndAction -> {
                    put("type", "set_default_end_action")
                    put("end_action", command.endAction)
                }
                is RemoteCommand.CreateScript -> {
                    put("type", "create_script")
                    put("name", command.name)
                }
                is RemoteCommand.RenameScript -> {
                    put("type", "rename_script")
                    put("id", command.id)
                    put("name", command.name)
                }
                is RemoteCommand.DeleteScript -> {
                    put("type", "delete_script")
                    put("id", command.id)
                }
                is RemoteCommand.AddScriptLine -> {
                    put("type", "add_script_line")
                    put("script", command.scriptId)
                    put("at_ms", command.atMs)
                    put("text", command.text)
                    put("mentions", buildJsonArray {
                        command.mentions.forEach { add(JsonPrimitive(it)) }
                    })
                }
                is RemoteCommand.UpdateScriptLine -> {
                    put("type", "update_script_line")
                    put("script", command.scriptId)
                    put("line", command.lineId)
                    put("at_ms", command.atMs)
                    put("text", command.text)
                    put("mentions", buildJsonArray {
                        command.mentions.forEach { add(JsonPrimitive(it)) }
                    })
                }
                is RemoteCommand.RemoveScriptLine -> {
                    put("type", "remove_script_line")
                    put("script", command.scriptId)
                    put("line", command.lineId)
                }
                is RemoteCommand.SetNormalizeSettings -> {
                    put("type", "set_normalize_settings")
                    put("project", command.projectId)
                    put("enabled", command.enabled)
                    put("target_lufs", command.targetLufs)
                }
                is RemoteCommand.NormalizeProject -> {
                    put("type", "normalize_project")
                    put("playlist", command.projectId)
                }
            }
        }

    private fun encodeOverrides(overrides: ProjectOverrides): JsonObject =
        buildJsonObject {
            overrides.name?.let { put("name", it) }
            overrides.color?.let { put("color", it) }
            overrides.note?.let { put("note", it) }
            overrides.gainDb?.let { put("gain_db", it) }
            overrides.endAction?.let { put("end_action", it) }
            overrides.fadeIn?.let {
                put("in_ticks", it.durationMs * TICKS_PER_MS)
                put("in_curve", requireNotNull(FADE_CURVE_ORDINALS[it.curve]) { "unknown fade curve: ${it.curve}" })
            }
            overrides.fadeOut?.let {
                put("out_ticks", it.durationMs * TICKS_PER_MS)
                put("out_curve", requireNotNull(FADE_CURVE_ORDINALS[it.curve]) { "unknown fade curve: ${it.curve}" })
            }
            overrides.cueInMs?.let { put("cue_in_ticks", it * TICKS_PER_MS) }
            overrides.cueOutMs?.let { put("cue_out_ticks", it * TICKS_PER_MS) }
            overrides.markers?.let { markers ->
                put("markers", buildJsonArray {
                    markers.forEach { marker ->
                        add(buildJsonObject {
                            put("name", marker.name)
                            put("position_ticks", marker.positionMs * TICKS_PER_MS)
                            put("action", requireNotNull(MARKER_ACTION_ORDINALS[marker.action]) { "unknown marker action: ${marker.action}" })
                            marker.fadeMs?.let { put("fade_ticks", it * TICKS_PER_MS) }
                        })
                    }
                })
            }
            overrides.backingTrackId?.let { put("backing", it) }
        }

    fun decode(text: String): ControlFrame? =
        try {
            val root = json.parseToJsonElement(text).jsonObject
            when (root.str("event")) {
                "snapshot" -> {
                    val show = decodeShow(particleState(root, "show"))
                    val transport = decodeTransport(particleState(root, "transport"))
                    val queue = decodeQueue(particleState(root, "queue"))
                    val mixer = decodeMixer(particleState(root, "mixer"))
                    if (show == null || transport == null || queue == null || mixer == null) {
                        null
                    } else {
                        ControlFrame.Snapshot(show = show, transport = transport, queue = queue, mixer = mixer)
                    }
                }
                "delta" -> decodeDelta(root)
                "position" -> ControlFrame.Position(
                    filePositionMs = root.lng("filePositionMs"),
                    remainingMs = root.lng("remainingMs"),
                )
                "lufs" -> ControlFrame.Lufs(
                    momentary = root.dbl("momentaryLufs"),
                    peakLeft = root.dbl("peakLeft")?.toFloat(),
                    peakRight = root.dbl("peakRight")?.toFloat(),
                )
                "ack" -> root.lng("seq")?.let { ControlFrame.Ack(seq = it) }
                "rejected" -> root.lng("seq")?.let { ControlFrame.Rejected(seq = it, reason = root.str("reason")) }
                else -> null
            }
        } catch (_: Exception) {
            null
        }

    private fun decodeDelta(root: JsonObject): ControlFrame? {
        val state = root.obj("state") ?: return null
        return when (root.str("partition")) {
            "show" -> decodeShow(state)?.let { ControlFrame.ShowUpdated(it) }
            "transport" -> decodeTransport(state)?.let { ControlFrame.TransportUpdated(it) }
            "queue" -> decodeQueue(state)?.let { ControlFrame.QueueUpdated(it) }
            "mixer" -> decodeMixer(state)?.let { ControlFrame.MixerUpdated(it) }
            else -> null
        }
    }

    private fun particleState(root: JsonObject, name: String): JsonObject? = root.obj(name)?.obj("state")

    private fun decodeShow(state: JsonObject?): ShowState? {
        if (state == null) return null
        val clock = state.obj("clock")
        return ShowState(
            projects = state.arr("projects").orEmpty().mapNotNull { (it as? JsonObject)?.let(::decodeProject) },
            activeId = state.str("activeId"),
            locked = state.bool("locked") ?: false,
            clock = ShowClockState(
                elapsedMs = clock?.str("elapsed")?.let(::parseDurationMs) ?: 0L,
                running = clock?.bool("running") ?: false,
            ),
            scripts = state.arr("scripts").orEmpty().mapNotNull { (it as? JsonObject)?.let(::decodeScript) },
            trackDigest = state.obj("trackDigest")?.arr("entries").orEmpty().mapNotNull { (it as? JsonObject)?.let(::decodeDigestEntry) },
            defaultEndAction = state.str("defaultEndAction") ?: "",
        )
    }

    private fun decodeProject(obj: JsonObject): Project = Project(
        id = obj.str("id") ?: "",
        name = obj.str("name") ?: "",
        entries = obj.arr("entries").orEmpty().mapNotNull { (it as? JsonObject)?.let(::decodeProjectEntry) },
        settings = obj.obj("settings")?.let {
            NormalizeSettings(enabled = it.bool("normalizeEnabled"), targetLufs = it.dbl("normalizeTargetLufs"))
        },
        numbering = decodeProjectNumbering(obj.obj("settings")),
    )

    private fun decodeProjectNumbering(settings: JsonObject?): NumberingMode? {
        if (settings == null) return null
        return decodeNumbering(settings.str("numbering"))
            ?: if (settings.bool("countNotesInNumbering") == true) NumberingMode.All else null
    }

    private fun decodeNumbering(value: String?): NumberingMode? =
        when (value) {
            "All" -> NumberingMode.All
            "TracksOnly" -> NumberingMode.TracksOnly
            "Off" -> NumberingMode.Off
            else -> null
        }

    private fun decodeProjectEntry(obj: JsonObject): ProjectEntry =
        ProjectEntry(id = obj.str("id") ?: "", content = decodeEntryContent(obj.obj("content")))

    private fun decodeEntryContent(content: JsonObject?): EntryContent =
        if (content?.str("kind") == "note") {
            EntryContent.Note(text = content.str("text") ?: "")
        } else {
            EntryContent.Track(
                trackId = content?.str("trackId") ?: "",
                overrides = content?.obj("overrides")?.let(::decodeOverrides),
            )
        }

    private fun decodeOverrides(obj: JsonObject): ProjectOverrides = ProjectOverrides(
        name = obj.str("name"),
        color = obj.str("color"),
        note = obj.str("note"),
        gainDb = obj.dbl("gainDb"),
        endAction = obj.str("endAction"),
        fadeIn = decodeFade(obj.obj("in")),
        fadeOut = decodeFade(obj.obj("out")),
        cueInMs = obj.str("cueIn")?.let(::parseDurationMs),
        cueOutMs = obj.str("cueOut")?.let(::parseDurationMs),
        markers = obj.arr("markers")?.mapNotNull { (it as? JsonObject)?.let(::decodeMarker) },
        backingTrackId = obj.str("backing"),
    )

    private fun decodeScript(obj: JsonObject): Script = Script(
        id = obj.str("id") ?: "",
        name = obj.str("name") ?: "",
        lines = obj.arr("lines").orEmpty().mapNotNull { (it as? JsonObject)?.let(::decodeScriptLine) },
    )

    private fun decodeScriptLine(obj: JsonObject): ScriptLine = ScriptLine(
        id = obj.str("id") ?: "",
        atElapsedMs = obj.str("atElapsed")?.let(::parseDurationMs) ?: 0L,
        text = obj.str("text") ?: "",
        mentions = obj.arr("mentions").orEmpty().mapNotNull { mention ->
            (mention as? JsonObject)?.str("track") ?: (mention as? JsonPrimitive)?.contentOrNull
        },
    )

    private fun decodeDigestEntry(obj: JsonObject): TrackDigestEntry = TrackDigestEntry(
        trackId = obj.str("track") ?: "",
        displayName = obj.str("displayName") ?: "",
        grid = decodeGrid(obj.obj("grid")),
    )

    private fun decodeTransport(state: JsonObject?): TransportState? {
        if (state == null) return null
        return TransportState(
            status = state.str("status") ?: "",
            current = decodeDeck(state.obj("current")),
            next = decodeDeck(state.obj("next")),
            faulted = state.arr("faulted").orEmpty().mapNotNull { (it as? JsonPrimitive)?.contentOrNull },
        )
    }

    private fun decodeDeck(obj: JsonObject?): DeckContent? = obj?.let {
        DeckContent(
            entryId = it.str("entryId"),
            trackId = it.str("trackId") ?: "",
            displayName = it.str("displayName") ?: "",
            color = it.str("color"),
            endAction = it.str("endAction") ?: "",
            durationMs = it.str("duration")?.let(::parseDurationMs),
            cueInMs = it.str("cueIn")?.let(::parseDurationMs),
            cueOutMs = it.str("cueOut")?.let(::parseDurationMs),
            grid = decodeGrid(it.obj("grid")),
            markers = it.arr("markers").orEmpty().mapNotNull { element -> (element as? JsonObject)?.let(::decodeMarker) },
            backingTrackId = it.str("backing"),
        )
    }

    private fun decodeQueue(state: JsonObject?): QueueState? {
        if (state == null) return null
        return QueueState(
            items = state.arr("items").orEmpty().mapNotNull { element ->
                (element as? JsonObject)?.let { item ->
                    QueueItem(
                        entryId = item.str("entryId"),
                        trackId = item.str("trackId") ?: "",
                        displayName = item.str("displayName") ?: "",
                        color = item.str("color"),
                    )
                }
            },
        )
    }

    private fun decodeMixer(state: JsonObject?): MixerState? = state?.let {
        MixerState(
            masterGainDb = it.dbl("masterGainDb") ?: 0.0,
            muted = it.bool("muted") ?: false,
            global = it.obj("global")?.let { global ->
                GlobalNormalize(enabled = global.bool("normalizeEnabled"), targetLufs = global.dbl("normalizeTargetLufs"))
            },
            globalNumbering = it.obj("global")?.let { global -> decodeNumbering(global.str("numbering")) },
        )
    }

    private fun decodeGrid(obj: JsonObject?): BeatGridDto? = obj?.let {
        BeatGridDto(
            bpm = it.dbl("bpm") ?: 0.0,
            beatsPerBar = it.lng("beatsPerBar")?.toInt() ?: 0,
            firstBeatMs = it.str("firstBeat")?.let(::parseDurationMs),
        )
    }

    private fun decodeMarker(obj: JsonObject): MarkerDto = MarkerDto(
        name = obj.str("name") ?: "",
        positionMs = obj.str("position")?.let(::parseDurationMs) ?: 0L,
        action = obj.str("action") ?: "",
        fadeMs = obj.str("fade")?.let(::parseDurationMs),
    )

    private fun decodeFade(obj: JsonObject?): FadeDto? = obj?.let {
        FadeDto(
            durationMs = it.str("duration")?.let(::parseDurationMs) ?: 0L,
            curve = it.str("curve") ?: "",
        )
    }
}

private fun JsonObject.str(name: String): String? = (this[name] as? JsonPrimitive)?.contentOrNull

private fun JsonObject.dbl(name: String): Double? = (this[name] as? JsonPrimitive)?.doubleOrNull

private fun JsonObject.lng(name: String): Long? =
    (this[name] as? JsonPrimitive)?.contentOrNull?.toLongOrNull()
        ?: (this[name] as? JsonPrimitive)?.doubleOrNull?.toLong()

private fun JsonObject.bool(name: String): Boolean? = (this[name] as? JsonPrimitive)?.booleanOrNull

private fun JsonObject.obj(name: String): JsonObject? = this[name] as? JsonObject

private fun JsonArray?.orEmpty(): JsonArray = this ?: JsonArray(emptyList())

private fun JsonObject.arr(name: String): JsonArray? = this[name] as? JsonArray
