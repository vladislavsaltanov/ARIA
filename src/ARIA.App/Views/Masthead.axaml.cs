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

    public Func<int>? RemotesCountProvider { get; set; }

    public Func<IReadOnlyList<string>>? RemotesLinesProvider { get; set; }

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

    private void OnRemotesChipClick(object? sender, RoutedEventArgs e) => RefreshRemotes();

    public void RefreshRemotes()
    {
        if (RemotesCountProvider is null)
        {
            return;
        }
        var count = Math.Max(0, RemotesCountProvider());
        RemotesChip.IsVisible = true;
        RemotesCountText.Text = count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var lines = RemotesLinesProvider?.Invoke();
        RemotesListText.Text = lines is { Count: > 0 }
            ? string.Join("\n", lines)
            : "Нет подключённых пультов";
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        ApplyTips();
        RefreshRemotes();
        _clockTimer = DispatcherTimer.Run(
            () =>
            {
                (DataContext as TransportViewModel)?.RefreshWallClock();
                RefreshRemotes();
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
