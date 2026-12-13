namespace Aria.App.Tests;

using Aria.App.ViewModels;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;

public sealed class RenameEntryViewModelTests
{
    private static readonly Track TestTrack = new(
        TrackId.New(), "/audio/test.flac", "test", TimeSpan.FromMinutes(3), new TrackDefaults());

    private static (CommandBus Bus, Project Project, ProjectsViewModel Vm) Setup(params ProjectEntry[] entries)
    {
        var project = new Project(ProjectId.New(), "Main", [.. entries]);
        var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
        var vm = new ProjectsViewModel(bus, () => [TestTrack]);
        return (bus, project, vm);
    }

    private static ProjectEntry TrackEntry(ProjectOverrides? overrides = null) =>
        new(EntryId.New(), new TrackContent(TestTrack.Id, overrides));

    private static ProjectEntry NoteEntry(string text) => new(EntryId.New(), new NoteContent(text));

    private static ProjectOverrides? OverridesOf(CommandBus bus, int index) =>
        (Assert.IsType<TrackContent>(bus.Snapshot().Show.Projects[0].Entries[index].Content)).Overrides;

    [Fact]
    public void BeginRename_SetsDraftToCurrentName_AndRowIsRenaming()
    {
        var (_, _, vm) = Setup(TrackEntry(), TrackEntry());
        using var _ = vm;

        vm.BeginEntryRename(vm.Projects[0].Entries[0]);

        Assert.Equal("test", vm.RenameDraft);
        Assert.True(vm.IsRenamingEntry);
        Assert.True(vm.Projects[0].Entries[0].IsRenaming);
        Assert.False(vm.Projects[0].Entries[1].IsRenaming);
        Assert.True(vm.Projects[0].Entries[0].RenameTextVisible == false);
        Assert.True(vm.Projects[0].Entries[1].RenameTextVisible);
    }

    [Fact]
    public void BeginRename_OnNote_IsNoOp()
    {
        var (_, _, vm) = Setup(TrackEntry(), NoteEntry("ремарка"));
        using var _ = vm;

        vm.BeginEntryRename(vm.Projects[0].Entries[1]);

        Assert.False(vm.IsRenamingEntry);
        Assert.False(vm.Projects[0].Entries[1].IsRenaming);
    }

    [Fact]
    public void CommitRename_SetsNameOverride_PreservesOtherOverrides()
    {
        var (bus, _, vm) = Setup(TrackEntry(new ProjectOverrides(EndAction: EndAction.Pause)));
        using var _ = vm;

        vm.BeginEntryRename(vm.Projects[0].Entries[0]);
        vm.RenameDraft = "Мой трек";
        vm.CommitEntryRename();

        var overrides = OverridesOf(bus, 0);
        Assert.NotNull(overrides);
        Assert.Equal("Мой трек", overrides!.Name);
        Assert.Equal(EndAction.Pause, overrides.EndAction);
        Assert.Equal("test", TestTrack.DefaultName);
        Assert.Equal("Мой трек", vm.Projects[0].Entries[0].DisplayName);
        Assert.False(vm.IsRenamingEntry);
        Assert.False(vm.Projects[0].Entries[0].IsRenaming);
    }

    [Fact]
    public void CommitRename_EmptyDraft_ClearsOverrideKeepsOthers()
    {
        var (bus, _, vm) = Setup(TrackEntry(new ProjectOverrides(Name: "старое", EndAction: EndAction.Pause)));
        using var _ = vm;

        vm.BeginEntryRename(vm.Projects[0].Entries[0]);
        Assert.Equal("старое", vm.RenameDraft);
        vm.RenameDraft = "   ";
        vm.CommitEntryRename();

        var overrides = OverridesOf(bus, 0);
        Assert.NotNull(overrides);
        Assert.Null(overrides!.Name);
        Assert.Equal(EndAction.Pause, overrides.EndAction);
        Assert.Equal("test", vm.Projects[0].Entries[0].DisplayName);
    }

    [Fact]
    public void CommitRename_SameValue_NoSubmitChange()
    {
        var seed = new ProjectOverrides(Name: "Мой трек", EndAction: EndAction.Pause);
        var (bus, _, vm) = Setup(TrackEntry(seed));
        using var _ = vm;

        vm.BeginEntryRename(vm.Projects[0].Entries[0]);
        vm.CommitEntryRename();

        Assert.Equal(seed, OverridesOf(bus, 0));
    }

    [Fact]
    public void Rename_IsPerInstance()
    {
        var (bus, _, vm) = Setup(TrackEntry(), TrackEntry());
        using var _ = vm;

        vm.BeginEntryRename(vm.Projects[0].Entries[0]);
        vm.RenameDraft = "Мой трек";
        vm.CommitEntryRename();

        Assert.Equal("Мой трек", OverridesOf(bus, 0)!.Name);
        Assert.Null(OverridesOf(bus, 1));
        Assert.Equal("test", vm.Projects[0].Entries[1].DisplayName);
    }

    [Fact]
    public void CancelRename_LeavesOverrideUnchanged()
    {
        var seed = new ProjectOverrides(Name: "старое", EndAction: EndAction.Pause);
        var (bus, _, vm) = Setup(TrackEntry(seed));
        using var _ = vm;

        vm.BeginEntryRename(vm.Projects[0].Entries[0]);
        vm.RenameDraft = "новое";
        vm.CancelEntryRename();

        Assert.Equal(seed, OverridesOf(bus, 0));
        Assert.False(vm.IsRenamingEntry);
        Assert.Equal(string.Empty, vm.RenameDraft);
        Assert.False(vm.Projects[0].Entries[0].IsRenaming);
    }

