namespace Aria.App.Tests;

using Aria.App.Services;
using Aria.App.ViewModels;
using Aria.App.Views;
using Aria.App.Views.SettingsSections;
using Aria.Core.Commands;
using Aria.Core.Runtime;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

[Collection("headless")]
public sealed class SettingsDialogHeadlessTests : IDisposable
{
    private readonly HeadlessUnitTestSession _session;

    public SettingsDialogHeadlessTests(HeadlessSessionFixture fixture)
    {
        _session = fixture.Session;
    }

    private readonly string _hotkeysPath = Path.Combine(Path.GetTempPath(), $"aria-hk-{Guid.NewGuid():N}.json");

    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), $"aria-settings-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        foreach (var file in new[] { _hotkeysPath, _settingsPath })
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    [Fact]
    public async Task SettingsDialog_Composes_AllSections()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            using var settings = NewSettings(bus);
            var remote = new ViewModels.RemotePanelViewModel();
            var dialog = new SettingsDialog(settings, remote);
            dialog.Show();

            var pairing = dialog.GetVisualDescendants().OfType<RemotePanel>().FirstOrDefault();
            Assert.NotNull(pairing);
            Assert.False(pairing.IsVisible);
            Assert.True(dialog.NavigateTo("remote"));
            Assert.True(pairing.IsVisible);
            Assert.True(dialog.NavigateTo("audio"));
            var clock = dialog.GetVisualDescendants().OfType<ClockSection>().FirstOrDefault();
            var rowFormat = dialog.GetVisualDescendants().OfType<RowFormatSection>().FirstOrDefault();
            Assert.NotNull(clock);
            Assert.NotNull(rowFormat);
            Assert.NotNull(clock.FindControl<Button>("ResetClockButton"));
            Assert.NotNull(rowFormat.FindControl<Button>("ApplyRowFormatButton"));
            Assert.NotNull(rowFormat.FindControl<ToggleButton>("UseFileNameCheck"));
            Assert.NotNull(rowFormat.FindControl<TextBox>("RowFormatBox"));
            var playback = dialog.GetVisualDescendants().OfType<PlaybackSection>().FirstOrDefault();
            Assert.NotNull(playback);
            var smoothCheck = playback.FindControl<ToggleButton>("MeterSmoothingCheck");
            var smoothSlider = playback.FindControl<Slider>("MeterSmoothingSlider");
            Assert.NotNull(smoothCheck);
            Assert.NotNull(smoothSlider);
            var log = dialog.GetVisualDescendants().OfType<LogSection>().FirstOrDefault();
            Assert.NotNull(log);
            Assert.NotNull(log.FindControl<ComboBox>("LogLevelBox"));
            Assert.NotNull(log.FindControl<ToggleButton>("LogEnabledCheck"));
            Assert.NotNull(log.FindControl<Button>("ShowLogButton"));
            Assert.NotNull(dialog.GetVisualDescendants().OfType<MidiSection>().FirstOrDefault());
            Assert.NotNull(dialog.GetVisualDescendants().OfType<InterfaceSection>().FirstOrDefault());
            Assert.NotNull(dialog.GetVisualDescendants().OfType<ExtraSection>().FirstOrDefault());
            Assert.Equal(12, SettingsSectionRegistry.All.Count);

            dialog.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SettingsDialog_RecordsGesture_ThroughKeyPress()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            using var settings = NewSettings(bus);
            var dialog = new SettingsDialog(settings);
            dialog.Show();
            var row = settings.Hotkeys.Gestures.First(g => g.Action == "replay");

            settings.Hotkeys.BeginRecord(row);
            Assert.True(row.IsRecording);

            dialog.KeyPress(Key.F7, RawInputModifiers.Control, PhysicalKey.F7, null);

            Assert.False(row.IsRecording);
            Assert.Equal("Ctrl+f7", settings.Hotkeys.Gestures.First(g => g.Action == "replay").Gesture);
            Assert.True(File.Exists(_hotkeysPath));

            dialog.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SettingsDialog_Escape_CancelsRecording()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            using var settings = NewSettings(bus);
            var dialog = new SettingsDialog(settings);
            dialog.Show();
            var row = settings.Hotkeys.Gestures.First(g => g.Action == "replay");

            settings.Hotkeys.BeginRecord(row);
            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);

            Assert.False(row.IsRecording);
            Assert.Equal("Ctrl+R", settings.Hotkeys.Gestures.First(g => g.Action == "replay").Gesture);
            dialog.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SettingsDialog_NavSwitch_ShowsSelectedSection()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            using var settings = NewSettings(bus);
            var remote = new ViewModels.RemotePanelViewModel();
            var dialog = new SettingsDialog(settings, remote);
            dialog.Show();

            var audio = dialog.GetVisualDescendants().OfType<AudioSection>().FirstOrDefault();
            var monitors = dialog.GetVisualDescendants().OfType<MonitorsSection>().FirstOrDefault();
            var engine = dialog.GetVisualDescendants().OfType<EngineSection>().FirstOrDefault();
            var hotkeys = dialog.GetVisualDescendants().OfType<HotkeysSection>().FirstOrDefault();
            Assert.NotNull(audio);
            Assert.NotNull(monitors);
            Assert.NotNull(engine);
            Assert.NotNull(hotkeys);
            Assert.True(audio.IsVisible);

            Assert.True(dialog.NavigateTo("monitors"));
            Assert.True(monitors.IsVisible);
            Assert.False(audio.IsVisible);

            Assert.True(dialog.NavigateTo("engine"));
            Assert.True(engine.IsVisible);
            Assert.False(hotkeys.IsVisible);
            Assert.False(monitors.IsVisible);

            Assert.True(dialog.NavigateTo("hotkeys"));
            Assert.True(hotkeys.IsVisible);
            Assert.False(engine.IsVisible);

            dialog.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NavItems_ActiveButtonMatchesVisibleSection()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            using var settings = NewSettings(bus);
            var dialog = new SettingsDialog(settings, new ViewModels.RemotePanelViewModel());
            dialog.Show();
            dialog.UpdateLayout();

            var navHost = dialog.FindControl<StackPanel>("NavHost")!;
            Assert.Equal(2, navHost.Children.Count);
            var buttons = dialog.GetVisualDescendants().OfType<Button>()
                .Where(button => button.Name is not null && button.Name.StartsWith("Nav_", StringComparison.Ordinal))
                .ToDictionary(button => button.Name!, button => button);
            Assert.Equal(12, buttons.Count);
            Assert.Contains("active", buttons["Nav_audio"].Classes);
            Assert.DoesNotContain("active", buttons["Nav_clock"].Classes);

            Assert.True(dialog.NavigateTo("clock"));
            dialog.UpdateLayout();
            Assert.Contains("active", buttons["Nav_clock"].Classes);
            Assert.DoesNotContain("active", buttons["Nav_audio"].Classes);
            var clock = dialog.GetVisualDescendants().OfType<ClockSection>().First();
            Assert.True(clock.IsVisible);

            dialog.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MainWindow_HasNoRemoteTab()
    {
        await _session.Dispatch(() =>
        {
            var window = new MainWindow(null);
            window.Show();

            Assert.Null(window.FindControl<TabItem>("RemoteTab"));

            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SettingsDialog_HasMockHeaderAndDoneButton()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            using var settings = NewSettings(bus);
            var dialog = new SettingsDialog(settings, new ViewModels.RemotePanelViewModel());
            dialog.Show();
            dialog.UpdateLayout();

            Assert.NotNull(dialog.FindControl<Button>("DoneButton"));
            Assert.NotNull(dialog.FindControl<TextBlock>("MiniClockText"));
            Assert.Equal("0", dialog.FindControl<TextBlock>("HeaderRemotesCount")!.Text);
            Assert.False(dialog.FindControl<StackPanel>("GeneratorWarnPanel")!.IsVisible);

            dialog.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MainWindow_OpensProjectInspectorInPlaceOfQueue_AndRestoresOnClose()
    {
        await _session.Dispatch(() =>
        {
            var window = new MainWindow(null);
            window.Show();
            window.SetQueueOpen(true);
            window.UpdateLayout();
            var inspector = window.FindControl<InspectorPanel>("InspectorPanel")!;
            var queue = window.FindControl<QueueColumn>("QueueColumn")!;
            Assert.False(inspector.IsVisible);
            Assert.True(queue.IsVisible);

            var vm = new ProjectSettingsVm(_ => { }, Aria.Core.Model.ProjectId.New(), null, "Проект");
            window.OpenProjectInspector(vm);
            window.UpdateLayout();
            Assert.True(inspector.IsVisible);
            Assert.False(queue.IsVisible);
            Assert.NotNull(inspector.GetVisualDescendants().OfType<ProjectInspectorView>().FirstOrDefault());

            inspector.FindControl<Button>("CloseButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.False(inspector.IsVisible);
            Assert.True(queue.IsVisible);
            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MainWindow_RowMenuAudio_OpensTrackInspector()
    {
        await _session.Dispatch(() =>
        {
            var track = new Aria.Core.Model.Track(Aria.Core.Model.TrackId.New(), "/audio/a.flac", "Трек", TimeSpan.FromMinutes(3), new Aria.Core.Model.TrackDefaults());
            var project = new Aria.Core.Model.Project(Aria.Core.Model.ProjectId.New(), "Проект", [new Aria.Core.Model.ProjectEntry(Aria.Core.Model.EntryId.New(), new Aria.Core.Model.TrackContent(track.Id))]);
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            bus.Submit(new Aria.Core.Commands.ClientId("setup"), 1, new Aria.Core.Commands.LoadShow([track], [project], project.Id));
            using var projects = new ProjectsViewModel(bus, () => [track]);
            using var queue = new QueueViewModel(bus, null, () => [track]);
            var window = new MainWindow(null, projects, queue);
            window.ProjectCenter.TrackInspectorRequest = (editor, title) =>
            {
                window.OpenTrackInspector(editor, title);
                return true;
            };
            window.Width = 1200;
            window.Height = 760;
            window.Show();
            window.UpdateLayout();
            var list = window.ProjectCenter.EntryListBox;
            var container = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            var more = container.GetVisualDescendants().OfType<Button>().First(button => button.Classes.Contains("rowMore"));
            var menu = container.GetVisualDescendants().OfType<Border>().First(border => border.Classes.Contains("plRow")).ContextMenu!;
            var point = more.TranslatePoint(new Point(more.Bounds.Width / 2, more.Bounds.Height / 2), window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            window.UpdateLayout();
            var inspector = window.FindControl<InspectorPanel>("InspectorPanel")!;
            Assert.True(inspector.IsVisible);
            Assert.NotNull(inspector.GetVisualDescendants().OfType<TrackInspectorView>().FirstOrDefault());
            Assert.False(menu.IsOpen);
            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SettingsDialog_ClockReset_RequiresConfirmation()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            using var settings = NewSettings(bus);
            var dialog = new SettingsDialog(settings);
            dialog.Show();
            Assert.True(dialog.NavigateTo("clock"));
            dialog.UpdateLayout();
            var clock = dialog.GetVisualDescendants().OfType<ClockSection>().First();
            clock.FindControl<Button>("ResetClockButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            dialog.UpdateLayout();
            var overlay = dialog.FindControl<Border>("ClockConfirmOverlay")!;
            Assert.True(overlay.IsVisible);
            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.False(overlay.IsVisible);
            dialog.Close();
            return 0;
        }, CancellationToken.None);
    }

    private SettingsViewModel NewSettings(CommandBus bus) => new(
        bus,
        new HotkeyService(HotkeyConfig.Default, _ => { }),
        _hotkeysPath,
        new AppSettingsStore(_settingsPath));
}
