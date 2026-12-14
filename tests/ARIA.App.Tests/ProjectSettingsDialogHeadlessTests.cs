namespace Aria.App.Tests;

using Aria.App.ViewModels;
using Aria.App.Views;
using Aria.Core.Model;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;

[Collection("headless")]
public sealed class ProjectSettingsDialogHeadlessTests
{
    private readonly HeadlessUnitTestSession _session;

    public ProjectSettingsDialogHeadlessTests(HeadlessSessionFixture fixture)
    {
        _session = fixture.Session;
    }

    [Fact]
    public async Task ProjectSettingsDialog_ShowsControls_AndSaveSubmits()
    {
        await _session.Dispatch(() =>
        {
            var submitted = new List<Aria.Core.Commands.Command>();
            var vm = new ProjectSettingsVm(submitted.Add, ProjectId.New(), null) { NumberingChoice = ProjectSettingsVm.NumberingModeChoice.All };
            var dialog = new ProjectSettingsDialog(vm);
            dialog.Show();

            var tabs = dialog.FindControl<TabControl>("ProjectSettingsTabs");
            Assert.NotNull(tabs);
            Assert.Equal(["Переход", "Нормализация", "Эквалайзер", "Проект"],
                tabs!.Items.OfType<TabItem>().Select(tab => tab.Header?.ToString()));

            tabs.SelectedIndex = 0;
            dialog.UpdateLayout();
            Assert.NotNull(dialog.FindControl<ComboBox>("DefaultEndActionBox"));

            tabs.SelectedIndex = 3;
            dialog.UpdateLayout();
            Assert.NotNull(dialog.FindControl<ComboBox>("NumberingChoiceBox"));

            var saveButton = dialog.FindControl<Button>("SaveProjectSettingsButton");
            Assert.NotNull(saveButton);

            saveButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var command = Assert.IsType<Aria.Core.Commands.SetProjectSettings>(Assert.Single(submitted));
            Assert.NotNull(command.Value);
            Assert.Equal(NumberingMode.All, command.Value.Numbering);

            dialog.Close();
            return 0;
        }, CancellationToken.None);
    }
}
