namespace Aria.App.Views;

using Aria.App.Services;
using Aria.App.ViewModels;
using Aria.Core.Model;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

public partial class ProjectCenter : UserControl
{
    public ProjectCenter()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, OnPanelPointerPressed, RoutingStrategies.Tunnel);
        DataContextChanged += OnDataContextChanged;
        EntryList.LayoutUpdated += (_, _) =>
        {
            if (_compact)
            {
                ApplyCompact(this);
            }
        };
    }

    private ProjectsViewModel? _bound;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_bound is not null)
        {
            _bound.ImportFailed -= OnImportFailed;
            _bound.AudioImportIncomplete -= OnAudioImportIncomplete;
            _bound.ProjectImportMissing -= OnProjectImportMissing;
            _bound.ExportSucceeded -= OnExportSucceeded;
            _bound.RevealRequested -= OnRevealRequested;
            _bound.ConfirmDeleteProject = null;
        }
        _bound = DataContext as ProjectsViewModel;
        if (_bound is not null)
        {
            _bound.ImportFailed += OnImportFailed;
            _bound.AudioImportIncomplete += OnAudioImportIncomplete;
            _bound.ProjectImportMissing += OnProjectImportMissing;
            _bound.ExportSucceeded += OnExportSucceeded;
            _bound.RevealRequested += OnRevealRequested;
            _bound.ConfirmDeleteProject = ConfirmDeleteProjectAsync;
        }
    }

    private void OnRevealRequested(ProjectsViewModel.EntryVm row)
    {
        EntryList.UpdateLayout();
        EntryList.ScrollIntoView(row);
    }

    private async void OnImportFailed(string message)
    {
        await ShowInfoDialog("Импорт проекта не удался", message);
    }

    private async void OnAudioImportIncomplete(string message)
    {
        await ShowInfoDialog("Импорт аудио", message);
    }

    private const int MaxListedMissing = 30;

    private async void OnProjectImportMissing(ProjectsViewModel.ProjectImportReport report)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }
        if (DataContext is not ProjectsViewModel viewModel)
        {
            return;
        }
        ResetDragState();
        var listed = string.Join("\n", report.MissingFiles.Take(MaxListedMissing));
        if (report.MissingFiles.Length > MaxListedMissing)
        {
            listed += $"\n…и ещё {report.MissingFiles.Length - MaxListedMissing}";
        }
        var find = new Button { Content = "Найти файлы…", VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
        var dismiss = new Button { Content = "Понятно", VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
        var dialog = new Window
        {
            Title = "Не хватает файлов",
            Width = 460,
            MinWidth = 380,
            MinHeight = 140,
            MaxWidth = 640,
            SizeToContent = SizeToContent.Height,
            CanResize = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Spacing = 12,
                Margin = new Thickness(16),
                Children =
                {
                    new ScrollViewer
                    {
                        MaxHeight = 320,
                        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                        Content = new TextBlock
                        {
                            Text = $"В проекте «{report.ProjectName}» не хватает файлов: {report.MissingFiles.Length}\n{listed}",
                            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                        },
                    },
                    new StackPanel
                    {
                        Orientation = Avalonia.Layout.Orientation.Horizontal,
                        Spacing = 8,
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                        Children = { find, dismiss },
                    },
                },
            },
        };
        global::Aria.App.App.AttachToolTipDismiss(dialog);
        global::Aria.App.App.AttachDialogHotkeys(dialog, owner);
        find.Click += (_, _) => dialog.Close("find");
        dismiss.Click += (_, _) => dialog.Close(null);
        if (await dialog.ShowDialog<string?>(owner) == "find")
        {
            await PickMissingAsync(viewModel);
        }
    }

    private async Task PickMissingAsync(ProjectsViewModel viewModel)
    {
        if (TopLevel.GetTopLevel(this) is not { } topLevel)
        {
            return;
        }
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Найти файлы треков",
            AllowMultiple = true,
            FileTypeFilter =
            [
                AudioFileTypes.Filter,
            ],
        });
        if (files.Count == 0)
        {
            return;
        }
        if (viewModel.AudioImport is null && App.Host is { } host)
        {
            viewModel.AudioImport = host.ImportTracksAsync;
        }
        await viewModel.ImportAudioFilesAsync(files.Select(file => file.Path.LocalPath), silent: true);
        ResetDragState();
    }

    private async void OnExportSucceeded(string fileName, string message)
    {
        await ShowInfoDialog("Проект экспортирован", message);
    }

    private async Task<bool> ConfirmDeleteProjectAsync(ProjectsViewModel.ProjectVm project)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return false;
        }
        var remove = new Button { Content = "Удалить", VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
        var cancel = new Button { Content = "Отмена", VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
        var dialog = new Window
        {
            Title = $"Закрыть проект «{project.Name}»?",
            Width = 440,
            MinWidth = 360,
            MinHeight = 120,
            MaxWidth = 600,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Spacing = 12,
                Margin = new Thickness(16),
                Children =
                {
                    new TextBlock
                    {
                        Text = "Проект будет закрыт и убран из списка. Файлы и папка проекта на диске останутся — его можно открыть заново.",
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    },
                    new StackPanel
                    {
                        Orientation = Avalonia.Layout.Orientation.Horizontal,
                        Spacing = 8,
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                        Children = { remove, cancel },
                    },
                },
            },
        };
        global::Aria.App.App.AttachToolTipDismiss(dialog);
        global::Aria.App.App.AttachDialogHotkeys(dialog, owner);
        remove.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        return await dialog.ShowDialog<bool>(owner);
    }

    private async Task ShowInfoDialog(string title, string message)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }
        var ok = new Button { Content = "OK", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
        var dialog = new Window
        {
            Title = title,
            Width = 460,
            MinWidth = 380,
            MinHeight = 140,
            MaxWidth = 640,
            SizeToContent = SizeToContent.Height,
            CanResize = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Spacing = 12,
                Margin = new Thickness(16),
                Children =
                {
                    new ScrollViewer
                    {
                        MaxHeight = 320,
                        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                        Content = new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    },
                    ok,
                },
            },
        };
        global::Aria.App.App.AttachToolTipDismiss(dialog);
        global::Aria.App.App.AttachDialogHotkeys(dialog, owner);
        ok.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
    }

    public event EventHandler? ScenarioToggleRequested;


    public ListBox EntryListBox => EntryList;

    public void ApplyGestures(HotkeyService hotkeys) =>
        ToolTip.SetTip(ScenarioButton, HotkeyLabels.Tip(HotkeyLabels.Label("toggle-script"), hotkeys.GestureFor("toggle-script")));

    private void OnScenarioClick(object? sender, RoutedEventArgs e) => ScenarioToggleRequested?.Invoke(this, EventArgs.Empty);

    private void OnSearchToggleClick(object? sender, RoutedEventArgs e)
    {
        SearchPanel.IsVisible = !SearchPanel.IsVisible;
        if (SearchPanel.IsVisible)
        {
            Dispatcher.UIThread.Post(() =>
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
            });
        }
        else
        {
            ClearSearch();
        }
    }

    private void OnSearchCloseClick(object? sender, RoutedEventArgs e)
    {
        SearchPanel.IsVisible = false;
        ClearSearch();
    }

    private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SearchPanel.IsVisible = false;
            ClearSearch();
            e.Handled = true;
        }
    }

    private void ClearSearch()
    {
        if (DataContext is ProjectsViewModel viewModel)
        {
            viewModel.ClearSearchCommand.Execute(null);
        }
    }

    private void OnRenameProjectMenuClick(object? sender, RoutedEventArgs e)
    {
        TitleText.IsVisible = false;
        TitleBox.IsVisible = true;
        TitleBox.Focus();
        TitleBox.SelectAll();
    }

    private void OnProjectSettingsMenuClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ProjectsViewModel viewModel && viewModel.SelectedProject is { } project)
        {
            viewModel.OpenProjectSettingsCommand.Execute(project);
        }
    }


    private void OnDeleteProjectClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ProjectsViewModel viewModel)
        {
            viewModel.DeleteProjectCommand.Execute(null);
        }
    }

    private void OnEntryDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox list
            && list.SelectedItem is ProjectsViewModel.EntryVm entry
            && DataContext is ProjectsViewModel viewModel)
        {
            if (entry.IsNote)
            {
                viewModel.BeginNoteEdit(entry);
                return;
            }
            if (entry.IsRenaming)
            {
                return;
            }
            if (entry.IsFaulted)
            {
                _ = ShowFaultDialog(entry);
                return;
            }
            viewModel.PlayEntry(entry);
        }
    }

    private void OnRowTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Grid grid
            || grid.DataContext is not ProjectsViewModel.EntryVm entry
            || DataContext is not ProjectsViewModel viewModel)
        {
            return;
        }
        if (entry.IsRenaming
            && e.Source is Visual renameSource
            && (renameSource is TextBox { Name: "RenameEditor" }
                || renameSource.GetVisualAncestors().OfType<TextBox>().Any(box => box.Name == "RenameEditor")))
        {
            return;
        }
        if (entry.IsFaulted)
        {
            _ = ShowFaultDialog(entry);
            return;
        }
        if (entry.IsNote)
        {
            if (e.Source is Visual source
                && source.GetVisualAncestors().OfType<TextBox>().Any(box => box.Name == "NoteEditor"))
            {
                return;
            }

            viewModel.ToggleNoteExpanded(entry);
        }
    }

    private void OnNoteDividerSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is not Grid divider)
        {
            return;
        }
        var text = divider.Children.OfType<TextBlock>().FirstOrDefault(block => block.Name == "NoteDividerText");
        if (text is null)
        {
            return;
        }
        var max = Math.Min(620.0, Math.Max(120.0, divider.Bounds.Width - 100.0));

        if (Math.Abs(text.MaxWidth - max) > 0.5)
        {
            text.MaxWidth = max;
        }
    }

    private void OnRowMoreClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control anchor)
        {
            return;
        }
        if (anchor.DataContext is ProjectsViewModel.EntryVm { IsNote: false } entry
            && DataContext is ProjectsViewModel viewModel
            && TrackInspectorRequest is { } openInspector)
        {
            ResetDragState();
            openInspector(viewModel.CreateEntryAudioEditor(entry), entry.DisplayName);
            e.Handled = true;
            return;
        }
        var owner = anchor.GetVisualAncestors().OfType<Border>().FirstOrDefault(border => border.ContextMenu is not null);
        if (owner?.ContextMenu is { } menu)
        {
            menu.DataContext = anchor.DataContext;
            menu.Open(owner);
        }
        e.Handled = true;
    }

    private void OnAddNoteClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ProjectsViewModel viewModel && viewModel.SelectedProject is { } project)
        {
            ResetDragState();
            var anchor = sender is MenuItem { DataContext: ProjectsViewModel.EntryVm entry } ? entry : null;
            viewModel.AddNote(project, anchor);
        }
    }

    private void OnEditNoteClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item
            && item.DataContext is ProjectsViewModel.EntryVm entry
            && DataContext is ProjectsViewModel viewModel)
        {
            viewModel.BeginNoteEdit(entry);
        }
    }

    private void OnRenameEntryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item
            && item.DataContext is ProjectsViewModel.EntryVm entry
            && DataContext is ProjectsViewModel viewModel)
        {
            viewModel.BeginEntryRename(entry);
        }
    }

    private void OnEntryListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.F2)
        {
            return;
        }
        if (sender is ListBox { SelectedItem: ProjectsViewModel.EntryVm { IsNote: true } entry }
            && DataContext is ProjectsViewModel viewModel)
        {
            viewModel.BeginNoteEdit(entry);
            e.Handled = true;
        }
    }

    private void OnPanelPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not ProjectsViewModel viewModel)
        {
            return;
        }
        var editingNote = viewModel.IsEditingNote;
        var renamingEntry = viewModel.IsRenamingEntry;
        if (!editingNote && !renamingEntry)
        {
            return;
        }
        var inEditor = e.Source is Visual source
            && (source is TextBox { Name: "NoteEditor" or "RenameEditor" }
                || source.GetVisualAncestors().OfType<TextBox>().Any(box => box.Name is "NoteEditor" or "RenameEditor"));
        if (inEditor)
        {
            return;
        }
        if (editingNote)
        {
            viewModel.CommitNoteEdit();
        }
        if (renamingEntry)
        {
            viewModel.CommitEntryRename();
        }
    }

    private void OnNoteEditorAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not TextBox editor)
        {
            return;
        }
        Dispatcher.UIThread.Post(() =>
        {
            editor.Focus();
            editor.CaretIndex = editor.Text?.Length ?? 0;
            editor.SelectAll();
        });
    }

    private void OnNoteEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not ProjectsViewModel viewModel)
        {
            return;
        }
        if (e.Key == Key.Escape)
        {
            viewModel.CancelNoteEdit();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            viewModel.CommitNoteEdit();
            e.Handled = true;
        }
    }

    private void OnNoteEditorLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ProjectsViewModel viewModel)
        {
            viewModel.CommitNoteEdit();
        }
    }

    private void OnRenameEditorAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not TextBox editor)
        {
            return;
        }
        Dispatcher.UIThread.Post(() =>
        {
            editor.Focus();
            editor.CaretIndex = editor.Text?.Length ?? 0;
            editor.SelectAll();
        });
    }

    private void OnRenameEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not ProjectsViewModel viewModel)
        {
            return;
        }
        if (e.Key == Key.Escape)
        {
            viewModel.CancelEntryRename();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            if (sender is TextBox { DataContext: ProjectsViewModel.EntryVm entry } editor)
            {
                viewModel.CommitEntryRenameText(entry, editor.Text ?? string.Empty);
            }
            else
            {
                viewModel.CommitEntryRename();
            }
            e.Handled = true;
        }
    }

    private void OnRenameEditorLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ProjectsViewModel viewModel)
        {
            viewModel.CommitEntryRename();
        }
    }

    private void OnFaultIconTapped(object? sender, TappedEventArgs e)
    {
        if (sender is PathIcon icon
            && icon.DataContext is ProjectsViewModel.EntryVm entry)
        {
            e.Handled = true;
            _ = ShowFaultDialog(entry);
        }
    }

    private async Task ShowFaultDialog(ProjectsViewModel.EntryVm entry)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }
        if (DataContext is not ProjectsViewModel viewModel)
        {
            return;
        }
        ResetDragState();
        var missing = viewModel.IsTrackMissing(entry);
        var buttons = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
        };
        var dialog = new Window
        {
            Title = entry.DisplayName,
            Width = 460,
            MinWidth = 380,
            MinHeight = 140,
            MaxWidth = 640,
            SizeToContent = SizeToContent.Height,
            CanResize = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Spacing = 12,
                Margin = new Thickness(16),
                Children =
                {
                    new ScrollViewer
                    {
                        MaxHeight = 320,
                        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                        Content = new TextBlock { Text = viewModel.DescribeFault(entry), TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    },
                    buttons,
                },
            },
        };
        if (missing)
        {
            var find = new Button { Content = "Найти…", VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
            var remove = new Button { Content = "Убрать из проекта", VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
            var ignore = new Button { Content = "Игнорировать", VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
            global::Aria.App.App.AttachToolTipDismiss(dialog);
            find.Click += (_, _) => dialog.Close("find");
            remove.Click += (_, _) => dialog.Close("remove");
            ignore.Click += (_, _) => dialog.Close("ignore");
            buttons.Children.Add(find);
            buttons.Children.Add(remove);
            buttons.Children.Add(ignore);
        }
        else
        {
            var ok = new Button { Content = "OK", VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
            ok.Click += (_, _) => dialog.Close("ignore");
            buttons.Children.Add(ok);
        }
        global::Aria.App.App.AttachDialogHotkeys(dialog, owner);
        var choice = await dialog.ShowDialog<string>(owner);
        if (choice == "remove")
        {
            viewModel.RemoveEntryAt(entry);
        }
        else if (choice == "find")
        {
            await PickRelinkAsync(entry);
        }
    }

    private async Task PickRelinkAsync(ProjectsViewModel.EntryVm entry)
    {
        if (TopLevel.GetTopLevel(this) is not { } topLevel)
        {
            return;
        }
        if (DataContext is not ProjectsViewModel viewModel)
        {
            return;
        }
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Найти файл трека",
            AllowMultiple = false,
            FileTypeFilter =
            [
                AudioFileTypes.Filter,
            ],
        });
        if (files.Count == 0)
        {
            return;
        }
        var ok = await viewModel.RelinkEntryAsync(entry, files[0].Path.LocalPath);
        if (!ok)
        {
            await ShowInfoDialog("Замена трека", "не удалось подменить файл");
        }
        ResetDragState();
    }

    private void ResetDragState()
    {
        if (TopLevel.GetTopLevel(this) is MainWindow main)
        {
            main.ResetDrag();
        }
    }

    private void OnTitleDoubleTapped(object? sender, TappedEventArgs e)
    {
        TitleText.IsVisible = false;
        TitleBox.IsVisible = true;
        TitleBox.Focus();
        TitleBox.SelectAll();
    }

    private void OnTitleKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitTitle();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            TitleBox.IsVisible = false;
            TitleText.IsVisible = true;
            e.Handled = true;
        }
    }

    private void OnTitleCommit(object? sender, RoutedEventArgs e) => CommitTitle();

    private void CommitTitle()
    {
        if (DataContext is ProjectsViewModel viewModel && TitleBox.IsVisible)
        {
            viewModel.RenameProjectCommand.Execute(TitleBox.Text);
        }
        TitleBox.IsVisible = false;
        TitleText.IsVisible = true;
    }

    private void OnEnqueueClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item
            && item.DataContext is ProjectsViewModel.EntryVm entry
            && DataContext is ProjectsViewModel viewModel)
        {
            viewModel.EnqueueEntry(entry);
        }
    }

    private void OnEndActionMenuOpened(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem menu
            || menu.DataContext is not ProjectsViewModel.EntryVm entry)
        {
            return;
        }
        var inherited = entry.Overrides?.EndAction is null;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            item.IsChecked = (item.Tag as string) switch
            {
                "inherit" => inherited,
                "pause" => !inherited && entry.EffectiveEndAction == EndAction.Pause,
                "stop" => !inherited && entry.EffectiveEndAction == EndAction.Stop,
                "replay" => !inherited && entry.EffectiveEndAction == EndAction.Replay,
                "advance" => !inherited && entry.EffectiveEndAction == EndAction.Advance,
                _ => false,
            };
        }
    }

    private void OnEndActionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item
            && item.DataContext is ProjectsViewModel.EntryVm entry
            && DataContext is ProjectsViewModel viewModel)
        {
            viewModel.SetEntryEndAction(entry, (item.Tag as string) switch
            {
                "pause" => EndAction.Pause,
                "stop" => EndAction.Stop,
                "replay" => EndAction.Replay,
                "advance" => EndAction.Advance,
                _ => (EndAction?)null,
            });
        }
    }

    public Func<TrackAudioVm, string, bool>? TrackInspectorRequest { get; set; }

    private bool _compact;

    public void SetCompact(bool compact)
    {
        if (_compact == compact)
        {
            return;
        }
        _compact = compact;
        ApplyCompact(this);
    }

    private void ApplyCompact(Visual root)
    {
        foreach (var grid in root.GetVisualDescendants().OfType<Grid>())
        {
            if (!grid.Classes.Contains("plHeaderGrid") && !grid.Classes.Contains("plRowGrid"))
            {
                continue;
            }
            var applied = grid.Classes.Contains("plCompact");
            if (_compact == applied)
            {
                continue;
            }
            grid.Classes.Set("plCompact", _compact);
            grid.ColumnDefinitions = new ColumnDefinitions(_compact ? "28,*,0,50,92,22" : "32,*,96,62,136,24");
            foreach (var child in grid.Children)
            {
                var column = Grid.GetColumn(child);
                if (column == 2)
                {
                    child.Opacity = _compact ? 0 : 1;
                }
                if (column == 4 && child is Avalonia.Controls.Shapes.Path path)
                {
                    path.Width = _compact ? 78 : 120;
                    path.Margin = new Thickness(_compact ? 8 : 14, 0, 0, 0);
                }
            }
        }
    }

    private async void OnAudioClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item
            || item.DataContext is not ProjectsViewModel.EntryVm entry
            || DataContext is not ProjectsViewModel viewModel)
        {
            return;
        }
        ResetDragState();
        if (TrackInspectorRequest is { } openInspector)
        {
            openInspector(viewModel.CreateEntryAudioEditor(entry), entry.DisplayName);
            return;
        }
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }
        var editor = viewModel.CreateEntryAudioEditor(entry);
        var dialog = new Window
        {
            Title = $"Звук — {entry.DisplayName}",
            Width = 480,
            Height = 560,
            MinWidth = 400,
            MinHeight = 360,
            MaxWidth = 640,
            CanResize = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new TrackAudioView { DataContext = editor },
        };
        global::Aria.App.App.AttachToolTipDismiss(dialog);
        global::Aria.App.App.AttachDialogHotkeys(dialog, owner);
        using var refresh = DispatcherTimer.Run(
            () =>
            {
                editor.RefreshMeasurement();
                return dialog.IsVisible;
            },
            TimeSpan.FromMilliseconds(500));
        await dialog.ShowDialog(owner);
    }

    private void OnRemoveClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item
            && item.DataContext is ProjectsViewModel.EntryVm entry
            && DataContext is ProjectsViewModel viewModel)
        {
            viewModel.RemoveEntryAt(entry);
        }
    }

    private void OnFilesDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private async void OnFilesDropped(object? sender, DragEventArgs e)
    {
        if (DataContext is not ProjectsViewModel viewModel)
        {
            return;
        }
        e.Handled = true;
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
                await viewModel.ImportAudioFilesAsync(paths);
            }
        }
        catch (Exception ex)
        {
            viewModel.SetTransientStatus($"не удалось импортировать: {ex.Message}");
        }
        ResetDragState();
    }
}
