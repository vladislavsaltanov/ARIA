namespace Aria.App.Views;

using Aria.App.Services;
using Aria.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

public partial class Masthead : UserControl
{
    private HotkeyService? _hotkeys;
    private IDisposable? _clockTimer;

    public event EventHandler? SettingsRequested;

    public Masthead()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnSettingsClick(object? sender, RoutedEventArgs e) =>
        SettingsRequested?.Invoke(this, EventArgs.Empty);

    public void ApplyGestures(HotkeyService hotkeys)
    {
        _hotkeys = hotkeys;
        ApplyTips();
    }

    private void ApplyTips()
    {
        if (_hotkeys is null)
        {
            return;
        }
        ToolTip.SetTip(LockIcon, HotkeyLabels.Tip(HotkeyLabels.Label("lock"), _hotkeys.GestureFor("lock")));
        ToolTip.SetTip(SettingsButton, HotkeyLabels.Label("settings"));
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        ApplyTips();
        _clockTimer = DispatcherTimer.Run(
            () =>
            {
                (DataContext as TransportViewModel)?.RefreshWallClock();
                return true;
            },
            TimeSpan.FromSeconds(1));
    }

    private void OnUnloaded(object? sender, RoutedEventArgs e)
    {
        _clockTimer?.Dispose();
        _clockTimer = null;
    }
}
