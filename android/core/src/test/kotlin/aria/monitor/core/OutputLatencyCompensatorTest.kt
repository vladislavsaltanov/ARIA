package aria.monitor.core

import kotlin.math.abs
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class OutputLatencyCompensatorTest {
    @Test
    fun jitterAroundConstantLatencyConvergesWithSnapSafeSteps() {
        val compensator = OutputLatencyCompensator()
        var applied = compensator.sample(25.0, 0.0)
        assertEquals(25.0, applied)
        var previous = applied
        repeat(40) { index ->
            val raw = if (index % 2 == 0) 55.0 else 25.0
            applied = compensator.sample(raw, (index + 1) * 250.0)
            assertTrue(abs(applied - previous) <= 2.0 + 1e-9, "step ${applied - previous} at $index")
            previous = applied
        }
        assertTrue(abs(applied - 40.0) <= 3.0, "applied $applied did not converge near true latency")
    }

    @Test
    fun zeroDropoutSamplesDoNotDragAppliedLatency() {
        val compensator = OutputLatencyCompensator()
        var applied = compensator.sample(40.0, 0.0)
        var previous = applied
        var minimum = applied
        repeat(56) { index ->
            val raw = if ((index + 1) % 16 == 0) 0.0 else 40.0
            applied = compensator.sample(raw, (index + 1) * 250.0)
            assertTrue(abs(applied - previous) <= 2.0 + 1e-9, "step ${applied - previous} at $index")
            minimum = minOf(minimum, applied)
            previous = applied
        }
        assertTrue(minimum >= 34.0, "applied dragged to $minimum by dropouts")
        assertTrue(abs(applied - 40.0) <= 2.0, "applied $applied dragged by dropouts")
    }

    @Test
    fun stepChangeSlewsMonotonicallyWithoutSingleBigJump() {
        val compensator = OutputLatencyCompensator()
        var applied = compensator.sample(40.0, 0.0)
        repeat(9) { index -> applied = compensator.sample(40.0, (index + 1) * 250.0) }
        assertEquals(40.0, applied)
        var previous = applied
        repeat(120) { index ->
            applied = compensator.sample(240.0, (index + 10) * 250.0)
            assertTrue(applied >= previous, "not monotonic at $index")
            assertTrue(applied - previous <= 2.0 + 1e-9, "step ${applied - previous} at $index")
            previous = applied
        }
        assertTrue(applied >= 235.0, "applied $applied did not converge after step")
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
    fun nonFiniteSamplesHoldFilteredValue() {
        val compensator = OutputLatencyCompensator()
        assertEquals(50.0, compensator.sample(50.0, 0.0))
        assertEquals(50.0, compensator.sample(Double.NaN, 250.0))
        assertEquals(50.0, compensator.sample(Double.POSITIVE_INFINITY, 500.0))
        assertEquals(50.0, compensator.sample(Double.NEGATIVE_INFINITY, 750.0))
    }

    @Test
    fun measuredLatencyIsClampedToCompensationRange() {
        val negative = OutputLatencyCompensator()
        assertEquals(0.0, negative.sample(-30.0, 0.0))
        val huge = OutputLatencyCompensator()
        var applied = huge.sample(40.0, 0.0)
        repeat(10) { index -> applied = huge.sample(10_000.0, (index + 1) * 250.0) }
        assertTrue(applied in 40.0..500.0, "applied $applied outside clamp range")
    }
}
