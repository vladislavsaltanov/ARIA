namespace Aria.App.Tests;

using Aria.App.ViewModels;
using Aria.App.Views;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;

[Collection("headless")]
public sealed class EntryTooltipHeadlessTests
{
    private static readonly Track TestTrack = new(
        TrackId.New(), "/audio/rain.flac", "Осенний дождь", TimeSpan.FromMinutes(3), new TrackDefaults());

    private readonly HeadlessUnitTestSession _session;

    public EntryTooltipHeadlessTests(HeadlessSessionFixture fixture)
    {
        _session = fixture.Session;
    }

    [Fact]
    public async Task PlaylistRow_Tooltip_BindsToFullNameAndPath()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var project = new Project(ProjectId.New(), "Main",
            [
                new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id)),
                new ProjectEntry(EntryId.New(), new NoteContent("ремарка")),
            ]);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
            using var vm = new ProjectsViewModel(bus, () => [TestTrack]);
            var center = new ProjectCenter { DataContext = vm };
            var window = new Window { Content = center, Width = 1200, Height = 800 };
            window.Show();
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();

            var trackRow = RowBorder(center, 0);
            var noteRow = RowBorder(center, 1);
            Assert.Equal("Осенний дождь\n/audio/rain.flac", ToolTip.GetTip(trackRow));
            Assert.Null(ToolTip.GetTip(noteRow));

            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    private static Border RowBorder(ProjectCenter center, int index) =>
        (center.EntryListBox.ContainerFromIndex(index) as Control)!
            .GetVisualDescendants()
            .OfType<Border>()
            .First(border => border.Classes.Contains("plRow"));
}
