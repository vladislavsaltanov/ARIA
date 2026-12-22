namespace Aria.Core.Model;

using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record ProjectFileFade(
    [property: JsonPropertyName("seconds")] double Seconds,
    [property: JsonPropertyName("curve")] string Curve = "linear");

public sealed record ProjectFileTransition(
    [property: JsonPropertyName("kind")] string Kind = "cut",
    [property: JsonPropertyName("seconds")] double? Seconds = null);

public sealed record ProjectFileMarker(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("position")] double Position,
    [property: JsonPropertyName("action")] string Action = "stop",
    [property: JsonPropertyName("fade")] double? Fade = null);

public sealed record ProjectFileEqBand(
    [property: JsonPropertyName("freq")] double Freq,
    [property: JsonPropertyName("gain")] double Gain,
    [property: JsonPropertyName("q")] double Q);

public sealed record ProjectFileEq(
    [property: JsonPropertyName("bands")] List<ProjectFileEqBand>? Bands = null);

public sealed record ProjectFileSmoothing(
    [property: JsonPropertyName("enabled")] bool? Enabled = null,
    [property: JsonPropertyName("manualCrossfade")] double? ManualCrossfade = null,
    [property: JsonPropertyName("autoCrossfade")] double? AutoCrossfade = null,
    [property: JsonPropertyName("startFade")] double? StartFade = null,
    [property: JsonPropertyName("stopFade")] double? StopFade = null,
    [property: JsonPropertyName("seekFade")] double? SeekFade = null,
    [property: JsonPropertyName("markerFade")] double? MarkerFade = null);

public sealed record ProjectFileSettings(
    [property: JsonPropertyName("defaultEndAction")] string? DefaultEndAction = null,
    [property: JsonPropertyName("smoothing")] ProjectFileSmoothing? Smoothing = null,
    [property: JsonPropertyName("normalizeEnabled")] bool? NormalizeEnabled = null,
    [property: JsonPropertyName("normalizeTargetLufs")] double? NormalizeTargetLufs = null,
    [property: JsonPropertyName("eq")] ProjectFileEq? Eq = null,
    [property: JsonPropertyName("gainOffsetDb")] double? GainOffsetDb = null,
    [property: JsonPropertyName("countNotesInNumbering")] bool CountNotesInNumbering = false)
{
    private string? _numbering;
    private bool _numberingPresent;

    [JsonPropertyName("numbering")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? Numbering
    {
        get => _numbering;
        init
        {
            _numbering = value;
            _numberingPresent = true;
        }
    }

    [JsonIgnore]
    public bool NumberingPresent => _numberingPresent;
}

public sealed record ProjectFileAudio(
    [property: JsonPropertyName("gainDb")] double? GainDb = null,
    [property: JsonPropertyName("pan")] double? Pan = null,
    [property: JsonPropertyName("eq")] ProjectFileEq? Eq = null,
    [property: JsonPropertyName("normalizeEnabled")] bool? NormalizeEnabled = null,
    [property: JsonPropertyName("measuredLufs")] double? MeasuredLufs = null,
    [property: JsonPropertyName("normalizeTargetLufs")] double? NormalizeTargetLufs = null);

public sealed record ProjectFileEntry(
    [property: JsonPropertyName("file")] string? File,
    [property: JsonPropertyName("name")] string? Name = null,
    [property: JsonPropertyName("color")] string? Color = null,
    [property: JsonPropertyName("note")] string? Note = null,
    [property: JsonPropertyName("gainDb")] double? GainDb = null,
    [property: JsonPropertyName("end")] string? End = null,
    [property: JsonPropertyName("in")] ProjectFileFade? In = null,
    [property: JsonPropertyName("out")] ProjectFileFade? Out = null,
    [property: JsonPropertyName("cueIn")] double? CueIn = null,
    [property: JsonPropertyName("cueOut")] double? CueOut = null,
    [property: JsonPropertyName("transition")] ProjectFileTransition? Transition = null,
    [property: JsonPropertyName("markers")] List<ProjectFileMarker>? Markers = null,
    [property: JsonPropertyName("kind")] string? Kind = null,
    [property: JsonPropertyName("text")] string? Text = null,
    [property: JsonPropertyName("audio")] ProjectFileAudio? Audio = null);

public sealed record ProjectExportEntry(
    string? File,
    ProjectOverrides? Overrides = null,
    ProjectFileTransition? Transition = null,
    string? Text = null);

public sealed record ProjectFileScriptLine(
    [property: JsonPropertyName("at")] string At,
    [property: JsonPropertyName("text")] string? Text,
    [property: JsonPropertyName("tracks")] string[]? Tracks = null);

public sealed record ProjectFileScript(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("lines")] ProjectFileScriptLine[]? Lines = null);

