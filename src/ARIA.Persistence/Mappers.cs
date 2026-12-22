namespace Aria.Persistence;

using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aria.Core.Model;

internal static class DtoJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.General);

    public static string Serialize<T>(T value) where T : class =>
        JsonSerializer.Serialize(value, Options);

    public static T? Deserialize<T>(string json) where T : class =>
        JsonSerializer.Deserialize<T>(json, Options);
}

internal sealed class MarkerDto
{
    public string Name { get; set; } = string.Empty;
    public long PositionTicks { get; set; }
    public int Action { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? FadeTicks { get; set; }
}

internal sealed class EqBandDto
{
    public float FrequencyHz { get; set; }
    public float GainDb { get; set; }
    public float Q { get; set; }
}

internal sealed class EqDto
{
    public List<EqBandDto> Bands { get; set; } = [];
}

internal sealed class LimiterDto
{
    public bool Enabled { get; set; }
    public double ThresholdDb { get; set; }
    public double ReleaseMs { get; set; }
}

internal sealed class TrackAudioDto
{
    public double GainDb { get; set; }
    public double Pan { get; set; }
    public EqDto? Eq { get; set; }
    public bool? NormalizeEnabled { get; set; }
    public double? MeasuredLufs { get; set; }
    public double? NormalizeTargetLufs { get; set; }
}

internal sealed class GlobalAudioDto
{
    public double Pan { get; set; }
    public bool Mono { get; set; }
    public double HpfHz { get; set; }
    public EqDto? Eq { get; set; }
    public LimiterDto? Limiter { get; set; }
    public double NormalizeTargetLufs { get; set; } = -16.0;
    public bool NormalizeEnabled { get; set; }
    public MeterZonesDto? MeterZones { get; set; }
    public string? Numbering { get; set; }
}

internal sealed class MeterZonesDto
{
    public double GreenDb { get; set; } = -15.0;
    public double YellowDb { get; set; } = -9.0;
    public double RedDb { get; set; } = -5.0;
}

internal static class AudioMapper
{
    public static TrackAudioDto? ToDto(TrackAudioSettings? audio) =>
        audio is null
            ? null
            : new TrackAudioDto { GainDb = audio.GainDb, Pan = audio.Pan, Eq = ToDto(audio.Eq), NormalizeEnabled = audio.NormalizeEnabled, MeasuredLufs = audio.MeasuredLufs, NormalizeTargetLufs = audio.NormalizeTargetLufs };

    public static TrackAudioSettings? ToDomain(TrackAudioDto? dto) =>
        dto is null
            ? null
            : new TrackAudioSettings(dto.GainDb, dto.Pan, ToDomain(dto.Eq), dto.NormalizeEnabled, dto.MeasuredLufs, dto.NormalizeTargetLufs);

    public static GlobalAudioDto ToDto(GlobalAudioSettings audio) => new()
    {
        Pan = audio.Pan,
        Mono = audio.Mono,
        HpfHz = audio.HpfHz,
        Eq = ToDto(audio.Eq),
        Limiter = new LimiterDto { Enabled = audio.Limiter.Enabled, ThresholdDb = audio.Limiter.ThresholdDb, ReleaseMs = audio.Limiter.ReleaseMs },
        NormalizeTargetLufs = audio.NormalizeTargetLufs,
        NormalizeEnabled = audio.NormalizeEnabled,
        MeterZones = new MeterZonesDto { GreenDb = audio.EffectiveZones.GreenDb, YellowDb = audio.EffectiveZones.YellowDb, RedDb = audio.EffectiveZones.RedDb },
        Numbering = audio.Numbering.ToString(),
    };

    public static GlobalAudioSettings ToDomain(GlobalAudioDto? dto) =>
        dto is null
            ? GlobalAudioSettings.Default
            : new GlobalAudioSettings(
                dto.Pan,
                dto.Mono,
                dto.HpfHz,
                ToDomain(dto.Eq),
                dto.Limiter is null
                    ? LimiterSettings.Default
                    : new LimiterSettings(dto.Limiter.Enabled, dto.Limiter.ThresholdDb, dto.Limiter.ReleaseMs),
                dto.NormalizeTargetLufs is < -36.0 or > -6.0 ? -16.0 : dto.NormalizeTargetLufs,
                dto.MeterZones is null
                    ? null
                    : new LufsMeterZones(dto.MeterZones.GreenDb, dto.MeterZones.YellowDb, dto.MeterZones.RedDb),
                dto.NormalizeEnabled,
                ParseNumbering(dto.Numbering, NumberingMode.TracksOnly));

