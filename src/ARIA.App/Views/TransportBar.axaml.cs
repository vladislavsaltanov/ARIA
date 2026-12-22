namespace Aria.App.Views;

using Aria.App.Services;
using Aria.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Media;

public partial class TransportBar : UserControl
{
    private HotkeyService? _hotkeys;

    public TransportBar()
    {
        InitializeComponent();
        AddMeterGaps(LevelLeftGaps);
        AddMeterGaps(LevelRightGaps);
    }

    private static void AddMeterGaps(Canvas canvas)
    {
        var brush = new SolidColorBrush(Color.Parse("#0F1011"));
        for (var x = 7.0; x < 112; x += 9)
        {
            var gap = new Border { Width = 2, Height = 5, Background = brush, IsHitTestVisible = false };
            Canvas.SetLeft(gap, x);
            canvas.Children.Add(gap);
        }
    }

    private void OnVolumeDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (DataContext is TransportViewModel transport)
        {
            transport.VolumePercent = 100;
        }
        e.Handled = true;
    }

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
        ToolTip.SetTip(MuteButton, "Мьют — только мышь");
        ToolTip.SetTip(PanicButton, HotkeyLabels.Tip(HotkeyLabels.Label("panic"), _hotkeys.GestureFor("panic")));
    }
}
