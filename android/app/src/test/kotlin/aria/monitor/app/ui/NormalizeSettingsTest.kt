package aria.monitor.app.ui

import aria.monitor.core.GlobalNormalize
import aria.monitor.core.NormalizeSettings
import aria.monitor.core.RemoteCommand
import kotlin.test.Test
import kotlin.test.assertEquals

class NormalizeSettingsTest {
    @Test
    fun effectiveNormalizePrefersOwnValuesOverGlobal() {
        assertEquals(
            EffectiveNormalize(enabled = false, targetLufs = -20.0),
            effectiveNormalize(
                settings = NormalizeSettings(enabled = false, targetLufs = -20.0),
                global = GlobalNormalize(enabled = true, targetLufs = -11.0),
            ),
        )
        assertEquals(
            EffectiveNormalize(enabled = true, targetLufs = -9.0),
            effectiveNormalize(
                settings = NormalizeSettings(enabled = true, targetLufs = -9.0),
                global = GlobalNormalize(enabled = false, targetLufs = -14.0),
            ),
        )
    }

    @Test
    fun effectiveNormalizeFallsBackToGlobalWhenOwnIsNull() {
        assertEquals(
            EffectiveNormalize(enabled = true, targetLufs = -11.0),
            effectiveNormalize(
                settings = NormalizeSettings(enabled = null, targetLufs = null),
                global = GlobalNormalize(enabled = true, targetLufs = -11.0),
            ),
        )
        assertEquals(
            EffectiveNormalize(enabled = false, targetLufs = -18.0),
            effectiveNormalize(
                settings = null,
                global = GlobalNormalize(enabled = false, targetLufs = -18.0),
            ),
        )
    }

    @Test
    fun effectiveNormalizeMixesOwnAndGlobalPerField() {
        assertEquals(
            EffectiveNormalize(enabled = true, targetLufs = -11.0),
            effectiveNormalize(
                settings = NormalizeSettings(enabled = true, targetLufs = null),
                global = GlobalNormalize(enabled = false, targetLufs = -11.0),
            ),
        )
        assertEquals(
            EffectiveNormalize(enabled = false, targetLufs = -22.0),
            effectiveNormalize(
                settings = NormalizeSettings(enabled = null, targetLufs = -22.0),
                global = GlobalNormalize(enabled = false, targetLufs = -11.0),
            ),
        )
    }

    @Test
    fun effectiveNormalizeUsesDesktopDefaultsWhenBothAreNull() {
        assertEquals(
            EffectiveNormalize(enabled = false, targetLufs = -16.0),
            effectiveNormalize(settings = null, global = null),
        )
        assertEquals(
            EffectiveNormalize(enabled = false, targetLufs = -16.0),
            effectiveNormalize(
                settings = NormalizeSettings(enabled = null, targetLufs = null),
                global = GlobalNormalize(enabled = null, targetLufs = null),
            ),
        )
    }

    @Test
    fun normalizeEnabledChoiceMapsOwnValueToTriState() {
        assertEquals(NormalizeEnabledChoice.Global, normalizeEnabledChoice(null))
        assertEquals(NormalizeEnabledChoice.On, normalizeEnabledChoice(true))
        assertEquals(NormalizeEnabledChoice.Off, normalizeEnabledChoice(false))
        assertEquals(null, normalizeEnabledValue(NormalizeEnabledChoice.Global))
        assertEquals(true, normalizeEnabledValue(NormalizeEnabledChoice.On))
        assertEquals(false, normalizeEnabledValue(NormalizeEnabledChoice.Off))
    }

    @Test
    fun clampNormalizeTargetClampsToRangeAndRoundsToHalfLufs() {
        assertEquals(-36.0, clampNormalizeTarget(-40.0), 0.001)
        assertEquals(-6.0, clampNormalizeTarget(-2.0), 0.001)
        assertEquals(-14.0, clampNormalizeTarget(-14.24), 0.001)
        assertEquals(-14.5, clampNormalizeTarget(-14.26), 0.001)
        assertEquals(-14.5, clampNormalizeTarget(-14.5), 0.001)
        assertEquals(-16.0, clampNormalizeTarget(-16.0), 0.001)
        assertEquals(-36.0, clampNormalizeTarget(-36.0), 0.001)
        assertEquals(-6.0, clampNormalizeTarget(-6.0), 0.001)
    }

    @Test
    fun retainedNormalizeTargetHoldsFinishedValueUntilSnapshotCatchesUp() {
        assertEquals(-14.0, retainedDisplayPct(externalPct = -16.0, retainedPct = -14.0), 0.001)
        assertEquals(false, shouldClearRetained(externalPct = -16.0, retainedPct = -14.0, retainedOriginPct = -16.0))
        assertEquals(true, shouldClearRetained(externalPct = -14.0, retainedPct = -14.0, retainedOriginPct = -16.0))
        assertEquals(-14.0, retainedDisplayPct(externalPct = -14.0, retainedPct = -14.0), 0.001)
    }

    @Test
    fun retainedNormalizeTargetYieldsWhenSnapshotMovesToANewValue() {
        assertEquals(-14.5, retainedDisplayPct(externalPct = -16.0, retainedPct = -14.5), 0.001)
        assertEquals(false, shouldClearRetained(externalPct = -15.5, retainedPct = -14.5, retainedOriginPct = -16.0))
        assertEquals(true, shouldClearRetained(externalPct = -10.0, retainedPct = -14.5, retainedOriginPct = -16.0))
        assertEquals(-11.0, retainedDisplayPct(externalPct = -11.0, retainedPct = null), 0.001)
    }

    @Test
    fun normalizeSettingsCommandCarriesBothOwnValues() {
        assertEquals(
            RemoteCommand.SetNormalizeSettings(projectId = "p1", enabled = null, targetLufs = null),
            normalizeSettingsCommand(projectId = "p1", enabled = null, targetLufs = null),
        )
        assertEquals(
            RemoteCommand.SetNormalizeSettings(projectId = "p1", enabled = true, targetLufs = -14.5),
            normalizeSettingsCommand(projectId = "p1", enabled = true, targetLufs = -14.26),
        )
        assertEquals(
            RemoteCommand.SetNormalizeSettings(projectId = "p1", enabled = false, targetLufs = -6.0),
            normalizeSettingsCommand(projectId = "p1", enabled = false, targetLufs = -2.0),
        )
    }

    @Test
    fun normalizeSettingsCommandTreatsNonFiniteTargetAsInherit() {
        assertEquals(
            RemoteCommand.SetNormalizeSettings(projectId = "p1", enabled = true, targetLufs = null),
            normalizeSettingsCommand(projectId = "p1", enabled = true, targetLufs = Double.NaN),
        )
        assertEquals(
            RemoteCommand.SetNormalizeSettings(projectId = "p1", enabled = true, targetLufs = null),
            normalizeSettingsCommand(projectId = "p1", enabled = true, targetLufs = Double.POSITIVE_INFINITY),
        )
    }
}
