namespace Aria.Remote.Tests;

using Aria.Core.Commands;
using Aria.Core.Model;

public sealed class SetProjectSettingsCodecTests
{
    private static string Json(string command) =>
        "{\"client\":\"c\",\"seq\":1,\"command\":" + command + "}";

    private static string EqJson(int bands = 7, double gainDb = 2)
    {
        var parts = AudioEq.DefaultFrequencies.Take(bands).Select(f =>
            "{\"freq_hz\":" + f + ",\"gain_db\":" + gainDb + ",\"q\":1}");
        return "{\"bands\":[" + string.Join(",", parts) + "]}";
    }

    [Fact]
    public void Parses_FullSettings_NestedObject()
    {
        var project = Guid.NewGuid();
        var command = "{\"type\":\"set_project_settings\",\"project\":\"" + project + "\",\"settings\":{"
            + "\"default_end_action\":\"pause\",\"smoothing_enabled\":true,"
            + "\"manual_crossfade_ms\":1000,\"auto_crossfade_ms\":2000,\"start_fade_ms\":100,"
            + "\"stop_fade_ms\":200,\"seek_fade_ms\":300,\"marker_fade_ms\":400,"
            + "\"normalize_enabled\":false,\"normalize_target_lufs\":-20,\"gain_offset_db\":-3,"
            + "\"numbering\":\"All\",\"eq\":" + EqJson() + "}}";

        Assert.True(CommandCodec.TryParse(Json(command), out _, out _, out var parsedCommand));
        var parsed = Assert.IsType<SetProjectSettings>(parsedCommand);
        Assert.Equal(new ProjectId(project), parsed.Project);
        var value = Assert.IsType<ProjectSettings>(parsed.Value);
        Assert.Equal(EndAction.Pause, value.DefaultEndAction);
        Assert.Equal(true, value.SmoothingEnabled);
        Assert.Equal(TimeSpan.FromMilliseconds(1000), value.ManualCrossfade);
        Assert.Equal(TimeSpan.FromMilliseconds(2000), value.AutoCrossfade);
        Assert.Equal(TimeSpan.FromMilliseconds(100), value.StartFade);
        Assert.Equal(TimeSpan.FromMilliseconds(200), value.StopFade);
        Assert.Equal(TimeSpan.FromMilliseconds(300), value.SeekFade);
        Assert.Equal(TimeSpan.FromMilliseconds(400), value.MarkerFade);
        Assert.Equal((bool?)false, value.NormalizeEnabled);
        Assert.Equal(-20, value.NormalizeTargetLufs);
        Assert.Equal(-3, value.GainOffsetDb);
        Assert.Equal(NumberingMode.All, value.Numbering);
        Assert.NotNull(value.Eq);
        Assert.Equal(7, value.Eq!.Bands.Length);
        Assert.Equal(new EqBand(63, 2, 1), value.Eq.Bands[0]);
        Assert.Equal(12000, value.Eq.Bands[6].FrequencyHz);
    }

    [Theory]
    [InlineData("set_project_settings", "project")]
    [InlineData("set_project_settings", "playlist")]
    [InlineData("set_playlist_settings", "project")]
    [InlineData("set_playlist_settings", "playlist")]
    public void Parses_PlaylistKeyAlias_AndPlaylistTypeAlias(string type, string key)
    {
        var project = Guid.NewGuid();
        var command = "{\"type\":\"" + type + "\",\"" + key + "\":\"" + project
            + "\",\"settings\":{\"smoothing_enabled\":true}}";

        Assert.True(CommandCodec.TryParse(Json(command), out _, out _, out var parsedCommand));
        var parsed = Assert.IsType<SetProjectSettings>(parsedCommand);
        Assert.Equal(new ProjectId(project), parsed.Project);
        Assert.Equal(true, Assert.IsType<ProjectSettings>(parsed.Value).SmoothingEnabled);
    }

    [Theory]
    [InlineData(",\"settings\":null")]
    [InlineData("")]
    public void SettingsNullOrAbsent_Clears(string settingsField)
    {
        var project = Guid.NewGuid();
        var command = "{\"type\":\"set_project_settings\",\"project\":\"" + project + "\"" + settingsField + "}";

        Assert.True(CommandCodec.TryParse(Json(command), out _, out _, out var parsedCommand));
        var parsed = Assert.IsType<SetProjectSettings>(parsedCommand);
        Assert.Equal(new ProjectId(project), parsed.Project);
        Assert.Null(parsed.Value);
    }

