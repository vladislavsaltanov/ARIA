namespace Aria.App.Tests;

using Aria.App.ViewModels;
using Aria.App.ViewModels.Settings;
using Aria.Core.Commands;
using Aria.Core.Model;

public sealed class ProjectSettingsVmTests
{
    private static AudioEq EqWithBand(int index, float gain) =>
        new([.. AudioEq.DefaultFrequencies.Select((f, i) => new EqBand(f, i == index ? gain : 0, 1))]);

    [Fact]
    public void InitFromNull_AllInherit()
    {
        var vm = new ProjectSettingsVm(_ => { }, ProjectId.New(), null);

        Assert.False(vm.OwnDefaultEndAction);
        Assert.Equal(ProjectSettingsVm.EnabledChoice.Global, vm.SmoothingEnabledChoice);
        Assert.False(vm.OwnManualCrossfade);
        Assert.False(vm.OwnAutoCrossfade);
        Assert.False(vm.OwnStartFade);
        Assert.False(vm.OwnStopFade);
        Assert.False(vm.OwnSeekFade);
        Assert.False(vm.OwnMarkerFade);
        Assert.Equal(ProjectSettingsVm.EnabledChoice.Global, vm.NormalizeEnabledChoice);
        Assert.False(vm.OwnNormalizeTargetLufs);
        Assert.False(vm.OwnEq);
        Assert.False(vm.OwnGainOffsetDb);
        Assert.Equal(ProjectSettingsVm.NumberingModeChoice.Global, vm.NumberingChoice);
        Assert.Equal(0, vm.NumberingChoiceIndex);
        Assert.Equal(ProjectSettings.Empty, vm.Build());
    }

    [Fact]
    public void InitFromValues_ReflectedAndPreserved()
    {
        var settings = new ProjectSettings(AutoCrossfade: TimeSpan.FromSeconds(2), Eq: EqWithBand(1, 6));
        var vm = new ProjectSettingsVm(_ => { }, ProjectId.New(), settings);

        Assert.True(vm.OwnAutoCrossfade);
        Assert.Equal(2000, vm.AutoCrossfadeMs);
        Assert.True(vm.OwnEq);
        Assert.Equal(6, vm.EqBands[1].GainDb);

        vm.NumberingChoice = ProjectSettingsVm.NumberingModeChoice.All;

        var built = vm.Build();
        Assert.Equal(TimeSpan.FromSeconds(2), built.AutoCrossfade);
        Assert.NotNull(built.Eq);
        Assert.Equal(6f, built.Eq.Bands[1].GainDb);
        Assert.Equal(NumberingMode.All, built.Numbering);
        Assert.Null(built.ManualCrossfade);
        Assert.Null(built.DefaultEndAction);
    }

    [Fact]
    public void InitFromCustomEq_PreservesFreqAndQ()
    {
        var eq = new AudioEq([.. AudioEq.DefaultFrequencies.Select((f, i) => new EqBand(f + 7, i - 3, 0.7f + (i * 0.3f)))]);
        var vm = new ProjectSettingsVm(_ => { }, ProjectId.New(), new ProjectSettings(Eq: eq));

        var built = vm.Build();

        Assert.NotNull(built.Eq);
        for (var i = 0; i < eq.Bands.Length; i++)
        {
            Assert.Equal(eq.Bands[i].FrequencyHz, built.Eq.Bands[i].FrequencyHz);
            Assert.Equal(eq.Bands[i].GainDb, built.Eq.Bands[i].GainDb);
            Assert.Equal(eq.Bands[i].Q, built.Eq.Bands[i].Q);
        }
    }

    [Fact]
    public void AutoApply_SubmitsOnPropertyAndEqBandChanges()
    {
        var submitted = new List<Command>();
        var vm = new ProjectSettingsVm(submitted.Add, ProjectId.New(), null, autoApply: true);
        var fired = 0;
        vm.PropertyChanged += (_, _) => fired++;

        vm.OwnEq = true;

        Assert.True(fired > 0, "PropertyChanged did not fire");
        var first = Assert.IsType<SetProjectSettings>(submitted[^1]);
        Assert.NotNull(first.Value!.Eq);
        submitted.Clear();

        vm.EqBands[0].GainDb = 4;

        var second = Assert.IsType<SetProjectSettings>(submitted[^1]);
        Assert.Equal(4, second.Value!.Eq!.Bands[0].GainDb);
    }

