namespace Aria.Core.Tests;

using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Playback;

public sealed class ProjectSmoothingTests
{
    private static Smoothing Enabled(
        int manualMs = 400,
        int autoMs = 900,
        int startMs = 250,
        int stopMs = 300,
        int seekMs = 350,
        int markerMs = 250) => new(
            true,
            TimeSpan.FromMilliseconds(manualMs),
            TimeSpan.FromMilliseconds(autoMs),
            TimeSpan.FromMilliseconds(startMs),
            TimeSpan.FromMilliseconds(stopMs),
            TimeSpan.FromMilliseconds(seekMs),
            TimeSpan.FromMilliseconds(markerMs));

    [Fact]
    public void AutoCrossfade_UsesOutgoingProjectsSmoothing_NotIncoming()
    {
        var monitor = new PlaybackMonitor();
        using var h = new Harness(monitor);
        var t1 = TestShow.Track("one");
        var t2 = TestShow.Track("two");
        var entryA = TestShow.Entry(t1);
        var entryB = TestShow.Entry(t2);
        var projectA = TestShow.Project("A", entryA) with { Settings = new ProjectSettings(ManualCrossfade: TimeSpan.FromSeconds(2)) };
        var projectB = TestShow.Project("B", entryB) with { Settings = new ProjectSettings(ManualCrossfade: TimeSpan.FromMilliseconds(100)) };
        h.Submit(new LoadShow([t1, t2], [projectA, projectB], projectA.Id));
        h.Submit(new SetSmoothing(Enabled(manualMs: 400, autoMs: 900)));
        h.Submit(new Play());
        h.Submit(new EnqueueEntry(entryB.Id));
        var handle = h.Engine.Created[0].Handle;

        monitor.Publish(handle, t1.Duration - TimeSpan.FromSeconds(3));

        Assert.Single(h.Engine.Created);

        monitor.Publish(handle, t1.Duration - TimeSpan.FromSeconds(1));

        Assert.Equal(2, h.Engine.Created.Count);
        var old = h.Engine.Created[0];
        var fadeOut = Assert.Single(old.Mixes, m => m.Fade is { StopWhenDone: true }).Fade!;
        Assert.Equal(TimeSpan.FromSeconds(2), fadeOut.Duration);
        var fresh = h.Engine.Last!;
        Assert.Equal(TimeSpan.FromSeconds(2), fresh.Mixes[0].Fade!.Duration);
        Assert.Equal(TimeSpan.FromMilliseconds(100), h.Engine.Smoothings[^1].ManualCrossfade);
        Assert.Equal(t2.Id, h.Transport.Current!.TrackId);
    }

    [Fact]
    public void TrackOnly_Play_UsesGlobalSmoothing()
    {
        using var h = new Harness();
        var track = TestShow.Track("one");
        var project = TestShow.Project("Main", TestShow.Entry(track));
        var global = Enabled(manualMs: 800);
        h.Submit(new LoadShow([track], [project], project.Id));
        h.Submit(new SetSmoothing(global));
        h.Engine.Smoothings.Clear();

        h.Submit(new PlayTrack(track.Id));

        Assert.Equal(global, Assert.Single(h.Engine.Smoothings));
    }

    [Fact]
    public void Preview_DoesNotPushSmoothingToEngine()
    {
        using var h = new Harness();
        var track = TestShow.Track("one");
        var entry = TestShow.Entry(track);
        var project = TestShow.Project("Main", entry) with { Settings = new ProjectSettings(ManualCrossfade: TimeSpan.FromMilliseconds(100)) };
        h.Submit(new LoadShow([track], [project], project.Id));
        h.Submit(new SetSmoothing(Enabled(manualMs: 800)));
        var before = h.Engine.Smoothings.Count;

        h.Submit(new StartPreviewTrack(track.Id, entry.Id));

        Assert.Single(h.Engine.PreviewStarts);
        Assert.Equal(before, h.Engine.Smoothings.Count);
    }

