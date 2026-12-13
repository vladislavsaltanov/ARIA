package aria.monitor.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.jsonObject

data class BeatGridDto(val bpm: Double, val beatsPerBar: Int, val firstBeatMs: Long?)

data class MarkerDto(val name: String, val positionMs: Long, val action: String)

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

data class Project(val id: String, val name: String, val entries: List<ProjectEntry>)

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

data class MixerState(val masterGainDb: Double, val muted: Boolean)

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
    data class Lufs(val momentary: Double?) : ControlFrame
    data class Ack(val seq: Long) : ControlFrame
    data class Rejected(val seq: Long, val reason: String?) : ControlFrame
}

object ControlCodec {
    private val json = Json { ignoreUnknownKeys = true }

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
                "lufs" -> ControlFrame.Lufs(momentary = root.dbl("momentaryLufs"))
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
    )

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
