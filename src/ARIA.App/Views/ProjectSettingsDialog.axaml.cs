namespace Aria.App.Views;

using Aria.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

public partial class ProjectSettingsDialog : Window
{
    public ProjectSettingsDialog()
        : this(null)
    {
    }

    public ProjectSettingsDialog(ProjectSettingsVm? viewModel)
    {
        InitializeComponent();
        if (viewModel is not null)
        {
            DataContext = viewModel;
        }
        global::Aria.App.App.AttachToolTipDismiss(this);
        AddHandler(InputElement.KeyDownEvent, OnDialogKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ProjectSettingsVm viewModel)
        {
            viewModel.SaveCommand.Execute(null);
        }
        Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }
}