    [Fact]
    public void SetProjectSettings_PlayingEntry_PushesResolvedLiveAudio()
    {
        using var h = new Harness();
        var track = TestShow.Track("one");
        track = track with { Defaults = track.Defaults with { Audio = new TrackAudioSettings(0, 0, AudioEq.Flat) } };
        var entry = TestShow.Entry(track);
        var project = TestShow.Project("Main", entry);
        h.Submit(new LoadShow([track], [project], project.Id));
        h.Submit(new Play());
        var handle = h.Engine.Last!.Handle;
        var projectEq = new AudioEq(AudioEq.Flat.Bands.SetItem(1, new EqBand(160, 6, 1)));

        var seq = h.Submit(new SetProjectSettings(project.Id, new ProjectSettings(Eq: projectEq)));

        Assert.Null(h.RejectionOf(seq));
        var push = Assert.Single(h.Engine.VoiceAudios);
        Assert.Equal(handle, push.Handle);
        Assert.Equal(6f, push.Audio.Eq.Bands[1].GainDb);
        Assert.Equal(0f, push.Audio.Eq.Bands[0].GainDb);

        h.Engine.VoiceAudios.Clear();
        var pauseSeq = h.Submit(new SetProjectSettings(project.Id, new ProjectSettings(Eq: projectEq, DefaultEndAction: EndAction.Pause)));

        Assert.Null(h.RejectionOf(pauseSeq));
        Assert.Equal(EndAction.Pause, h.Transport.Current!.EndAction);
        var pausePush = Assert.Single(h.Engine.VoiceAudios);
        Assert.Equal(6f, pausePush.Audio.Eq.Bands[1].GainDb);
    }

    [Fact]
    public void SetProjectSettings_GainOffset_PushesDeltaEncodedGain()
    {
        using var h = new Harness();
        var track = TestShow.Track("one");
        track = track with { Defaults = track.Defaults with { Audio = new TrackAudioSettings(2, 0, AudioEq.Flat) } };
        var entry = TestShow.Entry(track);
        var project = TestShow.Project("Main", entry);
        h.Submit(new LoadShow([track], [project], project.Id));
        h.Submit(new Play());

        var noChangeSeq = h.Submit(new SetProjectSettings(project.Id, new ProjectSettings()));

        Assert.Null(h.RejectionOf(noChangeSeq));
        Assert.Equal(2, Assert.Single(h.Engine.VoiceAudios).Audio.GainDb);

        h.Engine.VoiceAudios.Clear();
        var offsetSeq = h.Submit(new SetProjectSettings(project.Id, new ProjectSettings(GainOffsetDb: -6)));

        Assert.Null(h.RejectionOf(offsetSeq));
        Assert.Equal(-4, Assert.Single(h.Engine.VoiceAudios).Audio.GainDb);

        h.Engine.VoiceAudios.Clear();
        var reducedSeq = h.Submit(new SetProjectSettings(project.Id, new ProjectSettings(GainOffsetDb: -2)));

        Assert.Null(h.RejectionOf(reducedSeq));
        Assert.Equal(0, Assert.Single(h.Engine.VoiceAudios).Audio.GainDb);
    }

    [Fact]
    public void SetProjectSettings_GainOffsetClamp_PositiveSaturation_MatchesFreshStart()
    {
        using var h = new Harness();
        var track = TestShow.Track("one", gainDb: 8);
        track = track with { Defaults = track.Defaults with { Audio = new TrackAudioSettings(8, 0, AudioEq.Flat) } };
        var entry = TestShow.Entry(track);
        var project = TestShow.Project("Main", entry);
        h.Submit(new LoadShow([track], [project], project.Id));
        h.Submit(new Play());

        var seq = h.Submit(new SetProjectSettings(project.Id, new ProjectSettings(GainOffsetDb: 12)));

        Assert.Null(h.RejectionOf(seq));
        Assert.Equal(12, Assert.Single(h.Engine.VoiceAudios).Audio.GainDb);
    }

