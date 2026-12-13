namespace Aria.App.Tests;

using Aria.App.Services;
using Aria.App.ViewModels;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;

public sealed class ProjectFolderTests : IDisposable
{
    private static readonly Track FirstTrack = new(
        TrackId.New(), "/audio/one.flac", "one", TimeSpan.FromMinutes(3), new TrackDefaults());

    private readonly CommandBus _bus;
    private readonly string _root;

    public ProjectFolderTests()
    {
        _bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        _root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        _bus.Dispose();
        Directory.Delete(_root, true);
    }

    [Fact]
    public void SaveProjectToFolder_WritesProjectJsonWithoutScriptFiles()
    {
        var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(FirstTrack.Id))]);
        _bus.Submit(new ClientId("setup"), 1, new LoadShow([FirstTrack], [project], project.Id));
        _bus.Submit(new ClientId("setup"), 2, new CreateScript("Утро", project.Id));
        using var projects = new ProjectsViewModel(_bus, () => [FirstTrack]);
        var dir = Path.Combine(_root, "band");
        Directory.CreateDirectory(dir);

        projects.SaveProjectToFolder(dir, projects.SelectedProject!);

        var document = ProjectFormat.Import(File.ReadAllText(ProjectFolder.ProjectPath(dir)));
        Assert.Equal("Main", document.Name);
        Assert.Single(document.Entries);
        Assert.Equal("Утро", Assert.Single(document.Scripts).Name);
        Assert.False(Directory.Exists(ProjectFolder.ScriptsPath(dir)));
    }

    [Fact]
    public async Task OpenProjectFolderAsync_ImportsProjectAndScripts()
    {
        var seed = new Project(ProjectId.New(), "Seed", [new ProjectEntry(EntryId.New(), new TrackContent(FirstTrack.Id))]);
        _bus.Submit(new ClientId("setup"), 1, new LoadShow([FirstTrack], [seed], seed.Id));
        _bus.Submit(new ClientId("setup"), 2, new CreateScript("Утро", seed.Id));
        using var projects = new ProjectsViewModel(_bus, () => [FirstTrack]);
        var dir = Path.Combine(_root, "band");
        Directory.CreateDirectory(dir);
        projects.SelectedProject = projects.Projects.Single(pr => pr.Name == "Seed");
        projects.SaveProjectToFolder(dir, projects.SelectedProject!);

        using var freshBus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        freshBus.Submit(new ClientId("setup"), 1, new LoadShow([FirstTrack], [], null));
        using var freshProjects = new ProjectsViewModel(freshBus, () => [FirstTrack]);

        var report = await freshProjects.OpenProjectFolderAsync(dir);

        Assert.NotNull(report);
        Assert.Null(report.Error);
        var imported = freshBus.Snapshot().Show.Projects.Single(pr => pr.Name == "Seed");
        Assert.Equal(dir, freshProjects.GetProjectDirectory(imported.Id));
        var script = Assert.Single(freshBus.Snapshot().Show.Scripts);
        Assert.Equal("Утро", script.Name);
        Assert.Equal<ProjectId?>(imported.Id, script.Project);
    }

    [Fact]
    public async Task FolderPackage_SaveThenOpen_Standalone()
    {
        var wav = TestWav.Write(Path.Combine(_root, "src"), "song.wav");
        var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
        var project = new Project(
            ProjectId.New(),
            "Standalone",
            [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))],
            new ProjectSettings(DefaultEndAction: EndAction.Pause, Numbering: NumberingMode.All));
        _bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
        using var projects = new ProjectsViewModel(_bus, () => [track]);
        var packageDir = Path.Combine(_root, "package");

        projects.SaveProjectToFolder(packageDir, projects.SelectedProject!);

        var document = ProjectFormat.Import(File.ReadAllText(ProjectFolder.ProjectPath(packageDir)));
        Assert.Equal(4, document.Version);
        Assert.Equal("audio/song.wav", Assert.Single(document.Entries).File);
        Assert.True(File.Exists(Path.Combine(packageDir, "audio", "song.wav")));
        Assert.False(Directory.Exists(ProjectFolder.ScriptsPath(packageDir)));
        var settings = ProjectFormat.ToSettings(document.Settings);
        Assert.NotNull(settings);
        Assert.Equal(EndAction.Pause, settings.DefaultEndAction);
        Assert.Equal(NumberingMode.All, settings.Numbering);

        var received = new List<string>();
        var known = new List<Track>();
        using var freshBus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        freshBus.Submit(new ClientId("setup"), 1, new LoadShow([], [], null));
        using var fresh = new ProjectsViewModel(freshBus, () => [.. known], audioImport: (inputs, _) =>
        {
            received.AddRange(inputs);
            foreach (var file in Directory.GetFiles(inputs[0]))
            {
                var imported = new Track(TrackId.New(), file, Path.GetFileNameWithoutExtension(file), TimeSpan.FromMinutes(1), new TrackDefaults());
                known.Add(imported);
                freshBus.Submit(new ClientId("import"), 1, new MergeTracks([imported]));
            }
            return Task.FromResult(new Aria.App.ImportReport(known.Count, 0, []));
        });

        var report = await fresh.OpenProjectFolderAsync(packageDir);

        Assert.NotNull(report);
        Assert.Null(report.Error);
        Assert.Equal(1, report.Added);
        Assert.Equal([Path.Combine(packageDir, "audio")], received);
        var imported = freshBus.Snapshot().Show.Projects.Single(pr => pr.Name == "Standalone");
        Assert.Equal(known[0].Id, ((TrackContent)Assert.Single(imported.Entries).Content).TrackId);
        Assert.Equal(EndAction.Pause, imported.Settings?.DefaultEndAction);
    }

    [Fact]
    public void Packaging_CollisionNamesDeterministic()
    {
        var first = TestWav.Write(Path.Combine(_root, "a"), "mix.wav");
        var second = TestWav.Write(Path.Combine(_root, "b"), "mix.wav");

        var map = ProjectFolder.BuildPackagingMap([first, second, first]);

        Assert.Equal(2, map.Count);
        Assert.Equal("audio/mix.wav", map[first]);
        Assert.Equal("audio/mix_2.wav", map[second]);
    }

    [Fact]
    public void SaveProjectToFolder_InsideAudioFile_NotOverwrittenByOutsideCollision()
    {
        var packageDir = Path.Combine(_root, "package");
        var insideDir = Path.Combine(packageDir, "audio");
        Directory.CreateDirectory(insideDir);
        var inside = Path.Combine(insideDir, "mix.wav");
        File.WriteAllText(inside, "ORIGINAL");
        var outsideDir = Path.Combine(_root, "outside");
        Directory.CreateDirectory(outsideDir);
        var outside = Path.Combine(outsideDir, "mix.wav");
        File.WriteAllText(outside, "OUTSIDE");
        var insideTrack = new Track(TrackId.New(), inside, "inside", TimeSpan.FromMinutes(1), new TrackDefaults());
        var outsideTrack = new Track(TrackId.New(), outside, "outside", TimeSpan.FromMinutes(1), new TrackDefaults());
        var project = new Project(
            ProjectId.New(),
            "Collide",
            [
                new ProjectEntry(EntryId.New(), new TrackContent(insideTrack.Id)),
                new ProjectEntry(EntryId.New(), new TrackContent(outsideTrack.Id)),
            ]);
        _bus.Submit(new ClientId("setup"), 1, new LoadShow([insideTrack, outsideTrack], [project], project.Id));
        using var projects = new ProjectsViewModel(_bus, () => [insideTrack, outsideTrack]);

        projects.SaveProjectToFolder(packageDir, projects.SelectedProject!);

        Assert.Equal("ORIGINAL", File.ReadAllText(inside));
        Assert.Equal("OUTSIDE", File.ReadAllText(Path.Combine(packageDir, "audio", "mix_2.wav")));
        var document = ProjectFormat.Import(File.ReadAllText(ProjectFolder.ProjectPath(packageDir)));
        Assert.Equal("audio/mix.wav", document.Entries[0].File);
        Assert.Equal("audio/mix_2.wav", document.Entries[1].File);
    }

    [Fact]
    public async Task FolderPackage_MissingAudio_ReportsMissing_KnownEntriesImport()
    {
        var firstWav = TestWav.Write(Path.Combine(_root, "src"), "song1.wav");
        var secondWav = TestWav.Write(Path.Combine(_root, "src"), "song2.wav");
        var firstTrack = new Track(TrackId.New(), firstWav, "song1", TimeSpan.FromMinutes(1), new TrackDefaults());
        var secondTrack = new Track(TrackId.New(), secondWav, "song2", TimeSpan.FromMinutes(1), new TrackDefaults());
        var project = new Project(
            ProjectId.New(),
            "Duo",
            [
                new ProjectEntry(EntryId.New(), new TrackContent(firstTrack.Id)),
                new ProjectEntry(EntryId.New(), new TrackContent(secondTrack.Id)),
            ]);
        _bus.Submit(new ClientId("setup"), 1, new LoadShow([firstTrack, secondTrack], [project], project.Id));
        using var projects = new ProjectsViewModel(_bus, () => [firstTrack, secondTrack]);
        var packageDir = Path.Combine(_root, "package");
        projects.SaveProjectToFolder(packageDir, projects.SelectedProject!);
        File.Delete(Path.Combine(packageDir, "audio", "song2.wav"));

        var relocated = new Track(TrackId.New(), Path.Combine(packageDir, "audio", "song1.wav"), "song1", TimeSpan.FromMinutes(1), new TrackDefaults());
        using var freshBus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        freshBus.Submit(new ClientId("setup"), 1, new LoadShow([relocated], [], null));
        using var fresh = new ProjectsViewModel(
            freshBus,
            () => [relocated],
            audioImport: (_, _) => Task.FromResult(new Aria.App.ImportReport(0, 0, [])));

        var report = await fresh.OpenProjectFolderAsync(packageDir);

        Assert.NotNull(report);
        Assert.Null(report.Error);
        Assert.Equal(1, report.Added);
        Assert.Equal("audio/song2.wav", Assert.Single(report.MissingFiles));
        var imported = freshBus.Snapshot().Show.Projects.Single(pr => pr.Name == "Duo");
        Assert.Equal(relocated.Id, ((TrackContent)Assert.Single(imported.Entries).Content).TrackId);
    }

    [Fact]
    public async Task OpenProjectFolderAsync_MissingFile_ReturnsNull()
    {
        using var projects = new ProjectsViewModel(_bus, () => [FirstTrack]);

        var report = await projects.OpenProjectFolderAsync(Path.Combine(_root, "empty"));

        Assert.Null(report);
    }
}
