namespace Aria.App.Tests;

using Aria.App.Services;
using Aria.App.ViewModels;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;

public sealed class FolderImportCommandTests
{
    [Fact]
    public async Task ImportAudioFolderCommand_PassesPickedFolderToPipeline()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var track = new Track(TrackId.New(), "/audio/test.flac", "test", TimeSpan.FromMinutes(3), new TrackDefaults());
        var project = new Project(ProjectId.New(), "Main", []);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
        IReadOnlyList<string>? received = null;
        using var vm = new ProjectsViewModel(bus, () => [track],
            audioImport: (inputs, _) =>
            {
                received = inputs;
                return Task.FromResult(new Aria.App.ImportReport(0, 0, []));
            },
            folderPicker: () => Task.FromResult<IReadOnlyList<string>>(["/audio/folder"]));

        await vm.ImportAudioFolderCommand.ExecuteAsync(null);

        Assert.NotNull(received);
        Assert.Equal("/audio/folder", Assert.Single(received));
    }

    [Fact]
    public async Task ImportAudioFolderCommand_EmptyPick_SkipsPipeline()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var track = new Track(TrackId.New(), "/audio/test.flac", "test", TimeSpan.FromMinutes(3), new TrackDefaults());
        var project = new Project(ProjectId.New(), "Main", []);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
        var called = false;
        using var vm = new ProjectsViewModel(bus, () => [track],
            audioImport: (_, _) =>
            {
                called = true;
                return Task.FromResult(new Aria.App.ImportReport(0, 0, []));
            },
            folderPicker: () => Task.FromResult<IReadOnlyList<string>>([]));

        await vm.ImportAudioFolderCommand.ExecuteAsync(null);

        Assert.False(called);
        Assert.Equal(string.Empty, vm.ProjectIoStatus);
    }

    [Fact]
    public async Task ImportProjectFolderCommand_ImportsPickedFolderAndActivates()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var packageDir = Path.Combine(root, "package");
        Directory.CreateDirectory(Path.Combine(packageDir, Aria.App.Services.ProjectFolder.FolderName));
        var track = new Track(TrackId.New(), "/audio/one.flac", "one", TimeSpan.FromMinutes(3), new TrackDefaults());
        File.WriteAllText(
            Aria.App.Services.ProjectFolder.ProjectPath(packageDir),
            ProjectFormat.Export("Picked", [new ProjectExportEntry("/audio/one.flac")]));
        try
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var main = new Project(ProjectId.New(), "Main", []);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [main], main.Id));
            using var vm = new ProjectsViewModel(bus, () => [track],
                audioImport: (_, _) => Task.FromResult(new Aria.App.ImportReport(0, 0, [])),
                folderPicker: () => Task.FromResult<IReadOnlyList<string>>([packageDir]));

            await vm.ImportProjectFolderCommand.ExecuteAsync(null);

            Assert.Equal("Picked", vm.SelectedProject?.Name);
            var picked = Assert.Single(vm.Projects, pr => pr.Name == "Picked");
            Assert.Equal(picked.Id, bus.Snapshot().Show.ActiveId);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task ImportProjectFolderCommand_NonProjectFolder_SetsStatus()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(root);
        try
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var track = new Track(TrackId.New(), "/audio/one.flac", "one", TimeSpan.FromMinutes(3), new TrackDefaults());
            var main = new Project(ProjectId.New(), "Main", []);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [main], main.Id));
            using var vm = new ProjectsViewModel(bus, () => [track],
                audioImport: (_, _) => Task.FromResult(new Aria.App.ImportReport(0, 0, [])),
                transientStatusTtl: TimeSpan.FromMinutes(10),
                folderPicker: () => Task.FromResult<IReadOnlyList<string>>([root]));

            await vm.ImportProjectFolderCommand.ExecuteAsync(null);

            Assert.Equal("папка проекта не открылась", vm.ProjectIoStatus);
            Assert.Single(vm.Projects);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void AudioFileTypes_CoversHostAndPickers()
    {
        Assert.True(AudioFileTypes.Extensions.SequenceEqual([".wav", ".flac", ".mp3", ".ogg"], StringComparer.OrdinalIgnoreCase));
        Assert.True(AudioFileTypes.Filter.Patterns!.SequenceEqual(["*.wav", "*.flac", "*.mp3", "*.ogg"], StringComparer.Ordinal));
    }
}
