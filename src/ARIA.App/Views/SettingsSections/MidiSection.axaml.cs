namespace Aria.App.Views.SettingsSections;

using Avalonia;
using Aria.App.Views;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Aria.App.Services;

public partial class MidiSection : UserControl
{
    private static readonly (MidiAction Action, string Label, bool Panic)[] Actions =
    [
        (MidiAction.MasterVolume, "Громкость мастера", false),
        (MidiAction.PreviewVolume, "Громкость прослушки", false),
        (MidiAction.PlayPause, "Play / пауза", false),
        (MidiAction.Replay, "Повторить трек", false),
        (MidiAction.Next, "Следующий трек", false),
        (MidiAction.Stop, "Стоп", false),
        (MidiAction.Panic, "PANIC", true),
        (MidiAction.ClockStart, "Старт часов шоу", false),
        (MidiAction.ClockStop, "Стоп часов шоу", false),
    ];

    private readonly Dictionary<MidiAction, (TextBlock Message, Button Learn)> _rows = [];
    private MidiService? _service;
    private MidiDispatcher? _dispatcher;
    private bool _syncing;

    public MidiSection()
    {
        InitializeComponent();
        BuildRows();
        AttachedToVisualTree += OnAttached;
        DetachedFromVisualTree += OnDetached;
    }

    private void BuildRows()
    {
        foreach (var binding in Actions)
        {
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
                Margin = new Thickness(0, 0, 0, 2),
                MinHeight = 32,
            };
            row.Children.Add(new TextBlock
            {
                Text = binding.Label,
                FontSize = 12.5,
                Foreground = binding.Panic ? this.FindBrush("BrushFaulted") : this.FindBrush("BrushFg"),
                VerticalAlignment = VerticalAlignment.Center,
            });
            var message = new TextBlock
            {
                Text = DefaultMessage(binding.Action),
                FontFamily = this.FindResource("MonoFont") as FontFamily ?? FontFamily.Default,
                FontSize = 11.5,
                Foreground = this.FindBrush("BrushDim"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
            };
            Grid.SetColumn(message, 1);
            row.Children.Add(message);
            var learn = new Button
            {
                Content = "Учить",
                Classes = { "btn", "sm" },
                Width = 68,
                Margin = new Thickness(0, 2, 0, 2),
            };
            learn.Click += (_, _) => OnLearn(binding.Action);
            Grid.SetColumn(learn, 2);
            row.Children.Add(learn);
            _rows[binding.Action] = (message, learn);
            BindingsHost.Children.Add(new Border
            {
                BorderBrush = this.FindBrush("BrushLineSoft"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = row,
            });
        }
    }

    private void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        var dialog = this.GetVisualAncestors().OfType<SettingsDialog>().FirstOrDefault();
        _service = dialog?.Midi;
        _dispatcher = dialog?.MidiDispatcher;
        if (_service is not null)
        {
            _service.MessageReceived += OnServiceMessage;
            _service.StatusChanged += OnServiceStatus;
            _service.LearnCompleted += OnServiceLearned;
        }
        VirtualMaster.PropertyChanged += OnVirtualMasterChanged;
        VirtualPreview.PropertyChanged += OnVirtualPreviewChanged;
        RefreshDevices();
        RefreshState();
    }

