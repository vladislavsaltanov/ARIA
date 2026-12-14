package aria.monitor.core

import kotlin.math.abs
import kotlin.math.min

private const val RECENT_WINDOW_MS = 2_000.0
private const val RECENT_SAMPLE_CAP = 64
private const val RELEASE_MS_PER_SECOND = 2.0
private const val PLAYBACK_SLEW_MS_PER_SECOND = 0.4
private const val LOCK_IN_MS = 2_000.0
private const val ADOPT_MAX_JUMP_MS = 5.0
private const val ZERO_GUARD_THRESHOLD_MS = 5.0
private const val ZERO_STREAK_RESEED = 8
private const val SEED_SAMPLES = 4
private const val SEED_COLLECT_MS = 1_000.0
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
    private var candidateMin = Double.POSITIVE_INFINITY
    private var candidateCount = 0
    private var firstCandidateAtMs = 0.0
    private var reopenSeed = false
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
                    if (clamped == 0.0) return 0.0
                    if (reopenSeed) {
                        seed(clamped, nowMs)
                        return appliedMs ?: 0.0
                    }
                    if (candidateCount == 0) firstCandidateAtMs = nowMs
                    candidateMin = min(candidateMin, clamped)
                    candidateCount++
                    if (candidateCount >= SEED_SAMPLES || nowMs - firstCandidateAtMs >= SEED_COLLECT_MS) {
                        val seeded = candidateMin
                        candidateCount = 0
                        candidateMin = Double.POSITIVE_INFINITY
                        seed(seeded, nowMs)
                    }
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
        candidateMin = Double.POSITIVE_INFINITY
        candidateCount = 0
        reopenSeed = true
        recent.clear()
    }

    private fun seed(value: Double, nowMs: Double) {
        estimateMs = value
        appliedMs = value
        seedAtMs = nowMs
        adopted = false
        zeroStreak = 0
        reopenSeed = false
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
        val nextEstimate = when {
            recentMin == null -> estimate
            recentMin < estimate -> recentMin
            else -> estimate + min(recentMin - estimate, RELEASE_MS_PER_SECOND * elapsedSeconds)
        }
        estimateMs = nextEstimate
        val nextApplied = if (!adopted && nowMs - seedAtMs >= LOCK_IN_MS) {
            adopted = true
            if (abs(nextEstimate - applied) <= ADOPT_MAX_JUMP_MS) {
                nextEstimate
            } else {
                slewToward(applied, nextEstimate, elapsedSeconds)
            }
        } else if (!adopted) {
            applied
        } else {
            slewToward(applied, nextEstimate, elapsedSeconds)
        }
        appliedMs = nextApplied
        return nextApplied
    }

    private fun slewToward(applied: Double, estimate: Double, elapsedSeconds: Double): Double {
        val maxStep = PLAYBACK_SLEW_MS_PER_SECOND * elapsedSeconds
        return applied + (estimate - applied).coerceIn(-maxStep, maxStep)
    }
}