    public static ProjectSettingsDto? ToDto(ProjectSettings? settings, NumberingMode globalNumbering = NumberingMode.TracksOnly) =>
        settings is null
            ? null
            : new ProjectSettingsDto
            {
                DefaultEndAction = settings.DefaultEndAction is null ? null : (int)settings.DefaultEndAction,
                SmoothingEnabled = settings.SmoothingEnabled,
                ManualCrossfadeMs = settings.ManualCrossfade is null ? null : (long)settings.ManualCrossfade.Value.TotalMilliseconds,
                AutoCrossfadeMs = settings.AutoCrossfade is null ? null : (long)settings.AutoCrossfade.Value.TotalMilliseconds,
                StartFadeMs = settings.StartFade is null ? null : (long)settings.StartFade.Value.TotalMilliseconds,
                StopFadeMs = settings.StopFade is null ? null : (long)settings.StopFade.Value.TotalMilliseconds,
                SeekFadeMs = settings.SeekFade is null ? null : (long)settings.SeekFade.Value.TotalMilliseconds,
                MarkerFadeMs = settings.MarkerFade is null ? null : (long)settings.MarkerFade.Value.TotalMilliseconds,
                NormalizeEnabled = settings.NormalizeEnabled,
                NormalizeTargetLufs = settings.NormalizeTargetLufs,
                Eq = settings.Eq is null ? null : ToDto(settings.Eq),
                GainOffsetDb = settings.GainOffsetDb,
                Numbering = settings.Numbering?.ToString(),
                CountNotesInNumbering = settings.EffectiveNumbering(globalNumbering) == NumberingMode.All,
            };

    public static ProjectSettings? ToDomain(ProjectSettingsDto? dto) =>
        dto is null
            ? null
            : new ProjectSettings(
                DefaultEndAction: dto.DefaultEndAction is null ? null : (EndAction)dto.DefaultEndAction,
                SmoothingEnabled: dto.SmoothingEnabled,
                ManualCrossfade: dto.ManualCrossfadeMs is null ? null : TimeSpan.FromMilliseconds(dto.ManualCrossfadeMs.Value),
                AutoCrossfade: dto.AutoCrossfadeMs is null ? null : TimeSpan.FromMilliseconds(dto.AutoCrossfadeMs.Value),
                StartFade: dto.StartFadeMs is null ? null : TimeSpan.FromMilliseconds(dto.StartFadeMs.Value),
                StopFade: dto.StopFadeMs is null ? null : TimeSpan.FromMilliseconds(dto.StopFadeMs.Value),
                SeekFade: dto.SeekFadeMs is null ? null : TimeSpan.FromMilliseconds(dto.SeekFadeMs.Value),
                MarkerFade: dto.MarkerFadeMs is null ? null : TimeSpan.FromMilliseconds(dto.MarkerFadeMs.Value),
                NormalizeEnabled: dto.NormalizeEnabled,
                NormalizeTargetLufs: dto.NormalizeTargetLufs,
                Eq: dto.Eq is null ? null : ToDomain(dto.Eq),
                GainOffsetDb: dto.GainOffsetDb,
                Numbering: dto.NumberingPresent
                    ? dto.Numbering is null ? null : ParseNumberingOrNull(dto.Numbering)
                    : dto.CountNotesInNumbering == true ? NumberingMode.All : null);

    private static NumberingMode ParseNumbering(string? value, NumberingMode fallback) =>
        Enum.TryParse<NumberingMode>(value, ignoreCase: true, out var mode) && Enum.IsDefined(mode) ? mode : fallback;

    private static NumberingMode? ParseNumberingOrNull(string value) =>
        Enum.TryParse<NumberingMode>(value, ignoreCase: true, out var mode) && Enum.IsDefined(mode) ? mode : null;

    private static EqDto ToDto(AudioEq eq) => new()
    {
        Bands = [.. eq.Bands.Select(b => new EqBandDto { FrequencyHz = b.FrequencyHz, GainDb = b.GainDb, Q = b.Q })],
    };

