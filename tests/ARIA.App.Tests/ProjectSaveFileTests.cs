using Aria.App.Tests;
using Aria.App.ViewModels;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;

public sealed class ProjectSaveFileTests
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
        CountNotesInNumbering: true);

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
        Assert.Equal(expected.CountNotesInNumbering, actual.CountNotesInNumbering);
        Assert.NotNull(actual.Eq);
        Assert.Equal(expected.Eq!.Bands.Length, actual.Eq!.Bands.Length);
        for (var i = 0; i < expected.Eq.Bands.Length; i++)
        {
            Assert.Equal(expected.Eq.Bands[i], actual.Eq.Bands[i]);
        }
    }

    [Fact]
    public async Task PlainFileExport_IncludesSettings_AndRoundTrips()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var settings = FullSettings();
            var project = new Project(ProjectId.New(), "PlainExport", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], settings);
            using var seedBus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            seedBus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            var exportPath = Path.Combine(root, "plain.aria-project.json");
            using (var seedVm = new ProjectsViewModel(seedBus, () => [track]))
            {
                await seedVm.FinishExportAsync(
                    () => Task.FromResult<Stream>(new FileStream(exportPath, FileMode.Create, FileAccess.Write)),
                    Path.GetFileName(exportPath),
                    root,
                    project.Id);
            }

            var json = File.ReadAllText(exportPath);
            Assert.Contains("\"settings\"", json);
            Assert.Contains("\"countNotesInNumbering\": true", json);
            Assert.Contains("\"defaultEndAction\": \"pause\"", json);

            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [], null));
            using var vm = new ProjectsViewModel(bus, () => [track]);

            await vm.ImportDocumentAsync(json);

            var imported = Assert.Single(vm.Projects);
            AssertSettingsEqual(settings, imported.Settings);
            AssertSettingsEqual(settings, bus.Snapshot().Show.Projects.Single().Settings);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static void SubmitSettings(CommandBus bus, ProjectId id, ProjectSettings settings, long seq = 1000) =>
        bus.Submit(new ClientId("test-settings"), seq, new SetProjectSettings(id, settings));

    private static string FolderProjectJson(string dir) =>
        File.ReadAllText(Aria.App.Services.ProjectFolder.ProjectPath(dir));

    private static string ZipProjectJson(string zipPath)
    {
        using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
        var entry = Assert.Single(archive.Entries, e => e.FullName.EndsWith("project.json"));
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }

    private static async Task PollUntilAsync(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 5000;
        while (true)
        {
            bool done;
            try
            {
                done = condition();
            }
            catch (IOException)
            {
                done = false;
            }
            catch (InvalidDataException)
            {
                done = false;
            }
            if (done || Environment.TickCount64 >= deadline)
            {
                Assert.True(done);
                return;
            }
            await Task.Delay(50);
        }
    }

    [Fact]
    public async Task SaveProjectFile_WithFolderAssociation_RewritesWithNewSettings()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var project = new Project(ProjectId.New(), "FolderSave", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))]);
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            var chooserCalls = 0;
            using var vm = new ProjectsViewModel(
                bus,
                () => [track],
                saveKindPicker: () =>
                {
                    chooserCalls++;
                    return Task.FromResult<ProjectSaveKind?>(ProjectSaveKind.Folder);
                });
            var dir = Path.Combine(root, "package");
            vm.SaveProjectToFolder(dir, vm.SelectedProject!);
            Assert.DoesNotContain("\"gainOffsetDb\": 7.5", FolderProjectJson(dir));

            SubmitSettings(bus, project.Id, FullSettings() with { GainOffsetDb = 7.5 });
            await vm.SaveProjectFileCommand.ExecuteAsync(null);

            Assert.Equal(0, chooserCalls);
            Assert.Contains("\"gainOffsetDb\": 7.5", FolderProjectJson(dir));
            Assert.Equal($"Сохранено: {Path.GetFileName(dir)}", vm.ProjectIoStatus);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task SaveProjectFile_WithFileAssociation_RewritesSamePath()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var project = new Project(ProjectId.New(), "FileSave", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], FullSettings());
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            var chooserCalls = 0;
            using var vm = new ProjectsViewModel(
                bus,
                () => [track],
                saveKindPicker: () =>
                {
                    chooserCalls++;
                    return Task.FromResult<ProjectSaveKind?>(ProjectSaveKind.File);
                });
            var filePath = Path.Combine(root, "project.aria-project.json");
            await vm.FinishExportAsync(
                () => Task.FromResult<Stream>(new FileStream(filePath, FileMode.Create, FileAccess.Write)),
                Path.GetFileName(filePath),
                root,
                project.Id,
                filePath);
            Assert.Contains("\"gainOffsetDb\": -3.5", File.ReadAllText(filePath));

            SubmitSettings(bus, project.Id, FullSettings() with { GainOffsetDb = 7.5 });
            await vm.SaveProjectFileCommand.ExecuteAsync(null);

            Assert.Equal(0, chooserCalls);
            Assert.Contains("\"gainOffsetDb\": 7.5", File.ReadAllText(filePath));
            Assert.Equal($"Сохранено: {Path.GetFileName(filePath)}", vm.ProjectIoStatus);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task SaveProjectFile_WithoutAssociation_UsesChooserFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var project = new Project(ProjectId.New(), "ChooserSave", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], FullSettings());
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            var chooserCalls = 0;
            var dir = Path.Combine(root, "chosen");
            var mapPath = Path.Combine(root, "project-files.json");
            using var vm = new ProjectsViewModel(
                bus,
                () => [track],
                saveKindPicker: () =>
                {
                    chooserCalls++;
                    return Task.FromResult<ProjectSaveKind?>(ProjectSaveKind.Folder);
                },
                projectFilesPath: mapPath,
                exportFolderPicker: () => Task.FromResult<IReadOnlyList<string>>([dir]));

            await vm.SaveProjectFileCommand.ExecuteAsync(null);

            Assert.Equal(1, chooserCalls);
            Assert.Contains("\"gainOffsetDb\": -3.5", FolderProjectJson(dir));
            Assert.True(File.Exists(mapPath));

            SubmitSettings(bus, project.Id, FullSettings() with { GainOffsetDb = 7.5 });
            await vm.SaveProjectFileCommand.ExecuteAsync(null);

            Assert.Equal(1, chooserCalls);
            Assert.Contains("\"gainOffsetDb\": 7.5", FolderProjectJson(dir));
            Assert.Equal($"Сохранено: {Path.GetFileName(dir)}", vm.ProjectIoStatus);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task ProjectFileAssociation_PersistsAcrossVmInstances()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var projectId = ProjectId.New();
            var project = new Project(projectId, "PersistentSave", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], FullSettings());
            var mapPath = Path.Combine(root, "project-files.json");
            var dir = Path.Combine(root, "package");

            using (var bus1 = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline))
            {
                bus1.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
                using var vm1 = new ProjectsViewModel(bus1, () => [track], projectFilesPath: mapPath);
                vm1.SaveProjectToFolder(dir, vm1.SelectedProject!);
            }
            Assert.Contains("\"gainOffsetDb\": -3.5", FolderProjectJson(dir));

            var updated = new Project(projectId, "PersistentSave", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], FullSettings() with { GainOffsetDb = 7.5 });
            using var bus2 = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus2.Submit(new ClientId("setup"), 1, new LoadShow([track], [updated], updated.Id));
            var chooserCalls = 0;
            using var vm2 = new ProjectsViewModel(
                bus2,
                () => [track],
                saveKindPicker: () =>
                {
                    chooserCalls++;
                    return Task.FromResult<ProjectSaveKind?>(ProjectSaveKind.File);
                },
                projectFilesPath: mapPath);

            await vm2.SaveProjectFileCommand.ExecuteAsync(null);

            Assert.Equal(0, chooserCalls);
            Assert.Contains("\"gainOffsetDb\": 7.5", FolderProjectJson(dir));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task SaveProjectFile_WithZipAssociation_RewritesSameZip()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var project = new Project(ProjectId.New(), "ZipSave", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], FullSettings());
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            var chooserCalls = 0;
            using var vm = new ProjectsViewModel(
                bus,
                () => [track],
                saveKindPicker: () =>
                {
                    chooserCalls++;
                    return Task.FromResult<ProjectSaveKind?>(ProjectSaveKind.File);
                });
            var zipPath = Path.Combine(root, "project.aria.zip");
            vm.ExportZipToFile(zipPath, vm.SelectedProject!);

            SubmitSettings(bus, project.Id, FullSettings() with { GainOffsetDb = 7.5 });
            await vm.SaveProjectFileCommand.ExecuteAsync(null);

            Assert.Equal(0, chooserCalls);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = Assert.Single(archive.Entries, e => e.FullName.EndsWith("project.json"));
            using var reader = new StreamReader(entry.Open());
            Assert.Contains("\"gainOffsetDb\": 7.5", await reader.ReadToEndAsync());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task SaveProjectFile_CorruptAssociationEntry_FallsBackToChooser()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var project = new Project(ProjectId.New(), "CorruptMap", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], FullSettings());
            var mapPath = Path.Combine(root, "project-files.json");
            File.WriteAllText(mapPath, "{\"" + project.Id.Value + "\": {\"Kind\": \"folder\", \"Path\": \"\"}}");
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            var chooserCalls = 0;
            var dir = Path.Combine(root, "chosen");
            using var vm = new ProjectsViewModel(
                bus,
                () => [track],
                saveKindPicker: () =>
                {
                    chooserCalls++;
                    return Task.FromResult<ProjectSaveKind?>(ProjectSaveKind.Folder);
                },
                projectFilesPath: mapPath,
                exportFolderPicker: () => Task.FromResult<IReadOnlyList<string>>([dir]));

            await vm.SaveProjectFileCommand.ExecuteAsync(null);

            Assert.Equal(1, chooserCalls);
            Assert.Contains("\"gainOffsetDb\": -3.5", FolderProjectJson(dir));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task SettingsChange_AutosavesAssociatedFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var project = new Project(ProjectId.New(), "AutosaveFolder", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], FullSettings());
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            var chooserCalls = 0;
            using var vm = new ProjectsViewModel(
                bus,
                () => [track],
                saveKindPicker: () =>
                {
                    chooserCalls++;
                    return Task.FromResult<ProjectSaveKind?>(ProjectSaveKind.File);
                });
            var dir = Path.Combine(root, "package");
            vm.SaveProjectToFolder(dir, vm.SelectedProject!);
            Assert.Contains("\"gainOffsetDb\": -3.5", FolderProjectJson(dir));

            SubmitSettings(bus, project.Id, FullSettings() with { GainOffsetDb = 7.5 });
            await PollUntilAsync(() => FolderProjectJson(dir).Contains("\"gainOffsetDb\": 7.5"));

            Assert.Equal(0, chooserCalls);
            Assert.Equal(string.Empty, vm.ProjectIoStatus);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task SettingsChange_WithoutAssociation_DoesNotWriteOrChoose()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var project = new Project(ProjectId.New(), "AutosaveNone", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], FullSettings());
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            var chooserCalls = 0;
            var folderCalls = 0;
            var dir = Path.Combine(root, "chosen");
            using var vm = new ProjectsViewModel(
                bus,
                () => [track],
                saveKindPicker: () =>
                {
                    chooserCalls++;
                    return Task.FromResult<ProjectSaveKind?>(ProjectSaveKind.Folder);
                },
                exportFolderPicker: () =>
                {
                    folderCalls++;
                    return Task.FromResult<IReadOnlyList<string>>([dir]);
                });

            SubmitSettings(bus, project.Id, FullSettings() with { GainOffsetDb = 7.5 });
            await Task.Delay(700);

            Assert.Equal(0, chooserCalls);
            Assert.Equal(0, folderCalls);
            Assert.False(Directory.Exists(dir));
            Assert.False(Directory.Exists(Path.Combine(root, ".aria")));
            Assert.Empty(Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task SettingsChange_AutosavesAssociatedFile()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var project = new Project(ProjectId.New(), "AutosaveFile", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], FullSettings());
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            var chooserCalls = 0;
            using var vm = new ProjectsViewModel(
                bus,
                () => [track],
                saveKindPicker: () =>
                {
                    chooserCalls++;
                    return Task.FromResult<ProjectSaveKind?>(ProjectSaveKind.File);
                });
            var filePath = Path.Combine(root, "project.aria-project.json");
            await vm.FinishExportAsync(
                () => Task.FromResult<Stream>(new FileStream(filePath, FileMode.Create, FileAccess.Write)),
                Path.GetFileName(filePath),
                root,
                project.Id,
                filePath);
            Assert.Contains("\"gainOffsetDb\": -3.5", File.ReadAllText(filePath));

            SubmitSettings(bus, project.Id, FullSettings() with { GainOffsetDb = 7.5 });
            await PollUntilAsync(() => File.ReadAllText(filePath).Contains("\"gainOffsetDb\": 7.5"));

            Assert.Equal(0, chooserCalls);
            Assert.Equal(string.Empty, vm.ProjectIoStatus);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task SettingsChange_RapidSuccessive_CoalescesToLatest()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var project = new Project(ProjectId.New(), "AutosaveRapid", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], FullSettings());
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            var chooserCalls = 0;
            using var vm = new ProjectsViewModel(
                bus,
                () => [track],
                saveKindPicker: () =>
                {
                    chooserCalls++;
                    return Task.FromResult<ProjectSaveKind?>(ProjectSaveKind.File);
                });
            var dir = Path.Combine(root, "package");
            vm.SaveProjectToFolder(dir, vm.SelectedProject!);
            Assert.DoesNotContain("\"gainOffsetDb\": 7.5", FolderProjectJson(dir));

            SubmitSettings(bus, project.Id, FullSettings() with { GainOffsetDb = 1.0 }, 1000);
            SubmitSettings(bus, project.Id, FullSettings() with { GainOffsetDb = 7.5 }, 1001);
            await PollUntilAsync(() => FolderProjectJson(dir).Contains("\"gainOffsetDb\": 7.5"));

            Assert.Equal(0, chooserCalls);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task FirstAppearance_WithSettings_DoesNotRewriteSourceFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var projectId = ProjectId.New();
            var project = new Project(projectId, "FirstAppearance", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], FullSettings());
            var mapPath = Path.Combine(root, "project-files.json");
            var dir = Path.Combine(root, "package");

            using (var bus1 = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline))
            {
                bus1.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], projectId));
                using var vm1 = new ProjectsViewModel(bus1, () => [track], projectFilesPath: mapPath);
                vm1.SaveProjectToFolder(dir, vm1.SelectedProject!);
            }
            var projectJsonPath = Aria.App.Services.ProjectFolder.ProjectPath(dir);
            var bytesBefore = File.ReadAllBytes(projectJsonPath);
            var mtimeBefore = File.GetLastWriteTimeUtc(projectJsonPath);
            Assert.Contains("\"gainOffsetDb\": -3.5", FolderProjectJson(dir));

            using var bus2 = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus2.Submit(new ClientId("setup"), 1, new LoadShow([track], [], null));
            var chooserCalls = 0;
            using var vm2 = new ProjectsViewModel(
                bus2,
                () => [track],
                saveKindPicker: () =>
                {
                    chooserCalls++;
                    return Task.FromResult<ProjectSaveKind?>(ProjectSaveKind.File);
                },
                projectFilesPath: mapPath);
            bus2.Submit(new ClientId("setup"), 2, new LoadShow([track], [project], projectId));
            await Task.Delay(700);

            Assert.Equal(0, chooserCalls);
            Assert.Equal(bytesBefore, File.ReadAllBytes(projectJsonPath));
            Assert.Equal(mtimeBefore, File.GetLastWriteTimeUtc(projectJsonPath));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task SettingsChange_DuringAutosaveWrite_SerializesToLatestContent()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var tracks = new List<Track>();
            var entries = new List<ProjectEntry>();
            for (var i = 0; i < 40; i++)
            {
                var wav = TestWav.Write(Path.Combine(root, "src"), $"song{i}.wav", 44100, 5);
                var track = new Track(TrackId.New(), wav, $"song{i}", TimeSpan.FromMinutes(1), new TrackDefaults());
                tracks.Add(track);
                entries.Add(new ProjectEntry(EntryId.New(), new TrackContent(track.Id)));
            }
            var project = new Project(ProjectId.New(), "AutosaveSerial", [.. entries], FullSettings());
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([.. tracks], [project], project.Id));
            var chooserCalls = 0;
            using var vm = new ProjectsViewModel(
                bus,
                () => [.. tracks],
                saveKindPicker: () =>
                {
                    chooserCalls++;
                    return Task.FromResult<ProjectSaveKind?>(ProjectSaveKind.File);
                });
            var dir = Path.Combine(root, "package");
            vm.SaveProjectToFolder(dir, vm.SelectedProject!);
            Assert.DoesNotContain("\"gainOffsetDb\": 9.5", FolderProjectJson(dir));

            SubmitSettings(bus, project.Id, FullSettings() with { GainOffsetDb = 7.5 }, 1000);
            await Task.Delay(650);
            SubmitSettings(bus, project.Id, FullSettings() with { GainOffsetDb = 9.5 }, 1001);
            await PollUntilAsync(() => FolderProjectJson(dir).Contains("\"gainOffsetDb\": 9.5"));

            Assert.Equal(0, chooserCalls);
            Assert.DoesNotContain("автосохранение не удалось", vm.ProjectIoStatus);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task SettingsChange_AutosavesAssociatedZip()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var project = new Project(ProjectId.New(), "AutosaveZip", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))], FullSettings());
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            var chooserCalls = 0;
            using var vm = new ProjectsViewModel(
                bus,
                () => [track],
                saveKindPicker: () =>
                {
                    chooserCalls++;
                    return Task.FromResult<ProjectSaveKind?>(ProjectSaveKind.File);
                });
            var zipPath = Path.Combine(root, "project.aria.zip");
            vm.ExportZipToFile(zipPath, vm.SelectedProject!);
            Assert.Contains("\"gainOffsetDb\": -3.5", ZipProjectJson(zipPath));

            SubmitSettings(bus, project.Id, FullSettings() with { GainOffsetDb = 7.5 });
            await PollUntilAsync(() => ZipProjectJson(zipPath).Contains("\"gainOffsetDb\": 7.5"));

            Assert.Equal(0, chooserCalls);
            Assert.Equal(string.Empty, vm.ProjectIoStatus);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
