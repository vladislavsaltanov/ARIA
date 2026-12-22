namespace Aria.Core.Tests;

using Aria.Core.Commands;
using Aria.Core.Model;

public sealed class ProjectSettingsResolveTests
{
    private static Track TrackWith(TrackAudioSettings? audio, EndAction endAction = EndAction.Advance, double gainDb = 0)
    {
        var track = TestShow.Track("song", endAction, gainDb: gainDb);
        return audio is null ? track : track with { Defaults = track.Defaults with { Audio = audio } };
    }

    private static TrackContent Content(Track track, ProjectOverrides? overrides = null) => new(track.Id, overrides);

    [Fact]
    public void ProjectEndAction_ExplicitAdvance_OverridesGlobalPause()
    {
        var track = TrackWith(null, EndAction.Advance);
        var project = new ProjectSettings(DefaultEndAction: EndAction.Advance);

        var settings = EffectiveSettings.Resolve(Content(track), track, project, EndAction.Pause, globalNormalizeEnabled: false);

        Assert.Equal(EndAction.Advance, settings.EndAction);
    }

    [Fact]
    public void ProjectEndAction_TrackNonAdvance_BeatsProject_EntryBeatsAll()
    {
        var track = TrackWith(null, EndAction.Stop);
        var project = new ProjectSettings(DefaultEndAction: EndAction.Pause);

        Assert.Equal(EndAction.Stop, EffectiveSettings.Resolve(Content(track), track, project, EndAction.Advance, false).EndAction);

        var entryContent = Content(track, new ProjectOverrides(EndAction: EndAction.Replay));
        Assert.Equal(EndAction.Replay, EffectiveSettings.Resolve(entryContent, track, project, EndAction.Advance, false).EndAction);
    }

    [Fact]
    public void GainOffset_AddsAndClamps()
    {
        var track = TrackWith(null, gainDb: 10);

        Assert.Equal(12, EffectiveSettings.Resolve(Content(track), track, new ProjectSettings(GainOffsetDb: 12), EndAction.Advance, false).GainDb);
        Assert.Equal(-60, EffectiveSettings.Resolve(Content(track), track, new ProjectSettings(GainOffsetDb: -100), EndAction.Advance, false).GainDb);
    }

    [Fact]
    public void Eq_AddsProjectBandsByIndex_Clamp15_FrequenciesFromTrack()
    {
        var baseEq = new AudioEq(AudioEq.Flat.Bands.SetItem(0, new EqBand(1000, 8, 2)));
        var projectEq = new AudioEq(AudioEq.Flat.Bands.SetItem(0, new EqBand(63, 10, 1)));
        var track = TrackWith(new TrackAudioSettings(0, 0, baseEq));
        var project = new ProjectSettings(Eq: projectEq);

        var band = EffectiveSettings.Resolve(Content(track), track, project, EndAction.Advance, false).Audio.Eq.Bands[0];

        Assert.Equal(new EqBand(63, 15, 1), band);
        Assert.Equal(baseEq, EffectiveSettings.Resolve(Content(track), track, new ProjectSettings(), EndAction.Advance, false).Audio.Eq);
        var flatProject = new AudioEq(AudioEq.Flat.Bands.SetItem(0, new EqBand(63, 0, 1)));
        Assert.Equal(new EqBand(1000, 8, 2), EffectiveSettings.Resolve(Content(track), track, new ProjectSettings(Eq: flatProject), EndAction.Advance, false).Audio.Eq.Bands[0]);
    }

    [Theory]
    [InlineData(false, true, true, true, false)]
    [InlineData(null, null, true, false, true)]
    [InlineData(null, false, null, true, false)]
    [InlineData(null, null, null, true, true)]
    public void NormalizeChain_EntryTrackProjectGlobal(bool? entry, bool? track, bool? project, bool global, bool expected)
    {
        var trackWithAudio = TrackWith(new TrackAudioSettings(0, 0, AudioEq.Flat, track));
        var content = entry is null
            ? Content(trackWithAudio)
            : Content(trackWithAudio, new ProjectOverrides(Audio: new TrackAudioSettings(0, 0, AudioEq.Flat, entry)));
        var projectSettings = new ProjectSettings(NormalizeEnabled: project);

        var settings = EffectiveSettings.Resolve(content, trackWithAudio, projectSettings, EndAction.Advance, global);

        Assert.Equal((bool?)expected, settings.Audio.NormalizeEnabled);
    }

    [Fact]
    public void NormalizeTarget_FallthroughEntryTrackProject()
    {
        var track = TrackWith(new TrackAudioSettings(0, 0, AudioEq.Flat, NormalizeTargetLufs: null));
        var project = new ProjectSettings(NormalizeTargetLufs: -20);

        var settings = EffectiveSettings.Resolve(Content(track), track, project, EndAction.Advance, false);

        Assert.Equal(-20, settings.Audio.NormalizeTargetLufs);
    }

    [Fact]
    public void Validation_ReturnsFirstViolationCode()
    {
        Assert.Null(ProjectSettingsValidation.Validate(ProjectSettings.Empty));
        Assert.Equal("smoothing-out-of-range", ProjectSettingsValidation.Validate(new ProjectSettings(ManualCrossfade: TimeSpan.FromSeconds(-1))));
        Assert.Equal("smoothing-out-of-range", ProjectSettingsValidation.Validate(new ProjectSettings(SeekFade: TimeSpan.FromSeconds(6))));
        Assert.Equal("lufs-out-of-range", ProjectSettingsValidation.Validate(new ProjectSettings(NormalizeTargetLufs: -50)));
        var badEq = new AudioEq(AudioEq.Flat.Bands.SetItem(0, new EqBand(1000, 20, 1)));
        Assert.Equal("eq-out-of-range", ProjectSettingsValidation.Validate(new ProjectSettings(Eq: badEq)));
        Assert.Equal("gain-out-of-range", ProjectSettingsValidation.Validate(new ProjectSettings(GainOffsetDb: 13)));
    }

    [Fact]
    public void SetProjectSettings_SetsClears_UnknownRejects_InvalidRejectsWithCode()
    {
        using var h = new Harness();
        var track = TestShow.Track("a");
        var project = TestShow.Project("Main", TestShow.Entry(track));
        h.Submit(new LoadShow([track], [project], project.Id));
        var value = new ProjectSettings(DefaultEndAction: EndAction.Pause, NormalizeTargetLufs: -20, GainOffsetDb: 3);

        var setSeq = h.Submit(new SetProjectSettings(project.Id, value));

        Assert.Null(h.RejectionOf(setSeq));
        Assert.Equal(value, h.Snapshot.Show.Projects[0].Settings);

        var invalidSeq = h.Submit(new SetProjectSettings(project.Id, new ProjectSettings(NormalizeTargetLufs: -50)));

        Assert.Equal("lufs-out-of-range", h.RejectionOf(invalidSeq)!.Reason);
        Assert.Equal(value, h.Snapshot.Show.Projects[0].Settings);

        var clearSeq = h.Submit(new SetProjectSettings(project.Id, null));

        Assert.Null(h.RejectionOf(clearSeq));
        Assert.Null(h.Snapshot.Show.Projects[0].Settings);

        var unknownSeq = h.Submit(new SetProjectSettings(ProjectId.New(), value));

        Assert.Equal("unknown-playlist", h.RejectionOf(unknownSeq)!.Reason);
    }
}
