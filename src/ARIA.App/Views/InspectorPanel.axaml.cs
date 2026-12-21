namespace Aria.App.Views;

using Aria.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

public partial class InspectorPanel : UserControl
{
    public event EventHandler? CloseRequested;

    public InspectorPanel()
    {
        InitializeComponent();
    }

    public void ShowProject(ProjectSettingsVm vm)
    {
        Eyebrow.Text = "НАСТРОЙКИ ПРОЕКТА";
        TitleText.Text = vm.ProjectName;
        BadgeText.Text = "ПРОЕКТ";
        SubText.Text = "Изменения применяются сразу";
        Body.Content = new ProjectInspectorView { DataContext = vm };
    }

    public void ShowTrack(TrackAudioVm vm, string title)
    {
        Eyebrow.Text = "ЗВУК ВХОЖДЕНИЯ";
        TitleText.Text = title;
        BadgeText.Text = "ВХОЖДЕНИЕ";
        SubText.Text = "Изменения применяются сразу";
        Body.Content = new TrackInspectorView { DataContext = vm };
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
}
