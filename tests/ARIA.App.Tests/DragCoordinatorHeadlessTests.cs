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
    public async Task ListWithNotes_DragMovesTrackAcrossNotes()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var first = new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id));
            var note = new ProjectEntry(EntryId.New(), new NoteContent("ремарка"));
            var second = new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id));
            var project = new Project(ProjectId.New(), "Main", [first, note, second]);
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
            var last = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(2));
            var firstItem = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            var from = last.TranslatePoint(new Point(120, last.Bounds.Height / 2), window)!.Value;
            var to = firstItem.TranslatePoint(new Point(120, 4), window)!.Value;

            _ = new DragCoordinator(list, queue);
            window.MouseMove(from);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(new Point(from.X, from.Y - 10));
            window.MouseMove(to);
            window.MouseUp(to, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();

            var entries = bus.Snapshot().Show.Projects[0].Entries;
            Assert.Equal(3, entries.Length);
            Assert.Same(second, entries[0]);
            Assert.Same(first, entries[1]);
            Assert.Same(note, entries[2]);
            window.Close();
            return 0;
        }, CancellationToken.None);
    }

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

            var realized = Enumerable.Range(0, 30)
                .Select(index => list.ContainerFromIndex(index))
                .OfType<ListBoxItem>()
                .ToList();
            Assert.True(realized.Count >= 3, $"realized={realized.Count}");
            var grabbed = realized[1];
            var target = realized[2];
            var grabbedIndex = list.IndexFromContainer(grabbed);
            var targetIndex = list.IndexFromContainer(target);
            var grabbedVm = vm.VisibleEntries[grabbedIndex];
            var press = grabbed.TranslatePoint(new Point(80, grabbed.Bounds.Height / 2), window)!.Value;
            var release = target.TranslatePoint(new Point(80, 2), window)!.Value;

            _ = new DragCoordinator(list, queue);
            window.MouseMove(press);
            window.MouseDown(press, MouseButton.Left);
            window.MouseMove(new Point(press.X, press.Y + 10));
            window.MouseMove(release);
            window.MouseUp(release, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(targetIndex - 1, vm.EntryIndex(grabbedVm.Id));
            window.Close();
            return 0;
        }, CancellationToken.None);
    }
}