public sealed record ProjectExportScriptLine(string At, string? Text, string[]? Tracks);

public sealed record ProjectExportScript(string Name, IEnumerable<ProjectExportScriptLine> Lines);

public sealed record ProjectFileDocument(
    [property: JsonPropertyName("format")] string Format,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("entries")] ImmutableArray<ProjectFileEntry> Entries,
    [property: JsonPropertyName("scripts")] ImmutableArray<ProjectFileScript> Scripts = default,
    [property: JsonPropertyName("settings")] ProjectFileSettings? Settings = null);

public sealed class ProjectFormatException(string reason) : Exception(reason);

public static class ProjectFormat
{
    public const string FormatId = "aria-project";

    public const string LegacyFormatId = "aria-playlist";

    public const int CurrentVersion = 5;

    public const int FirstProjectVersion = 2;

    public const int LegacyVersion = 1;

    public const string FileExtension = ".aria-project.json";

    public const string LegacyFileExtension = ".aria-playlist.json";

    private static readonly HashSet<string> TransitionKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "cut",
        "gap",
        "crossfade",
    };

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Export(string name, IEnumerable<ProjectExportEntry> entries) =>
        Export(name, entries, []);

    public static string Export(string name, IEnumerable<ProjectExportEntry> entries, IEnumerable<ProjectExportScript> scripts) =>
        Export(name, entries, scripts, null);

    public static string Export(string name, IEnumerable<ProjectExportEntry> entries, IEnumerable<ProjectExportScript> scripts, ProjectSettings? settings, NumberingMode globalNumbering = NumberingMode.TracksOnly)
    {
        var document = new ProjectFileDocument(
            FormatId,
            CurrentVersion,
            name,
            entries.Select(ToFileEntry).ToImmutableArray(),
            [.. scripts.Select(s => new ProjectFileScript(
                s.Name,
                [.. s.Lines.Select(l => new ProjectFileScriptLine(l.At, l.Text, l.Tracks))]))],
            ToFileSettings(settings, globalNumbering));
        return JsonSerializer.Serialize(document, Options);
    }

    public static ProjectFileDocument Import(string json)
    {
        ProjectFileDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<ProjectFileDocument>(json, Options);
        }
        catch (JsonException e)
        {
            throw new ProjectFormatException($"bad-json: {e.Message}");
        }
        if (document is null)
        {
            throw new ProjectFormatException("bad-json: пустой документ");
        }
        var legacy = string.Equals(document.Format, LegacyFormatId, StringComparison.Ordinal);
        if (!legacy && !string.Equals(document.Format, FormatId, StringComparison.Ordinal))
        {
            throw new ProjectFormatException($"bad-format: {document.Format}");
        }
        if (legacy ? document.Version != LegacyVersion : document.Version is < FirstProjectVersion or > CurrentVersion)
        {
            throw new ProjectFormatException($"bad-version: {document.Version}");
        }
        if (string.IsNullOrWhiteSpace(document.Name))
        {
            throw new ProjectFormatException("bad-name: пустое имя плейлиста");
        }
        if (document.Entries.IsDefaultOrEmpty)
        {
            throw new ProjectFormatException("bad-entries: плейлист пуст");
        }
        if (document.Settings is not null)
        {
            ProjectSettings settings;
            try
            {
                settings = ToSettings(document.Settings)!;
            }
            catch (ArgumentException)
            {
                throw new ProjectFormatException("bad-settings: eq-out-of-range");
            }
            if (ProjectSettingsValidation.Validate(settings) is { } reason)
            {
                throw new ProjectFormatException($"bad-settings: {reason}");
            }
        }
        foreach (var entry in document.Entries)
        {
            ValidateEntry(entry);
        }
        var scripts = document.Scripts.IsDefault ? [] : document.Scripts;
        foreach (var script in scripts)
        {
            ValidateScript(script);
        }
        return document with { Scripts = scripts };
    }

    private static void ValidateScript(ProjectFileScript script)
    {
        if (string.IsNullOrWhiteSpace(script.Name))
        {
            throw new ProjectFormatException("bad-script: пустое имя сценария");
        }
        if (script.Lines is null)
        {
            throw new ProjectFormatException($"bad-script: {script.Name.Trim()}: нет строк");
        }
    }

    public static ProjectOverrides? ToOverrides(ProjectFileEntry entry)
    {
        if (entry.Name is null
            && entry.Color is null
            && entry.Note is null
            && entry.GainDb is null
            && entry.End is null
            && entry.In is null
            && entry.Out is null
            && entry.CueIn is null
            && entry.CueOut is null
            && entry.Markers is null
            && entry.Audio is null)
        {
            return null;
        }
        return new ProjectOverrides(
            entry.Name,
            entry.Color,
            entry.Note,
            entry.GainDb,
            entry.End is null ? null : ParseEnd(entry.End),
            entry.In is null ? null : ParseFade(entry.In),
            entry.Out is null ? null : ParseFade(entry.Out),
            entry.CueIn is null ? null : TimeSpan.FromSeconds(entry.CueIn.Value),
            entry.CueOut is null ? null : TimeSpan.FromSeconds(entry.CueOut.Value),
            Audio: entry.Audio is null ? null : ToDomainAudio(entry.Audio),
            Markers: entry.Markers is null ? null : ToMarkers(entry.Markers));
    }

    private static ProjectFileEntry ToFileEntry(ProjectExportEntry entry)
    {
        var isNote = entry.Text is not null;
        return new(
            isNote ? null : entry.File,
            entry.Overrides?.Name,
            entry.Overrides?.Color,
            entry.Overrides?.Note,
            entry.Overrides?.GainDb,
            entry.Overrides?.EndAction?.ToString().ToLowerInvariant(),
            entry.Overrides?.In is null ? null : ToFileFade(entry.Overrides.In),
            entry.Overrides?.Out is null ? null : ToFileFade(entry.Overrides.Out),
            entry.Overrides?.CueIn?.TotalSeconds,
            entry.Overrides?.CueOut?.TotalSeconds,
            entry.Transition,
            entry.Overrides?.Markers is null
                ? null
                : [.. entry.Overrides.Markers.Value.Select(m => new ProjectFileMarker(m.Name, m.Position.TotalSeconds, m.Action.ToString().ToLowerInvariant(), m.Fade?.TotalSeconds))],
            isNote ? "note" : "track",
            entry.Text,
            entry.Overrides?.Audio is { } audio ? ToFileAudio(audio) : null);
    }

    public static ProjectSettings? ToSettings(ProjectFileSettings? settings)
    {
        if (settings is null)
        {
            return null;
        }
        ValidateSmoothingSeconds(settings.Smoothing);
        return new ProjectSettings(
            DefaultEndAction: settings.DefaultEndAction is null ? null : ParseSettingsEnd(settings.DefaultEndAction),
            SmoothingEnabled: settings.Smoothing?.Enabled,
            ManualCrossfade: ToDuration(settings.Smoothing?.ManualCrossfade),
            AutoCrossfade: ToDuration(settings.Smoothing?.AutoCrossfade),
            StartFade: ToDuration(settings.Smoothing?.StartFade),
            StopFade: ToDuration(settings.Smoothing?.StopFade),
            SeekFade: ToDuration(settings.Smoothing?.SeekFade),
            MarkerFade: ToDuration(settings.Smoothing?.MarkerFade),
            NormalizeEnabled: settings.NormalizeEnabled,
            NormalizeTargetLufs: settings.NormalizeTargetLufs,
            Eq: settings.Eq is null ? null : ToDomainEq(settings.Eq),
            GainOffsetDb: settings.GainOffsetDb,
            Numbering: ParseFileNumbering(settings));
    }

    private static ProjectFileSettings? ToFileSettings(ProjectSettings? settings, NumberingMode globalNumbering)
    {
        if (settings is null)
        {
            return null;
        }
        var smoothing = settings.SmoothingEnabled is null
            && settings.ManualCrossfade is null
            && settings.AutoCrossfade is null
            && settings.StartFade is null
            && settings.StopFade is null
            && settings.SeekFade is null
            && settings.MarkerFade is null
                ? null
                : new ProjectFileSmoothing(
                    settings.SmoothingEnabled,
                    settings.ManualCrossfade?.TotalSeconds,
                    settings.AutoCrossfade?.TotalSeconds,
                    settings.StartFade?.TotalSeconds,
                    settings.StopFade?.TotalSeconds,
                    settings.SeekFade?.TotalSeconds,
                    settings.MarkerFade?.TotalSeconds);
        return new ProjectFileSettings(
            settings.DefaultEndAction?.ToString().ToLowerInvariant(),
            smoothing,
            settings.NormalizeEnabled,
            settings.NormalizeTargetLufs,
            settings.Eq is null ? null : ToFileEq(settings.Eq),
            settings.GainOffsetDb,
            settings.EffectiveNumbering(globalNumbering) == NumberingMode.All)
        {
            Numbering = settings.Numbering?.ToString(),
        };
    }

    private static ProjectFileEq ToFileEq(AudioEq eq) =>
        new([.. eq.Bands.Select(b => new ProjectFileEqBand(b.FrequencyHz, b.GainDb, b.Q))]);

    private static AudioEq ToDomainEq(ProjectFileEq eq) =>
        AudioEq.Migrate([.. (eq.Bands ?? throw new ArgumentException("Equalizer requires exactly 8 bands.", nameof(eq))).Select(b => new EqBand((float)b.Freq, (float)b.Gain, (float)b.Q))]);

    private static ProjectFileAudio ToFileAudio(TrackAudioSettings audio) =>
        new(audio.GainDb, audio.Pan, ToFileEq(audio.Eq), audio.NormalizeEnabled, audio.MeasuredLufs, audio.NormalizeTargetLufs);

    private static TrackAudioSettings ToDomainAudio(ProjectFileAudio audio) =>
        new(audio.GainDb ?? 0, audio.Pan ?? 0, audio.Eq is null ? AudioEq.Flat : ToDomainEq(audio.Eq), audio.NormalizeEnabled, audio.MeasuredLufs, audio.NormalizeTargetLufs);

    private static TimeSpan? ToDuration(double? seconds) =>
        seconds is { } value ? TimeSpan.FromSeconds(value) : null;

    private static void ValidateSmoothingSeconds(ProjectFileSmoothing? smoothing)
    {
        if (smoothing is null)
        {
            return;
        }
        double?[] values =
        [
            smoothing.ManualCrossfade,
            smoothing.AutoCrossfade,
            smoothing.StartFade,
            smoothing.StopFade,
            smoothing.SeekFade,
            smoothing.MarkerFade,
        ];
        foreach (var seconds in values)
        {
            if (seconds is { } value && (!double.IsFinite(value) || value < 0 || value > 5))
            {
                throw new ProjectFormatException("bad-settings: smoothing-out-of-range");
            }
        }
    }

    private static bool SecondsOutOfRange(double value) =>
        !double.IsFinite(value) || Math.Abs(value) > TimeSpan.MaxValue.TotalSeconds - 1;

    private static NumberingMode? ParseFileNumbering(ProjectFileSettings settings)
    {
        if (settings.NumberingPresent)
        {
            if (settings.Numbering is null)
            {
                return null;
            }
            if (Enum.TryParse<NumberingMode>(settings.Numbering, ignoreCase: true, out var mode) && Enum.IsDefined(mode))
            {
                return mode;
            }
            throw new ProjectFormatException($"bad-settings: unknown-numbering: {settings.Numbering}");
        }
        return settings.CountNotesInNumbering ? NumberingMode.All : null;
    }

    private static EndAction ParseSettingsEnd(string value)
    {
        if (Enum.TryParse<EndAction>(value, ignoreCase: true, out var end) && Enum.IsDefined(end))
        {
            return end;
        }
        throw new ProjectFormatException($"bad-settings: unknown-end-action: {value}");
    }

    private static ImmutableArray<Marker> ToMarkers(List<ProjectFileMarker> markers) =>
        [.. markers.Select(ToMarker)];

    private static Marker ToMarker(ProjectFileMarker marker)
    {
        if (SecondsOutOfRange(marker.Position))
        {
            throw new ProjectFormatException($"bad-marker: позиция вне диапазона: {marker.Name}");
        }
        TimeSpan? fade = null;
        if (marker.Fade is { } fadeSeconds)
        {
            if (double.IsNaN(fadeSeconds) || double.IsInfinity(fadeSeconds)
                || fadeSeconds < 0 || fadeSeconds > MarkerValidation.FadeMax.TotalSeconds)
            {
                throw new ProjectFormatException($"bad-marker: затухание вне диапазона: {marker.Name}");
            }
            fade = TimeSpan.FromSeconds(fadeSeconds);
        }
        return new Marker(marker.Name, TimeSpan.FromSeconds(marker.Position), ParseMarkerAction(marker.Action), fade);
    }

    private static ProjectFileFade ToFileFade(Fade fade) =>
        new(fade.Duration.TotalSeconds, fade.Curve.ToString().ToLowerInvariant());

    private static void ValidateEntry(ProjectFileEntry entry)
    {
        var isNote = string.Equals(entry.Kind, "note", StringComparison.OrdinalIgnoreCase);
        if (entry.Kind is not null
            && !isNote
            && !string.Equals(entry.Kind, "track", StringComparison.OrdinalIgnoreCase))
        {
            throw new ProjectFormatException($"bad-entry: неизвестный kind: {entry.Kind}");
        }
        if (isNote)
        {
            if (!NoteContent.TryCreate(entry.Text, out _))
            {
                throw new ProjectFormatException("bad-note: пустой или слишком длинный текст заметки");
            }
            if (entry.File is not null)
            {
                throw new ProjectFormatException($"bad-note: у заметки не должно быть файла: {entry.File}");
            }
            return;
        }
        if (string.IsNullOrWhiteSpace(entry.File))
        {
            throw new ProjectFormatException("bad-entry: пустой путь к файлу");
        }
        if (entry.GainDb is < -80 or > 12)
        {
            throw new ProjectFormatException($"bad-entry: gainDb вне диапазона: {entry.File}");
        }
        if (entry.End is not null)
        {
            ParseEnd(entry.End);
        }
        if (entry.In is not null)
        {
            ParseFade(entry.In);
        }
        if (entry.Out is not null)
        {
            ParseFade(entry.Out);
        }
        if (entry.CueIn is < 0 || entry.CueOut is < 0)
        {
            throw new ProjectFormatException($"bad-entry: cue отрицательный: {entry.File}");
        }
        if (entry.CueIn is { } cueIn && SecondsOutOfRange(cueIn))
        {
            throw new ProjectFormatException($"bad-entry: cue вне диапазона: {entry.File}");
        }
        if (entry.CueOut is { } cueOut && SecondsOutOfRange(cueOut))
        {
            throw new ProjectFormatException($"bad-entry: cue вне диапазона: {entry.File}");
        }
        if (entry.Transition is not null && !TransitionKinds.Contains(entry.Transition.Kind))
        {
            throw new ProjectFormatException($"bad-entry: неизвестный переход: {entry.Transition.Kind}");
        }
        if (entry.Transition?.Seconds is < 0)
        {
            throw new ProjectFormatException($"bad-entry: переход отрицательный: {entry.File}");
        }
        if (entry.Audio is { } audio)
        {
            TrackAudioSettings domain;
            try
            {
                domain = ToDomainAudio(audio);
            }
            catch (ArgumentException)
            {
                throw new ProjectFormatException("bad-entry: audio: eq-out-of-range");
            }
            if (AudioValidation.ValidateTrack(domain) is { } audioReason)
            {
                throw new ProjectFormatException($"bad-entry: audio: {audioReason}");
            }
        }
        var markerReason = MarkerValidation.Validate(
            entry.Markers is null ? [] : ToMarkers(entry.Markers),
            TimeSpan.MaxValue);
        if (markerReason is not null)
        {
            throw new ProjectFormatException($"bad-marker: {markerReason}");
        }
    }

    private static MarkerAction ParseMarkerAction(string value)
    {
        if (string.Equals(value, "stop", StringComparison.OrdinalIgnoreCase))
        {
            return MarkerAction.Pause;
        }
        if (Enum.TryParse<MarkerAction>(value, ignoreCase: true, out var action))
        {
            return action;
        }
        throw new ProjectFormatException($"bad-marker: неизвестное действие: {value}");
    }

    private static EndAction ParseEnd(string value)
    {
        if (Enum.TryParse<EndAction>(value, ignoreCase: true, out var end) && Enum.IsDefined(end))
        {
            return end;
        }
        throw new ProjectFormatException($"bad-entry: неизвестное end: {value}");
    }

    private static Fade ParseFade(ProjectFileFade value)
    {
        if (value.Seconds < 0)
        {
            throw new ProjectFormatException("bad-entry: fade отрицательный");
        }
        if (SecondsOutOfRange(value.Seconds))
        {
            throw new ProjectFormatException("bad-entry: fade вне диапазона");
        }
        if (!Enum.TryParse<FadeCurve>(value.Curve, ignoreCase: true, out var curve))
        {
            throw new ProjectFormatException($"bad-entry: неизвестная кривая: {value.Curve}");
        }
        return new Fade(TimeSpan.FromSeconds(value.Seconds), curve);
    }
}