    private void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_service is not null)
        {
            _service.MessageReceived -= OnServiceMessage;
            _service.StatusChanged -= OnServiceStatus;
            _service.LearnCompleted -= OnServiceLearned;
        }
        VirtualMaster.PropertyChanged -= OnVirtualMasterChanged;
        VirtualPreview.PropertyChanged -= OnVirtualPreviewChanged;
    }

    private void OnServiceMessage(MidiMessage message) => Dispatcher.UIThread.Post(() =>
    {
        MidiLastMessage.Text = FormatMessage(message);
    });

    private void OnServiceStatus() => Dispatcher.UIThread.Post(RefreshState);

    private void OnServiceLearned(MidiBinding binding) => Dispatcher.UIThread.Post(RefreshState);

    private void RefreshDevices()
    {
        _syncing = true;
        try
        {
            var names = MidiService.DeviceNames();
            var current = _service?.CurrentDevice;
            var items = names.Count > 0 ? names.ToList() : ["Нет устройства"];
            MidiDeviceCombo.ItemsSource = items;
            MidiDeviceCombo.SelectedItem = current is not null && items.Contains(current) ? current : items[0];
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RefreshState()
    {
        var enabled = _service?.Enabled == true;
        MidiStatusDot.Fill = enabled ? this.FindBrush("BrushOk") : this.FindBrush("BrushFaint");
        MidiStatusText.Text = enabled
            ? $"{_service!.CurrentDevice ?? "MIDI"} подключён · {Actions.Length} биндов активно"
            : MidiService.DeviceNames().Count == 0
                ? "MIDI-устройства не найдены"
                : "MIDI не подключён";
        MidiEnabledToggle.IsChecked = enabled;
        MidiFeedbackToggle.IsChecked = _service?.FeedbackEnabled == true;
        var learning = _service?.Learning;
        MidiLearnBadge.Text = learning is { } action ? $"ждём сообщение: {LabelFor(action)}" : "не активно";
        foreach (var pair in Actions)
        {
            var binding = _service?.Router.Find(pair.Action);
            _rows[pair.Action].Message.Text = binding is null ? DefaultMessage(pair.Action) : Format(binding);
            _rows[pair.Action].Learn.Content = learning == pair.Action ? "Отмена" : "Учить";
        }
    }

    private void OnLearn(MidiAction action)
    {
        if (_service is null)
        {
            return;
        }
        _service.BeginLearn(action);
        RefreshState();
    }

    private void OnMidiToggle(object? sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            MidiEnabledToggle.IsChecked = false;
            return;
        }
        if (MidiEnabledToggle.IsChecked == true)
        {
            var name = MidiDeviceCombo.SelectedItem as string;
            var started = _service.Start(name);
            if (!started)
            {
                MidiEnabledToggle.IsChecked = false;
            }
        }
        else
        {
            _service.Stop();
        }
        RefreshState();
    }

    private void OnFeedbackToggle(object? sender, RoutedEventArgs e)
    {
        _service?.SetFeedbackEnabled(MidiFeedbackToggle.IsChecked == true);
        RefreshState();
    }

    private void OnDeviceChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing || _service is null || _service.Enabled is false)
        {
            return;
        }
        var name = MidiDeviceCombo.SelectedItem as string;
        if (!_service.Start(name))
        {
            MidiEnabledToggle.IsChecked = false;
        }
        RefreshState();
    }

    private void OnResetBindings(object? sender, RoutedEventArgs e)
    {
        _service?.ResetBindings();
        RefreshState();
    }

    private void OnVirtualMasterChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == RangeBase.ValueProperty)
        {
            _dispatcher?.Handle(MidiAction.MasterVolume, (int)Math.Round(VirtualMaster.Value));
        }
    }

    private void OnVirtualPreviewChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == RangeBase.ValueProperty)
        {
            _dispatcher?.Handle(MidiAction.PreviewVolume, (int)Math.Round(VirtualPreview.Value));
        }
    }

    private void OnVirtualPlayPause(object? sender, RoutedEventArgs e) => _dispatcher?.Handle(MidiAction.PlayPause, 127);

    private void OnVirtualReplay(object? sender, RoutedEventArgs e) => _dispatcher?.Handle(MidiAction.Replay, 127);

    private void OnVirtualNext(object? sender, RoutedEventArgs e) => _dispatcher?.Handle(MidiAction.Next, 127);

    private void OnVirtualStop(object? sender, RoutedEventArgs e) => _dispatcher?.Handle(MidiAction.Stop, 127);

    private void OnVirtualPanic(object? sender, RoutedEventArgs e) => _dispatcher?.Handle(MidiAction.Panic, 127);

    private static string DefaultMessage(MidiAction action) =>
        MidiRouter.DefaultBindings.FirstOrDefault(binding => binding.Action == action) is { } binding ? Format(binding) : "—";

    private static string Format(MidiBinding binding) =>
        binding.Kind == MidiMessageKind.ControlChange
            ? $"CC {binding.Number} · канал {binding.Channel + 1} · абсолютный"
            : $"Note {binding.Number} · канал {binding.Channel + 1} · триггер";

    private static string FormatMessage(MidiMessage message) =>
        message.Kind == MidiMessageKind.ControlChange
            ? $"CC {message.Number} · канал {message.Channel + 1} · {message.Value}"
            : $"Note {message.Number} · канал {message.Channel + 1} · {message.Value}";

    private static string LabelFor(MidiAction action) =>
        Actions.FirstOrDefault(item => item.Action == action).Label ?? action.ToString();

    private IBrush FindBrush(string key) =>
        this.TryFindResource(key, out var value) && value is IBrush brush ? brush : Brushes.Gray;
}
