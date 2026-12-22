using Aria.App.Services;

namespace Aria.App.Tests;

public sealed class MidiMappingTests
{
    [Fact]
    public void DefaultRouter_MapsControlChangeAndNoteOn()
    {
        var router = new MidiRouter();

        Assert.Equal(MidiAction.MasterVolume, router.Find(new MidiMessage(MidiMessageKind.ControlChange, 0, 7, 64))?.Action);
        Assert.Equal(MidiAction.Panic, router.Find(new MidiMessage(MidiMessageKind.Note, 0, 64, 127))?.Action);
        Assert.Null(router.Find(new MidiMessage(MidiMessageKind.Note, 1, 64, 127)));
        Assert.Equal(9, router.Bindings.Count);
    }

    [Fact]
    public void Assign_ReplacesExistingActionBinding()
    {
        var router = new MidiRouter();
        router.Assign(new MidiBinding(MidiAction.PlayPause, MidiMessageKind.Note, 2, 50));

        var binding = router.Find(MidiAction.PlayPause);

        Assert.NotNull(binding);
        Assert.Equal(2, binding.Channel);
        Assert.Equal(50, binding.Number);
        Assert.Null(router.Find(new MidiMessage(MidiMessageKind.Note, 0, 41, 127)));
    }

    [Fact]
    public void Reset_ClearsAllBindings()
    {
        var router = new MidiRouter();
        router.Reset();
        Assert.Empty(router.Bindings);
    }

    [Fact]
    public void Mapping_ConvertsRawControllerValues()
    {
        Assert.Equal(125.0, MidiMapping.MasterPercent(127), 6);
        Assert.Equal(59.055, MidiMapping.MasterPercent(60), 2);
        Assert.Equal(0.0, MidiMapping.MasterPercent(0), 6);
        Assert.Equal(100.0, MidiMapping.PreviewPercent(127), 6);
        Assert.Equal(-60.0, MidiMapping.PercentToDb(0), 6);
        Assert.Equal(0.0, MidiMapping.PercentToDb(100), 6);
    }

    [Fact]
    public void SoftTakeover_AppliesOnlyAfterCrossingCurrentValue()
    {
        var takeover = new MidiSoftTakeover();

        Assert.False(takeover.TryApply(MidiAction.MasterVolume, 0.5, 0.2, out _));
        Assert.False(takeover.TryApply(MidiAction.MasterVolume, 0.5, 0.4, out _));
        Assert.True(takeover.TryApply(MidiAction.MasterVolume, 0.5, 0.6, out var accepted));
        Assert.Equal(0.6, accepted);
        Assert.True(takeover.TryApply(MidiAction.MasterVolume, 0.6, 0.9, out accepted));
        Assert.Equal(0.9, accepted);
    }

    [Fact]
    public void TrackBindings_AssignNextFreeNote_AndPersist()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"aria-midi-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "midi.json");
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            using (var service = new MidiService(path))
            {
                Assert.Equal(36, service.EnsureTrackBinding(first).Note);
                Assert.Equal(37, service.EnsureTrackBinding(second).Note);
                service.SetTrackEnabled(first, false);
            }
            using (var reloaded = new MidiService(path))
            {
                Assert.False(reloaded.FindTrackBinding(first)!.Enabled);
                Assert.Equal(37, reloaded.FindTrackBinding(second)!.Note);
                reloaded.ResetTrack(first);
            }
            using (var reset = new MidiService(path))
            {
                Assert.Null(reset.FindTrackBinding(first));
                Assert.NotNull(reset.FindTrackBinding(second));
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Feedback_WithoutOutputDevice_IsSafeNoOp()
    {
        using var service = new MidiService();
        Assert.False(service.FeedbackEnabled);
        service.SendFeedback(MidiAction.MasterVolume, 64);
        service.SetFeedbackEnabled(true);
        Assert.True(service.FeedbackEnabled);
        service.SendFeedback(MidiAction.MasterVolume, 64);
        service.SendFeedback(MidiAction.Panic, 0);
        service.SetFeedbackEnabled(false);
        Assert.False(service.FeedbackEnabled);
    }

    [Fact]
    public void SoftTakeover_ReArmsWhenTargetChangesExternally()
    {
        var takeover = new MidiSoftTakeover();
        Assert.True(takeover.TryApply(MidiAction.MasterVolume, 0.5, 0.5, out _));
        Assert.True(takeover.TryApply(MidiAction.MasterVolume, 0.5, 0.8, out _));

        Assert.False(takeover.TryApply(MidiAction.MasterVolume, 0.2, 0.9, out _));
        Assert.False(takeover.TryApply(MidiAction.MasterVolume, 0.2, 0.4, out _));
        Assert.True(takeover.TryApply(MidiAction.MasterVolume, 0.2, 0.1, out var accepted));
        Assert.Equal(0.1, accepted);
    }
}
