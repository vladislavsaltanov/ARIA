namespace Aria.App.Views.SettingsSections;

using Avalonia.Controls;
using Avalonia.Interactivity;

public partial class InterfaceSection : UserControl
{
    private readonly Button[] _scaleButtons;

    public InterfaceSection()
    {
        InitializeComponent();
        _scaleButtons = [Scale90, Scale100, Scale110, Scale125];
    }

    private void OnScaleClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }
        foreach (var item in _scaleButtons)
        {
            item.Classes.Set("active", ReferenceEquals(item, button));
        }
        ScaleValueText.Text = button.Content?.ToString() ?? "100%";
    }
}
