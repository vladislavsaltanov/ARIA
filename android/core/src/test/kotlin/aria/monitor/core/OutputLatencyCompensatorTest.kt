package aria.monitor.core

import kotlin.math.abs
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

private const val DT_MS = 250.0
private const val CORRECTOR_PULL_MS_PER_SECOND = 0.5

private fun rendererErrorAfterStep(errorMs: Double, appliedDeltaMs: Double, dtMs: Double): Double {
    val shifted = errorMs + appliedDeltaMs
    val pull = CORRECTOR_PULL_MS_PER_SECOND * dtMs / 1000.0
    return shifted - shifted.coerceIn(-pull, pull)
}

private fun sawtoothRaw(trueMs: Double, burstMs: Double, phaseOffsetMs: Double, index: Int): Double {
    val phase = (index * DT_MS + phaseOffsetMs) % burstMs
    return trueMs + phase
}

class OutputLatencyCompensatorTest {
    @Test
    fun sawtoothBurst20ConvergesToTrueLatencyWithinSnapSafeError() {
        assertSawtoothStaysSnapSafe(trueMs = 40.0, burstMs = 20.0, phaseOffsetMs = 0.0)
    }

    @Test
    fun sawtoothBurst40ConvergesToTrueLatencyWithinSnapSafeError() {
        assertSawtoothStaysSnapSafe(trueMs = 40.0, burstMs = 40.0, phaseOffsetMs = 0.0)
    }

    @Test
    fun sawtoothBurst40MidPhaseSeedConvergesAfterLockInWithinSnapSafeError() {
        assertSawtoothStaysSnapSafe(trueMs = 40.0, burstMs = 40.0, phaseOffsetMs = 30.0, horizonSteps = 400)
    }

    private fun assertSawtoothStaysSnapSafe(trueMs: Double, burstMs: Double, phaseOffsetMs: Double, horizonSteps: Int = 240) {
        val compensator = OutputLatencyCompensator()
        var applied = 0.0
        repeat(4) { index -> applied = compensator.sample(sawtoothRaw(trueMs, burstMs, phaseOffsetMs, index), index * DT_MS) }
        assertTrue(applied > 0.0, "seed phase should produce a positive seed, got $applied")
        var previous = applied
        var errorMs = 0.0
        repeat(horizonSteps) { index ->
            val step = index + 4
            applied = compensator.sample(sawtoothRaw(trueMs, burstMs, phaseOffsetMs, step), step * DT_MS)
            errorMs = rendererErrorAfterStep(errorMs, applied - previous, DT_MS)
            assertTrue(abs(errorMs) <= 5.0, "renderer error $errorMs at step $step")
            assertTrue(abs(applied - previous) <= 5.0 + 1e-9, "applied step ${applied - previous} at $step exceeds adoption bound")
            previous = applied
        }
        assertTrue(abs(applied - trueMs) <= 2.0, "applied $applied did not converge to true $trueMs")
    }

    @Test
    fun leadingZeroSamplesWaitForFirstPositiveSeed() {
        val compensator = OutputLatencyCompensator()
        assertEquals(0.0, compensator.sample(0.0, 0.0))
        assertEquals(0.0, compensator.sample(0.0, DT_MS))
        assertEquals(0.0, compensator.sample(0.0, 2 * DT_MS))

        assertEquals(0.0, compensator.sample(50.0, 3 * DT_MS))
        assertEquals(0.0, compensator.sample(60.0, 4 * DT_MS))
        assertEquals(0.0, compensator.sample(70.0, 5 * DT_MS))
        var applied = compensator.sample(40.0, 6 * DT_MS)
        assertEquals(40.0, applied)
        var previous = applied
        var errorMs = 0.0
        repeat(400) { index ->
            val step = index + 1
            val raw = sawtoothRaw(trueMs = 40.0, burstMs = 40.0, phaseOffsetMs = 10.0, index = step)
            applied = compensator.sample(raw, (6 + step) * DT_MS)
            errorMs = rendererErrorAfterStep(errorMs, applied - previous, DT_MS)
            assertTrue(abs(errorMs) <= 5.0, "renderer error $errorMs at step $step")
            assertTrue(abs(applied - previous) <= 5.0 + 1e-9, "applied step ${applied - previous} at $step exceeds adoption bound")
            previous = applied
        }
        assertTrue(abs(applied - 40.0) <= 2.0, "applied $applied did not converge to true latency after leading zeros")
    }

