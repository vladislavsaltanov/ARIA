namespace Aria.App.Views;

using System.ComponentModel;
using Aria.App.Services;
using Aria.App.ViewModels;
using Aria.App.Views.SettingsSections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Avalonia.VisualTree;

public partial class SettingsDialog : Window
{
    private static readonly IBrush SignalBrightBrush = new ImmutableSolidColorBrush(Color.Parse("#FFBC52"));
    private static readonly IBrush DimBrush = new ImmutableSolidColorBrush(Color.Parse("#8A8C8D"));
    private static readonly IBrush FaintBrush = new ImmutableSolidColorBrush(Color.Parse("#5A5C5D"));

    private readonly SettingsViewModel? _settings;
    private readonly TransportViewModel? _transport;
    private readonly Func<int>? _remoteCount;
    private readonly Action<Aria.Core.Playback.GeneratorSettings>? _setGenerator;
    private readonly List<(SettingsSectionDescriptor Descriptor, Button Button, Control Control)> _sections = [];
    private readonly Dictionary<string, StackPanel> _groups = [];
    private Action? _generatorStop;
    private ClockSection? _clockSection;
    private ExtraSection? _extraSection;

    public SettingsDialog()
        : this(null, null)
    {
    }

    public SettingsDialog(
        SettingsViewModel? settings = null,
        RemotePanelViewModel? remote = null,
        TransportViewModel? transport = null,
        Func<int>? remoteCount = null,
        Action<Aria.Core.Playback.GeneratorSettings>? setGenerator = null,
        Aria.App.Services.MidiService? midi = null,
        Aria.App.Services.MidiDispatcher? midiDispatcher = null,
        Func<Aria.Remote.Monitor.MonitorInputFrame?>? monitorFrame = null)
    {
        InitializeComponent();
        _settings = settings;
        _transport = transport;
        _remoteCount = remoteCount;
        _setGenerator = setGenerator;
        Midi = midi;
        MidiDispatcher = midiDispatcher;
        MonitorFrameProvider = monitorFrame;
        if (settings is not null)
        {
            DataContext = settings;
        }
        BuildSections(remote);
        global::Aria.App.App.AttachToolTipDismiss(this);
        AddHandler(InputElement.KeyDownEvent, OnDialogKeyDown, RoutingStrategies.Tunnel);
        Opened += OnOpened;
        Closed += OnClosed;
    }

    public Aria.App.Services.MidiService? Midi { get; }

    public Aria.App.Services.MidiDispatcher? MidiDispatcher { get; }

    public Func<Aria.Remote.Monitor.MonitorInputFrame?>? MonitorFrameProvider { get; }

    public int UiScalePercent => _settings?.UiScalePercent ?? 100;

    public void ApplyUiScale(int percent)
    {
        var scale = Aria.App.Services.AppSettings.NormalizeUiScale(percent) / 100.0;
        ScaleHost.LayoutTransform = new Avalonia.Media.ScaleTransform(scale, scale);
        _settings?.SetUiScale(percent);
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        if (Owner is not null)
        {
            WindowState = WindowState.Maximized;
        }
        ApplyUiScale(_settings?.UiScalePercent ?? 100);
        if (_settings is not null)
        {
            _settings.UiScaleChanged -= OnUiScaleChanged;
            _settings.UiScaleChanged += OnUiScaleChanged;
        }
        RefreshHeader();
        if (_transport is not null)
        {
            _transport.PropertyChanged += OnTransportChanged;
        }
    }

    public void ApplyGenerator(Aria.Core.Playback.GeneratorSettings settings) =>
        _setGenerator?.Invoke(settings);

