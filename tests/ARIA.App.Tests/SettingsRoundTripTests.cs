using Aria.App.Tests;
using Aria.App.ViewModels;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;
using System.IO.Compression;

public sealed class SettingsRoundTripTests
{
    private static ProjectSettings FullSettings() => new(
        DefaultEndAction: EndAction.Pause,
        SmoothingEnabled: true,
        ManualCrossfade: TimeSpan.FromMilliseconds(1234),
        AutoCrossfade: TimeSpan.FromMilliseconds(2345),
        StartFade: TimeSpan.FromMilliseconds(111),
        StopFade: TimeSpan.FromMilliseconds(222),
        SeekFade: TimeSpan.FromMilliseconds(333),
        MarkerFade: TimeSpan.FromMilliseconds(444),
        NormalizeEnabled: true,
        NormalizeTargetLufs: -20,
        Eq: new AudioEq([.. AudioEq.DefaultFrequencies.Select((f, i) => new EqBand(f, i - 3, 1.5f))]),
        GainOffsetDb: -3.5,
        Numbering: NumberingMode.All);

    private static void AssertSettingsEqual(ProjectSettings expected, ProjectSettings? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.DefaultEndAction, actual!.DefaultEndAction);
        Assert.Equal(expected.SmoothingEnabled, actual.SmoothingEnabled);
        Assert.Equal(expected.ManualCrossfade, actual.ManualCrossfade);
        Assert.Equal(expected.AutoCrossfade, actual.AutoCrossfade);
        Assert.Equal(expected.StartFade, actual.StartFade);
        Assert.Equal(expected.StopFade, actual.StopFade);
        Assert.Equal(expected.SeekFade, actual.SeekFade);
        Assert.Equal(expected.MarkerFade, actual.MarkerFade);
        Assert.Equal(expected.NormalizeEnabled, actual.NormalizeEnabled);
        Assert.Equal(expected.NormalizeTargetLufs, actual.NormalizeTargetLufs);
        Assert.Equal(expected.GainOffsetDb, actual.GainOffsetDb);
        Assert.Equal(expected.Numbering, actual.Numbering);
        Assert.NotNull(actual.Eq);
        Assert.Equal(expected.Eq!.Bands.Length, actual.Eq!.Bands.Length);
        for (var i = 0; i < expected.Eq.Bands.Length; i++)
        {
            Assert.Equal(expected.Eq.Bands[i], actual.Eq.Bands[i]);
        }
    }

    [Fact]
    public async Task SettingsInLoadShow_SurviveFolderExportImport()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var settings = FullSettings();
            var project = new Project(ProjectId.New(), "WithSettings", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], settings);
            using var seedBus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            seedBus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            var packageDir = Path.Combine(root, "package");
            using (var seedVm = new ProjectsViewModel(seedBus, () => [track]))
            {
                seedVm.SaveProjectToFolder(packageDir, seedVm.SelectedProject!);
            }

            var json = File.ReadAllText(Aria.App.Services.ProjectFolder.ProjectPath(packageDir));
            Assert.Contains("\"settings\"", json);

            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([], [], null));
            var known = new List<Track>();
            using var vm = new ProjectsViewModel(bus, () => [.. known], audioImport: (inputs, _) =>
            {
                foreach (var file in Directory.GetFiles(inputs[0]))
                {
                    var imported = new Track(TrackId.New(), file, Path.GetFileNameWithoutExtension(file), TimeSpan.FromMinutes(1), new TrackDefaults());
                    known.Add(imported);
                    bus.Submit(new ClientId("import"), 1, new MergeTracks([imported]));
                }
                return Task.FromResult(new Aria.App.ImportReport(known.Count, 0, []));
            });

            await vm.ImportDroppedPathsAsync([packageDir]);

            var imported = Assert.Single(vm.Projects);
            AssertSettingsEqual(settings, imported.Settings);
            AssertSettingsEqual(settings, bus.Snapshot().Show.Projects.Single().Settings);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task SettingsViaDialogVm_SurviveFolderExportImport()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var project = new Project(ProjectId.New(), "DialogSet", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))]);
            using var seedBus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            seedBus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            using var seedVm = new ProjectsViewModel(seedBus, () => [track]);

            var dialogVm = seedVm.CreateProjectSettingsVm(seedVm.SelectedProject!);
            dialogVm.OwnDefaultEndAction = true;
            dialogVm.DefaultEndActionIndex = 0;
            dialogVm.SmoothingEnabledChoice = ProjectSettingsVm.EnabledChoice.On;
            dialogVm.OwnManualCrossfade = true;
            dialogVm.ManualCrossfadeMs = 1234;
            dialogVm.OwnAutoCrossfade = true;
            dialogVm.AutoCrossfadeMs = 2345;
            dialogVm.OwnStartFade = true;
            dialogVm.StartFadeMs = 111;
            dialogVm.OwnStopFade = true;
            dialogVm.StopFadeMs = 222;
            dialogVm.OwnSeekFade = true;
            dialogVm.SeekFadeMs = 333;
            dialogVm.OwnMarkerFade = true;
            dialogVm.MarkerFadeMs = 444;
            dialogVm.NormalizeEnabledChoice = ProjectSettingsVm.EnabledChoice.On;
            dialogVm.OwnNormalizeTargetLufs = true;
            dialogVm.NormalizeTargetLufs = -20;
            dialogVm.OwnEq = true;
            for (var i = 0; i < dialogVm.EqBands.Count; i++)
            {
                dialogVm.EqBands[i].GainDb = i - 3;
            }
            dialogVm.OwnGainOffsetDb = true;
            dialogVm.GainOffsetDb = -3.5;
            dialogVm.NumberingChoice = ProjectSettingsVm.NumberingModeChoice.All;
            dialogVm.SaveCommand.Execute(null);

            var dialogExpected = FullSettings() with
            {
                Eq = new AudioEq([.. AudioEq.DefaultFrequencies.Select((f, i) => new EqBand(f, i - 3, 1f))]),
            };
            AssertSettingsEqual(dialogExpected, seedBus.Snapshot().Show.Projects.Single().Settings);

            var packageDir = Path.Combine(root, "package");
            seedVm.SaveProjectToFolder(packageDir, seedVm.SelectedProject!);
            var json = File.ReadAllText(Aria.App.Services.ProjectFolder.ProjectPath(packageDir));
            Assert.Contains("\"settings\"", json);

            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([], [], null));
            var known = new List<Track>();
            using var vm = new ProjectsViewModel(bus, () => [.. known], audioImport: (inputs, _) =>
            {
                foreach (var file in Directory.GetFiles(inputs[0]))
                {
                    var imported = new Track(TrackId.New(), file, Path.GetFileNameWithoutExtension(file), TimeSpan.FromMinutes(1), new TrackDefaults());
                    known.Add(imported);
                    bus.Submit(new ClientId("import"), 1, new MergeTracks([imported]));
                }
                return Task.FromResult(new Aria.App.ImportReport(known.Count, 0, []));
            });

            await vm.ImportDroppedPathsAsync([packageDir]);

            var imported = Assert.Single(vm.Projects);
            AssertSettingsEqual(dialogExpected, imported.Settings);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task Settings_SurviveZipExportImport()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var settings = FullSettings();
            var project = new Project(ProjectId.New(), "ZipSettings", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], settings);
            using var seedBus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            seedBus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            var zipPath = Path.Combine(root, "project.aria.zip");
            using (var seedVm = new ProjectsViewModel(seedBus, () => [track]))
            {
                seedVm.ExportZipToFile(zipPath, seedVm.SelectedProject!);
            }

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                var entry = Assert.Single(archive.Entries, e => e.FullName.EndsWith("project.json"));
                using var reader = new StreamReader(entry.Open());
                var zipJson = await reader.ReadToEndAsync();
                Assert.Contains("\"countNotesInNumbering\": true", zipJson);
                Assert.Contains("\"defaultEndAction\": \"pause\"", zipJson);
            }

            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([], [], null));
            var known = new List<Track>();
            using var vm = new ProjectsViewModel(bus, () => [.. known], audioImport: (inputs, _) =>
            {
                foreach (var file in Directory.GetFiles(inputs[0]))
                {
                    var imported = new Track(TrackId.New(), file, Path.GetFileNameWithoutExtension(file), TimeSpan.FromMinutes(1), new TrackDefaults());
                    known.Add(imported);
                    bus.Submit(new ClientId("import"), 1, new MergeTracks([imported]));
                }
                return Task.FromResult(new Aria.App.ImportReport(known.Count, 0, []));
            });

            await vm.ImportZipFile(zipPath, Path.Combine(root, "extracted"));

            var imported = Assert.Single(vm.Projects);
            AssertSettingsEqual(settings, imported.Settings);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