    [Fact]
    public void AbsentFields_AreNull_PresenceBoolPreserved()
    {
        var project = Guid.NewGuid();
        var command = "{\"type\":\"set_project_settings\",\"project\":\"" + project
            + "\",\"settings\":{\"normalize_enabled\":false}}";

        Assert.True(CommandCodec.TryParse(Json(command), out _, out _, out var parsedCommand));
        var value = Assert.IsType<ProjectSettings>(Assert.IsType<SetProjectSettings>(parsedCommand).Value);
        Assert.Equal((bool?)false, value.NormalizeEnabled);
        Assert.Null(value.DefaultEndAction);
        Assert.Null(value.SmoothingEnabled);
        Assert.Null(value.ManualCrossfade);
        Assert.Null(value.AutoCrossfade);
        Assert.Null(value.StartFade);
        Assert.Null(value.StopFade);
        Assert.Null(value.SeekFade);
        Assert.Null(value.MarkerFade);
        Assert.Null(value.NormalizeTargetLufs);
        Assert.Null(value.Eq);
        Assert.Null(value.GainOffsetDb);
        Assert.Null(value.Numbering);
    }

    [Theory]
    [InlineData("\"count_notes_in_numbering\":true", NumberingMode.All)]
    [InlineData("\"count_notes_in_numbering\":false", null)]
    [InlineData("\"numbering\":\"TracksOnly\"", NumberingMode.TracksOnly)]
    [InlineData("\"numbering\":\"Off\",\"count_notes_in_numbering\":true", NumberingMode.Off)]
    [InlineData("\"numbering\":null,\"count_notes_in_numbering\":true", null)]
    [InlineData("\"numbering\":\"All\",\"count_notes_in_numbering\":false", NumberingMode.All)]
    public void Numbering_NewKeyWins_LegacyBoolFallback(string fields, NumberingMode? expected)
    {
        var project = Guid.NewGuid();
        var command = "{\"type\":\"set_project_settings\",\"project\":\"" + project + "\",\"settings\":{" + fields + "}}";

        Assert.True(CommandCodec.TryParse(Json(command), out _, out _, out var parsedCommand));
        Assert.Equal(expected, Assert.IsType<ProjectSettings>(Assert.IsType<SetProjectSettings>(parsedCommand).Value).Numbering);
    }

    [Fact]
    public void Numbering_InvalidString_FailsToParse()
    {
        var project = Guid.NewGuid();
        var command = "{\"type\":\"set_project_settings\",\"project\":\"" + project + "\",\"settings\":{\"numbering\":\"Everything\"}}";

        Assert.False(CommandCodec.TryParse(Json(command), out _, out _, out _));
    }

    [Theory]
    [InlineData(",\"numbering\":\"Off\"", NumberingMode.Off)]
    [InlineData(",\"numbering\":\"All\"", NumberingMode.All)]
    [InlineData("", NumberingMode.TracksOnly)]
    public void GlobalAudio_Numbering_ParsesOrDefaultsToTracksOnly(string numberingField, NumberingMode expected)
    {
        var command = "{\"type\":\"set_global_audio\",\"pan\":0,\"mono\":false,\"hpf_hz\":0,\"eq\":" + EqJson()
            + ",\"limiter\":{\"enabled\":true,\"threshold_db\":-1,\"release_ms\":100}" + numberingField + "}";

        Assert.True(CommandCodec.TryParse(Json(command), out _, out _, out var parsedCommand));
        Assert.Equal(expected, Assert.IsType<SetGlobalAudio>(parsedCommand).Value.Numbering);
    }

    [Fact]
    public void InvalidEqBandCount_FailsToParse()
    {
        var project = Guid.NewGuid();
        var command = "{\"type\":\"set_project_settings\",\"project\":\"" + project
            + "\",\"settings\":{\"eq\":" + EqJson(bands: 6) + "}}";

        Assert.False(CommandCodec.TryParse(Json(command), out _, out _, out _));
    }

    [Fact]
    public void TrackAudio_AbsentNormalizeEnabled_IsNull_ExplicitFalse_IsFalse()
    {
        var track = Guid.NewGuid();
        var absent = "{\"type\":\"set_track_audio\",\"track\":\"" + track
            + "\",\"gain_db\":0,\"pan\":0,\"eq\":" + EqJson() + "}";
        var explicitFalse = "{\"type\":\"set_track_audio\",\"track\":\"" + track
            + "\",\"gain_db\":0,\"pan\":0,\"eq\":" + EqJson() + ",\"normalize_enabled\":false}";

        Assert.True(CommandCodec.TryParse(Json(absent), out _, out _, out var absentCommand));
        Assert.Null(Assert.IsType<SetTrackAudio>(absentCommand).Audio.NormalizeEnabled);

        Assert.True(CommandCodec.TryParse(Json(explicitFalse), out _, out _, out var falseCommand));
        Assert.Equal((bool?)false, Assert.IsType<SetTrackAudio>(falseCommand).Audio.NormalizeEnabled);
    }
}