    private static AudioEq ToDomain(EqDto? dto)
    {
        if (dto?.Bands is not { } bands || bands.Count is not (7 or 8) || bands.Any(b => b is null))
        {
            return AudioEq.Flat;
        }
        return AudioEq.Migrate([.. bands.Select(b => new EqBand(b.FrequencyHz, b.GainDb, b.Q))]);
    }
}

internal sealed class TrackDto
{
    public Guid Id { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public string DefaultName { get; set; } = string.Empty;
    public long DurationTicks { get; set; }
    public double GainDb { get; set; }
    public int EndAction { get; set; }
    public long? FadeInTicks { get; set; }
    public int? FadeInCurve { get; set; }
    public long? FadeOutTicks { get; set; }
    public int? FadeOutCurve { get; set; }
    public List<MarkerDto>? Markers { get; set; }
    public TrackAudioDto? Audio { get; set; }
    public double? Bpm { get; set; }
    public int? BeatsPerBar { get; set; }
    public long? FirstBeatTicks { get; set; }
}

internal sealed class OverridesDto
{
    public string? Name { get; set; }
    public string? Color { get; set; }
    public string? Note { get; set; }
    public double? GainDb { get; set; }
    public int? EndAction { get; set; }
    public long? InTicks { get; set; }
    public int? InCurve { get; set; }
    public long? OutTicks { get; set; }
    public int? OutCurve { get; set; }
    public long? CueInTicks { get; set; }
    public long? CueOutTicks { get; set; }
    public List<MarkerDto>? Markers { get; set; }
    public TrackAudioDto? Audio { get; set; }
    public Guid? Backing { get; set; }
}

internal sealed class EntryDto
{
    public Guid Id { get; set; }
    public Guid? TrackId { get; set; }
    public OverridesDto? Overrides { get; set; }
    public string? Text { get; set; }
}

internal sealed class ProjectSettingsDto
{
    public int? DefaultEndAction { get; set; }
    public bool? SmoothingEnabled { get; set; }
    public long? ManualCrossfadeMs { get; set; }
    public long? AutoCrossfadeMs { get; set; }
    public long? StartFadeMs { get; set; }
    public long? StopFadeMs { get; set; }
    public long? SeekFadeMs { get; set; }
    public long? MarkerFadeMs { get; set; }
    public bool? NormalizeEnabled { get; set; }
    public double? NormalizeTargetLufs { get; set; }
    public EqDto? Eq { get; set; }
    public double? GainOffsetDb { get; set; }

    private string? _numbering;
    private bool _numberingPresent;

    public string? Numbering
    {
        get => _numbering;
        set
        {
            _numbering = value;
            _numberingPresent = true;
        }
    }

    [JsonIgnore]
    public bool NumberingPresent => _numberingPresent;

    public bool? CountNotesInNumbering { get; set; }
}

internal sealed class ProjectDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public List<EntryDto> Entries { get; set; } = [];
    public ProjectSettingsDto? Settings { get; set; }
}

internal static class TrackMapper
{
    public static TrackDto ToDto(Track track)
    {
        var d = track.Defaults;
        return new TrackDto
        {
            Id = track.Id.Value,
            FilePath = track.FilePath,
            DefaultName = track.DefaultName,
            DurationTicks = track.Duration.Ticks,
            GainDb = d.GainDb,
            EndAction = (int)d.EndAction,
            FadeInTicks = d.In?.Duration.Ticks,
            FadeInCurve = d.In is null ? null : (int)d.In.Curve,
            FadeOutTicks = d.Out?.Duration.Ticks,
            FadeOutCurve = d.Out is null ? null : (int)d.Out.Curve,
            Markers = d.Markers is null
                ? null
                : [.. d.Markers.Value.Select(m => new MarkerDto { Name = m.Name, PositionTicks = m.Position.Ticks, Action = (int)m.Action, FadeTicks = m.Fade?.Ticks })],
            Audio = AudioMapper.ToDto(d.Audio),
            Bpm = d.Grid?.Bpm,
            BeatsPerBar = d.Grid?.BeatsPerBar,
            FirstBeatTicks = d.Grid?.FirstBeat.Ticks,
        };
    }

    public static Track ToDomain(TrackDto dto)
    {
        ImmutableArray<Marker>? markers = dto.Markers is null
            ? null
            : [.. dto.Markers.Select(m => new Marker(m.Name, new TimeSpan(m.PositionTicks), (MarkerAction)m.Action, m.FadeTicks is { } fadeTicks ? new TimeSpan(fadeTicks) : null))];
        return new Track(
            new TrackId(dto.Id),
            dto.FilePath,
            dto.DefaultName,
            new TimeSpan(dto.DurationTicks),
            new TrackDefaults(
                GainDb: dto.GainDb,
                EndAction: (EndAction)dto.EndAction,
                In: dto.FadeInTicks is null ? null : new Fade(new TimeSpan(dto.FadeInTicks.Value), (FadeCurve)dto.FadeInCurve!.Value),
                Out: dto.FadeOutTicks is null ? null : new Fade(new TimeSpan(dto.FadeOutTicks.Value), (FadeCurve)dto.FadeOutCurve!.Value),
                Markers: markers,
                Audio: AudioMapper.ToDomain(dto.Audio),
                Grid: dto.Bpm is { } bpm ? new BeatGrid(bpm, dto.BeatsPerBar ?? 4, new TimeSpan(dto.FirstBeatTicks ?? 0)) : null));
    }
}

internal static class ProjectMapper
{
    public static OverridesDto? ToDto(ProjectOverrides? overrides) =>
        overrides is null
            ? null
            : new OverridesDto
            {
                Name = overrides.Name,
                Color = overrides.Color,
                Note = overrides.Note,
                GainDb = overrides.GainDb,
                EndAction = overrides.EndAction is null ? null : (int)overrides.EndAction,
                InTicks = overrides.In?.Duration.Ticks,
                InCurve = overrides.In is null ? null : (int)overrides.In.Curve,
                OutTicks = overrides.Out?.Duration.Ticks,
                OutCurve = overrides.Out is null ? null : (int)overrides.Out.Curve,
                CueInTicks = overrides.CueIn?.Ticks,
                CueOutTicks = overrides.CueOut?.Ticks,
                Markers = overrides.Markers is null
                    ? null
                    : [.. overrides.Markers.Value.Select(m => new MarkerDto { Name = m.Name, PositionTicks = m.Position.Ticks, Action = (int)m.Action, FadeTicks = m.Fade?.Ticks })],
                Audio = AudioMapper.ToDto(overrides.Audio),
                Backing = overrides.Backing?.Value,
            };

