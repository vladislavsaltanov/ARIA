namespace Aria.App.Tests;

using Aria.App.ViewModels;
using Aria.App.Views;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

[Collection("headless")]
public sealed class RenameEntryHeadlessTests : IDisposable
{
    private static readonly Track TestTrack = new(
        TrackId.New(), "/audio/song.flac", "song", TimeSpan.FromMinutes(3), new TrackDefaults());

    private readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.StartNew(typeof(App));

    public void Dispose() => _session.Dispose();

    [Fact]
    public async Task RenameRow_ShowsEditorHidesText_EnterCommitsEscapeCancels()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id))]);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
            using var vm = new ProjectsViewModel(bus, () => [TestTrack]);
            var center = new ProjectCenter { DataContext = vm };
            var window = new Window { Content = center, Width = 1200, Height = 800 };
            window.Show();
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();

            vm.BeginEntryRename(vm.Projects[0].Entries[0]);
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();

            var editor = Find<TextBox>(center, 0, "RenameEditor");
            Assert.NotNull(editor);
            Assert.True(editor.IsVisible);
            Assert.Equal("song", editor.Text);
            Assert.False(vm.Projects[0].Entries[0].RenameTextVisible);
            var rowText = RowTextOf(center, 0);
            Assert.NotNull(rowText);
            Assert.False(rowText!.IsVisible);

            editor.Text = "Моя песня";
            Assert.Equal("Моя песня", vm.RenameDraft);
            editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();

            var content = Assert.IsType<TrackContent>(bus.Snapshot().Show.Projects[0].Entries[0].Content);
            Assert.Equal("Моя песня", content.Overrides!.Name);
            Assert.False(vm.IsRenamingEntry);
            Assert.True(vm.Projects[0].Entries[0].RenameTextVisible);

            vm.BeginEntryRename(vm.Projects[0].Entries[0]);
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();
            var editor2 = Find<TextBox>(center, 0, "RenameEditor");
            Assert.NotNull(editor2);
            Assert.True(editor2!.IsVisible);
            Assert.Equal("Моя песня", editor2.Text);
            editor2.Text = "Отменённое";
            editor2.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();

            var content2 = Assert.IsType<TrackContent>(bus.Snapshot().Show.Projects[0].Entries[0].Content);
            Assert.Equal("Моя песня", content2.Overrides!.Name);
            Assert.False(vm.IsRenamingEntry);

            vm.BeginEntryRename(vm.Projects[0].Entries[0]);
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();
            var editor3 = Find<TextBox>(center, 0, "RenameEditor");
            Assert.NotNull(editor3);
            editor3!.Text = "Через фокус";
            editor3.RaiseEvent(new RoutedEventArgs { RoutedEvent = InputElement.LostFocusEvent });
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();

            var content3 = Assert.IsType<TrackContent>(bus.Snapshot().Show.Projects[0].Entries[0].Content);
            Assert.Equal("Через фокус", content3.Overrides!.Name);
            Assert.False(vm.IsRenamingEntry);

            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    private static T? Find<T>(ProjectCenter center, int index, string name) where T : Control =>
        (center.EntryListBox.ContainerFromIndex(index) as Control)?
            .GetVisualDescendants()
            .OfType<T>()
            .FirstOrDefault(control => control.Name == name);

    private static TextBlock? RowTextOf(ProjectCenter center, int index) =>
        (center.EntryListBox.ContainerFromIndex(index) as Control)?
            .GetVisualDescendants()
            .OfType<TextBlock>()
            .FirstOrDefault(block => block.Text is not null && block.Text.Contains("song") || block.Text is not null && block.Text.Contains("Моя песня") || block.Text is not null && block.Text.Contains("Через фокус"));
}
