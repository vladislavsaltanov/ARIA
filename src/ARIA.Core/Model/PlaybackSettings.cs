namespace Aria.Core.Model;

using System.Collections.Immutable;

public sealed record PlaybackSettings(
    string DisplayName,
    string? Color,
    double GainDb,
    EndAction EndAction,
    Fade In,
    Fade Out,
    TimeSpan CueIn,
    TimeSpan? CueOut,
    ImmutableArray<Marker> Markers,
    TrackAudioSettings Audio,
    TrackId? Backing);

public static class EffectiveSettings
{
    public static PlaybackSettings Resolve(TrackContent content, Track track, ProjectSettings? project, EndAction defaultEndAction, bool globalNormalizeEnabled)
    {
        var o = content.Overrides;
        var d = track.Defaults;
        var baseAudio = o?.Audio ?? d.Audio ?? TrackAudioSettings.Default;
        var audio = baseAudio with
        {
            NormalizeEnabled = o?.Audio?.NormalizeEnabled ?? d.Audio?.NormalizeEnabled
                               ?? project?.NormalizeEnabled ?? globalNormalizeEnabled,
            NormalizeTargetLufs = baseAudio.NormalizeTargetLufs ?? project?.NormalizeTargetLufs,
            Eq = project?.Eq is { } projectEq ? AddEq(baseAudio.Eq, projectEq) : baseAudio.Eq,
        };
        return new PlaybackSettings(
            DisplayName: o?.Name ?? track.DefaultName,
            Color: o?.Color,
            GainDb: Math.Clamp((o?.GainDb ?? d.GainDb) + (project?.GainOffsetDb ?? 0), -60, 12),
            EndAction: o?.EndAction ?? (d.EndAction != EndAction.Advance ? d.EndAction : project?.DefaultEndAction ?? defaultEndAction),
            In: o?.In ?? d.In ?? Fade.None,
            Out: o?.Out ?? d.Out ?? Fade.None,
            CueIn: o?.CueIn ?? TimeSpan.Zero,
            CueOut: o?.CueOut,
            Markers: o?.Markers ?? d.Markers ?? ImmutableArray<Marker>.Empty,
            Audio: audio,
            Backing: o?.Backing);
    }

    public static PlaybackSettings ForTrack(Track track, EndAction defaultEndAction = EndAction.Advance) =>
        Resolve(new TrackContent(track.Id), track, project: null, defaultEndAction, globalNormalizeEnabled: false);

    private static AudioEq AddEq(AudioEq baseEq, AudioEq projectEq) =>
        new([.. baseEq.Bands.Zip(projectEq.Bands, (band, projectBand) => new EqBand(
            Math.Abs(projectBand.GainDb) > 1e-9f ? projectBand.FrequencyHz : band.FrequencyHz,
            Math.Clamp(band.GainDb + projectBand.GainDb, -15f, 15f),
            Math.Abs(projectBand.GainDb) > 1e-9f ? projectBand.Q : band.Q))]);
}
