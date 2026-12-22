namespace Aria.App.Views;

using System.ComponentModel;
using System.Text;
using Aria.App.Services;
using Aria.App.ViewModels;
using Aria.Core.Playback;
using Aria.Persistence;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Controls.Shapes;
using Avalonia.Threading;

public partial class MainWindow : Window
{
    private readonly HotkeyService? _hotkeys;
    private readonly Func<Window>? _settingsDialogFactory;
    private ProjectsViewModel? _projects;
    private QueueViewModel? _queue;
    private DragCoordinator? _drag;
    private bool _paneResizing;
    private bool _explicitPaneClose;
    private bool _startupPlacementApplied;
    private double _paneResizeStartX;
    private double _paneResizeStartWidth;
    private const double PaneKeyboardStep = 20.0;

    public MainWindow() : this(null)
    {
    }

    public MainWindow(
        HotkeyService? hotkeys,
        ProjectsViewModel? projectsViewModel = null,
        QueueViewModel? queueViewModel = null,
        Func<Window>? settingsDialogFactory = null,
        ScriptPanelViewModel? scriptViewModel = null,
        Aria.App.Services.MidiService? midi = null,
        Aria.App.Services.MidiDispatcher? midiDispatcher = null)
    {
        InitializeComponent();
        ApplyStartupPlacement();
        _hotkeys = hotkeys;
        _settingsDialogFactory = settingsDialogFactory;
        Midi = midi;
        MidiDispatcher = midiDispatcher;
        if (projectsViewModel is not null)
        {
            _projects = projectsViewModel;
            RailProjects.DataContext = projectsViewModel;
            ProjectCenter.DataContext = projectsViewModel;
        }
        if (queueViewModel is not null)
        {
            _queue = queueViewModel;
            QueueColumn.DataContext = queueViewModel;
            QueueButton.DataContext = queueViewModel;
        }
        if (scriptViewModel is not null)
        {
            ScriptPanel.DataContext = scriptViewModel;
            ScriptPanel.CloseRequested += (_, _) => ToggleScriptPane();
            ScriptDrawer.PaneClosing += OnScriptPaneClosing;
            scriptViewModel.PropertyChanged += OnScriptPropertyChanged;
        }
        ProjectCenter.ScenarioToggleRequested += (_, _) => ToggleScriptPane();
        QueueColumn.CloseRequested += (_, _) => SetQueueOpen(false);
        InspectorPanel.CloseRequested += (_, _) => CloseInspector();
        RailProjects.ExpandRequested += (_, _) => SetRailCollapsed(false);
        global::Aria.App.App.AttachToolTipDismiss(this);
        Masthead.SettingsRequested += OnSettingsRequested;
        SizeChanged += (_, _) => RefreshWorkspaceColumns();
        Opened += OnOpened;
    }

    private void OnSettingsRequested(object? sender, EventArgs e)
    {
        if (_settingsDialogFactory?.Invoke() is { } dialog)
        {
            dialog.ShowDialog(this);
        }
    }

    public void ToggleScriptPane()
    {
        if (ScriptDrawer.IsPaneOpen)
        {
            ScriptPanel.CommitOpenEdit();
            _explicitPaneClose = true;
            try
            {
                ScriptDrawer.IsPaneOpen = false;
            }
            finally
            {
                _explicitPaneClose = false;
            }
            FocusSink.Focus();
        }
        else
        {
            ScriptDrawer.IsPaneOpen = true;
            HideDismissLayer();
        }
    }

    private void HideDismissLayer()
    {
        foreach (var layer in ScriptDrawer.GetVisualDescendants().OfType<Rectangle>().Where(r => r.Name == "LightDismissLayer"))
        {
            layer.IsVisible = false;
        }
    }

    private void OnScriptPaneClosing(object? sender, CancelRoutedEventArgs e)
    {
        if (!_explicitPaneClose)
        {
            e.Cancel = true;
        }
    }

