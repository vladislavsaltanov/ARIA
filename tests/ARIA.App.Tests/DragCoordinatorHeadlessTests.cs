namespace Aria.App.Tests;

using System.Collections.Immutable;
using Aria.App.ViewModels;
using Aria.App.Views;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

[Collection("headless")]
public sealed class DragCoordinatorHeadlessTests
{
    private static readonly Track TestTrack = new(
        TrackId.New(), "/audio/drag.flac", "drag", TimeSpan.FromMinutes(3), new TrackDefaults());

    private readonly HeadlessUnitTestSession _session;

    public DragCoordinatorHeadlessTests(HeadlessSessionFixture fixture) => _session = fixture.Session;

    [Fact]
    public async Task ScrolledList_DragMovesRowUnderPointer()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var entries = Enumerable.Range(0, 30)
                .Select(_ => new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id)))
                .ToImmutableArray();
            var project = new Project(ProjectId.New(), "Main", entries);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
            using var vm = new ProjectsViewModel(bus, () => [TestTrack]);
            var center = new ProjectCenter { DataContext = vm };
            var queue = new ListBox { IsVisible = false };
            var window = new Window { Content = new Grid { Children = { center, queue } }, Width = 900, Height = 500 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var list = center.EntryListBox;
            var scroller = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            scroller.Offset = new Vector(0, 400);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            list.UpdateLayout();

            var grabbed = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(12));
            var target = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(15));
            var grabbedVm = vm.VisibleEntries[12];
            var press = grabbed.TranslatePoint(new Point(80, grabbed.Bounds.Height / 2), window)!.Value;
            var release = target.TranslatePoint(new Point(80, 2), window)!.Value;

            _ = new DragCoordinator(list, queue);
            window.MouseMove(press);
            window.MouseDown(press, MouseButton.Left);
            window.MouseMove(new Point(press.X, press.Y + 10));
            window.MouseMove(release);
            window.MouseUp(release, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(14, vm.EntryIndex(grabbedVm.Id));
            window.Close();
            return 0;
        }, CancellationToken.None);
    }
}