    public static ProjectOverrides? ToDomain(OverridesDto? dto) =>
        dto is null
            ? null
            : new ProjectOverrides(
                Name: dto.Name,
                Color: dto.Color,
                Note: dto.Note,
                GainDb: dto.GainDb,
                EndAction: dto.EndAction is null ? null : (EndAction)dto.EndAction,
                In: dto.InTicks is null ? null : new Fade(new TimeSpan(dto.InTicks.Value), (FadeCurve)dto.InCurve!.Value),
                Out: dto.OutTicks is null ? null : new Fade(new TimeSpan(dto.OutTicks.Value), (FadeCurve)dto.OutCurve!.Value),
                CueIn: dto.CueInTicks is null ? null : new TimeSpan(dto.CueInTicks.Value),
                CueOut: dto.CueOutTicks is null ? null : new TimeSpan(dto.CueOutTicks.Value),
                Markers: dto.Markers is null
                    ? null
                    : [.. dto.Markers.Select(m => new Marker(m.Name, new TimeSpan(m.PositionTicks), (MarkerAction)m.Action, m.FadeTicks is { } fadeTicks ? new TimeSpan(fadeTicks) : null))],
                Audio: AudioMapper.ToDomain(dto.Audio),
                Backing: dto.Backing is { } backing ? new TrackId(backing) : null);

    public static EntryDto ToDto(ProjectEntry entry) => entry.Content switch
    {
        TrackContent track => new EntryDto { Id = entry.Id.Value, TrackId = track.TrackId.Value, Overrides = ToDto(track.Overrides) },
        NoteContent note => new EntryDto { Id = entry.Id.Value, Text = note.Text },
        _ => throw new InvalidOperationException($"unknown entry content: {entry.Content.GetType().Name}"),
    };

    public static ProjectEntry? ToDomain(EntryDto dto)
    {
        if (dto.TrackId is { } trackId)
        {
            return new ProjectEntry(new EntryId(dto.Id), new TrackContent(new TrackId(trackId), ToDomain(dto.Overrides)));
        }
        return NoteContent.TryCreate(dto.Text, out var note) && note is not null
            ? new ProjectEntry(new EntryId(dto.Id), note)
            : null;
    }

    public static ProjectDto ToDto(Project project, NumberingMode globalNumbering = NumberingMode.TracksOnly) => new()
    {
        Id = project.Id.Value,
        Name = project.Name,
        Entries = [.. project.Entries.Select(ToDto)],
        Settings = AudioMapper.ToDto(project.Settings, globalNumbering),
    };

    public static Project ToDomain(ProjectDto dto) => new(
        new ProjectId(dto.Id),
        dto.Name,
        [.. dto.Entries.Select(ToDomain).OfType<ProjectEntry>()],
        AudioMapper.ToDomain(dto.Settings));
}

internal static class ScriptMapper
{
    public static ScriptDto ToDto(Script script) => new()
    {
        Id = script.Id.Value,
        Name = script.Name,
        ProjectId = script.Project?.Value,
        Lines = [.. script.Lines.Select(line => new ScriptLineDto
        {
            Id = line.Id.Value,
            AtElapsedTicks = line.AtElapsed.Ticks,
            Text = line.Text,
            Mentions = [.. line.Mentions.Select(m => m.Track.Value)],
        })],
    };

    public static Script ToDomain(ScriptDto dto) => new(
        new ScriptId(dto.Id),
        dto.Name,
        [.. dto.Lines.Select(line => new ScriptLine(
            new ScriptLineId(line.Id),
            new TimeSpan(line.AtElapsedTicks),
            line.Text,
            [.. line.Mentions.Select(id => new Mention(new TrackId(id)))]))],
        dto.ProjectId is null ? null : new ProjectId(dto.ProjectId.Value));
}
