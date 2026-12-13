namespace Aria.Core.Tests;

using Aria.Core.Commands;
using Aria.Core.Model;

public sealed class SetNormalizeSettingsTests
{
    private static AudioEq ProjectEq() => new(AudioEq.Flat.Bands.SetItem(0, new EqBand(63, 2, 1)));

    private static ProjectSettings ExistingSettings() => new(
        SmoothingEnabled: true,
        ManualCrossfade: TimeSpan.FromMilliseconds(400),
        Eq: ProjectEq(),
        GainOffsetDb: 1.0);

    [Fact]
    public void Merge_PreservesSmoothingEqAndGain()
    {
        using var h = new Harness();
        var track = TestShow.Track("a");
        var existing = ExistingSettings();
        var project = TestShow.Project("Main", TestShow.Entry(track)) with { Settings = existing };
        h.Submit(new LoadShow([track], [project], project.Id));

        var seq = h.Submit(new SetNormalizeSettings(project.Id, Enabled: true, TargetLufs: -14));

        Assert.Null(h.RejectionOf(seq));
        Assert.Equal(
            existing with { NormalizeEnabled = true, NormalizeTargetLufs = -14 },
            h.Snapshot.Show.Projects[0].Settings);
    }

    [Fact]
    public void ExplicitNulls_ClearOwnNormalizeValues_KeepOtherFields()
    {
        using var h = new Harness();
        var track = TestShow.Track("a");
        var existing = ExistingSettings() with { NormalizeEnabled = false, NormalizeTargetLufs = -20 };
        var project = TestShow.Project("Main", TestShow.Entry(track)) with { Settings = existing };
        h.Submit(new LoadShow([track], [project], project.Id));

        var seq = h.Submit(new SetNormalizeSettings(project.Id, Enabled: null, TargetLufs: null));

        Assert.Null(h.RejectionOf(seq));
        Assert.Equal(existing with { NormalizeEnabled = null, NormalizeTargetLufs = null }, h.Snapshot.Show.Projects[0].Settings);
    }

    [Fact]
    public void OutOfRangeTarget_RejectedWithReason_SettingsUnchanged()
    {
        using var h = new Harness();
        var track = TestShow.Track("a");
        var existing = ExistingSettings();
        var project = TestShow.Project("Main", TestShow.Entry(track)) with { Settings = existing };
        h.Submit(new LoadShow([track], [project], project.Id));

        var seq = h.Submit(new SetNormalizeSettings(project.Id, Enabled: true, TargetLufs: -50));

        Assert.Equal("lufs-out-of-range", h.RejectionOf(seq)!.Reason);
        Assert.Equal(existing, h.Snapshot.Show.Projects[0].Settings);
    }

    [Fact]
    public void UnknownProject_Rejected()
    {
        using var h = new Harness();
        var track = TestShow.Track("a");
        var project = TestShow.Project("Main", TestShow.Entry(track));
        h.Submit(new LoadShow([track], [project], project.Id));

        var seq = h.Submit(new SetNormalizeSettings(ProjectId.New(), Enabled: true, TargetLufs: -14));

        Assert.Equal("unknown-playlist", h.RejectionOf(seq)!.Reason);
    }
}
