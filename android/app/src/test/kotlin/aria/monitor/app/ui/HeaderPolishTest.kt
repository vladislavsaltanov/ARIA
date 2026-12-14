package aria.monitor.app.ui

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class SmoothLevelTest {
    @Test
    fun attackIsImmediate() {
        assertEquals(0.8, smoothLevel(0.2, 0.8, 33.0, 250, enabled = true), 1e-12)
        assertEquals(0.8, smoothLevel(0.0, 0.8, 0.0, 250, enabled = true), 1e-12)
        assertEquals(0.4, smoothLevel(0.4, 0.4, 33.0, 250, enabled = true), 1e-12)
    }

    @Test
    fun disabledOrNonPositiveReleaseFallsStraightThrough() {
        assertEquals(0.2, smoothLevel(0.8, 0.2, 33.0, 250, enabled = false), 1e-12)
        assertEquals(0.2, smoothLevel(0.8, 0.2, 33.0, 0, enabled = true), 1e-12)
        assertEquals(0.2, smoothLevel(0.8, 0.2, 33.0, -5, enabled = true), 1e-12)
    }

    @Test
    fun releaseDecaysExponentially() {
        assertEquals(0.8763409950793732, smoothLevel(1.0, 0.0, 33.0, 250, enabled = true), 1e-12)
        assertEquals(0.36787944117144233, smoothLevel(1.0, 0.0, 250.0, 250, enabled = true), 1e-12)
        assertEquals(0.40163266492815836, smoothLevel(0.5, 0.25, 125.0, 250, enabled = true), 1e-12)
        assertEquals(0.01831563888873422, smoothLevel(1.0, 0.0, 1000.0, 250, enabled = true), 1e-12)
        assertEquals(0.7887068955714359, smoothLevel(0.9, 0.0, 33.0, 250, enabled = true), 1e-12)
    }

    @Test
    fun zeroElapsedKeepsShownLevel() {
        assertEquals(1.0, smoothLevel(1.0, 0.0, 0.0, 250, enabled = true), 1e-12)
    }

    @Test
    fun meterElapsedDefaultsFirstFrameAndCapsGap() {
        assertEquals(33.0, meterElapsedMs(0L, 123456L), 1e-12)
        assertEquals(33.0, meterElapsedMs(1000L, 1033L), 1e-12)
        assertEquals(1000.0, meterElapsedMs(1000L, 60000L), 1e-12)
        assertEquals(0.0, meterElapsedMs(2000L, 1000L), 1e-12)
    }
}

class MeterTickTest {
    @Test
    fun constantZeroTargetDecaysAcrossTicks() {
        var levels = 0.9 to 0.5
        val sequence = mutableListOf(levels)
        repeat(200) {
            levels = meterTickLevels(levels.first, levels.second, 0.0, 0.0, 33.0, reset = false)
            sequence += levels
        }
        assertEquals(0.7887068955714359, sequence[1].first, 1e-12)
        assertTrue(sequence.zipWithNext().all { (prev, next) -> next.first < prev.first && next.second < prev.second })
        assertTrue(levels.first < 1e-9)
        assertTrue(levels.first >= 0.0)
        assertTrue(levels.second >= 0.0)
    }

    @Test
    fun attackThroughTickIsImmediate() {
        val levels = meterTickLevels(0.2, 0.0, 0.8, 0.0, 33.0, reset = false)
        assertEquals(0.8, levels.first, 1e-12)
        assertEquals(0.0, levels.second, 1e-12)
    }

    @Test
    fun resetForcesZeroLevels() {
        assertEquals(0.0 to 0.0, meterTickLevels(0.9, 0.7, 0.9, 0.7, 33.0, reset = true))
    }

    @Test
    fun meterResetCoversPanickedStoppedAndMissingLufs() {
        assertTrue(meterReset("Panicked", lufsPresent = true))
        assertTrue(meterReset("Stopped", lufsPresent = true))
        assertTrue(meterReset("Playing", lufsPresent = false))
        assertTrue(meterReset(null, lufsPresent = false))
        assertFalse(meterReset("Playing", lufsPresent = true))
        assertFalse(meterReset("Paused", lufsPresent = true))
        assertFalse(meterReset(null, lufsPresent = true))
        assertFalse(meterReset("", lufsPresent = true))
    }
}

class StatusTitleTest {
    @Test
    fun playingShowsStatusWithElapsedTimecode() {
        assertEquals("Играет · 0:13", statusTitle("Playing", 13_000L))
        assertEquals("Играет · 0:00", statusTitle("Playing", 0L))
        assertEquals("Играет · 1:02:03", statusTitle("Playing", 3_723_000L))
        assertEquals("Играет", statusTitle("Playing", null))
    }

    @Test
    fun pausedShowsStatusWithElapsedTimecode() {
        assertEquals("Пауза · 0:13", statusTitle("Paused", 13_000L))
        assertEquals("Пауза", statusTitle("Paused", null))
    }

    @Test
    fun stoppedAndPanickedShowStatusAlone() {
        assertEquals("Стоп", statusTitle("Stopped", 13_000L))
        assertEquals("Стоп", statusTitle("Stopped", null))
        assertEquals("PANIC", statusTitle("Panicked", 13_000L))
        assertEquals("PANIC", statusTitle("Panicked", null))
    }

    @Test
    fun unknownStatusesFallBackToControlTitle() {
        assertEquals("Управление", statusTitle(null, 13_000L))
        assertEquals("Управление", statusTitle(null, null))
        assertEquals("Управление", statusTitle("", 13_000L))
        assertEquals("Управление", statusTitle("Bogus", 13_000L))
    }
}
