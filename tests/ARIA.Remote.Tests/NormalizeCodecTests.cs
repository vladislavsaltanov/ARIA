namespace Aria.Remote.Tests;

using Aria.Core.Commands;
using Aria.Core.Model;

public sealed class NormalizeCodecTests
{
    private static string Json(string command) =>
        "{\"client\":\"c\",\"seq\":1,\"command\":" + command + "}";

    [Fact]
    public void NormalizeTrack_Parses()
    {
        var track = Guid.NewGuid().ToString("N");

        Assert.True(CommandCodec.TryParse(Json("{\"type\":\"normalize_track\",\"track\":\"" + track + "\"}"), out _, out _, out var command));
        Assert.Equal(track, Assert.IsType<NormalizeTrack>(command).Track.Value.ToString("N"));
    }

    [Fact]
    public void NormalizeProject_Parses()
    {
        var id = Guid.NewGuid().ToString("N");

        Assert.True(CommandCodec.TryParse(Json("{\"type\":\"normalize_playlist\",\"playlist\":\"" + id + "\"}"), out _, out _, out var command));
        Assert.Equal(id, Assert.IsType<NormalizeProject>(command).Project.Value.ToString("N"));
    }

    [Fact]
    public void SetNormalizeSettings_ParsesEnabledAndTarget()
    {
        var id = Guid.NewGuid();

        Assert.True(CommandCodec.TryParse(Json("{\"type\":\"set_normalize_settings\",\"project\":\"" + id + "\",\"enabled\":true,\"target_lufs\":-14}"), out _, out _, out var command));
        var parsed = Assert.IsType<SetNormalizeSettings>(command);
        Assert.Equal(new ProjectId(id), parsed.Project);
        Assert.Equal(true, parsed.Enabled);
        Assert.Equal(-14, parsed.TargetLufs);
    }

    [Fact]
    public void SetNormalizeSettings_ExplicitNulls_ParseAsNull()
    {
        var id = Guid.NewGuid();

        Assert.True(CommandCodec.TryParse(Json("{\"type\":\"set_normalize_settings\",\"project\":\"" + id + "\",\"enabled\":null,\"target_lufs\":null}"), out _, out _, out var command));
        var parsed = Assert.IsType<SetNormalizeSettings>(command);
        Assert.Equal(new ProjectId(id), parsed.Project);
        Assert.Null(parsed.Enabled);
        Assert.Null(parsed.TargetLufs);
    }

    [Fact]
    public void SetNormalizeSettings_WrongTypedEnabled_FailsToParse()
    {
        var id = Guid.NewGuid();

        Assert.False(CommandCodec.TryParse(Json("{\"type\":\"set_normalize_settings\",\"project\":\"" + id + "\",\"enabled\":\"true\",\"target_lufs\":-14}"), out _, out _, out _));
    }

    [Fact]
    public void SetNormalizeSettings_WrongTypedTarget_FailsToParse()
    {
        var id = Guid.NewGuid();

        Assert.False(CommandCodec.TryParse(Json("{\"type\":\"set_normalize_settings\",\"project\":\"" + id + "\",\"enabled\":true,\"target_lufs\":\"-14\"}"), out _, out _, out _));
    }

    [Fact]
    public void SetNormalizeSettings_MissingProject_FailsToParse()
    {
        Assert.False(CommandCodec.TryParse(Json("{\"type\":\"set_normalize_settings\",\"enabled\":true,\"target_lufs\":-14}"), out _, out _, out _));
    }

    [Fact]
    public void SetNormalizeSettings_InvalidProjectGuid_FailsToParse()
    {
        Assert.False(CommandCodec.TryParse(Json("{\"type\":\"set_normalize_settings\",\"project\":\"not-a-guid\",\"enabled\":true,\"target_lufs\":-14}"), out _, out _, out _));
    }

    [Fact]
    public void SetNormalizeSettings_NonStringProject_FailsToParse()
    {
        Assert.False(CommandCodec.TryParse(Json("{\"type\":\"set_normalize_settings\",\"project\":123,\"enabled\":true,\"target_lufs\":-14}"), out _, out _, out _));
    }

    private static string GlobalJson(string extra = "") =>
        "{\"client\":\"c\",\"seq\":1,\"command\":{\"type\":\"set_global_audio\","
        + "\"pan\":0,\"mono\":false,\"hpf_hz\":0,\"eq\":{\"bands\":["
        + string.Join(",", AudioEq.DefaultFrequencies.Select(f =>
            "{\"freq_hz\":" + f + ",\"gain_db\":0,\"q\":1}"))
        + "]},\"limiter\":{\"enabled\":true,\"threshold_db\":-1,\"release_ms\":100}" + extra + "}}";

    [Fact]
    public void SetGlobalAudio_NewFields_Parse()
    {
        var json = GlobalJson(",\"normalize_target_lufs\":-23,\"normalize_enabled\":true,\"meter_zones\":{\"green_db\":-18,\"yellow_db\":-12,\"red_db\":-4}");

        Assert.True(CommandCodec.TryParse(json, out _, out _, out var command));
        var parsed = Assert.IsType<SetGlobalAudio>(command);
        Assert.Equal(-23, parsed.Value.NormalizeTargetLufs);
        Assert.True(parsed.Value.NormalizeEnabled);
        Assert.Equal(new LufsMeterZones(-18, -12, -4), parsed.Value.EffectiveZones);
    }

    [Fact]
    public void SetGlobalAudio_LegacyJson_UsesDefaults()
    {
        Assert.True(CommandCodec.TryParse(GlobalJson(), out _, out _, out var command));
        var parsed = Assert.IsType<SetGlobalAudio>(command);
        Assert.Equal(-16.0, parsed.Value.NormalizeTargetLufs);
        Assert.False(parsed.Value.NormalizeEnabled);
        Assert.Equal(LufsMeterZones.Default, parsed.Value.EffectiveZones);
    }

    [Fact]
    public void SetGlobalAudio_UnorderedZones_FailsToParse()
    {
        var json = GlobalJson(",\"meter_zones\":{\"green_db\":-9,\"yellow_db\":-15,\"red_db\":-5}");

        Assert.False(CommandCodec.TryParse(json, out _, out _, out _));
    }
}