    private void OnUiScaleChanged(int percent)
    {
        var scale = Aria.App.Services.AppSettings.NormalizeUiScale(percent) / 100.0;
        ScaleHost.LayoutTransform = new Avalonia.Media.ScaleTransform(scale, scale);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_settings is not null)
        {
            _settings.UiScaleChanged -= OnUiScaleChanged;
        }
        _setGenerator?.Invoke(Aria.Core.Playback.GeneratorSettings.Off);
        (Owner as MainWindow)?.ShowAssistantWarning(null);
        if (_transport is not null)
        {
            _transport.PropertyChanged -= OnTransportChanged;
        }
    }

    private void OnTransportChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TransportViewModel.ShowClockText) or nameof(TransportViewModel.ClockRunning) or nameof(TransportViewModel.StatusText) or null or "")
        {
            RefreshHeader();
        }
        if (e.PropertyName is nameof(TransportViewModel.StatusText) && _transport?.StatusText == "PLAY")
        {
            _extraSection?.ForceStopGenerators();
        }
    }

    public void RefreshHeader()
    {
        MiniClockText.Text = _transport?.ShowClockText ?? "00:00:00";
        var running = _transport?.ClockRunning ?? false;
        MiniClockStateText.Text = running ? "идут" : "стоп";
        MiniClockStateText.Foreground = running ? SignalBrightBrush : DimBrush;
        MiniClockDot.Fill = running ? SignalBrightBrush : FaintBrush;
        _clockSection?.SetClock(MiniClockText.Text ?? "00:00:00", running);
        HeaderRemotesCount.Text = (_remoteCount?.Invoke() ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public void ShowGeneratorWarning(string? label, Action? stop)
    {
        _generatorStop = stop;
        GeneratorWarnText.Text = label is null ? string.Empty : $"ГЕНЕРАТОР: {label}";
        GeneratorWarnPanel.IsVisible = label is not null;
    }

    public void ShowAssistantWarning(string? label)
    {
        AssistantWarnText.Text = label is null ? string.Empty : $"АССИСТЕНТ: {label}";
        AssistantWarnPanel.IsVisible = label is not null;
        (Owner as MainWindow)?.ShowAssistantWarning(label);
    }

    private void OnAssistantOpenClick(object? sender, RoutedEventArgs e)
    {
        NavigateTo("extra");
    }

    private void OnGeneratorStopClick(object? sender, RoutedEventArgs e)
    {
        _generatorStop?.Invoke();
    }

    public bool NavigateTo(string key)
    {
        var index = _sections.FindIndex(section => section.Descriptor.Key == key);
        if (index < 0)
        {
            return false;
        }
        ShowSection(index);
        return true;
    }

    private void BuildSections(RemotePanelViewModel? remote)
    {
        foreach (var descriptor in SettingsSectionRegistry.All)
        {
            if (descriptor.Key == "remote" && remote is null)
            {
                continue;
            }
            var control = descriptor.Create();
            if (control is RemotePanel remotePanel)
            {
                remotePanel.DataContext = remote;
            }
            else
            {
                control.DataContext = DataContext;
            }
            if (control is ClockSection clockSection)
            {
                _clockSection = clockSection;
                clockSection.ResetRequested += (_, _) => ClockConfirmOverlay.IsVisible = true;
            }
            if (control is ExtraSection extraSection)
            {
                _extraSection = extraSection;
            }
            control.IsVisible = false;
            SectionHost.Children.Add(control);
            var button = CreateNavButton(descriptor);
            _sections.Add((descriptor, button, control));
        }
        var initial = _sections.FindIndex(section => section.Descriptor.Key == "audio");
        ShowSection(initial >= 0 ? initial : 0);
    }

    private Button CreateNavButton(SettingsSectionDescriptor descriptor)
    {
        var group = GetGroup(descriptor.Group);
        var button = new Button
        {
            Name = $"Nav_{descriptor.Key}",
            Classes = { "navItem" },
            Margin = new Thickness(0, 0, 0, 2),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Content = BuildNavContent(descriptor),
        };
        button.Click += (_, _) => NavigateTo(descriptor.Key);
        group.Children.Add(button);
        return button;
    }

    private StackPanel GetGroup(string groupKey)
    {
        if (_groups.TryGetValue(groupKey, out var existing))
        {
            return existing;
        }
        var host = new StackPanel();
        if (_groups.Count > 0)
        {
            host.Margin = new Thickness(0, 20, 0, 0);
        }
        var title = groupKey == "air" ? "ЭФИР" : "ЗВУК И ТЕХНИКА";
        host.Children.Add(new TextBlock
        {
            Text = title,
            FontFamily = this.FindResource("MonoFont") as FontFamily ?? FontFamily.Default,
            FontSize = 11,
            FontWeight = FontWeight.Medium,
            LetterSpacing = 1,
            LineHeight = 11,
            Foreground = DimBrush,
            Margin = new Thickness(10, 0, 0, 8),
        });
        NavHost.Children.Add(host);
        _groups[groupKey] = host;
        return host;
    }

    private Control BuildNavContent(SettingsSectionDescriptor descriptor)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Geometry? geometry = Application.Current?.TryFindResource(descriptor.IconKey, out var value) == true
            ? value as Geometry
            : null;
        if (geometry is not null)
        {
            row.Children.Add(new Viewbox
            {
                Width = 15,
                Height = 15,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new Canvas
                {
                    Width = 24,
                    Height = 24,
                    Children =
                    {
                        new Path
                        {
                            Data = geometry,
                            Classes = { "navIcon" },
                            Fill = Brushes.Transparent,
                            StrokeThickness = 1.7,
                            StrokeLineCap = PenLineCap.Round,
                        },
                    },
                },
            });
        }
        row.Children.Add(new TextBlock
        {
            Text = descriptor.Title,
            VerticalAlignment = VerticalAlignment.Center,
        });
        return row;
    }

    private void ShowSection(int index)
    {
        for (var i = 0; i < _sections.Count; i++)
        {
            var active = i == index;
            _sections[i].Control.IsVisible = active;
            _sections[i].Button.Classes.Set("active", active);
        }
        if (index >= 0 && index < _sections.Count)
        {
            ContentScroll.Offset = new Vector(0, 0);
        }
    }

    private void OnDoneClick(object? sender, RoutedEventArgs e) => Close();

    private void OnClockCancelClick(object? sender, RoutedEventArgs e) => ClockConfirmOverlay.IsVisible = false;

    private void OnClockConfirmClick(object? sender, RoutedEventArgs e)
    {
        ClockConfirmOverlay.IsVisible = false;
        _settings?.Clock.ResetClockCommand.Execute(null);
    }

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (_settings is null)
        {
            return;
        }
        if (_settings.Hotkeys.RecordingRow is null)
        {
            if (e.Key == Key.Escape)
            {
                if (ClockConfirmOverlay.IsVisible)
                {
                    ClockConfirmOverlay.IsVisible = false;
                }
                else
                {
                    Close();
                }
                e.Handled = true;
            }
            return;
        }
        switch (e.Key)
        {
            case Key.Escape:
                _settings.Hotkeys.CancelRecord();
                break;
            case Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin:
                break;
            default:
                _settings.Hotkeys.RecordGesture(HotkeyInput.GestureFor(e.Key, e.KeyModifiers));
                break;
        }
        e.Handled = true;
    }
}
