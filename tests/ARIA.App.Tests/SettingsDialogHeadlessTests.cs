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
            Assert.True(pairing.IsVisible);
            var clock = dialog.GetVisualDescendants().OfType<ClockSection>().FirstOrDefault();
            var rowFormat = dialog.GetVisualDescendants().OfType<RowFormatSection>().FirstOrDefault();
            Assert.NotNull(clock);
            Assert.NotNull(rowFormat);
            Assert.NotNull(clock.FindControl<Button>("ResetClockButton"));
            Assert.NotNull(rowFormat.FindControl<Button>("ApplyRowFormatButton"));
            Assert.NotNull(rowFormat.FindControl<CheckBox>("UseFileNameCheck"));
            Assert.NotNull(rowFormat.FindControl<TextBox>("RowFormatBox"));
            var playback = dialog.GetVisualDescendants().OfType<PlaybackSection>().FirstOrDefault();
            Assert.NotNull(playback);
            var smoothCheck = playback.FindControl<CheckBox>("MeterSmoothingCheck");
            var smoothSlider = playback.FindControl<Slider>("MeterSmoothingSlider");
            Assert.NotNull(smoothCheck);
            Assert.NotNull(smoothSlider);
            var log = dialog.GetVisualDescendants().OfType<LogSection>().FirstOrDefault();
            Assert.NotNull(log);
            Assert.NotNull(log.FindControl<ComboBox>("LogLevelBox"));
            Assert.NotNull(log.FindControl<CheckBox>("LogEnabledCheck"));
            Assert.NotNull(log.FindControl<Button>("ShowLogButton"));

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

            var nav = dialog.FindControl<ListBox>("SectionNav");
            Assert.NotNull(nav);
            Assert.Equal(9, nav.ItemCount);

            nav.SelectedIndex = 1;
            var monitors = dialog.GetVisualDescendants().OfType<MonitorsSection>().FirstOrDefault();
            Assert.NotNull(monitors);
            Assert.True(monitors.IsVisible);

            nav.SelectedIndex = 7;
            var engine = dialog.GetVisualDescendants().OfType<EngineSection>().FirstOrDefault();
            var hotkeys = dialog.GetVisualDescendants().OfType<HotkeysSection>().FirstOrDefault();
            Assert.NotNull(engine);
            Assert.NotNull(hotkeys);
            Assert.True(engine.IsVisible);
            Assert.False(hotkeys.IsVisible);
            Assert.False(monitors.IsVisible);

            nav.SelectedIndex = 2;
            Assert.True(hotkeys.IsVisible);
            Assert.False(engine.IsVisible);

            dialog.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NavItems_SelectedPaintedOthersTransparentOnHover()
    {
        await _session.Dispatch(async () =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            using var settings = NewSettings(bus);
            var dialog = new SettingsDialog(settings, new ViewModels.RemotePanelViewModel());
            dialog.Show();

            var nav = dialog.FindControl<ListBox>("SectionNav");
            Assert.NotNull(nav);
            nav.UpdateLayout();

            ContentPresenter PresenterOf(int index)
            {
                var item = Assert.IsType<ListBoxItem>(nav.ContainerFromIndex(index));
                Assert.Equal(4, item.Margin.Bottom);
                return item.GetVisualDescendants().OfType<ContentPresenter>()
                    .First(p => p.Name == "PART_ContentPresenter");
            }

            Color BackgroundOf(int index)
            {
                var brush = Assert.IsAssignableFrom<ISolidColorBrush>(PresenterOf(index).Background);
                return brush.Color;
            }

            nav.SelectedIndex = 1;
            await Task.Delay(350);
            nav.UpdateLayout();
            Assert.Equal(Color.Parse("#FF18191A"), BackgroundOf(1));
            Assert.Equal(Colors.Transparent, BackgroundOf(0));

            var hoverItem = Assert.IsType<ListBoxItem>(nav.ContainerFromIndex(2));
            var point = hoverItem.TranslatePoint(
                new Point(hoverItem.Bounds.Width / 2, hoverItem.Bounds.Height / 2), dialog)!.Value;
            dialog.MouseMove(point);
            await Task.Delay(350);

            Assert.Equal(Colors.Transparent, BackgroundOf(2));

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
    public async Task NavItems_TextIsVerticallyCentered()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            using var settings = NewSettings(bus);
            var dialog = new SettingsDialog(settings, new ViewModels.RemotePanelViewModel());
            dialog.Show();

            var nav = dialog.FindControl<ListBox>("SectionNav");
            Assert.NotNull(nav);
            nav.UpdateLayout();

            var mismatches = new List<string>();
            for (var index = 0; index < nav.ItemCount; index++)
            {
                if (nav.ContainerFromIndex(index) is not ListBoxItem item)
                {
                    continue;
                }
                var presenter = item.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault();
                var text = item.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault();
                if (presenter is null || text is null)
                {
                    continue;
                }
                var presenterCenter = presenter.TranslatePoint(
                    new Avalonia.Point(presenter.Bounds.Width / 2, presenter.Bounds.Height / 2), dialog)!.Value;
                var textCenter = text.TranslatePoint(
                    new Avalonia.Point(text.Bounds.Width / 2, text.Bounds.Height / 2), dialog)!.Value;
                if (Math.Abs(textCenter.Y - presenterCenter.Y) > 1.0)
                {
                    mismatches.Add($"{index} '{text.Text}' d={textCenter.Y - presenterCenter.Y:F1}");
                }
                var leftInset = text.TranslatePoint(new Avalonia.Point(0, 0), dialog)!.Value.X
                    - presenter.TranslatePoint(new Avalonia.Point(0, 0), dialog)!.Value.X;
                if (Math.Abs(leftInset - 12.0) > 1.0)
                {
                    mismatches.Add($"{index} '{text.Text}' leftInset={leftInset:F1}");
                }
            }
            Assert.True(mismatches.Count == 0, string.Join("; ", mismatches));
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
