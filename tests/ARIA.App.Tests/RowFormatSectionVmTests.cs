namespace Aria.App.Tests;

using Aria.App.Services;
using Aria.App.ViewModels.Settings;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.State;

public sealed class RowFormatSectionVmTests
{
    private static RowFormatSectionVm NewVm(
        List<Command> submitted,
        Func<GlobalAudioSettings>? globalSnapshot = null) =>
        new(
            () => AppSettings.Default,
            _ => { },
            null,
            false,
            "{position} {name}",
            submitted.Add,
            globalSnapshot);

    [Fact]
    public void Numbering_DefaultsTracksOnly_AndSubmitsGlobalPreservingOtherFields()
    {
        var submitted = new List<Command>();
        var current = new GlobalAudioSettings(-0.5, true, 80, AudioEq.Flat, LimiterSettings.Default, NormalizeEnabled: true);
        var vm = NewVm(submitted, () => current);

        Assert.Equal(NumberingMode.TracksOnly, vm.Numbering);
        Assert.Equal(1, vm.NumberingIndex);

        vm.NumberingIndex = 0;

        var submittedGlobal = Assert.IsType<SetGlobalAudio>(Assert.Single(submitted)).Value;
        Assert.Equal(NumberingMode.All, submittedGlobal.Numbering);
        Assert.Equal(-0.5, submittedGlobal.Pan);
        Assert.True(submittedGlobal.Mono);
        Assert.Equal(80, submittedGlobal.HpfHz);
        Assert.True(submittedGlobal.NormalizeEnabled);

        vm.NumberingIndex = 2;

        Assert.Equal(NumberingMode.Off, Assert.IsType<SetGlobalAudio>(submitted[^1]).Value.Numbering);
    }

    [Fact]
    public void ApplyMixer_ReflectsNumberingWithoutSubmitting()
    {
        var submitted = new List<Command>();
        var vm = NewVm(submitted, () => GlobalAudioSettings.Default);

        vm.ApplyMixer(new MixerState(0, false, TimeSpan.Zero, Smoothing.Default, GlobalAudioSettings.Default with { Numbering = NumberingMode.Off }));

        Assert.Equal(NumberingMode.Off, vm.Numbering);
        Assert.Equal(2, vm.NumberingIndex);
        Assert.Empty(submitted);
    }
}