    [Fact]
    public void Build_UncheckedFieldsAreNull_SetFieldsCarried()
    {
        var vm = new ProjectSettingsVm(_ => { }, ProjectId.New(), null);

        vm.OwnAutoCrossfade = true;
        vm.AutoCrossfadeMs = 1500;
        vm.NormalizeEnabledChoice = ProjectSettingsVm.EnabledChoice.Off;

        var built = vm.Build();
        Assert.Equal(TimeSpan.FromMilliseconds(1500), built.AutoCrossfade);
        Assert.Equal(false, built.NormalizeEnabled);
        Assert.Null(built.ManualCrossfade);
    }

    [Fact]
    public void Save_SubmitsSetProjectSettings()
    {
        var submitted = new List<Command>();
        var id = ProjectId.New();
        var vm = new ProjectSettingsVm(submitted.Add, id, null);
        vm.OwnAutoCrossfade = true;
        vm.AutoCrossfadeMs = 1500;

        vm.SaveCommand.Execute(null);

        var command = Assert.IsType<SetProjectSettings>(Assert.Single(submitted));
        Assert.Equal(id, command.Project);
        Assert.NotNull(command.Value);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), command.Value.AutoCrossfade);
        Assert.Null(command.Value.ManualCrossfade);
    }

    [Theory]
    [InlineData(null, ProjectSettingsVm.NumberingModeChoice.Global, 0)]
    [InlineData(NumberingMode.All, ProjectSettingsVm.NumberingModeChoice.All, 1)]
    [InlineData(NumberingMode.TracksOnly, ProjectSettingsVm.NumberingModeChoice.TracksOnly, 2)]
    [InlineData(NumberingMode.Off, ProjectSettingsVm.NumberingModeChoice.Off, 3)]
    public void Numbering_InitAndBuild_RoundTrip(NumberingMode? mode, ProjectSettingsVm.NumberingModeChoice expectedChoice, int expectedIndex)
    {
        var vm = new ProjectSettingsVm(_ => { }, ProjectId.New(), new ProjectSettings(Numbering: mode));

        Assert.Equal(expectedChoice, vm.NumberingChoice);
        Assert.Equal(expectedIndex, vm.NumberingChoiceIndex);
        Assert.Equal(mode, vm.Build().Numbering);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, NumberingMode.All)]
    [InlineData(2, NumberingMode.TracksOnly)]
    [InlineData(3, NumberingMode.Off)]
    public void Numbering_IndexSetter_BuildsMode(int index, NumberingMode? expected)
    {
        var vm = new ProjectSettingsVm(_ => { }, ProjectId.New(), new ProjectSettings(Numbering: NumberingMode.All));

        vm.NumberingChoiceIndex = index;

        Assert.Equal(expected, vm.Build().Numbering);
    }

    [Fact]
    public void NormalizeProjectButton_GlobalOff_AutoEnablesProjectFlag_AndReportsCeiling()
    {
        var submitted = new List<Command>();
        var id = ProjectId.New();
        var section = new AudioSectionVm(submitted.Add, () => id, projectSettings: () => null, globalNormalizeEnabled: () => false);

        section.MeasureProjectCommand.Execute(null);

        Assert.Equal(2, submitted.Count);
        var set = Assert.IsType<SetProjectSettings>(submitted[0]);
        Assert.Equal(id, set.Project);
        Assert.NotNull(set.Value);
        Assert.Equal(true, set.Value.NormalizeEnabled);
        Assert.IsType<NormalizeProject>(submitted[1]);

        section.OnShow();

        Assert.Equal("Готово: замер сделан, в воспроизведении включится с глобальным переключателем в разделе «Звук»", section.NormalizeProjectStatus);
    }

    [Fact]
    public void NormalizeProjectButton_MergesExistingSettings()
    {
        var submitted = new List<Command>();
        var id = ProjectId.New();
        var existing = new ProjectSettings(DefaultEndAction: EndAction.Pause, Numbering: NumberingMode.All);
        var section = new AudioSectionVm(submitted.Add, () => id, projectSettings: () => existing, globalNormalizeEnabled: () => false);

        section.MeasureProjectCommand.Execute(null);

        var set = Assert.IsType<SetProjectSettings>(submitted[0]);
        Assert.NotNull(set.Value);
        Assert.Equal(true, set.Value.NormalizeEnabled);
        Assert.Equal(EndAction.Pause, set.Value.DefaultEndAction);
        Assert.Equal(NumberingMode.All, set.Value.Numbering);
        Assert.IsType<NormalizeProject>(submitted[1]);
    }
}
