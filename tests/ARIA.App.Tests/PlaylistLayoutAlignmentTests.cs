namespace Aria.App.Tests;

using Aria.App.ViewModels;
using Aria.App.Views;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;

[Collection("headless")]
public sealed class PlaylistLayoutAlignmentTests
{
    private readonly HeadlessUnitTestSession _session;

    public PlaylistLayoutAlignmentTests(HeadlessSessionFixture fixture)
    {
        _session = fixture.Session;
    }

    [Fact]
    public async Task PlaylistHeaderColumns_AlignWithRowCells()
    {
        await _session.Dispatch(() =>
        {
            var track = new Track(TrackId.New(), "/audio/test.flac", "test", TimeSpan.FromMinutes(3), new TrackDefaults());
            var entry = new ProjectEntry(EntryId.New(), new TrackContent(track.Id));
            var project = new Project(ProjectId.New(), "Main", [entry]);
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
            using var vm = new ProjectsViewModel(bus, () => [track]);
            var center = new ProjectCenter { DataContext = vm };
            var window = new Window { Content = center, Width = 1200, Height = 800 };
            window.Show();
            window.UpdateLayout();

            var headerCells = center.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.Classes.Contains("col")).ToDictionary(t => t.Text ?? string.Empty);
            var row = center.GetVisualDescendants().OfType<Border>()
                .First(b => b.Classes.Contains("plRow"));
            var rowText = row.GetVisualDescendants().OfType<TextBlock>()
                .First(t => t.Text == track.DefaultName);
            var duration = row.GetVisualDescendants().OfType<TextBlock>()
                .First(t => t.Classes.Contains("duration"));

            var headerTrack = headerCells["ТРЕК"];
            var headerTime = headerCells["ВРЕМЯ"];
            var headerLeft = headerTrack.TranslatePoint(new Point(0, 0), center)!.Value.X;
            var rowLeft = rowText.TranslatePoint(new Point(0, 0), center)!.Value.X;
            Assert.True(Math.Abs(headerLeft - rowLeft) <= 0.5, $"ТРЕК header {headerLeft} vs row {rowLeft}");

            var headerRight = headerTime.TranslatePoint(new Point(0, 0), center)!.Value.X + headerTime.Bounds.Width;
            var durationRight = duration.TranslatePoint(new Point(0, 0), center)!.Value.X + duration.Bounds.Width;
            Assert.True(Math.Abs(headerRight - durationRight) <= 1.0, $"ВРЕМЯ header right {headerRight} vs duration right {durationRight}");

            window.Close();
            return 0;
        }, CancellationToken.None);
    }
}
