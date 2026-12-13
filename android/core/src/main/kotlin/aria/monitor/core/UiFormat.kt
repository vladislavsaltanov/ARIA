package aria.monitor.core

import java.math.BigDecimal
import java.math.RoundingMode
import kotlin.math.floor
import kotlin.math.log10
import kotlin.math.min
import kotlin.math.pow

private const val NO_TIME = "--:--"
private const val NO_VALUE = "—"
private const val SECONDS_PER_MINUTE = 60L
private const val TEN = 10L
private const val MICROS_PER_MILLI = 1000.0
private const val BPM_FRACTION_DIGITS = 2
private const val DB_FRACTION_DIGITS = 1
private const val UNCERTAINTY_FRACTION_DIGITS = 1
private const val METER_DENOMINATOR = 4
private const val MILLIS_PER_SECOND = 1000L
private const val CLOCK_PARTS = 3
private const val MINUTES_OR_SECONDS_MAX = 59L
private const val GAIN_MIN_DB = -80.0
private const val GAIN_MAX_DB = 12.0
private const val GAIN_MAX_PCT = 125.0
private const val DB_PER_40 = 40.0

data class BeatDisplay(
    val barBeat: String,
    val bpm: String,
    val meter: String,
    val beatsPerBar: Int,
    val litBeat: Int?,
)

data class NowDisplay(val title: String?, val nextTitle: String?, val position: String)

data class MonitorFrame(val beat: BeatDisplay, val now: NowDisplay)

private val NO_GRID = BeatDisplay(barBeat = NO_VALUE, bpm = "$NO_VALUE BPM", meter = "$NO_VALUE/$NO_VALUE", beatsPerBar = 0, litBeat = null)

fun formatTime(seconds: Double): String {
    if (!seconds.isFinite() || seconds < 0.0) return NO_TIME
    val whole = floor(seconds).toLong()
    val remainder = whole % SECONDS_PER_MINUTE
    return "${whole / SECONDS_PER_MINUTE}:${if (remainder < TEN) "0" else ""}$remainder"
}

fun formatUncertaintyMs(us: Long): String =
    rounded(us / MICROS_PER_MILLI, UNCERTAINTY_FRACTION_DIGITS).toPlainString().withCommaDecimal()

fun formatDb(db: Double): String =
    if (db.isFinite()) rounded(db, DB_FRACTION_DIGITS).stripTrailingZeros().toPlainString().withCommaDecimal() else NO_VALUE

fun beatDisplay(grid: GridTimeline?, voice: VoiceTimeline?, hostNowUs: Double, rate: Double): BeatDisplay {
    if (grid == null || voice == null || !grid.bpm.isFinite() || !(grid.bpm > 0.0) || grid.beatsPerBar <= 0) return NO_GRID
    val grounded = NO_GRID.copy(
        bpm = "${rounded(grid.bpm, BPM_FRACTION_DIGITS).stripTrailingZeros().toPlainString().withCommaDecimal()} BPM",
        meter = "${grid.beatsPerBar}/$METER_DENOMINATOR",
        beatsPerBar = grid.beatsPerBar,
    )
    val unclamped = frameAt(voice, hostNowUs, rate)
    val frame = voice.endFrame?.let { min(unclamped, it.toDouble()) } ?: unclamped
    val framesPerBeat = (60.0 / grid.bpm) * SAMPLE_RATE
    val position = floor((frame - grid.firstBeatFrame.toDouble()) / framesPerBeat)
    if (!frame.isFinite() || !position.isFinite()) return grounded
    val index = position.toLong()
    val bar = grid.beatsPerBar.toLong()
    val beat = index.mod(bar).toInt()
    return grounded.copy(
        barBeat = "${index.floorDiv(bar) + 1}:${beat + 1}",
        litBeat = if (voice.playing) beat else null,
    )
}

fun nowDisplay(timeline: ServerMessage.Timeline?, hostNowUs: Double): NowDisplay {
    if (timeline == null) return NowDisplay(title = null, nextTitle = null, position = NO_TIME)
    val main = gridVoice(timeline) ?: timeline.voices.firstOrNull { it.playing } ?: timeline.voices.firstOrNull()
    return NowDisplay(
        title = timeline.deck.title?.takeIf { it.isNotEmpty() },
        nextTitle = timeline.deck.next?.title,
        position = main?.let { formatTime(frameAt(it, hostNowUs, timeline.rate) / SAMPLE_RATE) } ?: NO_TIME,
    )
}

fun monitorFrame(timeline: ServerMessage.Timeline?, hostNowUs: Double?): MonitorFrame {
    val now = hostNowUs ?: Double.NaN
    return MonitorFrame(
        beat = beatDisplay(timeline?.grid, timeline?.let(::gridVoice), now, timeline?.rate ?: 0.0),
        now = nowDisplay(timeline, now),
    )
}

private fun gridVoice(timeline: ServerMessage.Timeline): VoiceTimeline? =
    timeline.grid?.let { grid -> timeline.voices.firstOrNull { it.id == grid.voice } }

private fun rounded(value: Double, fractionDigits: Int): BigDecimal =
    BigDecimal(value).setScale(fractionDigits, RoundingMode.HALF_UP)

private fun String.withCommaDecimal(): String = replace('.', ',')

fun parseDurationMs(text: String?): Long? {
    val parts = text?.split(":") ?: return null
    if (parts.size != CLOCK_PARTS) return null
    val hours = parts[0].toLongOrNull() ?: return null
    val minutes = parts[1].toLongOrNull() ?: return null
    val seconds = parts[2].toDoubleOrNull() ?: return null
    if (hours < 0 || minutes < 0 || !(seconds >= 0.0) || !seconds.isFinite()) return null
    return floor((hours * 3600 + minutes * SECONDS_PER_MINUTE + seconds) * MILLIS_PER_SECOND + 0.5).toLong()
}

fun formatClockMs(ms: Long?): String {
    if (ms == null) return NO_TIME
    val totalSeconds = maxOf(ms, 0L) / MILLIS_PER_SECOND
    val hours = totalSeconds / 3600
    val minutes = (totalSeconds % 3600) / SECONDS_PER_MINUTE
    val seconds = totalSeconds % SECONDS_PER_MINUTE
    val mm = minutes.toString().padStart(2, '0')
    val ss = seconds.toString().padStart(2, '0')
    return if (hours > 0) "$hours:$mm:$ss" else "$minutes:$ss"
}

fun parseClockInputMs(text: String?): Long? {
    val parts = text?.trim()?.split(":") ?: return null
    if (parts.size !in 1..CLOCK_PARTS) return null
    val nums = parts.map { it.toLongOrNull() ?: return null }
    if (nums.any { it < 0 }) return null
    if (parts.size > 1 && (nums[parts.size - 1] > MINUTES_OR_SECONDS_MAX || nums[parts.size - 2] > MINUTES_OR_SECONDS_MAX)) return null
    var total = 0L
    for (num in nums) total = total * SECONDS_PER_MINUTE + num
    return total * MILLIS_PER_SECOND
}

fun pctToGainDb(pct: Double): Double {
    if (!(pct > 0.0)) return GAIN_MIN_DB
    val db = (DB_PER_40 * log10(pct / 100.0)).coerceIn(GAIN_MIN_DB, GAIN_MAX_DB)
    return floor(db * TEN + 0.5) / TEN
}

fun gainDbToPct(db: Double): Double {
    if (!(db > GAIN_MIN_DB)) return 0.0
    return (100.0 * 10.0.pow(db / DB_PER_40)).coerceIn(0.0, GAIN_MAX_PCT)
}
