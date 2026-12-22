namespace Aria.App.Views;

using Aria.App.Services;
using Aria.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;

public partial class Masthead : UserControl
{
    private HotkeyService? _hotkeys;
    private IDisposable? _clockTimer;

    public event EventHandler? SettingsRequested;

    public Func<IReadOnlyList<RemoteEntry>>? RemotesProvider { get; set; }

    public sealed record RemoteEntry(string Name, string Sub, bool Active);

    private static readonly IBrush RemoteFgBrush = new ImmutableSolidColorBrush(Color.Parse("#EEEEEC"));
    private static readonly IBrush RemoteDimBrush = new ImmutableSolidColorBrush(Color.Parse("#8A8C8D"));
    private static readonly IBrush RemoteOkBrush = new ImmutableSolidColorBrush(Color.Parse("#7BCB8C"));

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

    public void SetAssistantWarning(string? label)
    {
        AssistantWarnChip.IsVisible = label is not null;
        AssistantWarnChipText.Text = label is null ? string.Empty : label.ToUpperInvariant();
    }

    private void OnRemotesChipClick(object? sender, RoutedEventArgs e) => RefreshRemotes();

    public void RefreshRemotes()
    {
        if (RemotesProvider is null)
        {
            return;
        }
        var entries = RemotesProvider() ?? [];
        RemotesChip.IsVisible = true;
        RemotesRule.IsVisible = true;
        RemotesDot.Fill = entries.Count > 0 ? RemoteOkBrush : RemoteDimBrush;
        RemotesCountText.Text = entries.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        RemotesListPanel.Children.Clear();
        if (entries.Count == 0)
        {
            RemotesListPanel.Children.Add(new TextBlock
            {
                Text = "Нет подключённых пультов",
                FontSize = 12,
                Foreground = RemoteDimBrush,
                Margin = new Thickness(8),
            });
            return;
        }
        var mono = this.TryFindResource("MonoFont", out var fontValue) && fontValue is FontFamily family
            ? family
            : FontFamily.Default;
        foreach (var entry in entries)
        {
            var dot = new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = entry.Active ? RemoteOkBrush : RemoteDimBrush,
                Margin = new Thickness(0, 5, 0, 0),
                VerticalAlignment = VerticalAlignment.Top,
            };
            var texts = new StackPanel();
            texts.Children.Add(new TextBlock
            {
                Text = entry.Name,
                FontSize = 12.5,
                FontWeight = FontWeight.Medium,
                Foreground = RemoteFgBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 240,
            });
            texts.Children.Add(new TextBlock
            {
                Text = entry.Sub,
                FontSize = 11,
                FontFamily = mono,
                Foreground = RemoteDimBrush,
                Margin = new Thickness(0, 3, 0, 0),
            });
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, Margin = new Thickness(8) };
            row.Children.Add(dot);
            row.Children.Add(texts);
            RemotesListPanel.Children.Add(row);
        }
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
