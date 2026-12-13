package aria.monitor.core

private const val UNCERTAINTY_EXCELLENT_US = 2_000L
private const val UNCERTAINTY_GOOD_US = 5_000L

private const val CADENCE_EXCELLENT_AVG_MS = 140.0
private const val CADENCE_EXCELLENT_MAX_MS = 350L
private const val CADENCE_GOOD_AVG_MS = 220.0
private const val CADENCE_GOOD_MAX_MS = 700L
private const val CADENCE_MEDIUM_AVG_MS = 450.0
private const val CADENCE_MEDIUM_MAX_MS = 1_500L

private const val SILENCE_EXCELLENT_MS = 300L
private const val SILENCE_GOOD_MS = 1_200L
private const val SILENCE_MEDIUM_MS = 3_000L
private const val FRESH_SILENCE_MS = 2_000L

data class ControlSignalInput(
    val link: ControlLink,
    val streamActive: Boolean,
    val msSinceLastFrame: Long?,
    val avgGapMs: Double?,
    val maxGapMs: Long?,
    val msSincePositionFrame: Long?,
)

fun monitorSignalLevel(link: LinkState, uncertaintyUs: Long?): Int =
    when (link) {
        LinkState.Offline, LinkState.Connecting -> 0
        LinkState.Syncing -> 1
        LinkState.Locked -> lockedSignalLevel(uncertaintyUs)
    }

private fun lockedSignalLevel(uncertaintyUs: Long?): Int =
    when {
        uncertaintyUs == null -> 1
        uncertaintyUs <= UNCERTAINTY_EXCELLENT_US -> 4
        uncertaintyUs <= UNCERTAINTY_GOOD_US -> 3
        else -> 2
    }

fun controlSignalLevel(input: ControlSignalInput): Int {
    if (input.link != ControlLink.Online) return 0
    val cadence = cadenceLevel(input.avgGapMs, input.maxGapMs)
    if (!input.streamActive) return idleSignalLevel(cadence, input.msSinceLastFrame)
    if (cadence == null) return if (freshSilence(input.msSincePositionFrame)) 3 else 2
    val silence = input.msSincePositionFrame ?: return cadence
    return minOf(cadence, silenceLevel(silence))
}

private fun idleSignalLevel(cadence: Int?, msSinceLastFrame: Long?): Int =
    cadence ?: if (freshSilence(msSinceLastFrame)) 3 else 2

private fun freshSilence(msSinceLastFrame: Long?): Boolean =
    msSinceLastFrame != null && msSinceLastFrame <= FRESH_SILENCE_MS

private fun cadenceLevel(avgGapMs: Double?, maxGapMs: Long?): Int? {
    val avg = avgGapMs ?: return null
    val max = maxGapMs ?: return null
    return when {
        avg <= CADENCE_EXCELLENT_AVG_MS && max <= CADENCE_EXCELLENT_MAX_MS -> 4
        avg <= CADENCE_GOOD_AVG_MS && max <= CADENCE_GOOD_MAX_MS -> 3
        avg <= CADENCE_MEDIUM_AVG_MS && max <= CADENCE_MEDIUM_MAX_MS -> 2
        else -> 1
    }
}

private fun silenceLevel(msSinceLastFrame: Long): Int =
    when {
        msSinceLastFrame <= SILENCE_EXCELLENT_MS -> 4
        msSinceLastFrame <= SILENCE_GOOD_MS -> 3
        msSinceLastFrame <= SILENCE_MEDIUM_MS -> 2
        else -> 1
    }
