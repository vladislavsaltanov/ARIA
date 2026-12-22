namespace Aria.App.Views;

using Aria.App.Services;
using Aria.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

public partial class TrackInspectorView : UserControl
{
    private MidiService? _midi;

    public TrackInspectorView()
    {
        InitializeComponent();
        AttachedToVisualTree += OnAttached;
        DetachedFromVisualTree += OnDetached;
        DataContextChanged += (_, _) => RefreshMidi();
    }

    private void OnAttached(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
    {
        var window = this.GetVisualAncestors().OfType<MainWindow>().FirstOrDefault();
        _midi = window?.Midi;
        if (_midi is not null)
        {
            _midi.StatusChanged += OnMidiStatusChanged;
            _midi.TrackLearnCompleted += OnTrackLearnCompleted;
        }
        RefreshMidi();
    }

    private void OnDetached(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (_midi is not null)
        {
            _midi.StatusChanged -= OnMidiStatusChanged;
            _midi.TrackLearnCompleted -= OnTrackLearnCompleted;
        }
    }

    private void OnMidiStatusChanged() => Avalonia.Threading.Dispatcher.UIThread.Post(RefreshMidi);

    private void OnTrackLearnCompleted(MidiTrackBinding binding) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            RefreshMidi();
            MidiHintText.Text = "Бинд сохранён.";
        });

    private void RefreshMidi()
    {
        if (DataContext is not TrackAudioVm editor || _midi is null)
        {
            return;
        }
        var binding = _midi.EnsureTrackBinding(editor.TrackKey);
        MidiEnableToggle.IsChecked = binding.Enabled;
        MidiBindingText.Text = FormatTrackBinding(binding);
        var learning = _midi.LearningTrack == editor.TrackKey;
        MidiLearnButton.Content = learning ? "Отмена" : "Учить";
        if (learning)
        {
            MidiHintText.Text = "Ждём сообщение: нажмите пад или клавишу на контроллере…";
        }
    }

    private static string FormatTrackBinding(MidiTrackBinding binding) =>
        $"Note {binding.Note} · канал {binding.Channel + 1} · триггер note-on · играть сейчас";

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
        if (DataContext is not TrackAudioVm editor || _midi is null)
        {
            MidiHintText.Text = "Ждём сообщение: нажмите пад или клавишу на контроллере…";
            return;
        }
        _midi.BeginLearnTrack(editor.TrackKey);
        RefreshMidi();
    }

    private void OnMidiEnableClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not TrackAudioVm editor || _midi is null)
        {
            return;
        }
        _midi.SetTrackEnabled(editor.TrackKey, MidiEnableToggle.IsChecked == true);
    }

    private void OnMidiResetClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is TrackAudioVm editor && _midi is not null)
        {
            _midi.ResetTrack(editor.TrackKey);
            var binding = _midi.EnsureTrackBinding(editor.TrackKey);
            MidiBindingText.Text = FormatTrackBinding(binding);
            MidiHintText.Text = "Бинд сброшен к значению по умолчанию.";
            return;
        }
        MidiBindingText.Text = "Note 36 · канал 1 · триггер note-on · играть сейчас";
        MidiHintText.Text = "Бинд сброшен к значению по умолчанию.";
    }
}
