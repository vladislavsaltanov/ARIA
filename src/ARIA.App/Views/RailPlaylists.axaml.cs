namespace Aria.App.Views;

using Aria.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Interactivity;

public partial class RailProjects : UserControl
{
    public event EventHandler? ExpandRequested;

    public RailProjects()
    {
        InitializeComponent();
    }

    private void OnRailExpandClick(object? sender, RoutedEventArgs e) => ExpandRequested?.Invoke(this, EventArgs.Empty);

    public void SetCollapsed(bool collapsed)
    {
        RailTitle.IsVisible = !collapsed;
        RailActions.IsVisible = !collapsed;
        RailExpandButton.IsVisible = collapsed;
        RailHeaderGrid.Margin = collapsed ? new Avalonia.Thickness(0, 12, 0, 8) : new Avalonia.Thickness(20, 14, 10, 8);
        ProjectNames.Classes.Set("collapsed", collapsed);
        ProjectNames.Margin = collapsed ? new Avalonia.Thickness(8, 0, 8, 4) : new Avalonia.Thickness(10, 0, 10, 4);
    }

    private void OnRailDragOver(object? sender, DragEventArgs e) => e.DragEffects = DragDropEffects.Copy;

    private async void OnRailDropped(object? sender, DragEventArgs e)
    {
        if (DataContext is not ProjectsViewModel viewModel)
        {
            return;
        }
        try
        {
            if (viewModel.AudioImport is null && App.Host is { } host)
            {
                viewModel.AudioImport = host.ImportTracksAsync;
            }
            var files = e.DataTransfer.TryGetFiles();
            if (files is null)
            {
                return;
            }
            var paths = new List<string>();
            foreach (var file in files)
            {
                var path = file.TryGetLocalPath()
                    ?? (file.Path.IsAbsoluteUri && file.Path.Scheme == "file" ? file.Path.LocalPath : null);
                if (path is not null)
                {
                    paths.Add(path);
                }
            }
            if (paths.Count > 0)
            {
                await viewModel.ImportDroppedPathsAsync(paths);
            }
        }
        catch (Exception ex)
        {
            viewModel.SetTransientStatus($"не удалось импортировать: {ex.Message}");
        }
    }

    private void OnProjectSettingsClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item
            && item.DataContext is ProjectsViewModel.ProjectVm project
            && DataContext is ProjectsViewModel viewModel)
        {
            viewModel.OpenProjectSettingsCommand.Execute(project);
        }
    }

    private void OnProjectFolderClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item
            && item.DataContext is ProjectsViewModel.ProjectVm project
            && DataContext is ProjectsViewModel viewModel)
        {
            viewModel.ExportProjectToFolderCommand.Execute(project);
        }
    }

    private void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item
            && item.DataContext is ProjectsViewModel.ProjectVm project
            && DataContext is ProjectsViewModel viewModel)
        {
            _ = viewModel.DeleteProjectAtAsync(project);
        }
    }
}