    [Fact]
    public void CommitRenameText_SetsOverride()
    {
        var (bus, _, vm) = Setup(TrackEntry());
        using var _ = vm;

        vm.BeginEntryRename(vm.Projects[0].Entries[0]);
        vm.CommitEntryRenameText(vm.Projects[0].Entries[0], "  Мой трек  ");

        Assert.Equal("Мой трек", OverridesOf(bus, 0)!.Name);
        Assert.False(vm.IsRenamingEntry);
    }

    [Fact]
    public void PendingRename_CommitsOnSelectionChange()
    {
        var (bus, _, vm) = Setup(TrackEntry(), TrackEntry());
        using var _ = vm;

        vm.BeginEntryRename(vm.Projects[0].Entries[0]);
        vm.RenameDraft = "Мой трек";
        vm.SelectedEntry = vm.Projects[0].Entries[1];

        Assert.False(vm.IsRenamingEntry);
        Assert.Equal("Мой трек", OverridesOf(bus, 0)!.Name);
    }

    [Fact]
    public async Task Rename_PersistsThroughPlainExportImport()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var project = new Project(ProjectId.New(), "RenameExport", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))]);
            using var seedBus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            seedBus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            string json;
            using (var seedVm = new ProjectsViewModel(seedBus, () => [track]))
            {
                seedVm.BeginEntryRename(seedVm.Projects[0].Entries[0]);
                seedVm.RenameDraft = "Мой трек";
                seedVm.CommitEntryRename();

                var exportPath = Path.Combine(root, "plain.aria-project.json");
                await seedVm.FinishExportAsync(
                    () => Task.FromResult<Stream>(new FileStream(exportPath, FileMode.Create, FileAccess.Write)),
                    Path.GetFileName(exportPath),
                    root,
                    project.Id);
                json = File.ReadAllText(exportPath);
            }

            Assert.Contains("\"name\": \"\\u041C\\u043E\\u0439 \\u0442\\u0440\\u0435\\u043A\"", json);
            Assert.Equal("Мой трек", ProjectFormat.Import(json).Entries[0].Name);

            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [], null));
            using var vm = new ProjectsViewModel(bus, () => [track]);

            await vm.ImportDocumentAsync(json);

            var imported = Assert.Single(vm.Projects);
            Assert.Equal("Мой трек", Assert.Single(imported.Entries).Overrides!.Name);
            Assert.Equal("Мой трек", bus.Snapshot().Show.Projects.Single().Entries.Single().Content is TrackContent content ? content.Overrides!.Name : null);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task Rename_OnAssociatedProject_AutosavesFile()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var project = new Project(ProjectId.New(), "RenameAutosave", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))]);
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            using var vm = new ProjectsViewModel(bus, () => [track]);
            var dir = Path.Combine(root, "package");
            vm.SaveProjectToFolder(dir, vm.SelectedProject!);
            Assert.DoesNotContain("Мой трек", FolderProjectJson(dir));

            vm.BeginEntryRename(vm.Projects[0].Entries[0]);
            vm.RenameDraft = "Мой трек";
            vm.CommitEntryRename();

            await PollUntilAsync(() => FolderProjectJson(dir).Contains("\"name\": \"\\u041C\\u043E\\u0439 \\u0442\\u0440\\u0435\\u043A\""));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void CommitRename_NameOnlyOverrideCleared_BecomesNull()
    {
        var (bus, _, vm) = Setup(TrackEntry(new ProjectOverrides(Name: "старое")));
        using var _ = vm;

        vm.BeginEntryRename(vm.Projects[0].Entries[0]);
        vm.RenameDraft = "   ";
        vm.CommitEntryRename();

        Assert.Null(OverridesOf(bus, 0));
        Assert.Equal("test", vm.Projects[0].Entries[0].DisplayName);
    }

    [Fact]
    public void PendingRename_CommitsOnProjectChange()
    {
        var first = new Project(ProjectId.New(), "First", [TrackEntry()]);
        var second = new Project(ProjectId.New(), "Second", []);
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [first, second], first.Id));
        using var vm = new ProjectsViewModel(bus, () => [TestTrack]);

        vm.BeginEntryRename(vm.Projects[0].Entries[0]);
        vm.RenameDraft = "Переименован";
        vm.SelectedProject = vm.Projects[1];

        Assert.False(vm.IsRenamingEntry);
        Assert.Equal("Переименован", OverridesOf(bus, 0)!.Name);
    }

    [Fact]
    public void PendingRename_CommitsBeforeNoteEdit()
    {
        var (bus, _, vm) = Setup(TrackEntry(), NoteEntry("ремарка"));
        using var _ = vm;

        vm.BeginEntryRename(vm.Projects[0].Entries[0]);
        vm.RenameDraft = "Мой трек";
        vm.BeginNoteEdit(vm.Projects[0].Entries[1]);

        Assert.False(vm.IsRenamingEntry);
        Assert.True(vm.IsEditingNote);
        Assert.Equal("Мой трек", OverridesOf(bus, 0)!.Name);
    }

    private static string FolderProjectJson(string dir) =>
        File.ReadAllText(Aria.App.Services.ProjectFolder.ProjectPath(dir));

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
}
