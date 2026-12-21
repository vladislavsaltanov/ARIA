namespace Aria.App.Views;

using Aria.App.Services;
using Aria.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

public partial class TrackInspectorView : UserControl
{
    public TrackInspectorView()
    {
        InitializeComponent();
    }

    private void OnTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }
        var tabs = new[]
        {
            (TabLevel, PaneLevel),
            (TabMetronome, PaneMetronome),
            (TabBacking, PaneBacking),
            (TabEq, PaneEq),
            (TabMidi, PaneMidi),
        };
        foreach (var (tab, pane) in tabs)
        {
            var active = ReferenceEquals(tab, button);
            tab.Classes.Set("active", active);
            pane.IsVisible = active;
        }
    }

    private async void OnAddBackingFile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not TrackAudioVm editor || TopLevel.GetTopLevel(this) is not { } topLevel)
        {
            return;
        }
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Подложка для прослушки",
            AllowMultiple = false,
            FileTypeFilter = [AudioFileTypes.Filter],
        });
        if (files.Count == 0)
        {
            return;
        }
        await editor.AddBackingFileAsync(files[0].Path.LocalPath);
    }

    private void OnMidiLearnClick(object? sender, RoutedEventArgs e)
    {
        MidiHintText.Text = "Ждём сообщение: нажмите пад или клавишу на контроллере…";
    }

    private void OnMidiResetClick(object? sender, RoutedEventArgs e)
    {
        MidiBindingText.Text = "Note 36 · канал 1 · триггер note-on · играть сейчас";
        MidiHintText.Text = "Бинд сброшен к значению по умолчанию.";
    }
}
