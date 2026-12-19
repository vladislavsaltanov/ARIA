namespace Aria.Core.Tests;

using System.Collections.Immutable;
using Aria.Core.Model;

public sealed class ProjectFormatTests
{
    [Fact]
    public void ExportImport_RoundTrips_NameOverridesAndTransition()
    {
        var entries = ImmutableArray.Create(
            new ProjectExportEntry(
                "/audio/one.flac",
                new ProjectOverrides("Утро", "#FF0000", "опенер", 1.5, EndAction.Advance,
                    new Fade(TimeSpan.FromSeconds(2), FadeCurve.Exponential),
                    new Fade(TimeSpan.FromSeconds(5), FadeCurve.SCurve),
                    TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(170)),
                new ProjectFileTransition("crossfade", 4)),
            new ProjectExportEntry("/audio/two.flac"));

        var json = ProjectFormat.Export("Вечер", entries);
        var document = ProjectFormat.Import(json);

        Assert.Equal("aria-project", document.Format);
        Assert.Equal(5, document.Version);
        Assert.Empty(document.Scripts);
        Assert.Equal("Вечер", document.Name);
        var first = Assert.Single(document.Entries.Take(1));
        Assert.Equal("/audio/one.flac", first.File);
        Assert.Equal("Утро", first.Name);
        Assert.Equal("#FF0000", first.Color);
        Assert.Equal("опенер", first.Note);
        Assert.Equal(1.5, first.GainDb);
        Assert.Equal("advance", first.End, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(2, first.In?.Seconds);
        Assert.Equal("exponential", first.In?.Curve, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(5, first.Out?.Seconds);
        Assert.Equal(1, first.CueIn);
        Assert.Equal(170, first.CueOut);
        Assert.Equal("crossfade", first.Transition?.Kind, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(4, first.Transition?.Seconds);
        var second = document.Entries[1];
        Assert.Equal("/audio/two.flac", second.File);
        Assert.Null(ProjectFormat.ToOverrides(second));
    }

    [Fact]
    public void Export_WritesV5()
    {
        var json = ProjectFormat.Export("Вечер", [new ProjectExportEntry("/audio/one.flac")]);
        var document = ProjectFormat.Import(json);

        Assert.Equal("aria-project", document.Format);
        Assert.Equal(5, document.Version);
        Assert.Equal("Вечер", document.Name);
        Assert.Equal("/audio/one.flac", Assert.Single(document.Entries).File);
        Assert.Empty(document.Scripts);
    }

    [Fact]
    public void Import_LegacyV1_MigratesEntriesWithoutLoss()
    {
        var json = """
            {
                "format": "aria-playlist", "version": 1, "name": "Вечер",
                "entries": [
                    {
                        "file": "/audio/one.flac", "name": "Утро", "color": "#FF0000",
                        "note": "опенер", "gainDb": 1.5, "end": "advance",
                        "in": { "seconds": 2, "curve": "exponential" },
                        "out": { "seconds": 5, "curve": "scurve" },
                        "cueIn": 1, "cueOut": 170,
                        "transition": { "kind": "crossfade", "seconds": 4 }
                    },
                    { "file": "/audio/two.flac" }
                ]
            }
            """;
        var document = ProjectFormat.Import(json);

        Assert.Equal("Вечер", document.Name);
        var first = Assert.Single(document.Entries.Take(1));
        Assert.Equal("/audio/one.flac", first.File);
        Assert.Equal("Утро", first.Name);
        Assert.Equal("#FF0000", first.Color);
        Assert.Equal("опенер", first.Note);
        Assert.Equal(1.5, first.GainDb);
        Assert.Equal("advance", first.End, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(2, first.In?.Seconds);
        Assert.Equal("exponential", first.In?.Curve, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(5, first.Out?.Seconds);
        Assert.Equal(1, first.CueIn);
        Assert.Equal(170, first.CueOut);
        Assert.Equal("crossfade", first.Transition?.Kind, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(4, first.Transition?.Seconds);
        Assert.Equal("/audio/two.flac", document.Entries[1].File);
        Assert.Empty(document.Scripts);
    }

    [Fact]
    public void ExportImport_RoundTrips_Scripts()
    {
        var scripts = new[]
        {
            new ProjectExportScript("Утро", new[]
            {
                new ProjectExportScriptLine("1:05", "открывашка", ["/audio/one.flac"]),
                new ProjectExportScriptLine("2:00", null, null),
            }),
            new ProjectExportScript("Финал", []),
        };
        var json = ProjectFormat.Export("Вечер", [new ProjectExportEntry("/audio/one.flac")], scripts);
        var document = ProjectFormat.Import(json);

        Assert.Equal("aria-project", document.Format);
        Assert.Equal(5, document.Version);
        Assert.Equal(2, document.Scripts.Length);
        Assert.Equal("Утро", document.Scripts[0].Name);
        Assert.Equal(2, document.Scripts[0].Lines?.Length);
        Assert.Equal("1:05", document.Scripts[0].Lines?[0].At);
        Assert.Equal("открывашка", document.Scripts[0].Lines?[0].Text);
        Assert.Equal("/audio/one.flac", Assert.Single(document.Scripts[0].Lines?[0].Tracks!));
        Assert.Equal("2:00", document.Scripts[0].Lines?[1].At);
        Assert.Equal("Финал", document.Scripts[1].Name);
        Assert.Empty(document.Scripts[1].Lines ?? []);
    }

    [Theory]
    [InlineData("{\"format\":\"aria-project\",\"version\":2,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\"}],\"scripts\":[{\"lines\":[]}]}", "bad-script")]
    [InlineData("{\"format\":\"aria-project\",\"version\":2,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\"}],\"scripts\":[{\"name\":\"  \",\"lines\":[]}]}", "bad-script")]
    [InlineData("{\"format\":\"aria-project\",\"version\":2,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\"}],\"scripts\":[{\"name\":\"Утро\"}]}", "bad-script")]
    [InlineData("{\"format\":\"aria-project\",\"version\":1,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\"}]}", "bad-version")]
    public void Import_V2_InvalidDocument_Throws(string json, string prefix)
    {
        var exception = Assert.Throws<ProjectFormatException>(() => ProjectFormat.Import(json));
        Assert.StartsWith(prefix, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ExportImport_RoundTripsNote()
    {
        var entries = ImmutableArray.Create(
            new ProjectExportEntry("/audio/one.flac"),
            new ProjectExportEntry(null, Text: "после фанфар — свет"));

        var json = ProjectFormat.Export("Вечер", entries);
        var document = ProjectFormat.Import(json);

        Assert.Equal(5, document.Version);
        Assert.Equal("track", document.Entries[0].Kind);
        Assert.Null(document.Entries[0].Text);
        var note = document.Entries[1];
        Assert.Equal("note", note.Kind);
        Assert.Null(note.File);
        Assert.Equal("после фанфар — свет", note.Text);
        Assert.Null(ProjectFormat.ToOverrides(note));
    }

    [Fact]
    public void Import_V2_WithoutKind_StillParses()
    {
        var json = """
            {
                "format": "aria-project", "version": 2, "name": "Вечер",
                "entries": [{ "file": "/audio/one.flac" }]
            }
            """;

        var document = ProjectFormat.Import(json);

        Assert.Equal(2, document.Version);
        Assert.Equal("/audio/one.flac", Assert.Single(document.Entries).File);
    }

    [Theory]
    [InlineData("{\"format\":\"aria-project\",\"version\":3,\"name\":\"Шоу\",\"entries\":[{\"kind\":\"note\",\"text\":\"  \"}]}", "bad-note")]
    [InlineData("{\"format\":\"aria-project\",\"version\":3,\"name\":\"Шоу\",\"entries\":[{\"kind\":\"note\"}]}", "bad-note")]
    [InlineData("{\"format\":\"aria-project\",\"version\":3,\"name\":\"Шоу\",\"entries\":[{\"kind\":\"note\",\"text\":\"a\",\"file\":\"a.flac\"}]}", "bad-note")]
    [InlineData("{\"format\":\"aria-project\",\"version\":3,\"name\":\"Шоу\",\"entries\":[{\"kind\":\"видео\",\"file\":\"a.flac\"}]}", "bad-entry")]
    [InlineData("{\"format\":\"aria-project\",\"version\":6,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\"}]}", "bad-version")]
    public void Import_InvalidNoteDocument_Throws(string json, string prefix)
    {
        var exception = Assert.Throws<ProjectFormatException>(() => ProjectFormat.Import(json));
        Assert.StartsWith(prefix, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ToOverrides_MapsAllFields()
    {
        var document = ProjectFormat.Import(ProjectFormat.Export("Шоу", ImmutableArray.Create(
            new ProjectExportEntry("/audio/one.flac",
                new ProjectOverrides(GainDb: -3, EndAction: EndAction.Replay)))));

        var overrides = ProjectFormat.ToOverrides(document.Entries[0]);
        Assert.NotNull(overrides);
        Assert.Equal(-3, overrides.GainDb);
        Assert.Equal(EndAction.Replay, overrides.EndAction);
    }

    [Theory]
    [InlineData("{\"format\":\"m3u\",\"version\":1,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\"}]}", "bad-format")]
    [InlineData("{\"format\":\"aria-playlist\",\"version\":2,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\"}]}", "bad-version")]
    [InlineData("{\"format\":\"aria-playlist\",\"version\":1,\"name\":\"  \",\"entries\":[{\"file\":\"a.flac\"}]}", "bad-name")]
    [InlineData("{\"format\":\"aria-playlist\",\"version\":1,\"name\":\"Шоу\",\"entries\":[]}", "bad-entries")]
    [InlineData("{\"format\":\"aria-playlist\",\"version\":1,\"name\":\"Шоу\",\"entries\":[{\"file\":\"  \"}]}", "bad-entry")]
    [InlineData("{\"format\":\"aria-playlist\",\"version\":1,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\",\"gainDb\":99}]}", "bad-entry")]
    [InlineData("{\"format\":\"aria-playlist\",\"version\":1,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\",\"end\":\"взрыв\"}]}", "bad-entry")]
    [InlineData("{\"format\":\"aria-playlist\",\"version\":1,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\",\"transition\":{\"kind\":\"телепорт\"}}]}", "bad-entry")]
    public void Import_InvalidDocument_Throws(string json, string prefix)
    {
        var exception = Assert.Throws<ProjectFormatException>(() => ProjectFormat.Import(json));
        Assert.StartsWith(prefix, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void V4_RoundTrip_SettingsAndEntryAudio()
    {
        var eq = new AudioEq([.. AudioEq.DefaultFrequencies.Select((f, i) => new EqBand(f, i == 0 ? 3f : 0f, 1f))]);
        var settings = new ProjectSettings(
            DefaultEndAction: EndAction.Pause,
            AutoCrossfade: TimeSpan.FromSeconds(2),
            NormalizeTargetLufs: -20,
            Eq: eq,
            Numbering: NumberingMode.All);
        var audio = new TrackAudioSettings(2, -0.5, AudioEq.Flat, NormalizeEnabled: true, NormalizeTargetLufs: -18);
        var entries = ImmutableArray.Create(new ProjectExportEntry(
            "/audio/one.flac",
            new ProjectOverrides(Audio: audio)));

        var json = ProjectFormat.Export("Вечер", entries, [], settings);
        var document = ProjectFormat.Import(json);

        Assert.Equal(5, document.Version);
        var importedSettings = ProjectFormat.ToSettings(document.Settings);
        Assert.NotNull(importedSettings);
        Assert.Equal(EndAction.Pause, importedSettings.DefaultEndAction);
        Assert.Null(importedSettings.SmoothingEnabled);
        Assert.Equal(TimeSpan.FromSeconds(2), importedSettings.AutoCrossfade);
        Assert.Null(importedSettings.ManualCrossfade);
        Assert.Null(importedSettings.StartFade);
        Assert.Null(importedSettings.StopFade);
        Assert.Null(importedSettings.SeekFade);
        Assert.Null(importedSettings.MarkerFade);
        Assert.Null(importedSettings.NormalizeEnabled);
        Assert.Equal(-20, importedSettings.NormalizeTargetLufs);
        Assert.Equal(3f, importedSettings.Eq!.Bands[0].GainDb);
        Assert.Equal(eq.Bands.Length, importedSettings.Eq.Bands.Length);
        foreach (var (expected, actual) in eq.Bands.Zip(importedSettings.Eq.Bands))
        {
            Assert.Equal(expected, actual);
        }
        Assert.Null(importedSettings.GainOffsetDb);
        Assert.Equal(NumberingMode.All, importedSettings.Numbering);

        var overrides = ProjectFormat.ToOverrides(document.Entries[0]);
        Assert.NotNull(overrides);
        Assert.NotNull(overrides.Audio);
        Assert.Equal(audio.GainDb, overrides.Audio.GainDb);
        Assert.Equal(audio.Pan, overrides.Audio.Pan);
        Assert.Equal(audio.NormalizeEnabled, overrides.Audio.NormalizeEnabled);
        Assert.Null(overrides.Audio.MeasuredLufs);
        Assert.Equal(audio.NormalizeTargetLufs, overrides.Audio.NormalizeTargetLufs);
        foreach (var (expected, actual) in audio.Eq.Bands.Zip(overrides.Audio.Eq.Bands))
        {
            Assert.Equal(expected, actual);
        }
    }

    [Theory]
    [InlineData("{\"countNotesInNumbering\":true}", NumberingMode.All)]
    [InlineData("{\"countNotesInNumbering\":false}", null)]
    [InlineData("{\"numbering\":\"TracksOnly\",\"countNotesInNumbering\":true}", NumberingMode.TracksOnly)]
    [InlineData("{\"numbering\":\"Off\",\"countNotesInNumbering\":true}", NumberingMode.Off)]
    [InlineData("{\"numbering\":\"All\",\"countNotesInNumbering\":false}", NumberingMode.All)]
    [InlineData("{}", null)]
    public void V4_Numbering_LoadsWithLegacyFallback(string settingsJson, NumberingMode? expected)
    {
        var json = "{\"format\":\"aria-project\",\"version\":4,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\"}],\"settings\":" + settingsJson + "}";

        var document = ProjectFormat.Import(json);

        Assert.Equal(expected, ProjectFormat.ToSettings(document.Settings)!.Numbering);
    }

    [Fact]
    public void V4_UnknownNumbering_Rejected()
    {
        var json = "{\"format\":\"aria-project\",\"version\":4,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\"}],\"settings\":{\"numbering\":\"Everything\"}}";

        var exception = Assert.Throws<ProjectFormatException>(() => ProjectFormat.Import(json));

        Assert.StartsWith("bad-settings: unknown-numbering", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NumberingMode.All, "\"countNotesInNumbering\": true")]
    [InlineData(NumberingMode.TracksOnly, "\"countNotesInNumbering\": false")]
    [InlineData(NumberingMode.Off, "\"countNotesInNumbering\": false")]
    public void Export_WritesNumbering_AndDowngradeLegacyBool(NumberingMode mode, string legacyJson)
    {
        var entries = ImmutableArray.Create(new ProjectExportEntry("/audio/one.flac"));

        var json = ProjectFormat.Export("Вечер", entries, [], new ProjectSettings(Numbering: mode));

        Assert.Contains($"\"numbering\": \"{mode}\"", json);
        Assert.Contains(legacyJson, json);
        Assert.Equal(mode, ProjectFormat.ToSettings(ProjectFormat.Import(json).Settings)!.Numbering);
    }

    [Fact]
    public void Export_InheritNumbering_WritesExplicitNull_WritesLegacyFalse()
    {
        var entries = ImmutableArray.Create(new ProjectExportEntry("/audio/one.flac"));

        var json = ProjectFormat.Export("Вечер", entries, [], new ProjectSettings());

        Assert.Contains("\"numbering\": null", json);
        Assert.Contains("\"countNotesInNumbering\": false", json);
        Assert.Null(ProjectFormat.ToSettings(ProjectFormat.Import(json).Settings)!.Numbering);
    }

    [Theory]
    [InlineData(null, NumberingMode.All, true)]
    [InlineData(null, NumberingMode.TracksOnly, false)]
    [InlineData(null, NumberingMode.Off, false)]
    [InlineData(NumberingMode.All, NumberingMode.Off, true)]
    [InlineData(NumberingMode.TracksOnly, NumberingMode.All, false)]
    [InlineData(NumberingMode.Off, NumberingMode.All, false)]
    public void Export_LegacyBool_IsEffectiveNumbering(NumberingMode? projectMode, NumberingMode globalMode, bool expectedLegacy)
    {
        var entries = ImmutableArray.Create(new ProjectExportEntry("/audio/one.flac"));

        var json = ProjectFormat.Export("Вечер", entries, [], new ProjectSettings(Numbering: projectMode), globalMode);

        Assert.Contains($"\"countNotesInNumbering\": {(expectedLegacy ? "true" : "false")}", json);
        if (projectMode is { } mode)
        {
            Assert.Contains($"\"numbering\": \"{mode}\"", json);
        }
        else
        {
            Assert.Contains("\"numbering\": null", json);
        }
    }

    [Fact]
    public void Export_InheritGlobalAll_RoundTripsAsInherit_WithLegacyTrue()
    {
        var entries = ImmutableArray.Create(new ProjectExportEntry("/audio/one.flac"));

        var json = ProjectFormat.Export("Вечер", entries, [], new ProjectSettings(), NumberingMode.All);

        Assert.Contains("\"countNotesInNumbering\": true", json);
        Assert.Contains("\"numbering\": null", json);
        Assert.Null(ProjectFormat.ToSettings(ProjectFormat.Import(json).Settings)!.Numbering);
    }

    [Fact]
    public void V3File_Imports_SettingsAndAudioNull()
    {
        var json = """
            {
                "format": "aria-project", "version": 3, "name": "Вечер",
                "entries": [{ "file": "/audio/one.flac" }]
            }
            """;

        var document = ProjectFormat.Import(json);

        Assert.Equal(3, document.Version);
        Assert.Null(document.Settings);
        var entry = Assert.Single(document.Entries);
        Assert.Null(entry.Audio);
        Assert.Null(ProjectFormat.ToOverrides(entry));
    }

    [Theory]
    [InlineData("{\"format\":\"aria-project\",\"version\":4,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\"}],\"settings\":{\"normalizeTargetLufs\":-50}}", "bad-settings: lufs-out-of-range")]
    [InlineData("{\"format\":\"aria-project\",\"version\":4,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\"}],\"settings\":{\"smoothing\":{\"autoCrossfade\":6}}}", "bad-settings: smoothing-out-of-range")]
    public void V4_BadSettings_Rejected(string json, string expected)
    {
        var exception = Assert.Throws<ProjectFormatException>(() => ProjectFormat.Import(json));
        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public void V4_BadEntryAudio_Rejected()
    {
        var json = """
            {
                "format": "aria-project", "version": 4, "name": "Шоу",
                "entries": [{
                    "file": "a.flac",
                    "audio": {
                        "gainDb": 0, "pan": 0,
                        "eq": { "bands": [
                            { "freq": 63, "gain": 99, "q": 1 },
                            { "freq": 160, "gain": 0, "q": 1 },
                            { "freq": 400, "gain": 0, "q": 1 },
                            { "freq": 1000, "gain": 0, "q": 1 },
                            { "freq": 2500, "gain": 0, "q": 1 },
                            { "freq": 6300, "gain": 0, "q": 1 },
                            { "freq": 12000, "gain": 0, "q": 1 }
                        ] }
                    }
                }]
            }
            """;

        var exception = Assert.Throws<ProjectFormatException>(() => ProjectFormat.Import(json));
        Assert.Equal("bad-entry: audio: eq-out-of-range", exception.Message);
    }

    [Fact]
    public void Import_BrokenJson_Throws()
    {
        Assert.Throws<ProjectFormatException>(() => ProjectFormat.Import("не json"));
    }

    [Fact]
    public void V4_NumericSettingsEnd_Rejected()
    {
        var json = """
            {
                "format": "aria-project", "version": 4, "name": "Шоу",
                "entries": [{ "file": "a.flac" }],
                "settings": { "defaultEndAction": "99" }
            }
            """;

        var exception = Assert.Throws<ProjectFormatException>(() => ProjectFormat.Import(json));
        Assert.Equal("bad-settings: unknown-end-action: 99", exception.Message);
    }

    [Fact]
    public void V4_NumericEntryEnd_Rejected()
    {
        var json = """
            {
                "format": "aria-project", "version": 4, "name": "Шоу",
                "entries": [{ "file": "a.flac", "end": "99" }]
            }
            """;

        var exception = Assert.Throws<ProjectFormatException>(() => ProjectFormat.Import(json));
        Assert.Equal("bad-entry: неизвестное end: 99", exception.Message);
    }

    [Fact]
    public void V4_HugeSettingsSmoothing_Rejected()
    {
        var json = """
            {
                "format": "aria-project", "version": 4, "name": "Шоу",
                "entries": [{ "file": "a.flac" }],
                "settings": { "smoothing": { "manualCrossfade": 1e300 } }
            }
            """;

        var exception = Assert.Throws<ProjectFormatException>(() => ProjectFormat.Import(json));
        Assert.Equal("bad-settings: smoothing-out-of-range", exception.Message);
    }

    [Fact]
    public void V4_HugeEntryFade_Rejected()
    {
        var json = """
            {
                "format": "aria-project", "version": 4, "name": "Шоу",
                "entries": [{ "file": "a.flac", "in": { "seconds": 1e300, "curve": "linear" } }]
            }
            """;

        var exception = Assert.Throws<ProjectFormatException>(() => ProjectFormat.Import(json));
        Assert.Equal("bad-entry: fade вне диапазона", exception.Message);
    }

    [Fact]
    public void V4_HugeEntryCue_Rejected()
    {
        var json = """
            {
                "format": "aria-project", "version": 4, "name": "Шоу",
                "entries": [{ "file": "a.flac", "cueIn": 1e300 }]
            }
            """;

        var exception = Assert.Throws<ProjectFormatException>(() => ProjectFormat.Import(json));
        Assert.Equal("bad-entry: cue вне диапазона: a.flac", exception.Message);
    }

    [Fact]
    public void V4_HugeMarkerPosition_Rejected()
    {
        var json = """
            {
                "format": "aria-project", "version": 4, "name": "Шоу",
                "entries": [{ "file": "a.flac", "markers": [{ "name": "m", "position": 1e300, "action": "stop" }] }]
            }
            """;

        var exception = Assert.Throws<ProjectFormatException>(() => ProjectFormat.Import(json));
        Assert.Equal("bad-marker: позиция вне диапазона: m", exception.Message);
    }

    [Fact]
    public void V5_MarkerFade_RoundTrips_AndLegacyMarkerInherits()
    {
        var entries = ImmutableArray.Create(new ProjectExportEntry(
            "/audio/a.flac",
            new ProjectOverrides(Markers:
            [
                new Marker("m", TimeSpan.FromSeconds(30), MarkerAction.Pause, TimeSpan.FromMilliseconds(400)),
                new Marker("n", TimeSpan.FromSeconds(40), MarkerAction.Pause),
            ])));

        var json = ProjectFormat.Export("Шоу", entries);
        var document = ProjectFormat.Import(json);
        var markers = ProjectFormat.ToOverrides(Assert.Single(document.Entries))!.Markers!.Value;

        Assert.Equal(TimeSpan.FromMilliseconds(400), markers[0].Fade);
        Assert.Null(markers[1].Fade);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(5.1)]
    [InlineData(1e300)]
    public void V5_MarkerFadeOutOfRange_Rejected(double fade)
    {
        var json = "{\"format\":\"aria-project\",\"version\":5,\"name\":\"Шоу\",\"entries\":[{\"file\":\"a.flac\",\"markers\":[{\"name\":\"m\",\"position\":30,\"action\":\"pause\",\"fade\":" + fade.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}]}]}";

        var exception = Assert.Throws<ProjectFormatException>(() => ProjectFormat.Import(json));
        Assert.Equal("bad-marker: затухание вне диапазона: m", exception.Message);
    }
}
