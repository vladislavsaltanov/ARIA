package aria.monitor.core

private const val EMA_ALPHA = 0.2
private const val MAX_SLEW_MS_PER_SECOND = 8.0
private const val MIN_COMPENSATION_MS = 0.0
private const val MAX_COMPENSATION_MS = 500.0
private const val MILLIS_PER_SECOND = 1000.0

class OutputLatencyCompensator {
    private var filteredMs: Double? = null
    private var appliedMs: Double? = null
    private var lastSampleAtMs = 0.0

    fun sample(rawMs: Double, nowMs: Double): Double {
        if (rawMs.isFinite()) {
            val clamped = rawMs.coerceIn(MIN_COMPENSATION_MS, MAX_COMPENSATION_MS)
            val previous = filteredMs
            filteredMs = if (previous == null) clamped else previous + EMA_ALPHA * (clamped - previous)
        }
        val filtered = filteredMs ?: return 0.0
        val applied = appliedMs
        if (applied == null) {
            appliedMs = filtered
            lastSampleAtMs = nowMs
            return filtered
        }
        val elapsedSeconds = ((nowMs - lastSampleAtMs) / MILLIS_PER_SECOND).coerceAtLeast(0.0)
        lastSampleAtMs = nowMs
        val maxStep = MAX_SLEW_MS_PER_SECOND * elapsedSeconds
        val next = applied + (filtered - applied).coerceIn(-maxStep, maxStep)
        appliedMs = next
        return next
    }

    fun reset() {
        filteredMs = null
        appliedMs = null
    }
}