    private void OnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!ScriptDrawer.IsPaneOpen
            || e.GetCurrentPoint(PaneResizer).Properties.PointerUpdateKind is not PointerUpdateKind.LeftButtonPressed)
        {
            return;
        }
        BeginPaneResize(e.GetPosition(this).X, ScriptDrawer.OpenPaneLength);
        e.Pointer.Capture(PaneResizer);
        e.Handled = true;
    }

    internal void BeginPaneResize(double startX, double startWidth)
    {
        _paneResizeStartX = startX;
        _paneResizeStartWidth = startWidth;
        _paneResizing = true;
        SuspendPaneTransitions();
    }

    internal void UpdatePaneResize(double currentX)
    {
        if (!_paneResizing)
        {
            return;
        }
        SetPaneWidth(_paneResizeStartWidth - (currentX - _paneResizeStartX));
    }

    internal void EndPaneResize()
    {
        _paneResizing = false;
        RestorePaneTransitions();
    }

    private void SetPaneWidth(double width) => ScriptDrawer.OpenPaneLength = Math.Clamp(width, 240, 600);

    private void OnResizeTunnelPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (point.Properties.PointerUpdateKind is PointerUpdateKind.LeftButtonPressed
            && ScriptDrawer.IsPaneOpen && IsGripSource(e.Source))
        {
            BeginPaneResize(e.GetPosition(this).X, ScriptDrawer.OpenPaneLength);
            e.Pointer.Capture(this);
        }
    }

    private static bool IsGripSource(object? source)
    {
        var current = source as Control;
        while (current is not null)
        {
            if (current.Name is "PaneResizer" or "PaneGrip")
            {
                return true;
            }
            current = current.Parent as Control;
        }
        return false;
    }

    private void OnResizeTunnelMoved(object? sender, PointerEventArgs e)
    {
        if (!_paneResizing)
        {
            return;
        }
        UpdatePaneResize(e.GetPosition(this).X);
    }

    private void OnResizeTunnelReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_paneResizing)
        {
            return;
        }
        EndPaneResize();
    }

    private void SuspendPaneTransitions()
    {
        if (PaneRoot() is { } pane)
        {
            pane.SetValue(Animatable.TransitionsProperty, new Transitions());
        }
    }

    private void RestorePaneTransitions() => PaneRoot()?.ClearValue(Animatable.TransitionsProperty);

    private Panel? PaneRoot() =>
        ScriptDrawer.GetVisualDescendants().OfType<Panel>().FirstOrDefault(p => p.Name == "PART_PaneRoot");

    private void OnScriptPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ScriptPanelViewModel.HighlightedTrack)
            && sender is ScriptPanelViewModel viewModel)
        {
            _projects?.SetLinkedTrack(viewModel.HighlightedTrack);
        }
    }

    public Aria.App.Services.MidiService? Midi { get; }

    public Aria.App.Services.MidiDispatcher? MidiDispatcher { get; }

    public void ShowAssistantWarning(string? label) => Masthead.SetAssistantWarning(label);

    public void SetUiScale(int percent)
    {
        var scale = Aria.App.Services.AppSettings.NormalizeUiScale(percent) / 100.0;
        ScaleHost.LayoutTransform = new Avalonia.Media.ScaleTransform(scale, scale);
    }

    private void ApplyStartupPlacement()
    {
        if (_startupPlacementApplied)
        {
            return;
        }
        _startupPlacementApplied = WindowPlacement.ApplyStartupPlacement(this);
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        Opened -= OnOpened;
        ApplyStartupPlacement();
        AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(InputElement.KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
        PaneResizer.AddHandler(InputElement.PointerPressedEvent, OnGripPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(InputElement.PointerPressedEvent, OnResizeTunnelPressed, RoutingStrategies.Tunnel);
        AddHandler(InputElement.PointerMovedEvent, OnResizeTunnelMoved, RoutingStrategies.Tunnel);
        AddHandler(InputElement.PointerReleasedEvent, OnResizeTunnelReleased, RoutingStrategies.Tunnel);
        if (_hotkeys is not null)
        {
            Masthead.ApplyGestures(_hotkeys);
            PlaybackHeader.ApplyGestures(_hotkeys);
            TransportBar.ApplyGestures(_hotkeys);
            ProjectCenter.ApplyGestures(_hotkeys);
        }
        _drag = new DragCoordinator(
            ProjectCenter.EntryListBox,
            QueueColumn.QueueListBox);
    }

    public void ResetDrag() => _drag?.Reset();

    internal bool TryHandleDialogPanic(KeyEventArgs e)
    {
        if (_hotkeys is null || IsTextInput(e.Source))
        {
            return false;
        }
        return _hotkeys.TryHandle(HotkeyInput.GestureFor(e.Key, e.KeyModifiers), "panic");
    }

    public void AttachPlaybackHeader(PlaybackMonitor monitor, IWaveformStore? waveforms)
    {
        if (PlaybackHeader is { } header)
        {
            header.Attach(monitor, waveforms);
        }
    }

    private bool _railCollapsed;
    private bool _inspectorOpen;
    private bool _queueBeforeInspector;
    private IDisposable? _inspectorTimer;
    private Aria.App.ViewModels.TrackAudioVm? _trackInspectorVm;

    public void OpenProjectInspector(Aria.App.ViewModels.ProjectSettingsVm vm)
    {
        if (!_inspectorOpen)
        {
            _queueBeforeInspector = QueueColumn.IsVisible;
        }
        _trackInspectorVm = null;
        StopInspectorTimer();
        InspectorPanel.ShowProject(vm);
        ShowInspector();
    }

    public void OpenTrackInspector(Aria.App.ViewModels.TrackAudioVm vm, string title)
    {
        if (!_inspectorOpen)
        {
            _queueBeforeInspector = QueueColumn.IsVisible;
        }
        _trackInspectorVm = vm;
        InspectorPanel.ShowTrack(vm, title);
        ShowInspector();
        StopInspectorTimer();
        _inspectorTimer = DispatcherTimer.Run(
            () =>
            {
                if (!_inspectorOpen || _trackInspectorVm is null)
                {
                    return false;
                }
                _trackInspectorVm.RefreshMeasurement();
                return true;
            },
            TimeSpan.FromMilliseconds(500));
    }

    public void CloseInspector()
    {
        if (!_inspectorOpen)
        {
            return;
        }
        _inspectorOpen = false;
        StopInspectorTimer();
        _trackInspectorVm = null;
        InspectorPanel.IsVisible = false;
        QueueColumn.IsVisible = _queueBeforeInspector;
        QueueButton.Classes.Set("expanded", _queueBeforeInspector);
        RefreshWorkspaceColumns();
    }

    private void ShowInspector()
    {
        _inspectorOpen = true;
        QueueColumn.IsVisible = false;
        InspectorPanel.IsVisible = true;
        RefreshWorkspaceColumns();
    }

    private void StopInspectorTimer()
    {
        _inspectorTimer?.Dispose();
        _inspectorTimer = null;
    }

    public void SetRemotesProvider(Func<IReadOnlyList<Masthead.RemoteEntry>> provider)
    {
        Masthead.RemotesProvider = provider;
        Masthead.RefreshRemotes();
    }

    public void SetQueueOpen(bool open)
    {
        QueueColumn.IsVisible = open;
        QueueButton.Classes.Set("expanded", open);
        RefreshWorkspaceColumns();
    }

    public void SetRailCollapsed(bool collapsed)
    {
        _railCollapsed = collapsed;
        RailProjects.SetCollapsed(collapsed);
        RailCollapseButton.IsVisible = !collapsed;
        QueueLabel.IsVisible = !collapsed;
        RailFooter.Padding = collapsed ? new Thickness(8) : new Thickness(10);
        RailFooterGrid.ColumnDefinitions = new ColumnDefinitions(collapsed ? "*" : "*,Auto");
        RailFooterGrid.ColumnSpacing = collapsed ? 0 : 6;
        QueueButton.Padding = collapsed ? new Thickness(0) : new Thickness(10, 0);
        RefreshWorkspaceColumns();
    }

    private void RefreshWorkspaceColumns()
    {
        var narrow = Bounds.Width > 0 && Bounds.Width < 1280;
        var hideRail = _inspectorOpen && narrow;
        RailContainer.IsVisible = !hideRail;
        var rail = hideRail ? "0" : _railCollapsed ? "56" : narrow ? "200" : "220";
        var queue = _inspectorOpen ? narrow ? "440" : "520" : QueueColumn.IsVisible ? narrow ? "240" : "288" : "0";
        ContentGrid.ColumnDefinitions = new ColumnDefinitions($"{rail},*,{queue}");
        ProjectCenter.SetCompact(_inspectorOpen);
    }

    private void OnRailCollapseClick(object? sender, RoutedEventArgs e) => SetRailCollapsed(true);

    private void OnQueueJumpClick(object? sender, RoutedEventArgs e)
    {
        if (_inspectorOpen)
        {
            var openQueue = !_queueBeforeInspector;
            CloseInspector();
            SetQueueOpen(openQueue);
            return;
        }
        if (QueueColumn.IsVisible)
        {
            SetQueueOpen(false);
            return;
        }
        SetQueueOpen(true);
        _queue?.FocusPlaying();
        QueueColumn.ScrollToSelected();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.S
            && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))
            && !IsTextInput(e.Source))
        {
            _projects?.SaveProjectFileCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None)
        {
            if (!IsTextInput(e.Source)
                && TransportBar?.DataContext is TransportViewModel transport
                && transport.TogglePlayPauseCommand.CanExecute(null))
            {
                transport.TogglePlayPauseCommand.Execute(null);
                e.Handled = true;
            }
            return;
        }
        if (e.Key is Key.Left or Key.Right
            && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            && ScriptDrawer.IsPaneOpen && !IsTextInput(e.Source))
        {
            SetPaneWidth(ScriptDrawer.OpenPaneLength + (e.Key == Key.Left ? PaneKeyboardStep : -PaneKeyboardStep));
            e.Handled = true;
            return;
        }
        if (_hotkeys is null)
        {
            return;
        }
        if (!IsTextInput(e.Source) && _hotkeys.TryHandle(HotkeyInput.GestureFor(e.Key, e.KeyModifiers)))
        {
            e.Handled = true;
        }
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None && !IsTextInput(e.Source))
        {
            e.Handled = true;
        }
    }

    private static bool IsTextInput(object? source)
    {
        var current = source as Control;
        while (current is not null)
        {
            if (current is TextBox)
            {
                return true;
            }
            current = current.Parent as Control;
        }
        return false;
    }
}
