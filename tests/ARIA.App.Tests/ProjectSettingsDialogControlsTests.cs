using Aria.App.Tests;
using Aria.App.ViewModels;
using Aria.App.Views;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

[Collection("headless")]
public sealed class ProjectSettingsDialogControlsTests(HeadlessSessionFixture fixture)
{
    [Fact]
    public async Task ReproC_RealDialogControls_SaveSettingsToController()
    {
        using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
        var track = new Track(TrackId.New(), "/audio/one.flac", "one", TimeSpan.FromMinutes(1), new TrackDefaults());
        var project = new Project(ProjectId.New(), "DialogRepro", [new ProjectEntry(EntryId.New(), new TrackContent(track.Id))]);
        bus.Submit(new ClientId("setup"), 1, new LoadShow([track], [project], project.Id));
        using var vm = new ProjectsViewModel(bus, () => [track]);

        await fixture.Session.Dispatch(() =>
        {
            var dialogVm = vm.CreateProjectSettingsVm(vm.SelectedProject!);
            var dialog = new ProjectSettingsDialog(dialogVm);
            dialog.Show();

            var tabs = dialog.FindControl<TabControl>("ProjectSettingsTabs")!;
            tabs.SelectedIndex = 0;
            dialog.UpdateLayout();

            var ownManual = dialog.GetVisualDescendants().OfType<CheckBox>()
                .Single(c => c.Content?.ToString()?.Contains("кроссфейд вручную") == true);
            ownManual.IsChecked = true;
            dialog.UpdateLayout();
            Assert.True(dialogVm.OwnManualCrossfade);

            var sliders = dialog.GetVisualDescendants().OfType<Slider>().ToList();
            var manual = sliders.Single(s => Math.Abs(s.Maximum - 5000) < 0.01
                && (s.Parent as Panel)?.Children.OfType<TextBlock>().Any(t => t.Text?.Contains("вручную") == true) == true);
            manual.Value = 2345;
            dialog.UpdateLayout();
            Assert.Equal(2345, dialogVm.ManualCrossfadeMs);

            var save = dialog.FindControl<Button>("SaveProjectSettingsButton")!;
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            dialog.Close();
            return 0;
        }, CancellationToken.None);

        var settings = bus.Snapshot().Show.Projects.Single().Settings;
        Assert.NotNull(settings);
        Assert.Equal(TimeSpan.FromMilliseconds(2345), settings!.ManualCrossfade);
    }
}
