package aria.monitor.core

import kotlin.math.abs
import kotlin.math.min

private const val RECENT_WINDOW_MS = 2_000.0
private const val RECENT_SAMPLE_CAP = 64
private const val RELEASE_MS_PER_SECOND = 2.0
private const val PLAYBACK_SLEW_MS_PER_SECOND = 0.4
private const val FAST_SLEW_MS_PER_SECOND = 20.0
private const val LOCK_IN_MS = 2_000.0
private const val STEP_THRESHOLD_MS = 25.0
private const val STEP_SUSTAIN_MS = 5_000.0
private const val STEP_CONVERGED_MS = 1.0
private const val ZERO_GUARD_THRESHOLD_MS = 5.0
private const val ZERO_STREAK_RESEED = 8
private const val MIN_COMPENSATION_MS = 0.0
private const val MAX_COMPENSATION_MS = 500.0
private const val MILLIS_PER_SECOND = 1000.0

class OutputLatencyCompensator {
    private var estimateMs: Double? = null
    private var appliedMs: Double? = null
    private var seedAtMs = 0.0
    private var adopted = false
    private var lastSampleAtMs = 0.0
    private var zeroStreak = 0
    private var divergentSinceMs: Double? = null
    private var fastTierLatched = false
    private val recent = ArrayDeque<Pair<Double, Double>>()

    fun sample(rawMs: Double, nowMs: Double): Double {
        val elapsedSeconds = if (appliedMs == null) 0.0 else ((nowMs - lastSampleAtMs) / MILLIS_PER_SECOND).coerceAtLeast(0.0)
        lastSampleAtMs = nowMs
        if (rawMs.isFinite()) {
            val clamped = rawMs.coerceIn(MIN_COMPENSATION_MS, MAX_COMPENSATION_MS)
            val estimate = estimateMs
            if (clamped == 0.0 && estimate != null && estimate > ZERO_GUARD_THRESHOLD_MS) {
                zeroStreak++
                if (zeroStreak >= ZERO_STREAK_RESEED) {
                    seed(clamped, nowMs)
                    return appliedMs ?: 0.0
                }
            } else {
                if (clamped > 0.0) zeroStreak = 0
                if (estimate == null) {
                    seed(clamped, nowMs)
                    return appliedMs ?: 0.0
                }
                recent.addLast(clamped to nowMs)
                pruneRecent(nowMs)
            }
        }
        return advance(nowMs, elapsedSeconds)
    }

    fun reset() {
        estimateMs = null
        appliedMs = null
        adopted = false
        zeroStreak = 0
        divergentSinceMs = null
        fastTierLatched = false
        recent.clear()
    }

    private fun seed(value: Double, nowMs: Double) {
        estimateMs = value
        appliedMs = value
        seedAtMs = nowMs
        adopted = false
        zeroStreak = 0
        divergentSinceMs = null
        fastTierLatched = false
        recent.clear()
        recent.addLast(value to nowMs)
    }

    private fun pruneRecent(nowMs: Double) {
        while (recent.isNotEmpty() && nowMs - recent.first().second > RECENT_WINDOW_MS) recent.removeFirst()
        while (recent.size > RECENT_SAMPLE_CAP) recent.removeFirst()
    }

    private fun advance(nowMs: Double, elapsedSeconds: Double): Double {
        val estimate = estimateMs ?: return 0.0
        val applied = appliedMs ?: return 0.0
        pruneRecent(nowMs)
        val recentMin = recent.minOfOrNull { it.first }
        if (recentMin != null) {
            if (abs(recentMin - applied) > STEP_THRESHOLD_MS) {
                if (divergentSinceMs == null) divergentSinceMs = nowMs
            } else {
                divergentSinceMs = null
            }
        }
        if (divergentSinceMs?.let { nowMs - it >= STEP_SUSTAIN_MS } == true) fastTierLatched = true
        val nextEstimate = when {
            recentMin == null -> estimate
            fastTierLatched -> recentMin
            recentMin < estimate -> recentMin
            else -> estimate + min(recentMin - estimate, RELEASE_MS_PER_SECOND * elapsedSeconds)
        }
        estimateMs = nextEstimate
        if (fastTierLatched && abs(nextEstimate - applied) <= STEP_CONVERGED_MS) {
            fastTierLatched = false
            divergentSinceMs = null
        }
        val nextApplied = when {
            !adopted && nowMs - seedAtMs >= LOCK_IN_MS -> {
                adopted = true
                nextEstimate
            }
            !adopted -> applied
            else -> {
                val rate = if (fastTierLatched) FAST_SLEW_MS_PER_SECOND else PLAYBACK_SLEW_MS_PER_SECOND
                val maxStep = rate * elapsedSeconds
                applied + (nextEstimate - applied).coerceIn(-maxStep, maxStep)
            }
        }
        appliedMs = nextApplied
        return nextApplied
    }
}
