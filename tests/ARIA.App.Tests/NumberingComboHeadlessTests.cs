namespace Aria.App.Tests;

using Aria.App.Services;
using Aria.App.ViewModels;
using Aria.App.Views;
using Aria.App.Views.SettingsSections;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

[Collection("headless")]
public sealed class NumberingComboHeadlessTests(HeadlessSessionFixture fixture)
{
    private static double RelativeX(Visual visual, Visual ancestor)
    {
        var point = visual.TranslatePoint(new Point(0, 0), ancestor);
        var origin = ancestor.TranslatePoint(new Point(0, 0), ancestor);
        Assert.NotNull(point);
        Assert.NotNull(origin);
        return point!.Value.X - origin!.Value.X;
    }

    private static double CenterDeltaY(Visual content, Visual cell)
    {
        var center = content.TranslatePoint(new Point(0, content.Bounds.Height / 2), cell);
        Assert.NotNull(center);
        return center!.Value.Y - (cell.Bounds.Height / 2);
    }

    private static ComboBoxItem ItemByText(ComboBox combo, string text) =>
        combo.Items.OfType<ComboBoxItem>().Single(item => item.Content?.ToString() == text);

    private static void AssertComboState(ComboBox combo, int expectedIndex, string expectedText)
    {
        Assert.Equal(expectedIndex, combo.SelectedIndex);
        Assert.Equal(expectedText, (combo.SelectedItem as ComboBoxItem)?.Content?.ToString());
        combo.IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();

        var selected = combo.Items.OfType<ComboBoxItem>().Single(item => item.IsSelected);
        Assert.Equal(expectedText, selected.Content?.ToString());
        Assert.Equal(expectedIndex, combo.Items.OfType<ComboBoxItem>().ToList().IndexOf(selected));

        var closedText = combo.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == expectedText);
        var popupText = selected.GetVisualDescendants().OfType<TextBlock>().First();
        Assert.Equal(RelativeX(closedText, combo), RelativeX(popupText, combo));
        var closedDeltaY = CenterDeltaY(closedText, combo);
        Assert.True(Math.Abs(closedDeltaY) <= 0.5, $"closed combo '{expectedText}' text center deltaY={closedDeltaY:0.#} (comboHeight={combo.Bounds.Height:0.#}, textHeight={closedText.Bounds.Height:0.#})");
        var popupDeltaY = CenterDeltaY(popupText, selected);
        Assert.True(Math.Abs(popupDeltaY) <= 0.5, $"popup item '{expectedText}' text center deltaY={popupDeltaY:0.#} (itemHeight={selected.Bounds.Height:0.#}, textHeight={popupText.Bounds.Height:0.#})");

        combo.IsDropDownOpen = false;
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public async Task ProjectDialog_NumberingCombo_SelectionIndexAndHighlightMatchVmChoice()
    {
        await fixture.Session.Dispatch(() =>
        {
            var cases = new[]
            {
                (Numbering: (NumberingMode?)null, Index: 0, Text: "Глобал"),
                (Numbering: (NumberingMode?)NumberingMode.All, Index: 1, Text: "Все"),
                (Numbering: (NumberingMode?)NumberingMode.TracksOnly, Index: 2, Text: "Только треки"),
                (Numbering: (NumberingMode?)NumberingMode.Off, Index: 3, Text: "Выключена"),
            };
            foreach (var testCase in cases)
            {
                var vm = new ProjectSettingsVm(_ => { }, ProjectId.New(), new ProjectSettings(Numbering: testCase.Numbering, NormalizeEnabled: true));
                var dialog = new ProjectSettingsDialog(vm);
                dialog.Show();
                var tabs = dialog.FindControl<TabControl>("ProjectSettingsTabs")!;

                tabs.SelectedIndex = 3;
                dialog.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var numbering = dialog.FindControl<ComboBox>("NumberingChoiceBox")!;
                AssertComboState(numbering, testCase.Index, testCase.Text);

                tabs.SelectedIndex = 1;
                dialog.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var normalize = dialog.GetVisualDescendants().OfType<ComboBox>().Single();
                AssertComboState(normalize, 1, "Включена");

                dialog.Close();
            }
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ProjectDialog_NumberingCombo_SelectedItemUsesDistinctHighlightBrush()
    {
        await fixture.Session.Dispatch(() =>
        {
            var vm = new ProjectSettingsVm(_ => { }, ProjectId.New(), new ProjectSettings(Numbering: NumberingMode.All));
            var dialog = new ProjectSettingsDialog(vm);
            dialog.Show();
            var tabs = dialog.FindControl<TabControl>("ProjectSettingsTabs")!;
            tabs.SelectedIndex = 3;
            dialog.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var combo = dialog.FindControl<ComboBox>("NumberingChoiceBox")!;
            combo.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();

            var selectedBrush = ItemByText(combo, "Все")
                .GetVisualDescendants().OfType<ContentPresenter>().First().Background as SolidColorBrush;
            var otherBrush = ItemByText(combo, "Только треки")
                .GetVisualDescendants().OfType<ContentPresenter>().First().Background as SolidColorBrush;

            Assert.NotNull(selectedBrush);
            Assert.Equal(Color.Parse("#2A2113"), selectedBrush!.Color);
            Assert.NotEqual(selectedBrush.Color, otherBrush?.Color);

            combo.IsDropDownOpen = false;
            dialog.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SettingsDialog_GlobalNumberingCombo_SelectionMatchesVmChoice()
    {
        await fixture.Session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var hotkeysPath = Path.Combine(Path.GetTempPath(), $"aria-hotkeys-{Guid.NewGuid():N}.json");
            var settingsPath = Path.Combine(Path.GetTempPath(), $"aria-row-{Guid.NewGuid():N}.json");
            using var viewModel = new SettingsViewModel(bus, new HotkeyService(HotkeyConfig.Default, _ => { }), hotkeysPath, new AppSettingsStore(settingsPath));
            try
            {
                viewModel.RowFormat.ApplyMixer(new Aria.Core.State.MixerState(0, false, TimeSpan.Zero, Smoothing.Default, GlobalAudioSettings.Default with { Numbering = NumberingMode.All }));
                var dialog = new SettingsDialog(viewModel);
                dialog.Show();
                var nav = dialog.FindControl<ListBox>("SectionNav")!;
                nav.SelectedIndex = Enumerable.Range(0, nav.ItemCount)
                    .Single(i => nav.Items[i]?.ToString() == "Формат строк");
                dialog.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.DoesNotContain(
                    dialog.GetVisualDescendants().OfType<AudioSection>().Single()
                        .GetVisualDescendants().OfType<ComboBox>(),
                    c => c.Items.OfType<ComboBoxItem>().FirstOrDefault()?.Content?.ToString() == "Все");
                var combo = dialog.GetVisualDescendants().OfType<RowFormatSection>().Single()
                    .GetVisualDescendants().OfType<ComboBox>()
                    .Single(c => c.Items.OfType<ComboBoxItem>().FirstOrDefault()?.Content?.ToString() == "Все");

                AssertComboState(combo, 0, "Все");

                combo.IsDropDownOpen = true;
                Dispatcher.UIThread.RunJobs();
                var selectedBrush = ItemByText(combo, "Все")
                    .GetVisualDescendants().OfType<ContentPresenter>().First().Background as SolidColorBrush;
                Assert.NotNull(selectedBrush);
                Assert.Equal(Color.Parse("#2A2113"), selectedBrush!.Color);

                dialog.Close();
            }
            finally
            {
                File.Delete(hotkeysPath);
            }
            return 0;
        }, CancellationToken.None);
    }
}
