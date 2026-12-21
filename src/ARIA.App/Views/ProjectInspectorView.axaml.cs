namespace Aria.App.Views;

using Avalonia.Controls;
using Avalonia.Interactivity;

public partial class ProjectInspectorView : UserControl
{
    public ProjectInspectorView()
    {
        InitializeComponent();
    }

    private void OnTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }
        var tabs = new[] { (TabTransitions, PaneTransitions), (TabNormalization, PaneNormalization), (TabEq, PaneEq), (TabProject, PaneProject) };
        foreach (var (tab, pane) in tabs)
        {
            var active = ReferenceEquals(tab, button);
            tab.Classes.Set("active", active);
            pane.IsVisible = active;
        }
    }
}
