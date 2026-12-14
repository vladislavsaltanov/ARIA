namespace Aria.Core.Model;

public enum NumberingMode
{
    All,
    TracksOnly,
    Off,
}

public sealed record ProjectSettings(
    EndAction? DefaultEndAction = null,
    bool? SmoothingEnabled = null,
    TimeSpan? ManualCrossfade = null,
    TimeSpan? AutoCrossfade = null,
    TimeSpan? StartFade = null,
    TimeSpan? StopFade = null,
    TimeSpan? SeekFade = null,
    TimeSpan? MarkerFade = null,
    bool? NormalizeEnabled = null,
    double? NormalizeTargetLufs = null,
    AudioEq? Eq = null,
    double? GainOffsetDb = null,
    NumberingMode? Numbering = null)
{
    public static ProjectSettings Empty { get; } = new();

    public NumberingMode EffectiveNumbering(GlobalAudioSettings global) => Numbering ?? global.Numbering;

    public NumberingMode EffectiveNumbering(NumberingMode globalNumbering) => Numbering ?? globalNumbering;
}

public static class ProjectSettingsValidation
{
    private static readonly TimeSpan SmoothingMax = TimeSpan.FromSeconds(5);

    public static string? Validate(ProjectSettings value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (IsSmoothingOutOfRange(value.ManualCrossfade)
            || IsSmoothingOutOfRange(value.AutoCrossfade)
            || IsSmoothingOutOfRange(value.StartFade)
            || IsSmoothingOutOfRange(value.StopFade)
            || IsSmoothingOutOfRange(value.SeekFade)
            || IsSmoothingOutOfRange(value.MarkerFade))
        {
            return "smoothing-out-of-range";
        }
        if (value.NormalizeTargetLufs is < -36.0 or > -6.0)
        {
            return "lufs-out-of-range";
        }
        if (value.Eq is { } eq && AudioValidation.ValidateEq(eq) is { } eqReason)
        {
            return eqReason;
        }
        if (value.GainOffsetDb is < -60.0 or > 12.0)
        {
            return "gain-out-of-range";
        }
        return null;
    }

    private static bool IsSmoothingOutOfRange(TimeSpan? value) =>
        value is { } duration && (duration < TimeSpan.Zero || duration > SmoothingMax);
}
