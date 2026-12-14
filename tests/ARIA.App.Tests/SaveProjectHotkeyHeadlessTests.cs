namespace Aria.App.Tests;

using Aria.App.ViewModels;
using Aria.App.Views;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

[Collection("headless")]
public sealed class SaveProjectHotkeyHeadlessTests
{
    private readonly HeadlessUnitTestSession _session;

    public SaveProjectHotkeyHeadlessTests(HeadlessSessionFixture fixture)
    {
        _session = fixture.Session;
    }

    [Fact]
    public async Task CtrlS_RewritesAssociatedFolderProject_AndIgnoresTextBox()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var wav = TestWav.Write(Path.Combine(root, "src"), "song.wav");
            var track = new Track(TrackId.New(), wav, "song", TimeSpan.FromMinutes(1), new TrackDefaults());
            var projectId = ProjectId.New();
            var project = new Project(projectId, "HotkeySave", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))]);
            var dir = Path.Combine(root, "package");
            var chooserCalls = 0;
            var textBoxHandled = true;
            var windowHandled = false;

            await _session.Dispatch(() =>
            {
                using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
                bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
                using var vm = new ProjectsViewModel(
                    bus,
                    () => [track],
                    saveKindPicker: () =>
                    {
                        chooserCalls++;
                        return Task.FromResult<ProjectSaveKind?>(ProjectSaveKind.Folder);
                    });
                vm.SaveProjectToFolder(dir, vm.SelectedProject!);
                bus.Submit(
                    new ClientId("test"),
                    1000,
                    new SetProjectSettings(projectId, new ProjectSettings(GainOffsetDb: 7.5, Numbering: NumberingMode.All)));

                var window = new MainWindow(null, vm);
                window.Show();

                var grid = window.FindControl<Grid>("ContentGrid");
                Assert.NotNull(grid);
                var box = new TextBox { Text = "a" };
                grid.Children.Add(box);
                box.Focus();

                var textArgs = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.S,
                    KeyModifiers = KeyModifiers.Control,
                    Source = box,
                };
                box.RaiseEvent(textArgs);
                textBoxHandled = textArgs.Handled;

                var args = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.S,
                    KeyModifiers = KeyModifiers.Control,
                    Source = window,
                };
                window.RaiseEvent(args);
                windowHandled = args.Handled;

                window.Close();
                return 0;
            }, CancellationToken.None);

            Assert.False(textBoxHandled);
            Assert.True(windowHandled);
            Assert.Equal(0, chooserCalls);

            var projectJson = Aria.App.Services.ProjectFolder.ProjectPath(dir);
            var deadline = Environment.TickCount64 + 5000;
            var json = File.ReadAllText(projectJson);
            while (!json.Contains("\"gainOffsetDb\": 7.5") && Environment.TickCount64 < deadline)
            {
                await Task.Delay(20);
                json = File.ReadAllText(projectJson);
            }
            Assert.Contains("\"gainOffsetDb\": 7.5", json);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