    @Test
    fun zeroDropoutSamplesDoNotDragAppliedLatency() {
        val compensator = OutputLatencyCompensator()
        var applied = 0.0
        repeat(4) { index -> applied = compensator.sample(40.0, index * DT_MS) }
        assertEquals(40.0, applied)
        var previous = applied
        var minimum = applied
        repeat(56) { index ->
            val raw = if ((index + 1) % 16 == 0) 0.0 else 40.0
            applied = compensator.sample(raw, (index + 4) * DT_MS)
            assertTrue(abs(applied - previous) <= 0.4 * DT_MS / 1000.0 + 1e-9, "step ${applied - previous} at $index")
            minimum = minOf(minimum, applied)
            previous = applied
        }
        assertTrue(minimum >= 39.0, "applied dragged to $minimum by dropouts")
        assertTrue(abs(applied - 40.0) <= 2.0, "applied $applied dragged by dropouts")
    }

    @Test
    fun sustainedZeroSamplesReseedEstimator() {
        val compensator = OutputLatencyCompensator()
        var applied = compensator.sample(40.0, 0.0)
        repeat(10) { index -> applied = compensator.sample(40.0, (index + 1) * DT_MS) }
        assertEquals(40.0, applied)
        repeat(7) { index -> applied = compensator.sample(0.0, (index + 11) * DT_MS) }
        assertEquals(40.0, applied)
        applied = compensator.sample(0.0, 18 * DT_MS)
        assertEquals(0.0, applied)
    }

    @Test
    fun noReopenStepConvergesAtPlaybackSlewWithinSnapBudget() {
        val compensator = OutputLatencyCompensator()
        var applied = compensator.sample(40.0, 0.0)
        repeat(40) { index -> applied = compensator.sample(40.0, (index + 1) * DT_MS) }
        assertEquals(40.0, applied)
        var previous = applied
        var errorMs = 0.0
        repeat(2_200) { index ->
            val step = index + 1
            applied = compensator.sample(240.0, (40 + step) * DT_MS)
            assertTrue(applied >= previous, "not monotonic at $step")
            assertTrue(applied - previous <= 0.4 * DT_MS / 1000.0 + 1e-9, "step ${applied - previous} at $step exceeds playback slew")
            errorMs = rendererErrorAfterStep(errorMs, applied - previous, DT_MS)
            assertTrue(abs(errorMs) <= 5.0, "renderer error $errorMs at step $step")
            previous = applied
        }
        assertTrue(applied >= 239.0, "applied $applied did not converge after no-reopen step")
        assertTrue(applied <= 240.0)
    }

    @Test
    fun resetAdoptsNextSampleImmediately() {
        val compensator = OutputLatencyCompensator()
        compensator.sample(40.0, 0.0)
        compensator.sample(40.0, 250.0)
        compensator.reset()
        assertEquals(240.0, compensator.sample(240.0, 500.0))
        assertEquals(240.0, compensator.sample(240.0, 750.0))
    }

    @Test
    fun nonFiniteSamplesHoldAppliedValue() {
        val compensator = OutputLatencyCompensator()
        var applied = 0.0
        repeat(4) { index -> applied = compensator.sample(50.0, index * DT_MS) }
        assertEquals(50.0, applied)
        repeat(20) { index -> compensator.sample(50.0, (index + 4) * DT_MS) }
        assertEquals(50.0, compensator.sample(Double.NaN, 24 * DT_MS))
        assertEquals(50.0, compensator.sample(Double.POSITIVE_INFINITY, 25 * DT_MS))
        assertEquals(50.0, compensator.sample(Double.NEGATIVE_INFINITY, 26 * DT_MS))
    }

    @Test
    fun measuredLatencyIsClampedToCompensationRange() {
        val negative = OutputLatencyCompensator()
        assertEquals(0.0, negative.sample(-30.0, 0.0))
        val huge = OutputLatencyCompensator()
        var applied = huge.sample(40.0, 0.0)
        repeat(40) { index -> applied = huge.sample(10_000.0, (index + 1) * DT_MS) }
        assertTrue(applied in 40.0..500.0, "applied $applied outside clamp range")
    }
}
