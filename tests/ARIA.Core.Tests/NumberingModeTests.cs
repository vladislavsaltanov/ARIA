namespace Aria.Core.Tests;

using Aria.Core.Model;

public sealed class NumberingModeTests
{
    [Fact]
    public void Defaults_ProjectInherits_GlobalTracksOnly()
    {
        Assert.Null(ProjectSettings.Empty.Numbering);
        Assert.Equal(NumberingMode.TracksOnly, GlobalAudioSettings.Default.Numbering);
        Assert.Equal(NumberingMode.TracksOnly, new GlobalAudioSettings(0, false, 0, AudioEq.Flat, LimiterSettings.Default).Numbering);
    }

    [Theory]
    [InlineData(NumberingMode.All)]
    [InlineData(NumberingMode.TracksOnly)]
    [InlineData(NumberingMode.Off)]
    public void ProjectNullNumbering_ResolvesToGlobal(NumberingMode globalMode)
    {
        var global = GlobalAudioSettings.Default with { Numbering = globalMode };

        Assert.Equal(globalMode, ProjectSettings.Empty.EffectiveNumbering(global));
        Assert.Equal(globalMode, ProjectSettings.Empty.EffectiveNumbering(globalMode));
    }

    [Theory]
    [InlineData(NumberingMode.All, NumberingMode.Off)]
    [InlineData(NumberingMode.TracksOnly, NumberingMode.All)]
    [InlineData(NumberingMode.Off, NumberingMode.TracksOnly)]
    public void ProjectNumbering_WinsOverGlobal(NumberingMode projectMode, NumberingMode globalMode)
    {
        var project = new ProjectSettings(Numbering: projectMode);
        var global = GlobalAudioSettings.Default with { Numbering = globalMode };

        Assert.Equal(projectMode, project.EffectiveNumbering(global));
        Assert.Equal(projectMode, project.EffectiveNumbering(globalMode));
    }
}