    [Fact]
    public void SetProjectSettings_GainOffsetClamp_NegativeSaturation_MatchesFreshStart()
    {
        using var h = new Harness();
        var track = TestShow.Track("one", gainDb: -20);
        track = track with { Defaults = track.Defaults with { Audio = new TrackAudioSettings(-20, 0, AudioEq.Flat) } };
        var entry = TestShow.Entry(track);
        var project = TestShow.Project("Main", entry);
        h.Submit(new LoadShow([track], [project], project.Id));
        h.Submit(new Play());

        var seq = h.Submit(new SetProjectSettings(project.Id, new ProjectSettings(GainOffsetDb: -60)));

        Assert.Null(h.RejectionOf(seq));
        Assert.Equal(-60, Assert.Single(h.Engine.VoiceAudios).Audio.GainDb);
    }

    [Fact]
    public void SeekWithCrossfade_ReResolves_LiveProjectEditsSurvive()
    {
        using var h = new Harness();
        var track = TestShow.Track("one");
        track = track with { Defaults = track.Defaults with { Audio = new TrackAudioSettings(0, 0, AudioEq.Flat) } };
        var entry = TestShow.Entry(track);
        var project = TestShow.Project("Main", entry);
        h.Submit(new LoadShow([track], [project], project.Id));
        h.Submit(new Play());
        h.Submit(new SetSmoothing(Enabled(seekMs: 350)));
        var projectEq = new AudioEq(AudioEq.Flat.Bands.SetItem(1, new EqBand(160, 6, 1)));
        h.Submit(new SetProjectSettings(project.Id, new ProjectSettings(Eq: projectEq, GainOffsetDb: -6)));
        var before = h.Engine.Created.Count;

        h.Submit(new SeekTo(TimeSpan.FromSeconds(30)));

        Assert.Equal(before + 1, h.Engine.Created.Count);
        var fresh = h.Engine.Last!;
        Assert.Equal(6f, fresh.Source.Audio!.Eq.Bands[1].GainDb);
        Assert.Equal(-6, fresh.Mixes[0].GainDb);
    }

    [Fact]
    public void Replay_ReResolves_LiveProjectEditsSurvive()
    {
        using var h = new Harness();
        var track = TestShow.Track("one");
        track = track with { Defaults = track.Defaults with { Audio = new TrackAudioSettings(0, 0, AudioEq.Flat) } };
        var entry = TestShow.Entry(track);
        var project = TestShow.Project("Main", entry);
        h.Submit(new LoadShow([track], [project], project.Id));
        h.Submit(new Play());
        var projectEq = new AudioEq(AudioEq.Flat.Bands.SetItem(1, new EqBand(160, 6, 1)));
        h.Submit(new SetProjectSettings(project.Id, new ProjectSettings(Eq: projectEq, GainOffsetDb: -6)));
        var before = h.Engine.Created.Count;

        h.Submit(new Replay());

        Assert.Equal(before + 1, h.Engine.Created.Count);
        var fresh = h.Engine.Last!;
        Assert.Equal(6f, fresh.Source.Audio!.Eq.Bands[1].GainDb);
        Assert.Equal(-6, fresh.Mixes[0].GainDb);
    }

    [Fact]
    public void SetSmoothing_WhileProjectDeckPlaying_PushesDeckEffectiveSmoothing()
    {
        using var h = new Harness();
        var track = TestShow.Track("one");
        var entry = TestShow.Entry(track);
        var project = TestShow.Project("Main", entry) with { Settings = new ProjectSettings(ManualCrossfade: TimeSpan.FromSeconds(2)) };
        h.Submit(new LoadShow([track], [project], project.Id));
        h.Submit(new SetSmoothing(Enabled(manualMs: 400, autoMs: 900)));
        h.Submit(new Play());
        h.Engine.Smoothings.Clear();

        h.Submit(new SetSmoothing(Enabled(manualMs: 800, autoMs: 1000)));

        Assert.Equal(Enabled(manualMs: 800, autoMs: 1000) with { ManualCrossfade = TimeSpan.FromSeconds(2) }, Assert.Single(h.Engine.Smoothings));
    }
}
