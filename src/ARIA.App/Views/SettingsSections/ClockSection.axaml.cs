namespace Aria.App.Views.SettingsSections;

using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

public partial class ClockSection : UserControl
{
    private static readonly IBrush BrightBrush = new ImmutableSolidColorBrush(Color.Parse("#FFBC52"));
    private static readonly IBrush DimBrush = new ImmutableSolidColorBrush(Color.Parse("#8A8C8D"));
    private static readonly IBrush FaintBrush = new ImmutableSolidColorBrush(Color.Parse("#5A5C5D"));

    public event EventHandler? ResetRequested;

    public ClockSection()
    {
        InitializeComponent();
    }

    private void OnResetClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ResetRequested?.Invoke(this, EventArgs.Empty);

    public void SetClock(string text, bool running)
    {
        ClockReadout.Text = text;
        ClockReadoutState.Text = running ? "идут" : "стоп";
        ClockReadoutState.Foreground = running ? BrightBrush : DimBrush;
        ClockReadoutDot.Fill = running ? BrightBrush : FaintBrush;
    }
}
