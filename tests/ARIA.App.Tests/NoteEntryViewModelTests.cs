namespace Aria.App.Tests;

using Aria.App.ViewModels;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;

public sealed class NoteEntryViewModelTests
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

    private static (CommandBus Bus, Project Project, ProjectsViewModel Vm) SetupWith(ProjectSettings settings, params ProjectEntry[] entries)
    {
        var project = new Project(ProjectId.New(), "Main", [.. entries], settings);
        var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
        var vm = new ProjectsViewModel(bus, () => [TestTrack]);
        return (bus, project, vm);
    }

    private static ProjectEntry TrackEntry() => new(EntryId.New(), new TrackContent(TestTrack.Id));

    private static ProjectEntry NoteEntry(string text) => new(EntryId.New(), new NoteContent(text));

    [Fact]
    public void NoteRow_RendersTextWithoutAudioFields()
    {
        var (_, _, vm) = Setup(TrackEntry(), NoteEntry("первая строка\nвторая строка"));
        using var _ = vm;

        var row = vm.Projects[0].Entries[1];

        Assert.True(row.IsNote);
        Assert.Equal("первая строка вторая строка", row.RowText);
        Assert.Equal("первая строка\nвторая строка", row.Note);
        Assert.Equal(TimeSpan.Zero, row.Duration);
        Assert.Null(row.Waveform);
        Assert.False(row.IsFaulted);
        Assert.False(row.IsLinked);
        Assert.Equal(string.Empty, row.Position);
    }

    [Fact]
    public void NoteRows_DoNotShiftTrackNumbers()
    {
        var (_, _, vm) = Setup(TrackEntry(), NoteEntry("один"), TrackEntry(), NoteEntry("два"), TrackEntry());
        using var _ = vm;
        var rows = vm.Projects[0].Entries;

        Assert.Equal(["01", "", "02", "", "03"], rows.Select(row => row.Position));
    }

    [Fact]
    public void ToggleNoteExpanded_FlipsExpansionState()
    {
        var (_, _, vm) = Setup(TrackEntry(), NoteEntry("ремарка"));
        using var _ = vm;
        Assert.False(vm.Projects[0].Entries[1].IsExpanded);

        vm.ToggleNoteExpanded(vm.Projects[0].Entries[1]);
        Assert.True(vm.Projects[0].Entries[1].IsExpanded);

        vm.ToggleNoteExpanded(vm.Projects[0].Entries[1]);
        Assert.False(vm.Projects[0].Entries[1].IsExpanded);
    }

    [Fact]
    public void AddNote_WithAnchor_InsertsAboveAnchorAndSelectsIt()
    {
        var (bus, _, vm) = Setup(TrackEntry(), TrackEntry());
        using var _ = vm;
        var anchor = vm.Projects[0].Entries[1];

        vm.AddNote(vm.Projects[0], anchor);

        var entries = bus.Snapshot().Show.Projects[0].Entries;
        Assert.Equal(3, entries.Length);
        Assert.IsType<NoteContent>(entries[1].Content);
        Assert.IsType<TrackContent>(entries[2].Content);
        Assert.True(vm.SelectedEntry!.IsNote);
    }

    [Fact]
    public void AddNote_WithoutAnchor_AppendsAtEnd()
    {
        var (bus, _, vm) = Setup(TrackEntry());
        using var _ = vm;

        vm.AddNote(vm.Projects[0]);

        var entries = bus.Snapshot().Show.Projects[0].Entries;
        Assert.Equal(2, entries.Length);
        Assert.IsType<NoteContent>(entries[1].Content);
        Assert.True(vm.SelectedEntry!.IsNote);
    }

    [Fact]
    public void IsSelectedProjectEmpty_TracksProjectEmptiness()
    {
        var (_, _, emptyVm) = Setup();
        using var _ = emptyVm;
        Assert.True(emptyVm.IsSelectedProjectEmpty);

        var (_, _, vm) = Setup(TrackEntry());
        using var _2 = vm;
        Assert.False(vm.IsSelectedProjectEmpty);
    }

    [Fact]
    public void CountText_ListsTracksAndNotes()
    {
        var (_, _, vm) = Setup(TrackEntry(), NoteEntry("один"), NoteEntry("два"));
        using var _ = vm;

        Assert.Contains("1 трек", vm.EntryCountText);
        Assert.Contains("2 заметки", vm.EntryCountText);
    }

    [Fact]
    public void Search_MatchesNoteText()
    {
        var (_, _, vm) = Setup(TrackEntry(), NoteEntry("после фанфар — свет"));
        using var _ = vm;

        vm.CenterSearchText = "фанфар";

        var row = Assert.Single(vm.VisibleEntries);
        Assert.True(row.IsNote);
    }

    [Fact]
    public void SetNoteText_UpdatesShow()
    {
        var (bus, _, vm) = Setup(TrackEntry(), NoteEntry("старый"));
        using var _ = vm;

        vm.SetNoteText(vm.Projects[0].Entries[1], "новый");

        Assert.Equal("новый", Assert.IsType<NoteContent>(bus.Snapshot().Show.Projects[0].Entries[1].Content).Text);
    }

    [Fact]
    public void CommitNoteEdit_SavesDraft()
    {
        var (bus, _, vm) = Setup(TrackEntry(), NoteEntry("старый"));
        using var _ = vm;

        vm.BeginNoteEdit(vm.Projects[0].Entries[1]);
        Assert.True(vm.IsEditingNote);
        vm.NoteDraft = "черновик";
        vm.CommitNoteEdit();

        Assert.False(vm.IsEditingNote);
        Assert.Equal("черновик", Assert.IsType<NoteContent>(bus.Snapshot().Show.Projects[0].Entries[1].Content).Text);
        Assert.False(vm.Projects[0].Entries[1].IsEditing);
    }

    [Fact]
    public void CommitNoteEdit_KeepsOldText_WhenDraftIsBlank()
    {
        var (bus, _, vm) = Setup(TrackEntry(), NoteEntry("старый"));
        using var _ = vm;

        vm.BeginNoteEdit(vm.Projects[0].Entries[1]);
        vm.NoteDraft = "   ";
        vm.CommitNoteEdit();

        Assert.Equal("старый", Assert.IsType<NoteContent>(bus.Snapshot().Show.Projects[0].Entries[1].Content).Text);
    }

    [Fact]
    public void ToggleNoteExpanded_CommitsPendingDraft()
    {
        var (bus, _, vm) = Setup(TrackEntry(), NoteEntry("старый"));
        using var _ = vm;

        vm.BeginNoteEdit(vm.Projects[0].Entries[1]);
        vm.NoteDraft = "на ходу";
        vm.ToggleNoteExpanded(vm.Projects[0].Entries[1]);

        Assert.False(vm.IsEditingNote);
        Assert.Equal("на ходу", Assert.IsType<NoteContent>(bus.Snapshot().Show.Projects[0].Entries[1].Content).Text);
    }

    [Fact]
    public void BeginNoteEdit_OnAnotherNote_CommitsPrevious()
    {
        var (bus, _, vm) = Setup(TrackEntry(), NoteEntry("первая"), NoteEntry("вторая"));
        using var _ = vm;

        vm.BeginNoteEdit(vm.Projects[0].Entries[1]);
        vm.NoteDraft = "правка первой";
        vm.BeginNoteEdit(vm.Projects[0].Entries[2]);
        vm.NoteDraft = "правка второй";
        vm.CommitNoteEdit();

        Assert.Equal("правка первой", Assert.IsType<NoteContent>(bus.Snapshot().Show.Projects[0].Entries[1].Content).Text);
        Assert.Equal("правка второй", Assert.IsType<NoteContent>(bus.Snapshot().Show.Projects[0].Entries[2].Content).Text);
    }

    [Fact]
    public void TrackCommands_AreIgnoredForNotes()
    {
        var (bus, _, vm) = Setup(TrackEntry(), NoteEntry("ремарка"));
        using var _ = vm;
        var note = vm.Projects[0].Entries[1];

        vm.EnqueueEntry(note);
        vm.PlayEntry(note);
        vm.SetEntryEndAction(note, EndAction.Pause);

        Assert.Empty(bus.Snapshot().Queue.Items);
        Assert.IsType<NoteContent>(bus.Snapshot().Show.Projects[0].Entries[1].Content);
    }

    [Fact]
    public void NotesNumbering_On_NotesConsumeNumbers()
    {
        var (_, _, vm) = SetupWith(new ProjectSettings(Numbering: NumberingMode.All), TrackEntry(), NoteEntry("два"), TrackEntry());
        using var _ = vm;

        Assert.Equal(["01", "02", "03"], vm.Projects[0].Entries.Select(row => row.Position));
    }

    [Fact]
    public void NotesNumbering_Off_Unchanged()
    {
        var (_, _, vm) = Setup(TrackEntry(), NoteEntry("два"), TrackEntry());
        using var _ = vm;

        Assert.Equal(["01", "", "02"], vm.Projects[0].Entries.Select(row => row.Position));
    }

    [Fact]
    public void SettingsOnlyChange_RebuildsRows()
    {
        var (bus, project, vm) = Setup(TrackEntry(), NoteEntry("два"), TrackEntry());
        using var _ = vm;
        Assert.Equal(["01", "", "02"], vm.Projects[0].Entries.Select(row => row.Position));

        bus.Submit(new ClientId("test"), 99, new SetProjectSettings(project.Id, new ProjectSettings(Numbering: NumberingMode.All)));

        Assert.Equal(["01", "02", "03"], vm.Projects[0].Entries.Select(row => row.Position));
    }

    [Fact]
    public void Numbering_TracksOnly_TracksNumberedNotesEmpty()
    {
        var (_, _, vm) = SetupWith(new ProjectSettings(Numbering: NumberingMode.TracksOnly), TrackEntry(), NoteEntry("два"), TrackEntry());
        using var _ = vm;

        Assert.Equal(["01", "", "02"], vm.Projects[0].Entries.Select(row => row.Position));
    }

    [Fact]
    public void Numbering_Off_AllPositionsEmpty()
    {
        var (_, _, vm) = SetupWith(new ProjectSettings(Numbering: NumberingMode.Off), TrackEntry(), NoteEntry("два"), TrackEntry());
        using var _ = vm;

        Assert.Equal(["", "", ""], vm.Projects[0].Entries.Select(row => row.Position));
    }

    [Fact]
    public void Numbering_GlobalAll_ProjectInherits()
    {
        var (bus, _, vm) = Setup(TrackEntry(), NoteEntry("два"), TrackEntry());
        using var _ = vm;

        bus.Submit(new ClientId("test"), 50, new SetGlobalAudio(GlobalAudioSettings.Default with { Numbering = NumberingMode.All }));

        Assert.Equal(["01", "02", "03"], vm.Projects[0].Entries.Select(row => row.Position));
    }

    [Fact]
    public void Numbering_GlobalOff_ProjectInherits()
    {
        var (bus, _, vm) = Setup(TrackEntry(), NoteEntry("два"), TrackEntry());
        using var _ = vm;

        bus.Submit(new ClientId("test"), 51, new SetGlobalAudio(GlobalAudioSettings.Default with { Numbering = NumberingMode.Off }));

        Assert.Equal(["", "", ""], vm.Projects[0].Entries.Select(row => row.Position));
    }

    [Fact]
    public void Numbering_ProjectOff_BeatsGlobalAll()
    {
        var (bus, _, vm) = SetupWith(new ProjectSettings(Numbering: NumberingMode.Off), TrackEntry(), NoteEntry("два"), TrackEntry());
        using var _ = vm;

        bus.Submit(new ClientId("test"), 52, new SetGlobalAudio(GlobalAudioSettings.Default with { Numbering = NumberingMode.All }));

        Assert.Equal(["", "", ""], vm.Projects[0].Entries.Select(row => row.Position));
    }

    [Fact]
    public void Export_InheritingProject_GlobalAll_WritesLegacyTrue()
    {
        var (bus, _, vm) = SetupWith(new ProjectSettings(), TrackEntry());
        using var _ = vm;

        bus.Submit(new ClientId("test"), 60, new SetGlobalAudio(GlobalAudioSettings.Default with { Numbering = NumberingMode.All }));

        var json = vm.ExportSelectedDocument();

        Assert.Contains("\"countNotesInNumbering\": true", json);
        Assert.Contains("\"numbering\": null", json);
    }

    [Fact]
    public void RowEndActionBadge_UsesProjectDefault()
    {
        var (_, _, vm) = SetupWith(new ProjectSettings(DefaultEndAction: EndAction.Pause), TrackEntry());
        using var _ = vm;

        Assert.Equal(EndAction.Pause, vm.Projects[0].Entries[0].EffectiveEndAction);
    }

    [Fact]
    public void ExportDocument_KeepsNoteTextInProjectFile()
    {
        var (_, _, vm) = Setup(TrackEntry(), NoteEntry("кусок сценария"));
        using var _ = vm;

        var json = vm.ExportSelectedDocument();
        var document = ProjectFormat.Import(json);

        var note = Assert.Single(document.Entries, e => e.Kind == "note");
        Assert.Equal("кусок сценария", note.Text);
        Assert.Null(note.File);
    }
}
