namespace Aria.App.Views.SettingsSections;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

public partial class InterfaceSection : UserControl
{
    private readonly Button[] _scaleButtons;

    public InterfaceSection()
    {
        InitializeComponent();
        _scaleButtons = [Scale90, Scale100, Scale110, Scale125];
        Loaded += (_, _) =>
        {
            var dialog = this.GetVisualAncestors().OfType<SettingsDialog>().FirstOrDefault();
            ApplySelection(dialog?.UiScalePercent ?? 100);
        };
    }

    private void OnScaleClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Content?.ToString() is not { } text)
        {
            return;
        }
        var percent = int.TryParse(text.TrimEnd('%'), out var value) ? value : 100;
        ApplySelection(percent);
        this.GetVisualAncestors().OfType<SettingsDialog>().FirstOrDefault()?.ApplyUiScale(percent);
    }

    private void ApplySelection(int percent)
    {
        foreach (var item in _scaleButtons)
        {
            item.Classes.Set("active", item.Content?.ToString() == $"{percent}%");
        }
        ScaleValueText.Text = $"{percent}%";
    }
}
